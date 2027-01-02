using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Monkey;

public sealed class BuntStressTests
{
    private readonly ITestOutputHelper _out;
    public BuntStressTests(ITestOutputHelper o) => _out = o;

    /// <summary>
    /// いま分かっている不具合（2026-12-31 の調べで見つけた。直したら、ここから外す）。
    /// T3＝犠打でないのに文字が「犠打成功」・T5＝スクイズで得点したのに文字に出ない（issue #3532。この文字は試合の画面に
    /// 出ないので対応不要で閉じた。画面に出すことになったら先に直す）。
    /// </summary>
    private static readonly string[] Known = { "T3", "T5" };

    /// <summary>毎球バント系のサインを出す両校の試合で、ルール・記録・動きの食い違いが無いこと（いまの不具合は除く）。</summary>
    [Fact]
    public void RandomBunts_KeepRulesRecordsAndMotionConsistent()
    {
        const int games = 300; var found = new ConcurrentBag<(string Name, string Detail, string Where, int Game)>(); var bunts = 0; var kinds = new ConcurrentDictionary<string, int>();
        Parallel.For(0, games, g =>
        {
            var rng = new Xoshiro256Random(77000UL + (ulong)g); double a = 15 + g * 7 % 80, h = 15 + g * 13 % 80;
            var away = StrengthTeamFactory.Create(a, "先", rng) with { Tactics = new BuntMadBrain() }; var home = StrengthTeamFactory.Create(h, "後", rng) with { Tactics = new BuntMadBrain() };
            var ctx = new GameContext { CaptureTimelines = true }; var r = GameEngine.Play(away, home, ctx, rng);
            foreach (var v in MatchInvariants.Check(r, ctx)) found.Add(("X1", "X1 " + v.Name + " " + v.Detail, "", g));
            foreach (var top in new[] { true, false })
            {
                var log = r.Log.Where(x => x.IsTop == top).ToList(); var box = top ? r.AwayBatting : r.HomeBatting;
                int sh = log.Count(x => x.IsSacBunt), sf = log.Count(x => x.IsSacFly), free = log.Count(x => x.Result is PlateAppearanceResult.Walk or PlateAppearanceResult.HitByPitch), ab = log.Count - sh - sf - free;
                if (box.Sum(b => b.SacrificeHits) != sh) found.Add(("X2", $"X2 犠打の数が違う 表{box.Sum(b => b.SacrificeHits)} 記録{sh}", "", g));
                if (box.Sum(b => b.AtBats) != ab) found.Add(("X3", $"X3 打数が違う 表{box.Sum(b => b.AtBats)} 記録{ab}", "", g));
                if (box.Sum(b => b.Rbi) != log.Sum(x => x.Rbi)) found.Add(("X4", $"X4 打点が違う 表{box.Sum(b => b.Rbi)} 記録{log.Sum(x => x.Rbi)}", "", g));
            }
            for (var i = 0; i < r.Log.Count; i++)
            {
                var e = r.Log[i]; if (!BuntChecks.IsBunt(e)) continue; System.Threading.Interlocked.Increment(ref bunts); kinds.AddOrUpdate(e.Result + " / " + (e.Timeline?.Result ?? "-"), 1, (_, n) => n + 1);
                foreach (var v in BuntChecks.Rules(e, i == r.Log.Count - 1).Concat(BuntChecks.Moves(e))) found.Add((v.Split(' ')[0], v, BuntChecks.Where(e), g));
            }
        });
        _out.WriteLine($"{games}試合・バントで決着した打席 {bunts}");
        foreach (var k in kinds.OrderByDescending(x => x.Value)) _out.WriteLine($"  {k.Value,6} {k.Key}");
        foreach (var grp in found.GroupBy(f => f.Name).OrderBy(x => x.Key))
        {
            _out.WriteLine($"■ {grp.Key} {grp.Count()}件（{100.0 * grp.Count() / bunts:F2}%）");
            foreach (var x in grp.GroupBy(f => Regex.Replace(f.Detail, @"[-\d\.]+", "#") + "|" + Regex.Replace(f.Where, @"\d+", "#")).OrderByDescending(q => q.Count()).Take(3).Select(q => (q.First(), q.Count()))) _out.WriteLine($"     {x.Item2,5}件 {x.Item1.Detail} ｜ {x.Item1.Where} 試合{x.Item1.Game}");
        }
        Assert.True(bunts > 5000, $"バントで決着した打席が少なすぎる {bunts}");
        Assert.Empty(found.Where(f => !Known.Contains(f.Name)).Select(f => $"{f.Detail} ｜ {f.Where} ｜ 試合{f.Game}").Take(10));
        // 直ったのに一覧へ残っていると、また壊れても気づけない
        Assert.Empty(Known.Where(k => found.All(f => f.Name != k)));
    }

    /// <summary>プレイヤーの道筋: 1球ずつ進め、毎球サインを予約する。打席の途中のプレー（挟殺・盗塁・暴投）も見る。</summary>
    [Fact]
    public void RandomBuntsByHand_KeepMidAtBatPlaysConsistent()
    {
        const int games = 300; var found = new ConcurrentBag<(string Name, string Detail, string Where, int Game)>(); var mids = new ConcurrentDictionary<string, int>();
        Parallel.For(0, games, g =>
        {
            var rng = new Xoshiro256Random(99000UL + (ulong)g); var pick = new Xoshiro256Random(5000UL + (ulong)g);
            var away = StrengthTeamFactory.Create(20 + g * 7 % 70, "先", rng); var home = StrengthTeamFactory.Create(20 + g * 11 % 70, "後", rng) with { Tactics = new BuntMadBrain() };
            var prog = new MatchProgression(away, home, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1234UL + (ulong)g); LiveAtBat? before = null; PitchBattingOverride? sign = null;
            for (var n = 0; n < 4000; n++)
            {
                var res = prog.AdvancePitch(); if (res == AdvancePitchResult.Finished) break;
                if (prog.LastPitch is { } p && before is { } b)
                {
                    string where = $"{b.Outs}死 走者{(b.BaseFirst ? "1" : "-")}{(b.BaseSecond ? "2" : "-")}{(b.BaseThird ? "3" : "-")} {b.Balls}-{b.Strikes} サイン{(b.IsTop ? sign?.ToString() ?? "なし" : "AI")} → {p.Outs}死 走者{(p.BaseFirst ? "1" : "-")}{(p.BaseSecond ? "2" : "-")}{(p.BaseThird ? "3" : "-")} 打席終了{p.EndsPlateAppearance}";
                    if (!p.EndsPlateAppearance && res == AdvancePitchResult.Pitch)
                    {
                        int C(bool x, bool y, bool z) => (x ? 1 : 0) + (y ? 1 : 0) + (z ? 1 : 0); int runs = p.AwayScore + p.HomeScore - b.AwayScore - b.HomeScore;
                        if (p.Outs < 3 && C(b.BaseFirst, b.BaseSecond, b.BaseThird) != C(p.BaseFirst, p.BaseSecond, p.BaseThird) + runs + p.Outs - b.Outs) found.Add(("H1", "H1 打席の途中で走者の数が合わない", where, g));
                    }
                    var plays = new[] { ("盗塁", p.StealPlay), ("暴投", p.BatteryMissPlay), ("挟殺", p.SqueezeRundownPlay), ("振り逃げ", p.DropThirdStrikePlay) }.Where(x => x.Item2 is not null).ToList();
                    if (plays.Count > 1) found.Add(("H2", "H2 同じ球に2つのプレー " + string.Join("+", plays.Select(x => x.Item1)), where, g));
                    foreach (var (name, play) in plays)
                    {
                        mids.AddOrUpdate(name + "「" + play!.Result + "」", 1, (_, c) => c + 1); foreach (var v in BuntChecks.Generic(play)) found.Add((v.Split(' ')[0] + name, name + " " + v, where, g));
                        if (name == "挟殺" && !play.Judgements.Any(j => j.Kind == KokoSim.Engine.Match.Timeline.JudgementKind.Out)) found.Add(("H3", "H3 挟殺なのにアウトの宣告が無い", where, g));
                    }
                }
                before = res == AdvancePitchResult.Pitch ? prog.CurrentAtBat : null; sign = null;
                if (before is { IsTop: true } now)
                {
                    double x = pick.NextDouble(); sign = x < 0.25 ? null : x < 0.55 ? PitchBattingOverride.Bunt : x < 0.75 ? PitchBattingOverride.SafetyBunt : now.BaseThird ? PitchBattingOverride.Squeeze : PitchBattingOverride.ForceSwing;
                    prog.SetPitchBattingOverride(true, sign);
                }
            }
            if (!prog.IsFinished) found.Add(("H9", "H9 試合が終わらない", "", g));
        });
        foreach (var k in mids.OrderByDescending(x => x.Value).Take(24)) _out.WriteLine($"  {k.Value,6} {k.Key}");
        foreach (var grp in found.GroupBy(f => f.Name).OrderBy(x => x.Key))
        {
            _out.WriteLine($"■ {grp.Key} {grp.Count()}件");
            foreach (var x in grp.GroupBy(f => Regex.Replace(f.Detail + "|" + f.Where, @"[\d\.]+", "#")).OrderByDescending(q => q.Count()).Take(3).Select(q => (q.First(), q.Count()))) _out.WriteLine($"     {x.Item2,5}件 {x.Item1.Detail} ｜ {x.Item1.Where} 試合{x.Item1.Game}");
        }
        Assert.True(mids.Values.Sum() > 150 && mids.Keys.Any(k => k.StartsWith("挟殺")), "打席の途中のプレーが出ていない");
        Assert.Empty(found.Select(f => $"{f.Detail} ｜ {f.Where} ｜ 試合{f.Game}").Take(10));
    }

    /// <summary>見張りそのものの確認: 正しい打席の記録と動きをわざと壊すと、狙いの項目が必ず鳴ること。</summary>
    [Fact]
    public void Checks_CatchDeliberatelyBrokenPlays()
    {
        var plays = new List<PlayLogEntry>();
        for (var g = 0; g < 12; g++)
        {
            var rng = new Xoshiro256Random(77000UL + (ulong)g);
            var away = StrengthTeamFactory.Create(40, "先", rng) with { Tactics = new BuntMadBrain() }; var home = StrengthTeamFactory.Create(60, "後", rng) with { Tactics = new BuntMadBrain() };
            plays.AddRange(GameEngine.Play(away, home, new GameContext { CaptureTimelines = true }, rng).Log.SkipLast(1).Where(e => BuntChecks.IsBunt(e) && e.Timeline is not null && !Fired(e).Any()));
        }
        Assert.True(plays.Count > 30, $"壊す前の打席が足りない {plays.Count}");

        Catches("R1", e => e with { RunsScored = e.RunsScored + 1 });
        Catches("R2", e => e with { OutsBefore = 3 }, e => e.OutsThisPa > 0);
        Catches("R3", e => e with { OutsBefore = 2 }, e => e.IsSacBunt);
        Catches("R8", e => e with { Rbi = e.RunsScored + 1 });
        Catches("B1", e => Move(e, t => t with { Ball = t.Ball.Select(b => b with { To = b.To with { X = double.NaN } }).ToList() }));
        Catches("B8", e => Move(e, t => t with { Moves = t.Moves.Select(m => m.Task == KokoSim.Engine.Match.Timeline.FielderTask.CoverBase ? m with { T1 = m.T1 + 2.0 } : m).ToList() }),
            // それた送球は、受ける野手の位置を見ない（B8 の対象外）
            e => e.Timeline!.Ball.All(b => b.WildThrow is null) && e.Timeline!.Moves.Any(m => m.Role == KokoSim.Engine.Match.Field.FieldPosition.SecondBase && m.Task == KokoSim.Engine.Match.Timeline.FielderTask.CoverBase));
        Catches("B10", e => Move(e, t => t with { Ball = t.Ball.Select((b, i) => i == t.Ball.Count - 1 ? b with { From = b.From with { X = b.From.X + 40 } } : b).ToList() }), e => e.Timeline!.Ball.Count > 2);
        Catches("F1", e => Move(e, t => t with { Moves = t.Moves.Select(m => m with { To = m.To with { X = m.To.X + 60 } }).ToList() }), e => e.Timeline!.Moves.Any());
        Catches("N6", e => Move(e, t => t with { Runners = t.Runners.Where(r => r.Label == "打").ToList() }), e => e.OutsBefore + e.OutsThisPa < 3 && e.Timeline!.Runners.Any(r => r.Label != "打" && !r.OutAtEnd));
        Catches("J1", e => Move(e, t => t with { Judgements = t.Judgements.Where(j => j.Kind != KokoSim.Engine.Match.Timeline.JudgementKind.Out).ToList() }), e => e.OutsThisPa > 0);
        // 打席の途中のプレーに使う見方（盗塁・暴投・挟殺・振り逃げ）
        Generic("G2", p => p with { Starts = PlaybackEvaluator.DefaultPositions.ToDictionary(k => k.Key, k => new PlaybackVec(k.Value.X + 80, k.Value.Y)) });
        Generic("G3", p => p with { Runners = p.Runners.Select(r => r with { Segs = r.Segs.Select(s => s with { To = new PlaybackVec(s.To.X + 90, s.To.Y) }).ToList() }).ToList() });
        Generic("G5", p => p with { Dur = 0.3 }, p => p.Judgements.Count > 0);   // 判定のあるプレーだけで見る

        static PlayLogEntry Move(PlayLogEntry e, Func<KokoSim.Engine.Match.Timeline.PlayTimeline, KokoSim.Engine.Match.Timeline.PlayTimeline> f) => e with { Timeline = f(e.Timeline!) };
        static IEnumerable<string> Fired(PlayLogEntry e) => BuntChecks.Rules(e, false).Concat(BuntChecks.Moves(e)).Select(v => v.Split(' ')[0]);
        void Catches(string name, Func<PlayLogEntry, PlayLogEntry> broken, Func<PlayLogEntry, bool>? when = null)
        {
            var hit = plays.Where(when ?? (_ => true)).Take(20).ToList();
            Assert.True(hit.Count > 0, name + " を試す打席が無い"); Assert.All(hit, e => Assert.True(Fired(broken(e)).Contains(name), $"{name} が鳴らない {BuntChecks.Where(e)}"));
        }
        void Generic(string name, Func<PlaybackPlay, PlaybackPlay> broken, Func<PlaybackPlay, bool>? when = null)
        {
            var clean = plays.Select(e => KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(e.Timeline!)).Where(p => p.Runners.Count > 0 && (when?.Invoke(p) ?? true) && !BuntChecks.Generic(p).Any()).Take(12).ToList();
            Assert.True(clean.Count > 0, name + " を試すプレーが無い"); Assert.True(clean.Count(p => BuntChecks.Generic(broken(p)).Any(v => v.StartsWith(name))) >= clean.Count * 0.7, name + " が鳴らない");
        }
    }
}
