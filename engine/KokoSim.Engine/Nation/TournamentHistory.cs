using System.Collections.Generic;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Nation;

/// <summary>
/// 歴代大会結果の1行（issue #600・設計書06 §3.9）。
///
/// <para><b>年は年度（YearIndex・1始まり）で持つ</b>。暦年の文字列化は Unity 側の <c>SeasonClock</c> の
/// 担当で、engine には暦の起点（2026年）を持ち込まない（不変条件#3）。
/// <see cref="SchoolRecord"/> の <c>LastSummerYear</c> 等は<b>暦年</b>で別の尺度（issue #1218）＝混ぜないこと。</para>
///
/// <para><see cref="ReachedRoundName"/> は自校が<b>最後に戦ったカードのラウンド名</b>（"3回戦"/"決勝"…）。
/// 優勝でも決勝敗退でも "決勝" が入るので、表示文言は <see cref="TournamentResultLabel"/> が
/// <see cref="ManagerIsChampion"/> と併せて決める。自校が1試合も関与しなかった大会は空文字。</para>
///
/// <para><see cref="PrefectureId"/> は<b>この大会の当時の自校の本拠県</b>（issue #1112）。転任で県を
/// 跨ぐと「いまの本拠県」では過去の大会名が書き換わってしまうため、行ごとに当時の県を焼いておく。
/// -1＝不明（<see cref="UnknownPrefecture"/>・issue #1112 より前のセーブ。表示側は「いまの本拠県」へフォールバックする）。
/// 県Idは JIS 順の 0..46 で <b>0 は北海道</b>＝不明には使えない（issue #2928）。</para>
/// </summary>
public sealed record TournamentHistoryEntry(
    int Year,
    TournamentKind Kind,
    string ReachedRoundName,
    bool ManagerIsChampion,
    int ChampionId,
    string ChampionName,
    int PrefectureId = TournamentHistoryEntry.UnknownPrefecture)
{
    /// <summary>県が不明（当時の県を焼く前の行）。0 は北海道なので別の値で表す。</summary>
    public const int UnknownPrefecture = -1;
}

/// <summary>歴代大会の大会名に出す県の決め方（issue #2928）。</summary>
public static class TournamentHistoryPrefecture
{
    /// <summary>
    /// 行の県Id。焼いてあればそれ（0＝北海道を含む）。不明（-1）は今の県。
    /// 転任歴が無い進行（<paramref name="hasTransferred"/>＝false）では、旧セーブを一度読み直して
    /// 不明の行へ 0 が書かれたものも今の県で読む（県を跨いでいないので取り違えない）。
    /// </summary>
    public static int Resolve(TournamentHistoryEntry e, bool hasTransferred, int currentPrefectureId)
    {
        if (e.PrefectureId < 0) return currentPrefectureId;
        if (e.PrefectureId == 0 && !hasTransferred) return currentPrefectureId;
        return e.PrefectureId;
    }
}

/// <summary>
/// 歴代大会結果の「成績」表示文言を組み立てる純関数（issue #600）。UI側で文字列を組み立てない
/// （<see cref="AppearanceLabel"/> と同じ役割）。
/// </summary>
public static class TournamentResultLabel
{
    public static string For(TournamentHistoryEntry e) => For(e.ReachedRoundName, e.ManagerIsChampion);

    public static string For(string reachedRoundName, bool isChampion)
    {
        if (isChampion) return "優勝";
        if (string.IsNullOrEmpty(reachedRoundName)) return "不参加";
        // 決勝まで行って優勝していない＝準優勝。それ以外は「そのラウンドで敗退」。
        return reachedRoundName == "決勝" ? "準優勝" : reachedRoundName + "敗退";
    }
}

/// <summary>
/// 自校の歴代大会結果を年度順に積む台帳（issue #600・設計書06 §3.9）。
///
/// <para><see cref="SchoolRecordBook"/> が<b>累計へ畳んで年度を捨てる</b>のに対し、こちらは
/// 「2027年 夏 は3回戦敗退」という年度ごとの1行を残す＝記録タブの「歴代大会結果」の源。
/// 乱数を消費しない（不変条件#2・統計帯は不変）。</para>
///
/// <para>主語は<b>自校だけ</b>（issue #600 確定事項2）。全国4000校ぶんの年度別履歴は持たない。</para>
/// </summary>
public sealed class TournamentHistory
{
    private readonly List<TournamentHistoryEntry> _entries = new();

    /// <summary>積んだ順（＝古い順）。新しい順に見せるかは表示側の判断。</summary>
    public IReadOnlyList<TournamentHistoryEntry> Entries => _entries;

    public int Count => _entries.Count;

    public void Add(TournamentHistoryEntry entry) => _entries.Add(entry);

    /// <summary>セーブ復元専用（<see cref="Saves.TournamentHistorySaves"/> だけが使う）。全消去。</summary>
    public void Clear() => _entries.Clear();

    /// <summary>
    /// 大会1回ぶんのブラケット全試合から1行を作って積む（大会終了時に1回だけ呼ぶ）。
    ///
    /// <para>優勝校は<b>呼び出し側が渡す</b>＝<see cref="SchoolRecordBook.FoldTournament"/> が既に
    /// 走査している決勝（RoundsRemaining==1）の勝者を使い回す（同じ走査を2箇所に書かない）。</para>
    /// </summary>
    public TournamentHistoryEntry Fold(
        IReadOnlyList<BracketMatch> matches, TournamentKind kind, int year,
        int managerSchoolId, TournamentChampion? champion,
        int prefectureId = TournamentHistoryEntry.UnknownPrefecture)
    {
        // 自校が関与した最後のカードのラウンド名＝到達ラウンド。ブラケットは進行順に積まれる。
        var reached = "";
        // 3位決定戦（issue #1219）は準決勝敗退の後の一戦＝到達ラウンドは準決勝のまま（「3位決定戦敗退」と書かない）。
        foreach (var m in matches)
            if (m.ManagerInvolved && !m.IsThirdPlace) reached = m.RoundName;

        var isChampion = champion is { } c && c.Id == managerSchoolId;
        var entry = new TournamentHistoryEntry(
            year, kind, reached, isChampion,
            champion?.Id ?? 0, champion?.Name ?? "", prefectureId);
        _entries.Add(entry);
        return entry;
    }
}
