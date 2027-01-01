using KokoSim.Engine.Players;
using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 一塁封殺の送球が一塁へ着くとき、受け手（カバー役）が先に一塁へ着いていること（issue #672）。
/// 症状: 一塁手のゴロで投手が一塁へ来ていないのに、一塁手が無人の一塁へ送球してアウトになる。
/// 送球の受け手は表の担当と無関係に <c>firstBaseCoverer</c> へ固定されるが、一塁へ走らせる側は
/// 「投手が別の持ち場へ走っているときは注入しない」条件付きなので、両者がずれうる。
/// </summary>
public sealed class FirstBaseCoverArrivalTests
{
    private static double Distance(TimelinePoint a, TimelinePoint b)
        => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    /// <summary>一塁手が処理する一塁封殺ゴロを、捕球位置×時刻で総当たりに作る。</summary>
    public static IEnumerable<object[]> Plays()
    {
        foreach (var x in new[] { 8.0, 12.0, 16.0, 19.0, 22.0 })
        foreach (var z in new[] { 14.0, 18.0, 22.0, 26.0, 32.0 })
        foreach (var fieldedAt in new[] { 0.9, 1.4, 2.0 })
            yield return new object[] { x, z, fieldedAt };
    }

    [Theory]
    [MemberData(nameof(Plays))]
    public void ThrowToFirst_ReceiverIsAtFirstByTheTimeTheBallArrives(double x, double z, double fieldedAt)
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.InfieldGrounder(
            FieldPosition.FirstBase, fieldedX: x, fieldedZ: z,
            fieldedAtSeconds: fieldedAt, throwArriveSeconds: fieldedAt + 1.0);
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var basePt = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);
        var throws = tl.Ball.Where(s => s.Kind == BallSegmentKind.Throw && s.ToBase == "first").ToList();
        // 一塁手が処理して自分で踏まない設定＝一塁への送球は必ず1本ある（0本なら何も確かめずに緑になる）。
        Assert.Single(throws);
        foreach (var t in throws)
        {
            var receiver = t.ToRole!.Value;
            var legs = tl.Moves.Where(m => m.Role == receiver).OrderBy(m => m.T1).ToList();
            // 受け手の「T1 までに着いている位置」: T1 が送球到達以前の最後のレッグの行き先（無ければ出発点）
            var arrived = legs.LastOrDefault(m => m.T1 <= t.T1 + 1e-6);
            var coversFirst = arrived is not null && Distance(arrived.To, basePt) < 1.0;
            Assert.True(coversFirst,
                $"一塁へ送球 {t.FromRole}→{receiver} が T={t.T1:F2}s に着くが、{receiver} は一塁に着いていない"
                + $"（捕球 x={x} z={z} 捕球時刻={fieldedAt}／{receiver}のレッグ: "
                + string.Join(" ", legs.Select(m => $"{m.Task}→({m.To.X:F1},{m.To.Z:F1}) T1={m.T1:F2}")) + "）");
        }
    }

    /// <summary>
    /// それた送球を投手が拾い直してアウトにする形でも、投手が一塁に着いてから球が届く（issue #3602）。
    /// この枝だけ待っておらず、無人の一塁へ投げた球が約0.9秒転がったままになっていた。塁へ正着しない送球（ToBase=null）なので上の検査には映らない。
    /// </summary>
    [Theory]
    [MemberData(nameof(Plays))]
    public void ErrantThrowRecoveredByTheCoverer_ArrivesAfterTheCovererDoes(double x, double z, double fieldedAt)
    {
        var field = new FieldGeometry();
        const double batterToFirst = 4.6;
        var play = FieldingPlayFixtures.InfieldGrounder(
                FieldPosition.FirstBase, fieldedX: x, fieldedZ: z,
                fieldedAtSeconds: fieldedAt, throwArriveSeconds: fieldedAt + 0.8, batterToFirstSeconds: batterToFirst)
            with { RecoveredThrowScatterM = 1.0, RecoveredThrowOutSeconds = fieldedAt + 1.1 };
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var basePt = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);
        var thrown = Assert.Single(tl.Ball, s => s.Kind == BallSegmentKind.Throw);
        Assert.Null(thrown.ToBase);   // それた送球の形になっている（正着の絵なら、この検査は何も見ていない）
        var carry = Assert.Single(tl.Ball, s => s.Kind == BallSegmentKind.Carry);
        var coverer = carry.FromRole!.Value;
        Assert.Equal(FieldPosition.Pitcher, coverer);

        // 球が塁の脇を通る時刻（等速とみなす）までに、投手が一塁に着いている
        var passAt = thrown.T0 + (thrown.T1 - thrown.T0) * Distance(thrown.From, basePt) / Distance(thrown.From, thrown.To);
        var cover = tl.Moves.Where(m => m.Role == coverer && Distance(m.To, basePt) < 1.0).OrderBy(m => m.T1).First();
        Assert.True(cover.T1 <= passAt + 1e-6, $"投手が一塁に着くのは {cover.T1:F2}s、球が通るのは {passAt:F2}s（捕球 x={x} z={z} 捕球時刻={fieldedAt}）");

        // 拾って塁へ戻った瞬間がアウトで、打者走者より先（判定は変えない）
        Assert.Equal(carry.T1, tl.ResolvedAt, 6);
        Assert.True(tl.ResolvedAt < TimelineBuilder.ContactAt + batterToFirst, $"アウトが走者の到達より遅い（{tl.ResolvedAt:F2}s）");
        Assert.Equal(JudgementKind.Out, Assert.Single(tl.Judgements).Kind);
    }
}

/// <summary>実試合で、一塁封殺の送球が着く前に受け手が一塁へ着いているかを数える（issue #672）。</summary>
public sealed class FirstBaseCoverArrivalInGamesTests
{
    private static KokoSim.Engine.Players.Player Pos(FieldPosition pos, int speed) => new()
    {
        Position = pos,
        Contact = 50 - AbilityScale.Delta, Power = 50 - AbilityScale.Delta, LaunchTendency = 50, Discipline = 50 - AbilityScale.Delta,
        Speed = speed - AbilityScale.Delta, ArmStrength = 50 - AbilityScale.Delta, Fielding = 50 - AbilityScale.Delta, Catching = 50 - AbilityScale.Delta,
    };

    private static KokoSim.Engine.Match.Game.Team BuildTeam(string name, int speed)
    {
        var order = new List<KokoSim.Engine.Players.Player>
        {
            Pos(FieldPosition.Catcher, speed), Pos(FieldPosition.FirstBase, speed),
            Pos(FieldPosition.SecondBase, speed), Pos(FieldPosition.ThirdBase, speed),
            Pos(FieldPosition.Shortstop, speed), Pos(FieldPosition.LeftField, speed),
            Pos(FieldPosition.CenterField, speed), Pos(FieldPosition.RightField, speed),
            Pos(FieldPosition.Pitcher, speed) with { Name = name + "P", Pitching = KokoSim.Engine.Players.PitcherAttributes.LeagueAverage },
        };
        return new KokoSim.Engine.Match.Game.Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8,
            Reserves = new[]
            {
                Pos(FieldPosition.Pitcher, speed) with { Name = name + "R", Pitching = KokoSim.Engine.Players.PitcherAttributes.LeagueAverage },
            },
        };
    }

    private static double Distance(TimelinePoint a, TimelinePoint b)
        => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    [Fact]
    [Trait("Category", "Heavy")]
    public void ThrowToFirst_ReceiverIsAtFirstBeforeTheBallArrives()
    {
        var field = new FieldGeometry();
        var basePt = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);
        var total = 0; var late = new List<string>(); var worst = 0.0;
        var sync = new object();

        System.Threading.Tasks.Parallel.For(1, 201, i =>
        {
            var r = KokoSim.Engine.Match.Game.GameEngine.Play(BuildTeam("A", 50), BuildTeam("H", 50),
                new KokoSim.Engine.Match.Game.GameContext { CaptureTimelines = true },
                new KokoSim.Engine.Core.Xoshiro256Random((ulong)i));
            foreach (var e in r.Log)
            {
                var tl = e.Timeline;
                if (tl is null) continue;
                // それて拾い直す送球（塁へ正着しない＝ToBase/ToRole が無い）は、球を一塁へ運んで踏む野手が受け手（issue #3602）
                var carrier = e.ThrowRecovered
                    ? tl.Ball.FirstOrDefault(s => s.Kind == BallSegmentKind.Carry && s.ToBase == "first")?.FromRole : null;
                foreach (var t in tl.Ball.Where(s => s.Kind == BallSegmentKind.Throw))
                {
                    var receiver = t.ToBase == "first" ? t.ToRole : t.ToBase is null && t.FromRole == e.FieldedBy ? carrier : null;
                    if (receiver is null) continue;
                    // 受け手が一塁へ着く時刻＝一塁へ向かう最後のレッグの T1（無ければ立っているだけ＝着いていない）
                    // 拾い直す形では、拾って戻る脚でなく最初に塁へ入る脚を見る
                    var legs = tl.Moves.Where(m => m.Role == receiver && Distance(m.To, basePt) < 1.0).OrderBy(m => m.T1).ToList();
                    var leg = t.ToBase is null ? legs.FirstOrDefault() : legs.LastOrDefault();
                    var arriveAt = leg?.T1 ?? double.PositiveInfinity;
                    lock (sync)
                    {
                        total++;
                        var lateBy = arriveAt - t.T1;
                        if (lateBy > 0.02)
                        {
                            worst = Math.Max(worst, double.IsInfinity(lateBy) ? 99 : lateBy);
                            if (late.Count < 6)
                                late.Add($"seed{i} {tl.Result} {t.FromRole}→{receiver} 球T1={t.T1:F2} 受け手着={(double.IsInfinity(arriveAt) ? "来ない" : arriveAt.ToString("F2"))}");
                        }
                    }
                }
            }
        });

        Assert.True(total > 100, $"一塁への送球が少なすぎる（{total}）＝検査が空");
        Assert.True(late.Count == 0, $"一塁送球 {total} 本のうち、受け手が球より遅れた例あり（最大 {worst:F2}s）: " + string.Join(" / ", late));
    }
}
