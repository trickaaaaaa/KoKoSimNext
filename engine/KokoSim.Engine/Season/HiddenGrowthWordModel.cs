using System;
using System.Collections.Generic;
using System.Linq;

namespace KokoSim.Engine.Season;

/// <summary>見えない能力で「伸びたように見える」こと（issue #2068）。弾道は上がる・下がるで言い方が違う。</summary>
public enum HiddenGrowthKind
{
    Discipline,  // 選球眼が伸びた＝ボール球に手を出さなくなってきた
    LaunchUp,    // 弾道が上がった＝打球が上がるようになってきた
    LaunchDown,  // 弾道が下がった＝打球が低く転がるようになってきた
    Stuff,       // 球威が伸びた＝真っすぐが手元で伸びるようになってきた
    BaserunningUp,   // 走塁が伸びた＝次の塁へ行くか止まるかの判断がよくなってきた（issue #3669）
}

/// <summary>言葉の大きさ。「少し」は通知フィードの1行だけ、「はっきり」はノベル（週1本まで）＋結果行。</summary>
public enum HiddenGrowthSize { Small, Big }

/// <summary>前に言葉にしたときの能力値（表示Lv）と通算週。</summary>
public readonly record struct HiddenWordMark(int Level, int Week);

/// <summary>
/// 見えない能力の伸びの言葉1件。<see cref="Novel"/> が立つのは、その週のノベルの枠（<see cref="InsightCoefficients.HiddenWordNovelPerWeek"/>）に入った「はっきり」だけ。
/// 言葉は常に正しい（育成眼で変わるのは気づく伸び幅だけ）。数字は持たない。
/// </summary>
public sealed record HiddenGrowthWordNotice(DevelopingPlayer Player, HiddenGrowthKind Kind, HiddenGrowthSize Size)
{
    public bool Novel { get; init; }
    /// <summary>個別指導で指名中の選手の言葉（閾値が下がっている）。</summary>
    public bool ViaCoaching { get; init; }
}

/// <summary>
/// 見えない能力（選球眼・弾道・球威・走塁）の伸びを言葉で返す（issue #2068・設計書03 §5.6 の気づきを置き換える）。
/// 選手×能力ごとに「前に言葉にしたときの値」（<see cref="DevelopingPlayer.HiddenWordMarks"/>）を持ち、そこからの伸びが閾値を越えたら
/// 「少し」「はっきり」を返す。値そのものやランクの境目では判定しない（言葉が出た時点で値が分かってしまうため）。
/// 乱数は引かない（決定論・帯不変）。伸び悩み（止まった）は言わない＝才能上限の位置を見せない約束（設計書04 §2.4）。
/// </summary>
public static class HiddenGrowthWordModel
{
    /// <summary>言葉の対象の能力（台帳の Hidden のうち練習・実戦・覚醒で伸びるもの。走塁は試合に出たときだけ伸びる）。</summary>
    public static readonly AbilityKind[] Abilities =
    {
        AbilityKind.Discipline, AbilityKind.LaunchTendency, AbilityKind.Stuff, AbilityKind.Baserunning,
    };

    /// <summary>言葉の種類の一覧（網羅テスト・語彙の読み込みが使う）。</summary>
    public static IReadOnlyList<HiddenGrowthKind> Kinds { get; } = (HiddenGrowthKind[])Enum.GetValues(typeof(HiddenGrowthKind));

    /// <summary>語彙のキー（<c>discipline.up</c> 等。台帳の Id に合わせた小文字）。</summary>
    public static string KeyOf(HiddenGrowthKind kind) => kind switch
    {
        HiddenGrowthKind.Discipline => "discipline.up",
        HiddenGrowthKind.LaunchUp => "launch.up",
        HiddenGrowthKind.LaunchDown => "launch.down",
        HiddenGrowthKind.BaserunningUp => "baserunning.up",
        _ => "stuff.up",
    };

    private const int NeverSpokenWeek = int.MinValue / 2;

    /// <summary>育成眼・個別指導で決まる「少し」「はっきり」の閾値（表示Lv）。「はっきり」は必ず「少し」より大きい。</summary>
    public static (int Small, int Big) Thresholds(double talentEye, bool nominated, InsightCoefficients c)
    {
        var small = (int)Math.Round(c.HiddenWordSmallGain - (talentEye - 50.0) * c.HiddenWordSmallPerTalentEye, MidpointRounding.AwayFromZero);
        var big = (int)Math.Round(c.HiddenWordBigGain - (talentEye - 50.0) * c.HiddenWordBigPerTalentEye, MidpointRounding.AwayFromZero);
        if (nominated)
        {
            small -= c.HiddenWordNominatedSmallReduce;
            big -= c.HiddenWordNominatedBigReduce;
        }
        small = Math.Max(c.HiddenWordSmallMin, small);
        big = Math.Max(small + 1, big);
        return (small, big);
    }

    /// <summary>
    /// 週次の判定。伸びが閾値を越えた選手・能力を、大きさ→伸びの大きさ→選手ID の順に並べ、通知フィードの枠
    /// （<see cref="InsightCoefficients.HiddenWordFeedPerWeek"/>）まで言葉にする。枠からあふれた分は値の印を動かさない＝翌週へ回る。
    /// 言葉にした能力は印（値・通算週）を今に置き直す。印の無い能力は今の値を置くだけで言葉にしない。
    /// <paramref name="absoluteWeek"/> は通算週（同じ能力の言葉を <see cref="InsightCoefficients.HiddenWordCooldownWeeks"/> あける）。
    /// </summary>
    public static IReadOnlyList<HiddenGrowthWordNotice> Week(
        IReadOnlyList<DevelopingPlayer> roster, double talentEye, int absoluteWeek, InsightCoefficients c)
    {
        var candidates = new List<(DevelopingPlayer P, AbilityKind Ability, HiddenGrowthKind Kind, HiddenGrowthSize Size, int Gain)>();
        foreach (var p in roster)
        {
            if (p.IsRetired) continue;
            var (small, big) = Thresholds(talentEye, p.IndividualCoaching, c);
            foreach (var k in Abilities)
            {
                var level = p.Level(k);
                if (!p.HiddenWordMarks.TryGetValue(k, out var mark))
                {
                    p.HiddenWordMarks[k] = new HiddenWordMark(level, NeverSpokenWeek);
                    continue;
                }
                if (absoluteWeek - mark.Week < c.HiddenWordCooldownWeeks) continue;
                var delta = level - mark.Level;
                var gain = Math.Abs(delta);
                if (gain < small) continue;
                if (KindOf(k, delta) is not { } kind) continue;   // 弾道以外は上がる向きだけ（下がっても言わない）
                candidates.Add((p, k, kind, gain >= big ? HiddenGrowthSize.Big : HiddenGrowthSize.Small, gain));
            }
        }

        var ordered = candidates
            .OrderByDescending(x => x.Size)
            .ThenByDescending(x => x.Gain)
            .ThenBy(x => x.P.Id)
            .ThenBy(x => (int)x.Kind)
            .Take(Math.Max(0, c.HiddenWordFeedPerWeek))
            .ToList();

        var notices = new List<HiddenGrowthWordNotice>(ordered.Count);
        var novels = 0;
        foreach (var x in ordered)
        {
            x.P.HiddenWordMarks[x.Ability] = new HiddenWordMark(x.P.Level(x.Ability), absoluteWeek);
            var novel = x.Size == HiddenGrowthSize.Big && novels < c.HiddenWordNovelPerWeek;
            if (novel) novels++;
            notices.Add(new HiddenGrowthWordNotice(x.P, x.Kind, x.Size) { Novel = novel, ViaCoaching = x.P.IndividualCoaching });
        }
        return notices;
    }

    /// <summary>
    /// 覚醒・大舞台などの結果行に載せる言葉（見えない能力が上がったぶん）。一度に動いた量が
    /// <see cref="InsightCoefficients.HiddenWordEventBigGain"/> 以上なら「はっきり」。言葉にした能力は印を今に置き直す
    /// （直後の週次判定で同じことをもう一度言わない）。
    /// </summary>
    public static IReadOnlyList<(HiddenGrowthKind Kind, HiddenGrowthSize Size)> OnEvent(
        DevelopingPlayer p, IEnumerable<AbilityGain> gains, int absoluteWeek, InsightCoefficients c)
    {
        var words = new List<(HiddenGrowthKind, HiddenGrowthSize)>();
        foreach (var g in gains)
        {
            if (g.Amount <= 0 || Array.IndexOf(Abilities, g.Ability) < 0) continue;
            if (KindOf(g.Ability, g.Amount) is not { } kind) continue;
            words.Add((kind, g.Amount >= c.HiddenWordEventBigGain ? HiddenGrowthSize.Big : HiddenGrowthSize.Small));
            p.HiddenWordMarks[g.Ability] = new HiddenWordMark(p.Level(g.Ability), absoluteWeek);
        }
        return words;
    }

    private static HiddenGrowthKind? KindOf(AbilityKind ability, int delta) => ability switch
    {
        AbilityKind.Discipline => delta > 0 ? HiddenGrowthKind.Discipline : null,
        AbilityKind.Stuff => delta > 0 ? HiddenGrowthKind.Stuff : null,
        AbilityKind.Baserunning => delta > 0 ? HiddenGrowthKind.BaserunningUp : null,
        AbilityKind.LaunchTendency => delta > 0 ? HiddenGrowthKind.LaunchUp : HiddenGrowthKind.LaunchDown,
        _ => null,
    };
}
