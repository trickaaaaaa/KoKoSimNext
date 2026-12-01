using KokoSim.Engine.Season;

namespace KokoSim.Engine.Stats;

/// <summary>
/// 「この秋の成績」（秋の地区予選〜県大会〜地区大会〜明治神宮大会を通算するスコープ・issue #1849）の
/// 区切りを決める<b>唯一の場所</b>。自校側（<see cref="PlayerStatStore"/>）と他校側（<see cref="NationTournamentStats"/>）が
/// 大会の開幕のたびに同じ関数を引くので、どちらかだけ秋の区切りがずれることはない。
///
/// <para>「今大会」の帳簿（大会ごとに0へ戻る）とは別に、秋だけ通算の帳簿を持つ。「今大会」は大会別アーカイブ
/// （<see cref="PlayerStatStore.ArchiveCurrentTournament"/>）・練習の成績タブ・先発の目安が大会単位の意味で読むため、
/// 消さずに延ばすと意味が変わる。</para>
///
/// <para>区切りは年度（<c>YearIndex</c>）で見る。秋の大会（地区予選・県大会・地区大会・神宮）は同じ年度の中に収まり、
/// 次の年度の秋の最初の大会で年度が替わる。地区予選が無い県は県大会が、自校が地区予選で敗れた年は地区大会が
/// 「秋の最初の対話大会」になるので、種別でなく年度で見るほうが取りこぼさない。</para>
/// </summary>
public static class AutumnStatsScope
{
    /// <summary>「この秋」に数える大会か（地区予選・県大会・地区大会・神宮大会）。春の県大会・地区大会は数えない。</summary>
    public static bool IsAutumn(TournamentKind kind)
        => kind is TournamentKind.AutumnDistrict or TournamentKind.Autumn
            or TournamentKind.Regional or TournamentKind.Jingu;

    /// <summary>
    /// 大会の開幕で「この秋」の帳簿を0へ戻すか。秋以外の大会の開幕では常に戻す（夏・春の大会に前の秋を持ち越さない）。
    /// 秋の大会は、帳簿が今の秋のもの（<paramref name="activeYearIndex"/> が <paramref name="yearIndex"/> と同じ）なら消さない。
    /// </summary>
    public static bool ClearsOnStart(TournamentKind kind, int activeYearIndex, int yearIndex)
        => !IsAutumn(kind) || activeYearIndex != yearIndex;

    /// <summary>大会の開幕の後に、帳簿が持つ秋の年度（0＝いま秋ではない＝積まない）。</summary>
    public static int ActiveYearAfterStart(TournamentKind kind, int yearIndex)
        => IsAutumn(kind) ? yearIndex : 0;
}
