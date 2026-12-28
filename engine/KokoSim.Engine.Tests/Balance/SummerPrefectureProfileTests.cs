using System.Linq;
using KokoSim.Balance;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 夏の県大会を実際の地方大会の記録と比べる測定（<c>summer-profile</c>・issue #3434）の数え方を固定する。
/// 出場校の少ない徳島（県ID 35）だけを1シード回す。
/// </summary>
public sealed class SummerPrefectureProfileTests
{
    private const int Tokushima = 35;

    [Fact]
    public void Totals_AreConsistent_AndEveryGameIsCounted()
    {
        var r = SummerPrefectureProfile.Run(new[] { 1UL }, prefectures: new[] { Tokushima });
        var a = r.All;

        Assert.True(a.Games >= 20, $"大会が最後まで回っていない（{a.Games}試合）");
        // 実際の記録の打席の数え方（打数＋四球＋死球＋犠打＋犠飛）と同じ。違うと率の分母がずれて比べられない。
        Assert.Equal(a.AtBats + a.Walks + a.HitByPitches + a.SacrificeHits + a.SacrificeFlies, a.PlateAppearances);
        Assert.True(a.Walks > 0 && a.HitByPitches > 0 && a.Runs > 0 && a.InfieldGrounders > a.InfieldHits && a.InfieldHits > 0);

        // 相手校の送りバント（issue #3435・オーナー決定: 1校1試合に約1.0回）。2シードの1県なので幅は広め。
        Assert.InRange(a.SacrificeHitsPerTeam, 0.6, 1.4);

        // 投手側（戦った試合数ごと）に分けても、打者側の合計と一致する。
        Assert.Equal(a.PlateAppearances, r.ByGamesPlayed.Sum(b => b.Batters));
        Assert.Equal(a.Walks + a.HitByPitches, r.ByGamesPlayed.Sum(b => b.FreePasses));

        // 徳島は死球を分けて記録している3県に入らない。
        Assert.Equal(0, r.SplitRecorded.Games);
    }

    [Fact]
    public void Run_IsDeterministic_AndSeedMatters()
    {
        var pref = new[] { Tokushima };
        var a = SummerPrefectureProfile.Run(new[] { 1UL }, prefectures: pref);
        var b = SummerPrefectureProfile.Run(new[] { 1UL }, prefectures: pref);
        var other = SummerPrefectureProfile.Run(new[] { 2UL }, prefectures: pref);
        Assert.Equal(SummerPrefectureProfile.Report(a, new[] { 1UL }), SummerPrefectureProfile.Report(b, new[] { 1UL }));
        Assert.NotEqual(a.All.Pitches, other.All.Pitches);
    }

    /// <summary>自校の試合と同じ規則で測る: コールドは効いていて（裏試合の今の規則はコールドなし・issue #3433）、決勝まで全部は終わらせない。</summary>
    [Fact]
    public void MercyRule_IsOn_ButNotForEveryGame()
    {
        var a = SummerPrefectureProfile.Run(new[] { 1UL, 2UL }, prefectures: new[] { Tokushima }).All;
        Assert.InRange(a.MercyGames, 1, a.Games - 2);
    }
}
