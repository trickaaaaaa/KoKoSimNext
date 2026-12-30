using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>優勝の号外（設計書06・2026-12-30）。主役の選び方・見出し・記事・得点表が、試合の記録と食い違わないこと。</summary>
public sealed class ChampionExtraTests
{
    private readonly ITestOutputHelper _out;
    public ChampionExtraTests(ITestOutputHelper o) => _out = o;

    private static PitchingLine P(string name, int id, int outs, int runs, int k)
        => new(name, outs, outs + runs + 4, 5, runs, k, 2, 110, id);

    private static BattingLine B(int order, FieldPosition pos, string name, int id, int hits = 1, int hr = 0, int rbi = 0, int dbl = 0)
        => new(order, pos, name, 4, 4, hits, dbl, 0, hr, rbi, 0, 1, id) { Positions = new[] { pos } };

    private static PlayLogEntry E(int inning, bool top, string batter, int id, PlateAppearanceResult r, int runs = 0, int order = 1,
        FieldPosition pos = FieldPosition.RightField, FieldPosition? by = null, double? bearing = null, BattedBallClass? cls = null)
        => new(inning, top, batter, r, runs, BatterOrder: order, BatterSourceId: id, BatterPosition: pos,
            FieldedBy: by, BattedBearingDeg: bearing, BattedClass: cls);

    private static readonly BattingLine[] Own =
    {
        B(1, FieldPosition.Catcher, "山縣　悠仁", 2), B(2, FieldPosition.FirstBase, "杉浦　大河", 3, dbl: 1),
        B(4, FieldPosition.RightField, "堀口　歩", 9, hits: 2, rbi: 2), B(9, FieldPosition.Pitcher, "遠藤　琉生", 1),
    };

    private static readonly BattingLine[] Opp =
    {
        B(1, FieldPosition.Catcher, "中村　俊介", 102), B(2, FieldPosition.RightField, "室田　漣", 109),
    };

    private static GameResult G(int[] away, int[] home, PitchingLine[] awayPit, PitchingLine[] homePit, params PlayLogEntry[] log)
        => new()
        {
            AwayName = "a", HomeName = "h", AwayRuns = away.Sum(), HomeRuns = home.Sum(), AwayLineScore = away, HomeLineScore = home,
            InningsPlayed = away.Length, TotalPitches = 0, PitcherChanges = 0, AwayPitching = awayPit, HomePitching = homePit,
            AwayBatting = Opp, HomeBatting = Own, Log = log,
        };

    private static ChampionExtraInput In(GameResult g, TournamentKind kind = TournamentKind.Summer, string label = "初出場")
        => new()
        {
            Result = g, OwnIsAway = false, OwnName = "宮前商工高校", OpponentName = "青雲学院高校", Kind = kind, Area = "神奈川",
            Month = 7, Day = 28, KoshienAppearance = label, Grades = new Dictionary<int, int> { [1] = 2, [9] = 3 },
            Road = new[] { new ChampionRoadGame("準決勝", "秦野台", 2, 1) },
        };

    /// <summary>9回表2死から三振で終わる試合。遠藤が一人で投げ切る。</summary>
    private static GameResult PitchersGame(int strikeOuts, int[] opponent) => G(
        opponent, new[] { 0, 0, 2, 0, 0, 0, 1, 0 },
        new[] { P("桑原　汰一", 101, 24, 3, 4) }, new[] { P("遠藤　琉生", 1, 27, opponent.Sum(), strikeOuts) },
        E(3, false, "杉浦　大河", 3, PlateAppearanceResult.Double, 2, 2, FieldPosition.FirstBase, FieldPosition.LeftField),
        E(7, false, "堀口　歩", 9, PlateAppearanceResult.Single, 1, 4, by: FieldPosition.CenterField),
        E(9, true, "室田　漣", 109, PlateAppearanceResult.Strikeout));

    private static readonly int[] TwoRuns = { 0, 1, 0, 0, 0, 1, 0, 0, 0 };

    [Fact]
    public void CompleteGameWithManyStrikeouts_MakesThePitcherTheHero()
    {
        var p = ChampionExtra.Compose(In(PitchersGame(11, TwoRuns)));
        Assert.True(p.Hero.Pitching);
        Assert.Equal(1, p.Hero.PlayerId);
        Assert.Equal("遠藤", p.Hero.Surname);
        Assert.Equal("11K完投", p.Hero.Feat);
        Assert.Equal("一点差の九回二死", p.TopLead);
        Assert.Equal("最後は空振り三振", p.TopAccent);
        Assert.Equal("宮前商工 初の甲子園", p.SideHeadline);
        Assert.Equal("祝 甲子園出場", p.Congratulation);
        Assert.Contains("宮前商工が青雲学院を三―二で下し、初めての甲子園出場を決めた。", p.MainText[0]);
        Assert.Contains("先発の遠藤琉生投手（二年）が九回を一人で投げ切った。", p.MainText);
        Assert.Contains("十一個の三振を奪い、二失点に抑えた。", p.MainText);
        Assert.Contains("打線は二回に先制を許したが、三回に二点を取って逆転した。", p.SubText);
        Assert.Contains("六回に追いつかれたものの、七回に一点を取って勝ち越した。", p.SubText);
        Assert.Contains("堀口歩右翼手（三年）の適時打が決勝点になった。", p.SubText);
        Assert.Equal("七回に勝ち越し", p.SubTitle);
    }

    [Fact]
    public void ScoreTable_MarksTheUnplayedBottomHalf_AndNamesTheBatteries()
    {
        var p = ChampionExtra.Compose(In(PitchersGame(11, TwoRuns)));
        Assert.Equal(new[] { "0", "1", "0", "0", "0", "1", "0", "0", "0" }, p.Away.Innings);
        Assert.Equal("×", p.Home.Innings[8]);
        Assert.Equal((2, 3), (p.Away.Total, p.Home.Total));
        Assert.Equal(("青雲学院", "宮前商工"), (p.Away.School, p.Home.School));
        Assert.Equal("（青）桑原―中村　（宮）遠藤―山縣", p.Batteries);
        Assert.Equal("▽二塁打　杉浦（宮）", p.LongHits);
        Assert.Equal(new[] { "準決勝", "決勝" }, p.Road.Select(r => r.Round));
        Assert.Equal((3, 2), (p.Road[1].OwnScore, p.Road[1].OpponentScore));
    }

    [Fact]
    public void Shutout_IsTheHeadline()
    {
        var p = ChampionExtra.Compose(In(PitchersGame(6, new int[9])));
        Assert.Equal("完封", p.Hero.Feat);
        Assert.Equal("九回二死", p.TopLead);
        Assert.Contains("宮前商工 3―0 青雲学院。遠藤琉生投手（二年）が一度も本塁を踏ませず、初めての甲子園出場を決めた。", p.MainText);
    }

    /// <summary>取ったアウトが足りない（途中から始めた試合など）なら、1人で投げていても完投・完封とは書かない。</summary>
    [Fact]
    public void OnePitcherWithTooFewOuts_IsNotACompleteGame()
    {
        var g = PitchersGame(11, TwoRuns) with { HomePitching = new[] { P("遠藤　琉生", 1, 1, 0, 1) } };
        var p = ChampionExtra.Compose(In(g));
        Assert.DoesNotContain("完", p.Hero.Feat);
        Assert.DoesNotContain(p.MainText.Concat(p.SubText), s => s.Contains("投げ切った") || s.Contains("〇回"));
    }

    private static GameResult HomeRunGame(PlateAppearanceResult result) => G(
        new[] { 1, 0, 0, 0, 2, 0, 0, 0, 0 }, new[] { 0, 0, 0, 3, 0, 0, 0, 2 },
        new[] { P("三宅　陸", 101, 24, 5, 4) }, new[] { P("遠藤　琉生", 1, 27, 3, 7) },
        E(4, false, "杉浦　大河", 3, PlateAppearanceResult.Double, 3, 2, by: FieldPosition.LeftField),
        E(8, false, "山縣　悠仁", 2, PlateAppearanceResult.Single, 0, 1, by: FieldPosition.LeftField),
        E(8, false, "堀口　歩", 9, result, 2, 4, by: FieldPosition.RightField, bearing: 31),
        E(9, true, "室田　漣", 109, PlateAppearanceResult.InPlayOut, by: FieldPosition.Shortstop, cls: BattedBallClass.Grounder));

    [Fact]
    public void DecisiveHomeRun_MakesTheBatterTheHero()
    {
        var p = ChampionExtra.Compose(In(HomeRunGame(PlateAppearanceResult.HomeRun), TournamentKind.SummerKoshien));
        Assert.False(p.Hero.Pitching);
        Assert.Equal((9, "堀口", "決勝2ラン"), (p.Hero.PlayerId ?? 0, p.Hero.Surname, p.Hero.Feat));
        Assert.Equal(("同点の八回", "右翼席へ決勝の一発"), (p.TopLead, p.TopAccent));
        Assert.Equal("宮前商工 初の日本一", p.SideHeadline);
        Assert.Contains("初めての優勝を果たした", p.MainText[0]);
        Assert.Contains("同点の八回、四番の堀口歩右翼手（三年）が走者を一人置いて、右翼席へ本塁打を放った。",
            ChampionExtra.Compose(In(HomeRunGame(PlateAppearanceResult.HomeRun))).MainText);   // 全国の初優勝は、1人の話でなく試合の流れを書く
        Assert.Contains("打線は初回に先制を許したが、四回に三点を取って逆転した。", p.MainText);
        Assert.Contains("先発の遠藤琉生投手（二年）は三失点で九回を投げ切った。", p.SubText);
        Assert.Contains(p.SubText, s => s.StartsWith("最後の打者を遊ゴロに打ち取ると、", StringComparison.Ordinal));
        Assert.Equal("祝 全国優勝", p.Congratulation);
    }

    [Fact]
    public void Walkoff_UsesTheBatter_AndDoesNotTalkAboutTheLastOut()
    {
        var g = G(new[] { 0, 0, 0, 0, 0, 0, 0, 0, 3 }, new[] { 0, 0, 0, 0, 0, 0, 0, 0, 4 },
            new[] { P("三宅　陸", 101, 25, 4, 4) }, new[] { P("遠藤　琉生", 1, 20, 1, 7), P("越川　遥斗", 12, 7, 2, 1) },
            E(9, false, "堀口　歩", 9, PlateAppearanceResult.HomeRun, 4, 4, bearing: -30));
        var p = ChampionExtra.Compose(In(g, label: "3年ぶり4回目"));
        Assert.Equal("サヨナラ弾", p.Hero.Feat);
        Assert.Equal(("三点を追う九回", "左翼席へサヨナラの一発"), (p.TopLead, p.TopAccent));
        Assert.Equal("4×", p.Home.Innings[8]);
        Assert.Equal("宮前商工 3年ぶりの甲子園", p.SideHeadline);
        Assert.Contains("三年ぶり四回目の甲子園出場を決めた", p.MainText[0]);
        Assert.DoesNotContain(p.MainText.Concat(p.SubText), s => s.Contains("最後の打者"));
        Assert.Contains("先発の遠藤琉生投手（二年）は六回を投げ、越川が締めた。", p.SubText);
    }

    /// <summary>大差の試合は、早い回の決勝打より、よく打った選手を主役にする。接戦なら決勝打が主役。</summary>
    [Fact]
    public void Blowout_PrefersTheBiggestBat_CloseGamePrefersTheGoAheadHit()
    {
        ChampionHero Hero(int[] home) => ChampionExtra.Compose(In(G(new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0 }, home,
            new[] { P("三宅　陸", 101, 24, home.Sum(), 4) }, new[] { P("遠藤　琉生", 1, 20, 1, 3), P("越川　遥斗", 12, 7, 0, 1) },
            E(2, false, "山縣　悠仁", 2, PlateAppearanceResult.Single, 2, 1, FieldPosition.Catcher, FieldPosition.LeftField)) with
        {
            HomeBatting = new[] { B(1, FieldPosition.Catcher, "山縣　悠仁", 2, rbi: 2), B(4, FieldPosition.RightField, "堀口　歩", 9, hits: 3, rbi: 3) },
        })).Hero;
        Assert.Equal(("山縣", "決勝打"), (Hero(new[] { 0, 2, 0, 0, 0, 0, 0, 0 }).Surname, Hero(new[] { 0, 2, 0, 0, 0, 0, 0, 0 }).Feat));
        Assert.Equal(("堀口", "3打点"), (Hero(new[] { 0, 2, 0, 0, 0, 3, 0, 0 }).Surname, Hero(new[] { 0, 2, 0, 0, 0, 3, 0, 0 }).Feat));
    }

    // ── 何度目の優勝か ──

    private static ChampionExtraPage Again(TournamentKind kind, ChampionPast past, bool wonBefore = false, bool spring = false)
        => ChampionExtra.Compose(In(PitchersGame(11, TwoRuns), kind) with { Past = past, WonBefore = wonBefore, SpringAppearance = spring });

    [Theory]
    [InlineData(TournamentKind.SummerKoshien, 0, 0, 0, false, false, "初の日本一", "初めての優勝を果たした", ChampionTone.First)]
    [InlineData(TournamentKind.SummerKoshien, 1, 3, 0, false, true, "2度目の日本一", "三年ぶり二度目の優勝を果たした", ChampionTone.Again)]
    [InlineData(TournamentKind.SummerKoshien, 1, 1, 1, false, true, "夏連覇", "二連覇を達成した", ChampionTone.Streak)]
    [InlineData(TournamentKind.SummerKoshien, 2, 1, 2, false, true, "夏3連覇", "三連覇を達成した", ChampionTone.Streak)]
    [InlineData(TournamentKind.SummerKoshien, 0, 0, 0, true, false, "春夏連覇", "春夏連覇を達成した", ChampionTone.Streak)]
    [InlineData(TournamentKind.SenbatsuKoshien, 0, 0, 0, true, false, "夏春連覇", "夏春連覇を達成した", ChampionTone.Streak)]
    [InlineData(TournamentKind.SummerKoshien, 0, 0, 0, false, true, "再び日本一", "優勝を果たした", ChampionTone.Again)]
    [InlineData(TournamentKind.Autumn, 0, 0, 0, false, false, "秋の神奈川初制覇", "初めての優勝を果たした", ChampionTone.First)]
    [InlineData(TournamentKind.Autumn, 2, 4, 0, false, false, "秋の神奈川3度目の制覇", "四年ぶり三度目の優勝を果たした", ChampionTone.Again)]
    [InlineData(TournamentKind.Jingu, 1, 1, 1, false, false, "神宮連覇", "二連覇を達成した", ChampionTone.Streak)]
    public void RepeatedTitles_ChangeTheHeadlineAndTheTone(TournamentKind kind, int titles, int since, int streak, bool other, bool wonBefore,
        string side, string achievement, ChampionTone tone)
    {
        var p = Again(kind, new ChampionPast(titles, since, streak, other, KnowsAll: true), wonBefore);
        Assert.Equal("宮前商工 " + side, p.SideHeadline);
        Assert.EndsWith(achievement + "。", p.MainText[0], StringComparison.Ordinal);
        Assert.Equal(tone, p.Tone);
    }

    /// <summary>転任先の学校は、来る前の優勝を知らない＝「初」と書かない。</summary>
    [Fact]
    public void AfterATransfer_ItDoesNotClaimAFirstTitle()
    {
        var p = Again(TournamentKind.Autumn, new ChampionPast(0, 0, 0, false, KnowsAll: false));
        Assert.Equal("宮前商工 秋の神奈川制す", p.SideHeadline);
        Assert.DoesNotContain("初めて", p.MainText[0]);
    }

    [Fact]
    public void SummerAfterASpringAppearance_IsAboutBothSeasons()
    {
        var p = Again(TournamentKind.Summer, ChampionPast.None, spring: true);
        Assert.Equal("宮前商工 春夏連続甲子園", p.SideHeadline);
        Assert.Contains("春夏連続の甲子園出場を決めた", p.MainText[0]);
    }

    [Fact]
    public void Past_CountsTitlesAtThisSchoolOnly()
    {
        TournamentHistoryEntry H(int year, TournamentKind kind, bool won = true) => new(year, kind, "決勝", won, -1, "宮前商工高校", 13);
        var history = new[]
        {
            H(1, TournamentKind.SummerKoshien), H(3, TournamentKind.SummerKoshien), H(4, TournamentKind.SummerKoshien),
            H(4, TournamentKind.SenbatsuKoshien), H(2, TournamentKind.SummerKoshien, won: false), H(5, TournamentKind.SummerKoshien),
        };
        Assert.Equal(new ChampionPast(3, 1, 2, true, true), ChampionPast.From(history, TournamentKind.SummerKoshien, year: 5, since: 1));
        Assert.Equal(new ChampionPast(2, 1, 2, true, false), ChampionPast.From(history, TournamentKind.SummerKoshien, year: 5, since: 3));
        Assert.Equal(new ChampionPast(0, 0, 0, true, true), ChampionPast.From(history, TournamentKind.SenbatsuKoshien, year: 3, since: 1));
        Assert.Equal(new ChampionPast(0, 0, 0, false, true), ChampionPast.From(history, TournamentKind.Autumn, year: 5, since: 1));
    }

    /// <summary>先制された回の裏にすぐ返したら、「二回に…二回に…」でなく「その裏に」と書く。</summary>
    [Fact]
    public void AnsweringInTheSameInning_IsWrittenAsTheBottomHalf()
    {
        var p = ChampionExtra.Compose(In(PitchersGame(11, new[] { 0, 0, 1, 0, 0, 0, 0, 0, 0 })));
        Assert.Contains("打線は三回に先制を許したが、その裏に二点を取って逆転した。", p.SubText);
    }

    /// <summary>打席の外で点が入った回は、どの一打が決勝点か言い切れない＝打者の名前を出さない。</summary>
    [Fact]
    public void RunScoredOutsideAPlateAppearance_IsNotCreditedToABatter()
    {
        var g = HomeRunGame(PlateAppearanceResult.Single) with { HomeLineScore = new[] { 0, 0, 0, 3, 0, 0, 0, 3 }, HomeRuns = 6 };
        var p = ChampionExtra.Compose(In(g));
        Assert.True(p.Hero.Pitching);
        Assert.DoesNotContain(p.MainText.Concat(p.SubText), s => s.Contains("決勝点"));
    }

    // ── 紙面の形 ──

    private static readonly ChampionMember[] Bench = Enumerable.Range(1, 20).Select(n => new ChampionMember(n, "選手" + n, 1 + n % 3)).ToArray();

    /// <summary>接戦で、決勝打のほかに目立った働きが無い試合（継投）。</summary>
    private static GameResult QuietGame(int[]? opponent = null, int[]? own = null) => G(
        opponent ?? new[] { 0, 1, 0, 0, 0, 0, 0, 0, 0 }, own ?? new[] { 0, 0, 0, 0, 0, 1, 1, 0 },
        new[] { P("三宅　陸", 101, 24, 2, 4) }, new[] { P("遠藤　琉生", 1, 18, 1, 3), P("越川　遥斗", 12, 9, 0, 1) },
        E(7, false, "堀口　歩", 9, PlateAppearanceResult.Single, 1, 4, by: FieldPosition.CenterField),
        E(9, true, "室田　漣", 109, PlateAppearanceResult.InPlayOut, by: FieldPosition.Shortstop, cls: BattedBallClass.Grounder));

    private static ChampionExtraPage Paper(GameResult g, TournamentKind kind = TournamentKind.Summer, ChampionPast? past = null, bool wonBefore = false, string label = "初出場", bool away = false)
        => ChampionExtra.Compose(In(g, kind, label) with
        {
            OwnIsAway = away,
            Past = past ?? ChampionPast.None, WonBefore = wonBefore, Members = Bench, HomeArea = "神奈川", Year = 2028, TournamentTitle = "2028年 選手権神奈川大会",
        });

    /// <summary>何度も優勝している学校（初優勝の紙面にならない）。</summary>
    private static readonly ChampionPast Twice = new(2, 2, 0, false, true);

    [Fact]
    public void Layout_FollowsTheStoryOfTheGame()
    {
        Assert.Equal(ChampionLayout.Hero, Paper(PitchersGame(11, TwoRuns)).Layout);                                   // 目立った主役
        Assert.Equal(ChampionLayout.Members, Paper(QuietGame()).Layout);                                              // 夏・主役を絞れない
        Assert.Equal(ChampionLayout.Members, Paper(QuietGame(), TournamentKind.SummerKoshien, Twice).Layout);
        Assert.Equal(ChampionLayout.Team, Paper(QuietGame(), TournamentKind.SummerKoshien).Layout);                   // 全国大会の初優勝
        Assert.Equal(ChampionLayout.Team, Paper(PitchersGame(11, TwoRuns), TournamentKind.SenbatsuKoshien).Layout);
        Assert.Equal(ChampionLayout.Hero, Paper(PitchersGame(11, TwoRuns), TournamentKind.SenbatsuKoshien, wonBefore: true).Layout);
        Assert.Equal(ChampionLayout.Local, Paper(QuietGame(), TournamentKind.Autumn).Layout);                          // 春と秋・継投
        Assert.Equal(ChampionLayout.Shutout, Paper(PitchersGame(6, new int[9])).Layout);
        Assert.Equal(ChampionLayout.Rout, Paper(QuietGame(own: new[] { 4, 0, 0, 0, 3, 1, 0, 0 })).Layout);
        Assert.Equal(ChampionLayout.Comeback, Paper(QuietGame(new[] { 2, 0, 1, 0, 0, 0, 0, 0, 0 }, new[] { 0, 0, 0, 0, 0, 0, 5, 0 })).Layout);
        Assert.Equal(ChampionLayout.Stadium, Paper(ExtraInnings(), away: true).Layout);
    }

    /// <summary>先攻の自校が、延長十二回の表に勝ち越して守り切る（継投）。</summary>
    private static GameResult ExtraInnings() => G(new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1 }, new int[12],
        new[] { P("遠藤　琉生", 1, 27, 0, 5), P("越川　遥斗", 12, 9, 0, 1) }, new[] { P("三宅　陸", 101, 36, 1, 4) },
        E(12, true, "堀口　歩", 9, PlateAppearanceResult.Single, 1, 4, by: FieldPosition.CenterField),
        E(12, false, "室田　漣", 109, PlateAppearanceResult.InPlayOut, by: FieldPosition.Shortstop, cls: BattedBallClass.Grounder))
        with { AwayBatting = Own, HomeBatting = Opp };

    /// <summary>重なったら、めったに起きない話を取る。3連覇 → 久しぶり → サヨナラ → 大逆転 → 完封。</summary>
    [Fact]
    public void Layout_PrefersTheRarestStory()
    {
        var walkoff = G(new[] { 0, 0, 0, 0, 0, 0, 0, 0, 3 }, new[] { 0, 0, 0, 0, 0, 0, 0, 0, 4 },
            new[] { P("三宅　陸", 101, 25, 4, 4) }, new[] { P("遠藤　琉生", 1, 27, 3, 7) },
            E(9, false, "堀口　歩", 9, PlateAppearanceResult.HomeRun, 4, 4, bearing: -30));
        var p = Paper(walkoff, TournamentKind.SummerKoshien);
        Assert.Equal(ChampionLayout.Walkoff, p.Layout);
        Assert.Equal(("サヨナラ", "堀口", "満塁弾"), (p.Feature.Big, p.Feature.Name, p.Feature.Lead));
        Assert.Equal(ChampionLayout.Vintage, Paper(walkoff, past: new ChampionPast(1, 5, 0, false, true)).Layout);
        Assert.Equal(ChampionLayout.Walkoff, Paper(walkoff, past: new ChampionPast(1, 4, 0, false, true)).Layout);
        Assert.Equal(ChampionLayout.Streak, Paper(walkoff, past: new ChampionPast(2, 1, 2, false, true)).Layout);
        Assert.Equal(ChampionLayout.Walkoff, Paper(walkoff, past: new ChampionPast(1, 1, 1, false, true)).Layout);     // 2連覇は旗を並べない
    }

    [Fact]
    public void Comeback_TellsHowFarBehindTheyWere()
    {
        var p = Paper(QuietGame(new[] { 2, 0, 3, 0, 0, 0, 0, 0, 1 }, new[] { 0, 0, 0, 0, 1, 0, 1, 5 }));
        var f = p.Feature;
        Assert.Equal(("大逆転", "最大5点差から", "8回に一挙5点"), (f.Big, f.Lead, f.Accent));
        Assert.Equal(new[] { 0, 0, 0, 0, 1, 1, 2, 7, 7 }, f.OwnProgress);
        Assert.Equal(new[] { 2, 2, 5, 5, 5, 5, 5, 5, 6 }, f.OpponentProgress);
        Assert.Equal((3, 8), (f.WorstInning, f.GoAheadInning));
        Assert.Contains("三回に〇―五と五点差をつけられた。", p.MainText);
        Assert.Contains("八回に五点を奪い、試合をひっくり返した。", p.MainText);
        Assert.False(f.Subject!.Pitching);
    }

    [Fact]
    public void Shutout_CountsWhatThePitcherDid()
    {
        var f = Paper(PitchersGame(6, new int[9])).Feature;
        Assert.Equal(("完封", "遠藤", (5, 6, 110)), (f.Big, f.Name, f.Pitching));
        var none = PitchersGame(6, new int[9]);
        none = none with { HomePitching = new[] { none.HomePitching[0] with { Hits = 0 } } };
        Assert.Equal("無安打", Paper(none).Feature.Big);
    }

    [Fact]
    public void Rout_ListsTheWholeLineup_AndAddsUpTheBench()
    {
        var starters = Enumerable.Range(1, 9).Select(i => B(i, (FieldPosition)(i - 1), "選手　" + i, 200 + i, hits: i == 4 ? 4 : 1, rbi: i == 4 ? 5 : 1)).ToArray();
        var g = QuietGame(own: new[] { 4, 0, 0, 0, 7, 0, 2, 1 }) with
        {
            HomeBatting = starters.Append(B(9, FieldPosition.LeftField, "代打　太郎", 220, hits: 2, rbi: 1) with { Entry = BoxEntry.PinchHit }).ToArray(),
        };
        var p = Paper(g);
        Assert.Equal(ChampionLayout.Rout, p.Layout);
        Assert.Equal(("打線爆発", "先発全員の14安打"), (p.Feature.Big, p.Feature.Lead));
        Assert.Equal(10, p.Feature.Lineup.Count);
        Assert.Equal((14, 14), (p.Feature.Lineup.Sum(x => x.Hits), p.Feature.Lineup.Sum(x => x.Rbi)));
        Assert.Equal(new[] { 4 }, p.Feature.Lineup.Where(x => x.Star).Select(x => x.Order));
        Assert.Equal("途中出場", p.Feature.Lineup[9].Name);
        Assert.Equal("選手1", p.Feature.Lineup[0].Name);   // 同じ姓が並ぶときは、名の1字目を添える
        Assert.Contains("五回に七点を奪った。", p.MainText);
    }

    /// <summary>
    /// 継投で入った投手が打席に立つと、成績の出場の仕方は「スタメン」のまま残る。紙面ではスタメンに数えず、途中出場へ入れる
    /// （数えるとスタメンが10人並び、その投手が無安打なら「先発全員安打」も消える）。
    /// </summary>
    [Fact]
    public void Rout_DoesNotCountAReliefPitcherWhoBats_AsAStarter()
    {
        var starters = Enumerable.Range(1, 9).Select(i => B(i, (FieldPosition)(i % 9), "選手　" + i, 200 + i, hits: i == 4 ? 4 : 1, rbi: i == 4 ? 5 : 1)).ToArray();
        var g = QuietGame(own: new[] { 4, 0, 0, 0, 7, 0, 2, 1 }) with { HomeBatting = starters.Append(B(9, FieldPosition.Pitcher, "救援　次郎", 221, hits: 0)).ToArray() };
        var p = Paper(g);
        Assert.Equal(ChampionLayout.Rout, p.Layout);
        Assert.Equal(9, p.Feature.Lineup.Count(x => x.Order > 0));
        Assert.Equal("途中出場", p.Feature.Lineup[9].Name);
        Assert.Equal("先発全員の12安打", p.Feature.Lead);
    }

    [Theory]
    [InlineData(TournamentKind.SummerKoshien, 2, "夏3連覇", "宮前商工　三年続けて夏の頂点に", 2026, 3)]
    [InlineData(TournamentKind.Autumn, 3, "秋4連覇", "宮前商工　四年続けて神奈川の頂点に", 2025, 4)]
    [InlineData(TournamentKind.Jingu, 7, "神宮8連覇", "宮前商工　八年続けて神宮の頂点に", 2024, 5)]
    public void Dynasty_RaisesOneFlagPerYear(TournamentKind kind, int streak, string big, string lead, int firstYear, int flags)
    {
        var f = Paper(QuietGame(), kind, new ChampionPast(streak, 1, streak, false, true)).Feature;
        Assert.Equal((big, lead), (f.Big, f.Lead));
        Assert.Equal(Enumerable.Range(firstYear, flags), f.TitleYears);
    }

    [Fact]
    public void LongWait_IsTheHeadline_EvenWhenTheEarlierTitleWasBeforeThisManager()
    {
        var f = Paper(QuietGame(), past: new ChampionPast(1, 12, 0, false, true)).Feature;
        Assert.Equal(("十二年ぶり", "宮前商工優勝", "決勝に先発した宮前商工の遠藤投手"), (f.Big, f.Name, f.Caption));
        Assert.Equal("二十三年ぶり", Paper(QuietGame(), past: new ChampionPast(0, 0, 0, false, false), label: "23年ぶり4回目").Feature.Big);
    }

    [Fact]
    public void LocalPaper_NamesThePitchersWhoShared()
    {
        var f = Paper(QuietGame(new int[9]), TournamentKind.Spring).Feature;
        Assert.Equal(("宮前商工優勝", "二投手が完封リレー", "春の", "神奈川", "神奈川版"), (f.Big, f.Accent, f.Season, f.Place, f.Edition));
        Assert.Equal("優勝を決め、両手を突き上げる越川と駆け寄る山縣", f.Caption);
        Assert.Equal((12, true), (f.Subject!.PlayerId ?? 0, f.Subject.Pitching));
    }

    [Fact]
    public void Stadium_PutsThePitchCountInTheHeadline()
    {
        var g = PitchersGame(14, TwoRuns);
        g = g with { HomePitching = new[] { g.HomePitching[0] with { Pitches = 168 } } };
        var p = Paper(g);
        Assert.Equal(ChampionLayout.Stadium, p.Layout);
        Assert.Equal(("168", "球", "遠藤", "9回完投"), (p.Feature.Big, p.Feature.Unit, p.Feature.Name, p.Feature.Lead));
        Assert.Equal(new[] { "青雲学院を振り切る", "十四奪三振" }, p.Feature.Tags);
        var extra = Paper(ExtraInnings(), away: true);
        Assert.Equal(new[] { "青雲学院を振り切る", "二投手でつなぐ" }, extra.Feature.Tags);
        Assert.Equal(("12", "回", "延長"), (extra.Feature.Big, extra.Feature.Unit, extra.Feature.Lead));
        Assert.Contains("延長十二回、一―〇で下し", extra.MainText[0]);
    }

    [Theory]
    [InlineData(0, "〇")]
    [InlineData(7, "七")]
    [InlineData(10, "十")]
    [InlineData(11, "十一")]
    [InlineData(20, "二十")]
    [InlineData(28, "二十八")]
    public void Kanji(int n, string s) => Assert.Equal(s, ChampionExtra.Kanji(n));

    /// <summary>本物の試合をまとめて回し、どんな試合でも紙面が組めて、点・主役・得点表が記録と合う。</summary>
    [Fact]
    public void RealGames_AlwaysMakeAConsistentPage()
    {
        var schools = Enumerable.Range(0, 6)
            .Select(i => new School { Id = 900 + i, Name = "第" + "一二三四五六"[i] + "高校", PrefectureId = 13, Strength = 45 + i * 6 }).ToArray();
        var resolver = new BackgroundMatchResolver(new KokoSim.Engine.Nation.Roster.NationRosters(new KokoSim.Engine.Nation.Roster.AiRosterDeps()), new GameContext(), yearIndex: 1);
        var feats = new Dictionary<string, int>();
        var layouts = new Dictionary<ChampionLayout, int>();
        for (int n = 0; n < 40; n++)
        {
            int x = n % 6, y = (x + 1 + n / 6 % 5) % 6;
            School a = schools[x], h = schools[y];
            var r = resolver.Resolve(a, h, new Xoshiro256Random((ulong)(n + 1)));
            if (r.Tied) continue;
            bool away = r.AwayRuns > r.HomeRuns;
            var p = ChampionExtra.Compose(new ChampionExtraInput
            {
                Result = r, OwnIsAway = away, OwnName = away ? a.Name : h.Name, OpponentName = away ? h.Name : a.Name,
                Kind = n % 2 == 0 ? TournamentKind.Summer : TournamentKind.Autumn, Area = "神奈川", Month = 7, Day = 28, KoshienAppearance = "初出場",
                HomeArea = "神奈川", Year = 2028, TournamentTitle = "2028年 選手権神奈川大会", Members = Bench,
            });
            layouts[p.Layout] = layouts.TryGetValue(p.Layout, out var made) ? made + 1 : 1;
            CheckFeature(p, r, away);
            var names = p.Hero.Pitching ? (away ? r.AwayPitching : r.HomePitching).Select(q => (q.SourceId, q.Name))
                : (away ? r.AwayBatting : r.HomeBatting).Select(q => (q.SourceId, q.Name));
            Assert.Contains(names, q => q.SourceId == p.Hero.PlayerId && q.Name.StartsWith(p.Hero.Surname, StringComparison.Ordinal));
            Assert.InRange(p.Hero.Feat.Length, 2, 7);
            Assert.Equal(r.AwayRuns, p.Away.Innings.Sum(Runs));
            Assert.Equal(r.HomeRuns, p.Home.Innings.Sum(Runs));
            Assert.Equal(p.Away.Innings.Count, p.Home.Innings.Count);
            Assert.NotEmpty(p.SubText);
            var all = string.Concat(p.MainText.Concat(p.SubText)) + p.TopLead + p.TopAccent + p.MainTitle + p.SubTitle;
            Assert.DoesNotContain("。。", all);
            Assert.DoesNotContain("〇点", all);
            Assert.DoesNotContain("〇回", all);
            var key = new string(p.Hero.Feat.Where(c => !char.IsDigit(c)).ToArray());
            feats[key] = feats.TryGetValue(key, out var seen) ? seen + 1 : 1;
            if (n < 16)
                _out.WriteLine($"[{p.Away.Total}-{p.Home.Total}] {p.SideHeadline}｜{p.Hero.Surname} {p.Hero.Feat}｜{p.TopLead} {p.TopAccent}\n"
                    + $"  ■{p.MainTitle} {string.Concat(p.MainText)}\n  ■{p.SubTitle} {string.Concat(p.SubText)}\n"
                    + $"  {string.Join("", p.Away.Innings)} / {string.Join("", p.Home.Innings)} {p.Batteries} {p.LongHits}");
        }
        _out.WriteLine(string.Join(" ", feats.OrderByDescending(f => f.Value).Select(f => f.Key + "=" + f.Value)));
        _out.WriteLine(string.Join(" ", layouts.OrderByDescending(f => f.Value).Select(f => f.Key + "=" + f.Value)));
        Assert.True(feats.Count >= 4, "主役の理由が偏りすぎている");
        Assert.True(layouts.Count >= 5, "紙面の形が偏りすぎている");
        Assert.True(layouts.Values.Max() <= 20, "同じ紙面ばかり出る");

        static int Runs(string cell) => cell == "×" ? 0 : int.Parse(cell.TrimEnd('×'));
    }

    /// <summary>紙面の形ごとの数字が、試合の記録と合う。</summary>
    private void CheckFeature(ChampionExtraPage p, GameResult r, bool away)
    {
        var f = p.Feature;
        int own = away ? r.AwayRuns : r.HomeRuns, opp = away ? r.HomeRuns : r.AwayRuns;
        var pitchers = away ? r.AwayPitching : r.HomePitching;
        var batters = away ? r.AwayBatting : r.HomeBatting;
        if (p.Layout != ChampionLayout.Hero)
            _out.WriteLine("<" + p.Layout + "> " + f.Big + f.Unit + "｜" + f.Name + "｜" + f.Lead + "｜" + f.Accent + "｜" + string.Join("・", f.Tags) + "｜" + f.Caption
                + "\n    " + string.Concat(p.MainText));
        if (p.Layout is not (ChampionLayout.Team or ChampionLayout.Members or ChampionLayout.Streak)) Assert.NotNull(f.Subject);
        if (p.Layout != ChampionLayout.Hero) Assert.NotEmpty(f.Big);
        switch (p.Layout)
        {
            case ChampionLayout.Comeback:
                Assert.Equal((own, opp), (f.OwnProgress[^1], f.OpponentProgress[^1]));
                Assert.Equal(r.InningsPlayed, f.OwnProgress.Count);
                Assert.True(f.OwnProgress[f.GoAheadInning - 1] > f.OpponentProgress[f.GoAheadInning - 1]);
                break;
            case ChampionLayout.Shutout:
                Assert.Equal((0, 1), (opp, pitchers.Count));
                Assert.Equal((pitchers[0].Hits, pitchers[0].StrikeOuts, pitchers[0].Pitches), f.Pitching);
                break;
            case ChampionLayout.Rout:
                Assert.Equal(batters.Sum(b => b.Hits), f.Lineup.Sum(b => b.Hits));
                Assert.Equal(batters.Sum(b => b.AtBats), f.Lineup.Sum(b => b.AtBats));
                Assert.Equal(9, f.Lineup.Count(b => b.Order > 0));
                Assert.Single(f.Lineup, b => b.Star);
                break;
        }
    }
}
