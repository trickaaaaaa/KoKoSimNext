using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 観測用の弾道に載せる「直球との変化の差」（issue #2449・表示専用）。対決ビューが変化球の曲がりを強めて見せる元になる。
/// 直球には載せず、変化球には判定と同じ値（抜けた球は縮めた後・issue #2445）を載せる。
/// </summary>
public sealed class VsFastballTrajectoryTests
{
    [Fact]
    public void Trajectory_CarriesGapToFastball_ForBreakingBallsOnly_ShrunkWhenHanging()
    {
        var pitcher = new PitcherAttributes
        {
            MaxVelocityKmh = 140, Control = 20,   // 制球を低くして抜ける球を集める
            Repertoire = new[]
            {
                PitchSlot.FastballOf(50),
                new PitchSlot { Type = PitchType.Fork, Power = 50, Sharpness = 50 },
            },
        };
        var ctx = new AtBatContext { Fielders = new FieldGeometry().StandardAlignment(), CaptureTimeline = true };
        var clean = new List<double>();
        var hung = new List<double>();
        var fastballs = 0;
        for (ulong seed = 1; seed <= 400; seed++)
        {
            var session = AtBatSession.Begin(BatterAttributes.LeagueAverage, pitcher, ctx);
            var rng = new Xoshiro256Random(seed);
            while (!session.IsComplete) session.ThrowNextPitch(rng);
            foreach (var rec in session.Result.PitchLog!)
            {
                var tr = rec.Trajectory!;
                if (rec.PitchType == PitchType.Fastball)
                {
                    Assert.Null(tr.VsFastballVerticalM);
                    Assert.Null(tr.VsFastballHorizontalM);
                    fastballs++;
                    continue;
                }
                if (rec.PitchType != PitchType.Fork) continue;
                double aimY = rec.AimY, y = rec.LocationY;
                Assert.NotNull(tr.VsFastballVerticalM);
                Assert.NotNull(tr.VsFastballHorizontalM);
                var miss = y - aimY;
                if (Math.Abs(miss) < 0.05) clean.Add(tr.VsFastballVerticalM!.Value);
                else if (miss >= 0.25) hung.Add(tr.VsFastballVerticalM!.Value);
            }
        }
        Assert.True(fastballs > 0);
        Assert.True(clean.Count >= 20 && hung.Count >= 20, $"標本が足りない: 決まった {clean.Count} / 抜けた {hung.Count}");
        // フォークは直球より落ちる（差は負）。抜けた球は差が縮む＝最大の抜けで4割（issue #2445）
        Assert.True(clean.Average() < -0.10, $"決まったフォークの直球との差が小さい: {clean.Average():F3}");
        Assert.Equal(0.40, hung.Average() / clean.Average(), 1);
    }
}
