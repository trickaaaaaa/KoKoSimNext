using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Tests.Debugging;
using Xunit;

namespace KokoSim.Engine.Tests.Match.AtBat;

/// <summary>
/// 際どい球の判定とフレーミング（捕手の隠し能力・issue #2072・設計書25 §4.4・2026-12-10 オーナー決定）。
/// 縁から ±帯の見送りだけ σ(−距離/スケール＋補正(カウント)＋フレーミング) で判定し、専用の Fork で引く（親の乱数は進めない）。
/// 帯の外・振った球は今までどおり。守備で捕手に就いている選手の値だけが効く。
/// </summary>
public sealed class UmpireCallTests
{
    private static readonly BattingCoefficients C = new();
    private static readonly StrikeZone Zone = new();

    [Fact]
    public void SignedEdgeDistance_IsNegativeInside_ZeroOnTheEdge_AndTheOutsideDistanceOutside()
    {
        Assert.Equal(-Zone.HalfWidthM, Zone.SignedEdgeDistanceM(0, Zone.CenterY), 9);   // 中心は横の縁が一番近い（幅 < 高さ）
        Assert.Equal(-0.01, Zone.SignedEdgeDistanceM(Zone.HalfWidthM - 0.01, Zone.CenterY), 9);
        Assert.Equal(-0.02, Zone.SignedEdgeDistanceM(0, Zone.TopM - 0.02), 9);
        Assert.Equal(0.0, Zone.SignedEdgeDistanceM(Zone.HalfWidthM, Zone.CenterY), 9);
        Assert.Equal(0.0, Zone.SignedEdgeDistanceM(0, Zone.BottomM), 9);
        // 外は DistanceOutsideM と同じ（角の外は斜めの距離）。
        foreach (var (x, y) in new[] { (Zone.HalfWidthM + 0.03, Zone.CenterY), (0.0, Zone.TopM + 0.04), (Zone.HalfWidthM + 0.03, Zone.BottomM - 0.04) })
            Assert.Equal(Zone.DistanceOutsideM(x, y), Zone.SignedEdgeDistanceM(x, y), 12);
        Assert.Equal(0.05, Zone.SignedEdgeDistanceM(Zone.HalfWidthM + 0.03, Zone.BottomM - 0.04), 9);
        // 符号は Contains と揃う（縁上は Contains が真・0）。
        var rng = new Xoshiro256Random(7);
        for (var i = 0; i < 2000; i++)
        {
            var x = (rng.NextDouble() - 0.5) * 0.8;
            var y = 0.2 + rng.NextDouble() * 1.2;
            Assert.Equal(Zone.Contains(x, y), Zone.SignedEdgeDistanceM(x, y) <= 0);
        }
    }

    [Fact]
    public void Definition_IsTheCatalogRow_ForCatchers_InLogit_WithItsOwnStream()
    {
        var d = HiddenTraitCatalog.CatcherFraming;
        Assert.Same(HiddenTraitCatalog.Find("catcher_framing"), d);
        Assert.Equal(HiddenTraitKind.Physical, d.Kind);
        Assert.Equal(HiddenTraitRole.Catcher, d.Role);
        Assert.Equal(AbilityEntry.None, d.Entry);
        Assert.Equal(0x2072UL, d.StreamSalt);
        Assert.Equal(0.0, d.Neutral);
        Assert.Null(d.Growth);   // 生まれつき
        Assert.Null(d.Experience);
        var c = KokoSim.Engine.Season.RosterCoefficients.Default;
        Assert.Equal(0.15, d.Sigma(c), 12);   // 仮σ0.15（2026-12-10 オーナー決定）・打ち切りは2σ
        Assert.Equal(0.30, d.Clip(c), 12);
        // 台帳では捕手だけに当てる（±2σ）。
        var a = AbilityCatalog.Get(d.Id);
        Assert.Equal(AbilityScope.Catcher, a.Scope);
        Assert.Equal(AbilityVisibility.Hidden, a.Visibility);
        Assert.Equal(0.30, a.Apply(new Player { Position = FieldPosition.Catcher }, a.High).Hidden.Get(d), 12);
    }

    [Fact]
    public void StrikeProbability_IsLogisticInTheDistance_WithTheCountBias_AndFramingAddsInLogit()
    {
        Assert.Equal(0.05, C.UmpireEdgeBandM, 12);
        Assert.Equal(0.025, C.UmpireEdgeScaleM, 12);
        // 縁上・平均の捕手は補正そのもの。
        Assert.Equal(MathUtil.Logistic(C.UmpireEdgeBiasOther), UmpireCall.StrikeProbability(0.0, 1, 0.0, C), 12);
        Assert.Equal(MathUtil.Logistic(C.UmpireEdgeBiasTwoStrikes), UmpireCall.StrikeProbability(0.0, 2, 0.0, C), 12);
        // 内側ほど高く、外側ほど低い（1スケールで対数オッズが1）。
        var inside = UmpireCall.StrikeProbability(-0.025, 0, 0.0, C);
        var outside = UmpireCall.StrikeProbability(0.025, 0, 0.0, C);
        Assert.Equal(2.0, Logit(inside) - Logit(outside), 9);
        // フレーミングは対数オッズに足すだけ。
        Assert.Equal(0.3, Logit(UmpireCall.StrikeProbability(0.01, 0, 0.3, C)) - Logit(UmpireCall.StrikeProbability(0.01, 0, 0.0, C)), 9);
        // 帯の境は含まない。帯の幅0は帯なし。
        Assert.True(UmpireCall.InBand(0.0499, C));
        Assert.False(UmpireCall.InBand(0.05, C));
        Assert.False(UmpireCall.InBand(-0.05, C));
        Assert.False(UmpireCall.InBand(0.0, C with { UmpireEdgeBandM = 0.0 }));
    }

    [Fact]
    public void IsStrike_OutsideTheBand_IsTheZone_AndNeverForks()
    {
        var rng = new CountingRandom(new Xoshiro256Random(3));
        foreach (var (x, y) in new[] { (0.0, Zone.CenterY), (Zone.HalfWidthM + 0.06, Zone.CenterY), (0.0, Zone.TopM + 0.2) })
        {
            var inZone = Zone.Contains(x, y);
            Assert.Equal(inZone, UmpireCall.IsStrike(Zone, x, y, inZone, 0, 5.0, C, rng, out var p));
            Assert.Null(p);
        }
        // 帯の幅0なら帯の中でも機械判定（旧コードと同じ）。
        var noBand = C with { UmpireEdgeBandM = 0.0 };
        Assert.False(UmpireCall.IsStrike(Zone, Zone.HalfWidthM + 0.01, Zone.CenterY, false, 0, 50.0, noBand, rng, out var p0));
        Assert.Null(p0);
        Assert.Equal(0, rng.Forks);
    }

    [Fact]
    public void IsStrike_InTheBand_ForksWithoutAdvancingTheParent_AndFollowsTheProbability()
    {
        var x = Zone.HalfWidthM + 0.01;   // 外へ1cm（機械判定ならボール）
        var y = Zone.CenterY;
        var strikes = 0;
        const int n = 4000;
        for (ulong seed = 1; seed <= n; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var before = rng.CaptureState();
            if (UmpireCall.IsStrike(Zone, x, y, false, 0, 0.0, C, rng, out var p)) strikes++;
            Assert.Equal(before, rng.CaptureState());   // 親の乱数は進めない（不変条件#2）
            Assert.Equal(UmpireCall.StrikeProbability(0.01, 0, 0.0, C), p!.Value, 12);
        }
        var expected = UmpireCall.StrikeProbability(0.01, 0, 0.0, C);
        Assert.InRange((double)strikes / n, expected - 0.03, expected + 0.03);
        // 同じ乱数なら同じ判定（決定論）。
        Assert.Equal(UmpireCall.IsStrike(Zone, x, y, false, 2, 0.1, C, new Xoshiro256Random(9), out _),
            UmpireCall.IsStrike(Zone, x, y, false, 2, 0.1, C, new Xoshiro256Random(9), out _));
    }

    // ── 試合の配線 ──

    private static Player Pos(FieldPosition pos, int id) => new()
    {
        Name = pos + id.ToString(), Position = pos, SourceId = id, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50, Steal = 50, Lead = 50,
    };

    private static Team Team(string name, int idBase, Func<Player, Player>? map = null)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher, idBase + 2), Pos(FieldPosition.FirstBase, idBase + 3), Pos(FieldPosition.SecondBase, idBase + 4),
            Pos(FieldPosition.ThirdBase, idBase + 5), Pos(FieldPosition.Shortstop, idBase + 6), Pos(FieldPosition.LeftField, idBase + 7),
            Pos(FieldPosition.CenterField, idBase + 8), Pos(FieldPosition.RightField, idBase + 9),
            Pos(FieldPosition.Pitcher, idBase + 1) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        if (map is not null) order = order.Select(map).ToList();
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }

    private static Player Framing(Player p, double v) => p.WithHidden(p.Hidden.With(HiddenTraitCatalog.CatcherFraming.Id, v));

    private static GameResult Play(Func<Player, Player>? homeMap, ulong seed, GameContext? ctx = null)
        => GameEngine.Play(Team("A", 100), Team("H", 200, homeMap), ctx ?? new GameContext(), new Xoshiro256Random(seed));

    private static IEnumerable<PitchRecord> HomeDefensePitches(GameResult r)
        => r.Log.Where(e => e.IsTop && e.PitchLog is not null).SelectMany(e => e.PitchLog!);

    [Fact]
    public void Framing_OnlyTheCatcherCounts_AndItIsRecordedWithTheCatcher()
    {
        const ulong seed = 20262072;
        var plain = Play(null, seed);
        // 捕手以外に値を持たせても1ビットも変わらない。
        var notCatcher = Play(p => p.Position == FieldPosition.Shortstop ? Framing(p, 0.3) : p, seed);
        Assert.Equal(plain.Log.SelectMany(e => e.PitchLog ?? new List<PitchRecord>()),
            notCatcher.Log.SelectMany(e => e.PitchLog ?? new List<PitchRecord>()));

        // 記録: 受けた捕手（後攻の守備＝表の球は後攻の捕手 202）と、帯の中の見送りだけ確率。
        var pitches = HomeDefensePitches(plain).ToList();
        Assert.All(pitches, p => Assert.Equal(202, p.CatcherSourceId));
        var zone = new GameContext().StrikeZone;
        foreach (var p in pitches)
        {
            var band = Math.Abs(zone.SignedEdgeDistanceM(p.LocationX, p.LocationY)) < C.UmpireEdgeBandM;
            var take = p.Kind is PitchKind.CalledStrike or PitchKind.Ball && !p.Pitchout && p.Sign is null;
            if (p.EdgeStrikeProbability is not null) Assert.True(band && p.Kind is PitchKind.CalledStrike or PitchKind.Ball);
            else if (take) Assert.False(band);
        }
        Assert.Contains(pitches, p => p.EdgeStrikeProbability is not null);
    }

    [Fact]
    public void Framing_RaisesTheCalledStrikesOfTheEdgeTakes_ForTheCatchersTeamOnly()
    {
        int Called(IEnumerable<PitchRecord> ps, out int n)
        {
            var edge = ps.Where(p => p.EdgeStrikeProbability is not null).ToList();
            n = edge.Count;
            return edge.Count(p => p.Kind == PitchKind.CalledStrike);
        }
        int lowS = 0, lowN = 0, highS = 0, highN = 0;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            lowS += Called(HomeDefensePitches(Play(p => p.Position == FieldPosition.Catcher ? Framing(p, -3.0) : p, seed)), out var ln);
            highS += Called(HomeDefensePitches(Play(p => p.Position == FieldPosition.Catcher ? Framing(p, 3.0) : p, seed)), out var hn);
            lowN += ln;
            highN += hn;
        }
        Assert.True(lowN > 50 && highN > 50);
        Assert.True((double)highS / highN > (double)lowS / lowN + 0.4, $"高 {highS}/{highN} 低 {lowS}/{lowN}");
    }

    [Fact]
    public void Trace_CarriesTheFramingInput_TheEdgeDistance_AndTheProbabilityOfTheEdgeTakes()
    {
        var sink = new RecordingTraceSink();
        var home = Team("H", 200, p => p.Position == FieldPosition.Catcher ? Framing(p, 0.15) : p);
        var prog = new MatchProgression(Team("A", 100), home, new GameContext { CaptureTrace = true, TraceSink = sink }, 2072);
        for (var i = 0; i < 40 && prog.Advance(); i++) { }
        Assert.NotEmpty(sink.Pitches);
        Assert.Contains(sink.Pitches, t => t.Inputs.GetValue(HiddenTraitCatalog.CatcherFraming.Id) == 1.0);   // 0.15 ＝ 1σ
        foreach (var t in sink.Pitches)
        {
            Assert.True(t.Mids.TryGet("edge_distance_m", out var d));
            Assert.Equal(new GameContext().StrikeZone.SignedEdgeDistanceM(t.ActualX, t.ActualY), d, 12);
            if (t.Mids.TryGet("edge_strike_p", out var p))
            {
                Assert.True(Math.Abs(d) < C.UmpireEdgeBandM && !t.Swung);
                Assert.InRange(p, 0.0, 1.0);
            }
        }
        Assert.Contains(sink.Pitches, t => t.Mids.TryGet("edge_strike_p", out _));
    }

    private static double Logit(double p) => Math.Log(p / (1 - p));

    /// <summary>Fork の回数を数える乱数（引いた数は親に任せる）。</summary>
    private sealed class CountingRandom : IRandomSource
    {
        private readonly IRandomSource _inner;
        public int Forks { get; private set; }
        public CountingRandom(IRandomSource inner) { _inner = inner; }
        public double NextDouble() => _inner.NextDouble();
        public int NextInt(int minInclusive, int maxExclusive) => _inner.NextInt(minInclusive, maxExclusive);
        public double NextGaussian(double mean = 0, double stdDev = 1) => _inner.NextGaussian(mean, stdDev);
        public ulong NextUInt64() => _inner.NextUInt64();
        public IRandomSource Fork(ulong streamId) { Forks++; return _inner.Fork(streamId); }
    }
}
