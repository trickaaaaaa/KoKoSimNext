using KokoSim.Engine.Core;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 地区大会の組み合わせの決まりで「同じ県の学校どうしを何回戦まで離すか」（issue #2332）。
/// <see cref="RankB"/> が 0 なら同じ県のどの学校どうしでも。<see cref="Level"/> 1＝決勝まで当たらない（別の山＝半分）、
/// 2＝準決勝まで当たらない（別の4分の1）。<see cref="ExceptHost"/> は開催県には当てない（関東）。
/// </summary>
public sealed record RegionalSeparation(int RankA, int RankB, int Level, bool ExceptHost);

/// <summary>
/// 地区大会の抽選の決まり（issue #2332・regional-tournaments.yaml の <c>draw:</c>）。県大会の順位をもとに、
/// 1位校のシード（不戦勝で準々決勝から）・初戦で当たらない組（同じ県・1位校どうし）・同じ県の学校を離す回戦を決める。
/// 決まりの無い地区は <see cref="Default"/>（同じ県・1位校どうしは初戦で当たらない）。
/// </summary>
public sealed record RegionalDrawRule
{
    /// <summary>各県の1位校を不戦勝にして2回戦（16枠なら準々決勝）から出す（東海・四国）。</summary>
    public bool ChampionsSeeded { get; init; }
    /// <summary>開催県の1位校だけを不戦勝にする（関東の「スーパーシード」）。</summary>
    public bool HostChampionSeeded { get; init; }
    /// <summary>同じ県の学校どうしは初戦で当たらない。</summary>
    public bool AvoidSamePrefFirstMatch { get; init; } = true;
    /// <summary>1位校どうしは初戦で当たらない。</summary>
    public bool AvoidChampionsFirstMatch { get; init; } = true;
    /// <summary>同じ県の学校を離す回戦。</summary>
    public IReadOnlyList<RegionalSeparation> Separations { get; init; } = System.Array.Empty<RegionalSeparation>();

    public static RegionalDrawRule Default { get; } = new();
}

/// <summary>出場校の県（ローマ字）と県大会の順位（1始まり）。地区大会の抽選が読む。</summary>
public readonly record struct RegionalSeed(string Pref, int Rank);

/// <summary>地区大会の抽選に渡す一式（決まり・出場校の県と順位・開催県）。</summary>
public sealed record RegionalDrawPlan(RegionalDrawRule Rule, IReadOnlyDictionary<int, RegionalSeed> Seeds, string? HostPref)
{
    /// <summary>県ごとの順位付きの並び（県大会の上位から）から組む。順位はその県の中の並び順＋1。</summary>
    public static RegionalDrawPlan FromPlacements(
        RegionalDrawRule rule, IEnumerable<(string Pref, IReadOnlyList<School> Ranked)> placements, string? hostPref)
    {
        var seeds = new Dictionary<int, RegionalSeed>();
        foreach (var (pref, ranked) in placements)
            for (var i = 0; i < ranked.Count; i++)
                if (ranked[i] is { } s && !seeds.ContainsKey(s.Id)) seeds[s.Id] = new RegionalSeed(pref, i + 1);
        return new RegionalDrawPlan(rule, seeds, hostPref);
    }

    /// <summary>
    /// 出場校の並び（県ごとに県大会の上位から並び、出場校決定戦の勝者は後ろ）から順位を読み取って組む。
    /// 県は <see cref="School.PrefectureId"/>、順位はその県の学校が並びに出てきた順（1始まり）。地区大会の出場校を
    /// 組む口（Unity の RegionalEntry・SpringRegionalEntry）は県・順位の順に並べて渡すので、開幕待ちで控えた出場校からも同じ順位になる。
    /// </summary>
    public static RegionalDrawPlan FromFieldOrder(RegionalDrawRule rule, IEnumerable<School> field, string? hostPref)
    {
        var seeds = new Dictionary<int, RegionalSeed>();
        var countByPref = new Dictionary<string, int>();
        foreach (var s in field)
        {
            if (s is null || seeds.ContainsKey(s.Id)) continue;
            var pref = s.PrefectureId >= 0 && s.PrefectureId < PrefectureNames.JisOrder.Count ? PrefectureNames.JisOrder[s.PrefectureId] : "";
            countByPref.TryGetValue(pref, out var c);
            countByPref[pref] = c + 1;
            seeds[s.Id] = new RegionalSeed(pref, c + 1);
        }
        return new RegionalDrawPlan(rule, seeds, hostPref);
    }

    /// <summary>組み合わせを抽選する（<see cref="RegionalDraw.Arrange"/>）。</summary>
    public School?[] Arrange(IReadOnlyList<School> entrants, IRandomSource drawRng)
        => RegionalDraw.Arrange(entrants, this, drawRng);
}

/// <summary>
/// 地区大会の組み合わせ抽選（issue #2332）。県大会・甲子園の <see cref="TournamentDraw.Arrange"/> は変えず、地区大会だけここで組む。
///
/// <para>やり方: 不戦勝の枠（出場校数が2の冪でないとき）を決まりどおりの学校（1位校／開催県の1位校）へ渡し、残りを抽選で空きへ
/// 配る。決まり（初戦で当たらない組・同じ県を離す回戦）を破る並びは引き直す。どうしても満たせない組み合わせ（春の近畿の8校の
/// うち6校が1位校など）は、軽い決まりから外して組む＝<b>1位校どうしの初戦（違反の数を0・1・2・3組と増やし、最後に無制限）→
/// 同じ県を離す回戦 → 同じ県どうしの初戦</b>の順。同じ県の学校を離す決まりは最後まで守る（issue #2363・オーナー判断）。</para>
///
/// <para><b>決定論</b>: 乱数は呼び出し側が Fork した抽選専用の列（<see cref="TournamentDraw.DrawStreamId"/>）だけを使う。
/// 試合の列は進めない。</para>
/// </summary>
public static class RegionalDraw
{
    /// <summary>1段の決まりで試す置き方の上限（バックトラックの手数）。16校なら数百手で見つかる。</summary>
    public const int StepsPerLevel = 200_000;

    /// <summary>1段の決まりで、不戦勝の学校の選び方から引き直す回数。</summary>
    private const int Rounds = 40;

    public static School?[] Arrange(IReadOnlyList<School> entrants, RegionalDrawPlan plan, IRandomSource drawRng)
    {
        if (entrants is null) throw new System.ArgumentNullException(nameof(entrants));
        if (entrants.Count == 0) throw new System.ArgumentException("参加校が空です。", nameof(entrants));
        var n = entrants.Count;
        var size = TournamentEngine.NextPowerOfTwo(n);
        if (n <= 2) return TournamentDraw.Arrange(entrants, drawRng);

        // 不戦勝の枠: 純シード配置で null になる枠の相方（＝今の県大会と同じ位置）。その数だけ不戦勝の学校を選ぶ。
        var order = TournamentEngine.SeedOrder(size);
        var isNull = new bool[size];
        for (var slot = 0; slot < size; slot++) isNull[slot] = order[slot] - 1 >= n;
        var byeMates = Enumerable.Range(0, size).Where(s => !isNull[s] && isNull[s ^ 1]).ToList();
        var openSlots = Enumerable.Range(0, size).Where(s => !isNull[s] && !isNull[s ^ 1]).ToList();
        var related = FirstMatchRelation(isNull);

        var seedOf = (System.Func<School, RegionalSeed>)(s => plan.Seeds.TryGetValue(s.Id, out var v) ? v : new RegionalSeed("", 99));
        var prefCount = entrants.GroupBy(s => seedOf(s).Pref).ToDictionary(g => g.Key, g => g.Count());

        // 決まりの段。満たせなければ軽い決まりから外す＝1位校どうしの初戦（違反の組数の上限を増やす）→ 同じ県を離す回戦 → 何も守らない。
        // 同じ県どうしの初戦は最後の段の手前まで守る。
        // 各段で、不戦勝の学校の選び方（同じ順位の中の抽選）と置き方を何通りか引き直す（不戦勝の学校を先に決め切るので、
        // 残った学校どうしが同じ県になって行き詰まることがある＝春の関東の千葉2位と3位など）。
        var steps = new Strictness[]
        {
            new(true, true, 0), new(true, true, 1), new(true, true, 2), new(true, true, 3), new(true, true, int.MaxValue),
            new(false, true, int.MaxValue), new(false, false, int.MaxValue),
        };
        for (var level = 0; level < steps.Length; level++)
        {
            var strict = steps[level];
            for (var round = 0; round < Rounds; round++)
            {
                var byeSchools = ByeCandidates(entrants, plan, seedOf, byeMates.Count, drawRng);
                var others = entrants.Where(s => !byeSchools.Contains(s)).ToList();
                Shuffle(others, drawRng);
                // 縛りの強い学校（1位校・同じ県の学校が多い県）から置く＝早く行き詰まりに気づく。並びの同点は抽選順のまま。
                others = others.OrderBy(s => seedOf(s).Rank == 1 ? 0 : 1).ThenByDescending(s => prefCount[seedOf(s).Pref]).ToList();
                var slots = new School?[size];
                var budget = StepsPerLevel / Rounds;
                var champClashes = 0;
                if (Place(slots, byeSchools, byeMates, 0, plan, seedOf, related, strict, drawRng, ref budget, ref champClashes)
                    && Place(slots, others, openSlots, 0, plan, seedOf, related, strict, drawRng, ref budget, ref champClashes))
                    return slots;
                if (!strict.SamePref) break;
            }
        }
        throw new System.InvalidOperationException("到達しない（最後の level 6 は必ず置ける）");
    }

    /// <summary>決まりの段。<see cref="ChampionLimit"/> は1位校どうしが初戦で当たってよい組数の上限。</summary>
    private readonly record struct Strictness(bool Separations, bool SamePref, int ChampionLimit);

    /// <summary>学校を1校ずつ空いた枠へ置く（枠の順は抽選）。決まりを破る置き方は戻ってやり直す。</summary>
    private static bool Place(
        School?[] slots, List<School> schools, List<int> candidates, int index, RegionalDrawPlan plan,
        System.Func<School, RegionalSeed> seedOf, bool[,] related, Strictness strict, IRandomSource rng, ref int budget,
        ref int champClashes)
    {
        if (index == schools.Count) return true;
        if (--budget < 0) return false;
        var school = schools[index];
        var free = candidates.Where(c => slots[c] is null).ToList();
        Shuffle(free, rng);
        foreach (var slot in free)
        {
            var clashes = Clashes(slots, slot, school, plan, seedOf, related, strict);
            if (clashes < 0 || champClashes + clashes > strict.ChampionLimit) continue;
            slots[slot] = school;
            champClashes += clashes;
            if (Place(slots, schools, candidates, index + 1, plan, seedOf, related, strict, rng, ref budget, ref champClashes)) return true;
            slots[slot] = null;
            champClashes -= clashes;
            if (budget < 0) return false;
        }
        return false;
    }

    /// <summary>
    /// <paramref name="school"/> を <paramref name="slot"/> に置いたとき、もう置いた学校との決まりを破るか。守る決まりを破るなら -1
    /// （置けない）、それ以外は1位校どうしが初戦で当たる新しい組の数（<see cref="Strictness.ChampionLimit"/> との比べは呼び出し側）。
    /// </summary>
    private static int Clashes(
        School?[] slots, int slot, School school, RegionalDrawPlan plan, System.Func<School, RegionalSeed> seedOf,
        bool[,] related, Strictness strict)
    {
        if (!strict.SamePref) return 0;
        var rule = plan.Rule;
        var me = seedOf(school);
        var size = slots.Length;
        var champClashes = 0;
        for (var other = 0; other < size; other++)
        {
            if (slots[other] is not { } t) continue;
            var it = seedOf(t);
            var samePref = me.Pref.Length > 0 && me.Pref == it.Pref;
            if (related[slot, other])
            {
                if (rule.AvoidSamePrefFirstMatch && samePref) return -1;
                if (rule.AvoidChampionsFirstMatch && me.Rank == 1 && it.Rank == 1) champClashes++;
            }
            if (strict.Separations && samePref)
            {
                foreach (var sep in rule.Separations)
                {
                    if (sep.ExceptHost && me.Pref == plan.HostPref) continue;
                    if (!RanksMatch(sep, me.Rank, it.Rank)) continue;
                    var block = sep.Level <= 1 ? size / 2 : size / 4;
                    if (block > 1 && slot / block == other / block) return -1;
                }
            }
        }
        return champClashes;
    }

    /// <summary>
    /// 初戦で当たりうる枠どうし（<see cref="FirstMatchPairs"/> と同じ組み立て・枠の空きだけで決まる）。
    /// </summary>
    private static bool[,] FirstMatchRelation(bool[] isNull)
    {
        var size = isNull.Length;
        var rel = new bool[size, size];
        void Link(int a, int b) { rel[a, b] = true; rel[b, a] = true; }
        for (var i = 0; i + 1 < size; i += 2)
        {
            if (!isNull[i] && !isNull[i + 1]) { Link(i, i + 1); continue; }
            var bye = !isNull[i] ? i : !isNull[i + 1] ? i + 1 : -1;
            if (bye < 0) continue;
            var block = i / 4 * 4;
            var other = i == block ? block + 2 : block;
            if (other + 1 >= size) continue;
            if (!isNull[other] && !isNull[other + 1]) { Link(bye, other); Link(bye, other + 1); }
            else if (!isNull[other]) Link(bye, other);
            else if (!isNull[other + 1]) Link(bye, other + 1);
        }
        return rel;
    }

    /// <summary>不戦勝を受ける学校（先頭から <paramref name="byes"/> 校）。決まりの学校が先、足りない分は抽選。</summary>
    private static List<School> ByeCandidates(
        IReadOnlyList<School> entrants, RegionalDrawPlan plan, System.Func<School, RegionalSeed> seedOf, int byes, IRandomSource rng)
    {
        var first = new List<School>();
        if (plan.Rule.ChampionsSeeded) first.AddRange(entrants.Where(s => seedOf(s).Rank == 1));
        else if (plan.Rule.HostChampionSeeded && plan.HostPref is { } host)
            first.AddRange(entrants.Where(s => seedOf(s).Rank == 1 && seedOf(s).Pref == host));
        var rest = entrants.Where(s => !first.Contains(s)).ToList();
        Shuffle(first, rng);
        // 足りない分は順位の高い順（同じ順位の中は抽選）。
        Shuffle(rest, rng);
        rest = rest.OrderBy(s => seedOf(s).Rank).ToList();
        return first.Concat(rest).Take(byes).ToList();
    }

    /// <summary>
    /// 初戦で当たりうる組。1回戦の2校。不戦勝の学校は、隣の組（1回戦の2校のどちらか、または隣も不戦勝ならその学校）。
    /// </summary>
    public static IEnumerable<(School A, School B)> FirstMatchPairs(School?[] slots)
    {
        for (var i = 0; i + 1 < slots.Length; i += 2)
        {
            var a = slots[i];
            var b = slots[i + 1];
            if (a is not null && b is not null) { yield return (a, b); continue; }
            var bye = a ?? b;
            if (bye is null) continue;
            // 不戦勝: 2回戦の相手は隣の1回戦の組から上がってくる学校（4枠ごとの片割れ）。
            var block = i / 4 * 4;
            var other = i == block ? block + 2 : block;
            if (other + 1 >= slots.Length) continue;
            var c = slots[other];
            var d = slots[other + 1];
            if (c is not null && d is not null) { yield return (bye, c); yield return (bye, d); }
            else if ((c ?? d) is { } nextBye && i == block) yield return (bye, nextBye);   // 不戦勝どうしは1回だけ数える
        }
    }

    private static bool RanksMatch(RegionalSeparation sep, int r1, int r2)
    {
        if (sep.RankA == 0 && sep.RankB == 0) return true;
        if (sep.RankB == 0) return r1 == sep.RankA || r2 == sep.RankA;
        return (r1 == sep.RankA && r2 == sep.RankB) || (r1 == sep.RankB && r2 == sep.RankA);
    }

    private static void Shuffle<T>(List<T> list, IRandomSource rng)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = rng.NextInt(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
