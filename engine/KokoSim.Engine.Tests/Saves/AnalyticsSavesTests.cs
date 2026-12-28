using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Analytics.Splits;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using KokoSim.Engine.Replay;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Saves;

/// <summary>自校の試合の記録の保存（issue #1912）。</summary>
public sealed class AnalyticsSavesTests
{
    private const int Opponent = 77;

    internal static (GameResult Result, MatchReplayInputs Inputs) Game(ulong seed, bool eventful = true)
    {
        var rng = new Xoshiro256Random(seed);
        var away = AnalyticsObservationTests.WithIds(StrengthTeamFactory.Create(58, "A", rng.Fork(1)), 100);
        var home = AnalyticsObservationTests.WithIds(StrengthTeamFactory.Create(62, "B", rng.Fork(2)), 200);
        var ctx = new GameContext { TieBreakEnabled = true, StadiumId = "jingu" };
        if (eventful) ctx = ctx with
        {
            Baserunning = ctx.Baserunning with { DropThirdStrikeReachProb = 0.5 },
            Fielding = ctx.Fielding with { ErrorBaseProb = 0.1 },
        };
        var brain = new AiTacticsBrain(
            new AiProfile(85, 6, SchoolStyle.SmallBall));
        (away, home) = (away with { Tactics = brain }, home with { Tactics = brain });
        var r = GameEngine.Play(away, home, ctx, rng.Fork(3));
        return (r, new MatchReplayInputs(away, home, ctx, Array.Empty<ulong>(), null, null, null, null, Array.Empty<GameDecision>()));
    }

    internal static GameEventHeader Header(int g) => new()
    {
        Year = 1 + g / 20, Week = 13, Month = g % 4 == 3 ? 0 : 7, Day = g % 4 == 3 ? 0 : 10 + g % 20,
        Kind = g % 4 == 3 ? null : TournamentKind.Summer, RoundName = g % 4 == 3 ? "練習試合" : "2回戦", IsOfficial = g % 4 != 3,
        OpponentId = Opponent + g % 3, OpponentName = "北嶺", OpponentTier = Tier.B, ManagerIsAway = true,
        OwnGrades = Enumerable.Range(100, 20).ToDictionary(i => i, i => 1 + i % 3),
    };

    internal static AnalyticsEventStore Store(int games, bool eventful = true)
    {
        var store = new AnalyticsEventStore();
        for (var g = 0; g < games; g++)
        {
            var (r, inputs) = Game((ulong)(1000 + g), eventful);
            store.Record(r, Header(g), inputs);
        }
        return store;
    }

    /// <summary><see cref="Store"/> の g 番目の試合だけを入れた記録。</summary>
    private static AnalyticsEventStore OneGame(int g)
    {
        var store = new AnalyticsEventStore();
        var (r, inputs) = Game((ulong)(1000 + g), eventful: true);
        store.Record(r, Header(g), inputs);
        return store;
    }

    private static string Dump(AnalyticsEventStore s) => JsonSerializer.Serialize(s.Games);

    private static SaveState Reload(AnalyticsEventStore store)
    {
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(new SaveState { Analytics = store }), out var s, out var err), err);
        return s;
    }

    [Fact]
    public void RoundTrip_KeepsEveryRecord()
    {
        var store = Store(40);
        // 材料がそろっている試合で比べる（どれかが空なら往復を確かめたことにならない）。打席の外の走塁アウトは
        // 牽制をなくして（#2154）から試合ではまれ＝RoundTrip_KeepsRareFields で直接確かめる。
        Assert.True(store.Games.Any(g => g.BaseRunning.Count > 0)
            && store.Games.Any(g => g.Fielding.Count > 0) && store.Games.All(g => g.Runs.Count > 0 && g.Header.Spins.Count > 0 && g.Header.Releases.Count > 0));
        // 未決着の打席は RoundTrip_KeepsRareFields。
        Assert.Contains(store.Games, g => g.PlateAppearances.Any(p => p.Pitches.Any(x => x.Sign is not null)));
        Assert.Contains(store.Games, g => g.Header.Kind is null);
        // 平均的な野手での余裕と担当（v62・issue #2071）。
        Assert.Contains(store.Games, g => g.PlateAppearances.Any(p => p.BattedBall is { AverageMarginSeconds: not null, ResponsibleId: not null }));
        Assert.All(store.Games, g => Assert.Equal("jingu", g.Header.StadiumId));
        Assert.Equal(Enumerable.Range(1, 40), store.Games.Select(g => g.Header.Sequence));

        var back = Reload(store).Analytics;
        Assert.Equal(Dump(store), Dump(back));
        Assert.Equal(41, back.NextSequence);
    }

    /// <summary>異常な数値（NaN・無限大・int を超える値）は 0 で書く＝セーブが読めなくならない（#3002-6）。</summary>
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(1e30)]
    [InlineData(-1e30)]
    [InlineData(3.0e6)]   // × 1000 が int を超える
    public void WeirdNumbers_AreWrittenAsZero(double v)
    {
        Assert.Equal(0, GameEventRounding.ToInt(v, GameEventRounding.Fine));
        Assert.Equal(1234, GameEventRounding.ToInt(1.2344, GameEventRounding.Fine));   // 普通の値は変わらない
        Assert.Equal(-1234, GameEventRounding.ToInt(-1.2344, GameEventRounding.Fine));
    }

    /// <summary>記録の値に NaN・無限大・int を超える値が混じっても、保存→ロードが通る（異常値は 0 で戻る・ほかの値はそのまま）（#3002-6）。</summary>
    [Theory]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NaN)]
    [InlineData(1e30)]
    public void WeirdValueInARecord_SaveThenLoad_Works(double bad)
    {
        var good = Store(1).Games[0];
        var pa = good.PlateAppearances.First(x => x.Pitches.Count > 0);
        var pitches = pa.Pitches.ToList();
        pitches[0] = pitches[0] with { VerticalBreakM = bad, LocationX = bad };
        var bent = good with
        {
            PlateAppearances = good.PlateAppearances.Select(x => ReferenceEquals(x, pa) ? x with { Pitches = pitches } : x).ToList()
        };
        var store = new AnalyticsEventStore();
        store.Add(bent);
        var back = Reload(store).Analytics.Games[0];
        var loaded = back.PlateAppearances[good.PlateAppearances.ToList().IndexOf(pa)].Pitches[0];
        Assert.Equal(0, loaded.VerticalBreakM);
        Assert.Equal(0, loaded.LocationX);
        Assert.Equal(pitches[0].VelocityKmh, loaded.VelocityKmh);
    }

    /// <summary>週が50以上で保存された練習試合の記録は、読み込むと年内の週へ直る。公式戦の記録は変わらない（#3067）。</summary>
    [Fact]
    public void PracticeGameSavedWithAbsoluteWeek_IsFoldedToWeekOfYear()
    {
        var store = new AnalyticsEventStore();
        var (r0, in0) = Game(1000);
        var (r1, in1) = Game(1001);
        var (r2, in2) = Game(1002);
        store.Record(r0, Header(3) with { Year = 3, Week = 113 }, in0);   // 練習試合・3年目の通算週 113 → 13
        store.Record(r1, Header(3) with { Year = 1, Week = 12 }, in1);    // 練習試合・1年目＝そのまま
        store.Record(r2, Header(0) with { Year = 3, Week = 20 }, in2);    // 公式戦＝そのまま
        var loaded = Reload(store).Analytics.Games;
        Assert.Equal(new[] { 13, 12, 20 }, loaded.Select(g => g.Header.Week).ToArray());
    }

    /// <summary>書けてしまった int.MinValue のセーブも読める。int を超える桁は壊れたセーブとして FormatException 系で落ちる。</summary>
    [Fact]
    public void IntMinValue_InASavedRecord_CanBeLoaded()
    {
        var text = SaveCodec.Serialize(new SaveState { Analytics = Store(1) });
        // fr の最初の「,3桁,」（打席の最初の球の縁の確率）を差し替える。
        var re = new System.Text.RegularExpressions.Regex("(\"fr\":\"[^\"]*?,)(\\d{3})(,)");
        var edited = re.Replace(text, "${1}-2147483648${3}", 1);
        Assert.NotEqual(text, edited);
        Assert.True(SaveCodec.TryDeserialize(edited, out _, out var err), err);
        var tooBig = re.Replace(text, "${1}2147483648${3}", 1);
        Assert.False(SaveCodec.TryDeserialize(tooBig, out _, out _));
    }

    /// <summary>全部の項目を既定と違う値にした記録（試合で起きにくい組み合わせ・null も）。</summary>
    [Fact]
    public void RoundTrip_KeepsRareFields()
    {
        var g0 = Store(1).Games[0];
        var pa = g0.PlateAppearances.First(p => p.BattedBall is not null);
        var odd = pa with
        {
            IsTop = true, BaseFirstBefore = true, BaseThirdAfter = true, SacBunt = true, IntentionalWalk = true,
            BatterId = null, Result = null, Changes = new[] { new AtBatChangeEvent(3, true, null, 8), new AtBatChangeEvent(4, false, 9, null) },
            Pitches = new[]
            {
                pa.Pitches[0] with { BatterId = -5, PitcherId = null, Pitchout = true, LocationX = -0.0004, AimY = -1.25 },
                pa.Pitches[0] with { ForcedTake = true, Sign = PitchBattingOverride.Squeeze, HorizontalBreakM = -0.321 },
                pa.Pitches[0] with { ForcedSwing = true, Kind = PitchKind.HitByPitch },
            },
            BattedBall = pa.BattedBall! with { Class = null, MaxExitVelocityKmh = null, ContactQuality = null, FieldedBy = null, FielderId = null, LandingX = null, LandingZ = -12.34, RangeM = null, HangTimeSeconds = null, FoulFly = true },
        };
        var store = new AnalyticsEventStore();
        store.Add(GameEventRounding.Round(g0 with
        {
            Header = g0.Header with { SchoolId = 5, OpponentId = GameEventHeader.UnknownOpponent, OpponentLinked = false, StadiumId = null, OpponentName = "\"改行\n" },
            PlateAppearances = new[] { odd },
            Fielding = new[] { new FieldingEvent(-1, true, null, null, null) },
            RunnerOuts = new[]
            {
                new RunnerOutRecord(0, 2, true, 11, 22, RunnerOutKind.HitAndRun),
                new RunnerOutRecord(-1, 1, false, null, null, RunnerOutKind.SqueezeRundown),
            },
        }));
        Assert.Equal(Dump(store), Dump(Reload(store).Analytics));
    }

    /// <summary>打席途中の交代: 打者・投手・打席側・投げ手のどれか1つだけが打席と違う球も、その球のまま残る。</summary>
    [Theory]
    [InlineData("batter")]
    [InlineData("pitcher")]
    [InlineData("side")]
    [InlineData("throws")]
    public void RoundTrip_KeepsThePitchThatDiffersFromItsPlateAppearance(string what)
    {
        var g = Store(1).Games[0];
        var pa = g.PlateAppearances.First(x => x.Pitches.Count >= 2 && x.Pitches.All(p => p.BatterId == x.BatterId && p.PitcherId == x.PitcherId));
        static Handedness Other(Handedness h) => h == Handedness.Right ? Handedness.Left : Handedness.Right;
        var p0 = pa.Pitches[0];
        var first = what switch
        {
            "batter" => p0 with { BatterId = 9001 },
            "pitcher" => p0 with { PitcherId = 9002 },
            "side" => p0 with { BatterSide = Other(p0.BatterSide) },
            _ => p0 with { PitcherThrows = Other(p0.PitcherThrows) },
        };
        var store = new AnalyticsEventStore();
        store.Add(g with { PlateAppearances = new[] { pa with { Pitches = new[] { first }.Concat(pa.Pitches.Skip(1)).ToArray() } } });
        Assert.Equal(Dump(store), Dump(Reload(store).Analytics));
    }

    [Fact]
    public void Rounding_IsIdempotent_AndCloseToTheOriginal()
    {
        var (r, _) = Game(1);
        var raw = GameEventFactory.From(r, Header(0));
        var rounded = GameEventRounding.Round(raw);
        Assert.Equal(JsonSerializer.Serialize(rounded), JsonSerializer.Serialize(GameEventRounding.Round(rounded)));
        foreach (var (a, b) in raw.PlateAppearances.Zip(rounded.PlateAppearances))
        {
            foreach (var (p, q) in a.Pitches.Zip(b.Pitches))
            {
                Assert.InRange(Math.Abs(p.LocationX - q.LocationX), 0, 0.00051);
                Assert.InRange(Math.Abs(p.AimY - q.AimY), 0, 0.00051);
                Assert.InRange(Math.Abs(p.VelocityKmh - q.VelocityKmh), 0, 0.051);
                Assert.InRange(Math.Abs(p.HorizontalBreakM - q.HorizontalBreakM), 0, 0.00051);
            }
            if (a.BattedBall is not { } x) continue;
            Assert.InRange(Math.Abs(x.ExitVelocityKmh - b.BattedBall!.ExitVelocityKmh), 0, 0.051);
            Assert.InRange(Math.Abs((x.RangeM ?? 0) - (b.BattedBall.RangeM ?? 0)), 0, 0.0051);
        }
    }

    /// <summary>列挙型の並びが変わった版のセーブでも、名前で正しく読む。</summary>
    [Fact]
    public void EnumOrder_IsReadByName()
    {
        var json = SaveCodec.Serialize(new SaveState { Analytics = Store(1) });
        var swapped = json.Replace("\"PitchKind\":[\"Ball\",\"CalledStrike\"", "\"PitchKind\":[\"CalledStrike\",\"Ball\"");
        Assert.NotEqual(json, swapped);
        Assert.True(SaveCodec.TryDeserialize(json, out var a, out _) & SaveCodec.TryDeserialize(swapped, out var b, out _));
        int Count(SaveState s, PitchKind k) => s.Analytics.Games[0].PlateAppearances.Sum(p => p.Pitches.Count(x => x.Kind == k));
        Assert.NotEqual(Count(a, PitchKind.Ball), Count(a, PitchKind.CalledStrike));
        Assert.Equal(Count(a, PitchKind.Ball), Count(b, PitchKind.CalledStrike));
    }

    /// <summary>
    /// 球種が9つだった頃（issue #3256 でスローカーブ・スイーパーを末尾に足す前）のセーブも、1球の記録の球種がそのまま読める。
    /// </summary>
    [Fact]
    public void SaveFromBeforeSlowCurveAndSweeper_ReadsThePitchTypes()
    {
        // その頃の記録に新しい2球種は無い。相手校も新しい球種を投げる（issue #3382）ので、1球も投げていない試合を選ぶ
        static bool HasNewType(AnalyticsEventStore st) => st.Games[0].PlateAppearances
            .Any(p => p.Pitches.Any(x => x.Type is PitchType.SlowCurve or PitchType.Sweeper));
        var store = Enumerable.Range(0, 30).Select(OneGame).First(st => !HasNewType(st));
        var json = SaveCodec.Serialize(new SaveState { Analytics = store });
        var now = "\"PitchType\":[\"Fastball\",\"TwoSeam\",\"Cutter\",\"Slider\",\"Curve\",\"Fork\",\"Changeup\",\"Shuuto\",\"Sinker\",\"SlowCurve\",\"Sweeper\"]";
        Assert.Contains(now, json);
        var old = json.Replace(now, "\"PitchType\":[\"Fastball\",\"TwoSeam\",\"Cutter\",\"Slider\",\"Curve\",\"Fork\",\"Changeup\",\"Shuuto\",\"Sinker\"]");
        Assert.True(SaveCodec.TryDeserialize(json, out var a, out var e1), e1);
        Assert.True(SaveCodec.TryDeserialize(old, out var b, out var e2), e2);
        PitchType[] Types(SaveState s) => s.Analytics.Games[0].PlateAppearances.SelectMany(p => p.Pitches.Select(x => x.Type)).ToArray();
        Assert.NotEmpty(Types(a));
        Assert.Equal(Types(a), Types(b));
    }

    [Fact]
    public void V56Save_WithoutRecords_LoadsEmpty()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"analytics\":", StringComparison.Ordinal);
        var end = json.IndexOf(",\"events\":", start, StringComparison.Ordinal);
        var v56 = json.Remove(start, end - start).Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":56");
        Assert.DoesNotContain("\"analytics\"", v56);
        Assert.True(SaveCodec.TryDeserialize(v56, out var s, out var err), err);
        Assert.Empty(s.Analytics.Games);
        Assert.Equal(1, s.Analytics.NextSequence);
    }

    /// <summary>v59 以前の記録には投手ごとの投げ方（"rl"）が無い＝空で読み、ほかの記録はそのまま（E3・E6〜E8 は「-」）。</summary>
    [Fact]
    public void V59Save_WithoutReleaseLines_LoadsEmptyReleases()
    {
        var store = Store(2);
        Assert.All(store.Games, g => Assert.NotEmpty(g.Header.Releases));
        var json = SaveCodec.Serialize(new SaveState { Analytics = store });
        var v59 = System.Text.RegularExpressions.Regex.Replace(json, ",\"rl\":\"[^\"]*\"", "")
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":59");
        Assert.DoesNotContain("\"rl\"", v59);
        Assert.True(SaveCodec.TryDeserialize(v59, out var s, out var err), err);
        Assert.Equal(2, s.Analytics.Games.Count);
        Assert.All(s.Analytics.Games, g => Assert.Empty(g.Header.Releases));
        Assert.Equal(store.Games.Select(g => g.PlateAppearances.Count), s.Analytics.Games.Select(g => g.PlateAppearances.Count));
    }

    /// <summary>v61 以前の記録には平均的な野手での余裕と担当（"am"）が無い＝null で読み、ほかの打球の値はそのまま（H1〜H4 に数えない）。</summary>
    [Fact]
    public void V61Save_WithoutAverageMargins_LoadsNull()
    {
        var store = Store(2);
        var json = SaveCodec.Serialize(new SaveState { Analytics = store });
        var v61 = System.Text.RegularExpressions.Regex.Replace(json, ",\"am\":\"[^\"]*\"", "")
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":61");
        Assert.DoesNotContain("\"am\"", v61);
        Assert.True(SaveCodec.TryDeserialize(v61, out var s, out var err), err);
        var balls = s.Analytics.Games.SelectMany(g => g.PlateAppearances).Select(p => p.BattedBall).Where(b => b is not null).ToList();
        Assert.NotEmpty(balls);
        Assert.All(balls, b => Assert.True(b!.AverageMarginSeconds is null && b.ResponsibleBy is null && b.ResponsibleId is null));
        var original = store.Games.SelectMany(g => g.PlateAppearances).Select(p => p.BattedBall).Where(b => b is not null)
            .Select(b => b! with { AverageMarginSeconds = null, ResponsibleBy = null, ResponsibleId = null });
        Assert.Equal(original, balls);
    }

    /// <summary>
    /// v64（issue #2072）: 球ごとの受けた捕手と際どい球の判定の確率（"fr"）が往復する。v63 以前の記録には無い＝null で読み、
    /// ほかの球の値はそのまま（H8 に数えない）。
    /// </summary>
    [Fact]
    public void FramingStream_RoundTrips_AndV63SaveLoadsNull()
    {
        var store = Store(2);
        var pitches = store.Games.SelectMany(g => g.PlateAppearances).SelectMany(p => p.Pitches).ToList();
        Assert.Contains(pitches, p => p.CatcherId is not null);
        Assert.Contains(pitches, p => p.EdgeStrikeProbability is not null);
        Assert.Contains(pitches, p => p.EdgeStrikeProbability is null);
        var json = SaveCodec.Serialize(new SaveState { Analytics = store });
        Assert.True(SaveCodec.TryDeserialize(json, out var now, out var err0), err0);
        Assert.Equal(pitches, now.Analytics.Games.SelectMany(g => g.PlateAppearances).SelectMany(p => p.Pitches));

        var v63 = System.Text.RegularExpressions.Regex.Replace(json, ",\"fr\":\"[^\"]*\"", "")
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":63");
        Assert.DoesNotContain("\"fr\"", v63);
        Assert.True(SaveCodec.TryDeserialize(v63, out var s, out var err), err);
        var loaded = s.Analytics.Games.SelectMany(g => g.PlateAppearances).SelectMany(p => p.Pitches).ToList();
        Assert.All(loaded, p => Assert.True(p.CatcherId is null && p.EdgeStrikeProbability is null));
        Assert.Equal(pitches.Select(p => p with { CatcherId = null, EdgeStrikeProbability = null }), loaded);
    }

    [Theory]
    [InlineData("x,")]
    [InlineData("")]
    [InlineData("0,0,0,0,0,0,0,1")]
    public void BrokenNumbers_AreRejected_WithoutThrowing(string numbers)
    {
        var json = SaveCodec.Serialize(new SaveState { Analytics = Store(1) });
        var start = json.IndexOf("\"n\":\"", StringComparison.Ordinal) + 5;
        var end = json.IndexOf('"', start);
        Assert.False(SaveCodec.TryDeserialize(json.Remove(start, end - start).Insert(start, numbers), out _, out var err));
        Assert.NotNull(err);
    }

    [Fact]
    public void ScenarioGame_IsNotRecorded()
    {
        var (r, inputs) = Game(1);
        var store = new AnalyticsEventStore();
        store.Record(r with { ScenarioId = "s" }, Header(0), inputs);
        store.Record(r with { HasForcedOutcomes = true }, Header(0), inputs);
        Assert.Empty(store.Games);
        store.Record(r, Header(0), null);   // 入力が無くても記録は残る（回転数と球場だけ空）
        Assert.Empty(Assert.Single(store.Games).Header.Spins);
    }

    [Fact]
    public void Transfer_HandsOverTheSchool_AndUnlinksTheArrivingOpponent()
    {
        const int old = 900;
        var store = Store(3);   // 相手は 77・78・79
        store.HandOverSchool(old, 78);

        Assert.All(store.Games, g => Assert.Equal(old, g.Header.SchoolId));
        Assert.Equal(new[] { true, false, true }, store.Games.Select(g => g.Header.OpponentLinked));
        Assert.Empty(store.PlateAppearancesOf(new PlayerKey(MatchRecordBook.ManagerKey, 100)));
        Assert.NotEmpty(store.BattersFacedBy(store.Games[0].PitcherKey(store.Games[0].PlateAppearances.First(p => p.IsTop))!.Value));
        Assert.All(store.Games[1].PlateAppearances.Where(p => p.IsTop), p => Assert.Null(store.Games[1].PitcherKey(p)));
        Assert.All(store.Games[1].PlateAppearances.Where(p => p.IsTop), p => Assert.Equal(old, store.Games[1].BatterKey(p)!.Value.SchoolId));

        // 戻ってきたら、かつて戦った試合が自校のものに戻る。付け替えはセーブを越えて残る。
        var back = Reload(store).Analytics;
        back.HandOverSchool(78, old);
        Assert.All(back.Games, g => Assert.Equal(MatchRecordBook.ManagerKey, g.Header.SchoolId));
        Assert.Equal(new[] { true, false, true }, back.Games.Select(g => g.Header.OpponentLinked));
    }

    /// <summary>転任で切った試合（OpponentLinked=false）の相手側は、その学校の選手の指標・試合ごとの行に数えない（issue #3022・設計書24 §10.3）。</summary>
    [Fact]
    public void Transfer_UnlinkedOpponentGame_IsNotCountedForThatSchoolsPlayers()
    {
        var store = Store(3);   // 相手は 77・78・79
        var game = store.Games[1];
        var key = game.PlateAppearances.Select(p => game.BatterKey(p)).First(k => k is { SchoolId: 78 })!.Value;
        var q = new AnalyticsQuery(key);
        var calc = new MetricCalculator(store);

        Assert.NotEmpty(PlayerGameLog.Build(store, q));
        Assert.True(calc.Evaluate("A2", q).Value > 0);

        store.HandOverSchool(900, 78);   // 78 へ転任＝その試合の相手側はつながない

        Assert.Empty(PlayerGameLog.Build(store, q));
        Assert.False(calc.Evaluate("A2", q).Value > 0);
        // 自校の選手の行は残る
        Assert.NotEmpty(PlayerGameLog.Build(store, new AnalyticsQuery(new PlayerKey(900, 100))));
    }

    /// <summary>通し: 途中で保存→読み込みを挟んだ記録から出す指標が、ボックススコアの手計算・挟まない場合と一致する。</summary>
    [Fact]
    public void Metrics_SurviveSaveAndLoad_AndMatchTheBoxScores()
    {
        var straight = new AnalyticsEventStore();
        var resumed = new AnalyticsEventStore();
        var lines = new List<BattingLine>();
        for (var g = 0; g < 6; g++)
        {
            var (r, inputs) = Game((ulong)(1000 + g));
            straight.Record(r, Header(g), inputs);
            resumed.Record(r, Header(g), inputs);
            resumed = Reload(resumed).Analytics;
            lines.AddRange(r.AwayBatting.Where(b => b.SourceId is not null));
        }
        MetricCalculator Calc(AnalyticsEventStore s) => new(s);
        var (a, b) = (Calc(straight), Calc(resumed));
        foreach (var id in lines.Select(l => l.SourceId!.Value).Distinct())
        {
            var q = new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, id));
            foreach (var subject in new[] { MetricSubject.Batter, MetricSubject.Pitcher })
                Assert.Equal(JsonSerializer.Serialize(a.EvaluateAll(subject, q)), JsonSerializer.Serialize(b.EvaluateAll(subject, q)));
            var mine = lines.Where(l => l.SourceId == id).ToArray();
            var avg = b.Evaluate("A12", q);
            if (mine.Sum(l => l.AtBats) > 0)
                Assert.Equal((double)mine.Sum(l => l.Hits) / mine.Sum(l => l.AtBats), avg.Value!.Value, 9);
        }
    }

    /// <summary>
    /// 夏の甲子園の試合が記録される週（Q69）。大会中は暦が止まり、県大会の後始末で最終日の週まで進んでから甲子園に入る。
    /// 大きい県は第18週＝週だけなら秋になるので、大会種別で夏に入れる。どの大きさの県でも夏になる。
    /// </summary>
    [Fact]
    public void SummerKoshienGames_FallInTheSummerPeriod()
    {
        var schedule = new TournamentSchedule();
        var cal = new SeasonCalendar();
        var c = new AnalyticsCoefficients();
        var weeks = new List<int>();
        for (var field = 8; field <= 256; field++)
        {
            var rounds = (int)Math.Ceiling(Math.Log2(field));
            var week = cal.SummerTournamentStartWeek + TournamentDate.ClockWeeksAfter(
                schedule, cal, TournamentKind.Summer, schedule.RoundLastDay(rounds, rounds - 1, field), cal.SummerTournamentStartWeek);
            weeks.Add(week);
            foreach (var kind in new[] { TournamentKind.Summer, TournamentKind.SummerKoshien })
                Assert.Equal(SeasonPeriod.Summer, AnalyticsSplits.PeriodOf(new GameEventHeader { Kind = kind, Week = week }, c));
        }
        Assert.Contains(18, weeks);   // 週だけで分けると外れる県がある
        Assert.Equal(SeasonPeriod.Autumn, AnalyticsSplits.PeriodOf(new GameEventHeader { Kind = null, Week = 18 }, c));
        Assert.Equal(SeasonPeriod.Autumn, AnalyticsSplits.PeriodOf(new GameEventHeader { Kind = TournamentKind.Autumn, Week = 23 }, c));
    }
}
