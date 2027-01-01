using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// 一塁走者がスタートした球で、二塁カバーへ動いた二遊間の逆を突くとゴロが抜け、二塁寄りは捕られやすい（issue #3628）。
/// 確率の上乗せはなく、位置と勢いから出る。
/// </summary>
public sealed class SecondBaseCoverTests
{
    private static readonly TacticsCoefficients T = new();
    private static readonly FieldingCoefficients F = new();
    private readonly ITestOutputHelper _out;
    public SecondBaseCoverTests(ITestOutputHelper o) => _out = o;

    private static IReadOnlyList<Fielder> Set(bool left) => RunnerAlignment.Adjust(
        BatterSideAlignment.Adjust(new FieldGeometry().StandardAlignment(), left, true, 0, new DefensiveTactics(), T),
        onFirst: true, onSecond: false, outs: 0, new DefensiveTactics(), T);

    private static Fielder Of(IReadOnlyList<Fielder> fs, FieldPosition p) => fs.Single(f => f.Position == p);

    /// <summary>右打者なら二塁手、左打者なら遊撃手だけが動く。ほかの8人は位置も勢いも変わらない。</summary>
    [Theory]
    [InlineData(false, FieldPosition.SecondBase)]
    [InlineData(true, FieldPosition.Shortstop)]
    public void OnlyTheCoverer_IsMovingTowardSecond_AtContact(bool left, FieldPosition coverer)
    {
        Assert.Equal(coverer, SecondBaseCover.CovererFor(left));
        var before = Set(left);
        var after = SecondBaseCover.AtContact(before, left, T, F);
        foreach (var b in before)
        {
            var a = Of(after, b.Position);
            if (b.Position != coverer) { Assert.Same(b, a); continue; }
            Assert.True(SecondBaseCoverDrift.DistanceToSpotM(a.Location) < SecondBaseCoverDrift.DistanceToSpotM(b.Location));
            var toward = a.Drift.X * (SecondBaseCoverDrift.SecondBase.X - a.Location.X) + a.Drift.Z * (SecondBaseCoverDrift.SecondBase.Z - a.Location.Z);
            Assert.True(toward > 0, "二塁へ向かって動いている");
            _out.WriteLine($"{coverer}: 動いた {(a.Location - b.Location).Length:F2}m 速さ {a.Drift.Length:F1}m/s 二塁まであと {SecondBaseCoverDrift.DistanceToSpotM(a.Location):F1}m");
        }
    }

    /// <summary>逆へ3m の打球は止まって切り返すぶん遅れ、二塁寄りへ3m の打球は動いている勢いのまま早く着く。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BallBehindTheCoverer_TakesLonger_AndTowardSecond_IsReachedSooner(bool left)
    {
        var set = Of(Set(left), SecondBaseCover.CovererFor(left));
        var going = Of(SecondBaseCover.AtContact(Set(left), left, T, F), set.Position);
        double dx = SecondBaseCoverDrift.SecondBase.X - set.Location.X, dz = SecondBaseCoverDrift.SecondBase.Z - set.Location.Z;
        var n = Math.Sqrt(dx * dx + dz * dz);
        Vector3D At(double m) => new(set.Location.X + dx / n * m, 0, set.Location.Z + dz / n * m);
        double Reach(Fielder f, double m) => FieldingResolver.FielderReachSeconds(f, At(m), 0.0, 25.0, F);

        _out.WriteLine($"逆へ3m {Reach(set, -3):F2}→{Reach(going, -3):F2}秒 二塁寄りへ4m {Reach(set, 4):F2}→{Reach(going, 4):F2}秒");
        Assert.True(Reach(going, -3) > Reach(set, -3) + 0.5);
        Assert.True(Reach(going, 4) < Reach(set, 4) - 0.1);
        // 届かない距離（表示と判定の余り）も同じ向きに動く
        Assert.True(FieldingResolver.BodyShortfallM(going, At(-3), 25.0, 0.9, F) > FieldingResolver.BodyShortfallM(set, At(-3), 25.0, 0.9, F));
        Assert.True(FieldingResolver.BodyShortfallM(going, At(4), 25.0, 0.9, F) < FieldingResolver.BodyShortfallM(set, At(4), 25.0, 0.9, F));
    }

    /// <summary>届かない距離と到達時間は、動いている野手でも裏表で合う（到達時間ちょうどなら残り0m）。</summary>
    [Fact]
    public void ReachAndShortfall_AgreeForAMovingFielder()
    {
        var going = Of(SecondBaseCover.AtContact(Set(false), false, T, F), FieldPosition.SecondBase);
        foreach (var (x, z) in new[] { (12.0, 30.0), (6.0, 34.0), (2.0, 37.0), (9.0, 40.0), (1.0, 30.0) })
        {
            var to = new Vector3D(x, 0, z);
            var t = FieldingResolver.FielderReachSeconds(going, to, 0.0, 25.0, F);
            Assert.InRange(FieldingResolver.BodyShortfallM(going, to, 25.0, t + 1e-9, F), 0.0, 1e-6);
            Assert.True(FieldingResolver.BodyShortfallM(going, to, 25.0, t - 0.05, F) > 0.01);
        }
    }

    /// <summary>勢いが0なら、止まった状態から走る式と1ビットも変わらない。係数0なら誰も動かない。</summary>
    [Fact]
    public void WithoutDrift_NothingChanges()
    {
        var set = Set(false);
        Assert.Same(set, SecondBaseCover.AtContact(set, false, T with { SecondBaseCoverLeadSeconds = 0 }, F));
        foreach (var d in new[] { 0.0, 0.4, 2.0, 9.0 })
            Assert.Equal(FieldingResolver.RunUpFromSeconds(d, 0.0, 7.2, 7.5), FieldingResolver.RunUpFromSeconds(d, -0.0, 7.2, 7.5));
        Assert.True(FieldingResolver.RunUpFromSeconds(3, -4, 7.2, 7.5) > FieldingResolver.RunUpFromSeconds(3, 0, 7.2, 7.5));
        Assert.True(FieldingResolver.RunUpFromSeconds(3, 4, 7.2, 7.5) < FieldingResolver.RunUpFromSeconds(3, 0, 7.2, 7.5));
    }

    /// <summary>二塁に着いた野手は、そこで止まっている（ベースを通り過ぎない）。</summary>
    [Fact]
    public void Coverer_StopsAtTheBag()
    {
        var going = Of(SecondBaseCover.AtContact(Set(true), true, T with { SecondBaseCoverLeadSeconds = 5 }, F), FieldPosition.Shortstop);
        Assert.Equal(0.0, going.Drift.Length);
        Assert.Equal(SecondBaseCoverDrift.StandoffM, (going.Location - SecondBaseCoverDrift.SecondBase).Length, 6);
        var moving = Of(SecondBaseCover.AtContact(Set(true), true, T, F), FieldPosition.Shortstop);
        Assert.Equal(SecondBaseCoverDrift.StandoffM, (SecondBaseCoverDrift.After(moving, 9).Location - SecondBaseCoverDrift.SecondBase).Length, 6);
    }

    private static IEnumerable<PlayLogEntry> Endruns(int n, double lead, bool sign = true)
    {
        var ctx = new GameContext { CaptureTimelines = true, CapturePitches = true };
        ctx = ctx with { Tactics = ctx.Tactics with { SecondBaseCoverLeadSeconds = lead } };
        for (var i = 0; i < n; i++)
        {
            var rng = new Xoshiro256Random(0x3628UL + (ulong)i * 7919UL);
            var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng.Fork(1)), StrengthTeamFactory.Create(50, "B", rng.Fork(2)), ctx, (ulong)i + 1,
                new ScenarioStart { Inning = 3, OnFirst = true, BatterOrder = 2 });
            for (var k = 0; k < 40 && prog.PlayLog.Count == 0; k++) { if (sign) prog.SetOffensiveSign(true, OffensiveSign.HitAndRun); prog.AdvancePitch(); }
            // 暴投などで走者がもう二塁にいる球は、カバーが要らない（二遊間は動かない）
            if (prog.PlayLog.Count > 0 && prog.PlayLog[0] is { Timeline: not null, BattedClass: not null, BaseFirstBefore: true, BaseSecondBefore: false } e) yield return e;
        }
    }

    /// <summary>守備ビューも同じ動き出し: 打った瞬間の位置から二塁へ流れ、どの区間も人の脚で走れる速さに収まる。</summary>
    [Fact]
    public void FieldView_ShowsTheCovererAlreadyGoing_AtHumanSpeed()
    {
        var plays = 0; var away = 0;
        foreach (var e in Endruns(500, T.SecondBaseCoverLeadSeconds))
        {
            var role = SecondBaseCover.CovererFor(e.BatterBats.EffectiveBats(e.PitcherThrows) == Handedness.Left);
            var legs = e.Timeline!.Moves.Where(m => m.Role == role).OrderBy(m => m.T0).ToList();
            var at = e.Timeline.FielderStarts[role]; plays++;
            Assert.NotEmpty(legs);
            Assert.True(Math.Abs(TimelineBuilder.ContactAt - legs[0].T0) < 1e-6, $"最初の区間が打った瞬間でない: {e.Timeline.Result} 球{e.Pitches} " + string.Join(" / ", legs.Select(m => $"{m.Task} {m.T0:F2}→{m.T1:F2} ({m.To.X:F1},{m.To.Z:F1})")));
            Assert.True(Math.Sqrt(Math.Pow(legs[0].To.X, 2) + Math.Pow(legs[0].To.Z - SecondBaseCoverDrift.SecondBase.Z, 2))
                        < Math.Sqrt(at.X * at.X + Math.Pow(at.Z - SecondBaseCoverDrift.SecondBase.Z, 2)), "最初は二塁へ流れる");
            var t = legs[0].T0;
            foreach (var m in legs)
            {
                var d = Math.Sqrt(Math.Pow(m.To.X - at.X, 2) + Math.Pow(m.To.Z - at.Z, 2));
                Assert.True(m.T0 >= t - 1e-6, $"区間が重なっている: {e.Result} {m.T0:F2} < {t:F2}");
                if (d > 1.0) Assert.True(d / (m.T1 - m.T0) <= 8.3, $"{role} が {d / (m.T1 - m.T0):F1}m/s: {e.Timeline.Result} {m.Task} {m.T0:F2}→{m.T1:F2} {d:F1}m");
                at = m.To; t = m.T1;
            }
            if (legs.Count > 1 && legs[1].Profile == MoveProfile.RunOut) away++;
        }
        _out.WriteLine($"打球 {plays}・踏ん張る動き {away}");
        Assert.True(plays > 250 && away > 40);
    }

    /// <summary>走者が走らない球の結果は、動き出しの係数を変えても1つも変わらない。同じ種なら同じ結果。</summary>
    [Fact]
    public void WithoutASteal_OrASign_TheResultNeverChanges()
    {
        static string Key(PlayLogEntry e) => $"{e.Result}|{e.FieldedBy}|{e.BattedBearingDeg:F6}|{e.RunsScored}";
        Assert.Equal(Endruns(120, 0.0, sign: false).Select(Key), Endruns(120, T.SecondBaseCoverLeadSeconds, sign: false).Select(Key));
        Assert.Equal(Endruns(120, T.SecondBaseCoverLeadSeconds).Select(Key), Endruns(120, T.SecondBaseCoverLeadSeconds).Select(Key));
        Assert.NotEqual(Endruns(300, 0.0).Select(Key), Endruns(300, T.SecondBaseCoverLeadSeconds).Select(Key));
    }

    /// <summary>撮影と確認に使う場面: 右打者のエンドランで、二塁手の逆を突いたゴロがライト前へ抜ける。動き出さなければ、同じ打球が二塁ゴロ。</summary>
    [Fact]
    public void Lab_TheSameGrounder_GoesThroughOnlyBecauseTheSecondBasemanLeft()
    {
        Assert.True(KokoSim.Config.DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet("endrun-hole-lab", out var def));
        PlayLogEntry Play(double lead)
        {
            var ctx = new GameContext { CaptureTimelines = true };
            ctx = ctx with { Tactics = ctx.Tactics with { SecondBaseCoverLeadSeconds = lead } };
            var b = ScenarioBuilder.Build(def, ctx, 1UL);
            var prog = new MatchProgression(b.Away, b.Home, b.Ctx, b.Seed, b.Start);
            for (var i = 0; i < 40 && prog.PlayLog.Count == 0; i++) { prog.SetOffensiveSign(true, OffensiveSign.HitAndRun); prog.AdvancePitch(); }
            return prog.PlayLog[0];
        }
        var hit = Play(T.SecondBaseCoverLeadSeconds);
        var stay = Play(0.0);
        Assert.Equal(hit.BattedBearingDeg, stay.BattedBearingDeg);
        Assert.Equal(KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Single, hit.Result);
        Assert.Equal(FieldPosition.RightField, hit.FieldedBy);
        Assert.Equal(FieldPosition.SecondBase, stay.FieldedBy);
    }

    /// <summary>二盗の送球を受けるのも同じ野手: 右打者なら二塁手、左打者なら遊撃手。</summary>
    [Fact]
    public void StealOfSecond_IsTakenByTheSameFielder()
    {
        var seen = new HashSet<FieldPosition>();
        for (var i = 0; i < 24; i++)
        {
            var rng = new Xoshiro256Random(0x57EAUL + (ulong)i * 7919UL);
            var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng.Fork(1)), StrengthTeamFactory.Create(50, "B", rng.Fork(2)),
                new GameContext { CaptureTimelines = true, CapturePitches = true }, (ulong)i + 1, new ScenarioStart { Inning = 3, OnFirst = true, BatterOrder = 1 + i % 9 });
            PlaybackPlay? steal = null;
            for (var k = 0; k < 40 && prog.PlayLog.Count == 0; k++)
            {
                if (steal is null) prog.SetStealAttempt(true, StartType.Normal);
                prog.AdvancePitch();
                steal ??= prog.LastPitch?.StealPlay;
            }
            if (steal is null || prog.PlayLog.Count == 0) continue;
            var thrown = steal.Ball.OfType<EndpointBallSegment>().First(b => b.Kind == BallSegmentKind.Throw && b.FromRole == FieldPosition.Catcher);
            var e = prog.PlayLog[0];
            Assert.Equal(SecondBaseCover.CovererFor(e.BatterBats.EffectiveBats(e.PitcherThrows) == Handedness.Left), thrown.ToRole);
            seen.Add(thrown.ToRole!.Value);
        }
        Assert.Equal(2, seen.Count);
    }
}
