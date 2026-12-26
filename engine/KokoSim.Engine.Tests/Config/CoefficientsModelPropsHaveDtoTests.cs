using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Config;
using Xunit;

namespace KokoSim.Engine.Tests.Config;

/// <summary>
/// issue #3088（元 #2668）: Model（C#の係数クラス）の書き込めるプロパティが、対応する DTO に<b>無い</b>と、
/// YAML に置けない（足すと「知らない鍵」で赤）うえ、一致テストも何も言わない＝不変条件 #4 の穴になる
/// （実例: <c>TrainabilityCoefficients.Stuff</c>）。DTO の <c>ToModel()</c> が返す型ごとに突き合わせる。
/// </summary>
public sealed class CoefficientsModelPropsHaveDtoTests
{
    // 意図的に YAML へ出さない Model のプロパティ（型名.プロパティ名 → 理由）。
    private static readonly Dictionary<string, string> Excluded = new(StringComparer.Ordinal)
    {
        ["BaserunningCoefficients.WildThrowOnSafeHomeRaceProb"] =
            "撮影専用（ForcedOutcome が上書きする）。通常は 0.0 固定で YAML には出さない",
        ["PitchingCoefficients.ControlSigmaInterceptCm"] = AliasedControlSigma,
        ["PitchingCoefficients.ControlSigmaSlopeCmPerPoint"] = AliasedControlSigma,
        ["PitchingCoefficients.ControlSigmaMinCm"] = AliasedControlSigma,
        ["PitchingCoefficients.ControlSigmaExtraBelowCmPerPoint"] = AliasedControlSigma,
        ["PitchingCoefficients.ControlSigmaExtraAboveCmPerPoint"] = AliasedControlSigma,
        ["PitchingCoefficients.ControlShapeWideExponent"] = AliasedControlSigma,
        ["PitchingCoefficients.ControlShapeTallExponent"] = AliasedControlSigma,
        ["BattingCoefficients.AimSigmaXMeters"] = "DTO では AimSigmaXM（YAML 鍵 aim_sigma_x_m）で束縛。ToModel で写している",
        ["BattingCoefficients.AimSigmaYMeters"] = "DTO では AimSigmaYM（YAML 鍵 aim_sigma_y_m）で束縛。ToModel で写している",
        ["BaserunningCoefficients.BatteryMissLowY"] = "DTO では BatteryMissLowYM（YAML 鍵 battery_miss_low_y_m）で束縛。ToModel で写している",
    };

    private const string AliasedControlSigma = "入れ子の control_to_sigma 節（ControlToSigmaDto）から ToModel で写している";

    [Fact]
    public void EveryWritableModelProperty_HasMatchingDtoProperty()
    {
        var dtoTypes = typeof(CoefficientsLoader).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public)
            .Where(t => t.Name.EndsWith("Dto", StringComparison.Ordinal))
            .ToList();
        Assert.True(dtoTypes.Count > 30, $"DTO が少なすぎる（{dtoTypes.Count}）。走査が壊れている");

        var missing = new List<string>();
        var checkedModels = 0;
        foreach (var dto in dtoTypes)
        {
            var toModel = dto.GetMethod("ToModel", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes);
            if (toModel is null) continue;
            var model = toModel.ReturnType;
            if (model.IsGenericType || model.IsPrimitive || model == typeof(string)) continue;
            if (!(model.Namespace?.StartsWith("KokoSim", StringComparison.Ordinal) ?? false)) continue;

            checkedModels++;
            var dtoProps = dto.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var p in model.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!p.CanWrite || p.GetIndexParameters().Length > 0) continue;
                // 入れ子の係数（別 DTO から入る）・辞書・配列は対象外。数値と真偽の葉だけを見る。
                if (!(p.PropertyType == typeof(double) || p.PropertyType == typeof(int) || p.PropertyType == typeof(bool))) continue;
                if (Excluded.ContainsKey($"{model.Name}.{p.Name}")) continue;
                if (!dtoProps.Contains(p.Name)) missing.Add($"{model.Name}.{p.Name}（DTO: {dto.Name}）");
            }
        }

        Assert.True(checkedModels > 20, $"突き合わせた Model が少なすぎる（{checkedModels}）");
        Assert.True(missing.Count == 0,
            $"DTO に無い Model の係数が {missing.Count} 件（YAML に置けない・一致テストの死角。"
            + "DTO と YAML に足すか、理由つきで Excluded へ）:\n" + string.Join("\n", missing));
    }
}
