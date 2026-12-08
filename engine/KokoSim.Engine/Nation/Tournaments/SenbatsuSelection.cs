using System;
using KokoSim.Engine.Core;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// センバツ選考枠（設計書05 §4, YAML駆動）。地区別の一般選考枠＋21世紀枠（issue #1866・オーナー決定2026-12-01/02）。
/// 総数は基準年の実数（例年32校規模）。神宮枠は神宮優勝地区へ+1（§1.1）。
/// </summary>
public sealed record SenbatsuBerths
{
    /// <summary>地区→一般選考枠。合計29＋神宮枠1＋21世紀枠2＝32校規模（設計書05 §4）。
    /// 2024年（第96回）以降の実数そのまま＝一般選考29（北海道1・東北3・関東東京6・北信越2・東海3・近畿6・中国2・四国2・九州4）
    /// ＋神宮1＋21世紀2＝32（issue #1866・オーナー決定2026-12-01。旧実装は21世紀枠を採らず中国3・九州5へ上乗せしていた）。</summary>
    public IReadOnlyDictionary<string, int> GeneralByRegion { get; init; } = new Dictionary<string, int>
    {
        ["hokkaido"] = 1,
        ["tohoku"] = 3,
        ["kanto"] = 4,
        ["tokyo"] = 1,      // 関東4＋東京1＋比較枠1＝計6（現実の「関東・東京6」に対応・issue #1852）
        ["hokushinetsu"] = 2,
        ["tokai"] = 3,
        ["kinki"] = 6,
        ["chugoku"] = 2,
        ["shikoku"] = 2,
        ["kyushu"] = 4,
    };

    /// <summary>関東と東京で取り合う比較枠（関東の次点＝5位と東京の次点＝準優勝を比べて決める・issue #1852）。
    /// 「関東・東京で計6校、6校目は関東5位と東京準優勝を比べる」現実の選考に対応。</summary>
    public int KantoTokyoShared { get; init; } = 1;

    /// <summary>21世紀枠の選考係数（issue #1866・オーナー決定2026-12-01/02）。</summary>
    public CenturyBerthCoefficients Century { get; init; } = new();

    public int GeneralFor(string region) => GeneralByRegion.TryGetValue(region, out var v) ? v : 0;
}

/// <summary>
/// 21世紀枠の選考係数（設計書05 §4・issue #1866）。オーナー決定（2026-12-01/02）:
/// 候補＝秋の県大会の参加校数が <see cref="LargePrefectureEntrantThreshold"/> を上回る県はベスト
/// <see cref="RankThresholdLarge"/> 以上、それ以外はベスト <see cref="RankThresholdSmall"/> 以上
/// （2013年以降の実際の推薦条件）で、一般選考に選ばれず、甲子園に未出場か <see cref="MinYearsAway"/> 年以上
/// 出ていない学校。2校は「遠ざかっている年数・公立・県大会の順位」で重みを付けた抽選（東西の縛りは無し＝
/// 2024年〜の運用）。重みの具体値はゲーム側の調整（本係数がその正典）。
/// </summary>
public sealed record CenturyBerthCoefficients
{
    /// <summary>選ぶ人数（オーナー決定・2026-12-01）。</summary>
    public int Count { get; init; } = 2;

    /// <summary>この参加校数を上回る県は<see cref="RankThresholdLarge"/>、それ以外は<see cref="RankThresholdSmall"/>
    /// が推薦の条件（2013年以降の実際の運用・オーナー決定2026-12-02）。</summary>
    public int LargePrefectureEntrantThreshold { get; init; } = 128;

    /// <summary>参加校数が多い県（128校超）の推薦ライン＝ベスト32以上。</summary>
    public int RankThresholdLarge { get; init; } = 32;

    /// <summary>それ以外の県の推薦ライン＝ベスト16以上。</summary>
    public int RankThresholdSmall { get; init; } = 16;

    /// <summary>甲子園（夏・春とも）に出ていない年数がこれ以上、または未出場なら候補（オーナー決定・2026-12-01）。</summary>
    public int MinYearsAway { get; init; } = 10;

    /// <summary>重み付き抽選の基礎点（全候補に共通）。</summary>
    public double BaseWeight { get; init; } = 1.0;

    /// <summary>公立であることの加点（オーナー決定2026-12-01「公立は加点するが私立も可」＝除外ではなく加点）。</summary>
    public double PublicBonus { get; init; } = 1.0;

    /// <summary>甲子園から遠ざかっている年数1年あたりの加点。</summary>
    public double YearsAwayWeight { get; init; } = 0.08;

    /// <summary>年数の加点に使う上限（これより遠ざかっても加点は増えない）。</summary>
    public double MaxYearsAwayForWeight { get; init; } = 30.0;

    /// <summary>未出場（出場歴なし）を加点計算上「何年遠ざかっている」とみなすか。</summary>
    public double NeverAppearedYearsEquivalent { get; init; } = 30.0;

    /// <summary>県大会の順位1位（最上位）での加点。順位が推薦ラインに近づくほど0へ減らす。</summary>
    public double RankWeight { get; init; } = 1.0;
}

/// <summary>21世紀枠の候補1校ぶんの入力（設計書05 §4・issue #1866）。<paramref name="PrefecturePlacement"/>は
/// 秋の県大会の順位（1＝優勝）、<paramref name="PrefectureEntrantCount"/>はその県の秋の県大会の参加校数。
/// <paramref name="Region"/>はその県の所属地区（data/prefectures.yaml の region。関東と東京は選考で1つの地区にまとめる・issue #2183）。</summary>
public sealed record CenturyCandidate(
    School School, int PrefecturePlacement, int PrefectureEntrantCount, string Region = "");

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
    ///
    /// <para>21世紀枠（issue #1866）: <paramref name="centuryCandidates"/>・<paramref name="centuryRng"/> を渡すと、
    /// 一般選考で選ばれなかった候補から <see cref="SenbatsuBerths.Century"/> の人数ぶんを重み付き抽選で追加する。
    /// 専用の Fork した乱数（<paramref name="centuryRng"/>）だけを消費し、一般選考の決定論は変えない。
    /// <paramref name="records"/>（校ID→通算成績）を渡さないときは「甲子園への出場歴は無い」扱いで判定する
    /// （ヘッドレスの全国シムは出場履歴を引き継がないため。実ゲームは <c>GameSession.Records</c> を渡す）。</para>
    /// </summary>
    public static IReadOnlyList<School> Select(
        IReadOnlyDictionary<string, IReadOnlyList<School>> regionPlacements,
        SenbatsuBerths berths,
        string? jinguChampionRegion = null,
        IReadOnlyDictionary<int, int>? lossMargins = null,
        IReadOnlyList<CenturyCandidate>? centuryCandidates = null,
        SchoolRecordBook? records = null,
        int calendarYear = 0,
        IRandomSource? centuryRng = null)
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

        if (centuryCandidates is { Count: > 0 } && centuryRng is not null)
        {
            var alreadySelected = selected.Select(s => s.Id).ToHashSet();
            selected.AddRange(SelectCentury(centuryCandidates, alreadySelected, berths.Century, records, calendarYear, centuryRng));
        }
        return selected;
    }

    /// <summary>
    /// 21世紀枠（issue #1866・#2183）。実際と同じ3段階で絞る（2026-12-08 オーナー決定）。
    /// 推薦条件（県大会の順位・甲子園から遠ざかっている）を満たす学校だけを対象に、どの段階も
    /// 「公立・遠ざかった年数・県大会の順位」の重みで引く。
    /// <list type="number">
    /// <item>県で1校（条件を満たす学校が無い県は推薦なし）</item>
    /// <item>9つの地区で1校（関東と東京は1つの地区。推薦校が無い地区は候補なし）</item>
    /// <item>地区の候補から人数ぶん（重複なし）</item>
    /// </list>
    /// 県は県Id順・地区は地区名順に引く＝同じ乱数から同じ結果（決定論）。同じ県・同じ地区から2校は選ばれない。
    /// </summary>
    private static IReadOnlyList<School> SelectCentury(
        IReadOnlyList<CenturyCandidate> candidates, HashSet<int> alreadySelectedIds,
        CenturyBerthCoefficients coeff, SchoolRecordBook? records, int calendarYear, IRandomSource rng)
    {
        var pool = candidates
            .Where(c => !alreadySelectedIds.Contains(c.School.Id))
            .Where(c => MeetsRankThreshold(c, coeff))
            .Where(c => MeetsAwayCondition(c.School.Id, records, calendarYear, coeff))
            .ToList();

        double Weight(CenturyCandidate c) => WeightOf(c, records, calendarYear, coeff);
        CenturyCandidate PickOne(IReadOnlyList<CenturyCandidate> group)
            => group[WeightedPickIndex(rng, group.Select(Weight).ToList())];

        // 1) 県で1校。
        var prefectureNominees = pool
            .GroupBy(c => c.School.PrefectureId)
            .OrderBy(g => g.Key)
            .Select(g => PickOne(g.ToList()))
            .ToList();

        // 2) 地区で1校。
        var finalists = prefectureNominees
            .GroupBy(c => CenturyDistrictOf(c.Region))
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => PickOne(g.ToList()))
            .ToList();

        // 3) 地区の候補から人数ぶん。
        var picked = new List<School>();
        for (var i = 0; i < coeff.Count && finalists.Count > 0; i++)
        {
            var idx = WeightedPickIndex(rng, finalists.Select(Weight).ToList());
            picked.Add(finalists[idx].School);
            finalists.RemoveAt(idx);
        }
        return picked;
    }

    /// <summary>21世紀枠の選考で使う地区（9地区）。関東と東京は1つの地区にまとめる。</summary>
    internal static string CenturyDistrictOf(string region) => IsKantoTokyo(region) ? Kanto : region;

    /// <summary>推薦の条件（県の参加校数で32/16を切る・2013年以降の実際の運用）を満たすか。</summary>
    internal static bool MeetsRankThreshold(CenturyCandidate c, CenturyBerthCoefficients coeff)
    {
        var threshold = RankThresholdFor(c.PrefectureEntrantCount, coeff);
        return c.PrefecturePlacement >= 1 && c.PrefecturePlacement <= threshold;
    }

    private static int RankThresholdFor(int entrantCount, CenturyBerthCoefficients coeff)
        => entrantCount > coeff.LargePrefectureEntrantThreshold ? coeff.RankThresholdLarge : coeff.RankThresholdSmall;

    /// <summary>甲子園（夏・春とも）に未出場、または <see cref="CenturyBerthCoefficients.MinYearsAway"/> 年以上出ていないか。
    /// <paramref name="records"/> が無い、または記録が無い学校は「未出場」扱い。</summary>
    internal static bool MeetsAwayCondition(int schoolId, SchoolRecordBook? records, int calendarYear, CenturyBerthCoefficients coeff)
    {
        var years = YearsSinceLastAppearance(schoolId, records, calendarYear);
        return years is null || years >= coeff.MinYearsAway;
    }

    /// <summary>直近の甲子園出場（夏・春のどちらか遅い方）から何年経ったか。出場記録が無ければ null（＝未出場）。</summary>
    internal static int? YearsSinceLastAppearance(int schoolId, SchoolRecordBook? records, int calendarYear)
    {
        if (records is null || !records.Records.TryGetValue(schoolId, out var r)) return null;
        var last = Math.Max(r.LastSummerYear ?? 0, r.LastSpringYear ?? 0);
        return last <= 0 ? null : calendarYear - last;
    }

    private static double WeightOf(CenturyCandidate c, SchoolRecordBook? records, int calendarYear, CenturyBerthCoefficients coeff)
    {
        var w = coeff.BaseWeight;
        if (c.School.Establishment == Establishment.Public) w += coeff.PublicBonus;
        var years = YearsSinceLastAppearance(c.School.Id, records, calendarYear) ?? coeff.NeverAppearedYearsEquivalent;
        w += Math.Min(years, coeff.MaxYearsAwayForWeight) * coeff.YearsAwayWeight;
        var threshold = RankThresholdFor(c.PrefectureEntrantCount, coeff);
        var rankFactor = Math.Max(0.0, 1.0 - (c.PrefecturePlacement - 1.0) / threshold);
        w += rankFactor * coeff.RankWeight;
        return Math.Max(w, 0.01);
    }

    /// <summary>重みの合計から一様乱数1回で1件選ぶ（<see cref="NationGenerator"/> の地区抽選と同型）。</summary>
    private static int WeightedPickIndex(IRandomSource rng, IReadOnlyList<double> weights)
    {
        var total = weights.Sum();
        if (total <= 0) return 0;
        var r = rng.NextDouble() * total;
        for (var i = 0; i < weights.Count; i++)
        {
            r -= weights[i];
            if (r < 0) return i;
        }
        return weights.Count - 1;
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
