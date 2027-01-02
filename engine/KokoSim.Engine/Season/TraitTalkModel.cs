using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Season;

/// <summary>話の分野。打者の話ばかりにならないよう、分野ごとに回数を数えて順番に出す。</summary>
public enum TraitTalkGroup { Batting, Pitching, Fielding }

/// <summary>成績から見える選手の特徴の話題（issue #3672）。名前は保存に使うので変えない。</summary>
public enum TraitTalkTopic
{
    HardButLow,       // 打球は速いが、上がらない
    HighButWeak,      // 打球は上がるが、力が足りない
    HitsHard,         // 強い打球が多い
    ChasesBalls,      // ボール球に手を出す
    LaysOffBalls,     // ボール球を振らない
    Whiffs,           // 空振りが多い
    MakesContact,     // よくバットに当てる
    MissesZone,       // ストライクが入らない
    FillsZone,        // どんどんストライクを投げる
    MissesBats,       // 空振りを取れる
    FastballGetsHit,  // ストレートを当てられる
    InducesGrounders, // ゴロを打たせる
    HitHard,          // 強い打球を打たれる
    InfieldGems,      // 内野の難しい打球をさばく
    InfieldMisses,    // 内野の難しい打球を取りこぼす
    OutfieldGems,     // 外野の難しい打球を捕る
    OutfieldMisses,   // 外野の難しい打球に届かない
    ThrowsOutRunners, // 盗塁をよく刺す
}

/// <summary>話した記録1件。同じ年度に同じ話をくり返さないために残す。</summary>
public sealed record TraitTalkRecord(int PlayerId, TraitTalkTopic Topic, int SchoolYear, int AbsoluteWeek);

/// <summary>今週の話。<see cref="Clarity"/> は特徴のはっきり度（全国の散らばりの何倍離れているか）。</summary>
public sealed record TraitTalkNotice(DevelopingPlayer Player, TraitTalkTopic Topic, double Clarity);

/// <summary>
/// 成績から見える選手の特徴を、マネージャーや主将が話しかけて気づかせる会話（issue #3672・設計書03 §5.6b）の、話題と選手の選び方。
/// <para>
/// <b>根拠は画面に出ている指標だけ</b>。見えない能力・隠し能力の値は読まない（読み取る遊びを残す・設計書24 §13）。
/// 話題は、監督に打てる手（練習・試合の指示・起用）があり、翌年も同じ側に居る＝運でない指標だけで作る（測定は設計書24 §14.3）。
/// </para>
/// 乱数は引かない（決定論・ほかの抽選の順番を変えない）。
/// </summary>
public static class TraitTalkModel
{
    /// <summary>目印1つ。<paramref name="High"/>＝全国の真ん中より高い側で目立つ。<paramref name="FastballOnly"/>＝ストレートだけで見る球種別の指標。</summary>
    public readonly record struct Mark(string MetricId, bool High, bool FastballOnly = false);

    /// <summary>
    /// 話題の中身。<paramref name="Good"/>＝良い特徴の話。<paramref name="Spoken"/>＝伸びの言葉（<see cref="HiddenGrowthWordModel"/>）が同じことを話す能力。
    /// その言葉を最近聞かせた選手には出さない（成績は遅れて動くので、「見極めてきた」の直後に「ボール球に手を出す」と言ってしまう）。
    /// </summary>
    public sealed record Definition(TraitTalkTopic Topic, TraitTalkGroup Group, bool Good, AbilityKind? Spoken, params Mark[] Marks);

    public static IReadOnlyList<Definition> Topics { get; } = new Definition[]
    {
        new(TraitTalkTopic.HardButLow, TraitTalkGroup.Batting, false, AbilityKind.LaunchTendency, new Mark("B13", true), new Mark("B15", false)),
        new(TraitTalkTopic.HighButWeak, TraitTalkGroup.Batting, false, AbilityKind.LaunchTendency, new Mark("B15", true), new Mark("B13", false)),
        new(TraitTalkTopic.HitsHard, TraitTalkGroup.Batting, true, null, new Mark("B4", true)),
        new(TraitTalkTopic.ChasesBalls, TraitTalkGroup.Batting, false, AbilityKind.Discipline, new Mark("C3", true)),
        new(TraitTalkTopic.LaysOffBalls, TraitTalkGroup.Batting, true, AbilityKind.Discipline, new Mark("C3", false)),
        new(TraitTalkTopic.Whiffs, TraitTalkGroup.Batting, false, null, new Mark("C4", false)),
        new(TraitTalkTopic.MakesContact, TraitTalkGroup.Batting, true, null, new Mark("C4", true)),
        new(TraitTalkTopic.MissesZone, TraitTalkGroup.Pitching, false, null, new Mark("PC9", false)),
        new(TraitTalkTopic.FillsZone, TraitTalkGroup.Pitching, true, null, new Mark("PC9", true)),
        new(TraitTalkTopic.MissesBats, TraitTalkGroup.Pitching, true, AbilityKind.Stuff, new Mark("PC7", true)),
        new(TraitTalkTopic.FastballGetsHit, TraitTalkGroup.Pitching, false, AbilityKind.Stuff, new Mark("F10", true, FastballOnly: true)),
        new(TraitTalkTopic.InducesGrounders, TraitTalkGroup.Pitching, true, null, new Mark("PB6", true)),
        new(TraitTalkTopic.HitHard, TraitTalkGroup.Pitching, false, null, new Mark("PB4", true)),
        new(TraitTalkTopic.InfieldGems, TraitTalkGroup.Fielding, true, null, new Mark("H1", true)),
        new(TraitTalkTopic.InfieldMisses, TraitTalkGroup.Fielding, false, null, new Mark("H1", false)),
        new(TraitTalkTopic.OutfieldGems, TraitTalkGroup.Fielding, true, null, new Mark("H2", true)),
        new(TraitTalkTopic.OutfieldMisses, TraitTalkGroup.Fielding, false, null, new Mark("H2", false)),
        new(TraitTalkTopic.ThrowsOutRunners, TraitTalkGroup.Fielding, true, null, new Mark("H7", true)),
    };

    private static readonly IReadOnlyDictionary<TraitTalkTopic, Definition> ByTopic = Topics.ToDictionary(d => d.Topic);

    public static Definition Of(TraitTalkTopic topic) => ByTopic[topic];

    /// <summary>会話のID（data/events.yaml）。<c>HardButLow</c> → <c>trait_talk_hard_but_low</c>。</summary>
    public static string EventId(TraitTalkTopic topic)
        => "trait_talk" + string.Concat(topic.ToString().Select(ch => char.IsUpper(ch) ? "_" + char.ToLowerInvariant(ch) : ch.ToString()));

    /// <summary>
    /// 今週の話を1件だけ選ぶ。無ければ null。<paramref name="history"/> は話した記録（古い順）。
    /// <paramref name="lastGameWeek"/>＝最後に試合をした通算週。
    /// 分野の回数が少ない順 → 前回と逆の向き（良い話と弱点の話を交互に）→ はっきりしている順 → 選手ID の順に決める。
    /// </summary>
    public static TraitTalkNotice? Pick(
        IReadOnlyList<DevelopingPlayer> roster, MetricCalculator calculator, IReadOnlyList<TraitTalkRecord> history,
        int schoolYear, int absoluteWeek, int lastGameWeek, TraitTalkCoefficients c)
    {
        // 試合の話なので、試合をしていない時期（冬の対外試合禁止など）には話さない
        if (absoluteWeek - lastGameWeek > c.RecentGameWeeks) return null;
        // 間隔が空いていない週は、成績を数えるまでもない（部員全員の全試合を数えるので、毎週やると重い）
        if (history.Count > 0 && absoluteWeek - history[history.Count - 1].AbsoluteWeek < c.GapWeeks) return null;
        return Choose(roster, Visible(roster.Where(p => !p.IsRetired).Select(p => p.Id).ToList(), calculator, c), history, schoolYear, absoluteWeek, c);
    }

    /// <summary>言える話題の中から1件を選ぶ（<see cref="Pick"/> の後半。成績の数え方と切り離して試せる形）。</summary>
    internal static TraitTalkNotice? Choose(
        IReadOnlyList<DevelopingPlayer> roster, IReadOnlyDictionary<int, IReadOnlyList<(Definition Topic, double Clarity)>> visible,
        IReadOnlyList<TraitTalkRecord> history, int schoolYear, int absoluteWeek, TraitTalkCoefficients c)
    {
        var last = history.Count > 0 ? history[history.Count - 1] : null;
        if (last is not null && absoluteWeek - last.AbsoluteWeek < c.GapWeeks) return null;
        var found = new List<(DevelopingPlayer Player, Definition Topic, double Clarity)>();
        foreach (var p in roster)
        {
            if (p.IsRetired || !visible.TryGetValue(p.Id, out var topics) || history.Any(h => h.PlayerId == p.Id && absoluteWeek - h.AbsoluteWeek < c.SamePlayerGapWeeks)) continue;
            foreach (var (topic, clarity) in topics)
            {
                if (last is not null && last.Topic == topic.Topic) continue;
                if (history.Any(h => h.PlayerId == p.Id && h.Topic == topic.Topic && h.SchoolYear == schoolYear)) continue;
                if (topic.Spoken is { } k && p.HiddenWordMarks.TryGetValue(k, out var mark) && absoluteWeek - mark.Week < c.AfterGrowthWordWeeks) continue;
                found.Add((p, topic, clarity));
            }
        }
        if (found.Count == 0) return null;

        double Told(TraitTalkGroup g) => history.Count(h => h.SchoolYear == schoolYear && Of(h.Topic).Group == g) / Math.Max(1e-9, c.WeightOf(g));
        var wantGood = last is null || !Of(last.Topic).Good;
        var best = found.OrderBy(x => Told(x.Topic.Group)).ThenBy(x => (int)x.Topic.Group)
            .ThenBy(x => x.Topic.Good == wantGood ? 0 : 1)
            .ThenByDescending(x => x.Clarity).ThenBy(x => x.Player.Id).ThenBy(x => (int)x.Topic.Topic).First();
        return new TraitTalkNotice(best.Player, best.Topic.Topic, best.Clarity);
    }

    /// <summary>選手ごとの、成績から言える話題と、はっきり度。</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<(Definition Topic, double Clarity)>> Visible(
        IReadOnlyList<int> playerIds, MetricCalculator calculator, TraitTalkCoefficients c)
    {
        // 出番の少ない選手は、指標を数えるまでもなく分母が足りない。打席と球数だけ先に1回で数えて飛ばす（全試合を選手の数だけ読み直すのが重い）
        var (batted, pitched) = (new Dictionary<int, int>(), new Dictionary<int, int>());
        foreach (var game in calculator.Games)
            foreach (var pa in game.PlateAppearances)
            {
                if (pa.BatterId is { } b) batted[b] = batted.TryGetValue(b, out var n) ? n + 1 : 1;
                if (pa.PitcherId is { } p) pitched[p] = (pitched.TryGetValue(p, out var m) ? m : 0) + pa.Pitches.Count;
            }
        int Of(Dictionary<int, int> d, int id) => d.TryGetValue(id, out var n) ? n : 0;
        return Judge(playerIds.Where(id => Of(batted, id) >= c.MinimumAppearances || Of(pitched, id) >= c.MinimumPitches)
            .ToDictionary(id => id, id => Read(id, calculator, Of(pitched, id) >= c.MinimumPitches)), c);
    }

    /// <summary>目印の指標の値と分母。<paramref name="Fastball"/>＝ストレートだけで数えた値。</summary>
    internal readonly record struct Reading(string MetricId, bool Fastball, double Value, double Denominator);

    /// <summary>
    /// 全国の真ん中と、チームの真ん中の両方から離れているぶんの小さいほうを、はっきり度にする
    /// ＝強いチームで全員が強い打球を打つとき、ふつうの選手を「強い打球が多い」と言わない。分母が足りない指標では言わない。
    /// </summary>
    internal static IReadOnlyDictionary<int, IReadOnlyList<(Definition Topic, double Clarity)>> Judge(
        IReadOnlyDictionary<int, IReadOnlyList<Reading>> readings, TraitTalkCoefficients c)
    {
        var enough = readings.ToDictionary(r => r.Key, r => r.Value
            .Where(v => v.Denominator >= c.MinimumOf(v.MetricId) && c.Norms.ContainsKey(v.MetricId)).ToDictionary(v => (v.MetricId, v.Fastball), v => v.Value));
        var team = new Dictionary<(string, bool), double>();
        foreach (var g in enough.Values.SelectMany(v => v).GroupBy(v => v.Key))
        {
            var sorted = g.Select(v => v.Value).OrderBy(x => x).ToList();
            if (sorted.Count >= c.TeamCompareMin) team[g.Key] = (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2.0;
        }

        var result = new Dictionary<int, IReadOnlyList<(Definition, double)>>();
        foreach (var (id, mine) in enough.Select(v => (v.Key, v.Value)))
        {
            var topics = new List<(Definition, double)>();
            foreach (var t in Topics)
            {
                var clarity = double.PositiveInfinity;
                foreach (var m in t.Marks)
                {
                    if (!mine.TryGetValue((m.MetricId, m.FastballOnly), out var x)) { clarity = double.NegativeInfinity; break; }
                    var norm = c.Norms[m.MetricId];
                    var (sign, spread) = m.High ? (1.0, norm[2]) : (-1.0, norm[1]);
                    clarity = Math.Min(clarity, sign * (x - norm[0]) / spread);
                    if (team.TryGetValue((m.MetricId, m.FastballOnly), out var mid)) clarity = Math.Min(clarity, sign * (x - mid) / spread);
                }
                if (clarity >= (t.Marks.Length > 1 ? c.PairLine : c.Line)) topics.Add((t, clarity));
            }
            if (topics.Count > 0) result[id] = topics;
        }
        return result;
    }

    /// <summary><paramref name="pitcher"/>＝ストレートだけの指標も数える（投げていない選手では数えない）。</summary>
    private static IReadOnlyList<Reading> Read(int playerId, MetricCalculator calculator, bool pitcher)
    {
        var query = new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, playerId));
        var result = new List<Reading>();
        foreach (var fastball in pitcher ? new[] { false, true } : new[] { false })
        {
            var ids = Topics.SelectMany(t => t.Marks).Where(m => m.FastballOnly == fastball).Select(m => m.MetricId).Distinct();
            foreach (var v in calculator.EvaluateMany(ids, fastball ? query with { PitchType = PitchType.Fastball } : query).Values)
                if (v.State == MetricState.Normal && v.Value is { } x && v.Denominator is { } n) result.Add(new Reading(v.MetricId, fastball, x, n));
        }
        return result;
    }
}
