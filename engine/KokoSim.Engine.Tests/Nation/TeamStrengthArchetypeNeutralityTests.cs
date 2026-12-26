using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 投手総合（TeamStrengthProfile.PitcherComposite）は球質タイプの上乗せを差し引いた地力で測る（issue #1302）。
/// 上乗せは試合の失点が型によらず揃うよう校正してあり合計は揃っていない（本格 +6・技巧 −2・軟投 −5）ので、
/// 差し引かないと同じ地力でも型で投手力ランクが動く。
/// </summary>
public sealed class TeamStrengthArchetypeNeutralityTests
{
    private static readonly TeamStrengthCoefficients C = new();
    private static readonly PitcherArchetypeCoefficients Ac = new();

    // 地力（型を当てる前）の4能力 → 型を当てた選手を作る。
    private static DevelopingPlayer Pitcher(PitcherArchetype? type, double v, double ctl, double st, double rk)
    {
        var (av, ac, ast, ar) = PitcherArchetypes.Apply(type, v, ctl, st, rk, Ac);
        var p = new DevelopingPlayer { Archetype = type };
        PitcherRoleResolver.SeedAptitudeForRole(p, true);
        p.SetLevel(AbilityKind.Velocity, (int)System.Math.Round(av));
        p.SetLevel(AbilityKind.Control, (int)System.Math.Round(ac));
        p.SetLevel(AbilityKind.Stamina, (int)System.Math.Round(ast));
        p.SetLevel(AbilityKind.PitchRank, (int)System.Math.Round(ar));
        return p;
    }

    [Theory]
    [InlineData(PitcherArchetype.Power)]
    [InlineData(PitcherArchetype.Finesse)]
    [InlineData(PitcherArchetype.SoftToss)]
    [InlineData(PitcherArchetype.Flamethrower)]
    [InlineData(PitcherArchetype.Pinpoint)]
    [InlineData(PitcherArchetype.BreakingBallArtist)]
    public void SameBaseStrength_GivesSamePitcherComposite_RegardlessOfArchetype(PitcherArchetype type)
    {
        var balanced = TeamStrengthProfile.PitcherComposite(Pitcher(PitcherArchetype.Balanced, 60, 60, 60, 60), C);
        var typed = TeamStrengthProfile.PitcherComposite(Pitcher(type, 60, 60, 60, 60), C);
        Assert.Equal(balanced, typed, 0.6); // 能力値の整数丸めぶんだけ許す
    }

    [Fact]
    public void NoArchetype_IsUnchanged()
    {
        var p = Pitcher(null, 60, 55, 50, 45);
        var expected = 60 * C.VelocityWeight + 55 * C.ControlWeight + 50 * C.StaminaWeight + 45 * C.PitchRankWeight;
        Assert.Equal(expected, TeamStrengthProfile.PitcherComposite(p, C), 1e-9);
    }

    // 自校の選手は上乗せを投手らしさ wRole で薄めて当てている（issue #2535）。同じ割合で戻せば型によらず揃う。
    private static DevelopingPlayer WeightedPitcher(PitcherArchetype type, double w, double v, double ctl, double st, double rk)
    {
        var f = 1.0 + (PitcherArchetypes.ControlFactor(type, Ac) - 1.0) * w;
        var (dv, dc, ds, dr) = PitcherArchetypes.Offsets(type, Ac);
        var p = new DevelopingPlayer { Archetype = type, ArchetypeWeight = w };
        PitcherRoleResolver.SeedAptitudeForRole(p, true);
        p.SetLevel(AbilityKind.Velocity, (int)System.Math.Round(v + dv * w));
        p.SetLevel(AbilityKind.Control, (int)System.Math.Round(ctl * f + dc * w));
        p.SetLevel(AbilityKind.Stamina, (int)System.Math.Round(st + ds * w));
        p.SetLevel(AbilityKind.PitchRank, (int)System.Math.Round(rk + dr * w));
        return p;
    }

    [Theory]
    [InlineData(PitcherArchetype.Flamethrower, 1.0)]
    [InlineData(PitcherArchetype.Flamethrower, 0.6)]
    [InlineData(PitcherArchetype.Pinpoint, 0.6)]
    [InlineData(PitcherArchetype.SoftToss, 0.3)]
    public void OwnSchoolPitcher_SameBaseStrength_GivesSameComposite_WhenWeighted(PitcherArchetype type, double w)
    {
        var balanced = TeamStrengthProfile.PitcherComposite(Pitcher(PitcherArchetype.Balanced, 60, 60, 60, 60), C);
        var typed = TeamStrengthProfile.PitcherComposite(WeightedPitcher(type, w, 60, 60, 60, 60), C);
        Assert.Equal(balanced, typed, 0.6);
    }

    [Fact]
    public void Archetype_SurvivesSaveRoundTrip_AndOldSaveReadsAsNone()
    {
        var p = WeightedPitcher(PitcherArchetype.Flamethrower, 0.7, 60, 60, 60, 60);
        var json = global::KokoSim.Engine.Saves.DevelopingPlayerSaves.ToJson(p);
        var back = global::KokoSim.Engine.Saves.DevelopingPlayerSaves.FromJson(json);
        Assert.Equal(PitcherArchetype.Flamethrower, back.Archetype);
        Assert.Equal(0.7, back.ArchetypeWeight, 1e-9);

        // 古いセーブ＝型と割合の項目が無い（#2535 より前）。型のある選手の JSON から項目を取り除いて読む。
        var old = System.Text.RegularExpressions.Regex.Replace(json.ToString(), "\"archetype\":(null|\"[A-Za-z]+\"),?", "");
        old = System.Text.RegularExpressions.Regex.Replace(old, ",?\"archetypeWeight\":[^,}\\]]+", "");
        Assert.DoesNotContain("\"archetype\"", old);
        Assert.DoesNotContain("\"archetypeWeight\"", old);
        var oldBack = global::KokoSim.Engine.Saves.DevelopingPlayerSaves.FromJson((global::KokoSim.Engine.Saves.Json.JsonObject)global::KokoSim.Engine.Saves.Json.JsonParser.Parse(old));
        Assert.Null(oldBack.Archetype);
        Assert.Equal(1.0, oldBack.ArchetypeWeight, 1e-9);
    }

    // 転任（自校→AI校→自校）の往復でも型と割合を落とさない（#2535）。
    [Fact]
    public void Transfer_RoundTrip_KeepsArchetypeAndWeight()
    {
        var dp = WeightedPitcher(PitcherArchetype.Pinpoint, 0.6, 60, 60, 60, 60);
        var ai = global::KokoSim.Engine.Career.TransferRosterConversion.ToAiPlayer(dp, 3);
        Assert.Equal(PitcherArchetype.Pinpoint, ai.Snapshot.Pitching.Archetype);
        Assert.Equal(0.6, ai.Snapshot.Pitching.ArchetypeWeight, 1e-9);
        var back = global::KokoSim.Engine.Career.TransferRosterConversion.ToDevelopingPlayer(
            ai, new KokoSim.Engine.Core.Xoshiro256Random(5), new RosterCoefficients(), new PersonalityCoefficients());
        Assert.Equal(PitcherArchetype.Pinpoint, back.Archetype);
        Assert.Equal(0.6, back.ArchetypeWeight, 1e-9);
    }

    // 実際の生成（Intake）の経路: 型と割合が必ず残る（型は明確な野手にも付き、割合がほぼ0になる）。
    [Fact]
    public void Intake_KeepsArchetypeAndWeight_ForEveryone()
    {
        for (var year = 1; year <= 6; year++)
            foreach (var p in ProspectGenerator.Intake(year, new RosterCoefficients(), new KokoSim.Engine.Core.Xoshiro256Random((ulong)year)))
            {
                Assert.NotNull(p.Archetype);
                Assert.InRange(p.ArchetypeWeight, 0.0, 1.0);
            }
    }

    // ===== 新入生をまとめて生成して測る（#2535）。型の上乗せが全部0の係数で同じシードを回すと、型の抽選は専用Fork・
    // 反映は主RNG非消費なので、同じ選手の「型を当てる前の地力」がそのまま出る＝答え合わせに使える。 =====

    private static readonly ulong[] IntakeSeeds = { 42, 100042, 200042, 300042, 400042 };
    private const int CohortsPerSeed = 1000; // 1学年≒10人＝5シードで約5万人（1シード約1万人で、割合の揺れは±0.5ポイント弱）

    private static readonly RosterCoefficients NoOffsets = new()
    {
        Archetypes = new PitcherArchetypeCoefficients
        {
            PowerVelocity = 0, PowerControl = 0, PowerStamina = 0, PowerPitchRank = 0,
            FinesseVelocity = 0, FinesseControl = 0, FinesseStamina = 0, FinessePitchRank = 0,
            SoftTossVelocity = 0, SoftTossControl = 0, SoftTossStamina = 0, SoftTossPitchRank = 0,
            FlamethrowerVelocity = 0, FlamethrowerControlFactor = 1, FlamethrowerControl = 0, FlamethrowerStamina = 0, FlamethrowerPitchRank = 0,
            PinpointVelocity = 0, PinpointControl = 0, PinpointStamina = 0, PinpointPitchRank = 0,
            BreakingBallArtistVelocity = 0, BreakingBallArtistControl = 0, BreakingBallArtistStamina = 0, BreakingBallArtistPitchRank = 0,
        },
    };

    private static System.Collections.Generic.IEnumerable<DevelopingPlayer> Intakes(ulong seed, RosterCoefficients c)
    {
        for (var i = 0; i < CohortsPerSeed; i++)
            foreach (var p in ProspectGenerator.Intake(1, c, new KokoSim.Engine.Core.Xoshiro256Random(seed + (ulong)i)))
                yield return p;
    }

    /// <summary>
    /// 入部時の投手寄り判定を、<b>前回判定を持たない状態から</b>やり直す。前回判定を残すと、差が遊びの帯（±10）の中に居る
    /// ほぼ全員が前回の答えをそのまま返し、差し引く／差し引かないを比べたことにならない。
    /// 生成は今の物差し（物理Lv）の能力で判定するので、表示Lvを戻してから呼ぶ。
    /// </summary>
    private static bool LeansAtIntake(DevelopingPlayer p, bool subtract)
    {
        var q = p.Clone();
        if (!subtract) q.Archetype = null;
        q.PitcherRoleLastLeansPitcher = null;
        DevelopingScale.ToPhysical(q);
        return PitcherRoleResolver.LeansPitcher(q);
    }

    // 測定（#2535・2026-12-25・同じ5シード×8,000学年＝402,097人）: 投手寄りの割合は 差し引かない 31.82%／差し引く 32.37%（+0.55ポイント）、
    // 判定が変わった人 11,625人（2.89%。野→投 6,925・投→野 4,700）。型を当てる前の地力で判定した割合は 31.92%。
    // 型ごとでは 剛腕 51.7→33.1%・精密機械 21.7→31.9%・技巧派と軟投派 27.3→32%・本格派 35.9→33.4%＝型による偏りが消える。
    [Fact]
    public void LeansPitcherShare_BarelyMoves_WhenArchetypeIsSubtracted()
    {
        var byType = new System.Collections.Generic.Dictionary<PitcherArchetype, (int N, int With, int Without)>();
        foreach (var seed in IntakeSeeds)
        {
            int n = 0, with = 0, without = 0, changed = 0, unlikeGame = 0;
            foreach (var p in Intakes(seed, RosterCoefficients.Default))
            {
                var a = LeansAtIntake(p, subtract: true);
                var b = LeansAtIntake(p, subtract: false);
                n++; if (a) with++; if (b) without++; if (a != b) changed++;
                if (a != p.PitcherRoleLastLeansPitcher) unlikeGame++;
                var t = byType.GetValueOrDefault(p.Archetype!.Value);
                byType[p.Archetype.Value] = (t.N + 1, t.With + (a ? 1 : 0), t.Without + (b ? 1 : 0));
            }
            var msg = $"seed {seed}: {n}人 差し引く {with}／差し引かない {without}・変わった人 {changed}・生成時の判定と違う人 {unlikeGame}";
            // やり直した判定が、生成が実際に下した判定と同じもの（違うのは投手0人の学年で1人立てる下限＝約0.3%だけ）。
            Assert.True(unlikeGame <= n * 0.01, msg);
            // 2つの状態を本当に比べている（同じ答えしか返らない比べ方に戻ったら赤くなる）。
            Assert.True(changed >= n * 0.01, msg);
            // 完了条件: 投手寄りの割合は大きく変わらない。
            Assert.True(changed <= n * 0.05, msg);
            Assert.True(System.Math.Abs(with - without) <= n * 0.015, msg);
        }

        // 差し引くと、どの型でも投手寄りの割合が揃う（尖った3型は約1,500人ずつ＝揺れ ±1.2ポイント）。
        double Share(PitcherArchetype t, bool subtract) => (subtract ? byType[t].With : byType[t].Without) / (double)byType[t].N;
        var plain = Share(PitcherArchetype.Balanced, true);
        foreach (var t in byType.Keys)
            Assert.True(System.Math.Abs(Share(t, true) - plain) <= 0.05, $"{t}: {Share(t, true):P1}（バランス型 {plain:P1}）");
        Assert.True(Share(PitcherArchetype.Flamethrower, false) - plain > 0.10, "差し引かないと剛腕だけ投手寄りが多い、が再現しない");
    }

    // 生成の床（専門外フロア）・頭打ち・整数の丸めを通った実際の投手でも、差し引けば型を当てる前の地力の投手総合に戻る。
    // 測定（同じ40万人・型ごとの平均のずれ）: 差し引く前 剛腕 +9.2・精密機械 −2.9 → 差し引いた後 本格派 +0.5・ほかは ±0.3 以内。
    // 本格派の +0.5 は制球が床（専門外フロア）で止まった選手のぶん（下げ切っていないのに、下げた量を全部戻すので制球だけ平均 +2 高く出る）。
    [Fact]
    public void Intake_SubtractedComposite_MatchesBaseStrength_ForEveryArchetype()
    {
        var gaps = new System.Collections.Generic.Dictionary<PitcherArchetype, (int N, double Subtracted, double Raw)>();
        foreach (var seed in IntakeSeeds)
        {
            using var bases = Intakes(seed, NoOffsets).GetEnumerator();
            foreach (var p in Intakes(seed, RosterCoefficients.Default))
            {
                Assert.True(bases.MoveNext());
                var b = bases.Current;
                Assert.Equal(b.Name, p.Name); // 同じ選手どうしを比べている
                b.Archetype = null; // 上乗せを当てていない＝差し引かない（b の生成時の判定は既定の上乗せを引いているので使わない）
                if (!LeansAtIntake(b, subtract: false)) continue;
                var truth = TeamStrengthProfile.PitcherComposite(b, C);
                var subtracted = TeamStrengthProfile.PitcherComposite(p, C) - truth;
                var type = p.Archetype!.Value;
                p.Archetype = null;
                var raw = TeamStrengthProfile.PitcherComposite(p, C) - truth;
                var g = gaps.GetValueOrDefault(type);
                gaps[type] = (g.N + 1, g.Subtracted + subtracted, g.Raw + raw);
            }
        }
        Assert.Equal(System.Enum.GetValues<PitcherArchetype>().Length, gaps.Count);
        foreach (var (type, g) in gaps)
            Assert.True(System.Math.Abs(g.Subtracted / g.N) <= 1.0, $"{type}: 差し引いた後のずれ {g.Subtracted / g.N:F2}（{g.N}人）");
        var f = gaps[PitcherArchetype.Flamethrower];
        Assert.True(f.Raw / f.N > 5.0, $"差し引く前の剛腕のずれ {f.Raw / f.N:F2}");
    }
}
