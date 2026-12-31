using System.Collections.Generic;

namespace KokoSim.Engine.Career;

/// <summary>
/// 次の週に出す「大敗からの学び」の中身（issue #3571）。試合が終わった時に文まで作って控える＝
/// 試合の記録（重い）はセーブに積まない。文は <see cref="Season.BlowoutReview"/> が試合の記録から作ったもの。
/// </summary>
public sealed record BigLossStory
{
    public CoachingArea Area { get; init; }
    /// <summary>どの試合か（「選手権神奈川大会3回戦、湘南学院高校に2−11」）。</summary>
    public string Game { get; init; } = "";
    public string Fact1 { get; init; } = "";
    /// <summary>言えることが無ければ空＝会話のその行が消える。</summary>
    public string Fact2 { get; init; } = "";
    public string Voice { get; init; } = "";
}

/// <summary>今年度に監督の能力が動いたイベント1件（年度のまとめで、上がった能力の横に出す）。</summary>
public sealed record ManagerYearMark(ManagerGrowthEventType Type, ManagerSkillChange Moved);

/// <summary>
/// 監督の1年の記録（issue #3571）。年度の始めの値と、その年に起きたイベント。年度末のまとめで使い切る。
/// </summary>
public sealed class ManagerYearLog
{
    /// <summary>年度の始めの値（打撃・投手・守備・采配・育成眼・名声）。null＝まだ控えていない。</summary>
    public double[]? Start { get; set; }
    public List<ManagerYearMark> Marks { get; set; } = new();
    /// <summary>次の週に出す大敗の話。無ければ null。</summary>
    public BigLossStory? PendingBigLoss { get; set; }

    /// <summary>いまの値を、年度の始めとして控える形で返す（並びは <see cref="Start"/>）。</summary>
    public static double[] Snapshot(Manager m)
        => new[] { m.CoachingBatting, m.CoachingPitching, m.CoachingDefense, m.TacticalSense, m.TalentEye, m.Fame };
}
