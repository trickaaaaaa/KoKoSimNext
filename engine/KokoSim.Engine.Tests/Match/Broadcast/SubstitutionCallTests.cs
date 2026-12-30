using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Broadcast;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Broadcast;

/// <summary>
/// 投手交代と代打の場内放送（issue #3513・オーナー決定 2026-12-30）。本物の試合の交代の記録から、誰に代わって誰と言うかを固定する。
/// </summary>
public sealed class SubstitutionCallTests
{
    private static Player P(FieldPosition pos, string name, int number = 0) => new()
    {
        Position = pos, Name = name, UniformNumber = number,
        Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50,
    };

    private static Player Rp(string name, int number = 0)
        => P(FieldPosition.Pitcher, name, number) with { Pitching = PitcherAttributes.LeagueAverage };

    /// <summary>非DH。投手は <paramref name="pitcherSlot"/> 番目（0始まり）の打順に入る。</summary>
    private static Team Team(string n, int pitcherSlot = 8, ITacticsBrain? brain = null)
    {
        var fielders = new List<Player>
        {
            P(FieldPosition.Catcher, n + "捕", 2), P(FieldPosition.FirstBase, n + "一", 3),
            P(FieldPosition.SecondBase, n + "二", 4), P(FieldPosition.ThirdBase, n + "三", 5),
            P(FieldPosition.Shortstop, n + "遊", 6), P(FieldPosition.LeftField, n + "左", 7),
            P(FieldPosition.CenterField, n + "中", 8), P(FieldPosition.RightField, n + "右", 9),
        };
        fielders.Insert(pitcherSlot, Rp(n + "先発P", 1));
        return new Team
        {
            Name = n,
            BattingOrder = fielders,
            PitcherSlot = pitcherSlot,
            Tactics = brain,
            Reserves = TeamReserves.Merge(
                new[] { Rp(n + "二番手", 10), Rp(n + "三番手", 11) },
                new[] { P(FieldPosition.FirstBase, n + "控1", 13), P(FieldPosition.SecondBase, n + "控2", 14) }),
        };
    }

    private static Team DhTeam(string n, ITacticsBrain? brain = null) => new()
    {
        Name = n,
        BattingOrder = new List<Player>
        {
            P(FieldPosition.Catcher, n + "捕"), P(FieldPosition.FirstBase, n + "一"),
            P(FieldPosition.SecondBase, n + "二"), P(FieldPosition.ThirdBase, n + "三"),
            P(FieldPosition.Shortstop, n + "遊"), P(FieldPosition.LeftField, n + "左"),
            P(FieldPosition.CenterField, n + "中"), P(FieldPosition.RightField, n + "右"),
            P(FieldPosition.Catcher, n + "DH"),
        },
        DhSlot = 8,
        StartingPitcher = Rp(n + "先発P", 1),
        Tactics = brain,
        Reserves = TeamReserves.Merge(new[] { Rp(n + "二番手", 10), Rp(n + "三番手", 11) }, new[] { P(FieldPosition.FirstBase, n + "控1", 13) }),
    };

    private static GameContext Ctx() => new() { CaptureTimelines = true, CapturePitches = true };

    /// <summary>
    /// 筋書きどおりに動くブレイン。継投判断の状況をすべて記録する。
    /// <paramref name="reliefAtHeadOf"/> の回は、その回の最初の継投判断（＝半回の頭）で継投する。
    /// <paramref name="pinchHitForPitcher"/> なら、1回に投手の打順が回ってきたら野手の控えを代打に送る。
    /// </summary>
    private sealed class ScriptBrain(int? reliefAtHeadOf = null, bool pinchHitForPitcher = false) : ITacticsBrain
    {
        public List<PitchingChangeSituation> Seen { get; } = new();

        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) => OffensiveSign.Swing;
        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng) => DefensiveTactics.Default;
        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;

        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng)
            => pinchHitForPitcher && s.Inning == 1 && s.UpcomingBatterIsPitcher
                ? s.Reserves.First(x => x.Position != FieldPosition.Pitcher)
                : null;

        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;

        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng)
        {
            var inning = s.Inning;
            var firstOfInning = Seen.All(x => x.Inning != inning);
            Seen.Add(s);
            return firstOfInning && s.Inning == reliefAtHeadOf
                ? new PitchingChangeDecision(PitchingChangeReason.Fatigue)
                : null;
        }
    }

    private static List<SubstitutionEvent> HomeEvents(MatchProgression prog)
        => prog.Substitutions.Where(e => !e.TeamIsAway).ToList();

    /// <summary>指定の半回の先頭打者の1球目の窓まで進める（その時点の交代ログと対戦を見る）。</summary>
    private static LiveAtBat ToHalfHead(MatchProgression prog, int inning, bool isTop)
    {
        while (true)
        {
            var r = prog.AdvancePitch();
            Assert.NotEqual(AdvancePitchResult.Finished, r);
            if (r == AdvancePitchResult.Pitch && prog.CurrentAtBat is { PitchNumberInPa: 1 } at
                && at.Inning == inning && at.IsTop == isTop) return at;
        }
    }

    /// <summary>後攻（自校側）の、記録の <paramref name="from"/> 件目から後の放送の文面。</summary>
    private static string[] Home(MatchProgression prog, int from = 0)
        => SubstitutionCall.Of(prog.Substitutions.ToList(), from, teamIsAway: false).Select(c => c.Text).ToArray();

    private static Player Reserve(MatchProgression prog, string name)
        => prog.SubstitutionOptions(teamIsAway: false).Reserves.First(x => x.Name == name);

    [Fact]
    public void Relief_NamesTheOldPitcherAndTheNewOne()
    {
        foreach (var dh in new[] { false, true })
        {
            var prog = new MatchProgression(dh ? DhTeam("A") : Team("A"), dh ? DhTeam("H") : Team("H"), Ctx(), 7UL);
            ToHalfHead(prog, 1, isTop: true);
            Assert.True(prog.ChangePitcher(teamIsAway: false, Reserve(prog, "H二番手")));
            Assert.Equal(new[] { "ピッチャー、H先発Pくんにかわりまして、H二番手くん。" }, Home(prog));
            // 次の投手のときは、いま投げていた投手の名前になる
            Assert.True(prog.ChangePitcher(teamIsAway: false, Reserve(prog, "H三番手")));
            Assert.Equal(new[] { "ピッチャー、H二番手くんにかわりまして、H三番手くん。" }, Home(prog, from: 1));
        }
    }

    /// <summary>前の投手が別の守備位置に残っても、同じ言葉（記録の「退いた選手」は空になる）。</summary>
    [Fact]
    public void TheOldPitcherWhoStaysInTheField_IsNamedTheSameWay()
    {
        var prog = new MatchProgression(Team("A"), Team("H"), Ctx(), 7UL);
        ToHalfHead(prog, 1, isTop: true);
        var fielder = prog.SubstitutionOptions(teamIsAway: false).Lineup.First(x => x.Name == "H左");
        Assert.True(prog.SwapPitcherWithFielder(teamIsAway: false, fielder, starterToField: true));
        Assert.All(prog.Substitutions.SelectMany(e => e.Entries), e => Assert.Null(e.Out));   // 前提: 誰も退いていない
        Assert.Equal(new[] { "ピッチャー、H先発Pくんにかわりまして、H左くん。" }, Home(prog));
    }

    /// <summary>投手に代打を出し、次の回に新しい投手が入る＝「代打いたしました」。最初の名前は代打の選手。</summary>
    [Fact]
    public void AfterAPinchHitterForThePitcher_TheNewPitcherReplacesThePinchHitter()
    {
        var prog = new MatchProgression(Team("A"), Team("H", pitcherSlot: 0, new ScriptBrain(reliefAtHeadOf: 2, pinchHitForPitcher: true)), Ctx(), 7UL);
        ToHalfHead(prog, 2, isTop: true);
        var log = prog.Substitutions.ToList();
        var relief = log.FindIndex(e => !e.TeamIsAway && e.PitcherIn is not null);
        Assert.Equal(new[] { "代打いたしました、H控1くんにかわりまして、ピッチャー、H二番手くん。" }, Home(prog, relief));
    }

    /// <summary>自分で采配するときは、代打がいったん投手に就いてから代える。それでも「代打いたしました」になる。</summary>
    [Fact]
    public void WhenThePlayerThenPicksAPitcher_ItIsStillAfterThePinchHitter()
    {
        var prog = new MatchProgression(Team("A"), Team("H", pitcherSlot: 0), Ctx(), 7UL);
        ToHalfHead(prog, 1, isTop: false);
        Assert.True(prog.PinchHit(teamIsAway: false, Reserve(prog, "H控1")));
        Assert.Equal(new[] { "バッター、H先発Pくんにかわりまして、H控1くん。" }, Home(prog));

        ToHalfHead(prog, 2, isTop: true);
        var mound = prog.Substitutions.Count - 1;
        Assert.Equal(new[] { "ピッチャー、H先発Pくんにかわりまして、H控1くん。" }, Home(prog, mound));   // 代打がそのまま投手に就く

        var from = prog.Substitutions.Count;
        Assert.True(prog.ChangePitcher(teamIsAway: false, Reserve(prog, "H二番手")));
        Assert.Equal(new[] { "代打いたしました、H控1くんにかわりまして、ピッチャー、H二番手くん。" }, Home(prog, from));
        // 就いたことと代えたことを、まとめて知らせるときも同じ
        Assert.Equal(new[] { "代打いたしました、H控1くんにかわりまして、ピッチャー、H二番手くん。" }, Home(prog, mound));
    }

    // ── 記録を手で組む（代打のあとの代走など、試合を作りにくいもの） ──

    private static SubstitutionPlayer N(string name) => new(null, 0, name);

    private static SubstitutionEvent E(int pa, SubstitutionEntryKind kind, string inn, string? gone, int order = 9, string? pitcherOut = null, string? pitcherIn = null, bool away = false)
        => new(5, true, away, new[] { new SubstitutionEntry(kind, order, N(inn), gone is null ? null : N(gone), FieldPosition.Pitcher) })
        {
            PlateAppearance = pa, PitcherOut = pitcherOut is null ? null : N(pitcherOut), PitcherIn = pitcherIn is null ? null : N(pitcherIn),
        };

    private static string[] Texts(int from, params SubstitutionEvent[] log) => SubstitutionCall.Of(log, from, teamIsAway: false).Select(c => c.Text).ToArray();

    [Fact]
    public void AfterAPinchRunner_ItSaysPinchRan_AndNamesTheLastOneOnBase()
    {
        var run = E(40, SubstitutionEntryKind.PinchRun, "代走　三郎", "投手　一郎");
        Assert.Equal(new[] { "代走いたしました、代走くんにかわりまして、ピッチャー、新人くん。" },
            Texts(1, run, E(45, SubstitutionEntryKind.Relief, "新人　四郎", "代走　三郎", pitcherOut: "投手　一郎", pitcherIn: "新人　四郎")));
        // 代打のあとに代走も出していたら、最後に出ていた代走の選手
        Assert.Equal(new[] { "代走いたしました、代走くんにかわりまして、ピッチャー、新人くん。" },
            Texts(2, E(39, SubstitutionEntryKind.PinchHit, "代打　二郎", "投手　一郎"), E(40, SubstitutionEntryKind.PinchRun, "代走　三郎", "代打　二郎"),
                E(45, SubstitutionEntryKind.Relief, "新人　四郎", "代走　三郎", pitcherOut: "投手　一郎", pitcherIn: "新人　四郎")));
    }

    [Fact]
    public void WhenThePinchHitterStaysInTheField_ItIsTheOrdinaryCall()
    {
        // 代打の選手は守備に残り、新しい投手は左翼手の打順に入った
        Assert.Equal(new[] { "ピッチャー、投手くんにかわりまして、新人くん。" },
            Texts(1, E(39, SubstitutionEntryKind.PinchHit, "代打　二郎", "投手　一郎"),
                E(45, SubstitutionEntryKind.Relief, "新人　四郎", "左翼　五郎", order: 7, pitcherOut: "投手　一郎", pitcherIn: "新人　四郎")));
        // 前の投手とは関係の無い代打が退いたときも、ふつうの言葉
        Assert.Equal(new[] { "ピッチャー、投手くんにかわりまして、新人くん。" },
            Texts(1, E(39, SubstitutionEntryKind.PinchHit, "代打　二郎", "左翼　五郎", order: 7),
                E(45, SubstitutionEntryKind.Relief, "新人　四郎", "代打　二郎", order: 7, pitcherOut: "投手　一郎", pitcherIn: "新人　四郎")));
    }

    [Fact]
    public void ThePinchHitterWhoActuallyPitched_IsAnOrdinaryPitcher()
        => Assert.Equal(new[] { "ピッチャー、代打くんにかわりまして、新人くん。" },
            Texts(2, E(39, SubstitutionEntryKind.PinchHit, "代打　二郎", "投手　一郎"), E(45, SubstitutionEntryKind.PositionChange, "代打　二郎", null, pitcherOut: "投手　一郎", pitcherIn: "代打　二郎"),
                E(52, SubstitutionEntryKind.Relief, "新人　四郎", "代打　二郎", pitcherOut: "代打　二郎", pitcherIn: "新人　四郎")));

    [Fact]
    public void APinchHitterForAPinchHitter_NamesTheOneBefore()
    {
        var first = E(30, SubstitutionEntryKind.PinchHit, "代打　二郎", "打者　一郎", order: 4);
        var second = E(30, SubstitutionEntryKind.PinchHit, "切札　三郎", "代打　二郎", order: 4);
        Assert.Equal(new[] { "バッター、代打くんにかわりまして、切札くん。" }, Texts(1, first, second));   // 1人目はもう放送した
        Assert.Equal(new[] { "バッター、打者くんにかわりまして、切札くん。" }, Texts(0, first, second));   // まとめて知らせるときは1回だけ
    }

    [Fact]
    public void TwoReliefsInOneGap_AreCalledOnce_AndAnUndoneChangeIsSilent()
    {
        var a = E(45, SubstitutionEntryKind.Relief, "二番　二郎", "投手　一郎", pitcherOut: "投手　一郎", pitcherIn: "二番　二郎");
        var b = E(45, SubstitutionEntryKind.Relief, "三番　三郎", "二番　二郎", pitcherOut: "二番　二郎", pitcherIn: "三番　三郎");
        Assert.Equal(new[] { "ピッチャー、投手くんにかわりまして、三番くん。" }, Texts(0, a, b));
        var back = E(45, SubstitutionEntryKind.PositionChange, "投手　一郎", null, pitcherOut: "二番　二郎", pitcherIn: "投手　一郎");
        Assert.Empty(Texts(0, a, back));
    }

    /// <summary>代走・守備交代・DH解除は放送しない。相手校の交代は、相手校の1枚に付く。</summary>
    [Fact]
    public void OtherChangesAreSilent_AndEachTeamGetsItsOwnCall()
    {
        foreach (var k in new[] { SubstitutionEntryKind.PinchRun, SubstitutionEntryKind.DefensiveSub, SubstitutionEntryKind.PositionChange, SubstitutionEntryKind.DhRelease })
            Assert.Empty(Texts(0, E(30, k, "控え　二郎", "野手　一郎", order: 3)));

        var cards = SubstitutionTelop.Build(new[]
        {
            E(30, SubstitutionEntryKind.PinchHit, "代打　二郎", "打者　一郎", order: 4, away: true),
            E(30, SubstitutionEntryKind.Relief, "新人　四郎", "投手　一郎", pitcherOut: "投手　一郎", pitcherIn: "新人　四郎"),
        }, from: 0);
        Assert.Equal(new[] { true, false }, cards.Select(c => c.TeamIsAway));
        Assert.Equal("バッター、打者くんにかわりまして、代打くん。", Assert.Single(cards[0].Calls).Text);
        Assert.Equal("ピッチャー、投手くんにかわりまして、新人くん。", Assert.Single(cards[1].Calls).Text);
    }

    /// <summary>鳴らす部品の並びが文面と同じ順で、部品の名前が生成スクリプトと一致する。</summary>
    [Fact]
    public void Clips_FollowTheText_AndMatchTheGeneratorScript()
    {
        SubstitutionPlayer tanaka = N("田中　一郎"), suzuki = N("鈴木　二郎");
        string gone = SubstitutionCall.ReplacedClip("田中"), inn = PaAnnouncement.SurnameClip("鈴木");
        Assert.Equal("kaw_" + PaAnnouncement.Fnv1a32("田中").ToString("x8"), gone);
        Assert.Equal(new[] { "pos_p", gone, inn }, new SubstitutionCall(SubstitutionCallKind.Pitcher, tanaka, suzuki).Clips);
        Assert.Equal(new[] { "batter", gone, inn }, new SubstitutionCall(SubstitutionCallKind.PinchHit, tanaka, suzuki).Clips);
        Assert.Equal(new[] { "sub_ph", gone, "pos_p", inn }, new SubstitutionCall(SubstitutionCallKind.PitcherAfterPinchHit, tanaka, suzuki).Clips);
        Assert.Equal(new[] { "sub_pr", gone, "pos_p", inn }, new SubstitutionCall(SubstitutionCallKind.PitcherAfterPinchRun, tanaka, suzuki).Clips);

        var script = File.ReadAllText(Path.Combine(TestData.RepoRoot, "tools", "voicevox-announcements.py"));
        Assert.Contains("(\"sub_ph\", \"代打いたしました、\")", script);
        Assert.Contains("(\"sub_pr\", \"代走いたしました、\")", script);
        Assert.Contains("return \"kaw_%08x\" % fnv1a32(surname)", script);
        Assert.Contains("\"くんにかわりまして、\"", script);
    }
}
