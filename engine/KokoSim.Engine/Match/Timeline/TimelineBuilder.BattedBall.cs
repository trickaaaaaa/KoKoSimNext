using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Timeline;

public static partial class TimelineBuilder
{
    /// <summary>
    /// 字幕「頭を越えた！」を出す打球か（issue #1738）。外野へ落ちた安打のうち、
    /// (1) 着地が回収した野手の守備位置より後ろ（<see cref="OverTheHeadBehindM"/> 超）で、かつ
    /// (2) 野手が着地から <see cref="OverTheHeadMinChaseSeconds"/> 以上たってから球に追いついた
    /// （背走が間に合わず、球が野手の後ろへ抜けて転がったあとを追った）ものだけ。
    /// 旧条件は (1) だけで、背走して捕ったフライ（外野へ飛んだ凡打の67%）や、着地とほぼ同時に拾った単打
    /// （字幕の付いた単打の約8割）にまで付いていた。(2) は絵と同じ量（着地から回収までの秒）なので、
    /// 字幕が付いた安打は実測でほぼ二塁打以上になる。表示専用＝判定・乱数・帯は動かない。
    /// </summary>
    internal static bool IsOverTheHead(FieldingPlay play, IReadOnlyList<Fielder> fielders)
    {
        if (play.Result is not (BattedBallResult.Single or BattedBallResult.Double or BattedBallResult.Triple)
            || play.RangeM <= FieldGeometry.OutfieldBoundaryM
            || (play.OutfieldFumbleAtSeconds ?? play.FieldedAtSeconds) is not { } caughtUpAt   // 弾いて拾い直す遅れは追った時間ではない（issue #2404）
            || caughtUpAt - play.HangTimeSeconds < OverTheHeadMinChaseSeconds
            || play.FielderRole is not { } role) return false;
        var fielder = fielders.FirstOrDefault(f => f.Position == role);
        if (fielder is null) return false;
        var startRange = Math.Sqrt(fielder.Location.X * fielder.Location.X + fielder.Location.Z * fielder.Location.Z);
        return play.RangeM > startRange + OverTheHeadBehindM;
    }

    /// <summary>「頭を越えた」と言える、着地から野手が球に追いつくまでの最小の秒（走力約7m/sで約7m＝落下点で待てていない）。</summary>
    internal const double OverTheHeadMinChaseSeconds = 1.0;

    /// <summary>「頭を越えた」と言える、回収した野手の守備位置から着地までの後ろ向きの距離[m]。</summary>
    internal const double OverTheHeadBehindM = 1.0;

    /// <summary>
    /// <see cref="BuildBattedBall"/> の段間の受け渡し（中間結果）。回収点・捕球/着地時刻・一塁カバー役・失策球の行き先など
    /// 前段で決まる値をフィールドに持ち、段（打球の飛行→一塁送球→打者走者→判定→守備の寄り→失策の追い→キャプション）を
    /// 書いた順に呼ぶ。<b>段の呼び出し順が挙動そのもの</b>（後段は前段が決めた値を読む）。乱数は引かない。
    /// </summary>
    private sealed class BattedBallBuild
    {
        // ---- 入力
        private readonly FieldingPlay play;
        private readonly IReadOnlyList<Fielder> fielders;
        private readonly FieldGeometry field;
        private readonly FormationTable table;
        private readonly bool runnersOn;
        private readonly bool drawRecoveredThrow;
        private readonly string resultText;
        private readonly double closeCallMarginSeconds;
        private readonly double closeFlyMarginSeconds;
        private readonly double fielderReachM;
        private readonly Player? batter;
        private readonly FieldingCoefficients? fieldingCoeff;
        private readonly double fairLineThresholdM;

        // ---- 打球の行方（コンストラクタで確定）
        private readonly TimelinePoint landing;
        private readonly TimelinePoint fieldPoint;
        private readonly double fieldBearingDeg;
        private readonly BallZone zone;
        private readonly FieldPosition firstBaseCoverer;
        private readonly double landAt;
        private readonly double fieldedAt;
        // 球が処理野手に届く時刻（issue #2393）。外野手のファンブルは弾いた時刻（判定の ErrorAtSeconds）で、fieldedAt は
        // 拾い直しを終える時刻。それ以外は fieldedAt と同じ値。
        // フェンス際で弾く時刻に体が届かないときだけ、絵の弾く時刻を後ろへずらす（RunUpToCarom・issue #2404）。
        private double reachAt;
        // 拾い直しを終える絵の時刻。ふつうは fieldedAt。弾く時刻を後ろへずらして間に合わないときだけ、投げ出しの前まで遅れる。
        private double regainAt;
        private readonly bool outfieldFumble;

        // ---- 出力（各段が足していく）
        private readonly List<BallSegment> ball;
        private readonly List<FielderMove> moves = new List<FielderMove>();
        private readonly List<RunnerLeg> runners = new List<RunnerLeg>();
        private readonly List<TimelineCaption> captions = new List<TimelineCaption>();
        private readonly List<JudgementEvent> judgements = new List<JudgementEvent>();

        // ---- 段をまたぐ値
        private double resolvedAt;
        private double returnTail = 0.0; // 定位置復帰レッグの最終時刻（余韻を延ばすため）
        private double batterArrive;
        private bool batterOut;
        private bool batterCloseCall;

        // 一塁送球（内野ゴロ）段が決め、後段（判定・追いかけレッグ注入）が読む値。
        // エラーでこぼれた/逸れた球の行き先（Rest）と死ぬ時刻・追いかける野手は、後段の追いかけレッグ注入（issue #439 ①）が読む。
        private TimelinePoint? errorBallRest = null;
        /// <summary>捕り損ねた球がフェンスに当たった時刻（issue #3664）。表示側が、当たった瞬間を「拾った」と取り違えないための印。</summary>
        private double? spillWallAt = null;
        private double errorBallDeadAt = 0.0;
        private FieldPosition? errorChaser = null;
        // 横へ逸れた悪送球で一塁手が塁を離れる一歩（issue #812）。追いかけレッグの直前に積む。
        private (TimelinePoint To, double T0, double T1)? wildStep = null;
        // 失策球を拾い上げる瞬間（issue #629 ③。返球を積むのは GameEngine 側）。
        private double? errorPickupAt = null;
        private TimelinePoint? errorPickupPoint = null;
        private FieldPosition? errorPickupRole = null;
        // 一塁送球が実際に着く時刻（絵）。判定が決めた ThrowArriveSeconds に「受け手を待つ間」を足した値で、
        // 一塁送球の枝でだけ入る。アウト表示・結果確定時刻はこちらへ揃える（球が着く瞬間に「アウト」を出す）。
        private double? firstThrowArriveAt = null;
        // 悪送球を拾い直してアウト（issue #815）: 逸れた球の止まる点・止まる時刻・拾う役と時刻・アウトの時刻。
        private TimelinePoint? recoveredLanding = null;
        // それた送球が一塁の脇を通る時刻（issue #3602）。塁へ正着しない球なので、受け手の急ぎ度の期限をここから採る。
        private double? recoveredPassAt = null;
        private double recoveredBallDeadAt = 0.0;
        private FieldPosition? recoveredRole = null;
        private double recoveredPickupAt = 0.0;
        /// <summary>内野手が弾く時刻（絵の時刻・表示専用・issue #2594）。拾い直してアウト＝捕球点の時刻／一塁手の捕球ミス＝送球が着いた時刻。</summary>
        private double? infieldFumbleAt = null;
        /// <summary>走りながら一塁へ投げる野手（issue #3288）。ふつうの一塁送球を積んだときだけ写す。</summary>
        private FieldPosition? runningThrowBy = null;
        private bool bareHandPickup = false;
        /// <summary>フェンスの前で跳んで届かなかった外野手（issue #3651・表示専用）。</summary>
        private FieldPosition? wallLeapBy = null;
        /// <summary>拾い直してアウト（issue #817）で、弾いた球へ拾いに寄る野手と行き先・拾う時刻（表示専用）。</summary>
        private FieldPosition? fumbleRetrieveRole = null;
        private TimelinePoint? fumbleRetrieveTo = null;
        private double fumbleRetrieveAt = 0.0;
        private double recoveredOutAt = 0.0;
        // 一塁手自身が拾い直した場合に球を持って戻る先（一塁。issue #1735）。バックアップが拾う場合は null。
        private TimelinePoint? recoveredReturnTo = null;
        // 受け手（一塁カバー役）が一塁へ着く見込み時刻（issue #672）。カバーの移動レッグと同じ式
        // （接触＋反応0.35s＋距離÷脚力）。投手の一塁カバーは全力で走っても約3.85秒かかるが、一塁手が
        // 処理する早い送球は 2.7〜3.5 秒で着く＝**投手が来る前に球だけが無人の一塁へ着いてアウトになる**
        // （実測: 実試合の一塁送球 4151 本のうち 53 本。全部「一塁手→投手」。遅れの中央値 0.45s・最大 1.15s）。
        private double? coverReadyAt = null;

        public BattedBallBuild(
            FieldingPlay play, IReadOnlyList<Fielder> fielders, FieldGeometry field, FormationTable table, bool runnersOn,
            string resultText, double closeCallMarginSeconds, double closeFlyMarginSeconds, double fielderReachM,
            Player? batter, FieldingCoefficients? fieldingCoeff, double fairLineThresholdM, bool drawRecoveredThrow = true)
        {
            this.drawRecoveredThrow = drawRecoveredThrow;
            this.play = play;
            this.fielders = fielders;
            this.field = field;
            this.table = table;
            this.runnersOn = runnersOn;
            this.resultText = resultText;
            this.closeCallMarginSeconds = closeCallMarginSeconds;
            this.closeFlyMarginSeconds = closeFlyMarginSeconds;
            this.fielderReachM = fielderReachM;
            this.batter = batter;
            this.fieldingCoeff = fieldingCoeff;
            this.fairLineThresholdM = fairLineThresholdM;

            landing = new TimelinePoint(play.LandingX, play.LandingZ);
            // 回収点（エンジンが実際に「誰が・どこで・いつ」処理したかの答え）。表示はここを単一ソースにする
            // （Issue #301①②）。着地点しか見ていなかったため、外野安打でボールが着地点に貼り付いたまま
            // 静止し、野手の居場所ともズレていた。
            fieldPoint = FieldPointOf(play);
            // フェンス直撃の跳ね返り（issue fence-carom-and-over-the-head-cues）。判定はフェンス際で
            // 回収した扱いのままだが、**絵では球が戻ってくる**ので、回収の瞬間に球が居る場所は内野寄りになる。
            // 表示の回収点をそこへ差し替える＝野手の到達先・送球の起点・球の終端が1つの点で揃う
            // （バラバラに持つと「野手が戻ってくる球を通り過ごす」絵になる）。
            // 送球の**到達時刻は判定どおり**（AppendBackHomeThrows 等が判定の秒で組む）＝起点が近づいたぶんは
            // 投げ始めが遅れる＝返球前にボールを保持する「間」に吸収される（Issue #334 と同じ形）。
            // 外野手のファンブルは弾いた瞬間の球の位置で会う（拾い直すまでの遅れのぶん跳ね返りを進めない・issue #2393）。
            // 内野手のトンネルの後に外野手が弾いた打球も、失策の記録によらず弾いた時刻で会う（issue #2404）。
            var fumbledAt = FumbledAtSeconds(play);
            outfieldFumble = fumbledAt is not null;
            fieldPoint = CaughtPointOf(play);

            // 守備陣形（9人全員に役割を付与, CHANGELOG 33）。ゾーン分類は着地点距離(RangeM)ではなく
            // 実際の回収点(fieldPoint)基準にする（Issue #336①）。ゴロは本塁寄りで着地して転がるため、
            // 着地点距離だけでは内野を抜けた打球（ThroughInfield）が内野ゾーンのまま誤分類され、
            // SS/3B(2B)が抜けた打球に一歩も反応しない棒立ちになっていた。方位角も回収点から取り直す
            // （着地点と回収点で通り道が微妙にずれるイレギュラーバウンドがあるため一貫させる）。
            // 内野で処理が完結する打球は回収点が着地点の延長上（同じ46m境界内）なので分類は変わらない。
            // ⚠ ここで先に出すのは、**一塁送球の受け手（Issue E1）を送球を積む時点で知る**ため
            // （送球の生成はこの下、陣形ループはさらに後ろ）。値は fieldPoint だけで決まる。
            // ゾーンは判定の処理点（フェンスの跳ね返りで絵だけ動かす前の点）で引く（issue #2359）。判定側も
            // 同じ点・同じ式（FormationTable.CutoffRoleAt）で中継役＝悪送球の失策を付ける野手を引くので、
            // 絵の中継と失策の帰属がゾーンの境目で食い違わない。方位角（表示の向き）は従来どおり fieldPoint から。
            var zonePoint = FieldPointOf(play);
            fieldBearingDeg = Math.Atan2(fieldPoint.X, fieldPoint.Z) * 180.0 / Math.PI;
            zone = FormationTable.ClassifyPoint(zonePoint.X, zonePoint.Z);
            // 一塁カバーは実捕球者から動的に決める（Issue #257）。静的表のゾーン別担当は初期値止まりで
            // 誰が実際に捕ったかを見ていない（例: Bunt/InfieldRight ではファースト以外が捕るとファーストは
            // FieldBall 降格で役割を失い棒立ちになる）。表引き結果の一塁カバーだけ、このマッピングで上書きする
            // （YAML 側の表は初期値として温存。ゾーン×捕球者の全組み合わせを展開しない）。
            // アンアシスト刺殺（3U, Issue #400）: 一塁手が自分でベースを踏むと判定が決めたなら、カバー担当は
            // 一塁手自身＝投手（や二塁手）のカバーを生成しない。それ以外は従来どおり（ファースト処理なら投手カバー、
            // バントのみ二塁手）。判定は engine が済ませており、ここは結果を写すだけ（乱数不使用）。
            firstBaseCoverer = play.FielderRole == FieldPosition.FirstBase
                ? (play.UnassistedPutout ? FieldPosition.FirstBase
                    : zone == BallZone.Bunt ? FieldPosition.SecondBase : FieldPosition.Pitcher)
                : FieldPosition.FirstBase;

            ball = new List<BallSegment>
            {
                new()
                {
                    Kind = BallSegmentKind.Pitch, T0 = ContactAt - PitchDuration, T1 = ContactAt,
                    From = Mound, To = Home,
                },
            };

            landAt = ContactAt + play.HangTimeSeconds;
            fieldedAt = play.FieldedAtSeconds is { } f ? ContactAt + f : landAt;
            reachAt = fumbledAt is { } fa ? ContactAt + fa : fieldedAt;
            regainAt = fieldedAt;
        }

        /// <summary>
        /// 段を書いた順に呼んでタイムラインを組む。<b>段の順序が挙動そのもの</b>（後段は前段が決めた回収点・時刻・
        /// 失策球の行き先を読む）。1インスタンスにつき1回だけ呼ぶ。
        /// </summary>
        public PlayTimeline Build()
        {
            AddFlight();
            AddOpeningCaptions();
            AddFirstBaseThrow();
            AddBatterRunnerLegs();
            AddJudgements();
            DetermineResolvedAt();
            AddFielderMoves();
            AddErrorThrowCover();
            RunUpToCarom();
            AddOutfieldFumble();
            AddFlyDropError();
            AddErrorChase();
            AddRecoveredPickup();
            AddFumbleRetrieve();
            AddResultCaptions();
            return ToTimeline();
        }

        /// <summary>段1 打球の飛行: 打球（フライ/本塁打の放物線・抜けた球の転がり・フェンス直撃の跳ね返り・ゴロ/バウンド）の区間を積む。</summary>
        private void AddFlight()
        {
            // 打球: フライは放物線(Flight)、ゴロは地を這うロール(Roll)で表現（mockのゴロと同じ見た目）。
            // 本塁打は IsFly が立たない（FieldingResolver は捕球判定に入る前に確定させて返すため。この
            // フラグはフェンス激突の受傷判定等エンジン側でも参照するので表示のために書き換えない, Issue #300）。
            // 表示だけ Result==HomeRun を見て放物線を選ぶ（着地点は柵の外＝本塁打らしく飛んでいく絵のまま）。
            if (play.IsFly || play.DroppedInInfield || play.Result == BattedBallResult.HomeRun)
            {
                // 本塁打は柵上の点（判定に使った高さ）を必ず通す（issue #743）。対称な放物線のままだと、空気抵抗で
                // 後半ほど急に落ちる実軌道より柵の位置で低く描かれ、ぎりぎりの当たりが柵の手前に落ちて見える。
                var landRange = Distance(Home, landing);
                double? pass = play.Result == BattedBallResult.HomeRun && play.FenceCrossRangeM is { } cr && landRange > 1e-6
                    ? Math.Clamp(cr / landRange, 0.0, 1.0)
                    : null;
                ball.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Flight, T0 = ContactAt, T1 = landAt,
                    From = Home, To = landing, ApexHeightM = play.ApexHeightM, LaunchHeightM = play.LaunchHeightM,
                    PassFraction = pass, PassHeightM = play.FenceCrossHeightM ?? 0.0,
                    // 着地の水平の速さ（issue #2278）。空中で捕った打球・本塁打は持たない＝従来の等速。
                    EndSpeedMps = play.LandingHorizontalSpeedMps,
                });
                // 抜けた飛球は着地して終わりではない: 着地点→回収点まで転がる（Issue #301②）。
                // 経路・時刻はエンジンの転がり結果（FieldedX/Z・FieldedAtSeconds）をそのまま使い、
                // 表示側で独自の転がりを発明しない。空中捕球（fieldedAt≤landAt）・本塁打・ファウル
                // （回収点＝着地点）は差が出ないので区間を足さない。
                AddRollToRetrieval(landing, landAt);
            }
            else
            {
                // ゴロ/バウンド（Issue #63 の4分類）: 本塁→処理点まで一本で転がす。
                // 「バウンド」分類は高く弾む Bounce（頂点=最大バウンド頂点）、「ゴロ」は地を這う Roll。
                // 処理点はエンジンの回収点（内野なら実捕球点=Issue #261、内野を抜けたなら外野の回収点=#63）。
                // Class 未判定(null)は地を這う Roll 扱い＝分類前の既定と同じ（Issue #315）。
                var groundKind = play.Class == BattedBallClass.Bouncer ? BallSegmentKind.Bounce : BallSegmentKind.Roll;
                // トンネル（issue #2285・表示専用）: 抜かれた瞬間（ErrorAtSeconds＝判定の経路上の実時刻）に球が捕球点を
                // 通るよう、本塁→捕球点と捕球点→回収点（判定の一定減速の転がり）の2本に分ける。
                // 1本の等速で描くと、抜かれた「エラー」より約0.5秒遅れて球が野手のところへ来ていた。
                // 1本目には抜かれた野手を MissedBy で載せる＝終点で誰も捕らない（3D はここで「抜かれる」芝居をする）。
                // 弾み列は載せない（判定の弾みのままだと捕球点で球が胸の高さに居ることがある＝股を抜けない。
                // 従来の抜けた打球と同じ決め打ちの高さ＝ゴロは地を這い、バウンドは終点で地面に戻る）。
                if (play.ErrorKind == FieldingErrorKind.Tunnel && play.ErrorAtSeconds is { } passAt
                    && play.ClosestApproachX is { } tx && play.ClosestApproachZ is { } tz && play.ErrorFielderRole is { } tunnelBy)
                {
                    var through = new TimelinePoint(tx, tz);
                    var tPass = ContactAt + passAt;
                    var tEnd = Math.Max(landAt, reachAt);   // 抜けた球を外野手が弾いたら、届いたのは弾いた時刻（issue #2404）
                    if (tPass > ContactAt + 1e-6 && tPass < tEnd - 1e-6 && Distance(through, fieldPoint) >= 0.5)
                    {
                        ball.Add(new BallSegment
                        {
                            Kind = groundKind, T0 = ContactAt, T1 = tPass,
                            From = Home, To = through, ApexHeightM = play.BounceApexHeightM,
                            MissedBy = tunnelBy, MissFraction = 1.0,
                        });
                        ball.Add(new BallSegment
                        {
                            Kind = BallSegmentKind.Roll, T0 = tPass, T1 = tEnd, From = through, To = fieldPoint,
                            StartSpeedMps = play.RollStartSpeedMps,
                        });
                        return;
                    }
                }
                // 高く弾んで内野を抜けた打球（issue #3613）: 転がりの計算へ引き継いだ所までを弾み列のとおりに、その先を転がりとして描く。
                // 以前は本塁から外野の回収点までを1本の「決め打ちの3山」で描いていて、外野でもまだ高く跳ねていた。
                // ゴロは従来どおり1本（平均の速さで地を這う）。判定の速さで描くと、あと一歩で届かない内野手の滑り込み（設計書18 §4.5-㊵）が
                // 人の足では間に合わなくなり、絵から消える。
                var bounced = play.Class == BattedBallClass.Bouncer;
                if (bounced && play.GroundRollFrom is { } rollFrom && ContactAt + rollFrom.Seconds < reachAt - 1e-6
                    && (play.Carom is not null || outfieldFumble || Distance(new TimelinePoint(rollFrom.X, rollFrom.Z), fieldPoint) >= 0.5))
                {
                    var rollPt = new TimelinePoint(rollFrom.X, rollFrom.Z);
                    ball.Add(new BallSegment
                    {
                        Kind = groundKind, T0 = ContactAt, T1 = ContactAt + rollFrom.Seconds,
                        From = Home, To = rollPt, ApexHeightM = play.BounceApexHeightM,
                        Hops = HopsToTheRoll(play, rollFrom.Seconds),
                    });
                    AddRollToRetrieval(rollPt, ContactAt + rollFrom.Seconds);
                    return;
                }
                ball.Add(new BallSegment
                {
                    Kind = groundKind, T0 = ContactAt, T1 = Math.Max(landAt, reachAt),
                    From = Home, To = fieldPoint, ApexHeightM = play.BounceApexHeightM,
                    Hops = GroundSegmentHops(play) ?? (bounced ? HopsToTheRoll(play, Math.Max(landAt, reachAt) - ContactAt) : null),
                });
            }
        }

        /// <summary>
        /// 地面に着いた打球を、<paramref name="start"/> から外野手が拾う所まで転がす。フェンスに当たるなら、当たる瞬間で区切り、
        /// 残速×反発係数から出した跳ね返りを内野側へ足す（issue fence-carom-and-over-the-head-cues）。内野を抜けた打球は、残っている小さな弾みも載せる。
        /// </summary>
        private void AddRollToRetrieval(TimelinePoint start, double startAt)
        {
            var end = play.Carom is { } c ? ContactAt + c.HitAtSeconds : reachAt;
            var to = play.Carom is { } k ? new TimelinePoint(k.HitPoint.X, k.HitPoint.Z) : fieldPoint;
            // 内野に落ちた打球（issue #3696）は、ほとんど転がらなくても、拾うまでの間を描く（着地の瞬間に拾う打球は、走りながら掬う絵が持つ）
            var shortDrop = play.DroppedInInfield && end > startAt + MissedFlyMinLateSeconds;
            if (end > startAt + 1e-9 && ((play.Carom is null && outfieldFumble) || shortDrop || Distance(start, to) >= 0.5))
            {
                ball.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Roll, T0 = startAt, T1 = end, From = start, To = to,
                    StartSpeedMps = play.RollStartSpeedMps, Hops = HopsInTheRoll(play, end - startAt),
                });
            }
            if (play.Carom is null || reachAt <= end + 1e-9 || (!outfieldFumble && Distance(to, fieldPoint) < 0.5)) return;
            ball.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = end, T1 = reachAt, From = to, To = fieldPoint });
        }

        /// <summary>段2 打った瞬間の実況: 投球・打球種別の実況と、打球の行方の手がかり（頭を越えた／フェンス直撃）。</summary>
        private void AddOpeningCaptions()
        {
            // 打球種別ごとの実況（Issue #401③）: engine の4分類(BattedBallClass)をそのまま文言に写す。
            // 新しい判定は作らない。null（ファウル等・未分類）は既定の Grounder 文言にフォールバック
            // （Class 未判定は地を這う Roll 扱いと同じ既定, Issue #315）。本塁打は分類より優先。
            var contactMsg = play.Result == BattedBallResult.HomeRun ? "打った——伸びていく！"
                : play.Class switch
                {
                    BattedBallClass.Liner => "痛烈なライナー！",
                    BattedBallClass.Fly => "高々と上がった！",
                    BattedBallClass.Bouncer => "大きく弾んだ！",
                    _ => "打球が転がる！",
                };
            captions.Add(new(0.05, "ピッチャー、投げた"));
            captions.Add(new(ContactAt + 0.01, contactMsg));

            // 打球の行方の手がかり（issue fence-carom-and-over-the-head-cues ③）。絵だけでは
            // 「アウトじゃない＝じゃあ長打か」と結果から逆算するしかなかったので、言葉でも出す。
            // 判定は増やさない＝engine が既に持っている観測（着地点の深さ・捕球の余裕・ReachedFence）を写すだけ。
            if (IsOverTheHead(play, fielders)) captions.Add(new TimelineCaption(landAt, "頭を越えた！"));
            if (play.Carom is { } caromCaption)
                captions.Add(new TimelineCaption(ContactAt + caromCaption.HitAtSeconds, "フェンス直撃！"));
        }

        /// <summary>段3 一塁送球（内野ゴロ）: 送球・悪送球・お手玉・拾い直し・アンアシストの運びを積み、失策球の行き先・一塁送球の到達時刻など後段が読む値を決める。</summary>
        private void AddFirstBaseThrow()
        {
            // 一塁送球（内野ゴロ）。到達時刻(T1)はエンジンの ThrowArriveSeconds のまま固定し、投げ始め(T0)を
            // 「実距離÷肩」の飛行時間から逆算する（Issue #334）。捕球オーバーヘッド＋握り替えは、捕球点で
            // ボールを保持する「間」として自然に吸収される（AddThrowChain と同じ形）。
            if (!play.UnassistedPutout && firstBaseCoverer != play.FielderRole && play.FielderRole is not null)
            {
                var coverFielder = Find(fielders, firstBaseCoverer);
                if (coverFielder is not null)
                {
                    var coverFrom = new TimelinePoint(coverFielder.Location.X, coverFielder.Location.Z);
                    var coverSpeed = Math.Max(4.0, coverFielder.Attributes.SprintSpeedMps);
                    coverReadyAt = ContactAt + 0.35
                        + Distance(coverFrom, FirstBaseCoverPoint(field, fieldPoint)) / coverSpeed;
                }
            }
            if (play.ThrowArriveSeconds is { } throwArrive && play.Result is BattedBallResult.Out or BattedBallResult.Single or BattedBallResult.Error)
            {
                if (!play.IsFly && play.RangeM <= FieldGeometry.OutfieldBoundaryM)
                {
                    var firstBase = BasePoint(field, "first");
                    var physicalArrive = ContactAt + throwArrive;
                    // 判定と絵の矛盾ガード（issue match-picture-vs-safe-out-verdict）。
                    // 一塁の封殺は `defenseTime + ForceOutMarginSeconds(0.60) <= runnerTime` でアウトなので、
                    // `runnerTime − 0.60 < defenseTime <= runnerTime` の帯は<b>絵では送球が先着しているのに
                    // 内野安打</b>になる（実測: 内野安打 1,374 件中 1,147 件＝83.5%・平均 0.37 秒先着＝走者が
                    // 塁の 2.4〜3.0m 手前。最大 0.60 秒＝約4m）。本塁クロスプレー・外野返球と同じガードを通す。
                    // ⚠ ずれた分は捕球点でボールを保持する「間」に吸収される（Issue #334 と同じ形）＝
                    // 送球そのものの見た目の速度は肩どおりのまま。アウト側は必ず 0.60 秒以上先着しているので不発。
                    var runnerAnchor = ContactAt + play.BatterToFirstSeconds;
                    var firstOut = play.Result == BattedBallResult.Out;
                    var arrive = physicalArrive;   // エラーの枝は一塁へ正着しない＝ガードの対象外
                    if (play.Result == BattedBallResult.Error
                        && play.ErrorKind == FieldingErrorKind.Throw && !play.UnassistedPutout)
                    {
                        // 悪送球（issue #439）: 一塁へ向かうが逸れて外へ抜ける。投げ始めは通常送球と同じ逆算、
                        // 一塁の脇を「届くはずだった時刻」ごろに通過し、先へ抜けて転がる。
                        // ⚠ 一塁に正着する絵（ToBase="first"・受け手あり）にしない＝「完璧な送球が先着したのに
                        // 出塁」という矛盾がこの issue の症状そのもの。受け手なし（ToRole=null）で誰も捕らない。
                        // 逸れ方（issue #812）は判定で引いた逸れ幅から決める（WildThrowStyles）。どれも球は
                        // 一塁手の後ろへ逃げる＝失策連鎖（約9割）の追加進塁と食い違わない。
                        // 守備が一塁以外を選んだ送球のエラー（issue #3568）は、その塁へ向かって逸れる。
                        var (wildBase, wildReceiver, wildArrive) = ErrorThrowOf(firstBase, arrive);
                        var wild = BuildWildThrow(play, fieldPoint, wildBase, wildArrive, fieldedAt, wildReceiver,
                            play.ErrorThrow is null ? FirstThrowSpeedOf(play) : ThrowSpeedOf(play));
                        ball.AddRange(wild.Segments);
                        errorBallRest = wild.Rest;
                        errorBallDeadAt = wild.DeadAt;
                        errorChaser = wildReceiver;
                        wildStep = wild.Step;
                    }
                    else if (play is { Result: BattedBallResult.Error, ErrorKind: FieldingErrorKind.Receive, ErrorThrow: not null })
                    {
                        // 二塁・本塁の受け手が落とした（issue #3568）: 送球は正しく届き、受け手が弾く。弾む距離・時間は一塁手の捕球ミスと同じ。
                        var (dropBase, dropReceiver, dropArrive) = ErrorThrowOf(firstBase, arrive);
                        var dropRest = Overshoot(fieldPoint, dropBase, ErrorDeflectM);
                        ball.Add(new BallSegment
                        {
                            Kind = BallSegmentKind.Throw,
                            T0 = Math.Max(fieldedAt, dropArrive - LegSeconds(Distance(fieldPoint, dropBase), ThrowSpeedOf(play))), T1 = dropArrive,
                            From = fieldPoint, To = dropBase,
                            FromRole = play.FielderRole, ToRole = dropReceiver, ToBase = BaseName(play.ErrorThrow!.Value.Base),
                        });
                        ball.Add(new BallSegment
                        {
                            Kind = BallSegmentKind.Roll, T0 = dropArrive, T1 = dropArrive + ErrorDeflectSeconds,
                            From = dropBase, To = dropRest, FromRole = dropReceiver,
                        });
                        firstThrowArriveAt = dropArrive;
                        infieldFumbleAt = dropArrive;
                        errorBallRest = dropRest;
                        errorBallDeadAt = dropArrive + ErrorDeflectSeconds;
                        errorChaser = dropReceiver;
                    }
                    else if (play.Result == BattedBallResult.Error
                             && play.ErrorKind != FieldingErrorKind.Bobble && play.ErrorKind != FieldingErrorKind.Receive)
                    {
                        // 捕球エラー（お手玉。issue #439）: 送球は存在しない。打球の進行方向へ数m弾く絵。
                        // アンアシスト刺殺（3U）には悪送球が起きない（issue #1260）ので、ここへ落ちる悪送球は無い。
                        // FromRole は「弾いた野手」＝頭上のびっくりマーク（3D）が対象を特定するのに使う。
                        // 拾い直せず確定した捕球ミス（issue #816）は、判定が引いたこぼれ幅と拾い直しを終える時刻で描く
                        // （球は拾い直しの瞬間に止まる）。判定の無い失策（固定の弾き）は従来の定数。
                        var deflectM = play.CatchErrorScatterM ?? ErrorDeflectM;
                        var deflectSeconds = CatchErrorReadyAt(play) is { } catchReady
                            ? Math.Max(0.1, catchReady - fieldedAt) : ErrorDeflectSeconds;
                        var rest = AddSpill(deflectM, fieldedAt, fieldedAt + deflectSeconds);
                        // こぼした本人が拾い直しに行く（①）
                        errorBallRest = rest;
                        errorBallDeadAt = fieldedAt + deflectSeconds;
                        errorChaser = play.FielderRole;
                    }
                    else if (play.Result == BattedBallResult.Out && play.RecoveredThrowScatterM is { } scatterM
                             && play.RecoveredThrowOutSeconds is { } recoveredOut && !play.UnassistedPutout && drawRecoveredThrow)
                    {
                        // 走者がいる打席で GameEngine が併殺・二塁封殺などで「最初の送球」を差し替える場合は、
                        // 呼び出し側が drawRecoveredThrow=false で従来の絵（一塁へ正着する送球）を組ませる（issue #1735）。
                        // 悪送球を拾い直してアウト（issue #815・表示専用）: 送球は一塁を逸れて塁の先へ抜け、
                        // 一塁手自身かバックアップ（右翼手）が拾い直す。アウトの時刻は判定が決めた
                        // defenseTime + 回収ロス（RecoveredThrowOutSeconds）。逸れ方は回収レースの値の写し
                        // （ThrowRecovery.LandingPoint と同じ「塁から送球方向へ逸れ幅ぶん延長した点」）。
                        var errantRest = Overshoot(fieldPoint, firstBase, scatterM);
                        var flightToFirst = LegSeconds(Distance(fieldPoint, firstBase), FirstThrowSpeedOf(play));
                        var t0 = Math.Max(fieldedAt, physicalArrive - flightToFirst);
                        var flightToRest = LegSeconds(Distance(fieldPoint, errantRest), FirstThrowSpeedOf(play));
                        // 拾い直しに掛かる秒（球が塁の脇を通ってからアウトまで）。自分で拾う＝塁の前の立ち位置から球まで走って塁へ戻る／
                        // バックアップが拾う＝塁への短い送球
                        var selfSpeed = Math.Max(4.0, Find(fielders, firstBaseCoverer)?.Attributes.SprintSpeedMps ?? 4.0);
                        var backupArm = Find(fielders, ThrowRecovery.BackupRole(1))?.Attributes.ThrowSpeedMps ?? ThrowSpeedOf(play);
                        var backSeconds = Distance(errantRest, firstBase) / selfSpeed;
                        var recoverSeconds = play.RecoveredThrowByBackup
                            ? flightToRest - flightToFirst + LegSeconds(Distance(errantRest, firstBase), backupArm)
                            : Distance(FirstBaseCoverPoint(field, fieldPoint), errantRest) / selfSpeed + backSeconds;
                        // 受け手が一塁へ着くまで球を持って待つ（issue #3602。ほかの枝の #672 と同じ扱い）。待たないと、投手が来る前の
                        // 無人の一塁へ投げ、球が約0.9秒転がったままになる。上限は、そこから拾い直しても走者到達の少し前にアウトにできる時刻
                        // （バックアップの形は判定のアウトの時刻）＝判定の「間に合う」を覆さない。
                        if (coverReadyAt is { } throwReady)
                        {
                            var outLimit = play.RecoveredThrowByBackup ? ContactAt + recoveredOut : runnerAnchor - ReceiverSetSeconds;
                            t0 = Math.Max(t0, Math.Min(throwReady + ReceiverSetSeconds, outLimit - recoverSeconds) - flightToFirst);
                        }
                        var deadAt = t0 + flightToRest;
                        ball.Add(new BallSegment
                        {
                            Kind = BallSegmentKind.Throw,
                            T0 = t0, T1 = deadAt,
                            From = fieldPoint, To = errantRest,
                            FromRole = play.FielderRole,
                        });
                        var outAt = Math.Max(ContactAt + recoveredOut, deadAt);
                        recoveredLanding = errantRest;
                        recoveredPassAt = t0 + flightToFirst;
                        recoveredBallDeadAt = deadAt;
                        recoveredOutAt = outAt;
                        if (play.RecoveredThrowByBackup)
                        {
                            // バックアップが拾って一塁へ返す: 一塁で待つ一塁カバーへの短い送球の到達＝アウト
                            var backupRole = ThrowRecovery.BackupRole(1);
                            var relayT0 = Math.Max(deadAt, outAt - LegSeconds(Distance(errantRest, firstBase), backupArm));
                            ball.Add(new BallSegment
                            {
                                Kind = BallSegmentKind.Throw,
                                T0 = relayT0, T1 = outAt,
                                From = errantRest, To = firstBase,
                                FromRole = backupRole, ToRole = firstBaseCoverer, ToBase = "first",
                            });
                            recoveredRole = backupRole;
                            recoveredPickupAt = relayT0;
                        }
                        else
                        {
                            // 一塁手自身が拾い直す（design-12 §3.8・issue #1260 の往復モデル）: 逸れた球まで拾いに行き、
                            // 拾った球を持って一塁へ戻って踏む＝アウト。拾う時刻はアウトの時刻から塁へ戻る時間を引いて逆算する
                            // （判定の往復 2×逸れ幅÷脚力 の戻り半分と同じ式。issue #1735）。
                            recoveredRole = firstBaseCoverer;
                            recoveredReturnTo = firstBase;
                            // 一塁へ走り込む途中の投手カバーは、判定の往復式（塁にいる前提）より塁へ着くのが遅い（issue #672 と同じ事情）。
                            // 着いて球が届いてから往復できる時刻までアウトの絵を遅らせる（上限は走者到達の少し前＝判定の「間に合う」を覆さない）。
                            if (coverReadyAt is { } selfReady)
                                outAt = Math.Max(outAt, Math.Min(selfReady + ReceiverSetSeconds + recoverSeconds, runnerAnchor - ReceiverSetSeconds));
                            recoveredOutAt = outAt;
                            recoveredPickupAt = Math.Max(deadAt, outAt - backSeconds);
                        }
                        firstThrowArriveAt = outAt;
                    }
                    else if (play.Result == BattedBallResult.Out && play.RecoveredCatchScatterM is { } fumbleScatterM
                             && play.RecoveredCatchOutSeconds is { } fumbleOutSeconds && !play.UnassistedPutout && !runnersOn)
                    {
                        // 捕球ミスを拾い直してアウト（issue #817・表示専用）: 捕球点で弾いた球を処理野手自身が
                        // 拾い直し、そこから一塁へ送球してアウトになる。「弾いたのに一塁アウト」が絵でも成立する。
                        // アウトの時刻は判定が決めた recoveredCatchOutSeconds（絵は逆算で合わせる。
                        // issue #815 の悪送球回収と同じ作法）。
                        var flightToFirst = LegSeconds(Distance(Overshoot(Home, fieldPoint, fumbleScatterM), firstBase), FirstThrowSpeedOf(play));
                        var outAt = Math.Max(ContactAt + fumbleOutSeconds, fieldedAt + flightToFirst);
                        // 受け手が一塁へ着くまで送球を持って待つ（issue #672 と同じ扱い。上限は走者到達の少し前）。
                        // 抜けていると「一塁手→投手」のトスが投手より先に無人の一塁へ着く（実測 最大0.24s）。
                        if (coverReadyAt is { } fumbleReady)
                            outAt = Math.Max(outAt, Math.Min(fumbleReady + ReceiverSetSeconds, runnerAnchor - ReceiverSetSeconds));
                        var throwAt = Math.Max(fieldedAt, outAt - flightToFirst);
                        // 球は足元へ小さくこぼす（オーナー決定 2027-01-02・issue #3641）。拾うまでの秒は、判定が払った拾い直しのロス
                        // （反応＋拾い上げ＋こぼれ幅÷脚力）から、縮めた幅ぶんを引いたもの。残りが握り替えて投げる間になる。
                        // 以前は拾い終わりを投げ始めに重ねていて、拾った瞬間に球が飛び出した
                        var dropM = Math.Min(fumbleScatterM, FumbleAtFeetM);
                        var fumbleRest = Overshoot(Home, fieldPoint, -dropM);   // 打球の来た側＝体の前へ落とす（後ろへ回り込ませない）
                        var sprint = Math.Max(4.0, play.FielderRole is { } fumbler ? Find(fielders, fumbler)?.Attributes.SprintSpeedMps ?? 0.0 : 0.0);
                        var fumbleRecoverSeconds = fumbleOutSeconds - (play.ThrowArriveSeconds ?? fumbleOutSeconds) - (fumbleScatterM - dropM) / sprint;
                        var pickupAt = Math.Min(throwAt, fieldedAt + Math.Max(0.0, fumbleRecoverSeconds));
                        ball.Add(new BallSegment
                        {
                            Kind = BallSegmentKind.Roll,
                            T0 = fieldedAt, T1 = pickupAt,
                            From = fieldPoint, To = fumbleRest,
                            FromRole = play.FielderRole,
                        });
                        ball.Add(new BallSegment
                        {
                            Kind = BallSegmentKind.Throw,
                            T0 = throwAt, T1 = outAt,
                            From = fumbleRest, To = firstBase,
                            FromRole = play.FielderRole, ToRole = firstBaseCoverer, ToBase = "first",
                        });
                        firstThrowArriveAt = outAt;
                        // 弾いた時刻＝捕球点に着いた時刻（球が区間の終わりで弾かれる）。拾いに寄る移動は AddFumbleRetrieve が足す
                        infieldFumbleAt = fieldedAt;
                        fumbleRetrieveRole = play.FielderRole;
                        fumbleRetrieveTo = fumbleRest;
                        fumbleRetrieveAt = pickupAt;
                    }
                    else if (play.UnassistedPutout)
                    {
                        // アンアシスト（3U, Issue #400）: 送球せず一塁手がボールをグラブに収めたまま運ぶ。
                        // Carry セグメント（保持しての移動）で表現し、山なりの Throw は積まない。到達(T1)は判定を
                        // 決めた刺殺時刻のまま＝一塁手のカバー移動レッグ（下の注入）と同時にベースへ着く。
                        // 走って運ぶので「間」で詰められない＝最速も物理そのもの（ガードはセーフ側でしか効かない）。
                        arrive = GuardAgainstVerdict(physicalArrive, physicalArrive, runnerAnchor, firstOut);
                        ball.Add(new BallSegment
                        {
                            Kind = BallSegmentKind.Carry,
                            T0 = fieldedAt, T1 = arrive,
                            From = fieldPoint, To = firstBase,
                            FromRole = play.FielderRole, ToRole = firstBaseCoverer, ToBase = "first",
                        });
                    }
                    else
                    {
                        var flight = LegSeconds(Distance(fieldPoint, firstBase), FirstThrowSpeedOf(play));
                        // 一塁手の捕球ミス（Receive, issue #810）は送球が先に正しく届き、その後に弾く＝セーフの理由は受け手のミス。
                        // 先着を後ろへ寄せると「届く前に弾いた」ことになり、エラー表示の時刻（物理の到達）とも割れる（issue #1836）。
                        arrive = play.ErrorKind == FieldingErrorKind.Receive
                            ? physicalArrive
                            : GuardAgainstVerdict(physicalArrive, fieldedAt + flight, runnerAnchor, firstOut, FirstBaseSafeLagSeconds);
                        // 受け手が一塁へ着くまで送球を持って待つ（issue #672）。「間」で吸収＝送球の見た目の速度は
                        // 肩どおりのまま（T0 を後ろへずらすだけ）。アウトは判定の「走者到達の0.60秒前以前」を
                        // 破らないよう走者到達の少し前を上限にする（それでも受け手が間に合わないほど遅い走者は、
                        // 判定どおり先着させる＝判定を絵で覆さない）。セーフは走者より後ろなので上限なし。
                        // お手玉の失策（Bobble）・一塁手の捕球ミス（Receive, issue #810）は送球が正しく
                        // 一塁へ届く（Bobbleは遅いだけ／Receiveは届いた後に弾く）＝内野安打と同じ扱い
                        if (coverReadyAt is { } ready
                            && (play.Result != BattedBallResult.Error
                                || play.ErrorKind == FieldingErrorKind.Bobble || play.ErrorKind == FieldingErrorKind.Receive))
                        {
                            var wait = ready + ReceiverSetSeconds;
                            arrive = firstOut
                                ? Math.Max(arrive, Math.Min(wait, runnerAnchor - ReceiverSetSeconds))
                                : Math.Max(arrive, wait);
                        }
                        // 投手のゴロで余裕があるときは、一塁へ踏み出してから投げる
                        if (firstOut && !play.RunningThrow) arrive += EasyThrowHoldSeconds(play.FielderRole, arrive, runnerAnchor);
                        firstThrowArriveAt = arrive;
                        ball.Add(new BallSegment
                        {
                            Kind = BallSegmentKind.Throw,
                            T0 = Math.Max(fieldedAt, arrive - flight), T1 = arrive,
                            From = fieldPoint, To = firstBase,
                            FromRole = play.FielderRole, ToRole = firstBaseCoverer, ToBase = "first",
                        });
                        // 走りながら投げる（issue #3288）: 判定が決めた印を写すだけ。お手玉の失策は握り直しの芝居が先に要るので外す
                        if (play.RunningThrow && play.ErrorKind != FieldingErrorKind.Bobble)
                        {
                            runningThrowBy = play.FielderRole;
                            bareHandPickup = play.BareHand;   // 素手でつかむ（issue #3291）
                        }
                        if (play.ErrorKind == FieldingErrorKind.Receive)
                        {
                            // 一塁手の捕球ミス（issue #810）: 送球自体は正確に一塁へ届くが、受け手がグラブで
                            // 弾いてこぼす。弾む距離・時間・拾い直す野手の決め方はお手玉（Catch）と共有する。
                            var dropRest = Overshoot(fieldPoint, firstBase, ErrorDeflectM);
                            ball.Add(new BallSegment
                            {
                                Kind = BallSegmentKind.Roll,
                                T0 = arrive, T1 = arrive + ErrorDeflectSeconds,
                                From = firstBase, To = dropRest,
                                FromRole = firstBaseCoverer,
                            });
                            infieldFumbleAt = arrive;   // 送球が着いた瞬間に弾く（区間の終わり）
                            errorBallRest = dropRest;
                            errorBallDeadAt = arrive + ErrorDeflectSeconds;
                            errorChaser = firstBaseCoverer;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// エラーになった送球の行き先・受け手・届く時刻（issue #3568）。守備が一塁以外を選んだときは、受け手がその塁へ入る時刻より前に
        /// 届く絵にしない（だれもいない塁へ投げない。投げるのを待つ＝送球の速さは変えない）。
        /// </summary>
        private (TimelinePoint Base, FieldPosition Receiver, double Arrive) ErrorThrowOf(TimelinePoint firstBase, double firstArrive)
        {
            if (play.ErrorThrow is not { } t) return (firstBase, firstBaseCoverer, firstArrive);
            var to = BasePoint(field, BaseName(t.Base));
            return (to, t.Receiver, Math.Max(ContactAt + t.ArriveSeconds, ErrorThrowCoverAt(t.Receiver, to) + ReceiverSetSeconds));
        }

        /// <summary>エラーの送球を受ける野手が塁に着く時刻（反応 0.35s＋距離÷走力。ほかのベースカバーと同じ式）。</summary>
        private double ErrorThrowCoverAt(FieldPosition receiver, TimelinePoint to)
            => Find(fielders, receiver) is { } who
                ? ContactAt + 0.35 + Distance(new TimelinePoint(who.Location.X, who.Location.Z), to) / Math.Max(4.0, who.Attributes.SprintSpeedMps)
                : ContactAt;

        /// <summary>
        /// 段7b エラーの送球を受ける野手を、送球の塁へ入れる（issue #3568）。陣形の表はゾーンごとの持ち場で動くので、
        /// 送球の相手が別の持ち場へ走っていることがある＝その野手の接触後の動きを、塁へ入る1本へ差し替える。
        /// </summary>
        private void AddErrorThrowCover()
        {
            if (play.ErrorThrow is not { } t || Find(fielders, t.Receiver) is not { } who) return;
            var to = BasePoint(field, BaseName(t.Base));
            moves.RemoveAll(m => m.Role == t.Receiver && m.T0 >= ContactAt);
            if (Distance(new TimelinePoint(who.Location.X, who.Location.Z), to) < 0.5) return;
            moves.Add(new FielderMove
            {
                Role = t.Receiver, T0 = ContactAt + 0.35, T1 = ErrorThrowCoverAt(t.Receiver, to), To = to, Task = FielderTask.CoverBase,
            });
        }

        /// <summary>段4 打者走者: 一塁へのレッグと一塁駆け抜け（オーバーラン）。</summary>
        private void AddBatterRunnerLegs()
        {
            // 打者走者（常に一塁へ走る。本塁打はダイヤモンド一周の簡略で一塁まで表現）。
            batterArrive = ContactAt + play.BatterToFirstSeconds;
            batterOut = play.Result == BattedBallResult.Out && !play.IsFly;
            // 判定オーバーレイ（Issue #59）: 一塁送球が絡んだ判定（force out / 内野安打）のみ際どさを評価。
            batterCloseCall = play.JudgementMarginSeconds is { } jm && Math.Abs(jm) < closeCallMarginSeconds;
            runners.Add(new RunnerLeg
            {
                Label = "打", T0 = ContactAt + 0.10, T1 = batterArrive,
                From = Home, To = BasePoint(field, "first"), OutAtEnd = batterOut, CloseCall = batterCloseCall,
                // 打者走者の一塁は常にフォース（issue #489）: 一塁手は塁を踏むだけで良く、タッチの芝居は出さない。
                Force = true,
                Runner = batter,
            });

            // 一塁駆け抜け（オーバーラン, issue #443・監督決定2026-08-04）: 内野ゴロで一塁へ向かう打者走者は
            // 塁上で即停止させず、塁の数m先まで走り抜けてから減速して止まる。アウト/セーフを問わず常に
            // このレッグを足す（オーバーランは失格にならないルール＝#417 と同じ前提）。表示専用の追加レッグ
            // ＝判定・帯には無関係（不変条件#2。乱数不使用）。
            // 外野安打/フライは対象外: 打者が一塁を回って進塁する場合は AppendRunnerLegs が続きのレッグを
            // 同じ Label "打" で足す（FindBatterArrive がこのレッグより先に積んだ本レッグの T1 を拾う）ので、
            // 続きのレッグの From（一塁）・T0（到達時刻）がこのレッグと一致し、時刻が重なる区間は
            // リストの後ろ（続きのレッグ）が RunnerAt の上書きで自然に勝つ＝無害だが、対象外にして
            // 余計なレッグを増やさない。
            if (!play.IsFly && !IsOutfieldHit(play))
            {
                var firstBase = BasePoint(field, "first");
                var approachSeconds = Math.Max(0.05, batterArrive - (ContactAt + 0.10));
                var approachSpeed = Distance(Home, firstBase) / approachSeconds;
                var overrunSeconds = Math.Max(0.3, 2.0 * FirstBaseOverrunDistanceM / Math.Max(1.0, approachSpeed));
                runners.Add(new RunnerLeg
                {
                    Label = "打", T0 = batterArrive, T1 = batterArrive + overrunSeconds,
                    From = firstBase, To = Overshoot(Home, firstBase, FirstBaseOverrunDistanceM),
                    // 判定は既に確定済み（真の到達＝上のレッグの T1）なので、ここでは常に false。
                    // 2D俯瞰の hideAt は OutAtEnd=true のレッグの T1 を拾う（PlayTimelineAdapter）ため、
                    // true にすると「アウト後もしばらく走り続けてから消える」絵に変わってしまう。
                    OutAtEnd = false, CloseCall = false,
                    Runner = batter,
                });
            }
        }

        /// <summary>段5 判定イベント: 本塁打・アウト・失策・セーフ・フェアの判定オーバーレイ。</summary>
        private void AddJudgements()
        {
            // 判定オーバーレイ「フェア」のライン際条件（issue #1179）。フェアと決まる所からファウルラインまでの
            // 垂直距離[m]（正＝フェア側、負＝ファウル側）。本塁付近（r≈0）は符号が定まらないので
            // NaN を返し、しきい値比較がすべて false になる（フェアもファウルも出ない無害な既定）。
            var (fairSpot, fairAt) = FairCallSpot();
            var lineDistanceM = DistanceToFoulLineM(fairSpot.X, fairSpot.Z);

            // 判定イベント（Issue #260）: 走者レッグの終端に縛られない、確定時刻付きの独立イベント。
            // フライ・ライナー・ファウルフライの捕球アウトは捕球の瞬間（fieldedAt）に確定する。
            // 内野ゴロの一塁フォースは送球到達の瞬間（＝フォース成立。走者到達を待たない, Issue #328①）。
            if (play.InfieldFlyCallAtSeconds is { } callAt)
                judgements.Add(new JudgementEvent { Label = "打", T = ContactAt + callAt, Kind = JudgementKind.InfieldFly });
            // 宣告された打球が落ちた（issue #3531）: 絵は落ちた打球のまま、打者は落ちた瞬間にアウト。エラーは付かない
            if (play.InfieldFlyDropped)
            {
                judgements.Add(new JudgementEvent { Label = "打", T = landAt, Kind = JudgementKind.Out });
                return;
            }
            if (play.Result == BattedBallResult.HomeRun)
            {
                // 柵越えは着地の瞬間に確定（＝resolvedAt と同じ landAt）。飛距離は判定に使った
                // 着地までの水平距離をそのまま観測データとして載せる（表示専用・Issue #354）。
                judgements.Add(new JudgementEvent
                {
                    Label = "打", T = landAt, Kind = JudgementKind.HomeRun, DistanceM = play.RangeM,
                });
            }
            else if (play.IsFly && play.Result == BattedBallResult.Out)
            {
                judgements.Add(new JudgementEvent { Label = "打", T = fieldedAt, Kind = JudgementKind.Out });
            }
            else if (batterOut)
            {
                // 送球が塁に届いた瞬間にアウトが確定する（defenseTime+margin≤runnerTime が保証されているため
                // 常に batterArrive 以前＝走者は判定確定後も一塁まで走り切る絵のまま, Issue #328①）。
                var forceOutAt = firstThrowArriveAt ?? (play.ThrowArriveSeconds is { } ta ? ContactAt + ta : batterArrive);
                judgements.Add(new JudgementEvent { Label = "打", T = forceOutAt, Kind = JudgementKind.Out });
            }
            else if (play.Result == BattedBallResult.Error)
            {
                // 失策出塁（issue #439）: エラー確定の瞬間に「エラー」を必ず1枚出す。
                // 捕球エラー＝処理点で弾いた時刻／悪送球＝送球が一塁に届くはずだった時刻／
                // トンネル（issue #632）＝内野手が抜かれた瞬間（ErrorAtSeconds。処理時刻は外野手が
                // 球を回収する時刻＝ずっと後なので、fieldedAt を使うと絵とテロップが数秒ずれる）／
                // 一塁手の捕球ミス（Receive, issue #810）＝送球が実際に一塁へ着いた瞬間（firstThrowArriveAt。
                // ErrorAtSeconds は判定の defenseTime の写しで、GuardAgainstVerdict による絵の調整を含まない
                // ＝球側の弾きロール（下で追加）の T0 とずれるので、絵と一致する firstThrowArriveAt を優先する）。
                // セーフと違い際どさ条件を課さない＝「アウトの絵に見えるのに黙って出塁」を防ぐのが目的。
                var errAt = play.ErrorKind == FieldingErrorKind.Receive && firstThrowArriveAt is { } receiveArrive
                    ? receiveArrive
                    : play.ErrorAtSeconds is { } ea
                        ? ContactAt + ea
                        : play.ErrorKind == FieldingErrorKind.Throw && play.ThrowArriveSeconds is { } et
                            ? ContactAt + et
                            : fieldedAt;
                // テロップは記録として失策が確定する瞬間＝打者が一塁でセーフになった瞬間に出す（issue #806）。
                // T（取り損ないの瞬間）は「！」マーク・寄りカメラが使うので動かさない。打者が先に一塁を
                // 越えている（外野の落球等）ときも「！」（T＋ErrorMarkDelaySeconds）より前には出さない
                var errDisplayAt = Math.Max(batterArrive, errAt + JudgementEvent.ErrorMarkDelaySeconds);
                judgements.Add(new JudgementEvent { Label = "打", T = errAt, Kind = JudgementKind.Error, DisplayT = errDisplayAt });
            }
            else if (play.ErrorKind == FieldingErrorKind.Fumble)
            {
                // 外野手のファンブル（issue #811）: 安打の記録（Result）は変えないが、弾いた瞬間に「エラー」の
                // 「！」マーク・テロップを出す＝観測者に「安打＋失策」の両方を見せる。ErrorAtSeconds は
                // 遅延前（弾いた瞬間）の回収時刻の写し。
                var fumbleAt = play.ErrorAtSeconds is { } fa ? ContactAt + fa : fieldedAt;
                var fumbleDisplayAt = Math.Max(batterArrive, fumbleAt + JudgementEvent.ErrorMarkDelaySeconds);
                judgements.Add(new JudgementEvent { Label = "打", T = fumbleAt, Kind = JudgementKind.Error, DisplayT = fumbleDisplayAt });
            }
            else if (batterCloseCall)
            {
                judgements.Add(new JudgementEvent { Label = "打", T = batterArrive, Kind = JudgementKind.Safe, CloseCall = true });
            }
            else if (play.IsFly && play.CatchMarginSeconds is { } catchMargin && Math.Abs(catchMargin) < closeFlyMarginSeconds)
            {
                // 野手が追いついていた際どい飛球が落ちた瞬間に「フェア」を出す（Issue #328②）。
                // 完全に抜けた当たり（|余裕|が閾値超）は対象外＝しきい値がそのままゲート。
                judgements.Add(new JudgementEvent { Label = "打", T = landAt, Kind = JudgementKind.Fair });
            }
            else if (lineDistanceM >= 0.0 && lineDistanceM <= fairLineThresholdM)
            {
                // ライン際のフェア（issue #1179）: フェアと決まる所がファウルラインからしきい値以内のフェア打球
                // （本塁打は上の分岐で既に確定済み・対象外）。上の「際どい飛球」と同じ判定オーバーレイを
                // 共有する＝「フェア」は2つの条件のOR（このelse-ifでフライ/ゴロを問わず拾う）。
                // 完全に抜けた普通の安打（ラインから十分離れている）・ファウル（ライン外＝距離が負）は対象外。
                judgements.Add(new JudgementEvent { Label = "打", T = fairAt, Kind = JudgementKind.Fair });
            }
        }

        /// <summary>
        /// フェアと決まる所と、球がそこへ来る時刻（issue #3620・表示専用）。塁より先に落ちた打球は落ちた所。塁より手前で弾んだ
        /// 打球は、野球の規則のとおり一塁・三塁の横を通る所、その前に捕ったら捕った所。弾んだ所で見ると、ラインは本塁から左右に
        /// 分かれるので、本塁のすぐ前ではどの方向の打球もライン際になる。時刻は絵の球と同じ進み方から出す。
        /// </summary>
        private (TimelinePoint Spot, double At) FairCallSpot()
        {
            var (spot, at) = (landing, landAt);
            if (AlongFoulLineM(landing) >= field.BaseDistanceM) return (spot, at);
            foreach (var b in ball)
            {
                if (b.Kind == BallSegmentKind.Pitch) continue;
                if (b.Kind is not (BallSegmentKind.Flight or BallSegmentKind.Roll or BallSegmentKind.Bounce)) break;   // 捕った後の送球
                double from = AlongFoulLineM(b.From), to = AlongFoulLineM(b.To);
                if (from < field.BaseDistanceM && to >= field.BaseDistanceM)
                {
                    var p = (field.BaseDistanceM - from) / (to - from);
                    return (new TimelinePoint(b.From.X + (b.To.X - b.From.X) * p, b.From.Z + (b.To.Z - b.From.Z) * p),
                        Playback.EndpointBallSegment.From(b).TimeAtProgress(p));
                }
                (spot, at) = (b.To, b.T1);
            }
            return (spot, at);
        }

        /// <summary>段6 結果確定時刻: アウト/送球到達/野手処理/着地のうちプレーを決めた時刻。</summary>
        private void DetermineResolvedAt()
        {
            // 結果確定時刻: アウト/送球到達/野手処理/着地のうちプレーを決めた時刻。
            resolvedAt = play.Result switch
            {
                BattedBallResult.HomeRun => landAt,
                BattedBallResult.Foul => landAt,
                BattedBallResult.Out when play.IsFly => fieldedAt,
                BattedBallResult.Out => firstThrowArriveAt ?? ContactAt + (play.ThrowArriveSeconds ?? play.FieldedAtSeconds ?? play.HangTimeSeconds),
                BattedBallResult.Single when play.ThrowArriveSeconds is not null => batterArrive, // 内野安打は駆け込み
                _ => fieldedAt,
            };
        }

        /// <summary>
        /// 内野手（投手・捕手を含む）が捕るフライ（ファウルフライ含む）で、落下点に一番近い外野手の「捕りに行く」行き先
        /// （issue #2106・表示専用）。陣形表の外野手は内野ゾーンで <see cref="FielderTask.Backup"/>（持ち場より4mまでしか前に出ない）か
        /// 待機なので、浅いフライでも一歩も動かず怠慢に見えた。落下点へ向けて走り、<see cref="FlyApproachStandoffM"/> 手前で止まる
        /// （内野手が捕ると分かって止まる）。落下点から遠い外野手・外野手が捕る飛球は対象外（null）。
        /// </summary>
        private static (FieldPosition Role, TimelinePoint To)? PlanFlyApproach(
            FieldingPlay play, IReadOnlyList<Fielder> fielders, TimelinePoint fieldPoint)
        {
            if (!play.IsFly || play.Result != BattedBallResult.Out || play.FielderRole is not { } catcher || IsOutfield(catcher))
                return null;
            Fielder? best = null;
            var bestDist = double.MaxValue;
            foreach (var f in fielders)
            {
                if (!IsOutfield(f.Position)) continue;
                var d = Distance(new TimelinePoint(f.Location.X, f.Location.Z), fieldPoint);
                if (d < bestDist) { best = f; bestDist = d; }
            }
            if (best is null || bestDist > FlyApproachReachM) return null;
            var run = Math.Min(bestDist - FlyApproachStandoffM, FlyApproachMaxM);
            if (run < FlyApproachMinM) return null;
            var from = new TimelinePoint(best.Location.X, best.Location.Z);
            var to = new TimelinePoint(from.X + (fieldPoint.X - from.X) / bestDist * run, from.Z + (fieldPoint.Z - from.Z) / bestDist * run);
            return (best.Position, to);
        }

        /// <summary>段7 守備の寄り: 陣形表に沿った移動（処理野手・打球を追う内野手・一塁カバー・アンアシストの運び・定位置戻り）。</summary>
        private void AddFielderMoves()
        {
            var rule = table.Lookup(zone, runnersOn);
            if (rule is not null)
            {
                // 実際に処理/捕球する野手（FielderRole）は、ゾーン役割に関わらず必ずこの1人だけがボール(landing)へ
                // 向かい、そこで保持する（戻らない）。他の FieldBall 割当は降格させ、ボールへ突っ込ませない。
                // これで「浅いフライを内野手が捕るのにゾーンが外野扱いで CF がボールへ来る／実捕球者が持ち場へ戻り
                // ボールが放置される」不一致を防ぐ（#8＋セカンドフライ問題）。
                var ballFielder = play.FielderRole;
                var ballFielderMoved = false;
                // 実捕球者がいない打球（本塁打・ファウル等, FielderRole=null）で FieldBall 役に割り当てられた
                // 野手の移動先。フェンスの外までは追わせず、フェンス際で止めて見送らせる（Issue #300）。
                // ボールそのものの描画（Flight/Roll セグメント）は着地点(landing)のまま＝柵越えの絵は保つ。
                var fieldBallTarget = ballFielder is null ? ClampToFence(landing, field, play.BearingDeg) : landing;
                // 実捕球者の体の行き先（issue #771）。フェンスまで転がった球は回収点がフェンスちょうど
                // （ExtraBaseResolver の rollDist = toFence）なので、体の中心をそこへ置くと半身がフェンスに入る。
                // 体の分だけ内側で止める（手は届く＝StopWithinReach と同じ考え方）。球・送球の起点は回収点のまま
                // ＝表示専用で判定は読まない。
                var ballFielderTarget = ClampToFence(fieldPoint, field, fieldBearingDeg, FenceBodyMarginM);

                var firstBaseCovered = false;
                // アンアシスト（3U, Issue #400）で一塁手がボールを捕った実位置（FieldBall レッグの終端）。
                // その後の「捕球点→ベースへ運ぶ」カバーレッグの出発点にする。守備範囲(reach)で届いた捕球は体が
                // 捕球点まで来ていない（StopWithinReach で手前に止まる）ので、ここを起点にしないと運びレッグが
                // 実距離を過小評価して脚力を超える（LegSpeedTests）。既定は捕球点＝体が捕球点まで来た場合。
                var firstBaseFieldEnd = fieldPoint;
                // 内野を抜けた打球で最も惜しかった内野手（Issue #336②）と、打球ラインを挟んで反対側で次に惜しかった
                // 内野手（issue #1591）。この最大2人だけ、通常の役割移動の前に「打球を追って走る」レッグを1本挟む。
                // 抜けていない打球では、弱いゴロに前を通られた三塁手（2027-01-02）が「球を捕りに行く」役のときだけ（下で捕る人でないと分かると、
                // 持ち場で構えたまま動かなかった）。塁カバーなどの役目があるときは追わない。
                var passedInFront = !play.ThroughInfield && play.ClosestInfielderRole is { } front
                                    && rule.Assignments.Any(x => x.Position == front && x.Task == FielderTask.FieldBall);
                var missRole = play.ThroughInfield || passedInFront ? play.ClosestInfielderRole : null;
                var missRole2 = play.ThroughInfield ? play.SecondInfielderRole : null;
                var chaseLegAdded = new HashSet<FieldPosition>();
                // 内野手が捕るフライで、落下点に一番近い外野手が捕りに行く姿勢を見せる（issue #2106・表示専用）。
                var flyApproach = PlanFlyApproach(play, fielders, fieldPoint);

                foreach (var a in rule.Assignments)
                {
                    var isBallFielder = ballFielder is { } bf && a.Position == bf;
                    var isFlyApproacher = !isBallFielder && flyApproach is { } fa0 && a.Position == fa0.Role;

                    var fielder = Find(fielders, a.Position);
                    if (fielder is null) continue;

                    var from = new TimelinePoint(fielder.Location.X, fielder.Location.Z);

                    // お見合い: 2人とも落下点の手前で止まり、球が間に落ちてから近いほうが拾いに行く
                    if (play.MixupBy is { } mixBy && play.MixupWith is { } mixWith && (a.Position == mixBy || a.Position == mixWith))
                    {
                        var otherAt = Find(fielders, a.Position == mixBy ? mixWith : mixBy)?.Location;
                        moves.AddRange(PlanMixupLegs(a.Position, fielder, from,
                            otherAt is { } o ? new TimelinePoint(o.X, o.Z) : from, landing, landAt,
                            isBallFielder ? (ballFielderTarget, fieldedAt, ReachMFor(fielder, fieldingCoeff, fielderReachM)) : null));
                        if (isBallFielder) ballFielderMoved = true;
                        continue;
                    }

                    // 打球を追うレッグ（Issue #336②→#1591・表示専用）: 抜けた打球に最も近かった内野手（と反対側の2人目）は、
                    // 反応時間（実測 ReactionDelaySeconds）の後、打球の最接近点を越えて打球の進行方向へ数歩流れる。
                    // 捕れない打球なので判定は動かさず、体だけが打球を追う。表の役割（待機・塁カバー等）が何であれ
                    // 追うレッグは必ず積む（先に積むので下の skip の影響を受けない）。
                    // 通常の役割移動(t0)はこのレッグの後ろへ押し出す＝時系列の逆転（後発レッグが先に
                    // 表示される描画バグ）を防ぐ。
                    TimelinePoint? diveEnd = null;
                    var diveT1 = 0.0;
                    var chaseApproach = !isBallFielder && missRole == a.Position
                        ? (play.ClosestApproachX, play.ClosestApproachZ)
                        : !isBallFielder && missRole2 == a.Position
                            ? (play.SecondApproachX, play.SecondApproachZ)
                            : ((double?)null, (double?)null);
                    // トンネル（issue #2285）: 抜かれる本人は球の線の上で待ち構えて股を抜かれる＝下の「追って脇で止まる」とは別の脚
                    if (!isBallFielder && missRole == a.Position && play.ErrorKind == FieldingErrorKind.Tunnel
                        && chaseApproach.Item1 is { } tunnelX && chaseApproach.Item2 is { } tunnelZ
                        && chaseLegAdded.Add(a.Position))
                    {
                        (diveEnd, diveT1) = AddTunnelLegs(a.Position, fielder, from, new TimelinePoint(tunnelX, tunnelZ));
                    }
                    else if (chaseApproach.Item1 is { } approachX && chaseApproach.Item2 is { } approachZ
                        && chaseLegAdded.Add(a.Position))
                    {
                        var approachLen = Math.Sqrt(approachX * approachX + approachZ * approachZ);
                        // 後ろの遊撃手が捕る球では、打球の先へは流れない（遊撃手に近づきすぎる）
                        var follow = approachLen < 1e-6 || passedInFront ? 0.0 : ChaseFollowThroughM / approachLen;
                        var diveTarget = new TimelinePoint(approachX * (1.0 + follow), approachZ * (1.0 + follow));
                        var chaseTiming = missRole == a.Position ? play.ClosestChase : play.SecondChase;
                        if (chaseTiming is not null && approachLen > 1e-6)
                        {
                            // 抜けていく球の線へは入らず、自分の側の脇で止まる（issue #1940）。球の線の真上で止まると
                            // 低い構えのまま球が体を抜ける絵になる＝「追ったが届かなかった」と読めない。
                            // 体の中心が球から離れる幅は、いまの位置の横ずれ（球の線に近いときは最低でも1.0m）、上限は1.5m。
                            var nx = approachZ / approachLen;
                            var nz = -approachX / approachLen;
                            var side = (from.X - approachX) * nx + (from.Z - approachZ) * nz;
                            var offset = Math.Min(ChaseLateralOffsetM, Math.Max(Math.Abs(side), 1.0)) * (side < 0.0 ? -1.0 : 1.0);
                            diveTarget = new TimelinePoint(diveTarget.X + nx * offset, diveTarget.Z + nz * offset);
                        }
                        var diveDist = Distance(from, diveTarget);
                        if (diveDist >= 0.5)
                        {
                            var diveSpeed = Math.Max(4.0, fielder.Attributes.SprintSpeedMps);
                            var diveT0 = ContactAt + fielder.Attributes.ReactionDelaySeconds;
                            diveT1 = diveT0 + diveDist / diveSpeed;
                            // 判定の到達式（加速・強い打球の一歩目の遅れ・投手の遅れ）で出足と最接近点への到着を決める
                            // （issue #1940）。「反応＋距離÷脚力」のままだと判定より早く着き、球が抜ける前に着いて
                            // 構えてしまう。到着後の follow-through は従来どおり脚力で走る。
                            if (chaseTiming is { } ct)
                            {
                                diveT0 = ContactAt + ct.StartSeconds;
                                var followDist = Distance(new TimelinePoint(approachX, approachZ), diveTarget);
                                diveT1 = Math.Max(diveT0 + 0.1, ContactAt + ct.ArriveSeconds + followDist / diveSpeed);
                                // 絵の球は判定の物理経路より遅い（転がりを一本の線形補間で描く）ので、判定の到着だけでは
                                // 球が終点の脇を通る前に着いて構え直してしまう。球が通り過ぎるまで走り続けさせる
                                // （ただし小走り以下には落とさない＝のろのろ歩いて見えない）。
                                var slowestT1 = diveT0 + diveDist / (diveSpeed * ChaseMinSpeedFraction);
                                diveT1 = Math.Max(diveT1, Math.Min(BallPassSeconds(diveTarget) + ChaseBallPassMarginSeconds, slowestT1));
                            }
                            moves.Add(new FielderMove
                            {
                                Role = a.Position, T0 = diveT0, T1 = diveT1, To = diveTarget, Task = FielderTask.Chase,
                            });
                            diveEnd = diveTarget;
                        }
                    }

                    // 実捕球者でない FieldBall はボールへ行かせない（二重突進・誤処理を防ぐ）。
                    if (a.Task == FielderTask.FieldBall && ballFielder is not null && !isBallFielder && !isFlyApproacher)
                        continue;
                    if (a.Task == FielderTask.Hold && !isBallFielder && !isFlyApproacher) continue; // 待機は移動なし

                    // 表の一塁カバー担当が動的な担当と一致しないなら押し出し＝持ち場待機（移動を生成しない）。
                    // 実捕球者自身の行（ボールへ向かう）は対象外。
                    if (a.Task == FielderTask.CoverBase && a.Target == "first" && !isBallFielder
                        && a.Position != firstBaseCoverer)
                        continue;

                    // 実捕球者はゾーン役割を上書きしてボールへ（保持＝戻さない）。
                    var task = isBallFielder ? FielderTask.FieldBall : isFlyApproacher ? FielderTask.Backup : a.Task;
                    var to = isBallFielder ? ballFielderTarget
                        : isFlyApproacher ? flyApproach!.Value.To
                        : ResolveTarget(a, fieldPoint, field, from, fieldBallTarget);
                    if (isBallFielder) ballFielderMoved = true;
                    if (task == FielderTask.CoverBase && a.Target == "first") firstBaseCovered = true;

                    var moveFrom = diveEnd ?? from;
                    var dist = Distance(moveFrom, to);
                    if (dist < 0.5) continue;

                    var speed = Math.Max(4.0, fielder.Attributes.SprintSpeedMps);
                    // 外野手が落ちた球・抜けた球を長く追うときは、判定（FieldingResolver.ReachTime）と同じ秒で走る＝立ち上がってから走者と同じ
                    // 最高速に乗る（issue #3680）。近い球では脚力のまま（着く時刻は拾う時刻から決まる）
                    if (isBallFielder && play.Result is not BattedBallResult.Out && IsOutfield(a.Position))
                        speed = Math.Max(speed, FieldingResolver.OutfielderAverageSpeed(fielder, dist, fieldingCoeff ?? new FieldingCoefficients()));
                    // 反応 0.35s。処理野手だけは判定の反応遅延（守備力で縮む・F80=0.28s）より遅く出さない
                    // （issue fielder-body-far-from-ball-at-catch）: 判定は「体が実効リーチまで寄れた時刻」で処理点を
                    // 採るので、絵の出足が判定より遅いと守備の巧い野手ほど体が球に届かない絵になる。
                    var reaction = isBallFielder ? Math.Min(0.35, fielder.Attributes.ReactionDelaySeconds) : 0.35;
                    // 弱いゴロは行方を読むのに手間取って一歩目が遅れる（issue #2453）。判定はその遅れ込みで処理時刻を
                    // 決めているので、処理野手の出足にも同じ秒を足す（足さないと先に着いて球を待つ絵になる）。
                    if (isBallFielder && !play.IsFly) reaction += FieldingResolver.ReadSecondsFor(fielder, play.SoftGrounderReadSeconds);
                    // 投手は投げ終わりの分だけ出遅れる。判定が数えている秒を絵にも足す（足さないと先に着いて棒立ちになる）
                    var pitcherGrounder = isBallFielder && !play.IsFly && !play.DroppedInInfield && a.Position == FieldPosition.Pitcher;
                    if (pitcherGrounder) reaction += PitcherLateStart(from, to, reachAt - ContactAt - reaction, speed, fieldingCoeff?.PitcherFieldingReactionPenaltySeconds ?? 0.0);
                    // 走路取りの巧さ（issue fielder-body-far-from-ball-at-catch 案C）: 判定は打球判断（守備の内訳・#2071）が50より上の野手に
                    // 滞空時間比例の到達猶予（CatchTimeBudget の routeFactor）を与える＝「脚力より長く走れる」ことにして
                    // いるので、絵の出足を接触＋反応にしたままだと体が落下点に届かない（守備80で 2%・最大 3.4m）。
                    // 猶予ぶんだけ出足を早める（打った瞬間の読み＝接触の少し前まで）。判定は不変・表示専用。
                    // 打球判断が50未満で捕れなかったフライは、取り損ねたフライの追い方（落ちた後に着く）がそのまま合わせる（RoutePictureTests）。
                    if (isBallFielder && play.IsFly && play.Result == BattedBallResult.Out && fieldingCoeff is { } fc)
                    {
                        var routeBudget = Math.Min(play.HangTimeSeconds * fc.CatchReachFactorFor(a.Position), fc.CatchReachCapSeconds);
                        var routeBonus = routeBudget * (fielder.Attributes.Route - 50) * fc.CatchReachFieldingSlope;
                        if (routeBonus > 0) reaction = Math.Max(-FlyJumpAnticipationSeconds, reaction - routeBonus);
                    }
                    var t0 = diveEnd is not null ? Math.Max(ContactAt + reaction, diveT1 + 0.1) : ContactAt + reaction;

                    // 急ぎ度（issue fielder-leg-speed-by-distance）: 全レッグを「距離÷脚力」で切ると、2m 寄るだけの
                    // 二塁手も送球を受けに塁へ寄る一塁手も余裕のある飛球の中堅手も全員が全力疾走になる
                    // （実測 501 レッグの巡航が全部 8.3〜8.8 m/s）。急がない移動＝塁カバー／バックアップ／中継／
                    // 余裕のあるフライは<b>期限から逆算した必要速度</b>で走らせる（上限は脚力＝間に合わない移動は
                    // 従来どおり全力、下限は小走り）。着く時刻は期限＝判定の秒より前で、判定はこのレッグを読まない
                    // （表示専用・帯不変）。期限: 塁カバー＝その塁への送球到達の少し前／バックアップ・中継＝決着／
                    // 余裕のあるフライ＝捕球の少し前（落下点で待ち構える）。
                    double? paceDeadline = null;
                    if (isBallFielder)
                    {
                        if (play.IsFly && play.Result == BattedBallResult.Out) paceDeadline = fieldedAt - FlySettleSeconds;
                    }
                    else if (isFlyApproacher)
                    {
                        // 内野手が捕るまでに着いて止まる。出足が遅れて脚力で届かないぶんは手前で止める。
                        paceDeadline = fieldedAt - FlySettleSeconds;
                        to = CapDisplacement(moveFrom, to, speed * Math.Max(0.0, paceDeadline.Value - t0));
                        dist = Distance(moveFrom, to);
                        if (dist < FlyApproachMinM) continue;
                    }
                    else if (task == FielderTask.CoverBase)
                    {
                        paceDeadline = ((a.Target == "first" ? recoveredPassAt : null) ?? ThrowArriveAtBase(ball, a.Target) ?? resolvedAt) - CoverSetSeconds;
                    }
                    else if (task is FielderTask.Backup or FielderTask.Cutoff)
                    {
                        paceDeadline = resolvedAt;
                    }
                    var pace = speed;
                    if (paceDeadline is { } dl && dl - t0 > 1e-6)
                    {
                        var need = dist / (dl - t0);
                        // 歩き（≤EasyPaceMinMps）と小走り（≥EasyJogMps）の間は小走りへ切り上げる（早く着いて待つ）。
                        // 3D の収録は歩き 0.73 m/s と走り 4.28 m/s の間に何も無く、間の速さは足が滑る
                        // （実測 2026-08-18: 間の速さのレッグは尺が長くコマ数を稼ぐので「目立つ」が 7%→15〜18%）。
                        pace = need <= EasyPaceMinMps ? EasyPaceMinMps
                            : need < EasyJogMps ? Math.Min(speed, EasyJogMps)
                            : Math.Min(speed, need);
                    }
                    if (pitcherGrounder) pace = PitcherGrounderPace(dist, reachAt - t0, speed);
                    var t1 = t0 + dist / pace;
                    IReadOnlyList<FielderMove>? afterLegs = null;
                    var chaseProfile = MoveProfile.Trapezoid;
                    if (isBallFielder && PlanMissedFlyChase(
                            play, landAt, reachAt, landing, ClampToFence(landing, field, play.BearingDeg, FenceBodyMarginM),
                            ballFielderTarget, moveFrom, speed, t0, ReachMFor(fielder, fieldingCoeff, fielderReachM), a.Position,
                            // ファンブルは「弾ませて走りながら掬う」絵（拾う時刻を着地より後へずらす）にしない＝弾いた時刻で会う
                            outfieldFumble ? reachAt : ExtraBaseResolver.ReadySeconds(fieldedAt, play.FielderFielding, fieldingCoeff ?? new FieldingCoefficients()),
                            IsNearWall(landing, field, play.BearingDeg, fieldingCoeff ?? new FieldingCoefficients()),
                            WallClearance(landing, field, play.BearingDeg))
                            is { } chase)
                    {
                        // 落とした飛球（issue #1075）: 落下点へ追う→着地後に拾う点へ向かい直す、の2段。
                        // 絵の到着を判定の遅れぶん着地より後へ置く＝「追いついたのに落ちた」絵を作らない。
                        // 追う段は全力のまま（issue #1084）。着地の瞬間に拾う打球は球を弾ませて拾い直す
                        (t0, t1, to) = (chase.Chase.T0, chase.Chase.T1, chase.Chase.To);
                        chaseProfile = chase.Chase.Profile;
                        afterLegs = chase.After;
                        // 内野に落ちた打球（issue #3696）は一塁への送球を先に積んである＝弾んだ区間は時刻の順に挟む
                        foreach (var hop in chase.Hops)
                        {
                            var at = ball.FindIndex(b => b.T0 > hop.T0 + 1e-9);
                            if (at < 0) ball.Add(hop); else ball.Insert(at, hop);
                        }
                        if (chase.Leap) wallLeapBy = a.Position;
                    }
                    else if (isBallFielder && PlanRunningFlyCatch(
                                 play, fieldedAt, ballFielderTarget, moveFrom, speed, t0, ReachMFor(fielder, fieldingCoeff, fielderReachM),
                                 a.Position, WallClearance(landing, field, play.BearingDeg)) is { } onTheRun)
                    {
                        (t0, t1, to) = (onTheRun.Run.T0, onTheRun.Run.T1, onTheRun.Run.To);
                        chaseProfile = onTheRun.Run.Profile;
                        afterLegs = new[] { onTheRun.Carry };
                    }
                    else if (isBallFielder)
                    {
                        (t0, t1) = ArriveByFieldedAt(t0, t1, reachAt);
                        to = StopWithinReach(moveFrom, to, pace * (t1 - t0), ReachMFor(fielder, fieldingCoeff, fielderReachM));
                        if (a.Position == FieldPosition.FirstBase) firstBaseFieldEnd = to; // アンアシスト運びの起点（#400）
                    }
                    moves.Add(new FielderMove { Role = a.Position, T0 = t0, T1 = t1, To = to, Task = task, Profile = chaseProfile });
                    if (afterLegs is not null) moves.AddRange(afterLegs);

                    // バックアップ/中継で持ち場を離れた野手は、決着後に定位置へ戻る（"寄ったまま"を防ぐ, #2）。
                    // ⚠ 戻り先は**出発した場所**（＝判定が距離を測った FieldGeometry の守備位置）。以前は
                    // FieldDiagramGeometry.MatchFielderPosition（モック由来の表）へ戻しており、出発と帰着が
                    // 別の表＝戻りレッグの長さが最大10m嘘になっていた。
                    if (task is FielderTask.Backup or FielderTask.Cutoff)
                    {
                        var homePost = from;
                        var backDist = Distance(to, homePost);
                        if (backDist >= 0.5)
                        {
                            var rt0 = Math.Max(resolvedAt, t1) + 0.3;
                            var rt1 = rt0 + backDist / speed;
                            moves.Add(new FielderMove { Role = a.Position, T0 = rt0, T1 = rt1, To = homePost, Task = task });
                            if (rt1 + 0.5 > returnTail) returnTail = rt1 + 0.5;
                        }
                    }
                }

                // FielderRole がこのゾーンの割当に無い（例: 外野ゾーンで内野手が浅いフライを捕る）→明示的にボールへ。
                if (ballFielder is { } bfr && !ballFielderMoved)
                {
                    var fielder = Find(fielders, bfr);
                    if (fielder is not null)
                    {
                        var from = new TimelinePoint(fielder.Location.X, fielder.Location.Z);
                        var dist = Distance(from, ballFielderTarget);
                        if (dist >= 0.5)
                        {
                            var speed = Math.Max(4.0, fielder.Attributes.SprintSpeedMps);
                            var (t0, t1) = ArriveByFieldedAt(ContactAt + 0.35, ContactAt + 0.35 + dist / speed, reachAt);
                            var stop = StopWithinReach(from, ballFielderTarget, speed * (t1 - t0), ReachMFor(fielder, fieldingCoeff, fielderReachM));
                            if (bfr == FieldPosition.FirstBase) firstBaseFieldEnd = stop; // アンアシスト運びの起点（#400）
                            moves.Add(new FielderMove { Role = bfr, T0 = t0, T1 = t1, To = stop, Task = FielderTask.FieldBall });
                        }
                    }
                }

                // アンアシスト刺殺（3U, Issue #400）: 一塁手が捕球点から自分でベースへ運んで踏む移動レッグを積む。
                // 出発は捕球した実位置(firstBaseFieldEnd)、到達は判定に使った刺殺時刻(ThrowArriveSeconds)へ合わせる
                // （ボールの Carry セグメントと同時にベースへ着く）。投手カバーは firstBaseCoverer=一塁手自身なので
                // 上のループで押し出し済み＝生成されない。体が刺殺時刻までに走り切れない残り（ベースへ踏み込む脚）は
                // reach ぶんで詰める（StopWithinReach。他の運びレッグと同型で脚力を超えさせない, LegSpeedTests）。
                // 捕球ミスの失策で確定した打席（ErrorKind=Catch）は、判定が 3U の旗を立てた後に失策を引くので旗が残る。
                // 弾いた一塁手は一塁へ走らず、こぼれた球へ寄って拾い直す（#2999）。
                if (play.UnassistedPutout && play.FielderRole == FieldPosition.FirstBase
                    && !(play.Result == BattedBallResult.Error && play.ErrorKind == FieldingErrorKind.Catch))
                {
                    var firstBaseman = Find(fielders, FieldPosition.FirstBase);
                    if (firstBaseman is not null && play.ThrowArriveSeconds is { } putoutArrive)
                    {
                        var basePt = BasePoint(field, "first");
                        var t0 = fieldedAt;
                        var t1 = Math.Max(t0 + 0.05, ContactAt + putoutArrive);
                        var speed = Math.Max(4.0, firstBaseman.Attributes.SprintSpeedMps);
                        // 運びの出発は体が実際に居る点。捕りに行くレッグが無い（捕球点まで動かなかった）ときは定位置のまま
                        var bodyAt = new TimelinePoint(firstBaseman.Location.X, firstBaseman.Location.Z);
                        var bodyAtT0 = double.NegativeInfinity;
                        foreach (var m in moves)
                        {
                            if (m.Role == FieldPosition.FirstBase && m.T0 < t0 && m.T0 > bodyAtT0) { bodyAt = m.To; bodyAtT0 = m.T0; }
                        }
                        var to = StopWithinReach(bodyAt, basePt, speed * (t1 - t0), ReachMFor(firstBaseman, fieldingCoeff, fielderReachM));
                        if (Distance(bodyAt, to) >= 0.5)
                        {
                            // 捕る間（issue #1853）: 捕りに行く動きは捕球の時刻に終わる＝同じ時刻から運ぶと捕りながら走り続ける。
                            // 止まって収めてから運ぶ（運び終わり＝刺殺の時刻は動かさず、間の分は脚を速める。脚力は超えない）。
                            // 球の運びも同じ時刻・体が止まった位置から始める（体へ飛び移らない）。
                            t0 += SettleBeforeCarry(t1 - t0, Distance(bodyAt, to), speed);
                            RetimeCarry(ball, basePt, t0, bodyAt);
                            moves.Add(new FielderMove
                            {
                                Role = FieldPosition.FirstBase, T0 = t0, T1 = t1, To = to, Task = FielderTask.CoverBase,
                            });
                        }
                    }
                }
                // 一塁カバーが表に無かった（実捕球者に押し出された）→動的な担当を注入する（Issue #257）。
                // 例: Bunt/InfieldRight でファースト以外が捕った場合、静的表のファーストの行は FieldBall
                // （＝実捕球者でなければ丸ごと降格）なので、このままでは誰も一塁に入らない。
                else if (!firstBaseCovered)
                {
                    var coverer = Find(fielders, firstBaseCoverer);
                    if (coverer is not null)
                    {
                        var from = new TimelinePoint(coverer.Location.X, coverer.Location.Z);
                        var to = FirstBaseCoverPoint(field, fieldPoint);
                        var dist = Distance(from, to);
                        var t0 = ContactAt + 0.35;
                        var speed = Math.Max(4.0, coverer.Attributes.SprintSpeedMps);
                        var t1 = t0 + dist / speed;
                        // ⚠ 既に別の持ち場へ走っている野手には注入しない（体は2箇所に居られない）。
                        // 表の担当（例: 右方向の打球で投手は本塁バックアップ）と、この動的注入が同じ時刻に
                        // 重なると、FielderAt は重なった区間で**両方の行き先へ同時に寄せる**ので合成速度が
                        // 脚力を超える（実測: 右前へのフライを一塁手が捕った seed182 で投手 11.26 m/s。
                        // 一塁へ球は来ておらず、カバー自体が要らない場面だった＝LegSpeedTests が検出）。
                        // 絵では「向きが少し変」としか見えないので、重なりそのものを作らせない。
                        if (dist >= 0.5 && !IsBusy(moves, firstBaseCoverer, t0, t1))
                            moves.Add(new FielderMove { Role = firstBaseCoverer, T0 = t0, T1 = t1, To = to, Task = FielderTask.CoverBase });
                    }
                }

                // 寄る/飛びつくレッグの仕上げ（Issue #336②）: 最も惜しかった内野手は、ゾーン役割が
                // CoverBase 等（自動の定位置復帰を持たない）でも、決着後は必ず定位置へ戻り切る。
                // 既に Backup/Cutoff の自動復帰で定位置に着いている場合は距離0扱いで二重には積まない。
                foreach (var missRoleFinal in new[] { missRole, missRole2 })
                {
                    if (missRoleFinal is null || passedInFront) continue;   // 遊撃手が捕った球は、その場で見送る（戻りの分だけ場面を延ばさない）
                    FielderMove? lastMove = null;
                    foreach (var m in moves)
                    {
                        if (m.Role == missRoleFinal.Value) lastMove = m;
                    }
                    if (lastMove is { } lm)
                    {
                        var missFielder = Find(fielders, missRoleFinal.Value);
                        // 戻り先は出発した場所（判定が距離を測ったのと同じ守備位置）。上の Backup/Cutoff と同じ理由。
                        var homePost = missFielder is null
                            ? lm.To
                            : new TimelinePoint(missFielder.Location.X, missFielder.Location.Z);
                        var backDist = Distance(lm.To, homePost);
                        if (backDist >= 0.5)
                        {
                            if (missFielder is not null)
                            {
                                var speed = Math.Max(4.0, missFielder.Attributes.SprintSpeedMps);
                                var rt0 = Math.Max(resolvedAt, lm.T1) + 0.3;
                                var rt1 = rt0 + backDist / speed;
                                moves.Add(new FielderMove
                                {
                                    Role = missRoleFinal.Value, T0 = rt0, T1 = rt1, To = homePost, Task = FielderTask.Chase,
                                });
                                if (rt1 + 0.5 > returnTail) returnTail = rt1 + 0.5;
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// トンネルで抜かれる内野手の脚（issue #2285・表示専用）。球より先に捕球点（球の線の上）へ着いて構え、
        /// 球が通り過ぎた後に球の行く方へ数歩追う。返すのは最後に立つ点と、そこに着く時刻（役割の移動はこの後ろへ押し出す）。
        /// 判定は読まない＝捕球点・抜かれた時刻は FieldingPlay の写し。
        /// </summary>
        private (TimelinePoint End, double EndAt) AddTunnelLegs(FieldPosition role, Fielder fielder, TimelinePoint from, TimelinePoint through)
        {
            var passAt = ContactAt + (play.ErrorAtSeconds ?? 0.0);
            var speed = Math.Max(4.0, fielder.Attributes.SprintSpeedMps);
            var end = from;
            var endAt = ContactAt;
            var dist = Distance(from, through);
            if (dist >= 0.05)
            {
                // 出足は判定の反応遅延。着くのは球が来る TunnelSetSeconds 前（間に合わなければ全力で、遅くとも球と同時）。
                // 歩きと小走りの間の速さは足が滑るので小走りへ切り上げる（早く着いて待つ・AddFielderMoves の急ぎ度と同じ）。
                var t0 = ContactAt + fielder.Attributes.ReactionDelaySeconds;
                var window = passAt - TunnelSetSeconds - t0;
                var need = window > 1e-6 ? dist / window : double.PositiveInfinity;
                var pace = need <= EasyPaceMinMps ? EasyPaceMinMps
                    : need < EasyJogMps ? Math.Min(speed, EasyJogMps)
                    : Math.Min(speed, need);
                var t1 = t0 + dist / pace;
                if (t1 > passAt) t1 = Math.Max(t0 + 0.1, passAt);
                moves.Add(new FielderMove { Role = role, T0 = t0, T1 = t1, To = through, Task = FielderTask.Chase });
                end = through;
                endAt = t1;
            }
            endAt = Math.Max(endAt, passAt);
            // 抜かれた後: 振り返って球の行く方へ数歩。向きは本塁→捕球点（球の線とほぼ同じ）
            var len = Math.Sqrt(through.X * through.X + through.Z * through.Z);
            if (TunnelFollowM > 1e-6 && len > 1e-6)
            {
                var to = new TimelinePoint(through.X + through.X / len * TunnelFollowM, through.Z + through.Z / len * TunnelFollowM);
                var f0 = passAt + TunnelTurnSeconds;
                var f1 = f0 + TunnelFollowM / TunnelFollowMps;
                moves.Add(new FielderMove { Role = role, T0 = f0, T1 = f1, To = to, Task = FielderTask.Chase });
                end = to;
                endAt = f1;
            }
            else endAt += TunnelTurnSeconds;
            return (end, endAt);
        }

        /// <summary>
        /// 絵の打球（滞空・転がり・バウンドの線形補間）が <paramref name="point"/> の脇を通る時刻。
        /// 各区間の線分へ点を射影し、区間内に落ちる最初の区間の時刻を返す（どの区間にも落ちなければ最後の区間の終わり）。
        /// </summary>
        private double BallPassSeconds(TimelinePoint point)
        {
            var last = ContactAt;
            foreach (var seg in ball)
            {
                if (seg.Kind is not (BallSegmentKind.Flight or BallSegmentKind.Roll or BallSegmentKind.Bounce)) continue;
                var dx = seg.To.X - seg.From.X;
                var dz = seg.To.Z - seg.From.Z;
                var len2 = dx * dx + dz * dz;
                last = seg.T1;
                if (len2 < 1e-9) continue;
                var u = ((point.X - seg.From.X) * dx + (point.Z - seg.From.Z) * dz) / len2;
                if (u < 0.0) return seg.T0;
                if (u <= 1.0) return seg.T0 + u * (seg.T1 - seg.T0);
            }
            return last;
        }

        /// <summary>
        /// 段8b 外野手のファンブル（issue #2393・表示専用）: 弾いた時刻から判定の回収時刻までの、球のこぼれと拾い直し。
        /// 判定は「弾いた地点で、遅れた時刻に拾い直す」（#2142）＝返球の起点と時刻は動かさない。
        /// <list type="bullet">
        /// <item>遅れが長い: 球は進行方向（本塁から見て奥）へこぼれ、外野手が追って拾い、球を持って回収点へ戻る。
        /// こぼれ幅は反応と拾い上げを除いた時間に往復できる距離（<see cref="FumbleChaseMps"/>・脚力以下）で決める。</item>
        /// <item>往復する時間が無い: 足元へ落とし、その場で拾い直す。体が球まで来ていなければ寄る。</item>
        /// </list>
        /// </summary>
        private void AddOutfieldFumble()
        {
            if (!outfieldFumble || play.FielderRole is not { } role || Find(fielders, role) is not { } fielder) return;

            var body = new TimelinePoint(fielder.Location.X, fielder.Location.Z);
            var bodyAt = reachAt;
            foreach (var m in moves)
                if (m.Role == role) { body = m.To; bodyAt = Math.Max(bodyAt, m.T1); }
            var home = ClampToFence(fieldPoint, field, fieldBearingDeg, FenceBodyMarginM);
            var speed = Math.Min(FumbleChaseMps, Math.Max(4.0, fielder.Attributes.SprintSpeedMps));
            var t0 = bodyAt + ErrorChaseReactionSeconds;
            var run = regainAt - t0 - FumblePickupSeconds;

            for (var spill = FumbleSpillMaxM; spill >= FumbleSpillMinM - 1e-9; spill -= 0.25)
            {
                // フェンス際では柵の手前までしかこぼれない
                var rest = ClampToFence(Overshoot(Home, fieldPoint, spill), field, fieldBearingDeg, FenceBodyMarginM);
                if (Distance(fieldPoint, rest) < FumbleSpillMinM - 1e-6) break;
                var outM = Distance(body, rest);
                var backM = Distance(rest, home);
                if (run <= 0.0 || (outM + backM) / run > speed) continue;
                var pickupAt = t0 + run * outM / (outM + backM);
                var carryAt = pickupAt + FumblePickupSeconds;
                ball.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Roll, T0 = reachAt, T1 = pickupAt, From = fieldPoint, To = rest, FromRole = role,
                });
                ball.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Carry, T0 = carryAt, T1 = regainAt, From = rest, To = fieldPoint,
                    FromRole = role, ToRole = role,
                });
                moves.Add(new FielderMove { Role = role, T0 = t0, T1 = pickupAt, To = rest, Task = FielderTask.Chase });
                moves.Add(new FielderMove { Role = role, T0 = carryAt, T1 = regainAt, To = home, Task = FielderTask.FieldBall });
                return;
            }

            ball.Add(new BallSegment
            {
                Kind = BallSegmentKind.Roll, T0 = reachAt, T1 = regainAt, From = fieldPoint, To = fieldPoint, FromRole = role,
            });
            var gap = Distance(body, home);
            var window = regainAt - t0;
            if (gap < 0.5 || window < MinFieldLegSeconds) return;
            moves.Add(new FielderMove
            {
                Role = role, T0 = t0, T1 = regainAt, To = CapDisplacement(body, home, speed * window), Task = FielderTask.FieldBall,
            });
        }

        /// <summary>
        /// 段8a フェンスの跳ね返りは、球まで走り切ってから捕る（issue #2395・表示専用）。
        /// 判定は「守備範囲ぶんは手が届く」として回収時刻を決めるので、絵の外野手はその距離だけ手前で止まる
        /// （<see cref="StopWithinReach"/>）。フェンス際では飛びつきで埋まらず、球の数m手前から捕らずに投げて見えた
        /// （400試合の実測: 跳ね返りの26%で2.5m以上）。回収から投げ出しまでの間（拾い上げ＋握り替え）を使って最後の脚を
        /// 球の所まで伸ばし、球の区間も捕る時刻まで伸ばす。**送球の時刻は動かさない**＝間に合わないぶんは近づくだけ。
        /// 弾く打球（ファンブル）も同じで、走り着いてから弾き、投げ出しに間に合うように拾い直す（issue #2404）。
        /// 判定の弾いた時刻（<c>OutfieldFumbleAtSeconds</c>）は変えず、絵の弾く時刻と「！」だけを後ろへずらす。
        /// </summary>
        private void RunUpToCarom()
        {
            if (play.Carom is not { } carom || play.FielderRole is not { } role
                || Find(fielders, role) is not { } fielder) return;

            var hitAt = ContactAt + carom.HitAtSeconds;
            var last = -1;
            for (var i = 0; i < moves.Count; i++)
                if (moves[i].Role == role && moves[i].T0 < reachAt && (last < 0 || moves[i].T1 > moves[last].T1)) last = i;

            var catchAt = reachAt;
            if (last >= 0)
            {
                var leg = moves[last];
                var from = new TimelinePoint(fielder.Location.X, fielder.Location.Z);
                var fromAt = double.NegativeInfinity;
                for (var i = 0; i < moves.Count; i++)
                    if (i != last && moves[i].Role == role && moves[i].T1 <= leg.T0 + 1e-9 && moves[i].T1 > fromAt)
                        (from, fromAt) = (moves[i].To, moves[i].T1);

                var target = ClampToFence(fieldPoint, field, fieldBearingDeg, FenceBodyMarginM);
                var dist = Distance(from, target);
                if (dist > CaromGloveReachM && Distance(leg.To, target) > CaromGloveReachM)
                {
                    target = CapDisplacement(from, target, dist - CaromGloveReachM);
                    // 脚力の上限は台形のピークで測る（LegSpeedTests）。減速の形が違う脚はその比だけ平均を落とす
                    var speed = Math.Max(4.0, fielder.Attributes.SprintSpeedMps)
                        * Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.Trapezoid)
                        / Playback.PlaybackEvaluator.PeakSpeedFactor(leg.Profile);
                    var releaseAt = ExtraBaseResolver.ReadySeconds(fieldedAt, play.FielderFielding, fieldingCoeff ?? new FieldingCoefficients());
                    foreach (var b in ball)
                        if (b.Kind == BallSegmentKind.Throw && b.T0 >= reachAt - 1e-9) releaseAt = Math.Min(releaseAt, b.T0);
                    // 弾く打球は、弾いてから拾い上げる間も投げ出しの前に要る
                    var latest = releaseAt - CaromCatchToReleaseSeconds - (outfieldFumble ? FumblePickupSeconds : 0.0);
                    var arriveAt = Math.Max(leg.T1, Math.Min(leg.T0 + (dist - CaromGloveReachM) / speed, latest));
                    var to = CapDisplacement(from, target, speed * (arriveAt - leg.T0));
                    if (Distance(to, fieldPoint) < Distance(leg.To, fieldPoint) - 1e-6)
                    {
                        moves[last] = leg with { T1 = arriveAt, To = to };
                        catchAt = Math.Max(reachAt, arriveAt);
                    }
                }
            }

            // 球は捕る時刻まで転がる（跳ね返りは長くて2m弱）。跳ね返りが短くて区間を積まなかったプレーにも足す
            // ＝球が「フェンス側から」捕る野手へ来た扱いになり、当たった瞬間に捕ったことにならない
            var rebound = ball.FindIndex(b => b.Kind == BallSegmentKind.Roll && Math.Abs(b.T0 - hitAt) < 1e-6);
            // ゴロは本塁から回収点まで1本の区間で描いている＝フェンスに当たる瞬間で区切る
            var through = rebound >= 0 ? -1 : ball.FindIndex(b => b.Kind is BallSegmentKind.Roll or BallSegmentKind.Bounce
                && b.T0 < hitAt - 1e-6 && b.T1 > hitAt + 1e-6);
            if (rebound >= 0) ball[rebound] = ball[rebound] with { T1 = catchAt };
            else if (through >= 0 && ball[through].Hops is not null) ball[through] = ball[through] with { T1 = catchAt };
            else if (through >= 0)
            {
                var hitPt = new TimelinePoint(carom.HitPoint.X, carom.HitPoint.Z);
                ball[through] = ball[through] with { T1 = hitAt, To = hitPt };
                ball.Insert(through + 1, new BallSegment
                {
                    Kind = BallSegmentKind.Roll, T0 = hitAt, T1 = catchAt, From = hitPt, To = fieldPoint,
                });
            }
            else if (catchAt > hitAt + 1e-6)
                ball.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Roll, T0 = hitAt, T1 = catchAt,
                    From = new TimelinePoint(carom.HitPoint.X, carom.HitPoint.Z), To = fieldPoint,
                });
            if (outfieldFumble && catchAt > reachAt + 1e-9) ShiftFumbleTo(catchAt);
        }

        /// <summary>絵の弾く時刻を後ろへずらす（issue #2404）。弾いた瞬間の「！」も一緒に動かす。トンネルの「エラー」は動かさない。</summary>
        private void ShiftFumbleTo(double at)
        {
            reachAt = at;
            regainAt = Math.Max(fieldedAt, at + FumblePickupSeconds);
            if (play.ErrorKind != FieldingErrorKind.Fumble) return;
            for (var i = 0; i < judgements.Count; i++)
                if (judgements[i].Kind == JudgementKind.Error)
                    judgements[i] = judgements[i] with
                    {
                        T = at, DisplayT = Math.Max(batterArrive, at + JudgementEvent.ErrorMarkDelaySeconds),
                    };
        }

        /// <summary>段8 フライ落球: 落とした球を足元へ転がし、落とした本人を追いかけ役にする。</summary>
        private void AddFlyDropError()
        {
            // フライ落球（issue #629 ④）: 送球が存在しない（ThrowArriveSeconds=null）ため上の失策球ブロックへ
            // 一切入らず、球が着地点に貼り付いて静止していた＝外野失策で走者が還る場面がいちばん
            // 「野手がぼーっとしている」ように見えていた原因。落とした球は足元へ転がり、落とした本人が拾い直す。
            // ゴロの捕球エラー（お手玉）とまったく同じ形＝弾む距離・時間・追いかける野手の決め方を共有する。
            if (play.IsFly && play.Result == BattedBallResult.Error && errorBallRest is null)
            {
                var dropRest = AddSpill(ErrorDeflectM, fieldedAt, fieldedAt + ErrorDeflectSeconds);
                errorBallRest = dropRest;
                errorBallDeadAt = fieldedAt + ErrorDeflectSeconds;
                errorChaser = play.FielderRole;
            }
        }

        /// <summary>
        /// 捕り損ねた球を、進行方向へ転がす。フェンスに届くときは、当たって少し戻って止まる（issue #3664。以前はフェンスを突き抜け、
        /// 追いかけた外野手も壁の中へ走っていた）。転がる幅と止まる時刻は判定のまま。
        /// </summary>
        /// <returns>球が止まる所（野手が拾いに行く所）。</returns>
        private TimelinePoint AddSpill(double spillM, double t0, double t1)
        {
            var rest = Overshoot(Home, fieldPoint, spillM);
            var range = Distance(Home, fieldPoint);
            var bearing = Math.Atan2(fieldPoint.X, fieldPoint.Z);
            // ファウルラインの外はフェンスまでの距離が出せない＝今までどおり
            var room = range < 1e-6 || Math.Abs(bearing) > Math.PI / 4 ? double.PositiveInfinity : field.FenceDistance(bearing) - range;
            if (spillM < room - SpillWallContactM)
            {
                // フェンスまで届かない。すぐ手前で止まる球は、拾う野手の体が収まる所（FenceBodyMarginM）で止める
                if (spillM > room - FenceBodyMarginM) rest = Overshoot(Home, fieldPoint, room - FenceBodyMarginM);
                ball.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = t0, T1 = t1, From = fieldPoint, To = rest, FromRole = play.FielderRole });
                return rest;
            }
            var outM = Math.Max(0.0, room - SpillWallContactM);
            var wall = Overshoot(Home, fieldPoint, outM);
            var backM = Math.Max((spillM - outM) * SpillWallSpeedRatio, FenceBodyMarginM - (room - outM));
            rest = Overshoot(Home, fieldPoint, outM - backM);
            var turnAt = t0 + (t1 - t0) * outM / (outM + backM / SpillWallSpeedRatio);   // 当たった後は遅い＝そのぶん長くかかる
            if (outM > 0.05)
            {
                ball.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = t0, T1 = turnAt, From = fieldPoint, To = wall, FromRole = play.FielderRole });
                spillWallAt = turnAt;
            }
            else (turnAt, wall) = (t0, fieldPoint);
            ball.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = turnAt, T1 = t1, From = wall, To = rest, FromRole = play.FielderRole });
            return rest;
        }

        /// <summary>段9 失策球の追いかけ: 悪送球で塁を離れる一歩と、こぼれた/逸れた球を拾いに行くレッグ。</summary>
        private void AddErrorChase()
        {
            // エラーでこぼれた/逸れた球は野手が追いかけて拾いに行く（issue #439 ①）。
            // 捕球エラー＝弾いた本人が拾い直す／悪送球＝一塁カバーが振り返って追う。
            // 表示専用の定点計算のみ（乱数不使用）。3D側はエラープレーの決着後レッグを剥がさない
            // （StripPostResolutionReturnMoves の例外）ことで、このレッグが絵に出る。
            if (wildStep is { } step && errorChaser is { } stepRole)
            {
                // 自分の直前のレッグ（一塁カバーへの走り込み）が終わってからでないと離れない＝走行中に重ねない
                var busyUntil = moves.Where(m => m.Role == stepRole).Select(m => m.T1).DefaultIfEmpty(double.MinValue).Max();
                if (busyUntil <= step.T0)
                    moves.Add(new FielderMove { Role = stepRole, T0 = step.T0, T1 = step.T1, To = step.To, Task = FielderTask.CoverBase });
            }
            if (errorBallRest is { } chaseTo && errorChaser is { } chaserRole)
            {
                var chaser = Find(fielders, chaserRole);
                if (chaser is not null)
                {
                    var speed = Math.Max(4.0, chaser.Attributes.SprintSpeedMps);
                    // 一塁手の捕球ミス（Receive, issue #810）は球が止まる基準が「送球が一塁に着いた瞬間」
                    // （firstThrowArriveAt。弾きロールの開始＝errorBallDeadAt の起点と同じ値）。
                    // 拾い直せず確定した捕球ミスは反応の秒を判定側（回収レース）が持つ＝追いかけは拾い直しの時刻に着くよう逆算する
                    var catchReadyAt = CatchErrorReadyAt(play);
                    var t0 = (play.ErrorKind == FieldingErrorKind.Receive && firstThrowArriveAt is { } receiveChaseFrom
                            ? receiveChaseFrom
                            : play.ErrorKind == FieldingErrorKind.Throw ? ContactAt + (play.ErrorThrow?.ArriveSeconds ?? play.ThrowArriveSeconds ?? 0.0) : fieldedAt)
                             + (catchReadyAt is null ? ErrorChaseReactionSeconds : 0.0);
                    // ⚠ 自分の直前のレッグ（一塁カバーへの走り込み等）が終わってから追いかけ始め、
                    // 出発点はそのレッグの行き先＝**実際に立っている位置**から距離を出す。
                    // 走行中に重ねたり出発点を推測すると2本の移動が合成され、表示速度が人間の脚力を超える
                    // （CI実測: 投手が一塁カバーの途中から追いかけて 19.9 m/s／一塁手のアンアシスト系で
                    // 出発点の推測がずれて 22.3 m/s。LegSpeedTests が検出）
                    var chaseFrom = new TimelinePoint(chaser.Location.X, chaser.Location.Z);
                    var lastT1 = double.MinValue;
                    foreach (var m in moves)
                    {
                        if (m.Role != chaserRole) continue;
                        if (m.T1 > t0) t0 = m.T1;
                        if (m.T1 > lastT1) { lastT1 = m.T1; chaseFrom = m.To; }
                    }
                    // 球が止まる前に着かない（先回りして待つ絵にしない）
                    var travelSeconds = Distance(chaseFrom, chaseTo) / speed;
                    if (catchReadyAt is { } readyAt) t0 = Math.Max(t0, readyAt - travelSeconds);
                    var t1 = Math.Max(t0 + travelSeconds, errorBallDeadAt);
                    moves.Add(new FielderMove
                    {
                        Role = chaserRole, T0 = t0, T1 = t1, To = chaseTo, Task = FielderTask.Chase,
                    });
                    if (t1 + 0.5 > returnTail) returnTail = t1 + 0.5;
                    // 拾い上げる瞬間を明示的に控える（issue #629 ③）。返球はこの後 GameEngine が
                    // AppendErrorReturnThrow で積む＝本塁送球を描いた打席では積まない、という判断を
                    // 「本塁へ投げるか」を知っている側（GameEngine）に残すため、ここでは投げない。
                    errorPickupAt = t1;
                    errorPickupPoint = chaseTo;
                    errorPickupRole = chaserRole;
                }
            }
        }

        /// <summary>
        /// 段10b 捕球ミスを拾い直してアウト（issue #817・#2594）: 弾いた処理野手が球へ寄るレッグ。
        /// エラーの追いかけ（<see cref="AddErrorChase"/>）と同じ式＝脚力の上限を守り、自分の直前のレッグの行き先から出る。
        /// </summary>
        private void AddFumbleRetrieve()
        {
            if (fumbleRetrieveRole is not { } role || fumbleRetrieveTo is not { } to || Find(fielders, role) is not { } who) return;
            var speed = Math.Max(4.0, who.Attributes.SprintSpeedMps);
            var from = new TimelinePoint(who.Location.X, who.Location.Z);
            var t0 = fieldedAt;
            var lastT1 = double.MinValue;
            foreach (var m in moves)
            {
                if (m.Role != role || m.T0 >= fumbleRetrieveAt) continue;
                if (m.T1 > t0) t0 = m.T1;
                if (m.T1 > lastT1) { lastT1 = m.T1; from = m.To; }
            }
            var travel = Distance(from, to) / speed;
            var t1 = Math.Max(t0 + travel, fumbleRetrieveAt);
            moves.Add(new FielderMove { Role = role, T0 = Math.Min(t0, t1 - travel), T1 = t1, To = to, Task = FielderTask.Chase });
            if (t1 + 0.5 > returnTail) returnTail = t1 + 0.5;
        }

        /// <summary>段10 悪送球を拾い直してアウト: 拾う役が逸れた球へ走るレッグ。</summary>
        private void AddRecoveredPickup()
        {
            // 悪送球を拾い直してアウト（issue #815）: 拾う役が逸れた球へ走り、拾い上げる時刻にちょうど着く。
            // 出発は自分の直前のレッグ（一塁カバー・バックアップの寄り）の行き先から＝走行中に重ねない
            // （エラーの追いかけと同じ作法。LegSpeedTests の脚力上限を守る）。
            if (recoveredLanding is { } pickTo && recoveredRole is { } pickRole && Find(fielders, pickRole) is { } picker)
            {
                var speed = Math.Max(4.0, picker.Attributes.SprintSpeedMps);
                var from = new TimelinePoint(picker.Location.X, picker.Location.Z);
                var t1 = Math.Max(recoveredPickupAt, recoveredBallDeadAt);
                // 起点は拾う時刻より前に始まったレッグだけから採る（決着後の定位置戻りを起点にしない）
                var lastT1 = ContactAt;
                foreach (var m in moves)
                {
                    if (m.Role != pickRole || m.T0 >= t1 || m.T1 < lastT1) continue;
                    lastT1 = m.T1; from = m.To;
                }
                var t0 = Math.Max(lastT1, t1 - Distance(from, pickTo) / speed);
                t1 = Math.Max(t1, t0 + Distance(from, pickTo) / speed);
                moves.Add(new FielderMove { Role = pickRole, T0 = t0, T1 = t1, To = pickTo, Task = FielderTask.Chase });
                if (t1 + 0.5 > returnTail) returnTail = t1 + 0.5;
                if (recoveredReturnTo is { } backTo)
                {
                    // 拾った球を持って塁へ戻り、踏んだ瞬間がアウト（issue #1735）。戻りは脚力の上限を超えない
                    // （拾うのが遅れた極端な場合だけ、アウトの時刻より少し後ろへ延びる）。
                    var backEnd = Math.Max(recoveredOutAt, t1 + Distance(pickTo, backTo) / speed);
                    moves.Add(new FielderMove { Role = pickRole, T0 = t1, T1 = backEnd, To = backTo, Task = FielderTask.CoverBase });
                    ball.Add(new BallSegment
                    {
                        Kind = BallSegmentKind.Carry,
                        T0 = t1, T1 = backEnd,
                        From = pickTo, To = backTo,
                        FromRole = pickRole, ToRole = pickRole, ToBase = "first",
                    });
                    if (backEnd + 0.5 > returnTail) returnTail = backEnd + 0.5;
                }
                if (recoveredOutAt + 0.5 > returnTail) returnTail = recoveredOutAt + 0.5;
            }
        }

        /// <summary>段11 結果の実況: ゴロ処理の中間実況と結果文言。</summary>
        private void AddResultCaptions()
        {
            // ゴロ処理の中間実況（捕球→送球/生還の間）。フライ捕球は結果=捕球なので中間は出さない。
            if (!play.IsFly && play.FielderRole is { } captured && fieldedAt < resolvedAt - 0.05)
            {
                captions.Add(new TimelineCaption(fieldedAt, $"{PositionName(captured)}が捕った"));
            }
            captions.Add(new TimelineCaption(resolvedAt, resultText));
        }

        /// <summary>段12 尺（余韻・定位置復帰・ボール区間を覆う）を決めて <see cref="PlayTimeline"/> にまとめる。</summary>
        private PlayTimeline ToTimeline()
        {
            var duration = Math.Max(Math.Max(resolvedAt, batterArrive) + 1.2, returnTail); // 余韻＋復帰
            // 回収がいちばん遅いことがある（打球が野手から離れて転がり、追いついたのが決着より後）。
            // ボール区間を尺の外に置くと再生が途中で切れる＝必ず覆う。
            foreach (var b in ball)
            {
                if (b.T1 + 0.6 > duration) duration = b.T1 + 0.6;
            }
            return new PlayTimeline
            {
                Duration = duration,
                Result = resultText,
                ResolvedAt = resolvedAt,
                FielderStarts = StartsOf(fielders),
                // 表示専用の観測（既に決まった値の写し＝新規計算・乱数消費ゼロ）
                CatchMarginSeconds = play.CatchMarginSeconds,
                WallLeapBy = wallLeapBy,
                ExitSpeedKmh = play.ExitSpeedKmh,
                // 拾い直してアウトに戻った打席（issue #817）も実際には弾いている＝真のまま広げる。
                // 外野手のファンブル（issue #2393）も弾いた＝3D がお手玉の収録を流す。
                FumbledCatch = play.ErrorKind == FieldingErrorKind.Catch || play.RecoveredCatchScatterM is not null || outfieldFumble,
                OutfieldFumbleAt = outfieldFumble ? reachAt : null,
                InfieldFumbleAt = infieldFumbleAt,
                BobbleError = play.ErrorKind == FieldingErrorKind.Bobble,
                RunningThrowBy = runningThrowBy,
                BareHandPickup = bareHandPickup,
                ReachLeftM = play.ReachLeftM,
                Dive = play.Dive,
                SoftReadSeconds = play.SoftGrounderReadSeconds,
                NearMissBy = play.ClosestInfielderRole,   // 抜けた打球と、弱いゴロに前を通られた三塁手
                MixupBy = play.MixupBy,
                MixupWith = play.MixupWith,
                MixupLandAt = play.MixupBy is null ? null : landAt,
                FenceHitAt = play.Carom is { } fenceHit ? ContactAt + fenceHit.HitAtSeconds : null,
                SpillWallAt = spillWallAt,
                FenceHitPoint = play.Carom is { } fenceAt ? new TimelinePoint(fenceAt.HitPoint.X, fenceAt.HitPoint.Z) : null,
                HomeRunStyle = play.HomeRunStyle,
                Ball = ball,
                Moves = moves,
                Runners = runners,
                Captions = captions,
                Judgements = judgements,
                ErrorPickupAt = errorPickupAt,
                ErrorPickupPoint = errorPickupPoint,
                ErrorPickupRole = errorPickupRole,
            };
        }
    }
}
