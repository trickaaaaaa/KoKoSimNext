using System.Collections.Generic;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 転任のとき、控えてある学校 ID の並びを付け替える（春季地区予選の免除校 #2362・発表済みのセンバツ出場校 #2464）。
/// 控えは<b>学校</b>に付く。自校は専用 ID で控えるので、そのまま持ち越すと転任先の新しい学校が前の学校の資格をもらい、
/// 転任先の学校は全国から外れた ID のまま残って大会から消える。
/// </summary>
public static class SchoolIdHandover
{
    /// <summary>
    /// 自校の専用 ID は旧校の新しい ID（全国へ戻った ID）へ、転任先の ID は自校の専用 ID へ付け替える。
    /// 並びはそのまま、同じ学校が2つになるときは先の1つだけ残す。
    /// </summary>
    public static List<int> Remap(IReadOnlyList<int> schoolIds, int managerId, int oldSchoolId, int targetSchoolId)
    {
        var result = new List<int>(schoolIds.Count);
        foreach (var id in schoolIds)
        {
            var mapped = Map(id, managerId, oldSchoolId, targetSchoolId);
            if (!result.Contains(mapped)) result.Add(mapped);
        }
        return result;
    }

    /// <summary>1校ぶんの付け替え。</summary>
    public static int Map(int id, int managerId, int oldSchoolId, int targetSchoolId)
        => id == managerId ? oldSchoolId : id == targetSchoolId ? managerId : id;
}
