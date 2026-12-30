using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Tests.Saves;
using Xunit;

namespace KokoSim.Engine.Tests.Career;

/// <summary>
/// issue #641: 転任しても部員は学校に残す。旧校は AI校として全国に残り（旧部員もそこに在籍）、
/// 転任先 AI校の部員を自校が引き継ぎ、転任先は全国から外れる（大会に二重出場しない）。
/// </summary>
public sealed class SchoolTransferTests
{
    private const int Year = 4;
    private const ulong Seed = 0xC0FFEEUL;

    private static List<DevelopingPlayer> ManagerRoster()
        => SaveTestFixtures.BuildManagerRoster().Where(p => !p.IsRetired).ToList();

    private static DepartingSchool NewSchool(List<DevelopingPlayer> roster)
        => new("智弁神奈川", 13, null, 55.0);

    private static School TargetIn(KokoSim.Engine.Nation.Nation nation, int pref = 13)
        => nation.InPrefecture(pref).First();

    // ===== 変換 =====

    [Fact]
    public void ToAiPlayer_KeepsIdentityAbilitiesAndAptitudes()
    {
        var dp = ManagerRoster()[3];
        var ai = TransferRosterConversion.ToAiPlayer(dp, Year);

        Assert.Equal(dp.Id, ai.Id);
        Assert.Equal(dp.Id, ai.Snapshot.SourceId);
        Assert.Equal(dp.Name, ai.Snapshot.Name);
        Assert.Equal(dp.Grade, ai.Grade);
        Assert.Equal(Year - (dp.Grade - 1), ai.EnrollmentYearIndex);
        Assert.Equal(dp.Level(AbilityKind.Contact), ai.Snapshot.Contact);
        Assert.Equal(dp.Level(AbilityKind.Fielding), ai.Snapshot.Fielding);   // 適性を掛ける前の地力
        foreach (var pos in AptitudeRoller.AllPositions)
            Assert.Equal(dp.Aptitude(pos), ai.Aptitude(pos));
    }

    /// <summary>イップスで下げた能力は、一時的な不調として戻してから AI校へ渡す（#3002-3）。控えの無い旧セーブも落ちない。</summary>
    [Theory]
    [InlineData(AbilityKind.Control)]
    [InlineData(AbilityKind.ThrowAccuracy)]
    public void ToAiPlayer_RestoresAbilityLoweredByYips(AbilityKind k)
    {
        var dp = ManagerRoster()[3];
        dp.SetLevel(k, 40);
        dp.RaiseCap(k, 60);
        var before = dp.Level(k);
        dp.SetLevel(k, before - 5);
        dp.HasYips = true;
        dp.YipsAbility = k;
        dp.YipsDrop = 5;

        var healthy = dp.Clone();
        healthy.SetLevel(k, before);
        healthy.HasYips = false;
        healthy.YipsAbility = null;
        healthy.YipsDrop = 0;

        var snap = TransferRosterConversion.ToAiPlayer(dp, Year).Snapshot;
        var expected = TransferRosterConversion.ToAiPlayer(healthy, Year).Snapshot;
        Assert.Equal(expected.Pitching.Control, snap.Pitching.Control);
        Assert.Equal(expected.ThrowAccuracy, snap.ThrowAccuracy);
        Assert.True(dp.HasYips);   // 元の育成選手は触らない
    }

    [Fact]
    public void ToAiPlayer_LegacyYipsWithoutRecord_DoesNotThrow()
    {
        var dp = ManagerRoster()[3];
        dp.HasYips = true;
        dp.YipsAbility = null;
        dp.YipsDrop = 0;
        TransferRosterConversion.ToAiPlayer(dp, Year);
    }

    /// <summary>
    /// 往復（自校→AI校→自校）で、AI校が持つ情報（氏名・学年・利き・能力・適性・球種）は保たれる。
    /// 持たない情報（才能上限など）は推定で埋まり、上限は現在値＋2 を下回らない。
    /// </summary>
    [Fact]
    public void RoundTrip_PreservesWhatAiPlayersCarry()
    {
        var original = ManagerRoster();
        var ai = TransferRosterConversion.ToAiRoster(900, original, Year);
        var (back, _) = TransferRosterConversion.ToManagerRoster(ai, 1000, Seed);

        foreach (var dp in original)
        {
            var b = back.Single(x => x.Name == dp.Name);
            Assert.Equal(dp.Grade, b.Grade);
            Assert.Equal(dp.Throws, b.Throws);
            Assert.Equal(dp.Bats, b.Bats);
            foreach (var k in new[] { AbilityKind.Contact, AbilityKind.Power, AbilityKind.Discipline,
                         AbilityKind.Speed, AbilityKind.ArmStrength, AbilityKind.Fielding, AbilityKind.Catching,
                         AbilityKind.Control, AbilityKind.PitchRank, AbilityKind.Stuff, AbilityKind.Bunt,
                         AbilityKind.Steal, AbilityKind.Baserunning, AbilityKind.ThrowAccuracy,
                         AbilityKind.LaunchTendency })
                Assert.True(dp.Level(k) == b.Level(k), $"{dp.Name} {k}: {dp.Level(k)} → {b.Level(k)}");
            // 球速・スタミナは km/h・目安球数を経由する（逆変換は四捨五入）。
            Assert.InRange(b.Level(AbilityKind.Velocity), dp.Level(AbilityKind.Velocity) - 1, dp.Level(AbilityKind.Velocity) + 1);
            Assert.InRange(b.Level(AbilityKind.Stamina), dp.Level(AbilityKind.Stamina) - 1, dp.Level(AbilityKind.Stamina) + 1);
            foreach (var pos in AptitudeRoller.AllPositions) Assert.Equal(dp.Aptitude(pos), b.Aptitude(pos));
            Assert.Equal(dp.LearnedPitches.Select(p => p.Type), b.LearnedPitches.Select(p => p.Type));
            foreach (var k in new[] { AbilityKind.Contact, AbilityKind.Control, AbilityKind.Speed })
                Assert.True(b.Cap(k) >= b.Level(k) + 2, $"{b.Name} {k}: cap {b.Cap(k)} < level {b.Level(k)}+2");
        }
    }

    [Fact]
    public void ToManagerRoster_IsDeterministic_AndNumbersFromCounter()
    {
        var ai = TransferRosterConversion.ToAiRoster(900, ManagerRoster(), Year);
        var (a, nextA) = TransferRosterConversion.ToManagerRoster(ai, 500, Seed);
        var (b, _) = TransferRosterConversion.ToManagerRoster(ai, 500, Seed);

        Assert.Equal(Enumerable.Range(500, a.Count), a.Select(p => p.Id));
        Assert.Equal(500 + a.Count, nextA);
        Assert.Equal(a.Select(p => (p.Name, p.GrowthType, p.Personality, p.Cap(AbilityKind.Power))),
            b.Select(p => (p.Name, p.GrowthType, p.Personality, p.Cap(AbilityKind.Power))));
        Assert.Contains(a, p => p.IsCaptain);
        Assert.Contains(a, p => p.UniformNumber > 0);
    }

    /// <summary>引き継いだ部員は学年に応じた対左経験を持ち（全員0にならない）、同じ入力なら同じ値（issue #2486）。</summary>
    [Fact]
    public void ToManagerRoster_GivesLeftExperienceByGrade_Deterministically()
    {
        var nation = SaveTestFixtures.BuildNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var byGrade = new Dictionary<int, List<double>> { [1] = new(), [3] = new() };
        foreach (var school in nation.Schools.Take(40))
        {
            var r = rosters.GetOrBootstrap(school, Year);
            var (a, _) = TransferRosterConversion.ToManagerRoster(r, 1, Seed);
            var (b, _) = TransferRosterConversion.ToManagerRoster(r, 1, Seed);
            Assert.Equal(a.Select(p => p.LeftExperiencePa), b.Select(p => p.LeftExperiencePa));
            Assert.Equal(a.Select(p => p.AbilityGrowthAptitude(AbilityKind.Contact)),
                b.Select(p => p.AbilityGrowthAptitude(AbilityKind.Contact)));
            foreach (var p in a)
                if (byGrade.ContainsKey(p.Grade)) byGrade[p.Grade].Add(p.LeftExperiencePa);
        }
        Assert.True(byGrade[1].Average() > 5, $"1年 {byGrade[1].Average():F1}");
        Assert.True(byGrade[3].Average() > byGrade[1].Average() + 10,
            $"1年 {byGrade[1].Average():F1} / 3年 {byGrade[3].Average():F1}");
    }

    /// <summary>
    /// 対左経験と伸びやすさを足しても、前からある推定値は1つも変わらない（issue #2486 の完了条件2）。
    /// 期待値は #2486 の<b>前</b>のコード（main の ddfe4130）で同じ入力から取った値。乱数の状態（変換後の xoshiro の
    /// 4語と Box-Muller の予備の有無）も固定するので、Fork をやめて親の列から直接引く書き方に変えると、列の途中でも
    /// 末尾でも赤になる。入力は手で組んだ3人＝全国の生成を変えてもこの値は動かない。
    /// <see cref="RosterCoefficients"/> の成長・上限の係数を調整したときだけ、出力の行を貼り直す。
    /// issue #3065: 怪物の足の上限の圧縮免除・晩成の精神力とリードの上乗せ・リードの野球脳相関を入れたので上限の列だけ変わった（乱数の状態は不変）。
    /// issue #3447: 精神力の上限の余白を10広げたので、精神力の上限だけ変わった（ほかの値も乱数の状態も不変）。
    /// </summary>
    [Fact]
    public void ToDevelopingPlayer_KeepsEveryEarlierInferredValue()
    {
        var expected = new[]
        {
            "Late/Late/Standard/Late 1.317077485/0.745984214/1.148116658 51.788673932 52,36,50,67,49,87,77,79,77,85,54,79,65,83,76,97,75 70/55 39ad1ea621ed5974-7c6d5d10302571b2-548c5920ee5e0a0d-e4acd2f5a8c842c0+",
            "Early/Standard/Early/Early 1.022383199/0.736680003/0.763023802 37.752846625 78,51,50,68,58,67,58,58,69,60,49,66,55,54,59,62,62 72/52 3dd5940c0b79e52e-18dcfd4b448e2565-4a2f92af592d57e1-dbfb17e3eb499a06+",
            "Late/Late/Late/Late 1.339525408/1.245168217/1.284426860 67.231285536 84,99,50,68,48,58,48,55,52,57,54,58,49,50,55,51,51 81/40 0965ad8d6d546951-ad56567e410e1ec0-2e9f932b4343cd04-dba4dd1591767ec2+",
        };
        var actual = InferenceSamples().Select(ai =>
        {
            var rng = new Xoshiro256Random(Seed).Fork((ulong)(uint)ai.Id);
            var dp = TransferRosterConversion.ToDevelopingPlayer(ai, rng, new RosterCoefficients(), new PersonalityCoefficients());
            return DescribeInferred(dp, (Xoshiro256Random)rng);
        }).ToList();
        Assert.True(expected.SequenceEqual(actual), "推定値が変わった:\n" + string.Join("\n", actual));
    }

    /// <summary>1年の投手・2年の野手・3年の怪物。学年で伸びしろの縮み方が違うので3学年ぶん置く。</summary>
    private static IEnumerable<AiPlayer> InferenceSamples()
    {
        var apt = Enumerable.Repeat(50, 9).ToArray();
        yield return new AiPlayer(1, Year, apt, PhenomType.None, 1, new Player
        {
            Contact = 22, Power = 25, Speed = 31, ArmStrength = 48, Mental = 33, Lead = 21,
            Pitching = new PitcherAttributes
            {
                MaxVelocityKmh = 134, Control = 41, StaminaPitches = 88, PitchRank = 37,
                Repertoire = new[]
                {
                    new PitchSlot { Type = PitchType.Fastball, Power = 44, Sharpness = 37 },
                    new PitchSlot { Type = PitchType.Slider, Power = 37, Sharpness = 42 },
                },
            },
        });
        yield return new AiPlayer(2, Year - 1, apt, PhenomType.None, 2, new Player
        {
            Contact = 46, Power = 39, Speed = 52, Fielding = 44, Catching = 41, Mental = 47, Lead = 36,
        });
        yield return new AiPlayer(3, Year - 2, apt, PhenomType.Slugger, 3, new Player
        {
            Contact = 71, Power = 93, Speed = 40, Discipline = 58, Mental = 62, Lead = 28,
        });
    }

    private static string DescribeInferred(DevelopingPlayer p, Xoshiro256Random rng)
    {
        // 正規乱数は Math.Log/Cos を通るので、末尾の桁は OS の数学ライブラリで変わりうる＝小数9桁で比べる。
        static string F(double v) => v.ToString("F9", System.Globalization.CultureInfo.InvariantCulture);
        var state = rng.CaptureState();
        return string.Join(" ",
            $"{p.GrowthType}/{p.PitchingGrowthType}/{p.BattingGrowthType}/{p.DefenseGrowthType}",
            $"{F(p.PitchingGrowth)}/{F(p.BattingGrowth)}/{F(p.DefenseGrowth)}",
            F(p.InjuryResistance),
            string.Join(",", AbilityKinds.All.Select(p.Cap)),
            $"{p.MentalCap}/{p.LeadCap}",
            string.Join("-", state.Take(4).Select(w => w.ToString("x16"))) + (state[5] != 0 ? "+" : ""));
    }

    /// <summary>
    /// 能力ごとの伸びやすさは新入生と同じ分布（issue #2486・#2066）。新入生（<see cref="ProspectGenerator.Intake"/>）と
    /// 並べて、平均・ばらつき・ミートとパワーが逆向きに寄る割合を比べる。見えない能力（選球眼・弾道・球威）は新入生と同じく1.0のまま。
    /// </summary>
    [Fact]
    public void ToManagerRoster_RollsGrowthAptitudeLikeNewcomers()
    {
        var c = new RosterCoefficients();
        var nation = SaveTestFixtures.BuildNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var transferred = nation.Schools.Take(100)
            .SelectMany(s => TransferRosterConversion.ToManagerRoster(rosters.GetOrBootstrap(s, Year), 1, Seed).Players).ToList();
        var newcomers = new List<DevelopingPlayer>();
        for (var s = 0; newcomers.Count < transferred.Count; s++)
            newcomers.AddRange(ProspectGenerator.Intake(1, c, new Xoshiro256Random((ulong)(90000 + s))));

        static (double Mean, double Sd) Stat(List<DevelopingPlayer> ps, AbilityKind k)
        {
            var mean = ps.Average(p => p.AbilityGrowthAptitude(k));
            return (mean, System.Math.Sqrt(ps.Average(p => System.Math.Pow(p.AbilityGrowthAptitude(k) - mean, 2))));
        }
        static double OppositeRate(List<DevelopingPlayer> ps) => ps.Average(p =>
            (p.AbilityGrowthAptitude(AbilityKind.Contact) - 1.0) * (p.AbilityGrowthAptitude(AbilityKind.Power) - 1.0) < 0 ? 1.0 : 0.0);

        foreach (var k in AbilityKinds.All)
        {
            var (mean, sd) = Stat(transferred, k);
            var (newMean, newSd) = Stat(newcomers, k);
            // 投手側の平均だけは新入生が球質タイプへ寄るぶんわずかにずれる（AI校の選手は型を持たないので対称）＝幅で吸収する。
            Assert.True(System.Math.Abs(mean - newMean) < 0.01, $"{k} 平均 転任 {mean:F4} / 新入生 {newMean:F4}");
            Assert.True(System.Math.Abs(sd - newSd) < 0.005, $"{k} ばらつき 転任 {sd:F4} / 新入生 {newSd:F4}");
        }
        // 寄せの確率0.65どうし＝逆向きは 0.65²＋0.35²≒54.5%（寄せていなければ50%）。
        var opposite = OppositeRate(transferred);
        Assert.True(opposite > 0.52, $"ミート／パワーが逆向き 転任 {opposite:P1}");
        Assert.True(System.Math.Abs(opposite - OppositeRate(newcomers)) < 0.04,
            $"ミート／パワーが逆向き 転任 {opposite:P1} / 新入生 {OppositeRate(newcomers):P1}");
    }

    /// <summary>3年生は伸びしろが1年ぶんしか残っていない＝推定上限の伸びしろは1年生より小さい（平均で）。</summary>
    [Fact]
    public void InferredCapGap_ShrinksWithGrade()
    {
        var nation = SaveTestFixtures.BuildNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var gaps = new Dictionary<int, List<int>> { [1] = new(), [3] = new() };
        foreach (var school in nation.Schools.Take(40))
        {
            var r = rosters.GetOrBootstrap(school, Year);
            var (players, _) = TransferRosterConversion.ToManagerRoster(r, 1, Seed);
            foreach (var p in players)
                if (gaps.ContainsKey(p.Grade)) gaps[p.Grade].Add(p.Cap(AbilityKind.Contact) - p.Level(AbilityKind.Contact));
        }
        Assert.True(gaps[1].Average() > gaps[3].Average() + 5,
            $"1年 {gaps[1].Average():F1} / 3年 {gaps[3].Average():F1}");
    }

    // ===== 転任の手順 =====

    [Fact]
    public void FromNewSchool_OldSchoolJoinsNation_TargetLeaves_StudentsStay()
    {
        var generated = SaveTestFixtures.BuildNation();
        var overlay = new NationOverlay();
        var rosters = new NationRosters(new AiRosterDeps());
        var roster = ManagerRoster();
        var target = TargetIn(generated);
        var targetCount = rosters.GetOrBootstrap(target, Year).Players.Count;

        var result = SchoolTransfer.Execute(overlay, generated, rosters, NewSchool(roster), roster,
            target, Year, nextPlayerId: 200, Seed);

        var nation = overlay.Apply(generated);
        // 旧校は AI校として1回だけ・転任先は全国に居ない（自校＝専用ID で出場する）。
        Assert.Single(nation.Schools, s => s.Name == "智弁神奈川高校");   // 全国の表記（〜高校）で並ぶ
        Assert.DoesNotContain(nation.Schools, s => s.Id == target.Id);
        Assert.Equal(generated.Schools.Count, nation.Schools.Count);   // 1校増えて1校減る
        var old = nation.Schools.Single(s => s.Id == result.OldSchoolId);
        Assert.Equal(13, old.PrefectureId);
        Assert.DoesNotContain(generated.Schools, s => s.Id == result.OldSchoolId);

        // 旧部員は旧校のロスターに、自校の安定IDのまま在籍する（教え子の成績を引き続ける）。
        Assert.True(rosters.TryGet(result.OldSchoolId, out var oldRoster));
        Assert.Equal(roster.Select(p => p.Id).OrderBy(i => i), oldRoster.Players.Select(p => p.Id).OrderBy(i => i));
        // 転任先の部員は自校へ移り、全国側のロスターからは外れる＝同じ選手が2校に居ない。
        Assert.False(rosters.TryGet(target.Id, out _));
        Assert.Equal(targetCount, result.Roster.Count);
        Assert.All(result.Roster, p => Assert.InRange(p.Id, 200, 200 + targetCount - 1));
        Assert.Equal(200 + targetCount, result.NextPlayerId);
    }

    /// <summary>2回目の転任: 率いていた生成校は全国へ戻り、そのとき率いていた部員がロスターへ書き戻される。</summary>
    [Fact]
    public void SecondTransfer_GeneratedSchoolReturnsToNation()
    {
        var generated = SaveTestFixtures.BuildNation();
        var overlay = new NationOverlay();
        var rosters = new NationRosters(new AiRosterDeps());
        var schools = generated.InPrefecture(13).Take(2).ToList();
        var first = SchoolTransfer.Execute(overlay, generated, rosters, NewSchool(ManagerRoster()), ManagerRoster(),
            schools[0], Year, 200, Seed);

        var second = SchoolTransfer.Execute(overlay, generated, rosters,
            new DepartingSchool(schools[0].Name, 13, schools[0].DistrictId, 61.0), first.Roster,
            schools[1], Year + 1, first.NextPlayerId, Seed);

        var nation = overlay.Apply(generated);
        Assert.Equal(schools[0].Id, second.OldSchoolId);   // 新しい学校を足さず、生成校の ID へ戻す
        Assert.Single(overlay.Added);                       // 追加校は最初の新設校だけ
        Assert.Single(nation.Schools, s => s.Id == schools[0].Id);
        Assert.DoesNotContain(nation.Schools, s => s.Id == schools[1].Id);
        Assert.Equal(61.0, nation.Schools.Single(s => s.Id == schools[0].Id).Strength);
        Assert.True(rosters.TryGet(schools[0].Id, out var back));
        Assert.Equal(first.Roster.Select(p => p.Id).OrderBy(i => i), back.Players.Select(p => p.Id).OrderBy(i => i));
    }

    [Theory]
    [InlineData("葉山南陽高校", "葉山南陽")]
    [InlineData("桜丘", "桜丘")]
    public void SchoolNames_StemAndFull(string full, string stem)
    {
        Assert.Equal(stem, SchoolNames.Stem(full));
        Assert.Equal(full.EndsWith("高校") ? full : full + "高校", SchoolNames.Full(stem));
    }

    /// <summary>追加校の School 実体は差分を当て直しても同じ＝年次進化で動いた強さが初期値へ戻らない。</summary>
    [Fact]
    public void Apply_ReusesAddedSchoolInstance()
    {
        var generated = SaveTestFixtures.BuildNation();
        var overlay = new NationOverlay();
        overlay.Added.Add(new AddedSchool(overlay.NextSchoolId(generated), "新設", 13, null, 40, 15));
        var a = overlay.Apply(generated).Schools.Last();
        a.Strength = 72;
        Assert.Same(a, overlay.Apply(generated).Schools.Last());
        Assert.Equal(72, overlay.Apply(generated).Schools.Last().Strength);
    }

    // ===== セーブ =====

    [Fact]
    public void Overlay_RoundTripsThroughSave()
    {
        var overlay = new NationOverlay { ManagedSchoolId = 17 };
        overlay.Added.Add(new AddedSchool(4001, "智弁神奈川", 13, 2, 55.5, 22.75));
        overlay.Added.Add(new AddedSchool(4002, "桜丘", 26, null, 40, 15));

        var json = SaveCodec.Serialize(new SaveState { NationOverlay = overlay });
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);

        Assert.Equal(17, s.NationOverlay.ManagedSchoolId);
        Assert.Equal(overlay.Added, s.NationOverlay.Added);
    }

    /// <summary>v20 以前のセーブ（差分を持たない）は空の差分で読める＝転任済みでも今の挙動のまま開ける。</summary>
    [Fact]
    public void V20Save_LoadsWithEmptyOverlay()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"nationOverlay\":", System.StringComparison.Ordinal);
        var end = json.IndexOf(",\"incoming\":", start, System.StringComparison.Ordinal);
        var v20 = (json.Substring(0, start) + json.Substring(end))
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":20");
        Assert.DoesNotContain("nationOverlay", v20);

        Assert.True(SaveCodec.TryDeserialize(v20, out var s, out var err), err);
        Assert.True(s.NationOverlay.IsEmpty);
    }
}
