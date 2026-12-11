using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>テスト用のシンク（全イベントをメモリに溜める）。</summary>
internal sealed class RecordingTraceSink : IDebugTraceSink
{
    public GameTraceHeader? Header { get; private set; }
    public List<PitchTrace> Pitches { get; } = new();
    public List<PaTrace> PlateAppearances { get; } = new();
    public GameResult? End { get; private set; }
    public int EndCalls { get; private set; }

    public void OnGameStart(GameTraceHeader header) => Header = header;
    public void OnPitch(PitchTrace t) => Pitches.Add(t);
    public void OnPlateAppearance(PaTrace t) => PlateAppearances.Add(t);
    public void OnGameEnd(GameResult result) { End = result; EndCalls++; }
}

/// <summary>
/// 設計書17 F1（観測）の受け入れ。中核は<b>「CaptureTrace の on/off で GameResultDigest が完全一致」</b>
/// ＝観測は試合結果を1ビットも変えない（不変条件#2/#5）。
/// </summary>
public sealed class DebugTraceTests
{
    // 表示Lv（issue #1080: 今の物差しの値 −Δ）＝決定論カード（GameResultDigest）と同じ選手。
    private const int D = AbilityScale.Delta;

    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos,
        Contact = 50 - D, Power = 50 - D, LaunchTendency = 50, Discipline = 50 - D,
        Speed = 50 - D, ArmStrength = 50 - D, Fielding = 50 - D, Catching = 50 - D,
    };

    private static Team Team(string name)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8,
            Reserves = KokoSim.Engine.Match.Game.TeamReserves.Merge(new[]
            {
                Pos(FieldPosition.Pitcher) with { Name = name + "R1", Pitching = PitcherAttributes.LeagueAverage },
                Pos(FieldPosition.Pitcher) with { Name = name + "R2", Pitching = PitcherAttributes.LeagueAverage },
            }, new[]
            {
                Pos(FieldPosition.FirstBase) with { Name = name + "PH", Contact = 55 - D },
                Pos(FieldPosition.SecondBase) with { Name = name + "PR", Speed = 70 - D },
            }),
        };
    }

    private static Team Ai(string name) =>
        Team(name) with { Tactics = new AiTacticsBrain(new AiProfile(TacticalSense: 85, TierRank: 6, SchoolStyle.Standard)) };

    // ===== 中核テスト: 観測は結果を変えない =====

    /// <summary>
    /// 決定論ゲートと同じ全カード×多シードで、CaptureTrace on の digest が凍結ベースライン
    /// （＝off の digest。EngineDeterminismGateTests が照合済み）と完全一致すること。
    /// off 側を毎回再計算せずベースライン参照にして半減（issue #361）。エンジン挙動を変えると
    /// 決定論ゲートと同時に赤になり、ベースライン再生成（DeterminismBaselineDump）で両方直る。
    /// 1シードでも不一致なら本設計は no-go（設計書17 §9 F1 DoD）。
    /// </summary>
    [Theory]
    [InlineData("avg")]
    [InlineData("tactics")]
    [InlineData("modern")]
    [InlineData("pitch-tactics")]
    public void CaptureTrace_DoesNotChangeGameResultDigest(string card)
    {
        var baseline = DeterminismBaseline.Load();
        foreach (var seed in DeterminismCards.Seeds())
        {
            Assert.True(baseline.TryGetValue($"{card} {seed}", out var off),
                $"ベースライン欠落: {card} {seed}");
            var on = GameResultDigest.Sha256Of(RunTraced(card, seed, new RecordingTraceSink()));
            Assert.Equal(off, on);
        }
    }

    /// <summary>
    /// TraceSink を挿しても、乱数消費を数えるデコレータ（CountingRandomSource）が
    /// 値を素通しすることの直接確認。包む/包まないで乱数列が完全一致する。
    /// </summary>
    [Fact]
    public void CountingRandomSource_PassesValuesThrough()
    {
        var raw = new Xoshiro256Random(12345UL);
        var counted = new CountingRandomSource(new Xoshiro256Random(12345UL));

        for (var i = 0; i < 500; i++)
        {
            Assert.Equal(raw.NextUInt64(), counted.NextUInt64());
            Assert.Equal(raw.NextDouble(), counted.NextDouble());
            Assert.Equal(raw.NextGaussian(), counted.NextGaussian());
        }
        Assert.Equal(1500, counted.Stats.Draws);

        // Fork した子の消費も同じカウンタへ集計される。
        var child = counted.Fork(7UL);
        child.NextDouble();
        Assert.Equal(1501, counted.Stats.Draws);
        Assert.Equal(7UL, counted.Stats.LastForkStreamId);
    }

    // ===== 観測レコードの中身 =====

    [Fact]
    public void Trace_HeaderCarriesEnoughToReproduceTheGame()
    {
        var sink = new RecordingTraceSink();
        var ctx = new GameContext { CaptureTrace = true, TraceSink = sink };
        var result = GameEngine.Play(Team("A"), Team("H"), ctx, new Xoshiro256Random(42UL));

        Assert.NotNull(sink.Header);
        Assert.Equal("A", sink.Header!.AwayName);
        Assert.Equal("H", sink.Header.HomeName);
        Assert.Equal(ReproToken.Fingerprint(Team("A"), Team("H"), ctx), sink.Header.FixtureFingerprint);
        Assert.Equal(Xoshiro256Random.StateWords * 16, sink.Header.RngStateHex.Length);
        Assert.Null(sink.Header.ScenarioId);

        // ヘッダの RNG 状態だけで頭から同じ試合を再生できる。
        Assert.True(ReproToken.TryParse(
            $"k1:{sink.Header.RngStateHex}:0:0:{sink.Header.FixtureFingerprint}", out var token));
        var resumed = GameReplay.Restore(Team("A"), Team("H"), new GameContext(), token.ToSaveState());
        while (resumed.Steps.MoveNext()) { }
        Assert.Equal(
            GameResultDigest.Sha256Of(GameEngine.Play(Team("A"), Team("H"), new GameContext(), new Xoshiro256Random(42UL))),
            GameResultDigest.Sha256Of(GameEngine.BuildResult(resumed.Progress)));

        Assert.Equal(1, sink.EndCalls);
        Assert.Equal(result.AwayRuns, sink.End!.AwayRuns);
    }

    /// <summary>1打席の球数の上限（AtBatResolver.MaxPitches は internal）。</summary>
    private const int AtBatMaxPitchesForTest = 40;

    [Fact]
    public void Trace_PitchCountMatchesResultAndFieldsAreCoherent()
    {
        var sink = new RecordingTraceSink();
        var result = GameEngine.Play(Ai("A"), Ai("H"),
            new GameContext { CaptureTrace = true, TraceSink = sink }, new Xoshiro256Random(7UL));

        // 打席の観測件数＝速報ログの打席数。
        Assert.Equal(result.Log.Count, sink.PlateAppearances.Count);
        // 投球の観測件数＝両軍合計球数（敬遠は0球なので Log の Pitches 合計と一致する）。
        Assert.Equal(result.TotalPitches, sink.Pitches.Count);
        // 速報ログは打席が終わったものだけ載る。サヨナラ暴投など打席の途中で試合が終わると、最後の打席の球は
        // ログに無い（issue #2142 で seed 7 が9回裏 1球目のサヨナラになった）。その球は末尾の「終わらなかった打席」だけ。
        var unfinished = sink.Pitches.Count - result.Log.Sum(e => e.Pitches);
        Assert.InRange(unfinished, 0, AtBatMaxPitchesForTest);
        Assert.Equal(Enumerable.Range(1, unfinished), sink.Pitches.Skip(sink.Pitches.Count - unfinished).Select(t => t.PitchNoInPa));

        // 通し番号は1始まりで欠番なし。
        Assert.Equal(Enumerable.Range(1, sink.Pitches.Count), sink.Pitches.Select(t => t.PitchNoInGame));

        foreach (var t in sink.Pitches)
        {
            Assert.InRange(t.BallsBefore, 0, 3);
            Assert.InRange(t.StrikesBefore, 0, 2);
            Assert.InRange(t.PitchNoInPa, 1, 40); // AtBatResolver.MaxPitches（internal）
            Assert.InRange(t.SwingProbability, 0.0, 1.0);
            Assert.True(t.PlanVelocityKmh > 0);
            Assert.True(t.FlightTimeSeconds > 0);
            Assert.False(t.Forced);
            Assert.True(t.RngDrawsInPitch > 0, "1球の解決は必ず乱数を消費する");
            // 見送りの球はスイングしていない。空振り/ファウル/インプレーは必ず振っている。
            if (t.Kind is PitchKind.Ball or PitchKind.CalledStrike) Assert.False(t.Swung);
            if (t.Kind is PitchKind.SwingingStrike or PitchKind.Foul or PitchKind.InPlay) Assert.True(t.Swung);
            // 打球データは「スイング接触の InPlay/Foul」のときだけ載る。バント/スクイズの InPlay は
            // BattedBall を生成しない（BuntResolver/SqueezeResolver は打球速度を持たない）ため観測も null。
            // よって「載っているなら接触打球で妥当な値」「見送り球には決して載らない」を検証する。
            if (t.ExitVelocityKmh is { } ev)
            {
                Assert.InRange(ev, 1.0, 250.0);
                Assert.True(t.Kind is PitchKind.InPlay or PitchKind.Foul);
            }
            if (t.Kind is PitchKind.Ball or PitchKind.CalledStrike or PitchKind.SwingingStrike)
                Assert.Null(t.ExitVelocityKmh);
        }

        // 見送りストライクはゾーン内、ボールはゾーン外（判定と観測が食い違っていない）。ただし縁から ±帯の見送りは球審が確率で
        // 判定する（フレーミング・issue #2072）＝内外と食い違ってよいのは、判定の確率（途中の袋の edge_strike_p）が載った球だけ。
        static bool EdgeCall(PitchTrace t) => t.Mids.TryGet("edge_strike_p", out _);
        Assert.All(sink.Pitches.Where(t => t.Kind == PitchKind.CalledStrike && !EdgeCall(t)), t => Assert.True(t.InZone));
        Assert.All(sink.Pitches.Where(t => t.Kind == PitchKind.Ball && !t.Swung && !EdgeCall(t)), t => Assert.False(t.InZone));
    }

    /// <summary>観測カウントが実況カウント（PitchRecord の解決後の値）と整合すること。</summary>
    [Fact]
    public void Trace_CountBeforePitchMatchesPitchLog()
    {
        var sink = new RecordingTraceSink();
        var result = GameEngine.Play(Team("A"), Team("H"),
            new GameContext { CaptureTrace = true, TraceSink = sink }, new Xoshiro256Random(11UL));

        var idx = 0;
        foreach (var e in result.Log)
        {
            var balls = 0;
            var strikes = 0;
            foreach (var rec in e.PitchLog!)
            {
                var t = sink.Pitches[idx++];
                Assert.Equal(balls, t.BallsBefore);
                Assert.Equal(strikes, t.StrikesBefore);
                Assert.Equal(rec.Kind, t.Kind);
                Assert.Equal(rec.PitchType, t.PlanType);
                Assert.Equal(rec.LocationX, t.ActualX);
                balls = rec.BallsAfter;
                strikes = rec.StrikesAfter;
            }
        }
        Assert.Equal(sink.Pitches.Count, idx);
    }

    [Fact]
    public void Trace_PlateAppearanceRecordsMatchTheLog()
    {
        var sink = new RecordingTraceSink();
        var result = GameEngine.Play(Ai("A"), Ai("H"),
            new GameContext { CaptureTrace = true, TraceSink = sink }, new Xoshiro256Random(23UL));

        for (var i = 0; i < result.Log.Count; i++)
        {
            Assert.Equal(result.Log[i].Result, sink.PlateAppearances[i].Result);
            Assert.Equal(result.Log[i].RunsScored, sink.PlateAppearances[i].Rbi);
            Assert.Equal(result.Log[i].Pitches, sink.PlateAppearances[i].Pitches);
            Assert.InRange(sink.PlateAppearances[i].OutsAfter, 0, 3);
        }
    }

    /// <summary>フラグだけ立ててシンクを渡さなければ観測は走らない（＝両方揃ったときだけ）。</summary>
    [Fact]
    public void CaptureTrace_WithoutSink_IsInert()
    {
        var ctx = new GameContext { CaptureTrace = true };
        Assert.False(ctx.TracingEnabled);
        Assert.Equal(
            GameResultDigest.Sha256Of(GameEngine.Play(Team("A"), Team("H"), new GameContext(), new Xoshiro256Random(5UL))),
            GameResultDigest.Sha256Of(GameEngine.Play(Team("A"), Team("H"), ctx, new Xoshiro256Random(5UL))));
    }

    /// <summary>製品コード（既定 GameContext）は観測オフ＝統計シムはゼロコスト（設計書17 §8）。</summary>
    [Fact]
    public void DefaultContext_HasTracingOff()
    {
        var ctx = new GameContext();
        Assert.False(ctx.CaptureTrace);
        Assert.Null(ctx.TraceSink);
        Assert.False(ctx.TracingEnabled);
        Assert.False(ctx.ToAtBatContext(new FieldGeometry().StandardAlignment()).CaptureTrace);
    }

    // ===== 名前つきの値の袋（設計書25 §2.5） =====

    private static readonly string[] AlwaysInputs =
        { "contact", "power", "launch", "discipline", "pitcher_control", "pitcher_velocity", "pitcher_extension" };

    /// <summary>どの球にも入力の袋（実効の能力）と途中の袋（解決式の途中の値）が載る。打球が出た球には質と満初速も載る。</summary>
    [Fact]
    public void Trace_PitchesCarryInputAndMidBags()
    {
        var sink = new RecordingTraceSink();
        GameEngine.Play(Ai("A"), Ai("H"), new GameContext { CaptureTrace = true, TraceSink = sink }, new Xoshiro256Random(7UL));

        Assert.NotEmpty(sink.Pitches);
        var withContact = 0;
        foreach (var t in sink.Pitches)
        {
            foreach (var key in AlwaysInputs) Assert.True(t.Inputs.TryGet(key, out _), $"入力の袋に {key} がない");
            // 球威は球種がストレートのとき・キレは変化球のときだけ（有効軸。設計書25 §4.5）。
            Assert.Equal(t.PlanType == PitchType.Fastball, t.Inputs.TryGet("pitcher_stuff", out _));
            Assert.Equal(t.PlanType != PitchType.Fastball, t.Inputs.TryGet("pitcher_sharpness", out _));

            Assert.True(t.Mids.TryGet("reaction_kmh", out var reaction));
            Assert.InRange(reaction, 60.0, 200.0);
            // 投げ方の癖（issue #1975）: 生成前は全員0＝既定のリリース〜本塁・軸は投法ぶんだけ
            Assert.Equal(16.74, t.Mids.GetValue("release_to_plate_m"));
            Assert.True(t.Mids.TryGet("spin_tilt_deg", out var tilt));
            Assert.InRange(tilt, -180.0, 180.0);
            Assert.Equal(0.0, t.Inputs.GetValue("pitcher_extension"));
            if (t.Mids.TryGet("whiff_p", out var whiff)) Assert.InRange(whiff, 0.0, 1.0);

            // 打球の質と満初速は、通常のコンタクトで打球が出た球だけ（バント・ファウルフライ・見送りには無い）。
            if (t.Mids.TryGet("contact_quality", out var quality))
            {
                withContact++;
                Assert.InRange(quality, 0.0, 2.0);
                Assert.True(t.Mids.TryGet("max_exit_kmh", out var maxExit) && maxExit > 0.0);
                Assert.NotNull(t.ExitVelocityKmh);
            }
            if (t.Kind is PitchKind.Ball or PitchKind.CalledStrike or PitchKind.SwingingStrike)
                Assert.False(t.Mids.TryGet("contact_quality", out _));
        }
        Assert.True(withContact > 20, "打球が出た球に質が載っていない");
    }

    /// <summary>入力の袋は、その球に使われた実効の能力そのもの。途中の袋の期待打球角度は係数の式と一致する。</summary>
    [Fact]
    public void Trace_BagValuesMatchTheEffectiveAbilities()
    {
        var field = new FieldGeometry();
        var ctx = new AtBatContext { Fielders = field.StandardAlignment(), CaptureTrace = true };
        var batter = new BatterAttributes { Contact = 63, Power = 41, LaunchTendency = 72, Discipline = 77 };
        var pitcher = new PitcherAttributes { MaxVelocityKmh = 141, Control = 58, Repertoire = new[] { PitchSlot.FastballOf(66) } };

        var session = AtBatSession.Begin(batter, pitcher, ctx);
        var rng = new Xoshiro256Random(3UL);
        while (!session.IsComplete) session.ThrowNextPitch(rng);

        Assert.NotEmpty(session.PitchTraces);
        foreach (var t in session.PitchTraces)
        {
            Assert.Equal(63, t.Inputs.GetValue("contact"));
            Assert.Equal(41, t.Inputs.GetValue("power"));
            Assert.Equal(72, t.Inputs.GetValue("launch"));
            Assert.Equal(77, t.Inputs.GetValue("discipline"));
            Assert.Equal(58, t.Inputs.GetValue("pitcher_control"));
            Assert.Equal(141, t.Inputs.GetValue("pitcher_velocity"));
            Assert.Equal(66, t.Inputs.GetValue("pitcher_stuff"));
            Assert.Equal(new KokoSim.Engine.Match.Batting.BattingCoefficients().MeanLaunchAngle(72), t.Mids.GetValue("mean_launch_angle"), 9);
            Assert.InRange(t.Mids.GetValue("whiff_p"), 0.0, 1.0);
        }
    }

    /// <summary>観測が無効なら袋は作られない（打席には観測レコードが1件も無い）。レコードの袋は既定で空・JSON にも出ない。</summary>
    [Fact]
    public void Trace_Disabled_NoBagsAreBuilt()
    {
        var ctx = new AtBatContext { Fielders = new FieldGeometry().StandardAlignment() };
        Assert.False(ctx.CaptureTrace);
        var session = AtBatSession.Begin(BatterAttributes.LeagueAverage, PitcherAttributes.LeagueAverage, ctx);
        var rng = new Xoshiro256Random(5UL);
        while (!session.IsComplete) session.ThrowNextPitch(rng);
        Assert.Empty(session.PitchTraces);

        var bare = new PitchTrace();
        Assert.Empty(bare.Inputs);
        Assert.Empty(bare.Mids);
        var json = TraceJson.Pitch(bare);
        Assert.DoesNotContain("\"in\":", json);
        Assert.DoesNotContain("\"mid\":", json);
    }

    /// <summary>JSONL は袋の名前をそのままキーにして追加順に出す。同じ名前を足すと値が置き換わる（位置は最初のまま）。</summary>
    [Fact]
    public void TraceJson_WritesBagsInInsertionOrderWithTheNamesAsKeys()
    {
        var t = new PitchTrace
        {
            Inputs = new TraceBag().Add("zeta", 1.5).Add("alpha", 2).Add("zeta", 3.25),
            Mids = new TraceBag().Add("whiff_p", 0.12345678).Add("bad", double.NaN),
        };
        var json = TraceJson.Pitch(t);
        Assert.Contains("\"in\":{\"zeta\":3.25,\"alpha\":2}", json);
        Assert.Contains("\"mid\":{\"whiff_p\":0.1235,\"bad\":null}", json);
    }

    private static GameResult RunTraced(string card, ulong seed, IDebugTraceSink sink)
    {
        var rng = new Xoshiro256Random(seed);
        GameContext Ctx(GameContext baseCtx) => baseCtx with { CaptureTrace = true, TraceSink = sink };
        switch (card)
        {
            case "avg":
                return GameEngine.Play(Team("A"), Team("H"), Ctx(new GameContext()), rng);
            case "tactics":
                return GameEngine.Play(
                    Team("A") with { Tactics = new StandardTacticsBrain() },
                    Team("H") with { Tactics = new StandardTacticsBrain() },
                    Ctx(new GameContext()), rng);
            case "modern":
                return GameEngine.Play(Team("A"), Team("H"),
                    Ctx(new GameContext { TieBreakEnabled = true, TieBreakStartInning = 10, MercyRuleEnabled = true }), rng);
            case "pitch-tactics":
                return GameEngine.Play(Ai("A"), Ai("H"), Ctx(new GameContext()), rng);
            default:
                throw new System.ArgumentOutOfRangeException(nameof(card), card, "unknown card");
        }
    }
}
