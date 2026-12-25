using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.AtBat;

/// <summary>
/// 設計書15 Phase C-1 の意味論テスト（§5-3）。<see cref="AtBatSession.ThrowNextPitch"/> に渡す
/// 1球指示（<see cref="PitchBattingOverride"/>／配球ウェイト／ギア）が、その球だけに効き
/// 次球は打席頭の方針に復帰する（Q12-3: 単純上書き・状態を持たない）ことを固定する。
/// </summary>
public sealed class PitchTacticsDirectiveTests
{
    private static readonly FieldGeometry Field = new();

    [Fact]
    public void ForceSwing_OverridesTakeFirstPitchPolicy()
    {
        var ctx = new AtBatContext { Fielders = Field.StandardAlignment(), TakeFirstPitch = true };
        var batter = BatterAttributes.LeagueAverage;
        var pitcher = PitcherAttributes.LeagueAverage;

        for (ulong seed = 1; seed <= 50; seed++)
        {
            // 方針どおり（無指示）なら「待て」の初球は必ずBall/CalledStrike。
            var baseline = AtBatSession.Begin(batter, pitcher, ctx);
            baseline.ThrowNextPitch(new Xoshiro256Random(seed));
            Assert.True(baseline.LastPitchKind is PitchKind.Ball or PitchKind.CalledStrike);

            // 1球指示 ForceSwing は方針を単純上書きする＝Ball/CalledStrikeにはならない（設計書15 §2.3, Q12-3）。
            var overridden = AtBatSession.Begin(batter, pitcher, ctx);
            overridden.ThrowNextPitch(new Xoshiro256Random(seed), battingOverride: PitchBattingOverride.ForceSwing);
            Assert.False(overridden.LastPitchKind is PitchKind.Ball or PitchKind.CalledStrike);
        }
    }

    [Fact]
    public void ForceTake_AlwaysTakesThatPitch_AndNextUnforcedPitchCanSwing()
    {
        var ctx = new AtBatContext { Fielders = Field.StandardAlignment() }; // TakeFirstPitch=false（方針=強攻寄り）
        // 積極的な打者（自然な状況ならほぼ確実に振る）でも、ForceTakeの球は必ずBall/CalledStrikeになる。
        var batter = new BatterAttributes { Contact = 90, Discipline = 10, Power = 60 };
        var pitcher = PitcherAttributes.LeagueAverage;
        var sawSwingOnNextPitch = false;

        for (ulong seed = 1; seed <= 200; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(batter, pitcher, ctx);
            session.ThrowNextPitch(rng, battingOverride: PitchBattingOverride.ForceTake);
            Assert.True(session.LastPitchKind is PitchKind.Ball or PitchKind.CalledStrike);

            if (!session.IsComplete)
            {
                session.ThrowNextPitch(rng); // 無指示＝方針（=通常判断）に復帰。次球まで強制Takeが漏れ出ない。
                if (session.LastPitchKind is not (PitchKind.Ball or PitchKind.CalledStrike))
                {
                    sawSwingOnNextPitch = true;
                }
            }
        }

        Assert.True(sawSwingOnNextPitch, "1球Take後、次球は方針（通常判断）に復帰して振ることもあるはず（次球への漏れ出しの疑い）");
    }

    [Fact]
    public void GearOverride_AffectsOnlyThatPitch_VelocityIncreasesWithPush()
    {
        var pitching = new PitchingCoefficients();
        var ctx = new AtBatContext { Fielders = Field.StandardAlignment(), Pitching = pitching };
        var batter = BatterAttributes.LeagueAverage;
        var pitcher = PitcherAttributes.LeagueAverage;

        double sumBase1 = 0, sumOver1 = 0, sumBase2 = 0, sumOver2 = 0;
        var n2 = 0;
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var baseline = AtBatSession.Begin(batter, pitcher, ctx);
            var rngB = new Xoshiro256Random(seed);
            baseline.ThrowNextPitch(rngB);
            var overridden = AtBatSession.Begin(batter, pitcher, ctx);
            var rngO = new Xoshiro256Random(seed);
            overridden.ThrowNextPitch(rngO, gearOverride: PitcherGear.Push);
            var v1b = baseline.PitchLog[0].VelocityKmh;
            var v1o = overridden.PitchLog[0].VelocityKmh;
            Assert.True(v1o >= v1b, $"seed{seed}: Push指示の球速({v1o})がベースライン({v1b})を下回る");
            sumBase1 += v1b; sumOver1 += v1o;

            // 2球目は両方とも無指示。ギアが次の球に残っていれば、指示ありの側だけ速いままになる。
            if (baseline.IsComplete || overridden.IsComplete) continue;
            baseline.ThrowNextPitch(rngB);
            overridden.ThrowNextPitch(rngO);
            sumBase2 += baseline.PitchLog[1].VelocityKmh;
            sumOver2 += overridden.PitchLog[1].VelocityKmh;
            n2++;
        }

        Assert.True(n2 > 100, $"2球目まで進んだ打席が少なすぎる（{n2}）");
        var effect1 = (sumOver1 - sumBase1) / 300;
        var leak2 = (sumOver2 - sumBase2) / n2;
        Assert.True(effect1 > 0.5, $"Push の効きが小さすぎて漏れを見分けられない（{effect1:F2}km/h）");
        Assert.True(Math.Abs(leak2) < effect1 * 0.2, $"2球目にギアの指示が残っている（1球目 +{effect1:F2}km/h・2球目 {leak2:+0.00;-0.00}km/h）");
    }

    [Fact]
    public void PitchOverride_AffectsOnlyThatPitch_StraightShareShiftsChoice()
    {
        // 配球方針上書き（変化球中心=StraightShareDelta大きく負）を1球だけ与えると、その球の球種選択に効く。
        var ctx = new AtBatContext { Fielders = Field.StandardAlignment() };
        var batter = BatterAttributes.LeagueAverage;
        var pitcher = new PitcherAttributes
        {
            MaxVelocityKmh = 140,
            Control = 50,
            PitchRank = 50,
            Repertoire = new[]
            {
                new PitchSlot { Type = PitchType.Fastball, Power = 60, Sharpness = 60 },
                new PitchSlot { Type = PitchType.Curve, Power = 60, Sharpness = 60 },
            },
        };
        var forceBreaking = new PitchDirective(StraightShareDelta: -0.9, AimXOffsetM: 0, AimYOffsetM: 0, AimSigmaFactor: 1.0);

        int Straight1 = 0, Straight2 = 0, Plain2 = 0, n2 = 0;
        const int Trials = 400;
        for (ulong seed = 1; seed <= Trials; seed++)
        {
            var session = AtBatSession.Begin(batter, pitcher, ctx);
            var rng = new Xoshiro256Random(seed);
            session.ThrowNextPitch(rng, pitchOverride: forceBreaking);
            if (session.PitchLog[0].PitchType == PitchType.Fastball) Straight1++;

            // 2球目は指示なし。同じ乱数の流れで「1球目も指示なし」の打席と比べる。
            var plain = AtBatSession.Begin(batter, pitcher, ctx);
            var rngPlain = new Xoshiro256Random(seed);
            plain.ThrowNextPitch(rngPlain);
            if (session.IsComplete || plain.IsComplete) continue;
            session.ThrowNextPitch(rng);
            plain.ThrowNextPitch(rngPlain);
            n2++;
            if (session.PitchLog[1].PitchType == PitchType.Fastball) Straight2++;
            if (plain.PitchLog[1].PitchType == PitchType.Fastball) Plain2++;
        }

        // 指示した1球目は変化球が多い（直球が半分を割る）。
        Assert.True(Straight1 < Trials / 2, $"変化球中心の1球指示なのに直球が多い（straight={Straight1}/{Trials}）");
        // 指示していない2球目は、指示なしの打席と直球の割合が揃う（指示が次の球へ残っていない）。
        Assert.True(n2 > 100, $"2球目まで進んだ打席が少なすぎる（{n2}）");
        Assert.True(Math.Abs(Straight2 - Plain2) / (double)n2 < 0.1,
            $"2球目に配球の指示が残っている（指示あり直球={Straight2}/{n2}・指示なし直球={Plain2}/{n2}）");
    }
}
