using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 実戦成長ループ（設計書02 §5.3a, Q8・2026-07-20）。出場者の精神力/走塁判断/捕手リードが
/// 試合出場で伸び、非出場者は伸びず、隠しcapで頭打ちになることを固定する。乱数不使用＝決定論。
/// </summary>
public sealed class MatchGrowthModelTests
{
    private static readonly SeasonCalendar Calendar = new();
    private static readonly GrowthStageTable Stages = new();
    private static readonly TrainingCoefficients C = new();

    private static DevelopingPlayer Fielder(int id, int grade = 2, GrowthType growth = GrowthType.Standard)
    {
        var p = new DevelopingPlayer { Id = id, Grade = grade, GrowthType = growth, Mental = 46, Lead = 46 };
        p.SetLevel(AbilityKind.Baserunning, 45);
        p.SetCap(AbilityKind.Baserunning, 80);
        p.MentalCap = 80;
        p.LeadCap = 80;
        return p;
    }

    private static BattingLine Bat(int order, FieldPosition pos, int sourceId, int pa)
        => new(order, pos, $"P{sourceId}", pa, pa, 0, 0, 0, 0, 0, 0, 0, sourceId) { Positions = new[] { pos } };

    private static GameResult Game(IReadOnlyList<BattingLine> homeBatting, IReadOnlyList<PitchingLine> homePitching)
        => new()
        {
            AwayName = "相手", HomeName = "自校", AwayRuns = 0, HomeRuns = 1,
            InningsPlayed = 9, TotalPitches = 250, PitcherChanges = 0,
            HomeBatting = homeBatting, HomePitching = homePitching,
        };

    [Fact]
    public void Participants_GainMentalAndBaserunningExp_NonParticipantsDoNot()
    {
        var starter = Fielder(1);
        var benchWarmer = Fielder(2);
        var roster = new List<DevelopingPlayer> { starter, benchWarmer };
        var game = Game(new[] { Bat(1, FieldPosition.SecondBase, starter.Id, 4) }, Array.Empty<PitchingLine>());

        MatchGrowthModel.Apply(game, managerIsAway: false, roster, null, week: 10, Calendar, Stages, C);

        Assert.True(starter.MentalExp > 0 || starter.Mental > 46, "出場者の精神力が伸びていない");
        Assert.True(starter.Exp(AbilityKind.Baserunning) > 0 || starter.Level(AbilityKind.Baserunning) > 45,
            "出場者の走塁判断が伸びていない");
        Assert.Equal(0.0, benchWarmer.MentalExp);
        Assert.Equal(46, benchWarmer.Mental);
        Assert.Equal(0.0, benchWarmer.Exp(AbilityKind.Baserunning));
    }

    [Fact]
    public void OnlyCatcher_GainsLead()
    {
        var catcher = Fielder(1);
        var infielder = Fielder(2);
        var roster = new List<DevelopingPlayer> { catcher, infielder };
        var game = Game(new[]
        {
            Bat(1, FieldPosition.Catcher, catcher.Id, 4),
            Bat(2, FieldPosition.Shortstop, infielder.Id, 4),
        }, Array.Empty<PitchingLine>());

        MatchGrowthModel.Apply(game, managerIsAway: false, roster, null, week: 10, Calendar, Stages, C);

        Assert.True(catcher.LeadExp > 0 || catcher.Lead > 46, "捕手出場でリードが伸びていない");
        Assert.Equal(0.0, infielder.LeadExp);
        Assert.Equal(46, infielder.Lead);
    }

    [Fact]
    public void Lead_UsesPositionsActuallyPlayed_NotDisplayPosition()
    {
        // 代打から捕手に入った控え・途中で捕手へ回った先発も伸びる。DHだけ・ほかの位置だけの選手は伸びない。issue #3001
        var starterCatcher = Fielder(1);
        var subCatcher = Fielder(2);      // 代打で出て捕手を守る（表示用の Position は仮の中堅）
        var movedShortstop = Fielder(3);  // 先発の遊撃手が途中で捕手へ
        var dh = Fielder(4);
        var outfielder = Fielder(5);
        var roster = new List<DevelopingPlayer> { starterCatcher, subCatcher, movedShortstop, dh, outfielder };
        var game = Game(new[]
        {
            Bat(1, FieldPosition.SecondBase, starterCatcher.Id, 4) with { Positions = new[] { FieldPosition.Catcher, FieldPosition.FirstBase } },
            Bat(2, FieldPosition.CenterField, subCatcher.Id, 1) with { Entry = BoxEntry.PinchHit, Positions = new[] { FieldPosition.Catcher } },
            Bat(3, FieldPosition.Shortstop, movedShortstop.Id, 4) with { Positions = new[] { FieldPosition.Shortstop, FieldPosition.Catcher } },
            Bat(4, FieldPosition.DesignatedHitter, dh.Id, 4),
            Bat(5, FieldPosition.CenterField, outfielder.Id, 4),
        }, Array.Empty<PitchingLine>());

        MatchGrowthModel.Apply(game, managerIsAway: false, roster, null, week: 10, Calendar, Stages, C);

        Assert.True(starterCatcher.LeadExp > 0);
        Assert.True(subCatcher.LeadExp > 0, "代打から捕手に入った選手のリードが伸びていない");
        Assert.True(movedShortstop.LeadExp > 0, "途中で捕手へ回った先発のリードが伸びていない");
        Assert.Equal(0.0, dh.LeadExp);
        Assert.Equal(0.0, outfielder.LeadExp);
    }

    [Fact]
    public void Pitcher_InBothLines_GrowsOnlyOnce()
    {
        var pitcher = Fielder(1);
        var roster = new List<DevelopingPlayer> { pitcher };
        var game = Game(
            new[] { Bat(9, FieldPosition.Pitcher, pitcher.Id, 3) },
            new[] { new PitchingLine($"P1", 27, 30, 5, 0, 8, 2, 120, pitcher.Id) });

        MatchGrowthModel.Apply(game, managerIsAway: false, roster, null, week: 10, Calendar, Stages, C);

        // 二重付与なし: 1試合ぶんのexpに一致（stage係数は週10・2年・Standard）。
        var stage = Stages.Coefficient(GrowthType.Standard, Calendar.StageIndex(2, 10));
        Assert.Equal(C.MatchMentalExp * stage, pitcher.MentalExp, 6);
    }

    [Fact]
    public void Captain_GrowsFasterThanTeammates_OnlyCaptainHimself()
    {
        var captain = Fielder(1);
        captain.IsCaptain = true;
        var mate = Fielder(2);
        var roster = new List<DevelopingPlayer> { captain, mate };
        var game = Game(new[]
        {
            Bat(1, FieldPosition.Catcher, captain.Id, 4),
            Bat(2, FieldPosition.Shortstop, mate.Id, 4),
        }, Array.Empty<PitchingLine>());

        MatchGrowthModel.Apply(game, managerIsAway: false, roster, null, week: 10, Calendar, Stages, C);

        var stage = Stages.Coefficient(GrowthType.Standard, Calendar.StageIndex(2, 10));
        Assert.Equal(C.MatchMentalExp * stage * C.CaptainMatchGrowthFactor, captain.MentalExp, 6);
        Assert.Equal(C.MatchMentalExp * stage, mate.MentalExp, 6);
        Assert.Equal(C.MatchBaserunningExp * stage * C.CaptainMatchGrowthFactor, captain.Exp(AbilityKind.Baserunning), 6);
        Assert.Equal(C.MatchLeadExp * stage * C.CaptainMatchGrowthFactor, captain.LeadExp, 6);
    }

    [Fact]
    public void Captain_WithFactorOne_GrowsSameAsTeammate()
    {
        var c = new TrainingCoefficients { CaptainMatchGrowthFactor = 1.0 };
        var captain = Fielder(1);
        captain.IsCaptain = true;
        var game = Game(new[] { Bat(1, FieldPosition.LeftField, captain.Id, 4) }, Array.Empty<PitchingLine>());

        MatchGrowthModel.Apply(game, managerIsAway: false, new List<DevelopingPlayer> { captain }, null, week: 10, Calendar, Stages, c);

        var stage = Stages.Coefficient(GrowthType.Standard, Calendar.StageIndex(2, 10));
        Assert.Equal(c.MatchMentalExp * stage, captain.MentalExp, 6);
    }

    [Fact]
    public void Growth_StopsAtHiddenCap_AndDiscardsExcess()
    {
        var p = Fielder(1);
        p.Mental = 79; // cap=80 の直下
        var roster = new List<DevelopingPlayer> { p };
        var game = Game(new[] { Bat(1, FieldPosition.LeftField, p.Id, 4) }, Array.Empty<PitchingLine>());

        for (var i = 0; i < 400; i++)
            MatchGrowthModel.Apply(game, managerIsAway: false, roster, null, week: 10, Calendar, Stages, C);

        Assert.Equal(80, p.Mental);       // cap 到達で停止
        Assert.Equal(0.0, p.MentalExp);   // 余剰expは破棄
    }

    [Fact]
    public void RegularCatcher_ThreeYearArc_LeadRisesMeaningfully()
    {
        // 育成カーブDoD（Q8(b)）: レギュラー捕手が年12試合×3年出場すると、リードが有意に伸びて
        // cap までは到達しない（時間アークの中庸帯）。週は各学年の夏前後を近似。
        var p = new DevelopingPlayer { Id = 1, Grade = 1, GrowthType = GrowthType.Standard, Mental = 46, Lead = 46 };
        p.MentalCap = 88;
        p.LeadCap = 88;
        p.SetLevel(AbilityKind.Baserunning, 45);
        p.SetCap(AbilityKind.Baserunning, 88);
        var roster = new List<DevelopingPlayer> { p };
        var game = Game(new[] { Bat(2, FieldPosition.Catcher, p.Id, 4) }, Array.Empty<PitchingLine>());

        for (var year = 1; year <= 3; year++)
        {
            p.Grade = year;
            for (var g = 0; g < 12; g++)
                MatchGrowthModel.Apply(game, managerIsAway: false, roster, null, week: 15 + g, Calendar, Stages, C);
        }

        Assert.InRange(p.Lead - 46, 5, 20);   // 3年間で+5〜+20（設計帯: 「実戦で開花」だが青天井ではない）
        Assert.InRange(p.Mental - 46, 3, 18);
        Assert.True(p.Lead < 88, "3年でcapへ張り付くのは伸びすぎ");
    }

    [Fact]
    public void AwaySide_UsesAwayLines()
    {
        var p = Fielder(1);
        var roster = new List<DevelopingPlayer> { p };
        var game = new GameResult
        {
            AwayName = "自校", HomeName = "相手", AwayRuns = 2, HomeRuns = 1,
            InningsPlayed = 9, TotalPitches = 250, PitcherChanges = 0,
            AwayBatting = new[] { Bat(1, FieldPosition.CenterField, p.Id, 4) },
        };

        MatchGrowthModel.Apply(game, managerIsAway: true, roster, null, week: 10, Calendar, Stages, C);
        Assert.True(p.MentalExp > 0, "Away側の自校出場者が伸びていない");
    }

    /// <summary>大きな大会の1試合ほど精神力が伸びる（県1.5・地区と神宮2・甲子園3倍・issue #3447）。走塁判断と捕手リードは変わらない。</summary>
    [Fact]
    public void BiggerTournaments_GrowMentalMore_ButNotBaserunningOrLead()
    {
        (double Mental, double Run, double Lead) Gain(TournamentKind? kind)
        {
            // 1上げるのに足りない量を見るため、必要な経験値がずっと大きい値から始める
            var p = Fielder(1);
            p.Mental = 78; p.MentalCap = 99; p.Lead = 78; p.LeadCap = 99; p.SetLevel(AbilityKind.Baserunning, 78); p.SetCap(AbilityKind.Baserunning, 99);
            MatchGrowthModel.Apply(Game(new[] { Bat(1, FieldPosition.Catcher, p.Id, 4) }, Array.Empty<PitchingLine>()), managerIsAway: false,
                new List<DevelopingPlayer> { p }, kind, week: 10, Calendar, Stages, C);
            Assert.Equal((78, 78, 78), (p.Mental, p.Lead, p.Level(AbilityKind.Baserunning)));   // 前提: まだ値は上がらない
            return (p.MentalExp, p.LeadExp, p.Exp(AbilityKind.Baserunning));
        }
        var practice = Gain(null);
        Assert.True(practice.Mental > 0);
        foreach (var (kind, mult) in new[]
        {
            (TournamentKind.Spring, 1.5), (TournamentKind.Summer, 1.5), (TournamentKind.Autumn, 1.5), (TournamentKind.Regional, 2.0),
            (TournamentKind.SpringRegional, 2.0), (TournamentKind.Jingu, 2.0), (TournamentKind.SummerKoshien, 3.0), (TournamentKind.SenbatsuKoshien, 3.0),
        })
        {
            var g = Gain(kind);
            Assert.Equal(practice.Mental * mult, g.Mental, 6);
            Assert.Equal((practice.Run, practice.Lead), (g.Run, g.Lead));
        }
    }

    /// <summary>代打の1打席でも、フル出場と同じだけ伸びる（オーナー決定 2026-12-30・issue #3447）。</summary>
    [Fact]
    public void AShortAppearance_CountsTheSameAsAFullGame()
    {
        double Gain(int pa)
        {
            var p = Fielder(1); p.Mental = 78; p.MentalCap = 99;
            MatchGrowthModel.Apply(Game(new[] { Bat(1, FieldPosition.LeftField, p.Id, pa) }, Array.Empty<PitchingLine>()), managerIsAway: false,
                new List<DevelopingPlayer> { p }, TournamentKind.Summer, week: 10, Calendar, Stages, C);
            return p.MentalExp;
        }
        Assert.Equal(Gain(5), Gain(1));
    }

    /// <summary>精神力の上限だけを広げ、ほかの能力の値と上限は1つも動かさない（乱数の順番も変えない・issue #3447）。</summary>
    [Fact]
    public void TheMentalCap_IsWider_AndNothingElseMoves()
    {
        IReadOnlyList<DevelopingPlayer> Intake(RosterCoefficients c)
            => Enumerable.Range(1, 60).SelectMany(year => ProspectGenerator.Intake(year, c, new Xoshiro256Random((ulong)year))).ToList();
        var now = Intake(new RosterCoefficients()); var old = Intake(new RosterCoefficients { MentalCapGapMean = new RosterCoefficients().CapGapMean });
        Assert.Equal(old.Count, now.Count);
        for (var i = 0; i < now.Count; i++)
        {
            Assert.InRange(now[i].MentalCap - old[i].MentalCap, 0, 10);
            Assert.Equal((old[i].Name, old[i].Mental, old[i].Lead, old[i].LeadCap, old[i].Leadership), (now[i].Name, now[i].Mental, now[i].Lead, now[i].LeadCap, now[i].Leadership));
            foreach (AbilityKind k in Enum.GetValues(typeof(AbilityKind)))
                Assert.Equal((old[i].Level(k), old[i].Cap(k)), (now[i].Level(k), now[i].Cap(k)));
        }
        Assert.InRange(now.Average(p => p.MentalCap) - old.Average(p => p.MentalCap), 8.5, 10.0);
    }
}
