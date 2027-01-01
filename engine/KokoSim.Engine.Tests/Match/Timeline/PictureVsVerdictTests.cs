using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 絵とセーフ/アウトのコールが食い違わない（issue match-picture-vs-safe-out-verdict）。
///
/// <para>「明らかに送球が先に届いているのにアウトにならない」の3つの出どころを塞ぐ:</para>
/// <list type="number">
/// <item>本塁: 送球のアンカーが<b>先頭の走者</b>に付いていた（複数生還プレーで後続が悠々生還。実測 189/2,045）</item>
/// <item>一塁: 矛盾ガードが掛かっていなかった（内野安打の 83.5% で送球が先着して見える）</item>
/// <item>盗塁: 同上（成功50%の場面で送球が 0.48 秒先着する絵）</item>
/// </list>
///
/// <para>いずれも<b>表示専用</b>＝判定・統計帯・決定論ダイジェストは1ビットも動かさない
/// （ガードは既に確定した結果を読んで絵をずらすだけ・乱数不使用）。</para>
/// </summary>
public sealed class PictureVsVerdictTests
{
    private const int Games = 60;
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();

    // ---- ① 本塁: 送球は「最後に還る走者」に合わせる ----

    /// <summary>
    /// 生還だけのプレー（本塁憤死なし）では、タッチ（送球の到着＋<see cref="BaserunningCoefficients.HomeTagSeconds"/>）は
    /// <b>最後に還る走者</b>より後に済む（issue #1870 案C で球の到着からタッチ完了の基準へ）。
    ///
    /// <para>⚠ 本塁憤死を含むプレーは対象外。送球は刺した走者に紐付くのが正しく、同じプレーで先に還った
    /// 走者より球が先に着いて見える場合があるのは、刺した走者側のアンカーの都合（<c>OPEN-QUESTIONS.md</c> Q27）。
    /// 刺した<b>後</b>に続く走者は issue #984 でダブルタッチの判定（球を持ったままの捕手との勝負＝
    /// 1人目のタッチ完了＋<see cref="BaserunningCoefficients.HomeDoubleTagSeconds"/>）を通るようになった。
    /// 生還してよいのはその切り替えの間に滑り込んだ走者だけで、判定の物理は
    /// <c>BaserunningHomePlayTests.DoubleTag_*</c>・<c>HomePlayResolverTests.DoubleTag*</c> で固定している。</para>
    /// </summary>
    /// <summary>本塁への送球の、その1本のタッチの秒（捕った位置で変わる・issue #3550）。</summary>
    private static double HomeTag(PlayTimeline tl)
        => tl.Ball.LastOrDefault(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "home")?.TagSeconds ?? C.HomeTagSeconds;

    [Fact]
    public void HomeThrow_NeverArrivesBeforeAScoringRunner()
    {
        var bad = new List<string>();
        var checkedRunners = 0;
        var skippedPlays = 0;

        foreach (var tl in Timelines())
        {
            var throwAt = ThrowArrival(tl, "home");
            if (throwAt is not { } ta) continue;
            var tag = HomeTag(tl);
            if (tl.Runners.Any(l => l.OutAtEnd && IsHome(l.To))) { skippedPlays++; continue; }

            foreach (var leg in tl.Runners)
            {
                if (leg.OutAtEnd || !IsHome(leg.To) || Dist(leg.From, leg.To) < 0.5) continue;
                checkedRunners++;
                if (ta + tag < leg.T1 - 1e-6)
                    bad.Add($"{tl.Result}: タッチが {leg.T1 - ta - tag:F2}s 先に済んでいる"
                            + $"（{leg.Label} 到達{leg.T1:F2} 球{ta:F2}）");
            }
        }

        Assert.True(checkedRunners >= 100, $"本塁送球つきの生還が {checkedRunners} 件しかない＝テストが空回り");
        Assert.True(bad.Count == 0,
            $"タッチが先に済んだ生還が {bad.Count}/{checkedRunners} 件（憤死ありで除外 {skippedPlays} プレー）: "
            + string.Join(" / ", bad.Take(5)));
    }

    /// <summary>
    /// 複数生還のプレーで、送球が<b>先頭の走者</b>ではなく最後の走者に合っている（この issue の①そのもの）。
    /// 走者レッグは三塁走者→二塁走者→一塁走者の順に積まれるため、直す前は「最初に見つけたレッグ」＝
    /// いちばん早く還る走者に固定されていた。
    /// </summary>
    [Fact]
    public void HomeThrow_AnchorsToTheLastRunner_OnMultiRunPlays()
    {
        var multi = 0;
        foreach (var tl in Timelines())
        {
            var throwAt = ThrowArrival(tl, "home");
            if (throwAt is not { } ta) continue;
            if (tl.Runners.Any(l => l.OutAtEnd && IsHome(l.To))) continue;

            var arrivals = tl.Runners
                .Where(l => !l.OutAtEnd && IsHome(l.To) && Dist(l.From, l.To) >= 0.5)
                .Select(l => l.T1).ToList();
            if (arrivals.Count < 2) continue;

            multi++;
            Assert.True(ta + HomeTag(tl) >= arrivals.Max() - 1e-6,
                $"{tl.Result}: タッチ({ta + HomeTag(tl):F2}) が最後の生還({arrivals.Max():F2}) より前＝先頭走者に付いている");
        }
        Assert.True(multi >= 10, $"複数生還のプレーが {multi} 件しかない＝テストが空回り");
    }

    // ---- ② 一塁: 内野安打で送球が先着して見えない ----

    [Fact]
    public void FirstBaseThrow_NeverArrivesBeforeASafeBatter()
    {
        var bad = new List<string>();
        var infieldHits = 0;

        foreach (var tl in Timelines())
        {
            var throwAt = ThrowArrival(tl, "first");
            if (throwAt is not { } ta) continue;
            var batter = tl.Runners.FirstOrDefault(l => l.Label == "打");
            if (batter is null || batter.OutAtEnd) continue;
            // フライを捕られて塁へ戻る走者への戻し送球（飛び出し・ハーフウェー, issue #1130）は打者走者との勝負ではない。
            if (tl.Runners.Any(l => l.Returning && l.Label != "打")) continue;
            // 受け手（一塁手）の捕球ミスは、送球が先に届いてから弾く絵（エラー表示が送球到達と同時）＝先着が正しい（issue #1836）。
            if (tl.Judgements.Any(j => j.Kind == JudgementKind.Error && Math.Abs(j.T - ta) < 1e-3)) continue;

            infieldHits++;
            if (ta < batter.T1 - 1e-6)
                bad.Add($"{tl.Result}: 球が {batter.T1 - ta:F2}s 先に一塁へ着いている");
        }

        Assert.True(infieldHits >= 30, $"一塁送球つきのセーフが {infieldHits} 件しかない＝テストが空回り");
        Assert.True(bad.Count == 0,
            $"送球が先着した内野安打が {bad.Count}/{infieldHits} 件: {string.Join(" / ", bad.Take(5))}");
    }

    // ---- ②'' 併殺の一塁転送: 打者アウトなら球が先か同時・セーフなら後（issue #2574） ----

    /// <summary>
    /// 併殺（6-4-3・6-6-3・本封→一封）で、一塁へ転送した球の到達が打者の到達と判定の向きに揃う。
    /// アウトなら球 ≦ 打者、セーフ（野選）なら球 ≧ 打者。転送の球は肩を超える速さにならない。
    /// </summary>
    [Fact]
    public void DoublePlayRelayToFirst_AgreesWithTheBatterVerdict()
    {
        var bad = new List<string>();
        var outs = 0;
        foreach (var tl in Timelines(400))
        {
            var batter = tl.Runners.FirstOrDefault(l => l.Label == "打" && !l.Returning);
            if (batter is null) continue;
            // 別の走者が封殺された併殺／野選の一塁転送（二塁・三塁・本塁から一塁へ飛ぶ球）だけを見る
            if (!tl.Runners.Any(l => l.Label != "打" && l.OutAtEnd && l.Force)) continue;
            var relay = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first"
                    && (b.From.Z > 20 || IsHome(b.From)))
                .OrderByDescending(b => b.T1).FirstOrDefault();
            if (relay is null) continue;
            if (batter.OutAtEnd)
            {
                outs++;
                if (relay.T1 > batter.T1 + 1e-6)
                    bad.Add($"{tl.Result}: アウトなのに球が {relay.T1 - batter.T1:F2}s 後に着く");
            }
            else if (relay.T1 < batter.T1 - 1e-6)
                bad.Add($"{tl.Result}: セーフなのに球が {batter.T1 - relay.T1:F2}s 先に着く");
            var flight = relay.T1 - relay.T0;
            if (flight <= 0 || Dist(relay.From, relay.To) / flight > 60.0)
                bad.Add($"{tl.Result}: 転送の球が速すぎる（{Dist(relay.From, relay.To) / Math.Max(flight, 1e-9):F1} m/s）");
        }
        Assert.True(outs >= 10, $"打者アウトの併殺転送が {outs} 件しかない＝テストが空回り");
        Assert.True(bad.Count == 0, $"{bad.Count} 件: {string.Join(" / ", bad.Take(5))}");
    }

    // ---- ②' 二塁封殺: アウトになった走者に向けて球が二塁へ飛ぶ ----

    /// <summary>
    /// 二塁で憤死した一塁走者がいるプレーには、必ず二塁へ向かう球（送球）がある。
    /// 一塁手が処理した一塁ゴロの二塁封殺・野選は、一塁への保持運び（Carry）を一塁送球と取り違えて差し替えず、
    /// 「一塁へ運んで終わり・二塁へは誰も投げないのに走者だけアウト」になっていた（3000試合に5件）。
    /// </summary>
    [Fact]
    public void RunnerOutAtSecond_AlwaysHasABallToSecond()
    {
        var bad = new List<string>();
        var checkedPlays = 0;
        foreach (var tl in Timelines(400))
        {
            var out2 = tl.Runners.Any(l => l.Label == "走1" && l.OutAtEnd && Math.Abs(l.To.X) < 1.0 && l.To.Z > 30);
            if (!out2) continue;
            checkedPlays++;
            if (!tl.Ball.Any(b => b.ToBase == "second" && (b.Kind == BallSegmentKind.Throw || b.Kind == BallSegmentKind.Carry)))
                bad.Add(tl.Result);
        }
        Assert.True(checkedPlays >= 30, $"二塁封殺が {checkedPlays} 件しかない＝テストが空回り");
        Assert.True(bad.Count == 0, $"二塁へ球が飛ばないまま走者がアウト: {bad.Count}/{checkedPlays} 件 {string.Join(" / ", bad.Take(5))}");
    }

    // ---- ③ 盗塁: セーフなら送球は走者より後 ----

    [Theory]
    [InlineData(StealTarget.Second)]
    [InlineData(StealTarget.Third)]
    public void StealThrow_ArrivesAfterASafeRunner(StealTarget target)
    {
        // 走力・捕手の肩を振っても「セーフなのに（タッチが）先着」が出ないこと。
        // ⚠ 見るのは**タッチ**（送球到達＋タッチ時間）。盗塁はフォースでなくタッグプレーなので、
        // 球が走者より先に着くこと自体は正しい絵（着いた球でタッチする間に走者が滑り込む）。
        // 校正項を物理層へ移す前は「送球の到達」で見ていたが、それは 0.20秒のガードで
        // 到達を後ろへ倒していたから成り立っていた条件（issue verdict-margin-into-physical-layer）。
        for (var speed = 30; speed <= 90; speed += 15)
            for (var arm = 30; arm <= 90; arm += 15)
            {
                var tl = TimelineBuilder.BuildSteal(
                    Runner(speed), Catcher(arm), StealResult.Safe, C, Field, target);
                var throwAt = ThrowArrival(tl, target == StealTarget.Third ? "third" : "second");
                var runner = tl.Runners.Single(r => r.Label == "走");
                Assert.NotNull(throwAt);
                var tagAt = throwAt!.Value + tl.Ball.Single(b => b.TagSeconds is not null).TagSeconds!.Value;
                Assert.True(tagAt > runner.T1,
                    $"走力{speed}・肩{arm}: セーフなのにタッチが {runner.T1 - tagAt:F2}s 先着している");
            }
    }

    [Fact]
    public void StealThrow_StaysAheadOfACaughtRunner()
    {
        var tl = TimelineBuilder.BuildSteal(Runner(40), Catcher(80), StealResult.CaughtStealing, C, Field);
        var throwAt = ThrowArrival(tl, "second");
        var runner = tl.Runners.Single(r => r.Label == "走");
        Assert.NotNull(throwAt);
        Assert.True(throwAt!.Value <= runner.T1 + 1e-9, "アウトなのに送球が走者より後に着いている");
    }

    /// <summary>
    /// セーフ/アウトでずれるのは<b>投げ始め</b>だけで、送球区間の長さ（＝距離÷肩）は動かない
    /// （Issue #334 の回帰なし）。同じ走者・同じ捕手で引き比べ、区間長が一致することで固定する。
    /// </summary>
    [Fact]
    public void StealThrow_KeepsItsFlightLength_WhenTheGuardFires()
    {
        // 走力70 vs 肩60 でガードが発火する前提は効き＝恒等のときの値（既定の効きでは値が寝て発火しない）。
        var c0 = C with { AbilityEffect = AbilityEffectCoefficients.Identity };
        var safe = TimelineBuilder.BuildSteal(Runner(70), Catcher(60), StealResult.Safe, c0, Field);
        var caught = TimelineBuilder.BuildSteal(Runner(70), Catcher(60), StealResult.CaughtStealing, c0, Field);

        var s = safe.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        var c = caught.Ball.Single(b => b.Kind == BallSegmentKind.Throw);

        Assert.True(s.T1 > c.T1, "セーフ側でガードが効いていない（前提が崩れている）");
        Assert.Equal(c.T1 - c.T0, s.T1 - s.T0, 9);
    }

    // ---- ④ 外野安打: 本塁への安全な生還と、別走者の他塁憤死が同時に起きると、憤死側の送球が消える ----
    // (issue outfield-hit-home-safe-and-third-out-throw-missing)

    /// <summary>
    /// 本塁への安全な生還（クロスプレーでない）は無条件で演出用の送球を描くが（#7）、同じ打球で
    /// 別走者が本塁以外（三塁等）で憤死しているなら、実際の送球はそちら（1プレー1送球）へ行っている。
    /// 憤死側の送球が本塁の演出用送球に握りつぶされて消えていないこと。
    /// </summary>
    [Fact]
    public void OutfieldReturnThrow_StillDrawn_WhenAnotherRunnerScoresSafelyOnTheSamePlay()
    {
        var checkedPlays = 0;
        foreach (var tl in Timelines())
        {
            var scoredSafely = tl.Runners.Any(l => !l.OutAtEnd && IsHome(l.To) && Dist(l.From, l.To) >= 0.5);
            if (!scoredSafely) continue;

            var otherOut = tl.Runners.FirstOrDefault(l => l.OutAtEnd && !IsHome(l.To));
            if (otherOut is null) continue;

            checkedPlays++;
            var hasThrowToOtherBase = tl.Ball.Any(b =>
                (b.Kind == BallSegmentKind.Throw || b.Kind == BallSegmentKind.Carry)
                && Dist(b.To, otherOut.To) < 1.0);
            Assert.True(hasThrowToOtherBase,
                $"{tl.Result}: {otherOut.Label} が憤死しているのに、本塁生還と同時発生のためその塁への"
                + "送球が描かれていない（本塁の演出用送球に握りつぶされている）");
        }
        Assert.True(checkedPlays >= 1,
            $"本塁生還+別走者の他塁憤死が同時に起きるプレーが {checkedPlays} 件しかない＝テストが空回り");
    }

    /// <summary>
    /// 外野フライのタッチアップで、別の走者が進塁を刺されたなら、その塁へ外野手の送球が着く（issue #685）。
    /// 以前は生還があると本塁返球の枝から外れ（他塁の憤死ありのため）、外野返球の枝は安打専用だったので、
    /// 球の返球が1本も描かれず、走者が突然アウトになっていた。
    /// </summary>
    [Fact]
    public void TagUpRunnerThrownOutOnFlyOut_HasThrowToThatBase()
    {
        var checkedPlays = 0;
        foreach (var tl in Timelines(200))   // 60試合だと該当4件＝200で10件前後
        {
            if (!tl.Result.EndsWith("フライ")) continue;
            var outLeg = tl.Runners.FirstOrDefault(l => l.OutAtEnd && l.Label != "打" && !IsHome(l.To)
                && Dist(l.From, l.To) >= 0.5);
            if (outLeg is null) continue;

            checkedPlays++;
            var throwArrive = tl.Ball
                .Where(b => (b.Kind == BallSegmentKind.Throw || b.Kind == BallSegmentKind.Carry) && Dist(b.To, outLeg.To) < 1.0)
                .Select(b => (double?)b.T1).Min();
            Assert.True(throwArrive is not null,
                $"{tl.Result}: {outLeg.Label} がタッチアップで刺されたのに、その塁への送球が無い");
            Assert.True(throwArrive <= outLeg.T1 + 1e-6,
                $"{tl.Result}: 送球({throwArrive:F2}s)が走者({outLeg.T1:F2}s)より後に着くのにアウトになっている");
        }
        Assert.True(checkedPlays >= 1, $"タッチアップで刺されるフライが {checkedPlays} 件＝テストが空回り");
    }

    // ---- 補助 ----

    /// <summary>実試合（シード1〜games）のタイムライン（打球プレーのみ）。</summary>
    private static IEnumerable<PlayTimeline> Timelines(int games = Games)
    {
        // 試合は全員50のチーム同士の共有の試合群（issue #2174 案4）から取る。
        return AllFiftyTimelineGames.Plays(games).Where(e => e.Timeline is not null).Select(e => e.Timeline!);
    }

    /// <summary>指定の塁へ着く球（送球・保持運び）の到達時刻。無ければ null。</summary>
    private static double? ThrowArrival(PlayTimeline tl, string toBase)
    {
        double? last = null;
        foreach (var b in tl.Ball)
        {
            if (b.ToBase != toBase) continue;
            if (b.Kind != BallSegmentKind.Throw && b.Kind != BallSegmentKind.Carry) continue;
            if (last is null || b.T1 < last) last = b.T1;   // 最初に着いた球で見る
        }
        return last;
    }

    private static bool IsHome(TimelinePoint p) => Math.Abs(p.X) < 0.5 && Math.Abs(p.Z) < 0.5;

    private static double Dist(TimelinePoint a, TimelinePoint b)
        => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));

    private static Player Runner(int speed) => new()
    {
        Position = FieldPosition.CenterField,
        Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = speed, Baserunning = speed, Steal = speed, ArmStrength = 50, Fielding = 50, Catching = 50,
    };

    private static Player Catcher(int arm) => new()
    {
        Position = FieldPosition.Catcher,
        Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = arm, Fielding = 50, Catching = 50,
    };


}
