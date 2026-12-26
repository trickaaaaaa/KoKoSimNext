using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Replay;

/// <summary>
/// どの試合の再生データを残すか・いつまで残すか（issue #1580・オーナー判断 2026-11-28）。
/// 範囲は「自校の全試合＋自県の上位ティア校の試合＋甲子園の全試合」。保持は OPEN-QUESTIONS Q15 未決3＝
/// 自校の公式戦は全履歴・自校の練習試合は今年度だけ・他校同士は直近2年（issue #2493・オーナー判断 2026-12-23）。
/// エンジンが変わって再生できなくなった記録は、誰の試合でも残さない。
/// </summary>
public static class MatchReplayPolicy
{
    /// <summary>
    /// 「自県の上位ティア校」とみなす最低のティア（これ以上＝チーム力70以上）。生成直後の全国で県あたり平均3.7校
    /// （A以上だと平均1.0校で、47県中19県は該当校なし＝「同県の強豪」が成り立たない）。
    /// </summary>
    public const Tier PrefectureTopMinTier = Tier.B;

    /// <summary>他校同士の試合を残す年数（今年度を含む。2＝今年度と前年度）。</summary>
    public const int OtherSchoolRetentionYears = 2;

    /// <summary>自校の練習試合を残す年数（今年度を含む。1＝今年度だけ）。</summary>
    public const int PracticeRetentionYears = 1;

    /// <summary>
    /// 裏試合（自校が出ない試合）を残す理由。<paramref name="kind"/> は大会の種別。
    /// 自校の試合はここを通らない（自校の試合は呼び出し側が <see cref="NotableReason.OwnSchool"/> で残す）。
    /// </summary>
    public static NotableReason Evaluate(
        TournamentKind? kind, School away, School home, int managerSchoolId, int managerPrefectureId)
    {
        var reasons = NotableReason.None;
        if (away.Id == managerSchoolId || home.Id == managerSchoolId) reasons |= NotableReason.OwnSchool;
        if (kind is TournamentKind.SummerKoshien or TournamentKind.SenbatsuKoshien) reasons |= NotableReason.Koshien;
        if (IsPrefectureTop(away, managerPrefectureId) || IsPrefectureTop(home, managerPrefectureId))
            reasons |= NotableReason.PrefectureTop;
        return reasons;
    }

    private static bool IsPrefectureTop(School s, int managerPrefectureId)
        => s.PrefectureId == managerPrefectureId && s.Tier >= PrefectureTopMinTier;

    /// <summary>
    /// 今の年度（<paramref name="currentYear"/>＝YearIndex）・今のエンジンの版（<paramref name="currentVersion"/>）でまだ残すか。
    /// 版が違う記録は再生できない（<see cref="MatchReplayer.CanReplay"/>）のに1試合約70KB あるので捨てる。
    /// 公式戦の日付・相手・スコアは戦績台帳（<see cref="Stats.MatchRecordBook"/>）に残る。
    /// </summary>
    public static bool IsRetained(MatchReplayRecord record, int currentYear, string currentVersion)
    {
        if (record.EngineVersion != currentVersion) return false;
        if (!record.IsOwn) return record.Year > currentYear - OtherSchoolRetentionYears;
        // 種別が無い＝大会の試合ではない＝練習試合
        return record.Kind is not null || record.Year > currentYear - PracticeRetentionYears;
    }
}
