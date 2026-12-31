using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;

namespace KokoSim.Engine.Career;

/// <summary>
/// 1シーズンぶんの監督メタ更新（設計書04 §1.1 自然増＋§1.1b 節目イベント）を1つのシームに束ねる。
/// <see cref="CareerEngine.Run"/> の年内処理（<see cref="CareerEngine.ApplyResults"/>＋通算年数/甲子園回数の加算＋
/// <see cref="ManagerGrowthEvents.Yearly"/>）と<b>同じ順序・同じ効果</b>で1年ぶんだけ適用する純関数。
/// これにより「バランスCLI/テストの年次ループ」と「Unity実プレイの年度替わり」が同じ成長曲線を共有する
/// （成長ロジックの二重実装を避ける・不変条件#3 エンジン純度＝Unity非依存）。
/// </summary>
public static class ManagerSeasonUpdate
{
    /// <summary>
    /// 監督にこのシーズンの結果を適用する。<paramref name="milestoneRng"/> は本編の乱数列を乱さないよう
    /// 必ず Fork した独立ストリームを渡すこと（不変条件#2 決定論・設計書04 §1.1b）。戻り値は発火した節目イベント。
    /// </summary>
    /// <param name="reachedKoshien">このシーズンに甲子園（夏＝県予選優勝）へ到達したか。</param>
    /// <param name="nationalChampion">このシーズンに全国優勝したか（夏の甲子園で優勝した年は true）。</param>
    /// <param name="wins">このシーズンの公式戦勝数。</param>
    /// <param name="upsetFameGain">金星の名声上昇（issue #170・0以上）。未算出時は 0（順当扱い＝二重計上なし）。</param>
    /// <param name="upsetFameLoss">取りこぼしの名声低下（issue #170/#868・0以下）。上昇と別枠で引く。</param>
    /// <param name="contracts">
    /// 年契約の実効値（設計書04 §1.4a）。null なら従来どおりスカウト費を固定で引く＝1ビット一致。
    /// </param>
    /// <param name="nationalStageWins">
    /// <paramref name="wins"/> のうち甲子園・センバツの勝ち（大会報奨の単価が高い・issue #1469）。
    /// </param>
    /// <param name="draftFameGain">教え子のプロ入りの名声（<see cref="CareerEngine.DraftFameGain"/>・issue #1270 D1）。</param>
    /// <param name="hasProProtege">
    /// プロ入りした教え子が名鑑に1人以上いるか（<see cref="ManagerGrowthEvents.Yearly"/>・issue #1615）。
    /// 既定 true＝名鑑を持たないキャリアシム（<see cref="CareerEngine.Run"/>）は常に「いる」扱い。
    /// </param>
    /// <param name="hadBlowoutLoss">その年に大差負けがあったか（大敗からの学びの条件・issue #1483）。null＝得点差を持たない呼び出しは未勝利の年とみなす。</param>
    /// <param name="facedPowerhouse">その年に強さティア S/A の学校と戦ったか（名将との練習試合の条件・issue #1483）。既定 true＝キャリアシムは常に対戦あり。</param>
    /// <param name="attendSeminar">講習会に参加するか（issue #1483）。既定 true＝キャリアシムは参加固定。実ゲームは冬にその場で適用するので false。</param>
    /// <param name="campSkips">この年度に見送った合宿（issue #1482）。見送った合宿の費用は引かない。既定＝どちらも行う。</param>
    /// <param name="campCosts">会話で見せて決まった合宿費（issue #2294）。既定＝決まっていない＝総括の時点の収入から引く。</param>
    /// <param name="fitContracts">年契約の年額が部費に収まらないとき、年額の予算[万円]を受けて払えない契約を切り、切ったあとの実効値を返す（issue #2482）。null＝切らない。</param>
    /// <param name="springWins"><paramref name="wins"/> のうち春季大会の勝ち（名声だけ割り引く・issue #1820）。</param>
    public static IReadOnlyList<ManagerGrowthNotice> Apply(
        Manager m, bool reachedKoshien, bool nationalChampion, int wins,
        IRandomSource milestoneRng,
        CareerCoefficients? careerCoeff = null,
        ManagerGrowthCoefficients? growthCoeff = null,
        double upsetFameGain = 0,
        double upsetFameLoss = 0,
        ContractEffects? contracts = null,
        int nationalStageWins = 0,
        double draftFameGain = 0,
        bool hasProProtege = true,
        Season.CampSkips campSkips = default,
        bool? hadBlowoutLoss = null,
        bool facedPowerhouse = true,
        bool attendSeminar = true,
        Season.CampCosts campCosts = default,
        Func<double, ContractEffects>? fitContracts = null,
        int springWins = 0,
        Action<YearSettlement>? settled = null,
        Action<ManagerSkillChange>? mentored = null)
    {
        var c = careerCoeff ?? new CareerCoefficients();
        var mg = growthCoeff ?? new ManagerGrowthCoefficients();

        // 自然増（指導力・采配・育成眼・名声・信頼度・資金）。
        CareerEngine.ApplyResults(m, reachedKoshien, nationalChampion, wins, upsetFameGain, upsetFameLoss, c, contracts,
            nationalStageWins, draftFameGain, campSkips, campCosts, fitContracts, springWins, settled);
        m.CareerYears++;
        m.YearsAtSchool++;
        if (reachedKoshien) m.KoshienAppearances++;
        // マネージャー（NPC）も進級（issue #1430）。3年の夏の入れ替えは別経路（TeamManagerLifecycle.Succeed）。
        TeamManagerLifecycle.AdvanceGrade(m);

        // 名伯楽が付いている年は、自然増に全分野の上乗せ（issue #1679）。残りが尽きた年は別れの通知を先頭に置く。
        var farewell = false;
        var coached = ManagerSkillChange.Measure(m, () => farewell = ManagerGrowthEvents.ApplyMentorYear(m, mg));
        if (coached != default) mentored?.Invoke(coached);

        // 節目イベント（甲子園経験・大敗の学び・講習会・OB訪問等）。独立ストリームで既存の乱数列を乱さない。
        var yearly = ManagerGrowthEvents.Yearly(m, reachedKoshien, wins, milestoneRng, mg, hasProProtege,
            hadBlowoutLoss, facedPowerhouse, attendSeminar);
        if (!farewell) return yearly;

        var all = new List<ManagerGrowthNotice>(yearly.Count + 1)
        {
            new(ManagerGrowthEventType.MentorFarewell, mg.MentorAnnualBoost) { Moved = coached },
        };
        all.AddRange(yearly);
        return all;
    }
}
