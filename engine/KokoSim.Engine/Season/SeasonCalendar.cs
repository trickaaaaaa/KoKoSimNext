using System;
namespace KokoSim.Engine.Season;

/// <summary>
/// 大会種別（夏の地方大会 / 秋季県大会 / 夏の甲子園 / 秋季地区大会 / 明治神宮大会 / 春のセンバツ）。
/// 大会モードの開始判定に使う（設計書05 §1.1／§1.5b）。
///
/// <para><b>値は末尾にだけ足す</b>。セーブ（<see cref="Saves.TournamentSaveState.Kind"/>）へ int で
/// 直列化されるので、途中に挿すと既存セーブの大会種別が別物になる。</para>
///
/// <para><see cref="SummerKoshien"/> は<b>週で始まらない</b>＝<see cref="SeasonCalendar.TournamentStartingAt"/> は
/// 決して返さない。前段の大会の後始末から直接つなぐ（設計書05 §1.1a）。3年引退
/// （<see cref="SeasonCalendar.SummerRetireWeek"/>+1）・夏合宿（第18週）等との衝突を避けるため。
/// <see cref="Regional"/>・<see cref="Jingu"/> も <c>TournamentStartingAt</c> は返さないが、開幕月日が入る
/// 暦週（<see cref="TournamentDate.OpeningWeek"/>）で開幕する（設計書05 §1.5b）。</para>
///
/// <para><see cref="SenbatsuKoshien"/> だけは例外で、暦の週に固定した2段階（issue #1864）で始まる＝
/// 選考発表週（<see cref="SeasonCalendar.SenbatsuAnnounceWeek"/>）は32校を読み上げるだけで大会モードへは
/// 入らず、開幕日（既定3月19日・<see cref="TournamentDate.OpeningWeek"/>）が入る
/// 暦週で実際に開幕する。神宮大会（11月頃）とセンバツ本戦（3月）の間に現実で数ヶ月の実プレイ週
/// （冬合宿・新入生確定）が挟まるため、選考発表週と開幕週の2段階に分けている。</para>
/// </summary>
public enum TournamentKind
{
    Summer,
    Autumn,
    /// <summary>夏の甲子園（49代表の全国大会）。夏の県大会の優勝で出場が決まる。</summary>
    SummerKoshien,
    /// <summary>秋季地区大会（関東大会・九州大会等10地区）。秋季県大会の順位が出場枠内なら出場する。</summary>
    Regional,
    /// <summary>明治神宮大会（高校の部）。地区大会の優勝校10校によるトーナメント。</summary>
    Jingu,
    /// <summary>春のセンバツ本戦（32代表校の全国大会）。地区大会の順位＋神宮枠で出場が決まる。</summary>
    SenbatsuKoshien,
    /// <summary>
    /// 秋季地区予選（神奈川7地区・兵庫5地区・愛知5地区・北海道10支部等、地理固定割の県だけ）。
    /// 地区代表が <see cref="Autumn"/>（秋季県大会）へ進む。地区データを持たない県はこの種別を経由せず
    /// 直接 <see cref="Autumn"/> から始まる（design-05 §1.5, issue autumn-district-tournament-not-wired）。
    /// </summary>
    AutumnDistrict,
    /// <summary>春季県大会（4月・県単位のトーナメント）。暦の週 <see cref="SeasonCalendar.SpringTournamentStartWeek"/> に開幕する想定（設計書05 春季大会計画 §1）。</summary>
    Spring,
    /// <summary>春季地区大会（関東大会等10地区）。<see cref="Spring"/> の後始末で出場校を決め、開幕日が入る週に始まる（間隔が無ければすぐ続けて始まる）。暦の週は持たない。</summary>
    SpringRegional,
    /// <summary>
    /// 春季地区予選（地区予選のある県だけ・issue #1819）。春季県大会の開幕週に始まり、地区代表が <see cref="Spring"/>
    /// （春季県大会）へ進む。前年秋の県大会の上位校は予選を免除されて春季県大会から出る。値は末尾に足す（セーブの数値を保つ）。
    /// </summary>
    SpringDistrict,
}

/// <summary>
/// 年間カレンダー（設計書03 §2）。1年=50週、4月始まり。週→半期・合宿・引退時期を対応づける。
/// </summary>
public sealed record SeasonCalendar
{
    public int WeeksPerYear { get; init; } = 50;

    /// <summary>前半（4〜9月）と後半（10〜3月）の境界週。</summary>
    public int SecondHalfStartWeek { get; init; } = 25;

    /// <summary>3年生が夏で引退する週（7月末 ≒ 第17週）。以降は練習しない。</summary>
    public int SummerRetireWeek { get; init; } = 17;

    /// <summary>夏合宿の週（8月, 新チーム結成直後）。</summary>
    public int SummerCampWeek { get; init; } = 18;
    /// <summary>冬合宿の週（12月末〜1月）。</summary>
    public int WinterCampWeek { get; init; } = 38;

    /// <summary>春季県大会が開幕する週（4月3週目 ≒ 第2週。週0は入学・仮入部の週なので1週間置く。春季大会計画 §1）。
    /// 自校は参加を辞退できる（<see cref="SpringEntryAskWeek"/> の会話で選ぶ。辞退した年は <see cref="TournamentStartingAt"/> が null を返す）。
    /// 地区大会（<see cref="TournamentKind.SpringRegional"/>）は暦の週を持たず、県大会の後始末で出場校を確定し、
    /// 開幕日（<c>spring_regional_open_month/day</c>）が入る週まで控えてから入る（issue #2300）。</summary>
    public int SpringTournamentStartWeek { get; init; } = 2;

    /// <summary>マネージャーが春季大会に出るかを聞く週（開幕の1週前。data/events.yaml の spring_entry の calendar_week と一致させる）。</summary>
    public int SpringEntryAskWeek => SpringTournamentStartWeek - 1;

    /// <summary>夏の地方大会が開幕する週（7月1週目 ≒ 第13週。現実の夏の地方予選は7月上旬開幕。設計書05 §1.1 / OPEN-QUESTIONS Q23）。
    /// 大会は「大会モード」1週ターン内で抽象日を一気消化するため、開幕週はトーナメント内部日程(MatchDay)には影響しない
    /// ＝この定数変更は帯/決定論baselineに無影響（暦表示と引退week17までの余裕にのみ効く）。</summary>
    public int SummerTournamentStartWeek { get; init; } = 13;
    /// <summary>秋季県大会が開幕する週（9月, 新チームの初公式戦 ≒ 第23週。設計書05 §1.1）。</summary>
    public int AutumnTournamentStartWeek { get; init; } = 23;

    /// <summary>ドラフト指名の週（10月最終週 ≒ 第28週。3年生は夏に引退済みだが卒業までロスターに残る。設計書20 §4）。
    /// 表示・スケジュールのアンカーのみ＝指名は独立Fork乱数の表示専用処理で、帯/決定論baselineに無影響。</summary>
    public int DraftWeek { get; init; } = 28;

    /// <summary>
    /// 入部予定者が確定する週（3月1週目 ≒ 第46週。設計書04 §2.1・issue #587）。ここで来年度の新入生が
    /// 決まり、4月の年度替わり（週0）で仮入部する。年度の総括（監督メタの年次更新）も同じ週に置く
    /// ＝その年度の夏・秋の結果が新入生の質へ効く順序を保つため（4月に総括すると1年遅れる）。
    /// </summary>
    public int ProspectConfirmWeek { get; init; } = 46;

    /// <summary>
    /// 中学生リストが出る週（秋の大会の直後 ≒ 第24週。設計書04 §2.2・issue #588）。
    /// ここから <see cref="ProspectConfirmWeek"/> の前週までが「秋〜冬の訪問期間」で、
    /// 成否は入部予定者と同じ3月の確定週に決まる。
    /// </summary>
    public int RecruitListWeek { get; init; } = 24;

    /// <summary>
    /// センバツ選考発表の週（2月1週目 ＝ 第42週。ドラフトを10月4週目に固定した（<see cref="DraftWeek"/>）のと同じく
    /// 暦の週に固定する。issue #1732・設計書05 §1.5b）。32校は地区大会・明治神宮大会が終わった時点で既に
    /// 確定済み＝この週は保存済みの結果を読み上げるノベルを1本出すだけで、乱数もロジックも新たに引かない。
    /// </summary>
    public int SenbatsuAnnounceWeek { get; init; } = 42;

    /// <summary>
    /// AI校の節目成長・冬明けノードの週（冬合宿（<see cref="WinterCampWeek"/>=38）の直後 ≒ 第39週。
    /// 設計書05 §2.3・issue #843）。年間成長予算（<see cref="Nation.Roster.AiPlayer.PendingBudget"/>）の
    /// 残り全額をここで使い切る＝4月の年度替わりより前に、前の夏の節目で翌夏に向けて積んだ成長を完了させる（issue #1058）
    /// （選考発表週 <see cref="SenbatsuAnnounceWeek"/>＝第42週とは別の週。地区大会成績の打ち直し背景
    /// （SenbatsuQualifierStatsSim・神宮大会の終わりで起動）と同じロスターを読み書きするため、**無関係ではない**＝
    /// Shell 側（GameClock.EnterWeek）が背景の完了を待ってから当ノードを書くことで衝突を避ける。issue #1226。
    /// 選考発表を第42週へ動かしても、成長は冬合宿の直後（第39週）のまま動かさない。issue #1732）。
    /// </summary>
    public int WinterGrowthNodeWeek { get; init; } = 39;

    public bool IsFirstHalf(int week) => week < SecondHalfStartWeek;

    /// <summary>その週が入部予定者の確定週か（設計書04 §2.1）。</summary>
    public bool IsProspectConfirmWeek(int week) => week == ProspectConfirmWeek;

    /// <summary>その週に中学生リストが出るか（設計書04 §2.2）。</summary>
    public bool IsRecruitListWeek(int week) => week == RecruitListWeek;

    /// <summary>その週に訪問できるか（リストが出てから確定週の前まで）。</summary>
    public bool IsRecruitingSeason(int week) => week >= RecruitListWeek && week < ProspectConfirmWeek;

    /// <summary>その週がドラフト指名週か（設計書20 §4）。週送りループの指名フック判定に使う。</summary>
    public bool IsDraftWeek(int week) => week == DraftWeek;

    /// <summary>その週がセンバツ選考発表週か（設計書05 §1.5b）。週送りループの発表フック判定に使う。</summary>
    public bool IsSenbatsuAnnounceWeek(int week) => week == SenbatsuAnnounceWeek;

    /// <summary>その週がAI校節目成長の冬明けノードか（設計書05 §2.3・issue #843）。</summary>
    public bool IsWinterGrowthNodeWeek(int week) => week == WinterGrowthNodeWeek;

    /// <summary>
    /// その週から見た「次の公式戦」と開幕までの残り週（issue #582）。トップバーのカウントダウンの単一ソース。
    /// 開幕週ちょうどは残り0＝開催中。年をまたぐ折り返し（秋の後→翌年の春）もここで畳む。
    ///
    /// 「夏までの残り週」を素朴に引き算すると夏の後がずっと負（＝開催中の表示）になり、
    /// 第14〜49週が1年の大半にわたって「開催中」と出る。次の大会が何かを決めてから引くこと。
    /// </summary>
    public (TournamentKind Kind, int WeeksLeft) NextTournament(int week)
        => NextTournament(week, springDeclined: false);

    /// <summary>
    /// <see cref="NextTournament(int)"/> に「自校が今年の春季大会を辞退したか」を加えた版。辞退した年は春を数えず夏へ進む。
    /// </summary>
    public (TournamentKind Kind, int WeeksLeft) NextTournament(int week, bool springDeclined)
    {
        if (!springDeclined && week <= SpringTournamentStartWeek)
            return (TournamentKind.Spring, SpringTournamentStartWeek - week);
        if (week <= SummerTournamentStartWeek) return (TournamentKind.Summer, SummerTournamentStartWeek - week);
        if (week <= AutumnTournamentStartWeek) return (TournamentKind.Autumn, AutumnTournamentStartWeek - week);
        // 秋の後は翌年の春まで（今年の残り週＋来年の開幕週）。来年の参加はまだ聞いていないので辞退は見ない。
        return (TournamentKind.Spring, WeeksPerYear - week + SpringTournamentStartWeek);
    }

    /// <summary>
    /// <see cref="NextTournament(int)"/> に「自校の出場が決まっていてまだ開幕していない大会」を加味した版
    /// （センバツ・地区大会・神宮大会）。秋の県大会の後〜センバツ選考発表週までが対象で、
    /// 出場が決まっていなければ従来どおり夏・秋の県大会を数える。
    ///
    /// <para>センバツは<b>選考発表週</b>（<see cref="SenbatsuAnnounceWeek"/>）までの残り週を数える＝
    /// 数えているのは開幕でなく発表。渡す側は「選ばれたか」でなく「候補か」で決めること
    /// （当落を表示から読ませない・issue #1863）。</para>
    ///
    /// <para>地区大会・神宮大会は暦の週を持たず、この関数は開幕待ちを知らない。
    /// 決まっていれば残り0＝開催中として返す。開幕まで待っている間の残り週は GameClock 側が数える（issue #1847）。</para>
    /// </summary>
    public (TournamentKind Kind, int WeeksLeft) NextTournament(
        int week, IReadOnlyCollection<TournamentKind>? entered, bool springDeclined = false)
    {
        if (entered != null && week > AutumnTournamentStartWeek && week <= SenbatsuAnnounceWeek)
        {
            if (entered.Contains(TournamentKind.Regional)) return (TournamentKind.Regional, 0);
            if (entered.Contains(TournamentKind.Jingu)) return (TournamentKind.Jingu, 0);
            if (entered.Contains(TournamentKind.SenbatsuKoshien))
                return (TournamentKind.SenbatsuKoshien, SenbatsuAnnounceWeek - week);
        }
        return NextTournament(week, springDeclined);
    }

    /// <summary>
    /// その週に開幕する大会があれば種別を返す（なければ null）。大会モードへの遷移判定に使う。
    ///
    /// <para><b><see cref="TournamentKind.SummerKoshien"/> は決して返さない。</b> 甲子園は暦の週でなく
    /// 夏の県大会の後始末から直接つなぐ（設計書05 §1.1a）＝ここへ足すと3年引退・夏合宿の週と衝突する。</para>
    ///
    /// <para>春季県大会（<see cref="TournamentKind.Spring"/>）は <paramref name="springDeclined"/> が true の年（自校が辞退した年）は返さない。</para>
    /// </summary>
    public TournamentKind? TournamentStartingAt(int week, bool springDeclined = false)
    {
        if (week == SpringTournamentStartWeek && !springDeclined) return TournamentKind.Spring;
        if (week == SummerTournamentStartWeek) return TournamentKind.Summer;
        if (week == AutumnTournamentStartWeek) return TournamentKind.Autumn;
        return null;
    }

    // 週(0基点)→暦の対応（4月始まり・50週）。前半(4〜9月)=週0-24／後半(10〜3月)=週25-49。
    // 3年引退(第17週=7月末)・夏合宿(第18週=8月)・冬合宿(第38週=1月)のアンカーに整合するよう
    // 月ごとの週数を配分（合計50週。設計書03 §2）。※月配分はDateOf表示専用で、成長段階/合宿/引退の
    // 判定は週インデックスを直接使うため影響しない。
    private static readonly int[] MonthOrder    = { 4, 5, 6, 7, 8, 9, 10, 11, 12, 1, 2, 3 };
    private static readonly int[] WeeksPerMonth = { 4, 5, 4, 5, 4, 3,  4,  4,  5, 4, 4, 4 };

    /// <summary>
    /// その週の暦日付を返す。month=暦月(1〜12)、weekOfMonth=月内の週(1〜)、
    /// yearOffset=シーズン開始年からの暦年オフセット(1〜3月は+1、4〜12月は0)。
    /// </summary>
    public (int Month, int WeekOfMonth, int YearOffset) DateOf(int week)
    {
        week = ((week % WeeksPerYear) + WeeksPerYear) % WeeksPerYear;   // 0..49 に正規化
        var acc = 0;
        for (var i = 0; i < MonthOrder.Length; i++)
        {
            if (week < acc + WeeksPerMonth[i])
            {
                var month = MonthOrder[i];
                return (month, week - acc + 1, month <= 3 ? 1 : 0);
            }
            acc += WeeksPerMonth[i];
        }
        return (3, WeeksPerMonth[^1], 1);   // 到達しない（保険）
    }

    /// <summary>
    /// 実月日(月, 日)が入る週インデックス(0〜49)。月内の週は「(日−1)/7」番目で、その月の配分週数を超えたら
    /// 最後の週に丸める（9月は3週配分＝30日でも3週目）。<see cref="DateOf"/> の逆引きで、
    /// 大会の最終日の実月日から「時計がどの週まで進めば日付より前に見えないか」を出すのに使う（issue #1548）。
    /// </summary>
    public int WeekOf(int month, int day)
    {
        var acc = 0;
        for (var i = 0; i < MonthOrder.Length; i++)
        {
            if (MonthOrder[i] == month)
                return acc + Math.Min(Math.Max(0, (day - 1) / 7), WeeksPerMonth[i] - 1);
            acc += WeeksPerMonth[i];
        }
        return WeeksPerYear - 1;   // 範囲外の月は年末へ（保険）
    }

    /// <summary>学年と週から成長段階インデックス(0〜4)を返す（設計書02 §5.2）。</summary>
    public int StageIndex(int grade, int week)
    {
        if (grade >= 3) return 4;              // 3年(4〜7月)
        var half = IsFirstHalf(week) ? 0 : 1;  // 前半/後半
        return (grade - 1) * 2 + half;         // 1年前半0,後半1 / 2年前半2,後半3
    }

    /// <summary>合宿の期間[週]（夏冬とも1週）。マネージャーの「合宿をしますか？」の説明に出す。</summary>
    public const int CampWeeks = 1;

    /// <summary>
    /// その週の合宿倍率（合宿でなければ1.0）。<paramref name="skips"/> で見送った合宿の週は1.0
    /// （既定＝どちらも行う＝従来どおり。AI校・シムはこの既定のまま）。
    /// </summary>
    public double CampMultiplier(int week, TrainingCoefficients c, CampSkips skips = default)
    {
        if (week == SummerCampWeek) return skips.Summer ? 1.0 : c.SummerCampMult;
        if (week == WinterCampWeek) return skips.Winter ? 1.0 : c.WinterCampMult;
        return 1.0;
    }

    /// <summary>3年生がこの週に練習可能か（夏で引退後は不可）。</summary>
    public bool CanTrain(int grade, int week) => grade < 3 || week <= SummerRetireWeek;
}
