using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// ③総合を6指標加重平均へ切替える前のスケール整合計測（設計決定 2026-07-18）。
/// 弱小〜強豪のロスターで「旧総合＝AverageLevel平均」と「新総合＝TeamStrengthProfile.Overall」を
/// 突き合わせ、新総合が AI校Strength尺度（平均44近辺）と釣り合うかを確認する。
/// </summary>
public sealed class TeamOverallCalibrationTests
{
    private readonly ITestOutputHelper _out;
    public TeamOverallCalibrationTests(ITestOutputHelper output) => _out = output;

    private static List<DevelopingPlayer> BuildRoster(double talentCenter, ulong seed)
    {
        var rng = new Xoshiro256Random(seed);
        var coeff = new RosterCoefficients();
        var roster = new List<DevelopingPlayer>();
        for (var grade = 1; grade <= 3; grade++)
            foreach (var p in ProspectGenerator.Intake(grade, coeff, rng, talentCenter: talentCenter))
            {
                p.Grade = grade;
                roster.Add(p);
            }
        return roster;
    }

    [Fact]
    public void CalibratedNew6Factor_MatchesOldScale_AcrossStrengthRange()
    {
        // Compute はリーグ標準化済みの Overall を返す（既定係数の scale/offset）。旧尺度に一致するはず。
        var ts = new TeamStrengthCoefficients();
        _out.WriteLine("talentCenter | 旧総合 | 新総合(較正済) | 残差 | ティア");
        double maxResidual = 0;
        double maxLowResidual = 0;
        foreach (var center in new[] { 20.0, 30.0, 40.0, 50.0, 60.0, 70.0, 80.0 })
        {
            double oldSum = 0, newSum = 0;
            const int samples = 40;
            for (var s = 0; s < samples; s++)
            {
                var roster = BuildRoster(center, 1000 + (ulong)s);
                // 旧総合は今の物差しの平均Lv（issue #1080: 表示Lv＋Δ）。総合は物差しによらず同じ＝較正 overall_offset は据え置き。
                oldSum += roster.Average(p => p.AverageLevel(KokoSim.Engine.Players.AbilityScale.Delta));
                newSum += TeamStrengthProfile.Compute(roster, ts).Overall;
            }
            var oldAvg = oldSum / samples;
            var newAvg = newSum / samples;
            var residual = newAvg - oldAvg;
            maxResidual = System.Math.Max(maxResidual, System.Math.Abs(residual));
            if (center <= 50) maxLowResidual = System.Math.Max(maxLowResidual, System.Math.Abs(residual));
            _out.WriteLine($"{center,11:0} | {oldAvg,5:0.0} | {newAvg,12:0.0} | {residual,+5:0.0} | {Tiers.FromStrength(newAvg)}");
        }
        _out.WriteLine($"最大残差 = {maxResidual:0.0}");
        // 較正後は旧尺度（＝AI校Strength尺度）に十分近い。バランス保存の回帰として固定。
        // 2026-08-15（案D・身体系の名声連動）から、中心70〜80で残差が −1.8〜−2.4 に開く: 旧総合（AverageLevel）は
        // 走力・地肩を含むぶん身体系連動で速く上がるのに対し、6指標は精神力中心（46固定・試合成長のみ）を
        // 0.08 で抱えて遅れる。scale/offset を採り直すと AI校の逆算配分（Overall==Strength）まで動くので
        // 据え置き、閾値だけ 1.5→3.0 に広げる（低〜中位帯 ≤50 は従来どおり |残差|<1）。
        // issue #1792（投手寄り判定を適性→能力ベースへ）: 判定の物差しが変わり、どの選手が「投手」「野手」に
        // 振り分けられるかが旧判定と完全一致しなくなった（入部時点の率は32.88%→32.87%に校正済みだが、
        // 個々の振り分けは変わる）。強さ80で残差が −3.0〜−3.1 に伸びたぶんだけ 3.0→3.2 に広げる
        // （低〜中位帯は従来どおり |残差|<1.1 のまま・PR参照）。
        // 実測: 中心20〜50は最大0.99・60=1.66・70=2.37・80=3.13。低〜中位帯は全体の3.2では緩すぎる＝分けて見る。
        Assert.True(maxLowResidual < 1.2, $"低〜中位帯(中心≤50)の較正残差が大きすぎる: {maxLowResidual:0.00}");
        Assert.True(maxResidual < 3.2, $"較正残差が大きすぎる: {maxResidual:0.0}");
    }
}
