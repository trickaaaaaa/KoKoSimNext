using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 今日のMVPの場面の加点（issue #2353）。決勝打・逆転打・同点打・サヨナラ打・救援の締めを、打席の記録から判定する。
/// 自校は後攻（managerIsAway=false＝自校の打席は裏）を基本にし、先攻の例も1つ持つ。
/// </summary>
public sealed class MatchMvpSceneTests
{
    private static readonly TrainingCoefficients C = new();

    private static DevelopingPlayer Player(int id)
    {
        var p = new DevelopingPlayer { Id = id, Name = $"選手{id}", Grade = 2, GrowthType = GrowthType.Standard };
        foreach (var k in new[] { AbilityKind.Contact, AbilityKind.Power, AbilityKind.Control, AbilityKind.PitchRank, AbilityKind.Stamina })
        {
            p.SetLevel(k, 40);
            p.SetCap(k, 90);
        }
        return p;
    }

    private static BattingLine Bat(int id, int order, int hits = 0, int doubles = 0, int rbi = 0, int runs = 0)
        => new(order, FieldPosition.LeftField, $"選手{id}", 4, 4, hits, doubles, 0, 0, rbi, 0, 0, id, Runs: runs)
            { Positions = new[] { FieldPosition.LeftField } };

    private static PitchingLine Pit(int id, int outs, int runs, int k)
        => new($"選手{id}", outs, outs + 3, 4, runs, k, 1, 100, id);

    /// <summary>打席1つ。own＝自校の打席か（自校が後攻なら裏）。得点は打席の前の自校・相手。</summary>
    private static PlayLogEntry Pa(int inning, bool top, int batter, int pitcher, int offBefore, int defBefore,
        int runs = 0, int rbi = -1)
        => new(inning, top, $"選手{batter}", runs > 0 ? PlateAppearanceResult.Single : PlateAppearanceResult.InPlayOut, runs,
            BatterSourceId: batter, PitcherSourceId: pitcher)
        {
            OffenseRunsBefore = offBefore, DefenseRunsBefore = defBefore, Rbi = rbi < 0 ? runs : rbi,
        };

    private static GameResult Game(int home, int away, IReadOnlyList<BattingLine> bat, IReadOnlyList<PitchingLine> pit,
        IReadOnlyList<PlayLogEntry> log, bool managerAway = false)
        => new()
        {
            AwayName = "相手", HomeName = "自校", AwayRuns = away, HomeRuns = home,
            InningsPlayed = 9, TotalPitches = 250, PitcherChanges = 0,
            HomeBatting = managerAway ? new List<BattingLine>() : bat,
            HomePitching = managerAway ? new List<PitchingLine>() : pit,
            AwayBatting = managerAway ? bat : new List<BattingLine>(),
            AwayPitching = managerAway ? pit : new List<PitchingLine>(),
            Log = log,
        };

    private static readonly DevelopingPlayer[] Roster = Enumerable.Range(1, 9).Select(Player).ToArray();

    [Fact]
    public void LateComebackWinningHit_BeatsEarlyThreeHitBatter()
    {
        // 1回表に2失点 → 2回裏に選手1が1点（1-2）→ 7回裏に選手2の2点打で逆転（3-2）→ 9回表を救援の選手4が締める。
        var log = new List<PlayLogEntry>
        {
            Pa(1, true, 21, 3, 0, 0, runs: 2),
            Pa(2, false, 1, 31, 0, 2, runs: 1),
            Pa(3, false, 5, 31, 1, 2),
            Pa(7, false, 2, 31, 1, 2, runs: 2),
            Pa(9, true, 22, 4, 2, 3),
        };
        var g = Game(3, 2,
            new[] { Bat(5, 1, hits: 3, doubles: 1, runs: 1), Bat(1, 2, hits: 1, rbi: 1), Bat(2, 3, hits: 1, rbi: 2) },
            new[] { Pit(3, 18, 2, 3), Pit(4, 9, 0, 2) }, log);

        // 場面が無ければ、3安打（二塁打1）1得点の選手5＝4.5 より、6回2失点の先発＝6+0.9−2＝4.9 が上。
        // 選手2: 1安打2打点＝3 ＋ 決勝打2 ＋ 逆転1 ＝ 6。
        var pick = MatchMvp.Choose(g, managerIsAway: false, Roster, C);

        Assert.Equal(2, pick!.PlayerId);
        Assert.Equal(6.0, pick.Score, 6);
        Assert.Equal(MatchMvpSceneKind.ComebackWinningHit, pick.BattingScene!.Kind);
        Assert.Equal("7回に逆転の決勝打、4打数1安打、2打点", MatchMvp.Describe(pick));
    }

    [Fact]
    public void WalkOffHit_GetsWinningHitAndWalkOff()
    {
        var log = new List<PlayLogEntry>
        {
            Pa(1, true, 21, 3, 0, 0, runs: 1),
            Pa(4, false, 1, 31, 0, 1, runs: 1),
            Pa(9, true, 22, 3, 1, 1),
            Pa(9, false, 2, 31, 1, 1, runs: 1),
        };
        var g = Game(2, 1, new[] { Bat(1, 1, hits: 1, rbi: 1), Bat(2, 2, hits: 1, rbi: 1) },
            new[] { Pit(3, 27, 1, 3) }, log);

        var scenes = MatchMvp.Scenes(g, managerIsAway: false, C).Batting;

        var walkOff = Assert.Single(scenes, s => s.Id == 2);
        Assert.Equal(MatchMvpSceneKind.WalkOff, walkOff.Scene.Kind);
        Assert.Equal(C.MvpWinningHit + C.MvpWalkOff, walkOff.Bonus, 6);
        Assert.True(walkOff.Scene.Bottom);
        // 4回裏の同点打も付く。
        var tying = Assert.Single(scenes, s => s.Id == 1);
        Assert.Equal(MatchMvpSceneKind.Tying, tying.Scene.Kind);
        Assert.Equal(C.MvpTying, tying.Bonus, 6);
    }

    [Fact]
    public void WalkOffPick_IsDescribedWithBottomOfInning()
    {
        var log = new List<PlayLogEntry>
        {
            Pa(1, true, 21, 3, 0, 0, runs: 1),
            Pa(9, false, 2, 31, 0, 1, runs: 2),
        };
        var g = Game(2, 1, new[] { Bat(2, 1, hits: 2, rbi: 2) }, new[] { Pit(3, 27, 1, 3), Pit(4, 0, 0, 0) }, log);

        var pick = MatchMvp.Choose(g, managerIsAway: false, Roster, C);

        Assert.Equal("9回裏にサヨナラ打、4打数2安打、2打点", MatchMvp.Describe(pick!));
    }

    [Fact]
    public void LeadTakenBack_MovesWinningHitToLaterBatter()
    {
        // 選手1の先制（1-0）→ 相手が追いつく（1-1）→ 選手2の勝ち越し（2-1）。決勝打は選手2だけ。
        var log = new List<PlayLogEntry>
        {
            Pa(2, false, 1, 31, 0, 0, runs: 1),
            Pa(5, true, 21, 3, 0, 1, runs: 1),
            Pa(6, false, 2, 31, 1, 1, runs: 1),
            Pa(9, true, 22, 3, 1, 2),
        };
        var g = Game(2, 1, new[] { Bat(1, 1, hits: 1, rbi: 1), Bat(2, 2, hits: 1, rbi: 1) }, new[] { Pit(3, 27, 1, 3) }, log);

        var scenes = MatchMvp.Scenes(g, managerIsAway: false, C).Batting;

        var only = Assert.Single(scenes);
        Assert.Equal(2, only.Id);
        Assert.Equal(MatchMvpSceneKind.WinningHit, only.Scene.Kind);
        Assert.Equal(C.MvpWinningHit, only.Bonus, 6);
    }

    [Fact]
    public void RunWithoutRbi_GivesNoScene()
    {
        // 失策で勝ち越した打席（打点0）は、打者の場面にしない。
        var log = new List<PlayLogEntry>
        {
            Pa(1, true, 21, 3, 0, 0, runs: 1),
            Pa(7, false, 1, 31, 0, 1, runs: 2, rbi: 0),
        };
        var g = Game(2, 1, new[] { Bat(1, 1) }, new[] { Pit(3, 27, 1, 3) }, log);

        Assert.Empty(MatchMvp.Scenes(g, managerIsAway: false, C).Batting);
    }

    [Fact]
    public void AwayTeamComebackInTop9_IsWinningHitNotWalkOff()
    {
        // 自校が先攻。9回表に逆転し、その裏を救援の選手4が1点差で締める。
        var log = new List<PlayLogEntry>
        {
            Pa(1, false, 21, 3, 0, 0, runs: 1),
            Pa(9, true, 2, 31, 0, 1, runs: 2),
            Pa(9, false, 22, 4, 1, 2),
        };
        var g = Game(1, 2, new[] { Bat(2, 1, hits: 1, rbi: 2) }, new[] { Pit(3, 24, 1, 3), Pit(4, 3, 0, 1) }, log,
            managerAway: true);

        var (batting, closer) = MatchMvp.Scenes(g, managerIsAway: true, C);

        Assert.Equal(MatchMvpSceneKind.ComebackWinningHit, Assert.Single(batting).Scene.Kind);
        Assert.Equal(4, closer!.Value.Id);
        Assert.Equal(9, closer.Value.Scene.Inning);
    }

    [Fact]
    public void Closer_OnlyWhenLeadIsWithinLimit_AndNotTheStarter()
    {
        PlayLogEntry[] Log(int lead, int lastPitcher) => new[]
        {
            Pa(1, true, 21, 3, 0, 0),
            Pa(1, false, 1, 31, 0, 0, runs: lead),
            Pa(9, true, 22, lastPitcher, 0, lead),
        };
        GameResult G(int lead, int lastPitcher) => Game(lead, 0, new[] { Bat(1, 1, hits: 1, rbi: lead) },
            new[] { Pit(3, 24, 0, 3), Pit(4, 3, 0, 1) }, Log(lead, lastPitcher));

        Assert.Equal(4, MatchMvp.Scenes(G(3, 4), false, C).Closer!.Value.Id);
        Assert.Null(MatchMvp.Scenes(G(4, 4), false, C).Closer);   // 4点差は締めにしない
        Assert.Null(MatchMvp.Scenes(G(2, 3), false, C).Closer);   // 先発の完投は締めにしない
    }

    [Fact]
    public void CloserPick_IsDescribedWithInning()
    {
        var log = new[]
        {
            Pa(1, true, 21, 3, 0, 0),
            Pa(1, false, 1, 31, 0, 0, runs: 1),
            Pa(9, true, 22, 4, 0, 1),
        };
        // 選手4: 1回無失点3奪三振＝1+0.9＋締め1＝2.9。先発の選手3は8回6失点＝8−6＝2（打者は載せない）。
        var g = Game(1, 0, new List<BattingLine>(), new[] { Pit(3, 24, 6, 0), Pit(4, 3, 0, 3) }, log);

        var pick = MatchMvp.Choose(g, managerIsAway: false, Roster, C);

        Assert.Equal(4, pick!.PlayerId);
        Assert.Equal("9回のリードを守り切り、1回を投げて無失点、3奪三振", MatchMvp.Describe(pick));
    }

    [Fact]
    public void Closer_NotGivenWhenTheLeadWasLostAfterEntering_AndWalkOffWinFollows()
    {
        // 3-2 の9回表に救援の選手4が上がる → 3-3 に追いつかれる → 9回裏にサヨナラ勝ち。締めではない。
        var log = new List<PlayLogEntry>
        {
            Pa(1, false, 1, 31, 0, 0, runs: 3),
            Pa(8, true, 21, 3, 0, 3, runs: 2),
            Pa(9, true, 22, 4, 2, 3, runs: 1),
            Pa(9, false, 2, 31, 3, 3, runs: 1),
        };
        var g = Game(4, 3, new[] { Bat(1, 1, hits: 1, rbi: 3), Bat(2, 2, hits: 1, rbi: 1) },
            new[] { Pit(3, 24, 2, 3), Pit(4, 3, 1, 0) }, log);

        Assert.Null(MatchMvp.Scenes(g, managerIsAway: false, C).Closer);
        var pick = MatchMvp.Choose(g, managerIsAway: false, Roster, C);
        Assert.Null(pick!.PitchingScene);
    }

    [Fact]
    public void Closer_StillGivenWhenTheLeadShrinksButHolds()
    {
        // 3-1 の9回表に救援の選手4 → 3-2 まで詰められるが逃げ切る。
        var log = new List<PlayLogEntry>
        {
            Pa(1, false, 1, 31, 0, 0, runs: 3),
            Pa(5, true, 21, 3, 0, 3, runs: 1),
            Pa(9, true, 22, 4, 1, 3, runs: 1),
        };
        var g = Game(3, 2, new[] { Bat(1, 1, hits: 1, rbi: 3) }, new[] { Pit(3, 24, 1, 3), Pit(4, 3, 1, 0) }, log);

        Assert.Equal(4, MatchMvp.Scenes(g, managerIsAway: false, C).Closer!.Value.Id);
    }

    [Fact]
    public void RbiMovesTheMargin_SecondRunOnAnErrorMakesATyingHitNotAComeback()
    {
        // 0-1 の4回裏に2点入るが打点は1（もう1点は失策）。打点で動いた点差は同点＝同点打。
        var log = new List<PlayLogEntry>
        {
            Pa(1, true, 21, 3, 0, 0, runs: 1),
            Pa(4, false, 1, 31, 0, 1, runs: 2, rbi: 1),
            Pa(9, true, 22, 3, 2, 1),
        };
        var g = Game(2, 1, new[] { Bat(1, 1, hits: 1, rbi: 1) }, new[] { Pit(3, 27, 1, 3) }, log);

        var scenes = MatchMvp.Scenes(g, managerIsAway: false, C).Batting;

        var s = Assert.Single(scenes);
        Assert.Equal(MatchMvpSceneKind.Tying, s.Scene.Kind);
        Assert.Equal(C.MvpTying, s.Bonus, 6);
    }

    [Fact]
    public void RbiMovesTheMargin_TheRealLeadTakenByAnErrorIsNotAWinningHit()
    {
        // 決勝点を実際に入れた打席でも、打点だけでは同点（もう1点は失策）なら決勝打にしない。
        var log = new List<PlayLogEntry>
        {
            Pa(1, true, 21, 3, 0, 0, runs: 1),
            Pa(8, false, 1, 31, 0, 1, runs: 2, rbi: 1),
        };
        var g = Game(2, 1, new[] { Bat(1, 1, hits: 1, rbi: 1) }, new[] { Pit(3, 27, 1, 3) }, log);

        var s = Assert.Single(MatchMvp.Scenes(g, managerIsAway: false, C).Batting);
        Assert.Equal(MatchMvpSceneKind.Tying, s.Scene.Kind);
    }

    [Fact]
    public void ComebackThatIsNotTheWinningHit_GetsComebackScene()
    {
        // 0-2 の3回裏に3点打で逆転（3-2）→ 7回表に追いつかれる（3-3）→ 8回裏に別の打者が勝ち越す（4-3）。
        var log = new List<PlayLogEntry>
        {
            Pa(1, true, 21, 3, 0, 0, runs: 2),
            Pa(3, false, 1, 31, 0, 2, runs: 3),
            Pa(7, true, 22, 3, 2, 3, runs: 1),
            Pa(8, false, 2, 31, 3, 3, runs: 1),
            Pa(9, true, 22, 3, 3, 4),
        };
        var g = Game(4, 3, new[] { Bat(1, 1, hits: 1, rbi: 3), Bat(2, 2, hits: 1, rbi: 1) }, new List<PitchingLine>(), log);

        var scenes = MatchMvp.Scenes(g, managerIsAway: false, C).Batting;

        var comeback = Assert.Single(scenes, x => x.Id == 1);
        Assert.Equal(MatchMvpSceneKind.Comeback, comeback.Scene.Kind);
        Assert.Equal(C.MvpComeback, comeback.Bonus, 6);
        Assert.Equal(MatchMvpSceneKind.WinningHit, Assert.Single(scenes, x => x.Id == 2).Scene.Kind);
        Assert.Equal("3回に逆転打、4打数1安打、3打点",
            MatchMvp.Describe(MatchMvp.Choose(g, managerIsAway: false, Roster, C)!));
    }

    [Fact]
    public void TyingHitAndWinningHitBySamePlayer_AddUp()
    {
        // 選手1: 3回裏に同点打（1-1）→ 相手が勝ち越す（1-2）→ 8回裏に決勝打（3-2）。
        var log = new List<PlayLogEntry>
        {
            Pa(1, true, 21, 3, 0, 0, runs: 1),
            Pa(3, false, 1, 31, 0, 1, runs: 1),
            Pa(5, true, 22, 3, 1, 1, runs: 1),
            Pa(8, false, 1, 31, 1, 2, runs: 2),
            Pa(9, true, 23, 3, 2, 3),
        };
        var g = Game(3, 2, new[] { Bat(1, 1, hits: 2, rbi: 3) }, new[] { Pit(3, 27, 2, 3) }, log);

        var scenes = MatchMvp.Scenes(g, managerIsAway: false, C).Batting.Where(x => x.Id == 1).ToList();
        Assert.Equal(2, scenes.Count);
        Assert.Equal(C.MvpTying + C.MvpWinningHit + C.MvpComeback, scenes.Sum(x => x.Bonus), 6);

        var pick = MatchMvp.Choose(g, managerIsAway: false, Roster, C);
        Assert.Equal(MatchMvpSceneKind.ComebackWinningHit, pick!.BattingScene!.Kind);
    }

    [Fact]
    public void ExtraInningWalkOff_IsWalkOff()
    {
        var log = new List<PlayLogEntry>
        {
            Pa(1, true, 21, 3, 0, 0, runs: 1),
            Pa(9, false, 1, 31, 0, 1, runs: 1),
            Pa(11, false, 2, 31, 1, 1, runs: 1),
        };
        var g = Game(2, 1, new[] { Bat(1, 1, hits: 1, rbi: 1), Bat(2, 2, hits: 1, rbi: 1) }, new[] { Pit(3, 33, 1, 3) }, log);

        var s = Assert.Single(MatchMvp.Scenes(g, managerIsAway: false, C).Batting, x => x.Id == 2);
        Assert.Equal(MatchMvpSceneKind.WalkOff, s.Scene.Kind);
        Assert.Equal(11, s.Scene.Inning);
    }

    [Fact]
    public void WildPitchLead_GivesNoWinningHitToTheBatter()
    {
        // 暴投で勝ち越し（打点0）。その打席の打者には場面を付けない。
        var log = new List<PlayLogEntry>
        {
            Pa(1, true, 21, 3, 0, 0, runs: 1),
            Pa(8, false, 1, 31, 0, 1, runs: 2, rbi: 0),
        };
        var g = Game(2, 1, new[] { Bat(1, 1) }, new[] { Pit(3, 27, 1, 3) }, log);

        Assert.Empty(MatchMvp.Scenes(g, managerIsAway: false, C).Batting);
    }

    [Theory]
    [InlineData(6, MatchMvpSceneKind.Opening, "6回に先制打、4打数1安打、1打点")]
    [InlineData(7, MatchMvpSceneKind.WinningHit, "7回に決勝打、4打数1安打、1打点")]
    public void FirstScoreOfTheGame_IsOpeningHitUpToSixthInning(int inning, MatchMvpSceneKind kind, string text)
    {
        var log = new List<PlayLogEntry>
        {
            Pa(inning, false, 1, 31, 0, 0, runs: 1),
            Pa(9, true, 21, 3, 0, 1),
        };
        var g = Game(1, 0, new[] { Bat(1, 1, hits: 1, rbi: 1) }, new List<PitchingLine>(), log);

        var scene = Assert.Single(MatchMvp.Scenes(g, managerIsAway: false, C).Batting);
        Assert.Equal(kind, scene.Scene.Kind);
        Assert.Equal(C.MvpWinningHit, scene.Bonus, 6);
        var pick = MatchMvp.Choose(g, managerIsAway: false, Roster, C);
        Assert.Equal(text, MatchMvp.Describe(pick!));
    }

    [Fact]
    public void FirstScoreCaughtUp_IsNotOpeningHit()
    {
        // 先に入れたが追いつかれ（1-1）、その後の勝ち越しは先制打でなく決勝打。先の1点には場面が付かない。
        var log = new List<PlayLogEntry>
        {
            Pa(2, false, 1, 31, 0, 0, runs: 1),
            Pa(4, true, 21, 3, 0, 1, runs: 1),
            Pa(5, false, 2, 31, 1, 1, runs: 1),
            Pa(9, true, 22, 3, 1, 2),
        };
        var g = Game(2, 1, new[] { Bat(1, 1, hits: 1, rbi: 1), Bat(2, 2, hits: 1, rbi: 1) }, new[] { Pit(3, 27, 1, 3) }, log);

        var s = Assert.Single(MatchMvp.Scenes(g, managerIsAway: false, C).Batting);
        Assert.Equal(2, s.Id);
        Assert.Equal(MatchMvpSceneKind.WinningHit, s.Scene.Kind);
    }

    [Fact]
    public void GameWithoutLog_ScoresAsBefore()
    {
        var g = Game(5, 1, new[] { Bat(1, 1, hits: 3, doubles: 1, rbi: 2, runs: 1) }, new[] { Pit(3, 18, 3, 5) },
            new List<PlayLogEntry>());

        var pick = MatchMvp.Choose(g, managerIsAway: false, Roster, C);

        Assert.Equal(6.5, pick!.Score, 6);
        Assert.Null(pick.BattingScene);
    }
}
