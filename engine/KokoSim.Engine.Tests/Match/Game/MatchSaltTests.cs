using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Replay;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// ロードの塩（issue #1855・<see cref="GameContext.MatchSalt"/>）。読み直すたびに試合の進行だけが変わり、
/// 試合前の画面に出ている天候・風は変わらない／0＝塩なしは従来と1ビットも違わない／注目試合の再生でも同じ試合になる。
/// </summary>
public sealed class MatchSaltTests
{
    private static readonly GameContext Outdoor = new() { Weather = WeatherModel.Base };

    private static (Team Away, Team Home) Teams(ulong seed)
    {
        var g = new Xoshiro256Random(seed);
        return (StrengthTeamFactory.Create(60, "先攻", g.Fork(1)), StrengthTeamFactory.Create(60, "後攻", g.Fork(2)));
    }

    private static string Play(ulong seed, ulong salt)
    {
        var (away, home) = Teams(seed);
        var ctx = Outdoor with { MatchSalt = salt };
        return GameResultDigest.Sha256Of(GameEngine.Play(away, home, ctx, new Xoshiro256Random(seed).Fork(3)));
    }

    [Fact]
    public void ZeroSalt_IsTheDefault_AndNonZeroSaltDiffersFromIt()
    {
        // 既定は0（issue #2684: 「0＝塩なし」を同じ呼び出しの比較ではなく、0以外との差で見張る）。
        Assert.Equal(0UL, Outdoor.MatchSalt);
        const int games = 20;
        var changed = 0;
        for (ulong seed = 1; seed <= games; seed++)
        {
            var (away, home) = Teams(seed);
            var plain = GameResultDigest.Sha256Of(GameEngine.Play(away, home, Outdoor, new Xoshiro256Random(seed).Fork(3)));
            if (plain != Play(seed, 0x1111UL)) changed++;
        }
        Assert.True(changed >= games * 9 / 10, $"塩ありでも {games - changed}/{games} 試合が塩なしと同じ");
    }

    [Fact]
    public void SameSalt_GivesTheSameGame()
    {
        for (ulong seed = 1; seed <= 6; seed++)
            Assert.Equal(Play(seed, 0xABCDUL), Play(seed, 0xABCDUL));
    }

    [Fact]
    public void DifferentSalt_ChangesMostGames()
    {
        const int games = 40;
        var changed = 0;
        for (ulong seed = 1; seed <= games; seed++)
            if (Play(seed, 0x1111UL) != Play(seed, 0x2222UL)) changed++;
        Assert.True(changed >= games * 9 / 10, $"塩を変えても {games - changed}/{games} 試合が同じ結果＝塩が効いていない疑い");
    }

    [Fact]
    public void Salt_DoesNotChangeWeatherOrWind()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var (away, home) = Teams(seed);
            // NewProgress は当日の出来の抽選で渡した乱数を進めるので、呼び出しごとに同じ状態の乱数を作る。
            Xoshiro256Random Fresh() => (Xoshiro256Random)new Xoshiro256Random(seed).Fork(3);
            var baseline = GameEngine.NewProgress(away, home, Outdoor, Fresh());
            var salted = GameEngine.NewProgress(away, home, Outdoor with { MatchSalt = 0xFEEDUL }, Fresh());
            Assert.NotNull(baseline.Ctx.ResolvedWeather);
            Assert.Equal(baseline.Ctx.ResolvedWeather, salted.Ctx.ResolvedWeather);
            Assert.Equal(baseline.Ctx.ResolvedWind, salted.Ctx.ResolvedWind);
            // 試合前の画面が引く天気（Fork だけ）とも一致する
            Assert.Equal(WeatherModel.SampleForMatch(Fresh(), Outdoor.Weather!), salted.Ctx.ResolvedWeather);
        }
    }

    [Fact]
    public void Salt_DoesNotAdvanceTheCallersRng()
    {
        var (away, home) = Teams(3);
        var rng = new Xoshiro256Random(3).Fork(3);
        var before = ((Xoshiro256Random)rng).CaptureState();
        _ = GameEngine.NewProgress(away, home, Outdoor with { MatchSalt = 99UL }, rng);
        Assert.Equal(before, ((Xoshiro256Random)rng).CaptureState());
    }

    private sealed class Collector : IMatchReplayCollector
    {
        public readonly List<MatchReplayRecord> Records = new();
        public NotableReason Evaluate(School away, School home) => NotableReason.OwnSchool;
        public void Collect(MatchReplayRecord record) => Records.Add(record);
    }

    [Fact]
    public void SaltedMatch_ReplaysToTheSameGame_BeforeAndAfterSaving()
    {
        var collector = new Collector();
        var ctx = new GameContext { Weather = WeatherModel.Base, MatchSalt = 0x5A17UL };
        var bg = new BackgroundMatchResolver(
            new NationRosters(new AiRosterDeps()), ctx, yearIndex: 1, useRegionalStadiumTier: true, replays: collector);
        var away = new School { Id = 901, Name = "校901", PrefectureId = 13, Strength = 55, TacticalSense = 50 };
        var home = new School { Id = 902, Name = "校902", PrefectureId = 13, Strength = 61, TacticalSense = 50 };
        var original = bg.Resolve(away, home, new Xoshiro256Random(7UL), new TournamentMatchContext(2, 4, new TournamentPitchLedger()));

        var record = Assert.Single(collector.Records);
        Assert.Equal(0x5A17UL, record.Context.MatchSalt);

        var book = new MatchReplayBook();
        book.Add(record);
        var restored = new MatchReplayBook();
        MatchReplaySaves.RestoreInto(restored, JsonValue.Parse(MatchReplaySaves.ToJson(book).ToString()).AsArray());
        var round = Assert.Single(restored.Records);
        Assert.Equal(0x5A17UL, round.Context.MatchSalt);

        var expected = GameResultDigest.Sha256Of(original);
        Assert.Equal(expected, GameResultDigest.Sha256Of(MatchReplayer.Replay(record)!));
        Assert.Equal(expected, GameResultDigest.Sha256Of(MatchReplayer.Replay(round)!));
    }
}
