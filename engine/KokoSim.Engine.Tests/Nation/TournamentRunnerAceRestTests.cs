using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// エース温存（issue #42）が大会進行（TournamentRunner）＋裏試合フルシム（#43 BackgroundMatchResolver）へ
/// 実際に配線されていることの統合検証。校ID＋校風にかかわらず全国AI校（scope B, オーナー2026-07-23確定）に
/// 適用されること、決勝ではもう温存する先がなく常時エースへ戻ることを確認する。
/// </summary>
public sealed class TournamentRunnerAceRestTests
{
    // 種はどれでもよい（引き分け再試合が混じる種も含む）。試合数・並びの位置には頼らず、報告の RoundsRemaining で決勝とそれ以外を分ける。
    [Theory]
    [InlineData(123UL)]
    [InlineData(124UL)]
    [InlineData(125UL)]
    [InlineData(126UL)]
    [InlineData(127UL)]
    [InlineData(128UL)]
    public void ForcedAceRest_AppliesInEarlierRounds_ButNeverInTheFinal(ulong seed)
    {
        var schools = new List<School>();
        for (var i = 0; i < 8; i++)
        {
            schools.Add(new School
            {
                Id = 900 + i, Name = $"校{900 + i}", PrefectureId = 13, Strength = 50 + i,
            });
        }

        var deps = new AiRosterDeps { EnemyAi = new EnemyAiCoefficients { AceRestFloor = 1.0, AceRestCap = 1.0 } };
        var rosters = new NationRosters(deps);

        var bg = new BackgroundMatchResolver(rosters, new GameContext(), yearIndex: 1);
        var schedule = new TournamentSchedule();
        var runner = new TournamentRunner(
            schools, schools[0], new NationCoefficients(), new Xoshiro256Random(seed),
            schedule, "テスト大会", playerResolver: null, backgroundResolver: bg);

        // 裏試合の報告（決勝=RoundsRemaining 1）で受ける。ブラケットの残り消化は背景スレッドでも走りうるので lock で守る。
        var reports = new List<BackgroundGameReport>();
        runner.OnBackgroundGame = r => { lock (reports) reports.Add(r); };

        // playerResolver 無し＝自校カードも背景フルシムで解決される＝全国AI校と同じ経路（scope B）。
        while (!runner.Finished) runner.PlayNextPlayerMatch();
        // issue #529: 敗退後の残りラウンドは StepBracketResolution へスライス駆動化された（自動では進まない）。
        runner.DrainBracketResolution();

        List<BackgroundGameReport> snapshot;
        lock (reports) snapshot = reports.Where(r => !r.ThirdPlace).ToList();
        var finals = snapshot.Where(r => r.RoundsRemaining == 1).ToList();
        var earlier = snapshot.Where(r => r.RoundsRemaining > 1).ToList();
        Assert.NotEmpty(finals);
        Assert.NotEmpty(earlier);

        static IEnumerable<int> Starters(IEnumerable<BackgroundGameReport> rs) =>
            rs.SelectMany(r => new[] { r.Result.AwayPitching[0].UniformNumber, r.Result.HomePitching[0].UniformNumber });
        Assert.All(Starters(earlier), j => Assert.NotEqual(AceRestSelector.AceUniformNumber, j));
        // 決勝はこの先温存する意味がない（roundsAfter=0）＝常時エース(背番号1)へ戻る。
        Assert.All(Starters(finals), j => Assert.Equal(AceRestSelector.AceUniformNumber, j));
    }
}
