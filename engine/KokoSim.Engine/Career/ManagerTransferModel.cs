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
    /// <summary>フリー: 3年契約を続けられる切れ目で、他校からもオファーが届いた（今の学校で次の3年も選べる・issue #3638）。</summary>
    FreeAgentOffer,
    /// <summary>フリー: 3年契約が切れた。今の学校には残れず、今より弱い学校の誘いから選ぶ（issue #3638）。</summary>
    ContractEnded,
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
    /// <param name="currentStrength">今の学校の、画面に出す総合（契約が切れたとき、これより弱い学校だけを並べる）。</param>
    /// <param name="shownStrength">
    /// 相手校の、画面に出す総合。全国の学校の強さ（<see cref="School.Strength"/>）は夏のチームの値で、3年生が引退した3月の総合とは
    /// 平均で9ほど違うので、選ぶ画面に出る値で比べる。null なら <see cref="School.Strength"/>。
    /// </param>
    public static TransferResult Evaluate(
        Manager manager, int currentPrefectureId, NationState nation, IRandomSource rng, CareerCoefficients c,
        double currentStrength = double.PositiveInfinity, Func<School, double>? shownStrength = null)
    {
        if (manager.Status == ManagerStatus.Teacher)
        {
            // フリー化資格（設計書04 §1.3）。このタイミングで教員身分を離れる＝以降は県境の制約を受けない。
            // 実績のある教員には、ほかの県の学校から監督就任の誘いが来る（issue #3630・2027-01-01 オーナー決定）。受ければ教員を離れてフリーになり、
            // 断れば教員のまま。初めての誘いは必ず来る。一度断った後は、フリーの監督への誘いと同じ割合で時々来て、来ない年は下の転任の判定へ進む。
            if (IsInvitable(manager, c) && (!manager.FreeInviteDeclined || rng.NextDouble() < c.FreeAgentOfferChance))
            {
                var candidates = PickOffers(nation, currentPrefectureId, currentStrength, shownStrength, manager.Fame, rng, c);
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

        // フリー監督: 教員身分を離れた全国区の存在＝県境の制約を受けない。動くのは3年契約の切れ目だけで、
        // 途中の年は何も起きない（途中で移れると、目標に届かなそうな年に逃げられてしまう・issue #3638）。
        if (manager.Contract is not { Finished: true } contract) return TransferResult.Stayed;
        if (ManagerContracts.Kept(contract, c))
        {
            var candidates = PickOffers(nation, currentPrefectureId, currentStrength, shownStrength, manager.Fame, rng, c);
            return new TransferResult(TransferEventKind.FreeAgentOffer, candidates, CanStay: true);
        }
        // 契約が切れた: 名声が下がった後の評判で、今より弱い学校からだけ声がかかる。
        var weaker = PickWeaker(nation, currentPrefectureId, currentStrength, shownStrength ?? (x => x.Strength),
            OfferCandidateCount(FameAfterContractEnded(manager.Fame, c), c), rng, c);
        return new TransferResult(TransferEventKind.ContractEnded, weaker, CanStay: false);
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
    /// <param name="contract">選んだ学校（残るなら今の学校）と結ぶ3年契約。フリー監督のときだけ使う（issue #3638）。</param>
    public static void ApplyDecision(Manager m, TransferEventKind kind, bool transferred, CareerCoefficients c,
        ManagerContract? contract = null)
    {
        if (kind == TransferEventKind.ContractEnded) m.Fame = FameAfterContractEnded(m.Fame, c);
        if (kind == TransferEventKind.TeacherInvited)
        {
            if (transferred) m.Status = ManagerStatus.Free;
            else m.FreeInviteDeclined = true;
        }
        if (transferred) ApplyTransfer(m, c);
        m.Contract = m.Status == ManagerStatus.Free ? contract : null;
    }

    /// <summary>契約が切れた後の名声。</summary>
    public static double FameAfterContractEnded(double fame, CareerCoefficients c) => Math.Max(0.0, fame - c.ContractEndedFameLoss);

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

    /// <summary>
    /// 就任の誘いをくれる県外の学校を選ぶ（issue #3645・オーナー決定 2027-01-02）。今の学校と同じくらいの所を中心に、名声が高いほど強い学校が混ざる。
    /// 強さは、選ぶ画面に出る総合で比べる。以前は今の学校も実績も見ずに「夏の強さ48±10」から選んでいて、今より強い学校がある誘いは全体の7%しか無かった。
    /// </summary>
    private static IReadOnlyList<TransferCandidate> PickOffers(NationState nation, int prefectureId, double current,
        Func<School, double>? shownStrength, double fame, IRandomSource rng, CareerCoefficients c)
    {
        var count = OfferCandidateCount(fame, c);
        // 今の学校の総合が渡されない呼び出し（統計の道具・古いテスト）は、フリー監督の目安の強さを中心にする
        var center = double.IsPositiveInfinity(current) ? c.FreeChoiceSchoolStrength
            : current + c.FreeAgentOfferStrengthOffset + c.FreeAgentOfferStrengthPerFame * Math.Max(0.0, fame - c.FreeFameThreshold);
        var drawn = DrawSchools(nation, prefectureId, shownStrength ?? (x => x.Strength), Math.Max(count, c.FreeAgentOfferPool), rng);
        return PickNear(drawn, center, c.FreeAgentOfferSpread, count, rng);
    }

    /// <summary>県外の学校をくじで引き、選ぶ画面に出る総合を調べる（弱い順）。全校を調べると名簿を作る手間が重いので、数を決めて引く。</summary>
    private static List<(School School, double Shown)> DrawSchools(NationState nation, int prefectureId, Func<School, double> shown, int draws, IRandomSource rng)
    {
        var pool = new List<School>();
        foreach (var s in nation.Schools) if (s.PrefectureId != prefectureId) pool.Add(s);
        var drawn = new List<(School School, double Shown)>();
        for (var n = draws; n > 0 && pool.Count > 0; n--)
        {
            var i = rng.NextInt(0, pool.Count);
            drawn.Add((pool[i], shown(pool[i])));
            pool[i] = pool[^1];
            pool.RemoveAt(pool.Count - 1);
        }
        drawn.Sort((a, b) => a.Shown != b.Shown ? a.Shown.CompareTo(b.Shown) : a.School.Id.CompareTo(b.School.Id));
        return drawn;
    }

    /// <summary>引いた学校から、<paramref name="center"/> を中心に散らした強さへ近い順に <paramref name="count"/> 校を並べる。</summary>
    private static IReadOnlyList<TransferCandidate> PickNear(List<(School School, double Shown)> drawn, double center, double spread, int count, IRandomSource rng)
    {
        var picked = new List<TransferCandidate>(count);
        while (picked.Count < count && drawn.Count > 0)
        {
            var target = rng.NextGaussian(center, spread);
            var best = 0;
            for (var i = 1; i < drawn.Count; i++)
                if (Math.Abs(drawn[i].Shown - target) < Math.Abs(drawn[best].Shown - target)) best = i;
            var s = drawn[best].School;
            drawn.RemoveAt(best);
            picked.Add(new TransferCandidate(s.Id, s.Name, s.PrefectureId, s.DistrictId, s.Strength, s.Fame));
        }
        return picked;
    }

    /// <summary>
    /// 契約が切れた後に声がかかる、今より弱い県外の学校を選ぶ。くじで <see cref="CareerCoefficients.ContractEndedPool"/> 校を引いて画面に出す総合を調べ、
    /// 今の学校より <see cref="CareerCoefficients.ContractEndedStrengthGap"/> 弱い所を中心に並べる（差がその半分に足りない学校は並べない）。
    /// 引いた中に弱い学校が無いとき（今の学校が全国でいちばん弱いくらいのとき）は、いちばん弱い学校を並べる＝行き先は必ずある。
    /// </summary>
    private static IReadOnlyList<TransferCandidate> PickWeaker(NationState nation, int prefectureId, double current,
        Func<School, double> shown, int count, IRandomSource rng, CareerCoefficients c)
    {
        var drawn = DrawSchools(nation, prefectureId, shown, Math.Max(count, c.ContractEndedPool), rng);
        var limit = current - c.ContractEndedStrengthGap / 2.0;
        var weaker = drawn.FindAll(x => x.Shown < limit);
        if (weaker.Count == 0) weaker = drawn.GetRange(0, Math.Min(count, drawn.Count));
        return PickNear(weaker, current - c.ContractEndedStrengthGap, c.ContractEndedStrengthSpread, count, rng);
    }
}
