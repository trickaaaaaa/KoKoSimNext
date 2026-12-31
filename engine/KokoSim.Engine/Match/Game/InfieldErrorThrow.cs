using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// 内野ゴロの送球エラーを、守備が選んだ送球へ当てる（issue #3568・オーナー方針 2026-12-31「最良のプレーを選んだ結果、エラーになる」）。
///
/// <para>打球の処理（<see cref="FieldingResolver"/>）は走者を知らないので、送球が逸れるか・受け手が落とすかを一塁への送球として引く。
/// 以前はそのまま一塁への悪送球になり、併殺を狙う場面でも一塁へ投げてエラーになっていた。ここでは「エラーでなければ守備はどこへ
/// 投げたか」を、いつもの選び方（<see cref="BaserunningModel.ApplyDetailed"/>）で先に解き、エラーをその送球へ当て直す。
/// エラーになるかどうかは、送球先を選ぶのに使わない。</para>
/// </summary>
internal static class InfieldErrorThrow
{
    /// <summary>最初の送球をどこへ投げるか。</summary>
    /// <param name="Base">送球先の塁（1〜4）。自分で塁を踏むときは、踏む塁。</param>
    /// <param name="StepsOnBase">捕った野手が自分で塁を踏み、そこから一塁へ投げる。</param>
    /// <param name="NoThrow">自分で踏むだけで、どこへも投げない。</param>
    public readonly record struct Choice(int Base, bool StepsOnBase = false, bool NoThrow = false);

    /// <summary>送球先を選び直す打席か。内野手が捕って投げたゴロで、送球が逸れた（拾い直してアウトを含む）か受け手が落としたとき。</summary>
    public static bool Applies(AtBatResult res, bool runnersOn, int outs)
        => runnersOn && outs < 2
           && res.Play is { IsFly: false, ThroughInfield: false, UnassistedPutout: false, FielderRole: not null, FielderThrowSpeedMps: not null } p
           && (res.Result == PlateAppearanceResult.ReachedOnError
               ? p.ErrorKind is FieldingErrorKind.Throw or FieldingErrorKind.Receive
               : res.Result == PlateAppearanceResult.InPlayOut && p.RecoveredThrowScatterM is not null);

    /// <summary>エラーが無かったときの走者の動きから、最初の送球の行き先を読む。</summary>
    public static Choice ChoiceOf(IReadOnlyList<RunnerMove> moves, bool batterSafeOnFc)
    {
        foreach (var m in moves)
            if (m.SelfForceDoublePlayLead) return new Choice(m.ToBase, StepsOnBase: true, NoThrow: m.ForceOnly);
        foreach (var m in moves)
            if (m is { Out: true, Force: true, FromBase: 1, ToBase: 2 } || m.FirstBaseSelfForceTag) return new Choice(2);
        // 三塁走者を本塁で刺した、または本塁へ投げてセーフ（打者は野選で生きる）
        foreach (var m in moves)
            if (m is { FromBase: 3, ToBase: 4 } && (m.Out || batterSafeOnFc)) return new Choice(4);
        return new Choice(1);
    }

    /// <summary>
    /// 選んだ送球へエラーを当てた打席の結果。一塁への送球（と、一塁で拾い直してアウトにした送球）は元のまま返す。
    /// <paramref name="firstRunnerToSecondSeconds"/>＝一塁走者が二塁へ着く時刻（判定と同じ式・接触基準）。
    /// <c>RelayWild</c>＝自分で塁を踏んだ後の一塁への送球が逸れた（先の走者はアウト。後始末は併殺の転送の悪送球と同じ道）。
    /// </summary>
    public static (AtBatResult Result, bool RelayWild) Retarget(
        AtBatResult res, Choice choice, HomePlayContext home, BaserunningCoefficients c, FieldingCoefficients f, IReadOnlyList<Fielder> fielders,
        double? firstRunnerToSecondSeconds)
    {
        var play = res.Play!;
        var recovered = play.RecoveredThrowScatterM is not null;
        if (choice.Base == 1) return (res, false);
        if (choice.StepsOnBase)
            return recovered ? (res, false) : (AsOut(res, play), !choice.NoThrow);

        var target = choice.Base == 2 ? home.Field.SecondBase : new Core.Vector3D(0, 0, 0);
        var arrive = HomePlayResolver.ResolveThrowPath(home.Situation, target, c).ArriveAtSeconds;
        var receiver = choice.Base == 2 ? DoublePlayPivots.For(play.FielderRole) : FieldPosition.Catcher;
        if (recovered && !RunnerBeatsTheRecovery(play, choice.Base, target, arrive, receiver, home, f, fielders, firstRunnerToSecondSeconds)) return (res, false);

        var receive = play.ErrorKind == FieldingErrorKind.Receive;
        var error = play with
        {
            Result = BattedBallResult.Error,
            ErrorKind = receive ? FieldingErrorKind.Receive : FieldingErrorKind.Throw,
            ErrorFielderRole = receive ? receiver : null,
            ErrorAtSeconds = arrive,
            ErrorThrow = new ErrorThrowTarget(choice.Base, receiver, arrive),
            WildThrowScatterM = play.WildThrowScatterM ?? play.RecoveredThrowScatterM,
            RecoveredThrowScatterM = null, RecoveredThrowOutSeconds = null, RecoveredThrowByBackup = false,
        };
        return (Redraw(res with { Result = PlateAppearanceResult.ReachedOnError }, error), false);
    }

    /// <summary>
    /// 一塁なら拾い直してアウトにできた逸れでも、先の走者には間に合わないことが多い（打者より先に塁へ着く）。
    /// 拾い直しの式は一塁と同じ（<see cref="ThrowRecovery"/>）で、比べる相手だけをその塁へ走る走者にする。
    /// </summary>
    private static bool RunnerBeatsTheRecovery(
        FieldingPlay play, int toBase, Core.Vector3D target, double arrive, FieldPosition receiver, HomePlayContext home,
        FieldingCoefficients f, IReadOnlyList<Fielder> fielders, double? firstRunnerToSecondSeconds)
    {
        if (toBase != 2 || firstRunnerToSecondSeconds is not { } runnerAt) return false;
        FielderAttributes Of(FieldPosition p) => fielders.FirstOrDefault(x => x.Position == p)?.Attributes ?? FielderAttributes.LeagueAverage;
        var backupRole = ThrowRecovery.BackupRole(toBase);
        var backup = fielders.FirstOrDefault(x => x.Position == backupRole);
        if (backup is null) return false;
        var scatterM = play.RecoveredThrowScatterM!.Value;
        var landing = ThrowRecovery.LandingPoint(home.Situation.BallFieldedPoint, target, scatterM);
        var recovery = ThrowRecovery.RecoveryPenaltySeconds(scatterM, landing, backup.Location, Of(receiver).SprintSpeedMps,
            backup.Attributes.SprintSpeedMps, backup.Attributes.ThrowSpeedMps, f.RecoveryReactionSeconds, out _);
        return arrive + recovery > runnerAt;
    }

    /// <summary>送球エラーを、先の走者をアウトにした後の転送の逸れへ移す（この打席の結果は凡打）。</summary>
    private static AtBatResult AsOut(AtBatResult res, FieldingPlay play)
        => Redraw(res with { Result = PlateAppearanceResult.InPlayOut }, play with
        {
            Result = BattedBallResult.Out, ErrorKind = null, ErrorFielderRole = null, ErrorAtSeconds = null, WildThrowScatterM = null,
        });

    /// <summary>守備の結果を差し替え、撮っているときは絵も組み直す。</summary>
    private static AtBatResult Redraw(AtBatResult res, FieldingPlay play)
        => res with { Play = play, Timeline = res.RedrawTimeline?.Invoke(play) ?? res.Timeline, TimelineWithoutRecoveredThrow = null };
}
