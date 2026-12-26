using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Config;

/// <summary>
/// data/coefficients.yaml → エンジン設定オブジェクトの読込検証（不変条件#1/#4 のデータ駆動を担保）。
/// </summary>
public sealed class CoefficientsLoaderTests
{
    [Fact]
    public void ParsesInlineYaml()
    {
        const string yaml = """
            version: 1
            aerodynamics:
              drag_coefficient: 0.33
              lift_coefficient_per_spin_factor: 0.9
            mound:
              release_to_plate_distance_m: 16.5
            pitching:
              control_to_sigma:
                intercept_cm: 28.0
                slope_cm_per_point: 0.20
                min_sigma_cm: 3.0
            """;

        var bundle = CoefficientsLoader.Parse(yaml);

        Assert.Equal(1, bundle.Version);
        Assert.Equal(0.33, bundle.Aerodynamics.DragCoefficient, 6);
        Assert.Equal(0.9, bundle.Aerodynamics.LiftCoefficientPerSpinFactor, 6);
        Assert.Equal(16.5, bundle.Mound.ReleaseToPlateDistanceM, 6);
        Assert.Equal(28.0, bundle.Pitching.ControlSigmaInterceptCm, 6);
        Assert.Equal(0.20, bundle.Pitching.ControlSigmaSlopeCmPerPoint, 6);
        Assert.Equal(0.03, bundle.Pitching.ControlSigmaMeters(140), 6); // 下限 3cm
    }

    [Fact]
    public void ParsesWeatherBlock()
    {
        // Issue #120/#803/#971: weather ブロック（base＋月別の表）が読めること。ブロック無しなら null（無効・従来挙動）。
        // months を省略した場合は月別の既定表（WeatherModel.DefaultMonths）へ丸ごと差し替わる。
        const string yaml = """
            version: 1
            aerodynamics:
              drag_coefficient: 0.35
            mound:
              release_to_plate_distance_m: 16.5
            pitching:
              control_to_sigma:
                intercept_cm: 28.0
                slope_cm_per_point: 0.20
                min_sigma_cm: 3.0
            weather:
              base:
                enabled: true
                mean_temperature_c: 32.0
                density_damping: 0.5
                fatigue_pitch_reference_reduction_fraction: 0.10
            """;

        var bundle = CoefficientsLoader.Parse(yaml);
        Assert.NotNull(bundle.Weather);
        Assert.True(bundle.Weather!.Base.Enabled);
        Assert.Equal(32.0, bundle.Weather.Base.MeanTemperatureC, 6);
        Assert.Equal(0.5, bundle.Weather.Base.DensityDamping, 6);
        Assert.Equal(0.10, bundle.Weather.Base.FatiguePitchReferenceReductionFraction, 6);
        // months を書かなかったので月別の既定表がそのまま入る。
        Assert.Equal(KokoSim.Engine.Match.Game.WeatherModel.DefaultMonths, bundle.Weather.Months);

        // weather ブロック無し → null（従来挙動）。
        var noWeather = CoefficientsLoader.Parse("""
            version: 1
            aerodynamics: { drag_coefficient: 0.35 }
            mound: { release_to_plate_distance_m: 16.5 }
            pitching:
              control_to_sigma: { intercept_cm: 28.0, slope_cm_per_point: 0.20, min_sigma_cm: 3.0 }
            """);
        Assert.Null(noWeather.Weather);
    }

    [Fact]
    public void ParsesPersistentRoster()
    {
        const string yaml = """
            version: 1
            persistent_roster:
              cohort_size: 13
              freshman_gap: 9.5
              phenom_spike_rate_per_school_year: 0.002
              phenom_main_min: 88
              phenom_support_max: 84
            """;

        var bundle = CoefficientsLoader.Parse(yaml);

        Assert.Equal(13, bundle.PersistentRoster.CohortSize);
        Assert.Equal(9.5, bundle.PersistentRoster.FreshmanGap, 6);
        Assert.Equal(0.002, bundle.PersistentRoster.Phenom.SpikeRatePerSchoolYear, 6);
        Assert.Equal(88, bundle.PersistentRoster.Phenom.MainMin);
        Assert.Equal(84, bundle.PersistentRoster.Phenom.SupportMax);
    }

    [Fact]
    public void ParsesFieldersChoiceProb()
    {
        const string yaml = """
            version: 1
            baserunning:
              fielders_choice_prob: 0.07
            """;

        var bundle = CoefficientsLoader.Parse(yaml);

        Assert.Equal(0.07, bundle.Baserunning.FieldersChoiceProb, 6);
    }

    [Fact]
    public void ParsesTrainingTimeBudget()
    {
        const string yaml = """
            version: 1
            training:
              reference_week_minutes: 360
              default_budget_minutes: 420
            """;

        var bundle = CoefficientsLoader.Parse(yaml);

        Assert.Equal(360, bundle.Training.ReferenceWeekMinutes);
        Assert.Equal(420, bundle.Training.DefaultBudgetMinutes);
    }

    [Fact]
    public void OmittedSections_FallBackToDefaults()
    {
        var bundle = CoefficientsLoader.Parse("version: 1");

        Assert.Equal(new Aerodynamics().DragCoefficient, bundle.Aerodynamics.DragCoefficient);
        Assert.Equal(new MoundGeometry().ReleaseToPlateDistanceM, bundle.Mound.ReleaseToPlateDistanceM);
    }

    /// <summary>
    /// リポジトリの <c>coefficients.yaml</c> が読めて、読んだ係数が全体として筋の通る形になる。
    /// 個々の値を書き写して比べることはしない（綴り違い＝<see cref="CoefficientsYamlKeysAreBoundTests"/>、
    /// 値がモデルへ届くこと＝<see cref="CoefficientsYamlValuesReachModelTests"/>、C#既定との一致＝<see cref="CoefficientsDefaultsConsistencyTests"/>）。
    /// </summary>
    [Fact]
    public void LoadsRepositoryCoefficientsFile()
    {
        var path = TestData.Find("coefficients.yaml");
        var bundle = CoefficientsLoader.LoadFromFile(path);

        // 読み込んだ係数で 145km/h・2200rpm を解くと妥当な弾道になる
        var traj = PitchSimulator.Simulate(
            new PitchSpec { SpeedKmh = 145, SpinRadPerSec = PitchSpec.BackspinFromRpm(2200) },
            bundle.Aerodynamics, bundle.Mound);
        Assert.InRange(traj.InducedVerticalBreakM, 0.30, 0.55);

        // 走者の物理（Issue #316）: 打者走者側（fielding）と同値でなければならない。
        Assert.Equal(bundle.Fielding.RunningTopSpeedFactor, bundle.Baserunning.RunnerTopSpeedFactor, 6);
        Assert.Equal(bundle.Fielding.BaseTurnSeconds, bundle.Baserunning.RunnerBaseTurnSeconds, 6);

        // 性格（設計書23 §1）: 種になるタイプの数（既存8タイプ＋出にくいマスの5タイプ・Q44）。
        Assert.Equal(13, bundle.Personalities.Profiles.Count(p => p.SpawnWeight > 0));

        // 買えるもの（Issue #128 とその拡張）: 全部を最大まで買っても練習効率・週練習時間は
        // Lv4包絡 (1.49 / 440分・issue #865) のまま＝ #115 の校正が保たれる。
        Assert.Equal(10, bundle.Facilities.Facilities.Count);
        var maxSet = new KokoSim.Engine.Season.FacilitySet();
        foreach (var f in bundle.Facilities.Facilities) maxSet.SetLevel(f.Id, f.MaxLevel);
        var (coefAdd, budgetAdd) = bundle.Facilities.Aggregate(maxSet);
        Assert.Equal(0.49, coefAdd, 3);
        Assert.Equal(140, budgetAdd);
    }
}
