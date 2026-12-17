using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 守備位置の適性の育て方と効き（issue #1636）。
/// ①適性の効きは基準より下だけ急（慣れない位置ははっきり下手・本職の上振れは据え置き）
/// ②試合で守った位置の適性が少し育つ（守ったアウト数に比例・練習試合は半分）
/// ③試合は選手×位置の守備アウト数を記録する（観測のみ）
/// ④古いセーブの守備メニューは新しい守備練習へ置き換わる
/// </summary>
public sealed class AptitudeGrowthTests
{
    private static readonly FieldingCoefficients F = new();
    private static readonly TrainingCoefficients C = new();
    private static readonly SeasonCalendar Calendar = new();
    private static readonly GrowthStageTable Stages = new();

    // ===== ①適性の効き =====

    [Fact]
    public void AptitudeFactor_IsSteeperBelowNeutral()
    {
        Assert.Equal(1.0, F.AptitudeFactor(50), 12);
        Assert.Equal(1.0 + 30 * 0.006, F.AptitudeFactor(80), 12);   // 上側は従来どおり
        Assert.Equal(1.0 - 30 * 0.012, F.AptitudeFactor(20), 12);   // 下側は倍の傾き
        Assert.Equal(F.AptitudeFactorMin, F.AptitudeFactor(0), 12);  // 下限×0.60 が効く
        Assert.Equal(F.AptitudeFactorMax, F.AptitudeFactor(100), 12);
    }

    [Fact]
    public void HighFielding_OutOfPosition_LosesToRegularWithLowerFielding()
    {
        // 守備力80×適性20 は 守備力50×本職80 に負ける（以前は 65.6 > 59.0 で逆だった）。
        var outOfPosition = EffectiveFielding.Raw(80, 20, F);
        var regular = EffectiveFielding.Raw(50, 80, F);
        Assert.True(outOfPosition < regular, $"{outOfPosition} vs {regular}");
    }

    // ===== ②試合で守った位置の適性 =====

    private static GameResult GameWith(params FieldingOutsLine[] home) => new()
    {
        AwayName = "相手", HomeName = "自校", AwayRuns = 0, HomeRuns = 1,
        InningsPlayed = 9, TotalPitches = 250, PitcherChanges = 0,
        HomeFieldingOuts = home,
    };

    private static double AptTotal(DevelopingPlayer p, FieldPosition pos) => p.Aptitude(pos) * 1e6 + p.AptitudeExp(pos);

    [Fact]
    public void Match_GrowsAptitudeOfPlayedPosition_Only()
    {
        var p = new DevelopingPlayer { Id = 1, Grade = 2 };
        var before = AptTotal(p, FieldPosition.Shortstop);
        var games = Enumerable.Range(0, 30).Select(_ => GameWith(new FieldingOutsLine(1, FieldPosition.Shortstop, 27)));
        foreach (var g in games)
            MatchGrowthModel.ApplyFieldingAptitude(g, managerIsAway: false, isOfficial: true, new[] { p },
                10, Calendar, Stages, C);
        Assert.True(AptTotal(p, FieldPosition.Shortstop) > before);
        Assert.True(p.Aptitude(FieldPosition.Shortstop) > 50, "30試合フルで守れば目に見えて上がる");
        Assert.Equal(50, p.Aptitude(FieldPosition.SecondBase));
        Assert.Equal(0.0, p.AptitudeExp(FieldPosition.SecondBase));
    }

    [Fact]
    public void Match_ExpScalesWithOuts_AndPracticeIsHalf()
    {
        double ExpAfter(int outs, bool official)
        {
            var p = new DevelopingPlayer { Id = 1, Grade = 2 };
            MatchGrowthModel.ApplyFieldingAptitude(GameWith(new FieldingOutsLine(1, FieldPosition.LeftField, outs)),
                false, official, new[] { p }, 10, Calendar, Stages, C);
            return p.AptitudeExp(FieldPosition.LeftField);
        }
        var full = ExpAfter(27, true);
        Assert.True(full > 0);
        Assert.Equal(full / 3.0, ExpAfter(9, true), 9);
        Assert.Equal(full * C.MatchAptitudePracticeWeight, ExpAfter(27, false), 9);
    }

    [Fact]
    public void Match_IgnoresOtherSideAndUnknownIds()
    {
        var p = new DevelopingPlayer { Id = 1, Grade = 2 };
        var r = new GameResult
        {
            AwayName = "相手", HomeName = "自校", AwayRuns = 0, HomeRuns = 1,
            InningsPlayed = 9, TotalPitches = 250, PitcherChanges = 0,
            AwayFieldingOuts = new[] { new FieldingOutsLine(1, FieldPosition.Catcher, 27) },
            HomeFieldingOuts = new[] { new FieldingOutsLine(99, FieldPosition.Catcher, 27) },
        };
        MatchGrowthModel.ApplyFieldingAptitude(r, false, true, new[] { p }, 10, Calendar, Stages, C);
        Assert.Equal(0.0, p.AptitudeExp(FieldPosition.Catcher));
    }

    // ===== ③試合の記録 =====

    private static Team TeamWithIds(string name, int idBase)
    {
        var slots = new[]
        {
            FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
            FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
        };
        var order = slots.Select((pos, i) => new Player { Name = name + i, Position = pos, SourceId = idBase + i }).ToList();
        order.Add(new Player
        {
            Name = name + "P", Position = FieldPosition.Pitcher, SourceId = idBase + 9,
            Pitching = new PitcherAttributes { MaxVelocityKmh = 135, Control = 50, StaminaPitches = 140, PitchRank = 50 },
        });
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }

    [Fact]
    public void Game_RecordsFieldingOuts_PerPlayerAndPosition()
    {
        var r = GameEngine.Play(TeamWithIds("A", 100), TeamWithIds("H", 200), new GameContext(), new Xoshiro256Random(7));
        var totalOuts = r.AwayPitching.Sum(l => l.Outs);
        Assert.Equal(9, r.AwayFieldingOuts.Count);                 // 交代なし＝9人×各自の位置
        Assert.All(r.AwayFieldingOuts, l => Assert.Equal(totalOuts, l.Outs));
        Assert.Contains(r.AwayFieldingOuts, l => l.PlayerId == 104 && l.Position == FieldPosition.Shortstop);
        Assert.Contains(r.AwayFieldingOuts, l => l.PlayerId == 109 && l.Position == FieldPosition.Pitcher);
    }

    [Fact]
    public void Game_FieldingOutsDoNotChangeTheGame()
    {
        // 観測のみ＝同シードで同じ試合（記録の有無に関わらず決定論）。
        var a = GameEngine.Play(TeamWithIds("A", 100), TeamWithIds("H", 200), new GameContext(), new Xoshiro256Random(11));
        var b = GameEngine.Play(TeamWithIds("A", 100), TeamWithIds("H", 200), new GameContext(), new Xoshiro256Random(11));
        Assert.Equal(a.TotalPitches, b.TotalPitches);
        Assert.Equal(a.AwayFieldingOuts, b.AwayFieldingOuts);
    }

    // ===== ④古いセーブの置き換え =====

    [Fact]
    public void LegacyMenus_AreMigrated_AndMerged()
    {
        var json = new JsonObject()
            .Add("preset", "Custom")
            .Add("allocations", new JsonArray()
                .Add(new JsonObject().Add("menu", "DefenseSS").Add("min", 30))
                .Add(new JsonObject().Add("menu", "Defense1B").Add("min", 20))
                .Add(new JsonObject().Add("menu", "DefenseC").Add("min", 10))
                .Add(new JsonObject().Add("menu", "DefenseOutfield").Add("min", 40))
                .Add(new JsonObject().Add("menu", "Batting").Add("min", 50)));
        var plan = DevelopingPlayerSaves.TrainingPlanFromJson(json);
        Assert.Equal(50, plan.Allocations.Single(a => a.Menu == TrainingMenu.InfieldDefense).Minutes);
        Assert.Equal(10, plan.Allocations.Single(a => a.Menu == TrainingMenu.CatcherDefense).Minutes);
        Assert.Equal(40, plan.Allocations.Single(a => a.Menu == TrainingMenu.OutfieldDefense).Minutes);
        Assert.Equal(50, plan.Allocations.Single(a => a.Menu == TrainingMenu.Batting).Minutes);
    }

    [Fact]
    public void LegacyDefense_GoesToPlayersHomeGroup()
    {
        var outfielder = new DevelopingPlayer();
        outfielder.SetAptitude(FieldPosition.CenterField, 70);
        Assert.Equal(TrainingMenu.OutfieldDefense, TrainingMenuMigration.FromLegacyName("Defense", outfielder));
        var catcher = new DevelopingPlayer();
        catcher.SetAptitude(FieldPosition.Catcher, 70);
        Assert.Equal(TrainingMenu.CatcherDefense, TrainingMenuMigration.FromLegacyName("Defense", catcher));
        Assert.Null(TrainingMenuMigration.FromLegacyName("Batting", catcher));
    }

    [Fact]
    public void Presets_UsePlayersHomeDefenseMenu()
    {
        var catcher = new DevelopingPlayer();
        catcher.SetAptitude(FieldPosition.Catcher, 70);
        var alloc = TrainingPresets.Resolve(new TrainingPlan { Preset = TrainingPreset.DefenseFocus }, 300, catcher, null);
        Assert.Contains(alloc, a => a.Menu == TrainingMenu.CatcherDefense && a.Minutes > 0);
        Assert.DoesNotContain(alloc, a => a.Menu == TrainingMenu.InfieldDefense);
        // 就いている位置があればそれのグループ。
        var assigned = TrainingPresets.Resolve(new TrainingPlan { Preset = TrainingPreset.DefenseFocus }, 300,
            catcher, FieldPosition.LeftField);
        Assert.Contains(assigned, a => a.Menu == TrainingMenu.OutfieldDefense);
    }

    [Fact]
    public void LineupMemory_PositionOf_StarterDhAndBench()
    {
        var ids = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
        var pos = new[]
        {
            FieldPosition.CenterField, FieldPosition.SecondBase, FieldPosition.DesignatedHitter, FieldPosition.FirstBase,
            FieldPosition.ThirdBase, FieldPosition.LeftField, FieldPosition.RightField, FieldPosition.Catcher,
            FieldPosition.Shortstop,
        };
        var m = new LineupMemory(ids, pos, StartingPitcherId: 20);
        Assert.Equal(FieldPosition.CenterField, m.PositionOf(1));
        Assert.Equal(FieldPosition.DesignatedHitter, m.PositionOf(3));  // DH＝守備グループなし＝控え扱い
        Assert.Equal(FieldPosition.Pitcher, m.PositionOf(20));          // DH制の先発投手
        Assert.Null(m.PositionOf(30));                                  // 控え
    }

    [Fact]
    public void LineupMemory_PositionOf_TwoWayStarterIsAPitcherNotADh()
    {
        var ids = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
        var pos = new[]
        {
            FieldPosition.CenterField, FieldPosition.SecondBase, FieldPosition.DesignatedHitter, FieldPosition.FirstBase,
            FieldPosition.ThirdBase, FieldPosition.LeftField, FieldPosition.RightField, FieldPosition.Catcher,
            FieldPosition.Shortstop,
        };
        var m = new LineupMemory(ids, pos, StartingPitcherId: 3);   // 投手兼DH（大谷ルール・issue #2361）
        Assert.Equal(FieldPosition.Pitcher, m.PositionOf(3));
    }
}
