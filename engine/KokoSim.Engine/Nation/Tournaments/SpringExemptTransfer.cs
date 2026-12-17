using System.Collections.Generic;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 転任のとき、春季地区予選の免除校（前年秋の県大会の上位・自校は専用 ID で控える。issue #1819）を付け替える（issue #2362）。
/// 免除は<b>学校</b>に付く。自校の専用 ID を持ち越すと、転任先の新しい学校が前の学校の免除をもらってしまう。
/// </summary>
public static class SpringExemptTransfer
{
    /// <summary>
    /// 旧校の免除は旧校の新しい ID（全国へ戻った ID）へ、転任先の免除は自校の専用 ID へ付け替える。
    /// 県を跨ぐ転任は控えが旧県の学校だけなので空にする（転任先の県の免除は、その県の秋の順位を知らないので控えが無い）。
    /// </summary>
    public static List<int> Remap(
        IReadOnlyList<int> exemptIds, int managerId, int oldSchoolId, int targetSchoolId, bool samePrefecture)
    {
        if (!samePrefecture) return new List<int>();
        var result = new List<int>(exemptIds.Count);
        foreach (var id in exemptIds)
        {
            var mapped = id == managerId ? oldSchoolId : id == targetSchoolId ? managerId : id;
            if (!result.Contains(mapped)) result.Add(mapped);
        }
        return result;
    }
}
