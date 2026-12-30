using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;

namespace KokoSim.Engine.Season;

/// <summary>
/// 実戦成長ループ（設計書02 §5.3a, Q8・2026-07-20）。
/// 精神力(Mental)・走塁判断(Baserunning)・捕手リード(Lead)は「公式戦/練習試合の出場でのみ成長」する。
/// 詳細試合の <see cref="GameResult"/> ボックススコア（SourceId=DevelopingPlayer.Id）と自校ロスターを
/// 突き合わせ、出場者へ経験値を付与する。乱数を一切使わない決定論処理（不変条件#2）で、
/// 必要exp曲線（100×level_up_growth^v）・成長段階係数（GrowthType×時期）・隠しcapは練習成長（DevelopmentModel）と同じ流儀。
/// </summary>
public static class MatchGrowthModel
{
    /// <summary>
    /// 1試合ぶんの実戦成長を適用する。<paramref name="managerIsAway"/>=true なら detail の Away 側が自校。
    /// 出場の定義: 打撃ラインで打席1以上（打席に立たなかった守備要員は対象外）、
    /// または投手ラインで打者1人以上と対戦。捕手リードは実際に守った位置（<see cref="BattingLine.Positions"/>）に
    /// 捕手が入っている選手のみ伸びる（<see cref="BattingLine.Position"/> は表示専用で、途中出場は仮の位置・issue #3001）。
    /// <para>精神力だけは大会の格（<paramref name="kind"/>・null＝練習試合）で量が増える（issue #3447）。出番の長さでは変えない
    /// （代打の1打席でもフル出場と同じ・オーナー決定 2026-12-30）。</para>
    /// </summary>
    public static void Apply(
        GameResult detail, bool managerIsAway, IReadOnlyList<DevelopingPlayer> roster, TournamentKind? kind,
        int week, SeasonCalendar calendar, GrowthStageTable stages, TrainingCoefficients c)
    {
        var batting = managerIsAway ? detail.AwayBatting : detail.HomeBatting;
        var pitching = managerIsAway ? detail.AwayPitching : detail.HomePitching;

        var byId = new Dictionary<int, DevelopingPlayer>(roster.Count);
        foreach (var dp in roster) byId[dp.Id] = dp;

        var grown = new HashSet<int>(); // 打撃/投手ライン両方に載る選手（無DHの投手等）の二重付与防止

        foreach (var line in batting)
        {
            if (line.SourceId is not { } id || line.PlateAppearances <= 0) continue;
            if (!byId.TryGetValue(id, out var dp) || !grown.Add(id)) continue;
            var stage = StageWithCaptain(dp, stages, calendar, week, c);
            GrowMentalAndBaserunning(dp, stage, kind, c);
            if (line.Positions.Contains(FieldPosition.Catcher)) GrowLead(dp, stage, c);
            ApplyBattingExperience(dp, 1.0, stage, c);
        }

        foreach (var line in pitching)
        {
            if (line.SourceId is not { } id || line.BattersFaced <= 0) continue;
            if (!byId.TryGetValue(id, out var dp) || !grown.Add(id)) continue;
            var stage = StageWithCaptain(dp, stages, calendar, week, c);
            GrowMentalAndBaserunning(dp, stage, kind, c);
        }
    }

    /// <summary>
    /// 打席に立った実戦経験を、実戦で伸びる打撃の能力へ入れる入口（設計書03 §3.1・issue #2067）。
    /// <paramref name="appearances"/> は出場の回数に換算した量で、公式戦・練習試合で打席に立った1試合＝1.0
    /// （<see cref="Apply"/>）、シート打撃は練習時間から <see cref="ScrimmageBattingAppearances"/> で換算した量
    /// （練習試合の出場の3割・2026-12-05 オーナー決定）。<paramref name="stageCoef"/> は成長段階係数。
    /// <para>入る先は定義表で実戦経験の伸び方（<see cref="Players.HiddenTraitDefinition.Experience"/>）を持つ行＝積極性（#2046）。
    /// 緩急への強さ（#2047）・変化球対応（#2048）も行を足せばここから伸びる。精神力・走塁判断・捕手リードは「試合に出たこと」で伸びる能力
    /// （設計書02 §5.3a・Q8）なので、ここには入れない（シート打撃で伸ばさない）。</para>
    /// </summary>
    internal static void ApplyBattingExperience(DevelopingPlayer dp, double appearances, double stageCoef, TrainingCoefficients c)
    {
        if (appearances <= 0.0 || stageCoef <= 0.0) return;
        foreach (var d in Players.HiddenTraitCatalog.All)
        {
            if (d.Experience is not { } g) continue;
            DevelopmentModel.AddHiddenTraitExp(dp, d, appearances * stageCoef * g.ExpPerAppearance(c), _ => 0.0, g.Max(c), c);
        }
    }

    /// <summary>
    /// シート打撃の練習時間を、実戦の出場の回数へ換算する（設計書03 §3.1・issue #2067）。基準の週の時間をまるごとシート打撃に
    /// 充てた週が、練習試合1試合の出場の <see cref="TrainingCoefficients.ScrimmageBattingPracticeWeight"/>（0.3）倍。時間に比例する。
    /// </summary>
    public static double ScrimmageBattingAppearances(int minutes, int referenceWeekMinutes, TrainingCoefficients c)
        => minutes <= 0 || referenceWeekMinutes <= 0
            ? 0.0
            : c.ScrimmageBattingPracticeWeight * minutes / referenceWeekMinutes;

    /// <summary>
    /// 試合で守った位置の適性が少し育つ（issue #1636 案A・2026-11-28 オーナー決定）。自校の選手ごとに、就いていた位置で
    /// 取ったアウト数（<see cref="GameResult.HomeFieldingOuts"/>）÷27 × <see cref="TrainingCoefficients.MatchAptitudeExpPerGame"/>
    /// （練習試合は × <see cref="TrainingCoefficients.MatchAptitudePracticeWeight"/>）を、守備の成長段階係数を掛けて
    /// 練習の適性と同じ式（<see cref="DevelopmentModel.ApplyAptitudeExp"/>）で入れる。乱数なし。
    /// </summary>
    public static void ApplyFieldingAptitude(
        GameResult detail, bool managerIsAway, bool isOfficial, IReadOnlyList<DevelopingPlayer> roster,
        int week, SeasonCalendar calendar, GrowthStageTable stages, TrainingCoefficients c)
    {
        if (c.MatchAptitudeExpPerGame <= 0.0) return;
        var weight = isOfficial ? 1.0 : c.MatchAptitudePracticeWeight;
        if (weight <= 0.0) return;
        var byId = new Dictionary<int, DevelopingPlayer>(roster.Count);
        foreach (var dp in roster) byId[dp.Id] = dp;
        foreach (var line in managerIsAway ? detail.AwayFieldingOuts : detail.HomeFieldingOuts)
        {
            if (line.Outs <= 0 || !byId.TryGetValue(line.PlayerId, out var dp)) continue;
            var stage = stages.Coefficient(dp.DefenseGrowthType ?? dp.GrowthType, calendar.StageIndex(dp.Grade, week));
            DevelopmentModel.ApplyAptitudeExp(dp, line.Position,
                c.MatchAptitudeExpPerGame * weight * line.Outs / 27.0 * stage, c);
        }
    }

    /// <summary>成長段階係数。主将に選ばれた本人だけ <see cref="TrainingCoefficients.CaptainMatchGrowthFactor"/> を掛ける（設計書09 §8.1）。</summary>
    private static double StageWithCaptain(DevelopingPlayer dp, GrowthStageTable stages, SeasonCalendar calendar,
        int week, TrainingCoefficients c)
    {
        var stage = stages.Coefficient(dp.GrowthType, calendar.StageIndex(dp.Grade, week));
        return dp.IsCaptain ? stage * c.CaptainMatchGrowthFactor : stage;
    }

    /// <summary>
    /// 成功体験ボーナス（設計書02 §5.3b・issue #1487）。好打→ミート/パワー、好投→制球/キレ/スタミナ、
    /// 好守→守備/捕球/送球精度へ少量のexpを付与する。<paramref name="kind"/> が大会の格（null＝練習試合）で、
    /// 大舞台ほど倍率が大きい。成長段階係数・才能上限・必要exp曲線は練習成長と同じ（ApplyExp 経由）。乱数なし。
    /// </summary>
    public static void ApplySuccess(
        GameResult detail, bool managerIsAway, IReadOnlyList<DevelopingPlayer> roster, TournamentKind? kind,
        int week, SeasonCalendar calendar, GrowthStageTable stages, TrainingCoefficients c)
    {
        var batting = managerIsAway ? detail.AwayBatting : detail.HomeBatting;
        var pitching = managerIsAway ? detail.AwayPitching : detail.HomePitching;
        var fielding = managerIsAway ? detail.AwayFielding : detail.HomeFielding;
        var teamErrors = managerIsAway ? detail.AwayErrors : detail.HomeErrors;
        var stageMult = c.MatchSuccessStageMult(kind);

        var byId = new Dictionary<int, DevelopingPlayer>(roster.Count);
        foreach (var dp in roster) byId[dp.Id] = dp;
        var ownErrors = new Dictionary<int, int>();
        foreach (var f in fielding)
            if (f.SourceId is { } fid) ownErrors[fid] = ownErrors.GetValueOrDefault(fid) + f.Errors;

        double Scale(DevelopingPlayer dp, AbilityKind k) => SuccessScale(dp, k, stages, calendar, week, stageMult);

        foreach (var line in batting)
        {
            if (line.SourceId is not { } id || !byId.TryGetValue(id, out var dp)) continue;
            if (IsGoodBatting(line, c))
            {
                DevelopmentModel.ApplyExp(dp, AbilityKind.Contact, c.MatchSuccessBatExp * Scale(dp, AbilityKind.Contact), c);
                DevelopmentModel.ApplyExp(dp, AbilityKind.Power, c.MatchSuccessBatExp * Scale(dp, AbilityKind.Power), c);
            }
            if (IsGoodFielding(line, ownErrors.GetValueOrDefault(id), teamErrors, c))
            {
                foreach (var k in FieldAbilities)
                    DevelopmentModel.ApplyExp(dp, k, c.MatchSuccessFieldExp * Scale(dp, k), c);
            }
        }

        foreach (var line in pitching)
        {
            if (line.SourceId is not { } id || !byId.TryGetValue(id, out var dp)) continue;
            if (!IsGoodPitching(line, c)) continue;
            foreach (var k in PitchAbilities)
                DevelopmentModel.ApplyExp(dp, k, c.MatchSuccessPitchExp * Scale(dp, k), c);
        }
    }

    private static readonly AbilityKind[] FieldAbilities = { AbilityKind.Fielding, AbilityKind.Catching, AbilityKind.ThrowAccuracy };
    private static readonly AbilityKind[] PitchAbilities = { AbilityKind.Control, AbilityKind.PitchRank, AbilityKind.Stamina };

    /// <summary>成功体験ボーナス1回ぶんの成長段階係数×大会の格倍率。成長タイプは能力の分野別（練習と同じ <see cref="DevelopingPlayer.GrowthTypeFor"/>）。今日のMVPのご褒美（<see cref="MatchMvp"/>）も同じ値を使う。</summary>
    internal static double SuccessScale(DevelopingPlayer dp, AbilityKind k, GrowthStageTable stages, SeasonCalendar calendar, int week, double stageMult)
        => stages.Coefficient(dp.GrowthTypeFor(k), calendar.StageIndex(dp.Grade, week)) * stageMult;

    internal static bool IsGoodBatting(BattingLine l, TrainingCoefficients c)
        => l.Hits >= c.MatchSuccessMinHits || l.Rbi >= c.MatchSuccessMinRbi || l.HomeRuns >= 1;

    internal static bool IsGoodPitching(PitchingLine l, TrainingCoefficients c)
        => (l.Outs >= c.MatchSuccessMinOuts && l.Runs <= c.MatchSuccessMaxRuns)
            || l.StrikeOuts >= c.MatchSuccessMinStrikeOuts;

    /// <summary>守備に就いた野手（投手・DH除く）が無失策で、チームの失策も少ない試合。</summary>
    internal static bool IsGoodFielding(BattingLine l, int ownErrors, int teamErrors, TrainingCoefficients c)
    {
        if (ownErrors > 0 || teamErrors > c.MatchSuccessMaxTeamErrors) return false;
        foreach (var pos in l.Positions)
            if (pos != FieldPosition.DesignatedHitter && pos != FieldPosition.Pitcher) return true;
        return false;
    }

    /// <summary>
    /// 精神力と走塁判断を1試合ぶん伸ばす。精神力には大会の格の倍率（<see cref="TrainingCoefficients.MatchSuccessStageMult"/>＝活躍のボーナスと同じ
    /// 県1.5・地区と神宮2・甲子園3）が掛かる＝勝ち進んだ学校の選手ほど育つ（オーナー決定 2026-12-30・issue #3447 のA案）。走塁判断には掛けない。
    /// </summary>
    private static void GrowMentalAndBaserunning(DevelopingPlayer dp, double stageCoef, TournamentKind? kind, TrainingCoefficients c)
    {
        dp.Mental = GrowScalar(dp.Mental, dp.MentalCap, exp => dp.MentalExp = exp, dp.MentalExp,
            c.MatchMentalExp * c.MatchSuccessStageMult(kind) * stageCoef, c);
        DevelopmentModel.ApplyExp(dp, AbilityKind.Baserunning, c.MatchBaserunningExp * stageCoef, c);
    }

    private static void GrowLead(DevelopingPlayer dp, double stageCoef, TrainingCoefficients c)
        => dp.Lead = GrowScalar(dp.Lead, dp.LeadCap, exp => dp.LeadExp = exp, dp.LeadExp,
            c.MatchLeadExp * stageCoef, c);

    /// <summary>
    /// exp加算→必要exp消費でレベルアップ→cap到達で余剰破棄（DevelopmentModel.ApplyExp のスカラー版）。
    /// 戻り値=更新後の値。exp の書き戻しは setter 経由。
    /// </summary>
    internal static int GrowScalar(int value, int cap, Action<double> setExp, double exp, double delta,
        TrainingCoefficients c)
    {
        if (value >= cap) { setExp(0.0); return value; }
        exp += delta;
        while (value < cap)
        {
            // 必要expは今の物差しのLvで引く（issue #1080）＝伸びの手応えは物差しによらず同じ。
            var required = c.RequiredExp(Players.AbilityScale.Phys(value));
            if (exp < required) break;
            exp -= required;
            value++;
        }
        if (value >= cap) exp = 0.0; // 上限到達時は余剰expを捨てる（練習成長と同じ）
        setExp(exp);
        return value;
    }
}
