using KokoSim.Engine.Core;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 大会1試合の記録。UI/大会プレビュー・センバツ選考の道のり再シムが参照する。
/// RoundsRemaining は knockout の深さ（決勝=1・準決勝=2…浅いほど大）。
/// 試合の球場は記録に持たない（球場は <c>RegionalStadiumTier</c>／<c>BackgroundMatchResolver</c> が決める・設計書13 §6.4）。
/// </summary>
public sealed record TournamentMatchRecord(
    string Stage,
    int RoundsRemaining,
    School Winner,
    School Loser,
    int Margin);

/// <summary>
/// 試合ごとの記録を集めるシンク。大会エンジンに任意で注入する（recorder=null なら記録なし）。
/// 乱数は引かない＝本編の乱数列に影響しない。
/// </summary>
public sealed class TournamentRecorder
{
    private readonly List<TournamentMatchRecord> _records = new();

    /// <summary>現在処理中のステージ名（記録に添える）。</summary>
    public string CurrentStage { get; set; } = "";

    public IReadOnlyList<TournamentMatchRecord> Records => _records;

    public void Record(int roundsRemaining, School winner, School loser, int margin)
        => _records.Add(new TournamentMatchRecord(CurrentStage, roundsRemaining, winner, loser, margin));

    /// <summary>bracket の残チーム数から決勝までのラウンド数を返す（2→1, 4→2, 8→3…）。</summary>
    public static int RoundsRemaining(int teamsInBracket)
    {
        var rounds = 0;
        var n = teamsInBracket;
        while (n > 1) { n >>= 1; rounds++; }
        return rounds;
    }
}
