using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using Xunit;
using NationModel = KokoSim.Engine.Nation.Nation;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 始めるときの強さ（体験版だけ選べる・issue #2288／#2298）。弱小は今までどおり（上書きしない）、中堅・強豪は
/// 新設校の1年生10人の才能中心と開始名声を上げる。才能中心は県の大きさ（県大会の出場校数）の3段で決まる
/// （1年目の春季県大会の実測で校正・値と表は data/coefficients.yaml の start_strength:）。
/// </summary>
public sealed class StartStrengthTests
{
    private static readonly StartStrengthCoefficients C = new();
    private static readonly RosterCoefficients Roster = new();
    private static readonly TeamStrengthCoefficients Team = new();

    /// <summary>新設校の初年度（Unity の RosterService.Build と同じ: 1年生だけ・人数固定10）。</summary>
    private const int NewSchoolIntake = 10;

    /// <summary>各段の代表の出場校数（滋賀57・岩手70台・神奈川200前後）。</summary>
    private static readonly int[] Sizes = { 57, 80, 200 };

    [Fact]
    public void Weak_OverridesNothing()
    {
        // 弱小＝製品版と同じ開始。才能中心も名声も上書きしない（呼び手が今までどおりの既定を使う）。
        foreach (var n in Sizes) Assert.Null(StartStrengths.TalentCenter(StartStrength.Weak, C, n));
        Assert.Null(StartStrengths.Fame(StartStrength.Weak, C));
    }

    [Theory]
    [InlineData(1, PrefectureSize.Small)]
    [InlineData(60, PrefectureSize.Small)]
    [InlineData(61, PrefectureSize.Medium)]
    [InlineData(119, PrefectureSize.Medium)]
    [InlineData(120, PrefectureSize.Large)]
    [InlineData(288, PrefectureSize.Large)]
    public void SizeOf_SplitsAtTheConfiguredSchoolCounts(int schools, PrefectureSize expected)
        => Assert.Equal(expected, StartStrengths.SizeOf(schools, C));

    [Fact]
    public void Values_AreTheDecidedOnes()
    {
        // 決めた値のまま（強豪は issue #2365 案B・中堅は 2026-12-30 に一律8下げた）。人数の約束そのものは下の CappedShare_… が数える。
        Assert.Equal(64.0, C.MiddleTalentCenterSmall);
        Assert.Equal(72.0, C.MiddleTalentCenterMedium);
        Assert.Equal(76.0, C.MiddleTalentCenterLarge);
        Assert.Equal(80.0, C.StrongTalentCenterSmall);
        Assert.Equal(84.0, C.StrongTalentCenterMedium);
        Assert.Equal(86.0, C.StrongTalentCenterLarge);
    }

    /// <summary>
    /// 才能中心84・86で、1年生の総合力が上限（TalentMax）に張り付く割合が10人中3人（＋端数）以下（issue #2365）。
    /// 総合力は ProspectGenerator の中の「clamp(N(才能中心−入学時の下げ, TalentSd), TalentMin, TalentMax)」と同じ決め方で
    /// 1万回引いて数える（今の係数で86は約3.1人・84は約2.3人）。
    /// </summary>
    [Theory]
    [InlineData(84.0)]
    [InlineData(86.0)]
    public void CappedShare_AtTheDecidedTalentCenters_IsAboutThreeOfTen(double talentCenter)
    {
        var rng = new Xoshiro256Random(2365);
        var mean = talentCenter - Roster.IntakeDropFor(talentCenter);
        const int n = 10000;
        var capped = 0;
        for (var i = 0; i < n; i++)
        {
            var total = MathUtil.Clamp(rng.NextGaussian(mean, Roster.TalentSd), Roster.TalentMin, Roster.TalentMax);
            if (total >= Roster.TalentMax) capped++;
        }
        var perTen = capped * (double)NewSchoolIntake / n;
        Assert.InRange(perTen, 1.0, 3.3);
    }

    [Fact]
    public void SummerFieldSize_UsesTheRegion_NotTheWholePrefecture()
    {
        // 北海道は夏が南北2区画＝区画の校数を数える（県全体ではない）。北北海道の支部（旭川=1）と南北海道の支部（札幌=0）に分けて置く。
        var prefs = Enumerable.Range(0, 47).Select(i => new Prefecture(i, $"県{i}", 0)).ToList();
        var schools = new List<School>();
        var id = 0;
        for (var i = 0; i < 78; i++) schools.Add(new School { Id = id++, Name = $"北{i}", PrefectureId = 0, DistrictId = 1, Strength = 50 });
        for (var i = 0; i < 131; i++) schools.Add(new School { Id = id++, Name = $"南{i}", PrefectureId = 0, DistrictId = 0, Strength = 50 });
        for (var i = 0; i < 70; i++) schools.Add(new School { Id = id++, Name = $"岩{i}", PrefectureId = 2, Strength = 50 });
        var nation = new NationModel(prefs, schools);

        Assert.Equal(79, StartStrengths.SummerFieldSize(nation, 0, 1));
        Assert.Equal(132, StartStrengths.SummerFieldSize(nation, 0, 0));
        Assert.Equal(71, StartStrengths.SummerFieldSize(nation, 2, null));

        // 北海道は校数（南=大）でなく固定の段（中）。他の県は校数どおり。
        Assert.Equal(PrefectureSize.Medium, StartStrengths.SizeFor(nation, 0, 1, C));
        Assert.Equal(PrefectureSize.Medium, StartStrengths.SizeFor(nation, 0, 0, C));
        Assert.Equal(PrefectureSize.Medium, StartStrengths.SizeFor(nation, 2, null, C));
        // 固定を外す（負）と校数どおり＝南は大。
        var free = new StartStrengthCoefficients { HokkaidoRegionSize = -1 };
        Assert.Equal(PrefectureSize.Large, StartStrengths.SizeFor(nation, 0, 0, free));
    }

    /// <summary>
    /// 実際の全国（実ゲームと同じ県内地区の計画・支部の重みつき）で、北海道の南北の校数と段を固定する（issue #2601）。
    /// 支部の重みや生成を変えて校数が動いたら赤＝段の決め方を見直す合図。
    /// </summary>
    [Fact]
    public void RealNation_Hokkaido_RegionSizes_AreFixed()
    {
        var dataDir = Path.GetDirectoryName(TestData.Find("prefectures.yaml"))!;
        var formatDir = Path.Combine(dataDir, "pref-formats");
        var table = KokoSim.Config.PrefectureTableLoader.LoadFromFile(Path.Combine(dataDir, "prefectures.yaml"));
        var texts = Directory.GetFiles(formatDir, "*.yaml")
            .Where(p => Path.GetFileName(p) != "regional-tournaments.yaml").Select(File.ReadAllText).ToList();
        var vocab = KokoSim.Config.SchoolNamesLoader.LoadFromFile(TestData.Find("school-names.yaml"));
        // NationService（Unity）と同じ: 固定シード2026・純パーサの計画と重み。
        var nation = NationGenerator.Generate(vocab, new NationCoefficients(), new Xoshiro256Random(2026),
            PrefFormatDistrictParser.BuildPlan(texts), PrefFormatDistrictParser.BuildWeights(texts));

        // 区画の添字: 0=北北海道・1=南北海道（SummerRegions.NewGameSplitNames）。校数は自校を含む。
        var north = StartStrengths.SummerFieldSize(nation, 0, SummerRegions.NewGameDistrictId(0, 0));
        var south = StartStrengths.SummerFieldSize(nation, 0, SummerRegions.NewGameDistrictId(0, 1));
        Assert.Equal(78, north);
        Assert.Equal(131, south);
        Assert.Equal(PrefectureSize.Medium, StartStrengths.SizeFor(nation, 0, SummerRegions.NewGameDistrictId(0, 0), C));
        Assert.Equal(PrefectureSize.Medium, StartStrengths.SizeFor(nation, 0, SummerRegions.NewGameDistrictId(0, 1), C));
        // 固定を外すと校数どおり南だけ大（＝#2601 の症状）。
        Assert.Equal(PrefectureSize.Large, StartStrengths.SizeFor(nation, 0, SummerRegions.NewGameDistrictId(0, 1), new StartStrengthCoefficients { HokkaidoRegionSize = -1 }));
    }

    [Fact]
    public void Levels_AreOrdered_InEverySize()
    {
        foreach (var n in Sizes)
        {
            var mid = StartStrengths.TalentCenter(StartStrength.Middle, C, n)!.Value;
            var strong = StartStrengths.TalentCenter(StartStrength.Strong, C, n)!.Value;
            Assert.True(Roster.TalentCenterDefault < mid && mid < strong, $"{n}校: 中堅 {mid} / 強豪 {strong}");
        }
        var midFame = StartStrengths.Fame(StartStrength.Middle, C)!.Value;
        var strongFame = StartStrengths.Fame(StartStrength.Strong, C)!.Value;
        Assert.True(0 < midFame && midFame < strongFame && strongFame <= 100);
    }

    [Fact]
    public void BiggerPrefectures_StartStronger_ButNeverAboveTheCap()
    {
        // 大きい県ほど8強・優勝に要る勝ち数が多い＝同じ立ち位置にするには強く始める（issue #2298）。
        // 1年生が規格外にならないよう、強豪の大きい県を上限にする（オーナー決定）。
        foreach (var level in new[] { StartStrength.Middle, StartStrength.Strong })
        {
            var centers = Sizes.Select(n => StartStrengths.TalentCenter(level, C, n)!.Value).ToList();
            Assert.True(centers[0] <= centers[1] && centers[1] <= centers[2], $"{level}: {string.Join("/", centers)}");
            Assert.All(centers, x => Assert.True(x <= C.StrongTalentCenterLarge, $"{level}: 才能中心 {x} が上限 {C.StrongTalentCenterLarge} を超えた"));
        }
    }

    [Fact]
    public void Fame_SitsInTheChosenBand()
    {
        // 開始名声は強さ相応＝中堅は D 帯、強豪は C 帯。
        Assert.Equal(Tier.D, Tiers.FromStrength(StartStrengths.Fame(StartStrength.Middle, C)!.Value));
        Assert.Equal(Tier.C, Tiers.FromStrength(StartStrengths.Fame(StartStrength.Strong, C)!.Value));
    }

    /// <summary>
    /// 中堅と強豪は、始めたときの総合で見て分かるだけ違う（2026-12-30 オーナー決定）。前は中くらいの県で 2 しか違わず、
    /// 強さ選択の6角形がほとんど同じ形だった。
    /// </summary>
    [Theory]
    [InlineData(57, 8.0)]
    [InlineData(80, 5.0)]
    [InlineData(200, 4.0)]
    public void Middle_IsVisiblyWeakerThanStrong(int schools, double atLeast)
    {
        double Mean(StartStrength level) => Enumerable.Range(0, 200)
            .Average(i => TeamStrengthProfile.Compute(Build(StartStrengths.TalentCenter(level, C, schools), 0x3012UL + (ulong)i), Team).Overall);
        var gap = Mean(StartStrength.Strong) - Mean(StartStrength.Middle);
        Assert.True(gap >= atLeast, $"{schools}校: 差 {gap:F1}");
    }

    [Fact]
    public void StrongerLevels_GiveStrongerRosters()
    {
        // 段と県の大きさで変わるのは才能中心だけ＝部員の強さ（選手層抜きの総合の平均）がその順に並ぶ。
        var weak = MeanFive(null);
        var mid = MeanFive(StartStrengths.TalentCenter(StartStrength.Middle, C, 57));
        var strong = MeanFive(StartStrengths.TalentCenter(StartStrength.Strong, C, 57));
        var strongLarge = MeanFive(StartStrengths.TalentCenter(StartStrength.Strong, C, 200));
        Assert.True(weak < mid && mid < strong && strong < strongLarge, $"{weak:F1} < {mid:F1} < {strong:F1} < {strongLarge:F1}");
    }

    private static List<DevelopingPlayer> Build(double? talentCenter, ulong seed)
    {
        var rng = new Xoshiro256Random(seed);
        var list = ProspectGenerator.Intake(1, Roster, rng, talentCenter: talentCenter, fixedCount: NewSchoolIntake).ToList();
        foreach (var p in list) p.Grade = 1;
        return list;
    }

    /// <summary>
    /// 選手層を除いた5指標の総合（重みを5つで正規化し、同じリーグ標準化を通す）。1年生10人だけの新設校は控えが居らず
    /// 選手層が0近くに張り付くので、その分を除いて「部員の強さ」を測る物差し。画面の総合ランクには使わない。
    /// </summary>
    private static double OverallWithoutDepth(TeamStrength s)
    {
        var wsum = Team.BattingWeight + Team.PitchingWeight + Team.DefenseWeight + Team.MobilityWeight + Team.MentalWeight;
        var raw = (s.Batting * Team.BattingWeight + s.Pitching * Team.PitchingWeight + s.Defense * Team.DefenseWeight
                   + s.Mobility * Team.MobilityWeight + s.Mental * Team.MentalWeight) / wsum;
        return Math.Clamp(raw * Team.OverallScale + Team.OverallOffset, 0.0, 100.0);
    }

    private static double MeanFive(double? talentCenter)
    {
        var sum = 0.0;
        for (var i = 0; i < 100; i++)
        {
            var s = TeamStrengthProfile.Compute(Build(talentCenter, 0x2298_0000UL + (ulong)i), Team);
            sum += OverallWithoutDepth(s);
        }
        return sum / 100;
    }
}
