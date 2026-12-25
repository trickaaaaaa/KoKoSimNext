using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// ホーム画面の対戦カード・電光掲示板向け天気プレビュー（Issue #803）。
/// <see cref="ITournamentRunner.PeekNextMatchWeather"/> が、後で <c>IPlayerMatchResolver.Resolve</c> が
/// 実際に辿るのと同一のFork鎖（本流rng→対戦カードのFork→試合Fork→天候Fork）を辿ることを固定する＝
/// 「UIで抽選し直さない」契約の検証（覗いた値と実際に試合へ適用される値が常に一致する）。
/// </summary>
public sealed class PeekNextMatchWeatherTests
{
    private static readonly NationCoefficients Coeff = new();
    private static readonly TournamentSchedule Schedule = new();
    private static readonly WeatherCoefficients Weather = new() { Enabled = true };

    private static School Sch(int id, double strength) => new() { Id = id, Name = $"校{id}", PrefectureId = 0, Strength = strength };

    private static List<School> Field(double managerStrength, int others, double othersStrength)
    {
        var list = new List<School> { Sch(1, managerStrength) };
        for (var i = 0; i < others; i++) list.Add(Sch(100 + i, othersStrength));
        return list;
    }

    private static Team MakeTeam(string name, int ability)
    {
        Player Pos(FieldPosition p) => new()
        {
            Position = p, Contact = ability, Power = ability, LaunchTendency = 50, Discipline = ability,
            Speed = ability, ArmStrength = ability, Fielding = ability, Catching = ability,
        };
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with
            {
                Name = name + "P",
                Pitching = new PitcherAttributes { MaxVelocityKmh = 130, Control = ability, StaminaPitches = 90, PitchRank = ability },
            },
        };
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }

    /// <summary>
    /// 実物の <see cref="KokoSim.Unity.Shell.PlayerMatchResolver"/> と同じ手順（rng.Fork(2) を天候＋本解決の
    /// 両方で使う）を踏む検証用リゾルバ。天候は <see cref="WeatherModel.SampleForMatch"/> で覗いてから、
    /// <b>同じ rng</b> で <see cref="GameEngine.Play"/> を呼ぶ（Fork は親状態を進めないので二重取得しても同じ値）。
    /// </summary>
    private sealed class CapturingResolver : IPlayerMatchResolver
    {
        public WeatherSample? Captured;
        public WindSample? CapturedWind;
        /// <summary>試合が使う球場（風の癖の有無が風の抽選に効く）。既定は癖なしの標準球場。</summary>
        public FieldGeometry Field { get; init; } = new();
        /// <summary>渡された試合 rng の指紋（Fork 先の最初の1つ。Fork は親を進めないので本解決に影響しない）。</summary>
        public double RngFingerprint;

        public PlayerMatchDetail Resolve(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled,
            TournamentMatchContext? context = null)
        {
            Captured = WeatherModel.SampleForMatch(rng.Fork(2), Weather);
            RngFingerprint = Fingerprint(rng);
            var ctx = new GameContext { MercyRuleEnabled = mercyRuleEnabled, Weather = Weather, Field = Field };
            CapturedWind = WindModel.ApplyForMatch(ctx, rng.Fork(2)).ResolvedWind;
            var result = GameEngine.Play(MakeTeam(manager.Name, 60), MakeTeam(opponent.Name, 55), ctx, rng.Fork(2));
            return new(result, ManagerIsAway: true);
        }

        public PlayerMatchLive BeginLive(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled,
            TournamentMatchContext? context = null) => throw new System.NotSupportedException();
    }

    /// <summary>
    /// 裏カードを固定スコアで即答するだけのダミー（フルシム相当＝通常版の構成）。
    /// 集計モデル（resolver 無し＝ブラウザ版の構成）は下の AggregateBackground のテストで確かめる。
    /// </summary>
    private sealed class FixedScoreBackgroundResolver : IBackgroundMatchResolver
    {
        public GameResult Resolve(School away, School home, IRandomSource rng, TournamentMatchContext? context = null)
            => new()
            {
                AwayName = away.Name, HomeName = home.Name,
                AwayRuns = 3, HomeRuns = 1, AwayHits = 6, HomeHits = 4,
                InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
            };
    }

    [Fact]
    public void TournamentRunner_PeekMatchesWhatResolveActuallyUses()
    {
        var resolver = new CapturingResolver();
        var r = new TournamentRunner(Field(60, 7, 55), Sch(1, 60), Coeff,
            new Xoshiro256Random(42), Schedule, "テスト大会", resolver, new FixedScoreBackgroundResolver());

        var peeked = r.PeekNextMatchWeather(Weather);
        Assert.NotNull(peeked);

        r.PlayNextPlayerMatch();
        Assert.Equal(peeked, resolver.Captured);
    }

    [Fact]
    public void TournamentRunner_PeekingRepeatedly_IsIdempotentAndDoesNotAdvanceRng()
    {
        var resolver = new CapturingResolver();
        var r = new TournamentRunner(Field(60, 7, 55), Sch(1, 60), Coeff,
            new Xoshiro256Random(42), Schedule, "テスト大会", resolver, new FixedScoreBackgroundResolver());

        var first = r.PeekNextMatchWeather(Weather);
        var second = r.PeekNextMatchWeather(Weather);
        Assert.Equal(first, second);

        r.PlayNextPlayerMatch();
        Assert.Equal(first, resolver.Captured);
    }

    [Fact]
    public void TournamentRunner_Finished_PeekReturnsNull()
    {
        var resolver = new CapturingResolver();
        var r = new TournamentRunner(Field(1, 0, 0), Sch(1, 1), Coeff,
            new Xoshiro256Random(42), Schedule, "テスト大会", resolver, new FixedScoreBackgroundResolver());
        // entrants=1(自校のみ)＝開幕時点で優勝が確定し次戦が無い。
        Assert.True(r.Finished);
        Assert.Null(r.PeekNextMatchWeather(Weather));
    }

    [Fact]
    public void BlockLeagueRunner_PeekMatchesWhatResolveActuallyUses()
    {
        var resolver = new CapturingResolver();
        var schools = Field(60, 5, 50);
        var blocks = new List<IReadOnlyList<School>> { schools };
        var r = new BlockLeagueRunner(blocks, schools[0], 2, Coeff,
            new Xoshiro256Random(11), Schedule, "地区予選", resolver, new FixedScoreBackgroundResolver());

        var peeked = r.PeekNextMatchWeather(Weather);
        Assert.NotNull(peeked);

        r.PlayNextPlayerMatch();
        Assert.Equal(peeked, resolver.Captured);
    }

    // 風（issue #1810）: 覗いた風は、試合の解決が実際に使う風と一致する（甲子園＝癖あり／癖なしの両方）。
    [Fact]
    public void TournamentRunner_PeekWindMatchesWhatResolveActuallyUses()
    {
        foreach (var field in new[] { new FieldGeometry(), Stadium.Koshien.ToFieldGeometry() })
        {
            var resolver = new CapturingResolver { Field = field };   // 試合の解決にも同じ球場を渡す
            var r = new TournamentRunner(Field(60, 7, 55), Sch(1, 60), Coeff,
                new Xoshiro256Random(42), Schedule, "テスト大会", resolver, new FixedScoreBackgroundResolver());

            var peeked = r.PeekNextMatchWind(Weather, new WindCoefficients(), field);
            Assert.NotNull(peeked);
            Assert.Equal(peeked, r.PeekNextMatchWind(Weather, new WindCoefficients(), field));
            if (field.WindBiasBearingDeg is null) Assert.Equal(peeked, WindModel.PeekForMatch(r.PeekNextPlayerMatchRng()!.Fork(2), Weather, new WindCoefficients(), field));

            r.PlayNextPlayerMatch();
            // 癖あり／癖なしのどちらの球場でも、試合の解決（resolver）が使った風と同じ。
            Assert.Equal(peeked, resolver.CapturedWind);
        }
    }

    [Fact]
    public void TournamentRunner_PeekWind_IsNullWhenIndoorOrDisabled()
    {
        var resolver = new CapturingResolver();
        var r = new TournamentRunner(Field(60, 7, 55), Sch(1, 60), Coeff,
            new Xoshiro256Random(42), Schedule, "テスト大会", resolver, new FixedScoreBackgroundResolver());
        Assert.Null(r.PeekNextMatchWind(Weather, new WindCoefficients(), new FieldGeometry { Indoor = true }));
        Assert.Null(r.PeekNextMatchWind(Weather, new WindCoefficients { Enabled = false }, new FieldGeometry()));
        Assert.Null(r.PeekNextMatchWind(new WeatherCoefficients { Enabled = false }, new WindCoefficients(), new FieldGeometry()));
    }

    [Fact]
    public void BlockLeagueRunner_PeekWindMatchesWhatResolveActuallyUses()
    {
        var resolver = new CapturingResolver();
        var schools = Field(60, 5, 50);
        var blocks = new List<IReadOnlyList<School>> { schools };
        var r = new BlockLeagueRunner(blocks, schools[0], 2, Coeff,
            new Xoshiro256Random(11), Schedule, "地区予選", resolver, new FixedScoreBackgroundResolver());

        var peeked = r.PeekNextMatchWind(Weather, new WindCoefficients(), new FieldGeometry());
        Assert.NotNull(peeked);
        r.PlayNextPlayerMatch();
        Assert.Equal(peeked, resolver.CapturedWind);
    }

    private static double Fingerprint(IRandomSource rng) => rng.Fork(13).NextDouble();

    // 試合開始前の画面は、次戦の試合 rng を覗いて球場（県大会序盤の2択）を決める。覗いた rng は
    // 実際に Resolve へ渡る rng と同じ列で、覗いても本流は進まない。
    [Fact]
    public void TournamentRunner_PeekRngMatchesRngPassedToResolve()
    {
        var resolver = new CapturingResolver();
        var r = new TournamentRunner(Field(60, 7, 55), Sch(1, 60), Coeff,
            new Xoshiro256Random(42), Schedule, "テスト大会", resolver, new FixedScoreBackgroundResolver());

        var first = Fingerprint(r.PeekNextPlayerMatchRng()!);
        Assert.Equal(first, Fingerprint(r.PeekNextPlayerMatchRng()!));

        r.PlayNextPlayerMatch();
        Assert.Equal(first, resolver.RngFingerprint);
    }

    [Fact]
    public void BlockLeagueRunner_PeekRngMatchesRngPassedToResolve()
    {
        var resolver = new CapturingResolver();
        var schools = Field(60, 5, 50);
        var blocks = new List<IReadOnlyList<School>> { schools };
        var r = new BlockLeagueRunner(blocks, schools[0], 2, Coeff,
            new Xoshiro256Random(11), Schedule, "地区予選", resolver, new FixedScoreBackgroundResolver());

        var peeked = Fingerprint(r.PeekNextPlayerMatchRng()!);
        r.PlayNextPlayerMatch();
        Assert.Equal(peeked, resolver.RngFingerprint);
    }

    [Fact]
    public void TournamentRunner_Finished_PeekRngReturnsNull()
    {
        var r = new TournamentRunner(Field(1, 0, 0), Sch(1, 1), Coeff,
            new Xoshiro256Random(42), Schedule, "テスト大会", new CapturingResolver(), new FixedScoreBackgroundResolver());
        Assert.Null(r.PeekNextPlayerMatchRng());
    }

    // ブラウザ版は裏カードを集計モデルで決める（resolver 無し・issue #1588）。自校より前に他校のカードがあっても、
    // 勝ち進んでも、覗いた天気と試合 rng が実際と一致する（issue #2406）。
    [Fact]
    public void TournamentRunner_AggregateBackground_PeekMatchesEveryRound()
    {
        var compared = 0;
        for (var seed = 1UL; seed <= 8; seed++)
        {
            var resolver = new CapturingResolver();
            var r = new TournamentRunner(Field(60, 15, 55), Sch(1, 60), Coeff,
                new Xoshiro256Random(seed), Schedule, "テスト大会", resolver);
            compared += AssertPeekMatchesUntilOut(r, resolver);
        }
        Assert.True(compared > 8, "2回戦以降も比べられている");
    }

    [Fact]
    public void BlockLeagueRunner_AggregateBackground_PeekMatchesEveryRound()
    {
        var compared = 0;
        for (var seed = 1UL; seed <= 4; seed++)
        {
            var resolver = new CapturingResolver();
            var schools = Field(60, 5, 50);
            var r = new BlockLeagueRunner(new List<IReadOnlyList<School>> { schools }, schools[0], 2, Coeff,
                new Xoshiro256Random(seed), Schedule, "地区予選", resolver);
            compared += AssertPeekMatchesUntilOut(r, resolver);
        }
        Assert.True(compared > 4, "2節以降も比べられている");
    }

    private static int AssertPeekMatchesUntilOut(ITournamentRunner r, CapturingResolver resolver)
    {
        var compared = 0;
        while (r.PeekNextPlayerMatchRng() is { } rng)
        {
            var fingerprint = Fingerprint(rng);
            var weather = r.PeekNextMatchWeather(Weather);
            var outcome = r.PlayNextPlayerMatch();
            if (outcome.TieReplays > 0) continue;   // 再試合は別の rng（覗くのは初戦）
            Assert.Equal(fingerprint, resolver.RngFingerprint);
            Assert.Equal(weather, resolver.Captured);
            compared++;
        }
        return compared;
    }
}
