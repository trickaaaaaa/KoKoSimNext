using KokoSim.Engine.Match.Pitching;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 試合1つぶんの弾道表の先読み（<see cref="TrajectoryFeatureTable.PrewarmStepsForMatch"/>・issue #2040）の検証。
/// ブラウザ版は起動時に21枚を作らず、最初の試合の前にその試合の空気密度で要る分だけを作る。
/// 作る表の鍵・中身は <see cref="TrajectoryFeatureTable.Prewarm"/> と同じで、試合が引く表より多くも少なくもないこと。
/// 表のキャッシュはプロセス共通なので、テストごとに別の抗力係数（＝別の鍵）を使って互いに干渉させない。
/// </summary>
public sealed class TrajectoryTablePrewarmForMatchTests
{
    private static readonly MoundGeometry Mound = new();
    private static readonly double[] Tilts = { 0, 30, 60, 90, 120, 150, 180 };

    private static Aerodynamics Unique(double drag, double density = TrajectoryFeatureTable.DensityAnchor)
        => new() { DragCoefficient = drag, AirDensity = density };

    // base の鍵を作る（密度だけ節点へ差し替えた同じ空力）。
    private static Aerodynamics NodeOf(Aerodynamics baseAero, int k)
        => baseAero with { AirDensity = TrajectoryFeatureTable.DensityAnchor + k * TrajectoryFeatureTable.DensityNodeStep };

    private static string BuiltPattern(Aerodynamics baseAero)
    {
        var sb = new System.Text.StringBuilder();
        for (var k = -3; k <= 3; k++)
            foreach (var t in Tilts)
                sb.Append(TrajectoryFeatureTable.IsBuilt(NodeOf(baseAero, k), Mound, t) ? '1' : '0');
        return sb.ToString();
    }

    [Fact]
    public void BetweenNodes_BuildsTwoNodesBySevenTilts_SameTablesAsPrewarm()
    {
        const double density = 1.19;   // 夏の試合（1.175 と 1.225 の間）
        var viaMatch = Unique(0.3501, density);
        var viaPrewarm = Unique(0.3502, density);

        var steps = TrajectoryFeatureTable.PrewarmStepsForMatch(viaMatch, Mound);
        Assert.Equal(14, steps.Count);
        foreach (var s in steps) s();
        TrajectoryFeatureTable.Prewarm(viaPrewarm, Mound, density, density);

        Assert.Equal(BuiltPattern(viaPrewarm), BuiltPattern(viaMatch));
        Assert.Equal(14, BuiltPattern(viaMatch).Count(c => c == '1'));
    }

    [Fact]
    public void OnNode_BuildsOneNodeBySevenTilts_SameTablesAsPrewarm()
    {
        var viaMatch = Unique(0.3503);   // 天候なし（密度ちょうど節点）
        var viaPrewarm = Unique(0.3504);

        var steps = TrajectoryFeatureTable.PrewarmStepsForMatch(viaMatch, Mound);
        Assert.Equal(7, steps.Count);
        foreach (var s in steps) s();
        TrajectoryFeatureTable.Prewarm(viaPrewarm, Mound, viaPrewarm.AirDensity, viaPrewarm.AirDensity);

        Assert.Equal(BuiltPattern(viaPrewarm), BuiltPattern(viaMatch));
        Assert.Equal(7, BuiltPattern(viaMatch).Count(c => c == '1'));
    }

    [Fact]
    public void MatchLookup_AfterSteps_BuildsNothingMore_AndMatchesFreshBuild()
    {
        const double density = 1.2;
        var aero = Unique(0.3505, density);
        foreach (var s in TrajectoryFeatureTable.PrewarmStepsForMatch(aero, Mound)) s();
        var before = BuiltPattern(aero);

        // 回転軸が節点の間（45°）・節点ちょうど（90°）・負の軸（-45°）のどれで引いても、先読みした表だけで足りる。
        var f = TrajectoryFeatureTable.LookupFeatures(aero, Mound, 45.0, 145.0, 2200.0);
        TrajectoryFeatureTable.LookupFeatures(aero, Mound, 90.0, 130.0, 1800.0);
        TrajectoryFeatureTable.LookupFeatures(aero, Mound, -45.0, 120.0, 2500.0);
        Assert.Equal(before, BuiltPattern(aero));

        // 中身は表を直接作ったものと同じ（密度の直線補間・回転軸の補間は引く側の仕事で、先読みは表を作るだけ）。
        var lo = TrajectoryFeatureTable.Build(NodeOf(aero, 0), Mound, tiltDeg: 30.0,
            rpmMin: 0.0, rpmMax: TrajectoryFeatureTable.CachedRpmMax, rpmStep: TrajectoryFeatureTable.CachedRpmStep);
        var built = TrajectoryFeatureTable.GetOrBuild(NodeOf(aero, 0), Mound, 30.0);
        var a = lo.Lookup(145.0, 2200.0);
        var b = built.Lookup(145.0, 2200.0);
        Assert.Equal(a.InducedVerticalBreakM, b.InducedVerticalBreakM);
        Assert.Equal(a.InducedHorizontalBreakM, b.InducedHorizontalBreakM);
        Assert.Equal(a.FlightTimeSeconds, b.FlightTimeSeconds);
        Assert.True(f.FlightTimeSeconds > 0.0);
    }

    [Fact]
    public void SkipBuilt_ReturnsOnlyMissingTables()
    {
        var aero = Unique(0.3506, 1.19);
        Assert.Equal(14, TrajectoryFeatureTable.PrewarmStepsForMatch(aero, Mound, skipBuilt: true).Count);
        var steps = TrajectoryFeatureTable.PrewarmStepsForMatch(aero, Mound);
        for (var i = 0; i < 3; i++) steps[i]();   // 3枚だけ作る
        Assert.Equal(11, TrajectoryFeatureTable.PrewarmStepsForMatch(aero, Mound, skipBuilt: true).Count);
        foreach (var s in steps) s();
        Assert.Empty(TrajectoryFeatureTable.PrewarmStepsForMatch(aero, Mound, skipBuilt: true));
    }

    [Fact]
    public void PrewarmSteps_ForYearRange_StillCoversAllNodes()
    {
        // 既存の起動時の入口（Windows/Editor の Prewarm）は変えない＝密度の範囲 [1.18, 1.25] で 3 節点×7＝21枚。
        var aero = Unique(0.3507);
        Assert.Equal(21, TrajectoryFeatureTable.PrewarmSteps(aero, Mound, 1.18, 1.25).Count);
    }
}
