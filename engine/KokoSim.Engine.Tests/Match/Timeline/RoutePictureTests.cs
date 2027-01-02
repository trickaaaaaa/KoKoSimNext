using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 打球判断（守備の内訳・issue #2071）は下にも効く（#740 の見直し）。判定で走れる時間を削った分、絵では処理野手の出足を遅らせる＝
/// 打球判断の低い外野手が捕れなかったフライで、落下点に先に着いて待っている絵を出さない。
/// </summary>
public sealed class RoutePictureTests
{
    private static Player Pos(FieldPosition pos, double routeDelta) => new Player
    {
        Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50,
    }.WithHidden(HiddenTraits.Empty
        .With(HiddenTraitCatalog.FieldingRoute.Id, routeDelta)
        .With(HiddenTraitCatalog.FieldingFirstStep.Id, -routeDelta / 2)
        .With(HiddenTraitCatalog.FieldingTransfer.Id, -routeDelta / 2));

    private static Team BuildTeam(string name, double routeDelta) => new()
    {
        Name = name, PitcherSlot = 8,
        BattingOrder = new List<Player>
        {
            Pos(FieldPosition.Catcher, routeDelta), Pos(FieldPosition.FirstBase, routeDelta), Pos(FieldPosition.SecondBase, routeDelta),
            Pos(FieldPosition.ThirdBase, routeDelta), Pos(FieldPosition.Shortstop, routeDelta), Pos(FieldPosition.LeftField, routeDelta),
            Pos(FieldPosition.CenterField, routeDelta), Pos(FieldPosition.RightField, routeDelta),
            Pos(FieldPosition.Pitcher, routeDelta) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        },
    };

    [Fact]
    public void PoorRoute_DroppedFly_FielderDoesNotWaitAtTheLandingSpot()
    {
        var checkedFlies = 0;
        var bad = new List<string>();
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var log = GameEngine.Play(BuildTeam("A", -20), BuildTeam("H", -20),
                new GameContext { CaptureTimelines = true }, new Xoshiro256Random(seed)).Log;
            foreach (var e in log)
            {
                if (e.Timeline is not { } tl || e.FieldedBy is not { } role) continue;
                if (role is not (FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField)) continue;
                if (e.BattedClass is not (BattedBallClass.Fly or BattedBallClass.Liner) || !e.Result.IsHit()) continue;
                if (e.MixupBy is not null) continue;   // お見合い＝着いて待っているのに誰も捕らない（それが正しい絵）
                if (tl.CatchMarginSeconds >= 0) continue;   // 間に合っていたのに安打＝フェンスのグラブの届かない高さに当たった（待っているのが正しい絵）
                if (e.LandingX is not { } lx || e.LandingZ is not { } lz) continue;
                var flight = tl.Ball.FirstOrDefault(b => b.Kind == BallSegmentKind.Flight);
                if (flight is null) continue;
                var chase = tl.Moves.FirstOrDefault(m => m.Role == role && m.Task == FielderTask.FieldBall);
                if (chase is null) continue;
                checkedFlies++;
                var toLanding = Math.Sqrt((chase.To.X - lx) * (chase.To.X - lx) + (chase.To.Z - lz) * (chase.To.Z - lz));
                // 落下点のそば（1.5m 以内）へ、落ちるより 0.1 秒以上前に着いて待っている＝捕れたはずに見える。
                if (toLanding < 1.5 && chase.T1 < flight.T1 - 0.1)
                    bad.Add($"seed{seed} {role} 着{chase.T1:F2}s 落{flight.T1:F2}s 距{toLanding:F1}m");
            }
        }
        Assert.True(checkedFlies >= 30, $"捕れなかった外野のフライが少ない: {checkedFlies}");
        Assert.True(bad.Count == 0, $"落下点で待つ絵 {bad.Count}/{checkedFlies}: {string.Join(" / ", bad.Take(5))}");
    }
}
