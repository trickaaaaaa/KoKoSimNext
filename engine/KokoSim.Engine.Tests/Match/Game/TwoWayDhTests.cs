using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Core;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 大谷ルール（公認野球規則5.11(b)・issue #2330）。先発投手が DH の打順にも入る。投手を降りても DH として残り再登板はできない。
/// DH に代打・代走が出ても投手は続ける。一度退いた役には戻れない。
/// </summary>
public sealed class TwoWayDhTests
{
    private static Player At(FieldPosition pos, string name) => new() { Position = pos, Name = name, Contact = 50 };

    private static readonly Player Ace = At(FieldPosition.Pitcher, "大谷") with { Pitching = PitcherAttributes.LeagueAverage, Contact = 80 };

    private static Team MakeTwoWay(IEnumerable<Player>? bench = null)
    {
        var fielders = new[]
        {
            FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
            FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
        }.Select(p => At(p, $"{p}先発")).ToList();
        var order = new List<Player>(fielders);
        order.Insert(3, Ace); // 4番・投手兼DH
        return new Team
        {
            Name = "テスト校",
            BattingOrder = order,
            DhSlot = 3,
            StartingPitcher = Ace,
            Reserves = bench?.ToList() ?? new List<Player>(),
        };
    }

    [Fact]
    public void StartingPitcherInTheDhSlot_IsTwoWay()
    {
        var s = new TeamState(MakeTwoWay());
        Assert.True(s.IsTwoWay);
        Assert.True(s.TwoWayStillPitching);
        Assert.True(s.TwoWayStillBatting);
        Assert.Equal("大谷", s.CurrentPitcher.Name);
        Assert.Equal("大谷", s.CurrentLineup[3].Name);
    }

    [Fact]
    public void AfterLeavingTheMound_StaysAsDh_AndCannotPitchAgain()
    {
        var reliever = At(FieldPosition.Pitcher, "二番手") with { Pitching = PitcherAttributes.LeagueAverage };
        var s = new TeamState(MakeTwoWay(new[] { reliever }));
        Assert.True(s.ChangePitcherTo(reliever));

        Assert.Equal("二番手", s.CurrentPitcher.Name);
        Assert.Equal("大谷", s.CurrentLineup[3].Name);   // DH として打順に残る
        Assert.True(s.UsesDh);
        Assert.False(s.IsRetired(Ace));
        Assert.False(s.TwoWayStillPitching);
        Assert.Equal(TwoWayRefusal.CannotPitchAgain, s.TwoWayRefusalFor(TwoWayOp.DhToMound));   // 再登板はできない
        Assert.False(s.PromoteDhToMound());               // DH から登板させる交代も弾く
    }

    [Fact]
    public void StarterReleasedToField_AfterRelief_CannotReturnToMound()
    {
        // 継投→DH解除で守備（ここまでは規則上できる）→本人の登板は断る（規則5.11(b)・issue #2956）
        var reliever = At(FieldPosition.Pitcher, "二番手") with { Pitching = PitcherAttributes.LeagueAverage };
        var s = new TeamState(MakeTwoWay(new[] { reliever }));
        Assert.True(s.ChangePitcherTo(reliever));
        Assert.True(s.ReleaseDh(FieldPosition.LeftField));   // 守備に就くところまでは通る
        Assert.False(s.UsesDh);
        var starter = s.CurrentLineup.First(p => p.Name == "大谷");
        Assert.Equal(FieldPosition.LeftField, starter.Position);

        Assert.Equal(TwoWayRefusal.CannotPitchAgain, s.TwoWayRefusalForPitching(starter));
        Assert.False(s.CanRelieveWith(starter));
        Assert.False(s.RelieveWith(starter));
        Assert.Equal("二番手", s.CurrentPitcher.Name);
        Assert.DoesNotContain(s.ReliefRankingCandidates, p => p.Name == "大谷");
        Assert.Contains(s.ReliefRankingCandidates, p => p.Name == "CenterField先発");   // 他の野手は候補のまま
    }

    [Fact]
    public void ProgressionOptions_ExposeTheBarredStarter_ToTheScreen()
    {
        // 画面が読む SubstitutionOptions（進行体経由）。降りた先発だけが BarredStarter に入り、理由は再登板不可（#2956）
        var reliever = At(FieldPosition.Pitcher, "二番手") with { Pitching = PitcherAttributes.LeagueAverage };
        var opp = MakeTwoWay() with { Name = "相手校" };
        var prog = new MatchProgression(opp, MakeTwoWay(new[] { reliever }), new GameContext(), new Xoshiro256Random(5UL));
        var before = prog.SubstitutionOptions(teamIsAway: false);
        Assert.Null(before.BarredStarter);   // まだ投げている（対照）
        Assert.Equal(TwoWayRefusal.None, before.TwoWayRefusalForPitching(Ace));

        Assert.True(prog.Relieve(false, before.Reserves.Single(p => p.Name == "二番手")));
        Assert.True(prog.ReleaseDh(false, FieldPosition.LeftField));
        var after = prog.SubstitutionOptions(teamIsAway: false);
        Assert.Equal("大谷", after.BarredStarter?.Name);
        var starter = after.Lineup.First(p => p.Name == "大谷");
        Assert.Equal(TwoWayRefusal.CannotPitchAgain, after.TwoWayRefusalForPitching(starter));
        Assert.Equal(TwoWayRefusal.None, after.TwoWayRefusalForPitching(after.Lineup.First(p => p.Name == "CenterField先発")));
    }

    [Fact]
    public void KeepingPromises_NeverPicksTheBarredStarter_AsTheFielderToMound()
    {
        // 控えが約束の子だけ＋降りた先発が制球＋球速で野手の最良 → 緊急登板の野手に本人を選ばない（#2956）
        var second = At(FieldPosition.Pitcher, "二番手") with { Pitching = PitcherAttributes.LeagueAverage };
        var promised = At(FieldPosition.Pitcher, "約束の子") with { SourceId = 77 };
        var strong = Ace with { Pitching = PitcherAttributes.LeagueAverage with { Control = 90, MaxVelocityKmh = 150 } };
        var baseTeam = MakeTwoWay(new[] { second, promised });
        var t = baseTeam with
        {
            BattingOrder = baseTeam.BattingOrder.Select(p => p.Name == "大谷" ? strong : p).ToList(),
            StartingPitcher = strong,
            PromiseGuard = new MatchPromiseGuard(System.Array.Empty<int>(), System.Array.Empty<int>(), System.Array.Empty<int>(), new[] { 77 }),
        };
        var s = new TeamState(t);
        Assert.True(s.ChangePitcherTo(second));
        Assert.True(s.ReleaseDh(FieldPosition.LeftField));
        var starter = s.CurrentLineup.First(p => p.Name == "大谷");
        Assert.True(starter.Pitching.Control + starter.Pitching.MaxVelocityKmh
            > s.CurrentLineup.Where(p => p.Name != "大谷").Max(p => p.Pitching.Control + p.Pitching.MaxVelocityKmh));   // 外す行が効く場面

        Assert.True(s.TryChangePitcherKeepingPromises());
        Assert.NotEqual("大谷", s.CurrentPitcher.Name);
        Assert.NotEqual("約束の子", s.CurrentPitcher.Name);
    }

    [Fact]
    public void StarterStillPitching_IsNotBarred()
    {
        var s = new TeamState(MakeTwoWay());
        Assert.Equal(TwoWayRefusal.None, s.TwoWayRefusalForPitching(Ace));
    }

    [Fact]
    public void PinchHitterForTheDh_KeepsHimPitching()
    {
        var ph = At(FieldPosition.LeftField, "代打");
        var s = new TeamState(MakeTwoWay(new[] { ph }));
        for (var i = 0; i < 3; i++) s.NextBatter(); // 4番（大谷）の手前まで
        Assert.Equal("大谷", s.PeekBatter().Name);
        Assert.True(s.PinchHitNext(ph));

        Assert.Equal("代打", s.CurrentLineup[3].Name);    // 代打が新しい DH
        Assert.Equal("大谷", s.CurrentPitcher.Name);      // 投手は続ける
        Assert.False(s.IsRetired(Ace));
        Assert.True(s.UsesDh);
        Assert.False(s.TwoWayStillBatting);
        Assert.True(s.TwoWayStillPitching);
    }

    [Fact]
    public void LeavingBothRoles_RetiresHim()
    {
        var ph = At(FieldPosition.LeftField, "代打");
        var reliever = At(FieldPosition.Pitcher, "二番手") with { Pitching = PitcherAttributes.LeagueAverage };
        var s = new TeamState(MakeTwoWay(new[] { ph, reliever }));
        for (var i = 0; i < 3; i++) s.NextBatter();
        Assert.True(s.PinchHitNext(ph));
        Assert.True(s.ChangePitcherTo(reliever));
        Assert.True(s.IsRetired(Ace));
        Assert.False(s.TwoWayStillPitching);
        Assert.False(s.TwoWayStillBatting);
    }

    [Fact]
    public void FineGrainedSubstitutions_AreRejectedWhileHePitches()
    {
        var bench = At(FieldPosition.Pitcher, "控え") with { Pitching = PitcherAttributes.LeagueAverage };
        var s = new TeamState(MakeTwoWay(new[] { bench }));
        Assert.False(s.ReleaseDh(FieldPosition.LeftField));                 // 本人（DH）を守備へ
        Assert.False(s.ConvertPitcherAndRelieve(FieldPosition.LeftField, bench)); // 本人を守備へ回して継投
        Assert.False(s.RelieveWith(s.CurrentLineup[0]));                    // 野手を登板させる
        Assert.Equal("大谷", s.CurrentPitcher.Name);
    }


    private static Player Reserve(string name) => At(FieldPosition.Pitcher, name) with { Pitching = PitcherAttributes.LeagueAverage };

    // ── issue #2361: 両方の役を退いたら、野手の登板・コンバート継投が戻る（順序によらない） ──

    [Theory]
    [InlineData(true)]    // 代打 → 継投
    [InlineData(false)]   // 継投 → 代打
    public void AfterLeavingBothRoles_FielderReliefAndConvertComeBack(bool pinchHitFirst)
    {
        var ph = At(FieldPosition.LeftField, "代打");
        var reliever = Reserve("二番手");
        var third = Reserve("三番手");
        var s = new TeamState(MakeTwoWay(new[] { ph, reliever, third }));
        for (var i = 0; i < 3; i++) s.NextBatter();
        if (pinchHitFirst) { Assert.True(s.PinchHitNext(ph)); Assert.True(s.ChangePitcherTo(reliever)); }
        else { Assert.True(s.ChangePitcherTo(reliever)); Assert.True(s.PinchHitNext(ph)); }

        Assert.True(s.IsRetired(Ace));
        Assert.False(s.TwoWayStillPitching);
        Assert.False(s.TwoWayStillBatting);
        foreach (var op in System.Enum.GetValues<TwoWayOp>())
            Assert.Equal(TwoWayRefusal.None, s.TwoWayRefusalFor(op));
        // 画面が塞がない操作は engine も通す（DH の登板・野手の登板・コンバート継投）
        Assert.Contains(s.CurrentLineup[0], s.ReliefRankingCandidates);
        Assert.True(s.ConvertPitcherAndRelieve(FieldPosition.LeftField, third));
    }

    [Fact]
    public void AfterLeavingBothRoles_FielderMayRelieve()
    {
        var ph = At(FieldPosition.LeftField, "代打");
        var reliever = Reserve("二番手");
        var s = new TeamState(MakeTwoWay(new[] { ph, reliever }));
        for (var i = 0; i < 3; i++) s.NextBatter();
        Assert.True(s.PinchHitNext(ph));
        Assert.True(s.ChangePitcherTo(reliever));

        Assert.True(s.RelieveWith(s.CurrentLineup[0]));
        Assert.Equal($"{FieldPosition.Catcher}先発", s.CurrentPitcher.Name);
    }

    // ── issue #2361: DH を退いた投手は、投げている間は打順に戻れない ──

    [Fact]
    public void PitcherWhoLeftTheDh_CannotComeBackToTheOrder()
    {
        var ph = At(FieldPosition.LeftField, "代打");
        var s = new TeamState(MakeTwoWay(new[] { ph }));
        for (var i = 0; i < 3; i++) s.NextBatter();
        Assert.True(s.PinchHitNext(ph));
        var before = s.CurrentLineup.Select(p => p.Name).ToArray();

        Assert.False(s.ReleaseDh(null));
        Assert.False(s.ReleaseDh(FieldPosition.LeftField));
        Assert.False(s.PromoteDhToMound(FieldPosition.LeftField));
        Assert.False(s.RelieveWith(s.CurrentLineup[0], starterToField: true));
        Assert.Equal(TwoWayRefusal.DhFixedWhilePitching, s.TwoWayRefusalFor(TwoWayOp.DhWithdraw));
        Assert.Equal(TwoWayRefusal.PitcherCannotBat, s.TwoWayRefusalFor(TwoWayOp.DhToMoundPitcherStays));
        Assert.Equal(before, s.CurrentLineup.Select(p => p.Name).ToArray());
        Assert.True(s.UsesDh);
        Assert.Equal("大谷", s.CurrentPitcher.Name);
    }

    [Fact]
    public void PitcherWhoLeftTheDh_ThePlainDhToMoundStillRetiresHim()
    {
        var ph = At(FieldPosition.LeftField, "代打");
        var s = new TeamState(MakeTwoWay(new[] { ph }));
        for (var i = 0; i < 3; i++) s.NextBatter();
        Assert.True(s.PinchHitNext(ph));

        Assert.True(s.PromoteDhToMound());   // 代打で入った DH が登板し、投手は両方の役を退いて退場
        Assert.Equal("代打", s.CurrentPitcher.Name);
        Assert.True(s.IsRetired(Ace));
        Assert.False(s.UsesDh);
    }

    // ── issue #2361: 守備伝令の候補に、マウンドにいる投手本人（DH）は出ない ──

    [Fact]
    public void DefensiveMessenger_ExcludesThePitcherWhoIsAlsoTheDh()
    {
        var s = new TeamState(MakeTwoWay());
        Assert.Empty(s.MessengerCandidatesFor(asOffense: false));
    }

    [Fact]
    public void DefensiveMessenger_IncludesTheDhOnceHeLeftTheMound()
    {
        var reliever = Reserve("二番手");
        var s = new TeamState(MakeTwoWay(new[] { reliever }));
        Assert.True(s.ChangePitcherTo(reliever));
        Assert.Equal(new[] { "大谷" }, s.MessengerCandidatesFor(asOffense: false).Select(p => p.Name).ToArray());
    }

    // ── issue #2361: 投手兼DHの成績表の守備位置は「投・指」 ──

    [Fact]
    public void TwoWayStarter_BoxScorePositions_ArePitcherThenDh()
    {
        var s = new TeamState(MakeTwoWay());
        var line = s.BuildBattingLines().Single(l => l.Name == "大谷");
        Assert.Equal(new[] { FieldPosition.Pitcher, FieldPosition.DesignatedHitter }, line.Positions.ToArray());
    }

    // ── issue #2361: ベンチ入りの人数に投手兼DHは1回だけ入る ──

    [Fact]
    public void BenchEntry_CountsTheTwoWayStarterOnce()
    {
        var t = MakeTwoWay(new[] { Reserve("控え") });
        Assert.Equal(9 + 1, t.BenchEntry.Count);
        var ordinary = t with { StartingPitcher = Reserve("別の先発") };
        Assert.Equal(9 + 1 + 1, ordinary.BenchEntry.Count);
    }

    [Fact]
    public void ScoutedProfile_CountsTheTwoWayStarterOnce()
    {
        var t = MakeTwoWay(new[] { Reserve("控え") });
        Assert.Equal(10, ScoutedTeamProfile.ToRoster(t).Count);
    }

    // ── issue #2361: 交代②③で守備に回った先発も、同じ回の往復は1度まで ──

    private static Team MakeOrdinaryDh()
    {
        var t = MakeTwoWay();
        var starter = Reserve("先発") with { Contact = 60 };
        var order = new List<Player>(t.BattingOrder);
        order[3] = At(FieldPosition.DesignatedHitter, "打者");
        return t with { BattingOrder = order, StartingPitcher = starter };
    }

    [Fact]
    public void StarterSentToTheField_ByTheFielderRelief_CannotShuttleTwiceInTheSameInning()
    {
        var s = new TeamState(MakeOrdinaryDh());
        s.NoteInning(5);
        var starter = s.CurrentPitcher;
        Assert.True(s.RelieveWith(s.CurrentLineup[0], allowBenchBackfill: false, starterToField: true));   // ②: 先発は空いた守備へ
        Assert.False(s.UsesDh);
        Assert.True(s.RelieveWith(s.CurrentLineup[3]));                  // 先発が1度マウンドへ戻る
        // 同じ回に投手へ戻った選手は、また守備へ回せない（規則5.10(d)・issue #3064）。状態は変わらない。
        var before = s.CurrentLineup.Select(p => p.Name).ToArray();
        Assert.False(s.RelieveWith(s.CurrentLineup[0], allowBenchBackfill: false));
        Assert.Equal(before, s.CurrentLineup.Select(p => p.Name).ToArray());
        Assert.Equal(starter.Name, s.CurrentPitcher.Name);
        // 次の回なら同じ入替ができる
        s.NoteInning(6);
        Assert.True(s.RelieveWith(s.CurrentLineup[0], allowBenchBackfill: false));
        Assert.Equal(starter.Name, s.CurrentLineup[3].Name);
    }

    [Fact]
    public void StarterSentToTheField_ByTheDhRelief_CannotShuttleTwiceInTheSameInning()
    {
        var s = new TeamState(MakeOrdinaryDh());
        s.NoteInning(5);
        var starter = s.CurrentPitcher;
        Assert.True(s.PromoteDhToMound(FieldPosition.LeftField));       // ③: 先発は左翼へ
        var slot = s.CurrentLineup.ToList().FindIndex(p => p.Name == starter.Name);
        Assert.True(s.RelieveWith(s.CurrentLineup[slot]));              // 先発が1度マウンドへ戻る
        // 同じ回に投手へ戻った選手は、また守備へ回せない（規則5.10(d)・issue #3064）
        Assert.False(s.RelieveWith(s.CurrentLineup.First(p => p.Position == FieldPosition.LeftField), allowBenchBackfill: false));
        Assert.Equal(starter.Name, s.CurrentPitcher.Name);
    }

    [Fact]
    public void OrdinaryDhTeam_IsNotTwoWay()
    {
        var t = MakeTwoWay() with { StartingPitcher = At(FieldPosition.Pitcher, "別の先発") with { Pitching = PitcherAttributes.LeagueAverage } };
        Assert.False(new TeamState(t).IsTwoWay);
    }

    [Fact]
    public void DhStartsIn2026()
    {
        var m = new ModernRules();
        Assert.False(m.DhEnabled(2025));
        Assert.True(m.DhEnabled(2026));
    }
}
