using System;
using System.Collections.Generic;
using System.Linq;

namespace KokoSim.Engine.Season;

/// <summary>
/// 背番号（1〜20＝ベンチ入り、0＝ベンチ外, 設計書06 §3.3b）の割当・検証を集約する純データ操作。
/// 監督がメンバー設定画面で自由割当する前提だが、ロスター内で 1〜20 は一意（重複させない）を保証する。
/// 乱数を一切含まない決定論的操作（不変条件#2）。UnityEngine 非依存（不変条件#3）。
/// </summary>
public static class UniformNumberAssigner
{
    /// <summary>ベンチ入り上限＝背番号の最大値（1〜20）。</summary>
    public const int BenchSize = 20;

    /// <summary>
    /// 背番号1＝投手能力（投手総合 <see cref="Nation.TeamStrengthProfile.PitcherComposite"/>＝画面の「投」のランクと同じ物差し）の
    /// 最上位。1番は試合で先発のマウンドに立つ番号なので、総合力ではなく投手としての力で選ぶ。
    /// 残りは総合力（<see cref="DevelopingPlayer.AverageLevel"/>）の高い順に 2〜20、それ以外は 0（ベンチ外）。
    /// 既存割当は破棄して全再割当する。同点は元のロスター順を保つ（安定ソート＝決定論）。
    /// 新規ゲーム・転任の初期割当と、メンバー設定画面の「能力順で自動割当」に使う。
    /// </summary>
    public static void AutoAssign(IReadOnlyList<DevelopingPlayer> roster)
    {
        if (roster is null) throw new ArgumentNullException(nameof(roster));
        if (roster.Count == 0) return;

        var ace = roster
            .Select((player, index) => (player, index))
            .OrderByDescending(t => Nation.TeamStrengthProfile.PitcherComposite(t.player, StrengthDefaults))
            .ThenBy(t => t.index)
            .First().player;

        var ranked = roster
            .Where(p => !ReferenceEquals(p, ace))
            .OrderByDescending(p => p.AverageLevel())
            .ToList();

        ace.UniformNumber = 1;
        for (var rank = 0; rank < ranked.Count; rank++)
            ranked[rank].UniformNumber = rank + 2 <= BenchSize ? rank + 2 : 0;

        // 2〜9番に入る8人（総合の上位8人）は変えず、その8人の番号を守備適性で並べ替える（issue #3152）。
        // 8人に満たないときは並べ替えない（欠員の守備位置を割り当てる意味が無い）。
        if (ranked.Count < FieldSlotCount) return;
        var best = BestFieldAssignment(ranked.Take(FieldSlotCount).ToList());
        for (var i = 0; i < FieldSlotCount; i++)
            ranked[i].UniformNumber = FirstFieldNumber + best[i];
    }

    // 背番号2〜9＝捕・一・二・三・遊・左・中・右（RosterTeamBuilder の守備スロット順と同じ）。
    private const int FirstFieldNumber = 2;
    private const int FieldSlotCount = 8;
    private static readonly Match.Field.FieldPosition[] FieldSlots =
    {
        Match.Field.FieldPosition.Catcher, Match.Field.FieldPosition.FirstBase, Match.Field.FieldPosition.SecondBase,
        Match.Field.FieldPosition.ThirdBase, Match.Field.FieldPosition.Shortstop, Match.Field.FieldPosition.LeftField,
        Match.Field.FieldPosition.CenterField, Match.Field.FieldPosition.RightField,
    };
    private static readonly Match.Fielding.FieldingCoefficients FieldingDefaults = new();

    /// <summary>
    /// 野手8人を8つの守備位置へ、実効守備力（<see cref="EffectiveFielding.Raw(DevelopingPlayer, Match.Field.FieldPosition, Match.Fielding.FieldingCoefficients)"/>）の
    /// 総和が最大になるよう割り当てる。8!=40320通りの全探索。同点は先に見つかった（＝入力順に近い）割当を採る。
    /// </summary>
    private static int[] BestFieldAssignment(IReadOnlyList<DevelopingPlayer> fielders)
    {
        var n = FieldSlotCount;
        var weight = new double[n][];
        for (var i = 0; i < n; i++)
        {
            weight[i] = new double[n];
            for (var j = 0; j < n; j++)
                weight[i][j] = EffectiveFielding.Raw(fielders[i], FieldSlots[j], FieldingDefaults);
        }

        var used = new bool[n];
        var current = new int[n];
        var best = new int[n];
        var bestScore = double.NegativeInfinity;

        void Recurse(int i, double score)
        {
            if (i == n)
            {
                if (score > bestScore) { bestScore = score; Array.Copy(current, best, n); }
                return;
            }
            for (var j = 0; j < n; j++)
            {
                if (used[j]) continue;
                used[j] = true;
                current[i] = j;
                Recurse(i + 1, score + weight[i][j]);
                used[j] = false;
            }
        }

        Recurse(0, 0);
        return best;
    }

    private static readonly Nation.TeamStrengthCoefficients StrengthDefaults = new();

    /// <summary>
    /// 空いている背番号（1〜20）を、ベンチ外（<see cref="DevelopingPlayer.UniformNumber"/> == 0）の部員の中から
    /// <see cref="DevelopingPlayer.AverageLevel"/> 降順（同点は元のロスター順＝安定ソート）で、番号の小さい順に詰める。
    /// 既存の割当（1〜20 を持つ選手）は変更しない。ベンチ外か空き番号のどちらかが尽きたら止める
    /// （部員が20人未満なら空きが残るのは正常）。乱数不使用（不変条件#2）。
    /// <para>背番号1が空いているときは、総合力ではなく投手らしい選手に渡す（issue #2961）。投手と判定される選手
    /// （<see cref="PitcherRoleResolver.CurrentRole(DevelopingPlayer)"/>）を先に、その中で投手総合
    /// （<see cref="Nation.TeamStrengthProfile.PitcherComposite"/>）が高い順。同点は元のロスター順。投手と判定される
    /// 候補が居なければ、残りの候補の投手総合の最上位。候補は既定ではベンチ外だけ（プレイヤーが付けた番号を動かさない）。
    /// <paramref name="promoteAceFromBench"/>＝true（新チーム発足）のときは番号を持つ在籍部員（10番台の2年生投手など）も
    /// 候補にし、選ばれた選手の元の番号は空きとして詰め直す。</para>
    /// </summary>
    public static void FillVacancies(IReadOnlyList<DevelopingPlayer> roster, bool promoteAceFromBench = false)
    {
        if (roster is null) throw new ArgumentNullException(nameof(roster));

        if (!roster.Any(p => p.UniformNumber == 1))
        {
            var candidates = roster
                .Select((player, index) => (player, index))
                .Where(t => promoteAceFromBench || t.player.UniformNumber == 0)
                .OrderByDescending(t => PitcherRoleResolver.CurrentRole(t.player))
                .ThenByDescending(t => Nation.TeamStrengthProfile.PitcherComposite(t.player, StrengthDefaults))
                .ThenBy(t => t.index)
                .ToList();
            if (candidates.Count > 0) candidates[0].player.UniformNumber = 1;
        }

        var taken = new HashSet<int>();
        foreach (var p in roster)
            if (p.UniformNumber > 0) taken.Add(p.UniformNumber);

        var vacant = new List<int>();
        for (var n = 1; n <= BenchSize; n++)
            if (!taken.Contains(n)) vacant.Add(n);

        // 空いた2〜9番は、その番号の守備位置の実効守備力がいちばん高いベンチ外の選手へ（issue #3152）。
        // 番号の小さい順に1つずつ選ぶ。同点は元のロスター順。
        var pool = roster.Where(p => p.UniformNumber == 0).ToList();
        var rest = new List<int>();
        foreach (var number in vacant)
        {
            var slot = number - FirstFieldNumber;
            if (slot < 0 || slot >= FieldSlotCount) { rest.Add(number); continue; }
            if (pool.Count == 0) break;
            var pick = 0;
            var pickScore = EffectiveFielding.Raw(pool[0], FieldSlots[slot], FieldingDefaults);
            for (var i = 1; i < pool.Count; i++)
            {
                var score = EffectiveFielding.Raw(pool[i], FieldSlots[slot], FieldingDefaults);
                if (score > pickScore) { pick = i; pickScore = score; }
            }
            pool[pick].UniformNumber = number;
            pool.RemoveAt(pick);
        }

        // 残り（1番が埋まらなかった場合・10〜20番）は従来どおり総合の能力順。
        var remaining = pool.OrderByDescending(p => p.AverageLevel()).ToList();   // 安定ソート＝同点は元のロスター順
        var count = Math.Min(rest.Count, remaining.Count);
        for (var i = 0; i < count; i++)
            remaining[i].UniformNumber = rest[i];
    }

    /// <summary>
    /// 指定選手に背番号 <paramref name="number"/>（1〜20）を割り当てる。自由割当のため、同じ背番号を
    /// 既に持つ他選手がいれば 0（ベンチ外）へ退避し、一意性を保つ。<paramref name="player"/> が別の背番号を
    /// 持っていたらそれは解放される。
    /// </summary>
    public static void Assign(IReadOnlyList<DevelopingPlayer> roster, DevelopingPlayer player, int number)
    {
        if (roster is null) throw new ArgumentNullException(nameof(roster));
        if (player is null) throw new ArgumentNullException(nameof(player));
        if (number < 1 || number > BenchSize)
            throw new ArgumentOutOfRangeException(nameof(number), number, $"背番号は 1〜{BenchSize} の範囲。");

        // 同番号を持つ他選手をベンチ外へ退避（重複排除）。
        foreach (var other in roster)
            if (!ReferenceEquals(other, player) && other.UniformNumber == number)
                other.UniformNumber = 0;

        player.UniformNumber = number;
    }

    /// <summary>
    /// 選手を背番号 <paramref name="number"/>（1〜20）へ配置する。その背番号を既に他選手が持っていれば、
    /// その選手は <paramref name="player"/> の元背番号（0=ベンチ外）を引き継ぐ＝交換。空き番号なら単純移動
    /// （元背番号は空く）。UIの「選択→配置／交換」操作の主処理。
    /// </summary>
    public static void Place(IReadOnlyList<DevelopingPlayer> roster, DevelopingPlayer player, int number)
    {
        if (roster is null) throw new ArgumentNullException(nameof(roster));
        if (player is null) throw new ArgumentNullException(nameof(player));
        if (number < 1 || number > BenchSize)
            throw new ArgumentOutOfRangeException(nameof(number), number, $"背番号は 1〜{BenchSize} の範囲。");

        var old = player.UniformNumber;
        if (old == number) return;

        DevelopingPlayer? holder = null;
        foreach (var other in roster)
            if (!ReferenceEquals(other, player) && other.UniformNumber == number) { holder = other; break; }

        player.UniformNumber = number;
        if (holder != null) holder.UniformNumber = old;   // 交換（old が 0 なら実質ベンチ送り）
    }

    /// <summary>2選手の背番号を入れ替える（片方または両方が 0=ベンチ外でも可）。プール上での交換に使う。</summary>
    public static void SwapPlayers(DevelopingPlayer a, DevelopingPlayer b)
    {
        if (a is null) throw new ArgumentNullException(nameof(a));
        if (b is null) throw new ArgumentNullException(nameof(b));
        (a.UniformNumber, b.UniformNumber) = (b.UniformNumber, a.UniformNumber);
    }

    /// <summary>指定選手をベンチ外（背番号 0）にする。</summary>
    public static void Clear(DevelopingPlayer player)
    {
        if (player is null) throw new ArgumentNullException(nameof(player));
        player.UniformNumber = 0;
    }

    /// <summary>
    /// ロスターの背番号割当が整合しているか（各背番号が 0〜20 の範囲で、1〜20 に重複が無いか）を検証する。
    /// </summary>
    public static bool Validate(IReadOnlyList<DevelopingPlayer> roster)
    {
        if (roster is null) throw new ArgumentNullException(nameof(roster));

        var seen = new HashSet<int>();
        foreach (var player in roster)
        {
            var n = player.UniformNumber;
            if (n < 0 || n > BenchSize) return false;
            if (n == 0) continue;              // ベンチ外は重複可
            if (!seen.Add(n)) return false;    // 1〜20 の重複は不整合
        }
        return true;
    }
}
