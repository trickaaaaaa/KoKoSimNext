using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>勝ち上がりの1試合（号外の「優勝への道」）。</summary>
public sealed record ChampionRoadGame(string Round, string Opponent, int OwnScore, int OpponentScore);

/// <summary>
/// 同じ大会での、これまでの優勝（いまの学校に来てから）。「2度目」「連覇」「春夏連覇」の見出しに使う。
/// <see cref="Titles"/>＝今回より前の優勝の数・<see cref="YearsSince"/>＝最後の優勝から何年か（無ければ0）・
/// <see cref="Streak"/>＝去年まで続いている連覇の数・<see cref="OtherNational"/>＝直前のもう一つの全国大会（夏なら同じ年の春、
/// 春なら前の年の夏）も優勝している・<see cref="KnowsAll"/>＝学校の初めからの記録を全部持っているか（転任先の学校は、来る前の
/// 優勝を数えられない＝「初」と書かない）。
/// </summary>
public sealed record ChampionPast(int Titles, int YearsSince, int Streak, bool OtherNational, bool KnowsAll)
{
    public static readonly ChampionPast None = new(0, 0, 0, false, true);

    /// <summary>歴代大会の記録から数える。<paramref name="year"/>＝今回の年度・<paramref name="since"/>＝いまの学校に来た年度。</summary>
    public static ChampionPast From(IEnumerable<TournamentHistoryEntry> history, TournamentKind kind, int year, int since)
    {
        var won = new HashSet<int>();
        bool other = false;
        foreach (var e in history)
        {
            if (!e.ManagerIsChampion || e.Year < since) continue;
            if (e.Kind == kind && e.Year < year) won.Add(e.Year);
            // センバツは年度の終わり（3月）＝夏の甲子園の「同じ年の春」は1つ前の年度、センバツの「前の年の夏」は同じ年度
            if (kind == TournamentKind.SummerKoshien && e.Kind == TournamentKind.SenbatsuKoshien && e.Year == year - 1) other = true;
            if (kind == TournamentKind.SenbatsuKoshien && e.Kind == TournamentKind.SummerKoshien && e.Year == year) other = true;
        }
        int streak = 0;
        while (won.Contains(year - 1 - streak)) streak++;
        return new ChampionPast(won.Count, won.Count > 0 ? year - won.Max() : 0, streak, other, since <= 1);
    }
}

/// <summary>紙面の色合い。</summary>
public enum ChampionTone
{
    /// <summary>初めて・ふつうの優勝（赤）。</summary>
    First,
    /// <summary>2度目からの優勝（青）。</summary>
    Again,
    /// <summary>連覇・春夏連覇（金）。</summary>
    Streak,
}

/// <summary>号外の材料。試合の結果のほかは、大会の側（画面）が渡す。</summary>
public sealed record ChampionExtraInput
{
    public required GameResult Result { get; init; }
    public required bool OwnIsAway { get; init; }
    /// <summary>校名（「〜高校」は付いていても外す）。</summary>
    public required string OwnName { get; init; }
    public required string OpponentName { get; init; }
    public required TournamentKind Kind { get; init; }
    /// <summary>大会の土地（県大会＝「神奈川」・地区大会＝「関東」）。全国大会では使わない。</summary>
    public string Area { get; init; } = "";
    /// <summary>自校の県（「神奈川」）。地元紙の版に使う。</summary>
    public string HomeArea { get; init; } = "";
    /// <summary>大会の正式な名前（「2028年 全国高等学校野球選手権大会」）。</summary>
    public string TournamentTitle { get; init; } = "";
    public int Year { get; init; }
    public int Month { get; init; }
    public int Day { get; init; }
    /// <summary>夏の県大会だけ: 今回の甲子園が何年ぶり何回目か（<see cref="AppearanceLabel.For"/>。初めてなら「初出場」）。</summary>
    public string KoshienAppearance { get; init; } = "";
    /// <summary>全国大会だけ: 学校として、この大会で前に優勝したことがあるか（いまの監督が来る前も含む）。</summary>
    public bool WonBefore { get; init; }
    /// <summary>これまでの優勝。</summary>
    public ChampionPast Past { get; init; } = ChampionPast.None;
    /// <summary>夏の県大会だけ: 同じ年のセンバツにも出ていたか。</summary>
    public bool SpringAppearance { get; init; }
    /// <summary>自校の選手ID → 学年（1〜3）。分からない選手は載せない。</summary>
    public IReadOnlyDictionary<int, int> Grades { get; init; } = new Dictionary<int, int>();
    /// <summary>自校のベンチ入り（背番号のある選手）。</summary>
    public IReadOnlyList<ChampionMember> Members { get; init; } = Array.Empty<ChampionMember>();
    /// <summary>決勝より前の勝ち上がり（1回戦から順に）。</summary>
    public IReadOnlyList<ChampionRoadGame> Road { get; init; } = Array.Empty<ChampionRoadGame>();
}

/// <summary>号外の主役。写真と大見出しに使う。<see cref="Standout"/>＝1人で試合を決めたと言える働き。</summary>
public sealed record ChampionHero(bool Pitching, int? PlayerId, string Surname, string Feat)
{
    public bool Standout { get; init; }
}

/// <summary>得点表の1行。<see cref="Innings"/> は回ごとの表示（攻めなかった裏は「×」）。</summary>
public sealed record ChampionLine(string School, IReadOnlyList<string> Innings, int Total);

/// <summary>号外の紙面（文字だけ）。</summary>
public sealed record ChampionExtraPage
{
    public ChampionLayout Layout { get; init; }
    /// <summary>紙面の形ごとの大見出しと数字。</summary>
    public ChampionFeature Feature { get; init; } = new();
    public (int Year, int Month, int Day) Date { get; init; }
    public bool OwnIsAway { get; init; }
    public required string TopLead { get; init; }
    public required string TopAccent { get; init; }
    public required string SideHeadline { get; init; }
    public required ChampionHero Hero { get; init; }
    public ChampionTone Tone { get; init; }
    public required string MainTitle { get; init; }
    /// <summary>記事（文ごと）。枠に入らないときは後ろの文から落とす。</summary>
    public required IReadOnlyList<string> MainText { get; init; }
    public required string SubTitle { get; init; }
    public required IReadOnlyList<string> SubText { get; init; }
    public required ChampionLine Away { get; init; }
    public required ChampionLine Home { get; init; }
    public required string Batteries { get; init; }
    public required string LongHits { get; init; }
    public required string Congratulation { get; init; }
    public required IReadOnlyList<ChampionRoadGame> Road { get; init; }
}

/// <summary>
/// 優勝の号外の紙面を、試合の記録から組み立てる（設計書06・2026-12-30 オーナー決定）。主役の選び方・見出し・記事・得点表。
///
/// <para>読み取り専用の純関数＝乱数に触れない。記録に無いことは書かない（打席の外の得点で流れが追えない試合は、その文を省く）。
/// 言い回しは新聞の記事に寄せ、ゲームの内側の言葉は使わない。</para>
/// </summary>
public static partial class ChampionExtra
{
    /// <summary>「○K」と書く奪三振の数。</summary>
    public const int ManyStrikeOuts = 10;
    /// <summary>安打・打点だけで主役になる数。</summary>
    public const int ManyHits = 4;
    /// <summary>接戦とみなす点差。</summary>
    public const int CloseMargin = 2;
    /// <summary>得点表の下に載せる長打の人数（これより多いと「ほか」）。</summary>
    public const int MaxLongHitNames = 4;

    public static ChampionExtraPage Compose(ChampionExtraInput input)
    {
        var g = new Game(input);
        var hero = PickHero(g);
        var (lead, accent) = TopLine(g, hero);
        var layout = PickLayout(g, hero);
        var feature = FeatureOf(g, hero, layout);
        var (mainTitle, main) = MainArticle(g, hero);
        var (subTitle, sub) = hero.Pitching ? ScoringArticle(g) : PitchingArticle(g);
        switch (layout)
        {
            case ChampionLayout.Comeback:
                (mainTitle, main) = ComebackArticle(g);
                (subTitle, sub) = PitchingArticle(g);
                break;
            case ChampionLayout.Team or ChampionLayout.Local or ChampionLayout.Vintage:
                (mainTitle, main) = FlowArticle(g);
                (subTitle, sub) = PitchingArticle(g);
                break;
            case ChampionLayout.Rout:
                main = RoutArticle(g, feature);
                break;
            case ChampionLayout.Shutout:
                main = ShutoutArticle(g);
                break;
        }
        var road = input.Road.Append(new ChampionRoadGame("決勝", g.Opp, g.OwnRuns, g.OppRuns)).ToList();
        return new ChampionExtraPage
        {
            Layout = layout,
            Feature = feature,
            Date = (input.Year, input.Month, input.Day),
            OwnIsAway = input.OwnIsAway,
            TopLead = lead,
            TopAccent = accent,
            SideHeadline = SideHeadline(g),
            Hero = hero,
            Tone = ToneOf(input),
            MainTitle = mainTitle,
            MainText = main,
            SubTitle = subTitle,
            SubText = sub,
            Away = Line(g, away: true),
            Home = Line(g, away: false),
            Batteries = Batteries(g),
            LongHits = LongHits(g),
            Congratulation = "祝 " + Congratulated(input),
            Road = road,
        };
    }

    // ── 主役 ──

    private static ChampionHero PickHero(Game g)
    {
        var d = g.Decisive;
        var ace = g.OwnPitching.OrderByDescending(p => p.Outs).ThenBy(p => p.Runs).FirstOrDefault();
        bool alone = g.CompleteGame;
        ChampionHero Pitcher(string feat, bool standout = true) => new(true, ace!.SourceId, PlayerNameGenerator.Surname(ace.Name), feat) { Standout = standout };
        ChampionHero Batter(PlayLogEntry e, string feat, bool standout = true) => new(false, e.BatterSourceId, PlayerNameGenerator.Surname(e.BatterName), feat) { Standout = standout };

        if (g.Walkoff && d is not null)
            return Batter(d, d.Result == PlateAppearanceResult.HomeRun ? "サヨナラ弾" : d.Result.IsHit() ? "サヨナラ打" : "サヨナラ");
        if (alone && g.OppRuns == 0) return Pitcher(ace.StrikeOuts >= ManyStrikeOuts ? ace.StrikeOuts + "K完封" : "完封");
        if (alone && ace!.StrikeOuts >= ManyStrikeOuts) return Pitcher(ace.StrikeOuts + "K完投");
        if (alone && ace!.Runs == 1) return Pitcher("1失点完投");
        if (d is { Result: PlateAppearanceResult.HomeRun })
            return Batter(d, d.RunsScored switch { 4 => "決勝満塁弾", 1 => "決勝弾", var n => "決勝" + n + "ラン" });

        var star = g.OwnBatting.OrderByDescending(b => b.HomeRuns).ThenByDescending(b => b.Rbi).ThenByDescending(b => b.Hits).FirstOrDefault();
        ChampionHero Star(string feat, bool standout = true) => new(false, star!.SourceId, PlayerNameGenerator.Surname(star.Name), feat) { Standout = standout };
        if (star is not null && star.HomeRuns >= 2) return Star(star.HomeRuns + "本塁打");
        if (star is not null && star.Rbi >= ManyHits) return Star(star.Rbi + "打点");
        var slugger = g.OwnBatting.OrderByDescending(b => b.Hits).ThenByDescending(b => b.Rbi).FirstOrDefault();
        if (slugger is not null && slugger.Hits >= ManyHits)
            return new ChampionHero(false, slugger.SourceId, PlayerNameGenerator.Surname(slugger.Name), slugger.Hits + "安打") { Standout = true };
        if (alone) return Pitcher("完投", standout: false);
        // 早い回の一打で大きく離れた試合は、その一打より、よく打った選手か投手を主役にする
        bool close = d is not null && (g.OwnRuns - g.OppRuns <= CloseMargin || d.Inning * 2 > g.Innings);
        if (d is not null && d.Result.IsHit() && close) return Batter(d, "決勝打", standout: false);
        if (star is not null && star.Rbi >= 3) return Star(star.Rbi + "打点", standout: false);
        if (slugger is not null && slugger.Hits >= 3)
            return new ChampionHero(false, slugger.SourceId, PlayerNameGenerator.Surname(slugger.Name), slugger.Hits + "安打");
        if (ace is not null) return Pitcher(ace.StrikeOuts >= ManyStrikeOuts ? ace.StrikeOuts + "奪三振" : "好投", standout: ace.StrikeOuts >= ManyStrikeOuts);
        return d is not null ? Batter(d, "決勝点", standout: false) : new ChampionHero(false, null, g.Own, "");
    }

    // ── 見出し ──

    private static (string Lead, string Accent) TopLine(Game g, ChampionHero hero)
    {
        if (!hero.Pitching && g.Decisive is { } d && d.BatterSourceId == hero.PlayerId)
            return (g.SituationBefore(d) + InningKanji(d.Inning), Blow(d, g.Walkoff));
        return ((g.OwnRuns - g.OppRuns == 1 ? "一点差の" : "") + InningKanji(g.Innings) + (g.LastOut is null ? "" : "二死"),
            g.LastOut is { } o ? "最後は" + OutWord(o) : "全員で守り切る");
    }

    /// <summary>決勝点の一打の短い言い方（「右翼席へ決勝の一発」）。</summary>
    private static string Blow(PlayLogEntry d, bool walkoff)
    {
        string head = walkoff ? "サヨナラ" : "決勝";
        if (d.Result == PlateAppearanceResult.HomeRun) return StandOf(d) + "へ" + head + "の一発";
        if (d.Result.IsHit()) return (HitPlace(d) is { Length: > 0 } p ? p + "へ" : "") + head + "の一打";
        return d.Result is PlateAppearanceResult.Walk or PlateAppearanceResult.HitByPitch ? head + "の押し出し"
            : d.IsSacFly ? head + "の犠飛" : head + "の一点";
    }

    private static string SideHeadline(Game g)
    {
        string koshien = DisplayNames.Current.Koshien;
        string tail = g.In.Kind switch
        {
            TournamentKind.Summer => g.In.SpringAppearance ? "春夏連続" + koshien : SideAppearance(g.In.KoshienAppearance, koshien),
            TournamentKind.SummerKoshien => SideNational(g.In, "夏"),
            TournamentKind.SenbatsuKoshien => SideNational(g.In, "春"),
            TournamentKind.Jingu => SideTitle(g.In.Past, "神宮"),
            TournamentKind.Spring or TournamentKind.SpringRegional => SideTitle(g.In.Past, "春の" + g.In.Area),
            _ => SideTitle(g.In.Past, "秋の" + g.In.Area),
        };
        return g.Own + " " + tail;
    }

    /// <summary>全国大会: 春夏連覇 → 連覇 → 何度目 → 初めて の順に、いちばん大きな話を書く。</summary>
    private static string SideNational(ChampionExtraInput i, string season)
    {
        var p = i.Past;
        if (p.OtherNational) return season == "夏" ? "春夏連覇" : "夏春連覇";
        if (p.Streak > 0) return season + StreakWord(p.Streak);
        if (p.Titles > 0) return (p.Titles + 1) + "度目の日本一";
        return i.WonBefore ? "再び日本一" : "初の日本一";
    }

    private static string SideTitle(ChampionPast p, string where)
        => where + (p.Streak > 0 ? StreakWord(p.Streak) : p.Titles > 0 ? (p.Titles + 1) + "度目の制覇" : p.KnowsAll ? "初制覇" : "制す");

    /// <summary>去年まで <paramref name="before"/> 連覇のときの、今回の言い方（2なら「連覇」）。</summary>
    private static string StreakWord(int before) => before == 1 ? "連覇" : (before + 1) + "連覇";

    private static ChampionTone ToneOf(ChampionExtraInput i)
    {
        if (i.Past.Streak > 0 || i.Past.OtherNational || (i.Kind == TournamentKind.Summer && i.SpringAppearance)) return ChampionTone.Streak;
        return i.Past.Titles > 0 || i.WonBefore ? ChampionTone.Again : ChampionTone.First;
    }

    private static string Congratulated(ChampionExtraInput i)
    {
        if (i.Kind == TournamentKind.Summer) return DisplayNames.Current.Koshien + "出場";
        if (i.Past.OtherNational) return i.Kind == TournamentKind.SummerKoshien ? "春夏連覇" : "夏春連覇";
        return i.Past.Streak > 0 ? StreakWord(i.Past.Streak) : IsNational(i.Kind) ? "全国優勝" : "優勝";
    }

    private static string SideAppearance(string label, string koshien)
    {
        if (label == "初出場") return "初の" + koshien;
        int gap = label.IndexOf("年ぶり", StringComparison.Ordinal), streak = label.IndexOf("年連続", StringComparison.Ordinal);
        if (gap > 0) return label.Substring(0, gap + 3) + "の" + koshien;
        return streak > 0 ? label.Substring(0, streak + 3) + koshien : koshien + "へ";
    }

    // ── 記事 ──

    /// <summary>記事の書き出し（いつ・どこで・何対何・どんな優勝か）。</summary>
    private static string Opening(Game g)
        => Stage(g.In) + "の決勝は" + Kanji(g.In.Day) + "日に行われ、" + g.Own + "が" + g.Opp + "を"
            + (g.Innings > RegulationInnings ? "延長" + Kanji(g.Innings) + "回、" : "") + Kanji(g.OwnRuns) + "―" + Kanji(g.OppRuns) + "で下し、" + Achievement(g.In) + "。";

    /// <summary>決勝点が誰の何だったか（安打でない・言い切れないときは null）。</summary>
    private static string? DecisiveSentence(Game g) => g.Decisive is { } d && d.Result.IsHit()
        ? Person(g, d.BatterName, d.BatterSourceId, PositionName(d.BatterPosition)) + "の" + (d.Result == PlateAppearanceResult.HomeRun ? "本塁打" : "適時打") + "が決勝点になった。"
        : null;

    private static (string Title, IReadOnlyList<string> Text) MainArticle(Game g, ChampionHero hero)
    {
        var s = new List<string> { Opening(g) };
        if (hero.Pitching)
        {
            var p = g.OwnPitching.First(x => x.SourceId == hero.PlayerId && PlayerNameGenerator.Surname(x.Name) == hero.Surname);
            bool alone = g.CompleteGame;
            s.Add((g.OwnPitching[0] == p ? "先発の" : "") + Person(g, p.Name, p.SourceId, "投手") + "が"
                + (alone ? Kanji(g.Innings) + "回を一人で投げ切った。" : p.Outs >= 3 ? Kanji(p.Outs / 3) + "回を投げた。" : "試合を締めた。"));
            s.Add(p.StrikeOuts > 0
                ? Count(p.StrikeOuts) + "の三振を奪い、" + (p.Runs == 0 ? "得点を許さなかった。" : Kanji(p.Runs) + "失点に抑えた。")
                : p.Runs == 0 ? "得点を許さなかった。" : Kanji(p.Runs) + "失点だった。");
            if (alone && g.LastOut is { } o)
                s.Add((g.OwnRuns - g.OppRuns == 1 ? "一点差の" : "") + InningKanji(g.Innings) + "も、二死から最後の打者を" + OutWord(o)
                    + (o.Result == PlateAppearanceResult.Strikeout ? "に取り" : "に打ち取り") + "、" + g.Pick("マウンドで両手を突き上げた。", "両手を空へ突き上げた。", "駆け寄る仲間に囲まれた。"));
            return (p.Runs == 0 && alone ? g.Pick("一点も許さず", "ゼロを並べる", "本塁を踏ませず")
                : alone ? g.Pick("最後まで投げ切る", "一人で投げ抜く", "マウンドを譲らず") : g.Pick("流れを渡さず", "試合をつくる"), s);
        }

        var b = g.OwnBatting.FirstOrDefault(x => x.SourceId == hero.PlayerId && PlayerNameGenerator.Surname(x.Name) == hero.Surname);
        if (g.Decisive is { } d && d.BatterSourceId == hero.PlayerId)
        {
            string who = Kanji(d.BatterOrder) + "番の" + Person(g, d.BatterName, d.BatterSourceId, PositionName(d.BatterPosition));
            string scene = g.SituationBefore(d) + InningKanji(d.Inning) + "、" + who + "が";
            if (d.Result == PlateAppearanceResult.HomeRun)
                s.Add(scene + (d.RunsScored switch { 1 => "", 4 => "満塁から", var n => "走者を" + Kanji(n - 1) + "人置いて、" }) + StandOf(d) + "へ本塁打を放った。");
            else if (d.Result.IsHit())
                s.Add(scene + (HitPlace(d) is { Length: > 0 } p ? p + "へ" : "") + d.Result switch
                {
                    PlateAppearanceResult.Double => "二塁打を放った。",
                    PlateAppearanceResult.Triple => "三塁打を放った。",
                    _ => "安打を放った。",
                });
            else s.Add(scene + (d.IsSacFly ? "犠飛を打ち上げた。" : d.Result == PlateAppearanceResult.Walk ? "四球を選んだ。"
                : d.Result == PlateAppearanceResult.HitByPitch ? "死球で押し出した。" : "打席に立ち、走者が生還した。"));
            s.Add(g.Walkoff ? "生還した走者を囲んで、本塁の前に全員が集まった。" : "この一打が決勝点になった。");
        }
        else if (b is not null)
        {
            s.Add(Person(g, b.Name, b.SourceId, PositionName(b.Position)) + "が" + Kanji(b.AtBats) + "打数" + Kanji(b.Hits) + "安打と打線を引っ張った。");
        }
        if (b is not null && (b.Hits >= 2 || b.Rbi >= 2))
            s.Add("この日は" + (b.Hits > 0 ? Kanji(b.Hits) + "安打" : "") + (b.Rbi > 0 ? Kanji(b.Rbi) + "打点" : "") + "の活躍だった。");
        return (g.Walkoff ? g.Pick("最後に決めた", "一振りで決着", "劇的な幕切れ")
            : g.Decisive?.BatterSourceId == hero.PlayerId ? g.Pick("勝負を決めた一打", "試合を動かす", "値千金の一打") : g.Pick("打線を引っ張る", "打ちまくる"), s);
    }

    /// <summary>主役が投手のとき: 点の入り方。</summary>
    private static (string Title, IReadOnlyList<string> Text) ScoringArticle(Game g)
    {
        var s = new List<string>();
        string title = "打線も援護";
        var first = g.Halves.FirstOrDefault(h => h.Runs > 0);
        if (first is null) return (title, s);
        var turn = g.Halves.FirstOrDefault(h => h.Own && h.Runs > 0 && h.OwnAfter >= h.OppAfter);
        if (first.Own) s.Add("打線は" + InningKanji(first.Inning) + "に" + Kanji(first.Runs) + "点を先制した。");
        else if (turn is not null)
        {
            s.Add("打線は" + InningKanji(first.Inning) + "に先制を許したが、" + (turn.Inning == first.Inning ? "その裏" : InningKanji(turn.Inning)) + "に" + Kanji(turn.Runs) + "点を取って"
                + (turn.OwnAfter > turn.OppAfter ? "逆転した。" : "追いついた。"));
        }
        var goAhead = g.GoAhead;
        if (goAhead is not null && goAhead != first && goAhead != turn)
        {
            var tied = g.Halves.LastOrDefault(h => !h.Own && h.Runs > 0 && h.Order < goAhead.Order && h.OppAfter >= h.OwnAfter);
            s.Add((tied is not null ? InningKanji(tied.Inning) + (tied.OppAfter == tied.OwnAfter ? "に追いつかれたものの、" : "に勝ち越されたが、") : "")
                + InningKanji(goAhead.Inning) + "に" + Kanji(goAhead.Runs) + "点を取って" + (tied is { } t && t.OppAfter > t.OwnAfter ? "逆転した。" : "勝ち越した。"));
        }
        if (DecisiveSentence(g) is { } decisive) s.Add(decisive);
        var added = g.Halves.Where(h => h.Own && h.Runs > 0 && goAhead is not null && h.Order > goAhead.Order).Sum(h => h.Runs);
        if (added > 0) s.Add("その後も" + Kanji(added) + "点を加えた。");
        if (goAhead is not null)
            title = InningKanji(goAhead.Inning) + "に" + (goAhead == first ? "先制" : goAhead.OwnBefore < goAhead.OppBefore ? "逆転" : "勝ち越し");
        return (title, s);
    }

    /// <summary>主役が打者のとき: 投手陣と最後のアウト。</summary>
    private static (string Title, IReadOnlyList<string> Text) PitchingArticle(Game g)
    {
        var s = new List<string>();
        if (g.OwnPitching.Count == 0) return ("全員で守る", s);
        var first = g.OwnPitching[0];
        string starter = "先発の" + Person(g, first.Name, first.SourceId, "投手");
        string title;
        if (g.CompleteGame)
        {
            s.Add(starter + "は" + (first.Runs == 0 ? "得点を許さず、" : Kanji(first.Runs) + "失点で") + Kanji(g.Innings) + "回を投げ切った。");
            title = PlayerNameGenerator.Surname(first.Name) + "が最後まで";
        }
        else if (g.OwnPitching.Count == 1)
        {
            s.Add(starter + "は" + Kanji(first.Runs) + "失点だった。");
            title = "全員で守る";
        }
        else
        {
            var last = g.OwnPitching[g.OwnPitching.Count - 1];
            s.Add(starter + (first.Outs >= 3 ? "は" + Kanji(first.Outs / 3) + "回を投げ、" : "のあとを受け、")
                + (g.OwnPitching.Count == 2 ? "" : Kanji(g.OwnPitching.Count) + "人でつないだ。最後は") + PlayerNameGenerator.Surname(last.Name) + "が締めた。");
            title = "継投で守り切る";
        }
        if (g.LastOut is { } o)
            s.Add("最後の打者を" + OutWord(o) + (o.Result == PlateAppearanceResult.Strikeout ? "に取ると" : "に打ち取ると") + "、" + g.Pick("ベンチから全員がマウンドへ駆け寄った。", "マウンドに歓喜の輪ができた。", "選手が次々とマウンドへ集まった。"));
        int close = g.In.Road.Count(r => r.OwnScore - r.OpponentScore == 1);
        if (close >= 2) s.Add("一点差の試合を" + Tsu(close) + "勝ち抜いての決勝だった。");
        return (title, s);
    }

    // ── 得点表 ──

    private static ChampionLine Line(Game g, bool away)
    {
        var r = g.In.Result;
        var runs = away ? r.AwayLineScore : r.HomeLineScore;
        int n = Math.Max(r.AwayLineScore.Count, r.HomeLineScore.Count);
        var cells = new List<string>();
        for (int i = 0; i < n; i++)
        {
            string c = i < runs.Count ? runs[i].ToString() : "×";
            if (!away && i == n - 1 && i < runs.Count && r.WalkoffWin) c += "×";   // 裏の攻撃が途中で終わった
            cells.Add(c);
        }
        return new ChampionLine(SchoolNames.Stem(away == g.In.OwnIsAway ? g.In.OwnName : g.In.OpponentName), cells, away ? r.AwayRuns : r.HomeRuns);
    }

    private static string Batteries(Game g)
    {
        string Side(bool away)
        {
            var pitchers = away ? g.In.Result.AwayPitching : g.In.Result.HomePitching;
            var batters = away ? g.In.Result.AwayBatting : g.In.Result.HomeBatting;
            var catchers = batters.Where(b => b.Positions.Contains(FieldPosition.Catcher) || (b.Positions.Count == 0 && b.Position == FieldPosition.Catcher));
            return "（" + Mark(g, away) + "）" + string.Join("、", pitchers.Select(p => PlayerNameGenerator.Surname(p.Name)))
                + "―" + string.Join("、", catchers.Select(c => PlayerNameGenerator.Surname(c.Name)));
        }
        return Side(true) + "　" + Side(false);
    }

    private static string LongHits(Game g)
    {
        var r = g.In.Result;
        var all = r.AwayBatting.Select(b => (b, Away: true)).Concat(r.HomeBatting.Select(b => (b, Away: false))).ToList();
        string List(string label, Func<BattingLine, int> of)
        {
            var hit = all.Where(x => of(x.b) > 0).Select(x => PlayerNameGenerator.Surname(x.b.Name) + (of(x.b) > 1 ? of(x.b).ToString() : "") + "（" + Mark(g, x.Away) + "）").ToList();
            string names = string.Concat(hit.Take(MaxLongHitNames)) + (hit.Count > MaxLongHitNames ? "ほか" : "");
            return names.Length > 0 ? "▽" + label + "　" + names : "";
        }
        foreach (var line in new[] { List("本塁打", b => b.HomeRuns), List("三塁打", b => b.Triples), List("二塁打", b => b.Doubles) })
            if (line.Length > 0) return line;   // 1行だけ載せる（長打の大きいほうから）
        return "";
    }

    /// <summary>得点表の下で学校を指す1字。頭の字が同じ学校どうしなら、違いの出る最初の字。</summary>
    private static string Mark(Game g, bool away)
    {
        string a = away == g.In.OwnIsAway ? g.Own : g.Opp, b = away == g.In.OwnIsAway ? g.Opp : g.Own;
        for (int i = 0; i < a.Length; i++) if (i >= b.Length || a[i] != b[i]) return a.Substring(i, 1);
        return a.Substring(0, 1);
    }

    // ── 言葉 ──

    private static bool IsNational(TournamentKind k) => k is TournamentKind.SummerKoshien or TournamentKind.SenbatsuKoshien;

    private static string Stage(ChampionExtraInput i) => i.Kind switch
    {
        TournamentKind.SummerKoshien => "夏の" + DisplayNames.Current.Koshien,
        TournamentKind.SenbatsuKoshien => "春の" + DisplayNames.Current.Senbatsu,
        TournamentKind.Jingu => DisplayNames.Current.Jingu,
        TournamentKind.Summer => "夏の" + i.Area + "大会",
        TournamentKind.Spring or TournamentKind.SpringRegional => "春の" + i.Area + "大会",
        _ => "秋の" + i.Area + "大会",
    };

    private static string Achievement(ChampionExtraInput i)
    {
        if (i.Kind == TournamentKind.Summer)
        {
            string koshien = DisplayNames.Current.Koshien;
            if (i.SpringAppearance) return "春夏連続の" + koshien + "出場を決めた";
            return i.KoshienAppearance == "初出場" ? "初めての" + koshien + "出場を決めた"
                : i.KoshienAppearance.Length > 0 ? KanjiDigits(i.KoshienAppearance) + "の" + koshien + "出場を決めた" : koshien + "出場を決めた";
        }
        var p = i.Past;
        if (p.OtherNational) return i.Kind == TournamentKind.SummerKoshien ? "春夏連覇を達成した" : "夏春連覇を達成した";
        if (p.Streak > 0) return (p.Streak == 1 ? "二" : Kanji(p.Streak + 1)) + "連覇を達成した";
        if (p.Titles > 0) return Kanji(p.YearsSince) + "年ぶり" + Kanji(p.Titles + 1) + "度目の優勝を果たした";
        return i.WonBefore || !(IsNational(i.Kind) || p.KnowsAll) ? "優勝を果たした" : "初めての優勝を果たした";
    }

    private static string Person(Game g, string name, int? id, string role)
        => name.Replace("　", "").Replace(" ", "") + role + (id is int n && g.In.Grades.TryGetValue(n, out var y) ? "（" + Kanji(y) + "年）" : "");

    private static string PositionName(FieldPosition p) => p switch
    {
        FieldPosition.Pitcher => "投手",
        FieldPosition.Catcher => "捕手",
        FieldPosition.FirstBase => "一塁手",
        FieldPosition.SecondBase => "二塁手",
        FieldPosition.ThirdBase => "三塁手",
        FieldPosition.Shortstop => "遊撃手",
        FieldPosition.LeftField => "左翼手",
        FieldPosition.CenterField => "中堅手",
        FieldPosition.RightField => "右翼手",
        _ => "選手",
    };

    /// <summary>本塁打の飛び込んだ所（＋＝右翼側）。</summary>
    private static string StandOf(PlayLogEntry d) => d.BattedBearingDeg switch
    {
        null => "スタンド",
        < -22 => "左翼席",
        < -8 => "左中間席",
        <= 8 => "中堅席",
        <= 22 => "右中間席",
        _ => "右翼席",
    };

    private static string HitPlace(PlayLogEntry d) => d.FieldedBy switch
    {
        FieldPosition.LeftField => d.Result == PlateAppearanceResult.Single ? "左前" : "左翼",
        FieldPosition.CenterField => d.Result == PlateAppearanceResult.Single ? "中前" : "中堅",
        FieldPosition.RightField => d.Result == PlateAppearanceResult.Single ? "右前" : "右翼",
        _ => "",
    };

    private static string OutWord(PlayLogEntry o)
    {
        if (o.Result == PlateAppearanceResult.Strikeout)
            return o.PitchLog is { Count: > 0 } log && log[log.Count - 1].Kind == PitchKind.CalledStrike ? "見逃し三振" : "空振り三振";
        string at = o.FieldedBy switch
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
            _ => "",
        };
        if (at.Length == 0) return "凡打";
        return at + (o.BattedClass switch { BattedBallClass.Liner when o.BattedIsFly => "直", BattedBallClass.Fly when o.BattedIsFly => "飛", null => o.BattedIsFly ? "飛" : "ゴロ", _ => "ゴロ" });
    }

    private static string InningKanji(int inning) => (inning == 1 ? "初" : inning > 9 ? "延長" + Kanji(inning) : Kanji(inning)) + "回";

    private static readonly string[] Ones = { "〇", "一", "二", "三", "四", "五", "六", "七", "八", "九" };

    /// <summary>0〜99 の漢数字（0 は「〇」）。</summary>
    public static string Kanji(int n)
    {
        if (n < 10) return Ones[Math.Max(0, n)];
        int t = n / 10, o = n % 10;
        return (t > 1 ? Ones[t] : "") + "十" + (o > 0 ? Ones[o] : "");
    }

    private static string KanjiDigits(string s)
    {
        var b = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] is < '0' or > '9') { b.Append(s[i]); continue; }
            int n = 0;
            for (; i < s.Length && s[i] is >= '0' and <= '9'; i++) n = n * 10 + (s[i] - '0');
            i--;
            b.Append(Kanji(n));
        }
        return b.ToString();
    }

    private static string Count(int n) => n < 10 ? Tsu(n) : Kanji(n) + "個";

    private static string Tsu(int n) => n < 10 ? Ones[n] + "つ" : Kanji(n);

    // ── 試合の見方 ──

    /// <summary>1つの半回の得点と、その前後の点差。</summary>
    private sealed record Half(int Order, int Inning, bool Own, int Runs, int OwnBefore, int OppBefore, int OwnAfter, int OppAfter);

    private sealed class Game
    {
        public readonly ChampionExtraInput In;
        public readonly string Own, Opp;
        public readonly int OwnRuns, OppRuns, Innings;
        public readonly bool Walkoff;
        public readonly IReadOnlyList<PitchingLine> OwnPitching;
        public readonly IReadOnlyList<BattingLine> OwnBatting;
        /// <summary>1人の投手が、守った回のアウトを全部取った。</summary>
        public readonly bool CompleteGame;
        public readonly List<Half> Halves = new();
        /// <summary>最後まで守ったリードを取った半回。</summary>
        public readonly Half? GoAhead;
        /// <summary>いちばん離された半回と、その点差（一度も負けていなければ null・0）。</summary>
        public readonly Half? Worst;
        public readonly int WorstDeficit;
        /// <summary>決勝点の打席（打席の外の得点だった・記録と点が合わないときは null）。</summary>
        public readonly PlayLogEntry? Decisive;
        /// <summary>自校が守って終わった試合の、最後のアウトの打席。</summary>
        public readonly PlayLogEntry? LastOut;

        public Game(ChampionExtraInput input)
        {
            In = input;
            var r = input.Result;
            Own = SchoolNames.Stem(input.OwnName);
            Opp = SchoolNames.Stem(input.OpponentName);
            OwnRuns = input.OwnIsAway ? r.AwayRuns : r.HomeRuns;
            OppRuns = input.OwnIsAway ? r.HomeRuns : r.AwayRuns;
            Innings = r.InningsPlayed;
            Walkoff = r.WalkoffWin && !input.OwnIsAway;
            OwnPitching = input.OwnIsAway ? r.AwayPitching : r.HomePitching;
            OwnBatting = input.OwnIsAway ? r.AwayBatting : r.HomeBatting;
            CompleteGame = OwnPitching.Count == 1 && OwnPitching[0].Outs >= r.InningsPlayed * 3;

            int own = 0, opp = 0, order = 0;
            for (int i = 0; i < Math.Max(r.AwayLineScore.Count, r.HomeLineScore.Count); i++)
            {
                foreach (bool top in new[] { true, false })
                {
                    var line = top ? r.AwayLineScore : r.HomeLineScore;
                    if (i >= line.Count) continue;
                    bool mine = top == input.OwnIsAway;
                    int a = own, b = opp;
                    if (mine) own += line[i]; else opp += line[i];
                    Halves.Add(new Half(order++, i + 1, mine, line[i], a, b, own, opp));
                }
            }
            GoAhead = Halves.LastOrDefault(h => h.Own && h.OwnBefore <= h.OppBefore && h.OwnAfter > h.OppAfter);
            foreach (var h in Halves)
                if (h.OppAfter - h.OwnAfter > WorstDeficit) (Worst, WorstDeficit) = (h, h.OppAfter - h.OwnAfter);
            Decisive = FindDecisive();
            var last = r.Log.Count > 0 ? r.Log[r.Log.Count - 1] : null;
            if (last is not null && last.IsTop != input.OwnIsAway && !Walkoff && last.RunsScored == 0
                && last.Result is PlateAppearanceResult.Strikeout or PlateAppearanceResult.InPlayOut)
                LastOut = last;
        }

        /// <summary>言い換えを1つ選ぶ（日付と得点で決まる＝同じ試合ならいつも同じ紙面・乱数は使わない）。</summary>
        public string Pick(params string[] words) => words[(In.Day * 3 + OwnRuns * 5 + OppRuns * 7 + In.Result.TotalPitches) % words.Length];

        private PlayLogEntry? FindDecisive()
        {
            if (GoAhead is null) return null;
            int score = GoAhead.OwnBefore, runs = 0;
            PlayLogEntry? found = null;
            foreach (var e in In.Result.Log)
            {
                if (e.Inning != GoAhead.Inning || e.IsTop != In.OwnIsAway) continue;
                runs += e.RunsScored;
                if (found is null && score <= GoAhead.OppBefore && score + e.RunsScored > GoAhead.OppBefore) found = e;
                score += e.RunsScored;
            }
            return runs == GoAhead.Runs ? found : null;   // 暴投・盗塁などの得点が混ざる回は、どの一打か言い切れない
        }

        /// <summary>打席に入った時点の点差（「同点の」「一点を追う」。先頭の得点なら「先制の」）。</summary>
        public string SituationBefore(PlayLogEntry e)
        {
            var h = GoAhead!;
            int own = h.OwnBefore;
            foreach (var x in In.Result.Log)
            {
                if (ReferenceEquals(x, e)) break;
                if (x.Inning == e.Inning && x.IsTop == e.IsTop) own += x.RunsScored;
            }
            int behind = h.OppBefore - own;
            return behind > 0 ? Kanji(behind) + "点を追う" : own == 0 ? "両校無得点の" : "同点の";
        }
    }
}
