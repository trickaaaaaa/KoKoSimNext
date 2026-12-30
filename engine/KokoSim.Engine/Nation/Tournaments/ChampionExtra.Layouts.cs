using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>号外の紙面の形（2026-12-30 オーナー決定の11種類）。</summary>
public enum ChampionLayout
{
    /// <summary>主役の一面: 大きな写真に縦の大見出し。</summary>
    Hero,
    /// <summary>全員の一面: 輪の写真と「初優勝」。</summary>
    Team,
    /// <summary>球場の一面: 引きの写真と巨大な数字（球数・延長の回）。</summary>
    Stadium,
    /// <summary>地元紙の号外: 白黒。</summary>
    Local,
    /// <summary>サヨナラ: 打つ瞬間の連続写真。</summary>
    Walkoff,
    /// <summary>大逆転: 点の動きのグラフ。</summary>
    Comeback,
    /// <summary>完封: ゼロを並べる。</summary>
    Shutout,
    /// <summary>打線爆発: 巨大なスコアと打線の表。</summary>
    Rout,
    /// <summary>優勝メンバー: 上から見た輪と、ベンチ入り全員の名前。</summary>
    Members,
    /// <summary>連覇記念: 優勝した年の数だけ旗が並ぶ。</summary>
    Streak,
    /// <summary>昔の新聞: 「十二年ぶり」。</summary>
    Vintage,
}

/// <summary>ベンチ入りの1人（優勝メンバーの紙面）。</summary>
public sealed record ChampionMember(int Number, string Name, int Grade);

/// <summary>打線の表の1行。<see cref="Order"/>＝打順（途中出場のまとめは0）。</summary>
public sealed record ChampionBatter(int Order, string Position, string Name, int AtBats, int Hits, int Rbi, bool Star);

/// <summary>
/// 紙面の形ごとの、大見出しと数字。使わない物は空のまま。どれもその試合の記録から作る。
/// </summary>
public sealed record ChampionFeature
{
    /// <summary>いちばん大きな見出し（「サヨナラ」「168」「十二年ぶり」）。</summary>
    public string Big { get; init; } = "";
    /// <summary>大きな数字に添える字（「球」「回」）。</summary>
    public string Unit { get; init; } = "";
    /// <summary>見出しに出す選手の姓・校名。</summary>
    public string Name { get; init; } = "";
    public string Lead { get; init; } = "";
    public string Accent { get; init; } = "";
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    /// <summary>写真に写す選手。</summary>
    public ChampionHero? Subject { get; init; }
    public string Caption { get; init; } = "";
    /// <summary>回が終わるごとの得点（自校・相手）。延長も含む。</summary>
    public IReadOnlyList<int> OwnProgress { get; init; } = Array.Empty<int>();
    public IReadOnlyList<int> OpponentProgress { get; init; } = Array.Empty<int>();
    /// <summary>いちばん離された回・勝ち越した回（1始まり）。</summary>
    public int WorstInning { get; init; }
    public int GoAheadInning { get; init; }
    /// <summary>主役の投手の、許した安打・奪った三振・投げた球。</summary>
    public (int Hits, int StrikeOuts, int Pitches) Pitching { get; init; }
    public IReadOnlyList<ChampionBatter> Lineup { get; init; } = Array.Empty<ChampionBatter>();
    public IReadOnlyList<ChampionMember> Members { get; init; } = Array.Empty<ChampionMember>();
    /// <summary>優勝した年（古い順。最後が今回）。</summary>
    public IReadOnlyList<int> TitleYears { get; init; } = Array.Empty<int>();
    /// <summary>地元紙の得点表の下げ札（「春の」「神奈川」）と、版（「神奈川版」）。</summary>
    public string Season { get; init; } = "";
    public string Place { get; init; } = "";
    public string Edition { get; init; } = "";
}

public static partial class ChampionExtra
{
    /// <summary>「大逆転」と言う点差。</summary>
    public const int ComebackDeficit = 3;
    /// <summary>「打線爆発」と言う点差。</summary>
    public const int RoutMargin = 7;
    /// <summary>1人で投げ切ったときに、球数を大見出しにする数。</summary>
    public const int ManyPitches = 150;
    /// <summary>「○年ぶり」を大見出しにする年数。</summary>
    public const int LongGap = 5;
    /// <summary>旗を並べる連覇の数・並べる旗の数の上限。</summary>
    public const int DynastyTitles = 3, MaxFlags = 5;
    /// <summary>名前を並べる紙面に要る人数。</summary>
    public const int MinMembers = 9;

    /// <summary>
    /// 紙面の形を選ぶ。めったに起きない話から順に見る（3連覇以上 → 久しぶり → サヨナラ → 大逆転 → 完封 → 延長・球数 → 大差 → 全国大会の初優勝）。
    /// どれでもなければ、目立った選手がいる試合は主役の一面、いなければ夏は優勝メンバー、春と秋や継投の試合は地元紙。
    /// </summary>
    private static ChampionLayout PickLayout(Game g, ChampionHero hero)
    {
        var i = g.In;
        if (i.Past.Streak + 1 >= DynastyTitles) return ChampionLayout.Streak;
        if (YearsSinceTitle(i) >= LongGap) return ChampionLayout.Vintage;
        if (g.Walkoff) return ChampionLayout.Walkoff;
        if (g.GoAhead is not null && g.WorstDeficit >= ComebackDeficit) return ChampionLayout.Comeback;
        if (g.CompleteGame && g.OppRuns == 0) return ChampionLayout.Shutout;
        if (g.Innings > RegulationInnings || (g.CompleteGame && g.OwnPitching[0].Pitches >= ManyPitches)) return ChampionLayout.Stadium;
        if (g.OwnRuns - g.OppRuns >= RoutMargin) return ChampionLayout.Rout;
        if (IsNational(i.Kind) && i.Past.Titles == 0 && !i.WonBefore && !i.Past.OtherNational) return ChampionLayout.Team;
        if (hero.Standout) return ChampionLayout.Hero;
        if ((i.Kind is TournamentKind.Summer or TournamentKind.SummerKoshien) && i.Members.Count >= MinMembers) return ChampionLayout.Members;
        if (!IsNational(i.Kind) || g.OwnPitching.Count > 1) return ChampionLayout.Local;
        return ChampionLayout.Team;
    }

    private const int RegulationInnings = 9;

    /// <summary>前の優勝から何年か（初めて・分からないときは0）。夏の県大会は、来る前の年も甲子園の出場歴から分かる。</summary>
    private static int YearsSinceTitle(ChampionExtraInput i)
    {
        if (i.Past.Titles > 0) return i.Past.YearsSince;
        if (i.Kind != TournamentKind.Summer) return 0;
        int at = i.KoshienAppearance.IndexOf("年ぶり", StringComparison.Ordinal);
        return at > 0 && int.TryParse(i.KoshienAppearance.Substring(0, at), out var n) ? n : 0;
    }

    private static ChampionFeature FeatureOf(Game g, ChampionHero hero, ChampionLayout layout) => layout switch
    {
        ChampionLayout.Team => TeamFeature(g),
        ChampionLayout.Stadium => StadiumFeature(g, hero),
        ChampionLayout.Local => LocalFeature(g, hero),
        ChampionLayout.Walkoff => new ChampionFeature
        {
            Big = "サヨナラ", Name = g.Decisive is null ? g.Own : hero.Surname, Lead = g.Decisive is { } d ? WalkoffBlow(d) : "",
            Subject = hero.Pitching ? BestBatter(g) : hero,
        },
        ChampionLayout.Comeback => ComebackFeature(g, hero),
        ChampionLayout.Shutout => ShutoutFeature(g),
        ChampionLayout.Rout => RoutFeature(g),
        ChampionLayout.Members => MembersFeature(g),
        ChampionLayout.Streak => StreakFeature(g),
        ChampionLayout.Vintage => VintageFeature(g),
        _ => new ChampionFeature { Subject = hero },
    };

    private static ChampionFeature TeamFeature(Game g)
    {
        int n = g.OwnPitching.Count, hits = g.OwnBatting.Sum(b => b.Hits);
        string first = n > 0 ? PlayerNameGenerator.Surname(g.OwnPitching[0].Name) : "", last = n > 0 ? PlayerNameGenerator.Surname(g.OwnPitching[n - 1].Name) : "";
        bool firstTitle = g.In.Past is { Titles: 0, OtherNational: false, KnowsAll: true } && !g.In.WonBefore;
        return new ChampionFeature
        {
            Big = firstTitle ? "初優勝" : "優勝", Name = g.Own,
            Lead = g.CompleteGame ? first + "が一人で投げ切る" : n == 2 ? "先発" + first + "から" + last + "へ" : n > 2 ? n + "人の投手でつなぐ" : "全員で守り切る",
            Accent = EveryStarterHit(g) ? "先発全員が安打" : hits + "安打で" + g.OwnRuns + "点を奪う",
        };
    }

    private static ChampionFeature StadiumFeature(Game g, ChampionHero hero)
    {
        bool extra = g.Innings > RegulationInnings;
        string beat = g.Opp + (g.OwnRuns - g.OppRuns <= CloseMargin ? "を振り切る" : "を下す");
        if (g.CompleteGame)
        {
            var p = g.OwnPitching[0];
            return new ChampionFeature
            {
                Big = p.Pitches.ToString(), Unit = "球", Name = PlayerNameGenerator.Surname(p.Name), Lead = extra ? "延長" + g.Innings + "回" : g.Innings + "回完投",
                Accent = "一人で投げ抜いた", Subject = PitcherOf(p),
                Tags = new[] { beat, p.StrikeOuts >= ManyStrikeOuts ? Kanji(p.StrikeOuts) + "奪三振" : p.Runs == 0 ? "無失点" : Kanji(p.Runs) + "失点完投" },
            };
        }
        int n = g.OwnPitching.Count;
        return new ChampionFeature
        {
            Big = g.Innings.ToString(), Unit = "回", Name = hero.Surname, Lead = "延長", Accent = "長い試合を制した", Subject = hero,
            Tags = new[] { beat, n > 1 ? Kanji(n) + "投手でつなぐ" : hero.Feat },
        };
    }

    private static ChampionFeature LocalFeature(Game g, ChampionHero hero)
    {
        int n = g.OwnPitching.Count;
        var last = n > 0 ? g.OwnPitching[n - 1] : null;
        var catcher = g.OwnBatting.LastOrDefault(b => b.Positions.Count > 0 ? b.Positions[b.Positions.Count - 1] == FieldPosition.Catcher : b.Position == FieldPosition.Catcher);
        var (season, place) = SeasonAndPlace(g.In);
        return new ChampionFeature
        {
            Big = g.Own + "優勝", Season = season, Place = place, Edition = g.In.HomeArea.Length > 0 ? g.In.HomeArea + "版" : "",
            Accent = n > 1 ? Kanji(n) + "投手" + (g.OppRuns == 0 ? "が完封リレー" : "でつなぐ") : hero.Feat.Length > 0 ? hero.Surname + "が" + hero.Feat : "全員でつかむ",
            Subject = last is null ? hero : PitcherOf(last),
            Caption = last is null ? "" : "優勝を決め、両手を突き上げる" + PlayerNameGenerator.Surname(last.Name)
                + (catcher is null ? "" : "と駆け寄る" + PlayerNameGenerator.Surname(catcher.Name)),
        };
    }

    private static ChampionFeature ComebackFeature(Game g, ChampionHero hero)
    {
        var h = g.GoAhead!;
        return new ChampionFeature
        {
            Big = "大逆転", Lead = "最大" + g.WorstDeficit + "点差から", Accent = h.Inning + "回に" + (h.Runs >= 3 ? "一挙" : "") + h.Runs + "点",
            OwnProgress = Progress(g, own: true), OpponentProgress = Progress(g, own: false), WorstInning = g.Worst!.Inning, GoAheadInning = h.Inning,
            Subject = hero.Pitching ? BestBatter(g) : hero,
        };
    }

    private static ChampionFeature ShutoutFeature(Game g)
    {
        var p = g.OwnPitching[0];
        return new ChampionFeature
        {
            Big = p.Hits == 0 ? "無安打" : "完封", Name = PlayerNameGenerator.Surname(p.Name), Subject = PitcherOf(p),
            Pitching = (p.Hits, p.StrikeOuts, p.Pitches),
        };
    }

    /// <summary>
    /// スタメン（打順ごとに最初の1人）。継投で入った投手は、打席に立つと出場の仕方が「スタメン」のまま成績に残る
    /// （<see cref="BoxEntry"/> に継投の区分が無い）ので、区分だけで数えると10人になる。試合結果の画面と同じ決まり。
    /// </summary>
    private static List<BattingLine> Starters(Game g)
    {
        var seen = new HashSet<int>();
        return g.OwnBatting.Where(b => b.Entry == BoxEntry.Starter && seen.Add(b.Order)).OrderBy(b => b.Order).ToList();
    }

    private static ChampionFeature RoutFeature(Game g)
    {
        var starters = Starters(g);
        var top = g.OwnBatting.OrderByDescending(starters.Contains).ThenByDescending(b => b.Rbi).ThenByDescending(b => b.Hits).First();
        var star = new ChampionHero(false, top.SourceId, PlayerNameGenerator.Surname(top.Name), "");   // 決勝の一打より、いちばん打った選手
        var rows = new List<ChampionBatter>();
        foreach (var b in starters)
            rows.Add(new ChampionBatter(b.Order, PositionMark(b.Positions.Count > 0 ? b.Positions[0] : b.Position), ShortName(g, b.Name), b.AtBats, b.Hits, b.Rbi,
                b.SourceId == star.PlayerId && b.SourceId is not null));
        var bench = g.OwnBatting.Where(b => !starters.Contains(b) && b.PlateAppearances > 0).ToList();
        if (bench.Count > 0) rows.Add(new ChampionBatter(0, "", "途中出場", bench.Sum(b => b.AtBats), bench.Sum(b => b.Hits), bench.Sum(b => b.Rbi), false));
        int hits = g.OwnBatting.Sum(b => b.Hits);
        return new ChampionFeature
        {
            Big = g.OwnRuns >= 10 ? "打線爆発" : "打線つながる", Lead = EveryStarterHit(g) ? "先発全員の" + hits + "安打" : hits + "安打" + g.OwnRuns + "得点",
            Subject = star, Lineup = rows,
        };
    }

    private static ChampionFeature MembersFeature(Game g)
    {
        var m = g.In.Members.OrderBy(x => x.Number).ToList();
        string count = Kanji(m.Count) + "人";
        return new ChampionFeature
        {
            Big = (g.In.Kind == TournamentKind.Summer ? DisplayNames.Current.Koshien + "へ向かう" : "夏の頂点に立った") + count, Members = m, Lead = g.In.TournamentTitle + " 優勝", Name = g.In.OwnName,
        };
    }

    private static ChampionFeature StreakFeature(Game g)
    {
        int n = g.In.Past.Streak + 1, flags = Math.Min(n, MaxFlags);
        var (season, place) = SeasonAndPlace(g.In);
        string head = g.In.Kind == TournamentKind.Jingu ? place : season.Substring(0, 1);
        return new ChampionFeature
        {
            Big = head + n + "連覇", Lead = g.Own + "　" + Kanji(n) + "年続けて" + (IsNational(g.In.Kind) ? season : place + "の") + "頂点に",
            TitleYears = Enumerable.Range(g.In.Year - flags + 1, flags).ToList(),
        };
    }

    private static ChampionFeature VintageFeature(Game g)
    {
        var p = g.OwnPitching.Count > 0 ? g.OwnPitching[0] : null;
        return new ChampionFeature
        {
            Big = Kanji(YearsSinceTitle(g.In)) + "年ぶり", Name = g.Own + "優勝", Subject = p is null ? null : PitcherOf(p),
            Caption = p is null ? "" : (g.CompleteGame ? "決勝で" + Kanji(g.Innings) + "回を投げ切った" : "決勝に先発した") + g.Own + "の" + PlayerNameGenerator.Surname(p.Name) + "投手",
        };
    }

    // ── 紙面ごとの記事 ──

    /// <summary>大逆転: 離されたところから、ひっくり返すまで。</summary>
    private static (string Title, IReadOnlyList<string> Text) ComebackArticle(Game g)
    {
        var h = g.GoAhead!;
        var w = g.Worst!;
        int batters = g.In.Result.Log.Count(e => e.Inning == h.Inning && e.IsTop == g.In.OwnIsAway);
        var s = new List<string>
        {
            Opening(g),
            InningKanji(w.Inning) + "に" + Kanji(w.OwnAfter) + "―" + Kanji(w.OppAfter) + "と" + Kanji(g.WorstDeficit) + "点差をつけられた。",
            InningKanji(h.Inning) + "に" + (batters >= RegulationInnings ? "打者" + Kanji(batters) + "人の攻撃で" : "") + Kanji(h.Runs) + "点を奪い、"
                + (h.OwnBefore < h.OppBefore ? "試合をひっくり返した。" : "勝ち越した。"),
        };
        if (DecisiveSentence(g) is { } d) s.Add(d);
        return (InningKanji(h.Inning) + "に試合が動く", s);
    }

    /// <summary>打線爆発・完封の、横書きの記事。</summary>
    private static IReadOnlyList<string> RoutArticle(Game g, ChampionFeature f)
    {
        var s = new List<string> { Opening(g) };
        var star = g.OwnBatting.FirstOrDefault(b => b.SourceId == f.Subject?.PlayerId && b.SourceId is not null);
        if (star is { Hits: > 0 })
            s.Add(Kanji(star.Order) + "番の" + Person(g, star.Name, star.SourceId, PositionName(star.Position)) + "は" + Kanji(star.Hits) + "安打" + (star.Rbi > 0 ? Kanji(star.Rbi) + "打点" : "") + "。");
        var big = g.Halves.Where(h => h.Own).OrderByDescending(h => h.Runs).First();
        int batters = g.In.Result.Log.Count(e => e.Inning == big.Inning && e.IsTop == g.In.OwnIsAway);
        s.Add(InningKanji(big.Inning) + "に" + (batters >= RegulationInnings ? "打者" + Kanji(batters) + "人で" : "") + Kanji(big.Runs) + "点を奪った。");
        s.AddRange(PitchingArticle(g).Text.Take(1));
        return s;
    }

    private static IReadOnlyList<string> ShutoutArticle(Game g)
    {
        var p = g.OwnPitching[0];
        var s = new List<string>
        {
            g.Own + " " + g.OwnRuns + "―0 " + g.Opp + "。" + Person(g, p.Name, p.SourceId, "投手") + "が一度も本塁を踏ませず、" + Achievement(g.In) + "。",
        };
        s.AddRange(ScoringArticle(g).Text.Take(2));
        return s;
    }

    /// <summary>全員・地元紙・昔の新聞: 誰か1人の話でなく、試合の流れから書く。</summary>
    private static (string Title, IReadOnlyList<string> Text) FlowArticle(Game g)
    {
        var (title, scoring) = ScoringArticle(g);
        return (title, new[] { Opening(g) }.Concat(scoring).ToList());
    }

    // ── 部品 ──

    private static IReadOnlyList<int> Progress(Game g, bool own)
    {
        var after = new int[g.Halves.Max(h => h.Inning)];
        foreach (var h in g.Halves) after[h.Inning - 1] = own ? h.OwnAfter : h.OppAfter;
        return after;
    }

    private static bool EveryStarterHit(Game g)
    {
        var starters = Starters(g);
        return starters.Count >= RegulationInnings && starters.All(b => b.Hits > 0);
    }

    private static ChampionHero PitcherOf(PitchingLine p) => new(true, p.SourceId, PlayerNameGenerator.Surname(p.Name), "");

    private static ChampionHero BestBatter(Game g)
    {
        if (g.Decisive is { } d && d.Result.IsHit()) return new ChampionHero(false, d.BatterSourceId, PlayerNameGenerator.Surname(d.BatterName), "");
        var b = g.OwnBatting.OrderByDescending(x => x.Rbi).ThenByDescending(x => x.Hits).FirstOrDefault();
        return new ChampionHero(false, b?.SourceId, b is null ? "" : PlayerNameGenerator.Surname(b.Name), "");
    }

    /// <summary>サヨナラの一打の短い言い方。</summary>
    private static string WalkoffBlow(PlayLogEntry d) => d.Result switch
    {
        PlateAppearanceResult.HomeRun => d.RunsScored switch { 1 => "本塁打", 4 => "満塁弾", var n => n + "ラン" },
        PlateAppearanceResult.Walk or PlateAppearanceResult.HitByPitch => "押し出し",
        _ => d.Result.IsHit() ? "適時打" : d.IsSacFly ? "犠飛" : "",
    };

    /// <summary>打線の表の名前。同じ姓の選手がいれば、名の1字目を添える。</summary>
    private static string ShortName(Game g, string name)
    {
        string surname = PlayerNameGenerator.Surname(name);
        if (g.OwnBatting.Count(b => PlayerNameGenerator.Surname(b.Name) == surname) < 2) return surname;
        string given = name.Substring(surname.Length).Trim(' ', '　');
        return given.Length > 0 ? surname + given.Substring(0, 1) : surname;
    }

    private static string PositionMark(FieldPosition p) => p switch
    {
        FieldPosition.Pitcher => "投",
        FieldPosition.Catcher => "捕",
        FieldPosition.FirstBase => "一",
        FieldPosition.SecondBase => "二",
        FieldPosition.ThirdBase => "三",
        FieldPosition.Shortstop => "遊",
        FieldPosition.LeftField => "左",
        FieldPosition.CenterField => "中",
        FieldPosition.RightField => "右",
        _ => "指",
    };

    private static (string Season, string Place) SeasonAndPlace(ChampionExtraInput i) => i.Kind switch
    {
        TournamentKind.SummerKoshien => ("夏の", DisplayNames.Current.Koshien),
        TournamentKind.SenbatsuKoshien => ("春の", DisplayNames.Current.Koshien),
        TournamentKind.Jingu => ("秋の", "神宮"),
        TournamentKind.Summer => ("夏の", i.Area),
        TournamentKind.Spring or TournamentKind.SpringRegional => ("春の", i.Area),
        _ => ("秋の", i.Area),
    };
}
