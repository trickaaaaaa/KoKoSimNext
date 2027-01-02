using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Timeline;

/// <summary>
/// タイムライン組み立て（CHANGELOG 32-33）。守備解決が計算済みの幾何・時刻を
/// 「座標＋時刻付きイベント列」へ変換する。**乱数を一切使わない**（既存の判定結果から派生するだけ）。
/// UI は時刻 t を進めて再生するだけ（mock-match-2d-view.html / mock-steal-2d-view.html と同一構造）。
/// </summary>
public static partial class TimelineBuilder
{
    /// <summary>投球の所要時間[s]（演出用の固定値。実測球速の反映は詳細モードで）。</summary>
    private const double PitchDuration = 0.45;
    /// <summary>接触（打球発生）のタイムライン時刻[s]。走者・野手のレッグはこれを起点に「接触からの秒」を足す。</summary>
    public const double ContactAt = 0.85;

    /// <summary>
    /// 内野で処理されたゴロ系の弾み列を、本塁→捕球点の区間の進み u へ写す（issue #759・表示専用）。
    /// 弾み列の時計で捕球点に着いた時刻を u=1 に置く＝チョッパー待ちのぶんは区間全体を一様に伸ばして吸収する
    /// （球が捕球点の上で止まって見えない）。最初の滞空（打点→最初の接地）も1つ目の山として含める。
    /// 弾み列が無い打球（旧データ）は null＝従来の決め打ちプロファイル。内野を抜けた打球は <see cref="HopsToTheRoll"/> と
    /// <see cref="HopsInTheRoll"/> が受け持つ（issue #3613）。
    /// </summary>
    internal static IReadOnlyList<SegmentHop>? GroundSegmentHops(FieldingPlay play)
    {
        if (play.GroundPathCatchSeconds is not { } catchT) return null;
        return HopsUpTo(play, catchT, catchT);
    }

    /// <summary>
    /// 内野を抜けた打球の、本塁→転がり始めの弾み列（issue #3613・表示専用）。区間の長さ <paramref name="seconds"/> が転がり始めより
    /// 長いとき（転がり始めた所で外野手がそのまま拾う）は、残りを地面に置く。
    /// </summary>
    internal static IReadOnlyList<SegmentHop>? HopsToTheRoll(FieldingPlay play, double seconds)
        => play.GroundRollFrom is { } from ? HopsUpTo(play, seconds, Math.Min(from.Seconds, seconds)) : null;

    /// <summary>
    /// 内野を抜けた打球の、転がり始めてから <paramref name="seconds"/> 秒の区間に残っている小さな弾み（issue #3613・表示専用）。
    /// 転がりの計算は高さを持たないので、弾みの計算の続きをそのまま使う（1回ごとに約5分の1の高さ）。区間の終わり（外野手が拾う・
    /// フェンスに当たる）にかかる弾みは、そこで地面に着く短い弾みにする＝拾う瞬間に球が宙に浮かない。
    /// </summary>
    internal static IReadOnlyList<SegmentHop>? HopsInTheRoll(FieldingPlay play, double seconds)
    {
        if (play.GroundHops is not { } hops || play.GroundRollFrom is not { } from || seconds <= 1e-6) return null;
        var list = new List<SegmentHop>();
        foreach (var h in hops)
        {
            var t0 = h.T0 - from.Seconds;
            if (t0 < -1e-6) continue;
            var dur = Math.Min(h.DurationSeconds, seconds - t0);
            if (dur <= 0.02) break;
            list.Add(new SegmentHop(t0 / seconds, (t0 + dur) / seconds, BouncePath.GravityMps2 * dur * dur / 8.0));
        }
        return list.Count > 0 ? list : null;
    }

    /// <summary>打ってから <paramref name="until"/> 秒までに始まる弾みを、長さ <paramref name="catchT"/> 秒の区間の進みへ写す（最初の滞空を含む）。</summary>
    private static IReadOnlyList<SegmentHop>? HopsUpTo(FieldingPlay play, double catchT, double until)
    {
        if (play.GroundHops is not { } hops || catchT <= 1e-6) return null;
        var list = new List<SegmentHop>(hops.Count + 1);
        var landU = play.HangTimeSeconds / catchT;
        if (landU > 0)
        {
            list.Add(new SegmentHop(0.0, landU, Math.Max(play.ApexHeightM, play.LaunchHeightM), play.LaunchHeightM));
        }
        foreach (var h in hops)
        {
            var u0 = h.T0 / catchT;
            if (h.T0 >= until - 1e-9) break;
            list.Add(new SegmentHop(u0, (h.T0 + h.DurationSeconds) / catchT, h.ApexHeightM));
        }
        return list;
    }

    /// <summary>表示用のファウル（issue #2433）で、叩きつけた球を転がす時間[s]と、打った速さに対する転がりの速さの割合。</summary>
    private const double DisplayFoulRollSeconds = 1.4, DisplayFoulRollSpeedFactor = 0.8;
    /// <summary>暴投・捕逸（issue #487）: 後逸から捕手が動き出すまでの反応[s]（演出用の固定値）。
    /// <see cref="BaserunningModel.ApplyBatteryMiss"/> は距離・速度を持たない無条件の進塁なので流用元が無い。</summary>
    private const double BatteryMissReactionSeconds = 0.10;
    /// <summary>暴投・捕逸: 後逸したボールが転がって止まるまでの所要秒（演出用の固定値）。</summary>
    private const double BatteryMissRollSeconds = 0.55;
    /// <summary>暴投・捕逸: ボールが転がって止まる位置＝本塁からバックネット側（-Z）へこの距離[m]（演出用の固定値）。</summary>
    private const double BatteryMissBackstopM = 6.0;
    /// <summary>暴投・捕逸（issue #1769）: 先頭の走者の向かう塁へ物理どおりに投げたときの到達が、走者の到着よりこの秒数以上あとなら
    /// 「確実にセーフ」＝捕手は投げずに球を持つ（表示の定数＝判定には使わない。撮影で見て決める）。</summary>
    private const double BatteryMissSureSafeSeconds = 0.5;
    /// <summary>スクイズ不成立の挟殺（issue #1061）: 三塁走者が球の到達時点で三塁→本塁線上のどこまで出ているか
    /// （三塁を0・本塁を1とする割合。演出用の固定値。<see cref="SqueezeResolver"/> は走者の位置を持たない）。</summary>
    private const double RundownRunnerStartFraction = 0.20;
    /// <summary>挟殺: 走者が捕手の捕球に気づいて急停止・切り返すまでに前へ流れる秒（演出用の固定値）。</summary>
    private const double RundownRunnerOvershootSeconds = 0.25;
    /// <summary>挟殺: 三塁手が送球を受けてタッチする位置（三塁を0・本塁を1とする割合。演出用の固定値）。</summary>
    private const double RundownReceiveFraction = 0.10;
    /// <summary>振り逃げ（issue #488）: 捕手が三振球を落としてから動き出すまでの反応[s]（演出用の固定値。
    /// <see cref="BaserunningCoefficients.DropThirdStrikeReachProb"/> は成否のみの単純なベルヌーイ試行で、
    /// 暴投と同じく距離・速度を持たないため、絵の秒はここで新規に組む）。</summary>
    private const double DropThirdStrikeReactionSeconds = 0.12;
    /// <summary>振り逃げ: 落球が転がって止まるまでの所要秒の下限・上限[s]。実際の秒は「送球が打者走者の一塁到達に
    /// 合う拾い時刻」から逆算して両端の間に収める（捕手は拾ったらすぐ投げる＝待ちを持ち替えでなく
    /// 「遠くへ転がる球を追う時間」で作る。issue #972）。</summary>
    private const double DropThirdStrikeRollMinSeconds = 1.0;
    private const double DropThirdStrikeRollMaxSeconds = 3.0;
    /// <summary>振り逃げ: 落球が転がって止まる位置＝本塁からバックネット側（-Z）へこの距離[m]
    /// （暴投の <see cref="BatteryMissBackstopM"/> より遠い＝弾いた球が離れた所まで転がり、拾いに手間取る絵）。</summary>
    private const double DropThirdStrikeMissDistanceM = 9.0;
    /// <summary>振り逃げ: 打者走者の反応[s]（打球の"打"レッグ(0.10, <see cref="BuildBattedBall"/>)より一拍長い
    /// ＝振り逃げに気づいてから走り出すぶん）。</summary>
    private const double DropThirdStrikeBatterReactionSeconds = 0.15;
    /// <summary>振り逃げ: 送球到達を走者到達より先に見せないための最小マージン[s]（出塁は呼び出し元で
    /// 確定済み＝矛盾ガード。design-14は「捕り損ねたが刺した」場合を区別しないため、このビルダーは
    /// 常に出塁の絵になる）。</summary>
    private const double DropThirdStrikeThrowGuardSeconds = 0.15;
    /// <summary>バント: 小フライの頂点高さ[m]（演出用の固定値）。落下点・滞空秒は
    /// <see cref="BaserunningCoefficients.BuntPopFieldedZM"/>/<see cref="BaserunningCoefficients.BuntPopHangSeconds"/>
    /// へ昇格済み（issue bunt-no-take-on-ball-pitches。判定層のライナー併殺判定と共有する単一ソース＝判定と絵を
    /// 食い違わせない）。</summary>
    private const double BuntPopApexM = 3.0;
    /// <summary>バント: 小フライの絵の滞空秒（issue #3605）。バットの高さ約0.9mから頂点3.0mまで上がり、捕手が頭の上（約1.9m）で捕るまでの
    /// 自由落下の秒（0.65＋0.47）に合わせた値。判定の秒（<see cref="BaserunningCoefficients.BuntPopHangSeconds"/>＝0.55）で描くと、球が
    /// 実際の倍の速さで上下し、捕手が前へ出るところも映らない。絵だけの値＝一塁走者が戻れるかの判定は 0.55 のまま（結果は変わらない）。</summary>
    private const double BuntPopDrawnHangSeconds = 1.15;
    /// <summary>バント: 小フライの捕手が、球を見上げてから走り出すまでの秒（絵だけ）。当たった瞬間から歩き出すと小走りに見える。</summary>
    private const double BuntPopCatcherReactionSeconds = 0.35;
    /// <summary>バント: 結果と矛盾しないための到達順の最小マージン[s]（矛盾ガード。他ビルダーと同じ作法）。</summary>
    private const double BuntThrowGuardSeconds = 0.15;

    private static readonly TimelinePoint Home = new(0, 0);
    private static readonly TimelinePoint Mound = new(0, FieldGeometry.MoundM);

    /// <summary>
    /// このプレーの守備開始位置（<see cref="PlayTimeline.FielderStarts"/>）。判定が距離・時間を出したのと
    /// **同じ座標**を再生層へ渡す（表示専用・乱数不使用）。
    /// </summary>
    private static IReadOnlyDictionary<FieldPosition, TimelinePoint> StartsOf(IReadOnlyList<Fielder> fielders)
    {
        var d = new Dictionary<FieldPosition, TimelinePoint>(fielders.Count);
        foreach (var f in fielders) d[f.Position] = new TimelinePoint(f.Location.X, f.Location.Z);
        return d;
    }

    /// <summary>守備陣を受け取らない経路（ファウル・盗塁）用の標準配置。</summary>
    private static IReadOnlyDictionary<FieldPosition, TimelinePoint> StandardStarts()
    {
        var d = new Dictionary<FieldPosition, TimelinePoint>(9);
        foreach (var pos in new[]
                 {
                     FieldPosition.Pitcher, FieldPosition.Catcher, FieldPosition.FirstBase,
                     FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop,
                     FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
                 })
        {
            var (x, z) = FieldGeometry.StandardPosition(pos);
            d[pos] = new TimelinePoint(x, z);
        }
        return d;
    }

    /// <summary>
    /// 処理野手が実際に体を運ぶ地点（表示専用）。走れる距離 <paramref name="runnableM"/> で届かないぶんは
    /// 守備範囲 <paramref name="reachM"/>（飛びつき・伸ばした腕）が埋める、として手前で止める。
    ///
    /// 守備解決は「半径 <c>InfielderFieldingRadiusM</c> ぶんは届く」で捕れるかを決めているので、
    /// **体を打球の位置まで運ぶ必要がない**。運ばせると、詰まったレッグ（<see cref="ArriveByFieldedAt"/>）で
    /// 体が脚力を超えて動く（実測: 4.5m を 0.12秒＝37 m/s）。埋めてよいのは半径までで、それを超える
    /// ぶんは従来どおり打球の位置まで運ぶ（＝嘘を半径で頭打ちにする）。
    /// </summary>
    private static TimelinePoint StopWithinReach(
        TimelinePoint from, TimelinePoint to, double runnableM, double reachM)
    {
        var dist = Distance(from, to);
        var shortfall = dist - Math.Max(0.0, runnableM);
        if (shortfall <= 0.0 || dist <= 1e-9) return to;
        var pull = Math.Min(shortfall, Math.Max(0.0, reachM));
        var u = (dist - pull) / dist;
        return new TimelinePoint(from.X + (to.X - from.X) * u, from.Z + (to.Z - from.Z) * u);
    }

    /// <summary>
    /// <paramref name="fielder"/>1人分の守備範囲[m]（<see cref="StopWithinReach"/>・<see cref="PlanMissedFlyChase"/>
    /// で使う表示専用の寄り、issue #1661）。内野手は守備力で変わる値（<see cref="FielderAttributes.InfielderFieldingRadiusM"/>）、
    /// 外野手は今回対象外＝<paramref name="fielderReachM"/>（<see cref="BuildBattedBall"/> の既定値）のまま。
    /// </summary>
    private static double ReachMFor(Fielder fielder, FieldingCoefficients? fieldingCoeff, double fielderReachM)
    {
        if (!FieldingResolver.IsInfield(fielder)) return fielderReachM;
        var c = fieldingCoeff ?? new FieldingCoefficients();
        return fielder.Attributes.InfielderFieldingRadiusM(
            c.InfielderFieldingRadiusM, c.InfielderFieldingRadiusSlopeMPerPoint,
            c.InfielderFieldingRadiusFloorM, c.InfielderFieldingRadiusCapM);
    }

    /// <summary>
    /// 塁 <paramref name="fromBase"/> から次塁へ <paramref name="leadM"/> [m] 出たリード位置。
    /// 走者の時計（<see cref="RunnerClock.SegmentSeconds"/>）が距離から引いているのと同じ量を絵にも乗せる。
    /// </summary>
    private static TimelinePoint LeadPoint(FieldGeometry field, int fromBase, double leadM)
    {
        if (leadM <= 0) return BasePoint(field, BaseName(fromBase));
        var a = BasePoint(field, BaseName(fromBase));
        var b = fromBase + 1 >= 4 ? Home : BasePoint(field, BaseName(fromBase + 1));
        var dx = b.X - a.X;
        var dz = b.Z - a.Z;
        var len = Math.Sqrt(dx * dx + dz * dz);
        if (len <= 1e-9) return a;
        var u = Math.Min(1.0, leadM / len);
        return new TimelinePoint(a.X + dx * u, a.Z + dz * u);
    }

    private static TimelinePoint BasePoint(FieldGeometry field, string name) => name switch
    {
        "first" => new TimelinePoint(field.FirstBase.X, field.FirstBase.Z),
        "second" => new TimelinePoint(field.SecondBase.X, field.SecondBase.Z),
        "third" => new TimelinePoint(field.ThirdBase.X, field.ThirdBase.Z),
        _ => Home,
    };

    /// <summary>
    /// 一塁のフォースプレーでカバー野手が立つ位置をベース中心から送球元（実捕球点）側へ
    /// 寄せるオフセット量[m]（Issue #419）。ベースをまたいだ絵ではなく、踵をベース縁に付けて
    /// 体を送球方向へ伸ばした実際の一塁手の姿勢にする。二塁・三塁・本塁のカバーには適用しない。
    /// ふつうの打球では表示専用（走者判定は送球到達時刻ベースのまま）。バントだけは、入る野手が走る距離として判定も読む
    /// （<see cref="BuntResolver.CoverAtSeconds"/>・issue #3539）。
    /// </summary>
    private const double FirstBaseCoverOffsetM = 0.4;

    /// <summary>一塁カバー野手の立ち位置＝ベース中心から <paramref name="throwFrom"/>（送球元）へ
    /// <see cref="FirstBaseCoverOffsetM"/> だけ寄せた点。送球元がベース上に重なる（距離0）縮退時は
    /// ベース中心のまま返す。</summary>
    private static TimelinePoint FirstBaseCoverPoint(FieldGeometry field, TimelinePoint throwFrom)
    {
        var basePt = BasePoint(field, "first");
        var dx = throwFrom.X - basePt.X;
        var dz = throwFrom.Z - basePt.Z;
        var len = Math.Sqrt(dx * dx + dz * dz);
        if (len < 1e-6) return basePt;
        return new TimelinePoint(basePt.X + dx / len * FirstBaseCoverOffsetM, basePt.Z + dz / len * FirstBaseCoverOffsetM);
    }

    /// <summary>バントで <paramref name="toBase"/>（1・2・3）へ入る野手が立つ点。一塁は送球元へ寄る（<see cref="FirstBaseCoverPoint"/>）・
    /// 二塁と三塁は塁の上。判定（<see cref="BuntResolver.CoverAtSeconds"/>）と絵（<see cref="BuildBunt"/>）の単一ソース（issue #3539）。</summary>
    internal static TimelinePoint BaseCoverPoint(FieldGeometry field, int toBase, Core.Vector3D throwFrom)
        => toBase == 1 ? FirstBaseCoverPoint(field, new TimelinePoint(throwFrom.X, throwFrom.Z)) : BasePoint(field, BaseName(toBase));

    /// <summary>塁へ入る野手が <paramref name="from"/> から <paramref name="to"/> まで走る秒（<see cref="CoverArriveSeconds"/> と判定が共有する）。</summary>
    internal static double CoverRunSeconds(Core.Vector3D from, TimelinePoint to, double sprintSpeedMps)
        => Distance(new TimelinePoint(from.X, from.Z), to) / Math.Max(4.0, sprintSpeedMps);

    /// <summary>
    /// 打球プレーのタイムラインを構築。play=守備解決の詳細、fielders=現守備陣、
    /// formations=陣形ルール表（null なら既定表）。時刻は投球開始=0、接触=0.85s。
    /// closeCallMarginSeconds=判定オーバーレイ（Issue #59）の際どさしきい値[s]（既定は
    /// <see cref="BaserunningCoefficients.CloseCallMarginSeconds"/> の初期値と同値）。
    /// closeFlyMarginSeconds=判定オーバーレイ「フェア」（Issue #328②）の際どさしきい値[s]（既定は
    /// <see cref="FieldingCoefficients.CatchCloseCallMarginSeconds"/> の初期値と同値）。
    /// fairLineThresholdM=判定オーバーレイ「フェア」（issue #1179）の、フェアと決まる所（塁より先に落ちたら着地点、
    /// 手前で弾んだら一塁・三塁の横か、その前に捕った所。issue #3620）からファウルライン
    /// （±45°、<see cref="FieldGeometry.InFoulTerritory"/> と同じ前提）までの垂直距離しきい値[m]。
    /// 際どい飛球（上のclose fly）と並ぶ2つめの「フェア」条件＝ライン際のフェア打球（本塁打を除く）
    /// にも同じ判定オーバーレイを出す。表示用の目安値（録画で確かめて決める）＝**表示専用**:
    /// 乱数を引かず、結果（Result・塁打数）には一切触れない。
    /// fielderReachM=野手の守備範囲[m]の既定値（既定は <see cref="FieldingCoefficients.InfielderFieldingRadiusM"/>
    /// の初期値と同値）。内野手は<paramref name="fieldingCoeff"/>から野手ごとの守備力で変わる値に差し替える
    /// （issue #1661。<see cref="ReachMFor"/>）。外野手はこの既定値のまま（今回は内野だけ）。**表示専用**:
    /// 守備解決は「半径ぶんは飛びついて届く」で判定しているので、体を打球の位置まで運ぶ必要がない。
    /// この余白ぶん処理レッグを短くしないと、体が脚力を超えて動く。
    /// </summary>
    public static PlayTimeline BuildBattedBall(
        FieldingPlay play,
        IReadOnlyList<Fielder> fielders,
        FieldGeometry field,
        FormationTable? formations,
        bool runnersOn,
        string resultText,
        double closeCallMarginSeconds = 0.15,
        double closeFlyMarginSeconds = 0.5,
        double fielderReachM = 4.20,
        Player? batter = null,
        FieldingCoefficients? fieldingCoeff = null,
        double fairLineThresholdM = 1.5,
        bool drawRecoveredThrow = true)
    {
        // 段ごとの中身と段間で受け渡す値は TimelineBuilder.BattedBall.cs の BattedBallBuild（issue #1642）。
        return CarryCoverDrift(new BattedBallBuild(
            play, fielders, field, formations ?? FormationTable.Default, runnersOn, resultText,
            closeCallMarginSeconds, closeFlyMarginSeconds, fielderReachM, batter, fieldingCoeff, fairLineThresholdM,
            drawRecoveredThrow)
            .Build(), fielders, play.FielderRole);   // 二塁カバーへ動いていた勢い（issue #3628）
    }

    /// <summary>
    /// ファウル打球の短い再生タイムライン（Issue #313）。物理層（初速・角度・方向）が実際に生成された
    /// ファウルだけが対象（<see cref="AtBat.PitchRecord.BattedBall"/> 非null）。守備側は一切解決しない
    /// （ボールデッド＝アウト・進塁・失策は起こり得ない）ので、送球・守備陣形・判定オーバーレイは
    /// 一切生成しない「投球→滞空/転がり→静止」だけの最小タイムライン。
    ///
    /// 着地点・滞空時間・頂点高さは <see cref="BallisticIntegrator.IntegrateToGround"/> を打球資料に
    /// そのまま適用して求める（守備解決＝<see cref="FieldingResolver.ResolveDetailed"/> と同じ積分の使い回し。
    /// 乱数は一切消費しない＝決定論・帯に無関係、不変条件#2）。塁上の走者は（動かないので）その場に
    /// 静止表示する（<see cref="PitchPlaybackFactory.PitchOnly"/> と同じ扱い）。
    ///
    /// <para>守備ビューで見せるファウル（issue #1074・<see cref="FoulView.Classify"/>）は <see cref="PlayTimeline.FoulView"/>
    /// を立て、「追ったが届かなかった」フライには一番早い野手（<paramref name="chase"/>）が落下点へ走るレッグを足す。
    /// 野手の到達時刻は判定と同じ式の写し（<see cref="FoulChase.ReachSeconds"/>）＝絵のために別の秒を作らない。</para>
    /// </summary>
    /// <param name="displayOnly">打球のデータが無いファウルに作った表示用の打球（<see cref="DisplayFoulBall"/>・issue #2433）。
    /// 守備ビューへは移さず、対決ビューで画面の外まで飛ばす。</param>
    /// <param name="fullCount">2アウト・フルカウントで投球と同時に走っていた走者（issue #3567）。塁に立たせず、走り出してファウルと分かったら歩いて戻る。</param>
    /// <param name="runners0">塁上の走者本人（足の速さ）。省略すると平均の走者。</param>
    public static PlayTimeline BuildFoulFlight(
        BattedBall ball, Aerodynamics aero, FieldingCoefficients coeff, FieldGeometry field,
        bool runnerOnFirst, bool runnerOnSecond, bool runnerOnThird, FoulChase? chase = null,
        bool displayOnly = false, PitchStartRunners fullCount = default, RunnersOnBase? runners0 = null, BaserunningCoefficients? baserunning = null)
    {
        var ground = BallisticIntegrator.IntegrateToGround(
            ball.ContactPoint(), ball.InitialVelocity(), ball.SpinVector(), aero, wind: field.Wind);
        var landing = new TimelinePoint(ground.LandingPosition.X, ground.LandingPosition.Z);
        // 表示専用の打球は低いライナーも飛球として描く（ゴロ扱いだと打点から地面へ落ちてから進む）。
        var isFly = ground.ApexHeightM >= coeff.FlyApexThresholdM || (displayOnly && ball.LaunchAngleDeg > 0);
        var landAt = ContactAt + ground.HangTimeSeconds;
        if (displayOnly && !isFly)
        {
            // 叩きつけた球は最初に落ちた所で止めず、画面の外まで転がす。
            var v = ball.InitialVelocity();
            landing = new TimelinePoint(v.X * DisplayFoulRollSpeedFactor * DisplayFoulRollSeconds, v.Z * DisplayFoulRollSpeedFactor * DisplayFoulRollSeconds);
            landAt = ContactAt + DisplayFoulRollSeconds;
        }
        var held = new FoulRunners(runnerOnFirst, runnerOnSecond, runnerOnThird, fullCount, runners0, baserunning);
        if (chase is null && BackstopHitOf(ball, aero, field) is { } net) return BuildBackstopFoul(ball, net, field, held);
        var view = FoulView.Classify(ball.BearingDeg, FoulView.AlongLine(landing.X, landing.Z), chase, field, coeff);
        if (displayOnly || (view == FoulViewKind.ChasedFly && chase is null)) view = FoulViewKind.None;
        if (view == FoulViewKind.LineFoul) return BuildLineFoul(ball, ground, coeff, field, chase!, held);

        var segments = new List<BallSegment>
        {
            new()
            {
                Kind = BallSegmentKind.Pitch, T0 = ContactAt - PitchDuration, T1 = ContactAt,
                From = Mound, To = Home,
            },
            new()
            {
                Kind = isFly ? BallSegmentKind.Flight : BallSegmentKind.Roll,
                T0 = ContactAt, T1 = landAt, From = Home, To = landing, ApexHeightM = ground.ApexHeightM,
                LaunchHeightM = isFly ? ball.ContactHeightM : 0.0,
            },
        };

        var starts = StandardStarts();
        var moves = new List<FielderMove>();
        var end = landAt;
        if (view == FoulViewKind.ChasedFly)
        {
            // 一番早い野手が落下点へ全力で走り、球が落ちた少し後に着く（届かなかった）。
            // 出発点は判定が距離を測った実際の守備位置（陣形で動いていれば標準位置と違う）。
            var c = chase!;
            starts = new Dictionary<FieldPosition, TimelinePoint>(starts) { [c.Role] = new(c.StartX, c.StartZ) };
            var arrive = landAt + c.LateSeconds; var chaseTo = landing;
            if (c.LateSeconds > coeff.FoulViewChaseSeconds)
            {   // とても間に合わない線ぎわの飛球は、落ちた少し後まで追って止まる（issue #3675）
                var quit = landAt + ChasedFlyQuitSeconds; var k = (quit - ContactAt) / (arrive - ContactAt); arrive = quit;
                chaseTo = new TimelinePoint(c.StartX + (landing.X - c.StartX) * k, c.StartZ + (landing.Z - c.StartZ) * k);
            }
            moves.Add(new FielderMove
            {
                Role = c.Role, T0 = ContactAt, T1 = arrive, To = chaseTo, Task = FielderTask.Chase,
                Profile = MoveProfile.RunIn,
            });
            end = Math.Max(end, arrive);
        }

        // 大ファウル（ポール際）は球がフェンスを越えてスタンドへ入ったところまでで十分。地面の高さの落下点まで
        // 追うと、カメラがスタンドの中へ潜って観客しか映らない。水平は等速補間なので、ライン方向の距離が
        // 両翼フェンスに届く割合＝越える時刻の割合
        if (view == FoulViewKind.BigFoul)
        {
            var along = FoulView.AlongLine(landing.X, landing.Z);
            var lineFence = ball.BearingDeg >= 0 ? field.RightFenceM : field.LeftFenceM;
            var u = along > 1e-6 ? Math.Clamp(lineFence / along, 0.0, 1.0) : 1.0;
            end = ContactAt + u * ground.HangTimeSeconds;
        }

        // 守備ビューで見せるファウルだけ「ファール」の判定を積む（issue #1134）。対決ビューは守備ビューへ
        // 切り替わる時点で球審コールを消すので、ここが無いと一度も出ない。確定は落ちた／スタンドへ入った瞬間。
        // ふつうのファウル（None）は対決ビューのコールが出るので積まない（二重表示の回避）。
        // 大ファウルは尺の端（スタンドへ入った時刻）、追ったフライは落ちた時刻（野手の到達はその後）。
        var judgements = view == FoulViewKind.None
            ? System.Array.Empty<JudgementEvent>()
            : new[] { new JudgementEvent { Label = "打", T = view == FoulViewKind.BigFoul ? end : landAt, Kind = JudgementKind.Foul } };

        // 着地後の一呼吸（対決ビュー復帰までの間）。守備ビューで見せるファウルは行方を見届ける間を長めに取る
        var duration = end + (view == FoulViewKind.None ? 0.6 : 1.2);

        var runners = held.Legs(field, foulKnownAt: Math.Min(landAt, end), duration);

        return new PlayTimeline
        {
            Duration = duration,
            Result = "ファウル",
            ResolvedAt = landAt,
            FielderStarts = starts,
            Ball = segments,
            Moves = moves,
            Runners = runners,
            Captions = new[] { new TimelineCaption(ContactAt + 0.01, "ファウル！") },
            Judgements = judgements,
            FoulView = view,
            // 追ったが届かなかった＝空中捕球の余裕は負（落下 − 到達）。3Dの守備はこの値で「届かない」芝居を選び、
            // 球をグラブへ吸わせない（インプレーの落球と同じ入力。判定が決めた到達時刻の写し）
            CatchMarginSeconds = view == FoulViewKind.ChasedFly ? -chase!.LateSeconds : null,
            ExitSpeedKmh = ball.ExitVelocityKmh,
        };
    }

    /// <summary>盗塁や、送球と競った走者（<see cref="ContestedSlides"/>）の受け手が、ベースの真ん中から走者の来る側と反対へ外れて立つ距離[m]（表示専用・issue #3608）。</summary>
    public const double StealReceiverPastBagM = 0.5;

    /// <summary>塁 <paramref name="bag"/> から、<paramref name="from"/> の反対側へ <paramref name="meters"/> 外した点。</summary>
    internal static TimelinePoint PastBag(TimelinePoint from, TimelinePoint bag, double meters)
    {
        var k = meters / Math.Max(1e-6, Distance(from, bag));
        return new TimelinePoint(bag.X + (bag.X - from.X) * k, bag.Z + (bag.Z - from.Z) * k);
    }

    /// <summary>盗塁プレーのタイムライン（mock-steal-2d-view.html と同構造）。乱数不使用（issue #485）。
    ///
    /// <para>描くのは二盗（既定）・三盗と、一・三塁の重盗（<paramref name="doubleStealScorer"/> の生還）だけ。
    /// 狙う塁 <paramref name="target"/> で走者レッグの塁・受け手・送球先を一般化する。
    /// 本塁を突くのは重盗の三塁走者だけで、単独の本盗は入れない（issue #788。実装は例外で拒む）。</para>
    ///
    /// <para>秒は判定（<see cref="StealResolver"/>）と同一の分解で組む＝絵のために別秒を発明しない（design-18 §4.5-③/⑨）。
    /// <paramref name="pitchout"/>/<paramref name="startType"/> は判定側の <see cref="StealResolver.DefenseTimeSeconds"/> と
    /// 揃えて渡す（渡さないと到達時刻の差が「球の速さ」に化ける）。</para></summary>
    /// <param name="runnerSeconds">判定が使った走者の秒（ゆらぎ込み・<see cref="StealResolver.ResolveVerdict"/> の出力）。
    /// 省略すると<b>ゆらぎ0</b>から結果に矛盾しない最小の秒を組む（絵づくり用の呼び出し）。</param>
    /// <param name="defenseSeconds">同じく守備の秒。<paramref name="runnerSeconds"/> と対で渡す。</param>
    /// <param name="trailingRunner">一・二塁の重盗で二塁へ走る一塁走者（issue #2429。三盗のときだけ）。送球されず、必ず二塁に着く。</param>
    /// <param name="tagSeconds">球が受け手に届いてからタッチし終えるまでの秒（判定がその1本に使った値・issue #3617）。省略すると、この捕手の平均。</param>
    public static PlayTimeline BuildSteal(
        Player runner, Player catcher, StealResult result, BaserunningCoefficients c, FieldGeometry field,
        StealTarget target = StealTarget.Second, bool pitchout = false, Tactics.StartType startType = Tactics.StartType.Normal,
        Player? doubleStealScorer = null, double? runnerSeconds = null, double? defenseSeconds = null,
        Fielding.ThrowScatterModel.Scatter? throwScatter = null, double pitcherQuickOffsetSeconds = 0.0,
        Player? trailingRunner = null, RunnersOnBase? before = null, double? tagSeconds = null,
        FieldPosition secondCoverer = FieldPosition.Shortstop)
    {
        if (target == StealTarget.Home)
            throw new ArgumentException("単独の本盗は採用しない（issue #788）。重盗の三塁走者は doubleStealScorer で描く。", nameof(target));
        // 秒は判定が使ったものをそのまま写す（表示専用・新規計算ゼロ）。持たない呼び出しだけ組み直す。
        var play = runnerSeconds is { } rs && defenseSeconds is { } ds
            ? new StealVerdict(result, rs, ds)
            : StealResolver.Forced(runner, catcher, c, result, pitchout, startType, target,
                pitcherQuickOffsetSeconds: pitcherQuickOffsetSeconds);
        var runnerTime = play.RunnerSeconds;
        var defenseTime = play.DefenseSeconds;
        var safe = result == StealResult.Safe;

        // 狙う塁で走者レッグの from/to・受け手・実況の塁名を一般化する。
        var (fromName, toName, receiver, baseLabel) = target switch
        {
            StealTarget.Third => ("second", "third", FieldPosition.ThirdBase, "三塁"),
            _ => ("first", "second", secondCoverer, "二塁"),   // 右打者なら二塁手・左打者なら遊撃手（issue #3628）
        };
        var fromPt = BasePoint(field, fromName);
        var toPt = BasePoint(field, toName);
        var runnerArrive = runnerTime;
        // 受け手はベースの真上でなく、走者の来る側と反対へ少し外して捕る（issue #3608）。真上だと、滑り込んだ走者と体が重なる。表示専用。
        var catchPt = PastBag(fromPt, toPt, StealReceiverPastBagM);

        var pitchStart = 0.0;
        var pitchArrive = c.PitcherQuickSeconds + pitcherQuickOffsetSeconds; // クイック（投球が捕手へ。クイック○×で±・issue #907）
        var resolvedAt = Math.Max(runnerArrive, defenseTime);

        var ball = new List<BallSegment>
        {
            new() { Kind = BallSegmentKind.Pitch, T0 = pitchStart, T1 = pitchArrive, From = Mound, To = Home },
        };
        var moves = new List<FielderMove>();
        var captions = new List<TimelineCaption> { new(0.05, "スタートを切った！") };

        {
            // 到達は判定が使った秒そのもの（守備の巧拙・読み切り・ゆらぎは全部この中に入っている）。
            // 投げ始めは「到達 − 距離÷肩」で逆算する（issue #485 の性質＝差が球の速さに化けない）。
            var throwDistance = target == StealTarget.Third ? c.CatchThrowToThirdDistanceM : c.CatchThrowDistanceM;
            var catcherAbility = catcher.ToFielder(c.AbilityEffect);
            var tag = tagSeconds ?? play.TagSeconds ?? StealTagModel.ExpectedTagSeconds(catcherAbility.ThrowScatterSigmaCm, throwDistance, 50, c);
            var throwArrive = defenseTime - tag;   // 送球到達（判定が使った秒。ゆらぎ込み）
            // 送球区間の長さは常に「距離÷肩」（issue #485）。ゆらぎ（握り替えのもたつき/速いポップ）は
            // 投げ始めの位置に出す＝球の見た目の速さは肩どおりのまま。
            var flightToBase = throwDistance / catcherAbility.ThrowSpeedMps;
            var throwStart = Math.Max(pitchArrive, throwArrive - flightToBase);   // 捕る前には投げられない
            ball.Add(new BallSegment
            {
                // 受け手は下の Moves でベースカバーに入る野手と同一（Issue E1・単一ソース）
                Kind = BallSegmentKind.Throw, T0 = throwStart, T1 = throwArrive, From = Home, To = catchPt,
                FromRole = FieldPosition.Catcher, ToRole = receiver, ToBase = toName,
                ThrowScatter = throwScatter,   // 判定に使った逸れ（issue #859）
                TagSeconds = tag,
            });
            moves.Add(new FielderMove
            {
                // カバーに入る野手は、捕手が投げるまでに塁へ着く（塁に入るのは送球の都合と無関係。それた球へは、そこから動く）。
                Role = receiver, T0 = 0.3,
                // 標準位置から人の脚力で入れる秒を下限にする（近すぎる送球でも秒速15mで走らせない）。
                T1 = Math.Max(Math.Max(0.9, throwStart),
                    0.3 + Distance(StandardStarts()[receiver], catchPt) / new FielderAttributes().SprintSpeedMps),
                To = catchPt, Task = FielderTask.CoverBase,
            });
            captions.Add(new TimelineCaption(throwStart, $"キャッチャー、{baseLabel}へ送球——"));
            // グラブの届く幅より横へそれた球は、受け手が動いて捕り、戻ってタッチする（issue #3617。本塁の #3550 と同じ絵）
            if (throwScatter is { } miss && Math.Abs(miss.LateralCm) / 100.0 > c.HomeTagGloveReachM)
            {
                var (dx, dz) = (toPt.X / Distance(Home, toPt), toPt.Z / Distance(Home, toPt));   // 進行方向の左が正
                var lateral = miss.LateralCm / 100.0;
                moves = AddOffLineCatch(moves, StandardStarts(), ball, toPt, toName, new Core.Vector3D(-dz * lateral, 0, dx * lateral), miss.VerticalCm, tag);
            }
        }

        var runners = new List<RunnerLeg>
        {
            // 盗塁死は常にタッチプレー（Force既定false, issue #489）。フォース概念自体が無い。
            // 送球との勝負なので、セーフでもアウトでも滑り込む（issue #3608）。重盗で送球が来ないほうの走者（下）には付けない。
            new() { Label = "走", T0 = 0.0, T1 = runnerArrive, From = fromPt, To = toPt, OutAtEnd = !safe, Slide = true, Runner = runner },
        };
        // 盗塁は毎回送球とタッチの勝負になるので、セーフでも判定を積む（際どさは判定の CloseCall にだけ載せる）。
        var judgements = new List<JudgementEvent>
        {
            safe
                ? new()
                {
                    Label = "走", T = runnerArrive, Kind = JudgementKind.Safe, BaseCall = true,
                    CloseCall = Math.Abs(defenseTime - runnerTime) < c.CloseCallMarginSeconds,
                }
                : new() { Label = "走", T = runnerArrive, Kind = JudgementKind.Out },
        };

        // 一・三塁の重盗（design-14 P1-4）: 二盗の送球中に三塁走者が本塁へ生還（成立時は無条件セーフ）。
        // 送球先（二塁）の勝負とは別レッグで、本塁到達まで走る。表示専用・結果不変。
        var lastEvent = resolvedAt;
        if (doubleStealScorer is not null && target == StealTarget.Second)
        {
            var scorerArrive = StealResolver.RunnerTimeSeconds(doubleStealScorer, c, Tactics.StartType.Normal, StealTarget.Home);
            runners.Add(new RunnerLeg
            {
                Label = "重盗", T0 = 0.0, T1 = scorerArrive,
                From = BasePoint(field, "third"), To = Home, OutAtEnd = false, Runner = doubleStealScorer,
            });
            captions.Add(new TimelineCaption(scorerArrive, "重盗——三塁走者が生還！"));
            lastEvent = Math.Max(lastEvent, scorerArrive);
        }

        // 一・二塁の重盗（issue #2429）: 一塁走者も投球と同時に二塁へ走る。捕手は三塁へ投げた＝勝負は無く判定も出さない。
        if (trailingRunner is not null && target == StealTarget.Third)
        {
            var trailArrive = StealResolver.RunnerTimeSeconds(trailingRunner, c, startType, StealTarget.Second);
            runners.Add(new RunnerLeg
            {
                Label = "重盗", T0 = 0.0, T1 = trailArrive,
                From = BasePoint(field, "first"), To = BasePoint(field, "second"), OutAtEnd = false, Runner = trailingRunner,
            });
            // 後ろの走者が走り着くまで三塁手が球を持つ（球が止まった扱いになると、走り着く前に場面が閉じる・issue #2421 と同じ）。
            var caughtAt = ball[^1].T1;
            var held = ball[^1].To;
            if (trailArrive > caughtAt)
                ball.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Carry, T0 = caughtAt, T1 = trailArrive, From = held, To = held,
                    FromRole = receiver, ToRole = receiver,
                });
            lastEvent = Math.Max(lastEvent, trailArrive);
        }

        captions.Add(new TimelineCaption(resolvedAt, safe ? "セーフ！ 盗塁成功" : "タッチアウト！ 盗塁死"));

        return WithIdleRunners(new PlayTimeline
        {
            Duration = lastEvent + 1.2,
            Result = safe ? "盗塁成功" : "盗塁死",
            ResolvedAt = resolvedAt,
            FielderStarts = StandardStarts(),
            Ball = ball.ToArray(),
            Moves = moves.ToArray(),
            Runners = runners.ToArray(),
            // 判定イベント（Issue #260）: 当該レッグ終端（走者の到着）で確定。セーフも毎回積む（issue #1790）。
            Judgements = judgements.ToArray(),
            Captions = captions.ToArray(),
        }, before, field);
    }

    /// <summary>暴投・捕逸のタイムライン（design-14 P2-8, issue #487）。乱数不使用——進塁
    /// （<see cref="BaserunningModel.ApplyBatteryMiss"/>）は呼び出し元で既に確定済み（アウトが起こり得ない
    /// 無条件の全走者1つ進塁）で、ここでは進塁前の走者配置を走者ごとのレッグへ変換するだけ。
    ///
    /// <para>暴投（投手責）とパスボール（捕手責）は同じ絵で描く（2026-08-05 issue決定。engine 側に
    /// 責任種別のフィールドを足さない）。<see cref="BaserunningModel.ApplyBatteryMiss"/>
    /// は「時間の勝負」を持たないため、絵の秒（後逸したボールが転がる距離・捕手/走者の脚力）は新規に組む。</para></summary>
    /// <param name="first">進塁前の一塁走者（いなければ null）。進塁後は二塁への走者レッグになる。</param>
    /// <param name="second">進塁前の二塁走者（いなければ null）。進塁後は三塁への走者レッグになる。</param>
    /// <param name="third">進塁前の三塁走者（いなければ null）。生還レッグになる（issue #487 の必須要件）。</param>
    /// <param name="pitcher">投手。三塁走者がいるとき本塁のカバーに走る（脚力で到着の秒が決まる）。</param>
    /// <param name="steal">この球で盗塁していたとき（issue #2421）。走者の引数は「盗塁で1つ進んだ後」の位置で渡す。</param>
    public static PlayTimeline BuildBatteryMiss(
        Player? first, Player? second, Player? third, Player pitcher, Player catcher, BaserunningCoefficients c, FieldGeometry field,
        BatteryMissSteal? steal = null)
    {
        // 盗塁した球は投球から始める（走者は投球と同時に走り出している）。後逸はそれが捕手に届いた時刻から。
        var missAt = steal?.PitchArriveSeconds ?? 0.0;
        var reactAt = missAt + BatteryMissReactionSeconds;
        var firstPt = BasePoint(field, "first");
        var secondPt = BasePoint(field, "second");
        var thirdPt = BasePoint(field, "third");
        var backstopPt = new TimelinePoint(0, -BatteryMissBackstopM);

        // 後逸したボールが転がって止まる（演出用の固定値。ApplyBatteryMiss は距離・速度を持たない）。
        var ball = new List<BallSegment>();
        if (steal is not null)
            ball.Add(new BallSegment { Kind = BallSegmentKind.Pitch, T0 = 0.0, T1 = missAt, From = Mound, To = Home });
        ball.Add(new BallSegment
            { Kind = BallSegmentKind.Roll, T0 = missAt, T1 = missAt + BatteryMissRollSeconds, From = Home, To = backstopPt });

        // 捕手が追って拾う→送球姿勢を作って投手へ戻す（issue #487「捕手が追う→拾って戻す」）。
        var catcherAbility = catcher.ToFielder(c.AbilityEffect);
        var catcherArrive = reactAt + Distance(Home, backstopPt) / catcherAbility.SprintSpeedMps;
        var pickupAt = Math.Max(missAt + BatteryMissRollSeconds, catcherArrive);
        var moves = new List<FielderMove>
        {
            new()
            {
                Role = FieldPosition.Catcher, T0 = reactAt, T1 = pickupAt, To = backstopPt,
                Task = FielderTask.FieldBall,
            },
        };
        var throwStart = pickupAt
            + c.PopTransferSeconds * catcherAbility.TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);

        // 走者レッグ（design-14 P2-8: 全走者1つ進塁、三塁走者は生還）。ApplyBatteryMiss はアウトを作らない
        // ため、判定オーバーレイ（Judgements）は積まない（盗塁の「セーフのみ際どさ未評価」と同じ扱い）。
        var runners = new List<RunnerLeg>();
        // 盗塁した走者: 狙った塁を止まらずに回り、もう1つ先へ走り切る（issue #2421）。戻り値＝最後の塁に着く時刻。
        double AddStealThroughLegs(string label, Player runner, double stealSeconds, int fromBase)
        {
            string[] names = { "home", "first", "second", "third", "home" };
            var onward = HomePlayResolver.RunnerTimeSeconds(runner, fromBase, fromBase + 2, field, c)
                - HomePlayResolver.RunnerTimeSeconds(runner, fromBase, fromBase + 1, field, c);
            var mid = BasePoint(field, names[fromBase + 1]);
            var end = stealSeconds + onward;
            runners.Add(new RunnerLeg
                { Label = label, T0 = 0.0, T1 = stealSeconds, From = BasePoint(field, names[fromBase]), To = mid, OutAtEnd = false, Runner = runner });
            runners.Add(new RunnerLeg
                { Label = label, T0 = stealSeconds, T1 = end, From = mid, To = BasePoint(field, names[fromBase + 2]), OutAtEnd = false, Runner = runner });
            return end;
        }
        double? firstArrive = null, secondArrive = null;
        if (first is not null)
        {
            var t1 = missAt + HomePlayResolver.RunnerTimeSeconds(first, 1, 2, field, c);
            runners.Add(new RunnerLeg
                { Label = "走一", T0 = missAt, T1 = t1, From = firstPt, To = secondPt, OutAtEnd = false, Runner = first });
            firstArrive = t1;
        }
        if (second is not null)
        {
            // 二盗の走者か、一・二塁の重盗で後ろを走った走者（issue #2429）
            var stealSeconds = steal is { Target: StealTarget.Second } s2 ? s2.RunnerSeconds : steal?.TrailingRunnerSeconds;
            secondArrive = stealSeconds is { } toSecond
                ? AddStealThroughLegs("走二", second, toSecond, 1)
                : missAt + HomePlayResolver.RunnerTimeSeconds(second, 2, 3, field, c);
            if (stealSeconds is null)
                runners.Add(new RunnerLeg
                    { Label = "走二", T0 = missAt, T1 = secondArrive.Value, From = secondPt, To = thirdPt, OutAtEnd = false, Runner = second });
        }
        double? scoreAt = null;
        if (third is not null)
        {
            if (steal is { Target: StealTarget.Third } s3)
            {
                scoreAt = AddStealThroughLegs("走三", third, s3.RunnerSeconds, 2);
            }
            else
            {
                // 重盗で投球と同時に走った三塁走者は、後逸を待たずに本塁へ走り続ける。
                var t0 = steal is { ThirdRunnerBroke: true } ? 0.0 : missAt;
                scoreAt = steal is { ThirdRunnerBroke: true }
                    ? StealResolver.RunnerTimeSeconds(third, c, Tactics.StartType.Normal, StealTarget.Home)
                    : missAt + HomePlayResolver.RunnerTimeSeconds(third, 3, 4, field, c);
                runners.Add(new RunnerLeg
                    { Label = "走三", T0 = t0, T1 = scoreAt.Value, From = thirdPt, To = Home, OutAtEnd = false, Runner = third });
            }
        }
        var runnersStoppedAt = 0.0;
        foreach (var leg in runners) runnersStoppedAt = Math.Max(runnersStoppedAt, leg.T1);

        // 三塁走者がいるときは投手が本塁のカバーへ走り、捕手はそこへ返す（着くのを待ってから投げる）。
        // いないときは、先頭の走者（二塁走者→三塁、一塁走者だけ→二塁）の向かう塁へ間に合いそうなら投げ（issue #1769）、
        // 確実にセーフなら投げずに持つ。どちらも全走者が止まってからマウンドの投手へ返す＝走者が走っている間に返さない。
        double lastEvent;
        if (third is not null)
        {
            var coverArrive = reactAt
                + Distance(Mound, Home) / pitcher.ToFielder(c.AbilityEffect).SprintSpeedMps;
            moves.Add(new FielderMove
            {
                Role = FieldPosition.Pitcher, T0 = reactAt, T1 = coverArrive, To = Home,
                Task = FielderTask.CoverBase,
            });
            throwStart = Math.Max(throwStart, coverArrive);
            var homeFlight = Distance(backstopPt, Home) / catcherAbility.ThrowSpeedMps;
            // 三塁走者が生還する球は到着が遅い＝球が先に着いたのにセーフ、に見えないよう投げ始めを待つ（下の塁への送球と同じ作法）。
            // 盗塁に限らない（足の遅い走者の暴投・捕逸でも球が先に本塁で待つ・issue #2620）。
            if (scoreAt is { } stealerHome
                && stealerHome + VerdictGuardLagSeconds - homeFlight > throwStart)
            {
                throwStart = stealerHome + VerdictGuardLagSeconds - homeFlight;
                ball.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Carry, T0 = pickupAt, T1 = throwStart, From = backstopPt, To = backstopPt,
                    FromRole = FieldPosition.Catcher, ToRole = FieldPosition.Catcher,
                });
            }
            var throwArrive = throwStart + homeFlight;
            ball.Add(new BallSegment
            {
                Kind = BallSegmentKind.Throw, T0 = throwStart, T1 = throwArrive, From = backstopPt, To = Home,
                FromRole = FieldPosition.Catcher, ToRole = FieldPosition.Pitcher,
            });
            // 盗塁した走者がまだ走っている間は投手が球を持つ（球が止まった扱いになると、走り着く前に場面が閉じる・issue #2421）。
            if (steal is not null && runnersStoppedAt > throwArrive)
                ball.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Carry, T0 = throwArrive, T1 = runnersStoppedAt, From = Home, To = Home,
                    FromRole = FieldPosition.Pitcher, ToRole = FieldPosition.Pitcher,
                });
            lastEvent = Math.Max(throwArrive, runnersStoppedAt);
        }
        else
        {
            var leadBase = second is not null ? "third" : first is not null ? "second" : null;
            var leadPt = leadBase == "third" ? thirdPt : secondPt;
            var leadRole = leadBase == "third" ? FieldPosition.ThirdBase : FieldPosition.Shortstop;
            var leadArrive = second is not null ? secondArrive : firstArrive;

            var holder = FieldPosition.Catcher;
            var holderAt = backstopPt;
            var heldFrom = throwStart;
            var throwSpeed = catcherAbility.ThrowSpeedMps;
            if (leadArrive is { } runnerAt)
            {
                var flight = Distance(backstopPt, leadPt) / throwSpeed;
                var physicalArrive = throwStart + flight;
                if (physicalArrive - runnerAt < BatteryMissSureSafeSeconds)
                {
                    // 走者はセーフ＝送球は走者の到着の少しあとに着く。遅れは投げ始めで取る（T1 だけ遅らせると
                    // 飛ぶ時間が伸びて山なりになる・#1748）。持っている間は球が捕手の手に居る（Carry）。
                    var arrive = Math.Max(physicalArrive, runnerAt + VerdictGuardLagSeconds);
                    var releaseAt = arrive - flight;
                    if (releaseAt > pickupAt)
                        ball.Add(new BallSegment
                        {
                            Kind = BallSegmentKind.Carry, T0 = pickupAt, T1 = releaseAt, From = backstopPt, To = backstopPt,
                            FromRole = FieldPosition.Catcher, ToRole = FieldPosition.Catcher,
                        });
                    ball.Add(new BallSegment
                    {
                        Kind = BallSegmentKind.Throw, T0 = releaseAt, T1 = arrive, From = backstopPt, To = leadPt,
                        FromRole = FieldPosition.Catcher, ToRole = leadRole, ToBase = leadBase,
                    });
                    moves.Add(new FielderMove
                    {
                        Role = leadRole, T0 = reactAt,
                        T1 = Math.Max(0.3, arrive - 0.15), To = leadPt, Task = FielderTask.CoverBase,
                    });
                    holder = leadRole;
                    holderAt = leadPt;
                    heldFrom = arrive;
                    throwSpeed = new FielderAttributes().ThrowSpeedMps;
                }
            }

            // プレーが止まってから投手へ返す（持っている野手が持ち直す間を置く）。
            var backT0 = Math.Max(heldFrom, runnersStoppedAt) + ErrorReturnTransferSeconds;
            if (holder == FieldPosition.Catcher && ball[^1].Kind != BallSegmentKind.Carry)
                ball.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Carry, T0 = pickupAt, T1 = backT0, From = backstopPt, To = backstopPt,
                    FromRole = FieldPosition.Catcher, ToRole = FieldPosition.Catcher,
                });
            var backT1 = backT0 + Distance(holderAt, Mound) / throwSpeed;
            ball.Add(new BallSegment
            {
                Kind = BallSegmentKind.Throw, T0 = backT0, T1 = backT1, From = holderAt, To = Mound,
                FromRole = holder, ToRole = FieldPosition.Pitcher,
            });
            lastEvent = backT1;
        }

        var captions = new List<TimelineCaption> { new(missAt + 0.02, "後逸——ボールが転がる！") };
        if (scoreAt is { } sa) captions.Add(new TimelineCaption(sa, "生還！"));

        return new PlayTimeline
        {
            Duration = lastEvent + 1.0,
            Result = "暴投・捕逸",
            ResolvedAt = lastEvent,
            FielderStarts = StandardStarts(),
            Ball = ball.ToArray(),
            Moves = moves.ToArray(),
            Runners = runners.ToArray(),
            Captions = captions.ToArray(),
        };
    }

    /// <summary>スクイズ不成立（ウエスト／バント空振り）で、飛び出した三塁走者が三本間で挟まれてタッチアウトになる
    /// タイムライン（issue #1061）。乱数不使用——アウトは呼び出し元で確定済み（今回は挟殺を確定アウトとして扱う）。
    ///
    /// <para>捕手が球を捕ったところから始まる（投球は対決ビューで見せ終わっている＝<see cref="BuildBatteryMiss"/> と同じ）。
    /// 走者は本塁へ向かう途中で切り返し、捕手が持ち替えて三塁手へ送球、三塁手が受けてタッチする。
    /// 判定が時間の勝負を持たない（確定アウト）ので、秒（持ち替え・送球・走者の戻り）は捕手の持ち替え/肩・走者の脚から組む。</para></summary>
    /// <param name="waste">ウエスト（外された球）か。false は打者の空振り。実況の文言だけが変わる。</param>
    public static PlayTimeline BuildSqueezeRundown(
        Player runner, Player catcher, bool waste, BaserunningCoefficients c, FieldGeometry field,
        RunnersOnBase? before = null)
    {
        var thirdPt = BasePoint(field, "third");
        TimelinePoint OnLine(double f) =>
            new(thirdPt.X + (Home.X - thirdPt.X) * f, thirdPt.Z + (Home.Z - thirdPt.Z) * f);
        var lineM = Math.Max(1e-6, Distance(thirdPt, Home));

        var catcherAbility = catcher.ToFielder(c.AbilityEffect);
        var runnerSpeed = runner.ToFielder(c.AbilityEffect).SprintSpeedMps;

        // 捕手: 捕って持ち替え（球は手元に据え置く＝Carry の Home→Home）→三塁手へ送球。
        var transfer = c.PopTransferSeconds * catcherAbility.TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);
        var receivePt = OnLine(RundownReceiveFraction);
        var throwArrive = transfer + Distance(Home, receivePt) / catcherAbility.ThrowSpeedMps;
        var tagAt = throwArrive + c.TagSeconds;

        var ball = new List<BallSegment>
        {
            new()
            {
                Kind = BallSegmentKind.Carry, T0 = 0.0, T1 = transfer, From = Home, To = Home,
                FromRole = FieldPosition.Catcher, ToRole = FieldPosition.Catcher,
            },
            new()
            {
                Kind = BallSegmentKind.Throw, T0 = transfer, T1 = throwArrive, From = Home, To = receivePt,
                FromRole = FieldPosition.Catcher, ToRole = FieldPosition.ThirdBase, ToBase = "third",
            },
        };

        // 三塁手は三塁から本塁寄りへ出て送球を受ける。
        var moves = new[]
        {
            new FielderMove
            {
                Role = FieldPosition.ThirdBase, T0 = 0.0, T1 = Math.Max(0.3, throwArrive - 0.1), To = receivePt,
                Task = FielderTask.CoverBase,
            },
        };

        // 走者: 球の到達時点で本塁線上の startPt。少し前へ流れてから切り返し、三塁手のいる所へ戻る（挟まれる）。
        var startPt = OnLine(RundownRunnerStartFraction);
        var turnFraction = Math.Min(0.60, RundownRunnerStartFraction + runnerSpeed * RundownRunnerOvershootSeconds / lineM);
        var turnPt = OnLine(turnFraction);
        var turnAt = Math.Min(RundownRunnerOvershootSeconds, tagAt - 0.1);
        var runners = new[]
        {
            new RunnerLeg
                { Label = "走三", T0 = 0.0, T1 = turnAt, From = startPt, To = turnPt, OutAtEnd = false, Runner = runner },
            // 挟殺は常にタッチプレー（フォース無し）。
            new RunnerLeg
                { Label = "走三", T0 = turnAt, T1 = tagAt, From = turnPt, To = receivePt, OutAtEnd = true, Runner = runner },
        };
        var judgements = new[] { new JudgementEvent { Label = "走三", T = tagAt, Kind = JudgementKind.Out } };

        var captions = new[]
        {
            new TimelineCaption(0.0, waste ? "ウエスト！ 三塁走者が飛び出した——" : "バントを空振り！ 三塁走者が飛び出した——"),
            new TimelineCaption(transfer, "キャッチャー、三塁へ送球——"),
            new TimelineCaption(tagAt, "タッチアウト！ 三塁走者が挟殺"),
        };

        return WithIdleRunners(new PlayTimeline
        {
            Duration = tagAt + 1.2,
            Result = "スクイズ失敗",
            ResolvedAt = tagAt,
            FielderStarts = StandardStarts(),
            Ball = ball.ToArray(),
            Moves = moves,
            Runners = runners,
            Judgements = judgements,
            Captions = captions,
        }, before, field);
    }

    /// <summary>振り逃げ（第3ストライク不捕球, design-14 P1-2, issue #488）のタイムライン。乱数不使用——成否
    /// （<see cref="BaserunningCoefficients.DropThirdStrikeReachProb"/> によるベルヌーイ試行）は呼び出し元で
    /// 既に確定済み。design-14 の割り切りにより engine は「捕手が完全捕球」と「落球したが送球で刺した」を
    /// 区別しない（成否は「出塁したか」の二択）ため、<b>このビルダーは打者が出塁した場合にだけ呼ばれる</b>
    /// ＝常に出塁の絵になる。
    ///
    /// <para><see cref="BuildBatteryMiss"/> と同様、時間の勝負を持たない判定
    /// なので、絵の秒（落球の転がり・捕手の反応/送球・打者走者の一塁到達）は新規に組む。出塁が確定済みの
    /// ため、送球到達は走者到達より先に見えないよう詰める（矛盾ガード。<see cref="GuardAgainstVerdict"/>
    /// と同じ「物理優先＋矛盾ガード」の考え方）。</para></summary>
    /// <param name="first">進塁前の一塁走者（2アウトで一塁が埋まっているとき。issue #1142）。二塁への走者レッグになる。</param>
    /// <param name="second">進塁前の二塁走者。三塁への走者レッグになる。</param>
    /// <param name="third">進塁前の三塁走者。生還レッグになる。</param>
    public static PlayTimeline BuildDropThirdStrike(
        Player batter, Player catcher, BaserunningCoefficients c, FieldGeometry field,
        Player? first = null, Player? second = null, Player? third = null)
    {
        var firstPt = BasePoint(field, "first");
        var missPt = new TimelinePoint(0, -DropThirdStrikeMissDistanceM);

        var catcherAbility = catcher.ToFielder(c.AbilityEffect);
        var transfer = c.PopTransferSeconds * catcherAbility.TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);
        var throwFlight = Distance(missPt, firstPt) / catcherAbility.ThrowSpeedMps;
        var batterArrive = DropThirdStrikeBatterReactionSeconds
            + Distance(Home, firstPt) / batter.ToFielder(c.AbilityEffect).SprintSpeedMps;

        // 出塁は確定済み＝送球が走者を追い越して見える絵にしない（矛盾ガード）。ただし待ちを「拾ってから持つ時間」
        // にせず、球が転がり続ける時間（捕手が追って拾うまで）へ回す。拾ったらすぐ（持ち替え秒だけで）投げる。
        var wantedPickupAt = batterArrive + DropThirdStrikeThrowGuardSeconds - transfer - throwFlight;
        var rollSeconds = Math.Clamp(wantedPickupAt, DropThirdStrikeRollMinSeconds, DropThirdStrikeRollMaxSeconds);

        var ball = new List<BallSegment>
        {
            new() { Kind = BallSegmentKind.Roll, T0 = 0.0, T1 = rollSeconds, From = Home, To = missPt },
        };

        // 捕手が追って拾う（issue #487 の暴投・捕逸と同じ組み立て）。
        var catcherArrive = DropThirdStrikeReactionSeconds + Distance(Home, missPt) / catcherAbility.SprintSpeedMps;
        var pickupAt = Math.Max(rollSeconds, catcherArrive);
        var moves = new List<FielderMove>
        {
            new()
            {
                Role = FieldPosition.Catcher, T0 = DropThirdStrikeReactionSeconds, T1 = pickupAt, To = missPt,
                Task = FielderTask.FieldBall,
            },
        };

        var throwStart = pickupAt + transfer;
        // 上限で収まらないほど鈍足の打者でだけ、残りを送球の遅れで合わせる（矛盾ガード）。
        var throwArrive = Math.Max(throwStart + throwFlight, batterArrive + DropThirdStrikeThrowGuardSeconds);
        ball.Add(new BallSegment
        {
            Kind = BallSegmentKind.Throw, T0 = throwArrive - throwFlight, T1 = throwArrive,
            From = missPt, To = firstPt, FromRole = FieldPosition.Catcher, ToRole = FieldPosition.FirstBase,
            ToBase = "first",
        });

        // 一塁カバー（ベース付近に既に立っている想定の短い移動）。
        moves.Add(new FielderMove
        {
            Role = FieldPosition.FirstBase, T0 = 0.0, T1 = Math.Max(0.3, throwArrive - 0.15), To = firstPt,
            Task = FielderTask.CoverBase,
        });

        var runners = new List<RunnerLeg>
        {
            new()
            {
                Label = "打", T0 = 0.0, T1 = batterArrive, From = Home, To = firstPt, OutAtEnd = false,
                Runner = batter,
            },
        };

        // 後逸したので走者も1つ進む（暴投・捕逸と同じ＝BuildBatteryMiss の走者レッグ。三塁走者は生還）。
        var resolvedAt = Math.Max(batterArrive, throwArrive);
        double? scoreAt = null;
        if (first is not null)
        {
            var t1 = HomePlayResolver.RunnerTimeSeconds(first, 1, 2, field, c);
            runners.Add(new RunnerLeg
                { Label = "走一", T0 = 0.0, T1 = t1, From = firstPt, To = BasePoint(field, "second"), OutAtEnd = false, Runner = first });
            resolvedAt = Math.Max(resolvedAt, t1);
        }
        if (second is not null)
        {
            var t1 = HomePlayResolver.RunnerTimeSeconds(second, 2, 3, field, c);
            runners.Add(new RunnerLeg
                { Label = "走二", T0 = 0.0, T1 = t1, From = BasePoint(field, "second"), To = BasePoint(field, "third"), OutAtEnd = false, Runner = second });
            resolvedAt = Math.Max(resolvedAt, t1);
        }
        if (third is not null)
        {
            var t1 = HomePlayResolver.RunnerTimeSeconds(third, 3, 4, field, c);
            runners.Add(new RunnerLeg
                { Label = "走三", T0 = 0.0, T1 = t1, From = BasePoint(field, "third"), To = Home, OutAtEnd = false, Runner = third });
            resolvedAt = Math.Max(resolvedAt, t1);
            scoreAt = t1;
        }

        // セーフは際どさを未評価のため判定オーバーレイは積まない（盗塁と同じ表示条件, Issue #59）。
        var captions = new List<TimelineCaption>
        {
            new(0.0, "振り逃げ——キャッチャーが弾いた！"),
            new(Math.Max(batterArrive, throwArrive), "セーフ！ 振り逃げで出塁"),
        };
        if (scoreAt is { } sa) captions.Add(new TimelineCaption(sa, "生還！"));

        return new PlayTimeline
        {
            Duration = resolvedAt + 1.0,
            Result = "振り逃げ",
            ResolvedAt = resolvedAt,
            FielderStarts = StandardStarts(),
            Ball = ball.ToArray(),
            Moves = moves.ToArray(),
            Runners = runners.ToArray(),
            Captions = captions.ToArray(),
        };
    }

    /// <summary><see cref="BuildBunt"/> の <c>fielding</c> 省略時の既定値（テスト便宜。issue #1092）。
    /// 投手がマウンドとホームの中間あたりで平均的な肩・守備で処理したとみなす代表値＝新しい判定式は発明しない
    /// （BuntResolver.RollFielding を呼ばない固定点なので、本番経路では必ず実レースの値を渡すこと）。</summary>
    private static BuntResolver.BuntFielding DefaultFielding(BaserunningCoefficients c)
        => new(
            FieldPosition.Pitcher,
            new HomePlaySituation(new Core.Vector3D(0, 0, 6.0), 0.9, Players.FielderAttributes.LeagueAverage.ThrowSpeedMps),
            LaunchSpeedMps: 0.0, LaunchBearingDeg: 0.0);

    /// <summary>バント・スクイズのタイムライン（design-14・issue #490）。乱数不使用——判定
    /// （<see cref="BuntResolver"/>/<see cref="SqueezeResolver"/>）は呼び出し元で既に確定済みの結果
    /// <paramref name="result"/> を渡すだけで、ここでは新たな抽選をしない。
    ///
    /// <para><see cref="BuildBatteryMiss"/> と同様「時間の勝負」を持たない
    /// 判定（成否のみのベルヌーイ試行）なので、絵の秒（転がり・処理・送球）は新規に組まない。処理野手・
    /// 処理点・処理時刻は <paramref name="fielding"/>（<see cref="BuntResolver.RollFielding"/> の物理レース,
    /// issue #1092）をそのまま使い、送球は封殺の各枝と同じ <see cref="HomePlayResolver.ResolveThrowPath"/>
    /// 経由＝絵のためだけの別秒は発明しない（design-18 §4.5-③/⑨）。</para>
    ///
    /// <para>走者の進塁は、呼び出し元が <see cref="BaserunningModel.ApplyBunt"/> 前後で控えた塁ごとの
    /// 走者参照を突き合わせて判定する（<paramref name="preFirst"/> と <paramref name="postFirst"/> の参照が
    /// 変わっていれば「その走者が動いた」）。バントは一・二塁走者が1つ進み・押し出しの三塁走者は生還（design-14）だが、
    /// スクイズは三塁走者が生還する（<paramref name="preThird"/>≠<paramref name="postThird"/>）ため、
    /// 同じ突き合わせ方でバント・スクイズ両方を1つの関数でまかなえる。</para></summary>
    /// <param name="isSqueeze">実況キャプションの文言だけを変える（表示専用）。</param>
    /// <param name="batterSide">この打席で立つ打席側（<see cref="HandednessExtensions.EffectiveBats"/> 解決済み。null＝打者の <c>Bats</c>）。</param>
    /// <param name="fielding">
    /// 判定が物理レースで決めた処理野手・処理点・処理時刻（<see cref="BuntResolver.RollFielding"/>, issue #1092）。
    /// 封殺（ForceOutAt*）・犠打成功・内野安打の絵はこの値をそのまま使う＝「判定＝絵」原則（design-18 §4.5-③）。
    /// null＝未指定（ランナー進塁の配線だけを見るテスト等の便宜）: <see cref="DefaultFielding"/> の投手処理で代用する。
    /// </param>
    /// <param name="safetyBunt">セーフティバントか。打者の一塁への走り出し（<see cref="BuntResolver.BatterToFirstSeconds"/>）を判定と揃える。</param>
    /// <param name="homeThrow">
    /// スクイズで守備が本塁へ投げたか（issue #1841。<see cref="SqueezeOutcome.ThrewHome"/>）。true なら一塁へは投げず、
    /// 三塁走者との本塁のタッチプレーを描く: <see cref="BuntResult.ForceOutAtHome"/>＝刺した（タッチアウト）、
    /// <see cref="BuntResult.FieldersChoice"/>/<see cref="BuntResult.InfieldHit"/>＝走者が先に生還（打者は一塁で生きる）。
    /// 走者の出足は判定と同じ <see cref="BaserunningCoefficients.SqueezeThirdRunnerStartDelaySeconds"/>。
    /// </param>
    public static PlayTimeline BuildBunt(
        Player batter, IReadOnlyList<Fielder> fielders, BuntResult result,
        Player? preFirst, Player? preSecond, Player? preThird,
        Player? postFirst, Player? postSecond, Player? postThird,
        BaserunningCoefficients c, FieldGeometry field, bool isSqueeze = false, Handedness? batterSide = null,
        BuntResolver.BuntFielding? fielding = null, bool safetyBunt = false, bool homeThrow = false,
        FieldingCoefficients? fieldingCoeff = null)
    {
        // 封殺の送球が抜けた（issue #2327 A4）: 送球までは封殺と同じ絵で組み、最後に「抜けて全員が1つずつ余分に進む」へ描き替える。
        var wildForce = result.IsWildForce();
        // 封殺を狙って失敗（issue #2570）: 判定は内野安打のまま、絵は狙った塁への送球とその走者のセーフを描く。
        // 一塁へは投げていない＝一塁の送球に打者が勝つ絵にしない（打者を速めない）。本塁タッチ（homeThrow）は別枝。
        var forceFailed = result == BuntResult.InfieldHit && !homeThrow && !wildForce
            && fielding is { ForceAttemptBase: > 0 };
        if (forceFailed)
            result = fielding!.Value.ForceAttemptBase switch { 3 => BuntResult.ForceOutAtThird, 4 => BuntResult.ForceOutAtHome, _ => BuntResult.ForceOutAtSecond };
        var wildForceBase = result.ForceBase();
        if (wildForce)
            result = wildForceBase switch { 3 => BuntResult.ForceOutAtThird, 4 => BuntResult.ForceOutAtHome, _ => BuntResult.ForceOutAtSecond };
        var side = batterSide ?? batter.Bats;
        // 打者走者の反応・左打ちの一歩目は内野安打と同じ1本（issue #2198）。既定は判定と同じ既定値。
        var fc = fieldingCoeff ?? new FieldingCoefficients();
        var resolvedFielding = fielding ?? DefaultFielding(c);
        var firstPt = BasePoint(field, "first");
        var ball = new List<BallSegment>
        {
            new() { Kind = BallSegmentKind.Pitch, T0 = ContactAt - PitchDuration, T1 = ContactAt, From = Mound, To = Home },
        };
        var moves = new List<FielderMove>();
        // 対決ビューの配置（fielders）から始め、接触までに前へ詰める（投手のフォロースルー・一塁手三塁手の前詰め。
        // 判定の到達レースと同じ位置・issue #2304／#2368）。接触より前に動かすので守備ビューへ入るときに位置が飛ばない。
        var charged = fielders.Select(f => f with { Location = BuntResolver.ChargedStart(f, c) }).ToList();
        for (var i = 0; i < fielders.Count; i++)
        {
            var to = new TimelinePoint(charged[i].Location.X, charged[i].Location.Z);
            if (Distance(new TimelinePoint(fielders[i].Location.X, fielders[i].Location.Z), to) < 0.05) continue;
            moves.Add(new FielderMove { Role = fielders[i].Position, T0 = 0.0, T1 = ContactAt, To = to, Task = FielderTask.Charge });
        }
        var runners = new List<RunnerLeg>();
        var judgements = new List<JudgementEvent>();
        var captions = new List<TimelineCaption> { new(ContactAt + 0.01, isSqueeze ? "スクイズ——バント！" : "バント——") };

        double resolvedAt;
        string resultText;
        var draw = new BuntDraw(ball, moves, runners, judgements, captions);

        if (result is BuntResult.PopOut or BuntResult.PopOutDoubledOff)
        {
            DrawBuntPopOut(draw, batter, result, preFirst, c, field, firstPt, charged);
            resolvedAt = draw.ResolvedAt; resultText = draw.ResultText;
        }
        else if (result == BuntResult.ForceOutAtSecond)
        {
            DrawBuntForceAtBase(draw, 2, preFirst, batter, forceFailed, isSqueeze, side, resolvedFielding, charged, c, fc, field);
            resolvedAt = draw.ResolvedAt; resultText = draw.ResultText;
        }
        else if (result == BuntResult.ForceOutAtThird)
        {
            DrawBuntForceAtBase(draw, 3, preSecond, batter, forceFailed, isSqueeze, side, resolvedFielding, charged, c, fc, field);
            resolvedAt = draw.ResolvedAt; resultText = draw.ResultText;
        }
        else if (result == BuntResult.ForceOutAtHome || homeThrow)
        {
            // 三塁走者の封殺（満塁の真のフォースのみ）: 一塁・二塁走者の封殺と同じ処理点・処理時刻
            // （物理レースの結果 resolvedFielding, issue #1092）＋送球経路の単一ソース（HomePlayResolver.ResolveThrowPath）を
            // 本塁向けに使う＝判定と絵を食い違わせない（design-18の「判定＝絵」原則と同型）。
            // homeThrow（issue #1841）は同じ処理点・送球経路で本塁へ投げるスクイズのタッチプレー（走者が三塁だけなら
            // フォースではない）で、アウト／セーフの両方をここで描く。
            var situation = resolvedFielding.Situation;
            var fieldPt = new TimelinePoint(situation.BallFieldedPoint.X, situation.BallFieldedPoint.Z);
            var fieldAt = ContactAt + situation.BallFieldedAtSeconds;
            var throwPath = HomePlayResolver.ResolveThrowPath(situation, new Core.Vector3D(0, 0, 0), c);
            var throwArrive = ContactAt + throwPath.ArriveAtSeconds;
            var throwRelease = ContactAt + throwPath.ReleaseAtSeconds; // 握り替えの後に投げる（issue #1089）
            // 捕手が自分で運んで踏むときは、送球の秒でなく、走って着ける秒で描く（遠めの打球で、捕手が毎秒10mを超えて走る絵になっていた）
            if (resolvedFielding.Fielder == FieldPosition.Catcher)
                throwArrive = Math.Max(throwArrive, fieldAt + Distance(fieldPt, Home) * Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.Trapezoid) / CatcherCarryTopMps);

            // 封殺の枝は犠打の構えの遅れで描く（従来どおり・issue #2198 で式の複製だけ畳んだ）。
            var battingTime = BuntResolver.BatterToFirstSeconds(batter, safety: false, side, c, fc);
            var batterArrive = ContactAt + battingTime;
            var r3ArriveRaw = preThird is null
                ? throwArrive
                : ContactAt + HomePlayResolver.RunnerTimeSeconds(
                    preThird, 3, 4, field, c, homeThrow ? c.SqueezeThirdRunnerStartDelaySeconds : c.BuntForceR3StartDelaySeconds);
            // セーフの際どさは判定が使った秒（走者の到達 vs 送球＋タッチ）の差で決める（盗塁の判定オーバーレイと同じ表示条件）。
            var homeSafe = (homeThrow && result != BuntResult.ForceOutAtHome) || forceFailed;
            var homeCloseCall = homeSafe && homeThrow && preThird is not null
                && Math.Abs(throwArrive + c.HomeTagSeconds - r3ArriveRaw) < c.CloseCallMarginSeconds;
            // 矛盾ガード（BuildDropThirdStrikeと同じ考え方）: 判定がアウトなら送球が先着する絵に（走者の出足を遅らせる）、
            // セーフなら走者が先着する絵にする（走者を速めず、送球の持ち替えを遅らせる＝受け手の取りこぼし）。
            double r3Arrive;
            if (homeSafe)
            {
                var late = Math.Max(0.0, r3ArriveRaw + BuntThrowGuardSeconds - throwArrive);
                throwArrive += late;
                throwRelease += late;
                r3Arrive = r3ArriveRaw;
            }
            else
            {
                r3Arrive = Math.Max(r3ArriveRaw, throwArrive + BuntThrowGuardSeconds);
            }

            ball.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = ContactAt, T1 = fieldAt, From = Home, To = fieldPt });
            moves.Add(BuntFieldLeg(resolvedFielding.Fielder, charged, fieldPt, fieldAt, c, fc));
            if (resolvedFielding.Fielder == FieldPosition.Catcher)
            {
                // 捕手が自分で処理したら本塁は自分で踏む（自分へは投げない）。捕った点から本塁へ運んで踏む。
                ball.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Carry, T0 = fieldAt, T1 = Math.Max(fieldAt, throwArrive),   // 体が動き出すのと同じ時刻から運ぶ
                    From = fieldPt, To = Home,
                    FromRole = FieldPosition.Catcher, ToRole = FieldPosition.Catcher, ToBase = "home",
                });
                if (Distance(fieldPt, Home) >= 0.5)
                {
                    moves.Add(new FielderMove
                    {
                        Role = FieldPosition.Catcher, T0 = fieldAt, T1 = Math.Max(fieldAt + 0.05, throwArrive),
                        To = Home, Task = FielderTask.CoverBase,
                    });
                }
            }
            else
            {
                ball.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Throw, T0 = throwRelease, T1 = throwArrive, From = fieldPt, To = Home,
                    FromRole = resolvedFielding.Fielder, ToRole = FieldPosition.Catcher, ToBase = "home",
                    // スクイズのタッチプレーは、判定が使った秒を渡す＝守備ビューが本塁のクロスプレーの芝居とカメラで見せる（issue #3537）。
                    // 満塁の封殺（踏むだけ）には渡さない
                    TagSeconds = homeThrow ? c.HomeTagSeconds : null,
                });
                moves.Add(new FielderMove
                {
                    Role = FieldPosition.Catcher, T0 = ContactAt, T1 = CoverArriveSeconds(charged, FieldPosition.Catcher, Home, throwArrive, ContactAt),
                    To = Home, Task = FielderTask.CoverBase,
                });
            }

            runners.Add(new RunnerLeg
            {
                Label = "打", T0 = ContactAt, T1 = batterArrive, From = Home, To = firstPt,
                OutAtEnd = false, Force = false, Runner = batter,
            });
            if (preThird is not null)
            {
                runners.Add(new RunnerLeg
                {
                    Label = "走3", T0 = ContactAt, T1 = r3Arrive, From = BasePoint(field, "third"), To = Home,
                    OutAtEnd = !homeSafe, Force = !homeThrow, CloseCall = homeSafe && homeCloseCall, Runner = preThird,
                });
            }
            if (homeThrow)
            {
                // タッチプレー（フォースではない）: アウトは走者が着いて触られた瞬間、セーフは走者が着いた瞬間。
                resolvedAt = r3Arrive;
                if (homeSafe)
                {
                    var safeText = result == BuntResult.InfieldHit ? "内野安打" : "野選";
                    resultText = safeText;
                    captions.Add(new TimelineCaption(resolvedAt, $"生還！ {safeText}"));
                    // セーフは際どいときだけ判定を出す（他の本塁の勝負と同じ表示条件, Issue #59）。
                    if (homeCloseCall)
                        judgements.Add(new JudgementEvent { Label = "走3", T = resolvedAt, Kind = JudgementKind.Safe, CloseCall = true });
                }
                else
                {
                    resultText = "本塁タッチアウト";
                    captions.Add(new TimelineCaption(resolvedAt, "タッチアウト！ 本塁で刺した"));
                    judgements.Add(new JudgementEvent { Label = "走3", T = resolvedAt, Kind = JudgementKind.Out });
                }
            }
            else if (forceFailed)
            {
                resolvedAt = Math.Max(throwArrive, r3Arrive);
                resultText = isSqueeze ? "内野安打" : "野選";
                captions.Add(new TimelineCaption(resolvedAt, "セーフ！ 本塁封殺ならず"));
            }
            else
            {
                resolvedAt = throwArrive;
                resultText = "本塁封殺";
                captions.Add(new TimelineCaption(resolvedAt, "封殺——本塁で刺した"));
                judgements.Add(new JudgementEvent { Label = "走3", T = resolvedAt, Kind = JudgementKind.Out });
            }
        }
        else
        {
            // 犠打成功/内野安打（issue #1092）: 判定層と同じ処理点・処理時刻（resolvedFielding）＋送球経路の
            // 単一ソース（HomePlayResolver.ResolveThrowPath）を使う＝封殺の各枝と同型（design-18の「判定＝絵」原則）。
            var situation = resolvedFielding.Situation;
            var fieldPt = new TimelinePoint(situation.BallFieldedPoint.X, situation.BallFieldedPoint.Z);
            var fieldAt = ContactAt + situation.BallFieldedAtSeconds;
            var throwPath = HomePlayResolver.ResolveThrowPath(situation, field.FirstBase, c);
            var (throwRelease, throwArrive) = WaitForCover(throwPath, resolvedFielding);

            var battingTime = BuntResolver.BatterToFirstSeconds(batter, safetyBunt, side, c, fc);
            var batterArriveRaw = ContactAt + battingTime;
            var safe = result is BuntResult.InfieldHit or BuntResult.FieldersChoice;
            // 矛盾ガード（他の封殺枝と同じ考え方): 確定済みの結果と食い違う到達順にしない。送球は物理レースの
            // 実値のまま（ここをずらすと「投げる前に捕っていない」絵になりうる）＝打者の駆け抜け側をずらす。
            // セーフは打者を速めず（人の脚を超える絵になる・issue #2570）、送球の持ち替えを遅らせて打者が先着する絵にする。
            double batterArrive;
            if (safe)
            {
                var late = Math.Max(0.0, batterArriveRaw + BuntThrowGuardSeconds - throwArrive);
                throwArrive += late;
                throwRelease += late;
                batterArrive = batterArriveRaw;
            }
            else
            {
                // 余裕があるときは、一塁へ踏み出してから投げる
                var easy = EasyThrowHoldSeconds(resolvedFielding.Fielder, throwArrive, batterArriveRaw);
                throwArrive += easy;
                throwRelease += easy;
                batterArrive = Math.Max(batterArriveRaw, throwArrive + BuntThrowGuardSeconds);
            }

            // 処理者が一塁手なら一塁は二塁手が入る（自分へ送球しない）。
            var firstCover = BuntResolver.CoverRole(resolvedFielding.Fielder, 1);
            var firstCoverPt = BaseCoverPoint(field, 1, situation.BallFieldedPoint);
            ball.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = ContactAt, T1 = fieldAt, From = Home, To = fieldPt });
            ball.Add(new BallSegment
            {
                Kind = BallSegmentKind.Throw, T0 = throwRelease, T1 = throwArrive, From = fieldPt, To = firstPt,
                FromRole = resolvedFielding.Fielder, ToRole = firstCover, ToBase = "first",
            });
            moves.Add(BuntFieldLeg(resolvedFielding.Fielder, charged, fieldPt, fieldAt, c, fc));
            moves.Add(new FielderMove
            {
                Role = firstCover, T0 = ContactAt, T1 = CoverArriveSeconds(charged, firstCover, firstCoverPt, throwArrive, ContactAt),
                To = firstCoverPt, Task = FielderTask.CoverBase,
            });

            runners.Add(new RunnerLeg
            {
                Label = "打", T0 = ContactAt, T1 = batterArrive, From = Home, To = firstPt,
                OutAtEnd = !safe, Force = true, Runner = batter,
            });
            // 一塁はフォース＝アウトは送球が着いた瞬間（封殺の各枝と同じ）。セーフは打者が先に着くので従来どおり送球の到達。
            resolvedAt = throwArrive;
            resultText = result switch
            {
                BuntResult.SacrificeSuccess => "犠打成功",
                BuntResult.FieldersChoice => "野選",
                _ => "内野安打",
            };
            captions.Add(new TimelineCaption(resolvedAt, safe
                ? (result == BuntResult.FieldersChoice ? "セーフ！ 野選" : "セーフ！ 内野安打")
                : "アウト——一塁で刺した"));
            // セーフは際どさ未評価のため判定オーバーレイは積まない（盗塁と同じ表示条件, Issue #59）。
            if (!safe) judgements.Add(new JudgementEvent { Label = "打", T = resolvedAt, Kind = JudgementKind.Out });
        }

        // 塁上の走者（バントは一・二塁のみ1つ進む・三塁は自重、スクイズは三塁が生還）。呼び出し元が
        // ApplyBunt 前後で控えた参照の食い違いで「動いたか」を判定する＝ここでは進塁規則を再実装しない。
        void AddAdvance(Player? pre, Player? post, int fromBase, int toBase, string label)
        {
            if (pre is null || ReferenceEquals(post, pre)) return;
            var from = BasePoint(field, BaseName(fromBase));
            var to = toBase >= 4 ? Home : BasePoint(field, BaseName(toBase));
            var t1 = ContactAt + HomePlayResolver.RunnerTimeSeconds(pre, fromBase, toBase, field, c);
            runners.Add(new RunnerLeg { Label = label, T0 = ContactAt, T1 = t1, From = from, To = to, OutAtEnd = false, Runner = pre });
            resolvedAt = Math.Max(resolvedAt, t1);
            if (toBase >= 4) captions.Add(new TimelineCaption(t1, "生還！"));
        }
        // 一塁走者の封殺（ForceOutAtSecond）・二塁走者の封殺（ForceOutAtThird）・三塁走者の封殺
        // （ForceOutAtHome）・小フライ併殺（PopOutDoubledOff）は上のブロックで個別に描画済み（アウト＝
        // AddAdvanceの「安全に進んだ」前提と食い違うため、二重描画を避けてここではスキップする）。フォースで
        // 安全に進む走者（例: ForceOutAtThirdでの旧一塁走者）は他の結果と同じく汎用のAddAdvanceで描く。
        if (wildForce)
        {
            draw.ResolvedAt = resolvedAt;
            DrawBuntWildForce(draw, batter, wildForceBase, preFirst, preSecond, preThird, c, field, firstPt);
            resolvedAt = draw.ResolvedAt; resultText = draw.ResultText;
        }
        else
        {
            if (result is not (BuntResult.ForceOutAtSecond or BuntResult.PopOutDoubledOff))
                AddAdvance(preFirst, postFirst, 1, 2, "走1");
            if (result != BuntResult.ForceOutAtThird) AddAdvance(preSecond, postSecond, 2, 3, "走2");
            if (result != BuntResult.ForceOutAtHome && !homeThrow) AddAdvance(preThird, postThird, 3, 4, "走3");
        }

        // 封殺の確定（送球の到達）は打者の一塁到達より早いので、尺は走者・球の最後まで覆う。
        var endAt = resolvedAt;
        foreach (var r in runners) endAt = Math.Max(endAt, r.T1);
        foreach (var b in ball) endAt = Math.Max(endAt, b.T1);
        return WithIdleRunners(new PlayTimeline
        {
            Duration = endAt + 1.0,
            Result = resultText,
            ResolvedAt = resolvedAt,
            FielderStarts = StartsOf(fielders),
            Ball = ball,
            Moves = moves,
            Runners = runners,
            Captions = captions,
            Judgements = judgements,
        }, new RunnersOnBase(preFirst, preSecond, preThird), field);
    }

    /// <summary><see cref="BuildBunt"/> の分割先が同じ絵の部品（球・動き・走者・判定・字幕）へ書き足すための入れ物。
    /// リストは本体と共有する。<see cref="ResolvedAt"/>・<see cref="ResultText"/> だけが分割先からの返り値。</summary>
    private sealed class BuntDraw
    {
        public BuntDraw(List<BallSegment> ball, List<FielderMove> moves, List<RunnerLeg> runners,
            List<JudgementEvent> judgements, List<TimelineCaption> captions)
        { Ball = ball; Moves = moves; Runners = runners; Judgements = judgements; Captions = captions; }

        public List<BallSegment> Ball { get; }
        public List<FielderMove> Moves { get; }
        public List<RunnerLeg> Runners { get; }
        public List<JudgementEvent> Judgements { get; }
        public List<TimelineCaption> Captions { get; }
        public double ResolvedAt { get; set; }
        public string ResultText { get; set; } = "";
    }

    /// <summary>バントの小フライ（<see cref="BuntResult.PopOut"/>／<see cref="BuntResult.PopOutDoubledOff"/>）の絵。<see cref="BuildBunt"/> の分割先。</summary>
    private static void DrawBuntPopOut(
        BuntDraw d, Player batter, BuntResult result, Player? preFirst, BaserunningCoefficients c,
        FieldGeometry field, TimelinePoint firstPt, IReadOnlyList<Fielder> charged)
    {
        var ball = d.Ball; var moves = d.Moves; var runners = d.Runners; var judgements = d.Judgements; var captions = d.Captions;
        double resolvedAt;
        string resultText;
        var popFielded = BuntResolver.PopFieldedPoint(c);
        var popPt = new TimelinePoint(popFielded.X, popFielded.Z);
        var catchAt = ContactAt + Math.Max(c.BuntPopHangSeconds, BuntPopDrawnHangSeconds);
        ball.Add(new BallSegment
        {
            Kind = BallSegmentKind.Flight, T0 = ContactAt, T1 = catchAt, From = Home, To = popPt,
            ApexHeightM = BuntPopApexM,
        });
        moves.Add(new FielderMove
        {
            Role = FieldPosition.Catcher, T0 = ContactAt + BuntPopCatcherReactionSeconds, T1 = catchAt, To = popPt, Task = FielderTask.FieldBall,
        });
        resolvedAt = catchAt;
        resultText = "小フライ";
        captions.Add(new TimelineCaption(catchAt, "小フライ——バントアウト"));
        judgements.Add(new JudgementEvent { Label = "打", T = catchAt, Kind = JudgementKind.Out });
        // 打者は小フライを打った直後に一塁方向へ数歩走る（捕球でアウトと知って止まる）。人の脚力を超えない距離まで。
        {
            var batterSpeed = batter.ToFielder(c.AbilityEffect).SprintSpeedMps;
            var runM = Math.Min(batterSpeed * (catchAt - ContactAt) * 0.9, Distance(Home, firstPt) * 0.5);
            var f = runM / Math.Max(1e-6, Distance(Home, firstPt));
            runners.Add(new RunnerLeg
            {
                Label = "打", T0 = ContactAt, T1 = catchAt, From = Home,
                To = new TimelinePoint(Home.X + (firstPt.X - Home.X) * f, Home.Z + (firstPt.Z - Home.Z) * f),
                OutAtEnd = false, Runner = batter,
            });
        }

        if (result == BuntResult.PopOutDoubledOff && preFirst is not null)
        {
            // ライナー併殺（design-09「小フライ併殺」）: 判定層と同じ捕球点・滞空秒（BuntResolver.PopFieldedPoint/
            // BaserunningCoefficients.BuntPopHangSeconds）＋DoubledOffResolverの秒をそのまま使う
            // （判定＝絵。design-18原則と同型）。
            var catchToFirstM = (field.FirstBase - popFielded).Length;
            var throwArrive = catchAt + DoubledOffResolver.DefenseReturnSeconds(
                catchToFirstM, c.BuntFielderThrowSpeedMps, c, (int)c.BuntFielderFieldingLevel);
            // 飛翔は距離÷送球速度だけ（issue #1089: 握り替え・タッチの秒まで飛ばすと山なりになる）。
            // 到達時刻＝判定の秒は不変で、握り替えの間は捕った手に持つ。
            var throwFlight = catchToFirstM / c.BuntFielderThrowSpeedMps;
            ball.Add(new BallSegment
            {
                Kind = BallSegmentKind.Throw, T0 = throwArrive - throwFlight, T1 = throwArrive, From = popPt, To = firstPt,
                FromRole = FieldPosition.Catcher, ToRole = FieldPosition.FirstBase, ToBase = "first",
            });
            moves.Add(new FielderMove
            {
                Role = FieldPosition.FirstBase, T0 = ContactAt, T1 = CoverArriveSeconds(charged, FieldPosition.FirstBase, firstPt, throwArrive, ContactAt),
                To = firstPt, Task = FielderTask.CoverBase,
            });
            // 一塁走者は打った瞬間に二塁へ走り出し、捕球で飛び出しに気づいて戻る（戻り切れず憤死）。
            // 出た距離は「落下までに走れる距離」と「戻りに使える秒で戻れる距離」の小さいほう＝どちらの脚も人の脚力以内。
            var runnerSpeed = preFirst.ToFielder(c.AbilityEffect).SprintSpeedMps;
            var outM = Math.Min(
                runnerSpeed * (catchAt - ContactAt) * 0.9,
                runnerSpeed * (throwArrive - catchAt) * 0.9);
            if (outM >= 0.5)
            {
                var offPt = LeadPoint(field, 1, outM);
                runners.Add(new RunnerLeg
                {
                    Label = "走1", T0 = ContactAt, T1 = catchAt, From = firstPt, To = offPt,
                    OutAtEnd = false, Force = false, Runner = preFirst,
                });
                runners.Add(new RunnerLeg
                {
                    Label = "走1", T0 = catchAt, T1 = throwArrive, From = offPt, To = firstPt,
                    OutAtEnd = true, Force = false, Runner = preFirst, Returning = true,
                });
            }
            else
            {
                runners.Add(new RunnerLeg
                {
                    Label = "走1", T0 = catchAt, T1 = throwArrive, From = firstPt, To = firstPt,
                    OutAtEnd = true, Force = false, Runner = preFirst,
                });
            }
            resolvedAt = Math.Max(resolvedAt, throwArrive);
            resultText = "小フライ併殺";
            captions.Add(new TimelineCaption(throwArrive, "併殺——一塁で戻れず"));
            judgements.Add(new JudgementEvent { Label = "走1", T = throwArrive, Kind = JudgementKind.Out });
        }
        d.ResolvedAt = resolvedAt;
        d.ResultText = resultText;
    }

    /// <summary>
    /// バントの封殺1本（二塁＝一塁走者／三塁＝二塁走者）の絵。判定層と同じ処理点・処理時刻（物理レースの結果 <paramref name="resolvedFielding"/>,
    /// issue #1092）＋送球経路の単一ソース（<see cref="HomePlayResolver.ResolveThrowPath"/>）を使う＝判定と絵を食い違わせない
    /// （design-18 の「判定＝絵」原則と同型）。<see cref="BuildBunt"/> の分割先。二塁封殺と三塁封殺はここ1か所（#3018）。
    /// </summary>
    /// <param name="toBase">封殺する塁（2＝一塁走者を二塁で／3＝二塁走者を三塁で）。</param>
    /// <param name="runnerPre">封殺される走者（無ければ null）。</param>
    /// <param name="forceFailed">封殺を狙って失敗（セーフ）の絵（issue #2570）。</param>
    private static void DrawBuntForceAtBase(
        BuntDraw d, int toBase, Player? runnerPre, Player batter, bool forceFailed, bool isSqueeze, Handedness side,
        BuntResolver.BuntFielding resolvedFielding, IReadOnlyList<Fielder> charged, BaserunningCoefficients c,
        FieldingCoefficients fc, FieldGeometry field)
    {
        var ball = d.Ball; var moves = d.Moves; var runners = d.Runners; var judgements = d.Judgements; var captions = d.Captions;
        var fromBase = toBase - 1;
        var label = "走" + fromBase;
        var baseName = BaseName(toBase);
        var baseKanji = toBase == 2 ? "二塁" : "三塁";
        var baseVec = toBase == 2 ? field.SecondBase : field.ThirdBase;
        var startDelay = toBase == 2 ? c.BuntForceR1StartDelaySeconds : c.BuntForceR2StartDelaySeconds;
        var firstPt = BasePoint(field, "first");
        double resolvedAt;
        string resultText;
        // 一塁走者の封殺（issue bunt-no-take-on-ball-pitches）: 判定層と同じ処理点・処理時刻
        // （物理レースの結果 resolvedFielding, issue #1092）＋送球経路の単一ソース（HomePlayResolver.ResolveThrowPath）を
        // 使う＝判定と絵を食い違わせない（design-18の「判定＝絵」原則と同型）。
        var situation = resolvedFielding.Situation;
        var fieldPt = new TimelinePoint(situation.BallFieldedPoint.X, situation.BallFieldedPoint.Z);
        var basePt = BasePoint(field, baseName);
        var fieldAt = ContactAt + situation.BallFieldedAtSeconds;
        var throwPath = HomePlayResolver.ResolveThrowPath(situation, baseVec, c);
        // 送球は握り替え（ReleaseAtSeconds）の後に投げ始める（issue #1089: 処理の瞬間から投げると握り替えの秒まで
        // 飛翔に入り山なりになる）。到達時刻＝判定の秒は不変。
        var (throwRelease, throwArrive) = WaitForCover(throwPath, resolvedFielding);

        // 封殺の枝は犠打の構えの遅れで描く（従来どおり・issue #2198 で式の複製だけ畳んだ）。
        var battingTime = BuntResolver.BatterToFirstSeconds(batter, safety: false, side, c, fc);
        var batterArrive = ContactAt + battingTime;
        var rArriveRaw = runnerPre is null
            ? throwArrive
            : ContactAt + HomePlayResolver.RunnerTimeSeconds(runnerPre, fromBase, toBase, field, c, startDelay);
        // 矛盾ガード（BuildDropThirdStrikeと同じ考え方）: 判定はアウトなので送球が先着する絵にする。
        double rArrive;
        if (forceFailed)
        {
            // セーフ: 走者を速めず、送球の持ち替えを遅らせて走者が先着する絵にする（本塁スクイズの homeSafe と同じ作り）。
            var late = Math.Max(0.0, rArriveRaw + BuntThrowGuardSeconds - throwArrive);
            throwArrive += late; throwRelease += late;
            rArrive = rArriveRaw;
        }
        else rArrive = Math.Max(rArriveRaw, throwArrive + BuntThrowGuardSeconds);

        // 処理者が二塁手なら二塁は遊撃手が入る（自分へ送球しない）。
        var cover = BuntResolver.CoverRole(resolvedFielding.Fielder, toBase);
        ball.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = ContactAt, T1 = fieldAt, From = Home, To = fieldPt });
        ball.Add(new BallSegment
        {
            Kind = BallSegmentKind.Throw, T0 = throwRelease, T1 = throwArrive, From = fieldPt, To = basePt,
            FromRole = resolvedFielding.Fielder, ToRole = cover, ToBase = baseName,
        });
        moves.Add(BuntFieldLeg(resolvedFielding.Fielder, charged, fieldPt, fieldAt, c, fc));
        moves.Add(new FielderMove
        {
            Role = cover, T0 = ContactAt, T1 = CoverArriveSeconds(charged, cover, basePt, throwArrive, ContactAt),
            To = basePt, Task = FielderTask.CoverBase,
        });

        runners.Add(new RunnerLeg
        {
            Label = "打", T0 = ContactAt, T1 = batterArrive, From = Home, To = firstPt,
            OutAtEnd = false, Force = false, Runner = batter,
        });
        if (runnerPre is not null)
        {
            runners.Add(new RunnerLeg
            {
                Label = label, T0 = ContactAt, T1 = rArrive, From = BasePoint(field, BaseName(fromBase)), To = basePt,
                OutAtEnd = !forceFailed, Force = true, Runner = runnerPre,
            });
        }
        // 封殺は送球の到達で成立する（打者の一塁到達まで待たない）。打者がセーフで生きる結果テキストは
        // PlaybackDisplaySync.ResultShowTime が打者の到達まで待つ。
        resolvedAt = throwArrive;
        if (forceFailed)
        {
            resolvedAt = Math.Max(resolvedAt, rArrive);
            resultText = isSqueeze ? "内野安打" : "野選";
            captions.Add(new TimelineCaption(resolvedAt, $"セーフ！ {baseKanji}封殺ならず"));
        }
        else
        {
            resultText = $"{baseKanji}封殺";
            captions.Add(new TimelineCaption(resolvedAt, $"封殺——{baseKanji}で刺した"));
            judgements.Add(new JudgementEvent { Label = label, T = resolvedAt, Kind = JudgementKind.Out });
        }
        d.ResolvedAt = resolvedAt;
        d.ResultText = resultText;
    }

    /// <summary>封殺の送球が抜けた（issue #2327 A4）ときの描き替え。送球までは封殺と同じ絵で組んだ後に呼ぶ。<see cref="BuildBunt"/> の分割先。
    /// 入口の <see cref="BuntDraw.ResolvedAt"/>（送球の到達）から読み、結果の文言と尺を返す。</summary>
    private static void DrawBuntWildForce(
        BuntDraw d, Player batter, int wildForceBase, Player? preFirst, Player? preSecond, Player? preThird,
        BaserunningCoefficients c, FieldGeometry field, TimelinePoint firstPt)
    {
        var ball = d.Ball; var runners = d.Runners; var judgements = d.Judgements; var captions = d.Captions;
        var resolvedAt = d.ResolvedAt;
        string resultText;
        // 抜けた送球（issue #2327 A4）: 封殺の「アウト」を外し、走者は2つ（三塁より先は本塁まで）、打者は球が抜けたのを見て二塁へ。
        var targetLabel = wildForceBase switch { 2 => "走1", 3 => "走2", _ => "走3" };
        runners.RemoveAll(l => l.Label == targetLabel);
        judgements.RemoveAll(j => j.Label == targetLabel && j.Kind == JudgementKind.Out);
        captions.RemoveAll(cp => cp.Text.StartsWith("封殺", StringComparison.Ordinal));
        var passAt = resolvedAt;
        captions.Add(new TimelineCaption(passAt, "悪送球！"));
        resultText = "犠打（失策）";
        // 2つ進む走者は塁ごとにレッグを分ける（issue #2359）。1本の直線だと、一塁→三塁がマウンドの上を、
        // 二塁→本塁が投手板の上を横切る（レッグは From→To の直線補間）。中間の塁へはフォースで走り込み、
        // 球が抜けたのを見てから次の塁へ向かう（抜けた球より先に中間の塁を離れない）。
        void AddWildAdvance(Player? pre, int fromBase, string label, double delay)
        {
            if (pre is null) return;
            var toBase = Math.Min(4, fromBase + 2);
            var legFrom = BasePoint(field, BaseName(fromBase));
            var legT0 = ContactAt;
            var prevRun = 0.0;   // 1本目は接触からの絶対時刻・2本目以降は前の塁からの差分
            for (var b = fromBase + 1; b <= toBase; b++)
            {
                var legTo = b >= 4 ? Home : BasePoint(field, BaseName(b));
                var run = HomePlayResolver.RunnerTimeSeconds(pre, fromBase, b, field, c, delay);
                var legT1 = b == fromBase + 1 ? ContactAt + run : legT0 + Math.Max(0.0, run - prevRun);
                runners.Add(new RunnerLeg { Label = label, T0 = legT0, T1 = legT1, From = legFrom, To = legTo, OutAtEnd = false, Runner = pre });
                resolvedAt = Math.Max(resolvedAt, legT1);
                if (b >= 4) captions.Add(new TimelineCaption(legT1, "生還！"));
                if (b == toBase) break;
                // 中間の塁: 球が抜けるまで塁上で待つ（待つ間は同じ点に立つレッグ＝打者の一塁と同じ形）
                var go = Math.Max(legT1, passAt);
                if (go > legT1 + 1e-6)
                    runners.Add(new RunnerLeg { Label = label, T0 = legT1, T1 = go, From = legTo, To = legTo, OutAtEnd = false, Runner = pre });
                legFrom = legTo;
                legT0 = go;
                prevRun = run;
            }
        }
        AddWildAdvance(preFirst, 1, "走1", c.BuntForceR1StartDelaySeconds);
        AddWildAdvance(preSecond, 2, "走2", c.BuntForceR2StartDelaySeconds);
        AddWildAdvance(preThird, 3, "走3", c.BuntForceR3StartDelaySeconds);
        var batterAtFirst = runners.Where(l => l.Label == "打").Select(l => l.T1).DefaultIfEmpty(passAt).Max();
        var batterGo = Math.Max(batterAtFirst, passAt + 0.4);
        var secondPt2 = BasePoint(field, "second");
        if (batterGo > batterAtFirst + 1e-6)
            runners.Add(new RunnerLeg { Label = "打", T0 = batterAtFirst, T1 = batterGo, From = firstPt, To = firstPt, Runner = batter });
        var batterSpeed = batter.ToFielder(c.AbilityEffect).SprintSpeedMps;
        var batterAtSecond = batterGo + Distance(firstPt, secondPt2) / Math.Max(1e-6, batterSpeed);
        runners.Add(new RunnerLeg { Label = "打", T0 = batterGo, T1 = batterAtSecond, From = firstPt, To = secondPt2, Runner = batter });
        resolvedAt = Math.Max(resolvedAt, batterAtSecond);
        d.ResolvedAt = resolvedAt;
        d.ResultText = resultText;
    }

    /// <summary>
    /// 併殺の送球を描き替える関数の共通の前処理: 既存の「野手→一塁」の送球を1本だけ除いた球の並びを返す。
    /// 一塁手が処理した打球は一塁への送球ではなく保持運び（Carry）で描かれるので、それも1本目として拾う
    /// （拾わないと二塁封殺・野選が「一塁へ運んで終わり・二塁へは誰も投げない」絵になる）。
    /// 除く送球が無ければ差し替え不能＝false（呼び出し元は元のタイムラインを返す）。
    /// </summary>
    private static bool TryRemoveFirstThrow(PlayTimeline timeline, FieldingPlay play, out List<BallSegment> ball)
    {
        BallSegment? existingThrow = null;
        ball = new List<BallSegment>(timeline.Ball.Count + 1);
        foreach (var seg in timeline.Ball)
        {
            var isFirstCarry = seg.Kind == BallSegmentKind.Carry && seg.ToBase == "first"
                && play.FielderRole == FieldPosition.FirstBase;
            if ((seg.Kind == BallSegmentKind.Throw || isFirstCarry) && existingThrow is null)
            {
                existingThrow = seg;
                continue;
            }
            ball.Add(seg);
        }
        return existingThrow is not null;
    }

    /// <summary>
    /// 対象の塁（<paramref name="target"/> の近く）へ向かう走者の判定時刻を、実際に描いた送球の到達 <paramref name="arriveAt"/> へ差し替える。
    /// 最初に当てはまる走者のレッグ1本だけを見る（レッグそのものは弄らない）。
    /// </summary>
    /// <param name="outAtEnd">対象にするレッグの <see cref="RunnerLeg.OutAtEnd"/>（アウトなら true・セーフなら false）。</param>
    /// <param name="outJudgementOnly">true＝アウトの判定だけを差し替える（セーフの判定は残す）。</param>
    private static IReadOnlyList<JudgementEvent> RetimeRunnerJudgement(
        IReadOnlyList<RunnerLeg> runners, IReadOnlyList<JudgementEvent> judgements, TimelinePoint target, double arriveAt,
        bool outAtEnd, bool outJudgementOnly)
    {
        foreach (var leg in runners)
        {
            if (leg.Label == "打" || Distance(leg.To, target) >= 0.5) continue;
            if (leg.OutAtEnd != outAtEnd) continue;

            var updated = new List<JudgementEvent>(judgements.Count);
            foreach (var j in judgements)
            {
                updated.Add(
                    j.Label == leg.Label && (!outJudgementOnly || j.Kind == JudgementKind.Out) && Math.Abs(j.T - leg.T1) < 1e-9
                        ? j with { T = arriveAt }
                        : j);
            }
            return updated;
        }
        return judgements;
    }

    /// <summary>
    /// フォースのアウト（<see cref="RunnerLeg.Force"/>）の判定時刻を、その塁へ実際に着く送球・運びの到達 <paramref name="arriveAt"/> へ差し替える
    /// （issue #2623。ほかの封殺と同じ＝球が踏んだ瞬間に「アウト」）。レッグそのものは縮めない。タッチのアウトは触らない。
    /// 判定が到達より早ければそのまま（遅らせない）。表示専用。
    /// </summary>
    private static IReadOnlyList<JudgementEvent> RetimeForceOutToThrowArrive(
        IReadOnlyList<RunnerLeg> runners, IReadOnlyList<JudgementEvent> judgements, TimelinePoint target, double arriveAt)
    {
        foreach (var leg in runners)
        {
            if (leg.Label == "打" || !leg.Force || !leg.OutAtEnd || Distance(leg.To, target) >= 0.5) continue;
            var updated = new List<JudgementEvent>(judgements.Count);
            foreach (var j in judgements)
                updated.Add(j.Label == leg.Label && j.Kind == JudgementKind.Out && Math.Abs(j.T - leg.T1) < 1e-9 && arriveAt < j.T
                    ? j with { T = arriveAt } : j);
            judgements = updated;
        }
        return judgements;
    }

    /// <summary>打者のアウト判定の時刻を、描いた一塁の到達 <paramref name="firstArrive"/> へ差し替える（描かれない直接送球の到達ではなく）。</summary>
    private static IReadOnlyList<JudgementEvent> RetimeBatterOut(IReadOnlyList<JudgementEvent> judgements, double firstArrive)
    {
        var updated = new List<JudgementEvent>(judgements.Count);
        foreach (var j in judgements)
            updated.Add(j.Label == "打" && j.Kind == JudgementKind.Out ? j with { T = firstArrive } : j);
        return updated;
    }

    /// <summary>
    /// バントの送球の、手を離れる時刻と塁へ着く時刻[s]。塁へ入る野手（<see cref="BuntResolver.BuntFielding.CoverAtSeconds"/>）が
    /// 球より遅いときは、そのぶん投げるのを待つ＝球の速さは変えず、野手が着く瞬間に球も着く（判定の秒と同じ・issue #3539）。
    /// </summary>
    private static (double Release, double Arrive) WaitForCover(HomePlayResolver.ThrowPath path, BuntResolver.BuntFielding fielding)
    {
        var wait = Math.Max(0.0, fielding.CoverAtSeconds - path.ArriveAtSeconds);
        return (ContactAt + path.ReleaseAtSeconds + wait, ContactAt + path.ArriveAtSeconds + wait);
    }

    /// <summary>
    /// ベースカバーの野手が塁へ着く時刻[s]（表示専用）。送球の少し前に着くのが理想だが、<paramref name="fielders"/>（走り出す時点の位置）から
    /// <paramref name="startAt"/> に走り出して人の脚力で
    /// 走れない近さなら遅らせる（球だけ先に着く絵のほうが、野手が秒速20mで走る絵よりまし）。
    /// </summary>
    private static double CoverArriveSeconds(
        IReadOnlyList<Fielder> fielders, FieldPosition role, TimelinePoint to, double throwArrive, double startAt = 0.0)
    {
        var ideal = Math.Max(startAt + 0.1, Math.Max(0.3, throwArrive - 0.15));
        var f = Find(fielders, role);
        if (f is null) return ideal;
        return Math.Max(ideal, startAt + CoverRunSeconds(f.Location, to, f.Attributes.SprintSpeedMps));
    }

    /// <summary>弾いた球を拾い直してアウトにする絵で、球がこぼれる距離の上限[m]（足元。表示専用・issue #3641）。</summary>
    private const double FumbleAtFeetM = 0.8;

    /// <summary>失策球を拾ってすぐ投げる間[s]（表示専用の演出値）。アウトに間に合わせる送球と、「まだ走っている走者がいるか」を見る時刻に使う。</summary>
    private const double ErrorReturnTransferSeconds = 0.25;

    /// <summary>失策球を拾って、急がずに返す間[s]（表示専用）。判定の握り替え（<see cref="FieldingCoefficients.ThrowTransferSeconds"/>）と同じ。
    /// 0.25秒だと、投げる動き（球が離れるまで0.76秒・速回しでも0.48秒）が間に合わず、拾った瞬間に球が飛び出した（issue #3641）。</summary>
    private const double ErrorReturnHandlingSeconds = 0.70;

    /// <summary>失策球を投手へ返してよい「マウンドに居る」とみなす半径[m]（マウンド接地半径 2.74m と同程度）。</summary>
    private const double ErrorReturnPitcherOnMoundM = 3.0;

    /// <summary>
    /// 時刻 <paramref name="t"/> にその役の野手が居る点（表示専用の写し）。開始位置
    /// （<see cref="PlayTimeline.FielderStarts"/>）から野手レッグを時刻順に辿り、走行中なら線形補間する
    /// ＝再生層 <c>PlaybackEvaluator.FielderAt</c> と同じ読み方。開始位置が無ければ標準守備位置。
    /// 判定には使わない（返球先の選択＝絵の都合にだけ使う）。
    /// </summary>
    private static TimelinePoint FielderPositionAt(PlayTimeline timeline, FieldPosition role, double t)
    {
        var pos = timeline.FielderStarts is { } starts && starts.TryGetValue(role, out var s0)
            ? s0 : StandardStarts()[role];
        // その役のレッグを開始時刻順に辿る（積み順は保証されていないので並べ替える）
        var legs = new List<FielderMove>();
        foreach (var m in timeline.Moves) if (m.Role == role) legs.Add(m);
        legs.Sort((a, b) => a.T0.CompareTo(b.T0));
        FielderMove? current = null;   // t の時点で走行中、または直近に終えたレッグ
        foreach (var m in legs)
        {
            if (m.T0 > t) break;
            if (current is not null) pos = current.To;   // 前のレッグの行き先が次のレッグの出発点
            current = m;
        }
        if (current is null) return pos;
        if (t >= current.T1 || current.T1 <= current.T0) return current.To;
        var u = (t - current.T0) / (current.T1 - current.T0);
        return new TimelinePoint(pos.X + (current.To.X - pos.X) * u, pos.Z + (current.To.Z - pos.Z) * u);
    }

    /// <summary>
    /// 時刻 <paramref name="t"/> にまだ塁へ向かって走っている走者のうち、いちばん先の塁へ向かう走者の
    /// 行き先の塁と到達時刻（issue #809）。走者レッグの写しから引くだけ（表示専用）。
    /// 塁で終わらないレッグ（一塁の駆け抜け）・その場の待機レッグ・アウトで終わるレッグは数えない。
    /// </summary>
    private static (string BaseName, double ArriveAt)? LeadRunningTarget(PlayTimeline timeline, FieldGeometry field, double t)
    {
        string[] names = { "first", "second", "third", "home" };
        (string BaseName, double ArriveAt)? best = null;
        var bestRank = -1;
        foreach (var leg in timeline.Runners)
        {
            if (leg.T1 <= t) continue;   // もう着いている（この後に走り出すレッグは「まだ走る」に数える）
            if (leg.OutAtEnd || Distance(leg.From, leg.To) < 0.5) continue;
            for (var i = 0; i < names.Length; i++)
            {
                if (Distance(leg.To, BasePoint(field, names[i])) > 0.5) continue;
                if (i > bestRank || (i == bestRank && best is { } b && leg.T1 > b.ArriveAt))
                {
                    bestRank = i;
                    best = (names[i], leg.T1);
                }
                break;
            }
        }
        return best;
    }

    /// <summary>全走者が止まる時刻（走者レッグの終端の最大。一塁の駆け抜けも含む）。表示専用。</summary>
    private static double AllRunnersStoppedAt(PlayTimeline timeline)
    {
        var last = 0.0;
        foreach (var leg in timeline.Runners) if (leg.T1 > last) last = leg.T1;
        return last;
    }

    /// <summary>
    /// 失策でこぼれた球を拾った野手が内野へ投げ返す（issue #629 ③）。表示専用・乱数不使用。
    ///
    /// <para>これが無いと、拾った野手は球を持ったまま<b>棒立ち</b>で、走者が本塁まで走り抜けるのを
    /// 眺めている絵になる（issue #629 の症状）。投げ先は球の位置で決める＝外野で拾ったら二塁へ
    /// 投げ返し、内野で拾ったら投手へ返して間合いを切る。走者を刺しにいく送球ではないので
    /// 判定には一切関与しない（<see cref="GuardAgainstVerdict"/> も通さない）。</para>
    ///
    /// <para><b>投手へ返すのは、投げる時刻に投手がマウンドに居るときだけ</b>。走者ありの内野ゴロでは陣形表が
    /// 投手を本塁バックアップへ走らせる（<see cref="DefensiveFormation"/>）ので、失策球を拾って投げる頃
    /// （お手玉で約3.8秒・悪送球で約6秒）の投手は本塁後方〜戻りの途中に居て、マウンドへ投げると誰も
    /// 居ない所へ球が飛ぶ（実測: 遊撃お手玉で投手は 20m、三塁悪送球で 16m 離れていた。2026-08-15
    /// 監督報告「なぜか投手にボールを送る」）。投手が居なければ二塁ベース（実際に塁カバーへ入っている
    /// 野手）へ返す＝外野で拾った場合と同じ扱い。位置は野手レッグの写しから引くだけで新たな判定はしない。</para>
    ///
    /// <para>本塁クロスプレーを描いた打席では呼ばない（<c>AppendBackHomeThrows</c> と二重に投げる）。
    /// 判断は「本塁へ投げるか」を知っている GameEngine 側に置く。</para>
    ///
    /// <para><paramref name="outAtOtherBaseName"/>: 同じ打球で本塁以外（三塁等）に憤死した走者がいるなら、
    /// 実際の送球はそちら（<see cref="BaserunningModel"/> は1プレー1送球＝outThrowUsed）へ行っている
    /// （issue outfield-hit-home-safe-and-third-out-throw-missing の続報）。この塁が渡された場合は、
    /// 下の「二塁/投手への棒立ち防止の汎用返球」より<b>優先</b>してそちらへ描く。実際にアウトを取った
    /// 送球なので、汎用返球にある早期return（投手のお手玉・距離ゼロ・自分から自分へ等）は一切通さず
    /// 必ず描く（<see cref="GuardAgainstVerdict"/> で憤死走者の到達に間に合う秒へ合わせる）。</para>
    /// </summary>
    public static PlayTimeline AppendErrorReturnThrow(
        PlayTimeline timeline, FieldingPlay play, FieldGeometry field,
        string? outAtOtherBaseName = null, double outAtOtherBaseArriveAnchor = 0.0)
    {
        if (timeline.ErrorPickupAt is not { } pickAt
            || timeline.ErrorPickupPoint is not { } from
            || timeline.ErrorPickupRole is not { } fromRole) return timeline;

        var t0 = pickAt + ErrorReturnTransferSeconds;

        if (outAtOtherBaseName is not null)
        {
            var outTo = BasePoint(field, outAtOtherBaseName);
            var outToRole = CoverRoleAt(timeline, outTo, DefaultBaseGuard(outAtOtherBaseName));
            var outPhysicalArrive = t0 + LegSeconds(Distance(from, outTo), ThrowSpeedOf(play));
            // 最速は「拾ってから物理どおりに飛ばした到達」（issue #903: t0 を渡すと飛翔0秒＝球が瞬間移動していた）。
            // それでも刺された走者より遅れて着く分は、呼び出し側が AlignTaggedRunnerToThrow で走者を送球へ揃える。
            var outArrive = GuardAgainstVerdict(outPhysicalArrive, outPhysicalArrive, outAtOtherBaseArriveAnchor, runnerOut: true);
            // 拾った野手が既にその塁の持ち主自身（三塁付近で拾い直してそのままタッチ等）なら送球でなく
            // 保持運び（Carry）で描く。それ以外は距離やお手玉の投手であっても必ず送球を描く。
            var outKind = outToRole == fromRole ? BallSegmentKind.Carry : BallSegmentKind.Throw;
            var outBall = new List<BallSegment>(timeline.Ball)
            {
                new()
                {
                    Kind = outKind, T0 = t0, T1 = outArrive, From = from, To = outTo,
                    FromRole = fromRole, ToRole = outToRole, ToBase = outAtOtherBaseName,
                },
            };
            // 三塁で刺す送球も、受ける野手が三塁へ入る（#3002-1）。
            var outMoves = outKind == BallSegmentKind.Throw && outAtOtherBaseName == "third"
                ? WithThirdCoverLeg(timeline, outToRole, outTo, outArrive) : timeline.Moves;
            return timeline with { Ball = outBall, Moves = outMoves, Duration = Math.Max(timeline.Duration, outArrive + 0.6) };
        }

        // 拾った時点でまだ走っている走者がいる（issue #809）: まず先頭走者が向かう塁へ投げて刺しにいく
        // （セーフの走者なので GuardAgainstVerdict で走者の到達より少し後に着く＝判定と矛盾させない）。
        // 投手へ返すのはプレーが止まってから＝受け手が持ち直して、全走者が止まった後に返す。
        if (LeadRunningTarget(timeline, field, t0) is { } lead)
        {
            // 拾い直せず確定した捕球ミス（issue #1733）: 判定は「拾い直し＋握り替え・もたつき＋飛翔」でも一塁に間に合わないと
            // 決めている。投げ始めを拾った直後（0.25秒）にすると、判定が間に合わないと言った一塁へ投げれば間に合う絵になる。
            // 判定が払った手間と同じだけ構えてから投げる＝先の塁も、一塁へ投げたら遅いのと同じ時計で描く。
            var leadT0 = pickAt + (play.ErrorKind == FieldingErrorKind.Catch && play.CatchErrorHandlingSeconds is { } handling
                ? Math.Max(ErrorReturnTransferSeconds, handling) : ErrorReturnHandlingSeconds);
            var leadTo = BasePoint(field, lead.BaseName);
            var leadRole = CoverRoleAt(timeline, leadTo, DefaultBaseGuard(lead.BaseName));
            var ballLead = new List<BallSegment>(timeline.Ball);
            IReadOnlyList<FielderMove>? coverMoves = null;
            var holder = fromRole;
            var holderAt = from;
            var heldFrom = leadT0;
            if (leadRole != fromRole && Distance(from, leadTo) >= 5.0)
            {
                var flightSeconds = LegSeconds(Distance(from, leadTo), ThrowSpeedOf(play));
                var physical = leadT0 + flightSeconds;
                var arrive = GuardAgainstVerdict(physical, physical, lead.ArriveAt, runnerOut: false);
                // 走者より先に着いて見えないための遅れは<b>投げ始め</b>で取る（拾った野手は球を持って構える）。
                // T0 を据え置いて T1 だけ遅らせると、遅れた分まで飛ぶ時間になり山なりの高さ（g·T²/8）が跳ね上がる（issue #1748）。
                ballLead.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Throw, T0 = arrive - flightSeconds, T1 = arrive, From = from, To = leadTo,
                    FromRole = fromRole, ToRole = leadRole, ToBase = lead.BaseName,
                });
                holder = leadRole;
                holderAt = leadTo;
                heldFrom = arrive;
                // 三塁へ投げるなら、受ける野手が三塁へ入る（陣形が三塁カバーを積んでいない失策のプレーで、
                // 三塁手が定位置に立ったまま球だけが三塁へ飛ぶ絵を避ける・#3002-1）。既にカバーがあれば急ぎ度だけ引き直す。
                if (lead.BaseName == "third") coverMoves = WithThirdCoverLeg(timeline, leadRole, leadTo, arrive);
            }
            var end = heldFrom;
            // プレーが止まってから投手へ返す（受け手が持ち直す間を置く）。投手がマウンドに居ないなら返さない
            var backT0 = Math.Max(heldFrom + ErrorReturnHandlingSeconds, AllRunnersStoppedAt(timeline) + ErrorReturnTransferSeconds);
            var pitcherHome = Distance(FielderPositionAt(timeline, FieldPosition.Pitcher, backT0), Mound) < ErrorReturnPitcherOnMoundM;
            if (pitcherHome && holder != FieldPosition.Pitcher && Distance(holderAt, Mound) >= 5.0)
            {
                var backT1 = backT0 + LegSeconds(Distance(holderAt, Mound), ThrowSpeedOf(play));
                ballLead.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Throw, T0 = backT0, T1 = backT1, From = holderAt, To = Mound,
                    FromRole = holder, ToRole = FieldPosition.Pitcher,
                });
                end = backT1;
            }
            if (ballLead.Count == timeline.Ball.Count) return timeline;
            return timeline with
            {
                Ball = ballLead, Moves = coverMoves ?? timeline.Moves, Duration = Math.Max(timeline.Duration, end + 0.6),
            };
        }

        // 投手のお手玉＝拾った本人が投手。自分から自分へは投げないし、他所へ投げる理由も無い＝そのまま持っている。
        if (fromRole == FieldPosition.Pitcher) return timeline;
        t0 = pickAt + ErrorReturnHandlingSeconds;   // 誰も走っていない＝急がずに返す
        var deep = Distance(Home, from) > FieldGeometry.OutfieldBoundaryM;
        // 投手がマウンドを離れている（本塁バックアップ・一塁カバー・戻りの途中）なら投手へは返さない。
        // 送球が着く頃の位置ではなく**投げ始めの位置**で見る＝実物の野手も「いま居る人」へ投げる。
        var pitcherOnMound = Distance(FielderPositionAt(timeline, FieldPosition.Pitcher, t0), Mound) < ErrorReturnPitcherOnMoundM;
        var toSecond = deep || !pitcherOnMound;
        var to = toSecond ? BasePoint(field, "second") : Mound;
        var toRole = toSecond ? CoverRoleAt(timeline, to, DefaultBaseGuard("second")) : FieldPosition.Pitcher;
        // 自分から自分へは投げない（二塁カバーが自分で拾い直した等）。
        // 距離ゼロの送球は絵に出ないが、ボール区間としては嘘なので積まない＝そのまま持っている。
        if (toRole == fromRole || Distance(from, to) < 5.0) return timeline;
        var t1 = t0 + LegSeconds(Distance(from, to), ThrowSpeedOf(play));

        var ball = new List<BallSegment>(timeline.Ball)
        {
            new()
            {
                Kind = BallSegmentKind.Throw, T0 = t0, T1 = t1, From = from, To = to,
                FromRole = fromRole, ToRole = toRole, ToBase = toSecond ? "second" : null,
            },
        };
        return timeline with { Ball = ball, Duration = Math.Max(timeline.Duration, t1 + 0.6) };
    }

    /// <summary>
    /// 走塁結果（BaserunningModel.ApplyDetailed）をタイムラインの走者レッグへ変換して合成する。
    /// 打者走者は既定レッグ（本塁→一塁）があるため、二塁打以降の続きのレッグだけ追加する。乱数不使用。
    /// 塁上から動く走者には、移動開始までその塁に立たせる待機レッグ（T0=0→移動開始, From=To=元の塁）を
    /// 先頭に足す（#25）。これが無いと再生層 <c>PlaybackEvaluator.RunnerAt</c> は最初のレッグ開始前に
    /// null を返し、かつ <see cref="AppendHeldRunners"/> も「動いた塁」を除外するため、フォース進塁する
    /// 走者が接触時刻まで盤面から消える（＝塁上に居ないように見える）。表示専用・結果不変。
    /// </summary>
    /// <param name="flyCaughtAtSeconds">
    /// この打球が<b>空中で捕られた</b>フライなら、その捕球時刻[s]（<b>接触からの秒</b>＝
    /// <see cref="RunnerMove.TagUpCatchAtSeconds"/> と同じ基準。それ以外は null）。
    ///
    /// <para>フライ捕球で塁を進む走者は例外なくタッチアップ＝捕球まで塁を離れられない。判定側は
    /// 本塁レース（<c>HomePlaySituation</c>）を持つ場面でだけ <see cref="RunnerMove.TagUpCatchAtSeconds"/> を
    /// 積むので、レースを持たない進塁（固定確率の進塁打）は起点が無いまま接触＋反応で走り出していた
    /// ＝<b>捕球より前に離塁する絵</b>が残っていた（実測: 犠飛34件中4人。乱数列がずれて表に出た潜在不具合）。
    /// ここで拾って全員を捕球起点に揃える。表示専用・乱数不使用。</para>
    /// </param>
    /// <param name="errorAtSeconds">
    /// 失策（悪送球）が確定した時刻[s]（<b>接触からの秒</b>）。失策の連鎖（design-14 P1-6）で同一走者に積まれた
    /// 続きの move（0→1 の後の 1→2 等）は、この時刻より前には走り出させない（悪送球が逸れる前に
    /// 次塁へ走る絵を防ぐ）。null＝連結はするが起点は前の塁への到達時刻のまま。
    /// </param>
    public static PlayTimeline AppendRunnerLegs(
        PlayTimeline timeline, IReadOnlyList<RunnerMove> moves, FieldGeometry field,
        BaserunningCoefficients baserunning, FieldingCoefficients fielding,
        double? flyCaughtAtSeconds = null, double? errorAtSeconds = null)
    {
        if (moves.Count == 0) return timeline;

        var legs = new List<RunnerLeg>(timeline.Runners);
        var judgements = new List<JudgementEvent>(timeline.Judgements);
        var runnerIndex = 0;
        var chainStartAt = errorAtSeconds is { } errAt ? ContactAt + errAt : 0.0;
        foreach (var (m, chainFromBase) in MergeChainedMoves(moves))
        {
            // 走者の時計は判定と共通（Issue #316）。打席から走り出す打者走者と、塁上でリードを
            // 取ってから走る走者は物理が違うので、式ではなく文脈で分ける。以前はここだけ
            // 「27.43/速度 + 0.35」という第4の式を持っていて、判定より 0.58〜1.63 秒遅かった。
            var fromBox = m.FromBase == 0;
            var speed = m.Runner.ToFielder(baserunning.AbilityEffect).SprintSpeedMps;
            // タッチアップ（フライ捕球を待つ走者）は文脈が違う＝二次リードなし・静止スタート。
            // 起点も接触でなく捕球なので、その秒をそのまま追加スタート遅延として払う
            // （issue score-display-before-home-touch。判定 TagUpRunnerTimeSeconds と同じ時計になる）。
            // 判定がタッチアップの起点を持たない進塁（固定確率の進塁打）も、フライ捕球なら捕球起点に揃える。
            var tagUpAt = fromBox ? null : m.TagUpCatchAtSeconds ?? flyCaughtAtSeconds;
            var ctx = fromBox
                ? ExtraBaseResolver.BatterContextOf(fielding)
                : tagUpAt is not null
                    ? HomePlayResolver.TagUpContextOf(m.Runner, baserunning)
                    : HomePlayResolver.RunnerContextOf(m.Runner, baserunning);
            var extraStart = m.ExtraStartDelaySeconds + (tagUpAt ?? 0.0);

            var label = fromBox ? "打" : $"走{++runnerIndex}";
            var startBase = fromBox ? 1 : m.FromBase;          // 打者は一塁到達後の続きから
            var t = fromBox
                ? FindBatterArrive(timeline)                   // 一塁到達時刻から続ける
                : ContactAt + ctx.StartDelaySeconds + extraStart;

            if (fromBox && m.ToBase <= 1) continue;            // 打者の一塁までは既定レッグ
            if (fromBox)
            {
                // 二塁以上へ進む打者走者の一塁までの既定レッグは、一塁を回る弧にする（issue #1928・表示専用）。
                var firstBasePt = BasePoint(field, "first");
                var defaultIdx = legs.FindIndex(l => l.Label == "打" && l.Curve is null
                    && Distance(l.From, Home) < 0.5 && Distance(l.To, firstBasePt) < 0.5);
                if (defaultIdx >= 0)
                    legs[defaultIdx] = legs[defaultIdx] with
                    {
                        Curve = RoundingCurve(Home, firstBasePt, BasePoint(field, "second")),
                    };
            }
            if (fromBox)
            {
                // 打者走者が一塁を回って続く（失策の連鎖等）なら、内野ゴロの一塁駆け抜けレッグ（#443）は要らない
                // ＝同時刻に「駆け抜ける」と「二塁へ向かう」の2本が重ならないよう外す（表示専用）。
                var firstPt = BasePoint(field, "first");
                legs.RemoveAll(l => l.Label == "打" && l.T0 >= t - 1e-6
                    && Distance(l.From, firstPt) < 0.5 && Distance(l.To, firstPt) <= FirstBaseOverrunDistanceM + 0.1);
            }

            // 飛び出しの勝負（issue fly-out-runner-dp-table-and-doubled-off-depiction）: 一塁走者が二塁方向へ
            // 飛び出し→捕球で反転→一塁へ戻る（憤死 or 帰塁セーフ）。ToBase==FromBase なので下の塁間ループは
            // 1本も積まない＝以前は憤死も帰塁も描かれず「描写なしでツーアウト」に見えていた。
            // ハーフウェーで待った走者がフライを捕られて戻る（issue #1130）。勝負なら戻し送球の到達も載っている。
            // 戻し送球が抜けた（issue #2327 A2/A3）: 塁へ戻る勝負の絵を描いてから、球が抜けたのを見て次の塁へ走る。
            // 後ろで戻った走者も、抜けたのを見て1つ進む（issue #2360）＝同じ形で描く。
            if (AdvancesAfterWildReturnThrow(m))
            {
                var back = m with { ToBase = m.FromBase, Out = false, CloseCall = false };
                if (m.FlyHoldLeadM is not null)
                    AppendHalfwayReturnLegs(legs, judgements, back, label, speed, field, baserunning, flyCaughtAtSeconds);
                else
                    AppendDoubledOffLegs(legs, judgements, back, label, speed, field, baserunning,
                        flyCaughtAtSeconds, m.DoubledOffThrowArriveSeconds!.Value);
                var backAt = 0.0;
                foreach (var l in legs) if (l.Label == label && l.T1 > backAt) backAt = l.T1;
                var go = Math.Max(backAt, ContactAt + m.DoubledOffThrowArriveSeconds!.Value + WildReturnGoAfterSeconds);
                var fromPt = BasePoint(field, BaseName(m.FromBase));
                if (go > backAt + 1e-6)
                    legs.Add(new RunnerLeg { Label = label, T0 = backAt, T1 = go, From = fromPt, To = fromPt, Runner = m.Runner });
                var toPt = BasePoint(field, BaseName(m.ToBase));
                legs.Add(new RunnerLeg
                {
                    Label = label, T0 = go, T1 = go + Distance(fromPt, toPt) / Math.Max(1e-6, speed),
                    From = fromPt, To = toPt, Runner = m.Runner,
                });
                continue;
            }
            if (m.FromBase is >= 1 and <= 3 && m.ToBase == m.FromBase && m.FlyHoldLeadM is not null)
            {
                AppendHalfwayReturnLegs(legs, judgements, m, label, speed, field, baserunning, flyCaughtAtSeconds);
                continue;
            }
            if (m.FromBase is >= 1 and <= 3 && m.ToBase == m.FromBase && m.DoubledOffThrowArriveSeconds is { } doThrowArrive)
            {
                AppendDoubledOffLegs(legs, judgements, m, label, speed, field, baserunning,
                    flyCaughtAtSeconds, doThrowArrive);
                continue;
            }

            // 二次リード（<see cref="RunnerContext.LeadDistanceM"/>）。時計は塁間からリードぶんを**引いた**
            // 距離で回っているので、絵でも次塁側へ出しておかないと「引いた距離ぶんの時間で満距離を走る」
            // ことになる（実測: 塁間27.43mを2.87秒＝9.56 m/s。リードを描くと 8.34 m/s＝脚力×1.15 ちょうど）。
            // 引くのは移動全体で1回（RunnerClock が出発塁からの累積で引くのと同じ）＝最初のレッグだけ。
            var lead = fromBox ? 0.0 : Math.Max(0.0, ctx.LeadDistanceM);
            // 2アウト・フルカウントで先に走っていた走者（issue #3567）は、絵の頭より前に出ていることがある＝頭の時刻に居る所から描く。
            if (!fromBox && t < 0.0)
            {
                lead -= t * speed * ctx.TopSpeedFactor;
                t = 0.0;
            }

            // フライを読んで待った走者（issue #1130）: 打った瞬間に待つ位置（ハーフウェー／塁）へ動き、落ちたのを
            // 見てからそこを出る。判定の時計は「出発を遅らせる」形（追加スタート遅延）なので、到達時刻はそのまま
            // ＝待つ位置を出る時刻だけを、その時計が待つ位置を通る時刻（t＋(待つ位置−リード)÷速度）に合わせる。
            TimelinePoint? holdPt = null;
            var holdLeaveAt = t;
            if (!fromBox && tagUpAt is null && m.ToBase > m.FromBase && m.FlyHoldLeadM is { } holdLeadM)
            {
                var v = speed * ctx.TopSpeedFactor;
                var leaveAt = ContactAt + ctx.StartDelaySeconds;
                var reachAt = leaveAt + Math.Abs(holdLeadM - lead) / v;
                var resumeAt = t + (holdLeadM - lead) / v;
                if (resumeAt > reachAt + 1e-3)
                {
                    var stand = BasePoint(field, BaseName(m.FromBase));
                    var leadPt = LeadPoint(field, m.FromBase, lead);
                    var hold = LeadPoint(field, m.FromBase, holdLeadM);
                    holdPt = hold;
                    legs.Add(new RunnerLeg { Label = label, T0 = 0, T1 = leaveAt, From = stand, To = leadPt, Runner = m.Runner });
                    legs.Add(new RunnerLeg { Label = label, T0 = leaveAt, T1 = reachAt, From = leadPt, To = hold, Runner = m.Runner,
                        Returning = holdLeadM < lead });
                    legs.Add(new RunnerLeg { Label = label, T0 = reachAt, T1 = resumeAt, From = hold, To = hold, Runner = m.Runner });
                    holdLeaveAt = resumeAt;
                }
            }

            // 塁上の走者は移動開始まで元の塁に立たせる（待機レッグ）。打者走者は本塁の既定レッグがあるため対象外。
            // 投球の間にリードを取るので、待機レッグの終端はリード位置にする。
            if (holdPt is null && m.FromBase >= 1 && m.ToBase > m.FromBase && t > 0)
            {
                var leadPt = LeadPoint(field, m.FromBase, lead);
                // 投球と同時に走る走者（issue #3567）は、投げる前にリードを取り終えている（走り出すまでの短い間に塁から出させない）。
                // 打つ前に走り出す走者だけ。打った直後の出足が早いだけの走者（一塁→三塁 #3680）は、ほかの走者と同じようにリードを取る
                // ＝打つ前の立ち方で、どこまで進むかがばれない
                var stand = t < ContactAt - 1e-9 ? leadPt : BasePoint(field, BaseName(m.FromBase));
                legs.Add(new RunnerLeg { Label = label, T0 = 0, T1 = t, From = stand, To = leadPt, OutAtEnd = false, Runner = m.Runner });
            }

            for (var b = startBase; b < m.ToBase; b++)
            {
                var from = BaseName(b);
                var to = BaseName(b + 1);
                // 失策の連鎖ぶん（issue error-extra-advance-phantom-runner）: 連結した続きの区間は
                // 「前の塁に着いた後、失策の瞬間以降に、その塁を回るところから」走る。判定はこの区間に
                // 時計を持たない（連鎖は確率で決まる進塁）ので、打者走者の続きの区間と同じ式で描く。
                var chained = chainFromBase is { } cfb && b >= cfb;
                if (chained) t = Math.Max(t, chainStartAt);
                // 打者走者は塁打数判定と同じ「1塁ぶんを積む」書き方、塁上の走者は本塁レースと同じ
                // 「出発塁からの累積」。どちらも判定側とまったく同じ数式・同じ順序なので、
                // 最終レッグの終端がそのまま判定に使われた到達時刻になる。
                // （累積で書くのは二次リードを塁ごとに二重に引かないため）
                var t1 = fromBox || chained
                    ? t + RunnerClock.SegmentSeconds(
                        speed, b, b + 1, fromBox ? ctx : ExtraBaseResolver.BatterContextOf(fielding), field)
                    : ContactAt + RunnerClock.SegmentSeconds(
                        speed, m.FromBase, b + 1, ctx, field, extraStart);
                legs.Add(new RunnerLeg
                {
                    Label = label,
                    // 待った走者（#1130）の最初のレッグは待つ位置を出る時刻から
                    T0 = b == startBase && holdPt is not null ? holdLeaveAt : t,
                    T1 = t1,
                    // 最初のレッグだけリード位置から（2本目以降は塁を踏んで出るので満距離）。待った走者は待つ位置から。
                    From = b == startBase && holdPt is { } hp
                        ? hp
                        : b == startBase && lead > 0
                        ? LeadPoint(field, b, lead)
                        : BasePoint(field, from),
                    To = b + 1 >= 4 ? Home : BasePoint(field, to),
                    OutAtEnd = m.Out && b + 1 == m.ToBase,
                    // 判定オーバーレイ（Issue #59）: CloseCall は決着レッグ（この移動の最終区間）にだけ乗せる。
                    CloseCall = m.CloseCall && b + 1 == m.ToBase,
                    // 表示専用（issue #489）: フォース/タッチの区別も決着レッグにだけ乗せる（同じ流儀）。
                    Force = m.Force && b + 1 == m.ToBase,
                    Runner = m.Runner,
                    // 塁を回って次へ続くレッグは手前でふくらむ弧（issue #1928・表示専用＝端点と時刻は直線のまま）
                    Curve = b + 1 < m.ToBase
                        ? RoundingCurve(
                            b == startBase && holdPt is { } hp2 ? hp2
                            : b == startBase && lead > 0 ? LeadPoint(field, b, lead)
                            : BasePoint(field, from),
                            BasePoint(field, to),
                            b + 2 >= 4 ? Home : BasePoint(field, BaseName(b + 2)))
                        : null,
                });
                // 判定イベント（Issue #260）: 走塁死・本塁クロスプレー等は決着レッグの終端で確定。
                // セーフは際どい判定のときだけ積む（表示条件は #59 のまま維持）。
                if (b + 1 == m.ToBase && (m.Out || m.CloseCall))
                {
                    judgements.Add(new JudgementEvent
                    {
                        Label = label, T = t1,
                        Kind = m.Out ? JudgementKind.Out : JudgementKind.Safe,
                        CloseCall = m.CloseCall,
                    });
                }
                t = t1;
            }
        }

        var maxT = timeline.Duration;
        foreach (var l in legs)
        {
            if (l.T1 + 1.0 > maxT) maxT = l.T1 + 1.0;
        }
        return timeline with { Runners = legs, Duration = maxT, Judgements = judgements };
    }

    /// <summary>
    /// ハーフウェーで待った走者がフライを捕られて戻るレッグ（issue #1130）。判定（<c>BaserunningModel.ResolveHalfwayReturn</c>）と
    /// 同じ材料＝捕球の時点の距離 <see cref="RunnerMove.DoubledOffLeadM"/>（元の塁からの全距離）で組む: 塁で待機 → リード →
    /// 打った瞬間から待つ位置へ（捕球が早ければその途中で止まる） → 捕球を見て反転 → 元の塁へ戻る（Returning）。
    /// 戻りの尺は判定の <see cref="DoubledOffResolver.RunnerReturnSecondsFromLead"/> と同じ（反転遅延＋距離÷脚力）。
    /// 勝負（戻し送球あり）のときだけ判定イベントを置く。表示専用・乱数不使用。
    /// </summary>
    private static void AppendHalfwayReturnLegs(
        List<RunnerLeg> legs, List<JudgementEvent> judgements, RunnerMove m, string label, double speed,
        FieldGeometry field, BaserunningCoefficients baserunning, double? flyCaughtAtSeconds)
    {
        var basePt = BasePoint(field, BaseName(m.FromBase));
        var ctx = HomePlayResolver.RunnerContextOf(m.Runner, baserunning);
        var lead = Math.Max(0.0, ctx.LeadDistanceM);
        var v = Math.Max(1e-6, speed * ctx.TopSpeedFactor);
        var leadAtCatch = Math.Max(0.0, m.DoubledOffLeadM);
        var leadPt = LeadPoint(field, m.FromBase, lead);
        var holdPt = LeadPoint(field, m.FromBase, leadAtCatch);
        var catchAt = ContactAt + (flyCaughtAtSeconds ?? 0.0);
        var leaveAt = Math.Min(catchAt, ContactAt + ctx.StartDelaySeconds);
        // 捕られると分かって捕球の前に戻り始めた走者（issue #3677）: 一番離れた所まで出て、見て、捕球の時点の位置まで小走りで戻る
        var peak = Math.Max(leadAtCatch, m.DoubledOffMaxLeadM);
        var retreats = peak > leadAtCatch + 0.3 && baserunning.FlyHalfwayRetreatSpeedMps > 0.0;
        var peakPt = retreats ? LeadPoint(field, m.FromBase, peak) : holdPt;
        var reachAt = Math.Min(catchAt, leaveAt + Math.Abs((retreats ? peak : leadAtCatch) - lead) / v);
        var retreatAt = retreats ? Math.Max(Math.Max(leaveAt + 0.05, reachAt), catchAt - (peak - leadAtCatch) / baserunning.FlyHalfwayRetreatSpeedMps) : 0.0;
        var reverseAt = catchAt + baserunning.DoubledOffReverseSeconds;
        var runnerArrive = reverseAt + leadAtCatch / Math.Max(1e-6, speed);
        // 憤死なのに走者の時計が送球より先に戻るぶんは、反転の出遅れとして引き受ける（issue #801 と同じ作法）。
        if (m.Out && m.DoubledOffThrowArriveSeconds is { } outThrowAt && runnerArrive < ContactAt + outThrowAt)
        {
            reverseAt += ContactAt + outThrowAt - runnerArrive;
            runnerArrive = ContactAt + outThrowAt;
        }

        if (leaveAt > 0)
            legs.Add(new RunnerLeg { Label = label, T0 = 0, T1 = leaveAt, From = basePt, To = leadPt, Runner = m.Runner });
        legs.Add(new RunnerLeg { Label = label, T0 = leaveAt, T1 = Math.Max(leaveAt + 0.05, reachAt), From = leadPt, To = peakPt, Runner = m.Runner });
        var standFrom = Math.Max(leaveAt + 0.05, reachAt);
        if (retreats)
        {
            if (retreatAt > standFrom + 0.05) legs.Add(new RunnerLeg { Label = label, T0 = standFrom, T1 = retreatAt, From = peakPt, To = peakPt, Runner = m.Runner });
            standFrom = Math.Max(retreatAt + 0.05, catchAt);
            legs.Add(new RunnerLeg { Label = label, T0 = retreatAt, T1 = standFrom, From = peakPt, To = holdPt, Returning = true, Runner = m.Runner });
        }
        if (reverseAt > standFrom + 0.05)
            legs.Add(new RunnerLeg { Label = label, T0 = standFrom, T1 = reverseAt, From = holdPt, To = holdPt, Runner = m.Runner });
        legs.Add(new RunnerLeg
        {
            Label = label, T0 = reverseAt, T1 = Math.Max(reverseAt + 0.05, runnerArrive), From = holdPt, To = basePt,
            OutAtEnd = m.Out, CloseCall = m.CloseCall, Returning = true, Runner = m.Runner,
        });
        if (m.DoubledOffThrowArriveSeconds is { } throwArriveSeconds && (m.Out || m.CloseCall))
        {
            var throwArrive = ContactAt + throwArriveSeconds;
            judgements.Add(new JudgementEvent
            {
                Label = label,
                T = m.Out ? Math.Min(throwArrive, runnerArrive) : runnerArrive,
                Kind = m.Out ? JudgementKind.Out : JudgementKind.Safe,
                CloseCall = m.CloseCall,
            });
        }
    }

    /// <summary>戻し送球が抜けて走者が次の塁へ進んだ move か（issue #2327 A2/A3・<c>BaserunningModel.ApplyReturnThrowWild</c>）。</summary>
    internal static bool IsWildReturnThrow(RunnerMove m)
        => m.WildThrowBy is not null && m.DoubledOffThrowArriveSeconds is not null
           && m.FromBase is >= 1 and <= 3 && m.ToBase == m.FromBase + 1 && !m.Out;

    /// <summary>
    /// 塁へ戻ってから、抜けた戻し送球を見て次の塁へ進んだ move か。抜けた走者自身（<see cref="IsWildReturnThrow"/>）と、
    /// 後ろで戻ってから1つ押し上げられた走者（issue #2360・<see cref="RunnerMove.PushedByThrowError"/>）。絵の組み立て専用。
    /// </summary>
    internal static bool AdvancesAfterWildReturnThrow(RunnerMove m)
        => (m.WildThrowBy is not null || m.PushedByThrowError) && m.DoubledOffThrowArriveSeconds is not null
           && m.FromBase is >= 1 and <= 3 && m.ToBase == m.FromBase + 1 && !m.Out;

    /// <summary>戻し送球が塁に着いてから、抜けたのを見て走者が次の塁へ出るまでの秒（表示専用）。</summary>
    private const double WildReturnGoAfterSeconds = 0.4;

    /// <summary>
    /// 飛び出しの走者レッグ（issue fly-out-runner-dp-table-and-doubled-off-depiction）。判定
    /// （<see cref="DoubledOffResolver"/>）と同じ材料＝稼いだリード <see cref="RunnerMove.DoubledOffLeadM"/>・
    /// 走者の脚力・反転の判断遅延で組む: 一塁で待機 → 二塁方向へリードぶん走る（盗塁で走っていた走者は
    /// 投球中から動き出す＝脚力で逆算した開始時刻） → 捕球まで止まる → 反転して一塁へ戻る（Returning）。
    /// 戻りの尺は判定の RunnerReturnSeconds と同じ「反転遅延＋リード÷脚力」＝レッグ終端が判定の走者到達時刻。
    /// 憤死は戻し送球の到達（判定の守備所要）で確定＝判定イベントはその時刻に置く。
    /// </summary>
    private static void AppendDoubledOffLegs(
        List<RunnerLeg> legs, List<JudgementEvent> judgements, RunnerMove m, string label, double speed,
        FieldGeometry field, BaserunningCoefficients baserunning,
        double? flyCaughtAtSeconds, double throwArriveSeconds)
    {
        // 走者の塁（一塁走者のほか、三盗の二塁走者・重盗で本塁へ走った三塁走者も同じ勝負・issue #1138）。
        var first = BasePoint(field, BaseName(m.FromBase));
        // 飛び出す走者は二次リードを取っている（タッチアップ文脈ではない）。
        var ctx = HomePlayResolver.RunnerContextOf(m.Runner, baserunning);
        var lead = Math.Max(0.0, ctx.LeadDistanceM);
        var leadPt = LeadPoint(field, m.FromBase, lead);
        var leadM = Math.Max(0.0, m.DoubledOffLeadM);                       // 捕球時点の距離（判定の戻り距離）
        var maxLeadM = Math.Max(leadM, m.DoubledOffMaxLeadM);                // 折り返し点（コミット上限まで走った点）
        // 判定のリード（DoubledOffResolver.LeadGainedM）は塁からの距離＝戻りの秒はこの距離÷脚力。絵の位置も塁から測る
        // （二次リードを足すと、足したぶんを一瞬で戻る絵になっていた・issue #1130 の Heavy で 76 m/s として表に出た）。
        var catchPt = LeadPoint(field, m.FromBase, leadM);
        // 捕球時刻（接触基準）。判定側は捕球点の時刻をそのまま使うので、絵も同じ起点にする。
        var caughtAt = flyCaughtAtSeconds ?? baserunning.LinerCommitCapSeconds;
        var catchAt = ContactAt + caughtAt;
        // 走者が飛び出しを止める時刻（判定の LinerCommitCapSeconds までしか盲目的に走らない）。
        var commitEnd = ContactAt + Math.Min(caughtAt, baserunning.LinerCommitCapSeconds);
        var runSeconds = maxLeadM / Math.Max(1e-6, speed);
        // 走り始めは脚力から逆算（盗塁で走っていた走者は接触前＝投球中から動く。コンタクト始動は接触直後）。
        var runStart = Math.Max(0.0, Math.Min(commitEnd - runSeconds, ContactAt + baserunning.LinerBreakReactionSeconds));
        var runEnd = Math.Max(runStart + 0.05, commitEnd);
        // 折り返し点から捕球点へ戻る時間が無い（捕球が走り終わりと同時か前）なら、そもそも折り返し点まで走らせず
        // 捕球点で止める＝次のレッグ（捕球点から反転）へ瞬間移動しない。
        var farPt = catchAt > runEnd + 1e-6 ? LeadPoint(field, m.FromBase, maxLeadM) : catchPt;
        var reverseAt = catchAt + baserunning.DoubledOffReverseSeconds;
        var runnerArrive = catchAt + baserunning.DoubledOffReverseSeconds + leadM / Math.Max(1e-6, speed);
        var throwArrive = ContactAt + throwArriveSeconds;
        // 憤死なのに走者の時計が送球より先に戻る（ゆらぎで刺した）ぶんは、反転の出遅れとして引き受ける（issue #801 と同じ作法）。
        if (m.Out && runnerArrive < throwArrive)
        {
            reverseAt += throwArrive - runnerArrive;
            runnerArrive = throwArrive;
        }

        if (runStart > 0)
            legs.Add(new RunnerLeg { Label = label, T0 = 0, T1 = runStart, From = first, To = leadPt, Runner = m.Runner });
        legs.Add(new RunnerLeg { Label = label, T0 = runStart, T1 = runEnd, From = leadPt, To = farPt, Runner = m.Runner });
        // 長い滞空: 折り返し点から捕球まで打球を見ながら塁の方へ戻る（判定の DoubledOffRetreatSpeedMps）。
        if (catchAt > runEnd)
            legs.Add(new RunnerLeg { Label = label, T0 = runEnd, T1 = catchAt, From = farPt, To = catchPt, Runner = m.Runner });
        if (reverseAt > Math.Max(runEnd, catchAt))
            legs.Add(new RunnerLeg { Label = label, T0 = Math.Max(runEnd, catchAt), T1 = reverseAt, From = catchPt, To = catchPt, Runner = m.Runner });
        legs.Add(new RunnerLeg
        {
            Label = label, T0 = reverseAt, T1 = Math.Max(reverseAt + 0.05, runnerArrive), From = catchPt, To = first,
            OutAtEnd = m.Out, CloseCall = m.CloseCall, Returning = true, Runner = m.Runner,
        });
        if (m.Out || m.CloseCall)
        {
            judgements.Add(new JudgementEvent
            {
                Label = label,
                T = m.Out ? Math.Min(throwArrive, runnerArrive) : runnerArrive,
                Kind = m.Out ? JudgementKind.Out : JudgementKind.Safe,
                CloseCall = m.CloseCall,
            });
        }
    }

    /// <summary>
    /// 飛び出しの勝負の戻し送球（捕球点→一塁）を描く（issue fly-out-runner-dp-table-and-doubled-off-depiction）。
    /// 対象は <c>FromBase == ToBase</c>（1〜3）かつ <see cref="RunnerMove.DoubledOffThrowArriveSeconds"/> を持つ move
    /// （憤死・帰塁セーフとも）。到達時刻は判定の守備所要（握り替え＋送球＋タッチ）＝タッチぶんだけ手前で球が着く。
    /// 同じ打球で本塁へ還る走者が居る（外野手が本塁へ投げる）場合は積まない（<c>AppendBackHomeThrows</c> が投げる）。
    /// 表示専用・乱数不使用。
    /// </summary>
    public static PlayTimeline AppendDoubledOffThrow(
        PlayTimeline timeline, FieldingPlay play, IReadOnlyList<RunnerMove> moves, FieldGeometry field,
        BaserunningCoefficients baserunning)
    {
        // 戻し送球が抜けた（issue #2327 A3）なら、送球はその走者の塁へ行った＝ほかの走者が還っていても（タッチアップの
        // 三塁走者など）ここで描く（issue #2359。別の走者の生還で先に抜けると、悪送球の絵も「エラー」も出なかった）。
        RunnerMove? target = null;
        foreach (var m in moves)
            if (IsWildReturnThrow(m)) { target = m; break; }
        if (target is null)
        {
            foreach (var m in moves)
            {
                // 戻し送球を使う帰塁の勝負があれば、還る走者がいても球は帰塁の塁へ1本だけ（1球は1か所・issue #2621）。
                if (m.FromBase is >= 1 and <= 3 && m.ToBase == m.FromBase && m.DoubledOffThrowArriveSeconds is not null) target = m;
            }
        }
        if (target is null || !play.IsFly) return timeline;

        var fieldPoint = FieldPointOf(play);
        var first = BasePoint(field, BaseName(target.FromBase));
        var coverPos = target.FromBase switch
        {
            2 => FieldPosition.SecondBase,
            3 => FieldPosition.ThirdBase,
            _ => FieldPosition.FirstBase,
        };
        var catchAt = ContactAt + (play.FieldedAtSeconds ?? play.HangTimeSeconds);
        var t1 = ContactAt + target.DoubledOffThrowArriveSeconds!.Value - baserunning.DoubledOffTagSeconds;
        var t0 = Math.Min(t1 - 0.05, catchAt + baserunning.DoubledOffTransferSeconds);
        var receiver = ReturnThrowReceiver(timeline, first, coverPos, play.FielderRole, t1);
        // だれも間に合わず、捕った野手が自分で踏めるなら、投げずに運ぶ（一塁手が一塁の近くで捕ったライナーなど・issue #3540）。
        // 悪送球になった球は必ず投げる（逸れる絵が要る）。
        if (receiver.ArriveAt > t1 && play.FielderRole is { } catcher && !IsWildReturnThrow(target))
        {
            var tagAt = t1 + baserunning.DoubledOffTagSeconds;
            var carry = new List<BallSegment>(timeline.Ball)
            {
                new()
                {
                    Kind = BallSegmentKind.Carry, T0 = catchAt, T1 = tagAt, From = fieldPoint, To = first,
                    FromRole = catcher, ToRole = catcher, ToBase = BaseName(target.FromBase),
                },
            };
            var carried = WithCarryLeg(timeline, timeline.Moves, catcher, first, catchAt, tagAt, carry);
            if (!ReferenceEquals(carried, timeline.Moves))
                return timeline with { Ball = carry, Moves = carried, Duration = Math.Max(timeline.Duration, tagAt + 0.6) };
        }
        var ball = new List<BallSegment>(timeline.Ball)
        {
            new()
            {
                Kind = BallSegmentKind.Throw, T0 = t0, T1 = t1, From = fieldPoint, To = first,
                FromRole = play.FielderRole, ToRole = receiver.Role,
                ToBase = BaseName(target.FromBase),
            },
        };
        return timeline with
        {
            Ball = ball, Moves = WithBaseCoverLeg(receiver.Plan, receiver.Role, first, t1), Duration = Math.Max(timeline.Duration, t1 + 0.6),
        };
    }

    /// <summary>塁に入る野手が、打った瞬間から走り出すまで[s]。</summary>
    private const double CoverReactSeconds = 0.35;

    /// <summary>
    /// 戻し送球を受けに塁へ入る野手（issue #3540）。陣形がその塁へ割り当てた野手→その塁の本来の野手→近くの内野手・投手の順に見て、
    /// 球より先に着ける最初の1人。今の動き（中継・バックアップ）のままでは間に合わなければ、それをやめて塁へ向かう形で見直す
    /// （<c>Plan</c>＝やめた動きを除いた絵）。だれも間に合わなければ、いちばん早く着く1人（<c>ArriveAt</c> が球より遅い）。捕った本人は除く。
    /// 三遊間側の内野への打球は、遊撃手と三塁手がどちらも捕りに行く役なので、陣形表に三塁へ入る野手がいない。
    /// </summary>
    private static (FieldPosition Role, double ArriveAt, PlayTimeline Plan) ReturnThrowReceiver(
        PlayTimeline timeline, TimelinePoint bag, FieldPosition guard, FieldPosition? catcher, double ballArrive)
    {
        var others = guard == FieldPosition.FirstBase
            ? new[] { FieldPosition.Pitcher, FieldPosition.SecondBase }
            : new[] { FieldPosition.Shortstop, FieldPosition.Pitcher };
        var candidates = new[] { CoverRoleAt(timeline, bag, guard), guard, others[0], others[1] };
        var best = (Role: guard, ArriveAt: double.PositiveInfinity, Plan: timeline);
        foreach (var free in new[] { false, true })
        {
            foreach (var role in candidates)
            {
                if (role == catcher) continue;
                var plan = free ? timeline with { Moves = timeline.Moves.Where(m => m.Role != role).ToList() } : timeline;
                var (t0, from) = CoverLegStart(plan, role, bag);
                var arrive = t0 + Distance(from, bag) / new FielderAttributes().SprintSpeedMps;
                if (arrive <= ballArrive) return (role, arrive, plan);
                if (arrive < best.ArriveAt) best = (role, arrive, plan);
            }
        }
        return best;
    }

    /// <summary>塁へ入るレッグの出発（時刻・点）。既にその塁へ向かっていればそのレッグ、ほかの用があれば終えた後、無ければ打った直後。</summary>
    private static (double T0, TimelinePoint From) CoverLegStart(PlayTimeline timeline, FieldPosition role, TimelinePoint bag)
    {
        var t0 = ContactAt + CoverReactSeconds;
        foreach (var m in timeline.Moves)
        {
            if (m.Role != role) continue;
            if (m.Task == FielderTask.CoverBase && Distance(m.To, bag) < 1.0) return (m.T0, FielderPositionAt(timeline, role, m.T0));
            t0 = Math.Max(t0, m.T1);
        }
        return (t0, FielderPositionAt(timeline, role, t0));
    }

    /// <summary>その塁へ入るレッグを足す（既にあれば、急ぎ度を球の到着 <paramref name="ballArrive"/> へ引き直す）。表示専用。</summary>
    private static IReadOnlyList<FielderMove> WithBaseCoverLeg(PlayTimeline timeline, FieldPosition role, TimelinePoint bag, double ballArrive)
    {
        var sprint = Math.Max(4.0, new FielderAttributes().SprintSpeedMps);
        foreach (var m in timeline.Moves)
            if (m.Role == role && m.Task == FielderTask.CoverBase && Distance(m.To, bag) < 1.0)
                return RepaceCoverLeg(timeline, timeline.Moves, role, bag, ballArrive, sprint);
        var (t0, from) = CoverLegStart(timeline, role, bag);
        if (Distance(from, bag) < 0.5) return timeline.Moves;
        return new List<FielderMove>(timeline.Moves)
        {
            new() { Role = role, T0 = t0, T1 = CoverLegEnd(t0, Distance(from, bag), ballArrive, sprint), To = bag, Task = FielderTask.CoverBase },
        };
    }

    /// <summary>
    /// その走者のレッグに <see cref="AppendRunnerLegs"/> が付けるラベル（打者＝"打"・塁上の走者＝連結後の並びの通し番号 "走n"）。
    /// 判定イベント（「エラー」など）をレッグと同じラベルで立てるため（issue #2359。塁番号で付けると別の走者を指す）。
    /// 見つからなければ null。
    /// </summary>
    internal static string? RunnerLabelOf(IReadOnlyList<RunnerMove> moves, Player runner)
    {
        var index = 0;
        foreach (var (m, _) in MergeChainedMoves(moves))
        {
            if (m.FromBase == 0)
            {
                if (ReferenceEquals(m.Runner, runner)) return "打";
                continue;
            }
            index++;
            if (ReferenceEquals(m.Runner, runner)) return $"走{index}";
        }
        return null;
    }

    /// <summary>
    /// 同一走者（<b>参照同値</b>）の連続 move（前の <c>ToBase</c> == 次の <c>FromBase</c>・前がアウトでない）を
    /// 1本に連結する（issue error-extra-advance-phantom-runner）。失策の連鎖
    /// （<c>BaserunningModel.ApplyErrorExtraAdvance</c>）は「もう1つ進む」ぶんを別 move として積むので、
    /// そのまま描くと 2本目が「打席前から次塁に居た走者」になり幻の走者が立つ。判定・記録は move 列のまま
    /// （得点は <c>ToBase&gt;=4</c> を数えるだけ）なので、連結は描画の中だけで行う。
    /// <c>Player</c> は record（値同値）なので参照同値で結ぶ（能力が同じ別人を掴まない＝#627 と同じ注意）。
    /// 戻り値の第2要素は連鎖ぶんが始まる塁（連結が無ければ null）。
    /// </summary>
    internal static List<(RunnerMove Move, int? ChainFromBase)> MergeChainedMoves(IReadOnlyList<RunnerMove> moves)
    {
        var merged = new List<(RunnerMove Move, int? ChainFromBase)>(moves.Count);
        foreach (var m in moves)
        {
            var joined = false;
            // 塁を動かない move（飛び出しの帰塁 1→1 等）は連結の対象にも起点にもしない。
            for (var i = 0; i < merged.Count && m.ToBase > m.FromBase; i++)
            {
                var (prev, cfb) = merged[i];
                if (!ReferenceEquals(prev.Runner, m.Runner) || prev.Out || prev.ToBase <= prev.FromBase
                    || prev.ToBase != m.FromBase) continue;
                merged[i] = (prev with
                {
                    ToBase = m.ToBase, Out = m.Out, CloseCall = m.CloseCall, Force = m.Force,
                }, cfb ?? m.FromBase);
                joined = true;
                break;
            }
            if (!joined) merged.Add((m, null));
        }
        return merged;
    }

    /// <summary>
    /// 打席前に塁上にいて、この打球で動かなかった走者の静止トークンを足す（#3）。
    /// 移動レッグを持つ塁（走者が動いた）は二重に描かない。ラベルは移動走者("打"/"走1"…)と衝突しない
    /// "走一/走二/走三"。T0=0,T1=Duration の0長レッグ＝定点表示。結果不変・乱数不使用の表示専用。
    ///
    /// 2アウトのフライアウト（#299）はタッチアップ不要のため例外: 静止させず、接触直後
    /// （<c>HomePlayResolver.RunnerContextOf</c> の <c>StartDelaySeconds</c> ＝ <see cref="AppendRunnerLegs"/> と同じ出足）から走者速度で次塁方向へスタートさせ、
    /// 捕球時刻（イニング終了）でその位置に止める（帰塁の描画はしない）。
    ///
    /// <para>2アウトの<b>ゴロアウト</b>も同じ扱いにする（issue #625）。判定側（<c>BaserunningModel</c>）は
    /// 3アウト目の凡打で進塁計算を打ち切る＝移動レッグが1件も積まれないため、直さないと
    /// 走者が塁に張り付いて見える。止める時刻は<b>打者が一塁でアウトになる瞬間</b>
    /// （＝3アウト目の成立。送球が塁へ着いた判定イベントの時刻で、打者の一塁到達より早い）で、フライの捕球時刻と同じ役割。
    /// 走り切らせない（監督決定 2026-08-13・案B）。</para>
    ///
    /// <para>フライと同じく<b>ゴロも走者全員が対象</b>（issue #2245）。2アウトの走者は打った瞬間に
    /// フォースの有無に関係なく走る（失うものが無い）。設計書12 §4.9 の読みのモデル（2アウトの全走者が
    /// 接触と同時に走る）・<c>FlyReadModel.ReadGo</c>（2アウトは常に走る）とも揃う。#625 では
    /// フォースされている塁だけを走らせていたが、フォースの無い走者（走者二塁だけ・三塁だけ・一三塁の三塁走者）が
    /// 塁に張り付いて見えていた。
    /// <c>IsFly</c> は「空中で捕った」の意味なので、<c>IsFly: false</c> がそのまま
    /// 「地面に落ちた＝タッチアップの要らない打球」と一致する。</para>
    ///
    /// <para><b>1アウトからのゴロの併殺などで、この打球がチェンジになったとき</b>（<paramref name="endsInning"/>・issue #3488）も同じ:
    /// 判定が残りの走者の進塁を解かずに打ち切るので、直さないと二塁・三塁の走者がベースに立ったままになる（1.6試合に1回）。
    /// ただし打つ前が1アウト以下なら無条件では走らない＝フォースの無い走者は、判定と同じ遅れ（二塁→三塁は
    /// <see cref="BaserunningCoefficients.GrounderAdvanceStartDelaySeconds"/>・三塁→本塁は
    /// <see cref="BaserunningCoefficients.HomeGrounderDelayFor"/>＝内野の守備位置 <paramref name="infield"/> で変わる）で打球を見てから走る。フライは対象外（捕られたら戻る）。</para>
    ///
    /// <para>0/1アウトでイニングが続くときは静止のまま（動く走者は判定が進塁を積む）。乱数不使用・結果不変の表示専用。</para>
    /// </summary>
    public static PlayTimeline AppendHeldRunners(
        PlayTimeline timeline, bool first, bool second, bool third,
        Player? firstPlayer, Player? secondPlayer, Player? thirdPlayer,
        IReadOnlyList<RunnerMove> moves, FieldGeometry field,
        int outsBefore, FieldingPlay? play, BaserunningCoefficients baserunning, bool endsInning = false,
        Tactics.DefenseDepth infield = Tactics.DefenseDepth.Normal, PitchStartRunners fullCount = default)
    {
        var movedFrom = new HashSet<int>();
        foreach (var m in moves) movedFrom.Add(m.FromBase); // 1/2/3（0=打者）

        var flyAutoRun = outsBefore == 2 && play is { IsFly: true, Result: BattedBallResult.Out };
        var groundAutoRun = (outsBefore == 2 || endsInning) && play is { IsFly: false, Result: BattedBallResult.Out };
        // 止める時刻＝イニングが終わる瞬間。フライは捕球、ゴロは3アウト目が決まった時刻（ふつうは打者が一塁でアウトになる時刻。
        // 一塁を先に踏んで二塁でタッチする併殺などは、走者のアウト）。
        var stopAt = flyAutoRun ? ContactAt + (play!.FieldedAtSeconds ?? play.HangTimeSeconds)
            : groundAutoRun ? LastOutAt(timeline)
            : 0.0;

        bool Forced(int b) => b == 1 || (b == 2 ? first : first && second);   // 打つ前に、後ろの塁が全部埋まっている
        var legs = new List<RunnerLeg>(timeline.Runners);
        void AddHeld(int b, bool occupied, Player? runner, string name, string nextName, string label)
        {
            if (!occupied || movedFrom.Contains(b)) return;
            var pt = BasePoint(field, name);
            if ((flyAutoRun || groundAutoRun) && runner is not null)
            {
                // 走者の時計は判定と共通（Issue #316）。塁上からのスタートなので
                // AppendRunnerLegs の「塁上から」文脈とまったく同じ扱いにする。
                var ctx = HomePlayResolver.RunnerContextOf(runner, baserunning);
                // 2アウト・フルカウントで先に走っていた走者は、その分だけ早く出る（issue #3567。判定と同じ秒）。
                var t0 = Math.Max(0.0, ContactAt + ctx.StartDelaySeconds + FullCountStart.DelayFor(fullCount, b, runner, field, baserunning));
                // 二次リードは AppendRunnerLegs と同じ扱い（時計が塁間から引いている距離を絵にも乗せる）。
                var leadPt = LeadPoint(field, b, Math.Max(0.0, ctx.LeadDistanceM));
                legs.Add(new RunnerLeg { Label = label, T0 = 0, T1 = t0, From = fullCount.From(b) ? leadPt : pt, To = leadPt, OutAtEnd = false, Runner = runner });
                if (outsBefore < 2 && !Forced(b)) t0 += b == 3 ? baserunning.HomeGrounderDelayFor(infield) : baserunning.GrounderAdvanceStartDelaySeconds;
                if (stopAt > t0)
                {
                    var speed = runner.ToFielder(baserunning.AbilityEffect).SprintSpeedMps;
                    var perBase = RunnerClock.SegmentSeconds(speed, b, b + 1, ctx, field) - ctx.StartDelaySeconds;
                    var frac = Math.Clamp((stopAt - t0) / perBase, 0.0, 1.0);
                    var next = BasePoint(field, nextName);
                    // 進むのは「リード位置から次塁まで」＝時計が持っている距離。塁からの満距離で刻むと
                    // リードぶんだけ速く走ることになる。
                    var stop = new TimelinePoint(
                        leadPt.X + (next.X - leadPt.X) * frac, leadPt.Z + (next.Z - leadPt.Z) * frac);
                    // 3アウト目より先に次の塁へ着く走者は、着く時刻で走り終える（アウトの時刻まで引き延ばすと、ゆっくり走って見える）。
                    legs.Add(new RunnerLeg { Label = label, T0 = t0, T1 = Math.Min(stopAt, t0 + perBase), From = leadPt, To = stop, OutAtEnd = false, Runner = runner });
                }
                return;
            }
            legs.Add(new RunnerLeg { Label = label, T0 = 0, T1 = timeline.Duration, From = pt, To = pt, OutAtEnd = false, Runner = runner });
        }
        AddHeld(1, first, firstPlayer, "first", "second", "走一");
        AddHeld(2, second, secondPlayer, "second", "third", "走二");
        AddHeld(3, third, thirdPlayer, "third", "home", "走三");

        if (legs.Count == timeline.Runners.Count) return timeline;
        return timeline with { Runners = legs };
    }

    /// <summary>プレー前に塁上にいた走者（一・二・三塁。居なければ null）。静止走者の定点レッグを足すための入力（issue #2571）。</summary>
    public readonly record struct RunnersOnBase(Player? First, Player? Second, Player? Third);

    /// <summary>
    /// プレー前に塁上にいたのにレッグを1つも持たない走者へ、塁に立ったままの定点レッグ（走一・走二・走三）を足す（issue #2571）。
    /// 盗塁・重盗・挟殺・バント・エンドランの空振りは動いた走者のレッグしか積まないため、動かなかった走者が
    /// プレーを見せている間だけ塁から消えていた。走者の同一性は参照（動いた走者は <see cref="RunnerLeg.Runner"/> で持っている）で
    /// 見るので二重には積まない。表示専用・乱数不使用。<paramref name="before"/> が null なら何もしない。
    /// </summary>
    public static PlayTimeline WithIdleRunners(PlayTimeline timeline, RunnersOnBase? before, FieldGeometry field)
    {
        if (before is not { } b) return timeline;
        var legs = new List<RunnerLeg>(timeline.Runners);
        void Add(Player? runner, string baseName, string label)
        {
            if (runner is null || legs.Any(l => ReferenceEquals(l.Runner, runner))) return;
            var pt = BasePoint(field, baseName);
            legs.Add(new RunnerLeg { Label = label, T0 = 0, T1 = timeline.Duration, From = pt, To = pt, OutAtEnd = false, Runner = runner });
        }
        Add(b.First, "first", "走一");
        Add(b.Second, "second", "走二");
        Add(b.Third, "third", "走三");
        return legs.Count == timeline.Runners.Count ? timeline : timeline with { Runners = legs };
    }

    /// <summary>処理野手の肩が不明なとき（FielderRole なし等）に使う送球速度[m/s]。表示専用のフォールバック。</summary>
    private const double FallbackThrowSpeedMps = 31.0;

    /// <summary>
    /// 送球を描く速度[m/s]＝処理野手の肩（<see cref="FieldingPlay.FielderThrowSpeedMps"/>）。
    /// 従来は定数31m/s固定で、能力値がタイムラインに一切反映されていなかった（Issue #301③）。
    /// </summary>
    private static double ThrowSpeedOf(FieldingPlay play)
        => play.FielderThrowSpeedMps is { } v && v > 1.0 ? v : FallbackThrowSpeedMps;

    /// <summary>
    /// 内野ゴロ→一塁送球を描く速度[m/s]（issue #1685）。判定が使った送球の飛行（体勢による球の弱まり＋失速、
    /// <see cref="FieldingPlay.FirstThrowSpeedMps"/>）の見かけの速さ。肩どおりで描くと、判定の送球の秒の差が
    /// 「捕ってから投げるまで」の保持に紛れ込み、長く持つ絵に戻る。無ければ肩どおり。
    /// </summary>
    private static double FirstThrowSpeedOf(FieldingPlay play)
        => play.FirstThrowSpeedMps is { } v && v > 1.0 ? v : ThrowSpeedOf(play);

    /// <summary>
    /// 判定との矛盾を防ぐために送球到達をずらす最小の間[s]（Issue #301③ 方針「物理優先＋矛盾ガード」）。
    /// </summary>
    private const double VerdictGuardLagSeconds = 0.20;

    /// <summary>
    /// 直接返球で外野手が捕ってから投げるまでに持つ上限[s]（issue #1862）。セーフの判定に絵を合わせる遅れで
    /// これを超えるなら、判定が直接でも中継で描き、遅れを中継の内野手と分ける。表示専用・判定不変。
    /// </summary>
    internal const double DirectThrowMaxHoldSeconds = 1.0;

    /// <summary>
    /// 外野の本塁送球で持ち替えを本塁用に延ばした秒（issue #1870 案A・守備の倍率込み）。
    /// <see cref="DirectThrowMaxHoldSeconds"/> は判定の遅れで持つ分に対する上限なので、この秒は数えない。
    /// </summary>
    internal static double HomeHoldExtensionSeconds(int fielderFielding, double holdSeconds, BaserunningCoefficients c)
        => (holdSeconds - c.OutfieldTransferSeconds)
           * new Players.FielderAttributes { Fielding = fielderFielding }.TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);

    /// <summary>
    /// 一塁の内野安打で、物理の送球到達が走者より後ろならそのまま描き、前へ出てしまうときだけ寄せる最小の間[s]（issue #1836）。
    /// 0.20 のままだと、走者の勝ち幅が 0.20 秒未満のプレーが全部 0.20 秒へ丸まり、際どさの濃淡が絵から消える。
    /// 送球到達 ≦ 走者到達 を「送球が先着」と読む照合（<c>ThrowArrivalOrder_NeverContradictsTheCall</c>）が割れない最小の値。
    /// </summary>
    private const double FirstBaseSafeLagSeconds = 0.02;

    /// <summary>
    /// 送球到達時刻を「物理どおり」を基本に、**エンジンの確定判定と矛盾するときだけ**ずらす
    /// （Issue #301③ で選択した方針）。判定はロジスティック抽選なので、物理レースの勝敗と
    /// 確定結果が食い違うことがある（＝際どい場面で運が動いた）。そのときだけ絵を譲る。
    /// - セーフ確定: 送球が走者より先に着く絵にしない（走者到達＋わずかな間へ後ろへずらす）
    /// - アウト確定: 送球が走者より後に着く絵にしない（タッチの瞬間まで前へ詰める）
    /// どちらも <paramref name="earliestArrive"/>（「間」ゼロで飛ばしきった最速）より前には詰めない。
    /// </summary>
    private static double GuardAgainstVerdict(
        double physicalArrive, double earliestArrive, double runnerArriveAnchor, bool runnerOut,
        double safeLagSeconds = VerdictGuardLagSeconds)
    {
        if (runnerOut)
        {
            // アウトなのに送球が遅れて見える → タッチの瞬間に合わせる（「間」ゼロより前へは詰めない）。
            return physicalArrive <= runnerArriveAnchor
                ? physicalArrive
                : Math.Max(earliestArrive, runnerArriveAnchor);
        }
        // セーフなのに送球が先着して見える → 走者到達の直後へ回す。
        return Math.Max(physicalArrive, runnerArriveAnchor + safeLagSeconds);
    }

    /// <summary>
    /// 併殺の一塁転送で、打者アウトの絵のために縮めてよい握り替えの最大[s]（issue #2574）。
    /// 転送の握り替え（0.90秒前後）の一部だけ＝飛ぶ時間（距離÷肩）は縮めないので球は肩を超えない。
    /// </summary>
    private const double DoublePlayTransferShrinkSeconds = 0.30;
    /// <summary>縮めても残す、受けてから投げるまでの秒。プロの二塁手で約0.5秒＝これより短いと、持ち替える動きが見えない。</summary>
    private const double DoublePlayMinHoldSeconds = 0.45;

    /// <summary>
    /// 打者アウトの併殺転送の到達を、握り替えを縮めた最速まで詰める（issue #2574）。
    /// 戻り値の Arrive は球の一塁到達、Start は投げ始め（縮めた分だけ前へ＝飛ぶ時間は物理のまま）。
    /// 打者の到達に届かない分は <see cref="DelayBatterArrival"/> で打者側を遅らせる。
    /// </summary>
    private static (double Start, double Arrive) GuardTransferToFirst(
        double releaseAt, double physicalArrive, double batterArriveAnchor, bool batterOut, double minStart)
    {
        // 投げ始めは球を受けた時刻（minStart）より前へは詰めない。
        var shrinkMax = Math.Min(DoublePlayTransferShrinkSeconds, Math.Max(0.0, releaseAt - minStart - DoublePlayMinHoldSeconds));
        var arrive = GuardAgainstVerdict(physicalArrive, physicalArrive - shrinkMax, batterArriveAnchor, batterOut);
        var start = arrive < physicalArrive
            ? releaseAt - (physicalArrive - arrive)
            : ThrowStartForArrive(releaseAt, physicalArrive, arrive);
        return (start, arrive);
    }

    /// <summary>
    /// 打者アウトで球の一塁到達が打者の到達より後になるとき、打者の出足を遅らせて到達を球へ揃える（issue #2574）。
    /// 走る長さ・速さは据え置き（脚力を超えない）。表示専用。
    /// </summary>
    private static PlayTimeline DelayBatterArrival(PlayTimeline timeline, double firstArrive)
    {
        var runners = new List<RunnerLeg>(timeline.Runners.Count);
        var changed = false;
        foreach (var r in timeline.Runners)
        {
            if (r.Label == "打" && r.OutAtEnd && firstArrive > r.T1 + 1e-9)
            {
                var d = firstArrive - r.T1;
                runners.Add(r with { T0 = r.T0 + d, T1 = r.T1 + d });
                changed = true;
            }
            else runners.Add(r);
        }
        return changed ? timeline with { Runners = runners } : timeline;
    }

    /// <summary>
    /// <see cref="GuardAgainstVerdict"/> で到達が物理より後ろへずれたとき、その遅れを<b>投げ始め</b>へ回した T0 を返す
    /// （issue #1748）。T1 だけ遅らせると遅れた分まで飛ぶ時間になり、3D の山の高さ（g·T²/8）が跳ね上がる。
    /// 到達が物理より前へ詰められた（アウト確定側）ときは遅れ 0 ＝ T0 は据え置き。
    /// </summary>
    private static double ThrowStartForArrive(double releaseAt, double physicalArrive, double guardedArrive)
        => releaseAt + Math.Max(0.0, guardedArrive - physicalArrive);

    /// <summary>
    /// 野選（FC）で「打」（打者走者）の誤ったアウト表現を実際の結末（セーフ）へ訂正する
    /// （issue double-play-throw-pace-and-second-out-call の追加報告）。<see cref="BuildBattedBall"/> は
    /// 二塁封殺・野選の区別を知らずに、打球の基礎解決（処理点→一塁の直接送球1本の前提）だけで
    /// 「打」レッグ・判定を一塁アウトとして作ってしまう＝<see cref="AppendDoublePlayThrows"/> が
    /// batterOut=false を受け取った時点で必ず訂正が要る。<paramref name="closeCall"/>=false（保守側）
    /// なら判定オーバーレイは出さず（アウト判定を消すだけ）、true なら「セーフ」を出す。
    /// </summary>
    private static PlayTimeline PatchFieldersChoiceBatterLeg(
        PlayTimeline timeline, double batterArriveAnchor, bool closeCall)
    {
        var runners = new List<RunnerLeg>(timeline.Runners.Count);
        foreach (var r in timeline.Runners)
            runners.Add(r.Label == "打" && r.OutAtEnd ? r with { OutAtEnd = false, CloseCall = closeCall } : r);

        var judgements = new List<JudgementEvent>(timeline.Judgements.Count);
        foreach (var j in timeline.Judgements)
        {
            if (j.Label != "打" || j.Kind != JudgementKind.Out) { judgements.Add(j); continue; }
            if (closeCall) judgements.Add(j with { T = batterArriveAnchor, Kind = JudgementKind.Safe, CloseCall = true });
            // closeCall=false は消すだけ（際どくない安全な出塁にまで演出を出さない通常の内野安打と同じ扱い）。
        }
        return timeline with { Runners = runners, Judgements = judgements, ResolvedAt = batterArriveAnchor };
    }

    /// <summary>送球1本の所要時間[s]（実際に描く距離÷その送球の速度＝画面上の速度が肩どおりになる）。</summary>
    private static double LegSeconds(double distanceM, double speedMps) => distanceM / Math.Max(1.0, speedMps);

    /// <summary>
    /// 送球連鎖のボール区間を組む（直接返球1本 or 中継2本）。各レッグは実距離÷実速度なので画面上の
    /// 速度は常に肩どおり。ガードで到達が後ろへずれた分の「間」は <see cref="PlanThrowChain"/> が
    /// 外野手の握り替え・送球の球速・中継の握り替えへ散らして決めた時刻（<paramref name="plan"/>）で描く
    /// （保持中は BallAt が位置を保つ）。
    /// </summary>
    private static void AddThrowChain(
        List<BallSegment> ball, TimelinePoint from, TimelinePoint target, TimelinePoint? cutoff,
        ThrowChainPlan plan,
        FieldPosition? fromRole = null, FieldPosition? cutoffRole = null,
        FieldPosition? toRole = null, string? toBase = null)
    {
        if (cutoff is { } cut)
        {
            ball.Add(new BallSegment
            {
                Kind = BallSegmentKind.Throw, T0 = plan.Leg1T0, T1 = plan.Leg1T1,
                From = from, To = cut,
                FromRole = fromRole, ToRole = cutoffRole,   // 中継地点は塁ではないので ToBase は付けない
            });
            ball.Add(new BallSegment
            {
                Kind = BallSegmentKind.Throw, T0 = plan.Leg2T0, T1 = plan.Leg2T1,
                From = cut, To = target,
                FromRole = cutoffRole, ToRole = toRole, ToBase = toBase,
            });
            return;
        }
        ball.Add(new BallSegment
        {
            Kind = BallSegmentKind.Throw, T0 = plan.Leg1T0, T1 = plan.Leg1T1,
            From = from, To = target,
            FromRole = fromRole, ToRole = toRole, ToBase = toBase,
        });
    }

    /// <summary>
    /// タイムラインに既に置かれている中継(カットオフ)野手の**役**（<see cref="FielderTask.Cutoff"/>）。
    /// 座標側の <see cref="FindCutoffFielderPoint"/> と同じ割当を見る＝位置と役が食い違わない（Issue E1）。
    /// </summary>
    private static FieldPosition? FindCutoffFielderRole(PlayTimeline timeline)
    {
        foreach (var m in timeline.Moves)
        {
            if (m.Task == FielderTask.Cutoff) return m.Role;
        }
        return null;
    }

    /// <summary>
    /// その地点の塁カバーに入る野手の役（Issue E1）。陣形が実際に積んだ <see cref="FielderTask.CoverBase"/>
    /// の割当を単一ソースにし、割当が無い（既にその場に居て移動が発生しない）ときだけ
    /// <paramref name="fallback"/> の定位置担当へ落とす。
    /// </summary>
    /// <summary>
    /// 二塁カバーを <paramref name="pivot"/> に揃える（issue #2624）。陣形の表が打球の左右で決めた二塁カバーが別の野手なら外し、
    /// ピボットに二塁カバーが無ければ足す（一塁カバーの注入 #257 と同じ形）。ピボットがほかの動きで塞がっていれば足さない。表示専用。
    /// </summary>
    private static IReadOnlyList<FielderMove> SwapSecondBaseCover(PlayTimeline timeline, TimelinePoint second, FieldPosition pivot)
    {
        bool IsSecondCover(FielderMove m) => m.Task == FielderTask.CoverBase && Distance(m.To, second) < 1.0;
        var hasPivot = false;
        var hasOther = false;
        foreach (var m in timeline.Moves)
        {
            if (!IsSecondCover(m)) continue;
            if (m.Role == pivot) hasPivot = true; else hasOther = true;
        }
        if (hasPivot && !hasOther) return timeline.Moves;

        var moves = new List<FielderMove>(timeline.Moves.Count + 1);
        foreach (var m in timeline.Moves)
            if (!(IsSecondCover(m) && m.Role != pivot)) moves.Add(m);
        if (hasPivot) return moves;

        if (timeline.FielderStarts is not { } starts || !starts.TryGetValue(pivot, out var from)) return moves;
        var dist = Distance(from, second);
        if (dist < 0.5) return moves;
        var t0 = ContactAt + 0.35;
        var t1 = t0 + dist / Math.Max(4.0, new FielderAttributes().SprintSpeedMps);
        if (IsBusy(moves, pivot, t0, t1)) return moves;
        moves.Add(new FielderMove { Role = pivot, T0 = t0, T1 = t1, To = second, Task = FielderTask.CoverBase });
        return moves;
    }

    private static FieldPosition CoverRoleAt(PlayTimeline timeline, TimelinePoint at, FieldPosition fallback)
    {
        foreach (var m in timeline.Moves)
        {
            if (m.Task == FielderTask.CoverBase && Distance(m.To, at) < 1.0) return m.Role;
        }
        return fallback;
    }

    /// <summary>
    /// 併殺(6-4-3型)の送球連鎖を描く（設計書12 §2, F1 Slice 2。秒の組み方は issue
    /// double-play-throw-pace-and-second-out-call の案B+C+E）。既存の「野手→一塁」1本 Throw を、
    /// 「野手処理点→二塁→一塁」の2本 Throw に差し替える。結果不変・乱数不使用の表示専用。
    /// 内野ゴロ(!IsFly かつ既存の一塁送球あり)以外は何もせず元のタイムラインをそのまま返す。
    ///
    /// <para>秒は判定モデル（<see cref="BaserunningModel"/> の <c>ResolveDoublePlay</c>）と<b>同じ式</b>
    /// （<see cref="HomePlayResolver.ResolveThrowPath"/>）で組む＝処理点→二塁の握り替え・二塁→一塁の
    /// ピボット握り替え・中継球速・タッチが判定と絵で食い違わない。以前は握り替え固定0.15秒×2＋
    /// 一塁到達を打者到達へ強制アンカーしていたため、①送球が肩そのままの速さで飛び ②2本目が
    /// 打者到達までの余りを全部飛行時間に吸って極端に遅くなり ③すべての併殺が完全な同着（差0秒）に
    /// 見えていた（走力・肩・守備・打球の違いが絵に一切出ない）。</para>
    ///
    /// <para>二塁カバー（<paramref name="pivotSprintSpeedByRole"/>）の急ぎ度（issue
    /// fielder-leg-speed-by-distance）も引き直す。陣形ループの時点ではこの二塁送球がまだ存在せず、
    /// 期限が「一塁送球の決着＝ずっと後」へフォールバックして悠々と歩くため、球のほうが先にベースへ
    /// 着いていた（誰も居ないベースに球が飛ぶ絵）。</para>
    ///
    /// <para>打者のアウト判定（<see cref="JudgementKind.Out"/>, Label="打"）も、このプレーでは描かれない
    /// 「処理点→一塁の直接送球」の到達（<see cref="FieldingPlay.ThrowArriveSeconds"/>）ではなく、
    /// 実際に描いた2本目の到達へ差し替える（判定オーバーレイ／結果テキストが球より早く消える問題）。</para>
    ///
    /// <para>二塁封殺の一塁走者は、封殺（Force=true）判定の確定時刻（＝二塁送球の到達）だけを実際の
    /// 秒へ差し替え、走者のレッグそのものは弄らない（issue④・2026-08-27 監督判断）。フォースはタッチが
    /// 要らないので、実物の併殺と同じく「アウトが確定した後も走者はそのまま塁まで走り切る」絵になる
    /// （一塁フォースの打者走者と同じ扱い。3Dの演技選択は Force フラグで既に非タッチへ分岐済み）。</para>
    ///
    /// batterArriveAnchor=打者走者の一塁到達時刻[s]（食い違いのガードにのみ使う。Issue #301③と同じ
    /// <see cref="GuardAgainstVerdict"/> 方式＝物理を基本にし、確定判定と矛盾するときだけ寄せる）。
    /// coefficients=null なら既定係数（Unity 実プレーが使う C# 既定と同一、判定と同じ既定）。
    /// pivotSprintSpeedByRole=二塁カバー野手のスプリント速度[m/s]（Role→値。無ければ既定の走力で代用）。
    ///
    /// <para>batterOut=打者が実際にアウトか（既定true）。二塁は封殺できても一塁への転送が僅かに間に合わない
    /// 野選（FC, <c>BaserunningModel.ResolveDoublePlay</c> 分岐B）では false を渡す。この呼び出し元
    /// （<see cref="Game.GameEngine"/>）に来る時点で打者の「打」レッグ・判定は<b>常に一塁アウトとして
    /// 作られている</b>（<see cref="BuildBattedBall"/> は二塁封殺・野選の区別を知らない基礎解決の時点で
    /// 走るため）。false を渡すと、その既に作られたアウト判定・レッグを実際の秒・結果へ差し替える
    /// （さもないと野選が「打者も一塁アウト＝併殺成立」に見えてしまう）。</para>
    /// </summary>
    public static PlayTimeline AppendDoublePlayThrows(
        PlayTimeline timeline, FieldingPlay play, FieldGeometry field, double batterArriveAnchor,
        BaserunningCoefficients? coefficients = null,
        IReadOnlyDictionary<FieldPosition, double>? pivotSprintSpeedByRole = null, bool batterOut = true,
        IReadOnlyDictionary<FieldPosition, double>? pivotThrowSpeedByRole = null, bool relayToFirst = true,
        bool wildPivot = false, IReadOnlyDictionary<FieldPosition, int>? pivotTransferByRole = null)
    {
        // relayToFirst=false: 先の走者を二塁で封殺するだけ（issue #797）＝二塁→一塁の2本目を描かない。打者は一塁に生きる。
        // 野選（FC・batterOut=false）は、この先どの経路を通っても（3Uアンアシスト等でこの下の早期returnに
        // 掛かっても）「打」の誤アウトだけは必ず訂正する。BuildBattedBall は二塁封殺・野選の区別を知らず、
        // 打球の基礎解決（直接送球1本の前提）の時点で「打」を一塁アウトとして作ってしまっているため。
        // ここでは実際の際どさ（送球との秒差）が分からないので保守的にアウト判定だけ消す＝際どさが分かる
        // 経路（下の本処理）まで進めたら、際どければ「セーフ」演出へ差し替える。
        if (!batterOut) timeline = PatchFieldersChoiceBatterLeg(timeline, batterArriveAnchor, closeCall: false);

        if (play.IsFly || play.RangeM > FieldGeometry.OutfieldBoundaryM) return timeline; // 内野ゴロ以外は対象外

        // 既存の送球（野手→一塁）を1本だけ除去。無ければ差し替え不能なので元を返す。
        if (!TryRemoveFirstThrow(timeline, play, out var ball)) return timeline;

        var c = coefficients ?? new BaserunningCoefficients();
        var fieldPoint = FieldPointOf(play);                        // ロール終端＝実捕球点（Issue #301①）
        var second = BasePoint(field, "second");
        var first = BasePoint(field, "first");
        var arm = ThrowSpeedOf(play);                              // 処理野手の肩（Issue #301③）

        // 1本目（処理点→二塁）: 判定モデル（BaserunningModel.ResolveDoublePlay）と同じ入力・同じ式。
        var situation = new HomePlaySituation(
            new Core.Vector3D(fieldPoint.X, 0, fieldPoint.Z),
            play.FieldedAtSeconds ?? play.HangTimeSeconds, arm, play.FielderFielding);
        var pathToSecond = HomePlayResolver.ResolveThrowPath(situation, field.SecondBase, c);
        var releaseAt = ContactAt + pathToSecond.ReleaseAtSeconds;
        var secondArrive = ContactAt + pathToSecond.ArriveAtSeconds;

        // 送球の投げ手／受け手（Issue E1）。**併殺はここが最近傍マッチの壊れる場所**＝
        // 二塁の周りに遊撃手・二塁手・走者が同時に居るので、座標だけでは中継役を取り違える。
        // pivotRole はこの先の2本目の中継球速（issue⑦）にも使うため、ここで先に確定させる。
        // 二塁に入る野手は判定と同じ関数で、実際に捕った野手から決める（表のゾーン別担当は見ない・issue #2624）。
        var pivotRole = DoublePlayPivots.For(play.FielderRole);
        var coverMoves = SwapSecondBaseCover(timeline, second, pivotRole);
        var firstRole = CoverRoleAt(timeline, first, FieldPosition.FirstBase);

        // 2本目（二塁→一塁）: ピボット握り替え・タッチは判定と同じ式。中継球速は実際に二塁カバーへ
        // 入った野手の地肩（issue⑦。`RelayThrowSpeedMps` は本来カットマン専用の共通定数の流用だった＝
        // 二塁手/遊撃手の地肩が併殺成立率に一切効かない不整合があった）。渡されない/該当が無ければ
        // 従来の定数へフォールバック（帯を動かす変更なので判定側 BaserunningModel.ResolveDoublePlay と
        // 必ず同じ値を使う＝呼び出し側 GameEngine が同一のソースから両方へ渡す）。
        var pivotArm = pivotRole is { } pivotArmRole && pivotThrowSpeedByRole != null
            && pivotThrowSpeedByRole.TryGetValue(pivotArmRole, out var pArm) ? pArm : c.RelayThrowSpeedMps;
        var pivotSituation = new HomePlaySituation(
            field.SecondBase, pathToSecond.ArriveAtSeconds, pivotArm,
            // 握り替えは二塁で受けて投げる野手の値（issue #2616。判定側 BaserunningModel と同じ）。無ければ処理野手。
            pivotRole is { } pivotTrRole && pivotTransferByRole != null
            && pivotTransferByRole.TryGetValue(pivotTrRole, out var pTr) ? pTr : play.FielderFielding);
        var pivotTransfer = c.PivotTransferOverrideSeconds(pivotSituation.OutfielderFielding);
        var pathToFirst = HomePlayResolver.ResolveThrowPath(
            pivotSituation, field.FirstBase, c, transferSecondsOverride: pivotTransfer);
        var pivotAt = ContactAt + pathToFirst.ReleaseAtSeconds;
        var firstArrivePhysical = ContactAt + pathToFirst.ArriveAtSeconds + c.SecondForceTagSeconds;
        // 食い違いのガード（Issue #301③と同型）: 打者アウトが確定判定なら物理が打者到達より遅く見える
        // ときだけタッチの瞬間へ詰める。野選（batterOut=false）は逆＝物理が打者より先着して見える絵にせず
        // 走者到達の直後へ回す。物理下限（食い違いゼロの最速）はここが兼ねる。
        // 転送の悪送球（issue #2327 A2）: 打者が生きたのは送球が逸れたから＝転送は物理の秒のまま（打者の到達に寄せて待たせない）。
        // 打者アウトで物理が遅いときは、握り替えを縮めた最速まで詰め、それでも足りない分は打者の出足を遅らせる（issue #2574）。
        var (firstThrowStart, firstArrive) = wildPivot
            ? (ThrowStartForArrive(pivotAt, firstArrivePhysical, firstArrivePhysical), firstArrivePhysical)
            : GuardTransferToFirst(pivotAt, firstArrivePhysical, batterArriveAnchor, batterOut, secondArrive);

        // 一塁手が処理したゴロ（3-6-3）: 捕ってから走り出さず、止まって二塁へ投げ、投げ終えてから一塁へ戻って受ける
        // （issue #1853）。ゴロの処理で3U（自分でベースを踏む）として組まれた一塁手の運びは、球だけを差し替える
        // この関数では消えず、捕球の直後から一塁へ走りながら投げる絵になっていた。
        var moves = coverMoves;
        if (play.FielderRole == FieldPosition.FirstBase && play.UnassistedPutout)
        {
            (moves, firstRole) = ReturnFirstBasemanAfterThrow(
                timeline, moves, play, field, fieldPoint, releaseAt,
                relayToFirst ? firstArrive : batterArriveAnchor, relayToFirst, firstRole, pivotSprintSpeedByRole);
        }

        ball.Add(new BallSegment
        {
            Kind = BallSegmentKind.Throw, T0 = releaseAt, T1 = secondArrive,
            From = fieldPoint, To = second,
            FromRole = play.FielderRole, ToRole = pivotRole, ToBase = "second",
        });
        if (relayToFirst)
            ball.Add(new BallSegment
            {
                Kind = BallSegmentKind.Throw, T0 = firstThrowStart, T1 = firstArrive,
                From = second, To = first,
                FromRole = pivotRole, ToRole = firstRole, ToBase = "first",
            });

        // 二塁カバーの急ぎ度を、実際に描いた二塁送球の到達へ引き直す（issue③・fielder-leg-speed-by-distance
        // と同じ式）。陣形ループはこの二塁送球がまだ無い時点で急ぎ度を決めており、期限がここへ届かず
        // 決着（＝ずっと後）へフォールバックして悠々と歩いてしまう＝球のほうが先にベースへ着く。
        if (pivotRole is { } pr)
        {
            var speed = Math.Max(4.0, pivotSprintSpeedByRole != null
                && pivotSprintSpeedByRole.TryGetValue(pr, out var sp) ? sp : new FielderAttributes().SprintSpeedMps);
            moves = RepaceCoverLeg(timeline, moves, pr, second, secondArrive, speed);
        }

        // 二塁封殺の判定時刻を走者到達ではなく実際の送球到達へ差し替える（Issue #328①）。フォース
        // （このレッグは常に Force=true・BaserunningModel.ResolveDoublePlay 参照）はタッチが要らないので、
        // 判定確定後も走者は塁まで走り切る絵のまま（issue double-play-throw-pace-and-second-out-call ④・
        // 2026-08-27 監督判断）＝一塁フォースの打者走者と同じ扱い（弄るのは判定時刻だけでレッグは弄らない）。
        var runners = timeline.Runners;
        var judgements = timeline.Judgements;
        judgements = RetimeRunnerJudgement(timeline.Runners, judgements, second, secondArrive, outAtEnd: true, outJudgementOnly: true);

        double resolvedAt;
        if (batterOut)
        {
            // 打者のアウト判定（issue③）: 描かれない直接送球ではなく、実際に描いた2本目の到達へ合わせる。
            judgements = RetimeBatterOut(judgements, firstArrive);

            // 結果確定時刻（issue⑤）: 判定オーバーレイと同じく、描かれない直接送球の到達
            // （ResolvedAt は元々 forceOutAt=ContactAt+ThrowArriveSeconds のまま）ではなく、
            // 実際に描いた2本目の到達に合わせる。結果テキスト（PlaybackDisplaySync.ResultShowTime）が
            // 判定オーバーレイと同じ「打」Out判定の存在をゲートにこの値を読むため、判定側だけ直すと
            // テロップは直らない（表示専用フィールド・帯/digestの対象外）。
            resolvedAt = firstArrive;
        }
        else
        {
            // 野選（FC）: 冒頭の PatchFieldersChoiceBatterLeg で既にアウト判定は消してある（安全側）。
            // ここでは実際の際どさ（判定の物理下限＝打者到達に対する勝敗マージン。GuardAgainstVerdict
            // 適用前）が分かるので、際どければ「セーフ」演出へ格上げする＝際どくない（守備が大差で負けた）
            // 野選まで毎回演出を出さない（通常の内野安打と同じ出し分け規約, batterCloseCall 参照）。
            // 一塁へ転送しない（先の走者の封殺だけ）なら打者の際どさは無い（issue #797）
            var fcCloseCall = relayToFirst
                && Math.Abs(firstArrivePhysical - batterArriveAnchor) < c.CloseCallMarginSeconds;
            if (fcCloseCall)
            {
                var updatedRunners = new List<RunnerLeg>(runners.Count);
                foreach (var r in runners)
                    updatedRunners.Add(r.Label == "打" ? r with { CloseCall = true } : r);
                runners = updatedRunners;
                judgements = new List<JudgementEvent>(judgements)
                {
                    new() { Label = "打", T = batterArriveAnchor, Kind = JudgementKind.Safe, CloseCall = true },
                };
            }

            // 結果確定時刻: 打者がセーフで生きる結果なので、送球の到達ではなく走者自身の到達を使う
            // （PlaybackDisplaySync.ResultShowTime の「打者がセーフで生きる結果は走者到達まで待つ」と同じ規約。
            // 冒頭の Patch で既に同じ値をセット済みだが、Ball/Moves と一緒に with で返すため明示する）。
            resolvedAt = batterArriveAnchor;
        }

        var duration = Math.Max(timeline.Duration, (relayToFirst ? firstArrive : secondArrive) + 1.0);
        var built = timeline with
        {
            Ball = ball, Moves = moves, Duration = duration, Runners = runners, Judgements = judgements,
            ResolvedAt = resolvedAt,
        };
        return batterOut && relayToFirst && !wildPivot ? DelayBatterArrival(built, firstArrive) : built;
    }

    /// <summary>
    /// 一塁手が処理した併殺（3-6-3・二塁封殺だけ・野選）で、一塁手の動きを組み直す（issue #1853・表示専用）。
    /// 3U として組まれた「捕球から一塁へ運ぶ」レッグを外し（捕球点で <paramref name="releaseAt"/> まで止まって投げる）、
    /// リリースのあと一塁へ戻るレッグを足す。転送の到達（<paramref name="receiveDeadline"/>）までに
    /// 脚力で着けない（深い位置で捕った）ときは、実際の 3-6-1 と同じく投手が一塁カバーに入って受ける。
    /// 戻り値の Receiver は一塁で受ける野手（球の受け手 <c>ToRole</c> と必ず同じにする）。
    /// 3U のレッグが無い（捕球点が既に一塁ベース上）なら何も変えない。判定の秒は読まない・動かさない。
    /// </summary>
    private static (IReadOnlyList<FielderMove> Moves, FieldPosition Receiver) ReturnFirstBasemanAfterThrow(
        PlayTimeline timeline, IReadOnlyList<FielderMove> moves, FieldingPlay play, FieldGeometry field,
        TimelinePoint fieldPoint, double releaseAt, double receiveDeadline, bool relayToFirst,
        FieldPosition receiver, IReadOnlyDictionary<FieldPosition, double>? sprintByRole)
    {
        var fieldedAt = ContactAt + (play.FieldedAtSeconds ?? play.HangTimeSeconds);
        var kept = new List<FielderMove>(moves.Count);
        var removed = false;
        foreach (var m in moves)
        {
            if (m.Role == FieldPosition.FirstBase && m.Task == FielderTask.CoverBase && m.T0 >= fieldedAt - 1e-6)
            {
                removed = true;
                continue;
            }
            kept.Add(m);
        }
        if (!removed) return (moves, receiver);

        double SprintOf(FieldPosition role)
            => Math.Max(4.0, sprintByRole != null && sprintByRole.TryGetValue(role, out var sp)
                ? sp : new FielderAttributes().SprintSpeedMps);

        var first = BasePoint(field, "first");
        var stand = FielderPositionAt(timeline with { Moves = kept }, FieldPosition.FirstBase, releaseAt);
        var t0 = releaseAt + ThrowRecoverSeconds;
        var dist = Distance(stand, first);
        var speed = SprintOf(FieldPosition.FirstBase);
        var makesIt = t0 + dist / speed <= receiveDeadline - ReceiverSetSeconds;

        if (dist < 0.5) return (kept, FieldPosition.FirstBase);   // 捕球点が既にベースの上＝戻る必要が無い

        if (!relayToFirst)
        {
            // 一塁へ転送しない（二塁封殺だけ）: 間に合うなら戻る。間に合わなければ受ける人も居ないので動かさない
            if (makesIt && !IsBusy(kept, FieldPosition.FirstBase, t0, receiveDeadline))
                kept.Add(new FielderMove
                {
                    Role = FieldPosition.FirstBase, T0 = t0, T1 = CoverLegEnd(t0, dist, receiveDeadline, speed),
                    To = first, Task = FielderTask.CoverBase,
                });
            return (kept, receiver);
        }

        if (makesIt && !IsBusy(kept, FieldPosition.FirstBase, t0, receiveDeadline))
        {
            kept.Add(new FielderMove
            {
                Role = FieldPosition.FirstBase, T0 = t0, T1 = CoverLegEnd(t0, dist, receiveDeadline, speed),
                To = first, Task = FielderTask.CoverBase,
            });
            return (kept, FieldPosition.FirstBase);
        }

        // 一塁手は戻り切れない: 投手が一塁カバーに入る（陣形は3Uの前提で投手カバーを作っていない）
        var coverTo = FirstBaseCoverPoint(field, fieldPoint);
        var pt0 = ContactAt + 0.35;
        var pFrom = FielderPositionAt(timeline with { Moves = kept }, FieldPosition.Pitcher, pt0);
        var pDist = Distance(pFrom, coverTo);
        var pSpeed = SprintOf(FieldPosition.Pitcher);
        var pt1 = CoverLegEnd(pt0, pDist, receiveDeadline, pSpeed);
        if (pDist >= 0.5 && pt1 <= receiveDeadline - ReceiverSetSeconds && !IsBusy(kept, FieldPosition.Pitcher, pt0, pt1))
        {
            kept.Add(new FielderMove
            {
                Role = FieldPosition.Pitcher, T0 = pt0, T1 = pt1, To = coverTo, Task = FielderTask.CoverBase,
            });
            return (kept, FieldPosition.Pitcher);
        }

        // 投手も間に合わない（まれ）: 一塁手が全力で戻る。到達が球より遅れても判定の秒は絵で覆さない
        kept.Add(new FielderMove
        {
            Role = FieldPosition.FirstBase, T0 = t0, T1 = t0 + dist / speed, To = first, Task = FielderTask.CoverBase,
        });
        return (kept, FieldPosition.FirstBase);
    }

    /// <summary>
    /// 併殺の代替ルート（二塁/三塁/本塁の自己フォース, issue #1549・Q31）の送球連鎖を描く。既存の
    /// 「野手→一塁」1本 Throw を、「処理点→対象塁（自己フォース, Carry）→一塁（自己送球, Throw）」の2本に
    /// 差し替える。結果不変・乱数不使用の表示専用。判定モデル（<see cref="BaserunningModel"/> の
    /// <c>ResolveDoublePlaySelfForce</c>）と<b>同じ入力</b>で秒を組む＝<see cref="AppendDoublePlayThrows"/> と同じ設計。
    /// 自分で運ぶ一段目は <see cref="BaserunningModel.SelfForceRunSeconds"/>（本人の脚）、二段目の自己送球と
    /// 運ばない経路（遠い本塁＝捕手へ送球）は <see cref="HomePlayResolver.ResolveThrowPath"/> の式。
    ///
    /// <para>一段目（処理点→対象塁）は送球ではなく<see cref="BallSegmentKind.Carry"/>（グラブに収めたまま
    /// 走ってベースを踏む）＝<see cref="FieldingPlay.UnassistedPutout"/>（3U）と同じ表現。二段目（対象塁→
    /// 一塁）は同じ野手がそのまま投げる自己送球（中継〈ピボット〉なし＝<see cref="AppendDoublePlayThrows"/>の
    /// ような2人目の受け手・地肩差し替えは不要）。</para>
    ///
    /// targetBase=対象塁（2=二塁自己フォース＝6-6-3/4-4-3／3=三塁自己フォース／4=本塁自己フォース）。
    /// 呼び出し元は <see cref="RunnerMove.SelfForceDoublePlayLead"/> が立った move の <c>ToBase</c> を
    /// そのまま渡す。batterOut=打者が実際にアウトか（<see cref="AppendDoublePlayThrows"/> と同じ意味・
    /// 同じ既定true。対象塁は封殺できても一塁への転送がわずかに間に合わない野選では false）。
    /// wildRelay=一塁への送球が逸れた（issue #3568）: 間に合わなかったのではないので、打者より遅く着かせる遅らせを掛けない。
    /// </summary>
    public static PlayTimeline AppendSelfForceDoublePlayThrows(
        PlayTimeline timeline, FieldingPlay play, FieldGeometry field, double batterArriveAnchor,
        int targetBase, BaserunningCoefficients? coefficients = null, bool batterOut = true, bool relayToFirst = true,
        double? selfForceSprintSpeedMps = null, bool wildRelay = false)
    {
        // relayToFirst=false: 対象塁を踏むだけで一塁へは投げない（issue #797）。打者は一塁に生きる。
        if (!batterOut) timeline = PatchFieldersChoiceBatterLeg(timeline, batterArriveAnchor, closeCall: false);

        if (play.IsFly || play.RangeM > FieldGeometry.OutfieldBoundaryM) return timeline; // ゲート自体が内野ゴロ限定（Q31）＝保守的に同じ条件

        // 既存の送球（野手→一塁）を1本だけ除去。無ければ差し替え不能なので元を返す（AppendDoublePlayThrows と同型）。
        if (!TryRemoveFirstThrow(timeline, play, out var ball)) return timeline;

        var c = coefficients ?? new BaserunningCoefficients();
        var fieldPoint = FieldPointOf(play);
        var arm = ThrowSpeedOf(play);
        var fieldedAtSeconds = play.FieldedAtSeconds ?? play.HangTimeSeconds;
        var first = BasePoint(field, "first");
        var firstRole = CoverRoleAt(timeline, first, FieldPosition.FirstBase);

        var force = targetBase switch
        {
            2 => HomePlayResolver.SecondForceParams(field, c), // 二塁の自己フォース（issue #1549）。タッチの
                                                                // 物理は標準の二塁封殺と同じ係数を共用する。
            3 => HomePlayResolver.ThirdForceParams(field, c),
            _ => HomePlayResolver.HomeForceParams(c),
        };
        var targetPt = targetBase switch
        {
            2 => BasePoint(field, "second"),
            3 => BasePoint(field, "third"),
            _ => Home,
        };
        var targetBaseName = targetBase switch { 2 => "second", 3 => "third", _ => "home" };

        // 一段目（処理点→対象塁）: 送球ではなく自分で運ぶ（UnassistedPutout と同じ Carry 表現）。握り替えなし
        // （transferSecondsOverride: 0.0）。自分で運ぶ経路では下で SelfForceRunSeconds（本人の脚）の秒に上書きする。
        var situation = new HomePlaySituation(
            new Core.Vector3D(fieldPoint.X, 0, fieldPoint.Z), fieldedAtSeconds, arm, play.FielderFielding);
        var pathToTarget = HomePlayResolver.ResolveThrowPath(situation, force.TargetPoint, c, transferSecondsOverride: 0.0);
        var carryStart = ContactAt + pathToTarget.ReleaseAtSeconds;
        var targetArrive = ContactAt + pathToTarget.ArriveAtSeconds;

        // 本塁から遠い投手（マウンド付近で捕った等）は自分で運ばない＝捕手へ投げ、捕手が本塁を踏んで一塁へ投げる
        // （issue #830: 17m 先から運んで踏む絵＝秒速32mで走っていた）。こちらは送球の秒（ResolveThrowPath）のまま。
        var carried = targetBase != 4 || Distance(fieldPoint, targetPt) <= SelfForceCarryMaxM;
        // 自分で運んで踏む場合の到達は、判定（BaserunningModel.SelfForceArriveAtBaseSeconds・issue #1273）と同じく
        // <b>処理した本人の脚</b>で処理点→対象塁を走る秒。送球の秒（肩の速さ）で描くと 5.6m を 0.18秒（秒速31m）で
        // 運ぶことになり、3D の野手が走り込めずにその場で立ったまま塁でアウトになる（issue #1549 の撮影で発覚。
        // 判定の秒ともずれていた）。
        var sprint = selfForceSprintSpeedMps ?? c.SelfForceFielderSprintSpeedMps;
        // 塁へ走りながら捕った勢い（判定 SelfForceArriveAtBaseSeconds と同じ値）。
        var runUp = BaserunningModel.SelfForceRunUpMps(
            play.RunVelocityAfterCatch, new Core.Vector3D(fieldPoint.X, 0, fieldPoint.Z), force.TargetPoint, c);
        if (carried)
        {
            var runM = Math.Sqrt((fieldPoint.X - force.TargetPoint.X) * (fieldPoint.X - force.TargetPoint.X)
                                 + (fieldPoint.Z - force.TargetPoint.Z) * (fieldPoint.Z - force.TargetPoint.Z));
            carryStart = ContactAt + fieldedAtSeconds;
            targetArrive = carryStart + BaserunningModel.SelfForceRunSeconds(runM, sprint, c, runUp);
        }
        var relayRole = carried ? play.FielderRole : FieldPosition.Catcher;
        ball.Add(carried
            ? new BallSegment
            {
                Kind = BallSegmentKind.Carry, T0 = carryStart, T1 = targetArrive,
                From = fieldPoint, To = targetPt,
                FromRole = play.FielderRole, ToRole = play.FielderRole, ToBase = targetBaseName,
            }
            : new BallSegment
            {
                Kind = BallSegmentKind.Throw, T0 = carryStart, T1 = targetArrive,
                From = fieldPoint, To = targetPt,
                FromRole = play.FielderRole, ToRole = FieldPosition.Catcher, ToBase = targetBaseName,
            });

        // 二段目（対象塁→一塁）: 同じ野手がそのまま投げる自己送球（中継なし）。起点は対象塁。時刻は下のとおり
        // 自分で運んだ場合は対象塁へ着いた時刻、運ばない場合だけ捕球時刻（ResolveDoublePlaySelfForce 参照）、握り替えは
        // 自己フォース専用の DoublePlaySelfForceRelayTransferSeconds。
        // 自分で運んだ場合の起点は判定（ResolveDoublePlaySelfForce・issue #1273）と同じく<b>対象塁へ着いた時刻</b>
        // （本人の脚で走った到達）。捕球時刻を起点にすると、運びを脚の秒にしたぶん一塁への送球が詰まって
        // 秒速40mを超える（issue #1549）。運ばない場合（遠い本塁＝捕手へ送球）は従来どおり捕球時刻。
        var relayFrom = carried ? targetArrive - ContactAt : fieldedAtSeconds;
        var selfForceSituation = new HomePlaySituation(force.TargetPoint, relayFrom, arm, play.FielderFielding);
        var pathToFirst = HomePlayResolver.ResolveThrowPath(
            selfForceSituation, field.FirstBase, c, transferSecondsOverride: BaserunningModel.SelfForceRelayTransferSeconds(
                carried ? play.FielderRole : null, targetBase, relayFrom - fieldedAtSeconds, c));
        // 自分で運ぶときは、判定も絵も握り替えの起点は<b>対象塁へ着いた時刻</b>（relayFrom）。
        // 下限 Math.Max(…, targetArrive) が実際に効くのは、遠い本塁で捕手へ投げる経路（起点が捕球時刻のまま）だけで、
        // そこでは対象塁への到達を待たないと「まだベースへ向かっている絵なのに一塁へ投げ始めている」順序矛盾になる
        // （実測3000試合1573件中2件・最大0.061秒の逆転）。判定の到達秒（firstArrive）はそのまま（結果不変）、
        // 表示だけ「対象塁へ着くまでは投げ始めない」下限で詰める（GuardAgainstVerdict と同型の表示専用ガード）。
        var throwStart = Math.Max(ContactAt + pathToFirst.ReleaseAtSeconds, targetArrive);
        var firstArrivePhysical = ContactAt + pathToFirst.ArriveAtSeconds + c.SecondForceTagSeconds;
        var (firstThrowStart, firstArrive) = wildRelay
            ? (throwStart, firstArrivePhysical)
            : GuardTransferToFirst(throwStart, firstArrivePhysical, batterArriveAnchor, batterOut, targetArrive);

        if (relayToFirst)
            ball.Add(new BallSegment
            {
                Kind = BallSegmentKind.Throw, T0 = firstThrowStart, T1 = firstArrive,
                From = targetPt, To = first,
                FromRole = relayRole, ToRole = firstRole, ToBase = "first",
            });

        // 対象走者（三塁/本塁で自己フォースされた走者）の判定時刻を、実際に描いた到達（targetArrive）へ
        // 差し替える（AppendDoublePlayThrows の二塁封殺パッチと同型）。フォースはタッチが要らないので、
        // 判定確定後も走者は塁まで走り切る絵のまま（レッグそのものは弄らない）。
        var runners = timeline.Runners;
        var judgements = timeline.Judgements;
        judgements = RetimeRunnerJudgement(timeline.Runners, judgements, targetPt, targetArrive, outAtEnd: true, outJudgementOnly: true);

        double resolvedAt;
        if (batterOut)
        {
            // 打者のアウト判定: 描かれない直接送球ではなく、実際に描いた2本目の到達へ合わせる。
            judgements = RetimeBatterOut(judgements, firstArrive);
            resolvedAt = firstArrive;
        }
        else
        {
            // 野選（FC）: 冒頭の PatchFieldersChoiceBatterLeg で既にアウト判定は消してある（安全側）。
            // 際どければ「セーフ」演出へ格上げする（AppendDoublePlayThrows と同じ出し分け規約）。
            var fcCloseCall = relayToFirst
                && Math.Abs(firstArrivePhysical - batterArriveAnchor) < c.CloseCallMarginSeconds;
            if (fcCloseCall)
            {
                var updatedRunners = new List<RunnerLeg>(runners.Count);
                foreach (var r in runners)
                    updatedRunners.Add(r.Label == "打" ? r with { CloseCall = true } : r);
                runners = updatedRunners;
                judgements = new List<JudgementEvent>(judgements)
                {
                    new() { Label = "打", T = batterArriveAnchor, Kind = JudgementKind.Safe, CloseCall = true },
                };
            }
            resolvedAt = batterArriveAnchor;
        }

        // 受け手の一塁カバーは、除いた直接送球（もっと遅く着く）を期限に歩いている＝二段目の到達へ急ぎ度を引き直す。
        var moves = relayToFirst && firstRole is { } fr
            ? RepaceCoverLeg(timeline, timeline.Moves, fr, first, firstArrive, new FielderAttributes().SprintSpeedMps)
            : timeline.Moves;
        if (carried)
        {
            moves = WithCarryLeg(timeline, moves, play.FielderRole, targetPt, carryStart, targetArrive, ball, sprint, runUp);
            if (targetBase != 4) moves = YieldBag(timeline, moves, play.FielderRole, targetPt);   // 本塁は捕手が立つ場所
        }
        var duration = Math.Max(timeline.Duration, (relayToFirst ? firstArrive : targetArrive) + 1.0);
        var built = timeline with
        {
            Ball = ball, Moves = moves, Duration = duration, Runners = runners, Judgements = judgements, ResolvedAt = resolvedAt,
        };
        return batterOut && relayToFirst ? DelayBatterArrival(built, firstArrive) : built;
    }

    /// <summary>
    /// 併殺の代替ルート（一塁手の自己フォース→二塁タッチ, issue 3-6-tag-double-play）の送球連鎖を描く。
    /// 既存の「野手→一塁」1本の送球/保持運びを、「処理点→一塁（自己フォース, Carry）→二塁（送球, Throw）」
    /// の2本に差し替える。結果不変・乱数不使用の表示専用。判定モデル
    /// （<see cref="Game.BaserunningModel"/> の <c>ResolveDoublePlayFirstBaseTag</c>）と<b>同じ入力・同じ式</b>
    /// で秒を組む（一段目の運びは <see cref="BaserunningModel.SelfForceRunSeconds"/>＝本人の脚、二段目は
    /// <see cref="HomePlayResolver.ResolveThrowPath"/>）＝<see cref="AppendSelfForceDoublePlayThrows"/>
    /// と同じ設計だが、対象の向きが逆（打者を一塁で自己フォース→一塁走者を二塁でタッチ）。
    ///
    /// <para>一段目（処理点→一塁）は送球ではなく<see cref="BallSegmentKind.Carry"/>（グラブに収めたまま走って
    /// ベースを踏む）＝<see cref="FieldingPlay.UnassistedPutout"/>（3U）と同じ表現。二段目（一塁→二塁）は同じ
    /// 野手がそのまま投げる自己送球（中継〈ピボット〉なし）。二塁はフォースでなくタッチプレーだが、
    /// レッグ・判定の描き方自体は <see cref="AppendDoublePlayThrows"/> の二塁封殺パッチと同型（タッチ秒は
    /// 判定モデルと同じ <see cref="BaserunningCoefficients.SecondTagSeconds"/> を使う）。</para>
    ///
    /// runnerOut=一塁走者が実際に二塁でアウトか（判定モデルの戻り値どおり。false＝タッチ失敗で走者セーフ）。
    /// 打者はこの代替では常にアウト（選ばれるのは自己フォースが確実な場面だけ＝判定モデルのA-1ゲート）。
    /// </summary>
    public static PlayTimeline AppendFirstBaseSelfForceTagThrows(
        PlayTimeline timeline, FieldingPlay play, FieldGeometry field,
        BaserunningCoefficients? coefficients = null, bool runnerOut = true, double? selfForceSprintSpeedMps = null)
    {
        if (play.IsFly || play.RangeM > FieldGeometry.OutfieldBoundaryM) return timeline; // ゲート自体が内野ゴロ限定（issue 3-6-tag-double-play）＝保守的に同じ条件

        // 既存の送球（野手→一塁）を1本だけ除去。無ければ差し替え不能なので元を返す（AppendSelfForceDoublePlayThrows と同型）。
        if (!TryRemoveFirstThrow(timeline, play, out var ball)) return timeline;

        var c = coefficients ?? new BaserunningCoefficients();
        var fieldPoint = FieldPointOf(play);
        var arm = ThrowSpeedOf(play);
        var fieldedAtSeconds = play.FieldedAtSeconds ?? play.HangTimeSeconds;
        var first = BasePoint(field, "first");
        var second = BasePoint(field, "second");
        var secondRole = CoverRoleAt(timeline, second, FieldPosition.SecondBase);

        // 一段目（処理点→一塁）: 送球ではなく自分で運ぶ（UnassistedPutout と同じ Carry 表現）。握り替えなし
        // （その場でベースへ踏み込むだけ）。
        // 判定（ResolveDoublePlayFirstBaseTag・issue #1273）と同じく本人の脚で走り込む秒（issue #1549。送球の秒で
        // 描くと一瞬で一塁に着く＝判定ともずれる）。
        var sprint = selfForceSprintSpeedMps ?? c.SelfForceFielderSprintSpeedMps;
        var runToFirstM = Math.Sqrt((fieldPoint.X - field.FirstBase.X) * (fieldPoint.X - field.FirstBase.X)
                                    + (fieldPoint.Z - field.FirstBase.Z) * (fieldPoint.Z - field.FirstBase.Z));
        var carryStart = ContactAt + fieldedAtSeconds;
        var runUp = BaserunningModel.SelfForceRunUpMps(
            play.RunVelocityAfterCatch, new Core.Vector3D(fieldPoint.X, 0, fieldPoint.Z), field.FirstBase, c);
        var atFirstSeconds = fieldedAtSeconds + BaserunningModel.SelfForceRunSeconds(runToFirstM, sprint, c, runUp);
        var firstArrive = ContactAt + atFirstSeconds + c.FirstForceTagSeconds;

        ball.Add(new BallSegment
        {
            Kind = BallSegmentKind.Carry, T0 = carryStart, T1 = firstArrive,
            From = fieldPoint, To = first,
            FromRole = play.FielderRole, ToRole = play.FielderRole, ToBase = "first",
        });

        // 二段目（一塁→二塁）: 同じ野手がそのまま投げる自己送球（中継なし）。起点は一塁ベース・時刻は<b>一塁へ着いた時刻</b>
        // （atFirstSeconds＝本人の脚で走った到達。判定 ResolveDoublePlayFirstBaseTag と同じ）、
        // 握り替えは自己フォース専用の DoublePlaySelfForceRelayTransferSeconds。
        var selfForceSituation = new HomePlaySituation(field.FirstBase, atFirstSeconds, arm, play.FielderFielding);
        var pathToSecond = HomePlayResolver.ResolveThrowPath(
            selfForceSituation, field.SecondBase, c, transferSecondsOverride: c.DoublePlaySelfForceRelayTransferSeconds);
        // 判定モデルの握り替え起点は一段目と同じ捕球時刻（一塁到達＝firstArrive を待たない）なので、表示だけ
        // 「一塁へ着くまでは投げ始めない」下限で詰める（AppendSelfForceDoublePlayThrows と同型のガード）。
        var throwStartPhysical = Math.Max(ContactAt + pathToSecond.ReleaseAtSeconds, firstArrive);
        var flightSeconds = pathToSecond.ArriveAtSeconds - pathToSecond.ReleaseAtSeconds;
        // 物理の到達（タッチ込み）。投げ始めを一塁へ着くまで待たせたぶんは到達も後ろへずらす（飛ぶ時間は物理のまま）。
        var secondArrivePhysical = Math.Max(ContactAt + pathToSecond.ArriveAtSeconds, throwStartPhysical + flightSeconds)
            + c.SecondTagSeconds;

        // 一塁走者の二塁へのレッグ（判定の結末と同じ向きのもの）。到達は判定の時計（出足の遅れ込み・issue #2618）。
        var runners = timeline.Runners;
        var r1LegIndex = -1;
        for (var i = 0; i < runners.Count; i++)
        {
            var leg = runners[i];
            if (leg.Label == "打" || Distance(leg.To, second) >= 0.5 || leg.OutAtEnd != runnerOut) continue;
            r1LegIndex = i;
            break;
        }

        // 送球の到達は判定と矛盾させない（issue #2618）: セーフなら走者の到着より後、アウトなら走者の到着までに
        // タッチを済ませる（投げ始めより前へは詰めない）。それでも間に合わないアウトは走者の出足を遅らせて揃える。
        var secondArrive = secondArrivePhysical;
        double? runnerDelay = null;
        if (r1LegIndex >= 0)
        {
            // 投げ始めは一塁を踏んでから＝物理の到達より前へは詰められない（earliest＝物理）。
            var runnerArrive = runners[r1LegIndex].T1;
            secondArrive = GuardAgainstVerdict(secondArrivePhysical, secondArrivePhysical, runnerArrive, runnerOut);
            if (runnerOut && secondArrive > runnerArrive + 1e-9) runnerDelay = secondArrive - runnerArrive;
        }
        // セーフで後ろへ回したぶんは投げ始めへ回す（飛ぶ時間は物理のまま・issue #1748 と同じ）。
        var throwStart = ThrowStartForArrive(throwStartPhysical, secondArrivePhysical, secondArrive);

        ball.Add(new BallSegment
        {
            Kind = BallSegmentKind.Throw, T0 = throwStart, T1 = secondArrive,
            From = first, To = second,
            FromRole = play.FielderRole, ToRole = secondRole, ToBase = "second",
        });

        // 打者のアウト判定: 自己フォース（一塁への Carry）の到達へ合わせる（この代替では打者は常にアウト）。
        var judgements = timeline.Judgements;
        judgements = RetimeBatterOut(judgements, firstArrive);

        // 一塁走者の判定時刻: アウトはタッチの瞬間（描いた送球の到達）、セーフは走者が二塁へ着いた瞬間（issue #2618。
        // 以前はセーフも球の到達へ書き換えていた＝走者が着いてからしばらく後に「セーフ」が出ていた）。乱数不使用・絵のみ。
        if (r1LegIndex >= 0)
        {
            var leg = runners[r1LegIndex];
            if (runnerDelay is { } d)
            {
                var updatedRunners = new List<RunnerLeg>(runners);
                updatedRunners[r1LegIndex] = leg with { T0 = leg.T0 + d, T1 = leg.T1 + d };
                runners = updatedRunners;
            }
            var judgedAt = runnerOut ? secondArrive : runners[r1LegIndex].T1;
            judgements = RetimeRunnerJudgement(timeline.Runners, judgements, second, judgedAt, outAtEnd: runnerOut, outJudgementOnly: false);
        }
        // 受け手の二塁カバーは、除いた直接送球（もっと遅く着く）を期限に歩いている＝二段目の到達へ急ぎ度を引き直す。
        var moves = secondRole is { } sr
            ? RepaceCoverLeg(timeline, timeline.Moves, sr, second, secondArrive, new FielderAttributes().SprintSpeedMps)
            : timeline.Moves;
        moves = WithCarryLeg(timeline, moves, play.FielderRole, first, carryStart, firstArrive, ball, sprint, runUp);
        var duration = Math.Max(timeline.Duration, Math.Max(secondArrive, runners.Max(r => r.T1)) + 1.0);
        // 一塁を踏むのが打者の到達より遅い際どいアウトは、打者の出足を遅らせて揃える（ほかの併殺の形と同じ・issue #2574）。
        return DelayBatterArrival(timeline with
        {
            Ball = ball, Moves = moves, Duration = duration, Runners = runners, Judgements = judgements,
            ResolvedAt = firstArrive,
        }, firstArrive);
    }

    /// <summary>
    /// 中継野手を「捕球点と送球先を結ぶ直線上」の <paramref name="point"/>（判定の <c>ThrowPath.CutoffPoint</c> と同じ位置）へ
    /// 引き直す。陣形は送球先を知らず中継役の行き先を一律「二塁」にしている（打球と二塁の中間点）ので、
    /// 本塁・三塁へ送る連鎖では絵の中継が送球線から外れていた。人は変えない（陣形が決めた中継役のまま）。
    /// 出足・歩速は陣形が決めたもの（出発時刻 T0・移動の速さ）を保ち、行き先だけを替える。表示専用。
    /// </summary>
    private static PlayTimeline AimCutoffAtThrowLine(PlayTimeline timeline, TimelinePoint point)
    {
        var moves = new List<FielderMove>(timeline.Moves);
        var outIdx = moves.FindIndex(m => m.Task == FielderTask.Cutoff);
        if (outIdx < 0) return timeline;
        var outMove = moves[outIdx];
        if (timeline.FielderStarts is null || !timeline.FielderStarts.TryGetValue(outMove.Role, out var post)) return timeline;
        // 惜しい打球へ寄るレッグ（Chase）を挟んだ野手は、そのレッグの終端から中継へ向かう。
        for (var i = outIdx - 1; i >= 0; i--)
        {
            if (moves[i].Role != outMove.Role) continue;
            post = moves[i].To;
            break;
        }

        var oldDist = Distance(post, outMove.To);
        var oldSeconds = outMove.T1 - outMove.T0;
        if (oldDist < 1e-6 || oldSeconds < 1e-6) return timeline;
        var pace = oldDist / oldSeconds;

        var newDist = Distance(post, point);
        var newT1 = outMove.T0 + Math.Max(newDist / pace, 0.05);
        moves[outIdx] = outMove with { To = point, T1 = newT1 };

        // 決着後の定位置復帰（同じ役の2本目）: 起点が変わるので、同じ速さで戻る長さへ引き直す。
        var backIdx = moves.FindIndex(outIdx + 1, m => m.Task == FielderTask.Cutoff && m.Role == outMove.Role);
        if (backIdx >= 0)
        {
            var back = moves[backIdx];
            var oldBackDist = Distance(outMove.To, back.To);
            var oldBackSeconds = back.T1 - back.T0;
            var newBackDist = Distance(point, back.To);
            if (newBackDist < 0.5)
            {
                moves.RemoveAt(backIdx);
            }
            else if (oldBackDist > 1e-6 && oldBackSeconds > 1e-6)
            {
                var rt0 = Math.Max(back.T0, newT1 + 0.3);
                moves[backIdx] = back with { T0 = rt0, T1 = rt0 + newBackDist / (oldBackDist / oldBackSeconds) };
            }
        }
        return timeline with { Moves = moves };
    }

    /// <summary>
    /// タイムラインに既に置かれている中継(カットオフ)野手の位置（<see cref="FielderTask.Cutoff"/>）を返す。
    /// 中継送球のボール経由点と野手の立ち位置を**単一の座標ソース**にするために使う（#136）。
    /// 陣形ルールにカットオフ割当が無い/野手が既にその場にいて移動が発生しない場合は null。
    /// </summary>
    private static TimelinePoint? FindCutoffFielderPoint(PlayTimeline timeline)
    {
        foreach (var m in timeline.Moves)
        {
            if (m.Task == FielderTask.Cutoff) return m.To;
        }
        return null;
    }

    /// <summary>
    /// バックホーム（本塁クロスプレー）の送球連鎖を描く（設計書12 §3, F2 Slice D）。
    /// 外野処理点→(中継 or 直接)→本塁の Throw と「本塁へ突っ込む／タッチアウト」実況を追加する。
    /// 結果不変・乱数不使用の表示専用。homeArriveAnchor=本塁での決着時刻（憤死走者レッグの終端）。
    ///
    /// 中継しきい値・投げ始め・理論カットマン位置・握り替えは**エンジンが本塁の生死を決めたのと同じ
    /// <see cref="HomePlayResolver.ResolveThrowPath"/>・同じ係数**から取り、各レッグの所要は**実際に描く
    /// 距離÷肩**で出す（＝画面上の送球速度が常に肩どおり, Issue #298-2/#301③）。従来は距離に依らない
    /// <c>fieldedAt + 0.30</c> を下限にしていたため、外野深部（80〜110m）からの返球が 0.30 秒で本塁に
    /// 着く＝200〜370 m/s の絵になっていた。描くカットマン座標は陣形が配置した野手（#136）なので総所要は
    /// エンジンの理論値と厳密一致はしない。判定との食い違いは <see cref="GuardAgainstVerdict"/> が吸収する。
    /// coefficients=null なら既定係数（Unity 実プレーが使う C# 既定と同一）。
    /// 外野からの本塁送球は、判定の本塁レースと同じ持ち替え（<see cref="HomePlayResolver.OutfieldHomeHoldSeconds"/>・
    /// issue #1870 案A）で描く。犠飛のタッチアップの本塁送球も判定（<c>TagUpHomeParams</c>）と同じ持ち替え（issue #2225 案A'）。
    /// 矛盾ガードは球の到着でなく<b>タッチ完了</b>（到着＋<see cref="BaserunningCoefficients.HomeTagSeconds"/>）で見る
    /// （issue #1870 案C）: セーフは球が少し先に着いてもタッチが走者の到着に間に合わない絵、アウトはタッチが走者の
    /// 到着までに済む絵。
    /// </summary>
    public static PlayTimeline AppendBackHomeThrows(
        PlayTimeline timeline, FieldingPlay play, FieldGeometry field, double homeArriveAnchor, bool runnerOut,
        BaserunningCoefficients? coefficients = null, bool forceAtHome = false,
        ThrowScatterModel.Scatter? tagScatter = null, double? safeChance = null)
    {
        var c = coefficients ?? new BaserunningCoefficients();
        var easySafe = !runnerOut && safeChance > HomeCloseSafeMaxChance;
        if (easySafe) tagScatter = null;   // 余裕のセーフはタッチを争わない
        var fieldPoint = FieldPointOf(play);
        var throwFrom = CaughtPointOf(play);
        var fieldedAt = ContactAt + (play.FieldedAtSeconds ?? play.HangTimeSeconds);
        // 拾い直せず確定した捕球ミス（issue #816）: 判定の時計は拾い直しを終えた時刻から始まる。球は弾いた地点ではなく
        // 拾い直した地点・時刻から本塁へ向かう（弾いた瞬間から投げると、転がる球と送球が同時に存在してしまう）。
        if (CatchErrorReadyAt(play) is not null
            && timeline.ErrorPickupAt is { } pickAt && timeline.ErrorPickupPoint is { } pickPoint)
        {
            fieldPoint = throwFrom = pickPoint;
            fieldedAt = pickAt;
        }

        // エンジンの本塁レースと同一の判断・同一の係数（中継しきい値／理論カットマン位置／握り替え）。
        var situation = new HomePlaySituation(
            new Core.Vector3D(fieldPoint.X, 0, fieldPoint.Z), fieldedAt, ThrowSpeedOf(play), play.FielderFielding);
        // 外野手の持ち替え: 判定の本塁レース・タッチアップと同じ秒（issue #1870 案A・#2225 案A'）。
        var hold = HomePlayResolver.OutfieldHomeHoldSeconds(situation, c);
        var holdSeconds = hold ?? c.OutfieldTransferSeconds;
        var path = HomePlayResolver.ResolveThrowPath(situation, new Core.Vector3D(0, 0, 0), c, hold);
        var transferFactor = new Players.FielderAttributes { Fielding = play.FielderFielding }
            .TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);
        var releaseAt = path.ReleaseAtSeconds;
        // タッチ完了で判定と合わせる（issue #1870 案C）: 球の到着をこの時刻と比べれば、タッチ完了を走者の到着と比べたのと同じ。
        // タッチの秒は判定がその1本に使った値（捕った位置で変わる・issue #3550）。判定の値が無い送球（封殺・送球を他へ使った生還）は従来の秒。
        var lateralM = (tagScatter?.LateralCm ?? 0.0) / 100.0;
        var tagSeconds = tagScatter is { } ts
            ? HomeTagModel.TagSeconds(situation.BallFieldedPoint, lateralM, ts.VerticalCm, c) : c.HomeTagSeconds;
        // 余裕のセーフは、球の到着そのものを走者の到着より後にする（タッチの間を引かない）。
        var tagAnchor = easySafe ? homeArriveAnchor : homeArriveAnchor - tagSeconds;

        // 中継: カットマン位置は陣形ルールが実際に配置した中継野手と同一座標ソースにする（#136）。
        // 陣形は送球先を知らず中継を二塁寄りに置くので、判定と同じ理論位置（捕球点→本塁の直線上）へ引き直す。
        // 割当が無い場合のみ、エンジン式の理論カットマン位置へフォールバックする。
        //
        // 直接返球（!HasRelay）でも、陣形が中継役を割り当てていれば同じ直線上へ立たせる（issue #1862案C
        // 「中継の内野手は送球の線上に入り、捕らずに通す絵にする」の土台）。送球経路（cutoff＝下の
        // ball/leg計算に使う経由点）は null のまま＝ボールは中継を経由せず直接本塁へ飛ぶ（挙動不変・
        // #301③の判定=絵の矛盾ガードを壊さない）。内野手は線上に立つだけで、球はその横を通り過ぎる。
        var linePoint = new TimelinePoint(
            path.HasRelay ? path.CutoffPoint.X : fieldPoint.X * c.CutoffFractionFromHome,
            path.HasRelay ? path.CutoffPoint.Z : fieldPoint.Z * c.CutoffFractionFromHome);
        timeline = AimCutoffAtThrowLine(timeline, linePoint);
        var arm = ThrowSpeedOf(play);
        if (easySafe) timeline = timeline with { Moves = ClearPlateForRunner(timeline), HomeEasySafe = true };
        if (safeChance > HomeCutMinChance && easySafe && CutHomeThrow(timeline, play, path, fieldPoint, throwFrom, homeArriveAnchor, arm, transferFactor, c) is { } cutPicture)
            return cutPicture;
        var relayDrawn = path.HasRelay;
        if (!relayDrawn && !runnerOut && Distance(fieldPoint, Home) > FieldGeometry.OutfieldBoundaryM)
        {
            // 余裕のセーフは、直接返球だと判定に合わせる遅れを外野手が1人で持って立ち尽くす → 中継で描く（issue #1862）
            var flat = LegSeconds(Distance(fieldPoint, Home), arm);
            var direct = HomePlayResolver.DirectThrowSeconds(Distance(fieldPoint, Home), arm, c);
            var directPlan = PlanThrowChain(
                releaseAt, GuardAgainstVerdict(releaseAt + direct, releaseAt + direct, tagAnchor, runnerOut),
                direct, 0.0, 0.0, hasRelay: false,
                VerdictLagCapsFor(play.FielderFielding, Distance(fieldPoint, Home), flat, 0.0, 0.0,
                    holdSeconds, c.RelayTransferSeconds, c));
            // 上限は判定の遅れで持つ分に対するもの＝持ち替えを本塁用に延ばした分（issue #1870 案A）は数えない。
            relayDrawn = directPlan.Leg1T0 - fieldedAt
                         - HomeHoldExtensionSeconds(play.FielderFielding, holdSeconds, c) > DirectThrowMaxHoldSeconds;
        }
        TimelinePoint? cutoff = relayDrawn ? FindCutoffFielderPoint(timeline) ?? linePoint : null;

        var leg1Flat = LegSeconds(Distance(fieldPoint, cutoff ?? Home), arm);
        var leg2 = cutoff is { } cut1 ? LegSeconds(Distance(cut1, Home), c.RelayThrowSpeedMps) : 0.0;
        var relayHold = cutoff is not null ? c.RelayTransferSeconds * transferFactor : 0.0;
        // 外野手の送球は判定と同じ失速を描く（issue #1862）。等速で描くと球が早く着きすぎて捕手が待つ。
        // アウトでは、失速で走者の到達に遅れる分だけ失速を詰める（等速より速くはしない）。
        var leg1 = HomePlayResolver.DirectThrowSeconds(Distance(fieldPoint, cutoff ?? Home), arm, c);
        if (runnerOut)
            leg1 = Math.Max(leg1Flat, Math.Min(leg1, tagAnchor - releaseAt - relayHold - leg2));
        var physicalArrive = releaseAt + leg1 + relayHold + leg2;
        var homeArrive = GuardAgainstVerdict(
            physicalArrive, releaseAt + leg1 + leg2, tagAnchor, runnerOut);
        // 判定に合わせて遅れる分は、中継の内野手に全部持たせず外野手の握り替え・送球の球速・中継の握り替えへ散らす（issue #1854）
        var caps = VerdictLagCapsFor(
            play.FielderFielding, Distance(fieldPoint, cutoff ?? Home), leg1Flat,
            cutoff is { } cut2 ? Distance(cut2, Home) : 0.0, leg2,
            holdSeconds, c.RelayTransferSeconds, c);
        // 本塁の封殺（満塁のフォース）はタッチの待ちが要らない＝待ちを散らして到達を遅らせない（issue #2574）。
        if (runnerOut && !forceAtHome)
        {
            // 刺すときに捕手が長く待つ絵にしない（issue #1944）。待ちの一部を外野手の握り替え・送球の球速・中継へ回す。
            // 1本目の上限は失速込みの弱肩との差（等速どうしの差だと失速の分だけ小さく見積もる）。
            var weakLeg1 = HomePlayResolver.DirectThrowSeconds(
                Distance(fieldPoint, cutoff ?? Home), new Players.FielderAttributes { ArmStrength = WeakFielderPhysical }.ThrowSpeedMps, c);
            caps = (caps with { Leg1Slowdown = Math.Max(0.0, weakLeg1 - leg1) }).Scaled(TagWaitSpreadScale);
            homeArrive += TagWaitSpread(homeArrive, homeArriveAnchor, caps, cutoff is not null,
                tagScatter is null ? Math.Max(TagWaitMinSeconds, c.HomeTagSeconds) : tagSeconds);
        }
        var plan = PlanThrowChain(releaseAt, homeArrive, leg1, leg2, relayHold, cutoff is not null, caps);

        var ball = new List<BallSegment>(timeline.Ball);
        AddThrowChain(ball, throwFrom, easySafe ? ClearCatchPoint(cutoff ?? throwFrom) : Home, cutoff, plan,
            play.FielderRole, FindCutoffFielderRole(timeline),
            easySafe ? FieldPosition.Catcher : CoverRoleAt(timeline, Home, FieldPosition.Catcher), "home");
        var moves = timeline.Moves;
        if (tagScatter is { } scatter)
        {
            ball[^1] = ball[^1] with { ThrowScatter = scatter, TagSeconds = tagSeconds };
            if (Math.Abs(lateralM) > c.HomeTagGloveReachM)
                moves = AddOffLineCatch(timeline.Moves, timeline.FielderStarts, ball, Home, "home", HomeTagModel.CatchOffset(situation.BallFieldedPoint, lateralM), scatter.VerticalCm, tagSeconds);
        }

        var captions = new List<TimelineCaption>(timeline.Captions)
        {
            new(ball[ball.Count - (cutoff is null ? 1 : 2)].T0, "本塁へ突っ込む——送球！"),
            // セーフは球が走者より先に着くことがある（タッチが間に合わない）＝走者が還ってから言う。
            new(runnerOut ? homeArrive : Math.Max(homeArrive, homeArriveAnchor), runnerOut ? "タッチアウト！ 本塁で憤死" : "際どいセーフ、還った！"),
        };
        // ダブルタッチアウト（issue #984）: 本塁で刺した後、球を持ったままの捕手が続く走者にもタッチした。
        // 新しい送球は無い（同じ球）＝2人目は走者レッグの終端（判定の到達時刻）に実況だけ足す。
        if (runnerOut)
        {
            foreach (var leg in timeline.Runners)
            {
                var toHome = System.Math.Abs(leg.To.X) < 0.5 && System.Math.Abs(leg.To.Z) < 0.5;
                if (toHome && leg.OutAtEnd && leg.T1 > homeArriveAnchor + 1e-6)
                    captions.Add(new TimelineCaption(leg.T1, "続く走者にもタッチ！ 本塁で2つ目のアウト"));
            }
        }

        var duration = Math.Max(timeline.Duration, homeArrive + Math.Max(1.0, tagSeconds + 0.3));
        // 本塁の封殺（満塁のフォース）は、球が着いて捕手が踏んだ瞬間に「アウト」（走者の到着を待たない・issue #2623）。
        var homeJudgements = runnerOut && forceAtHome
            ? RetimeForceOutToThrowArrive(timeline.Runners, timeline.Judgements, Home, homeArrive)
            : timeline.Judgements;
        return timeline with { Ball = ball, Moves = moves, Captions = captions, Duration = duration, Judgements = homeJudgements };
    }

    /// <summary>
    /// 本塁のセーフを「際どい」絵にする、判定の上での生還の見込みの上限（オーナー決定 2026-12-31「絵を判定に合わせる」）。これを超える
    /// セーフは、球が走者より先に着く絵にしない。見込みの式の幅から、本塁は約0.43秒・犠飛は約0.69秒の余裕に当たる。表示専用。
    /// </summary>
    internal const double HomeCloseSafeMaxChance = 0.85;

    /// <summary>
    /// 生還の見込みがこれを超える余裕のセーフは、中継の内野手が捕って止める。これ以下（<see cref="HomeCloseSafeMaxChance"/> まで）は
    /// 本塁まで投げ、球が走者より後に着く。表示専用。
    /// </summary>
    internal const double HomeCutMinChance = 0.95;

    /// <summary>
    /// 余裕のセーフで捕手が立つ所（本塁の前・一塁寄り）。三塁から還ってくる走者の通り道（本塁を抜けて一塁側のファウルグラウンドへ）から
    /// 約1.2m離れる＝駆け抜ける走者と体が重ならない。
    /// </summary>
    private static readonly TimelinePoint ClearCatcherStand = new(0.85, 0.85);

    /// <summary>余裕のセーフで捕手が球を捕る点: 立つ所から、投げてくる方へ体と球の間だけ前。</summary>
    private static TimelinePoint ClearCatchPoint(TimelinePoint thrower)
    {
        var d = Math.Max(1e-6, Distance(thrower, ClearCatcherStand));
        return new TimelinePoint(ClearCatcherStand.X + (thrower.X - ClearCatcherStand.X) / d * OffLineBodyGapM,
            ClearCatcherStand.Z + (thrower.Z - ClearCatcherStand.Z) / d * OffLineBodyGapM);
    }

    /// <summary>本塁に入る捕手の行き先を <see cref="ClearCatcherStand"/> へ替えた、野手の動き。人と出足は変えない。表示専用。</summary>
    private static IReadOnlyList<FielderMove> ClearPlateForRunner(PlayTimeline timeline)
    {
        var moves = new List<FielderMove>(timeline.Moves);
        for (var i = 0; i < moves.Count; i++)
        {
            var m = moves[i];
            if (m.Role != FieldPosition.Catcher || m.Task != FielderTask.CoverBase || Distance(m.To, Home) > 0.5) continue;
            var from = FielderPositionAt(timeline, FieldPosition.Catcher, m.T0);
            moves[i] = m with { To = ClearCatcherStand, T1 = Math.Max(m.T1, m.T0 + Distance(from, ClearCatcherStand) / OffLineRunMps) };
        }
        return moves;
    }

    /// <summary>中継の内野手が捕って止めたあと、定位置へ戻り始めるまで[s]。</summary>
    private const double CutHoldSeconds = 1.2;

    /// <summary>
    /// 余裕のセーフで、時計どおりに投げ切ると球が走者より先に着いてしまう返球を、中継の内野手が送球の線上で捕って止める絵にする
    /// （捕手の「カット」＝もう間に合わない）。球の速さも投げ始めも時計どおりのまま＝外野手に待たせない。
    /// 投げ切っても走者より後に着く返球・中継役がいない／線上に間に合わない場面・ほかの走者（打者の二塁を含む）がまだ先の塁へ走っている
    /// 場面は null（本塁まで投げる＝その進塁は本塁への送球の間に起きる）。表示専用・乱数不使用。
    /// </summary>
    private static PlayTimeline? CutHomeThrow(
        PlayTimeline timeline, FieldingPlay play, HomePlayResolver.ThrowPath path, TimelinePoint fieldPoint, TimelinePoint throwFrom,
        double homeArriveAnchor, double arm, double transferFactor, BaserunningCoefficients c)
    {
        if (FindCutoffFielderRole(timeline) is not { } role || FindCutoffFielderPoint(timeline) is not { } cut) return null;
        var toCut = HomePlayResolver.DirectThrowSeconds(Distance(fieldPoint, cut), arm, c);
        var full = path.HasRelay
            ? toCut + c.RelayTransferSeconds * transferFactor + LegSeconds(Distance(cut, Home), c.RelayThrowSpeedMps)
            : HomePlayResolver.DirectThrowSeconds(Distance(fieldPoint, Home), arm, c);
        if (path.ReleaseAtSeconds + full >= homeArriveAnchor) return null;

        var caughtAt = path.ReleaseAtSeconds + toCut;
        foreach (var m in timeline.Moves)
            if (m.Role == role && m.Task == FielderTask.Cutoff && Distance(m.To, cut) < 1e-6 && m.T1 > caughtAt) return null;
        foreach (var leg in timeline.Runners)
            if (!leg.OutAtEnd && leg.T1 > caughtAt && Distance(leg.To, Home) > 0.5 && (leg.Label != "打" || Distance(leg.From, Home) > 0.5)) return null;
        var ball = new List<BallSegment>(timeline.Ball)
        {
            new()
            {
                Kind = BallSegmentKind.Throw, T0 = path.ReleaseAtSeconds, T1 = caughtAt, From = throwFrom, To = cut,
                FromRole = play.FielderRole, ToRole = role,
            },
        };
        // 定位置へ戻るのは、捕って止めたのを見せてから。
        var moves = new List<FielderMove>(timeline.Moves);
        var back = moves.FindLastIndex(m => m.Role == role && m.Task == FielderTask.Cutoff && Distance(m.To, cut) > 0.5);
        if (back >= 0 && moves[back].T0 < caughtAt + CutHoldSeconds)
            moves[back] = moves[back] with { T0 = caughtAt + CutHoldSeconds, T1 = caughtAt + CutHoldSeconds + (moves[back].T1 - moves[back].T0) };
        return timeline with
        {
            Ball = ball, Moves = moves, HomeThrowCutAt = caughtAt,
            Captions = new List<TimelineCaption>(timeline.Captions) { new(homeArriveAnchor, "余裕の生還！") },
            Duration = Math.Max(timeline.Duration, Math.Max(caughtAt, homeArriveAnchor) + 1.0),
        };
    }

    /// <summary>捕手がずれた球へ動き出すまで（最後の送球が手を離れてから）[s]と、横へ動く速さ[m/s]。</summary>
    private const double OffLineReactSeconds = 0.20, OffLineRunMps = 5.0;

    /// <summary>横で捕ってから、戻り始めるまで[s]。</summary>
    private const double OffLineTurnSeconds = 0.03;

    /// <summary>ずれた球を捕るとき・タッチするときの、捕手の体と球（本塁）の間[m]。</summary>
    private const double OffLineBodyGapM = 0.60, OffLineTagGapM = 0.65;

    /// <summary>
    /// グラブが届く幅より横へずれた本塁（盗塁では二塁・三塁、issue #3617）への送球を、受け手が動いて捕り、球を持って戻る絵にする（issue #3550）。
    /// 最後の送球の終点を捕る位置へ移し、その後へ「球を持って <paramref name="bag"/> へ戻る」運びを足す。運びの長さは判定のタッチの秒＝運び終えた時がタッチの済む時。
    /// 戻り値は捕手の動きを足した野手のレッグ。表示専用・乱数不使用。
    /// </summary>
    private static List<FielderMove> AddOffLineCatch(
        IReadOnlyList<FielderMove> before, IReadOnlyDictionary<FieldPosition, TimelinePoint>? starts, List<BallSegment> ball,
        TimelinePoint bag, string bagName, Core.Vector3D offset, double verticalCm, double tagSeconds)
    {
        var last = ball[^1];
        if (last.ToRole is not { } catcher) return before.ToList();
        var len = Math.Sqrt(offset.X * offset.X + offset.Z * offset.Z);
        var (ux, uz) = (offset.X / len, offset.Z / len);
        var spot = new TimelinePoint(bag.X + offset.X, bag.Z + offset.Z);
        var stand = new TimelinePoint(bag.X + ux * (len - OffLineBodyGapM), bag.Z + uz * (len - OffLineBodyGapM));
        var tagStand = new TimelinePoint(bag.X + ux * OffLineTagGapM, bag.Z + uz * OffLineTagGapM);

        // 横のずれは終点そのものへ移した＝逸れには縦だけ残す。
        ball[^1] = last with { To = spot, ThrowScatter = new ThrowScatterModel.Scatter(0.0, verticalCm) };
        ball.Add(new BallSegment
        {
            Kind = BallSegmentKind.Carry, T0 = last.T1, T1 = last.T1 + tagSeconds, From = spot, To = bag,
            FromRole = catcher, ToRole = catcher, ToBase = bagName,
        });

        // 送球が手を離れてから動き出す。球の届くまでに走り切れない遠さなら、その分だけ早く出る。先のレッグが残っていれば終わってから。
        var moves = new List<FielderMove>(before);
        moves.RemoveAll(m => m.Role == catcher && m.T0 >= last.T0);
        var free = 0.0;
        foreach (var m in moves) if (m.Role == catcher) free = Math.Max(free, m.T1);
        var from = FielderPositionAt(new PlayTimeline { Duration = last.T1, Result = "", ResolvedAt = last.T1, FielderStarts = starts, Ball = ball, Moves = moves, Runners = Array.Empty<RunnerLeg>() }, catcher, last.T0);
        var runSeconds = Distance(from, stand) / OffLineRunMps;
        var arrive = last.T1 - 0.05;
        var go = Math.Max(free, Math.Min(last.T0 + OffLineReactSeconds, arrive - runSeconds));
        moves.Add(new FielderMove { Role = catcher, T0 = Math.Min(go, arrive - 0.05), T1 = arrive, To = stand, Task = FielderTask.CoverBase });
        // 戻りは切り返して加速し、止まらずにタッチへ突っ込む（オーナー指摘「もっと必死に」）。前半の4割で2割だけ進み、残りを一気に詰める。
        var back0 = last.T1 + OffLineTurnSeconds;
        var back1 = last.T1 + Math.Max(OffLineTurnSeconds + 0.10, tagSeconds);
        var backMid = back0 + (back1 - back0) * 0.4;
        var mid = new TimelinePoint(stand.X + (tagStand.X - stand.X) * 0.2, stand.Z + (tagStand.Z - stand.Z) * 0.2);
        moves.Add(new FielderMove { Role = catcher, T0 = back0, T1 = backMid, To = mid, Task = FielderTask.CoverBase, Profile = MoveProfile.Linear });
        moves.Add(new FielderMove { Role = catcher, T0 = backMid, T1 = back1, To = tagStand, Task = FielderTask.CoverBase, Profile = MoveProfile.Linear });
        return moves;
    }

    /// <summary>
    /// 一塁手が処理した内野ゴロ（3U の絵）で本塁へ投げるとき、一塁手が一塁へ走りながら投げる絵を直す（issue #2622）。
    /// 3U の運び（CoverBase のレッグ）を外し、リリースまで捕球点で止まり、投げ終えてから一塁へ戻る
    /// （<see cref="ReturnFirstBasemanAfterThrow"/>・二塁送球の併殺 3-6-3 と同じ作法）。
    /// 一塁手の処理でなければ何も変えない。戻り値の Receiver は一塁で受ける野手（変えないとき null）。表示専用。
    /// </summary>
    private static (IReadOnlyList<FielderMove> Moves, FieldPosition? Receiver) SettleFirstBasemanForHomeThrow(
        PlayTimeline timeline, IReadOnlyList<BallSegment> ball, FieldingPlay? play, FieldGeometry field,
        double receiveDeadline, bool relayToFirst)
    {
        if (play is not { FielderRole: FieldPosition.FirstBase, UnassistedPutout: true }) return (timeline.Moves, null);
        var release = double.MaxValue;
        foreach (var seg in ball)
            if (seg.Kind == BallSegmentKind.Throw && seg.FromRole == FieldPosition.FirstBase && seg.T0 < release) release = seg.T0;
        if (release == double.MaxValue) return (timeline.Moves, null);
        var (moves, receiver) = ReturnFirstBasemanAfterThrow(
            timeline, timeline.Moves, play, field, FieldPointOf(play), release, receiveDeadline, relayToFirst,
            FieldPosition.FirstBase, null);
        return (moves, receiver);
    }

    /// <summary>
    /// 内野ゴロで本塁へ投げ、走者がセーフになった（打者は野選で一塁に生きる）打球の送球を描く（issue #1240）。
    /// 守備が投げたのは本塁への1本だけ＝基礎解決（<see cref="BuildBattedBall"/>）が積んだ「処理点→一塁」の
    /// 直接送球は実際には投げていないので除き、打者のアウトの表現も訂正する。<see cref="AppendBackHomeThrows"/>
    /// の続き。表示専用・乱数不使用。
    /// </summary>
    public static PlayTimeline AppendHomeSafeFieldersChoice(
        PlayTimeline timeline, FieldingPlay play, FieldGeometry field, double homeArriveAnchor,
        BaserunningCoefficients? coefficients = null, ThrowScatterModel.Scatter? tagScatter = null)
    {
        var tl = AppendBackHomeThrows(timeline, play, field, homeArriveAnchor, runnerOut: false, coefficients, tagScatter: tagScatter);
        var batterArrive = tl.Duration;
        foreach (var leg in tl.Runners)
            if (leg.Label == "打") { batterArrive = leg.T1; break; }

        var ball = new List<BallSegment>(tl.Ball.Count);
        foreach (var seg in tl.Ball)
        {
            var directToFirst = (seg.Kind == BallSegmentKind.Throw || seg.Kind == BallSegmentKind.Carry)
                && seg.ToBase == "first" && Distance(seg.From, Home) > 0.5;
            if (!directToFirst) ball.Add(seg);
        }
        // 一塁手が処理したなら、止まって本塁へ投げる（一塁へ走りながら投げない・issue #2622）。
        var (settled, _) = SettleFirstBasemanForHomeThrow(tl, ball, play, field, batterArrive, relayToFirst: false);
        return PatchFieldersChoiceBatterLeg(tl with { Ball = ball, Moves = settled }, batterArrive, closeCall: false);
    }

    /// <summary>
    /// 満塁・内野前進の本塁封殺のあとの「本塁→一塁」の転送を描く（issue #741）。<see cref="AppendBackHomeThrows"/>
    /// の後に呼ぶ。基礎解決（<see cref="BuildBattedBall"/>）が積んだ「処理点→一塁」の直接送球は実際には投げていない
    /// ので除き、本塁に着いた送球の後へ捕手の一塁転送を足す。打者は転送が勝てばアウト（本封→一封の併殺）、
    /// 負ければ野選で一塁セーフ。秒は判定（<see cref="BaserunningModel.HomeForceRelayArriveSeconds"/>）と同じ
    /// 握り替え・球速・タッチ。表示専用・乱数不使用。
    /// </summary>
    public static PlayTimeline AppendHomeForceRelay(
        PlayTimeline timeline, FieldGeometry field, double batterArriveAnchor, bool batterOut,
        BaserunningCoefficients? coefficients = null, double? runnerArriveAnchor = null, bool throwToFirst = true,
        FieldingPlay? play = null)
    {
        var c = coefficients ?? new BaserunningCoefficients();
        var first = BasePoint(field, "first");

        // 本塁に着いた送球（最後に積まれた本塁行き）と、基礎解決の直接送球（本塁以外から一塁へ）。
        BallSegment? toHome = null;
        BallSegment? directToFirst = null;
        foreach (var seg in timeline.Ball)
        {
            if (seg.Kind == BallSegmentKind.Throw && seg.ToBase == "home") toHome = seg;
            if (directToFirst is null && (seg.Kind == BallSegmentKind.Throw || seg.Kind == BallSegmentKind.Carry)
                && seg.ToBase == "first" && Distance(seg.From, Home) > 0.5)
                directToFirst = seg;
        }
        if (toHome is null) return timeline;

        var ball = new List<BallSegment>(timeline.Ball.Count + 1);
        foreach (var seg in timeline.Ball)
            if (!ReferenceEquals(seg, directToFirst)) ball.Add(seg);

        if (!throwToFirst)
        {
            // タッチで刺したが転送は間に合わない見込み＝一塁へは投げない（issue #2573）。打者は野選で生きる。
            var (settledNoRelay, _) = SettleFirstBasemanForHomeThrow(timeline, ball, play, field, batterArriveAnchor, relayToFirst: false);
            return PatchFieldersChoiceBatterLeg(
                timeline with { Ball = ball, Moves = settledNoRelay }, batterArriveAnchor, closeCall: false);
        }

        // タッチ（封殺でない）なら、走者が着いてから触って投げる（issue #2573）。判定（HomeForceRelayArriveSeconds）と同じ秒。
        var startAt = runnerArriveAnchor is { } runnerAt
            ? Math.Max(toHome.T1, runnerAt) + c.HomeTagSeconds
            : toHome.T1;
        var releaseAt = startAt + c.DoublePlaySelfForceRelayTransferSeconds;
        var flight = LegSeconds(Distance(Home, first), c.RelayThrowSpeedMps);
        var physical = releaseAt + flight + c.SecondForceTagSeconds;
        var (firstThrowStart, firstArrive) = GuardTransferToFirst(releaseAt, physical, batterArriveAnchor, batterOut, startAt);
        // 一塁手が処理したなら、止まって本塁へ投げ、転送の到達までに一塁へ戻る（戻れなければ投手が入る・issue #2622）。
        var (settledMoves, settledReceiver) = SettleFirstBasemanForHomeThrow(timeline, ball, play, field, firstArrive, relayToFirst: true);
        if (settledReceiver is not null) timeline = timeline with { Moves = settledMoves };
        var receiver = settledReceiver ?? CoverRoleAt(timeline, first, FieldPosition.FirstBase);
        ball.Add(new BallSegment
        {
            Kind = BallSegmentKind.Throw, T0 = firstThrowStart, T1 = firstArrive,
            From = Home, To = first,
            FromRole = toHome.ToRole ?? FieldPosition.Catcher,
            ToRole = receiver, ToBase = "first",
        });

        // 受け手の一塁カバーは、除いた直接送球（もっと遅く着く）を期限に歩いている＝転送の到達へ急ぎ度を引き直す。
        var moves = receiver is { } rcv
            ? RepaceCoverLeg(timeline, timeline.Moves, rcv, first, firstArrive,
                new FielderAttributes().SprintSpeedMps)
            : timeline.Moves;
        var tl = timeline with { Ball = ball, Moves = moves, Duration = Math.Max(timeline.Duration, firstArrive + 1.0) };
        if (!batterOut)
            return PatchFieldersChoiceBatterLeg(
                tl, batterArriveAnchor, closeCall: Math.Abs(physical - batterArriveAnchor) < c.CloseCallMarginSeconds);

        // 打者アウト: 判定・結果確定を、描かない直接送球の到達でなく実際の転送の到達へ合わせる。
        var judgements = new List<JudgementEvent>(tl.Judgements.Count);
        foreach (var j in tl.Judgements)
            judgements.Add(j.Label == "打" && j.Kind == JudgementKind.Out ? j with { T = firstArrive } : j);
        // 打者が先に着いてしまう分は打者の出足を遅らせて揃える（縮めはしない。issue #2574）。
        return DelayBatterArrival(tl with { Judgements = judgements, ResolvedAt = firstArrive }, firstArrive);
    }

    /// <summary>
    /// ゴロの進塁打で二塁走者が三塁で刺されたときの「一塁→三塁」の転送を描く（issue #801）。
    /// 判定（<c>BaserunningModel.ResolveGrounderAdvance</c>）は打者を一塁で取った送球の到達を起点に、
    /// 一塁手の握り替え（<see cref="BaserunningCoefficients.AdvanceRelayTransferSeconds"/>）＋中継速度で三塁へ転送する
    /// 秒で勝負しているのに、絵には一塁への送球しか無く、走者は送球の無い三塁でアウトになっていた。
    /// 転送は一塁に着いた送球の後へ同じ係数で積み、走者のレッグは転送の到達へ揃える
    /// （<see cref="AlignTaggedRunnerToThrow"/>）。表示専用・乱数不使用。一塁への送球が無ければ何もしない。
    /// </summary>
    /// <param name="runnerLabel">刺された二塁走者のレッグ名（"走N"）。</param>
    public static PlayTimeline AppendAdvanceRelayToThird(
        PlayTimeline timeline, FieldingPlay play, FieldGeometry field, string runnerLabel,
        BaserunningCoefficients? coefficients = null)
    {
        var c = coefficients ?? new BaserunningCoefficients();
        BallSegment? toFirst = null;
        foreach (var seg in timeline.Ball)
        {
            if (seg.ToBase == "third" && (seg.Kind == BallSegmentKind.Throw || seg.Kind == BallSegmentKind.Carry))
                return timeline; // 三塁への送球が既にある＝二重に描かない
            if ((seg.Kind == BallSegmentKind.Throw || seg.Kind == BallSegmentKind.Carry) && seg.ToBase == "first")
                toFirst = seg;
        }
        if (toFirst is null) return timeline;

        double? runnerArrive = null;
        foreach (var leg in timeline.Runners)
            if (leg.Label == runnerLabel && leg.OutAtEnd) runnerArrive = leg.T1;
        if (runnerArrive is not { } anchor) return timeline;

        var first = BasePoint(field, "first");
        var third = BasePoint(field, "third");
        // 判定と同じ握り替え（処理野手の守備で伸縮）・同じ中継速度。
        var transferFactor = new Players.FielderAttributes { Fielding = play.FielderFielding }
            .TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);
        var releaseAt = toFirst.T1 + c.AdvanceRelayTransferSeconds * transferFactor;
        var flight = LegSeconds(Distance(first, third), c.RelayThrowSpeedMps);
        var arrive = GuardAgainstVerdict(releaseAt + flight, toFirst.T1 + flight, anchor, runnerOut: true);

        // 三塁へ入る野手。陣形が三塁カバーを積んでいなければ三塁手（三塁手が処理したなら遊撃手）を足す＝
        // 誰も居ない三塁へ球が飛ぶ絵を避ける（issue #1416）。
        var assigned = CoverRoleAt(timeline, third, FieldPosition.ThirdBase);
        var receiver = assigned == FieldPosition.ThirdBase && play.FielderRole == FieldPosition.ThirdBase
            ? FieldPosition.Shortstop : assigned;
        var ball = new List<BallSegment>(timeline.Ball)
        {
            new()
            {
                Kind = BallSegmentKind.Throw, T0 = arrive - flight, T1 = arrive,
                From = first, To = third,
                FromRole = toFirst.ToRole ?? FieldPosition.FirstBase,
                ToRole = receiver, ToBase = "third",
            },
        };
        var moves = WithThirdCoverLeg(timeline, receiver, third, arrive);
        var tl = timeline with { Ball = ball, Moves = moves, Duration = Math.Max(timeline.Duration, arrive + 1.0) };
        return AlignTaggedRunnerToThrow(tl, "third", runnerLabel);
    }

    /// <summary>
    /// 三塁カバーの野手が三塁へ入るレッグを足す（既に三塁へ向かうレッグがあれば、その急ぎ度を送球の到達へ引き直す）。
    /// 出発は、その野手が先のレッグを終えた後に居る点（処理した野手なら捕球点）。表示専用。
    /// </summary>
    private static IReadOnlyList<FielderMove> WithThirdCoverLeg(
        PlayTimeline timeline, FieldPosition role, TimelinePoint third, double ballArrive)
    {
        var sprint = Math.Max(4.0, new FielderAttributes().SprintSpeedMps);
        foreach (var m in timeline.Moves)
        {
            if (m.Role == role && m.Task == FielderTask.CoverBase && Distance(m.To, third) < 1.0)
                return RepaceCoverLeg(timeline, timeline.Moves, role, third, ballArrive, sprint);
        }
        var t0 = 0.0;
        foreach (var m in timeline.Moves)
            if (m.Role == role) t0 = Math.Max(t0, m.T1);
        var from = FielderPositionAt(timeline, role, t0);
        var t1 = CoverLegEnd(t0, Distance(from, third), ballArrive, sprint);
        return new List<FielderMove>(timeline.Moves)
        {
            new() { Role = role, T0 = t0, T1 = t1, To = third, Task = FielderTask.CoverBase },
        };
    }

    /// <summary>
    /// タッチで刺された走者のレッグ終端を、その塁へ着いた送球の時刻まで延ばす（issue #685）。
    /// 返球は「間ゼロで投げ切った最速」より早くは着けられない（<see cref="GuardAgainstVerdict"/>）ので、
    /// 判定がアウトでも送球がわずかに遅れて着くことがある（実測: タッチアップの憤死で最大0.07秒）。
    /// そのとき走者が先に塁へ着いてからアウトになる絵を避け、タッチの瞬間＝送球の到達に揃える。
    /// 判定・結果は変えない（表示専用・乱数不使用）。送球が先に着いていれば何もしない。
    /// </summary>
    public static PlayTimeline AlignTaggedRunnerToThrow(PlayTimeline timeline, string baseName, string runnerLabel)
    {
        double? arrive = null;
        foreach (var b in timeline.Ball)
        {
            if (b.ToBase != baseName) continue;
            if (b.Kind != BallSegmentKind.Throw && b.Kind != BallSegmentKind.Carry) continue;
            if (arrive is null || b.T1 < arrive) arrive = b.T1;
        }
        if (arrive is not { } t) return timeline;

        var changed = false;
        var runners = new List<RunnerLeg>(timeline.Runners.Count);
        foreach (var leg in timeline.Runners)
        {
            if (leg.Label == runnerLabel && leg.OutAtEnd && leg.T1 < t)
            {
                runners.Add(leg with { T1 = t });
                changed = true;
            }
            else runners.Add(leg);
        }
        if (!changed) return timeline;

        var judgements = new List<JudgementEvent>(timeline.Judgements.Count);
        foreach (var j in timeline.Judgements)
            judgements.Add(j.Label == runnerLabel && j.Kind == JudgementKind.Out && j.T < t ? j with { T = t } : j);
        return timeline with
        {
            Runners = runners, Judgements = judgements, Duration = Math.Max(timeline.Duration, t + 0.6),
        };
    }

    /// <summary>
    /// 外野安打の返球先（issue #627）。<b>走者を刺した塁</b>（無ければアウトも含めた先頭走者の到達塁, issue #801）と、
    /// その走者のレッグ名・生死。
    /// </summary>
    /// <param name="BaseName">投げる塁（"second" / "third" 等）。<see cref="AppendOutfieldReturnThrow"/> へ渡す。</param>
    /// <param name="AnchorLabel">
    /// 返球到達を紐付ける走者レッグの名前（<see cref="AppendRunnerLegs"/> が付ける "走1".."走N" / "打"）。
    /// Player の同値ではなく名前で引く＝<c>Player</c> は record（値同値）なので、能力の等しい別人を掴み得る。
    /// </param>
    /// <param name="RunnerOut">その走者が狙う塁で憤死したか。</param>
    public readonly record struct OutfieldReturnTarget(string BaseName, string AnchorLabel, bool RunnerOut);

    /// <summary>
    /// 外野安打の返球先を走塁結果から決める（issue #627）。表示専用・乱数不使用の純関数。
    ///
    /// <para>従来は打者の塁打数だけで決めていた（単打・二塁打は無条件で二塁）ため、単打で一塁走者が
    /// 三塁まで進んでも中堅手が二塁へ返し、<b>三塁の走者が無警戒で到達する</b>絵になっていた。
    /// #89 の物理レースは三塁での走塁死まで解いているので、アウトになった走者も先頭として数える
    /// （でないと「ボールは二塁へ行ったのに三塁でアウト」になる）。</para>
    ///
    /// <para>本塁到達（<c>ToBase</c>=4）は <see cref="AppendBackHomeThrows"/> の持ち場なのでここでは狙わない。
    /// 塁上の走者が誰も進まなかった打席は従来どおり打者の到達塁（＝三塁打なら三塁・他は二塁）。</para>
    /// </summary>
    public static OutfieldReturnTarget ResolveOutfieldReturnTarget(
        IReadOnlyList<RunnerMove> moves, BattedBallResult result)
    {
        var leadTo = 0;
        var leadOut = false;
        string? leadLabel = null;
        var index = 0;
        // 連結後の列で数える＝AppendRunnerLegs の "走N" 採番と同じ（失策の連鎖で積まれた続きの move は1本に畳まれる）
        foreach (var (m, _) in MergeChainedMoves(moves))
        {
            if (m.FromBase == 0) continue;              // 打者走者は「先頭走者」ではない（下の既定で見る）
            index++;                                    // AppendRunnerLegs の "走N" と同じ採番（塁上の走者だけ数える）
            if (m.ToBase <= m.FromBase) continue;       // 動いていない＝レッグが無いのでアンカーに使えない
            if (m.ToBase > 3) continue;
            // 刺した塁が最優先（issue #801）: 1プレー1送球＝球はアウトを取った塁へ行っている。先頭走者を
            // 優先すると、満塁のタッチアップで一塁走者が二塁で刺されたのに三塁へ返す（二塁へは送球が無い
            // ままアウト）ことになっていた。
            if (leadOut) continue;
            if (!m.Out && m.ToBase <= leadTo) continue;
            leadTo = m.ToBase;
            leadOut = m.Out;
            leadLabel = $"走{index}";
        }
        if (leadLabel is null)
            return new OutfieldReturnTarget(result == BattedBallResult.Triple ? "third" : "second", "打", false);
        return new OutfieldReturnTarget(BaseName(leadTo), leadLabel, leadOut);
    }

    /// <summary>
    /// 外野安打でボールを内野へ返す送球連鎖（設計書12, #6）。外野処理点→(中継 or 直接)→先頭走者の到達塁。
    /// 本塁クロスプレーが無い外野安打専用（バックホームと二重に描かない）。結果不変・乱数不使用の表示専用。
    /// leadBaseName は <see cref="ResolveOutfieldReturnTarget"/> が決める（issue #627。打者の塁打数だけで
    /// 決めていた頃の "second"/"third" 固定ではない）。ボールが外野で死ぬのを防ぐ。
    ///
    /// 到達時刻は**エンジンが塁打数を決めたのと同じ式**（<see cref="ExtraBaseResolver.ThrowArriveSeconds"/>）
    /// で出す（Issue #301③）。従来は定数31m/s固定で、かつ到達を常に「走者到達+0.3s」へ紐付けていたため、
    /// 外野手が数秒ボールを持ったまま待つ＝返球が異様に遅く見える絵になっていた。走者アンカーは判定と
    /// 矛盾するときだけ効く（<see cref="GuardAgainstVerdict"/>）。
    /// coefficients=null なら既定係数（Unity 実プレーが使う C# 既定と同一）。
    /// </summary>
    /// <param name="baserunning">
    /// 中継しきい値（<c>CutoffThrowSeconds</c>）の出どころ（issue #526）。null なら C#既定
    /// ＝Unity 実プレーが使う値と同一。判定側（<see cref="Game.HomePlayResolver.ResolveThrowPath"/>）と
    /// 同じ係数を渡すことで、絵と判定で中継の出方が食い違わない。
    /// </param>
    /// <param name="runnerOut">
    /// 狙う塁で走者が憤死したか（issue #627）。<see cref="GuardAgainstVerdict"/> の向きが真逆になる
    /// ＝アウトなら送球は走者より**先に**着かねばならない。既定 false（セーフ）。
    /// </param>
    /// <param name="runThrough">
    /// 走者ありで外野手がゴロを捕る打席（issue #1079・オーナー決定）。処理野手は捕球点で止まらず走りながら掬い、
    /// 握り替えの間に勢いのまま運んで止まり、そこから投げる（<see cref="ApplyOutfieldRunThrough"/>）。
    /// 捕球・返球の到達の時刻は変えない＝判定・帯は不変。既定 false（従来どおり捕球点で止まって投げる）。
    /// </param>
    public static PlayTimeline AppendOutfieldReturnThrow(
        PlayTimeline timeline, FieldingPlay play, FieldGeometry field, string leadBaseName, double runnerArriveAnchor,
        FieldingCoefficients? coefficients = null, Game.BaserunningCoefficients? baserunning = null,
        bool runnerOut = false, bool runThrough = false)
    {
        // 外野へ抜けた打球のみ（バウンド抜けを含む, Issue #63）。ただし走者を刺した送球は着地の浅い打球
        // （外野手の前に落ちたライナー）でも実在する＝必ず描く（issue #801）。
        if (!runnerOut && !IsOutfieldHit(play)) return timeline;
        foreach (var seg in timeline.Ball)
            if (seg.Kind == BallSegmentKind.Throw) return timeline; // 既存送球があれば二重返球しない

        var c = coefficients ?? new FieldingCoefficients();
        var fieldPoint = FieldPointOf(play);
        var target = BasePoint(field, leadBaseName);
        var fieldedAt = ContactAt + (play.FieldedAtSeconds ?? play.HangTimeSeconds);
        var arm = ThrowSpeedOf(play);
        var straightDist = Distance(fieldPoint, target);

        // 塁打数を決めたのと同一の式で「この塁へ返球が着く時刻」を出す（＝絵と判定が同じ物理で動く）。
        // 失速項（長い送球ほど山なり）が入るので、深い外野からの返球は自然に時間がかかる。
        var readyAt = ExtraBaseResolver.ReadySeconds(fieldedAt, play.FielderFielding, c);
        var physicalArrive = ExtraBaseResolver.ThrowArriveSeconds(readyAt, straightDist, arm, c, play.FielderThrowAccuracy);

        // 中継: カットマン位置は陣形ルールが実際に配置した中継野手と同一座標ソースにする（#136）。
        // 中継に入るかは**判定と同じ関数**で決める（issue #526）。旧実装はここに 60m 固定の複製を
        // 持っていて「同値に保つ」というコメントで手当てしていたが、判定側が肩連動になった時点で
        // 距離固定の複製は必ず食い違う（強肩の直接返球に絵だけカットマンが入る）。
        var needsRelay = Game.HomePlayResolver.NeedsRelay(straightDist, arm, baserunning ?? new Game.BaserunningCoefficients());
        // 三塁へ返す連鎖は、本塁と同じく送球線上（三塁から CutoffFractionFromHome の位置）へ中継を引き直す。
        // 二塁・一塁への返球は陣形の中継位置（二塁寄り）のまま＝絵は変えない。
        if (needsRelay && leadBaseName == "third")
        {
            var frac = (baserunning ?? new Game.BaserunningCoefficients()).CutoffFractionFromHome;
            timeline = AimCutoffAtThrowLine(timeline, new TimelinePoint(
                target.X + (fieldPoint.X - target.X) * frac, target.Z + (fieldPoint.Z - target.Z) * frac));
        }
        TimelinePoint? cutoff = needsRelay
            ? FindCutoffFielderPoint(timeline)
              ?? new TimelinePoint((fieldPoint.X + target.X) * 0.5, (fieldPoint.Z + target.Z) * 0.5)
            : null;

        // 2本目（カットマン→塁）も内野手の送球なので同じ肩で描く（従来の定数1本化と同じ扱い）。
        var leg1 = LegSeconds(Distance(fieldPoint, cutoff ?? target), arm);
        var leg2 = cutoff is { } cut ? LegSeconds(Distance(cut, target), arm) : 0.0;
        var arrive = GuardAgainstVerdict(
            physicalArrive, readyAt + leg1 + leg2, runnerArriveAnchor, runnerOut);
        // 判定に合わせて遅れる分は、中継の内野手に全部持たせず散らす（issue #1854）。
        // 中継の握り替えは物理の到達（失速込み）が脚の合計を超える分
        var br = baserunning ?? new Game.BaserunningCoefficients();
        var arrivePlan = PlanThrowChain(
            readyAt, arrive, leg1, leg2, Math.Max(0.0, physicalArrive - readyAt - leg1 - leg2), cutoff is not null,
            VerdictLagCapsFor(
                play.FielderFielding, Distance(fieldPoint, cutoff ?? target), leg1,
                cutoff is { } cut3 ? Distance(cut3, target) : 0.0, leg2,
                br.OutfieldTransferSeconds, br.RelayTransferSeconds, br));

        // 走りながら掬う（issue #1079）: 送球の起点だけが「運んで止まった点」へ移る。時刻（readyAt・arrive）は不変
        var throwFrom = CaughtPointOf(play);
        // ファンブルは弾いて止まっている＝掛けない（返球は弾いた点で拾い直してから・issue #2393）
        if (runThrough && FumbledAtSeconds(play) is null && play.FielderRole is { } runner && FieldedOnTheGround(timeline, fieldedAt)
            && ApplyOutfieldRunThrough(timeline, runner, fieldPoint, fieldedAt, readyAt, field) is { } rt)
        {
            timeline = rt.Timeline;
            throwFrom = rt.ThrowFrom;
        }

        var ball = new List<BallSegment>(timeline.Ball);
        AddThrowChain(ball, throwFrom, target, cutoff, arrivePlan,
            play.FielderRole, FindCutoffFielderRole(timeline),
            CoverRoleAt(timeline, target, DefaultBaseGuard(leadBaseName)), leadBaseName);

        var duration = Math.Max(timeline.Duration, arrive + 1.0);
        // 外野ゴロ・落ちたフライの封殺は、球が着いて踏んだ瞬間に「アウト」（走者の到着を待たない・issue #2623）。
        var outJudgements = runnerOut
            ? RetimeForceOutToThrowArrive(timeline.Runners, timeline.Judgements, target, arrive)
            : timeline.Judgements;
        return timeline with { Ball = ball, Duration = duration, Judgements = outJudgements };
    }

    /// <summary>捕る瞬間の球が地面を転がって（弾んで）いるか＝捕球時刻に終わる球の区間がゴロ・バウンド（issue #1079）。
    /// 外野前で弾んだライナーも含む（engine では飛球だが、外野手が掬うのは転がる球）。</summary>
    private static bool FieldedOnTheGround(PlayTimeline timeline, double fieldedAt)
    {
        foreach (var b in timeline.Ball)
            if (Math.Abs(b.T1 - fieldedAt) < 0.02)
                return b.Kind is BallSegmentKind.Roll or BallSegmentKind.Bounce;
        return false;
    }

    /// <summary>走りながら掬う絵にする最短の捕りに行く距離[m]（これより近い＝ほぼ定位置で待つ打球は従来どおり止まる）。</summary>
    private const double RunThroughMinLegM = 3.0;
    /// <summary>走りながら掬う絵にする最低の速さ[m/s]（捕球の瞬間の速さ。これ未満は歩いているのと同じ＝止まる）。</summary>
    private const double RunThroughMinSpeedMps = 3.0;
    /// <summary>捕った後に勢いのまま運ぶ距離の上限[m]（TypeF の捕った後の数歩ぶん。issue #1552）。</summary>
    private const double RunThroughMaxCarryM = 2.0;
    /// <summary>捕った後に運ぶ秒の上限（issue #1552）。握り替え全体ではなく数歩で止まり、止まってから投げる＝
    /// 送球クリップ（足を据えた収録）の間は野手の位置が動かない。</summary>
    private const double RunThroughMaxCarrySeconds = 0.35;

    /// <summary>
    /// 走者ありの外野ゴロを「走りながら掬う」移動にする（issue #1079・オーナー決定＝engine の再生モデルで持つ）。
    /// 表示専用・乱数不使用の純関数。
    ///
    /// <para>処理野手の捕球点へ向かう移動（終点＝捕球点・終わり＝捕球時刻）を <see cref="MoveProfile.RunIn"/>
    /// （減速しないで通過）にし、捕球〜握り替えの終わり（＝投げ始め）を <see cref="MoveProfile.RunOut"/>
    /// （捕球の瞬間の速さから等減速して止まる）で同じ向きへ運ぶ。運ぶのは握り替え全体でなく数歩だけ
    /// （<see cref="RunThroughMaxCarrySeconds"/>・<see cref="RunThroughMaxCarryM"/>で頭打ち。issue #1552）。
    /// 運ぶ距離＝捕球の瞬間の速さ×運ぶ秒÷2（等減速の距離）なので、捕球の前後で速さが途切れない。
    /// 運びが終わってから送球のリリースまでは止まっている＝足を据えた送球クリップが地面を滑らない。
    /// 捕球の時刻・位置、送球の投げ始めと到達の時刻はどれも変えない（判定は不変）。送球の起点だけが運んで止まった点になる。</para>
    ///
    /// 当てはまらない（捕りに行く移動が見つからない・近すぎる・遅すぎる・握り替えが無い）ときは null。
    /// </summary>
    public static (PlayTimeline Timeline, TimelinePoint ThrowFrom)? ApplyOutfieldRunThrough(
        PlayTimeline timeline, FieldPosition role, TimelinePoint fieldPoint, double fieldedAt, double releaseAt, FieldGeometry? field = null)
    {
        var hold = releaseAt - fieldedAt;
        if (hold <= 0.05) return null;

        var moves = timeline.Moves;
        int idx = -1;
        for (var i = 0; i < moves.Count; i++)
        {
            var m = moves[i];
            if (m.Role != role || m.Task != FielderTask.FieldBall) continue;
            if (Math.Abs(m.T1 - fieldedAt) > 0.02 || Distance(m.To, fieldPoint) > 0.05) continue;
            idx = i;
        }
        if (idx < 0) return null;

        // 捕りに行く移動の始点＝それより前の同じ野手の移動の終点（無ければ守備開始位置）
        var leg = moves[idx];
        TimelinePoint? from = null;
        double fromT1 = double.NegativeInfinity;
        for (var i = 0; i < moves.Count; i++)
        {
            var m = moves[i];
            if (i == idx || m.Role != role || m.T1 > leg.T0 + 1e-9 || m.T1 < fromT1) continue;
            from = m.To;
            fromT1 = m.T1;
        }
        if (from is null && timeline.FielderStarts is { } starts && starts.TryGetValue(role, out var s)) from = s;
        if (from is not { } start) return null;

        var dist = Distance(start, fieldPoint);
        var dur = leg.T1 - leg.T0;
        if (dist < RunThroughMinLegM || dur <= 0.05) return null;
        var speed = dist / dur * Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.RunIn);
        if (speed < RunThroughMinSpeedMps) return null;

        var carry = Math.Min(RunThroughMaxCarryM, speed * Math.Min(hold, RunThroughMaxCarrySeconds) / 2);
        var dirX = (fieldPoint.X - start.X) / dist;
        var dirZ = (fieldPoint.Z - start.Z) / dist;
        // フェンス際では、体が柵に入らない所までしか運ばない（issue #3680）
        if (field is not null)
            while (carry > 0.05 && Distance(Home, new TimelinePoint(fieldPoint.X + dirX * carry, fieldPoint.Z + dirZ * carry)) > field.FenceDistance(
                       Math.Clamp(Math.Atan2(fieldPoint.X + dirX * carry, fieldPoint.Z + dirZ * carry), -Math.PI / 4, Math.PI / 4)) - FenceBodyMarginM) carry -= 0.05;
        if (carry <= 0.05) return null;
        var carryTo = new TimelinePoint(fieldPoint.X + dirX * carry, fieldPoint.Z + dirZ * carry);
        // 上限で切った運びは等減速の秒も縮める＝始点の速さを捕球の瞬間の速さに揃える
        var carryEnd = fieldedAt + 2 * carry / speed;
        // 同じ野手が運ぶ間に別の移動を持っているなら触らない（移動が重なると FielderAt の進みが混ざる）
        for (var i = 0; i < moves.Count; i++)
            if (i != idx && moves[i].Role == role && moves[i].T0 < carryEnd && moves[i].T1 > fieldedAt) return null;

        var newMoves = new List<FielderMove>(moves.Count + 1);
        for (var i = 0; i < moves.Count; i++)
        {
            newMoves.Add(i == idx ? moves[i] with { Profile = MoveProfile.RunIn } : moves[i]);
            if (i == idx)
                newMoves.Add(new FielderMove
                {
                    Role = role, T0 = fieldedAt, T1 = carryEnd, To = carryTo,
                    Task = FielderTask.FieldBall, Profile = MoveProfile.RunOut,
                });
        }
        return (timeline with { Moves = newMoves }, carryTo);
    }

    /// <summary>
    /// 陣形が誰もカバーに付けなかったときの塁の既定の持ち主（Issue E1 のフォールバック）。
    /// 二塁だけは遊撃／二塁の両方が入り得るが、陣形表の既定（<see cref="DefensiveFormation"/>）に合わせる。
    /// </summary>
    private static FieldPosition DefaultBaseGuard(string baseName) => baseName switch
    {
        "first" => FieldPosition.FirstBase,
        "second" => FieldPosition.Shortstop,
        "third" => FieldPosition.ThirdBase,
        _ => FieldPosition.Catcher,
    };


    private static double Distance(TimelinePoint a, TimelinePoint b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// 地上の点(x, z)からファウルライン（本塁から±45°、<see cref="FieldGeometry.InFoulTerritory"/> と
    /// 同じ前提＝球場ごとの両翼長に依らない）までの垂直距離[m]（issue #1179）。
    /// 正＝フェア側（ラインまでの距離）、負＝ファウル側。本塁付近（r≈0）は方位が定まらないため NaN。
    /// </summary>
    private static double DistanceToFoulLineM(double x, double z)
    {
        var r = Math.Sqrt(x * x + z * z);
        if (r < 1e-6) return double.NaN;
        var bearing = Math.Atan2(x, z);
        var off = Math.PI / 4.0 - Math.Abs(bearing);
        return r * Math.Sin(off);
    }

    /// <summary>本塁から、近いほうのファウルラインに沿って測った距離[m]（issue #3620）。塁間に等しければ一塁・三塁の真横。</summary>
    private static double AlongFoulLineM(TimelinePoint p) => (Math.Abs(p.X) + p.Z) / Math.Sqrt(2.0);

    /// <summary>一塁駆け抜け（オーバーラン）で塁の先まで走り抜ける距離[m]（issue #443。表示専用）。</summary>
    private const double FirstBaseOverrunDistanceM = 3.5;

    /// <summary>本塁の自己フォース併殺で、処理野手が自分で本塁まで運んで踏む絵にする最大距離[m]（issue #830。表示専用）。
    /// これより遠い（マウンド付近の投手等）は捕手への送球として描く。</summary>
    private const double SelfForceCarryMaxM = 6.0;

    /// <summary>悪送球が一塁を逸れて抜ける距離[m]（issue #439。表示専用）。</summary>
    private const double ErrantThrowOvershootM = 6.0;

    // ---- 悪送球の逸れ方（issue #812。表示専用・乱数不使用） ----

    /// <summary>手前で弾む: 塁の何m手前で弾むか（送球距離の4割が上限）。</summary>
    private const double WildShortHopBeforeBaseM = 3.0;
    /// <summary>手前で弾む: 弾んだ球がグラブの所へ上がる高さ[m]。</summary>
    private const double WildShortHopApexM = 0.55;
    /// <summary>手前で弾む: グラブに当たって転がる最短距離[m]。</summary>
    private const double WildShortHopMinRollM = 2.5;
    /// <summary>横へ逸れる: 塁から本塁側へ何m横を通るか。</summary>
    private const double WildWideOffsetM = 2.0;
    /// <summary>横へ逸れる: 塁の脇を通るときの高さ[m]（伸ばしたグラブの先）。</summary>
    private const double WildWidePassHeightM = 1.2;
    /// <summary>横へ逸れる: 一塁手が塁を離れて踏み出す距離[m]。</summary>
    private const double WildWideStepM = 1.0;
    /// <summary>高く抜ける: 塁の上を通る高さ[m]（一塁手のジャンプの指先 約2.6m より上）。</summary>
    private const double WildSailPassHeightM = 3.3;
    /// <summary>横へ逸れる・高く抜ける: 塁（脇）を過ぎてから地面に落ちるまでの距離[m]。</summary>
    private const double WildLandBeyondM = 5.0;
    /// <summary>落ちた（弾いた）球が転がる速さ[m/s]。</summary>
    private const double WildRollSpeedMps = 8.0;

    /// <summary>悪送球の絵（issue #812）。球の区間・止まる点・止まる時刻・一塁手の一歩（横へ逸れるときだけ）。</summary>
    private readonly record struct WildThrowPicture(
        IReadOnlyList<BallSegment> Segments, TimelinePoint Rest, double DeadAt, (TimelinePoint To, double T0, double T1)? Step);

    /// <summary>
    /// 悪送球の球の区間を逸れ方ごとに組む（issue #812）。球は <paramref name="arrive"/>（一塁へ届くはずだった時刻）に
    /// 塁（横へ逸れるときは塁の脇）を通る。<paramref name="target"/> は投げた塁（ふつうは一塁。併殺を狙った送球なら二塁・issue #3568）。逸れ幅が無い経路（強制結果など）は従来の「先へ6m抜ける」1本。
    /// </summary>
    private static WildThrowPicture BuildWildThrow(
        FieldingPlay play, TimelinePoint fieldPoint, TimelinePoint target, double arrive, double fieldedAt,
        FieldPosition receiver, double speed)
    {
        var flightToBase = LegSeconds(Distance(fieldPoint, target), speed);
        var t0 = Math.Max(fieldedAt, arrive - flightToBase);
        var tBase = t0 + flightToBase;
        var segs = new List<BallSegment>();
        if (play.WildThrowScatterM is not { } scatter)
        {
            var over = Overshoot(fieldPoint, target, ErrantThrowOvershootM);
            var deadAt0 = t0 + LegSeconds(Distance(fieldPoint, over), speed);
            segs.Add(new BallSegment
            {
                Kind = BallSegmentKind.Throw, T0 = t0, T1 = deadAt0, From = fieldPoint, To = over, FromRole = play.FielderRole,
            });
            return new WildThrowPicture(segs, over, deadAt0, null);
        }

        var style = WildThrowStyles.Classify(scatter);
        var throwLen = Math.Max(1e-6, Distance(fieldPoint, target));
        var d = new TimelinePoint((target.X - fieldPoint.X) / throwLen, (target.Z - fieldPoint.Z) / throwLen);
        // 送球線に直交する向きのうち本塁側（＝ファウルグラウンド側）
        var n = new TimelinePoint(-d.Z, d.X);
        if (n.X * (Home.X - target.X) + n.Z * (Home.Z - target.Z) < 0) n = new TimelinePoint(-n.X, -n.Z);
        TimelinePoint Along(TimelinePoint p, TimelinePoint dir, double m) => new(p.X + dir.X * m, p.Z + dir.Z * m);
        var rise = PlayTimelineAdapterRise(flightToBase);

        switch (style)
        {
            case WildThrowStyle.ShortHop:
            {
                // 塁の手前で弾み、グラブに当たって横（ファウル側）へ転がる
                var before = Math.Min(WildShortHopBeforeBaseM, throwLen * 0.4);
                var bounce = Along(target, d, -before);
                var glove = Along(target, d, -0.3);
                var tBounce = t0 + LegSeconds(Distance(fieldPoint, bounce), speed);
                var tGlove = tBase;
                var deflect = new TimelinePoint(d.X * 0.6 + n.X * 0.8, d.Z * 0.6 + n.Z * 0.8);
                var dl = Math.Sqrt(deflect.X * deflect.X + deflect.Z * deflect.Z);
                deflect = new TimelinePoint(deflect.X / dl, deflect.Z / dl);
                var rest = Along(glove, deflect, Math.Max(WildShortHopMinRollM, scatter));
                var deadAt = tGlove + LegSeconds(Distance(glove, rest), WildRollSpeedMps);
                segs.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Throw, T0 = t0, T1 = tBounce, From = fieldPoint, To = bounce, FromRole = play.FielderRole,
                    Hops = new[] { new SegmentHop(0, 1, PlayTimelineAdapterReleaseHeight + rise, PlayTimelineAdapterReleaseHeight) },
                });
                // 弾んで上がってくる途中でグラブに当たる（u=1 で高さ≈0.64×頂点）
                segs.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Bounce, T0 = tBounce, T1 = tGlove, From = bounce, To = glove,
                    ApexHeightM = WildShortHopApexM,
                    Hops = new[] { new SegmentHop(0, 1.25, WildShortHopApexM) },
                    MissedBy = receiver, MissFraction = 1.0, WildThrow = style,
                });
                var gloveH = 4 * WildShortHopApexM * 0.8 * 0.2;
                segs.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Roll, T0 = tGlove, T1 = deadAt, From = glove, To = rest,
                    Hops = new[] { new SegmentHop(0, 0.3, gloveH + 0.15, gloveH) },
                });
                return new WildThrowPicture(segs, rest, deadAt, null);
            }
            case WildThrowStyle.Wide:
            {
                // 塁の本塁側の脇を抜けてファウルグラウンドへ。一塁手は塁を離れて手を伸ばすが届かない
                var side = Along(target, n, WildWideOffsetM);
                var land = Along(side, d, WildLandBeyondM);
                var tSide = t0 + LegSeconds(Distance(fieldPoint, side), speed);
                var tLand = tSide + LegSeconds(WildLandBeyondM, speed);
                var rest = Along(side, d, Math.Max(WildLandBeyondM + 1.0, scatter));
                var deadAt = tLand + LegSeconds(Distance(land, rest), WildRollSpeedMps);
                var throwDist = Distance(fieldPoint, land);
                segs.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Throw, T0 = t0, T1 = tLand, From = fieldPoint, To = land, FromRole = play.FielderRole,
                    LaunchHeightM = PlayTimelineAdapterReleaseHeight,
                    ApexHeightM = PlayTimelineAdapterReleaseHeight + rise,
                    PassFraction = Distance(fieldPoint, side) / throwDist,
                    PassHeightM = WildWidePassHeightM,
                    MissedBy = receiver, MissFraction = Distance(fieldPoint, side) / throwDist, WildThrow = style,
                });
                segs.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = tLand, T1 = deadAt, From = land, To = rest });
                var stepTo = Along(target, n, WildWideStepM);
                return new WildThrowPicture(segs, rest, deadAt, (stepTo, Math.Max(t0, tSide - 0.45), tSide));
            }
            default:
            {
                // 高く抜ける: 塁の上を一塁手のジャンプより高く越え、先に落ちて遠くへ転がる
                var land = Along(target, d, WildLandBeyondM);
                var tLand = tBase + LegSeconds(WildLandBeyondM, speed);
                var rest = Along(target, d, Math.Max(WildLandBeyondM + 1.0, scatter));
                var deadAt = tLand + LegSeconds(Distance(land, rest), WildRollSpeedMps);
                var throwDist = Distance(fieldPoint, land);
                segs.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Throw, T0 = t0, T1 = tLand, From = fieldPoint, To = land, FromRole = play.FielderRole,
                    LaunchHeightM = PlayTimelineAdapterReleaseHeight,
                    ApexHeightM = WildSailPassHeightM + 0.3,
                    PassFraction = throwLen / throwDist,
                    PassHeightM = WildSailPassHeightM,
                    MissedBy = receiver, MissFraction = throwLen / throwDist, WildThrow = style,
                });
                segs.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = tLand, T1 = deadAt, From = land, To = rest });
                return new WildThrowPicture(segs, rest, deadAt, null);
            }
        }
    }

    /// <summary>送球の離しの高さ[m]（再生側 <c>PlayTimelineAdapter.ThrowReleaseHeightM</c> と同じ値）。</summary>
    private const double PlayTimelineAdapterReleaseHeight = Playback.EndpointBallSegment.ThrowReleaseHeightM;
    private static double PlayTimelineAdapterRise(double flightSeconds) => Playback.EndpointBallSegment.ThrowRiseM(flightSeconds);

    /// <summary>拾い直せず確定した捕球ミスで、処理野手が拾い直しを終える時刻（接触基準を絵の時計へ直したもの。無ければ null）。</summary>
    private static double? CatchErrorReadyAt(FieldingPlay play)
        => play.ErrorKind == FieldingErrorKind.Catch && play.CatchErrorReadyAtSeconds is { } r ? ContactAt + r : null;

    /// <summary>捕球エラーで弾いたボールが転がる距離[m]と時間[s]（issue #439。表示専用）。</summary>
    private const double ErrorDeflectM = 3.0;
    private const double ErrorDeflectSeconds = 0.8;

    /// <summary>エラーに気づいて追いかけ始めるまでの反応[s]（issue #439 ①。表示専用）。</summary>
    private const double ErrorChaseReactionSeconds = 0.35;

    /// <summary>外野手のファンブル（issue #2393・表示専用）で、球がこぼれる距離の上限・下限[m]。下限も往復できない遅れ（約1.4秒未満）なら
    /// 足元へ落とす＝3D のお手玉の収録がその場で掴み直す芝居（弾いてから0.5〜0.8秒）に任せる。</summary>
    private const double FumbleSpillMaxM = 4.0, FumbleSpillMinM = 1.5;
    /// <summary>こぼれた球を追い、持って戻る速さの上限[m/s]（小走り。脚力が低ければ脚力まで）。</summary>
    private const double FumbleChaseMps = 3.5;
    /// <summary>こぼれた球を拾い上げてから戻り始めるまで[s]。</summary>
    private const double FumblePickupSeconds = 0.2;

    /// <summary>
    /// <paramref name="from"/>→<paramref name="through"/> の延長線上、<paramref name="through"/> から
    /// さらに <paramref name="extraM"/> 進んだ点（issue #439: 弾く絵・逸れる絵の終点）。
    /// 決定論の定点計算のみ＝乱数不使用。2点が同一なら方向が無いので through を返す。
    /// </summary>
    private static TimelinePoint Overshoot(TimelinePoint from, TimelinePoint through, double extraM)
    {
        var dx = through.X - from.X;
        var dz = through.Z - from.Z;
        var len = Math.Sqrt(dx * dx + dz * dz);
        if (len < 1e-6) return through;
        return new TimelinePoint(through.X + dx / len * extraM, through.Z + dz / len * extraM);
    }

    /// <summary>この打球が外野扱いの安打か（着地が外野／バウンドで内野を抜けた, Issue #63）。表示専用。</summary>
    private static bool IsOutfieldHit(FieldingPlay play) => play.RangeM > FieldGeometry.OutfieldBoundaryM || play.ThroughInfield;

    /// <summary>
    /// 打球の処理点＝エンジンの回収点(FieldedX/Z)。ボールの終端・実捕球者の移動先・送球の起点を
    /// すべてこの1点に揃える（Issue #301①②）。回収を解かない経路（ファウル・本塁打・空中捕球）は
    /// <c>null</c> なので着地点へフォールバックする＝着地点しか意味を持たない打球では従来と完全に同値
    /// （Issue #315）。以前は ThroughInfield のときだけ回収点を見ていたため、外野飛球の安打と
    /// 内野ゴロ（実捕球点が着地点とズレる Issue #261）が取り残されていた。
    /// </summary>
    private static TimelinePoint FieldPointOf(FieldingPlay play)
        => new(play.FieldedX ?? play.LandingX, play.FieldedZ ?? play.LandingZ);

    /// <summary>外野手が球を弾いた時刻[s]（拾い直しより前のときだけ。弾いていなければ null）。表示専用。</summary>
    private static double? FumbledAtSeconds(FieldingPlay play)
        => play.FielderRole is not null && play.FieldedAtSeconds is { } regained
           && (play.OutfieldFumbleAtSeconds ?? (play.ErrorKind == FieldingErrorKind.Fumble ? play.ErrorAtSeconds : null)) is { } at
           && at < regained ? at : null;

    /// <summary>
    /// 絵の上で球を捕る点＝送球の起点（issue #2404）。フェンスの跳ね返りだけ <see cref="FieldPointOf"/>（判定の回収点＝フェンス際）と
    /// 違い、その時刻に跳ね返った球が居る点になる（弾いた打球は弾いた時刻の点。拾い直しもそこで終わる）。
    /// 送球の距離・時刻・中継の判断は判定の回収点のまま計算する＝動くのは線の始まりだけ。
    /// </summary>
    private static TimelinePoint CaughtPointOf(FieldingPlay play)
    {
        if (play.Carom is not { } carom || (FumbledAtSeconds(play) ?? play.FieldedAtSeconds) is not { } at) return FieldPointOf(play);
        var meet = carom.PositionAt(at);
        return new TimelinePoint(meet.X, meet.Z);
    }

    /// <summary>
    /// 実捕球者の移動レッグを「回収時刻までに必ずボールへ着く」ように詰める（Issue #301①）。
    /// エンジンの回収時刻(<c>FieldedAtSeconds</c>)は判定を決めた確定値なので、表示側の走力計算
    /// （反応0.35s＋距離÷走力）が食い違ったときは**表示側を譲る**。これで「野手が到達する前に
    /// ボールが飛び出す＝誰も触っていないのに返球が返る」絵が構造的に消える。
    /// 間に合わないときは反応時間を削ってでも到達させる（t0 も前へずらす）。0長レッグ＝瞬間移動を
    /// 避けるため、最低 <see cref="MinFieldLegSeconds"/> は走る形にする（接触より前には遡らせない）。
    /// </summary>
    private static (double T0, double T1) ArriveByFieldedAt(double t0, double t1, double fieldedAt)
    {
        if (t1 <= fieldedAt) return (t0, t1);   // 既に間に合っている（フライを待つ等）
        var start = Math.Min(t0, Math.Max(ContactAt, fieldedAt - MinFieldLegSeconds));
        return (start, Math.Max(start, fieldedAt));
    }

    /// <summary>落とした飛球の「届かない」到着を着地より後に置く最小の幅[s]。これ未満しか置けないなら追う段と拾う段に分けない。</summary>
    private const double MissedFlyMinLateSeconds = 0.05;

    /// <summary>
    /// 落とした飛球（安打になった飛球）の処理野手のレッグ（issue #1075・表示専用）。
    /// 判定は捕球に使える時間を割り引いている（<c>CatchReachFactor</c>・フェンス際の減点）のに、絵は野手が全力で
    /// 着く時刻をそのまま使っていたので、遅れた球でも「落ちる前に落下点へ入っている」絵のまま安打になっていた。
    /// 到着を判定の遅れ <c>−CatchMarginSeconds</c> ぶん着地より後へ置く（乱数は引かない・判定は読むだけ）:
    /// <list type="bullet">
    /// <item>着地後に球が転がってから拾う（拾う時刻が着地の後）なら、①落下点へ追う（到着＝着地＋遅れ）
    /// →②着地後に拾う点へ向かい直す、の2段。</item>
    /// <item>転がらず着地の瞬間に拾う（判定の拾う時刻＝着地）なら、拾う点へ向かう1本のレッグを
    /// 拾う時刻ちょうどに着かせる＝落ちる前に着いて待っている絵にしない（拾う時刻は判定が決めた値＝それより後へは動かせない）。</item>
    /// </list>
    /// 遅れが無い（捕れた・余裕が正）ときは null＝呼び出し側が従来の1本レッグで描く。
    /// </summary>
    private static (FielderMove Chase, IReadOnlyList<FielderMove> After, IReadOnlyList<BallSegment> Hops, bool Leap)? PlanMissedFlyChase(
        FieldingPlay play, double landAt, double fieldedAt, TimelinePoint landing, TimelinePoint chaseTarget,
        TimelinePoint pickupTarget, TimelinePoint from, double speed, double startT, double reachM, FieldPosition role,
        double readyAt, bool nearWall, double wallClearanceM)
    {
        var none = Array.Empty<BallSegment>();
        // 壁を探す減速（WallSeek）は台形よりピークが高い。脚力の上限（台形のピーク）を超えないよう、平均の速さを
        // その比だけ落として計画する（LegSpeedTests）
        var planSpeed = nearWall
            ? speed * Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.Trapezoid)
                / Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.WallSeek)
            : speed;
        if (PlanMissedFlyChaseCore(play, landAt, fieldedAt, chaseTarget, pickupTarget, from, planSpeed, startT, reachM, role)
            is not { } plan) return null;
        // フェンス際（issue #1084）: 判定は壁を探して減速するぶん捕球の時間を減らしている（WallCatchPenalty）。
        // 絵も全力で壁際へ突っ込まず、長めに減速して壁際で止まる。
        // ただし着地の瞬間に拾う打球（issue #3651）は、減速して着くと「落下点で待って捕った」絵のまま安打になる
        // ＝壁のすぐ前なら跳んで届かず跳ね返りを拾う。壁から離れていれば、壁際でない打球と同じく弾んだ球を走りながら掬う
        // （フェンスに当たった跳ね返りを既に描いている打球は、その絵に任せる）
        var pickedAtLanding = play.Carom is null && plan.Chase.Task == FielderTask.FieldBall && Math.Abs(fieldedAt - landAt) <= MissedFlyMinLateSeconds
            && Distance(landing, pickupTarget) < 1.0
            && !(play.DroppedInInfield && play.Result == BattedBallResult.Error);   // 弾いた球は、弾いた先で拾い直す絵がある
        if (nearWall && pickedAtLanding && wallClearanceM < WallReboundZoneM
            && MissedFlyWallRebound(play, landAt, landing, pickupTarget, from, speed, startT, role, readyAt, wallClearanceM) is { } rebound)
            return (rebound.Chase, Array.Empty<FielderMove>(), rebound.Ball, true);
        // 壁を探して減速すると拾う時刻に体が着かない打球（長く追って壁際で拾う・issue #3680）は、減速せずに走る
        if (nearWall && !pickedAtLanding && Distance((plan.Pickup ?? plan.Chase).To, pickupTarget) > 0.5
            && PlanMissedFlyChaseCore(play, landAt, fieldedAt, chaseTarget, pickupTarget, from, speed, startT, reachM, role) is { } direct
            && Distance((direct.Pickup ?? direct.Chase).To, pickupTarget) < Distance((plan.Pickup ?? plan.Chase).To, pickupTarget) - 0.1)
            return (direct.Chase, direct.Pickup is { } p ? new[] { p } : Array.Empty<FielderMove>(), none, false);
        if (nearWall && !(pickedAtLanding && wallClearanceM >= WallReboundZoneM))
            return (plan.Chase with { Profile = MoveProfile.WallSeek },
                plan.Pickup is { } wallPickup ? new[] { wallPickup } : Array.Empty<FielderMove>(), none, false);
        // 全力のまま追う（issue #1084）: 減速して落下点で止まる台形だと、届かない球を「緩めて見送った」絵になる
        if (plan.Pickup is { } pickup)
            return FlowMissedFlyChase(plan.Chase, pickup, from, speed, fieldedAt, reachM) is { } flowed
                ? (flowed.Chase, flowed.After, none, false)
                : (plan.Chase, new[] { pickup }, none, false);
        // 着地の瞬間に拾う（1本レッグ）: 落下点で待って捕った絵になる＝球をグラブの先で弾ませて拾い直す
        if (plan.Chase.Task == FielderTask.FieldBall && Math.Abs(fieldedAt - landAt) <= MissedFlyMinLateSeconds
            && Distance(plan.Chase.To, pickupTarget) < (nearWall ? 1.0 : 0.5) && Distance(landing, pickupTarget) < (nearWall ? 1.0 : 0.5)
            && MissedFlyShortHop(play, landAt, landing, pickupTarget, from, speed, startT, role, readyAt) is { } hop)
            return (hop.Chase, hop.After, new[] { hop.Hop }, false);
        return (plan.Chase, Array.Empty<FielderMove>(), none, false);
    }

    /// <summary>落下点からフェンスまでがこの距離[m]より近い打球を、「跳んで届かず跳ね返りを拾う」絵にする（issue #3651）。</summary>
    private const double WallReboundZoneM = 4.0;
    /// <summary>跳ね返りを拾う時刻の、着地からの遅れ[s]の下限・上限（判定の遅れ＋<see cref="WallReboundExtraSeconds"/> をこの幅へ収める）。</summary>
    private const double WallReboundMinSeconds = 0.32, WallReboundMaxSeconds = 0.36, WallReboundExtraSeconds = 0.25;
    /// <summary>拾ってから球が手を離れるまでに残す秒（投げる動きは離す約0.5秒前から始まる。足りないと、しゃがんだ姿勢から1コマで投げる構えへ跳ぶ）。</summary>
    private const double WallReboundThrowLeadSeconds = 0.62;
    /// <summary>グラブの先を抜けた球が、落下点から奥へ進む距離の上限[m]（これより近い壁には当たって戻る）。</summary>
    private const double WallReboundMaxOutM = 2.0;

    /// <summary>
    /// フェンスのすぐ前に落ちて、判定では着地の瞬間に拾った飛球（issue #3651・表示専用・乱数不使用）。
    /// 野手は打った直後から追い、着地には一歩間に合わない（跳んでもグラブの先＝3D が跳ぶ芝居を出す）。球は奥へ抜けて
    /// フェンスから戻り、着いた野手が拾う。拾う場所と、投げ始めの時刻は判定のまま。間に合う時刻が作れないなら null。
    /// </summary>
    private static (FielderMove Chase, IReadOnlyList<BallSegment> Ball)? MissedFlyWallRebound(
        FieldingPlay play, double landAt, TimelinePoint landing, TimelinePoint target, TimelinePoint from,
        double speed, double startT, FieldPosition role, double readyAt, double wallClearanceM)
    {
        var total = Distance(from, target);
        var range = Math.Sqrt(landing.X * landing.X + landing.Z * landing.Z);
        if (play.CatchMarginSeconds is not { } margin || total < RunThroughMinLegM || range < 1e-6) return null;
        var latest = readyAt - WallReboundThrowLeadSeconds;
        var tp = Math.Max(landAt + Math.Clamp(WallReboundExtraSeconds - margin, WallReboundMinSeconds, WallReboundMaxSeconds), startT + total / speed);
        // 握り替えの速い野手は投げ始めが早い＝拾うのも早める。早められる下限は着地の0.25秒後（これより早いと、待って捕った絵に戻る）
        tp = Math.Max(Math.Min(tp, latest), landAt + 0.25);
        if (readyAt - tp < 0.30 || total / (tp - startT) > speed * 1.0001) return null;
        var outM = Math.Clamp(wallClearanceM, 0.3, WallReboundMaxOutM);
        var far = new TimelinePoint(landing.X + landing.X / range * outM, landing.Z + landing.Z / range * outM);
        var turnAt = landAt + (tp - landAt) * 0.45;
        return (
            new FielderMove { Role = role, T0 = StartOnTime(total, startT, tp), T1 = tp, To = target, Task = FielderTask.FieldBall },
            new[]
            {
                new BallSegment { Kind = BallSegmentKind.Bounce, T0 = landAt, T1 = turnAt, From = landing, To = far, ApexHeightM = MissedFlyHopApexM },
                new BallSegment { Kind = BallSegmentKind.Roll, T0 = turnAt, T1 = tp, From = far, To = target },
            });
    }

    /// <summary>
    /// 打った直後から動き出す出足（issue #3651）。以前は全力の速さに合わせて出足を遅らせていたので、約1秒立ち止まってから
    /// 走り出していた（1試合に約1.8本）。小走りより遅くなるほど余裕があるときだけ、小走りの速さで出足を遅らせる。
    /// </summary>
    private static double StartOnTime(double distM, double startT, double arriveAt)
        => distM / Math.Max(1e-6, arriveAt - startT) >= EasyJogMps ? startT : Math.Max(startT, arriveAt - distM / EasyJogMps);

    /// <summary>走りながら捕る絵にする、捕球余裕の上限[s]（issue #3651。これより余裕があれば先に着いて待つ）。</summary>
    internal const double RunningCatchMarginSeconds = 0.45;
    /// <summary>走りながら捕る絵にする最短の走り[m]・捕った後に運ぶ距離の上限[m]・運ぶ秒の上限・フェンスまで残す距離[m]。</summary>
    private const double RunningCatchMinRunM = 5.0, RunningCatchMaxCarryM = 2.5, RunningCatchMaxCarrySeconds = 0.7, RunningCatchWallRoomM = 1.0;

    /// <summary>
    /// ぎりぎりで間に合う外野フライを、止まらずに走りながら捕る（issue #3651・オーナー要望 2027-01-02・表示専用）。
    /// 最初は後ろへ走るときだけだった。前・斜め前へ走るときも同じ形にした（オーナー要望 2027-01-02）。
    /// 以前は捕れるフライの全部が、捕る0.2秒以上前に着いて止まって待つ絵だった。捕る時刻と場所は判定のまま。
    /// 捕った後は勢いのまま数歩運んで止まる。落球も同じ走り方＝落とす前に分からない。
    /// </summary>
    private static (FielderMove Run, FielderMove Carry)? PlanRunningFlyCatch(
        FieldingPlay play, double catchAt, TimelinePoint target, TimelinePoint from, double speed, double startT,
        double reachM, FieldPosition role, double wallClearanceM)
    {
        if (!play.IsFly || !IsOutfield(role) || play.MixupBy is not null) return null;
        if (play.Result != BattedBallResult.Out && !(play.Result == BattedBallResult.Error && play.ErrorKind == FieldingErrorKind.Catch)) return null;
        if (play.CatchMarginSeconds is not { } margin || margin < 0.0 || margin >= RunningCatchMarginSeconds) return null;
        var dist = Distance(from, target);
        if (dist < RunningCatchMinRunM || catchAt - startT <= 0.5) return null;
        double ux = (target.X - from.X) / dist, uz = (target.Z - from.Z) / dist;
        var to = StopWithinReach(from, target, speed * (catchAt - startT), reachM);
        var vEnd = Distance(from, to) / (catchAt - startT) * Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.RunIn);
        var carry = Math.Min(Math.Min(RunningCatchMaxCarryM, wallClearanceM - RunningCatchWallRoomM), vEnd * RunningCatchMaxCarrySeconds / 2);
        if (vEnd < RunThroughMinSpeedMps || carry < 0.5) return null;
        return (
            new FielderMove { Role = role, T0 = startT, T1 = catchAt, To = to, Task = FielderTask.FieldBall, Profile = MoveProfile.RunIn },
            new FielderMove
            {
                Role = role, T0 = catchAt, T1 = catchAt + 2 * carry / vEnd, To = new TimelinePoint(to.X + ux * carry, to.Z + uz * carry),
                Task = FielderTask.FieldBall, Profile = MoveProfile.RunOut,
            });
    }

    /// <summary>お見合い: 落下点の手前で止まる距離[m]・落ちる何秒前に止まるか・落ちてから動き出すまで[s]。</summary>
    private const double MixupStopM = 2.0, MixupStopBeforeSeconds = 0.5, MixupReactSeconds = 0.35;

    /// <summary>
    /// お見合いした野手1人の動き（表示専用・乱数不使用）: 自分の来た側から落下点の手前まで寄って止まり、拾う野手だけ、球が落ちてから拾いに行く。
    /// 2人が同じ側から来るときは、左右に分かれて止まる（重ならない）。間に合わない野手は、届く所で止まる。
    /// </summary>
    private static IEnumerable<FielderMove> PlanMixupLegs(
        FieldPosition role, Fielder fielder, TimelinePoint from, TimelinePoint other, TimelinePoint landing, double landAt,
        (TimelinePoint To, double At, double ReachM)? pickup)
    {
        var speed = Math.Max(4.0, fielder.Attributes.SprintSpeedMps);
        static (double X, double Z) Unit(TimelinePoint a, TimelinePoint b)
        {
            double x = a.X - b.X, z = a.Z - b.Z, n = Math.Sqrt(x * x + z * z);
            return n < 1e-6 ? (0.0, -1.0) : (x / n, z / n);
        }
        var mine = Unit(from, landing);
        var his = Unit(other, landing);
        // 2人の来る向きが近ければ（100度未満）、開いて止まる
        var between = Math.Atan2(his.X * mine.Z - his.Z * mine.X, his.X * mine.X + his.Z * mine.Z);
        var open = Math.Max(0.0, 100.0 * Math.PI / 180.0 - Math.Abs(between)) / 2.0 * (between >= 0 ? 1.0 : -1.0);
        var dir = (X: mine.X * Math.Cos(open) - mine.Z * Math.Sin(open), Z: mine.X * Math.Sin(open) + mine.Z * Math.Cos(open));
        var stop = new TimelinePoint(landing.X + dir.X * MixupStopM, landing.Z + dir.Z * MixupStopM);

        var t0 = ContactAt + 0.35;
        var stopAt = landAt - MixupStopBeforeSeconds;
        stop = CapDisplacement(from, stop, speed * Math.Max(0.0, stopAt - t0));
        var dist = Distance(from, stop);
        if (dist >= 0.5)
        {
            var need = dist / Math.Max(1e-6, stopAt - t0);
            var pace = need < EasyJogMps ? Math.Min(speed, EasyJogMps) : Math.Min(speed, need);
            yield return new FielderMove { Role = role, T0 = stopAt - dist / pace, T1 = stopAt, To = stop, Task = FielderTask.Chase };
        }
        else stop = from;
        if (pickup is not { } p) yield break;

        // 拾う: 落ちてから気づいて動く。拾う時刻は判定のまま
        var go = Math.Max(landAt + MixupReactSeconds, p.At - Distance(stop, p.To) / speed);
        if (p.At - go < 0.15) go = Math.Max(stopAt, p.At - 0.3);
        yield return new FielderMove
        {
            Role = role, T0 = go, T1 = p.At, To = StopWithinReach(stop, p.To, speed * (p.At - go), p.ReachM), Task = FielderTask.FieldBall,
        };
    }

    /// <summary>落とした飛球を拾い直す前に、勢いのまま運ぶ距離の上限[m]・秒の目安（issue #1084）。</summary>
    private const double MissedFlyCarryMaxM = 3.0, MissedFlyCarrySeconds = 0.5;
    /// <summary>グラブの先で弾ませた球を拾う時刻の、着地からの遅れの下限・上限[s]（判定の遅れをこの幅へ収める）。</summary>
    private const double MissedFlyHopMinSeconds = 0.10, MissedFlyHopMaxSeconds = 0.35;
    /// <summary>弾ませた球を拾ってから勢いのまま運び終える、着地からの上限[s]（送球の握り替えより十分前）。</summary>
    private const double MissedFlyHopCarryEndSeconds = 0.60;
    /// <summary>グラブの先で弾む球の頂点[m]。</summary>
    private const double MissedFlyHopApexM = 0.5;

    /// <summary>
    /// 2段（落下点へ追う→拾う点へ向かい直す）を、止まらずに流れる移動へ組み直す（issue #1084・表示専用）。
    /// 追う段は減速しない（<see cref="MoveProfile.RunIn"/>）。拾う点がほぼ同じ向きの先なら、巡航の速さのまま入って
    /// 最後だけ減速する（<see cref="MoveProfile.CruiseOut"/>）。向きが違えば勢いのまま少し運んで止まり
    /// （<see cref="MoveProfile.RunOut"/>）、そこから拾いに向かう。拾う時刻（判定）に間に合わないなら null＝従来の2段。
    /// </summary>
    private static (FielderMove Chase, IReadOnlyList<FielderMove> After)? FlowMissedFlyChase(
        FielderMove chase, FielderMove pickup, TimelinePoint from, double speed, double fieldedAt, double reachM)
    {
        var chaseDist = Distance(from, chase.To);
        var chaseDur = chase.T1 - chase.T0;
        if (chaseDist < RunThroughMinLegM || chaseDur <= 0.05) return null;
        var vEnd = chaseDist / chaseDur * Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.RunIn);
        if (vEnd < RunThroughMinSpeedMps) return null;
        var flowChase = chase with { Profile = MoveProfile.RunIn };
        var dir = new TimelinePoint((chase.To.X - from.X) / chaseDist, (chase.To.Z - from.Z) / chaseDist);

        var pickDist = Distance(chase.To, pickup.To);
        if (pickDist >= 0.5)
        {
            var cos = ((pickup.To.X - chase.To.X) * dir.X + (pickup.To.Z - chase.To.Z) * dir.Z) / pickDist;
            var cruiseDur = pickDist * Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.CruiseOut) / vEnd;
            if (cos >= 0.5 && chase.T1 + cruiseDur <= fieldedAt + 1e-9)
                return (flowChase, new[] { pickup with { T0 = chase.T1, T1 = chase.T1 + cruiseDur, Profile = MoveProfile.CruiseOut } });
        }

        // 向きが違う（または巡航のままでは早すぎ・遅すぎ）: 勢いのまま運んで止まり、そこから拾いに向かう
        var carry = Math.Min(MissedFlyCarryMaxM, vEnd * MissedFlyCarrySeconds / 2);
        var carryEnd = chase.T1 + 2 * carry / vEnd;
        var carryTo = new TimelinePoint(chase.To.X + dir.X * carry, chase.To.Z + dir.Z * carry);
        var need = Distance(carryTo, pickup.To);
        var (p0, p1) = ArriveByFieldedAt(carryEnd, carryEnd + need / speed, fieldedAt);
        if (p0 < carryEnd - 1e-9 || need - speed * (p1 - p0) > Math.Min(reachM, 0.5)) return null;
        var carryMove = new FielderMove
        {
            Role = chase.Role, T0 = chase.T1, T1 = carryEnd, To = carryTo, Task = chase.Task, Profile = MoveProfile.RunOut,
        };
        if (need < 0.5) return (flowChase, new[] { carryMove });
        var pickupTo = StopWithinReach(carryTo, pickup.To, speed * (p1 - p0), reachM);
        return (flowChase, new[] { carryMove, pickup with { T0 = p0, T1 = p1, To = pickupTo } });
    }

    /// <summary>
    /// 着地の瞬間に拾う（判定の拾う時刻＝着地）落とした飛球を、「グラブの先で弾んだ球を走りながら掬う」絵にする
    /// （issue #1084・表示専用）。球は落下点から野手の側へ1つ弾み、野手は減速せずに（<see cref="MoveProfile.RunIn"/>）
    /// 弾んだ先で掬い、勢いのまま落下点まで運んで止まる（<see cref="MoveProfile.RunOut"/>）＝送球の起点・時刻は不変。
    /// 掬う時刻は着地＋判定の遅れ（<see cref="MissedFlyHopMinSeconds"/>〜<see cref="MissedFlyHopMaxSeconds"/>へ収める）。
    /// 乱数は引かない。間に合わない（送球の握り替えに食い込む）なら null＝従来の1本レッグ。
    /// </summary>
    private static (FielderMove Chase, IReadOnlyList<FielderMove> After, BallSegment Hop)? MissedFlyShortHop(
        FieldingPlay play, double landAt, TimelinePoint landing, TimelinePoint target, TimelinePoint from,
        double speed, double startT, FieldPosition role, double readyAt)
    {
        if (play.CatchMarginSeconds is not { } margin) return null;
        var total = Distance(from, target);
        if (total < RunThroughMinLegM) return null;
        var ux = (target.X - from.X) / total;
        var uz = (target.Z - from.Z) / total;
        var factor = Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.RunIn);
        var carryEndAt = Math.Min(landAt + MissedFlyHopCarryEndSeconds, readyAt - 0.15);

        // 掬う時刻 tp と運ぶ距離 c を同時に決める: 終点の速さ vEnd で運ぶ等減速の距離 c = vEnd·(carryEnd−tp)/2、
        // vEnd = (total−c)/(tp−t0)·factor。打った直後から走り（StartOnTime）、全力でも間に合わなければ遅れて掬う
        var tp = landAt + Math.Clamp(-margin, MissedFlyHopMinSeconds, MissedFlyHopMaxSeconds);
        double c = 0, t0 = startT;
        for (var iter = 0; iter < 3; iter++)
        {
            t0 = StartOnTime(total - c, startT, tp);
            var run = tp - t0;
            if (run <= 0.05) return null;
            if ((total - c) / run > speed + 1e-9) tp = startT + (total - c) / speed;   // 全力でも間に合わない
            var k = factor * Math.Max(0, carryEndAt - tp) / 2 / (tp - t0);
            c = Math.Min(MissedFlyCarryMaxM, k * total / (1 + k));
        }
        if (carryEndAt - tp < 0.15 || c < 0.3) return null;
        var vEnd = (total - c) / (tp - t0) * factor;
        var p = new TimelinePoint(target.X - ux * c, target.Z - uz * c);
        var chase = new FielderMove
        {
            Role = role, T0 = t0, T1 = tp, To = p, Task = FielderTask.FieldBall, Profile = MoveProfile.RunIn,
        };
        var carryMove = new FielderMove
        {
            Role = role, T0 = tp, T1 = tp + 2 * c / vEnd, To = target, Task = FielderTask.FieldBall,
            Profile = MoveProfile.RunOut,
        };
        var hop = new BallSegment
        {
            Kind = BallSegmentKind.Bounce, T0 = landAt, T1 = tp, From = landing, To = p, ApexHeightM = MissedFlyHopApexM,
        };
        return (chase, new[] { carryMove }, hop);
    }

    private static (FielderMove Chase, FielderMove? Pickup)? PlanMissedFlyChaseCore(
        FieldingPlay play, double landAt, double fieldedAt, TimelinePoint chaseTarget, TimelinePoint pickupTarget,
        TimelinePoint from, double speed, double startT, double reachM, FieldPosition role)
    {
        if (!play.IsFly && !play.DroppedInInfield || play.CatchMarginSeconds is not { } margin || margin >= 0.0) return null;
        if (!play.DroppedInInfield && play.Result is not (BattedBallResult.Single or BattedBallResult.Double or BattedBallResult.Triple)) return null;

        // 走りの速さ: 到着に間に合う速さ（歩き〜脚力）。小走りへ切り上げて早く着いてしまうときは、
        // 出足を遅らせて到着を合わせる。歩きと走りの収録の隙間の速さは足が滑る
        (double T0, double T1, double Pace) Run(TimelinePoint target, double arrive)
        {
            var dist = Distance(from, target);
            var need = dist / Math.Max(1e-6, arrive - startT);
            var pace = need <= EasyPaceMinMps ? EasyPaceMinMps
                : need < EasyJogMps ? Math.Min(speed, EasyJogMps)
                : Math.Min(speed, need);
            var t0 = Math.Max(startT, arrive - dist / pace);
            return (t0, t0 + dist / pace, pace);
        }

        // 落ちてすぐ弾んだ先で拾う打球（issue #3680）: 落下点まで追うと、拾う時刻に体が拾う点へ着けない（球から数m離れて拾う絵になる）。
        // 追う先を拾う点の側へ半分までずらし、体が拾う点へ着ける一番落下点に近い所を追う。それでも着けなければ、拾う点へまっすぐ向かう1本にする
        var straight = false;
        if (Distance(chaseTarget, pickupTarget) is var apart && apart >= 0.5)
        {
            TimelinePoint? aim = null;
            for (var u = 0.0; u < 0.55 && aim is null; u += 0.1)
            {
                var at = new TimelinePoint(chaseTarget.X + (pickupTarget.X - chaseTarget.X) * u, chaseTarget.Z + (pickupTarget.Z - chaseTarget.Z) * u);
                var arrive = Math.Min(landAt - margin, fieldedAt - Math.Max(MinFieldLegSeconds, apart * (1.0 - u) / speed));
                if (arrive - landAt >= MissedFlyMinLateSeconds && Distance(from, at) >= 0.5 && Distance(from, at) <= speed * (arrive - startT)) aim = at;
            }
            straight = aim is null;
            chaseTarget = aim ?? chaseTarget;
        }

        // ①落下点へ追う→②拾う点へ向かい直す。拾う段は脚力で走れる長さを残す（守備範囲 reachM ぶんは手が埋める
        // ＝StopWithinReach と同じ考え方）。残さないと拾う段が詰まって脚力を超える（LegSpeedTests）。
        // 残せない（遅れの見せ方が頭打ち・追う段が拾う時刻へ食い込む）ときは1本レッグへ落とす
        var chaseDist = Distance(from, chaseTarget);
        var pickupNeed = Math.Max(MinFieldLegSeconds, Distance(chaseTarget, pickupTarget) / speed);
        var lateArrive = Math.Min(landAt - margin, fieldedAt - pickupNeed);
        if (!straight && chaseDist >= 0.5 && lateArrive - landAt >= MissedFlyMinLateSeconds)
        {
            var (t0, t1, pace) = Run(chaseTarget, lateArrive);
            if (t1 <= fieldedAt - MinFieldLegSeconds + 1e-9)
            {
                var chaseTo = StopWithinReach(from, chaseTarget, pace * (t1 - t0), reachM);
                var pickupDist = Distance(chaseTo, pickupTarget);
                var chase = new FielderMove { Role = role, T0 = t0, T1 = t1, To = chaseTo, Task = FielderTask.Chase };
                if (pickupDist < 0.5) return (chase with { Task = FielderTask.FieldBall }, null);
                var (p0, p1) = ArriveByFieldedAt(t1, t1 + pickupDist / speed, fieldedAt);
                if (pickupDist - speed * (p1 - p0) <= reachM)
                {
                    var pickupTo = StopWithinReach(chaseTo, pickupTarget, speed * (p1 - p0), reachM);
                    return (chase, new FielderMove { Role = role, T0 = p0, T1 = p1, To = pickupTo, Task = FielderTask.FieldBall });
                }
            }
        }

        // 1本: 拾う点へ向かうレッグを、拾う時刻（判定が決めた値＝それより後へは動かせない）か遅れの先の早いほうに着かせる
        if (Distance(from, pickupTarget) < 0.5) return null;
        var (s0, s1, sPace) = Run(pickupTarget, Math.Min(landAt - margin, fieldedAt));
        (s0, s1) = ArriveByFieldedAt(s0, s1, fieldedAt);
        var stop = StopWithinReach(from, pickupTarget, sPace * (s1 - s0), reachM);
        return (new FielderMove { Role = role, T0 = s0, T1 = s1, To = stop, Task = FielderTask.FieldBall }, null);
    }

    /// <summary>
    /// 落下点がフェンス際（判定のフェンス際の減点 <see cref="FieldingCoefficients.WallCatchPenalty"/> が効く範囲）か。
    /// 距離の測り方は判定と同じ（本塁→落下点の径方向でフェンスまで）。ファウルラインの外は柵をライン上の距離で頭打ちにする
    /// （<see cref="ClampToFence"/> と同じ）。
    /// </summary>
    private static bool IsNearWall(TimelinePoint landing, FieldGeometry field, double bearingDeg, FieldingCoefficients coeff)
        => coeff.WallCatchPenalty(WallClearance(landing, field, bearingDeg)) > 0.0;

    /// <summary>落下点からフェンスまでの距離[m]（本塁→落下点の径方向。<see cref="IsNearWall"/> と同じ測り方）。</summary>
    private static double WallClearance(TimelinePoint landing, FieldGeometry field, double bearingDeg)
        => field.FenceDistance(Math.Clamp(bearingDeg, -45.0, 45.0) * Math.PI / 180.0) - Math.Sqrt(landing.X * landing.X + landing.Z * landing.Z);

    /// <summary>実捕球者の移動レッグの最短表示長[s]（瞬間移動に見せないための下限）。</summary>
    private const double MinFieldLegSeconds = 0.12;

    /// <summary>急がない移動の最低ペース[m/s]（歩き。issue fielder-leg-speed-by-distance）。これより遅くは
    /// 動かさない＝期限が遠くても止まって見えず、着いたら待つ。0.9＝歩きの収録（Walk 0.73 m/s×再生倍率上限 1.45
    /// ＝巡航 1.06）とシャッフル（1.35×1.45＝1.96）の両方に収まる速さ。2.0 だと巡航 2.35 でシャッフルが一度も
    /// 選ばれず、1.5 だと巡航 1.76 が歩き（≤1.06）と走り（≥2.57）の収録の隙間に落ちて足が滑る（実測 2026-08-18:
    /// 目立つ 7%→18%）。</summary>
    private const double EasyPaceMinMps = 0.9;

    /// <summary>急がない移動の小走り[m/s]（同上）。歩きより速く必要な移動はここへ切り上げる＝走りの収録
    /// （4.28 m/s×再生倍率下限 0.6＝巡航 2.57）に収まる速さ。</summary>
    private const double EasyJogMps = 2.2;

    /// <summary>余裕のあるフライで落下点に着いておく、捕球からの猶予[s]（同上）。</summary>
    private const double FlySettleSeconds = 0.5;

    /// <summary>内野手が捕るフライで外野手が捕りに行く対象とする、落下点までの最大距離[m]（issue #2106）。これより遠い外野手は動かさない。</summary>
    private const double FlyApproachReachM = 38.0;

    /// <summary>外野手が内野手の捕る落下点の手前で止まる距離[m]（捕る野手が決まっているので突っ込みきらない・issue #2106）。</summary>
    private const double FlyApproachStandoffM = 10.0;

    /// <summary>外野手が捕りに行く距離の上限[m]（issue #2106）。</summary>
    private const double FlyApproachMaxM = 12.0;

    /// <summary>これ未満しか動けない（動かす距離が足りない）外野手は動かさない[m]（issue #2106）。</summary>
    private const double FlyApproachMinM = 2.0;

    /// <summary>塁カバーで送球到達より前に着いておく猶予[s]（同上）。</summary>
    private const double CoverSetSeconds = 0.4;

    /// <summary>一塁送球を、受け手が一塁へ着いてから着かせるときの余裕[s]（issue #672）。</summary>
    private const double ReceiverSetSeconds = 0.05;

    /// <summary>
    /// 捕ってから体が動き出すまでの「捕る間」の上限[s]（issue #1853・表示専用）。捕りに行く動き
    /// （<see cref="ArriveByFieldedAt"/>）は捕球の時刻ちょうどに終わるので、運ぶ動きが同じ時刻から始まると
    /// 走ってきた勢いのまま向きだけ変えて走り続ける＝「捕りながら動く」絵になる。3U の運び・自己フォースの運び
    /// （<see cref="WithCarryLeg"/>）がここだけ止まって収める。運び終わりの時刻（判定）は動かさず、間の分は脚を速める
    /// （<see cref="SettleBeforeCarry"/>）。3-6-3 の「止まって二塁へ投げる」は捕球から投げ始め（<c>releaseAt</c>）まで止める。
    /// </summary>
    private const double CatchSettleSeconds = 0.20;

    /// <summary>送球のリリースのあと、体が次の動きへ移るまでの間[s]（issue #1853。投げ終わりの体勢が戻る時間）。</summary>
    private const double ThrowRecoverSeconds = 0.10;

    /// <summary>
    /// 捕る間[s]。<paramref name="availableSeconds"/>＝捕球から運び終わりまで・<paramref name="runM"/>＝運ぶ距離。
    /// 間を取っても脚力（<paramref name="speedMps"/>）を超えない範囲まで（足りなければ縮め、0まで詰める）。
    /// </summary>
    private static double SettleBeforeCarry(double availableSeconds, double runM, double speedMps)
        => Math.Max(0.0, Math.Min(CatchSettleSeconds, availableSeconds - runM / Math.Max(1e-9, speedMps)));

    /// <summary>走路取りの巧い野手が飛球へ出足を早められる上限[s]（接触より前＝打者の振りを読んだ分。表示専用）。</summary>
    private const double FlyJumpAnticipationSeconds = 0.10;

    /// <summary>その塁へ向かう送球（<see cref="BallSegment.ToBase"/>）の到達時刻。無ければ null。</summary>
    private static double? ThrowArriveAtBase(IReadOnlyList<BallSegment> ball, string? baseName)
    {
        if (baseName is null) return null;
        double? arrive = null;
        foreach (var b in ball)
        {
            if (b.Kind != BallSegmentKind.Throw || b.ToBase != baseName) continue;
            if (arrive is null || b.T1 < arrive) arrive = b.T1;
        }
        return arrive;
    }

    private static string PositionName(FieldPosition p) => FieldPositionNames.Katakana(p);

    /// <summary>
    /// 安打の方向名。内野を抜けた打球（着地が FieldGeometry.OutfieldBoundaryM 超）は着地方位で左中右に分類し、
    /// 内野内なら処理野手のポジション名を使う。頭上を抜けた打球を「セカンド前」等と誤表示しない。
    /// FormationTable.Classify と同じ外野境界(±15°)を使う。判定・乱数には影響しない。
    /// </summary>
    private static string AreaName(FieldingPlay play)
    {
        if (IsOutfieldHit(play))
        {
            if (play.BearingDeg < -15.0) return "レフト";
            if (play.BearingDeg > 15.0) return "ライト";
            return "センター";
        }
        return play.FielderRole is { } r ? PositionName(r) : "";
    }

    /// <summary>
    /// 外野ゴロ（issue #1130）の実況文（"ライトゴロ" 等）。落ちたフライを拾った外野手が、待った一塁走者を二塁で
    /// 封殺した打席＝記録は安打でなく野選の凡打。打球の方向名は安打と同じ <see cref="AreaName"/>。表示専用。
    /// </summary>
    public static string DescribeOutfieldForceOut(FieldingPlay play)
        => AreaName(play) is { Length: > 0 } a ? $"{a}ゴロ" : "外野ゴロ";

    /// <summary>
    /// 守備結果を守備位置・打球種別から具体的な実況文にする（"ショートゴロ" "レフト前ヒット" 等）。
    /// 表示専用。判定・乱数には一切影響しない（既存の FieldingPlay から派生するだけ）。
    /// 凡打は処理した野手名（FielderRole）、安打は着地方向（AreaName）で命名する。
    /// <b>失策は失策を犯した野手名</b>（ErrorFielderRole。トンネル＝issue #632 では処理野手が回収する
    /// 外野手なので、FielderRole のままだと「レフトのエラー」＝抜かれた内野手の失策が外野手の名前で出る）。
    /// </summary>
    public static string DescribeResult(FieldingPlay play)
    {
        var namedRole = play.Result == BattedBallResult.Error
            ? play.ErrorFielderRole ?? play.FielderRole
            : play.FielderRole;
        var pos = namedRole is { } r ? PositionName(r) : "";
        if (play.InfieldFlyDropped) return "インフィールドフライでアウト";   // 落ちても打者はアウト（issue #3531）
        return play.Result switch
        {
            BattedBallResult.HomeRun => "ホームラン",
            BattedBallResult.Foul => "ファウル",
            BattedBallResult.Error => pos.Length > 0 ? $"{pos}のエラー" : "エラー",
            BattedBallResult.Out when play.FoulFly => $"{pos}ファウルフライ",   // issue #830
            BattedBallResult.Out => play.IsFly ? $"{pos}フライ" : $"{pos}ゴロ",
            // 内野ゴロで間に合わなかった安打（送球あり）＝内野安打。
            BattedBallResult.Single when play.MixupBy is not null => "お見合いでヒット",
            BattedBallResult.Double when play.MixupBy is not null => "お見合いで二塁打",
            BattedBallResult.Triple when play.MixupBy is not null => "お見合いで三塁打",
            BattedBallResult.Single when !play.IsFly && play.ThrowArriveSeconds is not null => "内野安打",
            BattedBallResult.Single => AreaName(play) is { Length: > 0 } a ? $"{a}前ヒット" : "ヒット",
            BattedBallResult.Double => AreaName(play) is { Length: > 0 } a ? $"{a}への二塁打" : "二塁打",
            BattedBallResult.Triple => AreaName(play) is { Length: > 0 } a ? $"{a}への三塁打" : "三塁打",
            _ => "ヒット",
        };
    }

    private static string BaseName(int b) => b switch { 1 => "first", 2 => "second", 3 => "third", _ => "home" };

    /// <summary>
    /// 打者がアウトになる瞬間（「打」のアウト判定イベント＝一塁への送球の到達）。無ければ一塁到達時刻。
    /// 封殺は送球が打者より先に着いて成立するので、<see cref="FindBatterArrive"/> より早い。
    /// </summary>
    private static double FindBatterOutAt(PlayTimeline timeline)
    {
        foreach (var j in timeline.Judgements)
            if (j.Label == "打" && j.Kind == JudgementKind.Out) return j.T;
        return FindBatterArrive(timeline);
    }

    /// <summary>この打球で最後にアウトが決まった時刻。アウトの判定が無ければ <see cref="FindBatterOutAt"/>。</summary>
    private static double LastOutAt(PlayTimeline timeline)
    {
        var last = double.NegativeInfinity;
        foreach (var j in timeline.Judgements)
            if (j.Kind == JudgementKind.Out) last = Math.Max(last, j.T);
        return double.IsNegativeInfinity(last) ? FindBatterOutAt(timeline) : last;
    }

    private static double FindBatterArrive(PlayTimeline timeline)
    {
        foreach (var r in timeline.Runners)
        {
            if (r.Label == "打") return r.T1;
        }
        return ContactAt + 4.3;
    }

    /// <summary>
    /// ベースカバーのレッグの到達時刻[s]。球の到達の <see cref="CoverSetSeconds"/> 前に着く急ぎ度を、
    /// 距離（fielder-leg-speed-by-distance）から決める。間に合わない距離なら全力。
    /// </summary>
    private static double CoverLegEnd(double t0, double dist, double ballArrive, double sprintSpeed)
    {
        var deadline = ballArrive - CoverSetSeconds;
        if (deadline - t0 <= 1e-6) return t0 + dist / sprintSpeed;   // 間に合わない＝全力
        var need = dist / (deadline - t0);
        var pace = need <= EasyPaceMinMps ? EasyPaceMinMps
            : need < EasyJogMps ? Math.Min(sprintSpeed, EasyJogMps)
            : Math.Min(sprintSpeed, need);
        return t0 + dist / pace;
    }

    /// <summary>
    /// ベースカバーのレッグの急ぎ度を、後から描き足した送球の到達（<paramref name="ballArrive"/>）へ引き直す
    /// （fielder-leg-speed-by-distance と同じ式）。陣形ループは差し替え前の送球を期限に急ぎ度を決めているので、
    /// 送球を早く着く別経路へ差し替えると、受け手が悠々と歩いて球より遅れてベースへ着く。
    /// 早める方向にだけ直す（遅くはしない）。該当レッグが無ければ <paramref name="moves"/> をそのまま返す。
    /// </summary>
    private static IReadOnlyList<FielderMove> RepaceCoverLeg(
        PlayTimeline timeline, IReadOnlyList<FielderMove> moves, FieldPosition role, TimelinePoint basePt,
        double ballArrive, double sprintSpeed)
    {
        var idx = -1;
        for (var i = 0; i < moves.Count; i++)
        {
            if (moves[i].Role == role && moves[i].Task == FielderTask.CoverBase && Distance(moves[i].To, basePt) < 1.0)
            {
                idx = i;
                break;
            }
        }
        if (idx < 0) return moves;

        var mv = moves[idx];
        var start = timeline.FielderStarts is { } starts && starts.TryGetValue(role, out var s0) ? s0 : mv.To;
        var t1 = CoverLegEnd(mv.T0, Distance(start, mv.To), ballArrive, sprintSpeed);
        if (t1 >= mv.T1) return moves;

        var updated = new List<FielderMove>(moves);
        updated[idx] = mv with { T1 = t1 };
        return updated;
    }

    /// <summary>
    /// 球を持って塁へ運ぶ野手（自己フォース）の体のレッグを足す。球（<see cref="BallSegmentKind.Carry"/>）だけが
    /// 動いて運び手が立ち尽くす絵を避ける。出発は捕球後にその野手が居る点・到達は球の到達に合わせ、
    /// 走り切れない分は守備範囲ぶんで詰める（<see cref="StopWithinReach"/>。脚力を超えさせない）。
    /// </summary>
    private static IReadOnlyList<FielderMove> WithCarryLeg(
        PlayTimeline timeline, IReadOnlyList<FielderMove> moves, FieldPosition? carrier, TimelinePoint to,
        double t0, double t1, List<BallSegment> ball, double? speedMps = null, double runUpMps = 0.0)
    {
        if (carrier is not { } role || t1 <= t0 + 1e-6) return moves;
        var from = FielderPositionAt(timeline with { Moves = moves }, role, t0);
        if (Distance(from, to) < 0.5 || IsBusy(moves, role, t0, t1)) return moves;
        // 秒を本人の脚で組んだ呼び出し（自己フォース・issue #1549）は同じ速さで「走り切れるか」を見る（平均の脚だと
        // 速い野手の走り込みが「走り切れない」と判定されて足されない）。
        var speed = Math.Max(4.0, speedMps ?? new FielderAttributes().SprintSpeedMps);
        var runnableM = speed * (t1 - t0);
        var stop = StopWithinReach(from, to, runnableM, CarryReachM);
        // 守備範囲で埋めても走り切れない遠さ（球の秒が肩の速さのため）は、人の脚力を超える絵になるので足さない。
        if (Distance(from, stop) < 0.5 || Distance(from, stop) > runnableM + 1e-6) return moves;
        if (runUpMps > 0.0 && FlowThroughCatch(timeline, moves, role, from, stop, t0, t1) is { } flow) return flow;
        // 捕る間（issue #1853）: 捕球の時刻から走り出さず、止まって収めてから運ぶ。球の運びも同じ時刻から始める（始点は球の位置のまま＝転がりと途切れない）。
        var legT0 = t0 + SettleBeforeCarry(t1 - t0, Distance(from, stop), speed);
        RetimeCarry(ball, to, legT0);
        var list = new List<FielderMove>(moves)
        {
            new() { Role = role, T0 = legT0, T1 = t1, To = stop, Task = FielderTask.CoverBase },
        };
        return list;
    }

    /// <summary>走り抜けて踏む絵にする、捕る前後の向きの差の上限（余弦。約50°）。これより曲がるなら、一度踏ん張ってから向きを変える。</summary>
    private const double FlowThroughMinCos = 0.64;

    /// <summary>
    /// 塁へ走ってきた勢いのまま踏む体の動き（表示専用・乱数不使用）。捕りに行く動きを捕球の時刻ちょうどに着くよう伸ばして減速せずに
    /// 通過させ（既定は全力で早く着いて待つ）、運びをその速さのまま始めて塁で止める。捕る時刻・踏む時刻は変えない。
    /// 走りが遅い・向きが大きく変わるときは null＝止まって収めてから運ぶ従来の形。
    /// </summary>
    private static IReadOnlyList<FielderMove>? FlowThroughCatch(
        PlayTimeline timeline, IReadOnlyList<FielderMove> moves, FieldPosition role, TimelinePoint caughtAt, TimelinePoint to, double t0, double t1)
    {
        var idx = -1;
        for (var i = 0; i < moves.Count; i++)
            if (moves[i].Role == role && moves[i].T1 <= t0 + 0.02 && (idx < 0 || moves[i].T1 > moves[idx].T1)) idx = i;
        if (idx < 0 || moves[idx].Task != FielderTask.FieldBall) return null;
        var leg = moves[idx];
        var start = FielderPositionAt(timeline with { Moves = moves }, role, leg.T0);
        double ax = caughtAt.X - start.X, az = caughtAt.Z - start.Z, bx = to.X - caughtAt.X, bz = to.Z - caughtAt.Z;
        double a = Math.Sqrt(ax * ax + az * az), b = Math.Sqrt(bx * bx + bz * bz), dur = t0 - leg.T0;
        if (dur <= 0.05 || a < RunThroughMinLegM || b < 1e-6) return null;
        if (a / dur * Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.RunIn) < RunThroughMinSpeedMps) return null;
        if ((ax * bx + az * bz) / (a * b) < FlowThroughMinCos) return null;
        var flow = new List<FielderMove>(moves) { [idx] = leg with { T1 = t0, Profile = MoveProfile.RunIn } };
        flow.Add(new FielderMove { Role = role, T0 = t0, T1 = t1, To = to, Task = FielderTask.CoverBase, Profile = MoveProfile.Linear });
        // 塁の上でぴたりとは止まれない: 踏んだ勢いのまま1歩流れて止まり、そこから投げる
        var past = Math.Min(RunPastBagMaxM, b / (t1 - t0) * RunPastBagSeconds / 2);
        flow.Add(new FielderMove
        {
            Role = role, T0 = t1, T1 = t1 + RunPastBagSeconds, To = new TimelinePoint(to.X + bx / b * past, to.Z + bz / b * past),
            Task = FielderTask.CoverBase, Profile = MoveProfile.RunOut,
        });
        return flow;
    }

    /// <summary>走り抜けて塁を踏んだ後、止まるまでの秒と、流れる距離の上限[m]（握り替え 0.70秒の前半で止まる＝足を据えて投げられる）。</summary>
    private const double RunPastBagSeconds = 0.30, RunPastBagMaxM = 1.0;

    /// <summary>処理した野手が自分で踏む塁へ、ほかの野手がカバーに入るとき、手前で止める距離[m]（重なって立たない。表示専用）。</summary>
    private const double YieldBagM = 3.0;

    /// <summary>自分で踏む野手（<paramref name="carrier"/>）に塁を空けて、カバーに来る野手を手前で止める。もう塁の近くにいる野手は動かさない。</summary>
    private static IReadOnlyList<FielderMove> YieldBag(
        PlayTimeline timeline, IReadOnlyList<FielderMove> moves, FieldPosition? carrier, TimelinePoint bag)
    {
        List<FielderMove>? yielded = null;
        for (var i = 0; i < moves.Count; i++)
        {
            var m = moves[i];
            if (m.Role == carrier || m.Task != FielderTask.CoverBase || Distance(m.To, bag) >= 0.5) continue;
            var from = FielderPositionAt(timeline with { Moves = moves }, m.Role, m.T0);
            var dist = Distance(from, m.To);
            if (dist <= YieldBagM + 0.5) continue;
            var u = (dist - YieldBagM) / dist;
            yielded ??= new List<FielderMove>(moves);
            yielded[i] = m with
            {
                T1 = m.T0 + (m.T1 - m.T0) * u, To = new TimelinePoint(from.X + (m.To.X - from.X) * u, from.Z + (m.To.Z - from.Z) * u),
            };
        }
        return yielded ?? moves;
    }

    /// <summary>
    /// 運び（<see cref="BallSegmentKind.Carry"/>）の始まりを、体が動き出す時刻へ合わせる（issue #1853）。
    /// <paramref name="from"/> を渡すと始点も体が止まった位置へ替える（球が体へ飛び移らない）。到達（T1）・行き先はそのまま。
    /// <paramref name="to"/> に着く運びが無ければ何もしない。
    /// </summary>
    private static void RetimeCarry(List<BallSegment> ball, TimelinePoint to, double t0, TimelinePoint? from = null)
    {
        for (var i = 0; i < ball.Count; i++)
        {
            var seg = ball[i];
            if (seg.Kind != BallSegmentKind.Carry || Distance(seg.To, to) >= 0.5 || t0 >= seg.T1) continue;
            ball[i] = seg with { T0 = Math.Max(seg.T0, t0), From = from ?? seg.From };
            return;
        }
    }

    /// <summary>球を拾った捕手が、自分で本塁へ走って踏むときの一番速い所の速さ[m/s]（表示専用）。</summary>
    private const double CatcherCarryTopMps = 8.0;

    /// <summary>運び手が手を伸ばして届く分（<see cref="BuildBattedBall"/> の既定 fielderReachM と同じ）。</summary>
    private const double CarryReachM = 4.20;

    /// <summary>
    /// この野手が [t0,t1) に別のレッグで走っているか（レッグの二重付与よけ）。
    ///
    /// <para>再生の <c>PlaybackEvaluator.FielderAt</c> は同じ役の移動を**順に合成**する（前のレッグの
    /// 到達点を次のレッグの出発点にする）ので、時刻が重なった2本は「両方の行き先へ同時に寄る」
    /// 合成移動になり、どちらのレッグの尺よりも速く動く。判定には出ず絵にも「向きが変」としか
    /// 出ないので、重なりを作る側で塞ぐ（検出は LegSpeedTests / PictureNeverSplitsAFielder）。</para>
    /// </summary>
    private static bool IsBusy(IReadOnlyList<FielderMove> moves, FieldPosition role, double t0, double t1)
    {
        foreach (var m in moves)
        {
            if (m.Role != role) continue;
            if (m.T0 < t1 - 1e-9 && t0 < m.T1 - 1e-9) return true;
        }
        return false;
    }

    private static Fielder? Find(IReadOnlyList<Fielder> fielders, FieldPosition pos)
    {
        foreach (var f in fielders)
        {
            if (f.Position == pos) return f;
        }
        return null;
    }

    private static TimelinePoint ResolveTarget(
        FormationAssignment a, TimelinePoint ball, FieldGeometry field, TimelinePoint from, TimelinePoint fieldBallTarget)
    {
        switch (a.Task)
        {
            case FielderTask.FieldBall:
                return fieldBallTarget;
            case FielderTask.CoverBase:
                // 一塁のみ、送球元（ball＝実捕球点）側へ寄せる。またぐ絵を防ぐ（Issue #419）。
                return a.Target == "first" ? FirstBaseCoverPoint(field, ball) : BasePoint(field, a.Target);
            case FielderTask.Cutoff:
            {
                // 中継: 打球と送球先の中間点に立つ。
                var target = BasePoint(field, a.Target);
                return new TimelinePoint((ball.X + target.X) / 2.0, (ball.Z + target.Z) / 2.0);
            }
            case FielderTask.Backup:
            {
                // バックアップ: 対象（塁 or 打球）の後方へ回る。
                var anchor = a.Target == "ball" ? ball : BasePoint(field, a.Target);
                var dx = anchor.X - from.X;
                var dz = anchor.Z - from.Z;
                var len = Math.Max(1.0, Math.Sqrt(dx * dx + dz * dz));
                var to = new TimelinePoint(anchor.X + dx / len * 6.0, anchor.Z + dz / len * 6.0);
                if (IsOutfield(a.Position))
                {
                    // 外野手は打球の前（内野側）へ突っ込まない（#1）。持ち場の深さより前に出さず、
                    // 寄る距離も抑える（内野ゴロで外野がグッと前進して見えるのを防ぐ）。
                    var z = Math.Max(to.Z, from.Z - 4.0);
                    to = CapDisplacement(from, new TimelinePoint(to.X, z), 8.0);
                }
                return to;
            }
            default:
                return from;
        }
    }

    private static bool IsOutfield(FieldPosition p) =>
        p is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField;

    /// <summary>from→to の変位を最大 maxDist[m] に丸める（方向は保持）。表示演出。</summary>
    private static TimelinePoint CapDisplacement(TimelinePoint from, TimelinePoint to, double maxDist)
    {
        var dx = to.X - from.X;
        var dz = to.Z - from.Z;
        var d = Math.Sqrt(dx * dx + dz * dz);
        if (d <= maxDist || d < 1e-9) return to;
        var s = maxDist / d;
        return new TimelinePoint(from.X + dx * s, from.Z + dz * s);
    }

    /// <summary>フェンス際の見送り余白[m]（フェンスへめり込ませない）。</summary>
    private const double FenceApproachMarginM = 1.0;

    /// <summary>
    /// フェンス際で球を処理する野手の体の中心をフェンスから離す距離[m]（issue #771）。体の半径（約0.3m）＋
    /// 余白。手（リーチ）で拾う距離なので判定の回収点・時刻とは食い違わない。
    /// </summary>
    internal const double FenceBodyMarginM = 0.6;
    /// <summary>捕り損ねた球がフェンスに当たる位置（面から球の中心まで[m]）と、当たった後の速さの割合（issue #3664）。</summary>
    private const double SpillWallContactM = 0.1, SpillWallSpeedRatio = 0.4;

    /// <summary>跳ね返りの球へ手が届く距離[m]（体はこの手前で止まる）と、捕ってから投げ出すまでに残す最短の秒（issue #2395・表示専用）。</summary>
    internal const double CaromGloveReachM = 0.5, CaromCatchToReleaseSeconds = 0.55;

    /// <summary>
    /// 抜けた打球を追う内野手が、最接近点を越えて打球の進行方向（本塁→最接近点の向き）へ流れる距離[m]
    /// （issue #1591・表示専用）。「数歩」ぶん。以前の4.2m頭打ち（#336②）は撤去。
    /// </summary>
    private const double ChaseFollowThroughM = 3.0;

    /// <summary>追うレッグの終点を、絵の球が通り過ぎてからこの秒以上あとに着かせる（球の線の上で構えて待たない・issue #1940）。</summary>
    private const double ChaseBallPassMarginSeconds = 0.5;

    /// <summary>トンネルで抜かれる内野手が、球が来る何秒前に捕球点へ着いて構えるか（issue #2285・表示専用）。</summary>
    private const double TunnelSetSeconds = 0.5;

    /// <summary>トンネルで抜かれた内野手が、球が通ってから振り返って動き出すまで[s]（issue #2285・表示専用）。</summary>
    private const double TunnelTurnSeconds = 0.3;

    /// <summary>トンネルで抜かれた内野手が球の行く方へ追う距離[m]（0＝その場で振り返るだけ・issue #2285・表示専用）。
    /// オーナー指示（2026-12-12）で追わずに振り返るだけ＝止まっている野手が生きている球の方を向く既存の処理に任せる。</summary>
    private const double TunnelFollowM = 0.0;

    /// <summary>トンネルで抜かれた内野手が数歩追う速さ[m/s]（走りの収録の下の段・issue #2285・表示専用）。</summary>
    private const double TunnelFollowMps = 4.0;

    /// <summary>追う内野手が抜けていく球の線から離れて止まる幅[m]の上限（球の線の真上では止まらない・issue #1940）。</summary>
    private const double ChaseLateralOffsetM = 1.5;

    /// <summary>球が通り過ぎるまで走り続けさせるために尺を延ばすときの、脚力に対する速さの下限（これ未満には落とさない）。</summary>
    private const double ChaseMinSpeedFraction = 0.6;

    /// <summary>
    /// 実捕球者がいない打球（本塁打・ファウル等, FielderRole=null）で FieldBall 役の移動先をフェンス
    /// 内側へ丸める（Issue #300）。本塁より外側へ着地する打球（本塁打）はフェンス際で止めて見送らせ、
    /// フェンスの外まで追いかけさせない。着地点がフェンス内側ならそのまま返す（従来どおり）。
    /// </summary>
    private static TimelinePoint ClampToFence(TimelinePoint landing, FieldGeometry field, double bearingDeg,
        double marginM = FenceApproachMarginM)
    {
        var range = Math.Sqrt(landing.X * landing.X + landing.Z * landing.Z);
        if (range < 1e-6) return landing;
        // ファウルライン（±45°）の外は FenceDistance の補間式が外挿になり、ポールより手前へ縮む
        // （ライト線の外 49° で 95m→91m）。ファウルグラウンドの捕球は判定が正当に落下点まで届かせるので、
        // 柵はライン上の距離で頭打ちにする（issue #871）。
        var bearingRad = Math.Clamp(bearingDeg, -45.0, 45.0) * Math.PI / 180.0;
        var limit = Math.Max(0.0, field.FenceDistance(bearingRad) - marginM);
        if (range <= limit) return landing;
        var s = limit / range;
        return new TimelinePoint(landing.X * s, landing.Z * s);
    }
}
