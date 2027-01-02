using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 能力ごとの伸びやすさ（得意分野・issue #2066・設計書02 §5.1b）の検証。
/// ・既定1.0は従来と1ビット一致（不変条件#2）。設定どおりの倍率が ApplyExp に乗る。
/// ・生成（ProspectGenerator）は [Min,Max] に収まり、投手の型・打者のミート/パワー軸へ弱く相関する。
/// ・旧セーブ互換（growthApt キーが無ければ1.0で読む）。
/// </summary>
public sealed class AbilityGrowthAptitudeTests
{
    private static DevelopingPlayer MakePlayer(AbilityKind k, int level, int cap)
    {
        var p = new DevelopingPlayer();
        p.SetLevel(k, level - AbilityScale.Delta);
        p.SetCap(k, cap - AbilityScale.Delta);
        return p;
    }

    // --- 既定1.0は従来と1ビット一致 ---

    [Fact]
    public void Default_IsNeutral_BitIdenticalToUnset()
    {
        var c = new TrainingCoefficients();
        var a = MakePlayer(AbilityKind.Contact, 32, 99);
        var b = MakePlayer(AbilityKind.Contact, 32, 99);
        b.SetAbilityGrowthAptitude(AbilityKind.Contact, 1.0); // 明示的に1.0を設定しても既定と同じ

        for (var i = 0; i < 200; i++)
        {
            DevelopmentModel.ApplyExp(a, AbilityKind.Contact, 85.0, c);
            DevelopmentModel.ApplyExp(b, AbilityKind.Contact, 85.0, c);
        }
        Assert.Equal(a.Level(AbilityKind.Contact), b.Level(AbilityKind.Contact));
        Assert.Equal(a.Exp(AbilityKind.Contact), b.Exp(AbilityKind.Contact));
    }

    // --- 設定どおりの倍率が ApplyExp に乗る ---

    [Fact]
    public void AboveOne_GrowsFaster_BelowOne_GrowsSlower()
    {
        var c = new TrainingCoefficients { Trainability = new TrainabilityCoefficients { Contact = 1.0 } };

        int Gain(double aptitude)
        {
            var p = MakePlayer(AbilityKind.Contact, 32, 99);
            p.SetAbilityGrowthAptitude(AbilityKind.Contact, aptitude);
            for (var i = 0; i < 200; i++) DevelopmentModel.ApplyExp(p, AbilityKind.Contact, 85.0, c);
            return p.Level(AbilityKind.Contact);
        }

        var fast = Gain(1.15);
        var neutral = Gain(1.0);
        var slow = Gain(0.85);
        Assert.True(fast > neutral, $"倍率>1で速く伸びていない (fast={fast} neutral={neutral})");
        Assert.True(slow < neutral, $"倍率<1で遅く伸びていない (slow={slow} neutral={neutral})");
    }

    // --- Clone が複製する ---

    [Fact]
    public void Clone_CopiesAbilityGrowthAptitude()
    {
        var p = new DevelopingPlayer();
        p.SetAbilityGrowthAptitude(AbilityKind.Velocity, 1.12);
        var clone = p.Clone();
        Assert.Equal(1.12, clone.AbilityGrowthAptitude(AbilityKind.Velocity));
        clone.SetAbilityGrowthAptitude(AbilityKind.Velocity, 0.9);
        Assert.Equal(1.12, p.AbilityGrowthAptitude(AbilityKind.Velocity)); // 非破壊
    }

    // --- 旧セーブ互換: growthApt キーが無ければ1.0で読む ---

    [Fact]
    public void MissingGrowthAptKey_ReadsAsNeutral()
    {
        var p = new DevelopingPlayer { Name = "甲" };
        p.SetAbilityGrowthAptitude(AbilityKind.Power, 1.1); // 書く側には値を入れるが、キー自体を落として旧セーブを模す
        // JsonObject にキー削除APIが無いため、文字列からキーごと取り除いて旧セーブ（キー欠損）を再現する。
        var text = DevelopingPlayerSaves.ToJson(p).ToString();
        text = Regex.Replace(text, "\"growthApt\":\\[[^\\]]*\\],", "");
        Assert.DoesNotContain("\"growthApt\"", text);

        var back = DevelopingPlayerSaves.FromJson(JsonValue.Parse(text).AsObject());
        foreach (var k in AbilityKinds.All)
            Assert.Equal(1.0, back.AbilityGrowthAptitude(k));
    }

    [Fact]
    public void RoundTrip_PreservesNonDefaultValues()
    {
        var p = new DevelopingPlayer { Name = "乙" };
        p.SetAbilityGrowthAptitude(AbilityKind.Velocity, 1.12);
        p.SetAbilityGrowthAptitude(AbilityKind.Control, 0.91);

        var back = DevelopingPlayerSaves.FromJson(
            JsonValue.Parse(DevelopingPlayerSaves.ToJson(p).ToString()).AsObject());

        foreach (var k in AbilityKinds.All)
            Assert.Equal(p.AbilityGrowthAptitude(k), back.AbilityGrowthAptitude(k));
    }

    // --- 生成: 分布と型との相関 ---

    private static List<DevelopingPlayer> Cohort(RosterCoefficients c, int seeds)
    {
        var all = new List<DevelopingPlayer>();
        for (var s = 0; s < seeds; s++)
            all.AddRange(ProspectGenerator.Intake(1, c, new Xoshiro256Random((ulong)(90000 + s))));
        return all;
    }

    [Fact]
    public void Generated_StaysWithinConfiguredBand()
    {
        var c = new RosterCoefficients();
        var cohort = Cohort(c, seeds: 40);

        foreach (var p in cohort)
            foreach (var k in AbilityKinds.All)
            {
                if (AbilityKinds.IsHidden(k)) continue;
                var v = p.AbilityGrowthAptitude(k);
                Assert.InRange(v, c.AbilityGrowthAptitudeMin, c.AbilityGrowthAptitudeMax);
            }
    }

    [Fact]
    public void Hidden_And_LaunchTendency_StayNeutral()
    {
        // 隠し能力（選球眼・弾道・球威）は今回対象外（オーナー決定2026-12-05）＝常に1.0のまま。
        // 走塁は決定の後に隠した（#3669）。育ち方は今のまま（issue の方針）＝伸びやすさは振ったまま残す。
        var cohort = Cohort(new RosterCoefficients(), seeds: 10);
        foreach (var p in cohort)
            foreach (var k in new[] { AbilityKind.Discipline, AbilityKind.LaunchTendency, AbilityKind.Stuff })
                Assert.Equal(1.0, p.AbilityGrowthAptitude(k));
        Assert.Contains(cohort, p => p.AbilityGrowthAptitude(AbilityKind.Baserunning) != 1.0);
    }

    // --- SetGrowthAptitude（相関ロール本体）の直接検証 ---
    // 自校の選手は型（PitcherArchetype）そのものは保持しない（issue #2066 もこの既存方針を踏襲）ため、
    // 生成コホート越しに型で群分けして検証することはできない。相関ロール本体（internal・issue #2066）を
    // 直接たたいて確率どおりに寄るかを見るのが最も確実。

    [Fact]
    public void SetGrowthAptitude_LeansTowardSign_AtConfiguredProbability()
    {
        var c = new RosterCoefficients();
        var rng = new Xoshiro256Random(123);
        const int trials = 4000;
        var above = 0;
        for (var i = 0; i < trials; i++)
        {
            var p = new DevelopingPlayer();
            ProspectGenerator.SetGrowthAptitude(p, AbilityKind.Velocity, leanSign: 1, leanStrength: 1.0, rng, c);
            if (p.AbilityGrowthAptitude(AbilityKind.Velocity) > 1.0) above++;
        }
        var rate = above / (double)trials;
        Assert.InRange(rate, c.AbilityGrowthAptitudeLeanProb - 0.05, c.AbilityGrowthAptitudeLeanProb + 0.05);

        // 符号を逆にすると寄る向きも逆になる（残りの3〜4割＝型と逆の選手も普通にいる、の裏返し）。
        above = 0;
        for (var i = 0; i < trials; i++)
        {
            var p = new DevelopingPlayer();
            ProspectGenerator.SetGrowthAptitude(p, AbilityKind.Velocity, leanSign: -1, leanStrength: 1.0, rng, c);
            if (p.AbilityGrowthAptitude(AbilityKind.Velocity) > 1.0) above++;
        }
        var rateNeg = above / (double)trials;
        Assert.InRange(rateNeg, (1.0 - c.AbilityGrowthAptitudeLeanProb) - 0.05, (1.0 - c.AbilityGrowthAptitudeLeanProb) + 0.05);
    }

    [Fact]
    public void SetGrowthAptitude_SignZero_IsSymmetric()
    {
        // 相関させない能力（走力・守備など）は符号0で常に対称（0.5）ロール。
        var c = new RosterCoefficients();
        var rng = new Xoshiro256Random(777);
        const int trials = 4000;
        var above = 0;
        for (var i = 0; i < trials; i++)
        {
            var p = new DevelopingPlayer();
            ProspectGenerator.SetGrowthAptitude(p, AbilityKind.Speed, leanSign: 0, leanStrength: 1.0, rng, c);
            if (p.AbilityGrowthAptitude(AbilityKind.Speed) > 1.0) above++;
        }
        Assert.InRange(above / (double)trials, 0.45, 0.55);
    }

    [Fact]
    public void SetGrowthAptitude_LeanStrengthZero_IsSymmetricEvenWithSign()
    {
        // 投手として読めない選手（wRole≈0）は、型があっても相関を薄める＝対称ロールに戻る。
        var c = new RosterCoefficients();
        var rng = new Xoshiro256Random(999);
        const int trials = 4000;
        var above = 0;
        for (var i = 0; i < trials; i++)
        {
            var p = new DevelopingPlayer();
            ProspectGenerator.SetGrowthAptitude(p, AbilityKind.Velocity, leanSign: 1, leanStrength: 0.0, rng, c);
            if (p.AbilityGrowthAptitude(AbilityKind.Velocity) > 1.0) above++;
        }
        Assert.InRange(above / (double)trials, 0.45, 0.55);
    }

    // --- 気づき（InsightTopic.AbilityGrowthAptitude・issue #2066） ---

    [Fact]
    public void Insight_TopicFiresForPlayerWithHighAptitude_AndNamesTheAbility()
    {
        var c = new InsightCoefficients
        {
            BaseWeeklyProb = 1.0, ProbPerTalentEye = 0, RecentGrowthTopicProb = 0, PersonalityTopicProb = 0,
            PitcherSenseTopicProb = 0, HiddenSkillTopicProb = 0,
            AbilityGrowthAptitudeTopicProb = 1.0,
        };
        var roster = Enumerable.Range(0, 50).Select(i =>
        {
            var p = new DevelopingPlayer { Id = i + 1 };
            p.SetAbilityGrowthAptitude(AbilityKind.Velocity, 1.12); // 唯一の非1.0＝必ずこれが選ばれる
            return p;
        }).ToList();

        var notices = InsightModel.Week(roster, 50, new Xoshiro256Random(11), c);
        Assert.Equal(roster.Count, notices.Count);
        Assert.All(notices, n => Assert.Equal(InsightTopic.AbilityGrowthAptitude, n.Topic));
        Assert.Contains(notices, n => n.IsAccurate && n.Domain == "球速");
        Assert.Contains(notices, n => !n.IsAccurate && n.Domain != "球速"); // 読み違えは別の能力を示唆する
    }

    [Fact]
    public void Insight_DoesNotFireTopic_WhenNoAbilityAboveOne()
    {
        // 全員1.0（既定）のロスターには、確率1.0でも引かない＝従来と1ビット一致。
        var c = new InsightCoefficients
        {
            BaseWeeklyProb = 1.0, ProbPerTalentEye = 0, RecentGrowthTopicProb = 0, PersonalityTopicProb = 0,
            PitcherSenseTopicProb = 0, HiddenSkillTopicProb = 0,
            AbilityGrowthAptitudeTopicProb = 1.0, GrowthTypeTopicProb = 0,
        };
        var roster = Enumerable.Range(0, 20).Select(i => new DevelopingPlayer { Id = i + 1 }).ToList();
        var notices = InsightModel.Week(roster, 50, new Xoshiro256Random(11), c);
        Assert.Equal(roster.Count, notices.Count);
        Assert.DoesNotContain(notices, n => n.Topic == InsightTopic.AbilityGrowthAptitude);
    }
}
