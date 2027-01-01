using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using NationState = KokoSim.Engine.Nation.Nation;

namespace KokoSim.Engine.Career;

/// <summary>年度末の転任判定で起きたこと（設計書04 §1.3）。</summary>
public enum TransferEventKind
{
    /// <summary>何も起きない（教員: 残留判定に成功／フリー: この年はオファーなし）。</summary>
    None,
    /// <summary>教員: 残留ならず、選択肢なしで強制転任（拒否できない）。</summary>
    ForcedTransfer,
    /// <summary>教員: ほかの県の学校から監督就任の誘いが来た。受ければフリー監督になり、断れば教員のまま（issue #3630）。</summary>
    TeacherInvited,
    /// <summary>フリー: 他校からオファーが届いた（残留も選べる）。</summary>
    FreeAgentOffer,
}

/// <summary>転任先の候補1件（実在の校データから作る。設計書04 §1.3）。</summary>
public sealed record TransferCandidate(
    int SchoolId, string SchoolName, int PrefectureId, int? DistrictId, double Strength, double Fame);

/// <summary>年度末の転任判定の結果。</summary>
public sealed record TransferResult(
    TransferEventKind Kind, IReadOnlyList<TransferCandidate> Candidates, bool CanStay)
{
    public static readonly TransferResult Stayed =
        new(TransferEventKind.None, Array.Empty<TransferCandidate>(), CanStay: true);
}

/// <summary>
/// 監督の転任判定（設計書04 §1.3）。<see cref="CareerEngine.Run"/>（統計シム）と同じ判定式
/// （フリー化資格→残留ロジスティック）を使うが、赴任先は sim のような捏造値でなく<b>実在の
/// <see cref="School"/> から選ぶ</b>（実ゲームは4000校の Nation を持つため）。
///
/// <para><b>強制転任（教員）は同一県内に限る</b>＝都道府県教育委員会の異動という設定上、県境を越えない。
/// フリー監督（本拠地選択・以降のオファー）は教員身分を離れた全国区の存在なのでこの制約を受けない
/// （県外だけを候補にする）。</para>
///
/// <para>純関数・決定論（不変条件#2）。呼び出し側は本編の乱数列を乱さない独立 Fork ストリームを渡すこと
/// （<see cref="ManagerGrowthEvents.Yearly"/> の <c>milestoneRng</c> と同じ作法）。</para>
/// </summary>
public static class ManagerTransferModel
{
    public static TransferResult Evaluate(
        Manager manager, int currentPrefectureId, NationState nation, IRandomSource rng, CareerCoefficients c)
    {
        if (manager.Status == ManagerStatus.Teacher)
        {
            // フリー化資格（設計書04 §1.3）。このタイミングで教員身分を離れる＝以降は県境の制約を受けない。
            // 実績のある教員には、ほかの県の学校から監督就任の誘いが来る（issue #3630・2027-01-01 オーナー決定）。受ければ教員を離れてフリーになり、
            // 断れば教員のまま。初めての誘いは必ず来る。一度断った後は、フリーの監督への誘いと同じ割合で時々来て、来ない年は下の転任の判定へ進む。
            if (IsInvitable(manager, c) && (!manager.FreeInviteDeclined || rng.NextDouble() < c.FreeAgentOfferChance))
            {
                var candidates = PickCandidates(
                    nation, currentPrefectureId, samePrefectureOnly: false,
                    c.FreeChoiceSchoolStrength, c.FreeAgentOfferSpread, OfferCandidateCount(manager.Fame, c), rng);
                return new TransferResult(TransferEventKind.TeacherInvited, candidates, CanStay: true);
            }

            // 最低在任年数（設計書04 §1.3追記）。最低在任年数（#3238: 5年）のあいだは
            // 強制転任の抽選そのものを行わない＝必ず残留。CareerEngine.Run と同じ判定式。
            if (manager.YearsAtSchool < c.MinTenureYears) return TransferResult.Stayed;

            // 残留判定（信頼度が高いほど校が引き留める）。CareerEngine.Run と同じロジスティック式。
            var z = RetainZ(manager.Trust, c);
            var retainChance = c.RetainProbability / (1.0 + Math.Exp(-z));
            if (rng.NextDouble() < retainChance) return TransferResult.Stayed;

            // 強制転任。教員は都道府県教育委員会の異動なので同一県内に限る。選択肢は1件だけ（拒否できない）。
            var forced = PickCandidates(
                nation, currentPrefectureId, samePrefectureOnly: true,
                c.NewSchoolStrengthMean, c.NewSchoolStrengthSd, 1, rng);
            return new TransferResult(TransferEventKind.ForcedTransfer, forced, CanStay: false);
        }

        // フリー監督: 教員身分を離れた全国区の存在＝県境の制約を受けない（残留自由・他校オファーの選択制）。
        // オファーが届かない年は何も起きない。
        if (rng.NextDouble() < c.FreeAgentOfferChance)
        {
            var candidates = PickCandidates(
                nation, currentPrefectureId, samePrefectureOnly: false,
                c.FreeChoiceSchoolStrength, c.FreeAgentOfferSpread, OfferCandidateCount(manager.Fame, c), rng);
            return new TransferResult(TransferEventKind.FreeAgentOffer, candidates, CanStay: true);
        }
        return TransferResult.Stayed;
    }

    /// <summary>教員に、ほかの県の学校から監督就任の誘いが来る実績か（甲子園に出た、または名声が線に届いた）。</summary>
    public static bool IsInvitable(Manager m, CareerCoefficients c)
        => m.KoshienAppearances >= c.FreeKoshienThreshold || m.Fame >= c.FreeFameThreshold;

    /// <summary>残留ロジスティックの正規化済み入力 z（信頼度が中点より上なら正）。判定と匂わせ（<see cref="TransferHint"/>）の共通の物差し。</summary>
    public static double RetainZ(double trust, CareerCoefficients c)
        => (trust - c.RetainTrustThreshold) / c.RetainTrustSpread;

    /// <summary>
    /// フリー監督に並べる候補校の数（issue #869）。名声が高いほど声がかかる学校が増える:
    /// clamp(下限, 上限, 下限 + floor((名声 − 基準) / 刻み))。
    /// </summary>
    public static int OfferCandidateCount(double fame, CareerCoefficients c)
    {
        var steps = c.FreeAgentOfferFameStep > 0
            ? (int)Math.Floor((fame - c.FreeAgentOfferFameBase) / c.FreeAgentOfferFameStep)
            : 0;
        var upper = Math.Max(c.FreeAgentOfferCount, c.FreeAgentOfferMaxCount);
        return Math.Clamp(c.FreeAgentOfferCount + steps, c.FreeAgentOfferCount, upper);
    }

    /// <summary>
    /// 転任判定の選択を確定したときの監督メタの更新（issue #777）。<paramref name="transferred"/>=false は残留。
    /// 教員への就任の誘い（<see cref="TransferEventKind.TeacherInvited"/>）は、受けたときだけ教員身分を離れてフリーになる。
    /// 断ったら教員のまま＝辞令の転任は今までどおり起きうる（2027-01-01 オーナー決定・issue #3630。それまでは残ってもフリーになった）。
    /// 強制転任は教員のまま。転任したときは <see cref="ApplyTransfer"/> も当てる。
    /// </summary>
    public static void ApplyDecision(Manager m, TransferEventKind kind, bool transferred, CareerCoefficients c)
    {
        if (kind == TransferEventKind.TeacherInvited)
        {
            if (transferred) m.Status = ManagerStatus.Free;
            else m.FreeInviteDeclined = true;
        }
        if (transferred) ApplyTransfer(m, c);
    }

    /// <summary>
    /// 転任に伴う監督メタの更新（設計書04 §1.3「監督能力と名声は持ち越し」）。信頼度は転任でリセットし、
    /// 在任年数も新しい学校での0に戻す（最低在任年数の下限はここから再カウント）。
    /// 部費は <see cref="CareerCoefficients.TransferFundsCarryOverRatio"/> だけ持ち越し、残りは前の学校に残る
    /// （issue #1082）。
    /// </summary>
    public static void ApplyTransfer(Manager m, CareerCoefficients c)
    {
        m.Trust = c.TrustReset;
        m.YearsAtSchool = 0;
        m.Funds *= c.TransferFundsCarryOverRatio;
    }

    /// <summary>
    /// 実在校から<paramref name="count"/>件の候補を選ぶ。<paramref name="samePrefectureOnly"/>=true なら
    /// 同一県内だけ（教員の強制転任＝都道府県教育委員会の異動は県境を越えない）、false なら県外だけ
    /// （フリー監督のオファー＝教員身分を離れた全国区の存在）。強さは正規分布サンプルに最も近い校を拾う
    /// （乱数は<paramref name="rng"/>だけを消費・決定論）。
    /// </summary>
    private static IReadOnlyList<TransferCandidate> PickCandidates(
        NationState nation, int prefectureId, bool samePrefectureOnly, double targetStrength, double spread,
        int count, IRandomSource rng)
    {
        var pool = new List<School>();
        foreach (var s in nation.Schools)
            if ((s.PrefectureId == prefectureId) == samePrefectureOnly) pool.Add(s);
        if (pool.Count == 0) return Array.Empty<TransferCandidate>();

        var picked = new List<TransferCandidate>(count);
        var used = new HashSet<int>();
        for (var i = 0; i < count && picked.Count < pool.Count; i++)
        {
            var target = rng.NextGaussian(targetStrength, spread);
            School? best = null;
            var bestDiff = double.MaxValue;
            foreach (var s in pool)
            {
                if (used.Contains(s.Id)) continue;
                var diff = Math.Abs(s.Strength - target);
                if (diff < bestDiff) { bestDiff = diff; best = s; }
            }
            if (best == null) break;
            used.Add(best.Id);
            picked.Add(new TransferCandidate(best.Id, best.Name, best.PrefectureId, best.DistrictId, best.Strength, best.Fame));
        }
        return picked;
    }
}
