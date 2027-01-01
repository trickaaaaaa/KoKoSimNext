using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 大会内の日程（設計書05 §1.1・issue #583）。実際のトーナメント日程の形を持つ日程表。
///
/// <para><b>ラウンド番号ではなく残りラウンド数（roundsRemaining）で引く</b>。ラウンド数は県の出場校数で
/// 5〜9と変わるのに対し、「決勝・準決勝・準々決勝」は決勝から数えた位置で決まるため。
/// 1=決勝 / 2=準決勝 / 3=準々決勝 / 4以上=それ以前。</para>
///
/// <para>形は3段: <b>序盤は数日に分散</b>（1回戦の全カードを1日では消化できない＝自校の初戦日が
/// ブラケット位置で変わる）→<b>中盤は2日</b>→<b>準々決勝以降は同日開催</b>、そして
/// <b>準々決勝の後と準決勝の後に休養日</b>。既定（A案）の総日数はラウンド数だけでなく出場校数で変わる（1日16試合の上限・#723。
/// 5ラウンド県は決勝9日目・6ラウンド県12日目・100校15日目・170校19日目・200校21日目。設計書05 §1.2）。
/// 夏の県大会だけは、序盤の回戦の後を空けた日程を <see cref="For"/> で引く（issue #3616）。</para>
///
/// <para><b>帯・決定論に効く</b>: 試合日は <see cref="Roster.AceRestSelector"/> の温存抽選シードに入り、
/// 球数台帳（<see cref="TournamentPitchLedger"/>）の休養日ウィンドウの意味も決める。
/// ここを触ると裏試合のエース選択が動く（OPEN-QUESTIONS Q23 →本 issue が置き換え）。</para>
/// </summary>
public sealed record TournamentSchedule
{
    /// <summary>初戦の試合日（開幕=0日目からの相対）。</summary>
    public int FirstRoundDay { get; init; } = 1;

    /// <summary>序盤ラウンド（残り <see cref="EarlyRoundsThreshold"/> 以上）のカードを分散させる日数。</summary>
    public int EarlyRoundSpreadDays { get; init; } = 3;
    /// <summary>中盤ラウンドのカードを分散させる日数。</summary>
    public int MiddleRoundSpreadDays { get; init; } = 2;
    /// <summary>終盤ラウンド（残り <see cref="LateRoundsThreshold"/> 以下＝準々決勝以降）は同日開催＝1。</summary>
    public int LateRoundSpreadDays { get; init; } = 1;

    /// <summary>この残りラウンド数以上を序盤とする（既定6＝8ラウンド県なら1〜3回戦）。</summary>
    public int EarlyRoundsThreshold { get; init; } = 6;
    /// <summary>この残りラウンド数以下を終盤とする（既定3＝準々決勝・準決勝・決勝）。</summary>
    public int LateRoundsThreshold { get; init; } = 3;

    /// <summary>準々決勝（残り3）の後に置く休養日。</summary>
    public int RestDaysAfterQuarterfinal { get; init; } = 1;
    /// <summary>準決勝（残り2）の後に置く休養日。</summary>
    public int RestDaysAfterSemifinal { get; init; } = 1;

    /// <summary>夏の県大会で、1回戦の後に置く休み（issue #3616）。次戦まで4〜7日になる。</summary>
    public int SummerRestDaysAfterFirstRound { get; init; } = 3;
    /// <summary>夏の県大会で、2回戦の後に置く休み（issue #3616）。次戦まで3〜5日になる。</summary>
    public int SummerRestDaysAfterSecondRound { get; init; } = 2;
    /// <summary>夏の県大会の決勝を、遅くともこの日（開幕=0日目）までに終える。7月10日開幕なら21＝7月31日。上の2つは、ここに収まる分だけ入れる。</summary>
    public int SummerLastDay { get; init; } = 21;

    /// <summary>序盤の回戦の後を空けるか（夏の県大会だけ。<see cref="For"/> が立てる）。</summary>
    private bool SpacesEarlyRounds { get; init; }

    /// <summary>その大会で使う日程。夏の県大会だけ序盤の回戦の後を空ける（オーナー決定 2027-01-01・issue #3616）。ほかの大会はこのまま。</summary>
    public TournamentSchedule For(TournamentKind kind) => kind == TournamentKind.Summer ? this with { SpacesEarlyRounds = true } : this;

    /// <summary>
    /// 1日に消化できる試合数の上限（全国一律・issue #723）。序盤・中盤ラウンドは
    /// 「試合数 ÷ この値」日より短くは詰めない＝出場校の多い県ほど1回戦・2回戦が長くなる。
    /// 0 以下で上限なし（従来どおり分散日数だけで決まる）。終盤（準々決勝以降）は同日開催のまま効かない。
    /// </summary>
    public int MaxGamesPerDay { get; init; } = 16;

    /// <summary>
    /// ブロックリーグ戦（秋季地区予選・issue #772）の節と節の間隔[日]。第 r 節（0基点）は
    /// <see cref="FirstRoundDay"/> ＋ r × これ の日に組む（<see cref="LeagueMatchDay"/>）。
    /// </summary>
    public int LeagueRoundSpreadDays { get; init; } = 2;

    /// <summary>ブロックリーグ戦の第 <paramref name="leagueRound"/> 節（0基点）の試合日。</summary>
    public int LeagueMatchDay(int leagueRound) => FirstRoundDay + Math.Max(0, leagueRound) * Math.Max(1, LeagueRoundSpreadDays);

    /// <summary>春季県大会の実開幕月（表示専用。暦の週は <see cref="SeasonCalendar.SpringTournamentStartWeek"/>）。</summary>
    public int SpringOpenMonth { get; init; } = 4;
    /// <summary>春季県大会の実開幕日（第2週＝4月15〜21日に収まる日）。</summary>
    public int SpringOpenDay { get; init; } = 16;
    /// <summary>春季地区大会の実開幕月（この月日が入る暦週に開幕する・<see cref="Season.TournamentDate.OpeningWeek"/>）。</summary>
    public int SpringRegionalOpenMonth { get; init; } = 5;
    /// <summary>春季地区大会の実開幕日。</summary>
    public int SpringRegionalOpenDay { get; init; } = 17;

    /// <summary>夏の地方大会の実開幕月（表示専用・issue #583）。</summary>
    public int SummerOpenMonth { get; init; } = 7;
    /// <summary>夏の地方大会の実開幕日。</summary>
    public int SummerOpenDay { get; init; } = 10;
    /// <summary>秋季県大会の実開幕月。</summary>
    public int AutumnOpenMonth { get; init; } = 9;
    /// <summary>秋季県大会の実開幕日。</summary>
    public int AutumnOpenDay { get; init; } = 12;

    /// <summary>夏の甲子園の実開幕月（設計書05 §1.1「夏の甲子園（8月）」）。</summary>
    public int KoshienOpenMonth { get; init; } = 8;
    /// <summary>夏の甲子園の実開幕日。</summary>
    public int KoshienOpenDay { get; init; } = 6;

    /// <summary>秋季地区大会の実開幕月（この月日が入る暦週に開幕する・設計書05 §1.5b）。</summary>
    public int RegionalOpenMonth { get; init; } = 10;
    /// <summary>秋季地区大会の実開幕日。</summary>
    public int RegionalOpenDay { get; init; } = 18;
    /// <summary>明治神宮大会の実開幕月（この月日が入る暦週に開幕する）。</summary>
    public int JinguOpenMonth { get; init; } = 11;
    /// <summary>明治神宮大会の実開幕日。</summary>
    public int JinguOpenDay { get; init; } = 15;
    /// <summary>春のセンバツ本戦の実開幕月（この月日が入る暦週に開幕する・設計書05 §1.5b）。</summary>
    public int SenbatsuOpenMonth { get; init; } = 3;
    /// <summary>春のセンバツ本戦の実開幕日。</summary>
    public int SenbatsuOpenDay { get; init; } = 19;

    /// <summary>残りラウンド数 <paramref name="roundsRemaining"/> のカードを分散させる日数。</summary>
    public int SpreadDaysFor(int roundsRemaining)
    {
        if (roundsRemaining <= LateRoundsThreshold) return Math.Max(1, LateRoundSpreadDays);
        if (roundsRemaining >= EarlyRoundsThreshold) return Math.Max(1, EarlyRoundSpreadDays);
        return Math.Max(1, MiddleRoundSpreadDays);
    }

    /// <summary>そのラウンドを消化した後に置く休養日（準々決勝後・準決勝後だけ）。</summary>
    public int RestDaysAfter(int roundsRemaining) => roundsRemaining switch
    {
        3 => Math.Max(0, RestDaysAfterQuarterfinal),
        2 => Math.Max(0, RestDaysAfterSemifinal),
        _ => 0,
    };

    /// <summary>ラウンド index を消化した後に置く休み。準々決勝・準決勝の後の休養日と、夏の県大会の序盤の休み（<see cref="For"/>）。</summary>
    public int RestDaysAfterRound(int totalRounds, int roundIndex, int fieldSize = 0)
        => RestDaysAfter(totalRounds - roundIndex) + EarlyRestDays(totalRounds, roundIndex, fieldSize);

    /// <summary>
    /// 夏の県大会で、1回戦・2回戦の後に足す休み（issue #3616）。決勝が <see cref="SummerLastDay"/> に収まる分だけを、1回戦の後から順に入れる
    /// ＝200校級の県は余裕が無いので0。余裕は、休みを足す前の日程で数える。
    /// </summary>
    private int EarlyRestDays(int totalRounds, int roundIndex, int fieldSize)
    {
        if (!SpacesEarlyRounds || roundIndex > 1 || totalRounds - roundIndex <= LateRoundsThreshold) return 0;
        var room = Math.Max(0, SummerLastDay - (this with { SpacesEarlyRounds = false }).FinalDay(totalRounds, fieldSize));
        var first = Math.Min(Math.Max(0, SummerRestDaysAfterFirstRound), room);
        return roundIndex == 0 ? first : Math.Min(Math.Max(0, SummerRestDaysAfterSecondRound), room - first);
    }

    /// <summary>
    /// ラウンド index の実際の試合数（不戦勝のカードを除く）。不戦勝は1回戦だけに置かれる
    /// （<see cref="TournamentDraw"/>）ので、1回戦＝出場校数 − 2回戦の枠、2回戦以降はカード数そのもの。
    /// <paramref name="fieldSize"/> が 0 以下なら空きの無い満杯の表とみなす。
    /// </summary>
    public int GamesInRound(int totalRounds, int roundIndex, int fieldSize = 0)
    {
        var cards = 1 << Math.Max(0, totalRounds - roundIndex - 1);
        if (roundIndex > 0 || fieldSize <= 0) return cards;
        return Math.Clamp(fieldSize - cards, 1, cards);
    }

    /// <summary>
    /// そのラウンドのカードを分散させる日数（issue #723）。残りラウンド数で決まる最低日数
    /// （<see cref="SpreadDaysFor"/>）と、1日の上限（<see cref="MaxGamesPerDay"/>）で試合数を割った日数の大きい方。
    /// 終盤は上限を見ない（同日開催）。
    /// </summary>
    public int SpreadDays(int totalRounds, int roundIndex, int fieldSize = 0)
    {
        var rr = Math.Max(1, totalRounds - roundIndex);
        var basic = SpreadDaysFor(rr);
        // 1回戦の後を空ける県では、2回戦を中盤と同じ日数に詰める（issue #3616）。3日に散らすと、次戦までが最長8日まで広がる
        if (roundIndex == 1 && EarlyRestDays(totalRounds, 0, fieldSize) > 0) basic = Math.Min(basic, Math.Max(1, MiddleRoundSpreadDays));
        if (rr <= LateRoundsThreshold || MaxGamesPerDay <= 0) return basic;
        var games = GamesInRound(totalRounds, roundIndex, fieldSize);
        return Math.Max(basic, (games + MaxGamesPerDay - 1) / MaxGamesPerDay);
    }

    /// <summary>ラウンド index（0基点＝初戦）の初日。以降のカードはここから分散する。</summary>
    public int RoundStartDay(int totalRounds, int roundIndex, int fieldSize = 0)
    {
        var day = FirstRoundDay;
        for (var r = 0; r < roundIndex; r++)
        {
            day += SpreadDays(totalRounds, r, fieldSize) + RestDaysAfterRound(totalRounds, r, fieldSize);
        }
        return day;
    }

    /// <summary>ラウンド index の最終日（そのラウンドの全カードが終わる日）。</summary>
    public int RoundLastDay(int totalRounds, int roundIndex, int fieldSize = 0)
        => RoundStartDay(totalRounds, roundIndex, fieldSize) + SpreadDays(totalRounds, roundIndex, fieldSize) - 1;

    /// <summary>
    /// ラウンド index <paramref name="roundIndex"/>・カード <paramref name="slot"/> の試合日。
    /// カードは分散日数に均等割りする。割り当ての順番はブラケットの上から順ではなく、ラウンドごとに
    /// 混ぜた順（<see cref="DayOrder"/>）＝勝ち上がった校の次戦までの間隔が毎回同じにならない（issue #723）。
    /// </summary>
    public int MatchDay(int totalRounds, int roundIndex, int slot, int cardsInRound, int fieldSize = 0)
    {
        var spread = SpreadDays(totalRounds, roundIndex, fieldSize);
        var cards = Math.Max(1, cardsInRound);
        var order = DayOrder(Math.Max(0, slot), cards, roundIndex);
        var offset = (int)((long)order * spread / cards);
        if (offset >= spread) offset = spread - 1;
        return RoundStartDay(totalRounds, roundIndex, fieldSize) + offset;
    }

    /// <summary>
    /// ラウンド内でカードを消化する順番（0..cards−1 の並べ替え・乱数不使用の固定式）。
    /// 奇数の掛け算と XOR は 2 の冪を法とする全単射なので、どの日にも均等にカードが割れたまま、
    /// 勝ち上がり（カード i → 次ラウンドのカード i/2）で順番の位置が毎ラウンド変わる。
    /// カード数が 2 の冪でないとき（保険）はそのままの順。
    /// </summary>
    public static int DayOrder(int slot, int cards, int roundIndex)
    {
        if (cards <= 1 || (cards & (cards - 1)) != 0) return Math.Min(slot, Math.Max(0, cards - 1));
        var mask = (uint)(cards - 1);
        // 掛ける奇数と XOR する値はラウンドだけから作る（カードに依存させると全単射でなくなる）。
        var r = (uint)(roundIndex + 1) * 0x9E3779B1u;
        r ^= r >> 15;
        r *= 0x85EBCA6Bu;
        r ^= r >> 13;
        var odd = r | 1u;
        return (int)((((uint)slot * odd) ^ (r >> 7)) & mask);
    }

    /// <summary>大会の最終日（＝決勝の日）。消費する週数の算出に使う。</summary>
    public int FinalDay(int totalRounds, int fieldSize = 0)
        => RoundStartDay(totalRounds, Math.Max(0, totalRounds - 1), fieldSize);
}

/// <summary>
/// 自校の一戦を自動消化した結果（UIの結果表示に使う）。
/// Detail は詳細シム（IPlayerMatchResolver）で解決したときのみ非null＝成績集計の源。抽象シム時は null。
/// </summary>
public sealed record PlayerMatchOutcome(
    bool ManagerWon,
    string OpponentName,
    Tier OpponentTier,
    int ManagerScore,
    int OpponentScore,
    string RoundName,
    bool IsChampion,
    GameResult? Detail = null,
    bool ManagerWasAway = false,
    bool MercyEnded = false,
    // 引き分け再試合（設計書05 §1.3）で行われた再試合数。0＝初戦で決着。>0 なら Detail は決着した再試合の結果。
    int TieReplays = 0,
    // 相手校の学校ID（issue #634）。<see cref="Detail"/> の相手校側ボックススコアを全国成績
    // （NationTournamentStats）へ畳み込む帰属先。校名だけでは学校を同定できないため持つ。
    int OpponentId = -1);

/// <summary>
/// ライブ観戦する自校戦の受け渡し（<see cref="TournamentRunner.BeginNextPlayerMatch"/> の戻り）。
/// UI は Progression を打席単位で進め、終局の GameResult を <see cref="TournamentRunner.CompleteNextPlayerMatch"/>
/// へ戻して大会を継続する。OpponentName/RoundName は観戦画面のスコアボード表示用。
/// OpponentId は <see cref="BracketMatch"/> の WinnerId/LoserId と同じ理由で持つ＝表示名だけでは学校を
/// 同定できず、チームカラー（設計書18 §3.5.1）のように School.Id で引く表示情報が作れないため。
/// </summary>
public sealed record LivePlayerMatch(
    Match.Timeline.Playback.MatchProgression Progression,
    bool ManagerIsAway,
    string OpponentName,
    string RoundName,
    int OpponentId)
{
    /// <summary>決勝までの残りラウンド数（決勝=1）。観客の入り（<see cref="CrowdTurnouts"/>・issue #705）に使う。不明は null。</summary>
    public int? RoundsRemaining { get; init; }
}

/// <summary>
/// 大会概要の1試合行。ManagerInvolved で自校ハイライトを表現する。
/// MercyEnded はコールドゲーム（マーシールール）成立で打ち切られたか（設計書05 §1.3, Q18）。集計モデルの合成スコアは常にfalse。
/// WinnerId/LoserId は通算戦績（<see cref="SchoolRecordBook"/>, issue #84）の集計キー。表示名だけでは
/// 学校を同定できないため、大会終了時にブラケットから戦績を再集計できるよう School.Id を保持する。
/// </summary>
public sealed record BracketMatch(
    string RoundName,
    int RoundsRemaining,
    string WinnerName,
    string LoserName,
    int WinnerId,
    int LoserId,
    int WinnerScore,
    int LoserScore,
    bool ManagerInvolved,
    bool MercyEnded = false)
{
    /// <summary>3位決定戦のラウンド名（準決勝敗退2校の一戦・issue #1219）。</summary>
    public const string ThirdPlaceRoundName = "3位決定戦";

    /// <summary>3位決定戦のカードか。<see cref="RoundsRemaining"/> は準決勝と同じ2のまま＝順位の組み立て・集計はこれで分ける。</summary>
    public bool IsThirdPlace => RoundName == ThirdPlaceRoundName;
}

/// <summary>
/// 樹形図の1スロット（カードの上側/下側）。まだ校名が確定していない枠は TeamName=null（「Aブロック勝者」待ち）。
/// Score は当該カードが消化済みのときだけ非null。SchoolId は校名を今の名前へ引き直すための学校ID（issue #946）。
/// </summary>
public sealed record BracketSlot(string? TeamName, bool IsManager, bool IsWinner, int? Score, int? SchoolId = null)
{
    /// <summary>校名が確定しているか（未消化ラウンドの空枠は false）。</summary>
    public bool IsDetermined => TeamName is not null;
}

/// <summary>
/// 樹形図の1カード（対戦枠）。Round は0基点（0＝初戦）、SlotIndex はそのラウンド内のカード位置。
/// 勝者は次ラウンドの SlotIndex/2 のカードに現れる（<see cref="BracketSlot"/> の上下は SlotIndex%2）。
/// </summary>
public sealed record BracketCard(
    int Round,
    int SlotIndex,
    string RoundName,
    BracketSlot Top,
    BracketSlot Bottom,
    bool IsBye,
    bool IsPlayed,
    bool MercyEnded = false);

/// <summary>樹形図の1ラウンド（カード列）。Round は0基点。</summary>
public sealed record BracketRound(int Round, string RoundName, IReadOnlyList<BracketCard> Cards);

/// <summary>
/// 大会概要（ブラケット状態＋自校の状況）。UIの「大会・全国」タブが描画する。
/// ChampionId は優勝校の学校ID（決勝が未消化なら null。issue #946＝校名を今の名前へ引き直すため）。
/// </summary>
public sealed record TournamentBracketView(
    string Title,
    IReadOnlyList<BracketMatch> Matches,
    string? ChampionName,
    bool ManagerIsChampion,
    bool ManagerEliminated,
    IReadOnlyList<BracketRound> Rounds,
    int? ChampionId = null)
{
    /// <summary>
    /// 校名を学校IDから引き直した写しを返す（issue #946・表示専用）。<paramref name="nameOf"/> は
    /// (学校ID, 記録した校名) → 表示する校名。記録した文字列（セーブに載る試合行・優勝校名）は書き換えない
    /// ＝改名を取り消せば元の名前に戻る。ID を持たない枠（旧版で作った枠）はそのまま。
    /// </summary>
    public TournamentBracketView Renamed(System.Func<int, string, string> nameOf)
    {
        var matches = new List<BracketMatch>(Matches.Count);
        foreach (var m in Matches)
            matches.Add(m with { WinnerName = nameOf(m.WinnerId, m.WinnerName), LoserName = nameOf(m.LoserId, m.LoserName) });
        var rounds = new List<BracketRound>(Rounds.Count);
        foreach (var r in Rounds)
        {
            var cards = new List<BracketCard>(r.Cards.Count);
            foreach (var c in r.Cards) cards.Add(c with { Top = RenameSlot(c.Top, nameOf), Bottom = RenameSlot(c.Bottom, nameOf) });
            rounds.Add(r with { Cards = cards });
        }
        var champion = ChampionName is { } cn && ChampionId is int cid ? nameOf(cid, cn) : ChampionName;
        return this with { Matches = matches, Rounds = rounds, ChampionName = champion };
    }

    private static BracketSlot RenameSlot(BracketSlot s, System.Func<int, string, string> nameOf)
        => s.TeamName is { } n && s.SchoolId is int id ? s with { TeamName = nameOf(id, n) } : s;
}

/// <summary>
/// 自校の大会進行体（大会モードの中核）。シード付きシングルエリミネーション（設計書05 §1.2）を、
/// 自校の一戦だけで停止できるようステートフルに刻む。自校以外の裏試合は AggregateMatch で即時決着し
/// （設計書05 §1.4 第3層＝自動消化）、大会概要に記録する。乱数は注入で決定論（不変条件#2）。
/// </summary>
public sealed class TournamentRunner : ITournamentRunner
{
    private readonly NationCoefficients _coeff;
    private readonly IRandomSource _rng;
    private readonly TournamentSchedule _schedule;
    private readonly IPlayerMatchResolver? _playerResolver;
    private readonly IBackgroundMatchResolver? _backgroundResolver;
    private readonly int _managerId;
    private readonly int _totalRounds;
    // 出場校数（不戦勝の空きを除く）。1回戦の実試合数＝日割りの母数（issue #723）。
    private readonly int _fieldSize;
    /// <summary>
    /// 裏カードを<b>ランナーが記録した瞬間</b>に呼ぶフック（(先攻ID, 後攻ID, 結果)）。全国成績への畳み込みに使う。
    ///
    /// <para>畳み込みを <see cref="IBackgroundMatchResolver"/> の中（＝<b>計算時</b>）でやってはいけない。
    /// プレフェッチ（<see cref="PrefetchCurrentRoundBackgroundCards"/>）は同じ resolver で先に計算するので、
    /// 計算時に畳むと「まだランナーが記録していないカード」が成績へ入る。セッション内はメモ化が
    /// 「1カード1回」を守るので露見しないが、<b>大会中セーブ（issue #565）を挟むとメモが消えて二重計上になる</b>
    /// （実測 2026-08-10: ロード後の DTO が保存時より大きくなり、自県の裏カードが2回積まれていた）。
    /// ここ＝記録時に畳めば、成績とランナーの状態が常に一致する。</para>
    /// </summary>
    private readonly Action<int, int, GameResult>? _onBackgroundMatch;
    private readonly List<BracketMatch> _matches = new();
    /// <summary>大会中の投手球数台帳（issue #41）。エース温存判断（issue #42）の消耗入力として本大会内で共有する。</summary>
    private readonly TournamentPitchLedger _pitchLedger = new();

    /// <summary>
    /// 引き分け再試合（設計書05 §1.3, issue #253）の上限回数。延長上限（15回, <see cref="GameContext.MaxInnings"/>）
    /// で同点だった試合は別Fork の再試合で決着させるが、この回数を再試合しても決着しなければ規定
    /// （安打数→強さ→Id, <see cref="DecideByReplay"/>）で強制決着し有限終了を保証する（安全弁）。
    /// 4試合連続で15回引き分けになる確率は無視できるため、通常は 0〜1 回の再試合で決着する。
    /// </summary>
    internal const int MaxTieReplays = 3;

    /// <summary>ラウンド r（0基点）開始時の各スロットの残存校。未到達ラウンドは null（＝校名未確定）。</summary>
    private readonly School?[]?[] _roundEntrants;
    /// <summary>消化済みカードの結果（ラウンド×スロット）。樹形図のスコア併記に使う。</summary>
    private readonly Dictionary<(int Round, int Slot), CardResult> _cardResults = new();

    /// <summary>樹形図用の1カード結果。TopWon は上側スロット（添字 2i）が勝ったか。</summary>
    private sealed record CardResult(bool TopWon, int WinnerScore, int LoserScore, bool MercyEnded = false);

    private School?[] _current;
    private int _roundIndex;          // 消化済みラウンド数（不戦勝も1ラウンドとして進む＝日程が進む）
    private School? _nextOpponent;
    private PendingLiveMatch? _pending;   // ライブ観戦中の自校戦（Begin〜Complete の間だけ非null）

    /// <summary>
    /// ライブ観戦中の自校戦の未確定状態。Begin で当該ラウンドを自校カードの直前まで解決して積み、
    /// Complete で終局結果を受けて自校カードと以降のカードを確定する。Next は自校スロット(Slot)と
    /// それ以降が未充填の途中状態（Complete で埋める）。
    /// </summary>
    /// <remarks>
    /// Live は Begin が返したのと同一のライブ観戦ハンドル。UI が Complete し損ねた（観戦画面を離脱した等）
    /// ときに <see cref="ResumePendingLiveMatch"/> で同じ進行体へ復帰できるよう保持する。
    /// </remarks>
    private sealed record PendingLiveMatch(
        School?[] Cur, School?[] Next, int Slot, School Mgr, School Opp,
        string RoundName, int RoundsRemaining, bool ManagerIsAway, LivePlayerMatch Live, int MatchDay,
        bool ThirdPlace = false);

    public string Title { get; }
    public bool PlayerActive { get; private set; } = true;
    public bool IsChampion { get; private set; }
    /// <summary>自校にとって大会が終了したか（優勝 or 敗退）。</summary>
    public bool Finished => IsChampion || !PlayerActive;
    public string? ChampionName { get; private set; }

    private readonly bool _isNationalTournament;
    // 地区大会の出場校決定戦（2校の一発勝負・勝てば地区大会へ）。残りラウンドは1になるが決勝ではない（issue #3000）。
    // ラウンド名・コールド・重圧はこの印で決める。試合結果の記録（BracketMatch.RoundsRemaining）は1のまま＝勝者を拾う側は崩れない。
    private readonly bool _qualifierPlayoff;

    private readonly bool _thirdPlaceMatch;
    // 自校が準決勝で負け、3位決定戦がまだ残っている間だけ真（PlayerActive は真のまま・自校の次戦＝3位決定戦）。
    // 保存しない＝復元時に試合ログと準決勝の結果から導く（DeriveThirdPlacePending）。
    private bool _thirdPlacePending;

    /// <summary>準決勝敗退2校が3位決定戦を戦う大会か（issue #1219）。</summary>
    public bool ThirdPlaceMatch => _thirdPlaceMatch;

    /// <summary>
    /// 裏試合を1つ記録するたびに呼ぶ読み取り専用の観測口（地方大会新聞・issue #1485）。乱数にも状態にも触れない＝
    /// 決定論不変。ブラケットの残り消化が背景スレッドで走るので、受け側はスレッド安全にすること。
    /// </summary>
    public Action<BackgroundGameReport>? OnBackgroundGame
    {
        get => _onBackgroundGame;
        set
        {
            _onBackgroundGame = value;
            // コンストラクタ中（自校が不戦勝の1回戦など）に消化された裏試合は、観測口がまだ無く取りこぼす（issue #2547）。
            // 取りこぼした分は口がつながった時点で順に渡す。
            if (value is not null && _earlyReports is { } early)
            {
                _earlyReports = null;
                foreach (var r in early) value(r);
            }
        }
    }

    private Action<BackgroundGameReport>? _onBackgroundGame;
    // コンストラクタ中だけ溜める（口が付いた時点で空にして以後は溜めない）。
    private List<BackgroundGameReport>? _earlyReports = new();
    private bool _constructing = true;
    private readonly object _earlyGate = new();

    public TournamentRunner(
        IReadOnlyList<School> entrants,
        School manager,
        NationCoefficients coeff,
        IRandomSource rng,
        TournamentSchedule schedule,
        string title,
        IPlayerMatchResolver? playerResolver = null,
        IBackgroundMatchResolver? backgroundResolver = null,
        bool isNationalTournament = false,
        Action<int, int, GameResult>? onBackgroundMatch = null,
        bool thirdPlaceMatch = false,
        IReadOnlyDictionary<int, int>? springRanks = null,
        ulong drawSalt = 0UL,
        RegionalDrawPlan? regionalDraw = null,
        bool qualifierPlayoff = false)
        : this(entrants, ManagerIdIn(entrants, manager), coeff, rng, schedule, title,
               playerResolver, backgroundResolver, isNationalTournament, onBackgroundMatch, thirdPlaceMatch, springRanks,
               drawSalt, regionalDraw, qualifierPlayoff)
    {
    }

    /// <summary>
    /// どの学校にも一致しない自校ID（<see cref="Spectated"/> 専用）。実在の校IDは 0 以上か自校の -1 なので衝突しない。
    /// </summary>
    private const int NoManagerId = int.MinValue;

    /// <summary>参加校に自校が居ることを確かめて自校IDを返す（居なければ投げる＝取り違えを早期に落とす）。</summary>
    private static int ManagerIdIn(IReadOnlyList<School> entrants, School manager)
    {
        if (entrants.Count == 0) throw new ArgumentException("参加校が空です。");
        if (entrants.All(s => s.Id != manager.Id)) throw new ArgumentException("自校が参加校に含まれていません。");
        return manager.Id;
    }

    /// <summary>
    /// <b>自校が出場していない大会</b>の進行体を組む（設計書05 §1.1a）。自校が県予選で敗退した年の
    /// 夏の甲子園がこれで、プレイヤーは観るだけ＝全カードが裏試合として解決される。
    ///
    /// <para>自校IDをどの学校にも一致しない値にするので、生成直後に <c>PlayerActive=false</c>
    /// （＝<see cref="BracketResolutionPending"/> が true）になる。呼び出し側は
    /// <see cref="StepBracketResolution"/> を日程に合わせて刻めばよい。<b>nominal manager として
    /// 出場校の1つを渡してはいけない</b>＝その校が樹形図で「自校」として強調されてしまう。</para>
    /// </summary>
    public static TournamentRunner Spectated(
        IReadOnlyList<School> entrants,
        NationCoefficients coeff,
        IRandomSource rng,
        TournamentSchedule schedule,
        string title,
        IBackgroundMatchResolver? backgroundResolver = null,
        bool isNationalTournament = false,
        Action<int, int, GameResult>? onBackgroundMatch = null,
        bool thirdPlaceMatch = false,
        RegionalDrawPlan? regionalDraw = null)
    {
        if (entrants.Count == 0) throw new ArgumentException("参加校が空です。");
        return new TournamentRunner(entrants, NoManagerId, coeff, rng, schedule, title,
            playerResolver: null, backgroundResolver, isNationalTournament, onBackgroundMatch, thirdPlaceMatch,
            springRanks: null, drawSalt: 0UL, regionalDraw: regionalDraw);
    }

    private TournamentRunner(
        IReadOnlyList<School> entrants,
        int managerId,
        NationCoefficients coeff,
        IRandomSource rng,
        TournamentSchedule schedule,
        string title,
        IPlayerMatchResolver? playerResolver,
        IBackgroundMatchResolver? backgroundResolver,
        bool isNationalTournament,
        Action<int, int, GameResult>? onBackgroundMatch,
        bool thirdPlaceMatch,
        IReadOnlyDictionary<int, int>? springRanks,
        ulong drawSalt,
        RegionalDrawPlan? regionalDraw,
        bool qualifierPlayoff = false)
    {
        _qualifierPlayoff = qualifierPlayoff;
        _coeff = coeff;
        _rng = rng;
        _thirdPlaceMatch = thirdPlaceMatch;
        _schedule = schedule;
        _playerResolver = playerResolver;
        _backgroundResolver = backgroundResolver;
        _managerId = managerId;
        _isNationalTournament = isNationalTournament;
        _onBackgroundMatch = onBackgroundMatch;
        Title = title;

        // 組み合わせ抽選（issue #631）: 上位K校をシードとして対角へ、残りは抽選で空きへ。不足分は不戦勝(null)。
        // 抽選は Fork した専用ストリーム＝本編の乱数列を進めない（試合結果・統計帯は動かない）。
        // rng は大会ごとに（母種＾年＾種別で）違うので、同じ年でも夏と秋で別の表になる。
        // 夏の県大会だけ春の順位をシードの根拠に混ぜる（springRanks・issue #1816）。
        // 抽選の塩（drawSalt・issue #2251）は抽選の列にだけ混ぜる＝大会前のセーブからやり直すと表が変わるが、
        // 試合の列（_rng）は変えない。塩 0 は塩を入れる前と同じ表。観るだけの大会（Spectated）は常に 0。
        // 地区大会（issue #2332）は県大会の順位をもとにした決まりで組む＝同じ県・1位校どうしを初戦で当てない等。
        var drawStream = TournamentDraw.Salted(rng.Fork(TournamentDraw.DrawStreamId), drawSalt);
        _current = regionalDraw is not null
            ? regionalDraw.Arrange(entrants, drawStream)
            : TournamentDraw.Arrange(entrants, drawStream, springRanks: springRanks);
        _totalRounds = TournamentRecorder.RoundsRemaining(_current.Length);
        _fieldSize = _current.Count(x => x is not null);

        _roundEntrants = new School?[]?[_totalRounds + 1];
        _roundEntrants[0] = (School?[])_current.Clone();   // 初期シード配置は確定済み＝樹形図の起点。

        AdvanceUntilPlayerMatch();
        _constructing = false;
    }

    // ===== セーブ往復（issue #565） =====

    /// <summary>
    /// セーブから進行体を組み直す（issue #565）。<b>係数・日程・resolver・自校は呼び出し側が渡し直す</b>
    /// ＝保存するのは「進行して変化したもの」だけ（<see cref="TournamentRunnerState"/> の注記）。
    ///
    /// <para><paramref name="field"/> は Id→School の解決表としてだけ使う（順序は問わない）。
    /// シード配置は組み直さず保存された並びを使う＝自校の Strength が大会中の実戦成長で動いても
    /// 樹形図がずれない。<paramref name="manager"/> は <paramref name="field"/> に含めても含めなくてもよい
    /// （どちらでも自校 Id で引けるよう先に登録する）。</para>
    /// </summary>
    /// <exception cref="ArgumentException">保存された Id が <paramref name="field"/> に見つからないとき。</exception>
    public static TournamentRunner FromSaved(
        TournamentRunnerState state,
        IReadOnlyList<School> field,
        School manager,
        NationCoefficients coeff,
        TournamentSchedule schedule,
        IPlayerMatchResolver? playerResolver = null,
        IBackgroundMatchResolver? backgroundResolver = null,
        Action<int, int, GameResult>? onBackgroundMatch = null)
        => new(state, field, manager, coeff, schedule, playerResolver, backgroundResolver, onBackgroundMatch);

    private TournamentRunner(
        TournamentRunnerState state,
        IReadOnlyList<School> field,
        School manager,
        NationCoefficients coeff,
        TournamentSchedule schedule,
        IPlayerMatchResolver? playerResolver,
        IBackgroundMatchResolver? backgroundResolver,
        Action<int, int, GameResult>? onBackgroundMatch)
    {
        _coeff = coeff;
        _rng = Xoshiro256Random.FromState(state.RngState);
        _schedule = schedule;
        _playerResolver = playerResolver;
        _backgroundResolver = backgroundResolver;
        _managerId = manager.Id;
        _isNationalTournament = state.IsNationalTournament;
        _qualifierPlayoff = state.QualifierPlayoff;
        _thirdPlaceMatch = state.ThirdPlaceMatch;
        _onBackgroundMatch = onBackgroundMatch;
        Title = state.Title;

        var byId = new Dictionary<int, School> { [manager.Id] = manager };
        foreach (var s in field) byId[s.Id] = s;

        School?[] Resolve(List<int?> ids)
        {
            var arr = new School?[ids.Count];
            for (var i = 0; i < ids.Count; i++)
            {
                if (ids[i] is not { } id) continue;              // 不戦勝の空き枠
                if (!byId.TryGetValue(id, out var school))
                    throw new ArgumentException($"セーブの学校 Id={id} が出場校に見つかりません。");
                arr[i] = school;
            }
            return arr;
        }

        if (state.RoundEntrants.Count == 0 || state.RoundEntrants[0] is null)
            throw new ArgumentException("セーブに初期シード配置がありません。");
        _totalRounds = TournamentRecorder.RoundsRemaining(state.RoundEntrants[0]!.Count);
        _fieldSize = state.RoundEntrants[0]!.Count(x => x is not null);
        _roundEntrants = new School?[]?[_totalRounds + 1];
        for (var r = 0; r < state.RoundEntrants.Count && r < _roundEntrants.Length; r++)
            if (state.RoundEntrants[r] is { } row) _roundEntrants[r] = Resolve(row);

        _current = Resolve(state.Current);
        // 現在ラウンドの行は _current と同じ配列にしておく（保存前の実体と同じ関係にする）。
        var curRound = RoundIndexOf(_current);
        if (curRound >= 0 && curRound < _roundEntrants.Length) _roundEntrants[curRound] = _current;

        _roundIndex = state.RoundIndex;
        PlayerActive = state.PlayerActive;
        IsChampion = state.IsChampion;
        ChampionName = state.ChampionName;

        foreach (var c in state.Cards)
            _cardResults[(c.Round, c.Slot)] = new CardResult(c.TopWon, c.WinnerScore, c.LoserScore, c.MercyEnded);
        _matches.AddRange(state.Matches);
        _pitchLedger.RestoreState(state.PitchLedger);

        // 次戦相手は状態から導く（保存しない＝保存値と実体が食い違う余地を作らない）。
        // AdvanceUntilPlayerMatch は呼ばない: 呼ぶと不戦勝ラウンドを「もう一度」解決して乱数を余計に
        // 消費する（保存時点で消化済みのはず）。
        _thirdPlacePending = DeriveThirdPlacePending();
        _nextOpponent = DeriveNextOpponent();

        // 復元では溜める試合が無い（新聞用の1回戦バッファはコンストラクタ中の試合だけ）。印を下ろさないと、
        // 観測口が付く前に進めた裏試合を溜め続け、あとから口を付けたとき済んだ試合がまとめて流れてしまう。
        _constructing = false;
        _earlyReports = null;
    }

    /// <summary>
    /// 現在の残存校から次戦相手を導く。<see cref="AdvanceUntilPlayerMatch"/> が返る時点の
    /// <see cref="_nextOpponent"/> と同じ値になる（自校が居て相方が居れば相方、それ以外は null）。
    /// </summary>
    private School? DeriveNextOpponent()
    {
        if (_thirdPlacePending) return ThirdPlaceOpponent();
        if (!PlayerActive || IsChampion || _current.Length < 2) return null;
        var idx = IndexOfManager(_current);
        return idx < 0 ? null : _current[idx ^ 1];
    }

    /// <summary>
    /// 状態を保存できるか。観戦中の自校戦（<see cref="HasPendingLiveMatch"/>）がある間は false
    /// ＝試合の途中で中断して保存するのは別段階（issue #565 F2）。
    /// </summary>
    public bool CanCaptureState => _pending is null;

    /// <summary>
    /// 進行体の可変状態をセーブ DTO へ写す（issue #565）。
    /// <see cref="CanCaptureState"/> が false のときは投げる（呼び出し側が先に抑止する契約）。
    /// </summary>
    public TournamentRunnerState CaptureState()
    {
        if (!CanCaptureState)
            throw new InvalidOperationException("観戦中の自校戦がある間は保存できません（issue #565 F2）。");

        static List<int?> Ids(School?[] arr)
        {
            var list = new List<int?>(arr.Length);
            foreach (var s in arr) list.Add(s?.Id);
            return list;
        }

        var state = new TournamentRunnerState
        {
            Title = Title,
            IsNationalTournament = _isNationalTournament,
            ThirdPlaceMatch = _thirdPlaceMatch,
            QualifierPlayoff = _qualifierPlayoff,
            PlayerActive = PlayerActive,
            IsChampion = IsChampion,
            ChampionName = ChampionName,
            RoundIndex = _roundIndex,
            RngState = ((Xoshiro256Random)_rng).CaptureState(),
            Current = Ids(_current),
            Matches = new List<BracketMatch>(_matches),
            PitchLedger = _pitchLedger.CaptureState(),
        };

        foreach (var row in _roundEntrants) state.RoundEntrants.Add(row is null ? null : Ids(row));

        // 列挙順は Dictionary 任せにせず (ラウンド, スロット) 昇順で固定する（往復のバイト一致・差分の読みやすさ）。
        foreach (var kv in _cardResults.OrderBy(k => k.Key.Round).ThenBy(k => k.Key.Slot))
            state.Cards.Add(new SavedBracketCard(
                kv.Key.Round, kv.Key.Slot, kv.Value.TopWon, kv.Value.WinnerScore, kv.Value.LoserScore, kv.Value.MercyEnded));

        return state;
    }

    /// <summary>自校の次戦相手（不戦勝続き/敗退済み/優勝は null）。</summary>
    public School? NextOpponent => _nextOpponent;
    /// <summary>次戦の試合日（大会開幕からの相対日）。</summary>
    public int NextMatchDay =>
        _schedule.MatchDay(_totalRounds, _roundIndex, ManagerCardSlot(_current), Math.Max(1, _current.Length / 2), _fieldSize);
    /// <summary>出場校数（不戦勝の空きを除く）。日程表の日割りの母数（issue #723）。</summary>
    public int FieldSize => _fieldSize;
    /// <summary>総ラウンド数。</summary>
    public int TotalRounds => _totalRounds;
    /// <summary>次戦のラウンド名（決勝/準決勝/…/N回戦）。</summary>
    public string RoundName => _thirdPlacePending
        ? BracketMatch.ThirdPlaceRoundName
        : RoundNameFor(TournamentRecorder.RoundsRemaining(_current.Length));

    /// <inheritdoc/>
    public int? NextMatchRoundsRemaining
        => _nextOpponent is null ? null : _thirdPlacePending ? 2
            : _qualifierPlayoff ? 2 : TournamentRecorder.RoundsRemaining(_current.Length);

    /// <summary>自校の次戦を自動消化する。勝てば次戦へ進み、負ければ大会終了（残りは背景消化）。</summary>
    public PlayerMatchOutcome PlayNextPlayerMatch()
    {
        if (Finished) throw new InvalidOperationException("大会は自校にとって終了しています。");
        if (_nextOpponent is null) throw new InvalidOperationException("次戦相手が未確定です。");
        if (_thirdPlacePending) return PlayThirdPlace();

        var roundsRemaining = TournamentRecorder.RoundsRemaining(_current.Length);
        var roundName = RoundNameFor(roundsRemaining);

        _current = ResolveRound(_current, roundName, roundsRemaining, out var outcome);
        _roundIndex++;

        if (outcome is null) throw new InvalidOperationException("自校の試合が解決されませんでした。");

        if (!outcome.ManagerWon)
        {
            if (_thirdPlacePending) { _nextOpponent = ThirdPlaceOpponent(); return outcome; }   // 準決勝負け→3位決定戦へ（issue #1219）
            PlayerActive = false;
            _nextOpponent = null;
            // 残りブラケットはここでは消化しない（issue #529）。呼び出し側が BracketResolutionPending を見て
            // StepBracketResolution をスライス駆動で回す（優勝校の確定は消化完了後）。
            // 例外: 決勝で負けた場合は ResolveRound で既に _current.Length==1（残り試合なし）＝
            // BracketResolutionPending は最初から false になるため、ここで確定させないと ChampionName が
            // 永久に確定しない。
            if (_current.Length == 1) ChampionName = _current[0]?.Name;
            return outcome;
        }

        if (_current.Length == 1)          // 決勝を勝った＝優勝。
        {
            IsChampion = true;
            ChampionName = _current[0]!.Name;
            _nextOpponent = null;
            return outcome with { IsChampion = true };
        }

        AdvanceUntilPlayerMatch();
        return outcome;
    }

    /// <summary>
    /// 自校の次戦を「ライブ観戦（打席単位）」で始める。当該ラウンドを自校カードの直前まで本流で解決し、
    /// 自校カードは詳細を隔離Fork のライブ進行体に委ねて一時停止する（この時点では勝敗未確定）。
    /// UI が進行体を進めて終局したら <see cref="CompleteNextPlayerMatch"/> に結果を戻すこと。
    /// どのカードもカード別の Fork で引くので、<see cref="PlayNextPlayerMatch"/> と結果が一致する（＝観戦してもしなくても同じ大会展開）。
    ///
    /// 未完了のライブ自校戦が残っている（前回 Complete まで到達せず画面を離れた）ときは、新たに Begin せず
    /// その進行体をそのまま返す＝再開する。Begin だけが積み上がって大会が進めなくなる状態を作らないため。
    /// </summary>
    public LivePlayerMatch BeginNextPlayerMatch()
    {
        if (_pending is not null) return _pending.Live;   // 取り残されたライブ戦へ復帰（例外で詰ませない）。
        if (Finished) throw new InvalidOperationException("大会は自校にとって終了しています。");
        if (_nextOpponent is null) throw new InvalidOperationException("次戦相手が未確定です。");
        if (_playerResolver is null) throw new InvalidOperationException("ライブ観戦には IPlayerMatchResolver が必要です。");
        if (_thirdPlacePending) return BeginThirdPlace();

        var roundsRemaining = TournamentRecorder.RoundsRemaining(_current.Length);
        var roundName = RoundNameFor(roundsRemaining);
        return BeginRound(_current, roundName, roundsRemaining);
    }

    /// <summary>
    /// ライブ観戦した自校戦の終局結果を受けて、自校カードと当該ラウンドの残りカードを確定し、大会を進める。
    /// 勝てば次戦へ（不戦勝は消化）、負ければ大会終了（残りは背景消化）。<see cref="PlayNextPlayerMatch"/> の後処理と同一。
    /// </summary>
    public PlayerMatchOutcome CompleteNextPlayerMatch(GameResult result)
    {
        if (_pending is null) throw new InvalidOperationException("進行中のライブ自校戦がありません。");
        if (_pending.ThirdPlace)
        {
            var third = _pending;
            _pending = null;
            return SettleThirdPlace(third.Mgr, third.Opp, third.ManagerIsAway, result);
        }

        var outcome = CompleteRound(result);
        _roundIndex++;

        if (!outcome.ManagerWon)
        {
            if (_thirdPlacePending) { _nextOpponent = ThirdPlaceOpponent(); return outcome; }   // 準決勝負け→3位決定戦へ（issue #1219）
            PlayerActive = false;
            _nextOpponent = null;
            // 残りブラケットはここでは消化しない（issue #529、上の PlayNextPlayerMatch と同じ理由）。
            // 決勝で負けた場合は _current.Length==1 が既に確定しているのでここで ChampionName を確定する
            // （PlayNextPlayerMatch と同じ例外）。
            if (_current.Length == 1) ChampionName = _current[0]?.Name;
            return outcome;
        }

        if (_current.Length == 1)
        {
            IsChampion = true;
            ChampionName = _current[0]!.Name;
            _nextOpponent = null;
            return outcome with { IsChampion = true };
        }

        AdvanceUntilPlayerMatch();
        return outcome;
    }

    /// <summary>
    /// ライブ観戦中の自校戦が Complete されないまま残っているか。UI が観戦画面から離脱した場合の検知に使う。
    /// </summary>
    public bool HasPendingLiveMatch => _pending is not null;

    /// <summary>
    /// 取り残されたライブ自校戦へ復帰する（<see cref="BeginNextPlayerMatch"/> が返したのと同一の進行体）。
    /// 本流RNGは一切消費しない＝復帰しても大会展開は変わらない。
    /// </summary>
    public LivePlayerMatch ResumePendingLiveMatch()
        => _pending?.Live ?? throw new InvalidOperationException("進行中のライブ自校戦がありません。");

    public TournamentBracketView BuildBracketView()
        => new(Title, _matches.ToList(), ChampionName, IsChampion, !PlayerActive, BuildRounds(),
            ChampionId: ChampionName is not null && _current.Length == 1 ? _current[0]?.Id : null);

    /// <summary>
    /// 樹形図（ラウンド×スロット）を組み立てる。未到達ラウンドのカードは空枠（TeamName=null）として返し、
    /// 片側だけ確定している枠は片側だけ埋まる。表示専用＝RNGを消費しない（不変条件#2）。
    /// </summary>
    private IReadOnlyList<BracketRound> BuildRounds()
    {
        var rounds = new List<BracketRound>(_totalRounds);
        for (var r = 0; r < _totalRounds; r++)
        {
            var entrants = _roundEntrants[r];
            var cardCount = (_roundEntrants[0]!.Length >> r) / 2;
            var roundName = RoundNameFor(_totalRounds - r);
            var cards = new List<BracketCard>(cardCount);
            for (var i = 0; i < cardCount; i++)
            {
                var a = entrants?[2 * i];
                var b = entrants?[2 * i + 1];
                _cardResults.TryGetValue((r, i), out var result);
                var topWon = result?.TopWon ?? false;
                cards.Add(new BracketCard(
                    r, i, roundName,
                    SlotOf(a, result is not null && topWon, result is null ? null : (topWon ? result.WinnerScore : result.LoserScore)),
                    SlotOf(b, result is not null && !topWon, result is null ? null : (topWon ? result.LoserScore : result.WinnerScore)),
                    IsBye: entrants is not null && (a is null) != (b is null),
                    IsPlayed: result is not null,
                    MercyEnded: result?.MercyEnded ?? false));
            }
            rounds.Add(new BracketRound(r, roundName, cards));
        }
        return rounds;
    }

    private BracketSlot SlotOf(School? school, bool isWinner, int? score)
        => new(school?.Name, school is not null && school.Id == _managerId, isWinner, score, school?.Id);

    /// <summary>残存校配列のサイズからラウンド添字（0基点）を導く。_roundIndex とは独立＝背景消化でも正しい。</summary>
    private int RoundIndexOf(School?[] cur) => _totalRounds - TournamentRecorder.RoundsRemaining(cur.Length);

    /// <summary>
    /// 残りラウンド数とカード添字から試合日を引く<b>唯一の入口</b>（issue #583）。序盤ラウンドはカードが
    /// 数日に分散するので、同じラウンドでもカードごとに日が違う。プレフェッチ（<see cref="PrefetchCurrentRoundBackgroundCards"/>）と
    /// 本解決が別の日を渡すと、メモ化 resolver が別条件で温めた結果を本解決が拾ってしまうため、必ずここを通す。
    /// </summary>
    private TournamentMatchContext MatchContextOf(int roundsRemaining, int matchDay, int attempt = 0, int? aceRestRounds = null)
    {
        var mercy = MercyRuleEnabledFor(roundsRemaining);   // 下の読み替えより先に、実際の残りで決める
        // 出場校決定戦は決勝ではない＝試合の文脈には「決勝でない」残りラウンド（2）を渡す（重圧・球場の段階が予選扱いになる）。
        // 温存判断（残り試合数）は実際の残り1のまま。
        if (_qualifierPlayoff && roundsRemaining == 1)
        {
            aceRestRounds ??= roundsRemaining;
            roundsRemaining = 2;
        }
        return new(roundsRemaining, matchDay, _pitchLedger, attempt, TournamentMatchContext.AceRestSaltOf(_rng), aceRestRounds, mercy);
    }

    private int MatchDayOf(int roundsRemaining, int slot)
        => _schedule.MatchDay(
            _totalRounds, _totalRounds - roundsRemaining, slot, 1 << Math.Max(0, roundsRemaining - 1), _fieldSize);

    /// <summary>現ラウンドで自校が入っているカードの添字（＝自校の試合日を決める位置）。居なければ0。</summary>
    private int ManagerCardSlot(School?[] cur)
    {
        for (var i = 0; i < cur.Length; i++)
            if (cur[i] is { } s && s.Id == _managerId) return i / 2;
        return 0;
    }

    /// <inheritdoc/>
    public WeatherSample? PeekNextMatchWeather(WeatherCoefficients coefficients)
        => PeekNextPlayerMatchRng() is { } rng ? WeatherModel.SampleForMatch(rng.Fork(2), coefficients) : null;

    /// <inheritdoc/>
    public WindSample? PeekNextMatchWind(WeatherCoefficients weather, WindCoefficients wind, FieldGeometry field)
        => PeekNextPlayerMatchRng() is { } rng ? WindModel.PeekForMatch(rng.Fork(2), weather, wind, field) : null;

    /// <inheritdoc/>
    public IRandomSource? PeekNextPlayerMatchRng()
    {
        if (_nextOpponent is null) return null;
        if (_thirdPlacePending)
            return _rng.Fork(PlayerMatchStream(ThirdPlaceStreamRounds, 0));
        var roundsRemaining = TournamentRecorder.RoundsRemaining(_current.Length);
        var slot = ManagerCardSlot(_current);
        // ResolveRound が自校カードで辿る鎖と同一: _rng.Fork(PlayerMatchStream(...)) がResolve/BeginLiveの
        // "rng" 引数、その .Fork(2) が GameEngine.Play/NewProgress の matchRng（= WeatherModel.ApplyForMatch
        // が Fork するストリーム）。Fork のみ＝ _rng は1ビットも消費しない。
        return _rng.Fork(PlayerMatchStream(roundsRemaining, slot));
    }

    /// <inheritdoc/>
    public NextMatchPeek? PeekNextMatchContext()
    {
        if (_nextOpponent is null) return null;
        if (_thirdPlacePending) return new(ThirdPlaceSides().Mgr, ThirdPlaceContext());
        // BeginRound／ResolveRound が自校カードで組む文脈と同一（試合日はカード位置から・塩は Fork のみ）。
        var manager = Array.Find(_current, s => s is not null && s.Id == _managerId);
        if (manager is null) return null;
        var roundsRemaining = TournamentRecorder.RoundsRemaining(_current.Length);
        return new(manager, MatchContextOf(roundsRemaining, MatchDayOf(roundsRemaining, ManagerCardSlot(_current))));
    }

    private void RecordCard(int round, int slot, bool topWon, int winnerScore, int loserScore, bool mercyEnded = false)
        => _cardResults[(round, slot)] = new CardResult(topWon, winnerScore, loserScore, mercyEnded);

    /// <summary>
    /// 現ラウンドの自校非関与カードを「先に解いてキャッシュへ温める」プレフェッチ（#試合開始前ロード短縮）。
    /// <see cref="ResolveRound"/> の裏カード分岐と同一の fork キー・同一 context で <see cref="_backgroundResolver"/>
    /// を呼ぶだけで、ランナー状態（<see cref="_current"/>/<see cref="_matches"/>/<see cref="_cardResults"/>/
    /// <see cref="_pitchLedger"/> 等）は一切変更しない＝<b>読み取り専用</b>。よって背景スレッドから安全に呼べ、
    /// あとで本流の <see cref="BeginRound"/>/<see cref="ResolveRound"/> が同じカードを解くときはキャッシュ命中で即返る
    /// （<see cref="_backgroundResolver"/> が <see cref="MemoizingBackgroundResolver"/> のとき）。
    ///
    /// <para>呼び出し規約: このラウンドの直前ラウンドまでが本流で解決済み（＝<see cref="_pitchLedger"/> が
    /// このラウンドの試合日以前の登板を確定済み）の状態で呼ぶこと。Shell はプレフェッチ完了を join してから
    /// 本解決へ入り、プレフェッチ（背景）と本解決（前景）が時間的に重ならないようにする＝台帳・rng の同時
    /// アクセスを避ける。自校が敗退/優勝済み（<see cref="Finished"/>）や自校が実対戦を持つ前の不戦勝途中では何もしない。</para>
    /// </summary>
    public void PrefetchCurrentRoundBackgroundCards(int maxParallelism = 1)
        => PrefetchRunner.Run(CurrentRoundPrefetchJobs(), job => job(), maxParallelism);

    /// <inheritdoc />
    public IReadOnlyList<Action> CurrentRoundPrefetchJobs()
    {
        // 自校敗退後の残りブラケット消化（BracketResolutionPending）も、ラウンドごとに同じ契約で温められる。
        if (_backgroundResolver is null || (Finished && !BracketResolutionPending) || _thirdPlacePending) return Array.Empty<Action>();
        var resolver = _backgroundResolver;
        var cur = _current;
        if (cur.Length < 2) return Array.Empty<Action>();
        var roundsRemaining = TournamentRecorder.RoundsRemaining(cur.Length);
        // fork は base rng を進めない純導出だが、Fork 自体をワーカーから同時に呼ばないよう先に作っておく。
        var jobs = new List<(School A, School B, IRandomSource Rng, TournamentMatchContext Context)>();
        for (var i = 0; i < cur.Length / 2; i++)
        {
            var a = cur[2 * i];
            var b = cur[2 * i + 1];
            if (a is null || b is null) continue;                       // 不戦勝（裏カードなし）
            if (a.Id == _managerId || b.Id == _managerId) continue;     // 自校カードはライブ解決＝プレフェッチしない
            // 試合日はカードごとに違う（序盤は数日に分散・issue #583）。本解決と<b>必ず同じ日</b>で
            // 呼ばないと、メモ化 resolver が別条件で温めた結果を本解決が拾ってしまう。
            var context = MatchContextOf(roundsRemaining, MatchDayOf(roundsRemaining, i));
            jobs.Add((a, b, _rng.Fork(BackgroundStream(roundsRemaining, i)), context));
        }
        // ResolveRound の裏カード分岐と同一呼び出し（結果は捨てる＝メモ化 resolver が温める）。
        // 1校は1ラウンドに1カードにしか出ない＝カード同士でロスターを取り合わない。
        // 温めるだけ＝再生データは積まない（積むのはランナーが記録したとき・issue #2240）。
        return jobs.ConvertAll<Action>(j => () => MemoizingBackgroundResolver.WarmOrResolve(resolver, j.A, j.B, j.Rng, j.Context));
    }

    /// <summary>
    /// 先読みで温めた裏カードの結果を捨てる（issue #2239・<see cref="MemoizingBackgroundResolver.Clear"/>）。
    /// 先読みの後に全国のロスターが書き換わるときに呼ぶ＝本解決がその時点のロスターで解き直し、先読み無しと一致する。
    /// メモ化 resolver でなければ何もしない。背景の先読みを止めてから、ラウンドの合間（<see cref="StepBracketResolution"/>
    /// の前後）で呼ぶこと（自校のラウンドの途中では呼ばない）。
    /// </summary>
    public void DiscardPrefetchedBackgroundCards()
    {
        if (_backgroundResolver is MemoizingBackgroundResolver memo) memo.Clear();
    }

    /// <summary>
    /// 裏カードを内部 resolver で実際に解いた（キャッシュに当たらなかった）累計（計測用・issue #2240）。
    /// メモ化 resolver でなければ 0。
    /// </summary>
    public int BackgroundCardsComputed => (_backgroundResolver as MemoizingBackgroundResolver)?.ComputedCount ?? 0;

    /// <inheritdoc />
    public BracketLookahead? CreateLookahead()
    {
        // 集計モデル（resolver 無し）は速いので先読みしない。
        if (_backgroundResolver is not MemoizingBackgroundResolver memo) return null;
        // 自校が負けた後の残りは BracketFinishSim がラウンドごとに解く。観戦中（Begin〜Complete）はラウンドが途中なので作らない。
        if (Finished || _pending is not null || _current.Length < 2) return null;

        // 樹形図の構造だけで計画を作る（どの枠が自校の山か・不戦勝の穴か）。勝者が誰かは解きながら決まる。
        const int blocked = 0, empty = 1, filled = 2;
        var state = new int[_current.Length];
        for (var i = 0; i < state.Length; i++)
            state[i] = _current[i] is not { } s ? empty : s.Id == _managerId ? blocked : filled;

        var rounds = new List<BracketLookahead.RoundPlan>();
        var lastWithGame = -1;
        while (state.Length >= 2)
        {
            var roundsRemaining = TournamentRecorder.RoundsRemaining(state.Length);
            var cards = new BracketLookahead.CardPlan[state.Length / 2];
            var next = new int[cards.Length];
            for (var i = 0; i < cards.Length; i++)
            {
                var a = state[2 * i];
                var b = state[2 * i + 1];
                // ResolveRound と同じ枝分かれ。自校の山が片側にでもあれば、勝ち上がる側は自校の結果しだい＝解かない。
                if (a == blocked || b == blocked) { cards[i] = new(BracketLookahead.CardKind.Blocked); next[i] = blocked; }
                else if (a == empty && b == empty) { cards[i] = new(BracketLookahead.CardKind.Empty); next[i] = empty; }
                else if (a == empty) { cards[i] = new(BracketLookahead.CardKind.PassBottom); next[i] = filled; }
                else if (b == empty) { cards[i] = new(BracketLookahead.CardKind.PassTop); next[i] = filled; }
                else
                {
                    // 本解決（ResolveBackgroundCard）と同じ試合日・同じ Fork の鍵。引き分け再試合の回のぶんも先に Fork する
                    // （Fork は親を進めない純導出＝ここで作っても本流の乱数は動かない。背景から _rng を読ませない）。
                    var rngs = new IRandomSource[MaxTieReplays + 1];
                    for (var t = 0; t < rngs.Length; t++) rngs[t] = _rng.Fork(BackgroundStream(roundsRemaining, i, t));
                    cards[i] = new(BracketLookahead.CardKind.Game, MatchDayOf(roundsRemaining, i), rngs);
                    next[i] = filled;
                    lastWithGame = rounds.Count;
                }
            }
            rounds.Add(new BracketLookahead.RoundPlan(roundsRemaining, cards, MercyRuleEnabledFor(roundsRemaining)));
            state = next;
        }
        if (lastWithGame < 0) return null;
        rounds.RemoveRange(lastWithGame + 1, rounds.Count - lastWithGame - 1);

        // 台帳は写しを渡す（本物はメインスレッドが書き換える）。中身は今までに記録した全試合＝先読みの起点。
        var ledger = new TournamentPitchLedger();
        ledger.RestoreState(_pitchLedger.CaptureState());
        return new BracketLookahead(
            memo, (School?[])_current.Clone(), _managerId, ledger, TournamentMatchContext.AceRestSaltOf(_rng), rounds);
    }

    // ===== 内部進行 =====

    /// <summary>自校が実対戦相手を得るまでラウンドを進める（不戦勝は解決して次へ）。</summary>
    private void AdvanceUntilPlayerMatch()
    {
        while (true)
        {
            if (_current.Length == 1)      // 1校まで縮んだ＝優勝者確定。
            {
                var champ = _current[0]!;
                ChampionName = champ.Name;
                _nextOpponent = null;
                if (champ.Id == _managerId) IsChampion = true;
                else PlayerActive = false;
                return;
            }

            var idx = IndexOfManager(_current);
            if (idx < 0)                    // 自校が残っていない（背景消化後など）。
            {
                _nextOpponent = null;
                PlayerActive = false;
                return;
            }

            var opponent = _current[idx ^ 1];   // 同一ペア（2i, 2i+1）の相方。
            if (opponent is not null)
            {
                _nextOpponent = opponent;   // 実対戦相手が確定＝UIの入力待ち。
                return;
            }

            // 自校は不戦勝: このラウンドを解決して次ラウンドへ。
            var roundsRemaining = TournamentRecorder.RoundsRemaining(_current.Length);
            _current = ResolveRound(_current, RoundNameFor(roundsRemaining), roundsRemaining, out _);
            _roundIndex++;
        }
    }

    /// <summary>
    /// 自校敗退後、優勝校がまだ未確定（残りブラケットの消化が残っている）か。優勝時は決勝を勝った瞬間に
    /// <c>_current.Length==1</c> で確定済み（残り試合が存在しない）ため常に false。現役中も false。
    /// </summary>
    public bool BracketResolutionPending => !PlayerActive && !IsChampion && _current.Length > 1;

    /// <summary>
    /// 残りブラケットの消化に必要なラウンド数（<see cref="StepBracketResolution"/> を呼ぶべき回数）。
    /// <see cref="BracketResolutionPending"/> が false のときは0（進捗バーの母数、issue #529）。
    /// </summary>
    public int RemainingBracketRounds => BracketResolutionPending ? TournamentRecorder.RoundsRemaining(_current.Length) : 0;

    /// <summary>
    /// 自校敗退後、残りブラケットを1ラウンドぶんだけ消化する（issue #529）。
    /// 旧 <c>FinishBracketInBackground</c> は名前に反して同期の while ループで、一回戦負け（残り試合数が
    /// 最大）のとき呼び出し側を長時間ブロックしていた。呼び出し側（Unity Shell の背景消化ループ）が
    /// 1呼び出し=1ラウンドの粒度でメインスレッドへ制御を返せるよう刻む（Unity Shell の NationBackgroundSim
    /// と同型のスライス駆動、#208）。全ラウンド消化し終えたら ChampionName を確定する。
    /// <see cref="BracketResolutionPending"/> が false のときは何もしない。
    /// </summary>
    public void StepBracketResolution()
    {
        if (!BracketResolutionPending) return;
        var roundsRemaining = TournamentRecorder.RoundsRemaining(_current.Length);
        _current = ResolveRound(_current, RoundNameFor(roundsRemaining), roundsRemaining, out _);
        if (_current.Length == 1) ChampionName = _current[0]?.Name;
    }

    /// <summary>
    /// 残りブラケットを最後まで同期で消化する（テスト・CLI 等、スライス分割が不要な呼び出し元向けの薄いヘルパ）。
    /// <see cref="StepBracketResolution"/> を <see cref="BracketResolutionPending"/> が false になるまで回すだけ。
    /// Unity Shell はこれを使わず、1ラウンドずつ背景消化する（issue #529。旧 FinishBracketInBackground と
    /// 結果は同一だが、呼び出し元がここへ来るまで自校敗退の事実だけを先に確定できる）。
    /// </summary>
    public void DrainBracketResolution()
    {
        while (BracketResolutionPending) StepBracketResolution();
    }

    /// <summary>1ラウンド全カードを解決し、記録する。自校が試合したら outcome に結果を返す。</summary>
    private School?[] ResolveRound(School?[] cur, string roundName, int roundsRemaining, out PlayerMatchOutcome? outcome)
    {
        outcome = null;
        var round = RoundIndexOf(cur);
        var next = new School?[cur.Length / 2];
        for (var i = 0; i < next.Length; i++)
        {
            var a = cur[2 * i];
            var b = cur[2 * i + 1];
            if (a is null) { next[i] = b; continue; }   // 不戦勝（記録しない）。
            if (b is null) { next[i] = a; continue; }

            var involvesManager = a.Id == _managerId || b.Id == _managerId;

            if (involvesManager && _playerResolver is not null)
            {
                // 自校戦は詳細シム（Fork 隔離ストリームのみ使用）。
                var mgr = a.Id == _managerId ? a : b;
                var opp = a.Id == _managerId ? b : a;
                var matchDay = MatchDayOf(roundsRemaining, i);
                var mercy = MercyRuleEnabledFor(roundsRemaining);
                // 初戦（再試合回0）は従来と完全一致（同一Fork・同一context）＝非引き分け試合は決定論baseline不変。
                var first = _playerResolver.Resolve(mgr, opp, _rng.Fork(PlayerMatchStream(roundsRemaining, i)),
                    mercy, MatchContextOf(roundsRemaining, matchDay));
                var managerIsAway = first.ManagerIsAway;
                var awaySchool = managerIsAway ? mgr : opp;
                var homeSchool = managerIsAway ? opp : mgr;
                var (decisive, awayWon, replays) = DecideByReplay(awaySchool, homeSchool, attempt =>
                {
                    var g = attempt == 0 ? first.Result
                        : _playerResolver.Resolve(mgr, opp, _rng.Fork(PlayerMatchStream(roundsRemaining, i, attempt)),
                            mercy, MatchContextOf(roundsRemaining, matchDay, attempt)).Result;
                    RecordOutings(g, awaySchool, homeSchool, matchDay);   // 再試合も含め全試合の球数を積む（裏試合と同じ）
                    return g;
                });
                var r = decisive;
                var managerWon = managerIsAway ? awayWon : !awayWon;
                var mgrRuns = managerIsAway ? r.AwayRuns : r.HomeRuns;
                var oppRuns = managerIsAway ? r.HomeRuns : r.AwayRuns;
                var mw = managerWon ? mgr : opp;
                var ml = managerWon ? opp : mgr;
                var mws = Math.Max(mgrRuns, oppRuns);
                var mls = Math.Min(mgrRuns, oppRuns);
                outcome = new PlayerMatchOutcome(
                    managerWon, opp.Name, opp.Tier, mgrRuns, oppRuns, roundName, IsChampion: false,
                    Detail: r, ManagerWasAway: managerIsAway, MercyEnded: r.MercyEnded, TieReplays: replays,
                    OpponentId: opp.Id);
                _matches.Add(new BracketMatch(roundName, roundsRemaining, mw.Name, ml.Name, mw.Id, ml.Id, mws, mls, true, r.MercyEnded));
                RecordCard(round, i, mw.Id == a.Id, mws, mls, r.MercyEnded);
                next[i] = mw;
                continue;
            }

            // 背景カード（フルシム or 集計モデル）。自校が resolver 無しで関与する場合もここ。
            var (winner, loser, winScore, loseScore, mercyEnded) = ResolveBackgroundCard(a, b, roundsRemaining, i);
            _matches.Add(new BracketMatch(
                roundName, roundsRemaining, winner.Name, loser.Name, winner.Id, loser.Id, winScore, loseScore, involvesManager, mercyEnded));
            RecordCard(round, i, winner.Id == a.Id, winScore, loseScore, mercyEnded);

            if (involvesManager)
            {
                var managerWon = winner.Id == _managerId;
                var opponent = managerWon ? loser : winner;
                outcome = new PlayerMatchOutcome(
                    managerWon, opponent.Name, opponent.Tier,
                    managerWon ? winScore : loseScore,
                    managerWon ? loseScore : winScore,
                    roundName, IsChampion: false, MercyEnded: mercyEnded, OpponentId: opponent.Id);
            }

            next[i] = winner;
        }
        _roundEntrants[round + 1] = next;
        if (roundsRemaining == 2) SettleThirdPlaceAfterSemifinal();
        return next;
    }

    /// <summary>
    /// ライブ観戦: 当該ラウンドを「自校カードの直前」まで解決して一時停止し、自校戦のライブ進行体を返す。
    /// どのカードもカード別の Fork で引く（本流は進めない）。自校カードで停止するため、それ以降のカードは Complete で解決する。
    /// </summary>
    private LivePlayerMatch BeginRound(School?[] cur, string roundName, int roundsRemaining)
    {
        var round = RoundIndexOf(cur);
        var next = new School?[cur.Length / 2];
        for (var i = 0; i < next.Length; i++)
        {
            var a = cur[2 * i];
            var b = cur[2 * i + 1];
            if (a is null) { next[i] = b; continue; }
            if (b is null) { next[i] = a; continue; }

            var involvesManager = a.Id == _managerId || b.Id == _managerId;
            if (involvesManager)
            {
                // 自校カード: 詳細は隔離Fork のライブ進行体へ。ここで停止し、Complete で確定する。
                var mgr = a.Id == _managerId ? a : b;
                var opp = a.Id == _managerId ? b : a;
                var matchDay = MatchDayOf(roundsRemaining, i);
                var context = MatchContextOf(roundsRemaining, matchDay);
                var live = _playerResolver!.BeginLive(mgr, opp, _rng.Fork(PlayerMatchStream(roundsRemaining, i)),
                    MercyRuleEnabledFor(roundsRemaining), context);
                var handle = new LivePlayerMatch(live.Progression, live.ManagerIsAway, opp.Name, roundName, opp.Id)
                    { RoundsRemaining = roundsRemaining };
                _pending = new PendingLiveMatch(
                    cur, next, i, mgr, opp, roundName, roundsRemaining, live.ManagerIsAway, handle, matchDay);
                return handle;
            }

            var (winner, loser, winScore, loseScore, mercyEnded) = ResolveBackgroundCard(a, b, roundsRemaining, i);
            _matches.Add(new BracketMatch(roundName, roundsRemaining, winner.Name, loser.Name, winner.Id, loser.Id, winScore, loseScore, false, mercyEnded));
            RecordCard(round, i, winner.Id == a.Id, winScore, loseScore, mercyEnded);
            next[i] = winner;
        }
        throw new InvalidOperationException("このラウンドに自校の試合がありません（不戦勝は AdvanceUntilPlayerMatch で消化済みのはず）。");
    }

    /// <summary>
    /// ライブ観戦: 終局結果から自校カードを確定し、当該ラウンドの残りカード（自校スロット以降）を本流で解決する。
    /// 残りカードもカード別の Fork で引くので、結果は ResolveRound と一致する（本流は不変）。
    /// </summary>
    private PlayerMatchOutcome CompleteRound(GameResult result)
    {
        var p = _pending!;
        _pending = null;

        // 観戦した試合（再試合回0）が延長上限で引き分けなら、別Fork の再試合で決着させる（設計書05 §1.3, issue #253）。
        // 再試合は観戦せず本流で自動解決するため、非観戦（自動消化）の ResolveRound と同一の決着関数・同一 Fork を通す
        // ＝観戦してもしなくても大会展開は不変（決定論契約）。観戦した引き分け試合は結果画面で「再試合」と明示する。
        var awaySchool = p.ManagerIsAway ? p.Mgr : p.Opp;
        var homeSchool = p.ManagerIsAway ? p.Opp : p.Mgr;
        var mercy = MercyRuleEnabledFor(p.RoundsRemaining);
        var (decisive, awayWon, replays) = DecideByReplay(awaySchool, homeSchool, attempt =>
        {
            var g = attempt == 0 ? result
                : _playerResolver!.Resolve(p.Mgr, p.Opp, _rng.Fork(PlayerMatchStream(p.RoundsRemaining, p.Slot, attempt)),
                    mercy, MatchContextOf(p.RoundsRemaining, p.MatchDay, attempt)).Result;
            RecordOutings(g, awaySchool, homeSchool, p.MatchDay);   // 再試合も含め全試合の球数を積む（裏試合と同じ）
            return g;
        });
        var r = decisive;
        var managerWon = p.ManagerIsAway ? awayWon : !awayWon;
        var mgrRuns = p.ManagerIsAway ? r.AwayRuns : r.HomeRuns;
        var oppRuns = p.ManagerIsAway ? r.HomeRuns : r.AwayRuns;
        var winner = managerWon ? p.Mgr : p.Opp;
        var loser = managerWon ? p.Opp : p.Mgr;
        var winScore = Math.Max(mgrRuns, oppRuns);
        var loseScore = Math.Min(mgrRuns, oppRuns);
        var round = RoundIndexOf(p.Cur);
        _matches.Add(new BracketMatch(
            p.RoundName, p.RoundsRemaining, winner.Name, loser.Name, winner.Id, loser.Id, winScore, loseScore, true, r.MercyEnded));
        RecordCard(round, p.Slot, winner.Id == p.Cur[2 * p.Slot]!.Id, winScore, loseScore, r.MercyEnded);
        p.Next[p.Slot] = winner;

        // 自校スロット以降の残りカードを本流で解決（このラウンドの自校戦は1つだけ＝以降は非自校カード）。
        for (var i = p.Slot + 1; i < p.Next.Length; i++)
        {
            var a = p.Cur[2 * i];
            var b = p.Cur[2 * i + 1];
            if (a is null) { p.Next[i] = b; continue; }
            if (b is null) { p.Next[i] = a; continue; }

            var (w, l, ws, ls, mercyEnded) = ResolveBackgroundCard(a, b, p.RoundsRemaining, i);
            _matches.Add(new BracketMatch(p.RoundName, p.RoundsRemaining, w.Name, l.Name, w.Id, l.Id, ws, ls, false, mercyEnded));
            RecordCard(round, i, w.Id == a.Id, ws, ls, mercyEnded);
            p.Next[i] = w;
        }

        _roundEntrants[round + 1] = p.Next;
        _current = p.Next;
        if (p.RoundsRemaining == 2) SettleThirdPlaceAfterSemifinal();
        return new PlayerMatchOutcome(
            managerWon, p.Opp.Name, p.Opp.Tier, mgrRuns, oppRuns, p.RoundName, IsChampion: false,
            Detail: r, ManagerWasAway: p.ManagerIsAway, MercyEnded: r.MercyEnded, TieReplays: replays,
            OpponentId: p.Opp.Id);
    }

    /// <summary>
    /// 裏試合カード（自校非関与）を解決する。フルシム有効なら両校ロスターを <see cref="GameEngine"/> で解いて
    /// 実スコアを返し（＋全国成績へ畳み込み）、無効なら従来の集計モデル（<see cref="AggregateMatch"/>）を使う。
    /// どちらも本流 _rng を消費せず Fork 隔離ストリームのみ使う（決定論・背景試合の独立性）。
    /// </summary>
    private (School Winner, School Loser, int WinScore, int LoseScore, bool MercyEnded) ResolveBackgroundCard(
        School a, School b, int roundsRemaining, int slot)
        => ResolveBackgroundCardCore(a, b, roundsRemaining, MatchDayOf(roundsRemaining, slot), roundsRemaining, slot, null);

    /// <summary>
    /// 裏試合カードの解決本体。<paramref name="contextRounds"/>/<paramref name="matchDay"/> が試合の条件（球場・天気・温存判断）、
    /// <paramref name="streamRounds"/>/<paramref name="streamSlot"/> が Fork ストリームの鍵（カードごとに一意）。
    /// 通常のカードは両者が同じ値＝従来どおり。3位決定戦だけ違う（<see cref="ThirdPlaceStreamRounds"/>）。
    /// </summary>
    private (School Winner, School Loser, int WinScore, int LoseScore, bool MercyEnded) ResolveBackgroundCardCore(
        School a, School b, int contextRounds, int matchDay, int streamRounds, int streamSlot, int? aceRestRounds)
    {
        if (_backgroundResolver is not null)
        {
            // 引き分け再試合（設計書05 §1.3, issue #253）。初戦（attempt 0）は従来と同一 Fork・同一 context ＝
            // 非引き分け試合は決定論baseline不変。延長上限で引き分けたときだけ別Fork の再試合を積む。
            // 各試合（引き分け含む）を全国成績へ畳み込み・台帳へ記録する（再試合＝両試合とも公式試合という現実準拠）。
            var (decisive, awayWon, _) = DecideByReplay(a, b, attempt =>
            {
                var context = MatchContextOf(contextRounds, matchDay, attempt, aceRestRounds);
                var g = _backgroundResolver.Resolve(a, b, _rng.Fork(BackgroundStream(streamRounds, streamSlot, attempt)), context);
                RecordOutings(g, a, b, matchDay);
                _onBackgroundMatch?.Invoke(a.Id, b.Id, g);   // 全国成績への畳み込みは**記録時**（上のコメント参照）。
                var report = new BackgroundGameReport(contextRounds, streamRounds == ThirdPlaceStreamRounds, a, b, g);
                if (_onBackgroundGame is not null) _onBackgroundGame(report);
                else if (_constructing) { lock (_earlyGate) _earlyReports?.Add(report); }
                return g;
            });
            var winner = awayWon ? a : b;
            var loser = awayWon ? b : a;
            return (winner, loser, Math.Max(decisive.AwayRuns, decisive.HomeRuns), Math.Min(decisive.AwayRuns, decisive.HomeRuns), decisive.MercyEnded);
        }
        // 集計モデルも本流を進めず、フルシムと同じカード別の Fork で引く。本流を引くと、自校の試合の前に他校のカードを
        // 解いた分だけ試合 rng がずれ、覗いた天気・球場（PeekNextPlayerMatchRng）と食い違う（issue #2406）。
        var rng = _rng.Fork(BackgroundStream(streamRounds, streamSlot));
        var (w, l, margin) = AggregateMatch.PlayDetailed(a, b, _coeff, rng);
        var (ws, ls) = AggregateScore.Synthesize(margin, rng);
        return (w, l, ws, ls, false);   // 集計モデルはイニングを持たない＝コールドの区別も無い
    }

    // ===== 3位決定戦（issue #1219） =====

    /// <summary>3位決定戦の Fork ストリーム鍵に使う「残りラウンド数」。実在のラウンド（1以上）と衝突しない0。</summary>
    private const int ThirdPlaceStreamRounds = 0;

    /// <summary>3位決定戦の試合日＝決勝と同日（準決勝の後の休養日を挟み、決勝進出校とは別の2校が戦う）。</summary>
    private int ThirdPlaceMatchDay => MatchDayOf(1, 0);

    // 球場・観客・重圧は準決勝相当（2）。この後に試合は無いので温存判断には「残り1」を渡す。
    private TournamentMatchContext ThirdPlaceContext(int attempt = 0)
        => MatchContextOf(2, ThirdPlaceMatchDay, attempt, aceRestRounds: 1);

    /// <summary>準決勝の敗者（確定済みの2校なら2校・不戦勝の枠や未消化なら空）。乱数不使用＝樹形図から導く。</summary>
    private IReadOnlyList<School> SemifinalLosers()
    {
        var round = _totalRounds - 2;
        if (round < 0 || _roundEntrants[round] is not { } entrants) return Array.Empty<School>();
        var losers = new List<School>(2);
        for (var i = 0; i < entrants.Length / 2; i++)
        {
            var a = entrants[2 * i];
            var b = entrants[2 * i + 1];
            if (a is null || b is null) continue;
            if (!_cardResults.TryGetValue((round, i), out var r)) return Array.Empty<School>();
            losers.Add(r.TopWon ? b : a);
        }
        return losers;
    }

    private School? ThirdPlaceOpponent() => SemifinalLosers().FirstOrDefault(s => s.Id != _managerId);

    /// <summary>
    /// 準決勝を消化した直後に呼ぶ。敗者2校が揃えば、自校が居ない一戦は裏試合としてその場で解き、
    /// 自校が居る一戦は自校の次戦として積む（<see cref="_thirdPlacePending"/>）。3位決定戦の無い大会・不戦勝のある準決勝では何もしない。
    /// </summary>
    private void SettleThirdPlaceAfterSemifinal()
    {
        if (!_thirdPlaceMatch) return;
        var losers = SemifinalLosers();
        if (losers.Count != 2) return;
        if (losers.Any(l => l.Id == _managerId)) { _thirdPlacePending = true; return; }

        var (w, l2, ws, ls, mercyEnded) = ResolveBackgroundCardCore(
            losers[0], losers[1], 2, ThirdPlaceMatchDay, ThirdPlaceStreamRounds, 0, aceRestRounds: 1);
        _matches.Add(new BracketMatch(
            BracketMatch.ThirdPlaceRoundName, 2, w.Name, l2.Name, w.Id, l2.Id, ws, ls, false, mercyEnded));
    }

    /// <summary>復元時: 自校が準決勝で負けて3位決定戦が未消化か。<see cref="_matches"/>・<see cref="_cardResults"/> を復元した後に呼ぶ。</summary>
    private bool DeriveThirdPlacePending()
        => _thirdPlaceMatch && PlayerActive && !IsChampion && _current.Length == 2
           && IndexOfManager(_current) < 0
           && !_matches.Any(m => m.IsThirdPlace)
           && SemifinalLosers().Any(s => s.Id == _managerId);

    private (School Mgr, School Opp) ThirdPlaceSides()
    {
        var losers = SemifinalLosers();
        var mgr = losers.First(s => s.Id == _managerId);
        return (mgr, losers.First(s => s.Id != _managerId));
    }

    private PlayerMatchOutcome PlayThirdPlace()
    {
        var (mgr, opp) = ThirdPlaceSides();
        if (_playerResolver is null)
        {
            // 詳細シム無し（集計/裏試合 resolver のみ）: 自校戦も背景カードと同じ解決。
            var (w, l, ws, ls, mercyEnded) = ResolveBackgroundCardCore(
                mgr, opp, 2, ThirdPlaceMatchDay, ThirdPlaceStreamRounds, 0, aceRestRounds: 1);
            _matches.Add(new BracketMatch(BracketMatch.ThirdPlaceRoundName, 2, w.Name, l.Name, w.Id, l.Id, ws, ls, true, mercyEnded));
            EndAfterThirdPlace();
            var won = w.Id == _managerId;
            return new PlayerMatchOutcome(
                won, opp.Name, opp.Tier, won ? ws : ls, won ? ls : ws,
                BracketMatch.ThirdPlaceRoundName, IsChampion: false, MercyEnded: mercyEnded, OpponentId: opp.Id);
        }

        var first = _playerResolver.Resolve(mgr, opp, _rng.Fork(PlayerMatchStream(ThirdPlaceStreamRounds, 0)),
            MercyRuleEnabledFor(2), ThirdPlaceContext());
        return SettleThirdPlace(mgr, opp, first.ManagerIsAway, first.Result);
    }

    private LivePlayerMatch BeginThirdPlace()
    {
        var (mgr, opp) = ThirdPlaceSides();
        var live = _playerResolver!.BeginLive(mgr, opp, _rng.Fork(PlayerMatchStream(ThirdPlaceStreamRounds, 0)),
            MercyRuleEnabledFor(2), ThirdPlaceContext());
        var handle = new LivePlayerMatch(
            live.Progression, live.ManagerIsAway, opp.Name, BracketMatch.ThirdPlaceRoundName, opp.Id)
            { RoundsRemaining = 2 };
        _pending = new PendingLiveMatch(
            _current, Array.Empty<School?>(), 0, mgr, opp, BracketMatch.ThirdPlaceRoundName, 2,
            live.ManagerIsAway, handle, ThirdPlaceMatchDay, ThirdPlace: true);
        return handle;
    }

    /// <summary>
    /// 3位決定戦の終局結果（初戦）から、引き分け再試合を含めて決着させ、試合ログへ積んで自校の大会を終える。
    /// 自動消化（<see cref="PlayThirdPlace"/>）と観戦（<see cref="CompleteNextPlayerMatch"/>）が同じここを通る＝観戦してもしなくても同じ展開。
    /// </summary>
    private PlayerMatchOutcome SettleThirdPlace(School mgr, School opp, bool managerIsAway, GameResult firstResult)
    {
        var awaySchool = managerIsAway ? mgr : opp;
        var homeSchool = managerIsAway ? opp : mgr;
        var mercy = MercyRuleEnabledFor(2);
        var matchDay = ThirdPlaceMatchDay;
        var (r, awayWon, replays) = DecideByReplay(awaySchool, homeSchool, attempt =>
        {
            var g = attempt == 0 ? firstResult
                : _playerResolver!.Resolve(mgr, opp, _rng.Fork(PlayerMatchStream(ThirdPlaceStreamRounds, 0, attempt)),
                    mercy, ThirdPlaceContext(attempt)).Result;
            RecordOutings(g, awaySchool, homeSchool, matchDay);
            return g;
        });
        var managerWon = managerIsAway ? awayWon : !awayWon;
        var mgrRuns = managerIsAway ? r.AwayRuns : r.HomeRuns;
        var oppRuns = managerIsAway ? r.HomeRuns : r.AwayRuns;
        var winner = managerWon ? mgr : opp;
        var loser = managerWon ? opp : mgr;
        _matches.Add(new BracketMatch(
            BracketMatch.ThirdPlaceRoundName, 2, winner.Name, loser.Name, winner.Id, loser.Id,
            Math.Max(mgrRuns, oppRuns), Math.Min(mgrRuns, oppRuns), true, r.MercyEnded));
        EndAfterThirdPlace();
        return new PlayerMatchOutcome(
            managerWon, opp.Name, opp.Tier, mgrRuns, oppRuns, BracketMatch.ThirdPlaceRoundName, IsChampion: false,
            Detail: r, ManagerWasAway: managerIsAway, MercyEnded: r.MercyEnded, TieReplays: replays,
            OpponentId: opp.Id);
    }

    /// <summary>3位決定戦を終えた自校の大会の幕引き。決勝（裏試合）は <see cref="StepBracketResolution"/> で刻む。</summary>
    private void EndAfterThirdPlace()
    {
        _thirdPlacePending = false;
        PlayerActive = false;
        _nextOpponent = null;
    }

    /// <summary>
    /// 試合結果から両軍投手の球数を大会台帳（#41）へ記録する（エース温存判断, issue #42 の消耗入力）。
    /// 自校投手は SourceId、相手校生成投手は (校ID, 背番号) をキーにする（<see cref="PitcherLedgerKey"/>）。
    /// </summary>
    private void RecordOutings(GameResult r, School awaySchool, School homeSchool, int matchDay)
        => _pitchLedger.RecordGame(r, awaySchool.Id, homeSchool.Id, matchDay, _managerId);

    /// <summary>
    /// 引き分け再試合の共通決着関数（設計書05 §1.3, issue #253）。自校戦（自動消化 <see cref="ResolveRound"/>／
    /// 観戦 <see cref="CompleteRound"/>）と裏試合（<see cref="ResolveBackgroundCard"/>）はすべてここを通る（経路一致）。
    /// <paramref name="playGame"/>(attempt) で1試合を得、延長上限で引き分け（<see cref="GameResult.Tied"/>）なら
    /// 別Fork の再試合を最大 <see cref="MaxTieReplays"/> 回まで繰り返す。全再試合でも引き分けなら規定
    /// （安打数→強さ→Id）で強制決着し、有限終了を保証する（安全弁。4試合連続15回引き分けは無視できる確率）。
    /// 各再試合は attempt を変えた別 Fork ＝決定論。<paramref name="away"/>/<paramref name="home"/> は
    /// GameResult の先攻/後攻に対応する School（規定決着の強さ・Id 比較に使う）。
    /// 戻り値: Decisive＝決着した（最後の）試合、AwayWon＝先攻が勝ったか、Replays＝行った再試合数（0＝初戦決着）。
    /// </summary>
    internal static (GameResult Decisive, bool AwayWon, int Replays) DecideByReplay(
        School away, School home, Func<int, GameResult> playGame)
    {
        var r = playGame(0);
        var replays = 0;
        while (r.Tied && replays < MaxTieReplays)
            r = playGame(++replays);
        var awayWon = r.AwayRuns > r.HomeRuns
            || (r.AwayRuns == r.HomeRuns && (r.AwayHits > r.HomeHits
                || (r.AwayHits == r.HomeHits && (away.Strength > home.Strength
                    || (away.Strength >= home.Strength && away.Id < home.Id)))));
        return (r, awayWon, replays);
    }

    /// <summary>
    /// 裏試合フルシム用 Fork ストリームID（ラウンド×スロット×再試合回で一意・決定論）。自校戦とも本流とも別系列。
    /// <paramref name="attempt"/>（引き分け再試合回, issue #253）は上位ビットへ載せる＝ attempt=0 は従来のIDと完全一致。
    /// </summary>
    private static ulong BackgroundStream(int roundsRemaining, int slot, int attempt = 0)
        => TournamentForkKeys.CardStream(TournamentForkKeys.KnockoutBackground, roundsRemaining, slot, attempt);

    /// <summary>
    /// 自校戦の詳細シム用 Fork ストリームID（ラウンド×スロット×再試合回で一意・決定論）。本流とは別系列。
    /// <paramref name="attempt"/>（引き分け再試合回, issue #253）は上位ビットへ載せる＝ attempt=0 は従来のIDと完全一致。
    /// </summary>
    private static ulong PlayerMatchStream(int roundsRemaining, int slot, int attempt = 0)
        => TournamentForkKeys.CardStream(TournamentForkKeys.KnockoutPlayer, roundsRemaining, slot, attempt);

    private int IndexOfManager(School?[] cur)
    {
        for (var i = 0; i < cur.Length; i++)
            if (cur[i]?.Id == _managerId) return i;
        return -1;
    }

    /// <summary>
    /// コールドゲーム（マーシールール）の有無（設計書05 §1.3, OPEN-QUESTIONS Q18）。
    /// 甲子園本大会（<see cref="_isNationalTournament"/>）＋地方大会の決勝（roundsRemaining==1）はOFF、
    /// それ以外の地方大会はON。
    /// </summary>
    private bool MercyRuleEnabledFor(int roundsRemaining)
        => TournamentMercyRule.AppliesTo(roundsRemaining, _isNationalTournament, _qualifierPlayoff);

    /// <summary>出場校決定戦のラウンド名（決勝と書かない。issue #3000）。</summary>
    public const string QualifierPlayoffRoundName = "出場校決定戦";

    private string RoundNameFor(int roundsRemaining) => roundsRemaining switch
    {
        1 => _qualifierPlayoff ? QualifierPlayoffRoundName : "決勝",
        2 => "準決勝",
        3 => "準々決勝",
        _ => (_totalRounds - roundsRemaining + 1) + "回戦",
    };
}
