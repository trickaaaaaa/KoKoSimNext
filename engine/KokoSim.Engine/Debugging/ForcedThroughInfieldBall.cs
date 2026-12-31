using System;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Debugging;

/// <summary>
/// 強制発動「内野を抜けるゴロの安打」（issue #1591 の撮影用）の打球を作る。乱数は本流から引かず、決まった順に
/// 候補を試して最初に条件（内野を抜けた単打で、方向に応じた内野手2人が追う）を満たしたものを返す＝
/// 同じ守備位置・球場なら毎回同じ打球になる。見つからなければ null（強制しない）。
/// </summary>
public static class ForcedThroughInfieldBall
{
    public static BattedBall? For(
        ForcedOutcome kind, FieldGeometry field, Aerodynamics aero,
        IReadOnlyList<Fielder> fielders, FieldingCoefficients coeff)
    {
        var (bearings, pair) = kind switch
        {
            ForcedOutcome.ThroughInfieldLeft => (new[] { -22.0, -26.0, -18.0, -30.0, -14.0 }, (FieldPosition.ThirdBase, FieldPosition.Shortstop)),
            ForcedOutcome.ThroughInfieldMiddle or ForcedOutcome.WildThrowHome
                or ForcedOutcome.OutfieldFumble or ForcedOutcome.LongOutfieldFumble => (new[] { -4.0, 4.0, -8.0, 8.0, 0.0 }, (FieldPosition.SecondBase, FieldPosition.Shortstop)),
            ForcedOutcome.ThroughInfieldRight or ForcedOutcome.WildThrowThird => (new[] { 22.0, 26.0, 18.0, 30.0, 14.0 }, (FieldPosition.FirstBase, FieldPosition.SecondBase)),
            _ => (null, default((FieldPosition, FieldPosition))),
        };
        if (bearings is null) return null;

        // 探索用の乱数と係数: イレギュラー・失策を切り、守備の結果だけを見る
        var probe = coeff with { ErrorBaseProb = 0.0, IrregularBounceProb = 0.0 };
        // 弾かなければ単打になる打球を選ぶ（issue #2393。弾いた遅れで二塁打になるかは本番の解決に任せる）
        if (kind is ForcedOutcome.OutfieldFumble or ForcedOutcome.LongOutfieldFumble) probe = probe with { OutfieldFumbleBaseProb = 0.0 };
        foreach (var bearing in bearings)
            for (var launch = -6.0; launch <= 6.0; launch += 2.0)
                for (var exit = 30.0; exit <= 48.0; exit += 2.0)
                {
                    var ball = new BattedBall { ExitVelocityMps = exit, LaunchAngleDeg = launch, BearingDeg = bearing };
                    var play = FieldingResolver.ResolveDetailed(
                        ball, field, aero, BatterAttributes.LeagueAverage, fielders, probe, new Xoshiro256Random(1));
                    if (!play.ThroughInfield || play.Result != BattedBallResult.Single) continue;
                    if (play.ClosestInfielderRole is not { } a || play.SecondInfielderRole is not { } b) continue;
                    if ((a == pair.Item1 && b == pair.Item2) || (a == pair.Item2 && b == pair.Item1)) return ball;
                }
        return null;
    }
}

/// <summary>
/// 強制発動「二塁手のもたつくゴロ」（<see cref="ForcedOutcome.SlowHandleGrounder"/>）の打球を作る。乱数は本流から引かず、
/// 決まった順に候補を試して、内野を抜けずに二塁手が捕って送球するゴロを返す。見つからなければ null（強制しない）。
/// </summary>
public static class ForcedSlowHandleGrounder
{
    public static BattedBall? For(
        ForcedOutcome kind, FieldGeometry field, Aerodynamics aero,
        IReadOnlyList<Fielder> fielders, FieldingCoefficients coeff)
    {
        if (kind is not (ForcedOutcome.SlowHandleGrounder or ForcedOutcome.VerySlowHandleGrounder or ForcedOutcome.RecoveredWildThrowGrounder
            or ForcedOutcome.WildThrowFirstGrounder or ForcedOutcome.WildPivotDoublePlay or ForcedOutcome.LateRelayToFirst)) return null;
        var probe = coeff with { ErrorBaseProb = 0.0, IrregularBounceProb = 0.0 };
        if (kind is ForcedOutcome.WildPivotDoublePlay or ForcedOutcome.LateRelayToFirst)
        {
            // 併殺コース（6-4-3）: 遊撃手の正面への速いゴロ。速い順に探す＝併殺を狙える打球（issue #2327 A2）
            foreach (var bearing in new[] { -14.0, -12.0, -16.0, -10.0, -18.0 })
                for (var launch = -6.0; launch <= 0.0; launch += 2.0)
                    for (var exit = 40.0; exit >= 28.0; exit -= 2.0)
                    {
                        var ball = new BattedBall { ExitVelocityMps = exit, LaunchAngleDeg = launch, BearingDeg = bearing };
                        var play = FieldingResolver.ResolveDetailed(
                            ball, field, aero, BatterAttributes.LeagueAverage, fielders, probe, new Xoshiro256Random(1));
                        if (play.ThroughInfield || play.FielderRole != FieldPosition.Shortstop) continue;
                        if (play.Result != BattedBallResult.Out || play.UnassistedPutout) continue;
                        return ball;
                    }
            return null;
        }
        foreach (var bearing in new[] { 12.0, 10.0, 14.0, 8.0, 16.0 })
            for (var launch = -6.0; launch <= 2.0; launch += 2.0)
                for (var exit = 28.0; exit <= 40.0; exit += 2.0)
                {
                    var ball = new BattedBall { ExitVelocityMps = exit, LaunchAngleDeg = launch, BearingDeg = bearing };
                    var play = FieldingResolver.ResolveDetailed(
                        ball, field, aero, BatterAttributes.LeagueAverage, fielders, probe, new Xoshiro256Random(1));
                    if (play.ThroughInfield || play.FielderRole != FieldPosition.SecondBase) continue;
                    // 逸れ幅の大きい悪送球は回収に間に合わず失策になる＝探す側も Error を受ける（issue #2592）
                    if (play.Result is not (BattedBallResult.Out or BattedBallResult.Single)
                        && !(kind == ForcedOutcome.WildThrowFirstGrounder && play.Result == BattedBallResult.Error)) continue;
                    if (play.ThrowArriveSeconds is not > 0.0 || play.UnassistedPutout) continue;
                    // 逸れた送球を一塁手が拾い直してアウト（issue #1735）になる打球だけ
                    if (kind == ForcedOutcome.RecoveredWildThrowGrounder
                        && (play.RecoveredThrowScatterM is null || play.RecoveredThrowByBackup)) continue;
                    return ball;
                }
        return null;
    }
}

/// <summary>
/// 強制発動「内野手が捕るライナーのアウト」（<see cref="ForcedOutcome.InfieldLineOut"/>・issue #1724 の撮影用）の打球を作る。
/// 乱数は本流から引かず、決まった順に候補を試して、内野手が通り道（<c>TryLineDriveCatch</c>）でノーバウンド捕球する
/// ライナーを返す。見つからなければ null（強制しない）。
/// </summary>
public static class ForcedInfieldLineOutBall
{
    public static BattedBall? For(
        ForcedOutcome kind, FieldGeometry field, Aerodynamics aero,
        IReadOnlyList<Fielder> fielders, FieldingCoefficients coeff)
    {
        if (kind is not (ForcedOutcome.InfieldLineOut or ForcedOutcome.WildReturnThrow)) return null;
        var probe = coeff with { ErrorBaseProb = 0.0, IrregularBounceProb = 0.0, FlyErrorBaseProb = 0.0 };
        // 野手がほとんど動かずに捕る（正面のライナー）打球を選ぶ＝捕った後の体の動きを見るのに、走り込みの動きが混ざらない
        BattedBall? best = null;
        var bestMove = double.PositiveInfinity;
        foreach (var bearing in new[] { -14.0, -10.0, -18.0, -6.0, 6.0, 10.0, 14.0, -22.0, 18.0, 22.0 })
            for (var launch = 0.0; launch <= 12.0; launch += 1.0)
                for (var exit = 46.0; exit >= 30.0; exit -= 1.0)
                {
                    var ball = new BattedBall { ExitVelocityMps = exit, LaunchAngleDeg = launch, BearingDeg = bearing };
                    var play = FieldingResolver.ResolveDetailed(
                        ball, field, aero, BatterAttributes.LeagueAverage, fielders, probe, new Xoshiro256Random(1));
                    if (play.Result != BattedBallResult.Out || !play.IsFly || play.Class != BattedBallClass.Liner) continue;
                    if (play.FielderRole is not { } who || !IsInfielder(who)) continue;
                    var f = fielders.First(x => x.Position == who);
                    var move = Math.Sqrt(Math.Pow(play.LandingX - f.Location.X, 2) + Math.Pow(play.LandingZ - f.Location.Z, 2));
                    if (move >= bestMove - 1e-9) continue;
                    bestMove = move;
                    best = ball;
                }
        return best;
    }

    private static bool IsInfielder(FieldPosition p) =>
        p is FieldPosition.FirstBase or FieldPosition.SecondBase or FieldPosition.ThirdBase or FieldPosition.Shortstop;
}

/// <summary>
/// 強制発動「内野フライ」（<see cref="ForcedOutcome.InfieldFlyCaught"/>／<see cref="ForcedOutcome.InfieldFlyDropped"/>・issue #3531 の撮影用）の打球を作る。
/// 乱数は本流から引かず、決まった順に候補を試して、内野手が余裕を持って捕れる（お見合いなら2人とも内野手の）高いフライのうち、滞空が4.5秒に近いものを返す。
/// 見つからなければ null。
/// </summary>
public static class ForcedInfieldFlyBall
{
    public static BattedBall? For(
        ForcedOutcome kind, FieldGeometry field, Aerodynamics aero,
        IReadOnlyList<Fielder> fielders, FieldingCoefficients coeff)
    {
        if (kind is not (ForcedOutcome.InfieldFlyCaught or ForcedOutcome.InfieldFlyDropped)) return null;
        BattedBall? best = null;
        var bestGap = double.PositiveInfinity;
        foreach (var bearing in new[] { -14.0, -10.0, 0.0, 4.0, -4.0, 10.0, 14.0, -20.0, 20.0, -26.0, 26.0 })
            for (var launch = 56.0; launch <= 74.0; launch += 2.0)
                for (var exit = 24.0; exit <= 34.0; exit += 1.0)
                {
                    var ball = new BattedBall { ExitVelocityMps = exit, LaunchAngleDeg = launch, BearingDeg = bearing };
                    var play = FieldingResolver.ResolveDetailed(
                        ball, field, aero, BatterAttributes.LeagueAverage, fielders, coeff, new Xoshiro256Random(1));
                    if (!(play.InfieldCatchMarginSeconds >= coeff.InfieldFlyMinMarginSeconds) || play.HangTimeSeconds < coeff.InfieldFlyMinHangSeconds) continue;
                    if (kind == ForcedOutcome.InfieldFlyCaught
                            ? play.Result != BattedBallResult.Out || play.FielderRole is not (FieldPosition.SecondBase or FieldPosition.Shortstop)
                            : play.MixupBy is not { } by || play.MixupWith is not { } with || !IsInfielder(by) || !IsInfielder(with)) continue;
                    // マウンドの上は避ける（投手と重なって、捕る野手が見えない）
                    if (fielders.Any(f => f.Position == FieldPosition.Pitcher && Math.Abs(f.Location.X - play.LandingX) < 6.0 && Math.Abs(f.Location.Z - play.LandingZ) < 6.0)) continue;
                    var gap = Math.Abs(play.HangTimeSeconds - 4.5);
                    if (gap >= bestGap - 1e-9) continue;
                    bestGap = gap;
                    best = ball;
                }
        return best;
    }

    private static bool IsInfielder(FieldPosition p) =>
        p is FieldPosition.FirstBase or FieldPosition.SecondBase or FieldPosition.ThirdBase or FieldPosition.Shortstop;
}

/// <summary>
/// 強制発動「走りながら一塁へ投げるゴロ」（<see cref="ForcedOutcome.RunningThrowThird"/>／<see cref="ForcedOutcome.RunningThrowShort"/>、
/// 素手でつかむ版は <see cref="ForcedOutcome.BareHandThird"/>／<see cref="ForcedOutcome.BareHandShort"/>・
/// issue #3288 の撮影用）の打球を作る。乱数は本流から引かず、決まった順に候補を試して、その野手が突っ込んで捕り
/// （<see cref="FieldingPlay.RunningThrow"/>）一塁でアウトにする緩いゴロのうち、前へいちばん大きく出た打球を返す。見つからなければ null。
/// </summary>
public static class ForcedRunningThrowGrounder
{
    public static BattedBall? For(
        ForcedOutcome kind, FieldGeometry field, Aerodynamics aero,
        IReadOnlyList<Fielder> fielders, FieldingCoefficients coeff)
    {
        var (who, bearings) = kind switch
        {
            ForcedOutcome.RunningThrowThird => (FieldPosition.ThirdBase, new[] { -36.0, -34.0, -38.0, -32.0, -40.0 }),
            ForcedOutcome.RunningThrowShort => (FieldPosition.Shortstop, new[] { -18.0, -16.0, -20.0, -14.0, -22.0 }),
            ForcedOutcome.BareHandThird => (FieldPosition.ThirdBase, new[] { -36.0, -34.0, -38.0, -32.0, -40.0, -30.0, -28.0 }),
            ForcedOutcome.BareHandShort => (FieldPosition.Shortstop, new[] { -18.0, -16.0, -20.0, -14.0, -22.0, -12.0, -10.0, -24.0, -26.0 }),
            _ => (default(FieldPosition), (double[]?)null),
        };
        if (bearings is null) return null;
        // グラブで捕る場面（#3288）と素手でつかむ場面（#3291）は別々に撮る
        var bareHand = kind is ForcedOutcome.BareHandThird or ForcedOutcome.BareHandShort;
        var probe = coeff with { ErrorBaseProb = 0.0, ThrowErrorBaseProb = 0.0, IrregularBounceProb = 0.0 };
        var start = fielders.First(f => f.Position == who).Location;
        BattedBall? best = null;
        var bestMove = -1.0;
        foreach (var bearing in bearings)
            for (var launch = -8.0; launch <= 0.0; launch += 2.0)
                for (var exit = bareHand ? 5.0 : 10.0; exit <= 30.0; exit += bareHand ? 0.5 : 1.0)   // 止まりかけの球は当たりが弱い
                {
                    var ball = new BattedBall { ExitVelocityMps = exit, LaunchAngleDeg = launch, BearingDeg = bearing };
                    var play = FieldingResolver.ResolveDetailed(
                        ball, field, aero, BatterAttributes.LeagueAverage, fielders, probe, new Xoshiro256Random(1));
                    if (!play.RunningThrow || play.BareHand != bareHand || play.FielderRole != who || play.Result != BattedBallResult.Out) continue;
                    var move = Math.Sqrt(Math.Pow(play.FieldedX!.Value - start.X, 2) + Math.Pow(play.FieldedZ!.Value - start.Z, 2));
                    // 走る勢いが絵に出るよう、定位置から捕球点まで大きく動く打球を選ぶ（ただし突っ込みすぎて投手の前まで出ない）
                    if (move > 12.0 || move <= bestMove) continue;
                    bestMove = move;
                    best = ball;
                }
        return best;
    }
}
