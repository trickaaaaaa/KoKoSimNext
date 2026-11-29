namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// センバツ選考枠（設計書05 §4, YAML駆動）。地区別の一般選考枠。21世紀枠は非採用（成績ベースのみ）。
/// 総数は基準年の実数（例年32校規模）。神宮枠は神宮優勝地区へ+1（§1.1）。
/// </summary>
public sealed record SenbatsuBerths
{
    /// <summary>地区→一般選考枠。合計31＋神宮枠1＝32校規模（設計書05 §4「例年32校規模」・21世紀枠は非採用）。
    /// 基準は2024年（第96回）以降の実数＝一般選考29（北海道1・東北3・関東東京6・北信越2・東海3・近畿6・中国2・四国2・九州4）
    /// ＋神宮1＋21世紀2＝32。21世紀枠2つぶんは、中国（実2→3）と九州（実4→5）へ1校ずつ上乗せして32に合わせている
    /// （枠の増やし先は、いずれも一般枠で次点の層が厚い西日本の地区としたゲーム側の簡略化）。</summary>
    public IReadOnlyDictionary<string, int> GeneralByRegion { get; init; } = new Dictionary<string, int>
    {
        ["hokkaido"] = 1,
        ["tohoku"] = 3,
        ["kanto"] = 4,
        ["tokyo"] = 1,      // 関東4＋東京1＋比較枠1＝計6（現実の「関東・東京6」に対応・issue #1852）
        ["hokushinetsu"] = 2,
        ["tokai"] = 3,
        ["kinki"] = 6,
        ["chugoku"] = 3,
        ["shikoku"] = 2,
        ["kyushu"] = 5,
    };

    /// <summary>関東と東京で取り合う比較枠（関東の次点＝5位と東京の次点＝準優勝を比べて決める・issue #1852）。
    /// 「関東・東京で計6校、6校目は関東5位と東京準優勝を比べる」現実の選考に対応。</summary>
    public int KantoTokyoShared { get; init; } = 1;

    public int GeneralFor(string region) => GeneralByRegion.TryGetValue(region, out var v) ? v : 0;
}

/// <summary>センバツ選考（設計書05 §4）。前年秋の地区大会順位＋神宮枠から機械的に選ぶ。</summary>
public static class SenbatsuSelection
{
    public const string Kanto = "kanto";
    public const string Tokyo = "tokyo";

    /// <summary>
    /// 選考を実行。regionPlacements=地区大会の最終順位（上位ほど当確・同じ回の負けは <see cref="LoserOrdering"/> で並び済み）。
    /// jinguChampionRegion=神宮優勝校の地区（+1枠）。各地区で「一般枠(＋神宮枠)」の上位校を選ぶ。
    /// 関東・東京は固定枠のあとに比較枠（<see cref="SenbatsuBerths.KantoTokyoShared"/>）があり、関東の次点と東京の次点を
    /// 「負けた試合の点差が小さい→強さ→ID」で比べて決める（<paramref name="lossMargins"/>＝校ID→負けた試合の点差。
    /// 無い学校は比べる点差が無い扱いで、強さ→IDで決まる）。神宮枠が関東か東京に付くときは、比較で漏れた方を先に取る。
    /// </summary>
    public static IReadOnlyList<School> Select(
        IReadOnlyDictionary<string, IReadOnlyList<School>> regionPlacements,
        SenbatsuBerths berths,
        string? jinguChampionRegion = null,
        IReadOnlyDictionary<int, int>? lossMargins = null)
    {
        var selected = new List<School>();
        foreach (var (region, placement) in regionPlacements.OrderBy(kv => kv.Key))
        {
            var count = berths.GeneralFor(region);
            // 関東・東京の神宮枠は共有プールの側で取る（比較で漏れた方を先に取るため）。
            if (region == jinguChampionRegion && !IsKantoTokyo(region)) count += 1; // 神宮枠（§1.1）
            selected.AddRange(placement.Take(System.Math.Max(0, count)));
        }
        selected.AddRange(SelectSharedKantoTokyo(regionPlacements, berths, jinguChampionRegion, lossMargins));
        return selected;
    }

    private static bool IsKantoTokyo(string? region) => region is Kanto or Tokyo;

    private static IEnumerable<School> SelectSharedKantoTokyo(
        IReadOnlyDictionary<string, IReadOnlyList<School>> regionPlacements, SenbatsuBerths berths,
        string? jinguChampionRegion, IReadOnlyDictionary<int, int>? lossMargins)
    {
        var slots = berths.KantoTokyoShared + (IsKantoTokyo(jinguChampionRegion) ? 1 : 0);
        if (slots <= 0) yield break;

        var kanto = new Queue<School>(
            regionPlacements.TryGetValue(Kanto, out var k) ? k.Skip(berths.GeneralFor(Kanto)) : Enumerable.Empty<School>());
        var tokyo = new Queue<School>(
            regionPlacements.TryGetValue(Tokyo, out var t) ? t.Skip(berths.GeneralFor(Tokyo)) : Enumerable.Empty<School>());

        // 先頭どうしを比べて上の方を取る。比較で漏れた方は、神宮枠の追加1校で先に取る。
        School? leftover = null;
        for (var i = 0; i < slots; i++)
        {
            if (leftover is not null) { yield return leftover; leftover = null; continue; }
            if (kanto.Count == 0 && tokyo.Count == 0) yield break;
            if (tokyo.Count == 0) { yield return kanto.Dequeue(); continue; }
            if (kanto.Count == 0) { yield return tokyo.Dequeue(); continue; }

            var kHead = kanto.Dequeue();
            var tHead = tokyo.Dequeue();
            var kantoWins = IsBetter(kHead, tHead, lossMargins);
            leftover = kantoWins ? tHead : kHead;
            yield return kantoWins ? kHead : tHead;
        }
    }

    /// <summary>a が b より上か。負けた試合の点差が小さい→強さの高い→学校ID順。</summary>
    internal static bool IsBetter(School a, School b, IReadOnlyDictionary<int, int>? lossMargins)
    {
        var ma = MarginOf(a, lossMargins);
        var mb = MarginOf(b, lossMargins);
        if (ma != mb) return ma < mb;
        if (a.Strength != b.Strength) return a.Strength > b.Strength;
        return a.Id < b.Id;
    }

    private static int MarginOf(School s, IReadOnlyDictionary<int, int>? lossMargins)
        => lossMargins is not null && lossMargins.TryGetValue(s.Id, out var m) ? m : int.MaxValue;
}
