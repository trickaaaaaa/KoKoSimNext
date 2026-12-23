using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Debugging;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// 守備の構えの札（内野前進・バントシフト・とばしていけ 等）の効きが、判定の全部へ届いているか（issue #2461 #2462 #2465 #2466）。
///
/// <para>画面の札は「1球の口」（<see cref="MatchProgression.SetPitchDefenseOverride"/>）を采配窓ごとに予約し直して
/// 「解除するまで続く」を保つ（#492）。以前は守備位置と球速にしか届かず、疲労・本塁の判定・盗塁・相手AIの読みが
/// 打席の頭の指示のままだった。ここでは打席の頭に載る口（<see cref="MatchProgression.SetStandingDefense"/>）で敷いた試合と
/// <b>最後まで1ビットも同じ</b>になることを見る＝どこか1か所でも読み落とせば赤になる。</para>
/// </summary>
public sealed class DefenseStanceEffectTests
{
    private static readonly ulong[] Seeds = { 1, 2, 3, 4, 5, 6 };

    /// <summary>後攻＝自校（采配AIなし＝プレイヤー）、先攻＝相手AI。守備は1回表から。</summary>
    private static MatchProgression NewGame(ulong seed, ITacticsBrain? opponent = null, RecordingTraceSink? trace = null)
    {
        var (away, home) = Teams(seed, opponent);
        return new MatchProgression(away, home, Context(trace), seed);
    }

    private static (Team Away, Team Home) Teams(ulong seed, ITacticsBrain? opponent = null)
    {
        var rng = new Xoshiro256Random(seed);
        var away = StrengthTeamFactory.Create(62.0, "相手校", rng.Fork(1))
            with { Tactics = opponent ?? EnemyAiFactory.BrainFor(new AiProfile(65, 4, SchoolStyle.Standard), System.Array.Empty<ManagerTrait>()) };
        return (away, StrengthTeamFactory.Create(58.0, "自校", rng.Fork(2)));
    }

    private static GameContext Context(RecordingTraceSink? trace = null) => new()
    {
        CapturePitches = true, CaptureTimelines = true, CaptureTrace = trace is not null, TraceSink = trace,
    };

    /// <summary>画面と同じ順序: 窓が開くたび、自校が守備ならいまの札を次の1球へ予約し直す。</summary>
    private static GameResult PlayReReserving(MatchProgression prog, System.Action<MatchProgression> reserve)
    {
        for (var guard = 0; guard < 20000; guard++)
        {
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            if (r == AdvancePitchResult.Pitch && prog.CurrentAtBat is { IsTop: true }) reserve(prog);
        }
        return prog.BuildResult();
    }

    private static GameResult PlayStanding(MatchProgression prog, System.Action<MatchProgression> set)
    {
        set(prog);
        while (prog.AdvancePitch() != AdvancePitchResult.Finished) { }
        return prog.BuildResult();
    }

    private static string Sha(GameResult r) => GameResultDigest.Sha256Of(r);

    [Theory]
    [InlineData("push")]
    [InlineData("coast")]
    [InlineData("infield-in")]
    [InlineData("outfield-deep")]
    [InlineData("breaking")]
    [InlineData("bunt-shift")]
    public void PerPitchStance_ReReservedEachWindow_EqualsStandingStance(string card)
    {
        bool? shift = card == "bunt-shift" ? true : null;
        var (policy, gear, infield, outfield) = card switch
        {
            "push" => ((PitchPolicy?)null, (PitcherGear?)PitcherGear.Push, (DefenseDepth?)null, (DefenseDepth?)null),
            "coast" => (null, PitcherGear.Coast, null, null),
            "infield-in" => (null, null, DefenseDepth.In, null),
            "outfield-deep" => (null, null, null, DefenseDepth.Deep),
            "breaking" => (PitchPolicy.BreakingHeavy, null, null, null),
            _ => (null, null, null, null),
        };
        var differs = new List<ulong>();
        var untouched = 0;
        foreach (var seed in Seeds)
        {
            var standing = Sha(PlayStanding(NewGame(seed), p => p.SetStandingDefense(false, policy, gear, infield, outfield, shift)));
            var perPitch = Sha(PlayReReserving(NewGame(seed), p => p.SetPitchDefenseOverride(true, policy, gear, infield, outfield, shift)));
            if (standing != perPitch) differs.Add(seed);
            if (standing == Sha(PlayStanding(NewGame(seed), _ => { }))) untouched++;
        }
        Assert.True(untouched < Seeds.Length, $"{card}: 敷いても結果が一度も変わらない＝この検査が空振りしている");
        Assert.True(differs.Count == 0, $"{card}: 毎球予約し直した試合が、敷いたままの試合とずれる（シード {string.Join(",", differs)}）");
    }

    /// <summary>
    /// 高速モード（issue #2466）: 札を1球の口で敷いていた試合が、途中から常時方針へ渡して一気に進めても同じ結果になり、
    /// 通常へ戻して方針を外したら後に残らない。画面（MatchLiveController.SetFastMode）と同じ順に呼ぶ。
    /// </summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    [InlineData(4UL)]
    public void HandingTheStanceToStandingForFastMode_KeepsTheGame_AndLeavesNothingBehind(ulong seed)
    {
        void Reserve(MatchProgression p) => p.SetPitchDefenseOverride(true, null, PitcherGear.Push, DefenseDepth.In, null, true);
        var normal = Sha(PlayReReserving(NewGame(seed), Reserve));

        var prog = NewGame(seed);
        var windows = 0;
        while (windows < 37)   // 打席の途中を含む半端な位置まで通常の速さで進める
            if (prog.AdvancePitch() == AdvancePitchResult.Pitch)
            {
                windows++;
                if (prog.CurrentAtBat is { IsTop: true }) Reserve(prog);
            }
        prog.SetStandingDefense(false, null, PitcherGear.Push, DefenseDepth.In, null, true);   // 高速へ
        for (var half = 0; half < 6; half++) prog.AdvanceUntilInningEnd();
        prog.SetStandingDefense(false, null, null, null, null);                                // 通常へ戻す
        var mixed = PlayReReserving(prog, Reserve);
        Assert.Equal(normal, Sha(mixed));

        // 決定列からの解き直しでも同じ（バントシフトを含む方針が保存で落ちない）
        var (away, home) = Teams(seed);
        var resumed = GameReplay.Restore(away, home, Context(), prog.Save());
        while (resumed.Steps.MoveNext()) { }
        Assert.Equal(normal, Sha(GameEngine.BuildResult(resumed.Progress)));
    }

    /// <summary>通常へ戻して札も消したら、方針は残らない＝以降は敷いていない守備に戻る。</summary>
    [Fact]
    public void ClearingTheStandingStance_StopsItsEffect()
    {
        var sink = new RecordingTraceSink();
        var prog = NewGame(3, trace: sink);
        prog.SetStandingDefense(false, null, PitcherGear.Push, DefenseDepth.In, null, true);
        prog.AdvanceUntilInningEnd();
        Assert.All(sink.Pitches.Where(t => t.IsTop), t => Assert.Equal(PitcherGear.Push, t.Gear));
        prog.SetStandingDefense(false, null, null, null, null);
        var before = sink.Pitches.Count;
        for (var half = 0; half < 2; half++) prog.AdvanceUntilInningEnd();
        var after = sink.Pitches.Skip(before).Where(t => t.IsTop).ToList();
        Assert.NotEmpty(after);
        Assert.All(after, t => Assert.Equal(PitcherGear.Normal, t.Gear));
    }

    /// <summary>「とばしていけ」はスタミナを1.6倍使う（設計書02 §1.1f）。打席の途中で点けたら、点けた球だけに掛かる。</summary>
    [Fact]
    public void Push_CostsStamina_OnlyForThePitchesItWasOn()
    {
        var factor = new PitchingCoefficients().GearPushStaminaFactor;
        var sink = new RecordingTraceSink();
        var prog = NewGame(3, trace: sink);
        for (var guard = 0; guard < 400; guard++)
        {
            var r = prog.AdvancePitch();
            Assert.NotEqual(AdvancePitchResult.Finished, r);
            // 1球投げた後（カウントの和が1）の窓でだけ点ける＝同じ打席に点けた球と点けていない球が混ざる
            if (r == AdvancePitchResult.Pitch && prog.CurrentAtBat is { IsTop: true } at && at.Balls + at.Strikes == 1)
                prog.SetPitchDefenseOverride(true, null, PitcherGear.Push, null, null);
            // 球数と疲労は打席の確定でまとめて足される＝打席の終わりで比べる
            if (r == AdvancePitchResult.PlateAppearance && prog.Current!.IsTop && sink.Pitches.Count(t => t.IsTop) >= 25) break;
        }
        var thrown = sink.Pitches.Where(t => t.IsTop).ToList();
        var pushed = thrown.Count(t => t.Gear == PitcherGear.Push);
        Assert.True(pushed >= 3 && pushed < thrown.Count, $"点けた球と点けていない球の両方が要る（{pushed}/{thrown.Count}）");
        Assert.Equal(thrown.Count + pushed * (factor - 1.0), Home(prog).FatiguePitches, 6);
    }

    /// <summary>
    /// 相手AIは、プレイヤーが打席の頭の窓で敷いた守備を見てサインを決める（設計書12 §5.2: 内野が前ならスクイズを控える。
    /// バントシフトなら一塁手がベースを離れている）。敷いていなければ普通の守備に見える。
    /// </summary>
    [Fact]
    public void OpponentBrain_SeesTheStanceReservedAtTheHeadWindow()
    {
        var seen = new List<(DefenseDepth Infield, bool Held)>();
        var prog = NewGame(5, new WatchingBrain(s => seen.Add((s.OpponentInfield, s.OpponentFirstBaseHeld))));
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());        // 1人目の頭の窓
        prog.SetPitchDefenseOverride(true, null, null, DefenseDepth.In, null, buntShift: true);
        while (prog.AdvancePitch() == AdvancePitchResult.Pitch && seen.Count == 0) { }
        Assert.Equal((DefenseDepth.In, false), seen[0]);

        seen.Clear();
        var plain = NewGame(5, new WatchingBrain(s => seen.Add((s.OpponentInfield, s.OpponentFirstBaseHeld))));
        while (seen.Count == 0) plain.AdvancePitch();
        Assert.Equal((DefenseDepth.Normal, true), seen[0]);
    }

    // ── 場面を直接作って、札がその判定へ届いているかを1つずつ見る ──

    /// <summary>1死満塁の内野ゴロ。内野前進なら本塁で封殺の勝負になる（設計書09 §2.1）＝本塁のアウトが生まれる。</summary>
    [Fact]
    public void InfieldIn_BasesLoaded_GetsOutsAtHome()
    {
        var loaded = new ScenarioStart { Inning = 5, IsTop = true, Outs = 1, OnFirst = true, OnSecond = true, OnThird = true };
        int withCard = 0, without = 0;
        for (ulong seed = 1; seed <= 300; seed++)
        {
            withCard += HomeOutsInOnePlateAppearance(seed, loaded, DefenseDepth.In);
            without += HomeOutsInOnePlateAppearance(seed, loaded, null);
        }
        Assert.True(withCard >= 10, $"内野前進を敷いた満塁で、本塁のアウトが {withCard}/300 しか無い");
        Assert.True(withCard > without, $"内野前進（{withCard}）が普通の守備（{without}）より本塁で刺せていない");
    }

    /// <summary>撮影用の場面（infield-in-home-force-lab）: 同じ遊ゴロで、札を点ければ本塁で封殺・点けなければ本塁へ投げない。</summary>
    [Fact]
    public void InfieldInScenario_ThrowsHomeOnlyWithTheCard()
    {
        Assert.True(KokoSim.Config.DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet("infield-in-home-force-lab", out var def));
        Assert.True(ThrowsHomeForTheOut(def, card: true), "内野前進を点けても本塁で刺していない");
        Assert.False(ThrowsHomeForTheOut(def, card: false), "札が無いのに本塁へ投げている");
    }

    private static bool ThrowsHomeForTheOut(ScenarioDefinition def, bool card)
    {
        var built = ScenarioBuilder.Build(def, Context(), 1UL);
        var prog = new MatchProgression(built.Away with { Tactics = null }, built.Home with { Tactics = null }, built.Ctx, built.Seed, built.Start);
        Assert.True(ForcedOutcomes.TryParse(def.Force, out var force));
        prog.ForceNext(force);
        while (prog.AdvancePitch() == AdvancePitchResult.Pitch)
            if (card) prog.SetPitchDefenseOverride(true, null, null, DefenseDepth.In, null);
        return prog.BuildResult().HomePlayOuts > 0;
    }

    private static int HomeOutsInOnePlateAppearance(ulong seed, ScenarioStart start, DefenseDepth? infield)
    {
        var prog = ScenarioGame(seed, start);
        AdvancePitchResult r;
        while ((r = prog.AdvancePitch()) == AdvancePitchResult.Pitch)
            if (infield is not null) prog.SetPitchDefenseOverride(true, null, null, infield, null);
        return prog.BuildResult().HomePlayOuts;
    }

    /// <summary>
    /// バントシフトの代償（設計書09 §2.1a）: 一塁手がベースを離れるので、二盗の走者は大きく出られる。
    /// 同じ種なら引く乱数は同じ＝シフトを敷いて盗塁死に変わることは無く、成功に変わる試合が出る。
    /// 既定の差は0.1m（約0.013秒）と小さく数百回では成否が動かないので、差を大きくした係数で「判定へ届いているか」を見る。
    /// </summary>
    [Fact]
    public void BuntShift_LetsTheRunnerStealSecondMoreEasily()
    {
        var onFirst = new ScenarioStart { Inning = 5, IsTop = true, OnFirst = true };
        int turnedSafe = 0, turnedOut = 0;
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var plain = StealSucceeds(seed, onFirst, shift: false);
            var shifted = StealSucceeds(seed, onFirst, shift: true);
            if (plain is null || shifted is null) continue;   // 打球・ファウルで盗塁そのものが取り消された球
            if (plain == false && shifted == true) turnedSafe++;
            if (plain == true && shifted == false) turnedOut++;
        }
        Assert.Equal(0, turnedOut);
        Assert.True(turnedSafe >= 3, $"バントシフトを敷いても二盗の成否がほとんど変わらない（{turnedSafe}/200）");
    }

    private static bool? StealSucceeds(ulong seed, ScenarioStart start, bool shift)
    {
        var held = new BaserunningCoefficients() with { StealHeldAtFirstLeadReductionM = 2.0 };
        var prog = ScenarioGame(seed, start, Context() with { Baserunning = held });
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());
        if (shift) prog.SetPitchDefenseOverride(true, null, null, buntShift: true);
        prog.SetStealAttempt(true, StartType.Normal, StealTarget.Second);
        prog.AdvancePitch();
        return prog.BuildResult().StealLog.LastOrDefault()?.Success;
    }

    /// <summary>バントの絵は、判定が使った配置（一・三塁手が前に出たシフト）から動き出す。</summary>
    [Fact]
    public void BuntShift_PictureStartsFromTheShiftedPositions()
    {
        var onFirst = new ScenarioStart { Inning = 5, IsTop = true, OnFirst = true };
        var checkedPlays = 0;
        for (ulong seed = 1; seed <= 60 && checkedPlays < 5; seed++)
        {
            var perPitch = ThirdBasemanStartOnBunt(seed, onFirst, p => p.SetPitchDefenseOverride(true, null, null, buntShift: true), null);
            if (perPitch is null) continue;
            var standing = ThirdBasemanStartOnBunt(seed, onFirst, null, p => p.SetStandingDefense(false, null, null, null, null, true));
            var plain = ThirdBasemanStartOnBunt(seed, onFirst, null, null);
            Assert.Equal(standing, perPitch);
            if (plain is not null) Assert.NotEqual(plain, perPitch);
            checkedPlays++;
        }
        Assert.True(checkedPlays >= 5, $"バントで決着した打席が足りない（{checkedPlays}）");
    }

    private static PlaybackVec? ThirdBasemanStartOnBunt(
        ulong seed, ScenarioStart start, System.Action<MatchProgression>? eachWindow, System.Action<MatchProgression>? atStart)
    {
        var prog = ScenarioGame(seed, start);
        atStart?.Invoke(prog);
        while (prog.AdvancePitch() == AdvancePitchResult.Pitch)
        {
            eachWindow?.Invoke(prog);
            prog.SetPitchBattingOverride(true, PitchBattingOverride.Bunt);
        }
        var play = prog.Current?.Play;
        return play?.Starts is { } starts && play.Caps.Any(c => c.Text.Contains("バント"))
            ? starts[KokoSim.Engine.Match.Field.FieldPosition.ThirdBase] : null;
    }

    private static MatchProgression ScenarioGame(ulong seed, ScenarioStart start, GameContext? ctx = null)
    {
        var (away, home) = Teams(seed);
        return new MatchProgression(away with { Tactics = null }, home, ctx ?? Context(), seed, start);
    }

    private static TeamState Home(MatchProgression prog)
        => ((GameProgress)typeof(MatchProgression).GetField("_p", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(prog)!).Home;

    /// <summary>何もサインを出さず、渡された状況だけを控える攻撃側の采配。</summary>
    private sealed class WatchingBrain : ITacticsBrain
    {
        private readonly System.Action<TacticsSituation> _see;
        public WatchingBrain(System.Action<TacticsSituation> see) => _see = see;
        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) { _see(s); return OffensiveSign.Swing; }
        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng) => DefensiveTactics.Default;
        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;
        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng) => null;
    }
}
