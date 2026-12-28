using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>大会展望の「九州大会優勝」「近畿大会ベスト8」（issue #3428）。</summary>
public sealed class QualifierResultTextTests
{
    private static int Pref(string romaji) => PrefectureNames.IdOf(romaji);
    private static SchoolPlacing At(int place, int entrants) => new(7, place, entrants);

    [Theory]
    [InlineData(1, 16, "優勝")] [InlineData(2, 16, "準優勝")]
    [InlineData(3, 16, "ベスト4")] [InlineData(4, 16, "ベスト4")]
    [InlineData(5, 16, "ベスト8")] [InlineData(8, 16, "ベスト8")]
    [InlineData(9, 16, "1回戦敗退")] [InlineData(16, 16, "1回戦敗退")]
    [InlineData(9, 12, "1回戦敗退")]                                     // 1回戦が4試合だけの大会
    [InlineData(9, 60, "3回戦敗退")] [InlineData(17, 60, "2回戦敗退")] [InlineData(60, 60, "1回戦敗退")]
    [InlineData(1, 1, "優勝")]
    public void Reached_FollowsTheRoundWhereTheSchoolLost(int place, int entrants, string expected)
        => Assert.Equal(expected, QualifierResultText.Reached(At(place, entrants)));

    /// <summary>実際のトーナメントを回し、順位から出した言い方が「負けたカードの残りラウンド」と合う（不戦勝のある校数でも）。</summary>
    [Theory]
    [InlineData(8)] [InlineData(12)] [InlineData(15)] [InlineData(16)] [InlineData(23)] [InlineData(60)]
    public void Reached_MatchesTheRealBracket(int count)
    {
        var field = Enumerable.Range(1, count).Select(i => new School { Id = i, Name = "校" + i, PrefectureId = 0, Strength = 30 + i * 37 % 50 }).ToList();
        var recorder = new TournamentRecorder();
        var result = Knockout.Run(field, new NationCoefficients(), new KokoSim.Engine.Core.Xoshiro256Random(11), thirdPlaceMatch: true, recorder: recorder);
        var ids = result.Placement.Select(s => s.Id).ToList();
        var total = recorder.Records.Max(m => m.RoundsRemaining);
        var checkedLosses = 0;
        foreach (var m in recorder.Records)
        {
            var placing = SchoolPlacing.Of(ids, m.Loser.Id)!;
            if (placing.Place <= 4) continue;   // 準決勝と3位決定戦は下で見る
            var expected = m.RoundsRemaining == 3 ? "ベスト8" : (total - m.RoundsRemaining + 1) + "回戦敗退";
            Assert.Equal(expected, QualifierResultText.Reached(placing));
            checkedLosses++;
        }
        Assert.Equal(count - 4, checkedLosses);
        Assert.Equal(new[] { "優勝", "準優勝", "ベスト4", "ベスト4" }, ids.Take(4).Select(id => QualifierResultText.Reached(SchoolPlacing.Of(ids, id)!)));
    }

    [Theory]
    [InlineData("fukuoka", false, 1, "九州大会優勝")]
    [InlineData("gunma", false, 2, "関東大会準優勝")]
    [InlineData("aichi", false, 3, "東海大会ベスト4")]
    [InlineData("osaka", false, 6, "近畿大会ベスト8")]
    [InlineData("tokyo", false, 1, "東京都大会優勝")]
    [InlineData("hokkaido", false, 2, "北海道大会準優勝")]
    [InlineData("fukuoka", true, 7, "福岡県大会ベスト8")]      // 21世紀枠は秋の県大会
    [InlineData("osaka", true, 3, "大阪府大会ベスト4")]
    [InlineData("tokyo", true, 5, "東京都大会ベスト8")]         // 都大会が地区大会を兼ねるので同じ
    public void Senbatsu_NamesTheTournamentTheSchoolPlayed(string pref, bool century, int place, string expected)
        => Assert.Equal(expected, QualifierResultText.Senbatsu(Pref(pref), century, At(place, 16)));

    [Fact]
    public void WithoutAPlacing_NothingIsWritten()
    {
        Assert.Equal("", QualifierResultText.Senbatsu(Pref("fukuoka"), false, null));
        Assert.Equal("", QualifierResultText.Prefecture(Pref("fukuoka"), null));
        Assert.Null(SchoolPlacing.Of(new[] { 1, 2 }, 9));
        Assert.Null(SchoolPlacing.Of(null, 9));
    }

    [Fact]
    public void AutumnTournaments_UseThePrefectureOrTheRegion()
    {
        Assert.Equal("福岡大会準優勝", QualifierResultText.Prefecture(Pref("fukuoka"), At(2, 60)));
        Assert.Equal("九州大会優勝", QualifierResultText.Jingu(Pref("fukuoka")));
        Assert.Equal("東京都大会優勝", QualifierResultText.Jingu(Pref("tokyo")));
    }
}
