namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 地区予選から県大会へ進む校数の地区ごとの内訳（issue #1819）。県の合計（<c>advance_total</c>）を、地区の学校数に
/// 比例して配る（最大剰余法）。学校のいる地区は少なくとも1校、地区の学校数を超えない。乱数を使わない＝決定論。
/// 対話の経路（Unity の DistrictEntry）と集計の経路（<see cref="GroupSplit"/>）が同じ配り方を使う。
/// </summary>
public static class DistrictAdvance
{
    /// <summary>合計 <paramref name="total"/> 校を、学校数 <paramref name="sizes"/> の地区へ配る。並びは地区Id順。</summary>
    public static int[] Allocate(int total, IReadOnlyList<int> sizes)
    {
        var n = sizes.Count;
        var result = new int[n];
        var capacity = sizes.Sum(s => System.Math.Max(0, s));
        if (n == 0 || capacity == 0) return result;
        total = System.Math.Clamp(total, 0, capacity);

        // 学校のいる地区へまず1校ずつ（合計が地区数より少なければ、学校の多い地区から）。
        var nonEmpty = Enumerable.Range(0, n).Where(i => sizes[i] > 0)
            .OrderByDescending(i => sizes[i]).ThenBy(i => i).ToList();
        var left = total;
        foreach (var i in nonEmpty)
        {
            if (left == 0) break;
            result[i] = 1;
            left--;
        }
        if (left == 0) return result;

        // 残りを、学校数に比例した取り分（1校ぶんを引いた残り）の大きい順に最大剰余法で配る。
        var share = new double[n];
        for (var i = 0; i < n; i++)
            share[i] = (double)total * System.Math.Max(0, sizes[i]) / capacity - result[i];
        var baseTake = new int[n];
        for (var i = 0; i < n; i++)
        {
            var room = System.Math.Max(0, sizes[i] - result[i]);
            baseTake[i] = System.Math.Min(room, System.Math.Max(0, (int)System.Math.Floor(share[i])));
        }
        var taken = baseTake.Sum();
        if (taken > left)
        {
            // 1校ずつ配った地区が多く、取り分の合計が残りを超える（小さい地区が先に1校ずつ取る）。
            // 先に配った残りの学校数に比例して、残りの校数を床で配り直す（取りすぎは起きない＝床の合計は残り校数以下）。
            var room = new int[n];
            for (var i = 0; i < n; i++) room[i] = System.Math.Max(0, sizes[i] - result[i]);
            var roomTotal = room.Sum();
            for (var i = 0; i < n; i++)
            {
                share[i] = roomTotal == 0 ? 0 : (double)left * room[i] / roomTotal;
                baseTake[i] = System.Math.Min(room[i], (int)System.Math.Floor(share[i]));
            }
            taken = baseTake.Sum();
        }
        for (var i = 0; i < n; i++) result[i] += baseTake[i];
        left -= taken;

        var order = Enumerable.Range(0, n)
            .OrderByDescending(i => share[i] - baseTake[i])
            .ThenByDescending(i => sizes[i])
            .ThenBy(i => i)
            .ToList();
        while (left > 0)
        {
            var progressed = false;
            foreach (var i in order)
            {
                if (left == 0) break;
                if (result[i] >= sizes[i]) continue;
                result[i]++;
                left--;
                progressed = true;
            }
            if (!progressed) break;
        }
        return result;
    }
}
