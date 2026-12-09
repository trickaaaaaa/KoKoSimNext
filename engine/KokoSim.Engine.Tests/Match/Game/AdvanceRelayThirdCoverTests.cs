using System;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// ゴロの進塁打で二塁走者を「一塁→三塁」の転送で刺す絵（issue #801）に、三塁へ入る野手の動きがあること（issue #1416）。
/// 動きが無いと三塁手が守備位置に留まったまま、球だけが無人の三塁へ着いてアウトになる。
/// issue #1418 で一塁手・二塁手のゴロは三塁へ転送しなくなり、転送が残るのは投手ゴロ（1-3 の後）などだけ＝稀な場面。
/// 試合を丸ごと6000試合回して待つ形（rest シャードで約9分）をやめ、「3回表・二塁走者・0〜1死」から1打席だけを
/// 多数回す形にした（issue #2214・ScenarioStart＝設計書17 §3.4）。同じ6000試合の旧形は5件前後、場面の形は
/// 2万4千打席で23件＝必要な件数（≥5件）は同じ。数百試合以上は Heavy（issue #361）なのでトレイトも据え置く。
/// 見なくなるもの: 試合の流れ（点差・回）による守備位置の違いの中での転送。
/// </summary>
[Trait("Category", "Heavy")]
public sealed class AdvanceRelayThirdCoverTests
{
    private static readonly FieldGeometry Field = new();

    [Fact]
    public void RelayToThird_HasAFielderCoveringTheBaseBeforeTheThrowArrives()
    {
        const int plateAppearances = 24000;
        var relays = 0;
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        var third = new TimelinePoint(Field.ThirdBase.X, Field.ThirdBase.Z);
        var first = new TimelinePoint(Field.FirstBase.X, Field.FirstBase.Z);
        Parallel.For(0, plateAppearances, i =>
        {
            var seed = (ulong)(i + 1);
            var away = StrengthTeamFactory.Create(55, "先攻", new Xoshiro256Random(seed * 2));
            var home = StrengthTeamFactory.Create(55, "後攻", new Xoshiro256Random(seed * 2 + 1));
            var start = new ScenarioStart
            {
                Inning = 3, IsTop = true, Outs = i % 2, OnSecond = true, BatterOrder = (int)(seed % 9) + 1,
            };
            var p = GameEngine.NewProgress(away, home, new GameContext { CaptureTimelines = true },
                new Xoshiro256Random(seed), scenarioStart: start);
            foreach (var step in GameEngine.Steps(p))
            {
                if (step.Kind != GameStepKind.PlateAppearance) continue;
                if (p.Log[step.LogIndex].Timeline is { } tl)
                {
                    foreach (var seg in tl.Ball)
                    {
                        if (seg.Kind != BallSegmentKind.Throw || seg.ToBase != "third") continue;
                        if (Dist(seg.From, first) > 2.0) continue;   // 一塁からの転送だけ
                        System.Threading.Interlocked.Increment(ref relays);
                        var role = seg.ToRole;
                        var cover = tl.Moves.FirstOrDefault(m => m.Role == role && m.Task == FielderTask.CoverBase
                            && Dist(m.To, third) < 1.0);
                        if (cover is null) failures.Add($"i={i} 三塁へ入る動きが無い: 受け手={role}");
                        else if (cover.T1 > seg.T1 + 1e-6) failures.Add($"i={i} 球より遅れて着く: 野手{cover.T1:F2}s 球{seg.T1:F2}s");
                    }
                }
                break;   // 1打席だけ
            }
        });
        Assert.True(relays >= 5, $"一塁→三塁の転送が少なすぎる（{relays}件）");
        Assert.True(failures.IsEmpty, string.Join("\n", failures.OrderBy(f => f).Take(10)));
    }

    private static double Dist(TimelinePoint a, TimelinePoint b)
        => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
}
