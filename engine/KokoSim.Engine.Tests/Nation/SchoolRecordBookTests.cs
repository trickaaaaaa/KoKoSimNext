using System.Collections.Generic;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 学校ごとの通算戦績集計器（issue #84）。勝敗加算・春夏分離・「初出場／N年ぶりM回目」の文言生成の
/// 境界を検証する。乱数を消費しない集計のみなので決定論テストは不要（値を突き合わせれば十分）。
/// </summary>
public sealed class SchoolRecordBookTests
{
    [Fact]
    public void RecordOfficialMatch_AccumulatesWinsAndLosses()
    {
        var book = new SchoolRecordBook();
        book.RecordOfficialMatch(winnerId: 1, loserId: 2);
        book.RecordOfficialMatch(winnerId: 1, loserId: 3);
        book.RecordOfficialMatch(winnerId: 2, loserId: 1);

        Assert.Equal(2, book.For(1).OfficialWins);
        Assert.Equal(1, book.For(1).OfficialLosses);
        Assert.Equal(1, book.For(2).OfficialWins);
        Assert.Equal(1, book.For(2).OfficialLosses);
        Assert.Equal(0, book.For(3).OfficialWins);
        Assert.Equal(1, book.For(3).OfficialLosses);
    }

    [Fact]
    public void For_UnknownSchool_ReturnsZeroRecord()
    {
        var book = new SchoolRecordBook();
        var r = book.For(999);
        Assert.Equal(0, r.OfficialWins);
        Assert.Equal(0, r.OfficialLosses);
        Assert.Equal(0, r.TotalAppearances);
        Assert.Null(r.LastSummerYear);
        Assert.Null(r.LastSpringYear);
        Assert.Equal(BestResult.None, r.BestResult);
    }

    [Fact]
    public void SummerAndSpringAppearances_AreTrackedSeparately()
    {
        var book = new SchoolRecordBook();
        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2028);
        book.RecordKoshienAppearance(1, KoshienKind.Spring, 2029);

        var r = book.For(1);
        Assert.Equal(1, r.SummerAppearances);
        Assert.Equal(1, r.SpringAppearances);
        Assert.Equal(2, r.TotalAppearances);
        Assert.Equal(2028, r.LastSummerYear);
        Assert.Equal(2029, r.LastSpringYear);
    }

    [Fact]
    public void RecordKoshienAppearance_SetsBestResultToAppearance_WhenNoneYet()
    {
        var book = new SchoolRecordBook();
        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2028);
        Assert.Equal(BestResult.Appearance, book.For(1).BestResult);
    }

    [Fact]
    public void UpdateBestResult_OnlyImproves_NeverDowngrades()
    {
        var book = new SchoolRecordBook();
        book.UpdateBestResult(1, BestResult.RunnerUp);
        Assert.Equal(BestResult.RunnerUp, book.For(1).BestResult);

        book.UpdateBestResult(1, BestResult.RoundOf4); // 劣る成績では上書きしない
        Assert.Equal(BestResult.RunnerUp, book.For(1).BestResult);

        book.UpdateBestResult(1, BestResult.Champion);
        Assert.Equal(BestResult.Champion, book.For(1).BestResult);
    }

    [Theory]
    [InlineData(0, null, 2028, "初出場")]
    [InlineData(1, 2027, 2028, "2年連続2回目")]
    [InlineData(4, 2025, 2028, "3年ぶり5回目")]
    // 同じ年に2度積まれた（記録の取り違え）ときは「0年ぶり」「-1年ぶり」を印字せず回数だけ出す。
    [InlineData(2, 2028, 2028, "3回目")]
    [InlineData(2, 2029, 2028, "3回目")]
    public void AppearanceLabel_For_ProducesExpectedText(
        int priorAppearances, int? priorLastYear, int currentYear, string expected)
    {
        Assert.Equal(expected, AppearanceLabel.For(priorAppearances, priorLastYear, currentYear));
    }

    [Fact]
    public void RecordKoshienAppearance_ConsecutiveYears_CountsStreak_AndResetsOnGap()
    {
        var book = new SchoolRecordBook();
        foreach (var y in new[] { 2026, 2027, 2028 }) book.RecordKoshienAppearance(1, KoshienKind.Summer, y);
        Assert.Equal("3年連続3回目", book.For(1).SummerAppearanceLabel);
        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2029);
        Assert.Equal("4年連続4回目", book.For(1).SummerAppearanceLabel);
        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2032);
        Assert.Equal("3年ぶり5回目", book.For(1).SummerAppearanceLabel);
        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2033);
        Assert.Equal("2年連続6回目", book.For(1).SummerAppearanceLabel);

        book.RecordKoshienAppearance(2, KoshienKind.Spring, 2027);
        book.RecordKoshienAppearance(2, KoshienKind.Spring, 2028);
        book.RecordKoshienAppearance(2, KoshienKind.Spring, 2029);
        Assert.Equal("3年連続3回目", book.For(2).SpringAppearanceLabel);
    }

    [Fact]
    public void RecordBookSaves_RoundTrip_KeepsStreak()
    {
        var book = new SchoolRecordBook();
        foreach (var y in new[] { 2026, 2027, 2028 }) book.RecordKoshienAppearance(1, KoshienKind.Summer, y);
        var restored = new SchoolRecordBook();
        global::KokoSim.Engine.Saves.RecordBookSaves.RestoreInto(restored, (global::KokoSim.Engine.Saves.Json.JsonArray)global::KokoSim.Engine.Saves.Json.JsonValue.Parse(global::KokoSim.Engine.Saves.RecordBookSaves.ToJson(book).ToString()));
        restored.RecordKoshienAppearance(1, KoshienKind.Summer, 2029);
        Assert.Equal("4年連続4回目", restored.For(1).SummerAppearanceLabel);
    }

    /// <summary>春夏別の最高成績（大会展望の「優勝経験」・#3427）は往復で残る。キーの無い古いセーブは「分からない」のまま。</summary>
    [Fact]
    public void RecordBookSaves_RoundTrip_KeepsBestResultPerSeason()
    {
        var book = new SchoolRecordBook();
        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2027);
        book.UpdateBestResult(1, BestResult.Champion, KoshienKind.Summer);
        book.RecordKoshienAppearance(1, KoshienKind.Spring, 2028);
        var restored = new SchoolRecordBook();
        global::KokoSim.Engine.Saves.RecordBookSaves.RestoreInto(restored, (global::KokoSim.Engine.Saves.Json.JsonArray)global::KokoSim.Engine.Saves.Json.JsonValue.Parse(global::KokoSim.Engine.Saves.RecordBookSaves.ToJson(book).ToString()));
        Assert.Equal((BestResult.Champion, BestResult.Appearance), (restored.For(1).SummerBestResult, restored.For(1).SpringBestResult));
    }

    [Fact]
    public void RecordBookSaves_LegacyWithoutStreakKey_RestoresFromLabel()
    {
        const string json = "[{\"schoolId\":1,\"ow\":0,\"ol\":0,\"summerApp\":3,\"springApp\":1,\"lastSummer\":2028,\"lastSpring\":2020,"
            + "\"summerLabel\":\"2年連続3回目\",\"springLabel\":\"初出場\",\"kw\":0,\"kl\":0,\"best\":\"Appearance\"}]";
        var book = new SchoolRecordBook();
        global::KokoSim.Engine.Saves.RecordBookSaves.RestoreInto(book, (global::KokoSim.Engine.Saves.Json.JsonArray)global::KokoSim.Engine.Saves.Json.JsonValue.Parse(json));
        Assert.Equal(2, book.For(1).SummerStreak);
        Assert.Equal(1, book.For(1).SpringStreak);
        Assert.Equal((BestResult.None, BestResult.None), (book.For(1).SummerBestResult, book.For(1).SpringBestResult));   // 春夏の区別が無いセーブ
        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2029);
        Assert.Equal("3年連続4回目", book.For(1).SummerAppearanceLabel);
    }

    [Fact]
    public void RecordKoshienAppearance_CachesLabelOnRecord()
    {
        var book = new SchoolRecordBook();
        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2028); // 初出場
        Assert.Equal("初出場", book.For(1).SummerAppearanceLabel);

        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2029); // 2年連続2回目
        Assert.Equal("2年連続2回目", book.For(1).SummerAppearanceLabel);

        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2033); // 4年ぶり3回目
        Assert.Equal("4年ぶり3回目", book.For(1).SummerAppearanceLabel);
    }

    // ── 甲子園本戦（夏の甲子園）──────────────────────────

    /// <summary>ブラケット1試合ぶん。roundsRemaining=1 が決勝。</summary>
    private static BracketMatch M(int roundsRemaining, int winnerId, int loserId)
        => new("", roundsRemaining, "W" + winnerId, "L" + loserId, winnerId, loserId, 5, 2, false);

    /// <summary>優勝校=1 の8校トーナメント（準々決勝→準決勝→決勝を1本の山だけ書いた最小形）。</summary>
    private static List<BracketMatch> KoshienBracket() => new()
    {
        M(3, 1, 11),   // 準々決勝: 1 が 11 に勝つ → 11 はベスト8
        M(3, 2, 12),
        M(2, 1, 2),    // 準決勝:   1 が 2 に勝つ  → 2 はベスト4
        M(1, 1, 3),    // 決勝:     1 が 3 に勝つ  → 3 は準優勝・1 は優勝
    };

    /// <summary>
    /// 大会中の表示（issue #2423）: 途中までの試合を足した写しの勝敗は、同じ試合を畳み込んだ後の累計と一致する。
    /// 写しを作っても元の記録は変わらない＝大会の終わりに二重に数えない。
    /// </summary>
    [Theory]
    [InlineData(TournamentKind.Summer)]
    [InlineData(TournamentKind.SummerKoshien)]
    [InlineData(TournamentKind.SenbatsuKoshien)]
    [InlineData(TournamentKind.Regional)]
    public void WithInProgress_MatchesTheFoldedWinsAndLosses_WithoutChangingTheBook(TournamentKind kind)
    {
        var book = new SchoolRecordBook();
        book.RecordOfficialMatch(winnerId: 1, loserId: 3);   // 前の大会までの累計
        foreach (var id in new[] { 1, 3, 11, 999 })
        {
            var before = (book.For(id).OfficialWins, book.For(id).OfficialLosses);
            var shown = book.For(id).WithInProgress(id, KoshienBracket(), kind);
            Assert.Equal(before, (book.For(id).OfficialWins, book.For(id).OfficialLosses));

            var folded = new SchoolRecordBook();
            folded.RecordOfficialMatch(winnerId: 1, loserId: 3);
            folded.FoldTournament(KoshienBracket(), kind, 2028);
            var f = folded.For(id);
            Assert.Equal((f.OfficialWins, f.OfficialLosses, f.KoshienWins, f.KoshienLosses),
                (shown.OfficialWins, shown.OfficialLosses, shown.KoshienWins, shown.KoshienLosses));
            Assert.Equal(0, shown.TotalAppearances);                 // 出場・最高成績は畳み込みで確定する
            Assert.Equal(BestResult.None, shown.BestResult);
        }
    }

    [Fact]
    public void FoldTournament_Koshien_RecordsWinsLossesAndBestResult()
    {
        var book = new SchoolRecordBook();
        var champion = book.FoldTournament(KoshienBracket(), TournamentKind.SummerKoshien, 2028);

        Assert.Equal(1, champion!.Value.Id);
        Assert.Equal(3, book.For(1).KoshienWins);
        Assert.Equal(0, book.For(1).KoshienLosses);
        Assert.Equal(BestResult.Champion, book.For(1).BestResult);

        Assert.Equal(BestResult.RunnerUp, book.For(3).BestResult);
        Assert.Equal(BestResult.RoundOf4, book.For(2).BestResult);
        Assert.Equal(BestResult.RoundOf8, book.For(11).BestResult);
        Assert.Equal(1, book.For(11).KoshienLosses);
    }

    /// <summary>
    /// 甲子園の畳み込みで<b>出場回数を数え直さない</b>（県大会優勝の時点で1回積んでいる）。
    /// ここで積むと同じ夏を2回出場したことになる。
    /// </summary>
    [Fact]
    public void FoldTournament_Koshien_DoesNotCountAppearanceTwice()
    {
        var book = new SchoolRecordBook();
        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2028);   // 県大会優勝＝出場決定
        Assert.Equal(1, book.For(1).SummerAppearances);

        book.FoldTournament(KoshienBracket(), TournamentKind.SummerKoshien, 2028);

        Assert.Equal(1, book.For(1).SummerAppearances);
        Assert.Equal("初出場", book.For(1).SummerAppearanceLabel);
    }

    /// <summary>最高成績は良い方だけを残す（翌年に初戦敗退しても去年の優勝は消えない）。</summary>
    [Fact]
    public void FoldTournament_Koshien_KeepsTheBestResultAcrossYears()
    {
        var book = new SchoolRecordBook();
        book.FoldTournament(KoshienBracket(), TournamentKind.SummerKoshien, 2028);
        Assert.Equal(BestResult.Champion, book.For(1).BestResult);

        book.FoldTournament(new List<BracketMatch> { M(1, 9, 1) }, TournamentKind.SummerKoshien, 2029);
        Assert.Equal(BestResult.Champion, book.For(1).BestResult);
    }

    /// <summary>県大会の畳み込みでは甲子園の勝敗を積まない（甲子園の通算戦績が県大会で汚れない）。</summary>
    [Fact]
    public void FoldTournament_Prefecture_DoesNotTouchKoshienRecord()
    {
        var book = new SchoolRecordBook();
        book.FoldTournament(KoshienBracket(), TournamentKind.Summer, 2028);

        Assert.Equal(0, book.For(1).KoshienWins);
        Assert.Equal(0, book.For(3).KoshienLosses);
        Assert.Equal(BestResult.Appearance, book.For(1).BestResult);   // 県大会優勝＝甲子園出場のみ
        Assert.Equal(BestResult.None, book.For(3).BestResult);
    }

    // ── センバツ本戦・地区大会・神宮大会（設計書05 §1.5b）──────────────────

    /// <summary>センバツ本戦も夏の甲子園と同じ扱い（勝敗・最高成績を積む）。BestResultは季節共通の1本。</summary>
    [Fact]
    public void FoldTournament_SenbatsuKoshien_RecordsWinsLossesAndBestResult()
    {
        var book = new SchoolRecordBook();
        var champion = book.FoldTournament(KoshienBracket(), TournamentKind.SenbatsuKoshien, 2028);

        Assert.Equal(1, champion!.Value.Id);
        Assert.Equal(3, book.For(1).KoshienWins);
        Assert.Equal(BestResult.Champion, book.For(1).BestResult);
        Assert.Equal(BestResult.RunnerUp, book.For(3).BestResult);
    }

    /// <summary>センバツの出場記録は選考発表時点で別途積む契約＝FoldTournamentでは出場回数を増やさない。</summary>
    [Fact]
    public void FoldTournament_SenbatsuKoshien_DoesNotRecordAppearance()
    {
        var book = new SchoolRecordBook();
        book.FoldTournament(KoshienBracket(), TournamentKind.SenbatsuKoshien, 2028);

        Assert.Equal(0, book.For(1).SpringAppearances);
        Assert.Equal("", book.For(1).SpringAppearanceLabel);
    }

    /// <summary>地区大会・明治神宮大会は出場回数・甲子園勝敗・最高成績のいずれも対象外
    /// （公式戦勝敗だけ積む＝現実の記録文化どおり）。</summary>
    [Theory]
    [InlineData(TournamentKind.Regional)]
    [InlineData(TournamentKind.Jingu)]
    public void FoldTournament_RegionalOrJingu_OnlyRecordsOfficialWinLoss(TournamentKind kind)
    {
        var book = new SchoolRecordBook();
        var champion = book.FoldTournament(KoshienBracket(), kind, 2028);

        Assert.Equal(1, champion!.Value.Id);
        Assert.Equal(3, book.For(1).OfficialWins);
        Assert.Equal(0, book.For(1).KoshienWins);
        Assert.Equal(0, book.For(3).KoshienLosses);
        Assert.Equal(BestResult.None, book.For(1).BestResult);   // Appearanceすら付かない
        Assert.Equal(BestResult.None, book.For(3).BestResult);
        Assert.Equal(0, book.For(1).SummerAppearances + book.For(1).SpringAppearances);
    }
}
