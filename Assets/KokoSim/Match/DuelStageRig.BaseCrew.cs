using System.Collections.Generic;
using UnityEngine;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline.Playback;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 守備ビューの塁審（一塁・二塁・三塁）とランナーコーチ（一塁・三塁）。表示専用（issue #1595）。
    /// <para>塁審は待機の立ち姿で居て、その塁での「アウト／際どいセーフ」の瞬間に判定の動きを出す。
    /// 判定の種類と時刻は engine のタイムライン（走者の最終レッグの <c>OutAtEnd</c>/<c>CloseCall</c>/<c>T1</c>）から取る
    /// ＝絵が判定を作らない。コーチは攻撃側の控えが立っているだけ（動きの収録が無い・オーナー判断 2026-11-24）。</para>
    /// <para>居る場所は打球・送球・走者の通り道の外（ファウルグラウンド・塁の後方）。当たる絵にならない位置を選ぶ。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        public const string BaseUmpireIdleClipName = "AA_Baseball_Umpire_Standing_Idle";
        public const string BaseUmpireOutClipName = "AA_Baseball_Umpire_Standing_Out_Type01";
        public const string BaseUmpireSafeClipName = "AA_Baseball_Umpire_Standing_Safe_Type01";

        /// <summary>判定の腕が上がり始める時刻の、判定の瞬間より前の余裕[s]。</summary>
        private const float BaseCallLeadSeconds = 0.2f;

        // 収録の頭には腕を動かさない長い待ち（アウト約2.5s・セーフ約2.0s）が入っている＝そこを飛ばして
        // 腕が上がり始める所から流す（右手首の高さの実測 2026-11-25: アウトは2.40→2.67s、セーフは1.87→2.13s で跳ね上がる）。
        // 守備ビューの再生は判定の後1秒足らずで閉じるので、頭から流すと腕が上がる前に終わる。
        private const float BaseCallOutOnsetSeconds = 2.5f;
        private const float BaseCallSafeOnsetSeconds = 2.0f;

        /// <summary>走者のレッグの行き先がこの範囲[m]にある塁を、その判定の塁とみなす（一塁の駆け抜けまで入る）。</summary>
        private const float BaseCallRadiusM = 5f;

        private static readonly Vector2 BaseUnitAlongLine1B = new Vector2(0.70711f, 0.70711f);
        private static readonly Vector2 BaseUnitFoul1B = new Vector2(0.70711f, -0.70711f);

        /// <summary>塁審の定位置（stage-local の x,z）。0=一塁・1=二塁・2=三塁。一・三塁はファウルラインの外で塁の後方、二塁は外野芝の手前。</summary>
        private static Vector2 BaseUmpireSpot(int baseIdx)
        {
            switch (baseIdx)
            {
                case 0: return BaseBag(1) + 5.0f * BaseUnitAlongLine1B + 2.8f * BaseUnitFoul1B;
                case 2: return Mirror(BaseBag(1) + 5.0f * BaseUnitAlongLine1B + 2.8f * BaseUnitFoul1B);
                default: return new Vector2(4.5f, 43.5f);
            }
        }

        // コーチスボックス（公認野球規則）。ファウルラインから近い辺まで 15ft・幅 10ft・ラインに沿う長さ 20ft で、
        // 遠い端は塁と同じ本塁から 90ft。形の単一ソースは tools/stadium-gen.py（PARAMS の COACH_*）＝ここの値と揃える
        private const float CoachBoxOffsetM = 4.572f;
        private const float CoachBoxWidthM = 3.048f;
        private const float CoachBoxLengthM = 6.096f;

        /// <summary>ランナーコーチの定位置。0=一塁側・1=三塁側。コーチスボックス（焼いた球場の白線の枠）の中心。</summary>
        private static Vector2 CoachSpot(int side)
        {
            var p = BaseBag(1) - 0.5f * CoachBoxLengthM * BaseUnitAlongLine1B
                + (CoachBoxOffsetM + 0.5f * CoachBoxWidthM) * BaseUnitFoul1B;
            return side == 0 ? p : Mirror(p);
        }

        private static Vector2 Mirror(Vector2 p) => new Vector2(-p.x, p.y);

        /// <summary>塁の中心。1=一塁・2=二塁・3=三塁（engine の FieldDiagramGeometry と同じ座標）。</summary>
        private static Vector2 BaseBag(int n)
        {
            var b = n == 1 ? FieldDiagramGeometry.First : n == 2 ? FieldDiagramGeometry.Second : FieldDiagramGeometry.Third;
            return new Vector2((float)b.X, (float)b.Y);
        }

        private readonly Actor[] _baseUmps = new Actor[3];
        private readonly Actor[] _coaches = new Actor[2];

        private struct BaseCall
        {
            public int Ump;        // 0=一塁・1=二塁・2=三塁
            public float TStart;   // 演技の開始時刻（判定の時刻 − リード）
            public bool Out;       // true=アウト／false=際どいセーフ
            public bool Foul;      // 線ぎわのファウル＝両手を上げる（issue #3675）
            public bool Fired;
        }

        /// <summary>判定の頭へのクロスフェード秒。短いと最初のコマで腰が一気に落ち、体の高さが10cm超飛ぶ（issue #3326）。</summary>
        private const float BaseCallFadeSeconds = 0.3f;

        private readonly List<BaseCall> _baseCalls = new();

        /// <summary>このリグが使う塁審のクリップ名（ビルド同梱の索引が読む）。</summary>
        private static IEnumerable<string> BaseCrewClipNames()
        {
            yield return BaseUmpireIdleClipName;
            yield return BaseUmpireOutClipName;
            yield return BaseUmpireSafeClipName;
        }

        /// <summary>塁審3人とコーチ2人を生成する（2回目以降は何もしない）。伏せた状態で作る。</summary>
        private void EnsureBaseCrew(GameObject playerBody, bool useVendor, int layer)
        {
            if (_baseUmps[0] != null) return;

            var umpIdle = LoadClip(BaseUmpireIdleClipName);
            var umpBody = LoadBody();
            if (umpIdle != null && umpBody != null)
            {
                for (int i = 0; i < _baseUmps.Length; i++)
                {
                    var spot = BaseUmpireSpot(i);
                    var faceTo = i == 0 ? BaseBag(1) : i == 1 ? BaseBag(2) : BaseBag(3);
                    var a = SpawnActor(umpBody, umpIdle, new Vector3(spot.x, 0f, spot.y), YawToward(spot, faceTo),
                        UniformPalette.Umpire, 0f, layer, rootMotion: false, tightBounds: true, umpireBody: true);
                    a.Go.name = "base-umpire-" + (i + 1);
                    a.IdleClip = umpIdle;
                    StepActor(a, 0.001f);
                    GroundFix(a);
                    AttachGear(a, GearKind.BaseUmpireCap, Vector3.zero, UniformPalette.Umpire.Cap, layer);
                    a.Go.SetActive(false);
                    a.Enabled = false;
                    _baseUmps[i] = a;
                }
            }
            else Debug.LogWarning("[DuelStage] 塁審の待機クリップ／素体が無いので塁審を置かない");

            var coachIdle = LoadClip(OutfielderIdleClipName);
            if (coachIdle != null && playerBody != null)
            {
                for (int i = 0; i < _coaches.Length; i++)
                {
                    var spot = CoachSpot(i);
                    var a = SpawnActor(playerBody, coachIdle, new Vector3(spot.x, 0f, spot.y), YawFacingHome(spot.x, spot.y),
                        _offenseColors, 0f, layer, useVendor, rootMotion: false, tightBounds: true);
                    a.Go.name = "base-coach-" + (i == 0 ? "1B" : "3B");
                    a.IdleClip = coachIdle;
                    StepActor(a, 0.001f);
                    GroundFix(a);
                    // コーチはヘルメット（走者・打者と同じ）。購入素体の素の帽子は落としてから被せる
                    if (useVendor) SetChildActive(a.Go, VendorCapMeshName, false);
                    a.WearsHelmet = true;
                    AttachGear(a, GearKind.Helmet, Vector3.zero, _offenseColors.Helmet, layer);
                    CollectTeamMats(a, _offenseColors.Helmet);
                    a.Go.SetActive(false);
                    a.Enabled = false;
                    _coaches[i] = a;
                }
            }
        }

        private void SetBaseCrewVisible(bool on)
        {
            foreach (var a in _baseUmps) SetActorShown(a, on);
            foreach (var a in _coaches) SetActorShown(a, on);
        }

        private static void SetActorShown(Actor a, bool on)
        {
            if (a == null || a.Go == null) return;
            a.Go.SetActive(on);
            a.Enabled = on;
        }

        /// <summary>
        /// そのプレーの塁審の判定を洗い出す。対象は塁で出たアウトと際どいセーフ・盗塁のセーフだけ（走者がただ進塁しただけの場面で
        /// 毎回腕を出さない）。判定の種類と時刻は engine の判定イベント（<see cref="PlaybackPlay.Judgements"/>）の値。
        /// 「どの塁か」は、アウト／際どいセーフの印が付いた走者のレッグの行き先から引く
        /// （飛球の捕球アウトは走者のレッグに印が付かない＝球審・外野の仕事なので対象外）。
        /// 内野ゴロの一塁フォースは送球が着いた瞬間に確定し、走者はその後に着く＝判定の時刻が走者の到達より早い。
        /// </summary>
        private void BuildBaseCallPlan(PlaybackPlay play)
        {
            _baseCalls.Clear(); PlaceLineUmpire(play);
            if (play?.Runners == null || play.Judgements == null) return;

            var legs = new List<(int Ump, float T1, bool Out, string Label)>();
            foreach (var r in play.Runners)
            {
                if (r?.Segs == null) continue;
                foreach (var seg in r.Segs)
                {
                    if (!seg.OutAtEnd && !seg.CloseCall && !IsBaseCallSafeLeg(play, r, seg)) continue;
                    if (PlaybackDisplaySync.IsStationaryLeg(seg)) continue;
                    var to = new Vector2((float)seg.To.X, (float)seg.To.Y);
                    int ump = -1;
                    float best = BaseCallRadiusM;
                    for (int b = 1; b <= 3; b++)
                    {
                        float d = (to - BaseBag(b)).magnitude;
                        if (d < best) { best = d; ump = b - 1; }
                    }
                    if (ump >= 0) legs.Add((ump, (float)seg.T1, seg.OutAtEnd, r.Label));
                }
            }
            if (legs.Count == 0) return;

            var used = new bool[legs.Count];
            var judgements = new List<PlaybackJudgement>(play.Judgements);
            judgements.Sort((x, y) => x.T.CompareTo(y.T));
            foreach (var j in judgements)
            {
                bool isOut = j.Kind == KokoSim.Engine.Match.Timeline.JudgementKind.Out;
                bool closeSafe = j.Kind == KokoSim.Engine.Match.Timeline.JudgementKind.Safe && (j.CloseCall || j.BaseCall);
                if (!isOut && !closeSafe) continue;
                int pick = -1;
                float bestDt = float.MaxValue;
                for (int i = 0; i < legs.Count; i++)
                {
                    if (used[i] || legs[i].Out != isOut) continue;
                    // 同じ走者のレッグだけが候補（飛球の捕球アウトの判定が、後の走者のレッグを横取りしない・issue #3008）
                    if (!string.IsNullOrEmpty(j.Label) && legs[i].Label != j.Label) continue;
                    float dt = legs[i].T1 - (float)j.T;
                    if (dt < -0.5f || dt >= bestDt) continue;
                    bestDt = dt; pick = i;
                }
                if (pick < 0) continue;
                used[pick] = true;
                _baseCalls.Add(new BaseCall { Ump = legs[pick].Ump, TStart = (float)j.T - BaseCallLeadSeconds, Out = isOut });
            }
        }

        /// <summary>テスト用: 判定の予定表を組んで (塁審 0=一塁, 開始時刻, アウトか) を返す（issue #3008）。</summary>
        internal List<(int Ump, float TStart, bool Out)> BaseCallPlanForTest(PlaybackPlay play)
        {
            BuildBaseCallPlan(play);
            var r = new List<(int, float, bool)>();
            foreach (var c in _baseCalls) r.Add((c.Ump, c.TStart, c.Out));
            return r;
        }

        /// <summary>盗塁のセーフ（際どさによらず塁審が動く判定）の決着レッグか。判定の走者ラベルと終端時刻で引く。</summary>
        private static bool IsBaseCallSafeLeg(PlaybackPlay play, PlaybackRunner runner, PlaybackRun seg)
        {
            foreach (var j in play.Judgements)
                if (j.BaseCall && j.Kind == KokoSim.Engine.Match.Timeline.JudgementKind.Safe
                    && j.Label == runner.Label && System.Math.Abs(j.T - seg.T1) < 0.01)
                    return true;
            return false;
        }

        /// <summary>両手を上げ始める所（タイムの収録の頭からの秒）・塁審が球の通り道から離れて立つ幅[m]。</summary>
        private const float LineFoulCallOnsetSeconds = 0.55f, LineFoulUmpireClearM = 3.6f, LineFoulUmpireDeepM = 4.5f;

        /// <summary>本塁からこの距離[m]より手前で終わるファウルは、球審だけが身ぶりをする。</summary>
        private const float BaseUmpireFoulFromM = 15f;

        /// <summary>
        /// 守備ビューで見せるファウル（issue #3675）: 行方が決まったら、球の行った側の塁審が両手を上げる。線ぎわを抜ける打球では、球の通り道と追う内野手を
        /// よけて立たせておく。ほかのプレーでは定位置へ戻す。
        /// </summary>
        private void PlaceLineUmpire(PlaybackPlay play)
        {
            for (int i = 0; i < 3; i += 2) { var s = BaseUmpireSpot(i); SetActorXZ(_baseUmps[i], s.x, s.y); }
            if (play == null || play.FoulView is FoulViewKind.None or FoulViewKind.Backstop || play.Judgements.Count == 0) return;
            var last = play.Ball[play.Ball.Count - 1]; var e = last.At(last.T1 - last.T0); int ump = e.X > 0 ? 0 : 2; float x = Mathf.Abs((float)e.X), z = (float)e.Y;
            if (new Vector2(x, z).magnitude < BaseUmpireFoulFromM) return;
            _baseCalls.Add(new BaseCall { Ump = ump, TStart = (float)play.Judgements[0].T - BaseCallLeadSeconds, Foul = true });
            if (play.FoulView != FoulViewKind.LineFoul) return;
            float off = (x - z) * 0.70711f / Mathf.Max(1f, (x + z) * 0.70711f) * 32.4f;   // 塁審の立つ奥行きで、球が線から外れている幅
            var move = BaseUnitFoul1B * Mathf.Max(0f, off + LineFoulUmpireClearM - 2.8f) + BaseUnitAlongLine1B * LineFoulUmpireDeepM; var spot = BaseUmpireSpot(ump) + (ump == 2 ? Mirror(move) : move);
            SetActorXZ(_baseUmps[ump], spot.x, spot.y);
        }

        /// <summary>予定の時刻が来た判定を流す。絶対時刻で判定する＝途中から再生を始めても同じ絵になる。</summary>
        private void FireDueBaseCalls(float t)
        {
            for (int i = 0; i < _baseCalls.Count; i++)
            {
                var c = _baseCalls[i];
                if (c.Fired || t < c.TStart) continue;
                var a = _baseUmps[c.Ump];
                var clip = LoadClip(c.Foul ? TimeoutUmpireClipName : c.Out ? BaseUmpireOutClipName : BaseUmpireSafeClipName);
                if (a != null && a.Enabled && clip != null)
                {
                    float seek = (c.Foul ? LineFoulCallOnsetSeconds : c.Out ? BaseCallOutOnsetSeconds : BaseCallSafeOnsetSeconds) - BaseCallLeadSeconds;
                    CrossfadeActorToClip(a, clip, seek + Mathf.Max(0f, t - c.TStart), 0f, BaseCallFadeSeconds);   // 終わったら待機（IdleClip）へ戻る
                    a.Speed = 1f;
                    GroundBaseUmps();   // 判定の頭出しでポーズが変わる＝高さを合わせ直す（issue #3326）
                }
                c.Fired = true;
                _baseCalls[i] = c;
            }
        }

        /// <summary>
        /// 塁審の足を地面へ合わせ直す（issue #3326）。塁審は rootMotion なしで作るので、判定で腰を落とすと
        /// 体を下げる分が捨てられ、膝だけ曲がって足が浮く。ポーズを書き直すたびに縦だけ合わせる
        /// （<see cref="GroundFix"/> は骨の実位置から差を引く＝何度呼んでも同じ高さに収まる。横は動かさない）。
        /// </summary>
        private void GroundBaseUmps()
        {
            foreach (var a in _baseUmps)
                if (a != null && a.Enabled && a.Go != null && a.Go.activeSelf) GroundFix(a);
        }

        /// <summary>テスト用（issue #3326）: 塁審 i の接地誤差[m]（<see cref="FootClearance"/>）と体の位置。居なければ null。</summary>
        internal (float Clearance, Vector3 Pos)? BaseUmpGroundForTest(int i)
        {
            var a = _baseUmps[i];
            if (a == null || !a.Enabled || a.Go == null) return null;
            return (FootClearance(a), a.Go.transform.localPosition);
        }

        /// <summary>テスト用（issue #3325）: 塁審 i のアニメーターと、地面の高さ[m]（靴底を測る基準）。居なければ null。</summary>
        internal (Animator Animator, float GroundY)? BaseUmpAnimatorForTest(int i)
        {
            var a = _baseUmps[i];
            if (a == null || !a.Enabled || a.Go == null || a.Animator == null) return null;
            return (a.Animator, _root.transform.position.y + a.GroundY);
        }

        /// <summary>テスト用（issue #3325）: 球審など役者 who のアニメーターの地面の高さ[m]。</summary>
        internal float? ActorGroundYForTest(int who)
        {
            var a = who == 4 ? _umpire : null;
            return a == null ? (float?)null : _root.transform.position.y + a.GroundY;
        }

        /// <summary>
        /// テスト用（issue #3325）: 塁審 i の「足の底」の高さ[m]＝足首・つま先の骨のうち最も低いものの、地面からの高さ。
        /// <see cref="FootClearance"/>（足首の骨だけ・GroundFix が打ち消す量そのもの）とは別の式で測る＝
        /// 接地補正が写し取られて常に 0 になる検査にしない。つま先が下を向いて沈む分もここに出る。居なければ null。
        /// </summary>
        internal float? BaseUmpSoleHeightForTest(int i)
        {
            var a = _baseUmps[i];
            if (a == null || !a.Enabled || a.Go == null || a.Animator == null) return null;
            float low = float.MaxValue;
            foreach (var b in new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes })
            {
                var t = a.Animator.GetBoneTransform(b);
                if (t != null) low = Mathf.Min(low, t.position.y);
            }
            return low == float.MaxValue ? (float?)null : low - (_root.transform.position.y + a.GroundY);
        }

        /// <summary>撮影レシピの probes 用（issue #1595）: 塁審3人の再生中のクリップと再生位置、予定した判定の数。</summary>
        public string BaseCrewForCapture
        {
            get
            {
                var sb = new System.Text.StringBuilder();
                sb.Append("calls=").Append(_baseCalls.Count);
                foreach (var c in _baseCalls)
                    sb.Append(" [").Append(c.Ump).Append(c.Out ? " out@" : " safe@").Append(c.TStart.ToString("0.00")).Append(c.Fired ? " fired]" : "]");
                for (int i = 0; i < _baseUmps.Length; i++)
                {
                    var a = _baseUmps[i];
                    sb.Append(" | ").Append(i == 0 ? "1B " : i == 1 ? "2B " : "3B ");
                    if (a == null || !a.Enabled || a.Clip == null) { sb.Append('-'); continue; }
                    sb.Append(a.Clip.name.Replace("AA_Baseball_Umpire_", "")).Append('@').Append(a.Time.ToString("0.00"));
                }
                return sb.ToString();
            }
        }

        private bool _umpHeadCloseDone;

        /// <summary>
        /// 撮影レシピの probes 用（issue #1740）: 一塁塁審の頭まわりを寄りで撮る（初回だけ）。
        /// screenshots/_umpire-head-front.png（正面）・-side.png（横）・-three-quarter.png（斜め上）。
        /// 絵の赤点は頭の枠の高さの定規（0.05m刻み・大は0.1m ごと）、緑点は前後の定規（y=0.1・0.05m刻み）。
        /// </summary>
        internal string BaseUmpHeadCloseForCapture
        {
            get
            {
                var a = _baseUmps[0];
                if (a == null || !a.Enabled || a.Animator == null) return "-";
                var head = a.Animator.GetBoneTransform(HumanBodyBones.Head);
                if (head == null) return "no-head";
                if (_umpHeadCloseDone) return string.Join(",", BaseUmpireHeadGearForTest());
                _umpHeadCloseDone = true;
                var dir = System.IO.Path.Combine(Application.dataPath, "..", "screenshots");
                var face = head.TransformDirection(a.HeadFwdLocal).normalized;
                var up = head.TransformDirection(a.HeadUpLocal).normalized;
                var side = Vector3.Cross(up, face).normalized;
                var focus = head.position + up * 0.09f;
                ShootHeadClose(focus + face * 0.7f, focus, head.position, up, face, System.IO.Path.Combine(dir, "_umpire-head-front.png"));
                ShootHeadClose(focus + side * 0.7f, focus, head.position, up, face, System.IO.Path.Combine(dir, "_umpire-head-side.png"));
                var wide = head.position + up * 0.13f;
                ShootHeadClose(wide + (face * 0.8f + side * 0.5f + up * 0.3f).normalized * 0.8f, wide, head.position, up, face,
                    System.IO.Path.Combine(dir, "_umpire-head-three-quarter.png"));
                return string.Join(",", BaseUmpireHeadGearForTest());
            }
        }

        /// <summary>一塁塁審の頭・胸ボーンの下に付いている装備パーツの名前（塁審は帽子だけでマスク・胸当てが無いことの検査用）。</summary>
        internal string[] BaseUmpireHeadGearForTest()
        {
            var names = new List<string>();
            var a = _baseUmps[0];
            if (a == null || a.Animator == null) return names.ToArray();
            foreach (var bone in new[] { HumanBodyBones.Head, HumanBodyBones.UpperChest, HumanBodyBones.Chest, HumanBodyBones.Spine })
            {
                var t = a.Animator.GetBoneTransform(bone);
                if (t == null) continue;
                foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true)) names.Add(r.name);
            }
            return names.ToArray();
        }

        private int _umpShoeShots;
        private int _umpShoeCalls;

        /// <summary>
        /// 撮影レシピの probes 用（issue #3325）: 球審（p）と一塁塁審（b）の足もとを寄りで撮る。
        /// 呼ばれるたび数え、15回に1回（最大8組）撮る＝screenshots/_umpire-shoes-{組}-{p|b}-{front|side|top}.png。
        /// 絵の赤点は足の骨の位置の高さの定規（5cm刻み）、緑点は前後の定規。靴と裾が崩れないか・足が裾を突き抜けないか・すき間から地面が見えないかを見る。
        /// </summary>
        internal string UmpireShoesCloseForCapture
        {
            get
            {
                if (_umpShoeShots >= 8) return "done";
                if (_umpShoeCalls++ % 15 != 0) return "wait";
                var dir = System.IO.Path.Combine(Application.dataPath, "..", "screenshots");
                int n = 0;
                foreach (var (tag, a) in new[] { ("p", _umpire), ("b", _baseUmps != null && _baseUmps.Length > 0 ? _baseUmps[0] : null) })
                {
                    if (a == null || a.Animator == null || !a.Go.activeInHierarchy) continue;
                    var lf = a.Animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    var rf = a.Animator.GetBoneTransform(HumanBodyBones.RightFoot);
                    if (lf == null || rf == null) continue;
                    var focus = (lf.position + rf.position) * 0.5f;
                    focus.y -= 0.03f;
                    var fwd = a.Go.transform.forward; fwd.y = 0f; fwd.Normalize();
                    var side = Vector3.Cross(Vector3.up, fwd).normalized;
                    string stem = System.IO.Path.Combine(dir, "_umpire-shoes-" + _umpShoeShots + "-" + tag + "-");
                    ShootHeadClose(focus + (fwd * 0.9f + Vector3.up * 0.15f), focus, focus, Vector3.up, fwd, stem + "front.png");
                    ShootHeadClose(focus + (side * 0.9f + Vector3.up * 0.1f), focus, focus, Vector3.up, fwd, stem + "side.png");
                    ShootHeadClose(focus + (-fwd * 0.5f + side * 0.5f + Vector3.up * 0.45f), focus, focus, Vector3.up, fwd, stem + "top.png");
                    n++;
                }
                _umpShoeShots++;
                return "shot" + _umpShoeShots + "x" + n;
            }
        }

        private void ShootHeadClose(Vector3 eye, Vector3 focus, Vector3 origin, Vector3 up, Vector3 fwd, string path)
        {
            var go = new GameObject("head-close-cam");
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(_camera);
            cam.fieldOfView = 30f;
            cam.transform.position = eye;
            cam.transform.LookAt(focus);
            var rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(512, 512, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
            for (int ty = 0; ty <= 8; ty++)
                for (int tz = -3; tz <= 3; tz++)
                {
                    // 定規: 赤=頭の枠の高さ（z=0・5cm刻み、10cmごとは大）、緑=前後（y=0.1・5cm刻み）
                    var pr = cam.WorldToScreenPoint(origin + up * (ty * 0.05f));
                    var pg = cam.WorldToScreenPoint(origin + up * 0.1f + fwd * (tz * 0.05f));
                    int rr = ty % 2 == 0 ? 5 : 2;
                    for (int dx = -rr; dx <= rr; dx++) for (int dy = -rr; dy <= rr; dy++)
                    {
                        int x = (int)pr.x + dx, y = (int)pr.y + dy;
                        if (x >= 0 && x < 512 && y >= 0 && y < 512) tex.SetPixel(x, y, Color.red);
                        x = (int)pg.x + dx; y = (int)pg.y + dy;
                        if (x >= 0 && x < 512 && y >= 0 && y < 512) tex.SetPixel(x, y, Color.green);
                    }
                }
            tex.Apply();
            RenderTexture.active = prev;
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.Destroy(tex);
            cam.targetTexture = null;
            rt.Release();
            Object.Destroy(rt);
            Object.Destroy(go);
        }

        /// <summary>プレーの終わり: 判定の演技を畳んで待機へ戻す（次のプレーへ持ち越さない）。</summary>
        private void ResetBaseCrew()
        {
            _baseCalls.Clear();
            foreach (var a in _baseUmps)
            {
                if (a == null || a.Go == null || a.IdleClip == null) continue;
                SetActorClip(a, a.IdleClip, 0f, 0f);
                a.Speed = 1f;
                if (a.Enabled && a.Go.activeSelf) GroundFix(a);   // 待機へ戻るときも高さを合わせ直す（issue #3326）
            }
        }
    }
}
