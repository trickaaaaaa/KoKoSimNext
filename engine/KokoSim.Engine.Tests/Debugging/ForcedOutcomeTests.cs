using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 設計書17 F4（強制発動＋シーク）の受け入れ:
///  - 全 <see cref="ForcedOutcome"/> が1回で発動し、下流（進塁・記録・タイムライン）が破綻しない
///  - 強制した試合は <see cref="GameResult.HasForcedOutcomes"/> が立ち、digest・統計から外せる
///  - 強制しない試合は従来と1ビットも変わらない
///  - pitch粒度シークの往復で同一トレースになる
/// </summary>
public sealed class ForcedOutcomeTests
{
    /// <summary>稀プレー系のゲートを開けた文脈（既定オフのままだと強制しても発火機会が来ない）。</summary>
    private static GameContext RarePlayContext() => new()
    {
        Baserunning = new BaserunningCoefficients
        {
            // 強制発動の対象ゲートは Apply() が 1.0 に寄せるが、素の確率が0のままだと
            // 「そもそも分岐に入らない」ガードに阻まれる箇所があるため、検証用に開けておく。
            DropThirdStrikeReachProb = 0.05,
            WildPitchProb = 0.01,
            FieldersChoiceProb = 0.05,
            DoubleStealThirdBreakProb = 0.05,
        },
    };

    private static IEnumerable<ForcedOutcome> AllOutcomes()
        => System.Enum.GetValues(typeof(ForcedOutcome)).Cast<ForcedOutcome>().Where(f => f != ForcedOutcome.None);

    /// <summary>
    /// 打席結果を固定する種別。このテスト自身が「宣言どおりの結果になったか」まで見るので、個別テストの表に載せない。
    /// </summary>
    private static bool FixesPa(ForcedOutcome f) => ForcedOutcomes.ToPlateAppearance(f) is not null;

    /// <summary>
    /// 「起きたこと」を見る個別テストがある種別（打席結果を固定する種別は含めない）。<b>新しい種別を足したら、
    /// 個別テストを書いてここへ載せる</b>＝載せ忘れると <see cref="EveryForcedOutcome_HasATestThatChecksWhatHappens"/> が赤になる（issue #3070）。
    /// 走者が要る・打球を探す・失策を引くなど、先頭打者の1打席では起きようがない種別は、下の「全種別の完走」では印しか見えない。
    /// </summary>
    private static readonly Dictionary<ForcedOutcome, string> CheckedBy = new()
    {
        [ForcedOutcome.WildPitch] = "WalkoffTruncationTests・MidPaReliefPitchesTests",
        [ForcedOutcome.DroppedThirdStrike] = "ScenarioStrictnessTests",
        [ForcedOutcome.FieldersChoice] = "EarnedRunRuleTests",
        [ForcedOutcome.DoublePlay] = "RecordKeepingRulesTests",
        [ForcedOutcome.DoubleSteal] = "ForcedOutcomeTests.DoubleSteal_ThirdRunnerBreaksForHomeEverySeed",
        [ForcedOutcome.BuntInPlay] = "BuntForceAdvanceTests・SacrificeBuntStatsTests",
        [ForcedOutcome.SqueezeHomeOut] = "ForcedSqueezeHomeThrowTests",
        [ForcedOutcome.SqueezeHomeSafe] = "ForcedSqueezeHomeThrowTests",
        [ForcedOutcome.ChasedFoulFly] = "ForcedFoulTests",
        [ForcedOutcome.BigFoul] = "ForcedFoulTests",
        [ForcedOutcome.GroundFoul] = "ForcedFoulTests",
        [ForcedOutcome.HighFoul] = "ForcedFoulTests",
        [ForcedOutcome.LinerFoul] = "ForcedFoulTests",
        [ForcedOutcome.LineFoulThird] = "LineFoulTests",
        [ForcedOutcome.LineFoulFirst] = "LineFoulTests",
        [ForcedOutcome.LineFoulFly] = "LineFoulTests",
        [ForcedOutcome.BackstopFoul] = "LineFoulTests",
        [ForcedOutcome.ThroughInfieldLeft] = "ForcedThroughInfieldTests",
        [ForcedOutcome.ThroughInfieldMiddle] = "ForcedThroughInfieldTests",
        [ForcedOutcome.ThroughInfieldRight] = "ForcedThroughInfieldTests",
        [ForcedOutcome.SlowHandleGrounder] = "ForcedThroughInfieldTests",
        [ForcedOutcome.VerySlowHandleGrounder] = "ForcedThroughInfieldTests",
        [ForcedOutcome.RecoveredWildThrowGrounder] = "ForcedThroughInfieldTests",
        [ForcedOutcome.WildThrowFirstGrounder] = "ForcedThroughInfieldTests",
        [ForcedOutcome.InfieldLineOut] = "ForcedThroughInfieldTests",
        [ForcedOutcome.StealSuccess] = "DoubleStealFirstSecondTests・StealStartDelayTraceTests",
        [ForcedOutcome.StealCaught] = "DoubleStealFirstSecondTests・AdvanceUntilInningEndHalfTests",
        [ForcedOutcome.FieldingError] = "ForcedFieldingErrorTests",
        [ForcedOutcome.TunnelError] = "ForcedFieldingErrorTests",
        [ForcedOutcome.InfieldFumbleRecoveredOut] = "ForcedFieldingErrorTests",
        [ForcedOutcome.FirstBaseReceiveError] = "ForcedFieldingErrorTests",
        [ForcedOutcome.BuntFirstBaseLine] = "ForcedBuntLineTests",
        [ForcedOutcome.BuntThirdBaseLine] = "ForcedBuntLineTests",
        [ForcedOutcome.BuntForceOutAtSecond] = "ForcedBuntLineTests・BuntWildForceTests",
        [ForcedOutcome.WildThrowHome] = "WildThrowAtBaseScenarioTests",
        [ForcedOutcome.WildThrowThird] = "WildThrowAtBaseScenarioTests",
        [ForcedOutcome.WildPivotDoublePlay] = "WildThrowAtBaseScenarioTests",
        [ForcedOutcome.WildBuntForce] = "BuntForceAdvanceTests",
        [ForcedOutcome.WildReturnThrow] = "WildThrowAtBaseScenarioTests",
        [ForcedOutcome.OutfieldFumble] = "ForcedFieldingErrorTests",
        [ForcedOutcome.LongOutfieldFumble] = "ForcedFieldingErrorTests",
        [ForcedOutcome.LateRelayToFirst] = "LateRelayScenarioTests",
        [ForcedOutcome.StealWildPitch] = "ForcedOutcomeTests.StealWildPitch_IsAWildPitchOnTheStealingPitch",
        [ForcedOutcome.RunningThrowThird] = "ForcedRunningThrowTests",
        [ForcedOutcome.RunningThrowShort] = "ForcedRunningThrowTests",
        [ForcedOutcome.BareHandThird] = "ForcedRunningThrowTests",
        [ForcedOutcome.BareHandShort] = "ForcedRunningThrowTests",
        [ForcedOutcome.InfieldFlyCaught] = "InfieldFlyTests",
        [ForcedOutcome.InfieldFlyDropped] = "InfieldFlyTests",
    };

    /// <summary>全種別が、打席結果を固定する種別（このテストが見る）か、個別テストの表に載っているか。</summary>
    [Fact]
    public void EveryForcedOutcome_HasATestThatChecksWhatHappens()
    {
        var missing = AllOutcomes().Where(f => !FixesPa(f) && !CheckedBy.ContainsKey(f)).ToList();
        Assert.True(missing.Count == 0,
            "起きたことを見る個別テストが無い種別: " + string.Join(", ", missing)
            + "（個別テストを書いて CheckedBy に載せる）");
        Assert.All(CheckedBy.Keys, f => Assert.False(FixesPa(f), $"{f}: 打席結果を固定する種別は表に載せない"));   // 打席結果を固定する種別は表に載せない
        Assert.Empty(CheckedBy.Keys.Except(AllOutcomes()));
    }

    /// <summary>
    /// 全 ForcedOutcome について、予約が1回だけ使われ（<see cref="GameResult.HasForcedOutcomes"/>・トレースの Forced）、
    /// 試合が最後まで完走すること。先頭打者（走者なし）の1打席で試すので、走者や打球の形が要る種別は<b>発動した中身までは見ない</b>
    /// （起きたことは <see cref="CheckedBy"/> の個別テストが見る）。打席結果を固定する種別は、宣言どおりの結果になったかまで確認する。
    /// </summary>
    [Fact]
    public void EveryForcedOutcome_ReservationIsUsedOnceAndTheGameRunsToTheEnd()
    {
        foreach (var f in AllOutcomes())
        {
            var sink = new RecordingTraceSink();
            var ctx = RarePlayContext() with { CaptureTrace = true, TraceSink = sink, CaptureTimelines = true };
            var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), ctx, 7UL);

            prog.ForceNext(f);
            prog.Advance();                       // 強制が効く打席
            var forcedPa = prog.Current;
            Assert.NotNull(forcedPa);

            var result = prog.FinishRemaining();  // 残りを最後まで流す（下流が破綻しないこと）

            Assert.True(result.HasForcedOutcomes, $"{f}: HasForcedOutcomes が立っていない");
            Assert.Contains(sink.PlateAppearances, t => t.Forced);
            Assert.True(result.Log.Count > 0);
            Assert.True(result.InningsPlayed >= 9);

            if (ForcedOutcomes.ToPlateAppearance(f) is { } expected)
            {
                Assert.Equal(expected, forcedPa!.Result);
                // 打席結果固定は投球ループごとスキップする（敬遠と同じ＝投球数0）。
                Assert.Equal(0, result.Log[0].Pitches);
            }
        }
    }

    /// <summary>
    /// 一・三塁の重盗（<see cref="ForcedOutcome.DoubleSteal"/>）。二盗の送球中に三塁走者が本塁を突く分岐を、毎回通す
    /// （強制しなければ素の確率で数%＝強制の分岐を消すと数が大きく減る）。
    /// </summary>
    [Fact]
    public void DoubleSteal_ThirdRunnerBreaksForHomeEverySeed()
    {
        var thrown = 0;
        var breaks = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"),
                RarePlayContext() with { CaptureTimelines = true, CapturePitches = true }, seed,
                new ScenarioStart { Inning = 1, IsTop = true, Outs = 0, OnFirst = true, OnThird = true });
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetStealAttempt(offenseIsAway: true, StartType.Normal, StealTarget.Second);
            prog.ForceNext(ForcedOutcome.DoubleSteal);
            prog.AdvancePitch();
            thrown++;
            breaks += prog.BuildResult().DoubleStealThirdBreakCount;
        }
        Assert.True(thrown >= 25, $"{thrown} 球");
        // 打たれた球などで盗塁が解決しない球もある＝大半で起きること。強制しない素の確率は5%なので、分岐を消すと大きく割れる。
        Assert.True(breaks >= thrown * 3 / 4, $"本塁を突いた {breaks} / {thrown}");
    }

    /// <summary>盗塁した球が暴投になる（<see cref="ForcedOutcome.StealWildPitch"/>）。暴投が記録され、走者は二塁へ進んでいる。</summary>
    [Fact]
    public void StealWildPitch_IsAWildPitchOnTheStealingPitch()
    {
        var thrown = 0;
        var wild = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"),
                RarePlayContext() with { CaptureTimelines = true, CapturePitches = true }, seed,
                new ScenarioStart { Inning = 1, IsTop = true, Outs = 0, OnFirst = true });
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetStealAttempt(offenseIsAway: true, StartType.Normal, StealTarget.Second);
            prog.ForceNext(ForcedOutcome.StealWildPitch);
            prog.AdvancePitch();
            thrown++;
            var r = prog.BuildResult();
            if (r.WildPitchCount > 0 && !prog.LastPitch!.BaseFirst) wild++;
        }
        Assert.True(thrown >= 25, $"{thrown} 球");
        Assert.True(wild >= thrown / 2, $"暴投 {wild} / {thrown}");
    }

    /// <summary>強制発動しない限り、結果は従来と1ビットも変わらない（既定パスの不変）。</summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(17UL)]
    public void WithoutForcing_ResultIsUnchanged(ulong seed)
    {
        var baseline = GameResultDigest.Sha256Of(DeterminismCards.Run("avg", seed));
        var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), seed);
        var result = prog.FinishRemaining();

        Assert.False(result.HasForcedOutcomes);
        Assert.Null(result.ScenarioId);
        Assert.Equal(baseline, GameResultDigest.Sha256Of(result));
    }

    /// <summary>強制は「次の1打席」に一度きり効く（次の打席には残らない）。</summary>
    [Fact]
    public void Force_AppliesToTheNextPlateAppearanceOnly()
    {
        var sink = new RecordingTraceSink();
        var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"),
            new GameContext { CaptureTrace = true, TraceSink = sink }, 5UL);

        prog.ForceNext(ForcedOutcome.HomeRun);
        prog.Advance();
        Assert.Equal(PlateAppearanceResult.HomeRun, prog.Current!.Result);

        prog.Advance();
        prog.Advance();
        Assert.Equal(1, sink.PlateAppearances.Count(t => t.Forced));
    }

    [Fact]
    public void ForcedOutcome_ParsesFromStringCaseInsensitively()
    {
        Assert.True(ForcedOutcomes.TryParse("WildPitch", out var a));
        Assert.Equal(ForcedOutcome.WildPitch, a);
        Assert.True(ForcedOutcomes.TryParse("homerun", out var b));
        Assert.Equal(ForcedOutcome.HomeRun, b);
        Assert.False(ForcedOutcomes.TryParse("Balk", out _));      // 意図的に持たない種別
        Assert.False(ForcedOutcomes.TryParse("", out _));
        Assert.False(ForcedOutcomes.TryParse("999", out _));       // 数値からの素通しを許さない
    }

    // ===== シーク（設計書17 §6.2）=====

    /// <summary>pitch粒度シークの往復（進む→戻る→進む）で同一トレースになる。</summary>
    [Theory]
    [InlineData(3UL)]
    [InlineData(11UL)]
    public void PitchLevelSeek_RoundTripsToTheSameTrace(ulong seed)
    {
        static List<string> TraceOf(ulong s, System.Action<MatchProgression> drive)
        {
            var sink = new RecordingTraceSink();
            var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"),
                new GameContext { CaptureTrace = true, TraceSink = sink }, s);
            drive(prog);
            prog.FinishRemaining();
            return sink.Pitches.Select(t => $"{t.PitchNoInGame}:{t.Kind}:{t.PlanType}:{t.ActualX:F4}").ToList();
        }

        var straight = TraceOf(seed, _ => { });
        var seeked = TraceOf(seed, prog =>
        {
            prog.AdvancePa(12);                 // 進む
            prog.AdvancePitch();
            prog.AdvancePitch();
            prog.SeekTo(5);                     // 戻る（打席境界）
            prog.SeekTo(12, 2);                 // また進む（打席途中＝pitch粒度）
        });

        // SeekTo は先頭から再生し直すので、最後のシーク以降のトレースは「試合1本ぶん」まるごとになる。
        // その塊が、シークせずまっすぐ流したトレースと1件も違わないこと＝往復しても同じ試合。
        var lastRestart = seeked.FindLastIndex(s => s.StartsWith("1:", System.StringComparison.Ordinal));
        Assert.True(lastRestart >= 0, "シーク後の再生が観測されていない");
        Assert.Equal(straight, seeked.Skip(lastRestart).ToList());
    }

    /// <summary>前へシークしてから最後まで流しても、残っていた強制発動が元の打席で当たる（issue #2519）。</summary>
    [Fact]
    public void SeekBackThenFinish_AppliesRemainingForcedOutcome()
    {
        static GameResult Run(bool seek)
        {
            var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), 21UL);
            prog.AdvancePa(10);
            prog.ForceNext(ForcedOutcome.HomeRun);
            prog.AdvancePa(4);
            if (seek) prog.SeekTo(3);
            return prog.FinishRemaining();
        }

        Assert.Equal(GameResultDigest.Sha256Of(Run(false)), GameResultDigest.Sha256Of(Run(true)));
    }

    /// <summary>シークの後に新しい決定を積んだら、残りは捨てる（枝分かれ）。決定の無い試合は不変。</summary>
    [Fact]
    public void SeekBackThenNewDecision_DropsRemaining()
    {
        var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), 21UL);
        prog.AdvancePa(10);
        prog.ForceNext(ForcedOutcome.HomeRun);
        prog.AdvancePa(2);
        prog.SeekTo(3);
        prog.ForceNext(ForcedOutcome.HomeRun);
        prog.FinishRemaining();
        Assert.Single(prog.Save().Decisions);
    }

    /// <summary>決定の無い試合は、シークしてから最後まで流してもシークしない試合と一致する。</summary>
    [Fact]
    public void SeekBackWithoutDecisions_MatchesUninterrupted()
    {
        var full = GameResultDigest.Sha256Of(DeterminismCards.Run("avg", 21UL));
        var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), 21UL);
        prog.AdvancePa(12);
        prog.SeekTo(3);
        Assert.Empty(prog.Save().Decisions);
        Assert.Equal(full, GameResultDigest.Sha256Of(prog.FinishRemaining()));
    }

    /// <summary>
    /// シークで残りの強制発動を持ったまま下書きを始め、残りが捨てられても、下書きの件数と取り消しが効く。
    /// 取り消すと下書き中に積んだ決定だけが消える（issue #2519 のレビュー指摘）。
    /// </summary>
    [Fact]
    public void SeekBack_ThenSubstitutionDraft_CancelRemovesOnlyDraftDecisions()
    {
        var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), 21UL);
        prog.AdvancePa(10);
        prog.ForceNext(ForcedOutcome.HomeRun);
        prog.AdvancePa(3);
        prog.SeekTo(3);
        Assert.Single(prog.Save().Decisions);

        prog.BeginSubstitutionDraft();
        var offenseIsAway = prog.Current is null || prog.Current.IsTop;
        var applied = prog.PinchHitUpcoming(!offenseIsAway ? false : true, 0);
        if (!applied) applied = prog.PinchHitUpcoming(offenseIsAway ? false : true, 0);
        Assert.True(applied, "代打が入らない（前提が崩れた）");
        Assert.Equal(1, prog.SubstitutionDraftCount);
        Assert.Single(prog.Save().Decisions);

        prog.CancelSubstitutionDraft();
        Assert.Empty(prog.Save().Decisions);
        Assert.False(prog.InSubstitutionDraft);
    }

    /// <summary>シークしてから最後まで流した結果は、シークしない実行と完全一致する。</summary>
    [Fact]
    public void SeekThenFinish_MatchesUninterrupted()
    {
        var full = GameResultDigest.Sha256Of(DeterminismCards.Run("avg", 21UL));

        var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), 21UL);
        prog.AdvancePa(20);
        prog.SeekTo(8);
        prog.SeekTo(20);
        var result = prog.FinishRemaining();

        Assert.Equal(full, GameResultDigest.Sha256Of(result));
    }

    [Fact]
    public void AdvanceUntilInningEnd_StopsAtThreeOuts()
    {
        var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), 4UL);
        var moved = prog.AdvanceUntilInningEnd();

        Assert.True(moved >= 3, "3アウト取るには最低3打席かかる");
        Assert.Equal(1, prog.Current!.Inning);
        Assert.True(prog.Current.IsTop);
    }

    /// <summary>再現トークンはシーク位置を指し、同じ場面へ戻せる。</summary>
    [Fact]
    public void ReproToken_TracksTheCurrentPosition()
    {
        var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), 31UL);
        prog.AdvancePa(14);

        var token = prog.ReproToken();
        Assert.NotNull(token);
        Assert.Equal(14, token!.Value.PlateAppearance);
        Assert.True(token.Value.Verify(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext()));

        var resumed = GameReplay.Restore(DeterminismCards.Team("A"), DeterminismCards.Team("H"),
            new GameContext(), token.Value.ToSaveState());
        while (resumed.Steps.MoveNext()) { }

        Assert.Equal(
            GameResultDigest.Sha256Of(DeterminismCards.Run("avg", 31UL)),
            GameResultDigest.Sha256Of(GameEngine.BuildResult(resumed.Progress)));
    }
}
