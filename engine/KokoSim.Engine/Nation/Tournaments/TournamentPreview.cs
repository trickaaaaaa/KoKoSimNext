using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Tactics;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>優勝争いの格付けマーク（設計書06 §3.5b）。◎優勝候補 / ○対抗 / ▲ダークホース / 無印。</summary>
public enum ContenderMark { Favorite, Contender, DarkHorse, None }

/// <summary>
/// 大会プレビューの舞台（設計書06 §3.5b）。リード文とメタ文言だけを出し分ける
/// ＝格付け・3軸・寸評のロジックは共通（大会が変わっても評価の物差しは変えない）。
/// <b>文言は engine が組む</b>（UIで文字列を組み立てない原則）。
/// </summary>
public enum PreviewStage
{
    /// <summary>秋季県大会（既定。旧来の文言）。</summary>
    Autumn,
    /// <summary>夏の県予選。</summary>
    SummerPrefecture,
    /// <summary>夏の甲子園（49代表・次のステージが無い）。</summary>
    SummerKoshien,
    /// <summary>秋季地区大会（関東・九州等10地区。県大会の上位校が集う）。</summary>
    Regional,
    /// <summary>明治神宮大会（各地区の王者が集う。次のステージという言い方が無い＝終着点の文言）。</summary>
    Jingu,
    /// <summary>春のセンバツ本戦（32校・次のステージが無い）。</summary>
    SenbatsuKoshien,
    /// <summary>
    /// 秋季地区予選のブロックリーグ戦（神奈川・issue #772/#783）。総当たりで負けても終わらず、優勝も無い
    /// ＝「優勝」「シード」「短期決戦」の語を使わない。各ブロックの上位 berths 校が県大会へ進む。
    /// </summary>
    DistrictLeague,
    /// <summary>春季県大会（4月・issue #2302）。3年生がまだ居る（引退は夏）。次は春季地区大会（県の枠ぶん）。</summary>
    Spring,
    /// <summary>春季地区大会（5月・issue #2302）。後に続く大会が無い＝終着点の文言。「{area}屈指」は地区。</summary>
    SpringRegional,
    /// <summary>春季地区予選（勝ち抜き戦・issue #2362）。県大会（春）の出場権をかけた地区ごとの予選＝3年生がまだ居る。次は春季県大会。</summary>
    SpringDistrict,
    /// <summary>
    /// 春季地区予選のブロックリーグ戦（神奈川・issue #2600）。リーグ戦の言い方（優勝・シードを書かない）は
    /// <see cref="DistrictLeague"/> と同じで、時期だけが春＝3年生がまだ居て、夏が残っている。
    /// </summary>
    SpringDistrictLeague,
    /// <summary>
    /// 近畿の出場校決定戦（県大会3位どうしの一発勝負・2校）。勝った1校が秋季地区大会へ進む＝明治神宮大会へ直接は進まない（issue #3013）。
    /// </summary>
    RegionalPlayoff,
}

/// <summary>大会プレビューの舞台の分類（リーグ戦か・春か）。文言の切り替えはここを通して見る。</summary>
public static class PreviewStages
{
    /// <summary>ブロックリーグ戦の地区予選か（秋・春とも）。「優勝」「シード」「短期決戦」の語を使わない。</summary>
    public static bool IsLeague(this PreviewStage stage)
        => stage is PreviewStage.DistrictLeague or PreviewStage.SpringDistrictLeague;

    /// <summary>春の大会か（地区予選・県大会・地区大会）。4月に進級した3年生がまだ居て、夏の大会が残っている。</summary>
    public static bool IsSpring(this PreviewStage stage)
        => stage is PreviewStage.Spring or PreviewStage.SpringRegional
            or PreviewStage.SpringDistrict or PreviewStage.SpringDistrictLeague;

    /// <summary>ブロックリーグ戦の地区予選の舞台。同じ県が秋にも春にもリーグ戦をする（神奈川）ので、大会の種類で分ける。</summary>
    public static PreviewStage LeagueOf(Season.TournamentKind kind)
        => kind == Season.TournamentKind.SpringDistrict ? PreviewStage.SpringDistrictLeague : PreviewStage.DistrictLeague;
}

/// <summary>
/// 寸評と注目選手を選ぶ3軸（打線/投手陣/守備）。文を出す学校は<b>画面の6角形と同じ値</b>（<see cref="From"/>＝実際に出る選手から）。
/// 文を出さない学校の数合わせだけ、学校の強さと校風からの見積もり（<see cref="TournamentPreviewBuilder.Rate"/>）を使う（issue #3428）。
/// </summary>
public sealed record TeamRating(int Batting, int Pitching, int Defense)
{
    /// <summary>実際に出る選手から出した値か（false＝強さと校風からの見積もり）。</summary>
    public bool Measured { get; init; }

    public int Overall => (int)System.Math.Round((Batting + Pitching + Defense) / 3.0);

    /// <summary>画面の6角形と同じ値（四捨五入も同じ）。</summary>
    public static TeamRating From(TeamStrength s)
        => new(Tiers.DisplayPoints(s.Batting), Tiers.DisplayPoints(s.Pitching), Tiers.DisplayPoints(s.Defense)) { Measured = true };
}

/// <summary>優勝争いに名を連ねる1校（格付け・シード・戦力・寸評）。</summary>
/// <param name="SchoolId">学校ID。校名は同名・改名で一意でないので、行から学校を引くときはこちらを使う（issue #2366）。</param>
/// <param name="Strength">画面の6角形の6指標（実際に出る選手から・総合のランクと同じ物差し・issue #3428）。</param>
public sealed record PreviewContender(
    int Seed, ContenderMark Mark, string Name, Tier Tier, TeamRating Rating, string Blurb, int SchoolId, TeamStrength Strength);

/// <summary>
/// 注目選手1人（設計書06 §3.5b「注目選手ピックアップ」）。
/// 氏名・背番号・学年・投打・最速球速は<b>実際の対戦相手ラインナップと同一の真値</b>
/// （実ゲームは永続ロスター NationRosters.TeamFor・既定は StrengthTeamFactory.ForSchool 由来）。StatLine の成績値は<b>今大会の実測値</b>
/// （裏試合フルシム #43 が積んだ値。まだ1試合もしていなければ成績を出さない, issue #634）。
///
/// <paramref name="PitcherLed"/> は<b>選手の属性ではなく校の看板の別</b>＝この校を投手力で採ったか
/// 打力で採ったか（<see cref="PickNotable"/> の選出理由）。旧名 <c>IsPitcher</c> は選手が投手か否かに
/// 読めるので改名した（#366「投手は配置であって属性ではない」／issue #379）。
/// </summary>
public sealed record NotablePlayer(
    string SchoolName, int UniformNumber, string Name, int Grade,
    string HandednessLabel, bool PitcherLed, string StatLine, string Blurb, int SchoolId = -1);

/// <summary>
/// 登録メンバー1人（背番号・氏名・学年・投打まで。能力の詳細指標も守備位置も出さない＝設計§3.5b・守備位置はプレイヤーが決めるもの）。
/// <paramref name="SourceId"/> は校内選手ID＝<b>成績の帰属キー</b>（issue #634）。校別詳細は
/// (校ID, SourceId) で今大会成績を join する（能力からの合成値ではなく実測値を出すため）。
/// </summary>
public sealed record RosterMember(
    int UniformNumber, string Name, int Grade, string HandednessLabel,
    int SourceId = 0);

/// <summary>
/// 出場校1校の登録メンバー（ベンチ入り20人）。
/// <paramref name="Strength"/> は展望カードと同じ6指標（6角形）＝校別詳細でも同じ物差しを出せる。
/// <paramref name="SchoolId"/> は学校ID（校名は同名の学校が並びうるので、学校を見分けるときはこちら・issue #2489）。
/// </summary>
public sealed record RosterExcerpt(
    string SchoolName, Tier Tier, string SeedLabel, string TeamBlurb, IReadOnlyList<RosterMember> Members,
    TeamStrength Strength, int SchoolId = -1);

/// <summary>大会プレビュー（設計書06 §3.5b, mock-tournament-preview.html）。自動生成の読み物データ。</summary>
public sealed record TournamentPreview(
    string Title, string Meta, string Lead, IReadOnlyList<PreviewContender> Contenders,
    IReadOnlyList<NotablePlayer> NotablePlayers, IReadOnlyList<RosterExcerpt> Rosters);

/// <summary>
/// 出場校（強さ＋校風）から大会プレビューを自動生成する（設計書06 §3.5b）。
/// 格付けは強さと校風からの見積もり、戦力の6角形・寸評・注目選手は<b>実際に出る選手</b>から組む（issue #3428）。
/// 純データ生成（UnityEngine非依存）。UIはこのモデルを描画するだけ。決定論（同じ出場校→同じプレビュー）。
/// 注: プレビューの表示用であり、試合シミュレーションのバランス係数ではない。
/// </summary>
public static class TournamentPreviewBuilder
{
    // 校風プロファイル（打力, 投手, 守備）の表示オフセット。校風で戦力の"色"が変わる（設計書11 §3）。
    private static (int B, int P, int D) StyleOffset(SchoolStyle s) => s switch
    {
        SchoolStyle.SmallBall => (2, -3, 4),        // 機動力: 守走で1点、投打は控えめ
        SchoolStyle.PowerHitting => (9, -5, -3),    // 強打待球: 打線が売り、投手に不安
        SchoolStyle.DefensiveMinded => (-6, 5, 9),  // 守り勝つ: 守備・投手が厚く打力は薄い
        SchoolStyle.TotalBaseball => (2, 2, 2),     // 全員野球: 総合的に少し上振れ（層）
        SchoolStyle.AceDependent => (-5, 11, -3),   // 豪腕依存: エースの投手力に一極集中
        _ => (0, 0, 0),                             // 型なし
    };

    /// <param name="statPeriodLabel">注目選手の成績行が指す期間の呼び名（省略＝大会の舞台から決める）。秋の大会は「この秋」（issue #1849）。</param>
    /// <param name="statsForSchool">
    /// 校ID→今大会成績の帳簿（issue #634）。注目選手の成績行は<b>実測値</b>で書く。省略／未登録の校は
    /// 「まだ試合をしていない」扱いで成績を出さない（能力から合成した見込み値は出さない＝嘘を書かない）。
    /// </param>
    /// <param name="stage">
    /// 大会の舞台（リード文・メタ文言の出し分け）。既定は従来どおり秋の県大会の文言。
    /// </param>
    /// <param name="periodForSchool">
    /// センバツだけ渡す、校ID→秋の成績の大会名（「秋の九州大会」・<see cref="SenbatsuQualifierName"/>）。材料の一文と成績行が使う。
    /// 省略＝どの学校にも当てはまる「秋の大会」（issue #3427）。
    /// </param>
    /// <param name="springRanks">
    /// 夏の県大会だけ渡す、校ID→春季県大会の順位（0＝優勝）。シードの序列が抽選と同じになる（issue #1816・<see cref="SeedRanking"/>）。
    /// 省略＝強さ順。
    /// </param>
    public static TournamentPreview Build(
        string title, IReadOnlyList<School> entrants, int berths, string nextStageName, int yearIndex = 1,
        System.Func<School, int, Match.Game.Team>? teamProvider = null,
        System.Func<int, Stats.StatBook?>? statsForSchool = null,
        PreviewStage stage = PreviewStage.Autumn,
        PreviewPhrases? phrases = null,
        TeamStrengthCoefficients? strengthCoefficients = null,
        string? statPeriodLabel = null,
        IReadOnlyDictionary<int, int>? springRanks = null,
        System.Func<int, string?>? periodForSchool = null)
    {
        if (entrants.Count == 0) throw new System.ArgumentException("出場校が空です。");
        var ph = phrases ?? PreviewPhrases.Fallback;
        var strengthCoeff = strengthCoefficients ?? new TeamStrengthCoefficients();

        // シード＝強さ順（Knockout と同じ序列）。同強さは Id で安定化。
        var ranked = SeedRanking.Order(entrants, springRanks);
        var ratings = ranked.ToDictionary(s => s.Id, Rate);
        var marks = ComputeMarks(ranked, ratings, berths);

        // 注目選手・登録メンバーは格付け校ぶんだけ実チーム（＝実戦と同一ソース）から組む。
        // 全出場校を先食い生成しない（出場200校規模でもコストは格付け校ぶんに収まる）。
        // 寸評に挟む材料の一文（issue #2099）もチームから組むので、寸評より先に組む。
        var slots = PreviewWriter.Slots(ranked, marks);   // ◎○▲ が先＝並ぶ4校・4人の文が重ならない番号（#3427）
        var built = new Dictionary<int, (Match.Game.Team Team, TeamStrength Strength, Stats.StatBook? Book, PreviewWriter.Pick Pick, string Note)>();
        var shown = new Dictionary<int, TeamRating>(ratings);   // 寸評の3軸。文を出す学校は6角形と同じ値に置き換える（#3428）
        var profiles = new Dictionary<int, string>();           // 文を出す学校の「看板」「課題」
        var usedNotes = new HashSet<string>();   // 並ぶ4校の材料の話を分ける（#3427）
        for (var i = 0; i < ranked.Count; i++)
        {
            var s = ranked[i];
            if (marks[s.Id] == ContenderMark.None) continue;
            // 実戦と同一ソース。永続ロスター（#80）を注入すれば展望＝実戦の一致契約を保つ（既定は従来の ForSchool）。
            var team = teamProvider is not null ? teamProvider(s, yearIndex)
                : StrengthTeamFactory.ForSchool(s, yearIndex);
            var book = statsForSchool?.Invoke(s.Id);
            var strength = ScoutedTeamProfile.Compute(team, strengthCoeff);
            shown[s.Id] = TeamRating.From(strength);
            (var pick, var note, profiles[s.Id]) = PickAndNote(s, shown[s.Id], team, book, slots[s.Id] + 1, stage, yearIndex, ph, periodForSchool?.Invoke(s.Id), usedNotes);
            built[s.Id] = (team, strength, book, pick, note);
        }
        // 寸評は出場校全体で一度に組む（同じ大会の中で同じ文を2校に出さない・issue #784）
        var blurbs = PreviewWriter.SchoolBlurbs(ranked, shown, marks, stage, yearIndex, ph,
            s => built.TryGetValue(s.Id, out var b) ? b.Note : null, profiles);

        var contenders = new List<PreviewContender>();
        for (var i = 0; i < ranked.Count; i++)
        {
            var s = ranked[i];
            var mark = marks[s.Id];
            if (mark == ContenderMark.None) continue;

            // 画面に出す等級は偵察結果（実際に出る選手の総合）から引く（#737・#1303）。学校の抽象的な Tier は使わない。
            contenders.Add(new PreviewContender(
                Seed: i + 1, Mark: mark, Name: s.Name,
                Tier: Tiers.FromDisplayed(built[s.Id].Strength.Overall), Rating: shown[s.Id],
                Blurb: blurbs[s.Id], SchoolId: s.Id, Strength: built[s.Id].Strength));
        }
        // ◎○○▲ の順（マーク→シード）。
        contenders = contenders
            .OrderBy(c => (int)c.Mark).ThenBy(c => c.Seed).ToList();

        var meta = stage == PreviewStage.RegionalPlayoff
            ? $"出場 {entrants.Count}校 ／ 勝てば{nextStageName}へ"
            : HasNoNextStage(stage, nextStageName)
            ? $"出場 {entrants.Count}{(stage == PreviewStage.SummerKoshien ? "代表" : "校")}"
            : stage.IsLeague()
                ? $"出場 {entrants.Count}校 ／ 各ブロック上位{berths}校が{nextStageName}へ"
                : $"出場 {entrants.Count}校 ／ 上位{berths}校が{nextStageName}へ";
        var lead = BuildLead(contenders, entrants.Count, berths, nextStageName, stage);

        // 学校は学校IDで引く。校名は生成物で一意の保証が無く、甲子園・センバツには別の県の同名校が並びうる（issue #2489）。
        var notables = new List<NotablePlayer>();
        var rosters = new List<RosterExcerpt>();
        foreach (var c in contenders)
        {
            var b = built[c.SchoolId];
            var notable = PickNotable(c, b.Pick, b.Book, slots[c.SchoolId], stage, yearIndex, ph, out var teamBlurb, statPeriodLabel, periodForSchool?.Invoke(c.SchoolId));
            notables.Add(notable);
            rosters.Add(BuildRoster(c, b.Team, stage, teamBlurb, entrants.Count));
        }

        return new TournamentPreview(title, meta, lead, contenders, notables, rosters);
    }

    /// <summary>
    /// 出場校のうち任意の1校（格付け校に限らない）の登録メンバー・チーム寸評をオンデマンドで組む
    /// （issue #189。従来の <see cref="Build"/> は格付け校ぶんしか Rosters を作らないため、
    /// トーナメント表クリックでどの校を選んでも詳細を出せるようにする窓口）。
    /// 格付け（◎○▲/無印）・シード・寸評は Build と同じロジックで算出するため、展望と矛盾しない。
    /// 寸評（TeamBlurb）の後ろには、この学校の注目選手の紹介が続く（全出場校に1人・issue #784）。
    /// </summary>
    public static RosterExcerpt BuildRosterFor(
        School school, IReadOnlyList<School> entrants, int berths, int yearIndex = 1,
        System.Func<School, int, Match.Game.Team>? teamProvider = null,
        PreviewStage stage = PreviewStage.Autumn,
        PreviewPhrases? phrases = null,
        TeamStrengthCoefficients? strengthCoefficients = null,
        System.Func<int, Stats.StatBook?>? statsForSchool = null,
        IReadOnlyDictionary<int, int>? springRanks = null,
        System.Func<int, string?>? periodForSchool = null)
    {
        var ph = phrases ?? PreviewPhrases.Fallback;
        var ranked = SeedRanking.Order(entrants, springRanks);
        var seed = ranked.FindIndex(s => s.Id == school.Id) + 1;
        if (seed <= 0) throw new System.ArgumentException("school が entrants に含まれていません。", nameof(school));

        var ratings = ranked.ToDictionary(s => s.Id, Rate);
        var marks = ComputeMarks(ranked, ratings, berths);
        var slots = PreviewWriter.Slots(ranked, marks);
        var mark = marks[school.Id];
        var strengthCoeff = strengthCoefficients ?? new TeamStrengthCoefficients();

        var team = teamProvider is not null ? teamProvider(school, yearIndex)
            : StrengthTeamFactory.ForSchool(school, yearIndex);
        // 寸評の3軸は6角形と同じ値（#3428）。ほかの学校は見積もりのまま＝全校の選手を組まない
        var strength = ScoutedTeamProfile.Compute(team, strengthCoeff);
        var rating = TeamRating.From(strength);
        var shown = new Dictionary<int, TeamRating>(ratings) { [school.Id] = rating };
        // 展望の一覧（Build）と同じ帳簿・同じ選び方＝一覧と1校詳細で注目選手も材料の一文も食い違わない
        var book = statsForSchool?.Invoke(school.Id);
        // 格付け校は、一覧で前に並ぶ学校が使った話も同じ順に数える（一覧と同じ文にする・#3427）
        HashSet<string>? usedNotes = null;
        if (mark != ContenderMark.None)
        {
            usedNotes = new HashSet<string>();
            foreach (var s in ranked.Take(seed - 1).Where(s => marks[s.Id] != ContenderMark.None))
            {
                var before = teamProvider is not null ? teamProvider(s, yearIndex) : StrengthTeamFactory.ForSchool(s, yearIndex);
                PickAndNote(s, TeamRating.From(ScoutedTeamProfile.Compute(before, strengthCoeff)), before,
                    statsForSchool?.Invoke(s.Id), slots[s.Id] + 1, stage, yearIndex, ph, periodForSchool?.Invoke(s.Id), usedNotes);
            }
        }
        var (pick, note, profile) = PickAndNote(school, rating, team, book, slots[school.Id] + 1, stage, yearIndex, ph, periodForSchool?.Invoke(school.Id), usedNotes);

        // 寸評の通し番号は出場校全体で振るので、1校でも全体を数える（材料が軽いので出場200校でも安い）
        var blurbs = PreviewWriter.SchoolBlurbs(ranked, shown, marks, stage, yearIndex, ph,
            s => s.Id == school.Id ? note : null, new Dictionary<int, string> { [school.Id] = profile });
        var contender = new PreviewContender(
            Seed: seed, Mark: mark, Name: school.Name,
            Tier: Tiers.FromDisplayed(strength.Overall),
            Rating: rating,
            Blurb: blurbs[school.Id], SchoolId: school.Id, Strength: strength);
        PickNotable(contender, pick, book, slots[school.Id], stage, yearIndex, ph, out var teamBlurb,
            periodName: periodForSchool?.Invoke(school.Id));
        return BuildRoster(contender, team, stage, teamBlurb, entrants.Count);
    }

    /// <summary>
    /// 注目選手と、学校の寸評に挟む材料の一文（issue #2099）。成績は成績を材料にする舞台だけ使う
    /// （<see cref="PreviewWriter.UsesStats"/>・成績の無い舞台では成績から文を作らない）。
    /// </summary>
    private static (PreviewWriter.Pick Pick, string Note, string Profile) PickAndNote(
        School school, TeamRating rating, Match.Game.Team team, Stats.StatBook? book, int number,
        PreviewStage stage, int yearIndex, PreviewPhrases phrases, string? periodName, ISet<string>? usedNotes)
    {
        var useStats = PreviewWriter.UsesStats(stage) && book is not null;
        var profile = PreviewWriter.Profile(rating, usedNotes);
        var pick = PreviewWriter.ChooseNotable(team, pitcherLed: PreviewWriter.PitcherLed(rating),
            useStats ? p => StatsOf(book, p) : null);
        var note = PreviewWriter.SchoolNote(school, rating, team, pick, useStats ? book : null, stage, number, yearIndex, phrases, periodName, usedNotes, profile);
        return (pick, note, profile);
    }

    /// <summary>出場校全体の寸評（校ID→文）。テストで「同じ大会で被らない」を確かめる窓口。</summary>
    internal static Dictionary<int, string> SchoolBlurbsFor(
        IReadOnlyList<School> entrants, int berths, PreviewStage stage, int yearIndex, PreviewPhrases phrases,
        IReadOnlyDictionary<int, int>? springRanks = null)
    {
        var ranked = SeedRanking.Order(entrants, springRanks);
        var ratings = ranked.ToDictionary(s => s.Id, Rate);
        return PreviewWriter.SchoolBlurbs(ranked, ratings, ComputeMarks(ranked, ratings, berths), stage, yearIndex, phrases);
    }

    /// <summary>1校の注目選手の紹介文（導入を除く）。テストの窓口。</summary>
    internal static string NotableBlurbFor(
        School school, IReadOnlyList<School> entrants, PreviewStage stage, int yearIndex, PreviewPhrases phrases,
        IReadOnlyDictionary<int, int>? springRanks = null, int berths = 1)
    {
        var ranked = SeedRanking.Order(entrants, springRanks);
        var ratings = ranked.ToDictionary(s => s.Id, Rate);
        var slot = PreviewWriter.Slots(ranked, ComputeMarks(ranked, ratings, berths))[school.Id];
        var team = StrengthTeamFactory.ForSchool(school, yearIndex);
        var pick = PreviewWriter.ChooseNotable(team,
            pitcherLed: PreviewWriter.PitcherLed(TeamRating.From(ScoutedTeamProfile.Compute(team, new TeamStrengthCoefficients()))));
        return PreviewWriter.PlayerBlurb(pick, slot, stage, yearIndex, phrases,
            PreviewWriter.PlayerNote(pick, slot + 1, stage, yearIndex, phrases));
    }

    /// <summary>格付け（◎○▲/無印）を出場校全体ぶん一括で決める（Build/BuildRosterFor で共有）。</summary>
    private static Dictionary<int, ContenderMark> ComputeMarks(
        IReadOnlyList<School> ranked, IReadOnlyDictionary<int, TeamRating> ratings, int berths)
    {
        var darkHorse = PickDarkHorse(ranked, ratings, berths);
        var marks = new Dictionary<int, ContenderMark>(ranked.Count);
        for (var i = 0; i < ranked.Count; i++)
        {
            var s = ranked[i];
            marks[s.Id] = i == 0 ? ContenderMark.Favorite
                : i <= 2 ? ContenderMark.Contender
                : ReferenceEquals(s, darkHorse) ? ContenderMark.DarkHorse
                : ContenderMark.None;
        }
        return marks;
    }

    // ===== 注目選手・登録メンバー（材料は実戦と同一の相手校＝teamProvider の出力。既定だけ ForSchool） =====

    /// <summary>
    /// 1校の注目選手の紹介文を組む（issue #784）。選び方は <see cref="PreviewWriter.ChooseNotable"/>
    /// （投手力で採る学校はエース、それ以外はその学校で一番光っている選手）。
    /// 紹介文は選手の水準に合わせる（強豪の看板は「県内屈指」、弱小校はチームの中での見どころ）。
    /// <paramref name="teamBlurb"/> は1校詳細の寸評＝学校の寸評＋導入（「注目は2年の山田。」）＋紹介文。
    /// </summary>
    private static NotablePlayer PickNotable(
        PreviewContender c, PreviewWriter.Pick pick, Stats.StatBook? book, int slot, PreviewStage stage,
        int yearIndex, PreviewPhrases phrases, out string teamBlurb, string? statPeriodLabel = null, string? periodName = null)
    {
        var p = pick.Player;
        var blurb = PreviewWriter.PlayerBlurb(pick, slot, stage, yearIndex, phrases,
            PreviewWriter.PlayerNote(pick, slot + 1, stage, yearIndex, phrases), periodName);
        teamBlurb = c.Blurb + PreviewWriter.Intro(pick, c.Seed, yearIndex, phrases, stage) + blurb;

        // センバツは学校ごとの大会名（「九州大会」）、ほかは大会ごとの呼び名
        var period = stage == PreviewStage.SenbatsuKoshien
            ? SenbatsuQualifierName.Short(PreviewWriter.PeriodName(stage, periodName))
            : statPeriodLabel ?? StatPeriodLabel(stage);
        // 「未出場」「未登板」は、チームの誰かが試合に出た記録があるときだけ書く（#3427）。記録が1つも無いのは、開幕前か、
        // 予選の成績をまだ計算している途中（甲子園・センバツを開いた直後）＝その選手が出ていないとは言えない
        var started = book is not null && book.Players.Values.Any(x => x.Batting.Games > 0 || x.Pitching.Games > 0);
        return new NotablePlayer(
            SchoolName: c.Name,
            UniformNumber: p.UniformNumber,
            Name: p.Name,
            Grade: p.Grade,
            HandednessLabel: Players.HandednessLabels.Combined(p.Throws, p.Bats),
            PitcherLed: pick.Ace,
            StatLine: pick.Ace
                ? PitcherStatLine(p, StatsOf(book, p), period, started)
                : BatterStatLine(p, StatsOf(book, p), period, started),
            Blurb: blurb,
            SchoolId: c.SchoolId);
    }

    private static RosterExcerpt BuildRoster(PreviewContender c, Match.Game.Team team, PreviewStage stage, string teamBlurb, int entrantCount)
    {
        var members = team.BattingOrder.Concat(team.Reserves)
            .Concat(team.StartingPitcher is { } sp && !team.Reserves.Contains(sp) && !team.BattingOrder.Contains(sp)
                ? new[] { sp } : System.Array.Empty<Players.Player>())   // DH制は先発投手が打順外（#667）
            .OrderBy(p => p.UniformNumber)
            .Select(p => new RosterMember(
                p.UniformNumber, p.Name,
                p.Grade, Players.HandednessLabels.Combined(p.Throws, p.Bats),
                SourceId: p.SourceId ?? 0))
            .ToList();
        return new RosterExcerpt(c.Name, c.Tier, SeedLabel(c.Seed, entrantCount, stage), teamBlurb, members, c.Strength, c.SchoolId);
    }

    /// <summary>
    /// シード欄の文言（issue #2549）。実際にシードがある大会で、シードされた学校だけ「第Nシード」と書く。
    /// 県大会（秋・春・夏・春の地区予選）は抽選のシード数（<see cref="TournamentDraw.SeedCountFor"/>）までが「第Nシード」、
    /// それ以外は伏兵も含めて「ノーシード」（<paramref name="seed"/> は <see cref="SeedRanking.Order"/> の序列＝実際の抽選と同じ並び）。
    /// 全校が抽選の甲子園・センバツと、シードが抽選で決まる地区大会・神宮は欄を出さない（空文字）。
    /// リーグ戦（地区予選）にはシードが無いので、同じ序列を「戦力評価N位」と書く（issue #783）。文言は engine が決める。
    /// </summary>
    public static string SeedLabel(int seed, int entrantCount, PreviewStage stage)
    {
        if (stage.IsLeague()) return $"戦力評価{seed}位";
        if (stage is PreviewStage.SummerKoshien or PreviewStage.SenbatsuKoshien
            or PreviewStage.Regional or PreviewStage.RegionalPlayoff or PreviewStage.SpringRegional or PreviewStage.Jingu) return "";
        return seed >= 1 && seed <= TournamentDraw.SeedCountFor(entrantCount) ? $"第{seed}シード" : "ノーシード";
    }

    /// <summary>
    /// 地区大会（秋の地区・春の地区）のシード欄（issue #2549・オーナー決定）。1位校のシードがある地区だけ、
    /// 不戦勝で準々決勝などから出る1位校に「第Nシード」と書く（N は強さ順の序列でのシード校の中の順）。
    /// それ以外の学校・シードの無い地区・不戦勝の枠が無い大会・1位校が不戦勝の枠より多くて誰が不戦勝になるか抽選まで決まらない地区は
    /// 空（校IDが載らない）。抽選の不戦勝の選び方（<c>RegionalDraw.ByeCandidates</c>）と同じ決まりを読む。
    /// </summary>
    public static IReadOnlyDictionary<int, string> RegionalSeedLabels(RegionalDrawPlan plan, IReadOnlyList<School> entrants)
    {
        var labels = new Dictionary<int, string>();
        var n = entrants.Count;
        var byes = TournamentEngine.NextPowerOfTwo(n) - n;
        if (n <= 2 || byes <= 0) return labels;
        var rule = plan.Rule;
        if (!rule.ChampionsSeeded && !(rule.HostChampionSeeded && plan.HostPref is not null)) return labels;

        bool IsSeeded(School s) => plan.Seeds.TryGetValue(s.Id, out var v) && v.Rank == 1
            && (rule.ChampionsSeeded || v.Pref == plan.HostPref);
        var ranked = SeedRanking.Order(entrants, null);
        var seeded = ranked.Where(IsSeeded).ToList();
        if (seeded.Count == 0 || seeded.Count > byes) return labels;
        for (var i = 0; i < seeded.Count; i++) labels[seeded[i].Id] = $"第{i + 1}シード";
        return labels;
    }

    /// <summary>
    /// 格付けの呼び名（◎○▲）。リーグ戦には優勝が無いので ◎ は「本命」（issue #783）。
    /// </summary>
    public static string MarkLabel(ContenderMark mark, PreviewStage stage) => mark switch
    {
        ContenderMark.Favorite => stage.IsLeague() ? "本命" : "優勝候補",
        ContenderMark.Contender => "対抗",
        ContenderMark.DarkHorse => "ダークホース",
        _ => "",
    };

    /// <summary>展望の格付け表の見出し。リーグ戦は「有力校」（優勝争いが無い）。</summary>
    public static string ContendersHeading(PreviewStage stage)
        => stage.IsLeague() ? "有力校" : "優勝争いの構図";

    // --- 成績行（今大会の実測値。裏試合フルシム #43 が全4000校ぶん積んでいる, issue #634） ---
    //
    // 以前はここで能力から確率的な打率・防御率を合成して「今大会 打率.312」と書いていたが、
    // それは実際の試合結果とは無関係の数字だった（#43 で実測が積まれるようになったのに読み口が
    // 繋がっていなかった）。まだ1試合もしていない校は**成績を出さない**＝合成値で埋め戻さない。

    /// <summary>この選手の今大会成績（帳簿が無い／選手IDが無い／未登録なら null）。</summary>
    private static Stats.PlayerStats? StatsOf(Stats.StatBook? book, Players.Player p)
        => book is not null && p.SourceId is int id ? book.Get(id) : null;

    /// <summary>球質タイプ。生成時に確定した型があればそれを使い、無ければ能力から推定する。</summary>
    private static Players.PitcherArchetype ArchetypeOf(Players.Player p)
    {
        var a = p.Pitching;
        return a.Archetype ?? Players.PitcherArchetypes.Infer(
            Players.PitcherAttributes.LevelFromVelocityKmh(a.MaxVelocityKmh), a.Control, a.PitchRank);
    }

    /// <summary>
    /// 注目選手の成績行が指す期間の呼び名（センバツは学校ごと＝<see cref="SenbatsuQualifierName"/>）。甲子園の展望は<b>県予選</b>の
    /// 実測を出す（開幕前は今大会が空なので、そのままだと「今大会 未登板」しか書けなくなる）。
    /// 文言は engine 側で決める（UIで文字列を組み立てない）。
    /// </summary>
    private static string StatPeriodLabel(PreviewStage stage) => stage switch
    {
        PreviewStage.SummerKoshien => "県予選",
        _ => "今大会",
    };

    /// <summary>
    /// このステージに「次のステージへの切符」という言い回しが無いか（＝終着点の文言を使うか）。
    /// 甲子園（夏・センバツ）は最終到達点なので当然。明治神宮大会も、優勝校が新たな組み合わせへ
    /// 進むわけではない（センバツ選考の材料になるだけ）ため同じ扱いにする。
    /// </summary>
    private static bool IsFinalStage(PreviewStage stage)
        => stage is PreviewStage.SummerKoshien or PreviewStage.Jingu or PreviewStage.SenbatsuKoshien
            or PreviewStage.SpringRegional;

    /// <summary>
    /// 「上位N校が〇〇へ」「〇〇への切符」を書かないか。終着点の大会に加え、次の大会名が空のとき
    /// （東京・北海道の春季県大会＝県大会が地区大会を兼ねる等）も書かない＝「上位1校がへ」の欠けた文を作らない（issue #2302）。
    /// </summary>
    private static bool HasNoNextStage(PreviewStage stage, string nextStageName)
        => IsFinalStage(stage) || string.IsNullOrEmpty(nextStageName);

    private static string PitcherStatLine(Players.Player p, Stats.PlayerStats? stats, string period, bool started)
    {
        // 球質タイプを先に置き、球速は「特徴のひとつ」として併記する（球速を主役にしない）。
        var type = Players.PitcherArchetypes.Label(ArchetypeOf(p));
        var head = $"{type} ／ 最速{(int)System.Math.Round(p.Pitching.MaxVelocityKmh)}km/h";
        var s = stats?.Pitching;
        if (s is null || s.Games == 0) return started ? $"{head} ／ {period} 未登板" : head;
        return $"{head} ／ {period} 防御率{s.EraText}・{s.StrikeOuts}奪三振";
    }

    private static string BatterStatLine(Players.Player p, Stats.PlayerStats? stats, string period, bool started)
    {
        var s = stats?.Batting;
        if (s is null || s.PlateAppearances == 0) return started ? $"{period} 未出場" : "";
        // 打数0（犠飛・四球だけ）は打率が出ない＝「—」。打席があれば本塁打・打点は書く（issue #3013）。
        var avgText = s.AtBats == 0 ? "—" : PreviewWriter.AvgText(s.Average);
        return s.HomeRuns > 0
            ? $"{period} 打率{avgText}・{s.HomeRuns}本"
            : $"{period} 打率{avgText}・{s.Rbi}打点";
    }

    /// <summary>学校の強さと校風からの3軸の見積もり（選手を組まない）。格付けの伏兵選びと、寸評の番号を数えるときだけ使う。</summary>
    internal static TeamRating Rate(School s)
    {
        var (ob, op, od) = StyleOffset(s.Style);
        // 校ごとの個体差（Fork＝強さ・校風の生成列と独立、同校なら決定論）。
        var rng = new Xoshiro256Random(0xB17E_0000UL ^ (ulong)s.Id);
        int Axis(int off, int salt)
            => (int)MathUtil.Clamp(
                System.Math.Round(s.Strength + off + rng.Fork((ulong)salt).NextGaussian(0, 3.5)), 25, 99);
        return new TeamRating(Axis(ob, 1), Axis(op, 2), Axis(od, 3));
    }

    // ダークホース＝上位シード外で、単軸が突出 or 伏兵型校風の最上位校（設計書06 §3.5b「侮れない伏兵」）。
    private static School? PickDarkHorse(
        IReadOnlyList<School> ranked, IReadOnlyDictionary<int, TeamRating> ratings, int berths)
    {
        var from = System.Math.Max(3, berths);          // ◎○○より下から探す
        var to = System.Math.Min(ranked.Count, from + 8);
        School? best = null;
        var bestScore = int.MinValue;
        for (var i = from; i < to; i++)
        {
            var s = ranked[i];
            var r = ratings[s.Id];
            var peak = System.Math.Max(r.Batting, System.Math.Max(r.Pitching, r.Defense));
            var styleBonus = s.Style is SchoolStyle.SmallBall or SchoolStyle.DefensiveMinded ? 6 : 0;
            var score = peak + styleBonus - i; // 上位ほど有利、単軸ピーク＋伏兵型を加点
            if (score > bestScore) { bestScore = score; best = s; }
        }
        return best;
    }

    private static string BuildLead(
        IReadOnlyList<PreviewContender> contenders, int entrantCount, int berths, string nextStageName,
        PreviewStage stage)
    {
        var fav = contenders.FirstOrDefault(c => c.Mark == ContenderMark.Favorite);
        var conts = contenders.Where(c => c.Mark == ContenderMark.Contender).ToList();
        var dark = contenders.FirstOrDefault(c => c.Mark == ContenderMark.DarkHorse);

        var sb = new System.Text.StringBuilder();
        sb.Append(Opening(stage, entrantCount));
        // リーグ戦（総当たり）に優勝は無い＝本命と呼ぶ
        if (fav is not null) sb.Append(stage.IsLeague() ? $"本命は{fav.Name}。" : $"優勝候補の筆頭は{fav.Name}。");
        if (conts.Count >= 2) sb.Append($"{conts[0].Name}と{conts[1].Name}が追う。");
        else if (conts.Count == 1) sb.Append($"{conts[0].Name}が追う。");
        if (dark is not null) sb.Append($"伏兵には{dark.Name}を挙げたい。");
        sb.Append(Closing(stage, entrantCount, berths, nextStageName));
        return sb.ToString();
    }

    /// <summary>リード文の書き出し（大会の舞台で変える）。</summary>
    private static string Opening(PreviewStage stage, int entrantCount) => stage switch
    {
        PreviewStage.SummerKoshien => $"{entrantCount}代表が出そろった。",
        PreviewStage.SummerPrefecture => "三年生にとって最後の夏が来た。",
        PreviewStage.Regional => "秋季県大会を勝ち抜いた顔ぶれが、地区の頂点をかけて集う。",
        PreviewStage.RegionalPlayoff => "秋季県大会を3位で終えた学校が、別の県の学校と一試合だけ戦う。",
        PreviewStage.Jingu => "各地区の王者が集い、秋の日本一をかけて戦う。",
        PreviewStage.SenbatsuKoshien => $"秋の激闘を経て選ばれた{entrantCount}校が、甲子園に集まった。",
        PreviewStage.DistrictLeague => "新チーム最初の公式戦。地区の各ブロックで総当たりが始まる。",
        PreviewStage.Spring => "冬を越えた各校が、夏へ向けて力を試す春の大会。",
        PreviewStage.SpringRegional => "春季県大会を勝ち抜いた顔ぶれが、地区の頂点をかけて集う。",
        PreviewStage.SpringDistrict => "冬を越えた各校が、春の県大会の出場権をかけて地区予選に臨む。",
        PreviewStage.SpringDistrictLeague =>
            "冬を越えた各校が、春の県大会の出場権をかけて地区予選に臨む。地区の各ブロックで総当たりが始まる。",
        _ => "新チーム始動の秋、まだ誰も完成していない。",
    };

    /// <summary>リード文の締め（終着点のステージは「次のステージ」が無いので勝ち抜きの言い方に変える）。</summary>
    private static string Closing(PreviewStage stage, int entrantCount, int berths, string nextStageName)
        => stage == PreviewStage.RegionalPlayoff
            ? $"勝った1校に{nextStageName}への切符が与えられる、{entrantCount}校の一発勝負だ。"
            : HasNoNextStage(stage, nextStageName)
            ? ""   // 次の大会が無い舞台は締めの文を出さない（#3427）
            : stage.IsLeague()
                ? $"各ブロックの上位{berths}校に与えられる{nextStageName}への切符を、{entrantCount}校が争う。"
                : $"上位{berths}校に与えられる{nextStageName}への切符を、{entrantCount}校が争う。";
}
