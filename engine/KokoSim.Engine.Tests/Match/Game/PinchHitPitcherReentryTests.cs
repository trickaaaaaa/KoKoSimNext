using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Engine.Replay;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 代打で退いた投手が、攻守交代の間の継投操作で戻らない（リエントリー禁止・issue #2477）。
/// 継投の入口（ChangePitcherTo／RelieveWith／ConvertPitcherAndRelieve）が先に代打の選手をマウンドへ上げる。
/// </summary>
public sealed class PinchHitPitcherReentryTests
{
    private static Player At(FieldPosition pos, string name)
        => new() { Position = pos, Name = name, Contact = 50 };

    private static Player Pit(string name)
        => At(FieldPosition.Pitcher, name) with { Pitching = PitcherAttributes.LeagueAverage };

    /// <summary>投手が1番（打順の先頭）。代打X（控え野手）と控え投手Rがいる。</summary>
    private static TeamState Make(out Player x, out Player r)
    {
        x = At(FieldPosition.LeftField, "代打X");
        r = Pit("控え投手R");
        var order = new List<Player>
        {
            Pit("先発P"), At(FieldPosition.Catcher, "捕"), At(FieldPosition.FirstBase, "一"),
            At(FieldPosition.SecondBase, "二"), At(FieldPosition.ThirdBase, "三"), At(FieldPosition.Shortstop, "遊"),
            At(FieldPosition.LeftField, "左"), At(FieldPosition.CenterField, "中"), At(FieldPosition.RightField, "右"),
        };
        var state = new TeamState(new Team
        {
            Name = "T", BattingOrder = order, PitcherSlot = 0, Reserves = new List<Player> { x, r },
        });
        Assert.True(state.PinchHitNext(x));
        Assert.True(state.IsRetired(state.CurrentPitcher));
        return state;
    }

    private static void AssertNobodyReentered(TeamState s)
    {
        Assert.DoesNotContain(s.CurrentLineup, p => p.Name == "先発P");
        Assert.NotEqual("先発P", s.CurrentPitcher.Name);
    }

    [Fact]
    public void ChangePitcherTo_FromPinchHitter_RetiresPinchHitter()
    {
        var s = Make(out var x, out var r);
        Assert.True(s.ChangePitcherTo(r));
        Assert.Equal("控え投手R", s.CurrentPitcher.Name);
        Assert.True(s.IsRetired(x));
        AssertNobodyReentered(s);
    }

    [Fact]
    public void RelieveWith_FielderSwap_DoesNotBringBackRetiredPitcher()
    {
        var s = Make(out var x, out _);
        var cf = s.CurrentLineup.First(p => p.Name == "中");
        Assert.True(s.RelieveWith(cf, allowBenchBackfill: false));
        Assert.Equal("中", s.CurrentPitcher.Name);
        AssertNobodyReentered(s);
        Assert.Contains(s.CurrentLineup, p => p.Name == "代打X");   // Xは守備に回って残る
    }

    [Fact]
    public void ConvertPitcherAndRelieve_DoesNotBringBackRetiredPitcher()
    {
        var s = Make(out var x, out var r);
        Assert.True(s.ConvertPitcherAndRelieve(FieldPosition.CenterField, r));
        Assert.Equal("控え投手R", s.CurrentPitcher.Name);
        AssertNobodyReentered(s);
        Assert.Contains(s.CurrentLineup, p => p.Name == "代打X");
    }

    // ===== 週の球数上限（PendingForcedPitcherChange）は、次に投げる代打の選手の球数で見る =====

    private const int WeeklyLimit = 500;

    [Theory]
    [InlineData(500, 0, false)]    // 退いた投手だけが上限＝代打の選手はそのまま投げられる
    [InlineData(0, 500, true)]     // 代打の選手が上限＝交代が要る
    [InlineData(500, 500, true)]
    [InlineData(499, 499, false)]
    public void WeeklyLimit_IsJudgedByThePinchHitter(int retiredPrior, int pinchHitterPrior, bool expected)
    {
        var s = Make(out var x, out _);
        s.SetWeeklyPitchBudget(WeeklyLimit, new Dictionary<Player, int> { [s.CurrentPitcher] = retiredPrior, [x] = pinchHitterPrior });
        Assert.Equal(expected, s.CurrentPitcherAtWeeklyLimit());
    }

    // ===== 試合を通した経路（MatchProgression → SubstitutionCommands）。自校は投手が打順の先頭 =====

    private static Team GameTeam(string n, int idBase)
    {
        var no = 0;
        Player Id(Player p) => p with { SourceId = idBase + ++no, UniformNumber = no };
        var order = new List<Player>
        {
            Id(Pit(n + "先発P")), Id(At(FieldPosition.Catcher, n + "捕")), Id(At(FieldPosition.FirstBase, n + "一")),
            Id(At(FieldPosition.SecondBase, n + "二")), Id(At(FieldPosition.ThirdBase, n + "三")),
            Id(At(FieldPosition.Shortstop, n + "遊")), Id(At(FieldPosition.LeftField, n + "左")),
            Id(At(FieldPosition.CenterField, n + "中")), Id(At(FieldPosition.RightField, n + "右")),
        };
        return new Team
        {
            Name = n, BattingOrder = order, PitcherSlot = 0,
            Reserves = new List<Player>
            {
                Id(At(FieldPosition.LeftField, n + "代打X")), Id(Pit(n + "控え投手R")), Id(Pit(n + "控え投手S")),
                Id(At(FieldPosition.CenterField, n + "控え野手")),
            },
        };
    }

    private const string Own = "自";

    /// <summary>自校の投手に代打Xを送り、その攻撃が終わった所（守備に就く前）まで進める。</summary>
    private static MatchProgression ToTheBreakAfterPinchHit(bool ownIsAway, ulong seed, GameContext? ctx = null,
        int retiredPrior = 0, int pinchHitterPrior = 0)
    {
        var own = GameTeam(Own, 100);
        var opp = GameTeam("敵", 200);
        var prior = new Dictionary<Player, int> { [own.BattingOrder[0]] = retiredPrior, [own.Reserves[0]] = pinchHitterPrior };
        var prog = new MatchProgression(ownIsAway ? own : opp, ownIsAway ? opp : own,
            ctx ?? new GameContext { CapturePitches = true }, new Xoshiro256Random(seed),
            awayPriorWeekPitches: ownIsAway ? prior : null, homePriorWeekPitches: ownIsAway ? null : prior);
        if (!ownIsAway) prog.AdvanceUntilInningEnd();   // 後攻は先に1回表を守る
        Assert.True(prog.PinchHit(ownIsAway, Reserve(prog, ownIsAway, "代打X")));
        Assert.True(prog.AdvanceUntilInningEnd() >= 3);
        Assert.Equal(Own + "先発P", prog.SubstitutionOptions(ownIsAway).CurrentPitcher.Name);   // まだ誰も上がっていない
        return prog;
    }

    private static Player Reserve(MatchProgression prog, bool ownIsAway, string name)
        => prog.SubstitutionOptions(ownIsAway).Reserves.Single(p => p.Name == Own + name);

    public enum Path { Relieve, Swap, Convert, ChangePitcher }

    private static bool Change(MatchProgression prog, bool ownIsAway, Path path)
    {
        var reliever = Reserve(prog, ownIsAway, "控え投手R");
        var center = prog.SubstitutionOptions(ownIsAway).Lineup.Single(p => p.Name == Own + "中");
        return path switch
        {
            Path.Relieve => prog.Relieve(ownIsAway, reliever),
            Path.Swap => prog.SwapPitcherWithFielder(ownIsAway, center),
            Path.Convert => prog.ConvertPitcherAndRelieve(ownIsAway, FieldPosition.CenterField, reliever),
            _ => prog.ChangePitcher(ownIsAway, reliever),
        };
    }

    /// <summary>issue の経路2: 後攻の先発Pが1回表の最後の打者で上限に達し、その裏に代打で退いた。強制交代の画面は出ない。</summary>
    [Fact]
    public void PendingForcedChange_IgnoresTheRetiredPitchersCount()
    {
        const ulong seed = 7UL;
        var free = new MatchProgression(GameTeam("敵", 200), GameTeam(Own, 100), new GameContext(), new Xoshiro256Random(seed));
        free.AdvanceUntilInningEnd();
        var thrown = free.TodayPitchingOf(teamIsAway: false, free.SubstitutionOptions(false).CurrentPitcher)!.Pitches;

        var ctx = new GameContext { WeeklyPitchLimit = WeeklyLimit, PlayerControlsPitcherChanges = true };
        var prog = ToTheBreakAfterPinchHit(ownIsAway: false, seed, ctx, retiredPrior: WeeklyLimit - thrown);
        Assert.False(prog.PendingForcedPitcherChange);
        Assert.True(prog.Advance());
        Assert.Equal(Own + "代打X", prog.SubstitutionOptions(false).CurrentPitcher.Name);
    }

    [Fact]
    public void PendingForcedChange_IsRaisedByThePinchHittersCount_AndClearsAfterRelief()
    {
        var ctx = new GameContext { WeeklyPitchLimit = WeeklyLimit, PlayerControlsPitcherChanges = true };
        var prog = ToTheBreakAfterPinchHit(ownIsAway: true, 7UL, ctx, pinchHitterPrior: WeeklyLimit);
        Assert.True(prog.PendingForcedPitcherChange);
        Assert.False(prog.Advance());
        Assert.True(Change(prog, true, Path.Relieve));
        Assert.False(prog.PendingForcedPitcherChange);
        Assert.True(prog.Advance());
    }

    /// <summary>
    /// 攻守交代の間の継投は、交代ログに「代打の選手が投手に就いた1件→その後の継投の1件」の順で積まれ、
    /// 退いた投手はどこにも戻らない（不変条件の検査でも再出場なし）。
    /// </summary>
    [Theory]
    [InlineData(true, Path.Relieve, "控え投手R", PitchingChangeKind.ReserveRelief)]
    [InlineData(false, Path.Relieve, "控え投手R", PitchingChangeKind.ReserveRelief)]
    [InlineData(true, Path.ChangePitcher, "控え投手R", PitchingChangeKind.ReserveRelief)]
    [InlineData(true, Path.Swap, "中", PitchingChangeKind.TwoWaySwap)]
    [InlineData(false, Path.Swap, "中", PitchingChangeKind.TwoWaySwap)]
    [InlineData(true, Path.Convert, "控え投手R", PitchingChangeKind.PitcherConvertedRelief)]
    [InlineData(false, Path.Convert, "控え投手R", PitchingChangeKind.PitcherConvertedRelief)]
    public void ReliefBetweenHalves_LogsPinchHitterFirst_AndNobodyReenters(bool ownIsAway, Path path, string mound, PitchingChangeKind kind)
    {
        var prog = ToTheBreakAfterPinchHit(ownIsAway, 7UL);
        Assert.True(Change(prog, ownIsAway, path));

        var after = prog.SubstitutionOptions(ownIsAway);
        Assert.Equal(Own + mound, after.CurrentPitcher.Name);
        Assert.DoesNotContain(after.Lineup, p => p.Name == Own + "先発P");
        // 代打Xは、控えとの継投なら退場、投野交代・コンバートなら中堅に残る。
        Assert.Equal(kind != PitchingChangeKind.ReserveRelief, after.Lineup.Any(p => p.Name == Own + "代打X" && p.Position == FieldPosition.CenterField));

        Assert.Collection(prog.PitchingChanges.Where(e => e.DefenseIsAway == ownIsAway),
            first =>
            {
                Assert.Equal(PitchingChangeKind.ReserveRelief, first.Change.Kind);
                Assert.Equal((Own + "先発P", Own + "代打X"), (first.Change.OutPitcherName, first.Change.InPitcherName));
            },
            second =>
            {
                Assert.Equal(kind, second.Change.Kind);
                Assert.Equal((Own + "代打X", Own + mound), (second.Change.OutPitcherName, second.Change.InPitcherName));
            });

        Assert.Empty(MatchInvariants.Check(prog.FinishRemaining(), new GameContext()));
    }

    /// <summary>
    /// 受け付けない継投（同じ回に投手→野手→投手と一度戻った選手をもう一度投手へ・規則5.10）を指名しても、
    /// 代打の選手をマウンドへ上げず、交代ログも積まない（断られた操作は決定列に積まれないので、動かすと再生とずれる）。
    /// </summary>
    [Fact]
    public void RefusedRelief_LeavesTheMoundAndTheLogUntouched()
    {
        var p = GameEngine.NewProgress(GameTeam("敵", 200), GameTeam(Own, 100), new GameContext(), new Xoshiro256Random(1UL));
        var own = p.Home;
        int CandidateNo(string name) => own.ReliefRankingCandidates.ToList().FindIndex(c => c.Name == Own + name);
        // 元の意図（先発Pが同じ回に2度目の復帰をできない）は、守備へ回す3手目が断られるようになったことで
        // PitcherRoundTripTests／TwoWayDhTests 側の「3手目は断られる」「4手目も断られる」が押さえる。ここは代打のあとの断りを確かめる。
        // 1回表の守り: 先発P→中→先発P と入れ替える（先発Pはこの回マウンドへ戻った＝もう守備へ回せない・規則5.10(d)・issue #3064）。
        Assert.True(SubstitutionCommands.SwapPitcherWithFielder(p, false, CandidateNo("中")));
        Assert.True(SubstitutionCommands.SwapPitcherWithFielder(p, false, CandidateNo("先発P")));
        // 1回裏: 今の投手（先発P）の打順に代打X。
        Assert.True(own.SubstituteForTest(own.PitcherSlot, own.Reserves.Single(r => r.Name == Own + "代打X")));
        var logged = p.PitchingChanges.Count;
        var changes = own.PitcherChanges;

        Assert.False(SubstitutionCommands.SwapPitcherWithFielder(p, false, CandidateNo("中")));
        Assert.False(SubstitutionCommands.Relieve(p, false, CandidateNo("中")));
        Assert.False(own.RelieveWith(own.ReliefRankingCandidates[CandidateNo("中")]));

        Assert.Equal(Own + "先発P", own.CurrentPitcher.Name);
        Assert.Equal(changes, own.PitcherChanges);
        Assert.Equal(logged, p.PitchingChanges.Count);
    }

    // ===== 保存→再生（不変条件#2）。攻守交代の間の継投を含む決定列から同じ試合になる =====

    [Theory]
    [InlineData(true, Path.Relieve)]
    [InlineData(false, Path.Relieve)]
    [InlineData(true, Path.Swap)]
    [InlineData(false, Path.Swap)]
    [InlineData(true, Path.Convert)]
    [InlineData(false, Path.Convert)]
    public void ReliefBetweenHalves_ReplaysToTheSameGame(bool ownIsAway, Path path)
    {
        const ulong seed = 11UL;
        var prog = ToTheBreakAfterPinchHit(ownIsAway, seed);
        Assert.True(Change(prog, ownIsAway, path));
        prog.AdvancePa(5);
        var save = prog.Save();
        var inputs = prog.CaptureReplayInputs()!;
        var original = prog.FinishRemaining();
        var expected = (GameResultDigest.Sha256Of(original), Logs(original));

        // 中断保存（GameReplay）: 決定列を JSON で往復させて続きから。
        var restored = JsonSerializer.Deserialize<GameSaveState>(JsonSerializer.Serialize(save))!;
        var resumed = GameReplay.Restore(inputs.Away, inputs.Home, inputs.Ctx, restored,
            awayPriorWeekPitches: inputs.AwayPriorWeekPitches, homePriorWeekPitches: inputs.HomePriorWeekPitches);
        while (resumed.Steps.MoveNext()) { }
        var continued = GameEngine.BuildResult(resumed.Progress);
        Assert.Equal(expected, (GameResultDigest.Sha256Of(continued), Logs(continued)));

        // 注目試合の再生（MatchReplay）: 記録をセーブの形で往復させて頭から解き直す。
        var record = MatchReplayFactory.Create(inputs, awayBrain: null, homeBrain: null, original, NotableReason.OwnSchool, 1, 2)!;
        var book = new MatchReplayBook();
        book.Add(record);
        var loaded = new MatchReplayBook();
        MatchReplaySaves.RestoreInto(loaded, JsonValue.Parse(MatchReplaySaves.ToJson(book).ToString()).AsArray());
        var replayed = MatchReplayer.Replay(Assert.Single(loaded.Records))!;
        Assert.Equal(expected, (GameResultDigest.Sha256Of(replayed), Logs(replayed)));

        // この検査が空振りしていない＝間の継投を落とすと別の試合になる。
        var without = MatchReplayer.Replay(record with { Decisions = record.Decisions.Where(d => d.Kind == GameDecisionKind.PinchHit).ToList() })!;
        Assert.NotEqual(expected.Item1, GameResultDigest.Sha256Of(without));
    }

    /// <summary>継投ログと交代ログを並べた文字列（順序と中身の一致を見る）。</summary>
    private static string Logs(GameResult r) => string.Join("\n",
        r.PitchingChangeLog.Select(e => e.ToString())
            .Concat(r.SubstitutionLog.Select(e => $"{e.Inning}{e.IsTopHalf}{e.TeamIsAway} " + string.Join(" / ", e.Entries))));
}
