using System.Collections.Generic;
using System.Text;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 打球処理の3D化（守備・捕球・送球・走塁）。対決4体の較正の巣（DuelStageRig.cs）を触らずに
    /// 足していくための partial 側。
    ///
    /// <b>骨格</b>: 位置は engine が唯一の真値。<see cref="PlaybackEvaluator"/> の
    /// FielderAt/RunnerAt/BallAt を引いて stage-local へ写すだけで、Unity が作るのは
    /// 「その位置でどんな芝居をしているか」だけ。こうすると 2D俯瞰と3Dの絵が原理的に一致し、
    /// 決定論にも帯にも触らない（不変条件#1/#2）。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        // ---- クリップ ---------------------------------------------------------
        //
        // 素の向きは実測（DuelMotionSpike.RunFielderFacingProbe・2026-08-01）:
        //   Defender_Standing_Idle_Loop_Type01  chest=(-0.008, 1.000)  ＝ +Z
        //   Defender_Crouch_Idle_Loop_Type01    chest=(-0.005, 1.000)  ＝ +Z
        //   Offense_Crouch_Idle_Loop_Type01     chest=(-0.012, 1.000)  ＝ +Z
        // 対決4体（打者/捕手/球審）と同じ規約。投手クリップだけが −X で例外。
        // ⚠ クリップを足したら必ずプローブで測ってから yaw を決める（design-18 §7-3 の掟）。

        /// <summary>内野の待機（ゴロに備えた低い構え）。</summary>
        public const string InfielderIdleClipName = "AA_Baseball_Defender_Crouch_Idle_Loop_Type01";

        /// <summary>外野の待機（直立）。遠くて数pxなので低い構えを持たせても読めない。</summary>
        public const string OutfielderIdleClipName = "AA_Baseball_Defender_Standing_Idle_Loop_Type01";

        /// <summary>守備・走塁クリップの素の胸の向き（実測 +Z）。yaw の逆算はここを基準にする。</summary>
        private static readonly Vector3 FieldClipBaseFacing = Vector3.forward;

        /// <summary>投手・捕手を除いた「足す7人」。P/C は対決4体の <c>_pitcher</c>/<c>_catcher</c> を兼用する。</summary>
        private static readonly FieldPosition[] AddedFieldPositions =
        {
            FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
            FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField,
            FieldPosition.RightField,
        };

        private readonly Dictionary<FieldPosition, Actor> _fieldCast = new();
        // 野手ごとの鏡映親ノード（issue #795）。投手・打者と同じ x=0 面の無回転な親＝左投げの位置だけ
        // localScale.x=-1 にする（design-18 §3.4。恒等の間は描画に一切影響しない＝右投げの絵は従来とビット一致）。
        private readonly Dictionary<FieldPosition, Transform> _fieldMirror = new();
        // 呼び出し側が最後に渡した「左投げの位置」。守備陣の生成（最初の打球の前）より先に渡されても
        // 生成直後に当て直せるよう控えておく。
        private readonly HashSet<FieldPosition> _fieldLeft = new();
        private bool _fieldCastVisible;

        /// <summary>守備陣（投手・捕手を含む9人）を役割で引く。未生成なら空。</summary>
        private Actor FielderActor(FieldPosition pos)
        {
            if (pos == FieldPosition.Pitcher) return _pitcher;
            if (pos == FieldPosition.Catcher) return _catcher;
            Actor a;
            return _fieldCast.TryGetValue(pos, out a) ? a : null;
        }

        /// <summary>
        /// stage-local の位置(x,z)から「本塁を向く」yaw[度]を出す。
        /// yaw θ は素体の +Z を (sinθ, cosθ) へ回すので、本塁方向 normalize(-x,-z) に等しくなる
        /// θ = atan2(-x, -z)。クリップの素の向きが +Z であることが前提
        /// （<see cref="FieldClipBaseFacing"/>・実測済み）。
        /// </summary>
        private static float YawFacingHome(float x, float z)
        {
            if (Mathf.Abs(x) < 1e-4f && Mathf.Abs(z) < 1e-4f) return 0f;
            return Mathf.Atan2(-x, -z) * Mathf.Rad2Deg;
        }

        private static bool IsOutfield(FieldPosition p) =>
            p == FieldPosition.LeftField || p == FieldPosition.CenterField || p == FieldPosition.RightField;

        /// <summary>
        /// 守備の7人を生成する（2回目以降は何もしない）。
        ///
        /// 打席中は対決構図（望遠2.9°＝本塁で幅7m）の**フレーム外**なので既定で伏せておくが、
        /// 生成は守備ビューの開始（BeginFieldPlay）の中で行う＝最初の打球の切り替わりのコマで走者・塁審・コーチ込み16体を作る。
        /// 先出しはしていない（切り替わりのコマの長さは未計測・#3096 項目3）。
        /// </summary>
        public void EnsureFieldCast()
        {
            if (!Available || _fieldCast.Count > 0) return;

            var vendor = LoadVendorBody();
            bool useVendor = vendor != null;
            var bodyPrefab = useVendor ? vendor : LoadBody();
            if (bodyPrefab == null) return;
            int layer = LayerMask.NameToLayer(LayerName);
            if (layer < 0) return;

            var infieldClip = LoadClip(InfielderIdleClipName);
            var outfieldClip = LoadClip(OutfielderIdleClipName);
            if (infieldClip == null || outfieldClip == null)
            {
                Debug.LogWarning("[DuelStage] 守備の待機クリップが無いので守備陣を組まない");
                return;
            }

            foreach (var pos in AddedFieldPositions)
            {
                var home = FieldHomeSpot(pos);
                float x = (float)home.X, z = (float)home.Y;   // engine の +Y=センター → stage の +z
                var clip = IsOutfield(pos) ? outfieldClip : infieldClip;

                // rootMotion=false … 位置は engine のタイムラインで置く（クリップに動かさせない）
                // tightBounds=true … updateWhenOffscreen の実ポーズ追従は毎フレームのフルスキニング。
                //                    体数が増えるとこれが最大のコストになる
                var a = SpawnActor(bodyPrefab, clip, new Vector3(x, 0f, z), YawFacingHome(x, z),
                    _defenseColors, 0f, layer, useVendor, rootMotion: false, tightBounds: true);
                a.Go.name = "fielder-" + pos;
                a.IdleClip = clip;

                // 初期ポーズを1コマ評価してから装備を焼く（AttachGear/AttachGlove は視線の実測が要る）
                StepActor(a, 0.001f);
                GroundFix(a);
                if (!useVendor)
                    AttachGear(a, GearKind.Cap, Vector3.zero, _defenseColors.Cap, layer,
                        _defenseColors.CapVisor);
                CollectTeamMats(a, _defenseColors.Cap);
                // グラブは投手と同じ左手・同じメッシュ。視線ターゲットは本塁（＝ステージ原点）
                AttachGlove(a, HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal,
                    Vector3.zero, GloveSize, layer, DuelGearMeshes.Glove(), GloveForwardForLoaded, GloveLeatherColor);

                _fieldCast[pos] = a;
                _fieldIdleClip[pos] = clip;
                _fieldMirror[pos] = WrapInMirrorNode(a, "mirror-" + pos);
            }
            ApplyFielderHandedness();
            ApplyDefenseBuilds();

            // 投手・捕手も打球中は守備陣の一員として動く（engine の Moves に入る）。
            // 待機は対決用のクリップ（投球・捕手の構え）ではなく守備の待機を使い、
            // プレーが終わったら EndFieldPlay が対決の状態ごと戻す
            _fieldIdleClip[FieldPosition.Pitcher] = outfieldClip;
            _fieldIdleClip[FieldPosition.Catcher] = infieldClip;

            EnsureRunnerCast(bodyPrefab, useVendor, layer);
            EnsureBaseCrew(bodyPrefab, useVendor, layer);
            SetFieldCastVisible(_fieldCastVisible);
        }

        /// <summary>
        /// 守備7人の表示を切り替える。伏せている間は <see cref="Actor.Enabled"/> も落として
        /// <c>StepActor</c> ごと飛ばす（ポーズ評価もスキニングも走らない）。
        /// </summary>
        public void SetFieldCastVisible(bool on)
        {
            _fieldCastVisible = on;
            foreach (var kv in _fieldCast)
            {
                var a = kv.Value;
                if (a == null || a.Go == null) continue;
                a.Go.SetActive(on);
                a.Enabled = on;
            }
            SetBaseCrewVisible(on);
        }

        /// <summary>
        /// 守備の定位置（<see cref="FieldGeometry.StandardPosition"/>）。再生中の <c>Starts</c> と同じ表で、
        /// **判定が距離と時間を出しているのがこれ**。<c>PlaybackEvaluator.DefaultPositions</c> は
        /// HTMLモックの DEF 配列の写経で最大10m（中堅）ずれる＝実試合の配置に使わない。
        /// </summary>
        private static PlaybackVec FieldHomeSpot(FieldPosition pos)
        {
            var (x, z) = FieldGeometry.StandardPosition(pos);
            return new PlaybackVec(x, z);
        }

        /// <summary>守備7人を定位置へ戻す。</summary>
        public void PlaceFieldCastAtDefault()
        {
            foreach (var kv in _fieldCast)
            {
                var home = FieldHomeSpot(kv.Key);
                PlaceFielder(kv.Value, (float)home.X, (float)home.Y);
            }
        }

        /// <summary>
        /// 守備陣（一塁〜右翼の7人）の投げる手を差し替える（issue #795）。左投げの位置は鏡映親ノードを
        /// 裏返す＝グラブは右手・送球は左手に見える（グラブは左手ボーン・送球は右手ボーンのまま、鏡に映すだけ）。
        /// 投手は <see cref="SetHandedness"/>、捕手は対決ビューの捕球・立ち位置の較正が反転を前提にしていないので対象外。
        /// <para>打球プレー中は触らない（位置・向きは保つが、プレーの途中で体が鏡に入れ替わる）。
        /// 渡された値は控えておき、プレーが終わった後と守備陣の生成直後に当て直す。</para>
        /// </summary>
        public void SetFielderHandedness(IEnumerable<FieldPosition> leftThrowers)
        {
            _fieldLeft.Clear();
            if (leftThrowers != null) foreach (var p in leftThrowers) _fieldLeft.Add(p);
            ApplyFielderHandedness();
        }

        /// <summary>その守備位置の野手が左投げか（役者がまだ無くても答える）。</summary>
        private bool ThrowsLeftNow(FieldPosition pos)
        {
#if UNITY_EDITOR
            if (DuelTuning.FieldersForceLeftForCapture) return true;
#endif
            return _fieldLeft.Contains(pos);
        }

        private void ApplyFielderHandedness()
        {
            if (!Available || FieldPlayActive) return;
            foreach (var kv in _fieldCast)
            {
                var a = kv.Value;
                if (a == null || a.Go == null) continue;
                if (!_fieldMirror.TryGetValue(kv.Key, out var node) || node == null) continue;
                var left = ThrowsLeftNow(kv.Key);
                if (a.Mirrored == left) continue;
                // 裏返すと local の x・向きの意味が逆になる＝ステージ上の立ち位置と向きを控えてから置き直す
                var pos = StagePos(a);
                var yaw = StageYaw(a);
                ApplyMirror(node, a, left);
                PlaceFielder(a, pos.x, pos.z, yaw);
            }
        }

        /// <summary>鏡映親ノード（左投手・左打者）の下に居る役者は local の x と yaw の符号が世界と逆（issue #672）。</summary>
        private static float MirrorSign(Actor a) => a != null && a.Mirrored ? -1f : 1f;

        /// <summary>
        /// その守備位置の野手に流す収録の左右の符号（左投げ＝鏡映で −1）。球が右手側・左手側のどちらかで収録を選ぶときに掛ける
        /// ＝左投げは右投げの鏡写しになる（issue #2966）。役者がまだ無い組み立ての途中（もたつきのお手玉）でも答える。
        /// </summary>
        private float ClipSideSign(FieldPosition pos)
        {
            var a = FielderActor(pos);
            return a != null ? MirrorSign(a) : ThrowsLeftNow(pos) ? -1f : 1f;
        }

        /// <summary>役者のいまの位置をステージ座標で返す（鏡映中は local の x を反転して戻す）。</summary>
        private static Vector3 StagePos(Actor a)
        {
            var lp = a.Go.transform.localPosition;
            return new Vector3(lp.x * MirrorSign(a), lp.y, lp.z);
        }

        /// <summary>役者のいまの向き（世界の yaw[度]）。鏡映中は local の yaw の符号を反転して戻す。</summary>
        private static float StageYaw(Actor a)
        {
            float y = a.Go.transform.localEulerAngles.y;
            return a.Mirrored ? Mathf.Repeat(-y, 360f) : y;
        }

        /// <summary>
        /// 野手を stage-local の (x,z) へ置く。yaw を渡さなければ本塁を向く。
        /// 縦は <see cref="GroundFix"/> が骨の実測で解く（クリップごとに根の高さが違うため）。
        ///
        /// ⚠ <see cref="Actor.BasePos"/> の<b>縦は書き換えない</b>（issue #607）。BasePos.y は
        /// 「その役者の待機クリップでの接地高」＝役者ごとに一度決まる基準で、クリップごとの縦の差は
        /// transform 側の <see cref="GroundFix"/> が毎コマ吸収する担当。ここで現在の縦を焼き直すと、
        /// <b>そのクリップ固有の補正が基準へ混ざる</b>。とくに捕手は毎コマ
        /// <c>BasePos + 横オフセット</c> で位置を書き直す（<see cref="ApplyCatcherResidualShift"/>）ため、
        /// 盗塁の送球（<see cref="StepDuelThrow"/>。立ちクリップ）でここを通ると
        /// 立ちの縦が基準として焼き付き、しゃがみの構えへ戻ったあとも以降ずっと宙に浮いた。
        /// </summary>
        private void PlaceFielder(Actor a, float x, float z, float? yawDeg = null)
        {
            if (a == null || a.Go == null) return;
            // 捕球のための体の寄せ（issue #782）。engine の位置に足すだけ＝判定にも帯にも触れない。
            // 置き場所が6か所あるので、ここ1か所で足す（個別に足すと漏れた所だけ体が跳ぶ）
            float x0 = x, z0 = z;
            var shift = CatchBodyShiftNow(a);
            x += shift.x;
            z += shift.y;
            var stretch = StretchShiftNow(a);     // 一塁手の受け: 後ろ足をベースに置いたまま伸びる
            x += stretch.x;
            z += stretch.y;
            SlidePlace(a, ref x, ref z);        // 内野手の滑り込み: 捕る瞬間も滑り続ける
            HomeBackupPlace(a, ref x, z);       // 本塁のカバーの投手: 捕手と球審をよける
            HomeTagLeavePlace(a, ref x, ref z); // 本塁で触った捕手: 触った所から続ける
            CatcherThrowPlace(a, ref x, ref z); // 捕手の送球: 収録の通りに踏み出す
            StepPlace(a, ref x, ref z);         // 走り抜けて塁を踏む: 球の少し外野側を通る
            RunFlyPlace(a, ref x, ref z);       // 走りながら捕る外野手: 球の半歩手前を通る
            var step = StepThrowShiftNow(a);      // 二塁を踏みながら投げる遊撃手: 軸足をベースに置いたまま投げる
            x += step.x;
            z += step.y;
            ApplyFenceInset(a, ref x, ref z);   // フェンス際で足が面へ入らないためのずらし（issue #2451）
            // 寄せ・ずらしの合計（stage 座標）。受け入れの posErr が「意図したずらし」を差し引くために持つ
            _lastPlaceShift = new Vector2(x - x0, z - z0);
            // 引数は**ステージ座標**（x=+一塁側・yaw=世界の向き）。左投手は x=0 面の鏡映親ノード
            // （localScale.x=-1）の下に居るので、そのまま local へ書くと x も向きも左右が逆になる
            // ＝一塁カバーに走る左投手が三塁側へ走り、一塁は無人のままアウトになった（issue #672 の再現で実害）。
            // 鏡映中は x と yaw の符号を反転して書く（親の反転で世界の値に戻る）。
            float s = MirrorSign(a);
            var lp = a.Go.transform.localPosition;
            a.Go.transform.localPosition = new Vector3(x * s, lp.y, z);
            a.Go.transform.localRotation = Quaternion.Euler(0f, (yawDeg ?? YawFacingHome(x, z)) * s, 0f);
            a.BasePos = new Vector3(x * s, a.BasePos.y, z);   // ⚠ 縦は据え置き（上の項）
            a.BaseRot = a.Go.transform.localRotation;
            a.GroundY = FieldGroundY(x, z);   // マウンドの上だけ持ち上がる（投手が降りたら地面へ）
            // 飛び込み中は上下をクリップ（ルートモーション）が持っている＝足で吸わせない。
            // 吸わせると足が上がったぶんだけ胴が地面へ潜る（実測 −0.40m。design-18 §7-2）
            if (!a.RootDrivenY) GroundFix(a);
        }

        /// <summary>捕球のための体の寄せを入れ始める時刻（捕球の何秒前か）[s]。</summary>
        private const float CatchBodyShiftInSeconds = 0.5f;
        /// <summary>寄せた体を engine の位置へ戻すのにかける時間[s]（送球を離した後／保持の後から）。</summary>
        private const float CatchBodyShiftOutSeconds = 0.5f;

        /// <summary>
        /// いま（<see cref="_fieldT"/>）この野手の体を寄せる量（issue #782）。捕球の
        /// <see cref="CatchBodyShiftInSeconds"/> 前から寄せ始めて捕球で寄せ切り、球を持っている間は保つ。
        /// 送球するなら離した後、しないなら保持の後から <see cref="CatchBodyShiftOutSeconds"/> で戻す
        /// （球は手を離れた後に engine の送球線へ寄せ戻される＝送球とは食い違わない）。
        /// </summary>
        private Vector2 CatchBodyShiftNow(Actor a)
        {
            if (_fieldPlay == null || _catchEvents.Count == 0) return Vector2.zero;
            float t = _fieldT;
            var sum = Vector2.zero;
            for (int i = 0; i < _catchEvents.Count; i++)
            {
                var e = _catchEvents[i];
                if (e.BodyShift.sqrMagnitude < 1e-8f) continue;
                if (e.StretchLock) continue;   // 一塁手の受けは足の固定が寄せを受け持つ（StretchShiftNow）
                if (e.UnderFly.On)
                {
                    if (ReferenceEquals(FielderActor(e.Pos), a)) sum += e.BodyShift * UnderFlyShiftWeight(e, t);
                    continue;
                }
                // 寄せ切るのは捕球の**1コマ前**（ポーズは12fps。瞬間ちょうどで1になる台形だと、絵に出る
                // 直前のコマで重み0.94＝1.4m寄せる場面で8cm足りない。design-18 §4.5-③ の IK と同じ掟）
                float full = e.TCatch - 1f / PoseFps;
                if (t < full - CatchBodyShiftInSeconds) continue;
                if (!ReferenceEquals(FielderActor(e.Pos), a)) continue;
                float w;
                if (t < full)
                {
                    float u = Mathf.InverseLerp(full - CatchBodyShiftInSeconds, full, t);
                    w = u * u * (3f - 2f * u);
                }
                else if (t < e.TCatch) w = 1f;
                else
                {
                    // 捕った後の最初の送球（予定は時刻順とは限らない）
                    float release = float.NaN, fire = float.PositiveInfinity;
                    foreach (var th in _throwEvents)
                        if (th.From == e.Pos && th.TFire >= e.TCatch - 1e-3f && th.TFire < fire)
                        { fire = th.TFire; release = th.TRelease; }
                    float outFrom = e.TCatch + CatchHoldSeconds;
                    if (!float.IsNaN(release)) outFrom = Mathf.Max(outFrom, release);
                    float u = Mathf.InverseLerp(outFrom, outFrom + CatchBodyShiftOutSeconds, t);
                    w = 1f - u * u * (3f - 2f * u);
                }
                sum += e.BodyShift * w;
            }
            return sum;
        }

        /// <summary>投手板まわりの平坦部の半径[m]。マウンドの断面はここまで水平。</summary>
        private const float MoundFlatM = 0.9f;
        /// <summary>マウンドが地面に接する半径[m]。18フィート＝**直径**なので半径は2.74m。</summary>
        private const float MoundBaseM = 2.74f;

        /// <summary>
        /// その地点の接地高[m]。マウンドの上だけ <see cref="MoundHeight"/> で、縁で地面へ落ちる。
        ///
        /// 投手の <c>GroundY</c> は生成時にマウンド高で焼かれている。動かすようになると
        /// **マウンドを降りても 25cm 浮いたまま**になる（枠10mの構図で14px＝はっきり見える）。
        /// 位置で決まる量なので毎コマ引き直す＝「特定のコマでだけ」の分岐にしない（design-18 §4.5-⑩）。
        ///
        /// ⚠ **この式は球場メッシュのマウンドの断面と同じ形でなければならない**
        /// （<c>tools/stadium-gen.py</c> の <c>mound_y()</c>）。別の形を持つと投手が斜面に浮くか
        /// めり込む。旧値（平坦部2.0m・接地2.7m）は残り0.7mで25cm落ちる＝20°の崖で、
        /// 25cm しかない起伏が「もっこりした皿」に見えていた（2026-08-01 監督指摘）。
        /// </summary>
        private static float FieldGroundY(float x, float z)
        {
            float r = Mathf.Sqrt(x * x + (z - MoundDistance) * (z - MoundDistance));
            return MoundHeight * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(MoundFlatM, MoundBaseM, r)));
        }

        // ---- 走る（F4） ---------------------------------------------------------
        //
        // engine は位置しか返さない（`FielderAt` は easeIO で塁間を補間するだけ）。
        // Unity 側の仕事は「その位置へ置く」ことではなく「**その位置の動き方に足を合わせる**」こと。
        // 合わせないと、空中を滑るか、足だけ空回りする。

        /// <summary>
        /// 走行クリップの実測値（<c>out/duel-stage/locomotion.tsv</c>・
        /// <c>DuelMotionSpike.RunLocomotionProbe</c>）。**目分量の値を置かない**。
        /// </summary>
        private readonly struct LocoClip
        {
            /// <summary>クリップ名。</summary>
            public readonly string Name;
            /// <summary>1ループの前進量 ÷ 尺 [m/s]。<c>Speed = v_engine / VClip</c> の分母。</summary>
            public readonly float VClip;
            /// <summary>
            /// クリップのローカル座標での**進行方向**[度]（+Z を 0 とする）。
            ///
            /// ⚠ **体の向きではない**。モーキャップは収録中に横へ流れており、実測では
            /// 走りループが −9.6°、全力が −12.9° ずれている。体の向きを速度ベクトルへ合わせると
            /// **全員がその角度ぶんカニ歩きする**（絵では「なんとなく斜め」としか見えない）。
            /// 合わせるのは進行方向のほう。
            /// </summary>
            public readonly float MoveDirDeg;

            public LocoClip(string name, float vClip, float moveDirDeg)
            {
                Name = name; VClip = vClip; MoveDirDeg = moveDirDeg;
            }
        }

        /// <summary>速さの段（前向き）。遅い順（同じ誤差なら遅い段を採る＝走らせすぎない）。</summary>
        private static readonly LocoClip[] LocoLadder =
        {
            new LocoClip("AA_Baseball_Defender_Movement_Walk_F_Loop", 0.73f, -4.5f),
            new LocoClip("AA_Baseball_Defender_Movement_Run_Loop", 4.28f, -9.6f),
            new LocoClip("AA_Baseball_Defender_Movement_Sprint_Loop", 5.11f, -12.9f),
        };

        // ---- 走りの2軸目＝向き（issue wire-defender-locomotion-motions） --------------------
        //
        // 速さの段（上）に**球がどちらに居るか**の軸を足す。engine は位置しか返さないので
        // 向きの材料は「速度ベクトル」と「球の方向」の角度差だけ（CatchApproach と同じ材料）。
        //
        // ⚠ 収録名の L/R は**「体の向きに対してどちらへ動くか」**（実測 2026-08-16・
        //    DuelMotionSpike.RunLocomotionFacingProbe／out/duel-stage/locomotion-facing.tsv）:
        //      Run_L90 / Sprint_L90 … 前走りのまま**胸と首を右へ**（首の筋 +0.3〜+0.55・胸 +1〜+28°）
        //                            ＝球が右に居るときの「見ながら走る」
        //      Run_R90 / Sprint_R90 … 前走りのまま**胸と首を左へ**（首 −0.4〜−0.9）＝球が左
        //      Shuffle_L / Shuffle_R … 胸を球へ向けたまま**真横へ**（±90°・1.35m/s。速いのは無い）
        //      Run_Back / Walk_B     … 背走（胸は進行方向の反対 ±16°以内。2.33／0.72m/s）
        //    「L90 は横走り」と名前で決めると、絵は「なんとなく斜め」の前走りになる。
        //    横へ速く動く収録は無いので、速い横移動は「見ながら走る」（斜め）で表す。
        //    背走も 2.33×1.45=3.4m/s が上限＝それ以上は体を回して「見ながら走る」（実物の背走も同じ）。

        /// <summary>走りの向きの区分。<see cref="LocoFacing.LookLeft"/>＝球が左（左を見ながら走る）。</summary>
        private enum LocoFacing { Forward, LookLeft, LookRight, Back }

        /// <summary>球が左に居るときの段（首と胸を左へ向けたまま走る収録）。</summary>
        private static readonly LocoClip[] LocoLadderLookLeft =
        {
            new LocoClip("AA_Baseball_Defender_Movement_Walk_R_Loop", 0.72f, 5f),
            new LocoClip("AA_Baseball_Defender_Movement_Run_R90_Loop", 3.72f, -8f),
            new LocoClip("AA_Baseball_Defender_Movement_Sprint_R90_Loop", 5.59f, 0f),
        };

        /// <summary>球が右に居るときの段（首と胸を右へ向けたまま走る収録）。</summary>
        private static readonly LocoClip[] LocoLadderLookRight =
        {
            new LocoClip("AA_Baseball_Defender_Movement_Walk_L_Loop", 0.72f, -4f),
            new LocoClip("AA_Baseball_Defender_Movement_Run_L90_Loop", 4.36f, -23f),
            new LocoClip("AA_Baseball_Defender_Movement_Sprint_L90_Loop", 5.57f, -20f),
        };

        /// <summary>背走の段。速いのは無い（上限を超えたら「見ながら走る」へ落ちる）。</summary>
        private static readonly LocoClip[] LocoLadderBack =
        {
            new LocoClip("AA_Baseball_Defender_Movement_Walk_B_Loop", 0.72f, 176f),
            new LocoClip("AA_Baseball_Defender_Movement_Run_Back_Loop", 2.33f, 164f),
        };

        /// <summary>真横のシャッフル（球を正面に見たまま横へ）。球が右＝左へ動く＝Shuffle_L。</summary>
        private static readonly LocoClip ShuffleToLeft =
            new LocoClip("AA_Baseball_Defender_Movement_Shuffle_L", 1.36f, -90f);
        private static readonly LocoClip ShuffleToRight =
            new LocoClip("AA_Baseball_Defender_Movement_Shuffle_R", 1.35f, 90f);

        /// <summary>これより前は前向き（|球の方向−進行方向|[度]）。</summary>
        private const float FacingForwardDeg = 40f;
        /// <summary>これより後ろは背走。</summary>
        private const float FacingBackDeg = 130f;
        /// <summary>区分の境目のヒステリシス[度]（境目で毎コマ入れ替わると足が跳ぶ）。</summary>
        private const float FacingHysteresisDeg = 8f;
        /// <summary>シャッフルを使う角度帯（真横 ±この幅）。</summary>
        private const float ShuffleBandDeg = 28f;
        /// <summary>球がこれより近いと向きの材料にしない（持っている球・足元の球で方向が暴れる）[m]。</summary>
        private const float FacingMinBallDistM = 1.5f;

        /// <summary>
        /// 発進（構え→走り出し）の一発物。<c>MoveDirDeg</c> は**クリップ全体の変位の向き**
        /// （途中で体が回るので、進行方向をこれで合わせると入りの構えは球の方を向く）。
        /// <c>EndSpeed</c> は**終端付近の速さ**（実測 u=1.0 の speedHere）＝走りの段へ渡す直前の速さ。
        /// </summary>
        private readonly struct StartClip
        {
            public readonly string Name;
            public readonly float Length;
            public readonly float MoveDirDeg;
            public readonly float EndSpeed;
            public readonly LocoFacing Facing;
            public StartClip(string name, float length, float moveDirDeg, float endSpeed, LocoFacing facing)
            {
                Name = name; Length = length; MoveDirDeg = moveDirDeg; EndSpeed = endSpeed; Facing = facing;
            }
        }

        private static readonly StartClip[] StartClips =
        {
            new StartClip("AA_Baseball_Defender_Movement_Crouch_To_Run_Type01", 1.33f, 5f, 3.14f, LocoFacing.Forward),
            new StartClip("AA_Baseball_Defender_Movement_Crouch_To_Run_Type02", 1.00f, 5f, 2.79f, LocoFacing.Forward),
            new StartClip("AA_Baseball_Defender_Movement_Crouch_To_Run_R90", 1.23f, 88f, 3.51f, LocoFacing.LookLeft),
            new StartClip("AA_Baseball_Defender_Movement_Crouch_To_Run_L90", 0.77f, -87f, 3.04f, LocoFacing.LookRight),
            new StartClip("AA_Baseball_Defender_Movement_Crouch_To_Run_Back", 0.57f, 147f, 1.50f, LocoFacing.Back),
        };

        /// <summary>
        /// 発進を流すレッグの下限[s]。engine の加減速は区間長の <see cref="PlaybackEvaluator.MoveRampFraction"/>
        /// （15%）しか無く、短いレッグでは発進の窓（<see cref="StartMaxSeconds"/>）がレッグの大半を占めて
        /// 走りが一度も出ない。実測の中央値は 1.1s（p10 0.30／p90 3.37）。
        /// </summary>
        private const float StartMinLegSeconds = 0.6f;
        // 巡航速度の上限は持たない。代わりに「収録の終端の速さを再生倍率の上限まで上げても足が追いつかない」
        // 発進は流さない（BuildFieldStartPlan）。engine の野手は全速（実測 8.3〜8.8 m/s）で走り出すのに、
        // 発進の収録は終端でも 3 m/s 前後＝足が地面を滑る。ブラウザ版で一塁カバーの投手の足が滑って見えた
        // （#1323・2026-11-24 オーナー判断で「全速の走り出しには発進を流さない」）。
        /// <summary>発進の一発物から走りの段へ移すときの繋ぎ[s]（位相が対応しないのでクロスフェード）。</summary>
        private const float StartHandoffFadeSeconds = 0.12f;

        /// <summary>再生速度の許容幅。外れると足の運びが目に見えて嘘になる。</summary>
        private const float LocoSpeedMin = 0.6f, LocoSpeedMax = 1.45f;

        /// <summary>これ未満は待機（走らせない）[m/s]。easeIO の出入りで毎回0を通るので要る。</summary>
        private const float FielderIdleSpeedMps = 0.35f;

        /// <summary>向き変えの上限[度/秒]。無いと1コマで振り向いてコマ落ちに見える。</summary>
        private const float FielderYawRateDegPerSec = 540f;

        /// <summary>速度を採る中央差分の刻み[秒]。</summary>
        private const float LocoSampleDt = 1f / 60f;

        private struct FielderMotion
        {
            /// <summary>いま流している段（-1=待機）。</summary>
            public int Ladder;
            /// <summary>いまの yaw[度]（レート制限の積分値）。</summary>
            public float Yaw;
            public bool Started;
            public bool GaitValid;
            public float GaitErrDeg;   // 足の運びの世界での向き−進行方向[度]（走っている間の最新・負＝未計測。issue #2591）
            /// <summary>
            /// プレー開始時の「実際の立ち位置 − engine の言う立ち位置」[m]。
            ///
            /// 対決ステージの投手 z=18.44・捕手 z=−1.0 に対し engine の定位置は 17.4／−2.2 で、
            /// **構造的に 1.347m／1.200m ずれている**（F2 実測）。差をそのまま無視すると
            /// 打球の瞬間に2人だけワープする。最初に動き出してから球に着くまでの走りに混ぜて 0 へ落とす（<see cref="PlanEntry"/>）。
            /// 投手・捕手以外は 0（守備ビューへ切り替わる瞬間に engine の位置へ置く。issue #1936）。
            /// </summary>
            public Vector2 Entry;
            /// <summary>↑を 0 へ落とす区間（プレーの時計）。動かない野手は終わりが無限大＝立っている所のまま。</summary>
            public float EntryT0, EntryT1;

            /// <summary>捕球クリップを流し終える時刻（プレーの時計）。この間は走りの段が触らない。</summary>
            public float CatchUntil;

            /// <summary>いま結び付いている捕球予定の添字（-1=無し）。グラブIKの狙点を引くのに使う。</summary>
            public int CatchEvent;

            /// <summary>
            /// 送球で向き切る先[度]（<see cref="ThrowYawRate"/> が 0 の間は無効。issue #505 ②）。
            /// 捕球中に開き切れなかった残りを、投げ始めからリリースまでで回すのに使う。
            /// </summary>
            public float ThrowYawTo;

            /// <summary>↑へ寄せる速さ[度/秒]。0=回頭中でない。</summary>
            public float ThrowYawRate;

            /// <summary>いまの向きの区分（issue wire-defender-locomotion-motions）。ヒステリシスの基準。</summary>
            public LocoFacing Facing;
            /// <summary>いま流している段の表（<see cref="Ladder"/> の添字が指す配列）。null=前向き表。</summary>
            public LocoClip[] LadderTable;
            /// <summary>発進の一発物を流し終える時刻（プレーの時計）。この間は走りの段が触らない。</summary>
            public float StartUntil;
            /// <summary>いま流している発進の添字（-1=無し）。</summary>
            public int StartClip;
            /// <summary>本塁打の一周の待機中に、目で追う先へ体を回している最中か（issue #978・不感帯のヒステリシス）。</summary>
            public bool PostHrTurning;
            /// <summary>次に走りの段がクリップを替えるとき、位相合わせでなくクロスフェードで入る（捕球の収録の途中から渡す。issue #2243 D）。</summary>
            public bool FadeIntoLadder;
        }

        private readonly Dictionary<FieldPosition, FielderMotion> _loco = new();

        /// <summary>走行中に <c>IdleClip</c> を差し替えるので、本来の待機クリップを控えておく。</summary>
        private readonly Dictionary<FieldPosition, AnimationClip> _fieldIdleClip = new();

        /// <summary>守備の9人（engine が動かす対象）。</summary>
        private static readonly FieldPosition[] AllFieldPositions =
        {
            FieldPosition.Pitcher, FieldPosition.Catcher, FieldPosition.FirstBase,
            FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop,
            FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
        };

        /// <summary>
        /// 時刻 t の野手1人を「engine の位置」へ置き、その動きに足と向きを合わせる。
        /// </summary>
        /// <param name="dt">前回の <c>SetFieldTime</c> からの経過[秒]（向き変えのレート制限に使う）。</param>
        private void StepFielderMotion(FieldPosition pos, Actor a, float t, float dt)
        {
            if (a == null || a.Go == null) return;
            FielderMotion st;
            if (!_loco.TryGetValue(pos, out st)) st = new FielderMotion { Ladder = -1, CatchEvent = -1, StartClip = -1 };
            float prevYaw = st.Yaw;
            bool hadYaw = st.Started;

            if (StepHomeTag(pos, a, t, ref st)) { _loco[pos] = st; return; }   // 本塁のクロスプレーの捕手（issue #3555）
            var cur = PlaybackEvaluator.FielderAt(_fieldPlay, pos, t);

            // 捕球クリップを流している間は、走りの段も向きも触らない（クリップの芝居を奪わない）。
            // 位置だけは engine の真値へ置き続ける＝捕球点と体がずれない
            if (t < st.CatchUntil)
            {
                // 送球の振りかぶりは体を閉じてグラブの腕を的へ向け、リリースに向けて開く（issue #1095）
                if (HomeTagThrowYaw(pos, t, out float tagThrowYaw)) st.Yaw = tagThrowYaw;   // 本塁で触ったあとの送球（issue #3555）
                else if (StepThrowYaw(pos, t, st.Yaw, out float stepYaw)) st.Yaw = stepYaw;
                else if (CatcherThrowYaw(pos, t, out float catcherYaw)) { st.Yaw = catcherYaw; st.ThrowYawRate = 0f; }   // 捕手の送球: 収録のひねりを足す
                else if (ThrowClosedYaw(pos, t, out float closedYaw, out float closeRate))
                {
                    float turnRate = Mathf.Max(st.ThrowYawRate, closeRate);
                    // フェンス側を向いて捕った外野手は、捕ってから少しの間で振り返る（1コマで回さない・issue #2395）。
                    // 頭の上で捕った野手が投げる構えへ向き直るのも同じ
                    if (pos == _caromRole || HoldsUnderFly(pos, t))
                    {
                        if (float.IsNaN(_caromTurnT0))
                        {
                            _caromTurnT0 = t;
                            _caromTurnDeg = Mathf.Abs(Mathf.DeltaAngle(st.Yaw, closedYaw));
                        }
                        turnRate = CaromTurnRate(_caromTurnDeg, t - _caromTurnT0, turnRate);
                    }
                    if (RelayClosing(pos, t)) turnRate = Mathf.Min(turnRate, RelayToWindupDegPerSec);   // 半身から投げる構えへは、あわてて回さない（issue #3642）
                    st.Yaw = Mathf.MoveTowardsAngle(st.Yaw, closedYaw, turnRate * Mathf.Max(0f, dt));
                    if (Mathf.Abs(Mathf.DeltaAngle(st.Yaw, closedYaw)) < 1e-3f) st.ThrowYawRate = 0f;
                }
                // 例外は送球の回頭（issue #505 ②）。捕球中に開き切れなかった残りをここで回す
                else if (st.ThrowYawRate > 0f)
                {
                    st.Yaw = Mathf.MoveTowardsAngle(st.Yaw, st.ThrowYawTo,
                        st.ThrowYawRate * Mathf.Max(0f, dt));
                    if (Mathf.Abs(Mathf.DeltaAngle(st.Yaw, st.ThrowYawTo)) < 1e-3f) st.ThrowYawRate = 0f;
                }
                var entryHold = EntryOffsetAt(st, t);
                PlaceFielder(a, (float)cur.Pos.X + entryHold.x, (float)cur.Pos.Y + entryHold.y, st.Yaw);
                _loco[pos] = st;
                return;
            }
            st.ThrowYawRate = 0f;   // 窓を抜けたら回頭は畳む（走りの段の管理へ戻す）
            if (st.CatchEvent >= 0 && t >= st.CatchUntil)
            {
                // 走りながら掬った外野手を捕った直後に返す（issue #2243 D）＝捕球の収録の途中なので位相が対応しない
                // 走りながら投げる野手（issue #3288）も、捕球の収録の途中から走りへ返す
                st.FadeIntoLadder = st.CatchEvent < _catchEvents.Count && (_catchEvents[st.CatchEvent].RunThrough
                    || _catchEvents[st.CatchEvent].UnderFly.On
                    || IsRunningCatch(pos, _catchEvents[st.CatchEvent].TCatch));
                st.CatchEvent = -1;
                st.Ladder = -1;   // 走り／待機の管理へ戻す
                st.StartClip = -1; st.StartUntil = 0f;   // 捕球に奪われた発進は再開しない
                // 上下をクリップに預けていたなら返してもらう（次の PlaceFielder が足で接地を解き直す）
                if (a.RootDrivenY)
                {
                    a.RootDrivenY = false;
                    SetRootMotion(a, false);
                }
            }

            // 速度は中央差分。engine は位置しか返さないので、速さも向きもここで採るしかない
            float ta = Mathf.Max(0f, t - LocoSampleDt);
            float tb = t + LocoSampleDt;
            var pa = PlaybackEvaluator.FielderAt(_fieldPlay, pos, ta);
            var pb = PlaybackEvaluator.FielderAt(_fieldPlay, pos, tb);
            float span = Mathf.Max(1e-4f, tb - ta);
            float vx = (float)(pb.Pos.X - pa.Pos.X) / span;
            float vz = (float)(pb.Pos.Y - pa.Pos.Y) / span;
            var underFlyV = UnderFlyShiftVelocity(pos, ta, tb);   // 落下点で待つ飛球の寄せは足で運ぶ
            var entryV = EntryVelocityAt(st, t);                  // 立ち位置のずれを直す分も、足で運ぶ
            vx += underFlyV.x + entryV.x;
            vz += underFlyV.y + entryV.y;
            float speed = Mathf.Sqrt(vx * vx + vz * vz);
            bool moving = speed >= FielderIdleSpeedMps;
            // 鏡映中（左投げ）は収録の左右が世界で裏返る（issue #2591）。収録の選び分け（球が左→左を見る収録）と
            // 進む向き（MoveDirDeg）は右投げの体で測った値＝**収録の側の左右**へ直してから引く
            float mir = MirrorSign(a);

            // 向きの2軸目: 球が進行方向のどちらに居るか（issue wire-defender-locomotion-motions）。
            // Vector2.SignedAngle は反時計回りが正＝フィールドの (x,z) では**正＝球が左手側**
            // （ApproachAt と同じ規約）。球が無い／近すぎる（持っている・足元）ときは前向き扱い
            float side = 0f;
            bool haveSide = false;
            bool sideStepping = moving && pos == _sideStep.Fielder && t >= _sideStep.T0 - 1e-4f && t <= _sideStep.T1 + 1e-4f;
            if (sideStepping)
            {
                side = SideStepBallSideDeg * mir;
                haveSide = true;
            }
            // 走りながら投げる野手は、捕った後は前を向いて走る（球は自分の手の中）。球の向きで段を選ぶと、握り替えの長い
            // 野手ほど投げる直前に背走の収録へ替わり、前へ進みながら脚だけ後ろへ走った（守備60以下の約7割・issue #3291）
            else if (moving && !RunningThrowInHand(pos, t) && !(_step.Active && pos == _step.Who && t >= _step.TCatch))
            {
                var ball = LookTargetOf(_fieldPlay, pos, t);
                if (ball.HasValue)
                {
                    var toBall = new Vector2((float)(ball.Value.X - cur.Pos.X), (float)(ball.Value.Y - cur.Pos.Y));
                    if (toBall.magnitude >= FacingMinBallDistM)
                    {
                        side = Vector2.SignedAngle(new Vector2(vx, vz), toBall) * mir;
                        haveSide = true;
                    }
                }
            }

            // 発進の一発物を流している間は段を触らない（向きと速さの倍率だけ合わせる）。
            // 立ち止まったら（短いレッグ）そこで畳んで通常の管理へ戻す
            if (t < st.StartUntil && st.StartClip >= 0)
            {
                // 別の一発物（送球・タッチ）に差し替えられていたら発進は終わり（窓が重なっても再開しない）
                bool stillStart = a.Clip != null && a.Clip.name == StartClips[st.StartClip].Name;
                if (!moving || !stillStart)
                {
                    st.StartUntil = 0f;
                    if (!stillStart) st.StartClip = -1;
                }
                else
                {
                    var sc = StartClips[st.StartClip];
                    float startYaw = Mathf.Atan2(vx, vz) * Mathf.Rad2Deg - sc.MoveDirDeg * mir;
                    st.Yaw = st.Started
                        ? Mathf.MoveTowardsAngle(st.Yaw, startYaw, FielderYawRateDegPerSec * Mathf.Max(0f, dt))
                        : startYaw;
                    st.Started = true;
                    var entryStart = EntryOffsetAt(st, t);
                    PlaceFielder(a, (float)cur.Pos.X + entryStart.x, (float)cur.Pos.Y + entryStart.y, st.Yaw);
                    if (dt > 0f)
                    {
                        // 発進の足の食い違い。収録の速さは終端へ向けてほぼ線形に増える（実測 speedHere）
                        // ので、その時刻の収録速度を線形で見積もって比を採る。**別枠で数える**
                        // （走りの段の受け入れ数字に紛れ込ませない＝発進の代償がいくらかを読めるように）
                        float u = a.Clip != null && a.Clip.length > 0.01f ? Mathf.Clamp01(a.Time / a.Clip.length) : 0f;
                        float clipV = Mathf.Max(0.05f, sc.EndSpeed * u) * a.Speed;
                        float ratio = speed / clipV;
                        _startFrames++;
                        _startSlipMax = Mathf.Max(_startSlipMax, ratio);
                        _startSlipMin = Mathf.Min(_startSlipMin, ratio);
                    }
                    if (dt > 0f && hadYaw)
                        _locoMaxYawStep = Mathf.Max(_locoMaxYawStep, Mathf.Abs(Mathf.DeltaAngle(prevYaw, st.Yaw)));
                    _locoMaxSpeed = Mathf.Max(_locoMaxSpeed, speed);
                    _loco[pos] = st;
                    return;
                }
            }
            bool handoffFromStart = st.StartClip >= 0;
            st.StartClip = -1;

            // 向きの区分（ヒステリシス付き）と段の表。止まっているコマは区分を据え置く。
            // 「背走で行くか・体を回して走るか」「シャッフルで済むか」は**そのレッグの巡航速度**で決める
            // （瞬間の速さだと加減速の1〜2コマで背走⇄振り向きが1コマずつ出る。実測 2026-08-16:
            //  左翼手が発進→背走1コマ→見ながら走る、と3コマで3種）。実物も走り出す前に決めている
            float cruise = Mathf.Max(speed, LegCruiseAt(pos, t));
            if (moving) st.Facing = haveSide ? SelectFacing(st.Facing, side, cruise) : LocoFacing.Forward;
            LocoClip[] table = TableOf(st.Facing);
            LocoClip[] shuffle = null;
            if (moving && haveSide && (st.Facing == LocoFacing.LookLeft || st.Facing == LocoFacing.LookRight)
                && Mathf.Abs(Mathf.Abs(side) - 90f) <= ShuffleBandDeg)
            {
                // 真横で遅ければシャッフル（球を正面に見たまま横へ）。球が左＝右へ動く＝Shuffle_R
                var sh = side > 0f ? ShuffleToRight : ShuffleToLeft;
                if (cruise <= sh.VClip * LocoSpeedMax) shuffle = side > 0f ? ShuffleRightTable : ShuffleLeftTable;
            }
            // 送球前のサイドステップは横歩きに固定する（向きの区分・速さで別の段へ落とさない）
            if (sideStepping)
            {
                // 鏡映中は左右の収録を入れ替える（世界では右投げと同じ向きへ歩く）
                var sideTable = mir < 0f ? ShuffleRightTable : ShuffleLeftTable;
                st.Facing = mir < 0f ? LocoFacing.LookLeft : LocoFacing.LookRight;
                table = sideTable; shuffle = sideTable;
            }

            // 段を選ぶ。クランプ後にどれだけ嘘が残るかで比べる（比なので対数で見る）。
            // シャッフルは同点なら勝ち（帯の中では横向きの絵を優先）
            int want = -1;
            LocoClip[] wantTable = table;
            float mul = 1f;
            if (moving)
            {
                float best = float.MaxValue;
                if (shuffle != null)
                {
                    float m0 = Mathf.Clamp(speed / shuffle[0].VClip, LocoSpeedMin, LocoSpeedMax);
                    best = Mathf.Abs(Mathf.Log(speed / (shuffle[0].VClip * m0)));
                    want = 0; wantTable = shuffle; mul = m0;
                }
                for (int i = 0; i < table.Length; i++)
                {
                    float m = Mathf.Clamp(speed / table[i].VClip, LocoSpeedMin, LocoSpeedMax);
                    float err = Mathf.Abs(Mathf.Log(speed / (table[i].VClip * m)));
                    if (err < best - 1e-4f) { best = err; want = i; wantTable = table; mul = m; }
                }
                // 足と地面の食い違い。1.0=一致 / >1=地面のほうが速い（前へ滑る）/
                // <1=足のほうが速い（後ろへ滑る＝ムーンウォーク）。**絵で見えるのはこの比**であって
                // 「クランプに当たったコマ数」ではない（当たっても比が1に近ければ見えない）
                if (dt > 0f)
                {
                    _locoMoveFrames++;
                    float ratio = speed / Mathf.Max(0.01f, wantTable[want].VClip * mul);
                    _locoSlipMax = Mathf.Max(_locoSlipMax, ratio);
                    _locoSlipMin = Mathf.Min(_locoSlipMin, ratio);
                    if (ratio > 1.15f || ratio < 0.87f) _locoClampFrames++;
                    if (wantTable == shuffle) _facingFrames[4]++;
                    else _facingFrames[(int)st.Facing]++;
                }
            }

            // 向き。走っている間は**進行方向**をエンジンの速度ベクトルへ合わせる（体の向きではない）。
            // 背走・見ながら走る収録は MoveDirDeg が胸の向きから大きく外れている＝同じ式で
            // 胸が球のほうへ残る
            float targetYaw = want < 0
                ? YawFacingHome((float)cur.Pos.X, (float)cur.Pos.Y)
                : Mathf.Atan2(vx, vz) * Mathf.Rad2Deg - wantTable[want].MoveDirDeg * mir;
            // ⚠ 立ち止まって「これから投げる」人は本塁でなく**的**を向いて待つ（issue #505 ②）。
            //    engine のサンプルは捕球と送球が同じ瞬間だが、実データは球を持って待つ場面がある。
            //    そこで本塁向きへ流すと、捕球中に開いておいた向きが投げる前に捨てられる
            float pending;
            float yawRate = FielderYawRateDegPerSec;
            // 本塁打で球が死んだ後の待機（issue #978）。外野手は着弾点を少し見てから打者走者へ、
            // 内野手は打者走者を目で追う。#921 の見送り（球が飛んでいる間）より後の時刻だけ効く
            bool postHr = want < 0 && InPostHomeRunIdle(pos, t);
            if (postHr)
            {
                float goal = PostHomeRunFacingYaw(pos, cur.Pos, t, st.Yaw);
                float off = Mathf.Abs(Mathf.DeltaAngle(st.Yaw, goal));
                // 少しのずれでは体を回さない（走者を追ってずっと回り続けると、その場で滑って見える）
                if (off > PostHrTurnStartDeg) st.PostHrTurning = true;
                else if (off < PostHrTurnStopDeg) st.PostHrTurning = false;
                targetYaw = st.PostHrTurning ? goal : st.Yaw;
                yawRate = PostHrYawRateDegPerSec;
            }
            // 本塁打の外野手は、止まっている間ずっと打球の**落ちる先**を向いて見送る（issue #921）。
            // 下の「いま球がある方」だと、頭上を越える前の球＝本塁側を向いてしまい、
            // 柵越えの瞬間にカメラへ顔を向けて立つ絵になる（実測: 着地1秒前に本塁を真っ直ぐ向き、
            // 球が頭上を越えたコマで180°振り向いていた）
            if (postHr) { }
            else if (want < 0 && TryHomeRunWatchYaw(pos, cur.Pos, out pending)) targetYaw = pending;
            // フェンスの跳ね返りを待つ外野手は、捕るまでフェンス側を向く（issue #2395）。下の「もうすぐ投げる」より先に見る
            // ＝捕る前から内野を向かない
            else if (want < 0 && pos == _caromRole && TryCaromWatchYaw(_caromHitAt, _caromHitPoint, _caromCatchAt, cur.Pos, t, out pending)) targetYaw = pending;
            // お見合いで止まった2人は落下点を向く（§4.5-㊺）。下の「いま球がある方」だと、球が高い間は本塁を向いて相手と目が合わない
            else if (want < 0 && TryMixupYaw(pos, t, cur.Pos, out pending)) targetYaw = pending;
            else if (want < 0 && TryPendingThrowYaw(pos, t, out pending)) targetYaw = pending;
            // 停止中、まだ生きている球（飛んでいる／転がっている／保持中）があればその方向を向く。
            // 追いつけず立ち止まった野手が本塁（≈カメラの向き）へフォールバックし、打球を見送るはずの
            // 瞬間にこちらを向いてしまう不自然さの対策（issue fence-camera-zoom-and-outfielder-facing）
            else if (want < 0 && TryFacingLiveBall(t, cur.Pos, out pending)) targetYaw = pending;
            if (LookBackYaw(pos, t, out float lookBack)) st.Yaw = lookBack;   // 真後ろのファウルで振り向く捕手（issue #3675）
            else if (st.Started && StepRunYaw(pos, t, st.Yaw, targetYaw, yawRate * Mathf.Max(0f, dt), out float stepRunYaw)) st.Yaw = stepRunYaw;
            else st.Yaw = st.Started
                ? Mathf.MoveTowardsAngle(st.Yaw, targetYaw, yawRate * Mathf.Max(0f, dt))
                : targetYaw;
            st.Started = true;
            // 検査用の実測（issue #2591）: 鏡映中の足の運びは 世界の向き＋MoveDirDeg×mir（収録は右投げの体で測った値）
            st.GaitValid = want >= 0 && moving;
            st.GaitErrDeg = st.GaitValid
                ? Mathf.Abs(Mathf.DeltaAngle(Mathf.Atan2(vx, vz) * Mathf.Rad2Deg, st.Yaw + wantTable[want].MoveDirDeg * mir))
                : 0f;

            // クリップの差し替え。**位相を保って移る**（0へ戻すと足が跳ぶ）。
            // 発進の一発物からの引き継ぎだけは位相が対応しないのでクロスフェード
            // 本塁打で見送る外野手は、止まった時点で待機を低い構えへ替える（issue #921）。
            // 走りの段が変わらなくても（＝一歩も動かずに見送る）替える必要があるので条件に足す
            bool watchingHr = WatchingHomeRun(pos);
            float handbackFrom = 0f;   // 走りへ返すつなぎで退場する捕球の収録を回す速さ（0＝止める）
            // 球が死んだ後は守備位置ごとの「立って待つ」へ替える（issue #978）。止まっている野手だけ
            // 走りながら投げて流れ終えた野手も、構えへしゃがまず立って待つ（issue #3288）
            var postIdle = postHr || (want < 0 && (RunningThrowSettled(pos, t) || StepThrowSettled(pos, t) || FlyCallStands(pos, t) || MixupStands(pos, t))) ? MixupIdleClip(pos) ?? PostHomeRunIdleClip(pos) : null;
            var idleClip = postIdle
                ?? (watchingHr ? HomeRunWatchIdleClip() ?? IdleClipFor(pos) : IdleClipFor(pos));
            bool keepStride = want < 0 && st.Ladder >= 0 && FlyCallKeepsStride(pos, t);
            if (!keepStride && (want != st.Ladder || wantTable != st.LadderTable
                || ((watchingHr || postIdle != null) && want < 0 && idleClip != null && a.Clip != idleClip)))
            {
                var clip = want < 0 ? idleClip : LoadClip(wantTable[want].Name);
                if (clip != null && clip != a.Clip)
                {
                    float phase = a.Clip != null && a.Clip.length > 0.01f
                        ? Mathf.Repeat(a.Time / a.Clip.length, 1f) : 0f;
                    // 構え→立って待つ。頭出しを守備位置ごとにずらす＝同じ収録でも動きが揃わない（issue #978）
                    if (postIdle != null && clip == postIdle)
                    {
                        CrossfadeActorToClip(a, clip, PostHomeRunIdlePhase(pos) * clip.length, 0f,
                            DuelTuning.PostHrStandFadeSeconds);
                        // ⚠ 投手は対決の「末尾で頭姿勢のまま止まる」を持ったまま来る＝待機が1周したところで
                        //    固まる（実測: 本塁到達のコマで投手だけクリップ内時刻 0.00 に張り付いていた）。
                        //    ここでループに戻す。対決の値は EndFieldPlay の Restore が控えから戻す
                        a.HoldAtEnd = false;
                        a.Holding = false;
                    }
                    // 直立→構えは別の姿勢へ移るので、位相合わせでなく短くクロスフェードする（体が跳ばない）
                    else if (want < 0 && clip != IdleClipFor(pos) && clip.name != a.Clip?.name)
                        CrossfadeActorToClip(a, clip, 0f, 0f, DuelTuning.HomeRunCrouchFadeSeconds);
                    else if ((handoffFromStart && want >= 0) || st.FadeIntoLadder)
                    {
                        // 走りながら掬った外野手を走りへ返すつなぎ（issue #2243 D の続き）: 退場する捕球の収録を止めずに
                        // それまでの倍率で回す＝体が運ばれる間も足が動く（止めると 0.12 秒ぶん足だけ固まって滑る）
                        if (st.FadeIntoLadder && !MovingCatchClipPickOff && want >= 0) handbackFrom = Mathf.Abs(a.Speed);
                        CrossfadeActorToClip(a, clip, 0f, 0f, StartHandoffFadeSeconds, handbackFrom);
                    }
                    else
                        SetActorClip(a, clip, phase * clip.length, 0f);
                    a.IdleClip = clip;   // ループさせる（FinishOneShot がここへ戻る）
                    a.IdleEndAt = 0f;
                }
                st.Ladder = want;
                st.LadderTable = wantTable;
                st.FadeIntoLadder = false;
            }
            // ⚠ Speed は SetActorClip では戻らない。毎コマ入れ直す（差し替えの前後で持ち越さない）
            a.Speed = keepStride ? 0.4f : want < 0 ? 1f : mul;
            // 素手でつかむ野手（issue #3291）: つかむ瞬間に投げる手の側の足、投げる瞬間に反対の足が着くよう、足の回りを少し変える
            bool bareHandRun = _rt.BareHand && pos == _rt.Who && want > 0;
            a.LoopCarry = bareHandRun || _step.Active && pos == _step.Who && want > 0 && t < _step.TBag;   // 走り抜けて塁を踏む間も、走りを継ぎ目なく回す
            if (bareHandRun) a.Speed *= BareHandGaitRate(a, t, mul);
            // 退場側の速さは入場側の倍率との比で持つので、倍率を決めてから合わせ直す
            if (handbackFrom > 0f) SetFadeFromSpeed(a, handbackFrom);

            // 立ち位置の不連続を 0 へ落としながら engine の位置へ置く
            var entry = EntryOffsetAt(st, t);
            PlaceFielder(a, (float)cur.Pos.X + entry.x, (float)cur.Pos.Y + entry.y, st.Yaw);

            // 受け入れの実測。**どちらも絵では読めない**（位置のずれは「野手が立っている」だけ、
            // 向きの飛びは1コマなので静止画に残らない）ので、通しながら最悪値を溜める
            if (dt > 0f)
            {
                var lp = StagePos(a);
                // 体の寄せ（#782）・フェンス際のずらし（#2451）は意図した差なので引いてから比べる。
                // 引いた分の最大値は別の数字（shiftMax）で出す
                var sh = _lastPlaceShift;
                _locoMaxPosErr = Mathf.Max(_locoMaxPosErr,
                    new Vector2(lp.x - (float)cur.Pos.X - sh.x - entry.x, lp.z - (float)cur.Pos.Y - sh.y - entry.y).magnitude);
                _locoMaxShift = Mathf.Max(_locoMaxShift, sh.magnitude);
            }
            if (dt > 0f && hadYaw)
                _locoMaxYawStep = Mathf.Max(_locoMaxYawStep, Mathf.Abs(Mathf.DeltaAngle(prevYaw, st.Yaw)));
            _locoMaxSpeed = Mathf.Max(_locoMaxSpeed, speed);

            _loco[pos] = st;
        }

        /// <summary>
        /// 時刻 t にその野手が走っているレッグの巡航速度[m/s]（台形プロファイルの平坦部）。
        /// レッグの外（止まっている）なら 0。engine の実測（2026-08-16・501レッグ）では
        /// **ほぼ全レッグが 8.3〜8.8 m/s**（距離÷脚力で尺を決めているため距離に依らず全力）。
        /// </summary>
        private float LegCruiseAt(FieldPosition pos, float t)
        {
            IReadOnlyList<PlaybackMove> segs;
            if (_fieldPlay?.Moves == null || !_fieldPlay.Moves.TryGetValue(pos, out segs) || segs == null) return 0f;
            foreach (var m in segs)
            {
                if (t < m.T0 || t > m.T1) continue;
                float dur = (float)(m.T1 - m.T0);
                if (dur < 1e-3f) continue;
                var from = PlaybackEvaluator.FielderAt(_fieldPlay, pos, m.T0).Pos;
                var d = new Vector2((float)(m.To.X - from.X), (float)(m.To.Y - from.Y));
                return d.magnitude / dur * (float)PlaybackEvaluator.PeakSpeedFactor(m.Profile);
            }
            return 0f;
        }

        private static readonly LocoClip[] ShuffleLeftTable = { ShuffleToLeft };
        private static readonly LocoClip[] ShuffleRightTable = { ShuffleToRight };

        private static LocoClip[] TableOf(LocoFacing f)
        {
            switch (f)
            {
                case LocoFacing.LookLeft: return LocoLadderLookLeft;
                case LocoFacing.LookRight: return LocoLadderLookRight;
                case LocoFacing.Back: return LocoLadderBack;
                default: return LocoLadder;
            }
        }

        /// <summary>
        /// 向きの区分を選ぶ。<paramref name="side"/> は進行方向から見た球の方向[度]（正＝左手側）。
        /// 境目は前の区分に <see cref="FacingHysteresisDeg"/> だけ有利にする（境目で毎コマ入れ替わると
        /// 足も向きも跳ぶ）。背走は収録の上限速度（2.33×1.45）を超えたら体を回して「見ながら走る」へ
        /// 落とす＝実物も同じ（速い背走は無い）。真後ろ（±172°超）では左右の選択を据え置く。
        /// </summary>
        private static LocoFacing SelectFacing(LocoFacing prev, float side, float speed)
        {
            float a = Mathf.Abs(side);
            float fwdLimit = FacingForwardDeg + (prev == LocoFacing.Forward ? FacingHysteresisDeg : -FacingHysteresisDeg);
            float backLimit = FacingBackDeg + (prev == LocoFacing.Back ? -FacingHysteresisDeg : FacingHysteresisDeg);
            if (a < fwdLimit) return LocoFacing.Forward;
            bool prevIsLook = prev == LocoFacing.LookLeft || prev == LocoFacing.LookRight;
            if (a > backLimit)
            {
                float backMax = LocoLadderBack[LocoLadderBack.Length - 1].VClip * LocoSpeedMax;
                if (speed <= backMax) return LocoFacing.Back;
                if (a > 172f && prevIsLook) return prev;
                return side > 0f ? LocoFacing.LookLeft : LocoFacing.LookRight;
            }
            if (a > 172f && prevIsLook) return prev;
            return side > 0f ? LocoFacing.LookLeft : LocoFacing.LookRight;
        }

        private float _locoMaxPosErr, _locoMaxYawStep, _locoMaxSpeed, _locoMaxShift;
        /// <summary>直近の <see cref="PlaceFielder"/> が足した体の寄せ＋フェンス際のずらし（stage 座標）。</summary>
        private Vector2 _lastPlaceShift;
        private int _locoMoveFrames, _locoClampFrames;
        private float _locoSlipMax, _locoSlipMin;
        /// <summary>動いているコマの区分別の数（前/左見/右見/背走/シャッフル）。絵に「向き」が出たかの実測。</summary>
        private readonly int[] _facingFrames = new int[5];
        private int _startFired, _startFrames;
        private float _startSlipMax, _startSlipMin;

        /// <summary>
        /// 【撮影ハーネス用】走りの受け入れ実測（プレー開始からの最悪値）。
        ///
        /// <c>posErr</c> は「engine の言う位置」と実際に置いた位置の差から、**意図した体の寄せ（#782）と
        /// フェンス際のずらし（#2451）を引いたもの**＝正常なら 0.000。
        /// 0 でなければ位置を engine 以外の何かが動かしている（＝不変条件#1 違反）。
        /// 引いた寄せ・ずらしの最大は <c>shiftMax</c> として別に出す。
        /// <c>yawStep</c> は1コマの向き変化＝レート制限が効いているかどうか。
        /// <c>vMax</c> は engine が野手に要求する最大の速さ＝段の選び方が妥当かの根拠。
        /// **どれも絵からは読めない**（立っている人と、1コマだけ飛んだ向き）。
        /// </summary>
        public string FielderRunDiagForCapture() => string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "posErrMax={0:F3}m\tshiftMax={16:F3}m\tyawStepMax={1:F1}deg\tvMax={2:F2}m/s\tslip={3:F2}〜{4:F2}\t目立つ={5}/{6}コマ"
            + "\t向き 前{7}/左見{8}/右見{9}/背走{10}/横{11}コマ\t発進={12}本 {13}コマ slip={14:F2}〜{15:F2}",
            _locoMaxPosErr, _locoMaxYawStep, _locoMaxSpeed,
            _locoSlipMin > 1e6f ? 1f : _locoSlipMin, _locoSlipMax, _locoClampFrames, _locoMoveFrames,
            _facingFrames[0], _facingFrames[1], _facingFrames[2], _facingFrames[3], _facingFrames[4],
            _startFired, _startFrames,
            _startSlipMin > 1e6f ? 1f : _startSlipMin, _startSlipMax, _locoMaxShift);

        // ---- 発進（構え→走り出し。issue wire-defender-locomotion-motions） ----------------------
        //
        // 捕球と同じ**絶対時刻の予定表**（design-18 §4.5-⑩「特定のコマでだけ起きる副作用をポーズ更新に
        // 書かない」）。engine の移動レッグ（PlaybackMove）の頭で「止まっていた野手」にだけ流す。
        // 途中の時刻から再生を始めても同じ絵になる。

        private struct FieldStartEvent
        {
            public FieldPosition Pos;
            public float TStart;      // レッグの頭（プレーの時計）
            public int Clip;          // StartClips の添字
            public float Mul;         // 再生倍率
            public float Until;       // 走りの段へ渡す時刻（プレーの時計）
            public LocoFacing Facing;
            public bool Fired;
        }

        private readonly List<FieldStartEvent> _startEvents = new();

        /// <summary>
        /// 発進の一発物を見せる最長[s]。これを過ぎたら位相に関わらず走りの段へ渡す（クロスフェード）。
        /// 12fps で 3コマ＝構えを解いて押し出すところまで。長くすると足の遅れ（滑り）が目に付く。
        /// </summary>
        private const float StartMaxSeconds = 0.25f;
        /// <summary>予定の時刻からこれ以上遅れて来たら流さない（途中から見始めた場合）[s]。</summary>
        private const float StartLateToleranceSeconds = 0.25f;
        /// <summary>この間隔以上止まっていたレッグの頭だけを「発進」とみなす[s]。</summary>
        private const float StartRestGapSeconds = 0.15f;
        /// <summary>これより短いレッグでは発進を流さない[m]。</summary>
        private const float StartMinLegM = 1.5f;

        private void BuildFieldStartPlan(PlaybackPlay play, float t0)
        {
            _startEvents.Clear();
            if (play?.Moves == null) return;
            foreach (var pos in AllFieldPositions)
            {
                IReadOnlyList<PlaybackMove> segs;
                if (!play.Moves.TryGetValue(pos, out segs) || segs == null) continue;
                double prevEnd = double.NegativeInfinity;
                foreach (var m in segs)
                {
                    bool fromRest = m.T0 - prevEnd >= StartRestGapSeconds;
                    prevEnd = m.T1;
                    if (!fromRest || m.T0 < t0) continue;
                    float dur = (float)(m.T1 - m.T0);
                    if (dur < StartMinLegSeconds) continue;
                    var from = PlaybackEvaluator.FielderAt(play, pos, m.T0).Pos;
                    var d = new Vector2((float)(m.To.X - from.X), (float)(m.To.Y - from.Y));
                    if (d.magnitude < StartMinLegM) continue;
                    // 巡航速度＝台形プロファイルの平坦部（平均 ÷ (1−肩)）
                    float cruise = d.magnitude / dur * (float)PlaybackEvaluator.PeakSpeedFactor(m.Profile);

                    // 向きは球の方向で決める（走りの段と同じ材料・同じ規約）
                    var facing = LocoFacing.Forward;
                    float mirStart = MirrorSign(FielderActor(pos));   // 左投げは収録の左右が裏返る（issue #2591）
                    var ball = LookTargetOf(play, pos, m.T0 + 0.1);
                    if (ball.HasValue)
                    {
                        var toBall = new Vector2((float)(ball.Value.X - from.X), (float)(ball.Value.Y - from.Y));
                        if (toBall.magnitude >= FacingMinBallDistM)
                            facing = SelectFacing(LocoFacing.Forward, Vector2.SignedAngle(d, toBall) * mirStart, cruise);
                    }
                    int clip = -1;
                    switch (facing)
                    {
                        case LocoFacing.Forward: clip = cruise >= 2.0f ? 1 : 0; break;
                        case LocoFacing.LookLeft: clip = 2; break;
                        case LocoFacing.LookRight: clip = 3; break;
                        case LocoFacing.Back: clip = 4; break;
                    }
                    if (clip < 0) continue;
                    var sc = StartClips[clip];
                    if (cruise > sc.EndSpeed * LocoSpeedMax) continue;   // 倍率を上げても足が追いつかない＝滑る
                    float mul = Mathf.Clamp(cruise / sc.EndSpeed, LocoSpeedMin, LocoSpeedMax);
                    float until = (float)m.T0 + Mathf.Min(StartMaxSeconds, sc.Length / mul);
                    _startEvents.Add(new FieldStartEvent
                    {
                        Pos = pos, TStart = (float)m.T0, Clip = clip, Mul = mul, Until = until, Facing = facing,
                    });
                }
            }
        }

        /// <summary>予定の時刻が来た発進を流す。捕球中・遅刻・すでに走っている野手には流さない。</summary>
        private void FireDueStarts(float t)
        {
            for (int i = 0; i < _startEvents.Count; i++)
            {
                var e = _startEvents[i];
                if (e.Fired || t < e.TStart) continue;
                e.Fired = true;
                _startEvents[i] = e;
                if (t > e.TStart + StartLateToleranceSeconds) continue;
                var a = FielderActor(e.Pos);
                FielderMotion st;
                if (a == null || a.Go == null || !_loco.TryGetValue(e.Pos, out st)) continue;
                if (t < st.CatchUntil || st.Ladder != -1) continue;   // 捕っている／もう走っている
                var clip = LoadClip(StartClips[e.Clip].Name);
                if (clip == null) continue;
                // 構えの待機から発進へ。内野は構え→構えなので実質そのまま、外野（立ち待機）は短く繋ぐ
                CrossfadeActorToClip(a, clip, (t - e.TStart) * e.Mul, 0f, StartHandoffFadeSeconds);
                a.Speed = e.Mul;
                a.IdleClip = IdleClipFor(e.Pos);   // 万一末尾まで行ったら待機へ（走りの段が先に奪うのが正）
                a.IdleEndAt = 0f;
                st.StartClip = e.Clip;
                st.StartUntil = e.Until;
                st.Facing = e.Facing;
                st.Ladder = int.MinValue;          // 走りの段の管理から外す（渡すときに差し替えさせる）
                st.LadderTable = null;
                _loco[e.Pos] = st;
                _startFired++;
            }
        }

        /// <summary>
        /// 【撮影ハーネス用】野手1人のいまのクリップ名（接頭辞なし）・再生倍率・立ち位置・向き。
        /// 走りの向きの配線（issue wire-defender-locomotion-motions）の受け入れで
        /// 「どの収録が・どの場面で出たか」を機械的に拾うため。
        /// </summary>
        public bool FielderClipForCapture(FieldPosition pos, out string clip, out float speedMul,
            out Vector2 xz, out float yawDeg)
        {
            clip = null; speedMul = 1f; xz = Vector2.zero; yawDeg = 0f;
            var a = FielderActor(pos);
            if (a == null || a.Go == null) return false;
            clip = a.Clip != null ? a.Clip.name.Replace("AA_Baseball_Defender_Movement_", "").Replace("AA_Baseball_", "") : "";
            speedMul = a.Speed;
            var lp = StagePos(a);
            xz = new Vector2(lp.x, lp.z);
            yawDeg = StageYaw(a);
            return true;
        }

        /// <summary>【撮影ハーネス用】発進の予定表（どの野手が・いつ・どの収録を・何倍で）。</summary>
        public string FieldStartPlanForCapture()
        {
            var sb = new StringBuilder();
            foreach (var e in _startEvents)
                sb.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}\tt={1:F2}\t{2}\tx{3:F2}\tuntil={4:F2}\t{5}\n",
                    e.Pos, e.TStart, StartClips[e.Clip].Name.Replace("AA_Baseball_Defender_Movement_", ""),
                    e.Mul, e.Until, e.Facing);
            return sb.ToString();
        }

        // ---- 捕る（F5） ---------------------------------------------------------
        //
        // 捕手で動いている三点セット（アンカー表＋開始の逆算＋短時間IK）をそのまま野手へ広げる。
        // 新しい発明はしない。違うのは**選択の軸**だけで、捕手はコース（着弾点）、野手は
        // 球の高さと近づき方で選ぶ。

        /// <summary>
        /// 近づき方。クリップの収録がこの6通りに分かれている。
        /// <see cref="Moving"/> は近づき方の判定（<see cref="ApproachAt"/>）からは出ない＝動いたまま捕るゴロの
        /// 収録の選び直し（<see cref="SelectMovingCatch"/>）だけが使う（issue #2243）。
        /// </summary>
        private enum CatchApproach { Still, Forward, Back, Left, Right, Moving, UnderFly, Relay }

        /// <summary>
        /// 野手の捕球クリップ1本ぶんのアンカー（実測 2026-08-01・0.02s刻み・
        /// <c>DuelMotionSpike.RunFielderCatchProbe</c>／<c>out/duel-stage/fieldcatch.tsv</c>）。
        ///
        /// <see cref="Moment"/> は「構えからグラブが最も動いた瞬間」＝運び終わり／伸び切り。
        /// ⚠ **腰→グラブの距離では測れない**。腕を下ろした構えも前へ伸ばした捕球姿勢も同じ 0.56m で、
        /// 方向が変わるだけで距離が変わらない（初回の実測で <c>Catching_TypeF</c> を
        /// 「最初から伸び切っている」と誤判定した）。構えからの**移動量**で採る。
        ///
        /// <see cref="GloveY"/> は捕球の瞬間のグラブの**足元からの高さ**[m]。立ち位置にも yaw にも
        /// 依らないので、球の高さと直接突き合わせられる＝選択の主軸になる。
        /// </summary>
        private readonly struct FieldCatchAnchor
        {
            public readonly string Clip;
            public readonly float Moment;
            public readonly float GloveY;
            /// <summary>
            /// 捕球の瞬間のグラブの**水平位置**（**アクターのローカル**・右/前[m]）。
            /// 体をどちらへ向ければグラブが球の来る方を向くかを出すのに使う。
            ///
            /// ⚠ 軸は肩の線から作る解剖学的な前後左右**ではなく**、立ち位置と yaw を与える
            /// アクターのローカル座標で採る。収録は捕球までに体を回しており、解剖学的な軸で採った表で
            /// yaw を決めると回した角度ぶんグラブが球からずれる（2026-08-01 実測: 残差 0.026m → 0.165m）。
            /// **絵ではカメラの狙い外しと区別できない**ので実測でしか気づけない。
            /// </summary>
            public readonly float GloveX, GloveZ;
            public readonly CatchApproach Approach;

            /// <summary>
            /// 捕球後、<see cref="Moment"/> からどれだけ先まで再生してから打ち切るか[s]。
            /// 負なら打ち切らずクリップの自然な末尾まで再生する（既定・従来どおり）。
            ///
            /// <see cref="Moment"/> は <c>TStart = TCatch − Moment</c>（下の予定表 <c>FireDueCatches</c>）
            /// で球の実到達時刻に同期させてある＝クリップのローカル時刻が Moment に達した瞬間が
            /// 「捕った形」そのもの。一塁手・三塁手の受け（購入収録）はここから先、ランナーへ
            /// タッチしにいくような芝居へ続く（issue #448②）。<c>CatchHoldSeconds</c> の据え置きが
            /// 見せたいのは「捕った形」であって芝居の続きではないので、この2本だけ Moment＝0秒
            /// （追加の猶予なし）で打ち切る（design-18 §4.5-⑬⑭。打ち切りには必ず据え置きを添える＝
            /// <c>FireDueCatches</c> が続けて張る <c>CatchHoldSeconds</c> がそれ）。
            /// </summary>
            public readonly float PostCatchFollowSeconds;

            /// <summary>
            /// 体の上下が**ルートモーションに入っている**収録か（横っ飛び・スライディング）。
            ///
            /// 野手は <c>rootMotion:false</c> ＋ <see cref="GroundFix"/>（足を地面へ吸わせる）で置いており、
            /// 立っている収録ではそれで正しい。だが飛び込みは**足が上がって胴が下**になるので、
            /// 足で吸わせると胴が地面へめり込む（実測 2026-08-14: 伸び切りのコマで足は根から 1.083m、
            /// 体の最下点は 0.688m ＝ 足を地面へ置くと最下点が **−0.40m**）。
            /// この収録の間だけ <c>applyRootMotion</c> を入れて上下をクリップに持たせ、
            /// <see cref="GroundFix"/> を止める（横位置と向きは従来どおり engine が毎コマ置く）。
            /// このとき <see cref="GloveY"/> は「足元から」ではなく<b>地面から</b>の高さになる。
            /// </summary>
            public readonly bool RootDrivenY;

            /// <summary>
            /// **届かなかったとき**に収録を打ち切るクリップ内時刻[s]（issue #1075 追記3）。負＝打ち切らない。
            ///
            /// <para>捕球の収録は、捕る瞬間の後に「グラブを胸へ引き寄せて押さえ込む」「向き直って構える」まで
            /// 入っている。届かなかった芝居（<see cref="FieldCatchKind.DiveMiss"/>）は球をグラブへ吸わせないだけで
            /// 体は同じ尺を流していたので、球が後ろへ転がっているのに本人は「捕った」形で立っていた。
            /// 瞬間の定義はクリップごとに違う（design-18 §4.5-③）ので、一律の秒でなく収録ごとの実測値で持つ。</para>
            /// </summary>
            public readonly float MissEndSeconds;

            public FieldCatchAnchor(string clip, float moment, float gloveY,
                float gloveX, float gloveZ, CatchApproach approach, float postCatchFollowSeconds = -1f,
                bool rootDrivenY = false, float missEndSeconds = -1f)
            {
                Clip = clip; Moment = moment; GloveY = gloveY;
                GloveX = gloveX; GloveZ = gloveZ; Approach = approach;
                PostCatchFollowSeconds = postCatchFollowSeconds;
                RootDrivenY = rootDrivenY;
                MissEndSeconds = missEndSeconds;
            }
        }

        /// <summary>
        /// 捕球クリップ表。<c>gy</c> の実測がそのまま高さの帯になっている
        /// （低め 0.20〜0.30 ／ 胸 1.07〜1.26 ／ 頭上 1.50〜1.74）。
        /// </summary>
        private static readonly FieldCatchAnchor[] FieldCatchAnchors =
        {
            // その場で捕る（低め→頭上まで帯を埋める。捕手と同じで**高さの主軸**はここ）
            new("AA_Baseball_Defender_Catching_TypeF", 0.64f, 0.227f, -0.095f, 0.189f, CatchApproach.Still),
            new("AA_Baseball_Defender_1st_baseman_Catching", 0.40f, 1.070f, -0.108f, 0.690f, CatchApproach.Still, postCatchFollowSeconds: 0f),
            new("AA_Baseball_Defender_3rd_baseman_Catching", 0.46f, 1.088f, -0.631f, 0.307f, CatchApproach.Still, postCatchFollowSeconds: 0f),
            new("AA_Baseball_Defender_Catching_TypeR", 0.42f, 1.235f, -0.009f, 0.700f, CatchApproach.Still),
            new("AA_Baseball_Defender_Catching_TypeL", 0.48f, 1.262f, -0.609f, 0.380f, CatchApproach.Still),
            new("AA_Baseball_Defender_Catching_Jumping_Catch", 1.08f, 1.665f, -0.058f, 0.185f, CatchApproach.Still),
            new("AA_Baseball_Defender_Catching_TypeU", 0.98f, 1.753f, -0.191f, 0.033f, CatchApproach.Still),
            // 前へ走り込む
            new("AA_Baseball_Defender_Movement_Run_To_Catching_Type02", 0.76f, 0.253f, -0.018f, 0.101f, CatchApproach.Forward),
            new("AA_Baseball_Defender_Movement_Run_To_Catching_Type01", 0.72f, 1.548f, -0.194f, 0.093f, CatchApproach.Forward),
            // 後ろへ下がる（低い球で下がる収録は無いので1本）
            new("AA_Baseball_Defender_Movement_Run_Back_To_Catching", 1.00f, 1.479f, -0.076f, 0.276f, CatchApproach.Back),
            // 左右
            new("AA_Baseball_Defender_Movement_Shuffle_L_Catching", 0.34f, 0.249f, -0.373f, 0.155f, CatchApproach.Left),
            new("AA_Baseball_Defender_Movement_Run_L90_To_Catching_Type01", 0.70f, 1.594f, -0.195f, 0.211f, CatchApproach.Left),
            new("AA_Baseball_Defender_Movement_Shuffle_R_Catching", 0.84f, 0.194f, -0.440f, 0.144f, CatchApproach.Right),
            new("AA_Baseball_Defender_Movement_Run_R90_To_Catching_Type01", 0.84f, 1.483f, -0.360f, 0.253f, CatchApproach.Right),
            // 走りながら低く捕る（動いたまま捕るゴロの選び直し専用・issue #2243。実測 2026-12-11 out/duel-stage/moving-catch.tsv）。
            // どちらも捕る瞬間まで根が 2.4〜3m/s で進む（前へ走り込む Type02 は 1.4m/s）。近づき方の判定からは選ばれない
            new("AA_Baseball_Defender_Movement_Run_L90_To_Catching_Type02", 0.36f, 0.298f, -0.391f, 0.201f, CatchApproach.Moving),
            new("AA_Baseball_Defender_Movement_Run_R90_To_Catching_Type02", 0.72f, 0.288f, -0.246f, 0.318f, CatchApproach.Moving),
            // 落下点で待ち、上から降ってくるフライを頭の上で両手で捕る（DuelStageRig.UnderFly.cs）。近づき方の判定からは選ばれない
            new(UnderFlyClip, UnderFlyMoment, 1.600f, -0.140f, 0.062f, CatchApproach.UnderFly),
            // 中継の半身（DuelStageRig.RelayCatch.cs）。投げる収録の出だし＝両手を胸の前で合わせた形。近づき方の判定からは選ばれない
            new(RelayClip, RelayMoment, 1.200f, 0.030f, 0.380f, CatchApproach.Relay, postCatchFollowSeconds: 0f),
        };

        /// <summary>
        /// 飛び込み系の捕球（issue wire-unused-defender-motions）。**捕球余裕が小さいときだけ**選ばれ、
        /// 高さの主軸（<see cref="FieldCatchAnchors"/>）とは別表にしてある。
        ///
        /// <para>engine は空中捕球の余裕（<c>CatchTimeBudget − 到達所要</c>）を持っており、
        /// 小さい正＝ぎりぎり届く／小さい負＝あと一歩届かない。**絵ではこの区別が付かない**
        /// （届かなかったのか、余裕で前に落ちたのか）のが元の症状で、これがそのまま発火条件になる。</para>
        ///
        /// <para>アンカーは実測（2026-08-14・<c>DuelMotionSpike.RunFielderCatchProbe</c>／
        /// <c>out/duel-stage/fieldcatch.tsv</c> ＋ 波形 <c>fieldcatch-detail.tsv</c>）。
        /// ⚠ **集計の <c>tDisp</c> をそのまま使えない収録がある**（design-18 §4.5-③）:
        /// スライディングは「構えからグラブが最も動いた瞬間」が走り出しの腕振り（0.24s）に立ち、
        /// 実際に体を投げ出して捕るのは 0.88s。波形（根の沈み <c>rootY</c> が底を打つ区間）で採った。</para>
        /// </summary>
        private static readonly FieldCatchAnchor[] FieldDiveAnchors =
        {
            // 背走ジャンピング。1.36s（跳躍の頂点。足が上がるだけで胴は下がらない＝接地は従来どおり足で解ける）
            // 届かなかったときは 1.70s（両足が着いた瞬間）で打ち切る（issue #1075 追記3）。実測（2026-11-17・
            // 足の対地高 1/60s 刻み）: 左足の接地 1.58s／右足 1.73s／腰の沈み切り 1.75s。グラブは 1.33s の
            // 頂点（2.06m）から下がり、1.67〜2.00s で胸へ引き寄せて押さえ込み、2.17s〜 向き直って構える
            new("AA_Baseball_Defender_Movement_Run_Back_To_Jumping_Catch", 1.36f, 1.581f, -0.230f, 0.262f,
                CatchApproach.Back, missEndSeconds: 1.70f),
            // ── ここから下は「届かない」芝居（DiveMiss）専用（issue #1084）。捕れた側（Dive）では選ばない ──
            // 前へ走り込む: 低く伸ばして捕る収録（落ちてくる球が足元のグラブの先へ落ちる）
            new("AA_Baseball_Defender_Movement_Run_To_Catching_Type02", 0.76f, 0.253f, -0.018f, 0.101f,
                CatchApproach.Forward, missEndSeconds: 0.90f),
            // 横（右中間・左中間）: 球の方を見ながら走って伸ばす収録。**R90 が左を見る収録**（design-18 §4.5-㉓ の
            // 実測）なので、球が左手側なら R90。走りの段（LocoLadder の左見・右見）と同じ割り当て（issue #2966。
            // 旧は逆で、右投げの顔が球から約75°それていた。実試合60試合の実測 75°→23°）
            new("AA_Baseball_Defender_Movement_Run_R90_To_Catching_Type01", 0.84f, 1.483f, -0.360f, 0.253f,
                CatchApproach.Left, missEndSeconds: 0.98f),
            new("AA_Baseball_Defender_Movement_Run_L90_To_Catching_Type01", 0.70f, 1.594f, -0.195f, 0.211f,
                CatchApproach.Right, missEndSeconds: 0.84f),
            // その場（フェンス際で待つ形）: 跳んで伸ばす収録
            new("AA_Baseball_Defender_Catching_Jumping_Catch", 1.08f, 1.665f, -0.058f, 0.185f,
                CatchApproach.Still, missEndSeconds: 1.30f),
            // 【廃止 issue #674】横っ飛び（Sprint_Diving_Catch 0.80s）とスライディング（Sprint_Sliding_Catch 0.88s）。
            // どちらも体が空中で横に伸びて地面から浮いたように見え、捕ったあとは体を丸めて転がって立ち上がる
            // ＝外野手の飛びつきが不恰好（オーナー指摘）。収録は購入モーションで中身は直せないので出さない。
            // 実測の表は design-18 §4.5。復活させるなら、この表へ戻し SelectFieldDive / DiveMiss の分岐を足す。
        };

        private const int DiveAnchorBackJump = 0;
        private const int MissAnchorForward = 1, MissAnchorLeft = 2, MissAnchorRight = 3, MissAnchorStill = 4;

        /// <summary>「届かない」芝居の収録を近づき方で選ぶ純関数（issue #1084。乱数を引かない）。
        /// 飛び込み（横っ飛び・スライディング）は使わない（#674 の廃止を維持・オーナー決定 2026-11-17）。</summary>
        private static int SelectFieldMiss(CatchApproach approach) => approach switch
        {
            CatchApproach.Back => DiveAnchorBackJump,
            CatchApproach.Forward => MissAnchorForward,
            CatchApproach.Left => MissAnchorLeft,
            CatchApproach.Right => MissAnchorRight,
            _ => MissAnchorStill,
        };

        /// <summary>飛球の着地の直後に、球が弾む区間（engine の MissedFlyShortHop・issue #1084）が続くか。</summary>
        private static bool FollowedByShortHop(PlaybackPlay play, PlaybackBallSegment flight)
        {
            foreach (var s in play.Ball)
                if (s is EndpointBallSegment b && b.Kind == BallSegmentKind.Bounce && Mathf.Abs((float)(b.T0 - flight.T1)) < 1e-3f)
                    return true;
            return false;
        }

        /// <summary>悪送球の捕り損ね（issue #812）に流す収録: 頭上を抜ける＝ジャンプ捕球／脇を抜ける＝一塁手の伸び。
        /// <see cref="FieldCatchAnchors"/> の添字。</summary>
        private const int MissAnchorJump = 5;
        private const int MissAnchorStretch = 1;

        /// <summary>
        /// 飛び込み（いまは背走ジャンピングだけ。横っ飛び・スライディングは #674 で廃止）を出す捕球余裕[s]（監督決定 2026-08-13）。
        ///
        /// <para>母集団の実測（40試合・空中捕球1341件。<c>CatchMarginDisplayTests</c> に表がある）:
        /// 0.20 秒なら捕球の 9.6%／落球の 16.7% が該当＝**10打席に1回強**。0.50 秒まで開けると
        /// 4本に1本が飛び込みで安っぽく、0.10 秒まで絞ると 4.6% で死に演出になる。</para>
        /// </summary>
        public const float DiveMarginSeconds = 0.20f;

        /// <summary>
        /// 「届かない」芝居（<see cref="FieldCatchKind.DiveMiss"/>）を出す、捕球余裕の負側の幅[s]（issue #1075 追記2）。
        /// 捕れた側の <see cref="DiveMarginSeconds"/> と別に持つ＝落球は engine の絵（落下点への到着＝着地＋遅れ）が
        /// 遅れぶんだけ着地の後になったので、遅れが大きくても「あと一歩届かない」に見える。
        /// </summary>
        public const float MissMarginSeconds = 0.50f;

        /// <summary>届かない芝居の持ち主を、着地の瞬間に落下点から何m以内の野手とみなすか。到着が着地より後なので
        /// 捕球（<see cref="CatchOwnerRadiusM"/>）より広く取る。</summary>
        private const float MissOwnerRadiusM = 4.0f;

        /// <summary>
        /// 近づき方を切り替える速さ[m/s]。これ未満は「その場」。
        /// <see cref="FielderIdleSpeedMps"/> と別に持つのは、走りの段の切替と捕球クリップの選択が
        /// **同じ閾値である必要はない**ため（歩き程度で近づくならその場の捕球で足りる）。
        /// </summary>
        private const float CatchApproachSpeedMps = 1.2f;

        // 捕手の <c>CatchSelectionBias</c>（帯の境目でクリップが上下に飛ぶのを止める下駄）に当たるものは
        // ここには要らない。捕手は毎球コースから選び直すが、野手の選択は**再生前に1回だけ**なので
        // 揺れようがない。予定表にした副作用として、この種のチャタリングが構造的に消えている。

        /// <summary>捕った形を見せる据え置き[s]（打ち切りには必ず据え置きを添える＝design-18 §4.5-⑭）。</summary>
        private const float CatchHoldSeconds = 0.35f;
        /// <summary>走りながら掬った収録を流し切った後、最後のコマで送球を待つ上限[s]（issue #1079。送球が来ればそこで替わる）。</summary>
        private const float RunThroughEndHoldSeconds = 0.6f;

        /// <summary>
        /// 走りながら掬った外野手（issue #1079）を、捕った何秒後に走りの段へ返すか（issue #2243 D）。engine は捕球の後も
        /// 勢いのまま数歩（最大 0.35 秒・2m）運ぶ。旧は捕球の収録（掬って踏み出す・根の速さ 1.24m/s）を流したまま
        /// 体だけが 7m/s から減速して運ばれ、捕った球が体と一緒に約1m横へ引きずられて見えた。掬い終わりで走りへ戻し、
        /// 運ぶ間は足で走って運ぶ（球はグラブのまま）。
        /// </summary>
        private const float RunThroughHandbackSeconds = 0.10f;

#if UNITY_EDITOR
        private static bool RunThroughHandbackOff => DuelTuning.RunThroughHandbackOffForCapture;
#else
        private static bool RunThroughHandbackOff => false;
#endif

        /// <summary>
        /// 飛び込み・お手玉の後、収録の尻尾（着地〜起き上がり）を見せる上限[s]。
        /// 収録の実尺は 1.6〜2.0 秒だが、engine の回収時刻はこちらの都合を待たない＝
        /// 上限で頭打ちにして、走りの段へ戻す（起き上がりの途中でも engine の予定が優先）。
        /// </summary>
        private const float DiveTailMaxSeconds = 1.6f;

        /// <summary>その収録の「捕る瞬間より後」の尺[s]（上限つき）。窓の長さと譲る範囲の**単一ソース**。</summary>
        private static float DiveTailSeconds(FieldCatchAnchor anchor)
        {
            var clip = LoadClip(anchor.Clip);
            return clip == null ? 0f : Mathf.Min(DiveTailMaxSeconds, clip.length - anchor.Moment);
        }

        /// <summary>
        /// 届かなかった収録を打ち切った後の据え置き[s]（issue #1075 追記3）。打ち切りには必ず据え置きを添える
        /// （design-18 §4.5-⑬⑭。無いと打ち切った瞬間に待機へ戻る）。据え置きが済むと走りの段へ戻り、
        /// 落ちた球を拾いに向かう（engine の回収レッグ）。
        /// </summary>
        private const float MissHoldSeconds = 0.15f;

        /// <summary>フェンスの前で跳んで届かなかった芝居（issue #3651）を、球が抜けた何秒後に切り上げるか・据え置く秒。
        /// 跳ね返りをすぐ拾って投げるので、ふつうの届かない芝居（着地してから据え置く）より早く次へ移る。</summary>
        private const float WallLeapCutSeconds = 0.06f, WallLeapHoldSeconds = 0.02f, WallLeapOverlapSeconds = 0.15f;
        /// <summary>跳んだ形→拾う形を混ぜる秒。</summary>
        private const float WallLeapFadeSeconds = 0.24f;

        /// <summary>フェンスの前で跳んで拾った野手が、そのまま投げる場面か（issue #3651）。フェンス際では切ってある姿勢のつなぎ
        /// （<c>PoseBlendFenceM</c>）を、ここだけ効かせる＝しゃがんだ姿勢から、投げる向きの構えへ1コマで跳ばない。
        /// 本塁のほうへ起き上がるので、混ざった姿勢の手はフェンスへ向かわない。</summary>
        private bool ThrowsAfterWallLeap(FieldPosition who, float t)
        {
            foreach (var e in _catchEvents)
                if (e.AfterWallLeap && e.Pos == who && t >= e.TCatch - 0.2f && t < e.TCatch + 1.0f) return true;
            return false;
        }

        /// <summary>弾いた球を自分で拾って、そのまま投げる場面か（issue #3641）。足元の球へかがんだ姿勢から投げる構えへ起き上がるので、つなぎを長めにする。</summary>
        private bool ThrowsAfterPickup(FieldPosition who, float t)
        {
            foreach (var e in _catchEvents)
            {
                if (e.Pos != who || e.Kind != FieldCatchKind.Catch || t < e.TCatch - 0.05f || t > e.TCatch + 1.0f) continue;
                foreach (var f in _catchEvents)
                    if (f.Pos == who && f.Kind is FieldCatchKind.Fumble or FieldCatchKind.Drop && f.TCatch < e.TCatch && f.TCatch > e.TCatch - 2f) return true;
            }
            return false;
        }

        /// <summary>届かなかった芝居を収録の途中で打ち切るか（その収録に打ち切り時刻があるか）。</summary>
        private static bool CutsOnMiss(FieldCatchKind kind, FieldCatchAnchor anchor)
            => kind == FieldCatchKind.DiveMiss && anchor.MissEndSeconds > anchor.Moment;

        /// <summary>
        /// トンネル（issue #2285）に流す収録＝その場で低く捕る（<c>Catching_TypeF</c>・グラブ 0.23m）。
        /// 球が通る瞬間にグラブが一番低い＝球がグラブの下を抜ける形。
        /// </summary>
        private const int TunnelAnchor = 0;

        /// <summary>トンネルで、捕る瞬間の形（グラブが一番低い）を収録のどこまで流して止めるか[s]（捕る瞬間より後）。
        /// TypeF は捕った後に球を胸へ収めて起き上がる＝そこまで流すと「捕った」形になる。</summary>
        private const float TunnelClipPastMomentSeconds = 0.10f;

        /// <summary>トンネルで抜かれた後、低い形のまま据え置く秒[s]（捕る瞬間から）。engine は球が通った
        /// <c>TunnelTurnSeconds</c>（0.3秒）後に振り返って追い始めるので、それに合わせて走りの段へ返す。</summary>
        private const float TunnelHoldAfterSeconds = 0.30f;

        /// <summary>トンネルで、収録を始めるのを構えに着いた時刻の何秒前まで遅らせるか（走って来る間に低い形へ沈み込まない）。</summary>
        private const float TunnelClipLeadBeforeArriveSeconds = 0.15f;

        /// <summary>
        /// 捕球の予定が走りの段を止めておく尺[s]（捕る瞬間より後）。窓の長さと、同じ野手の次の予定に
        /// クリップを譲らせる範囲の**単一ソース**。
        /// </summary>
        private static float CatchTailSeconds(FieldCatchKind kind, FieldCatchAnchor anchor)
        {
            if (kind is FieldCatchKind.Catch or FieldCatchKind.Drop) return CatchHoldSeconds;
            if (kind == FieldCatchKind.Tunnel) return TunnelHoldAfterSeconds;
            if (CutsOnMiss(kind, anchor)) return anchor.MissEndSeconds - anchor.Moment + MissHoldSeconds;
            return DiveTailSeconds(anchor);
        }

        /// <summary>
        /// 捕球点を収録のグラブ位置より何割ぶん内側へ置くか（腕に残す余裕）。
        ///
        /// 収録のグラブ位置は**その姿勢での**伸び切りなので、そこを狙点にすると腕に余裕が無い。
        /// ポーズは12fpsなので実際に描かれるコマは狙いの瞬間から最大83ms離れており（グラブは
        /// その間に 0.2〜0.38m 動く）、伸び切った狙点へは**届かないまま**になる
        /// （実測: 余裕なしで残差 0.074〜0.113m）。<c>DuelCatcherPose.ReachGuard</c>=0.98 が
        /// 肘のロック防止に余裕を残しているのと同じ理由で、こちらはコマの位相ぶんを吸収する。
        /// </summary>
        private const float CatchReachSlack = 0.85f;

        /// <summary>
        /// お手玉（弾く）の収録。左右2本（実測 2026-08-14）。<c>Moment</c> は「グラブが球へ届いて
        /// 弾く瞬間」＝グラブが最も下がったコマで、その後の**もう一度掴みにいく芝居**（L=1.10s／R=1.36s）
        /// ではない。<c>tDisp</c>（構えからの移動量の最大）はその後者に立つので使えない。
        /// どちらも根は動かない（<c>rootY</c>≈0）＝接地は従来どおり足で解ける。
        /// </summary>
        private static readonly FieldCatchAnchor[] FieldFumbleAnchors =
        {
            new("AA_Baseball_Defender_Movement_Fumble_L", 0.34f, 0.490f, -0.636f, 0.306f, CatchApproach.Left),
            new("AA_Baseball_Defender_Movement_Fumble_R", 0.84f, 0.304f, -0.415f, 0.279f, CatchApproach.Right),
        };

        /// <summary>
        /// このプレーの「捕ってから投げるまで」の見せ方（表示専用・2026-11-03 監督報告「サードが怠慢に見える」）。
        /// engine のもたつき（内野安打率の校正項）が長い打席だけ、握り直し／お手玉の芝居を付ける。
        /// </summary>
        private HandleBobble _bobble = HandleBobble.NoneValue;


        /// <summary>握り直しで球がグラブから浮く高さ[m]・浮き始め（捕球から）[s]・浮いている秒数。</summary>
        private const float JuggleHeightM = 0.35f;
        private const float JuggleStartAfterCatchS = 0.30f;
        private const float JuggleAirS = 0.40f;

        /// <summary>お手玉でグラブから跳ねた球が地面へ落ちるまで[s]・跳ねる高さ（グラブから）[m]。</summary>
        private const float FumblePopS = 0.35f;
        private const float FumblePopHeightM = 0.25f;

        /// <summary>フライ落球（issue #813）でグラブに当たった球が地面へ落ちるまで[s]・跳ねる高さ[m]。
        /// 胸〜頭上の高さ（1.2〜1.7m）からの自由落下が約0.5秒。</summary>
        private const float DropPopS = 0.55f;
        private const float DropPopHeightM = 0.35f;

        /// <summary>
        /// 捕ってから送球の収録が始まるまでの立ち止まりを埋める（表示専用。2026-11-26 監督報告
        /// 「二塁手が捕ってからぼーっとしてセーフ」）。捕球・投げ始め・送球の到達の時刻は1つも動かさない。
        ///
        /// <para>① <b>捕球の収録を流し切る</b>: ゴロを捕る収録は、捕る瞬間の後に「球を胸へ収めて起き上がる」が
        /// 約1秒入っていて、最後の姿勢が送球の収録の頭と同じ（実測 2026-11-26: 腰 0.73m・両手 1.10m で一致）。
        /// 通常は <see cref="CatchHoldSeconds"/> で打ち切って待機へ戻す（すぐ投げる野手には尻尾が要らない）が、
        /// 長く持つ打席ではこの尻尾がそのまま「捕って→収めて→投げる」のつなぎになる。流し切ったら最後のコマで待つ。</para>
        ///
        /// <para>② <b>それでも余る</b>とき（守備の低い野手の2秒超の保持）だけ、送球の的へ横歩きで寄る
        /// （<see cref="HandleBobblePlanner.ApplyStep(PlaybackPlay,double,double)"/>）。寄り終わりは送球の収録の頭。</para>
        ///
        /// ⚠ <see cref="BuildFieldCatchPlan"/> の後に呼ぶ（その野手がどの収録で捕るかを予定表から引く）。
        /// </summary>
        private PlaybackPlay ApplyStepBeforeThrow(PlaybackPlay play)
        {
            if (!HandleBobblePlanner.TryFindHold(play, out var holder, out var catchAt, out var releaseAt)) return play;
            PlaybackBallSegment throwSeg = null;
            foreach (var seg in play.Ball)
                if (IsThrowSegment(seg) && seg.FromRole == holder && Mathf.Abs((float)(seg.T0 - releaseAt)) < 1e-4f)
                {
                    throwSeg = seg;
                    break;
                }
            if (throwSeg == null) return play;
            var from = throwSeg.At(0.0);
            var to = throwSeg.At(throwSeg.T1 - throwSeg.T0);
            float dist = new Vector2((float)(to.X - from.X), (float)(to.Y - from.Y)).magnitude;
            // 寄ると送球距離が縮む。収録の境目（トスの最長 FieldThrowTossMaxDistM・今は6m。外野は45m）をまたぐと頭の時刻が 0.08s ずれるので、長いほうを採る
            // （寄り終わりが収録の頭より遅れると、投げ始めた体が地面を滑る。早く終わるぶんには一瞬止まるだけ）
            float lead = Mathf.Max(SelectFieldThrow(holder, dist).Release,
                SelectFieldThrow(holder, Mathf.Max(0f, dist - (float)HandleBobblePlanner.StepMaxM)).Release);
            float throwStart = (float)releaseAt - lead;

            // ① 捕球の収録の尻尾。普通の捕球（飛び込み・お手玉・走りながら掬う、は各自の尻尾を持つ）だけ
            float tail = 0f;
            for (int i = 0; i < _catchEvents.Count; i++)
            {
                var e = _catchEvents[i];
                if (e.Pos != holder || Mathf.Abs(e.TCatch - (float)catchAt) > 0.05f) continue;
                if (e.Kind != FieldCatchKind.Catch || e.RunThrough || e.SkipClip || e.UnderFly.On) break;
                var an = AnchorOf(e.Kind, e.Anchor);
                if (an.PostCatchFollowSeconds >= 0f) break;   // 捕った形で打ち切る収録（一塁手・三塁手の受け）
                var clip = LoadClip(an.Clip);
                if (clip != null) tail = Mathf.Max(0f, clip.length - an.Moment);
                break;
            }
            // 投手・捕手が余裕を持って投げるとき（design-18 §4.5-54）は、胸に収めて待たずに、すぐ的へ踏み出す
            bool battery = holder is FieldPosition.Pitcher or FieldPosition.Catcher && _bobble.Kind == HandleBobbleKind.None
                && throwStart - (float)catchAt >= CatchHoldSeconds + (float)HandleBobblePlanner.StepMinSeconds;
            if (!battery && tail > CatchHoldSeconds && throwStart - (float)catchAt > CatchHoldSeconds + HoldFollowMinExtraSeconds)
                _holdFollow = (holder, (float)catchAt, Mathf.Min((float)catchAt + tail, throwStart), throwStart);

            // ② 余りを横歩きで寄る。歩き出すのは尻尾（握り直しならその芝居も）の後
            float settle = Mathf.Max(CatchHoldSeconds, _holdFollow.TailEnd > 0f ? tail : 0f);
            if (_bobble.Kind == HandleBobbleKind.Juggle)
                settle = Mathf.Max(settle, JuggleStartAfterCatchS + JuggleAirS);
            var stepped = HandleBobblePlanner.ApplyStep(play, settle, lead, out var step, out var stepper, battery ? BatteryStepMps : HandleBobblePlanner.StepSpeedMps);
            if (step != null)
            {
                _sideStep = (stepper, (float)step.T0, (float)step.T1);
                // 歩き出したら走りの段へ渡す（尻尾の最後のコマで待つのは歩き出しまで）
                if (_holdFollow.TailEnd > 0f) _holdFollow.Until = (float)step.T0;
            }
            return stepped;
        }

        /// <summary>投手・捕手が送球の的へ踏み出す速さ[m/s]（横歩きの収録が滑らない範囲）。</summary>
        private const double BatteryStepMps = 1.8;

        /// <summary>尻尾を流すのは、通常の据え置きよりこれ以上長く空くときだけ[s]（わずかな差で芝居を替えない）。</summary>
        private const float HoldFollowMinExtraSeconds = 0.15f;

        /// <summary>
        /// 長く持つ内野手の捕球の収録を流し切る予定（<see cref="ApplyStepBeforeThrow"/>。無ければ TailEnd &lt; 0）。
        /// <c>TailEnd</c>＝収録が終わる時刻、<c>Until</c>＝走りの段へ返す時刻（送球の収録の頭か、横歩きの歩き出し）。
        /// </summary>
        private (FieldPosition Fielder, float CatchT, float TailEnd, float Until) _holdFollow
            = (FieldPosition.Pitcher, 0f, -1f, -1f);

        /// <summary>この捕球予定が、収録を流し切る対象か。</summary>
        private bool IsHoldFollow(FieldCatchEvent e)
            => _holdFollow.TailEnd > 0f && e.Pos == _holdFollow.Fielder
               && Mathf.Abs(e.TCatch - _holdFollow.CatchT) < 0.05f && e.Kind == FieldCatchKind.Catch && !e.RunThrough;

        /// <summary>
        /// 送球前のサイドステップの区間（<see cref="ApplyStepBeforeThrow"/> が足した一歩。無ければ T1 &lt; 0）。
        /// この間だけ走りの向きの基準を「球は進行方向の右手側」に固定する＝胸を的の右へ向け、
        /// 左肩を送球の的へ向けたまま横へ寄る（Shuffle_L）。球は手の中なので、球の位置からは向きが決まらない。
        /// 収録も横歩きに固定する（遅いコマで歩きの段へ切り替わると足どりが途中で変わる）。
        /// </summary>
        private (FieldPosition Fielder, float T0, float T1) _sideStep = (FieldPosition.Pitcher, -1f, -1f);

        /// <summary>サイドステップの間、進行方向から見た「球の方向」として使う角度[度]（負＝右手側）。</summary>
        private const float SideStepBallSideDeg = -90f;

        /// <summary>この捕球予定が「もたつきのお手玉」の弾く瞬間か（本物の失策のお手玉は含まない）。</summary>
        private bool IsBobbleFumble(FieldCatchEvent e)
            => _bobble.Kind == HandleBobbleKind.Fumble && e.Kind == FieldCatchKind.Fumble && e.Pos == _bobble.Fielder
               && Mathf.Abs(e.TCatch - (float)_bobble.CatchT) < 0.05f;

        /// <summary>
        /// 飛び込み系を選ぶ**純関数**（乱数なし）。合わなければ −1 ＝従来の高さ×近づき方へ落とす。
        ///
        /// <para>高さの主軸は使わない。<c>CatchHeightFor</c> は種別ごとの定数（滞空は一律 1.40m）で
        /// 飛球の間に差が無く、飛び込むかどうかを決められるのは engine の**捕球余裕**だけだからである。
        /// 落球側（余裕が負）の横っ飛びは #674 で廃止。いまの落球側は <c>SelectFieldMiss</c> が近づき方で選ぶ（#1084）。</para>
        /// </summary>
        private static int SelectFieldDive(float catchMarginSeconds, CatchApproach approach)
        {
            if (Mathf.Abs(catchMarginSeconds) >= DiveMarginSeconds) return -1;
            // 背走だけがジャンピング。前進・横から間に合わせる飛球は通常の捕球へ落とす（横っ飛び・スライディング廃止 #674）
            return approach == CatchApproach.Back ? DiveAnchorBackJump : -1;
        }

        /// <summary>
        /// その野手が時刻 <paramref name="tc"/> に「減速せずに通過する」移動（<see cref="MoveProfile.RunIn"/>）を
        /// 終えるか（issue #1079。engine が走者ありの外野ゴロにだけ付ける）。
        /// </summary>
        private static bool RunsThroughCatch(PlaybackPlay play, FieldPosition who, float tc)
        {
            IReadOnlyList<PlaybackMove> segs;
            if (play?.Moves == null || !play.Moves.TryGetValue(who, out segs) || segs == null) return false;
            foreach (var m in segs)
                if (m.Profile == MoveProfile.RunIn && Mathf.Abs((float)m.T1 - tc) < 0.05f) return true;
            return false;
        }

        /// <summary>
        /// 下がりながら捕る外野フライの収録（issue #3651・オーナー要望 2027-01-02「半身で下がりながら片手で捕球」）。
        /// 球の方を見ながら走って、片手を伸ばして捕る収録を、球が来る側で選ぶ。R90 が左を見る収録（<see cref="FieldDiveAnchors"/> の注記・#2966）。
        /// </summary>
        private int RunningFlyCatchAnchor(PlaybackPlay play, FieldPosition who, float tc, PlaybackBallSegment seg, double tLocal)
            => FieldCatchAnchorIndex(BallOnLeftWhenRunning(play, who, tc - 0.3f, seg, tLocal)
                ? "AA_Baseball_Defender_Movement_Run_R90_To_Catching_Type01"
                : "AA_Baseball_Defender_Movement_Run_L90_To_Catching_Type01");

        /// <summary>走る向きから見て、球が左手側（左投げは裏返る）から来るか。</summary>
        private bool BallOnLeftWhenRunning(PlaybackPlay play, FieldPosition who, float t, PlaybackBallSegment seg, double tEnd)
            => BallAngleWhenRunning(play, who, t, seg, tEnd) * ClipSideSign(who) > 0f;

        /// <summary>走る向きと、球が来る向きの差[度]がこれより小さければ、正面から来る球として捕る。</summary>
        private const float RunningFlyFrontDeg = 62f;

        /// <summary>走る向きから見た、球が来る向き[度]（0＝正面・＋＝左手側）。</summary>
        private static float BallAngleWhenRunning(PlaybackPlay play, FieldPosition who, float t, PlaybackBallSegment seg, double tEnd)
        {
            var pa = PlaybackEvaluator.FielderAt(play, who, t - LocoSampleDt).Pos;
            var pb = PlaybackEvaluator.FielderAt(play, who, t + LocoSampleDt).Pos;
            var end = seg.At(tEnd);
            var back = seg.At(System.Math.Max(0.0, tEnd - 0.1));
            return Vector2.SignedAngle(
                new Vector2((float)(pb.X - pa.X), (float)(pb.Y - pa.Y)), new Vector2((float)(back.X - end.X), (float)(back.Y - end.Y)));
        }

        /// <summary>走りながら掬う外野ゴロの捕球の収録の候補（issue #1079・見比べで選ぶ）。</summary>
        public enum OutfieldRunThroughPick
        {
            /// <summary>現行の選び方のまま（近づき方×高さ＝前進なら Run_To_Catching_Type02）。</summary>
            Current,
            /// <summary>Catching_TypeF（低く構えて前へ踏み込みながら捕り、そのまま前へ出る）。</summary>
            TypeF,
            /// <summary>Run_To_Catching_Type02（走ってきて低く捕る。捕る瞬間はほぼ止まる）。</summary>
            RunToType02,
        }


        private static int OutfieldRunThroughAnchor(int current)
        {
            var pick = OutfieldRunThroughPick.TypeF;
#if UNITY_EDITOR
            pick = DuelTuning.OutfieldRunThroughPickForCapture;
#endif
            string clip = pick == OutfieldRunThroughPick.TypeF ? "AA_Baseball_Defender_Catching_TypeF"
                : pick == OutfieldRunThroughPick.RunToType02 ? "AA_Baseball_Defender_Movement_Run_To_Catching_Type02"
                : null;
            if (clip == null) return current;
            for (int i = 0; i < FieldCatchAnchors.Length; i++)
                if (FieldCatchAnchors[i].Clip == clip) return i;
            return current;
        }

        /// <summary>
        /// 捕球クリップを選ぶ**純関数**（乱数を引かない＝同じプレーは常に同じ絵）。
        /// 主軸は球の高さ、副軸は近づき方。残差はグラブIKが詰めるので、ここは「系統が合っていれば良い」。
        /// </summary>
        private static int SelectFieldCatch(float ballHeightM, CatchApproach approach)
        {
            int best = -1;
            float bestErr = float.MaxValue;
            for (int i = 0; i < FieldCatchAnchors.Length; i++)
            {
                var c = FieldCatchAnchors[i];
                // 近づき方が合わないものは高さが近くても選ばない（合う収録が無ければ後で「その場」へ落とす）
                if (c.Approach != approach) continue;
                float err = Mathf.Abs(c.GloveY - ballHeightM);
                if (err < bestErr) { bestErr = err; best = i; }
            }
            if (best >= 0) return best;

            // その近づき方の収録が無い（＝後ろへ下がる低い球など）。その場の系統から高さで選ぶ
            for (int i = 0; i < FieldCatchAnchors.Length; i++)
            {
                if (FieldCatchAnchors[i].Approach != CatchApproach.Still) continue;
                float err = Mathf.Abs(FieldCatchAnchors[i].GloveY - ballHeightM);
                if (err < bestErr) { bestErr = err; best = i; }
            }
            return best;
        }

        /// <summary>
        /// 捕球の予定。**再生前に全部組む**（毎コマ「いま捕るか」を判定しない）＝
        /// どの時刻から再生を始めても同じ絵になり、12fpsの位相で漏れることもない（design-18 §4.5-⑩）。
        /// </summary>
        private struct FieldCatchEvent
        {
            public FieldPosition Pos;
            public float TCatch;      // 球が着く時刻（プレーの時計）
            public float TStart;      // クリップを始める時刻＝TCatch − Moment（負なら頭を捨てて始める）
            public FieldCatchKind Kind;
            public int Anchor;
            public Vector3 Point;     // 捕球点（**予定時に1回だけ確定**。毎コマ球を追わない）
            /// <summary>
            /// 空中の球を捕る予定か（issue #1336）。立つと <see cref="TCatch"/> は「放物線がグラブの高さを通る時刻」で、
            /// 球は捕球点まで放物線に**差分だけ**足して寄せる（速度は放物線のまま）。
            /// </summary>
            public bool Aerial;
            /// <summary>
            /// 球の寄せを「engine の位置に捕球の瞬間の残り差を重みつきで足す」形にするか（空中の球＋転がりのゴロ・issue #1768）。
            /// 立たない送球は従来どおり捕球点へ補間する。
            /// </summary>
            public bool AdditiveBlend;
            public Vector3 EngineAtCatch;   // AdditiveBlend のとき、TCatch の engine の球位置（stage-local）。捕球点との差が寄せる量
            public float HoldUntil;   // 捕球点に球を留めておく終わり（次のセグメントが始まるまで）
            public float HomeTagSeconds;   // 本塁のタッチの送球で、判定が使ったタッチの秒（0＝本塁のタッチでない・issue #3550）
            public bool OffLine;           // 本塁から横へ離れて捕った＝捕ったら向き直って走って戻り、最後にタッチする（同）
            public float FielderGapM; // 捕球の瞬間の「野手の立ち位置 → 球の終点」の水平距離（実測用）
            public float PulledM;     // 捕球点を engine の終点から**軌跡に沿って**遡らせた量[m]
            public float RewoundS, RewoundM, EndH;
            public string HProf;   // 空中捕球の時刻の付け替え（診断用）: 遡った秒・水平距離[m]・付け替え前の終点の高さ[m]
            public float LineOffM;    // 捕球点が球の線（終点へ来る向き）から**横へ**外れた量[m]（issue #782・実測用）
            /// <summary>
            /// 捕球のために野手の体を寄せる量（ステージ XZ）。球の線の上の捕球点へ、収録のグラブの距離まで
            /// 届かないぶんだけ体の側を動かす（issue #782。球は線から外さない）。0 なら寄せない。
            /// </summary>
            public Vector2 BodyShift;
            /// <summary>落下点で待って頭の上で捕る飛球の予定（DuelStageRig.UnderFly.cs）。</summary>
            public UnderFlyPlan UnderFly;
            /// <summary>一塁手が受ける送球（捕った後の動きを替える）／後ろ足をベースに置いて伸びるか（DuelStageRig.FirstBaseStretch.cs）。</summary>
            public bool Stretch, StretchLock;
            public bool Rolling;      // 転がり（ゴロ）を捕る予定か（実測の仕分け用）
            /// <summary>走りながら掬う外野ゴロ（issue #1079）。捕った形で止めず、収録を最後まで流して勢いのまま前へ出る。</summary>
            public bool RunThrough;
            public float GloveErrM;   // 捕球直前のコマのミット中心→捕球点の距離[m]（実測用。未計測は −1）
            /// <summary>
            /// クリップを流さない（球の扱いだけ行う）。飛び込んだ本人が**そのまま拾う**ときに立つ。
            ///
            /// <para>実測 2026-08-14: 抜けた飛球の回収時刻は落球の <b>0.08 秒後</b>だった
            /// （engine の回収は落下点で決まるので、飛び込んだ足元に落ちればほぼ同時になる）。
            /// そのまま両方流すと、飛び込みが 0.12 秒で走り込み捕球のクリップに奪われ、
            /// **飛び込みが絵に出ない**。回収時刻は判定なので動かせない＝<b>クリップ側を譲る</b>。
            /// 球は予定どおりこの野手のグラブへ入る（倒れたまま掴む絵になる）。</para>
            /// </summary>
            public bool SkipClip;
            /// <summary>素手でつかむ予定か（issue #3291）。収録もグラブの寄せも使わず、走りの段のまま（<see cref="PoseBareHand"/>）。</summary>
            public bool BareHand;
            /// <summary>走りながら捕る外野フライ（脚は走りのまま・DuelStageRig.RunningFly.cs）。</summary>
            public bool RunFly;
            /// <summary>外野手のファンブルで弾く瞬間か（issue #2393）。球はグラブから跳ねて落ち、こぼれた球を追うなら走りの段へ返す。</summary>
            /// <summary>フェンスの前で跳んで届かなかった芝居（issue #3651）。</summary>
            public bool WallLeap;
            /// <summary>跳んだ直後に、跳ね返りを拾う捕球（跳んだ形から混ぜてつなぐ）。</summary>
            public bool AfterWallLeap;
            public bool OutfieldFumble;
            /// <summary>外野手のファンブルで、こぼれた球を追って動き出す時刻。収録の尻尾をここで切る（0＝その場で掴み直す＝切らない）。</summary>
            public float ChaseAt;
            /// <summary>外野手のファンブルで、弾いた球が地面へ落ちるまで[s]（拾い直しがそれより早ければそこまで）。</summary>
            public float PopS;
            /// <summary>クリップの頭を捨てる量[s]（送球の捕球 <see cref="ThrowCatchLeadSeconds"/>・動いたまま捕るゴロ <see cref="MovingCatchLeadSeconds"/>）。</summary>
            public float ClipHead;
            /// <summary>
            /// 動いたまま捕るゴロで、捕球の収録を捕る直前だけ流す予定か（issue #2243）。走りの段からクロスフェードで入り、
            /// グラブを球へ向ける体の回しも一度に跳ばずに捕る1コマ前までに回し切る。
            /// </summary>
            public bool LateClip;
            /// <summary>中継の内野手が半身で受ける予定か（issue #3642）と、受けるときの体の向き[度]。</summary>
            public bool Relay;
            public float RelayYawDeg;
            /// <summary>
            /// 捕球の収録を捕る瞬間まで何倍で流すか（1＝収録のまま。0 は 1 とみなす）。動いたまま捕るゴロ（<see cref="LateClip"/>）で、
            /// 足の運びを体の速さへ寄せるために上げる（issue #2243）。捕る瞬間（Moment）を過ぎたら 1 へ戻す＝捕った後の芝居は収録のまま。
            /// </summary>
            public float ClipRate;
            /// <summary>
            /// 逸れた送球を、逸れに合わせた形（掬う・伸び上がる・横へ寄る）で捕る予定か（issue #979）。
            /// タッチプレーではこの形をタッチの収録が上書きしないよう、タッチの組み立てが読む。
            /// </summary>
            public bool ScatterShown;
            /// <summary>判定が「逸れたぶん遅れる」と言う捕り直しの秒（engine の <c>ScatterRecoverySeconds</c>）。逸れ無しは 0。</summary>
            public float ScatterRecoverySeconds;
            public bool Fired;
        }

        /// <summary>
        /// 予定1件が「どう終わる芝居か」。<b>engine が既に決めた結果</b>の写しで、ここで何かを決めはしない。
        ///
        /// <para><see cref="Catch"/>/<see cref="Dive"/> だけが球をグラブへ吸わせ、グラブIKを当てる。
        /// <see cref="DiveMiss"/>（飛び込んだが届かない）と <see cref="Fumble"/>（弾く）は
        /// **球に触らせない**＝engine の球の位置がそのまま描かれ、届かなかった距離は
        /// 「野手の立ち位置と球の距離」そのものになる（絵のために距離を発明しない）。</para>
        /// </summary>
        /// <summary>Miss＝悪送球が脇・頭上を抜ける（issue #812）。捕球の収録を流すが球には触らない。</summary>
        /// <summary>Drop＝フライ落球（issue #813）。飛球の捕球の収録で捕りにいき、球はグラブに当たって落ちる。</summary>
        /// <summary>Tunnel＝トンネル（issue #2285）。球の線の上で低く構えてゴロの捕球の収録を流すが、球はグラブの下を抜けて
        /// engine の位置のまま転がり続ける。</summary>
        private enum FieldCatchKind { Catch, Dive, DiveMiss, Fumble, Miss, Drop, Tunnel }

        private static FieldCatchAnchor AnchorOf(FieldCatchKind kind, int index) => kind switch
        {
            FieldCatchKind.Dive or FieldCatchKind.DiveMiss => FieldDiveAnchors[index],
            FieldCatchKind.Fumble => FieldFumbleAnchors[index],
            _ => FieldCatchAnchors[index],   // Catch / Miss / Drop
        };

        /// <summary>球をグラブへ吸わせる種別か（＝捕った芝居）。</summary>
        private static bool HoldsBall(FieldCatchKind kind)
            => kind == FieldCatchKind.Catch || kind == FieldCatchKind.Dive;

        private readonly List<FieldCatchEvent> _catchEvents = new();

        /// <summary>タッチの予定1件（issue #489）。捕球と同じ「絶対時刻の予定表」方式。</summary>
        private struct FieldTagEvent
        {
            public FieldPosition Pos;   // タッチする野手（＝その塁で送球を受けた人）
            public float TTag;          // 走者がアウトになる時刻（プレーの時計）
            public float TStart;        // クリップを始める時刻＝TTag − Moment/Rate
            public float Rate;          // 再生倍率（球を持ってからの猶予が足りない時だけ 1 を超える）
            public float Shifted;       // 判定（走者の到達）からタッチの瞬間を後ろへずらした量[s]（実測用。逸れ無しは 0）
            public float Head;          // 収録の頭を捨てる量[s]（逸れを捕る形を見せた後の短い猶予に収める時だけ。issue #979）
            public Vector3 RunnerAt;    // タッチの瞬間の走者の位置（体を向ける先）
            public float TCatch;        // 球を捕った時刻
            public bool HomeOut;        // 本塁のタッチアウト（走者の足がベースに届く手前で触る。HomeOutBack・issue #3550）
            public bool Caught;         // この走者はアウト
            public int Runner;          // 触られる走者（play.Runners の添字）
            public float RunnerT1;      // その走者が本塁へ着く時刻＝アウトの時刻
            /// <summary>タッチの瞬間の「野手の立ち位置 → 走者」の水平距離[m]（実測用）。
            /// 収録のグラブは体から <c>|gh|</c>＝0.446m の所にあるので、これが大きいほど
            /// 「腕は伸びているのに走者に届いていない」絵になる。**絵ではカメラの狙い外しと
            /// 区別できない**ので数で見るしかない（design-18 §3.3 と同じ理由）。</summary>
            public float GapM;
            public bool Fired;
        }

        private readonly List<FieldTagEvent> _tagEvents = new();

        /// <summary>タッチの受け手の探索半径[m]（走者の到達塁 → 送球の捕球点）。</summary>
        private const float TagReceiverRadiusM = 3.0f;

        /// <summary>受け入れの実測: 球を持ってからタッチまでの猶予に対し、収録が要求した倍率の最悪値。</summary>
        private float _tagRateMax;
        private int _tagCount;

        /// <summary>捕球点と実際のグラブの差の最悪値（受け入れの実測）。</summary>
        private float _catchGloveErrMax;
        private float _catchWristErrMax, _catchMittErrMax;
        private int _catchCount;

        /// <summary>
        /// 捕球後・保持中（IKの重みが落ちた後の素の吸収動作も含む）のグラブ→捕球点の差の最悪値。
        /// 球はこの間ミット中心をそのまま描く（<see cref="CatchGloveNow"/>）ので、これが大きいほど
        /// 「球が野手から離れて見える」量そのもの（issue #399 ①）。
        /// </summary>
        private float _catchHoldDriftMax;
        private int _catchHoldCount;

        /// <summary>飛び込み系の窓での「体の最下点の対地高」[m]。負＝地面へめり込んだ・実測用。</summary>
        private float _diveClearanceMin = float.MaxValue, _diveClearanceMax = float.MinValue;
        /// <summary>このプレーで組んだ芝居の内訳（受け入れの実測・撮影ハーネス用）。</summary>
        private int _kindCatch, _kindDive, _kindDiveMiss, _kindFumble;

        /// <summary>体の最下点（ワールドY）。接地の判定材料＝目測では「そういう姿勢」と区別できない。</summary>
        private static float LowestBoneY(Animator anim)
        {
            var bones = new[]
            {
                HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes,
                HumanBodyBones.RightToes, HumanBodyBones.Hips, HumanBodyBones.Chest,
                HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
                HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
                HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
            };
            float low = float.MaxValue;
            foreach (var b in bones)
            {
                var t = anim.GetBoneTransform(b);
                if (t != null) low = Mathf.Min(low, t.position.y);
            }
            return low;
        }

        /// <summary>【診断用】守備の役ごとの、いまの位置（ステージ座標）・活性・描画の有無・対決の役との兼用。</summary>
        public string FielderPlaceDiagForCapture(params FieldPosition[] roles)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            foreach (var r in roles)
            {
                var a = FielderActor(r);
                if (a == null || a.Go == null) { sb.Append(r).Append("=なし "); continue; }
                var local = _root.transform.InverseTransformPoint(a.Go.transform.position);
                int on = 0, all = 0;
                foreach (var rd in a.Go.GetComponentsInChildren<Renderer>(true)) { all++; if (rd.enabled && rd.gameObject.activeInHierarchy) on++; }
                sb.Append(string.Format(ci, "{0}=({1:F1},{2:F1}) active={3} 描画{4}/{5} ", r, local.x, local.z, a.Go.activeInHierarchy, on, all));
            }
            return sb.ToString();
        }

        /// <summary>
        /// 【撮影ハーネス用】守備の芝居の実測（issue wire-unused-defender-motions）。
        ///
        /// <c>内訳</c> は engine の結果から選ばれた芝居の数＝しきい値が母集団で効いているかの根拠。
        /// <c>接地</c> は飛び込み中の体の最下点の対地高で、**負ならめり込んでいる**（絵では
        /// 「そういう姿勢」と区別できないので数で見る＝design-18 §3.3 と同じ理由）。
        /// </summary>
        public string FieldDiveDiagForCapture() => string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "内訳 捕球={0} 飛び込み={1} 届かず={2} お手玉={3}\t接地={4:F3}〜{5:F3}m\t直近={6}@{7:F2}s({8})→今{9:F2}s",
            _kindCatch, _kindDive, _kindDiveMiss, _kindFumble,
            _diveClearanceMin > 1e6f ? 0f : _diveClearanceMin,
            _diveClearanceMax < -1e6f ? 0f : _diveClearanceMax,
            _lastFiredClip ?? "-", _lastFiredAt, _lastFiredKind,
            _lastFiredPos.HasValue && FielderActor(_lastFiredPos.Value) != null
                ? FielderActor(_lastFiredPos.Value).Time : -1f)
            + "\t予定=" + FieldCatchPlanForCapture();

        private string _lastFiredClip;
        private float _lastFiredAt;
        private FieldCatchKind _lastFiredKind;
        private FieldPosition? _lastFiredPos;

        /// <summary>【撮影ハーネス用】このプレーの芝居の予定表（誰が・いつ・何を）。</summary>
        /// <summary>【撮影ハーネス用】直近のプレーで「届かない」芝居の候補がどう扱われたか（issue #1075）。</summary>
        public string MissDiagForCapture => _missDiag ?? "-";
        /// <summary>【撮影用】届かない芝居で球が通る瞬間の、グラブと球の距離[m]（issue #1084）。負＝未計測。</summary>
        public float MissGloveGapForCapture = -1f;
        private string _missDiag;

        public string FieldCatchPlanForCapture()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var e in _catchEvents)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(e.Pos).Append(':').Append(e.Kind).Append('@')
                    .Append(e.TCatch.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            }
            return sb.Length > 0 ? sb.ToString() : "-";
        }

        /// <summary>
        /// このプレーの捕球を全部洗い出して予定表にする。
        ///
        /// 打球（滞空・転がり・バウンド）は engine に「誰が捕るか」が無いので**終点に一番近い野手**を
        /// 捕り手とみなす。打球の終点は必ず誰かが処理する点なので、この推定は打球については素直に当たる。
        /// **送球の受け手だけは推定しない**（<c>ToRole</c>＝seam E1）。併殺のように二塁の周りへ
        /// 遊撃手・二塁手・走者が同時に集まる場面では最近傍が取り違え、「受けていない野手が捕る」
        /// という形で絵に出るのに、原因は絵からは切り分けられない。
        ///
        /// <para>「捕ったのか・弾いたのか・届かなかったのか」も推定しない（issue wire-unused-defender-motions）。
        /// engine が <c>CatchMargin</c>（空中捕球の余裕）と <c>Fumbled</c>（弾いた）で既に決めており、
        /// ここはその写しで芝居を選ぶだけ。<b>余裕が負＝捕っていない</b>ので、その打球は球をグラブへ
        /// 吸わせない（従来はここが「終点に野手が居るか」だけの判定で、抜けた打球でも近ければ
        /// 球がグラブへ寄っていた）。</para>
        /// </summary>
        internal void BuildFieldCatchPlanForTest(PlaybackPlay play) => BuildFieldCatchPlan(play);

        private void BuildFieldCatchPlan(PlaybackPlay play)
        {
            _stretch = default;
            _catchEvents.Clear(); _rf = default;
            _outfieldFumbleAt = float.PositiveInfinity;
            _missDiag = null;
            // プレーごとの実測（撮影レシピ probes: FieldDiveDiag が読む）。送球前の横歩きで2回組むプレーでも、そのプレーだけの数になるよう頭で戻す（#3027）
            _kindCatch = _kindDive = _kindDiveMiss = _kindFumble = 0;
            _diveClearanceMin = float.MaxValue;
            _diveClearanceMax = float.MinValue;
            MissGloveGapForCapture = -1f;
            _catchGloveErrMax = _catchWristErrMax = _catchMittErrMax = 0f;
            _catchCount = 0;
            _catchHoldDriftMax = 0f;
            _catchHoldCount = 0;
            if (play == null || play.Ball == null) return;

            // 弾いた瞬間（お手玉）。engine の判定イベントが単一ソース＝時刻を絵の側で作らない
            var fumbleAt = float.NaN;
            var infieldFumbleOnThrow = false;   // 弾く区間が送球でも見る（一塁手の捕球ミス）
            // 外野手のファンブルは専用の時刻で受け取る（トンネルの後に弾いた打球では、失策の判定はトンネルの瞬間・issue #2404）
            if (play.OutfieldFumbleAt is { } outfieldFumble) fumbleAt = (float)outfieldFumble;
            // 内野手の弾き（捕球ミスを拾い直してアウト・一塁手の捕球ミス）も engine が時刻を渡す（issue #2594）。
            // 判定に Error が無い打席／弾く区間が送球の打席があるので、判定からは引けない
            else if (play.InfieldFumbleAt is { } infieldFumble) { fumbleAt = (float)infieldFumble; infieldFumbleOnThrow = true; }
            else if (play.Fumbled && play.Judgements != null)
                foreach (var j in play.Judgements)
                    if (j.Kind == JudgementKind.Error && !(fumbleAt <= (float)j.T)) fumbleAt = (float)j.T;   // 弾いた後の悪送球より前
            // もたつきのお手玉（失策ではない・表示専用）も同じ芝居で見せる
            if (float.IsNaN(fumbleAt) && _bobble.Kind == HandleBobbleKind.Fumble) fumbleAt = (float)_bobble.CatchT;
            // 空中捕球の余裕（フライ/ライナーのみ非null）。ゴロは NaN＝下の分岐が全部素通りする
            var catchMargin = play.CatchMargin.HasValue ? (float)play.CatchMargin.Value : float.NaN;
            var aerialResolved = false;   // 空中の勝負は1本の打球につき1回だけ

            foreach (var seg in play.Ball)
            {
                // engine 実出力（EndpointBallSegment＋Kind）と、2D俯瞰の忠実移植モデル
                // （ArcSegment/RollSegment/ThrowSegment の固定4型）の両方を拾う（#258 と同じ二重対応）
                var eb = seg as EndpointBallSegment;
                bool isThrow;
                if (eb != null)
                {
                    isThrow = eb.Kind == BallSegmentKind.Throw;
                    if (!isThrow && eb.Kind != BallSegmentKind.Flight && eb.Kind != BallSegmentKind.Roll
                        && eb.Kind != BallSegmentKind.Bounce) continue;
                }
                else
                {
                    isThrow = seg is ThrowSegment;
                    if (!isThrow && !(seg is ArcSegment) && !(seg is RollSegment)) continue;
                }

                // 捕り損ねの区間（issue #812。悪送球が一塁手の脇・頭上を抜ける／手前で弾んでグラブを弾く）は
                // 終点では誰も捕らない。engine が名指しした野手が、球がそばを通る瞬間に「届かない」芝居をする
                var missBy = seg.MissedBy;
                double tLocal = missBy.HasValue ? seg.MissAfter : seg.T1 - seg.T0;
                float tc = (float)(seg.T0 + tLocal);
                var end = seg.At(tLocal);

                // どう終わる芝居か（engine が決めた結果の写し）。
                //   弾いた瞬間で終わる打球  → お手玉
                //   空中の勝負で余裕が負    → 捕っていない。際どければ飛び込んで届かない絵、
                //                             完全に抜けた当たりは芝居なし（従来の「落球に捕球クリップを
                //                             流さない」を明示的に保つ）
                var kind = FieldCatchKind.Catch;
                var aerial = !missBy.HasValue && !isThrow && !float.IsNaN(catchMargin) && !aerialResolved
                    && (eb == null ? seg is ArcSegment : eb.Kind == BallSegmentKind.Flight);
                if (missBy.HasValue)
                {
                    // 打球（送球でない区間）の捕り損ね＝トンネル（issue #2285）。engine は抜かれる区間の終点を捕球点に置いている
                    kind = !isThrow ? FieldCatchKind.Tunnel
                        : seg.WildThrow == WildThrowStyle.ShortHop ? FieldCatchKind.Fumble : FieldCatchKind.Miss;
                }
                else if (!float.IsNaN(fumbleAt) && (!isThrow || infieldFumbleOnThrow) && Mathf.Abs(tc - fumbleAt) < 0.05f)
                {
                    // 送球を捕り損ねる（一塁手の Receive）＝捕球の収録で捕りにいってグラブから落とす（Drop と同じ描き方）
                    if (isThrow) { kind = FieldCatchKind.Drop; fumbleAt = float.NaN; }
                    else {
                    // 空中の球を弾いた＝フライ落球（issue #813）。ゴロのお手玉（Fumble_L/R＝低い球を弾く収録）
                    // ではなく、飛球の捕球の収録で捕りにいってグラブから落とす
                    bool flying = eb == null ? seg is ArcSegment : eb.Kind == BallSegmentKind.Flight;
                    kind = flying ? FieldCatchKind.Drop : FieldCatchKind.Fumble;
                    aerialResolved |= aerial;
                    fumbleAt = float.NaN;   // 弾くのは1回。すぐ後の拾い直し（遅れがごく短いファンブル）は捕球として扱う
                    }
                }
                else if (aerial)
                {
                    aerialResolved = true;
                    if (catchMargin < 0f)
                    {
                        // 抜けた当たり＝誰も触らない。フェンスの前で跳んで届かない打球（issue #3651）は、遅れの大きさによらず跳ぶ
                        if (catchMargin <= -MissMarginSeconds && play.WallLeapBy == null) continue;
                        kind = FieldCatchKind.DiveMiss;
                    }
                }

                // フェンスに当たるまでの転がりの終点は捕球ではない（この後の跳ね返りを捕る・issue #2395）
                if (!isThrow && play.FenceHitAt is { } wallAt && Mathf.Abs((float)(wallAt - seg.T1)) < 1e-3f && !missBy.HasValue
                    && HasSegmentFrom(play, wallAt)) continue;
                // 捕り損ねて転がった球がフェンスに当たる点も捕球ではない（戻ってきた球を拾う・issue #3664）
                if (!isThrow && play.SpillWallAt is { } spillAt && Mathf.Abs((float)(spillAt - seg.T1)) < 1e-3f && !missBy.HasValue) continue;
                // フェンスの前で跳んで届かなかった球が、奥へ抜けて向きを変える点も捕球ではない（この後の跳ね返りを拾う・issue #3651）。
                // 数えると、拾う収録が同じコマで2回始まり、2回目が跳んだ形からのつなぎを打ち消す
                if (play.WallLeapBy != null && eb != null && eb.Kind == BallSegmentKind.Bounce && !missBy.HasValue && HasSegmentFrom(play, seg.T1)) continue;
                // お見合い: すぐ横に2人いるが、どちらも捕らずに落ちる（design-18 §4.5-㊺）
                if (!isThrow && play.MixupLandAt is { } mixAt && Mathf.Abs((float)(mixAt - seg.T1)) < 0.05f) continue;

                // 受け手。送球は engine が知っている（E1）＝推定しない。無ければ従来どおり最近傍へ落とす
                FieldPosition who;
                float bestD;
                if (missBy.HasValue || (isThrow && seg.ToRole.HasValue))
                {
                    who = missBy ?? seg.ToRole.Value;
                    var p = PlaybackEvaluator.FielderAt(play, who, tc).Pos;
                    bestD = new Vector2((float)(p.X - end.X), (float)(p.Y - end.Y)).magnitude;
                }
                else
                {
                    who = FieldPosition.Pitcher;
                    bestD = float.MaxValue;
                    foreach (var pos in AllFieldPositions)
                    {
                        if (kind == FieldCatchKind.DiveMiss && play.WallLeapBy is { } leaper && pos != leaper) continue;
                        var p = PlaybackEvaluator.FielderAt(play, pos, tc).Pos;
                        float d = new Vector2((float)(p.X - end.X), (float)(p.Y - end.Y)).magnitude;
                        if (d < bestD) { bestD = d; who = pos; }
                    }
                    // 終点に誰も居なければ（フェンス際・本塁打）捕球ではない。
                    // ⚠ 役が判っている送球はこの足切りをしない＝engine が「この人が受ける」と
                    //    言っている以上、離れていても受けに行くのが正しい
                    if (bestD > (kind == FieldCatchKind.DiveMiss ? MissOwnerRadiusM : CatchOwnerRadiusM))
                    {
                        if (kind == FieldCatchKind.DiveMiss) _missDiag = $"届かない候補を見送り: 最寄り={who} 距離={bestD:F2}m（>{MissOwnerRadiusM}m）";
                        continue;
                    }
                }

                // 近づき方は**クリップが始まる少し前**の速度で決める（捕る瞬間は easeIO で0に落ちている）
                var app = ApproachAt(play, who, tc - 0.4f, end);
                float h = isThrow ? ThrowCatchHeightM
                    : CatchHeightFor(eb != null ? eb.Kind
                        : (seg is RollSegment ? BallSegmentKind.Roll : BallSegmentKind.Flight));
                // 送球の逸れ（issue #859・案B）: 受け手は逸れに合わせて捕る。高さは逸れた球が届く高さ
                // （浮けば頭上・低ければ掬う。ショートバウンドは地面際）で選ぶ。横の逸れは「走り込む」収録を
                // 使わず、その場の捕球＋体の寄せ（下の bodyShift）で出す＝走る収録は頭出しが長く、
                // 捕る前に大きく動いて見えた（試作の粗）。
                bool scattered = isThrow && eb != null && eb.HasScatter && kind == FieldCatchKind.Catch;
                if (scattered)
                {
                    // 小さな上下の逸れ（±15cm 未満）は胸の高さの収録のまま（一塁手の伸びて捕る形を崩さない）。
                    if (eb.ScatterIsShortHop || Mathf.Abs((float)eb.ScatterVerticalM) >= ThrowScatterHeightPickM)
                        h = (float)eb.ScatterArrivalHeightM;
                    app = CatchApproach.Still;
                }
                // フェンスの跳ね返りは体の正面で捕る（issue #2395）。横へ動いて捕る収録はグラブが体の真横にあり、
                // グラブを球（フェンス側）へ向けると体が70〜80°横を向いて、フェンスに背を向けかけた棒立ちに見えていた
                bool caromCatch = !isThrow && !aerial && kind == FieldCatchKind.Catch && IsOutfield(who)
                    && play.FenceHitAt is { } fenceHitAt && tc >= (float)fenceHitAt - 1e-3f;
                if (caromCatch) app = CaromApproach(SpeedOf(play, who, tc - 0.4f));
                int anchor;
                bool runThroughCatch = false, runningFly = false;
                if (kind == FieldCatchKind.Fumble) anchor = SelectFumbleSide(play, who, tc, seg);
                else if (kind == FieldCatchKind.Tunnel) anchor = TunnelAnchor;
                else if (kind == FieldCatchKind.Miss)
                    anchor = seg.WildThrow == WildThrowStyle.Sail ? MissAnchorJump : MissAnchorStretch;
                else if (kind == FieldCatchKind.Drop)
                {
                    // 高さ×近づき方で普通の捕球と同じ収録を選ぶ（落とすのは球の側で描く）
                    if (aerial && IsOutfield(who) && RunsThroughCatch(play, who, tc)) { runningFly = true; anchor = RunningFlyCatchAnchor(play, who, tc, seg, tLocal); }
                    else anchor = SelectFieldCatch(h, app);
                    if (anchor < 0) anchor = SelectFieldCatch(h, CatchApproach.Still);
                    if (anchor < 0) { kind = FieldCatchKind.Fumble; anchor = SelectFumbleSide(play, who, tc, seg); }
                }
                else if (kind == FieldCatchKind.DiveMiss)
                {
                    // 着地した球が野手の側へ弾み、それを走りながら掬う打球（engine が弾みの区間を足した＝issue #1084）は
                    // 届かない芝居を出さない＝弾んだ球の捕球（走りながら掬う収録）に任せる
                    if (play.WallLeapBy == null && FollowedByShortHop(play, seg)) { _missDiag = $"届かない候補: {who} →弾んだ球を掬う"; continue; }
                    // 追う向きで収録を選ぶ（issue #1084）。横っ飛び・スライディングは使わない（#674）
                    // フェンスの前（issue #3651）は、どちらから来ても跳ぶ
                    app = play.WallLeapBy != null ? CatchApproach.Back : MissApproachAt(play, who, tc - 0.4f, seg, tLocal);
                    anchor = SelectFieldMiss(app);
                    _missDiag = $"届かない候補: {who} 距離={bestD:F2}m 近づき方={app}→{FieldDiveAnchors[anchor].Clip}";
                }
                else
                {
                    // ぎりぎり届く飛球は「間に合わせ方」で選ぶ（高さの主軸より優先）
                    anchor = aerial ? SelectFieldDive(catchMargin, app) : -1;
                    // 下がりながら捕る外野フライ（issue #3651）: engine が捕る瞬間まで減速しない形にした打球だけ
                    if (aerial && !isThrow && IsOutfield(who) && RunsThroughCatch(play, who, tc))
                    {
                        runningFly = true;
                        anchor = RunningFlyCatchAnchor(play, who, tc, seg, tLocal);
                    }
                    else if (anchor >= 0) kind = FieldCatchKind.Dive;
                    else
                    {
                        anchor = SelectFieldCatch(h, app);
                        // 走者ありの外野ゴロを走りながら掬う（issue #1079）。engine が捕球へ向かう移動を
                        // 減速しない形（RunIn）にした打席だけ。走者なし・内野手・飛球は従来の選び方のまま
                        if (!isThrow && IsOutfield(who) && RunsThroughCatch(play, who, tc))
                        {
                            anchor = OutfieldRunThroughAnchor(anchor);
                            runThroughCatch = true;
                        }
                        if (anchor < 0) continue;
                    }
                }

                // 次のセグメントが始まるまでは球を捕球点に留める（engine の保持位置は高さ0のため）。
                // 次のセグメントが無ければ**打席が畳まれるまで**留める（play.Dur で切らない）。再生は判定表示・
                // 得点テロップの窓で play.Dur を越えて続きうる（PlayEndTime は Dur でクランプしない）ので、
                // play.Dur で切ると越えた瞬間に球が捕球点の真下の地面へ落ちる（issue #1081 で見つけた穴。
                // 2026-11-17 の実測ではフライアウトは捕球の約0.9秒後に畳まれ、Dur に届く前に終わっていた）。
                float holdUntil = float.PositiveInfinity;
                foreach (var nxt in play.Ball)
                {
                    // こぼした球を拾った外野手が持って戻る区間（issue #2393）はグラブに収めたまま＝送球まで留める
                    if (IsFumbleCarry(play, nxt, who)) continue;
                    // 球を持ったまま塁へ走る・その場で持って待つ運び（3U・6-6-3 など。issue #2593）もグラブに収めたまま。
                    // 続けて投げるなら送球の予定が球を手へ移す
                    if (IsOwnCarry(nxt, who)) continue;
                    if (nxt.T0 >= seg.T1 - 1e-4 && nxt.T0 < holdUntil) holdUntil = (float)nxt.T0;
                }
                // 捕っていない芝居は球に触らせない（窓を開かない）＝球は engine の位置のまま
                if (!HoldsBall(kind)) holdUntil = float.NegativeInfinity;

                // 捕球点を**収録のグラブが居る距離**へ合わせる。engine の終点は「球が止まる点」で
                // あって「捕る点」ではなく、実測では**両側に**破綻していた:
                //   ・打球 … 野手と終点が 0.51m 離れる（収録のグラブは 0.11m）。腕は肩から0.55mなので
                //             IK が伸び切っても届かず「グラブの横で球が止まる」
                //   ・送球 … 終点が受け手の**真上**（距離 0.00m。収録のグラブは 0.77m 前）。
                //             グラブを胸の中へ畳むことになる
                // どちらも「グラブの居る距離で捕る」で解ける。嘘の大きさは両側とも
                // |野手との距離 − グラブの距離| に収まる（打点を投手側へ出す既存の作法と同型）。
                bool relay = false; float relayYaw = 0f;
                if (isThrow && kind == FieldCatchKind.Catch && !missBy.HasValue && IsRelayCatch(play, seg, who, tc, out relayYaw)) { relay = true; anchor = RelayAnchor; }
                var an = AnchorOf(kind, anchor);
                // 空中の球の捕球時刻は「区間の終点（高さ0）」でなく「放物線がグラブの高さを通る時刻」（issue #1336）。
                // 終点で高さ0の球をグラブの高さで捕ると、捕球の0.3秒前から球を放物線の外へ寄せることになり、
                // 落下が急に止まって吸い込まれて見えた。engine の時刻・判定には触れない（絵の捕球時刻だけ）
                float rewoundS = 0f, rewoundM = 0f, endH0 = 0f; string hProf = null;
                if (!isThrow && !missBy.HasValue && !runThroughCatch && (kind == FieldCatchKind.Catch || kind == FieldCatchKind.Drop)
                    && !(eb != null && eb.Kind == BallSegmentKind.Flight) && (float)end.H < an.GloveY - CatchGloveDropMaxM)
                {
                    // 弾んだ球など、低いところで捕る（飛球は下で時刻を遡ってから選び直す）
                    int a2 = SelectFieldCatch((float)end.H, app);
                    if (a2 < 0) a2 = SelectFieldCatch((float)end.H, CatchApproach.Still);
                    if (a2 >= 0) { anchor = a2; an = AnchorOf(kind, anchor); }
                }
                bool aerialCatch = !isThrow && !missBy.HasValue && eb != null && eb.Kind == BallSegmentKind.Flight
                    && (kind == FieldCatchKind.Catch || kind == FieldCatchKind.Dive || kind == FieldCatchKind.Drop);
                // 落下点で待って、上から降ってくる球を頭の上で捕る。落とす球も同じ構え（構えで落球が先に分からない）
                bool underFly = aerialCatch && !runningFly && kind != FieldCatchKind.Dive && PicksUnderFly(app, seg, tLocal);
                if (underFly) { anchor = FieldCatchAnchorIndex(UnderFlyClip); an = AnchorOf(kind, anchor); }
                if (aerialCatch)
                {
                    double tg = underFly ? UnderFlyCrossLocalT(seg, an.GloveY, tLocal) : AerialGloveCrossLocalT(seg, an.GloveY, tLocal);
                    if (!underFly && !runningFly && (kind == FieldCatchKind.Catch || kind == FieldCatchKind.Drop))
                    {
                        // 捕る高さ＝その時刻の engine の球の高さ。グラブが下りきれない低さなら、低く捕る収録へ選び直す
                        // （低いライナーを胸の高さの収録で捕ると、球を1m以上持ち上げることになる・issue #1858）
                        for (int pass = 0; pass < 2; pass++)
                        {
                            float hb = (float)seg.At(tg).H;
                            if (hb >= an.GloveY - CatchGloveDropMaxM) break;
                            // 直前までグラブより高い所を飛んでいたフライは、遡りの上限で時刻を付け替えられなかっただけ
                            // （低い帯の収録＝ゴロを掬う形へ選び直さない・issue #1972）
                            if (IsFlyAboveGlove(seg, tLocal, an.GloveY)) break;
                            int a2 = SelectFieldCatch(hb, app);
                            if (a2 < 0) a2 = SelectFieldCatch(hb, CatchApproach.Still);
                            if (a2 < 0 || a2 == anchor) break;
                            anchor = a2; an = AnchorOf(kind, anchor);
                            tg = AerialGloveCrossLocalT(seg, an.GloveY, tLocal);
                        }
                    }
                    rewoundS = (float)(tLocal - tg);
                    endH0 = (float)end.H;
                    var hp = new StringBuilder();
                    for (double bk = 0.0; bk <= 0.8 && tLocal - bk >= 0.0; bk += 0.1)
                        hp.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture, "-{0:F1}:{1:F2}/{2:F1} ", bk, seg.At(tLocal - bk).H, (seg.At(tLocal - bk).X - seg.At(tLocal).X)));
                    hProf = hp.ToString();
                    if (tg < tLocal)
                    {
                        var end0 = end;
                        tLocal = tg;
                        tc = (float)(seg.T0 + tLocal);
                        end = seg.At(tLocal);
                        rewoundM = new Vector2((float)(end.X - end0.X), (float)(end.Y - end0.Y)).magnitude;
                    }
                }
                // 動いたまま捕るゴロ（issue #2243 の続き）: 捕る直前の収録を、走る向きと engine の速さで選び直す
                // （横へ走りながら低く捕る収録＝足の運びが速い）。体は engine の位置のまま
                if (!isThrow && !missBy.HasValue && !aerialCatch && !caromCatch && kind == FieldCatchKind.Catch && !an.RootDrivenY
                    && (eb != null ? eb.Kind is BallSegmentKind.Roll or BallSegmentKind.Bounce : seg is RollSegment))
                {
                    var fpM = PlaybackEvaluator.FielderAt(play, who, tc).Pos;
                    var backM = seg.At(System.Math.Max(0.0, tLocal - 0.1));
                    var toBallM = new Vector2((float)(backM.X - end.X), (float)(backM.Y - end.Y));
                    int mv = SelectMovingCatch(play, who, tc, fpM, toBallM, anchor);
                    if (mv != anchor) { anchor = mv; an = AnchorOf(kind, anchor); }
                }
                float reach = new Vector2(an.GloveX, an.GloveZ).magnitude * CatchReachSlack;
                var fp = PlaybackEvaluator.FielderAt(play, who, tc).Pos;
                // 高さは**選んだ収録のグラブの高さそのもの**にする。`h` は「その種別ならこのくらいの高さ」
                // という**選ぶための**値で、選び終わった後まで使うと収録との差だけ IK に無理をさせる
                // （実測: 滞空 h=1.40 に対し Catching_TypeL のグラブは 1.262 ＝ 0.138 差。収録の腕は
                // 既に伸び切っているので上げようがなく、残差 0.143m がまるごとこれだった。
                // **絵ではカメラの狙い外しと区別できない**＝内訳を測って初めて判る）。
                var pt = new Vector3((float)end.X, an.GloveY, (float)end.Y);
                float pulled = 0f;
                var bodyShift = Vector2.zero;
                var gap = new Vector2((float)(end.X - fp.X), (float)(end.Y - fp.Y));
                // 球が終点へ来る向き（XYは全種別とも直線）。捕球点はこの線の上で解く＝球を横へ動かさない
                var inBack = seg.At(System.Math.Max(0.0, tLocal - 0.1));
                var inDir = new Vector2((float)(end.X - inBack.X), (float)(end.Y - inBack.Y));
                if (reach > 0.01f && gap.magnitude > reach && inDir.sqrMagnitude > 1e-8f)
                {
                    // 遠い＝届かない（issue #782）。旧実装は捕球点を野手へ真っ直ぐ寄せていたため、
                    // 横へ寄って捕るゴロで球が捕球の 0.3 秒前から線を外れ、グラブへ吸い込まれていた
                    // （実測: 内野ゴロ200本で横ずれ最大 1.88m）。捕球点は**球の線の上**に取る:
                    //   ・線がグラブの届く円を通る → 円を抜ける点（終点にいちばん近い）
                    //   ・通らない → 線の上で野手にいちばん近い点。届かない残りは**体の側**を寄せる
                    var d = inDir.normalized;
                    float aDot = Vector2.Dot(gap, d);   // 終点から線を遡ったときの、野手の足元までの量
                    float disc = aDot * aDot - (gap.sqrMagnitude - reach * reach);
                    float sBack;
                    if (aDot > 0f && disc >= 0f) sBack = aDot - Mathf.Sqrt(disc);
                    else sBack = Mathf.Max(0f, aDot);
                    var g2 = new Vector2((float)end.X, (float)end.Y) - d * sBack;
                    pulled = sBack;
                    pt = new Vector3(g2.x, an.GloveY, g2.y);
                    var toPt = g2 - new Vector2((float)fp.X, (float)fp.Y);
                    float dist = toPt.magnitude;
                    if (dist > reach + 1e-3f) bodyShift = toPt * (1f - reach / dist);
                }
                else if (reach > 0.01f && gap.magnitude > reach)
                {
                    // 向きが取れない（終点で止まっている区間）ときだけ従来どおり野手へ寄せる
                    var g2 = new Vector2((float)fp.X, (float)fp.Y) + gap.normalized * reach;
                    pulled = (new Vector2(pt.x, pt.z) - g2).magnitude;
                    pt = new Vector3(g2.x, an.GloveY, g2.y);
                }
                else if (reach > 0.01f)
                {
                    // 近すぎ＝畳むことになる。**球が来た向きへ遡って**離す＝球は自分の線から
                    // 外れない（横へ飛ばない）。XYは全種別とも直線なので二次方程式で厳密に出る
                    var back = seg.At(System.Math.Max(0.0, tLocal - 0.1));
                    var dir = new Vector2((float)(end.X - back.X), (float)(end.Y - back.Y));
                    if (dir.sqrMagnitude > 1e-8f)
                    {
                        var d = dir.normalized;
                        float aDot = Vector2.Dot(gap, d);
                        // gap < reach なので判別式は必ず正・大きいほうの根が「遡る量」
                        float s = aDot + Mathf.Sqrt(Mathf.Max(0f,
                            aDot * aDot - (gap.sqrMagnitude - reach * reach)));
                        if (s > 0f)
                        {
                            var g2 = new Vector2((float)end.X, (float)end.Y) - d * s;
                            pulled = s;
                            pt = new Vector3(g2.x, an.GloveY, g2.y);
                        }
                    }
                }

                // 頭の上で待つ飛球は、球の通り道の上の捕球点をそのまま使い、体の側を真下へ寄せる
                if (underFly)
                {
                    pulled = 0f;
                    pt = new Vector3((float)end.X, an.GloveY, (float)end.Y);
                    bodyShift = UnderFlyBodyShift(new Vector2(pt.x, pt.z), fp, inDir, an, MirrorSign(FielderActor(who)));
                }

                // 球の線からの横ずれ（issue #782）。線＝終点へ来る向き（近すぎの枝と同じ取り方）
                float lineOff = 0f;
                {
                    var back = seg.At(System.Math.Max(0.0, tLocal - 0.1));
                    var dir = new Vector2((float)(end.X - back.X), (float)(end.Y - back.Y));
                    if (dir.sqrMagnitude > 1e-8f)
                    {
                        var d = dir.normalized;
                        var off = new Vector2(pt.x - (float)end.X, pt.z - (float)end.Y);
                        lineOff = Mathf.Abs(off.x * d.y - off.y * d.x);
                    }
                }

                // 捕り損ねは体を球へ寄せない（寄せると届いてしまう。外れる量は engine の幾何のまま）
                if (kind == FieldCatchKind.Miss || kind == FieldCatchKind.Tunnel) bodyShift = Vector2.zero;
                // トンネル（issue #2285）: 収録は構えに着いてから始める（走って来る間に沈み込んで足が滑らない）。
                // 頭を捨てた分は ClipHead で飛ばす＝捕る瞬間（グラブが一番低い）は球が通る瞬間のまま
                float tunnelHead = 0f;
                if (kind == FieldCatchKind.Tunnel)
                {
                    float arrive = ArriveBefore(play, who, tc);
                    float start = Mathf.Max(tc - an.Moment, arrive - TunnelClipLeadBeforeArriveSeconds);
                    tunnelHead = Mathf.Clamp(an.Moment - (tc - start), 0f, an.Moment);
                }
                if (kind == FieldCatchKind.DiveMiss)
                {
                    // 届かない飛球（issue #1084）: 体を球へ寄せない・球へ向けない＝engine の立ち位置と走る向きのまま、
                    // 球が落ちる瞬間に腕を伸ばす。グラブと球の間は engine の幾何（全力で追って判定の遅れぶん届かない）
                    // そのもの。寄せると走る向きと逆へ引き戻す絵になった（ライナーは落下点の数m手前でグラブの高さを通る）
                    bodyShift = Vector2.zero;
                    pt = new Vector3((float)end.X, an.GloveY, (float)end.Y);
                    pulled = 0f;
                    lineOff = 0f;
                    _missDiag += $" 余裕={catchMargin:F2}s 野手と落下点={bestD:F2}m";
                }
                // 捕球点の高さ（issue #1858）: 球は engine の高さのまま来て、グラブが球の高さへ迎えにいく。
                // 収録のグラブの高さから下げる／上げる量には上限があり（腕の届く範囲）、届かない残りだけ球を持ち上げる
                if (!isThrow && !missBy.HasValue
                    && (kind == FieldCatchKind.Catch || kind == FieldCatchKind.Dive || kind == FieldCatchKind.Drop))
                {
                    float hb = (float)end.H;
                    pt.y = Mathf.Clamp(hb, an.GloveY - CatchGloveDropMaxM, an.GloveY + CatchGloveRiseMaxM);
                }
                bool rollingCatch = !isThrow && (eb != null ? eb.Kind is BallSegmentKind.Roll or BallSegmentKind.Bounce : seg is RollSegment);
                // 動いたまま捕るゴロ（issue #2243）: 捕球の収録は捕る直前だけにし、それまでは走りの段で寄る＝体の流れと足が合う。
                // 速さは収録を流していた区間（捕る Moment 秒前→捕球）の engine の野手の平均。止まって捕る捕球・飛球・送球は従来どおり
                float lateHead = 0f, lateRate = 1f;
                bool late = false;
                if (rollingCatch && kind == FieldCatchKind.Catch && !an.RootDrivenY && an.Moment > MovingCatchLeadSeconds + 1e-3f)
                {
                    var p0 = PlaybackEvaluator.FielderAt(play, who, Mathf.Max(0f, tc - an.Moment)).Pos;
                    float vAvg = new Vector2((float)(fp.X - p0.X), (float)(fp.Y - p0.Y)).magnitude / an.Moment;
                    if (vAvg >= MovingCatchSpeedMps)
                    {
                        late = true;
                        // 捕球の収録の足を体の速さへ寄せる（issue #2243 の続き）: 捕る直前の区間の engine の野手の速さ÷収録の根の速さ。
                        // 収録の根はどれも 1〜2m/s しか進まない（7m/s で寄る体の 1/4〜1/5）ので、ほぼいつも上限に当たる
                        lateRate = MovingCatchRateFor(play, who, tc, fp, an);
                        lateHead = an.Moment - lateRate * MovingCatchLeadSeconds;
                        // 走りながら投げる野手（issue #3288）: 収録へ早めに（走りの姿勢のうちに）入る。捕る0.3秒前に沈みかけの形へ
                        // 切り替えると、捕る前に腰が0.17秒で17cm沈み、自由落下（14cm）より速かった（画面テスト RunningThrowViewTests）
                        if (IsRunningCatch(who, tc)) lateHead = Mathf.Max(0f, an.Moment - lateRate * RunningCatchLeadSeconds);
                    }
                }
                // 素手でつかむ（issue #3291）: 捕球の収録もグラブの寄せも使わない（走る脚のまま、手は PoseBareHand が地面の球へ運ぶ）
                bool bareHand = _rt.BareHand && IsRunningCatch(who, tc);
                if (bareHand)
                {
                    pt = new Vector3((float)end.X, _rt.BallHeight, (float)end.Y);
                    bodyShift = Vector2.zero;
                    pulled = 0f;
                    lineOff = 0f;
                }
                // 走り抜けて塁を踏む: 止まって捕る収録を使わない（走る脚のまま、グラブは PoseStepOnBag が球へ運ぶ）
                bool stepOn = !isThrow && kind == FieldCatchKind.Catch && IsStepOnCatch(who, tc);
                if (relay) pt.y = RelayCatchHeight(eb);   // 来た高さで受ける（腕だけで届く範囲）
                if (stepOn) { pt = new Vector3((float)end.X, _step.BallH, (float)end.Y); bodyShift = Vector2.zero; pulled = 0f; lineOff = 0f; }
                bool ofFumble = kind == FieldCatchKind.Fumble && play.Fumbled && !isThrow && !missBy.HasValue && IsOutfield(who);
                if (ofFumble) _outfieldFumbleAt = tc;
                bool runFly = runningFly && (kind == FieldCatchKind.Catch || kind == FieldCatchKind.Drop);
                if (runFly)
                {
                    var before = seg.At(System.Math.Max(0.0, tLocal - 0.06)); var atEnd = seg.At(tLocal);
                    PlanRunningFly(play, who, tc, ref pt, new Vector3((float)(before.X - atEnd.X), (float)(before.H - atEnd.H), (float)(before.Y - atEnd.Y)));
                    runFly = _rf.On;
                }
                _catchEvents.Add(new FieldCatchEvent
                {
                    OutfieldFumble = ofFumble,
                    WallLeap = kind == FieldCatchKind.DiveMiss && play.WallLeapBy == who,
                    BareHand = bareHand,
                    SkipClip = bareHand || stepOn || runFly,
                    RunFly = runFly,
                    ChaseAt = ofFumble ? FumbleChaseStart(play, who, tc) : 0f,
                    PopS = FumblePopS,
                    BodyShift = runFly ? Vector2.zero : bodyShift,
                    LineOffM = lineOff,
                    RunThrough = runThroughCatch,
                    Rolling = rollingCatch,
                    GloveErrM = -1f,
                    ScatterShown = scattered && (eb.ScatterIsShortHop
                        || Mathf.Abs((float)eb.ScatterVerticalM) >= ThrowScatterHeightPickM
                        || Mathf.Abs((float)eb.ScatterLateralM) >= ThrowScatterShownLateralM
                        || bodyShift.magnitude > ThrowScatterShownBodyShiftM),
                    ScatterRecoverySeconds = scattered ? (float)eb.ScatterRecoverySeconds : 0f,
                    // 本塁のタッチの送球（issue #3550）: 判定がその1本に使ったタッチの秒と、横へ動いて捕ったか
                    HomeTagSeconds = isThrow && eb?.TagSeconds != null ? (float)eb.TagSeconds.Value : 0f,
                    OffLine = isThrow && eb?.TagSeconds != null && (new Vector2((float)end.X, (float)end.Y) - TagBagOf(play, eb)).magnitude > OffLineCatchM,
                    Pos = who,
                    TCatch = tc,
                    // 送球の捕球は構えてから捕るまでを短く切る（issue #859）。頭上・掬う収録は捕る1秒前から
                    // グラブが動き出し、逸れた送球を「投げる前から知っていた」ように見えた（試作の粗）。
                    TStart = tc - (relay ? RelayReadySeconds(play, who, tc) : isThrow ? Mathf.Min(an.Moment, ThrowCatchLeadSeconds) : (an.Moment - lateHead - tunnelHead) / lateRate),
                    ClipHead = relay ? RelayHold : isThrow ? Mathf.Max(0f, an.Moment - ThrowCatchLeadSeconds) : lateHead + tunnelHead,
                    LateClip = late,
                    ClipRate = relay ? (RelayMoment - RelayHold) / RelayReadySeconds(play, who, tc) : lateRate,
                    Relay = relay, RelayYawDeg = relayYaw,
                    Kind = kind,
                    Anchor = anchor,
                    Point = pt,
                    Aerial = aerialCatch,
                    AdditiveBlend = aerialCatch || rollingCatch,
                    EngineAtCatch = new Vector3((float)end.X, (float)end.H, (float)end.Y),
                    HoldUntil = holdUntil,
                    FielderGapM = bestD,
                    PulledM = pulled,
                    RewoundS = rewoundS, RewoundM = rewoundM, EndH = endH0, HProf = hProf,
                });
                if (isThrow)
                {
                    var received = _catchEvents[_catchEvents.Count - 1];
                    PlanFirstBaseStretch(ref received, play, eb);
                    PlanHomeTagCatch(ref received);
                    _catchEvents[_catchEvents.Count - 1] = received;
                }
                if (underFly)
                {
                    var planned = _catchEvents[_catchEvents.Count - 1];
                    PlanUnderFly(ref planned, play, _fc.On && _fc.Who == planned.Pos);
                    _catchEvents[_catchEvents.Count - 1] = planned;
                }
                switch (kind)
                {
                    case FieldCatchKind.Dive: _kindDive++; break;
                    case FieldCatchKind.DiveMiss:
                    case FieldCatchKind.Miss:
                    case FieldCatchKind.Tunnel: _kindDiveMiss++; break;
                    case FieldCatchKind.Fumble:
                    case FieldCatchKind.Drop: _kindFumble++; break;
                    default: _kindCatch++; break;
                }
            }

            // 飛び込み・お手玉の**尻尾**（着地〜起き上がり）に、同じ野手の次の予定が食い込む場合は
            // そちらのクリップを譲らせる（球の扱いだけ残す）。engine の時刻は1つも動かさない
            for (int i = 0; i < _catchEvents.Count; i++)
            {
                var body = _catchEvents[i];
                if (body.Kind is FieldCatchKind.Catch or FieldCatchKind.Drop) continue;
                var tail = body.TCatch + CatchTailSeconds(body);
                for (int j = 0; j < _catchEvents.Count; j++)
                {
                    if (j == i) continue;
                    var next = _catchEvents[j];
                    if (next.Pos != body.Pos || next.TCatch <= body.TCatch) continue;
                    // フェンスの前で跳んだ野手（issue #3651）は、着地したらすぐ拾いにいく＝拾う収録の頭を捨てて、跳んだ形の終わりから始める
                    if (body.WallLeap && next.TCatch > tail && next.TStart < tail)
                    {
                        next.ClipHead += (tail - next.TStart) * (next.ClipRate > 0f ? next.ClipRate : 1f);
                        next.TStart = tail;
                        next.LateClip = next.AfterWallLeap = true;
                        _catchEvents[j] = next;
                    }
                    if (body.OutfieldFumble)
                    {
                        // 拾い直しが跳ねて落ちるより早ければ、跳ねを拾い直しまでに収める
                        body.PopS = Mathf.Min(body.PopS, next.TCatch - body.TCatch);
                        _catchEvents[i] = body;
                        // 追って拾う収録は、弾いた芝居を見せてから始める（頭を捨てる＝捕る瞬間は動かさない）
                        if (next.TCatch > tail && next.TStart < tail)
                        {
                            next.ClipHead += (tail - next.TStart) * (next.ClipRate > 0f ? next.ClipRate : 1f);
                            next.TStart = tail;
                            _catchEvents[j] = next;
                        }
                    }
                    if (next.TCatch > tail) continue;
                    next.SkipClip = true;
                    _catchEvents[j] = next;
                }
            }
        }

        /// <summary>予定1件の、走りの段を止めておく尺[s]。外野手のファンブル（issue #2393）はこぼれた球を追い始めたら切る。</summary>
        private static float CatchTailSeconds(FieldCatchEvent e)
        {
            if (e.WallLeap) return WallLeapCutSeconds + WallLeapHoldSeconds;
            float tail = CatchTailSeconds(e.Kind, AnchorOf(e.Kind, e.Anchor));
            return e.ChaseAt > 0f ? Mathf.Min(tail, Mathf.Max(0f, e.ChaseAt - e.TCatch)) : tail;
        }

        /// <summary>外野手のファンブルで弾いた時刻（無ければ正の無限大）。以降は打球の残像を出さない（issue #2393）。</summary>
        private float _outfieldFumbleAt = float.PositiveInfinity;

        /// <summary>ファンブルした外野手が、こぼした球を拾って持ち帰る区間か（issue #2393）。</summary>
        private static bool IsFumbleCarry(PlaybackPlay play, PlaybackBallSegment seg, FieldPosition who)
            => play.Fumbled && IsOutfield(who) && seg is EndpointBallSegment { Kind: BallSegmentKind.Carry } eb && eb.FromRole == who;

        /// <summary>その野手自身が持って運ぶ区間か（ファンブルに限らない。issue #2593）。</summary>
        private static bool IsOwnCarry(PlaybackBallSegment seg, FieldPosition who)
            => seg is EndpointBallSegment { Kind: BallSegmentKind.Carry } eb && eb.FromRole == who;

        /// <summary>ファンブルした外野手がこぼれた球を追い始める時刻（足元へ落として掴み直すなら 0）。</summary>
        private static float FumbleChaseStart(PlaybackPlay play, FieldPosition who, float fumbleT)
        {
            bool spilled = false;
            foreach (var seg in play.Ball) spilled |= seg.T0 > fumbleT && IsFumbleCarry(play, seg, who);
            if (!spilled || play.Moves == null || !play.Moves.TryGetValue(who, out var segs) || segs == null) return 0f;
            float best = float.PositiveInfinity;
            foreach (var m in segs)
                if (m.T0 >= fumbleT - 1e-4 && m.T0 < best) best = (float)m.T0;
            return float.IsPositiveInfinity(best) ? 0f : best;
        }

        /// <summary>
        /// もたつきのお手玉で流すお手玉の収録（左右）。捕球予定（<see cref="BuildFieldCatchPlan"/>）と同じ
        /// <see cref="SelectFumbleSide"/> で選ぶ＝弾く芝居・起き上がりの尺・グラブの距離がずれない。
        /// </summary>
        private int FumbleSideFor(PlaybackPlay play, HandleBobble bobble)
        {
            foreach (var seg in play.Ball)
                if (seg is EndpointBallSegment { Kind: BallSegmentKind.Roll or BallSegmentKind.Bounce } eb
                    && System.Math.Abs(eb.T1 - bobble.CatchT) < 1e-6)
                    return SelectFumbleSide(play, bobble.Fielder, (float)eb.T1, eb);
            return 0;
        }

        /// <summary>その収録のグラブが届く水平距離[m]＝捕球点を置く距離（<see cref="BuildFieldCatchPlan"/> と同じ式）。</summary>
        private static float AnchorReach(FieldCatchAnchor an)
            => new Vector2(an.GloveX, an.GloveZ).magnitude * CatchReachSlack;

        /// <summary>その野手が時刻 <paramref name="t"/> までに終える移動のうち最後のものの終わり（無ければ負の無限大）。
        /// トンネルで構えに着いた時刻を採る（issue #2285）。</summary>
        private static float ArriveBefore(PlaybackPlay play, FieldPosition who, float t)
        {
            float best = float.NegativeInfinity;
            if (play.Moves != null && play.Moves.TryGetValue(who, out var segs) && segs != null)
                foreach (var m in segs)
                    if (m.T1 <= t + 1e-4 && m.T1 > best) best = (float)m.T1;
            return best;
        }

        /// <summary>
        /// お手玉の左右を**打球の到来方向**で決める（監督決定 2026-08-13。乱数を引かない＝決定論）。
        ///
        /// <para>球がその野手の右手側へ流れていれば <c>Fumble_R</c>、左手側なら <c>Fumble_L</c>（左投げは鏡写し＝逆）。
        /// 「体の向き」は捕球と同じくグラブが球へ向くよう後から回すので、判定は<b>向きに依らない量</b>
        /// ——球の進行方向と「野手→球」の外積の符号——で採る。</para>
        /// </summary>
        private int SelectFumbleSide(PlaybackPlay play, FieldPosition who, float tc, PlaybackBallSegment seg)
        {
            var end = seg.At(seg.T1 - seg.T0);
            var back = seg.At(Mathf.Max(0f, (float)(seg.T1 - seg.T0) - 0.1f));
            var travel = new Vector2((float)(end.X - back.X), (float)(end.Y - back.Y));
            var fp = PlaybackEvaluator.FielderAt(play, who, tc).Pos;
            var toBall = new Vector2((float)(end.X - fp.X), (float)(end.Y - fp.Y));
            if (travel.sqrMagnitude < 1e-8f || toBall.sqrMagnitude < 1e-8f) return 0;
            // 外積 z＞0 … 球は野手から見て**左手側**へ抜けていく（フィールドの (x,z) 系）
            float cross = toBall.x * travel.y - toBall.y * travel.x;
            return cross * ClipSideSign(who) > 0f ? 0 : 1;   // 左投げは収録が裏返る（issue #2966）
        }

        /// <summary>終点からこれ以上離れていたら「誰も捕っていない」[m]。</summary>
        private const float CatchOwnerRadiusM = 2.5f;

        /// <summary>
        /// 捕球の高さ[m]。**engine のタイムラインは「その球がどの高さで捕られたか」を持たない**。
        ///
        /// 実測（2026-08-01）:
        ///   実出力（<c>EndpointBallSegment</c>）の滞空は <c>apex·4u(1−u)</c> ＝ **端点で必ず 0** ＝
        ///     フライを地面で捕ることになる
        ///   モック（<c>PlaybackSamples</c>）の <c>ArcSegment</c> は authored な tEnd で切るので
        ///     逆に **3.02m** で終わる＝身長1.75mでは跳んでも届かない
        /// どちらも「捕球の高さ」ではない。2D俯瞰は高さを描かないので表に出ていなかった。
        ///
        /// 3Dでは**種別から決める**。ここが <b>球の描画位置・グラブIKの狙点・捕球クリップの選択</b> の
        /// 3つを出す唯一の値になる（別々に持つとずれる＝design-18 §4.5-⑨ と同じ掟）。
        /// 水平（XZ）は engine の真値のまま。動かすのは高さだけ。
        /// </summary>
        private static float CatchHeightFor(BallSegmentKind kind)
        {
            switch (kind)
            {
                case BallSegmentKind.Roll: return 0.25f;    // ゴロを捕る＝低い構え
                case BallSegmentKind.Bounce: return 0.85f;  // 弾んだ球＝腰
                default: return 1.40f;                      // 滞空を捕る＝胸から顔の高さ
            }
        }

        /// <summary>
        /// 送球を受ける高さ[m]。塁上の捕球なので胸の帯に置く＝一塁手・三塁手の収録
        /// （実測 gy=1.070/1.088）が選ばれる。engine の送球区間は端点で 1.7m だが、
        /// それは山なりの弦の高さであって「受ける高さ」ではない（打球と同じ事情）。
        /// </summary>
        private const float ThrowCatchHeightM = 1.15f;

        /// <summary>
        /// 送球を捕る収録を、捕る何秒前から流すか（issue #859）。収録の構え〜捕球（Moment）がこれより長いものは
        /// 頭を捨てる。球が見えてから受け手が反応する間（送球の飛ぶ時間の後半）に収める。
        /// </summary>
        private const float ThrowCatchLeadSeconds = 0.45f;

        /// <summary>
        /// 動いたまま捕るゴロで、捕球の収録を捕る何秒前から流すか（issue #2243）。それまでは走りの段で寄る。
        /// 捕球の収録の区間は体が engine の位置で動き続ける（足の運びは収録の根の速さ＝約1m/s）ので、
        /// 6m/s で寄る捕球を Moment（0.64〜0.76s）ぶん流すと体が足の6〜7倍動いて滑って見えた（実測 2026-12-10・58件）。
        /// 捕る形へ屈むのと、グラブの IK（捕る 0.28 秒前から）が間に合う長さにする。
        /// </summary>
        private const float MovingCatchLeadSeconds = 0.30f;

        /// <summary>捕る直前だけ収録を流すゴロの、engine の野手の速さの下限[m/s]（収録の区間の平均。止まって捕る捕球は従来どおり）。</summary>
        private const float MovingCatchSpeedMps = 2.0f;

        /// <summary>
        /// 走りの段から捕球の収録の途中へ移るクロスフェード[s]（位相が対応しない）。退場する走りの足はフェードの間も回す
        /// （<see cref="SetFadeFromSpeed"/>）ので、長いほど足が体に付いていく。捕る1コマ（12fps）前には捕球の形だけになる長さにする
        /// ＝グラブの IK（捕る 0.28 秒前から）が狙う形は捕球の収録のもの。
        /// </summary>
        private const float MovingCatchFadeSeconds = 0.20f;

        /// <summary>直す前（issue #2243 の続き）のフェード[s]。足合わせを切った見比べで使う。</summary>
        private const float MovingCatchFadeSecondsOld = 0.12f;

        /// <summary>
        /// 動いたまま捕るゴロで、捕球の収録を速めて流す倍率の上限（issue #2243）。走りの段の上限（<see cref="LocoSpeedMax"/>）と同じ
        /// ＝これを超えると足の運びが目に見えて早回しになる。
        /// </summary>
        private const float MovingCatchRateMax = LocoSpeedMax;

#if UNITY_EDITOR
        private static bool MovingCatchFootSyncOff => DuelTuning.MovingCatchFootSyncOffForCapture;
        private static float MovingCatchRateMaxNow => MovingCatchFootSyncOff ? 1f
            : DuelTuning.MovingCatchRateMaxOverrideForCapture > 0f ? DuelTuning.MovingCatchRateMaxOverrideForCapture : MovingCatchRateMax;
        private static float MovingCatchFadeNow => MovingCatchFootSyncOff ? MovingCatchFadeSecondsOld
            : DuelTuning.MovingCatchFadeOverrideForCapture > 0f ? DuelTuning.MovingCatchFadeOverrideForCapture : MovingCatchFadeSeconds;
        private static bool MovingCatchClipPickOff => MovingCatchFootSyncOff || DuelTuning.MovingCatchClipPickOffForCapture;
#else
        private static bool MovingCatchFootSyncOff => false;
        private static float MovingCatchRateMaxNow => MovingCatchRateMax;
        private static float MovingCatchFadeNow => MovingCatchFadeSeconds;
        private static bool MovingCatchClipPickOff => false;
#endif

        /// <summary>
        /// 動いたまま捕るゴロで選べる捕球の収録（issue #2243 の続き）。どれも低く捕る（グラブ 0.23〜0.30m）。
        /// <see cref="RootMps"/> は捕る瞬間までの最後の 0.435 秒（＝<see cref="MovingCatchLeadSeconds"/>×上限の倍率。
        /// L90 は収録の頭が 0.36 秒しか無いのでその全部）に収録の根が進む速さ[m/s]、<see cref="MoveDeg"/> はその向き
        /// （**根の向きで測った**体のローカル・yaw の取り方＝前 0°・右が正）。野手はルートモーションを切って置くので、
        /// 収録が体を回す分（RootQ）は絵に出ず、足は体のローカルのこの向きへ運ばれる。
        /// 実測 2026-12-11（<c>DuelMotionSpike.RunMovingCatchProbe</c>・<c>out/duel-stage/moving-catch.tsv</c>）。
        /// </summary>
        private readonly struct MovingCatchClip
        {
            public readonly string Clip;
            public readonly float RootMps, MoveDeg;
            public MovingCatchClip(string clip, float rootMps, float moveDeg) { Clip = clip; RootMps = rootMps; MoveDeg = moveDeg; }
        }

        private static readonly MovingCatchClip[] MovingCatchClips =
        {
            new("AA_Baseball_Defender_Movement_Run_To_Catching_Type02", 1.41f, 16.0f),
            new("AA_Baseball_Defender_Catching_TypeF", 1.56f, -33.5f),
            new("AA_Baseball_Defender_Movement_Run_L90_To_Catching_Type02", 2.99f, -41.2f),
            new("AA_Baseball_Defender_Movement_Run_R90_To_Catching_Type02", 2.41f, 4.7f),
        };

        private static int MovingCatchClipIndex(string clip)
        {
            for (int i = 0; i < MovingCatchClips.Length; i++)
                if (MovingCatchClips[i].Clip == clip) return i;
            return -1;
        }

        private static int FieldCatchAnchorIndex(string clip)
        {
            for (int i = 0; i < FieldCatchAnchors.Length; i++)
                if (FieldCatchAnchors[i].Clip == clip) return i;
            return -1;
        }

        /// <summary>
        /// 動いたまま捕るゴロの捕球の収録を、走る向きと engine の速さで選び直す（issue #2243 の続き）。
        /// 体は engine の位置のまま動く（捕る直前の 0.3 秒で 2〜8m/s）。捕球の収録の足は「根の向き×根の速さ×倍率」で運ばれ、
        /// 体の向きは捕る瞬間にグラブが球の方へ来るよう回す（<see cref="FireDueCatches"/>）ので、足が運ばれる向きは
        /// 「球の向き＋（足の向き − グラブの向き）」になる。これと体の流れの向き・速さの差（接地した足が地面の上を滑る速さ）が
        /// いちばん小さい収録を選ぶ。倍率は体の速さ÷根の速さ（1〜<see cref="MovingCatchRateMax"/>）。
        /// 今の収録が候補（低く捕る4本）でなければ（弾んだ球を胸で捕る等）選び直さない。
        /// </summary>
        /// <param name="toBall">捕る瞬間に体から見た球の向き（球が来る向きの逆）。</param>
        private int SelectMovingCatch(PlaybackPlay play, FieldPosition who, float tc, PlaybackVec fp, Vector2 toBall, int current)
        {
            // 走りながら投げる野手（issue #3288）は、走りから向き直りながら捕る収録
            if (IsRunningCatch(who, tc) && RunningCatchAnchor() is var rc and >= 0) return rc;
            if (MovingCatchClipPickOff || current < 0 || current >= FieldCatchAnchors.Length) return current;
            if (MovingCatchClipIndex(FieldCatchAnchors[current].Clip) < 0 || toBall.sqrMagnitude < 1e-8f) return current;
            var pL = PlaybackEvaluator.FielderAt(play, who, Mathf.Max(0f, tc - MovingCatchLeadSeconds)).Pos;
            var v = new Vector2((float)(fp.X - pL.X), (float)(fp.Y - pL.Y)) / MovingCatchLeadSeconds;
            float speed = v.magnitude;
            if (speed < MovingCatchSpeedMps) return current;
            float mirror = MirrorSign(FielderActor(who));
            // 体の流れの向きを、球の向きからの角（yaw の取り方＝atan2(x, z)・右が正）で
            float flow = Mathf.DeltaAngle(Mathf.Atan2(toBall.x, toBall.y) * Mathf.Rad2Deg, Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg);
            int best = current;
            float bestSlip = float.MaxValue;
            foreach (var c in MovingCatchClips)
            {
                int idx = FieldCatchAnchorIndex(c.Clip);
                if (idx < 0) continue;
                var an = FieldCatchAnchors[idx];
                if (an.Moment <= MovingCatchLeadSeconds + 1e-3f) continue;
                // 捕る直前だけ収録を流す条件（収録を流していた区間の engine の平均の速さ）を、この収録の Moment でも満たすか
                var p0 = PlaybackEvaluator.FielderAt(play, who, Mathf.Max(0f, tc - an.Moment)).Pos;
                if (new Vector2((float)(fp.X - p0.X), (float)(fp.Y - p0.Y)).magnitude / an.Moment < MovingCatchSpeedMps) continue;
                float slip = MovingCatchSlip(c, an, mirror, flow, speed);
                if (slip < bestSlip - 1e-4f) { bestSlip = slip; best = idx; }
            }
            return best;
        }

        /// <summary>
        /// その収録で捕る直前の 0.3 秒に、接地した足が地面の上を滑る速さ[m/s]の見込み（<see cref="SelectMovingCatch"/>）。
        /// 足の運び F（根の速さ×倍率）と体の流れ V の向きの差 d から |V − F| ＝ √(V²＋F²−2VF·cos d)。
        /// </summary>
        private static float MovingCatchSlip(MovingCatchClip c, FieldCatchAnchor an, float mirror, float flowDeg, float speed)
        {
            float glove = Mathf.Atan2(an.GloveX * mirror, an.GloveZ) * Mathf.Rad2Deg;
            float feet = c.MoveDeg * mirror - glove;   // 足が運ばれる向き（球の向きからの角）
            float d = Mathf.DeltaAngle(feet, flowDeg) * Mathf.Deg2Rad;
            float rate = Mathf.Clamp(speed / c.RootMps, 1f, Mathf.Min(MovingCatchRateMaxNow, an.Moment / MovingCatchLeadSeconds));
            float f = c.RootMps * rate;
            return Mathf.Sqrt(Mathf.Max(0f, speed * speed + f * f - 2f * speed * f * Mathf.Cos(d)));
        }

        /// <summary>
        /// 動いたまま捕るゴロの捕球の収録へ移るとき、退場させる走りのクリップ（issue #2243）。いま走りの段か発進を流していれば
        /// それをそのまま回す（null を返す）。守備ビューへ切り替わった直後で、まだ走りの段が付いていない（待機の構えのまま
        /// 体だけ engine の速さで流れている）ときは、その速さに合う前向きの走りの段と倍率を返す＝足が止まったまま滑らない。
        /// </summary>
        private AnimationClip RunClipForLateCatch(FieldPosition pos, Actor a, float t, ref float rate)
        {
            if (_loco.TryGetValue(pos, out var st) && (st.Ladder >= 0 || st.StartClip >= 0)) return null;
            var pa = PlaybackEvaluator.FielderAt(_fieldPlay, pos, Mathf.Max(0f, t - LocoSampleDt)).Pos;
            var pb = PlaybackEvaluator.FielderAt(_fieldPlay, pos, t + LocoSampleDt).Pos;
            float span = Mathf.Max(1e-4f, t + LocoSampleDt - Mathf.Max(0f, t - LocoSampleDt));
            float speed = new Vector2((float)(pb.X - pa.X), (float)(pb.Y - pa.Y)).magnitude / span;
            if (speed < FielderIdleSpeedMps) return null;
            int best = -1;
            float bestErr = float.MaxValue, bestMul = 1f;
            for (int i = 0; i < LocoLadder.Length; i++)
            {
                float m = Mathf.Clamp(speed / LocoLadder[i].VClip, LocoSpeedMin, LocoSpeedMax);
                float err = Mathf.Abs(Mathf.Log(speed / (LocoLadder[i].VClip * m)));
                if (err < bestErr - 1e-4f) { bestErr = err; best = i; bestMul = m; }
            }
            var clip = best >= 0 ? LoadClip(LocoLadder[best].Name) : null;
            if (clip == null) return null;
            rate = bestMul;
            return clip;
        }

        /// <summary>
        /// 動いたまま捕るゴロで捕球の収録を流す倍率（issue #2243）。捕る <see cref="MovingCatchLeadSeconds"/> 秒前→捕球の
        /// engine の野手の速さを、収録の根の速さで割り、1〜上限に収める。根の速さは選べる収録（<see cref="MovingCatchClips"/>）なら
        /// 捕る直前の区間の実測、それ以外は収録全体の平均（<c>AnimationClip.averageSpeed</c> の水平）。
        /// 収録の頭（捕る瞬間の手前）を越えて巻き戻さないよう、Moment÷先行秒でも頭打ちにする。
        /// </summary>
        private static float MovingCatchRateFor(PlaybackPlay play, FieldPosition who, float tc, PlaybackVec fp, FieldCatchAnchor an)
        {
            var clip = LoadClip(an.Clip);
            if (clip == null) return 1f;
            var av = clip.averageSpeed;
            float vClip = new Vector2(av.x, av.z).magnitude;
            // 選べる収録は捕る直前の区間の根の速さで割る（収録全体の平均は捕った後の止まり際まで含めて遅い）
            int mc = MovingCatchClipPickOff ? -1 : MovingCatchClipIndex(an.Clip);
            if (mc >= 0) vClip = MovingCatchClips[mc].RootMps;
            if (vClip < 0.05f) return 1f;
            var pL = PlaybackEvaluator.FielderAt(play, who, Mathf.Max(0f, tc - MovingCatchLeadSeconds)).Pos;
            float vLate = new Vector2((float)(fp.X - pL.X), (float)(fp.Y - pL.Y)).magnitude / MovingCatchLeadSeconds;
            float rate = Mathf.Clamp(vLate / vClip, 1f, MovingCatchRateMaxNow);
            return Mathf.Min(rate, an.Moment / MovingCatchLeadSeconds);
        }

        /// <summary>【撮影専用】守備ビューのカメラを固定する（ルート相対の位置・注視点・縦に収める実寸[m]）。null＝通常のカメラ。</summary>
        public static (Vector3 Pos, Vector3 Look, float FrameH)? FieldCameraOverrideForCapture;

        /// <summary>送球の上下の逸れがこれ[m]以上なら、受け手の捕球の収録を逸れた高さで選び直す（issue #859）。</summary>
        private const float ThrowScatterHeightPickM = 0.15f;

        /// <summary>横の逸れで体を寄せる量がこれを超えたら「逸れを捕る形が絵に出ている」とみなす[m]（issue #979）。</summary>
        private const float ThrowScatterShownBodyShiftM = 0.05f;

        /// <summary>横の逸れがこれ以上なら、体を寄せなくても逸れを追って捕る形が出ているとみなす[m]（issue #979）。</summary>
        private const float ThrowScatterShownLateralM = 0.35f;


        /// <summary>捕球点へ球を寄せ始める時間[s]（捕球の手前）。</summary>
        private const float CatchBallBlendSeconds = 0.30f;

        /// <summary>
        /// 捕球点の高さを収録のグラブの高さから**下げてよい**量[m]（issue #1858）。グラブが球の高さへ下りて迎える
        /// （ゴロは腰を落として地面へ付ける・低いライナーはグラブを下げる）。収録の腕の届かない残りだけ、
        /// 球を engine の高さから上へ持ち上げる＝持ち上がりの上限はこの値の外側だけになる。
        /// </summary>
        internal static float CatchGloveDropMaxM = 0.25f;

        /// <summary>捕球点の高さを収録のグラブの高さから**上げてよい**量[m]（issue #1858）。球が収録のグラブより高いとき。</summary>
        internal static float CatchGloveRiseMaxM = 0.15f;

        /// <summary>
        /// 届かない飛球（issue #1084）を追う向き。<see cref="ApproachAt"/> は走る向きと「野手→落下点」を比べるが、
        /// 届かない野手は落下点へまっすぐ走る（PR #1083 の到着レッグ）ので常に「前」になる。こちらは
        /// **球が飛んでくる向き**と比べる: 球へ向かって走る＝前／球と同じ向きへ走る＝背走（頭を越える）／
        /// 横切る＝球が来る側（左右）。
        /// </summary>
        private CatchApproach MissApproachAt(PlaybackPlay play, FieldPosition pos, float t,
            PlaybackBallSegment seg, double tEnd)
        {
            float ta = Mathf.Max(0f, t - LocoSampleDt), tb = t + LocoSampleDt;
            var pa = PlaybackEvaluator.FielderAt(play, pos, ta).Pos;
            var pb = PlaybackEvaluator.FielderAt(play, pos, tb).Pos;
            var v = new Vector2((float)(pb.X - pa.X), (float)(pb.Y - pa.Y)) / Mathf.Max(1e-4f, tb - ta);
            if (v.magnitude < CatchApproachSpeedMps) return CatchApproach.Still;
            var end = seg.At(tEnd);
            var back = seg.At(System.Math.Max(0.0, tEnd - 0.1));
            var fromBall = new Vector2((float)(back.X - end.X), (float)(back.Y - end.Y));   // 球が来る方
            if (fromBall.sqrMagnitude < 1e-8f) return CatchApproach.Still;
            float ang = Vector2.SignedAngle(v.normalized, fromBall.normalized);
            if (Mathf.Abs(ang) < 45f) return CatchApproach.Forward;
            if (Mathf.Abs(ang) > 135f) return CatchApproach.Back;
            return ang * ClipSideSign(pos) > 0f ? CatchApproach.Left : CatchApproach.Right;   // 左投げは収録が裏返る（issue #2966）
        }

        /// <summary>時刻 t での近づき方（球へ向かって走っているか・横か・後ろか）。</summary>
        private CatchApproach ApproachAt(PlaybackPlay play, FieldPosition pos, float t, PlaybackBall end)
        {
            float ta = Mathf.Max(0f, t - LocoSampleDt), tb = t + LocoSampleDt;
            var pa = PlaybackEvaluator.FielderAt(play, pos, ta).Pos;
            var pb = PlaybackEvaluator.FielderAt(play, pos, tb).Pos;
            var v = new Vector2((float)(pb.X - pa.X), (float)(pb.Y - pa.Y)) / Mathf.Max(1e-4f, tb - ta);
            if (v.magnitude < CatchApproachSpeedMps) return CatchApproach.Still;

            var here = PlaybackEvaluator.FielderAt(play, pos, t).Pos;
            var toBall = new Vector2((float)(end.X - here.X), (float)(end.Y - here.Y));
            if (toBall.sqrMagnitude < 1e-6f) return CatchApproach.Still;
            float ang = Vector2.SignedAngle(v.normalized, toBall.normalized);
            if (Mathf.Abs(ang) < 45f) return CatchApproach.Forward;
            if (Mathf.Abs(ang) > 135f) return CatchApproach.Back;
            // Vector2.SignedAngle は反時計回りが正。フィールドの (x,z) では正＝球が左手側。左投げは収録が裏返るので側も返す
            return ang * ClipSideSign(pos) > 0f ? CatchApproach.Left : CatchApproach.Right;
        }

        /// <summary>
        /// 予定の時刻が来た捕球クリップを流す。**絶対時刻で判定する**（カウントダウンを持たない）＝
        /// 途中の時刻から再生を始めても同じ絵になる。頭出しは <c>t − TStart</c> ぶん。
        /// </summary>
        private void FireDueCatches(float t)
        {
            for (int i = 0; i < _catchEvents.Count; i++)
            {
                var e = _catchEvents[i];
                if (e.Fired && e.Stretch) StepStretchAfterCatch(e, t);
                if (e.Fired && e.UnderFly.On && !e.UnderFly.Settled && t >= e.UnderFly.SettleAt)
                {
                    SettleUnderFly(ref e, t);
                    _catchEvents[i] = e;
                }
                if (e.Fired || t < e.TStart) continue;
                var a = FielderActor(e.Pos);
                var anchor = AnchorOf(e.Kind, e.Anchor);
                var clip = LoadClip(anchor.Clip);
                if (e.SkipClip)
                {
                    // 飛び込みの尻尾に食い込む回収。**クリップは譲る**（倒れたまま掴む絵）が、
                    // 球はこの予定のものなので狙点とIKはそのまま生かす
                    FielderMotion sk;
                    if (!e.BareHand && !e.RunFly && _loco.TryGetValue(e.Pos, out sk))
                    {
                        sk.CatchEvent = i;
                        _loco[e.Pos] = sk;
                    }
                    e.Fired = true;
                    _catchEvents[i] = e;
                    continue;
                }
                if (a != null && clip != null)
                {
                    // ⚠ 頭出しは Max(0,…) で潰さない。TStart が未来なら**まだ来ていない**ので
                    //    上の t < TStart で降りており、ここへ来る時点で t − TStart ≥ 0 が保証されている
                    var endAt = anchor.PostCatchFollowSeconds >= 0f
                        ? anchor.Moment + anchor.PostCatchFollowSeconds : 0f;
                    // 届かなかったときは「押さえ込む」「向き直って構える」を流さない（issue #1075 追記3）
                    bool cutOnMiss = CutsOnMiss(e.Kind, anchor);
                    if (cutOnMiss) endAt = e.WallLeap ? anchor.Moment + WallLeapCutSeconds : anchor.MissEndSeconds;
                    // トンネル（issue #2285）: グラブが一番低い形で止める（捕った後の「胸へ収めて起き上がる」を流さない）
                    bool tunnel = e.Kind == FieldCatchKind.Tunnel;
                    if (tunnel) endAt = anchor.Moment + TunnelClipPastMomentSeconds;
                    // 上下をクリップに持たせる収録（横っ飛び・スライディング）。
                    // ⚠ **頭出しの前に切って、置き直してから入れる**。SeekActor はルートモーションを
                    //    積みながら 0→頭出し位置まで進めるので、入れたまま頭出しすると
                    //    「まだ沈んでいないはずの量」だけ根が下がった状態から始まる
                    SetRootMotion(a, false);
                    a.RootDrivenY = false;
                    // 走りながら掬う外野ゴロ（issue #1079）: 捕った形で止めず収録を最後まで流す＝TypeF は捕った後も
                    // 前へ踏み出し続けるので、engine が勢いのまま運ぶ間（RunOut）に足が動く。最後のコマで送球まで待つ
                    if (e.RunThrough || IsHoldFollow(e)) endAt = clip.length - 1e-3f;
                    float clipRate = e.ClipRate > 0f ? e.ClipRate : 1f;
                    float seek = (t - e.TStart) * clipRate + e.ClipHead;
                    // 再生の頭で、もう捕る直前の区間に入っている（浅い所からの再生）＝つなぎを挟まず捕る瞬間から逆算する
                    if (e.UnderFly.On && t >= e.UnderFly.SettleAt)
                    {
                        seek = Mathf.Min(clip.length - 1e-3f, UnderFlyMoment - (e.TCatch - t));
                        e.UnderFly.Settled = true;
                    }
                    // 走りの段から収録の途中へ入る（動いたまま捕るゴロ・issue #2243）＝位相が対応しないのでクロスフェード。
                    // フェードの間も退場する走りは止めずに、それまでの倍率で足を回す（止めると体だけ 7m/s で流れて足が滑る）
                    float runRate = a.Speed;
                    AnimationClip runFrom = null;
                    if (e.LateClip && !e.AfterWallLeap && !MovingCatchFootSyncOff)
                        runFrom = RunClipForLateCatch(e.Pos, a, t, ref runRate);
                    if (e.LateClip) CrossfadeActorToClip(a, clip, seek, endAt, e.UnderFly.On ? UnderFlyFadeSeconds : e.AfterWallLeap ? WallLeapFadeSeconds : MovingCatchFadeNow, 0f, runFrom);
                    else SetActorClip(a, clip, seek, endAt);
                    a.Speed = clipRate;                 // 走りの倍率を持ち越さない（動いたまま捕るゴロは捕る瞬間まで足を体へ寄せる倍率）
                    // 走りながら掬う外野手（issue #2243 D の続き）は捕った後も engine が勢いのまま運ぶ＝走りへ返すまで同じ倍率で足を回す
                    bool keepRate = e.RunThrough && e.LateClip && !MovingCatchClipPickOff && !RunThroughHandbackOff;
                    if (clipRate != 1f && !keepRate)
                    {
                        a.SpeedSwitchAt = anchor.Moment;   // 捕った後の芝居は収録の速さ
                        a.SpeedAfterSwitch = 1f;
                    }
                    if (e.LateClip && !e.AfterWallLeap && !MovingCatchFootSyncOff) SetFadeFromSpeed(a, runRate);
                    bool holdFollow = IsHoldFollow(e);
                    a.HoldSeconds = cutOnMiss ? (e.WallLeap ? WallLeapHoldSeconds + WallLeapOverlapSeconds : MissHoldSeconds)
                        : tunnel ? TunnelHoldAfterSeconds
                        : e.RunThrough ? RunThroughEndHoldSeconds
                        // 長く持つ内野手は収録を流し切り、最後のコマ（球を胸に収めた形＝送球の収録の頭と同じ）で待つ
                        : holdFollow ? Mathf.Max(CatchHoldSeconds, _holdFollow.Until - _holdFollow.TailEnd) + 0.1f
                        : CatchHoldSeconds;   // 捕った形を見せてから待機へ戻る
                    FielderMotion st;
                    if (_loco.TryGetValue(e.Pos, out st))
                    {
                        st.Ladder = int.MinValue;       // 走りの段の管理から外す（クリップを奪わせない）
                        st.StartClip = -1; st.StartUntil = 0f;   // 発進の途中でも捕球が勝つ
                        // 飛び込み系は**起き上がりまで収録に入っている**（実測: 横っ飛び 2.83s のうち
                        // 捕るのは 0.80s で、残りが着地〜起き上がり。腰の高さが 0.79→0.17→0.72 と戻る）。
                        // 0.35 秒で窓を閉じると走りの段がクリップを奪い、倒れた姿勢から待機へ瞬間移動する
                        // （打ち切りには必ず据え置きを添える＝design-18 §4.5-⑬⑭ と同じ失敗）。
                        // 落球（issue #813）も捕球の収録なので、尻尾まで流すと「捕った形」で立ち続ける＝短く切る
                        // 届かなかった芝居は着地で打ち切って短く据え置く（issue #1075 追記3）
                        st.CatchUntil = holdFollow ? _holdFollow.Until
                            : e.TCatch + (e.RunThrough
                                ? (RunThroughHandbackOff ? clip.length - anchor.Moment + RunThroughEndHoldSeconds : RunThroughHandbackSeconds)
                                : CatchTailSeconds(e));
                        // 頭の上で捕った野手は、胸へ下ろして楽に立つまで流す（送球が来ればそこで替わる）
                        if (e.UnderFly.On) st.CatchUntil = UnderFlyCatchUntil(e, clip);
                        // 半身で受けた中継は、投げるまで胸の前で持つ（構えへ戻さない）
                        if (e.Relay) { st.CatchUntil = e.HoldUntil; a.HoldSeconds = Mathf.Max(CatchHoldSeconds, e.HoldUntil - e.TCatch + 0.1f); }
                        // 跳んだ形は、拾う収録へ替わるまで保つ（先に切れると、走る形へ1コマ戻ってから拾う形へ跳ぶ）
                        if (e.WallLeap) st.CatchUntil += WallLeapOverlapSeconds;
                        // 送球を受けた一塁手は、プレーの終わりまで投球前の構えへ戻さない（この後は投げも動きもしない場面だけ）
                        if (e.Stretch) { st.CatchUntil = float.MaxValue; a.HoldSeconds = float.MaxValue; }
                        // 走りながら投げる野手（issue #3288）: 捕った直後に走りへ返す（収録の速さは捕った後も保つ＝足が体の速さに付いていく）
                        if (IsRunningCatch(e.Pos, e.TCatch)) { st.CatchUntil = e.TCatch + RunningCatchTailSeconds; a.SpeedAfterSwitch = clipRate; }
                        st.CatchEvent = i;
                        // **グラブが球の来る方を向くように体を回す**。走る向きを速度ベクトルへ
                        // 合わせたのと同じ考え方で、今度は合わせる対象がグラブになる。
                        // これが無いと、腕（肩から0.55m）では届かない所へ球があるまま IK が伸び切る
                        // （実測: 野手と球が 0.51m 離れた場面で残差 0.48m）。
                        // ⚠ しきい値は**向きが数値的に決まる下限**まで下げる。0.15 にしていたら
                        //    走り込み捕球（グラブが体の真下＝オフセット 0.112m）が丸ごと外れ、
                        //    狙点だけ「野手→球」の向きに置かれてグラブは走った向きのまま＝残差 0.094m。
                        //    引き寄せた狙点はグラブの居場所そのものなので、**向きを合わせて初めて一致する**
                        // 左投げ（鏡映中・issue #795）はグラブが体の反対側＝横の符号を返す
                        var gh = new Vector2(anchor.GloveX * MirrorSign(a), anchor.GloveZ);
                        float yawGoal = st.Yaw;
                        // 届かない芝居（issue #1084）は走る向きのまま＝球へ向け直さない（向け直すと走る向きと食い違う）
                        if (gh.magnitude > 0.05f && e.Kind != FieldCatchKind.DiveMiss)
                        {
                            var here = PlaybackEvaluator.FielderAt(_fieldPlay, e.Pos, e.TCatch).Pos;
                            // 体を寄せる捕球（issue #782）は、寄せ切った位置から球を向く
                            var toBall = new Vector2(e.Point.x - ((float)here.X + e.BodyShift.x),
                                                     e.Point.z - ((float)here.Y + e.BodyShift.y));
                            if (toBall.sqrMagnitude > 1e-6f)
                                yawGoal = Mathf.Atan2(toBall.x, toBall.y) * Mathf.Rad2Deg
                                          - Mathf.Atan2(gh.x, gh.y) * Mathf.Rad2Deg;
                        }
                        // **捕りながら的へ開く**（監督決定 2026-08-06・issue #505 ②）。engine の時計では
                        // 捕球と送球が同じ瞬間（実測: 送球の TFire は5本とも捕球時刻ちょうど）なので、
                        // 捕ってから回すと 51〜173° を1コマで反転することになる（実測。絵は瞬間移動）。
                        // 実物の内野手と同じく**捕る前から体を的へ開いておく**。開ける量はグラブが
                        // ずれる量で頭打ちにする＝グラブは球の位置に居なければならない（上の掟）
                        if (e.Relay) yawGoal = e.RelayYawDeg;   // 体は半身・グラブは腕だけで球へ運ぶ（逸れた分へ体を向けない・issue #3642）
                        // 「オーライ」と手を広げて待つ野手は、捕るまで球に正対する（開いておくと、横を向いたまま1秒以上手を広げていた・issue #3680）
                        else if (!(_fc.On && _fc.Who == e.Pos && Mathf.Approximately(_fc.TCatch, e.TCatch))) yawGoal += PreOpenTowardThrow(e.Pos, e.TCatch, yawGoal, gh.magnitude);
                        if (e.LateClip || e.Relay)
                        {
                            // 走ってきた向きから、捕る1コマ前までに回し切る（一度に跳ばない・issue #2243）。
                            // 捕球の区間の回頭（送球の残りの回頭と同じ経路）に任せる
                            float turnBy = e.Relay ? RelayTurnBy(e.TCatch - t) : Mathf.Max(1f / PoseFps, e.TCatch - 1f / PoseFps - t);
                            if (!st.Started)
                            {
                                // 守備ビューの最初のコマで発火したときは Yaw が初期値0°（センター向き）のまま＝
                                // 走る向き（無ければ捕る向き）から回し始める（issue #3008）
                                var p0 = PlaybackEvaluator.FielderAt(_fieldPlay, e.Pos, t).Pos;
                                var p1 = PlaybackEvaluator.FielderAt(_fieldPlay, e.Pos, t + 0.05f).Pos;
                                float mx = (float)(p1.X - p0.X), mz = (float)(p1.Y - p0.Y);
                                st.Yaw = (mx * mx + mz * mz) > 1e-4f ? Mathf.Atan2(mx, mz) * Mathf.Rad2Deg : yawGoal;
                            }
                            // 声をかける野手は、着いたらすぐ球のほうへ向き直る（横を向いたまま手を広げると、本塁側からは棒に見える）
                            if (_fc.On && _fc.Who == e.Pos) turnBy = Mathf.Min(turnBy, Mathf.Clamp(Mathf.Abs(Mathf.DeltaAngle(st.Yaw, yawGoal)) / FcTurnDegPerSec, 0.2f, 0.6f));
                            st.ThrowYawTo = yawGoal;
                            st.ThrowYawRate = Mathf.Abs(Mathf.DeltaAngle(st.Yaw, yawGoal)) / turnBy;
                        }
                        else st.Yaw = yawGoal;
                        // 向きを書き込んだ＝以後は上限つきで回す（立てないと窓が明けたコマで目標へ1コマで跳ぶ・issue #3008）
                        st.Started = true;
                        _loco[e.Pos] = st;
                        var catchPos = PlaybackEvaluator.FielderAt(_fieldPlay, e.Pos, t).Pos;
                        var catchEntry = EntryOffsetAt(st, t);
                        PlaceFielder(a, (float)catchPos.X + catchEntry.x, (float)catchPos.Y + catchEntry.y, st.Yaw);
                        // 足が地面に載った状態で置き直してから、上下をクリップへ渡す（横位置と向きは
                        // これまでどおり毎コマ engine が置く＝ルートモーションの XZ は捨てられる）
                        if (anchor.RootDrivenY && a.Animator != null)
                        {
                            a.RootDrivenY = true;
                            SetRootMotion(a, true);
                        }
                    }
                }
                e.Fired = true;
                _catchEvents[i] = e;
                _lastFiredClip = anchor.Clip;
                _lastFiredAt = e.TCatch;
                _lastFiredKind = e.Kind;
                _lastFiredPos = e.Pos;
            }
        }

        /// <summary>
        /// このプレーのタッチアウトを洗い出して予定表にする（issue #489）。
        ///
        /// 対象は「フォースでないアウト」＝走者側が <see cref="ArriveSlideOut"/>（滑ってアウト）を
        /// 選ぶ条件とまったく同じ（<see cref="SelectArrive"/>）。片方だけ足すと、滑る走者に
        /// 棒立ちの野手／立ったままの走者にタッチする野手、という**噛み合わない絵**になる。
        /// 一塁到達は駆け抜け（<see cref="IsBatterArrivingAtFirst"/>）で常に別経路＝ここでは扱わない
        /// ＝#448② の「一塁封殺はタッチの芝居を出さない」も自動的に維持される。
        ///
        /// タッチする野手は**推定しない**で捕球の予定表から引く。送球の受け手は
        /// <see cref="BuildFieldCatchPlan"/> が <c>ToRole</c>（seam E1）で確定させており、
        /// 最近傍で当て直すと併塁の場面で取り違える（同メソッドの注記と同じ理由）。
        /// </summary>
        private void BuildFieldTagPlan(PlaybackPlay play)
        {
            _tagEvents.Clear();
            _tagRateMax = 0f;
            _tagCount = 0;
            if (play?.Runners == null) return;

            // 同じ捕球で2人にタッチする（本塁のダブルタッチアウト・issue #984）とき、逸れを捕る形を見せるのは
            // 1人目だけ。2人目は球を持ったまま向き直るだけ＝逸れの遅れをもう一度足さない。
            // 走者は先行→後続の順に並ぶ（engine の RunnerMove の順）ので、先に見た方が1人目。
            var catchesUsedForTag = new HashSet<int>();
            for (int ri = 0; ri < play.Runners.Count; ri++)
            {
                var r = play.Runners[ri];
                float t1;
                bool outAtEnd, closeCall, force;
                if (!RunnerFinal(r, out t1, out outAtEnd, out closeCall, out force, out _)) continue;
                if (force) continue;                           // フォースのアウトは演技を変えない（#417）
                if (IsBatterArrivingAtFirst(r)) continue;      // 一塁は常に駆け抜け（#443）

                var last = r.Segs[r.Segs.Count - 1];
                var bag = new Vector2((float)last.To.X, (float)last.To.Y);
                // 本塁のセーフで球が走者より先に着いた（issue #1870 案C）: 判定はタッチ完了（捕球＋タッチ秒）で見るので、
                // 捕手はタッチにいくが走者の到着に間に合わない。それ以外のセーフはタッチの芝居を作らない。
                // 盗塁のセーフも同じ（issue #3608）: 受け手は必ずタッチに行く。球が走者より後に着いても、捕ってそのまま触りに行く。
                bool lateTag = !outAtEnd;
                bool stealTag = lateTag && AlwaysSlides(r);
                if (lateTag && !stealTag && bag.magnitude > HomeBagRadiusM) continue;

                // その塁で球を受けた野手を捕球の予定表から引く（時刻が t1 に最も近いもの）。
                int best = -1;
                float bestDt = float.MaxValue;
                for (int i = 0; i < _catchEvents.Count; i++)
                {
                    var c = _catchEvents[i];
                    if (!HoldsBall(c.Kind)) continue;          // 球を持っていない＝タッチしにいけない
                    if (c.TCatch > t1 + (stealTag ? StealLateCatchSeconds : 1e-3f)) continue;   // タッチより後に捕る球は関係ない
                    if (lateTag && !stealTag && c.TCatch >= t1) continue;   // セーフで球が走者より後なら、タッチにいく間が無い
                    var d = new Vector2(c.Point.x, c.Point.z) - bag;
                    if (!c.OffLine && d.magnitude > TagReceiverRadiusM) continue;   // 横へそれた本塁の送球は遠くで捕ってから戻る（issue #3550）
                    float dtc = Mathf.Abs(t1 - c.TCatch);
                    if (dtc < bestDt) { bestDt = dtc; best = i; }
                }
                if (best < 0) continue;                        // 誰も受けていない塁でのアウトは芝居を作らない

                var recv = _catchEvents[best];
                bool firstTagOnCatch = catchesUsedForTag.Add(best);
                // 球を持ってからタッチまでの猶予。足りなければ再生倍率で詰める（頭出しは負にしない）。
                float avail = Mathf.Max(1e-3f, t1 - recv.TCatch);
                float tTag = t1, tagStart, rate, head = 0f;
                if (recv.HomeTagSeconds > 0f && firstTagOnCatch)
                {
                    // 本塁のタッチの送球（issue #3550）: タッチの秒は判定がその1本に使った値。アウトは走者が着く瞬間、セーフは間に合わなかった瞬間に触れる。
                    if (lateTag)
                    {
                        tTag = recv.TCatch + recv.HomeTagSeconds;
                        if (tTag <= t1) continue;
                    }
                    // 捕手の芝居は PlanHomeTag が決める（issue #3555）。ここの収録の窓は、その対象にならないときの控え
                    float window = tTag - recv.TCatch - HomeTagShowSeconds;
                    window = Mathf.Clamp(window, 0.12f, DefenderTagOut.Moment);
                    rate = Mathf.Clamp(DefenderTagOut.Moment / window, 1f, HomeTagMaxRate);
                    tagStart = tTag - window;
                    head = Mathf.Max(0f, DefenderTagOut.Moment - window * rate);
                    _tagRateMax = Mathf.Max(_tagRateMax, rate);
                }
                else if (stealTag)
                {
                    // 盗塁のセーフ: 捕る形を見せてから触りに行く。判定のタッチ秒（0.22秒）に合わせると、捕る前にしゃがみ始めて球が頭の上に浮く。
                    // もう間に合わないタッチなので、遅れても判定と食い違わない（走者の到着より後になるのは Max で必ず守る）
                    rate = StealLateTagRate;
                    float runUp = DefenderTagOut.Moment / rate, show = recv.ScatterShown ? DuelTuning.ScatterTagShowSeconds : HomeTagShowSeconds;
                    tTag = Mathf.Max(recv.TCatch + show + runUp, t1 + HomeTagShowSeconds);
                    if (ThrowsSoonAfter(play, recv.Pos, recv.TCatch, tTag + TagHoldSeconds)) continue;   // すぐ次へ投げるなら、触りに行かない
                    tagStart = tTag - runUp;
                    _tagRateMax = Mathf.Max(_tagRateMax, rate);
                }
                else if (lateTag)
                {
                    // タッチの瞬間＝捕球＋判定のタッチ秒。走者の到着より後でなければ（＝間に合う）芝居を作らない。
                    tTag = recv.TCatch + HomeTagSecondsF;
                    if (tTag <= t1) continue;
                    rate = Mathf.Clamp(DefenderTagOut.Moment / HomeTagSecondsF, 1f, TagMaxRate);
                    tagStart = tTag - DefenderTagOut.Moment / rate;
                    _tagRateMax = Mathf.Max(_tagRateMax, DefenderTagOut.Moment / HomeTagSecondsF);
                }
                else if (recv.ScatterShown && firstTagOnCatch)
                {
                    // 逸れを捕る形を見せてからタッチへ移る（issue #979）。タッチの収録で上書きすると、捕る形が
                    // 絵に出る前に消える（猶予は TagSeconds＝盗塁0.22s・三塁0.22s 程度しかなく、倍率を上げて詰めると捕球の前から始まる）。
                    // ① タッチの瞬間を、判定が加えた「逸れの遅れ」ぶん後ろへずらす（案b）
                    // ② それでも捕る形を見せる秒が足りなければ、収録の頭を捨てて短くつなぐ（案a・倍率は等速のまま）
                    float window = Mathf.Max(avail + recv.ScatterRecoverySeconds,
                        DuelTuning.ScatterTagShowSeconds + DuelTuning.ScatterTagRunUpSeconds);
                    tTag = recv.TCatch + window;
                    float runUp = Mathf.Min(DefenderTagOut.Moment, window - DuelTuning.ScatterTagShowSeconds);
                    rate = 1f;
                    tagStart = tTag - runUp;
                    head = DefenderTagOut.Moment - runUp;
                    _tagRateMax = Mathf.Max(_tagRateMax, 1f);
                }
                else
                {
                    rate = Mathf.Clamp(DefenderTagOut.Moment / avail, 1f, TagMaxRate);
                    tagStart = t1 - DefenderTagOut.Moment / rate;
                    _tagRateMax = Mathf.Max(_tagRateMax, DefenderTagOut.Moment / avail);
                }
                _tagCount++;

                var stand = PlaybackEvaluator.FielderAt(play, recv.Pos, tTag).Pos;
                float gap = new Vector2(bag.x - (float)stand.X, bag.y - (float)stand.Y).magnitude;

                bool homeOut = outAtEnd && recv.HomeTagSeconds > 0f && bag.magnitude <= HomeBagRadiusM;
                // 盗塁は、滑り込んでくる足の側へグラブを出す（ベースの中心を向くと、反対側へ伸ばす絵になる）
                var touchAt = AlwaysSlides(r) ? bag + StealSide(last) * StealContactM : bag;
                _tagEvents.Add(new FieldTagEvent
                {
                    Pos = recv.Pos,
                    TTag = tTag,
                    TStart = tagStart,
                    Rate = rate,
                    Head = head,
                    Shifted = tTag - t1,
                    // 本塁のアウトは、ベースの手前（走者の来る側）で触る
                    RunnerAt = homeOut ? new Vector3(-HomeOutContactM * 0.7071f, 0f, HomeOutContactM * 0.7071f) : new Vector3(touchAt.x, 0f, touchAt.y),
                    HomeOut = homeOut, Caught = outAtEnd, Runner = ri, RunnerT1 = t1,
                    TCatch = recv.TCatch,
                    GapM = gap,
                });
            }
        }

        /// <summary>タッチの秒を持つ送球が狙う塁の位置（本塁は原点・盗塁は滑り込む走者の行き先）。</summary>
        private static Vector2 TagBagOf(PlaybackPlay play, EndpointBallSegment thr)
        {
            if (thr.ToBase is "second" or "third" && play.Runners != null)
                foreach (var r in play.Runners) foreach (var s in r.Segs) if (s.Slide) return new Vector2((float)s.To.X, (float)s.To.Y);
            return Vector2.zero;
        }

        /// <summary>その野手が、捕ってから <paramref name="until"/> までに次の送球をするか。</summary>
        private static bool ThrowsSoonAfter(PlaybackPlay play, FieldPosition pos, float tCatch, float until)
        {
            foreach (var b in play.Ball)
                if (b is EndpointBallSegment { Kind: BallSegmentKind.Throw } && b.FromRole == pos && b.T0 >= tCatch - 1e-3f && b.T0 < until) return true;
            return false;
        }

        /// <summary>
        /// 予定の時刻が来たタッチクリップを流す。捕球（<see cref="FireDueCatches"/>）と同じく
        /// **絶対時刻で判定する**＝途中の時刻から再生を始めても同じ絵になる。
        /// </summary>
        private void FireDueTags(float t)
        {
            for (int i = 0; i < _tagEvents.Count; i++)
            {
                var e = _tagEvents[i];
                if (e.Fired || t < e.TStart) continue;
                var a = FielderActor(e.Pos);
                var clip = LoadClip(DefenderTagOut.Clip);
                if (a != null && clip != null)
                {
                    // 頭出しは Max(0,…) で潰さない（上の t < TStart で降りている＝必ず 0 以上）
                    SetActorClip(a, clip, (t - e.TStart) * e.Rate + e.Head,
                        DefenderTagOut.Moment + TagHoldSeconds * e.Rate);
                    a.Speed = e.Rate;
                    a.HoldSeconds = TagHoldSeconds;
                    FielderMotion st;
                    if (_loco.TryGetValue(e.Pos, out st))
                    {
                        st.Ladder = int.MinValue;      // 走りの段にクリップを奪わせない
                        st.CatchEvent = -1;            // 捕球の後始末に畳ませない（この窓はタッチが持つ）
                        st.ThrowYawRate = 0f;          // 送球の回頭は畳む（もう投げない）
                        st.CatchUntil = e.TTag + TagHoldSeconds;
                        // **グラブが走者の方を向くように体を回す**（捕球でグラブを球へ向けたのと同型）。
                        // これが無いと、伸ばした腕が走者と無関係な方向を指したままになる。
                        // 左投げ（鏡映中・issue #795）はグラブが体の反対側＝横の符号を返す
                        var gh = new Vector2(DefenderTagOut.GloveX * MirrorSign(a), DefenderTagOut.GloveZ);
                        var here = PlaybackEvaluator.FielderAt(_fieldPlay, e.Pos, e.TTag).Pos;
                        var toRunner = new Vector2(e.RunnerAt.x - (float)here.X,
                                                   e.RunnerAt.z - (float)here.Y);
                        if (gh.magnitude > 0.05f && toRunner.sqrMagnitude > 1e-6f)
                            st.Yaw = Mathf.Atan2(toRunner.x, toRunner.y) * Mathf.Rad2Deg
                                     - Mathf.Atan2(gh.x, gh.y) * Mathf.Rad2Deg;
                        st.Started = true;
                        _loco[e.Pos] = st;
                        PlaceFielder(a, (float)here.X, (float)here.Y, st.Yaw);
                    }
                }
                e.Fired = true;
                _tagEvents[i] = e;
            }
        }

        /// <summary>
        /// このあと投げるなら、捕球の向きを**開けるだけ的へ開く**（issue #505 ②・折衷案）。
        ///
        /// 返すのは開く角度[度]（＝捕球の向きへの加算）。開ける上限はグラブがずれる量で決める:
        /// 体を Δ 回すとグラブは <c>|gh|·2sin(Δ/2)</c> だけ動く。これが
        /// <see cref="DuelTuning.FieldCatchOpenBudgetM"/> を超えない範囲までしか開かない
        /// ＝**グラブは球の位置に居なければならない**（<c>FireDueCatches</c> の掟）を壊さない。
        ///
        /// 帰結（実測のグラブオフセットから）: 走り込み捕球（|gh|=0.112m）は上限が 180°＝
        /// 6-3 や 6-4-3 の前half は**丸ごと開き切る**。一塁手型（|gh|=0.768m）は 19° しか開けない
        /// ので、残りは <see cref="FireDueThrows"/> がワインドアップの間に回す。
        /// </summary>
        private float PreOpenTowardThrow(FieldPosition pos, float tCatch, float baseYaw, float gloveOffsetM)
        {
            // フェンスの跳ね返りは、フェンス側を向いて捕ってから振り返る（issue #2395）
            if (pos == _caromRole && Mathf.Abs(tCatch - _caromCatchAt) < 1e-3f) return 0f;
            float want = 0f, bestFire = float.MaxValue;
            foreach (var e in _throwEvents)
            {
                if (e.From != pos) continue;
                if (e.TFire < tCatch - 1e-3f || e.TFire > tCatch + DuelTuning.FieldCatchOpenLeadSeconds) continue;
                if (e.TFire >= bestFire) continue;   // 同じ野手が続けて投げるなら一番早いほうに合わせる
                bestFire = e.TFire;
                want = Mathf.DeltaAngle(baseYaw, e.Yaw);
            }
            if (bestFire > float.MaxValue * 0.5f) return 0f;

            float cap = gloveOffsetM <= 1e-3f
                ? 180f
                : 2f * Mathf.Asin(Mathf.Clamp01(DuelTuning.FieldCatchOpenBudgetM / (2f * gloveOffsetM))) * Mathf.Rad2Deg;
            float open = Mathf.Clamp(want, -cap, cap);
            _catchOpenMax = Mathf.Max(_catchOpenMax, Mathf.Abs(open));
            return open;
        }

        private float _catchOpenMax;

        // ── フェンスの跳ね返りを処理する外野手（issue #2395） ──
        private FieldPosition? _caromRole;
        private float _caromHitAt, _caromCatchAt;
        private PlaybackVec _caromHitPoint;
        /// <summary>捕ってから振り返り始めた時刻（まだなら NaN）と、振り返る角度[度]。</summary>
        private float _caromTurnT0 = float.NaN, _caromTurnDeg;

        /// <summary>跳ね返りを捕ってから、送球の閉じた構えの向きへ振り返るのにかける秒。</summary>
        private const float CaromTurnSeconds = 0.3f;

        /// <summary>振り返りの回る速さ[度/秒]。<see cref="CaromTurnSeconds"/> をかけて回し、過ぎたら通常の速さに返す。純関数。</summary>
        internal static float CaromTurnRate(float turnDeg, float sinceTurn, float normalRate)
            => sinceTurn < CaromTurnSeconds ? Mathf.Min(normalRate, turnDeg / CaromTurnSeconds) : normalRate;

        /// <summary>球がフェンスに当たる何秒前からフェンス側を向いて待つか。</summary>
        private const float CaromWatchLeadSeconds = 0.5f;

        /// <summary>跳ね返りを処理する外野手と、その捕球の時刻を控える（捕球の予定を組み終えてから呼ぶ）。</summary>
        private void PlanCaromWatch(PlaybackPlay play)
        {
            _caromRole = null;
            _caromTurnT0 = float.NaN;
            if (play.FenceHitAt is not { } hitAt || play.FenceHitPoint is not { } hit) return;
            float best = float.PositiveInfinity;
            foreach (var e in _catchEvents)
            {
                if (!IsOutfield(e.Pos) || e.TCatch < (float)hitAt - 1e-3f || e.TCatch >= best) continue;
                best = e.TCatch;
                _caromRole = e.Pos;
            }
            _caromHitAt = (float)hitAt;
            _caromHitPoint = hit;
            _caromCatchAt = best;
        }

        /// <summary>時刻 t ちょうどに始まる打球の区間（送球以外）があるか。</summary>
        private static bool HasSegmentFrom(PlaybackPlay play, double t)
        {
            foreach (var s in play.Ball)
                if (System.Math.Abs(s.T0 - t) < 1e-3 && !(s is EndpointBallSegment { Kind: BallSegmentKind.Throw })) return true;
            return false;
        }

        /// <summary>跳ね返りを捕る収録の近づき方。走っていれば前へ走り込む形、止まりかけならその場で掬う形＝どちらも体の正面で捕る。</summary>
        private static CatchApproach CaromApproach(float speedMps)
            => speedMps >= CaromRunInMps ? CatchApproach.Forward : CatchApproach.Still;

        private const float CaromRunInMps = 1.5f;

        /// <summary>その野手の時刻 t の速さ[m/s]（engine の位置の差分）。</summary>
        private static float SpeedOf(PlaybackPlay play, FieldPosition pos, float t)
        {
            const float h = 0.05f;
            var a = PlaybackEvaluator.FielderAt(play, pos, t - h).Pos;
            var b = PlaybackEvaluator.FielderAt(play, pos, t + h).Pos;
            return new Vector2((float)(b.X - a.X), (float)(b.Y - a.Y)).magnitude / (2f * h);
        }

        /// <summary>【テスト用】跳ね返りを捕る収録で、グラブを球へ向けたとき体が球の方角から何度ずれるか（どの速さでも最大）。</summary>
        internal static float CaromBodyOffsetDegForTest(float speedMps)
        {
            var an = FieldCatchAnchors[SelectFieldCatch(CatchHeightFor(BallSegmentKind.Roll), CaromApproach(speedMps))];
            return Mathf.Abs(Mathf.Atan2(an.GloveX, an.GloveZ) * Mathf.Rad2Deg);
        }

        /// <summary>
        /// 跳ね返りを待つ外野手の向き[度]＝球が当たった点の方角。当たる <see cref="CaromWatchLeadSeconds"/> 秒前から捕るまで。
        /// 当たった点のすぐそばに居て方角が決まらないときは、本塁から見て奥（フェンス側）。純関数。
        /// </summary>
        internal static bool TryCaromWatchYaw(float hitAt, PlaybackVec hit, float catchAt, PlaybackVec here, float t, out float yaw)
        {
            yaw = 0f;
            if (t < hitAt - CaromWatchLeadSeconds || t >= catchAt) return false;
            var to = new Vector2((float)(hit.X - here.X), (float)(hit.Y - here.Y));
            if (to.magnitude < 0.5f) to = new Vector2((float)here.X, (float)here.Y);
            yaw = Mathf.Atan2(to.x, to.y) * Mathf.Rad2Deg;
            return true;
        }

        /// <summary>
        /// この野手が「もうすぐ投げる」なら、その的の方角[度]を返す（issue #505 ②）。
        /// 球を持って待つ場面で本塁向きへ流し戻されるのを防ぐ＝的を向いたまま待たせる。
        /// </summary>
        private bool TryPendingThrowYaw(FieldPosition pos, float t, out float yaw)
        {
            yaw = 0f;
            float best = float.MaxValue;
            foreach (var e in _throwEvents)
            {
                if (e.Fired || e.From != pos) continue;
                if (e.TFire < t || e.TFire > t + DuelTuning.FieldCatchOpenLeadSeconds) continue;
                if (e.TFire >= best) continue;
                best = e.TFire;
                yaw = e.Yaw;
            }
            return best < float.MaxValue * 0.5f;
        }

        /// <summary>
        /// 本塁打のとき、外野手が見送る先＝球が最後に止まる点（スタンドに当たって止まる点・engine 座標）。
        /// 本塁打でなければ null（issue #921）。
        /// </summary>
        private PlaybackVec? _hrWatchPoint;


        private static PlaybackVec? HomeRunWatchPoint(PlaybackPlay play)
        {
            if (!IsHomeRun(play) || play.Ball == null || play.Ball.Count == 0) return null;
            double end = 0;
            foreach (var s in play.Ball) if (s.T1 > end) end = s.T1;
            var b = PlaybackEvaluator.BallAt(play, end);
            return b.HasValue ? new PlaybackVec(b.Value.X, b.Value.Y) : null;
        }

        /// <summary>
        /// 走りの向き（背走・見ながら走る・前向き）を選ぶときに「見ている先」とする点（issue #921）。
        /// 通常はいまの球。本塁打の外野手だけは**落ちる先**＝フェンスへ下がる間も前を向いて走る。
        /// いまの球だと、まだ本塁側を飛んでいる球を正面に見る背走が選ばれ、
        /// こちらを向いて下がってからフェンスへ振り向く絵になる（実測: 背走の2秒間、本塁から17〜19°）。
        /// </summary>
        private PlaybackVec? LookTargetOf(PlaybackPlay play, FieldPosition pos, double t)
        {
            if (WatchingHomeRun(pos)) return _hrWatchPoint;
            var b = PlaybackEvaluator.BallAt(play, t);
            return b.HasValue ? new PlaybackVec(b.Value.X, b.Value.Y) : (PlaybackVec?)null;
        }

        /// <summary>この野手が本塁打を見送る役か（本塁打の打球で、外野手）。</summary>
        private bool WatchingHomeRun(FieldPosition pos) => _hrWatchPoint.HasValue && IsOutfield(pos);

        /// <summary>見送るときの待機＝低い構え（内野の待機と同じ収録）。</summary>
        private AnimationClip HomeRunWatchIdleClip() => LoadClip(InfielderIdleClipName);

        /// <summary>本塁打を見送る外野手の向き[度]＝見送る先の方向（issue #921）。</summary>
        private bool TryHomeRunWatchYaw(FieldPosition pos, PlaybackVec here, out float yaw)
        {
            yaw = 0f;
            if (!WatchingHomeRun(pos)) return false;
            var p = _hrWatchPoint.Value;
            var to = new Vector2((float)(p.X - here.X), (float)(p.Y - here.Y));
            if (to.magnitude < FacingMinBallDistM) return false;
            yaw = Mathf.Atan2(to.x, to.y) * Mathf.Rad2Deg;
            return true;
        }

        // ---- 本塁打の一周の間の待機（issue #978・監督決定「A＋向き1」2026-11-15） ----------------
        //
        // 球がスタンドで止まった（死んだ）少し後から、野手を「構え」→「立って待つ」へ替える。
        // 収録・頭出し・切り替え時刻・振り返る時刻は**守備位置から決定論で引く**（乱数を使わない＝
        // 同じ試合を再生し直すと同じ絵）。投手も他の野手と同じ待ち姿勢（うなだれない）。
        // 飛んでいる間の見送り（#921）は触らない＝ここが効くのは球が死んだ後の時刻だけ。

        /// <summary>立って待つ収録（購入パック）。守備位置ごとに Type01〜04 を振り分ける。</summary>
        public static readonly string[] PostHomeRunIdleClipNames =
        {
            "AA_Baseball_Defender_Standing_Idle_Loop_Type01",
            "AA_Baseball_Defender_Standing_Idle_Loop_Type02",
            "AA_Baseball_Defender_Standing_Idle_Loop_Type03",
            "AA_Baseball_Defender_Standing_Idle_Loop_Type04",
        };

        /// <summary>
        /// 守備位置ごとの割り当て（<see cref="AllFieldPositions"/> と同じ並び: 投・捕・一・二・三・遊・左・中・右）。
        /// 隣り合う守備位置（同じ画角に並ぶ人）で収録が重ならないように並べてある。**絵で決める値**。
        /// </summary>
        private static readonly int[] PostHrClipIndex = { 1, 2, 3, 0, 2, 3, 1, 0, 2 };
        /// <summary>頭出しの位置（収録の長さに対する比）。同じ収録でも動きが揃わないようにずらす。</summary>
        private static readonly float[] PostHrPhase = { 0.10f, 0.55f, 0.30f, 0.80f, 0.45f, 0.05f, 0.65f, 0.25f, 0.90f };
        /// <summary>球が死んでから立って待つへ替えるまで[s]（0.5〜1.0を守備位置でずらす。監督決定の既定案）。</summary>
        private static readonly float[] PostHrDelay = { 0.55f, 0.80f, 0.95f, 0.65f, 0.75f, 0.60f, 0.85f, 0.70f, 0.90f };
        /// <summary>外野手が立ってから着弾点を見続ける秒数[s]。その後で打者走者の方へ振り返る（左・中・右）。</summary>
        private static readonly float[] PostHrOutfieldLookHold = { 1.0f, 1.4f, 0.8f };

        /// <summary>待機中に体を回す速さ[度/秒]。走りの回頭（540°/s）より遅く、その場で向き直る程度。</summary>
        private const float PostHrYawRateDegPerSec = 160f;
        /// <summary>目で追う先とのずれがこれを超えたら体を回し始め、<see cref="PostHrTurnStopDeg"/> 未満で止める[度]。</summary>
        private const float PostHrTurnStartDeg = 35f;
        private const float PostHrTurnStopDeg = 4f;

        /// <summary>本塁打の球が死ぬ時刻（プレーの時計）。本塁打でなければ +∞。</summary>
        private float _hrDeadT = float.PositiveInfinity;

        private static int FieldIndexOf(FieldPosition pos) => System.Array.IndexOf(AllFieldPositions, pos);

        /// <summary>本塁打の球が死ぬ時刻＝スタンドに当たって跳ね終わる時刻（当たらなければ engine の打球区間の終わり）。</summary>
        private float HomeRunDeadTime(PlaybackPlay play)
        {
            if (!IsHomeRun(play) || play.Ball == null || play.Ball.Count == 0) return float.PositiveInfinity;
            if (_hrHit) return _hrHitT + DuelTuning.StandHopSeconds;
            double end = 0;
            foreach (var s in play.Ball) if (s.T1 > end) end = s.T1;
            return (float)end;
        }

        /// <summary>時刻 t のこの野手が「本塁打の一周を立って待つ」段にいるか。</summary>
        private bool InPostHomeRunIdle(FieldPosition pos, float t)
        {
            if (float.IsPositiveInfinity(_hrDeadT)) return false;
            int i = FieldIndexOf(pos);
            return i >= 0 && t >= _hrDeadT + PostHrDelay[i];
        }

        private AnimationClip PostHomeRunIdleClip(FieldPosition pos)
        {
            int i = FieldIndexOf(pos);
            return i < 0 ? null : LoadClip(PostHomeRunIdleClipNames[PostHrClipIndex[i]]);
        }

        private static float PostHomeRunIdlePhase(FieldPosition pos)
        {
            int i = FieldIndexOf(pos);
            return i < 0 ? 0f : PostHrPhase[i];
        }

        /// <summary>
        /// 待機中に向く先[度]。外野手は立ってから少しの間は着弾点、その後は打者走者。内野手（投手・捕手を含む）は
        /// 最初から打者走者を目で追う。打者走者が近すぎる・居ないときは今の向きのまま。
        /// </summary>
        private float PostHomeRunFacingYaw(FieldPosition pos, PlaybackVec here, float t, float curYaw)
        {
            int i = FieldIndexOf(pos);
            if (IsOutfield(pos) && i >= 0)
            {
                float lookUntil = _hrDeadT + PostHrDelay[i] + PostHrOutfieldLookHold[i - 6];
                if (t < lookUntil && TryHomeRunWatchYaw(pos, here, out var watchYaw)) return watchYaw;
            }
            var br = BatterRunnerAt(t);
            if (br.HasValue)
            {
                var to = new Vector2((float)(br.Value.X - here.X), (float)(br.Value.Y - here.Y));
                if (to.magnitude >= FacingMinBallDistM) return Mathf.Atan2(to.x, to.y) * Mathf.Rad2Deg;
            }
            return curYaw;
        }

        /// <summary>【撮影ハーネス用】本塁打の球が死ぬ時刻（本塁打でなければ +∞。issue #978）。</summary>
        public float HomeRunDeadTimeForCapture => _hrDeadT;

        /// <summary>
        /// 【撮影ハーネス用】野手9人のいまのクリップ・クリップ内時刻・向き（issue #978）。
        /// 「全員同じ収録・同じ位相・同じ向き」になっていないかは静止画では読み切れないので数で見る。
        /// </summary>
        public string FielderIdleDiagForCapture()
        {
            var sb = new StringBuilder();
            foreach (var pos in AllFieldPositions)
            {
                var a = FielderActor(pos);
                _loco.TryGetValue(pos, out var st);
                sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}\t{1}\t{2:F2}\tyaw={3:F0}",
                    pos, a?.Clip != null ? a.Clip.name.Replace("AA_Baseball_Defender_", "") : "-",
                    a?.Time ?? 0f, st.Yaw));
            }
            return sb.ToString();
        }

        /// <summary>【撮影ハーネス用】野手の立ち位置（ステージ基準）。寄りの絵を撮る狙点に使う。</summary>
        public Vector3? FielderStagePosForCapture(FieldPosition pos)
        {
            var a = FielderActor(pos);
            return a?.Go == null ? (Vector3?)null : StagePos(a);
        }

        /// <summary>地面に置いたバットの高さ（太いほうの半径）[m]と、打席の外側の置き場所（打者の側を正とする x, z）[m]。</summary>
        private const float GroundBatHeightM = 0.035f, GroundBatSideM = 1.25f, GroundBatBackM = -0.55f;

        /// <summary>
        /// 守備ビューへ切り替わる瞬間に、打者が放したバットを打席の外側の地面へ寝かせる。打者の体は隠すが
        /// バットは別の部品なので、そのままだと握っていた高さで本塁の横に浮いて見えた。
        /// 置き場所は三塁線・一塁線・本塁の後ろ寄り＝走者の通り道に掛からない所。打者が走らないプレー（盗塁・暴投など）では出さない。
        /// </summary>
        private void LayBatOnGround(PlaybackPlay play)
        {
            if (_bat == null) return;
            bool batterRuns = false;
            if (play?.Runners != null) foreach (var r in play.Runners) batterRuns |= r?.Label == "打" && r.Segs != null && r.Segs.Count > 0;
            _bat.SetActive(batterRuns);
            if (!batterRuns) return;
            float side = _batter != null && _batter.Mirrored ? 1f : -1f; var root = _root.transform;
            var axis = new Vector3(side * 0.4f, 0f, 0.92f).normalized;
            _bat.transform.SetPositionAndRotation(root.TransformPoint(new Vector3(side * GroundBatSideM, GroundBatHeightM, GroundBatBackM)),
                Quaternion.FromToRotation(Vector3.up, root.TransformDirection(axis)));
        }

        /// <summary>検査用: バットの向き（上下の成分）と真ん中の位置（ステージの中の座標）。出していなければ null。</summary>
        internal (float Up, Vector3 Center)? BatForTest => _bat == null || !_bat.activeInHierarchy ? null
            : (_root.transform.InverseTransformDirection(_bat.transform.up).y, _root.transform.InverseTransformPoint(_bat.transform.position));

        /// <summary>時刻 t の打者走者の位置（engine 座標）。本塁に還った後はその位置のまま。</summary>
        private PlaybackVec? BatterRunnerAt(float t)
        {
            if (_fieldPlay?.Runners == null) return null;
            foreach (var r in _fieldPlay.Runners)
            {
                if (r?.Label != "打" || r.Segs == null || r.Segs.Count == 0) continue;
                return PlaybackEvaluator.RunnerAt(r, t, respectHideAt: false);
            }
            return null;
        }

        /// <summary>
        /// 停止中、まだ生きている（飛んでいる／転がっている／保持中の）球があればその方向[度]を返す
        /// （issue fence-camera-zoom-and-outfielder-facing）。<see cref="TryPendingThrowYaw"/> と同じ
        /// 「本塁向きへ流れ戻るのを防ぐ」作法で、対象を送球予定でなく球そのものに広げたもの。
        /// 距離が近すぎる（自分がちょうど居る位置＝球を持っている本人）ときは向きが数値的に決まらないので拾わない。
        /// </summary>
        private bool TryFacingLiveBall(float t, PlaybackVec here, out float yaw)
        {
            yaw = 0f;
            var ball = PlaybackEvaluator.BallAt(_fieldPlay, t);
            if (!ball.HasValue) return false;
            var toBall = new Vector2((float)(ball.Value.X - here.X), (float)(ball.Value.Y - here.Y));
            if (toBall.magnitude < FacingMinBallDistM) return false;
            yaw = Mathf.Atan2(toBall.x, toBall.y) * Mathf.Rad2Deg;
            return true;
        }

        /// <summary>
        /// 種付けの時点（<paramref name="t0"/>）で「もう投げ始めているはず」の送球があれば、
        /// その的の向き[度]を返す（issue #511・<c>BeginFieldPlay</c> の <c>_loco</c> 初期化専用）。
        /// 対決ビューから続く送球（盗塁の送球）は投げ手の「前」のコマを見せていないので、
        /// この場での直接種付けは #505 が禁じた「捕球中の姿からの瞬間移動」に当たらない
        /// （見せた前の姿が無いので跳ぶ絵自体が存在しない）。
        /// </summary>
        private bool TryDueThrowYaw(FieldPosition pos, float t0, out float yaw)
        {
            yaw = 0f;
            float best = float.MaxValue;
            foreach (var e in _throwEvents)
            {
                if (e.From != pos || e.TFire > t0) continue;
                if (e.TFire >= best) continue;
                best = e.TFire;
                yaw = e.Yaw;
            }
            return best < float.MaxValue * 0.5f;
        }



        /// <summary>
        /// 捕球の前後だけグラブを球へ寄せる（捕手の <c>FixCatcherPose</c> と同型）。
        ///
        /// ⚠ **ポーズを評価した直後だけ**当てる。重み&lt;1 は「今の手の位置からの補間」なので、
        /// 同じポーズに二度当てると寄りすぎる。12fps のコマが進んだ回だけ呼ぶこと。
        /// ⚠ 狙点は予定時に確定した1点で、毎コマ球を追わない（12fpsで球は1コマ3m進む）。
        /// </summary>
        private void FixFielderCatchPose(float t)
        {
            foreach (var kv in _loco)
            {
                var st = kv.Value;
                if (st.CatchEvent < 0 || st.CatchEvent >= _catchEvents.Count) continue;
                var e = _catchEvents[st.CatchEvent];
                // 接地の実測（飛び込み系）。**絵では「そういう姿勢」と区別できない**ので数で見る。
                // 体の最下点が負＝地面へめり込んでいる／大きな正＝浮いている
                if (e.Kind != FieldCatchKind.Catch)
                {
                    var ac = FielderActor(kv.Key);
                    if (ac?.Animator != null)
                    {
                        float clr = LowestBoneY(ac.Animator) - _root.transform.position.y - ac.GroundY;
                        _diveClearanceMin = Mathf.Min(_diveClearanceMin, clr);
                        _diveClearanceMax = Mathf.Max(_diveClearanceMax, clr);
                    }
                }
                // 捕っていない芝居（飛び込んだが届かない・お手玉）はグラブを球へ寄せない。
                // 寄せると**捕ってしまう**＝収録は捕るクリップなので、IK を当てないことが
                // 「届かなかった」の表現そのものになる。外れる量は engine の幾何
                // （その時刻の野手の位置と球の位置の差）がそのまま出る＝絵のために距離を発明しない
                // フライ落球（issue #813）だけは例外: グラブは球に届いている（当てて落とす）
                if (e.Kind == FieldCatchKind.DiveMiss && t <= e.TCatch + 1e-4f && t > e.TCatch - 1f / PoseFps)
                {
                    // 届かない芝居の実測（issue #1084）: 球が通る瞬間のグラブ（ミット中心）と球の距離
                    var am = FielderActor(kv.Key);
                    if (am?.Animator != null)
                        MissGloveGapForCapture = Vector3.Distance(DuelCatcherPose.MittCenter(am.Animator),
                            _root.transform.TransformPoint(e.Point));
                }
                if (!HoldsBall(e.Kind) && e.Kind != FieldCatchKind.Drop) continue;
                var a = FielderActor(kv.Key);
                if (a == null || a.Animator == null) continue;

                float w = DuelCatcherPose.Weight(t, e.TCatch);
                // 伸びて捕った一塁手は、すぐグラブを引き寄せる＝捕った点へ手を残さない
                if (e.StretchLock) w *= 1f - Mathf.InverseLerp(StretchHoldSeconds, StretchHoldSeconds + 0.12f, t - e.TCatch);
                // 狙う点は「捕球の瞬間に捕球点へ来る位置」へ、体がこの後（捕球まで）進むぶんだけ手前へずらす（issue #1858）。
                // 骨はこのコマ（12fps）で固まり、体の根だけが60fpsで進む。ずらさずに捕球点へ当てると、
                // 走りながら捕る野手は捕球の瞬間までに根が進んだぶんだけグラブが捕球点を越え、
                // 球が捕った瞬間にグラブへ飛び移っていた（実測: 走りながら掬う外野ゴロで最大0.5m）
                var aim = e.Point - CatchTravelUntilCatch(e, kv.Key, a);
                // ポーズを書き直していない体（据え置き・恒久停止・間引き）には当てない＝同じ姿勢へ補正が
                // 積み上がる（Actor.PoseAdvanced・issue #368 と同型）。_poseGen は誰か1人が進めば進むので、
                // 体ごとに見る
                Vector3? wristGoal = null;
                if (w > 0f && a.PoseAdvanced)
                    wristGoal = DuelCatcherPose.ReachMittDeepLean(a.Animator, _root.transform.TransformPoint(aim), w);

                // ⚠ 測るのは**ミット中心**（手首→中指付け根の中点）。手ボーンの原点は手首なので、
                //    そこで測ると常にミットの厚みぶん外れた値が出る（捕手の受け入れと同じ単一ソース）
                // 計測は**捕球の直前のコマだけ**。捕球の後は重みが release で落ちていく途中なので、
                // その区間を混ぜると「IK が外れていく過程」を受け入れ値として拾ってしまう
                if (t <= e.TCatch + 1e-4f && t > e.TCatch - 1f / PoseFps)
                {
                    var target = _root.transform.TransformPoint(aim);
                    float d = Vector3.Distance(DuelCatcherPose.MittCenter(a.Animator), target);
                    _catchGloveErrMax = Mathf.Max(_catchGloveErrMax, d);
                    e.GloveErrM = d;
                    _catchEvents[st.CatchEvent] = e;
                    // 残差の内訳。**この2つを分けないと直しようがない**:
                    //   手首 … IK が狙いの手首位置へ届いたか（届かない＝腕の長さ/胴の助けの問題）
                    //   ミット … 手首→ミット中心のずれが IK 後に回ったか（＝1回では収束しない性質の問題）
                    var wrist = a.Animator.GetBoneTransform(HumanBodyBones.LeftHand);
                    if (wrist != null)
                    {
                        // 手首の目標は IK に渡した点（補正の前に決めたもの）。補正の後のミット位置から逆算すると
                        // 手首の位置が打ち消し合い、全体の残差と同じ値になる（issue #3008）
                        if (wristGoal.HasValue)
                            _catchWristErrMax = Mathf.Max(_catchWristErrMax, Vector3.Distance(wrist.position, wristGoal.Value));
                        _catchMittErrMax = Mathf.Max(_catchMittErrMax,
                            (DuelCatcherPose.MittCenter(a.Animator) - wrist.position).magnitude);
                    }
                    _catchCount++;
                }
                // 捕球後・保持中（IKの重みが release で落ちきった後も含む）。ボールは今やこの
                // ミット中心をそのまま描く（design-18 §4.5-③・issue #399 ①）ので、ここが捕球点から
                // 離れるほど「素の吸収動作でグラブ＝球が離れて見える」量そのもの。捕球直前の実測
                // （0.025m級）とは別枠で最悪値を持つ＝「捕球の一瞬だけ緑」を防ぐ
                else if (t > e.TCatch + 1e-4f && t <= e.TCatch + CatchHoldSeconds)
                {
                    var target = _root.transform.TransformPoint(e.Point);
                    float d = Vector3.Distance(DuelCatcherPose.MittCenter(a.Animator), target);
                    _catchHoldDriftMax = Mathf.Max(_catchHoldDriftMax, d);
                    _catchHoldCount++;
                }
            }
        }

        /// <summary>
        /// いまから捕球の瞬間までに、この野手の体の根が進む水平の量（stage-local の XZ・y は 0）。
        /// engine の位置の進みに、捕球のための体の寄せ（<see cref="CatchBodyShiftNow"/>）の進みを足す。
        /// </summary>
        private Vector3 CatchTravelUntilCatch(FieldCatchEvent e, FieldPosition pos, Actor a)
        {
            // 一塁手の受けは、足を固定して体を置き直す（engine の位置の進みでは決まらない）
            if (_fieldPlay == null || e.StretchLock) return Vector3.zero;
            var now = PlaybackEvaluator.FielderAt(_fieldPlay, pos, _fieldT).Pos;
            var at = PlaybackEvaluator.FielderAt(_fieldPlay, pos, e.TCatch).Pos;
            var shiftNow = CatchBodyShiftNow(a);
            float dx = (float)(at.X - now.X) + e.BodyShift.x - shiftNow.x;
            float dz = (float)(at.Y - now.Y) + e.BodyShift.y - shiftNow.y;
            return new Vector3(dx, 0f, dz);
        }

        /// <summary>
        /// 【撮影ハーネス用】タッチアウト（issue #489）の受け入れ実測。
        ///
        /// <c>猶予</c> は球を持ってからタッチまでの時間で、これが収録の <c>Moment</c>（0.88s）に
        /// 足りないと再生倍率で詰めることになる（<c>要求倍率</c>。1.00 なら等速で足りている）。
        /// <c>間合い</c> は野手の立ち位置→走者の水平距離で、収録のグラブは体から 0.446m の所にある
        /// ＝これが大きいほど「腕は伸びているのに走者へ届いていない」。
        /// **絵ではカメラの狙い外しと区別できない**（design-18 §3.3）ので数で見る。
        /// </summary>
        public string TagOutDiagForCapture()
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            float reach = new Vector2(DefenderTagOut.GloveX, DefenderTagOut.GloveZ).magnitude;
            sb.AppendLine(string.Format(ci,
                "タッチ予定={0}件\t収録の届き={1:F3}m\t要求倍率の最悪={2:F2}",
                _tagEvents.Count, reach, _tagRateMax));
            sb.AppendLine("守備位置\tTタッチ\tT開始\t猶予\t倍率\t間合い\t発火\t頭を捨てる\t判定からのずれ");
            foreach (var e in _tagEvents)
                sb.AppendLine(string.Format(ci, "{0}\t{1:F2}\t{2:F2}\t{3:F2}\t{4:F2}\t{5:F3}\t{6}\t{7:F2}\t{8:F2}",
                    e.Pos, e.TTag, e.TStart, (DefenderTagOut.Moment - e.Head) / e.Rate, e.Rate, e.GapM,
                    e.Fired ? "済" : "未", e.Head, e.Shifted));
            foreach (var e in _tagEvents)
                if (e.HomeOut && HomeOutGapForTest(out float toe, out float glove))
                    sb.AppendLine(string.Format(ci, "本塁アウト\tアウトまで={0:F2}s\t足先=手前{1:F2}m\tグラブと脚={2:F2}m", e.RunnerT1 - _fieldT, toe, glove));
            return sb.ToString();
        }

        /// <summary>検査・実測用（issue #3550）: 本塁でアウトになる走者の足先が、本塁の中心の何m手前にあるか（負＝越えた）と、脚とグラブの水平距離[m]。</summary>
        internal bool HomeOutGapForTest(out float toeShortM, out float gloveM)
        {
            toeShortM = 0f; gloveM = 0f;
            foreach (var e in _tagEvents)
            {
                if (!e.HomeOut || e.Runner >= _runnerCast.Count) continue;
                var run = _runnerCast[e.Runner]?.Animator; var tag = FielderActor(e.Pos)?.Animator;
                if (run == null || tag == null) return false;
                toeShortM = float.MaxValue;
                foreach (var b in new[] { HumanBodyBones.LeftToes, HumanBodyBones.RightToes })
                {
                    var bone = run.GetBoneTransform(b); if (bone == null) continue;
                    var p = _root.transform.InverseTransformPoint(bone.position);
                    float d = (p.z - p.x) * 0.7071f; toeShortM = Mathf.Min(toeShortM, d);
                }
                var m = _root.transform.InverseTransformPoint(DuelCatcherPose.MittCenter(tag));
                // グラブと脚（つま先〜ひざ〜腰）の、いちばん近い所の水平距離
                gloveM = float.MaxValue; var g = new Vector2(m.x, m.z);
                foreach (var chain in new[] { new[] { HumanBodyBones.LeftToes, HumanBodyBones.LeftLowerLeg, HumanBodyBones.Hips }, new[] { HumanBodyBones.RightToes, HumanBodyBones.RightLowerLeg, HumanBodyBones.Hips } })
                    for (int i = 1; i < chain.Length; i++)
                    {
                        if (run.GetBoneTransform(chain[i - 1]) is not { } b0 || run.GetBoneTransform(chain[i]) is not { } b1) continue;
                        var q0 = _root.transform.InverseTransformPoint(b0.position); var q1 = _root.transform.InverseTransformPoint(b1.position);
                        Vector2 u = new(q0.x, q0.z), v = new Vector2(q1.x, q1.z) - u; float k = v.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(g - u, v) / v.sqrMagnitude);
                        gloveM = Mathf.Min(gloveM, (u + v * k - g).magnitude);
                    }
                return true;
            }
            return false;
        }

        /// <summary>EditMode テスト用（issue #3608）: 盗塁で滑り込む走者の、いまのクリップ・足先と腰がベースの中心から走者の来る側へ何m手前か（負＝越えた）・
        /// 受け手の腰との水平距離・タッチの時刻（無ければ負）・その送球を捕った時刻。</summary>
        internal bool StealSlideForTest(out string clip, out float toeShortM, out float hipShortM, out float apartM, out float tTag, out float tCatch)
        {
            clip = ""; toeShortM = float.MaxValue; hipShortM = apartM = 0f; tTag = tCatch = -1f;
            for (int i = 0; _fieldPlay != null && i < _fieldPlay.Runners.Count && i < _runnerCast.Count; i++)
            {
                var r = _fieldPlay.Runners[i]; if (r.Segs.Count == 0 || !AlwaysSlides(r)) continue;
                var a = _runnerCast[i]; if (a?.Animator == null) return false;
                var s = r.Segs[LastNonWalkBackIndex(r)]; var side = StealSide(s); var bag = new Vector2((float)s.To.X, (float)s.To.Y);
                Vector2 Flat(Animator an, HumanBodyBones b) { var q = _root.transform.InverseTransformPoint(an.GetBoneTransform(b).position); return new Vector2(q.x, q.z); }
                clip = a.Clip != null ? a.Clip.name : "";
                foreach (var b in new[] { HumanBodyBones.LeftToes, HumanBodyBones.RightToes }) toeShortM = Mathf.Min(toeShortM, Vector2.Dot(Flat(a.Animator, b) - bag, side));
                var hip = Flat(a.Animator, HumanBodyBones.Hips); hipShortM = Vector2.Dot(hip - bag, side);
                foreach (var e in _tagEvents)
                    if (e.Runner == i) { tTag = e.TTag; tCatch = e.TCatch; if (FielderActor(e.Pos)?.Animator is { } f) apartM = (Flat(f, HumanBodyBones.Hips) - hip).magnitude; }
                return true;
            }
            return false;
        }

        /// <summary>
        /// 【撮影ハーネス用】捕球点の「球の線からの横ずれ」（issue #782）。1予定1行:
        /// 守備位置・転がりか・横ずれ[m]・野手との距離[m]・手前へ[m]・捕球直前のグラブ誤差[m]（未計測は −1）。
        /// </summary>
        public string FieldCatchLineDiagForCapture()
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            foreach (var e in _catchEvents)
            {
                if (!HoldsBall(e.Kind)) continue;
                var an = AnchorOf(e.Kind, e.Anchor);
                sb.AppendLine(string.Format(ci, "{0}\t{1}\t{2:F3}\t{3:F3}\t{4:F3}\t{5:F3}\t{6:F3}\t{7:F3}\t{8}\tグラブ高{9:F2}",
                    e.Pos, e.Rolling ? "roll" : "air", e.LineOffM, e.FielderGapM, e.PulledM, e.GloveErrM,
                    e.BodyShift.magnitude, new Vector2(an.GloveX, an.GloveZ).magnitude,
                    an.Clip.Replace("AA_Baseball_Defender_", ""), e.Point.y));
            }
            return sb.ToString();
        }

        /// <summary>
        /// 【撮影用】球の高さと、最後に球を捕った野手のグラブ（ミット中心）との距離（issue #1081）。
        /// 捕ったアウトの球が打席が畳まれるまでグラブの中にあるか（足元へ落ちないか）をコマごとに見る。
        /// </summary>
        public string BallHoldDiagForCapture()
        {
            if (_ball == null || _root == null) return "ball=-";
            var p = _root.transform.InverseTransformPoint(_ball.transform.position);
            string glove = "捕球なし";
            for (int i = _catchEvents.Count - 1; i >= 0; i--)
            {
                var e = _catchEvents[i];
                if (!HoldsBall(e.Kind)) continue;
                glove = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0} グラブ距離={1:F2}m 捕球={2:F2}s 保持まで={3}", e.Pos, (CatchGloveNow(e, _fieldT) - p).magnitude, e.TCatch,
                    float.IsPositiveInfinity(e.HoldUntil) ? "畳むまで" : e.HoldUntil.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                break;
            }
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "球高={0:F2}m 表示={1} 影={2} {3}",
                p.y, _ball.activeInHierarchy, _ballShadow != null && _ballShadow.activeSelf, glove);
        }

        /// <summary>EditMode テスト用: 組んだ捕球の予定（捕る人・種別・捕球点・体の寄せ量[m]・絵の捕球時刻）。</summary>
        internal (FieldPosition Pos, string Kind, Vector3 Point, float BodyShiftM, float TCatch)[] CatchPlanForTest()
        {
            var r = new (FieldPosition, string, Vector3, float, float)[_catchEvents.Count];
            for (int i = 0; i < r.Length; i++)
            {
                var e = _catchEvents[i];
                r[i] = (e.Pos, e.Kind.ToString(), e.Point, e.BodyShift.magnitude, e.TCatch);
            }
            return r;
        }

        /// <summary>EditMode テスト用（issue #2966）: その野手の、いま描かれている顔の向きと球の方向との水平のずれ[度]。測れなければ負。</summary>
        internal float FielderFaceToBallErrForTest(FieldPosition pos)
        {
            var a = FielderActor(pos);
            var head = a?.Animator != null ? a.Animator.GetBoneTransform(HumanBodyBones.Head) : null;
            if (head == null || _ball == null || _root == null) return -1f;
            // TransformVector は鏡映親（左投げ）の反転も通る。TransformDirection は回転しか見ないので左投げで逆を向く
            var face = _root.transform.InverseTransformDirection(head.TransformVector(a.HeadFwdLocal));
            var to = _root.transform.InverseTransformPoint(_ball.transform.position) - _root.transform.InverseTransformPoint(head.position);
            return Vector2.Angle(new Vector2(face.x, face.z), new Vector2(to.x, to.z));
        }

        /// <summary>EditMode テスト用（issue #2243 の続き）: 捕球の予定ごとの収録名と、捕る直前だけ流すか・その倍率。</summary>
        internal (string Clip, bool LateClip, float ClipRate)[] CatchClipsForTest()
        {
            var r = new (string, bool, float)[_catchEvents.Count];
            for (int i = 0; i < r.Length; i++)
            {
                var e = _catchEvents[i];
                r[i] = (AnchorOf(e.Kind, e.Anchor).Clip, e.LateClip, e.ClipRate);
            }
            return r;
        }

        /// <summary>EditMode テスト用（issue #1768）: 組んだ捕球の予定の実測（球を捕る芝居だけ）。</summary>
        internal (FieldPosition Pos, bool Rolling, float TCatch, Vector3 Point, Vector3 EngineAtCatch, float GapM, float PulledM, float LineOffM, Vector2 BodyShift)[] CatchMeasureForTest()
        {
            var r = new List<(FieldPosition, bool, float, Vector3, Vector3, float, float, float, Vector2)>();
            foreach (var e in _catchEvents)
            {
                if (!HoldsBall(e.Kind)) continue;
                r.Add((e.Pos, e.Rolling, e.TCatch, e.Point, e.EngineAtCatch, e.FielderGapM, e.PulledM, e.LineOffM, e.BodyShift));
            }
            return r.ToArray();
        }

        /// <summary>EditMode テスト用（issue #1858）: 球を捕る予定ごとの、捕球直前のコマのミット中心→捕球点の距離[m]（未計測は −1）。</summary>
        internal float[] CatchGloveErrForTest()
        {
            var r = new List<float>();
            foreach (var e in _catchEvents)
                if (HoldsBall(e.Kind)) r.Add(e.GloveErrM);
            return r.ToArray();
        }

        /// <summary>EditMode テスト用（issue #1768）: いま描かれている球の位置（stage-local）。<see cref="SetFieldTime"/>＋Tick の後に読む。</summary>
        /// <summary>EditMode テスト用（issue #2593）: 直近の <see cref="FieldBallPoint"/> で球が手・グラブに収まっていたか。</summary>
        internal bool BallHeldForTest() => _ballHeldNow;
        internal Vector3 BallLocalPointForTest() => _ball == null ? Vector3.zero : _ball.transform.localPosition;
        /// <summary>EditMode テスト用: 描かれている球の場所（ワールド）。</summary>
        internal Vector3 BallWorldPointForTest() => _ball == null ? Vector3.zero : _ball.transform.position;
        /// <summary>いまの残像の点の数と、隣り合う点の間の最長距離[m]（点が2つ未満なら0）。</summary>
        internal (int Count, float LongestGapM) TrailForTest()
        {
            float gap = 0f;
            for (int i = 1; i < _trail.Count; i++)
                gap = Mathf.Max(gap, Vector3.Distance((Vector3)_trail[i - 1], (Vector3)_trail[i]));
            return (_trail.Count, gap);
        }

        /// <summary>【撮影ハーネス用】守備9人の「足の運びの向きと進行方向の角度差」[度]（走っていない人は -）。issue #2591。</summary>
        public string FielderGaitDiagForCapture()
        {
            var sb = new System.Text.StringBuilder();
            foreach (FieldPosition p in System.Enum.GetValues(typeof(FieldPosition)))
            {
                float e = FielderGaitErrForTest(p);
                if (e >= 0f) sb.Append(p).Append('=').Append(e.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
            }
            return sb.Length == 0 ? "-" : sb.ToString().TrimEnd();
        }

        /// <summary>EditMode テスト用（issue #2591）: 走っている間の「足の運びの向きと進行方向の角度差」[度]（走っていなければ負）。</summary>
        internal float FielderGaitErrForTest(FieldPosition pos)
        {
            return _loco.TryGetValue(pos, out var st) && st.GaitValid ? st.GaitErrDeg : -1f;
        }

        /// <summary>EditMode テスト用（issue #2243）: その野手がいま流しているクリップの名前（無ければ空）。</summary>
        internal string FielderClipForTest(FieldPosition pos)
        {
            var a = FielderActor(pos);
            return a?.Clip != null ? a.Clip.name : "";
        }

        /// <summary>EditMode テスト用: 組んだ送球の予定（投げ手・流し始め・リリース）。</summary>
        internal (FieldPosition From, float TFire, float TRelease)[] ThrowPlanForTest()
        {
            var r = new (FieldPosition, float, float)[_throwEvents.Count];
            for (int i = 0; i < r.Length; i++) r[i] = (_throwEvents[i].From, _throwEvents[i].TFire, _throwEvents[i].TRelease);
            return r;
        }

        /// <summary>
        /// 【撮影用】外野手の送球の握り替え〜リリースの間の滑り（issue #1552）。毎コマ1行ぶんを返す。
        /// <c>move</c> は engine の位置の「流し始め（TFire）→リリース」の水平移動[m]（0なら止まって投げている）、
        /// <c>live</c> は送球クリップが実際に流れている間か、<c>root</c>/<c>lf</c>/<c>rf</c> はいま描かれている
        /// 足元と両足首の stage-local の水平位置（足の地面に対する滑りを後から読む材料）。
        /// </summary>
        public string ThrowSlipDiagForCapture()
        {
            if (_fieldPlay == null) return "play=-";
            for (int i = 0; i < _throwEvents.Count; i++)
            {
                var e = _throwEvents[i];
                if (!IsOutfield(e.From)) continue;
                var a = FielderActor(e.From);
                if (a == null || a.Go == null) continue;
                var p0 = PlaybackEvaluator.FielderAt(_fieldPlay, e.From, e.TFire).Pos;
                var p1 = PlaybackEvaluator.FielderAt(_fieldPlay, e.From, e.TRelease).Pos;
                float move = new Vector2((float)(p1.X - p0.X), (float)(p1.Y - p0.Y)).magnitude;
                var root = StagePos(a);
                Vector3 lf = Vector3.zero, rf = Vector3.zero;
                if (a.Animator != null && _root != null)
                {
                    var l = a.Animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    var r = a.Animator.GetBoneTransform(HumanBodyBones.RightFoot);
                    if (l != null) lf = _root.transform.InverseTransformPoint(l.position);
                    if (r != null) rf = _root.transform.InverseTransformPoint(r.position);
                }
                bool live = e.Fired && _fieldT <= e.TRelease + ThrowFollowSeconds;
                return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0} fire={1:F3} rel={2:F3} rate={3:F2} move={4:F3} live={5} root={6:F3},{7:F3} lf={8:F3},{9:F3} rf={10:F3},{11:F3}",
                    e.From, e.TFire, e.TRelease, e.Rate, move, live ? 1 : 0, root.x, root.z, lf.x, lf.z, rf.x, rf.z);
            }
            return "throw=-";
        }

        /// <summary>
        /// 【撮影用】内野手の空中捕球の後の滑り（issue #1724）。毎コマ1行ぶんを返す。
        /// <c>shift</c> は体の寄せのいまの量[m]、<c>eng</c> は engine の野手位置、<c>root</c>/<c>lf</c>/<c>rf</c> は
        /// いま描かれている足元と両足首の stage-local の水平位置（足の地面に対する滑りを後から読む材料）。
        /// <c>gap</c> は捕球点と engine の野手位置の水平距離、<c>pt</c> は捕球点（水平）、<c>tc</c> は絵の捕球時刻。
        /// </summary>
        public string CatchSlipDiagForCapture()
        {
            if (_fieldPlay == null) return "play=-";
            for (int i = 0; i < _catchEvents.Count; i++)
            {
                var e = _catchEvents[i];
                if (!HoldsBall(e.Kind) || e.Rolling) continue;
                var a = FielderActor(e.Pos);
                if (a == null || a.Go == null) continue;
                var eng = PlaybackEvaluator.FielderAt(_fieldPlay, e.Pos, _fieldT).Pos;
                var root = StagePos(a);
                Vector3 lf = Vector3.zero, rf = Vector3.zero;
                if (a.Animator != null && _root != null)
                {
                    var l = a.Animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    var r = a.Animator.GetBoneTransform(HumanBodyBones.RightFoot);
                    if (l != null) lf = _root.transform.InverseTransformPoint(l.position);
                    if (r != null) rf = _root.transform.InverseTransformPoint(r.position);
                }
                var shift = CatchBodyShiftNow(a);
                return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0} {1} aerial={2} tc={3:F3} hold={4:F2} gap={5:F3} bs={6:F3} rew={19:F3}s/{20:F2}m endH={21:F2} hp=[{22}] shift={7:F3},{8:F3} pt={9:F3},{10:F3} eng={11:F3},{12:F3} root={13:F3},{14:F3} lf={15:F3},{16:F3} rf={17:F3},{18:F3}",
                    e.Pos, e.Kind, e.Aerial ? 1 : 0, e.TCatch, CatchHoldSeconds, e.FielderGapM, e.BodyShift.magnitude, shift.x, shift.y,
                    e.Point.x, e.Point.z, eng.X, eng.Y, root.x, root.z, lf.x, lf.z, rf.x, rf.z, e.RewoundS, e.RewoundM, e.EndH, e.HProf);
            }
            return "catch=-";
        }

        /// <summary>
        /// 【撮影ハーネス用】捕球の受け入れ実測。グラブ（手ボーン）と捕球点の距離。
        /// 捕手の実績は 0.007〜0.039m。**絵ではカメラの狙い外しと区別できない**ので実測で採る。
        /// </summary>
        public string FieldCatchDiagForCapture()
        {
            var sb = new StringBuilder();
            sb.AppendLine("捕球予定=" + _catchEvents.Count + "件\tグラブ→球の最悪="
                + _catchGloveErrMax.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                + "m\t内訳 手首="
                + _catchWristErrMax.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                + "m ミット厚="
                + _catchMittErrMax.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                + "m\t計測コマ=" + _catchCount);
            sb.AppendLine("保持中（捕球後〜" + CatchHoldSeconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                + "s）のグラブ→捕球点の最悪="
                + _catchHoldDriftMax.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                + "m\t計測コマ=" + _catchHoldCount);
            sb.AppendLine("pos\t芝居\ttCatch\ttStart\tcatchH\t野手との距離\t手前へ\tclip");
            foreach (var e in _catchEvents)
                sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}\t{1}{2}\t{3:F2}\t{4:F2}\t{5:F2}\t{6:F2}\t{7:F2}\t{8}",
                    e.Pos, e.Kind, e.SkipClip ? "(譲)" : "", e.TCatch, e.TStart,
                    e.Point.y, e.FielderGapM, e.PulledM,
                    // ⚠ 表は3つある（通常／飛び込み／お手玉）。添字だけで引くと別の収録名が出る
                    AnchorOf(e.Kind, e.Anchor).Clip.Replace("AA_Baseball_Defender_", "")));
            return sb.ToString();
        }

        // ---- 投げる／受ける（F6） -----------------------------------------------
        //
        // 捕球（F5）と同じ三点セット（アンカー表＋開始の逆算＋予定表）だが、**アンカーの位置が違う**。
        // 捕球はクリップの終盤に球が着いて終わるのに対し、送球はクリップの途中で球が出ていき、
        // その後にフォロースルーが続く。engine が持つのは出ていく時刻（Throw の T0）だけなので、
        // クリップの頭は「T0 − リリースのアンカー」で逆算する。

        /// <summary>
        /// 送球クリップ1本ぶんのアンカー（実測 2026-08-01・手の水平位置は縮尺で割らない世界寸法で 2026-12-28 に測り直し・0.02s刻み・
        /// <c>DuelMotionSpike.RunThrowProbe</c>／<c>out/duel-stage/throw.tsv</c>）。
        ///
        /// <see cref="Release"/> は**利き手の速さのピーク**＝投手の
        /// <c>DuelCalibration.BallReleaseClipTime</c>（2.97＝「手の速度ピーク実測」）と同じ定義。
        /// 定義を役ごとに変えると、同じ「投げる」なのに球の出所が役ごとにずれる。
        /// 実測では手が最も前へ出た時刻とも 1〜2 コマ（0.02〜0.04s）しか違わなかった。
        /// </summary>
        private readonly struct FieldThrowAnchor
        {
            public readonly string Clip;
            public readonly float Release;
            /// <summary>リリースの瞬間の手の**足元からの高さ**[m]（球が出ていく高さ）。</summary>
            public readonly float HandY;
            /// <summary>
            /// 同じ瞬間の手の**水平位置**（腰基準・右/前[m]）。体をどちらへ向ければ
            /// 手が的の方を向くかを出すのに使う（F5 のグラブと同型）。
            /// </summary>
            public readonly float HandX, HandZ;
            /// <summary>この収録を使う送球距離の上限[m]。</summary>
            public readonly float MaxDistM;
            /// <summary>
            /// 振りかぶりで体を閉じる角度[度]（issue #1095）。この収録は胸を正面に向けたままグラブの腕を体の左へ
            /// 開いて投げるので、胸を的へ向けるとグラブの腕が的から横へ外れ「別の方向へ投げそう」に見える。
            /// 振りかぶりの間はこの角度だけ体を回してグラブの腕を的へ向け、リリースに向けて的へ開く。
            /// 値は収録ごとの実測（グラブの腕が一番伸びた瞬間の、腕の向きと体の正面の差）。0＝閉じない。
            /// </summary>
            public readonly float ClosedYawDeg;
            /// <summary>
            /// 外野手が使うときの閉じる角度[度]。外野の返球は胸が的に対して真横になるまで深く閉じる
            /// （実測ちょうどでは閉じが足りなく見えた・内野は実測のままがよかった＝2026-11-17 ユーザー確認）。
            /// </summary>
            public readonly float OutfieldClosedYawDeg;
            /// <summary>
            /// 閉じた体を的へ開く秒と、開き切るのがリリースちょうどか（偽＝リリースの1コマ前）。収録ごとに違う
            /// （2026-11-17 ユーザー見比べ）: 上手投げ（type03）は投げる腕が前へ出るのが最後の一瞬なので、0.25 秒で
            /// 早く開くと腕が後ろにあるうちに胸だけ的を向いた＝最後の 0.08 秒でリリースちょうどに開く。速い横手
            /// （type01）は逆に、最後まで閉じたままだとグラブの腕が的の先を指し続けて「三塁ベンチへ投げそう」に
            /// 見えた＝0.25 秒で1コマ前に開き切る（内野も同じ）。
            /// </summary>
            public readonly float OpenSeconds;
            public readonly bool OpenAtRelease;

            public FieldThrowAnchor(string clip, float release, float handY,
                float handX, float handZ, float maxDistM, float closedYawDeg = 0f, float outfieldClosedYawDeg = 0f,
                float openSeconds = 0.25f, bool openAtRelease = false)
            {
                Clip = clip; Release = release; HandY = handY;
                HandX = handX; HandZ = handZ; MaxDistM = maxDistM; ClosedYawDeg = closedYawDeg;
                OutfieldClosedYawDeg = outfieldClosedYawDeg;
                OpenSeconds = openSeconds; OpenAtRelease = openAtRelease;
            }
        }

        /// <summary>
        /// 送球クリップ表（近い順）。実測の手の速さが**そのまま強度の段**になっている
        /// （トス 4.5 ／ 速い横手 12.9 ／ 本格的な上手 18.9 m/s）＝距離で選べば見た目の強さが合う。
        ///
        /// ⚠ **投げる向きを収録の手の速度から採ってはいけない**。実測ではリリース時の手の速度が
        /// 横69°・下55°（type01）を向いており、これは既に振り下ろしへ入っているため。
        /// 「フォロースルーの手首から道具の向きを採ってはいけない」（design-18 §4.5-⑩）と同じ罠で、
        /// 向きは幾何（野手→的）から出し、手からは**時刻と位置だけ**を採る。
        /// </summary>
        private static readonly FieldThrowAnchor[] FieldThrowAnchors =
        {
            // トス（type02）は塁のすぐ近くで捕ったときだけ（issue #2344）。15m だと遊撃手・二塁手の定位置から二塁（12〜14m）が
            // 全部トスになり、ゆっくりの手の振りで肩どおりの速い球が飛んでいた。実物でトスするのは数歩の近さまで。
            new("AA_Baseball_Defender_Pass_the_ball_type02", 0.68f, 0.765f, 0.225f, 0.425f, FieldThrowTossMaxDistM),
            // 閉じる角度（issue #1095）: type01＝グラブの腕 −34〜−67°（外野4場面の実測 2026-11-17）・
            // type03＝−75〜−98°。トス（type02・FieldThrowTossMaxDistM 以下）は胸を向けて渡す形のままでよい＝0。
            // 内野は実測値（58/85）。外野の返球は実測値では胸の閉じが足りなく見えた（2026-11-17 ユーザー確認）＝
            // 胸が的に対して真横になるまで閉じる（グラブの腕は的の少し先を指す）
            new("AA_Baseball_Defender_Pass_the_ball_type01", 0.76f, 1.172f, 0.330f, 0.656f, 45f,
                closedYawDeg: 58f, outfieldClosedYawDeg: 90f),
            // 上手投げの外野は 110° だと収録自体の閉じ（約16°）と重なって胸が的から 126° 外れ、背を向けかけた
            // ＝内野と同じ 85°（2026-11-17 見比べでユーザー選択）
            new("AA_Baseball_Defender_Pass_the_ball_type03", 1.36f, 1.436f, -0.112f, 0.599f, float.MaxValue,
                closedYawDeg: 85f, outfieldClosedYawDeg: 85f, openSeconds: 0.08f, openAtRelease: true),
        };

        /// <summary>捕手の送球（盗塁の二塁送球）。しゃがみから立ちながら投げる専用収録。</summary>
        private static readonly FieldThrowAnchor CatcherThrowAnchor =
            new("AA_Baseball_Catcher_Throwing", 1.16f, 1.390f, 0.307f, 0.347f, float.MaxValue);

        /// <summary>
        /// 捕手の送球を対決ビューで見せるのはこのクリップ内時刻[s]まで（issue #662）。この収録は胸を正面に向けたまま
        /// 右腕を一塁側へ約0.6m張り出してから前へ振る（実測 <c>CatcherThrowClipProbe</c>: 手が横へ走り出すのが
        /// 0.60s・張り出し切るのが0.77s・リリース前後で手が最速の1.150sの水平速度の向きは-2.4°＝ほぼ正面で球の向きは正しい。
        /// 120fps で再測定・2026-12-27。旧記載の+6.4°は粗い刻みの値）。対決ビューは捕手を
        /// 正面から撮るので、この張り出し→振りが「三塁へ横振りしている」絵に映る。張り出す前に守備ビューへ渡す。
        /// </summary>
        private const float CatcherDuelThrowShowUntilClip = 0.55f;

        /// <summary>
        /// 据え置き送球（<see cref="TryBeginDuelThrow"/>）を守備ビューへ渡す時刻（プレーの絶対時刻）。
        /// 捕手は <see cref="CatcherDuelThrowShowUntilClip"/> の瞬間（リリースより前）、投手はリリース。
        /// 準備していなければ NaN。
        /// </summary>
        public float DuelThrowHandoffAt
        {
            get
            {
                if (!_duelThrowActive) return float.NaN;
                var e = _duelThrow;
                if (_duelThrowActor != _catcher) return e.TRelease;
                // クリップの頭を捨てて途中から流す（TFire > TStart）ときは、見せる区間が無ければ流し始めで渡す
                float at = e.TStart + CatcherDuelThrowShowUntilClip / Mathf.Max(1e-3f, e.Rate);
                return Mathf.Clamp(at, e.TFire, e.TRelease);
            }
        }

        /// <summary>
        /// 捕手以外の野手（投手・外野手も含む）の送球モーションを速回しする上限倍率（issue #765）。
        /// これを越える短い窓は頭を捨てて合わせる。
        /// 1.6倍＝通常のリリース 0.76s を 0.48s まで（名手の最短保持≈0.56s を収める）。
        /// </summary>
        private const float FielderThrowMaxRate = 1.6f;

        /// <summary>フォロースルーを見せる長さ[s]（リリースから先）。</summary>
        private const float ThrowFollowSeconds = 0.55f;

        /// <summary>投げ終わりの据え置き[s]（打ち切りには必ず据え置きを添える＝design-18 §4.5-⑭）。</summary>
        private const float ThrowHoldSeconds = 0.30f;

        /// <summary>
        /// リリース後、球を「手の位置」から「engine の送球線」へ寄せ切るまで[s]。
        ///
        /// engine の Throw は始点が**野手の地面位置**・高さ 1.7m の山なりで、手とは一致しない。
        /// 差をその場で消すと球が瞬間移動するので、<c>BattedPointAt</c> の打点合わせと同じ
        /// オフセット線形フェードで 0 へ落とす。
        /// </summary>
        private const float ThrowHandoffSeconds = 0.15f;

        /// <summary>
        /// 送球の予定。捕球と同じく**再生前に全部組む**（毎コマ「いま投げるか」を判定しない）。
        /// </summary>
        private struct FieldThrowEvent
        {
            public FieldPosition From;
            public FieldPosition To;
            public float TRelease;         // 球が手を離れる時刻（＝engine の Throw の T0）
            public float TStart;           // クリップの頭を置く時刻（Rate 込みで head=(t−TStart)*Rate）
            public float TFire;            // 実際に流し始める時刻（捕るより前には投げられない）
            public float Rate;             // 再生倍率（捕手の握り替え圧縮 issue #485。既定1＝収録の緩急のまま）
            public FieldThrowAnchor Anchor;
            public float Yaw;              // 投げる体の向き[度]
            public float AimErrDeg;        // 体の向きと「野手→的」の方角の差[度]（実測用。0が正しい）
            public Vector3 SegStart;       // engine の送球区間の始点（stage-local）
            public Vector3 SegEnd;         // 同・終点（横ずれの実測に使う）
            public Vector3 HandAtRelease;  // 球が手を離れる点（幾何解。保持中は実測の手で上書き）
            public float DistM;
            public bool Fired;

            // ---- 描かれている体の向きの実測（issue #505 ②）--------------------------
            // ⚠ 上の AimErrDeg は「root の向き」と的の差＝**構造上ゼロ**（Yaw に atan2(toTarget) を
            //    入れた直後に同じ物と比べている）。監督が見ているのは root ではなく
            //    **クリップが描く体の向き**なので、ここは骨から採る（＝絵に出ている物そのもの）。
            public float MeasHipsFireDeg;    // 投げ始めの腰の向きと的の差[度]（＋で反時計）
            public float MeasChestFireDeg;   // 同・胸（肩の線の法線）
            public float MeasHipsRelDeg;     // リリースの瞬間の腰の向きと的の差[度]
            public float MeasChestRelDeg;    // 同・胸
            public float MeasHipsSwingDeg;   // 投げ始め→リリースで腰が回った量[度]（＝「くるっと向く」量）
            public float MeasHipsMidMaxDeg;  // 投げ始め〜リリースの途中で腰が的から最も外れた量[度]（符号つき。毎ポーズ測る）
            public float MeasChestMidMaxDeg; // 同・胸
            public float MeasMidMaxT;        // 腰が最も外れたプレー時刻
            public Vector3 MeasBodyAtRel;    // リリースの瞬間に描かれている野手の足元（stage-local。送球の始点との差を見る）
            public float MeasGloveArmDeg;    // 振りかぶりでグラブの腕が一番伸びた瞬間の腕（左肩→左手）の向きと的の差[度]
            public float MeasGloveArmLen;    // その水平の長さ[m]
            public float MeasStrideDeg;      // リリースの瞬間の踏み出し（右足→左足）の向きと的の差[度]
            public float MeasHipsPreDeg;     // 投げ始めの**直前のコマ**の腰の向きと的の差[度]
            public float MeasPreT;           // ↑を採った時刻（TFire との差が「見えていた長さ」）
            public bool MeasHasFire, MeasHasRel, MeasHasPre;
        }

        private readonly List<FieldThrowEvent> _throwEvents = new();

        /// <summary>下手のトスで渡す送球の最長距離[m]（issue #2344）。これより遠い短い送球は横手の速い送球（type01）。</summary>
        public const float FieldThrowTossMaxDistM = 6f;

        /// <summary>【テスト用】その距離の送球で使う収録の名前（<see cref="SelectFieldThrow"/> の写し）。</summary>
        public static string FieldThrowClipNameForTest(FieldPosition pos, float distM) => SelectFieldThrow(pos, distM).Clip;

        /// <summary>
        /// 送球クリップを選ぶ**純関数**（乱数を引かない）。主軸は距離＝実測の手の速さの段。
        /// 捕手だけは専用収録（しゃがみから立って投げる）を使う。
        /// </summary>
        private static FieldThrowAnchor SelectFieldThrow(FieldPosition pos, float distM)
        {
            if (pos == FieldPosition.Catcher) return CatcherThrowAnchor;
#if UNITY_EDITOR
            if (DuelTuning.OutfieldThrowAnchorForCapture >= 0 && IsOutfield(pos)) return FieldThrowAnchors[DuelTuning.OutfieldThrowAnchorForCapture];
#endif
            for (int i = 0; i < FieldThrowAnchors.Length; i++)
                if (distM <= FieldThrowAnchors[i].MaxDistM) return FieldThrowAnchors[i];
            return FieldThrowAnchors[FieldThrowAnchors.Length - 1];
        }

        /// <summary>このプレーの送球を全部洗い出して予定表にする。</summary>
        private void BuildFieldThrowPlan(PlaybackPlay play)
        {
            _throwEvents.Clear();
            _throwWindupMin = float.MaxValue;
            _throwHeadMin = float.MaxValue;
            _throwLateralMax = 0f;
            _throwLaterals.Clear();
            _throwAimErrMax = 0f;
            _throwFacingWorst = 0f;
            _throwFacingSwingWorst = 0f;
            _throwFacingPreWorst = 0f;
            _throwTurnRestMax = 0f;
            _throwTurnRateMax = 0f;
            _catchOpenMax = 0f;
            _trailOnThrowFrames = 0;
            if (play == null || play.Ball == null) return;

            foreach (var seg in play.Ball)
            {
                if (!IsThrowSegment(seg)) continue;
                _throwEvents.Add(BuildThrowEvent(play, seg));
            }
        }

        private static bool IsThrowSegment(PlaybackBallSegment seg)
        {
            var eb = seg as EndpointBallSegment;
            return eb != null ? eb.Kind == BallSegmentKind.Throw : seg is ThrowSegment;
        }

        /// <summary>
        /// 送球区間1本ぶんのタイミング・向き・クリップを組む（<see cref="BuildFieldThrowPlan"/> と、
        /// 対決ビュー据え置きのまま直接乗せる <see cref="TryBeginDuelThrow"/> の共通ソース。
        /// リリース時刻・向きの定義を2箇所に分けない＝issue #512）。
        /// </summary>
        private FieldThrowEvent BuildThrowEvent(PlaybackPlay play, PlaybackBallSegment seg)
        {
            float tr = (float)seg.T0;
            var from = seg.At(0.0);
            var to = seg.At(seg.T1 - seg.T0);

            // 投げ手は engine が知っている（E1）。無ければ始点に一番近い野手へ落とす
            FieldPosition who = seg.FromRole ?? NearestFielder(play, tr, from.X, from.Y);
            float dist = new Vector2((float)(to.X - from.X), (float)(to.Y - from.Y)).magnitude;
            bool step = IsStepThrowEvent(who, tr);
            var an = step ? FieldThrowAnchors[StepThrowAnchor] : SelectFieldThrow(who, dist);

            // 体の向き＝**的を向ける**。F5（グラブを球へ向ける）とは意味が違う: グラブは球の
            // 位置に居なければならないのに対し、送球は球が的へ飛んでいけばよく、手が的への
            // 直線上に居る必要はない。以前は「リリースの手が的を向く」よう体ごとオフセット
            // していたが（an.HandX/HandZ ぶん引く式）、収録ごとの手の水平位置（0.12〜0.36m）
            // がそのまま体の向きのずれ（実測10〜42°）になっていた（issue #399 ③）。
            // 手のオフセットで生じる横ずれは ThrowHandoffSeconds の寄せで吸収する（下）
            var fp = PlaybackEvaluator.FielderAt(play, who, tr).Pos;
            var toTarget = new Vector2((float)(to.X - fp.X), (float)(to.Y - fp.Y));
            float yaw = toTarget.sqrMagnitude > 1e-6f
                ? Mathf.Atan2(toTarget.x, toTarget.y) * Mathf.Rad2Deg
                : YawFacingHome((float)fp.X, (float)fp.Y);
            float aimErrDeg = toTarget.sqrMagnitude > 1e-6f
                ? Mathf.Abs(Mathf.DeltaAngle(yaw, Mathf.Atan2(toTarget.x, toTarget.y) * Mathf.Rad2Deg))
                : 0f;
            _throwAimErrMax = Mathf.Max(_throwAimErrMax, aimErrDeg);

            // 球が手を離れる点の**幾何解**（どの時刻から再生を始めても同じ値）。
            // 保持中は実測の手で上書きするが、途中から再生した場合はこれが使われる
            // 収録は右投げ。左投げ（鏡映親の下）は手が体の反対側＝横オフセットの符号を返す（GloveX と同じ）
            var off = Quaternion.Euler(0f, yaw, 0f) * new Vector3(an.HandX * MirrorSign(FielderActor(who)), 0f, an.HandZ);
            var hand = new Vector3((float)fp.X + off.x,
                FieldGroundY((float)fp.X, (float)fp.Y) + an.HandY, (float)fp.Y + off.z);

            float tStart = tr - an.Release;
            // ⚠ 捕ってからでないと投げられない。ただし**アンカーの側は動かさない**＝
            //    頭出し量を増やして（クリップの頭を捨てて）リリースの時刻を守る。
            //    ここで tStart 自体を持ち上げると球が手を離れる時刻がずれる
            float tFire = Mathf.Max(tStart, ThrowFloorOf(play, who, tr));
            float rate = 1f;

            // 捕手の握り替え圧縮（監督決定 2026-08-05・issue #485）: 収録のリリースは捕球から 1.16s だが、
            // 盗塁の握り替えは 0.60〜0.88s しかない。頭を切って入ると「しゃがんで捕った姿勢から立ち上がり
            // 途中へ瞬間的に飛ぶ」。1.16s の芝居を実際のポップ秒へ一様に圧縮する（#443 一塁駆け抜けと同型・
            // 一様倍率なので緩急の比は保つ＝design-18「内部緩急の改変禁止」に抵触しない）。捕手の「捕球」は
            // 投球の到達（盗塁は捕球イベントが無い）か、打球処理の捕球（バント等）。窓が収録より短い時だけ詰める。
            if (who == FieldPosition.Catcher)
            {
                float catchAt = CatchTimeOf(who, tr);
                if (catchAt <= 0f) catchAt = PitchArriveOf(play);   // 盗塁の二塁送球＝投球を受けて投げる
                float window = tr - catchAt;
                if (catchAt > 0f && window > 1e-3f && window < an.Release)
                {
                    rate = Mathf.Clamp(an.Release / window, 1f, 4f);   // 約1.3〜1.9倍速
                    tStart = catchAt;                                  // クリップの頭（捕った姿勢）を捕球の瞬間へ
                    tFire = catchAt;
                }
            }
            else
            {
                // 捕手以外の握り替え圧縮（issue #765。内野手が主だが投手・外野手の短い窓にも同じ式で効く＝
                // 窓が収録より短ければ誰でも頭を切って飛ぶので、役で分けない）: 守備の上手い内野手は捕ってから 0.6〜0.8s で離す
                // （engine の握り替え＋もたつきが守備で強く縮む）。収録のリリース（0.76s／深い位置 1.36s）より
                // 窓が短いと、頭を切って「捕った姿勢から投げる途中へ飛ぶ」。捕手と同じく一様に速回しして収める
                // ＝機敏な野手ほど投げる動作そのものも速く見える。倍率は上限で切り、足りない分だけ頭を捨てる。
                // 走りながら掬った外野手は、運びが止まってから投げる（足を据えた収録が地面を滑らない。issue #1552）
                float catchAt = ThrowFloorOf(play, who, tr);
                float window = tr - catchAt;
                if (catchAt > 0f && window > 1e-3f && window < an.Release)
                {
                    rate = Mathf.Clamp(an.Release / window, 1f, FielderThrowMaxRate);
                    tStart = tr - an.Release / rate;
                    tFire = Mathf.Max(tStart, catchAt);
                }
            }
            // 走りながら投げる（issue #3288）: 捕った直後から上半身だけで投げ始める（リリースの時刻は engine のまま）
            if (IsRunningThrowEvent(who, tr)) PlanRunningThrow(an, tr, ref tStart, ref tFire, ref rate);
            // 走り抜けて塁を踏む野手は、踏むまで走る（足を据えて投げる収録を、走っている体に重ねない）
            if (!step && _step.Active && who == _step.Who && tr > _step.TBag) tFire = Mathf.Max(tFire, _step.TBag);
            // 二塁を踏みながら投げる: 収録で軸足が着く瞬間を、踏む時刻に合わせる
            if (step) { tStart = _stepThrow.TStart; tFire = _stepThrow.TFire; rate = _stepThrow.Rate; }

            return new FieldThrowEvent
            {
                From = who,
                To = seg.ToRole ?? NearestFielder(play, (float)seg.T1, to.X, to.Y),
                TRelease = tr, TStart = tStart, TFire = tFire, Rate = rate, Anchor = an, Yaw = yaw,
                AimErrDeg = aimErrDeg,
                SegStart = new Vector3((float)from.X, (float)from.H, (float)from.Y),
                SegEnd = new Vector3((float)to.X, (float)to.H, (float)to.Y),
                HandAtRelease = hand, DistM = dist,
            };
        }

        // ── 対決ビュー据え置きの送球直乗せ（issue #512） ──────────────────────
        // 盗塁は打席途中プレーの投球を対決ビューで見せ終えた直後に始まる。BeginFieldPlay を
        // 頭から呼ぶとカメラが即座に守備ビュー（ApplyFieldCamera）へスナップする（SetFieldTime(t0) が
        // 内部時計を直接 t0 へ合わせるため、振りかぶり区間が1コマも描かれない＝issue #512 の症状）。
        // 対決ビューの固定構図（ApplyCalibration）を保ったまま投げ手（捕手。対決4体と共有の
        // アクター）だけへ送球クリップを直接乗せ、リリース（TRelease）に達したら呼び出し側が
        // 従来どおり BeginFieldPlay(play, TRelease) へ引き渡す（このカット自体は変更しない）。
        // 位置は動かさない（PlaceFielder で XZ を書き換えない）＝対決ビューの立ち位置のまま、
        // 向きだけ的へ寄せる。リリースでの立ち位置の不連続は BeginFieldPlay 側の Entry フェード
        // （既存・PlanEntry）が吸収する＝ここで新たに作らない。リリースで始まる送球・その直後の
        // 捕球の窓も EntryOffsetAt を足して置くので、窓の中でフェードの残りが跳ぶことは無い。

        private FieldThrowEvent _duelThrow;
        private Actor _duelThrowActor;
        private bool _duelThrowActive;
        private bool _duelThrowFired;
        private float _duelThrowX, _duelThrowZ, _duelThrowYaw;
        // 対決ビュー据え置きの送球（issue #512）が実際に発火したか＝投げ手ごとに BeginFieldPlay まで
        // 持ち越す控え。EndDuelThrow は姿勢（transform）を意図的に触らないため（下記コメント参照）、
        // BeginFieldPlay の Snapshot がそのまま撮ると送球フォロースルーの途中を「戻り先」に焼いてしまう
        // （対決ビュー復帰後も送球モーションが再生され続ける実害）。ここを見て Snapshot をアイドルへ
        // すり替える（BeginFieldPlay で読んだら消費して false に戻す）。
        private bool _duelThrowFiredCatcher;
        // 投げ手の**基準**（BasePos/BaseRot）の控え。PlaceFielder は基準を書き換える（守備の役者は置いた所が
        // 基準）が、この送球の投げ手は対決4体と共有の役者で、基準は対決の構え位置・向き。ここを通った
        // 立ちの向き（三塁送球なら約−45°）を基準に焼いたまま BeginFieldPlay が控え、EndFieldPlay が戻すと、
        // 以降ずっと捕手の体の軸が三塁を向いた（2026-08-15 監督報告。issue #607 の縦と同型で、向きと横位置の版）
        private Vector3 _duelThrowBasePos;
        private Quaternion _duelThrowBaseRot;

        /// <summary>
        /// この一投の頭出しを準備する。対象は投げ手が捕手の1本だけ（盗塁は
        /// <c>play.Ball</c> に送球区間を1本しか持たない）。投げ手が捕手でない・クリップが
        /// 見つからない等の対象外なら false を返す＝呼び出し側は従来どおり即座に BeginFieldPlay してよい。
        /// </summary>
        /// <param name="fireAt">クリップを流し始める時刻（TFire）。true のときだけ有効。</param>
        public bool TryBeginDuelThrow(PlaybackPlay play, out float fireAt)
        {
            fireAt = 0f;
            EndDuelThrow();   // 前の送球が畳まれずに残っていたら基準を戻してから始める
            RtnStop();
            if (!Available || play?.Ball == null) return false;

            PlaybackBallSegment throwSeg = null;
            foreach (var seg in play.Ball)
            {
                if (!IsThrowSegment(seg)) continue;
                throwSeg = seg;
                break;
            }
            if (throwSeg == null) return false;

            var who = throwSeg.FromRole;
            if (who != FieldPosition.Catcher) return false;   // 対象は捕手だけ（盗塁の投げ手）。投手の分岐は戻し先の控えが組めず使えない＝持たない（#3027）
            var a = FielderActor(who.Value);
            if (a == null || a.Go == null) return false;

            var e = BuildThrowEvent(play, throwSeg);
            if (LoadClip(e.Anchor.Clip) == null) return false;

            _duelThrow = e;
            _duelThrowActor = a;
            _duelThrowActive = true;
            fireAt = e.TFire;
            return true;
        }

        /// <summary>
        /// 対決ビュー据え置きの送球を1コマ進める。<see cref="TryBeginDuelThrow"/> が真を返した後、
        /// 呼び出し側が毎フレーム絶対時刻で渡す（<see cref="SetFieldTime"/> と同じ方式）。
        /// TFire に達するまでは何もしない＝対決ビューの通常の待機描画のまま。
        /// </summary>
        public void StepDuelThrow(float t)
        {
            if (!_duelThrowActive) return;
            var e = _duelThrow;
            if (t < e.TFire) return;

            if (!_duelThrowFired)
            {
                _duelThrowFired = true;
                // 捕球ポーズ補正（ミットIK・体寄せ）に投げのクリップを奪わせない（issue #512。
                // FixCatcherPose は _catchIndex<0 なら何もしない）
                if (_duelThrowActor == _catcher) { _catchIndex = -1; _duelThrowFiredCatcher = true; }
                var clip = LoadClip(e.Anchor.Clip);
                StartCatcherQuick(e, clip, t);
                _duelThrowActor.Speed = e.Rate;
                _duelThrowActor.HoldSeconds = ThrowHoldSeconds;
                var lp = StagePos(_duelThrowActor);
                _duelThrowX = lp.x;
                _duelThrowZ = lp.z;
                _duelThrowYaw = StageYaw(_duelThrowActor);
                _duelThrowBasePos = _duelThrowActor.BasePos;   // 基準を控える（EndDuelThrow で戻す。上の項）
                _duelThrowBaseRot = _duelThrowActor.BaseRot;
                _ctFire = float.NaN; BeginCatcherThrow(e, _duelThrowYaw);
            }

            // 立ち位置は対決ビューのまま、収録のひねりと踏み出しだけを足す（守備ビューも同じ式の続きを描く）。
            // PlaceFielder は向きの反映と GroundFix（しゃがみ→立ちの縦の追従）を借りる
            float mirror = MirrorSign(_duelThrowActor); var step = CatcherThrowStepAt(e, t, mirror);
            PlaceFielder(_duelThrowActor, _duelThrowX + step.x, _duelThrowZ + step.y, CatcherThrowYawAt(e, t, mirror));
            PoseCatcherQuick(t);
            if (_ball != null && _ballInMitt && _ball.activeSelf) _ball.transform.position = _root.transform.TransformPoint(CatcherQuickBall(ThrowHandNow(e)));
        }

        /// <summary>
        /// 対決ビュー据え置きの送球状態を畳む（BeginFieldPlay への引き渡し後・プレー打ち切り時）。
        /// 投げ手の基準（BasePos/BaseRot）を対決の構えへ戻す＝<b>必ず BeginFieldPlay より前に呼ぶ</b>
        /// （BeginFieldPlay がその時点の基準を控え、EndFieldPlay がそれを戻すため。transform は触らない＝
        /// 見えている送球の姿勢はそのまま、次の打席の巻き戻し先だけを正す）。
        /// </summary>
        public void EndDuelThrow()
        {
            if (_duelThrowFired && _duelThrowActor != null)
            {
                _duelThrowActor.BasePos = _duelThrowBasePos;
                _duelThrowActor.BaseRot = _duelThrowBaseRot;
            }
            _duelThrowActive = false;
            _duelThrowFired = false;
            _duelThrowActor = null;
        }

        /// <summary>
        /// その時刻の球が**送球区間**にいるか（issue #505 ①の残像の切り分け）。
        /// 予定表（<see cref="_throwEvents"/>）ではなく区間そのものを見るのは、予定表が持つのは
        /// リリース時刻だけで**いつ受け手に着くか**を持っていないため。
        /// </summary>
        private bool IsThrowAt(float t)
        {
            if (_fieldPlay?.Ball == null) return false;
            foreach (var seg in _fieldPlay.Ball)
            {
                if (t < seg.T0 || t > seg.T1) continue;
                return seg is EndpointBallSegment eb
                    ? eb.Kind == BallSegmentKind.Throw : seg is ThrowSegment;
            }
            return false;
        }

        /// <summary>
        /// t の球が「打球」か（滞空・転がり・バウンドの区間にいて、まだ誰も送球・保持の区間に入っていない）。
        /// 残像は打球の行方を読ませる線なので、野手が一度触った後（持っている・送球・捕球）は出さない。
        /// 送球の間だけ止める作りだと、刈りで残る最後の1点（送球前に持っていた位置）と捕球後の点が
        /// 結ばれ、捕った瞬間に送球の道筋へ長い線が出ていた。
        /// </summary>
        private bool IsBattedBallAt(float t)
        {
            if (_fieldPlay?.Ball == null) return false;
            bool inBatted = false;
            foreach (var seg in _fieldPlay.Ball)
            {
                if (seg.T0 > t) continue;
                if (seg is ThrowSegment) return false;
                if (seg is EndpointBallSegment eb)
                {
                    if (eb.Kind == BallSegmentKind.Throw || eb.Kind == BallSegmentKind.Carry) return false;
                    if (t <= seg.T1 && (eb.Kind == BallSegmentKind.Flight || eb.Kind == BallSegmentKind.Roll
                                        || eb.Kind == BallSegmentKind.Bounce)) inBatted = true;
                }
                else if (t <= seg.T1) inBatted = true;   // モックの打球区間（2D俯瞰の互換）
            }
            return inBatted;
        }

        /// <summary>その点に一番近い野手（E1 が無いときのフォールバック）。</summary>
        private static FieldPosition NearestFielder(PlaybackPlay play, float t, double x, double y)
        {
            FieldPosition best = FieldPosition.Pitcher;
            float bestD = float.MaxValue;
            foreach (var pos in AllFieldPositions)
            {
                var p = PlaybackEvaluator.FielderAt(play, pos, t).Pos;
                float d = new Vector2((float)(p.X - x), (float)(p.Y - y)).magnitude;
                if (d < bestD) { bestD = d; best = pos; }
            }
            return best;
        }

        /// <summary>その野手が <paramref name="beforeT"/> より前に球を手にした時刻（無ければ 0）。</summary>
        private float CatchTimeOf(FieldPosition pos, float beforeT)
        {
            float t = 0f;
            foreach (var e in _catchEvents)
                if (e.Pos == pos && e.TCatch <= beforeT + 1e-4f && e.TCatch > t) t = e.TCatch;
            return t;
        }

        /// <summary>
        /// その野手が送球を流し始められる最も早い時刻。通常は捕球の時刻。走りながら掬った外野ゴロ（engine が捕球の後に
        /// <see cref="MoveProfile.RunOut"/> で数歩運ぶ）は、その運びが終わる時刻（issue #1552）。
        /// 送球の収録は足を据えた投げ方なので、engine の位置が動いている間に流すと体が地面を滑る。
        /// </summary>
        private float ThrowFloorOf(PlaybackPlay play, FieldPosition who, float beforeT)
        {
            float catchAt = CatchTimeOf(who, beforeT);
            if (catchAt <= 0f || play?.Moves == null) return catchAt;
            IReadOnlyList<PlaybackMove> segs;
            if (!play.Moves.TryGetValue(who, out segs) || segs == null) return catchAt;
            float floor = catchAt;
            foreach (var m in segs)
                if ((m.Profile == MoveProfile.RunOut && (float)m.T0 - catchAt is > -0.05f and < 0.3f   // 飛球は、捕る時刻を球がグラブの高さを通る時刻まで遡らせている
                        // こぼした球を拾って戻る外野手（issue #2393）も、戻り終えてから投げる
                        || play.Fumbled && IsOutfield(who) && (float)m.T0 >= catchAt - 1e-3f)
                    && (float)m.T1 <= beforeT + 1e-4f)
                    floor = Mathf.Max(floor, (float)m.T1);
            return floor;
        }

        /// <summary>投球が捕手へ着く時刻＝投球セグメントの終端（無ければ 0）。捕手の握り替え圧縮
        /// （盗塁の二塁送球）で「捕球の瞬間」として使う＝捕球イベントが無い経路の代替（issue #485）。</summary>
        private static float PitchArriveOf(PlaybackPlay play)
        {
            float t = 0f;
            if (play?.Ball == null) return t;
            foreach (var seg in play.Ball)
            {
                bool isPitch = seg is EndpointBallSegment eb ? eb.Kind == BallSegmentKind.Pitch : seg is PitchSegment;
                if (isPitch && (float)seg.T1 > t) t = (float)seg.T1;
            }
            return t;
        }

        /// <summary>
        /// 予定の時刻が来た送球クリップを流す。捕球と同じく**絶対時刻で判定する**
        /// （カウントダウンを持たない＝途中の時刻から再生を始めても同じ絵になる）。
        /// </summary>
        private void FireDueThrows(float t)
        {
            for (int i = 0; i < _throwEvents.Count; i++)
            {
                var e = _throwEvents[i];
                if (e.Fired || t < e.TFire) continue;
                if (IsRunningThrowEvent(e.From, e.TRelease))
                {
                    // 走りながら投げる（issue #3288）: 脚は走りのまま、上半身だけ投げる収録を重ねる
                    BeginRunningThrowOverlay(e);
                    e.Fired = true;
                    _throwEvents[i] = e;
                    continue;
                }
                var a = FielderActor(e.From);
                var clip = LoadClip(e.Anchor.Clip);
                if (a != null && clip != null)
                {
                    // 頭出し。TFire ≥ TStart は上の予定で保証済み＝ここで Max(0,…) を挟まない。
                    // Rate は捕手の握り替え圧縮（issue #485。非捕手・窓が足りる捕手は 1＝従来と恒等）。
                    float head = (t - e.TStart) * e.Rate;
                    // 頭の上で捕った球は、手を下ろしながら投げる構えへ移る（切り替えると両手が頭上から胸へ1コマで跳ぶ）
                    if (HoldsUnderFly(e.From, t))
                        CrossfadeActorToClip(a, clip, head, e.Anchor.Release + ThrowFollowSeconds, UnderFlyThrowFade(t, e.TRelease), 1f);
                    else if (CatcherThrowsQuick(e)) { if (!CqRunning) StartCatcherQuick(e, clip, t); }   // 対決ビューから続けて流しているときは、そのまま
                    else
                    {
                        bool snap = IsStepThrowEvent(e.From, e.TRelease) && _stepThrow.Snap;
                        if (snap) { StartPivotSnap(a); head = StepClipT(_stepThrow, t); }
                        SetActorClip(a, clip, head, e.Anchor.Release + (IsStepThrowEvent(e.From, e.TRelease) ? StepFollowSeconds : ThrowFollowSeconds));
                    }
                    a.Speed = e.Rate;                    // 走りの倍率を持ち越さない（捕手だけ握り替え圧縮の倍率）
                    a.HoldSeconds = ThrowHoldSeconds;    // 投げ終わりの形を見せてから待機へ戻る
                    FielderMotion st;
                    if (_loco.TryGetValue(e.From, out st))
                    {
                        st.Ladder = int.MinValue;        // 走りの段の管理から外す
                        st.CatchEvent = -1;              // グラブIKを切る（捕球の重みが振りかぶりへ食い込まない）
                        st.CatchUntil = e.TRelease + (IsStepThrowEvent(e.From, e.TRelease) ? StepFollowSeconds : ThrowFollowSeconds + ThrowHoldSeconds);
                        // ⚠ ここで的へ**スナップしない**（issue #505 ②）。旧実装は `st.Yaw = e.Yaw` で、
                        //    捕球の向き（球へ向いている）から 51〜173° を1コマで反転していた＝
                        //    絵では「変な方向を向いていた人が瞬間移動で的を向く」。
                        //    捕球中に開き切れなかった残りだけを、リリースの**1コマ前まで**に回し切る
                        //    （当てたい瞬間に間に合わせる作法は design-18 §4.5-③ の IK と同じ）。
                        st.ThrowYawTo = e.Yaw;
                        if (IsStepThrowEvent(e.From, e.TRelease)) { _stepThrow.YawAtFire = st.Yaw; a.LoopCarry = false; }   // ここから投げる向きへ回す
                        if (e.From == FieldPosition.Catcher) BeginCatcherThrow(e, st.Yaw);
                        if (AfterRelayCatch(e.From, t)) _relayToThrow = e.From;   // 同じ収録どうしの切り替えなので、つなぎを自分で頼む（issue #3642）
                        float rest = Mathf.Abs(Mathf.DeltaAngle(st.Yaw, e.Yaw));
                        float span = Mathf.Max(1f / PoseFps, e.TRelease - 1f / PoseFps - t);
                        st.ThrowYawRate = rest / span;
                        _throwTurnRestMax = Mathf.Max(_throwTurnRestMax, rest);
                        _throwTurnRateMax = Mathf.Max(_throwTurnRateMax, st.ThrowYawRate);
                        _loco[e.From] = st;
                        var p = PlaybackEvaluator.FielderAt(_fieldPlay, e.From, t).Pos;
                        var throwEntry = EntryOffsetAt(st, t);
                        PlaceFielder(a, (float)p.X + throwEntry.x, (float)p.Y + throwEntry.y, st.Yaw);
                    }
                    _throwHeadMin = Mathf.Min(_throwHeadMin, head);
                    _throwWindupMin = Mathf.Min(_throwWindupMin, e.TRelease - e.TFire);
                }
                e.Fired = true;
                _throwEvents[i] = e;
            }
        }

        /// <summary>閉じる・開くときの体の回り方の上限[度/秒]（下限。実際は開く角度÷開きの秒から上げる）。</summary>
        private const float ThrowOpenRateDegPerSec = 720f;

        /// <summary>
        /// その野手が時刻 t に送球の振りかぶり中なら、描く体の向き（閉じた向き→的へ開く）を返す（issue #1095）。
        /// 閉じる量は収録ごとの <see cref="FieldThrowAnchor.ClosedYawDeg"/>（外野手は <see cref="FieldThrowAnchor.OutfieldClosedYawDeg"/>）。
        /// 閉じた構えを保ち、収録ごとの <see cref="FieldThrowAnchor.OpenSeconds"/> で的の向き（e.Yaw）へ開き切る
        /// ＝球が手を離れる瞬間の向きは従来どおり。
        /// </summary>
        private bool ThrowClosedYaw(FieldPosition pos, float t, out float yaw, out float rate)
        {
            yaw = 0f;
            rate = ThrowOpenRateDegPerSec;
#if UNITY_EDITOR
            if (DuelTuning.ThrowClosedWindupOffForCapture) return false;
#endif
            for (int i = 0; i < _throwEvents.Count; i++)
            {
                var e = _throwEvents[i];
                if (e.From != pos || !e.Fired || t < e.TFire || t >= e.TRelease) continue;
                if (IsRunningThrowEvent(e.From, e.TRelease)) return false;   // 走る向きのまま（胸だけ閉じる・issue #3288）
                float closed = IsOutfield(pos) ? e.Anchor.OutfieldClosedYawDeg : e.Anchor.ClosedYawDeg;
#if UNITY_EDITOR
                if (IsOutfield(pos) && DuelTuning.OutfieldClosedYawOverrideForCapture >= 0f) closed = DuelTuning.OutfieldClosedYawOverrideForCapture;
#endif
                if (Mathf.Abs(closed) < 1e-3f) return false;
                // 左投げ（鏡映親の下）はグラブの腕が逆側へ開く＝閉じる向きも逆
                closed *= MirrorSign(FielderActor(pos));
                float openSec = e.Anchor.OpenSeconds;
                float openEnd = e.Anchor.OpenAtRelease ? e.TRelease : e.TRelease - 1f / PoseFps;
#if UNITY_EDITOR
                if (DuelTuning.ThrowOpenSecondsOverrideForCapture > 0f) openSec = DuelTuning.ThrowOpenSecondsOverrideForCapture;
                if (DuelTuning.ThrowOpenEndLeadOverrideForCapture >= 0f) openEnd = e.TRelease - DuelTuning.ThrowOpenEndLeadOverrideForCapture;
#endif
                float u = Mathf.InverseLerp(openEnd - openSec, openEnd, t);
                float w = 1f - u * u * (3f - 2f * u);
                yaw = e.Yaw + closed * w;
                // 開きを openSec で回し切れる速さ（smoothstep の最大傾き 1.5 倍＋余裕）
                rate = Mathf.Max(ThrowOpenRateDegPerSec, 1.6f * Mathf.Abs(closed) / openSec);
                return true;
            }
            return false;
        }

        /// <summary>
        /// この時刻の球が野手の手・グラブに収まっているか（<see cref="FieldBallPoint"/> が毎コマ決める）。
        /// 収まっている間は球の影を消す（issue #1081）。影は飛んでいる球の高さを読む手がかり（#401①）で、
        /// 実寸・ほぼ黒の丸なので、捕った後もグラブの真下＝足元に残ると「球が地面に落ちた」ように見えた。
        /// </summary>
        private bool _ballHeldNow;

        /// <summary>
        /// 球の位置（stage-local）。engine の真値を基本に、**手に持っている間**と
        /// **手を離れた直後**だけ差し替える（design-15 の3区間）。
        ///   ① 手の中 … 捕ってから投げるまで＝投げ手の手ボーンの子と同じ位置
        ///   ② 寄せ  … リリース直後、手と engine の送球線の差を <see cref="ThrowHandoffSeconds"/> で 0 へ
        ///   ③ 受け  … 捕球点（F5）
        /// </summary>
        private Vector3 FieldBallPoint(Vector3 enginePos, float t)
        {
            _ballHeldNow = false;
            // 本塁打はスタンドに当たったら、そこで跳ねて止まる（issue #704。engine の弾道は地面まで沈む）
            if (StandHitBallPoint(t) is { } onStand) return onStand;
            for (int i = 0; i < _throwEvents.Count; i++)
            {
                var e = _throwEvents[i];
                if (t >= e.TFire && t < e.TRelease)
                {
                    // ⚠ 球は**描かれている手**に付ける（アンカー時刻の幾何解ではなく）。ポーズは12fpsで
                    //    手は 12.9m/s 出るので、1コマぶん（83ms）で 1m 動く＝幾何解に貼ると
                    //    リリースの瞬間に球が手から1m飛ぶ
                    var h = ThrowHandNow(e);
                    // 捕球と同時に投げ始める送球（握り替えの窓が短い）は、捕ったコマで球が投げる手へ跳ばないよう
                    // 捕球点から手へ短く運ぶ（issue #2243 F）
                    if (TryExchangeFromCatch(e, t, out var exFrom, out float exW)) h = Vector3.Lerp(exFrom, h, exW);
                    else h = GloveToThrowingHand(e, t, h);
                    if (IsRunningThrowEvent(e.From, e.TRelease)) h = _rt.BareHand ? ThrowHandNow(e) : RunningThrowBallInHands(e, t, h);
                    if (IsStepThrowEvent(e.From, e.TRelease)) h = StepThrowBallInHands(t, ThrowHandNow(e));
                    h = SlideBallInHands(e, t, h);
                    if (CatcherThrowsQuick(e)) h = CatcherQuickBall(ThrowHandNow(e));
                    e.HandAtRelease = h;
                    _throwEvents[i] = e;
                    _ballHeldNow = true;
                    return h;
                }
                if (t >= e.TRelease && t < e.TRelease + ThrowHandoffSeconds)
                {
                    // 横ずれ＝球が手を離れた点の、送球線に対する直交成分。体の向きを的へ合わせて
                    // いるので 0 に近いはず（大きいと「投げた向きと球の行き先が折れて」見える）
                    var line = new Vector2(e.SegEnd.x - e.SegStart.x, e.SegEnd.z - e.SegStart.z);
                    var d = new Vector2(e.HandAtRelease.x - e.SegStart.x, e.HandAtRelease.z - e.SegStart.z);
                    if (line.sqrMagnitude > 1e-6f)
                    {
                        var n = line.normalized;
                        var lat = Mathf.Abs(d.x * n.y - d.y * n.x);
                        _throwLateralMax = Mathf.Max(_throwLateralMax, lat);
                        if (_throwLaterals.Count < 64) _throwLaterals.Add(lat);
                    }
                    float u = Mathf.InverseLerp(e.TRelease, e.TRelease + ThrowHandoffSeconds, t);
                    float w = 1f - u * u * (3f - 2f * u);
                    return enginePos + (e.HandAtRelease - e.SegStart) * w;
                }
            }
            return SlideBouncedBall(BlendToCatchPoint(enginePos, t), t);
        }

        /// <summary>
        /// 送球中に**実際に描かれている体の向き**を採る（issue #505 ②）。
        ///
        /// root の向き（<c>st.Yaw</c>）は <c>PlaceFielder</c> が毎コマ的へ向け直しているので、
        /// 「向きの差」を root で測っても必ず 0 になる。監督が見ているのは**クリップが描く体**なので
        /// 骨から採る。物差しは <c>DuelMotionSpike.RunFielderFacingProbe</c> と同じ:
        ///   ・腰 … Hips ボーンの前方（＝足と骨盤の向き。「変な方向を向いて投げ始める」はここ）
        ///   ・胸 … 肩の線の法線（投球動作では**閉じているのが正しい**＝腰と別に見る）
        /// ステージローカルへ落としてから角度にする（<c>st.Yaw</c> と同じ座標系＝+Z が 0）。
        /// </summary>
        private bool DrawnBodyYaw(Actor a, out float hipsDeg, out float chestDeg)
        {
            hipsDeg = chestDeg = 0f;
            if (a == null || a.Animator == null || _root == null) return false;
            var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips);
            var ra = a.Animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var la = a.Animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            if (hips == null || ra == null || la == null) return false;

            var hf = _root.transform.InverseTransformDirection(hips.rotation * Vector3.forward);
            hf.y = 0f;
            if (hf.sqrMagnitude < 1e-6f) return false;
            hipsDeg = Mathf.Atan2(hf.x, hf.z) * Mathf.Rad2Deg;

            // 肩の線 × 上 ＝ 胸の法線。左右の肩の順序は「右−左 と 上 の外積が前」になる向きで採る
            var cf = _root.transform.InverseTransformDirection(
                Vector3.Cross(ra.position - la.position, Vector3.up));
            cf.y = 0f;
            chestDeg = cf.sqrMagnitude < 1e-6f ? hipsDeg : Mathf.Atan2(cf.x, cf.z) * Mathf.Rad2Deg;
            return true;
        }

        /// <summary>
        /// 送球の「投げ始め」と「リリース」で体の向きを1回ずつ焼く（issue #505 ②の切り分け）。
        /// ポーズは12fpsなので**ポーズが進んだ回だけ**呼ぶ（毎フレーム呼んでも値は同じ）。
        /// </summary>
        private void MeasureThrowFacing(float t)
        {
            for (int i = 0; i < _throwEvents.Count; i++)
            {
                var e = _throwEvents[i];
                // 投げ始めの**手前**も採る。ここが的から大きく外れていると、絵は
                // 「変な方向を向いていた人が、投げる瞬間にいきなり的を向く」に見える（issue #505 ②）
                bool wantPre = !e.MeasHasFire && t < e.TFire && t >= e.TFire - 1.0f;
                bool wantFire = e.Fired && !e.MeasHasFire && t >= e.TFire;
                bool wantRel = e.Fired && !e.MeasHasRel && t >= e.TRelease;
                bool wantMid = e.Fired && !e.MeasHasRel && t >= e.TFire && t < e.TRelease;
                if (!wantPre && !wantFire && !wantRel && !wantMid) continue;

                float hips, chest;
                if (!DrawnBodyYaw(FielderActor(e.From), out hips, out chest)) continue;
                if (wantMid)
                {
                    var ga = FielderActor(e.From)?.Animator;
                    var ls = ga != null ? ga.GetBoneTransform(HumanBodyBones.LeftUpperArm) : null;
                    var lh = ga != null ? ga.GetBoneTransform(HumanBodyBones.LeftHand) : null;
                    if (ls != null && lh != null)
                    {
                        var v = _root.transform.InverseTransformDirection(lh.position - ls.position);
                        v.y = 0f;
                        if (v.magnitude > e.MeasGloveArmLen)
                        {
                            e.MeasGloveArmLen = v.magnitude;
                            e.MeasGloveArmDeg = Mathf.DeltaAngle(e.Yaw, Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg);
                        }
                    }
                    // 振りかぶりの途中（端の2点だけでは「途中で大きく開いてから戻る」が見えない）
                    float hd = Mathf.DeltaAngle(e.Yaw, hips), cd = Mathf.DeltaAngle(e.Yaw, chest);
                    if (Mathf.Abs(hd) > Mathf.Abs(e.MeasHipsMidMaxDeg)) { e.MeasHipsMidMaxDeg = hd; e.MeasMidMaxT = t; }
                    if (Mathf.Abs(cd) > Mathf.Abs(e.MeasChestMidMaxDeg)) e.MeasChestMidMaxDeg = cd;
                    if (!wantFire && !wantRel) { _throwEvents[i] = e; continue; }
                }
                if (wantPre)
                {
                    e.MeasHipsPreDeg = Mathf.DeltaAngle(e.Yaw, hips);
                    e.MeasPreT = t;
                    e.MeasHasPre = true;
                    _throwEvents[i] = e;
                    continue;
                }
                if (wantFire)
                {
                    e.MeasHipsFireDeg = Mathf.DeltaAngle(e.Yaw, hips);
                    e.MeasChestFireDeg = Mathf.DeltaAngle(e.Yaw, chest);
                    e.MeasHasFire = true;
                }
                if (wantRel)
                {
                    var actor = FielderActor(e.From);
                    if (actor != null && actor.Go != null)
                        e.MeasBodyAtRel = _root.transform.InverseTransformPoint(actor.Go.transform.position);
                    var lf = actor?.Animator != null ? actor.Animator.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
                    var rf = actor?.Animator != null ? actor.Animator.GetBoneTransform(HumanBodyBones.RightFoot) : null;
                    if (lf != null && rf != null)
                    {
                        var v = _root.transform.InverseTransformDirection(lf.position - rf.position);
                        v.y = 0f;
                        if (v.sqrMagnitude > 1e-6f) e.MeasStrideDeg = Mathf.DeltaAngle(e.Yaw, Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg);
                    }
                    e.MeasHipsRelDeg = Mathf.DeltaAngle(e.Yaw, hips);
                    e.MeasChestRelDeg = Mathf.DeltaAngle(e.Yaw, chest);
                    e.MeasHipsSwingDeg = e.MeasHasFire
                        ? Mathf.DeltaAngle(e.MeasHipsFireDeg, e.MeasHipsRelDeg) : 0f;
                    e.MeasHasRel = true;
                    _throwFacingWorst = Mathf.Max(_throwFacingWorst, Mathf.Abs(e.MeasHipsFireDeg));
                    _throwFacingSwingWorst = Mathf.Max(_throwFacingSwingWorst, Mathf.Abs(e.MeasHipsSwingDeg));
                    if (e.MeasHasPre)
                        _throwFacingPreWorst = Mathf.Max(_throwFacingPreWorst, Mathf.Abs(e.MeasHipsPreDeg));
                }
                _throwEvents[i] = e;
            }
        }

        private float _throwFacingWorst, _throwFacingSwingWorst, _throwFacingPreWorst;
        private float _throwTurnRestMax, _throwTurnRateMax;
        private int _trailOnThrowFrames;

        /// <summary>
        /// 捕球と同時に始まる送球で、球をグラブから投げる手へ運ぶ秒（issue #2243 F）。送球の収録は捕球のコマから流れ、
        /// 球は描かれている投げる手に付くので、そのままだと捕ったコマで球が約1m跳んだ（実測: 同時に投げ始める9件中8件）。
        /// </summary>
        private const float ThrowExchangeSeconds = 0.15f;

        /// <summary>この秒以内に捕った球を投げる送球を「捕球と同時に始まる」とみなす[s]。</summary>
        private const float ThrowExchangeMatchSeconds = 0.05f;

        /// <summary>
        /// 送球 <paramref name="e"/> が捕球と同時に始まるなら、運び始めの点（捕球点を、捕ってから体が進んだぶん運んだ点）と
        /// 投げる手への重み（0→1）を返す。捕球の後しばらく持ってから投げる送球（球はグラブに収まってから投げる収録へ渡る）は対象外。
        /// </summary>
        private bool TryExchangeFromCatch(FieldThrowEvent e, float t, out Vector3 from, out float w)
        {
            from = Vector3.zero;
            w = 1f;
            float span = Mathf.Min(ThrowExchangeSeconds, 0.5f * (e.TRelease - e.TFire));
            if (span <= 1e-3f || t >= e.TFire + span || _fieldPlay == null) return false;
            for (int i = 0; i < _catchEvents.Count; i++)
            {
                var c = _catchEvents[i];
                if (c.Pos != e.From || !HoldsBall(c.Kind) || Mathf.Abs(c.TCatch - e.TFire) > ThrowExchangeMatchSeconds) continue;
                // 捕った瞬間の球の位置＝捕球点。体（engine の位置＋捕球の寄せ）が進んだぶんだけ一緒に運ぶ
                var p0 = PlaybackEvaluator.FielderAt(_fieldPlay, c.Pos, c.TCatch).Pos;
                var p1 = PlaybackEvaluator.FielderAt(_fieldPlay, c.Pos, t).Pos;
                from = c.Point + new Vector3((float)(p1.X - p0.X), 0f, (float)(p1.Y - p0.Y));
                float u = Mathf.Clamp01((t - e.TFire) / span);
                w = u * u * (3f - 2f * u);
                return true;
            }
            return false;
        }

        /// <summary>いま描かれている利き手の中の球の位置（stage-local）。</summary>
        private Vector3 ThrowHandNow(FieldThrowEvent e)
        {
            var a = FielderActor(e.From);
            if (a == null || a.Animator == null) return e.HandAtRelease;
            var hand = a.Animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (hand == null) return e.HandAtRelease;
            // 手の中心＝手首→中指付け根の中点。手ボーンの原点は手首なので、そのままだと球が手首に刺さる
            // （design-18 §3.3.1・HoldBallInHand と同じ作法）
            var tip = a.Animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            var w = HandCenter(hand, tip);
            return _root.transform.InverseTransformPoint(w);
        }

        private float _throwWindupMin, _throwHeadMin, _throwLateralMax, _throwAimErrMax;
        // 送球1本ごとの横ずれ（コマごとに入るので同じ送球が数回入る。分布を見る用・撮影ハーネス向け）
        private readonly List<float> _throwLaterals = new();
        /// <summary>【撮影ハーネス用】このプレーの送球の横ずれ[m]（手放し直後のコマごと）。</summary>
        public IReadOnlyList<float> ThrowLateralsForCapture => _throwLaterals;

        /// <summary>
        /// 【撮影ハーネス用】送球の受け入れ実測。
        ///
        /// <c>頭出し</c> は「クリップの頭をどれだけ捨てたか」[s]。**負になってはいけない**
        /// （負＝球を持つ前に投げ終わっている＝design-18 §4.5-③ の実害と同型）。
        /// <c>見せる振り</c> は投げ始めてから球が出ていくまで[s]＝0 だとクリップが一瞬で飛ぶ。
        /// <c>横ずれ</c> は球が手を離れた点と engine の送球線の**横方向**の差[m]＝
        /// 「投げた向きと球の飛ぶ向きが折れて見える量」。体の向きを的へ合わせているので 0 に近いはず。
        /// <c>向きの差</c>（<c>aimErrDeg</c>）は **root の向き**と「野手→的」の方角の差[度]（issue #399 ③）。
        /// ⚠ いまは <c>Yaw</c> にその方角そのものを入れているので**構造上ゼロ**＝何も検出できない。
        /// 残してあるのは「root は的を向いている」ことの表明で、絵の判定には使えない（issue #505 ②）。
        /// <c>hipsFire/chestFire</c> が**投げ始めに描かれている体の向き**と的の差[度]、
        /// <c>hipsRel/chestRel</c> がリリースの瞬間の同じ物、<c>hipsSwing</c> がその間に腰が回った量＝
        /// 「変な方向を向いて投げ始め、途中でくるっと向き直る」の量。腰で見るのは、胸は投球動作で
        /// 閉じているのが正しいから（足と骨盤の向きが「体の向き」）。
        /// **どれも絵では読めない**（どれも「野手が投げている」だけ）。
        /// </summary>
        public string FieldThrowDiagForCapture()
        {
            var sb = new StringBuilder();
            sb.AppendLine("送球予定=" + _throwEvents.Count + "件\t頭出しの最小="
                + (_throwHeadMin > 1e6f ? 0f : _throwHeadMin).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                + "s\t見せる振りの最小="
                + (_throwWindupMin > 1e6f ? 0f : _throwWindupMin).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                + "s\t横ずれの最悪="
                + _throwLateralMax.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                + "m\t向きの差の最悪="
                + _throwAimErrMax.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "°"
                + "\t投げ始めの腰の差の最悪="
                + _throwFacingWorst.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "°"
                + "\t腰が回る量の最悪="
                + _throwFacingSwingWorst.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "°"
                + "\t投げ始め直前の腰の差の最悪="
                + _throwFacingPreWorst.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "°"
                + "\t捕りながら開いた最大="
                + _catchOpenMax.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "°"
                + "\t投げ始めに残った回頭="
                + _throwTurnRestMax.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "°"
                + "（最大 "
                + _throwTurnRateMax.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + "°/s）"
                + "\t送球中に残像が写ったコマ=" + _trailOnThrowFrames);
            sb.AppendLine("from\tto\ttRelease\ttStart\ttFire\tdistM\thandY\taimErrDeg"
                + "\thipsPre\tpreT\thipsFire\tchestFire\thipsRel\tchestRel\thipsSwing\thipsMidMax\tchestMidMax\tmidMaxT\tbody-segStart\tgloveArm\tarmLen\tstride\tclip");
            foreach (var e in _throwEvents)
                sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}\t{1}\t{2:F2}\t{3:F2}\t{4:F2}\t{5:F1}\t{6:F2}\t{7:F1}"
                    + "\t{8:F1}\t{9:F2}\t{10:F1}\t{11:F1}\t{12:F1}\t{13:F1}\t{14:F1}\t{16:F1}\t{17:F1}\t{18:F2}\t({19:F2},{20:F2})\t{21:F0}\t{22:F2}\t{23:F0}\t{15}",
                    e.From, e.To, e.TRelease, e.TStart, e.TFire, e.DistM, e.HandAtRelease.y, e.AimErrDeg,
                    e.MeasHipsPreDeg, e.MeasPreT,
                    e.MeasHipsFireDeg, e.MeasChestFireDeg, e.MeasHipsRelDeg, e.MeasChestRelDeg,
                    e.MeasHipsSwingDeg,
                    e.Anchor.Clip.Replace("AA_Baseball_Defender_", "").Replace("AA_Baseball_", ""),
                    e.MeasHipsMidMaxDeg, e.MeasChestMidMaxDeg, e.MeasMidMaxT,
                    e.MeasBodyAtRel.x - e.SegStart.x, e.MeasBodyAtRel.z - e.SegStart.z,
                    e.MeasGloveArmDeg, e.MeasGloveArmLen, e.MeasStrideDeg));
            return sb.ToString();
        }

        // ---- 走者（F7） ---------------------------------------------------------
        //
        // 守備と同じ「位置は engine・芝居は Unity」。違いは2つだけ:
        //   ・走者は engine の <c>RunnerAt</c> が**線形補間**（野手の easeIO と違って速度が一定）
        //   ・塁に着いたら止まる＝到達の演技が要る（走り抜け／スライディング成功／失敗）

        /// <summary>同時に出せる走者の上限（三塁まで＋打者走者）。</summary>
        private const int MaxRunners = 4;

        /// <summary>
        /// 走者の走行クリップ。歩き・走りは攻撃側の収録、全力だけ守備側の収録を借りる。
        ///
        /// ⚠ 借りるのは**実測がそう言っている**から。engine のモックは本塁→一塁に 6.5〜9.1 m/s を
        /// 要求するが、攻撃側の走りループは 3.98 m/s しか無く、倍率が 1.64〜2.29 ＝ F4 で決めた
        /// 上限 1.45 を大きく超える（足が目に見えて空回りする）。全力ループ 5.11 m/s なら 1.28〜1.79 で、
        /// 少なくとも段の中では一番マシになる。素体もリグも同じで、全力疾走に攻守の区別は無い。
        /// </summary>
        private static readonly LocoClip[] RunnerLadder =
        {
            new LocoClip("AA_Baseball_Offense_Base_Walking", 1.14f, -1f),
            new LocoClip("AA_Baseball_Offense_Base_Running", 3.98f, -17f),
            new LocoClip("AA_Baseball_Defender_Movement_Sprint_Loop", 5.11f, -12.9f),
        };

        /// <summary>走者の待機（塁上でのリード）。</summary>
        private const string RunnerIdleClipName = "AA_Baseball_Offense_Crouch_Idle_Loop_Type01";

        /// <summary>
        /// 塁に着く演技1本ぶんのアンカー（実測 2026-08-01・<c>DuelMotionSpike.RunRunnerArriveProbe</c>／
        /// <c>out/duel-stage/runner.tsv</c>）。<see cref="Touch"/> は engine の走者レッグの終端（T1）へ合わせる瞬間。
        ///
        /// ⚠ **その瞬間の定義はクリップごとに違う**（捕球で2種・守備の走り込みで3種あったのと同じ）。
        ///   走り抜け・スライディング成功 … 地面の高さの手足が最も前へ出た時刻（＝塁を踏む/触る）
        ///   スライディング失敗           … 腰が最も低くなった時刻（＝滑り込みの接地）。
        ///     この収録は「触る」のが 2.06s と遅く、それはタッチされた後に塁へ手を伸ばし直す芝居で、
        ///     そこを T1 に合わせると滑り込みが1.5秒も早く終わってしまう
        /// ⚠ Type02 は採らない。前置きが長く（触るまで 1.34s・腰が沈むまで 4.30s）、走者レッグより
        ///   長い頭出しが要る場面が出る。Type01 は 0.58〜0.62s で収まる。
        /// </summary>
        private readonly struct RunnerArriveAnchor
        {
            public readonly string Clip;
            public readonly float Touch;
            /// <summary>その瞬間に塁へ触れている手足の**アクターローカル**水平位置（右/前[m]）。</summary>
            public readonly float TouchX, TouchZ;

            public RunnerArriveAnchor(string clip, float touch, float touchX, float touchZ)
            {
                Clip = clip; Touch = touch; TouchX = touchX; TouchZ = touchZ;
            }
        }

        private static readonly RunnerArriveAnchor ArriveRunThrough =
            new("AA_Baseball_Offense_Running_To_Base", 0.68f, 0.370f, 0.532f);
        private static readonly RunnerArriveAnchor ArriveSlideSafe =
            new("AA_Baseball_Offense_Base_Sliding_Type01_Succ", 0.62f, 0.550f, 0.409f);
        private static readonly RunnerArriveAnchor ArriveSlideOut =
            new("AA_Baseball_Offense_Base_Sliding_Type01_Fail", 0.58f, -0.003f, 0.484f);
        /// <summary>
        /// 帰塁する走者（タッチアップ待ち・エンドランの戻り等）が頭から突っ込む到達演技（issue #524）。<c>Sliding_Type02_Succ</c>
        /// （頭から滑る収録）を使うが、全尺は使わず突っ込む区間（clip 0.50s〜1.34s）だけを切り取る＝
        /// <see cref="Touch"/>=1.34 を短い帰塁レッグに当てると <c>tStart</c> が自動的に負になり、
        /// クリップは自動的に途中（伸び切り〜着地〜触る）から始まる（issue #524 実測④）。
        /// </summary>
        private static readonly RunnerArriveAnchor ArriveDiveBack =
            new("AA_Baseball_Offense_Base_Sliding_Type02_Succ", 1.34f, -0.126f, 0.761f);

        /// <summary>
        /// タッチする側（受け手）の演技1本ぶんのアンカー（issue #489）。走者側の
        /// <see cref="RunnerArriveAnchor"/> と同型で、走者が滑ってアウトになる
        /// <see cref="ArriveSlideOut"/> の**相手役**。これが無いと、走者だけが滑って倒れ
        /// 野手は棒立ちのまま＝「アウトになった理由が絵に無い」（2026-08-07 実機確認）。
        /// </summary>
        private readonly struct TagOutAnchor
        {
            public readonly string Clip;
            /// <summary>クリップ内でタッチが起きる時刻[s]（構えからグラブの変位が最大になる瞬間）。</summary>
            public readonly float Moment;
            /// <summary>
            /// タッチの瞬間のグラブの水平位置（**アクターのローカル**・右/前[m]）。
            /// 捕球（<see cref="FieldCatchAnchor.GloveX"/>）と同じ理由で解剖学的な軸では採らない。
            /// 体をどちらへ向ければグラブが走者の方を向くかをここから出す。
            /// </summary>
            public readonly float GloveX, GloveZ;

            public TagOutAnchor(string clip, float moment, float gloveX, float gloveZ)
            {
                Clip = clip; Moment = moment; GloveX = gloveX; GloveZ = gloveZ;
            }
        }

        /// <summary>
        /// 二塁・三塁でのタッチ（実測 2026-08-07・<c>DuelMotionSpike.RunTagOutProbe</c>／
        /// <c>out/duel-stage/tagout.tsv</c>）。グラブ対地高 0.177m ＝滑り込む走者へ低く差し出す形で、
        /// <see cref="ArriveSlideOut"/> の相手役として噛み合う。
        /// 本塁のタッチ（<c>AA_Baseball_Catcher_Tag_Out</c>）はグラブ高 1.576m と別物なので同じ表に置かない
        /// （本塁は捕手の役でクリップも構図も違う＝必要になったら別のアンカーとして足す）。
        /// </summary>
        private static readonly TagOutAnchor DefenderTagOut =
            new("AA_Baseball_Defender_Tag_Out", 0.88f, -0.286f, 0.290f);

        /// <summary>タッチの形を見せてから待機へ戻るまでの据え置き[s]（捕球の <c>CatchHoldSeconds</c> と同型）。</summary>
        private const float TagHoldSeconds = 0.45f;

        /// <summary>本塁でタッチする間[s]＝判定のタッチ秒（実ゲームは C#既定で走る＝<c>data/coefficients.yaml</c> の
        /// <c>home_tag_seconds</c> と同じ値）。セーフで球が先に着いた本塁で、間に合わないタッチの時刻を決める（issue #1870 案C）。</summary>
        private static readonly float HomeTagSecondsF =
            (float)new KokoSim.Engine.Match.Game.BaserunningCoefficients().HomeTagSeconds;

        /// <summary>盗塁のセーフで、走者が着いてから何秒後に届いた球までタッチに行くか（これより遅いと、もう間に合わないと分かっているので触りに行かない）と、
        /// そのタッチの再生倍率（issue #3608）。</summary>
        private const float StealLateCatchSeconds = 0.6f, StealLateTagRate = 2.6f;

        /// <summary>盗塁で滑り込む走者を下げる量[m]と、下げ始める秒（着く何秒前か）、立ち上がりながらベースへ乗る区間（着いてからの秒）、
        /// 受け手が触る点（ベースの中心から走者の来る側へ[m]）（issue #3608）。</summary>
        private const float StealSlideBackM = 0.70f, StealBackBlendSeconds = 2.6f, StealRiseFromSeconds = 0.30f, StealRiseToSeconds = 1.10f,
            StealContactM = 0.35f;
        /// <summary>セーフの走者が立ち上がったとき、下げた量をどれだけ残すか（ベースの手前の縁に立つ＝触りに来た受け手と体が重ならない・issue #3617）。</summary>
        private const float StealStandShare = 0.28f;

        /// <summary>レッグの終点を本塁と見なす半径[m]（本塁は原点）。</summary>
        private const float HomeBagRadiusM = 0.5f;

        /// <summary>本塁への送球を、本塁からこの距離[m]より離れて捕ったら「横で捕った」とみなす（判定のグラブの届く幅と同じ・issue #3550）。</summary>
        private const float OffLineCatchM = 0.6f;
        /// <summary>本塁のアウトで触る点（本塁の中心から三塁線の側へ[m]。ベースの角は約0.3m）と、走者を下げる量[m]・下げ始める秒（アウトの何秒前か）。</summary>
        private const float HomeOutContactM = 0.40f, HomeOutBackM = 1.15f, HomeOutBlendSeconds = 3.0f;
        /// <summary>その場で捕った本塁のタッチで、捕った形を見せる秒と、収録を速める上限。</summary>
        private const float HomeTagShowSeconds = 0.04f, HomeTagMaxRate = 1.6f;

        /// <summary>
        /// タッチの受け手が球を持ってからタッチするまでに使える時間が <see cref="TagOutAnchor.Moment"/> に
        /// 足りないとき、再生倍率をここまで上げて間に合わせる（一塁駆け抜けの <c>OverrunDecelEndsAt</c> と同じ作法）。
        /// ⚠ 頭出しを <c>Max(0,…)</c> で潰して「捕る前からタッチを始める」形にはしない
        /// （design-18 §4.5-③ の「負を潰すと常にリリース直後に捕る」と同じ罠）。
        /// </summary>
        private const float TagMaxRate = 3f;

        /// <summary>
        /// 一塁駆け抜け（オーバーラン, issue #443・監督決定2026-08-04）の減速クリップ。
        /// バッグ通過はスプリントループのまま走り抜け、通過の瞬間にこのクリップへ切り替える
        /// （通過前には切り替えない）。全長2.67sのうちほぼ全編（<see cref="OverrunDecelEndsAt"/>＝2.58s）が
        /// 走り→歩きへ落ちる減速＝「駆け抜け専用」の収録は無くパック内でこれ1本だけが該当する
        /// （実測 2026-08-01・DuelMotionSpike.RunRunnerArriveProbe／out/duel-stage/runner.tsv）。
        /// </summary>
        private const string OverrunClipName = "AA_Baseball_Offense_Base_Running_To_Walking";

        /// <summary>
        /// <see cref="OverrunClipName"/> のクリップ内で減速がほぼ終わる時刻[s]（実測、上記コメントと同じ出典）。
        /// engine のオーバーランレッグの終端（＝停止点）へこの瞬間を再生倍率で合わせる
        /// （design-18 §4.5-③「瞬間の定義はクリップごとに違う」の一例）。
        /// </summary>
        private const float OverrunDecelEndsAt = 2.58f;

        /// <summary>
        /// <see cref="OverrunClipName"/> の向き補正[deg]（<see cref="LocoClip.MoveDirDeg"/> と同義＝収録の
        /// 正面と実際の進行方向のずれ）。絵で確認して調整する値（design-18 §3.2.1と同型の罠）。
        /// </summary>
        private const float OverrunMoveDirDeg = 0f;

        /// <summary>到達の演技を見せる長さ[s]（アンカーから先）。</summary>
        private const float ArriveFollowSeconds = 1.10f;

        /// <summary>到達後の据え置き[s]（打ち切りには必ず据え置きを添える＝design-18 §4.5-⑭）。</summary>
        private const float ArriveHoldSeconds = 0.40f;

        private readonly List<Actor> _runnerCast = new();

        private struct RunnerMotion
        {
            public int Ladder;
            public float Yaw;
            public bool Started;
            /// <summary>到達クリップを流し終える時刻（この間は走りの段も向きも触らない）。</summary>
            public float ArriveUntil;
            public bool ArriveFired;
        }

        /// <summary>走者が走りから止まるときのつなぎの秒。塁に着いた芝居（滑り込みなど）から起き上がる秒。</summary>
        private const float RunnerStopFadeSeconds = 0.20f, RunnerRiseFadeSeconds = 0.45f;

        private readonly List<RunnerMotion> _runnerMotion = new();
        private float _runnerMaxPosErr, _runnerMaxSpeed;
        private float _runnerSlipMax, _runnerSlipMin;
        private float _runnerHeadMin;
        /// <summary>走者の毎コマの実測（label, t, 速さ, 段, 倍率, 滑りの比）。診断専用（issue #1734）。</summary>
        private readonly List<(string label, float t, float speed, int ladder, float mul, float ratio)> _runnerTrace = new();

        /// <summary>走者プールを生成する（2回目以降は何もしない）。装備は打者と同じヘルメットだけ（購入素体の帽子は落として被せる）＝グラブは持たせない。</summary>
        private void EnsureRunnerCast(GameObject bodyPrefab, bool useVendor, int layer)
        {
            if (_runnerCast.Count > 0 || bodyPrefab == null) return;
            var idle = LoadClip(RunnerIdleClipName);
            if (idle == null)
            {
                Debug.LogWarning("[DuelStage] 走者の待機クリップが無いので走者を組まない");
                return;
            }
            for (int i = 0; i < MaxRunners; i++)
            {
                var a = SpawnActor(bodyPrefab, idle, Vector3.zero, 0f,
                    _offenseColors, 0f, layer, useVendor, rootMotion: false, tightBounds: true);
                a.Go.name = "runner-" + i;
                a.IdleClip = idle;
                StepActor(a, 0.001f);
                GroundFix(a);
                // 走者は打者と同じヘルメット。購入素体は帽子を素で持つので、打者・捕手と同じく落としてから被せる
                if (useVendor) SetChildActive(a.Go, VendorCapMeshName, false);
                a.WearsHelmet = true;
                AttachGear(a, GearKind.Helmet, Vector3.zero, _offenseColors.Helmet, layer);
                CollectTeamMats(a, _offenseColors.Helmet);
                a.Go.SetActive(false);
                a.Enabled = false;
                _runnerCast.Add(a);
            }
        }

        /// <summary>そのプレーに出る走者だけ有効にする（出ない枠はポーズ評価ごと止める）。</summary>
        private void SetRunnerCastForPlay(PlaybackPlay play)
        {
            _runnerMotion.Clear();
            int n = play?.Runners?.Count ?? 0;
            for (int i = 0; i < _runnerCast.Count; i++)
            {
                bool on = i < n;
                var a = _runnerCast[i];
                if (a?.Go == null) continue;
                a.Go.SetActive(on);
                a.Enabled = on;
                if (on) { ResetRunnerActor(a); SetBuild(a, (float)(play.Runners[i].Identity?.Build ?? 0.0)); SetBackNumber(a, play.Runners[i].Identity?.Number ?? 0); }
            }
            for (int i = 0; i < n; i++) _runnerMotion.Add(new RunnerMotion { Ladder = -1, Yaw = 0f });
        }

        /// <summary>
        /// 走者を待機クリップへ戻す（前のプレーのスライディング等のクリップ・据え置きを持ち越さない）。
        /// 次のプレーで止まったままの走者は <c>want=-1 == Ladder=-1</c> でクリップを差し替えないので、
        /// ここで戻さないと前のプレーの姿勢のまま出る。
        /// </summary>
        private void ResetRunnerActor(Actor a)
        {
            if (a?.Go == null) return;
            var idle = LoadClip(RunnerIdleClipName);
            if (idle != null)
            {
                SetActorClip(a, idle, 0f, 0f);
                a.IdleClip = idle;
            }
            a.IdleEndAt = 0f;
            a.Speed = 1f;
            a.HoldAtEnd = false;
            a.Holding = false;
            a.HoldSeconds = 0f;
            a.HoldRemaining = 0f;
        }

        /// <summary>
        /// 時刻 t の走者位置（stage-local の x,z）。engine の補間が単一ソース。
        ///
        /// ⚠ <c>HideAt</c> は効かせない。あれは2D俯瞰が「アウトになった丸トークンを盤面から消す」ための
        /// 都合で、3Dでそのまま使うと**選手が空中で消える**。アウトかどうかは判定オーバーレイ
        /// （Issue #328）だけで伝える＝到達の演技（駆け抜け/スライディング）はアウト/セーフを問わず
        /// 際どさ（closeCall）だけで選ぶ（Issue #417。旧「アウトは滑り込み失敗の演技で見せる」設計は
        /// オーナー未指示のため廃止）。一塁到達だけは際どさに関係なく常に駆け抜け
        /// （オーバーランは失格にならないルール）。
        /// レッグが始まる前は最初のレッグの起点に立たせる（engine は null を返す＝2Dでは描かない区間）。
        /// </summary>
        private static bool RunnerXZ(PlaybackRunner r, float t, out Vector2 xz)
        {
            var p = PlaybackEvaluator.RunnerAt(r, t, respectHideAt: false);
            if (p.HasValue) { xz = new Vector2((float)p.Value.X, (float)p.Value.Y); return true; }
            if (r?.Segs != null && r.Segs.Count > 0)
            {
                var f = r.Segs[0].From;
                xz = new Vector2((float)f.X, (float)f.Y);
                return true;
            }
            xz = Vector2.zero;
            return false;
        }

        /// <summary>末尾の歩いて戻るレッグ（<see cref="PlaybackRun.WalkBack"/>）を除いた最後のレッグの添字（無ければ最後）。</summary>
        private static int LastNonWalkBackIndex(PlaybackRunner r)
        {
            int i = r.Segs.Count - 1;
            while (i > 0 && r.Segs[i].WalkBack) i--;
            return i;
        }

        /// <summary>
        /// 一塁を通過してから止まるまでの区間（<paramref name="bagIdx"/>＝一塁から出る最初のレッグ、
        /// <paramref name="lastIdx"/>＝止まるレッグ）。内野ゴロの駆け抜け（#443）は1本、外野単打の一塁回り（#1765）は
        /// 弧の数本＝区間の頭は一塁から出る最初のレッグ。一塁から出るレッグが無ければ最後のレッグ1本。
        /// </summary>
        private static void BatterOverrunSpan(PlaybackRunner r, out int bagIdx, out int lastIdx)
        {
            lastIdx = LastNonWalkBackIndex(r);
            bagIdx = lastIdx;
            if (OverrunsHome(r)) return;   // 本塁の駆け抜けは最後の1本（一塁から還った走者は、一塁から出るレッグも持つ）
            for (int i = 1; i <= lastIdx; i++)
            {
                double fx = r.Segs[i].From.X - FieldDiagramGeometry.First.X, fz = r.Segs[i].From.Y - FieldDiagramGeometry.First.Y;
                if (fx * fx + fz * fz < 1.0) { bagIdx = i; return; }
            }
        }

        /// <summary>この走者が、本塁を踏んで駆け抜けるか（<see cref="AddHomeOverrunLegs"/> が足したレッグで終わる）。</summary>
        private static bool OverrunsHome(PlaybackRunner r)
        {
            if (r?.Segs == null || r.Segs.Count < 2) return false;
            var last = r.Segs[r.Segs.Count - 1]; var before = r.Segs[r.Segs.Count - 2];
            return System.Math.Abs(last.From.X) + System.Math.Abs(last.From.Y) < 0.5 && System.Math.Abs(before.To.X) + System.Math.Abs(before.To.Y) < 0.5
                && !PlaybackDisplaySync.IsStationaryLeg(before) && !PlaybackDisplaySync.IsStationaryLeg(last);
        }

        /// <summary>この走者が、本塁でタッチアウトになるか（<see cref="HomeOutBack"/> の対象）。</summary>
        private bool IsHomeOutRunner(int runner)
        {
            foreach (var e in _tagEvents) if (e.HomeOut && e.Runner == runner) return true;
            return false;
        }

        /// <summary>
        /// 本塁でタッチアウトになる走者を、三塁線の手前へ下げる量（stage-local・issue #3550）。engine は「走者の体の中心が本塁に着いた時＝アウト」で
        /// 位置を出すが、足から滑るので、その時には足がベースの上を越えていて、触るのが間に合わなかったように見えた（オーナー指摘「セーフに見える」）。
        /// 触られる瞬間に、足先がベースの手前のグラブへ当たる所まで下げ、触られたあともベースへ届かせない。時刻と判定は変えない。
        /// </summary>
        private Vector2 HomeOutBack(int runner, float t)
        {
            foreach (var e in _tagEvents)
            {
                if (!e.HomeOut || e.Runner != runner) continue;
                // 遠くにいる間は下げない（三塁を回る所などの位置を変えない）
                float near = Ssr(e.RunnerT1 - HomeOutBlendSeconds, e.RunnerT1 - HomeOutBlendSeconds * 0.4f, t);
                return new Vector2(-0.7071f, 0.7071f) * (HomeOutBackM * near);
            }
            return Vector2.zero;
        }

        /// <summary>
        /// 盗塁で滑り込む走者を、ベースの手前へ下げる量（stage-local・issue #3608）。engine の位置は体の中心なので、そのままだと着いた時に
        /// 腰がベースの上まで来て、受け手と体が重なる。足先がベースに届く所で止め、セーフなら立ち上がりながらベースの上へ乗る。
        /// アウトは下げたまま（ベースに届かない）。時刻と判定は変えない。
        /// </summary>
        private static Vector2 StealSlideBack(PlaybackRunner r, float t)
        {
            if (!AlwaysSlides(r)) return Vector2.zero;
            var s = r.Segs[LastNonWalkBackIndex(r)];
            float t1 = (float)s.T1, near = Ssr(t1 - StealBackBlendSeconds, t1 - 0.6f, t);
            if (!s.OutAtEnd) near *= 1f - (1f - StealStandShare) * Ssr(t1 + StealRiseFromSeconds, t1 + StealRiseToSeconds, t);
            return StealSide(s) * (StealSlideBackM * near);
        }

        /// <summary>盗塁の塁から見て、走者の来る側への向き（長さ1）。</summary>
        private static Vector2 StealSide(PlaybackRun s)
            => new Vector2((float)(s.From.X - s.To.X), (float)(s.From.Y - s.To.Y)).normalized;

        /// <summary>この走者が最後に止まる時刻と、その塁でどうなったか。</summary>
        private static bool RunnerFinal(
            PlaybackRunner r, out float t1, out bool outAtEnd, out bool closeCall, out bool force, out bool returning)
        {
            t1 = 0f; outAtEnd = false; closeCall = false; force = false; returning = false;
            if (r?.Segs == null || r.Segs.Count == 0) return false;
            // 一塁を回った打者走者が歩いて戻るレッグ（issue #1765）は到達ではない＝その前の、回って止まったレッグを見る
            var last = r.Segs[LastNonWalkBackIndex(r)];
            // 塁上で動かないレッグ（待機）は到達ではない
            if (PlaybackDisplaySync.IsStationaryLeg(last))
                return false;
            t1 = (float)last.T1;
            outAtEnd = last.OutAtEnd;
            closeCall = last.CloseCall;
            force = last.Force;
            returning = last.Returning;
            return true;
        }

        /// <summary>
        /// 打者走者（本塁→一塁）が一塁に留まるレッグか。一塁到達はアウト/セーフ/際どさに関わらず
        /// 常に駆け抜け（オーバーランは失格にならないルール）。長打で二塁以降へ続くレッグは
        /// 最終レッグの終点が一塁でなくなるため対象外＝最終レッグの終点だけで判定する（Issue #417）。
        ///
        /// ⚠ 半径5m: 一塁駆け抜け（オーバーラン, issue #443）の engine レッグは一塁の数m先（3.5m）で
        /// 止まる＝最終レッグの終点はもう一塁ちょうどではない。二塁・三塁までは27m以上あるので
        /// 5mまで広げても混同しない。
        /// </summary>
        private static bool IsBatterArrivingAtFirst(PlaybackRunner r)
        {
            if (r?.Label != "打" || r.Segs == null || r.Segs.Count == 0) return false;
            var to = r.Segs[r.Segs.Count - 1].To;
            var dx = (float)(to.X - FieldDiagramGeometry.First.X);
            var dz = (float)(to.Y - FieldDiagramGeometry.First.Y);
            return dx * dx + dz * dz < 25f; // 5m以内
        }

        /// <summary>
        /// 一塁以外の到達演技を選ぶ**純関数**（乱数を引かない）。まず帰塁（issue #524）で分岐する:
        /// 帰塁する走者は常に頭から突っ込む（<see cref="ArriveDiveBack"/>）＝アウト/セーフで
        /// 演技を分けない（アウトの理由は受け手のタッグ演技 <see cref="DefenderTagOut"/> と判定
        /// オーバーレイが持つ）。帰塁でなければ従来どおりフォースとタッチを区別する
        /// （issue #489・2026-08-05 監督判断で #417 の方針を改める）: タッチプレーのアウトは
        /// 走者が滑って失敗する演技（<see cref="ArriveSlideOut"/>）を選ぶ。フォースのアウトは
        /// #417 のまま演技を変えない（判定オーバーレイ, Issue #328 だけで伝える）＝#448②の
        /// 「一塁封殺はタッチの芝居を出さない」を維持する。一塁到達は
        /// <see cref="IsBatterArrivingAtFirst"/> で先に分岐し、常にオーバーラン（issue #443）を使う＝
        /// ここへは来ない（＝一塁フォースは呼び出し自体が別経路）。
        /// 捕手が送球した盗塁（<paramref name="slide"/>）は、余裕のセーフでも滑り込む（issue #3608）。立って入るのがセーフだけだと、
        /// 判定の前に結果が分かってしまう。
        /// </summary>
        private static RunnerArriveAnchor SelectArrive(bool closeCall, bool outAtEnd, bool force, bool returning, bool slide)
            => returning ? ArriveDiveBack
                : outAtEnd && !force ? ArriveSlideOut : closeCall || slide ? ArriveSlideSafe : ArriveRunThrough;

        /// <summary>この走者が最後のレッグで必ず滑り込むか（捕手が送球した盗塁・issue #3608）。</summary>
        private static bool AlwaysSlides(PlaybackRunner r) => r.Segs[LastNonWalkBackIndex(r)].Slide;

        /// <summary>走者1人を時刻 t へ進める（守備の <see cref="StepFielderMotion"/> と同じ作り）。</summary>
        private void StepRunnerMotion(int idx, float t, float dt)
        {
            if (idx >= _runnerCast.Count || idx >= _runnerMotion.Count) return;
            var a = _runnerCast[idx];
            var r = _fieldPlay.Runners[idx];
            if (a == null || a.Go == null || !a.Enabled) return;
            var st = _runnerMotion[idx];

            Vector2 cur;
            if (!RunnerXZ(r, t, out cur)) return;
            cur += HomeOutBack(idx, t) + StealSlideBack(r, t);

            // 到達の予定。**絶対時刻で判定する**（途中の時刻から再生しても同じ絵）
            float t1;
            bool outAtEnd, closeCall, force, returning;
            bool firstBaseArrival = IsBatterArrivingAtFirst(r) || OverrunsHome(r);   // 塁を踏んで駆け抜ける（一塁・余裕の本塁）
            if (!st.ArriveFired && RunnerFinal(r, out t1, out outAtEnd, out closeCall, out force, out returning))
            {
                if (firstBaseArrival)
                {
                    // 一塁駆け抜け（オーバーラン, issue #443）: バッグ通過（＝オーバーランレッグの起点）で
                    // 減速クリップへ切り替える（通過前には切り替えない）。クリップの減速が終わる時刻
                    // （OverrunDecelEndsAt）を、engine のオーバーランレッグの終端（t1＝停止点）へ
                    // 再生倍率で合わせる（速度の受け渡しは再生倍率で吸収する方式＝監督決定の選択肢①）。
                    // 一塁を通過する最初のレッグの頭（外野単打の一塁回り #1765 は弧の数本＝その最初）から止まるレッグの終端まで
                    BatterOverrunSpan(r, out var bagIdx, out _);
                    float tStart = (float)r.Segs[bagIdx].T0;
                    if (t >= tStart)
                    {
                        var clip = LoadClip(OverrunClipName);
                        if (clip != null)
                        {
                            float legDur = Mathf.Max(0.05f, t1 - tStart);
                            float rate = Mathf.Clamp(OverrunDecelEndsAt / legDur, 0.5f, 4f);
                            // 頭出し。**負になってはいけない**（負＝バッグを通過する前にクリップが動き出している）
                            _runnerHeadMin = Mathf.Min(_runnerHeadMin, t - tStart);
                            SetActorClip(a, clip, (t - tStart) * rate, 0f);
                            a.Speed = rate;
                            float clipEnd = tStart + clip.length / rate;
                            // 歩いて戻る（#1765）なら、歩き出すまで減速の終わりの形のまま待つ（待機の構えへ戻さない）
                            float holdUntil = clipEnd + ArriveHoldSeconds;
                            var lastSeg = r.Segs[r.Segs.Count - 1];
                            if (lastSeg.WalkBack) holdUntil = Mathf.Max(holdUntil, (float)lastSeg.T0);
                            a.HoldSeconds = holdUntil - clipEnd;
                            st.Ladder = int.MinValue;
                            st.ArriveUntil = holdUntil;
                            // 向きはここでスナップしない（issue #443③）。直進レッグなので現状維持で足り、
                            // 下の据え置き区間で MoveTowardsAngle により毎コマ寄せる。
                            st.Started = true;
                        }
                        st.ArriveFired = true;
                    }
                }
                else
                {
                    // 本塁のアウトは、足がまっすぐベースへ向く滑り込み（失敗の収録は、足が進む向きから約50度ずれて左へ流れる。issue #3550）
                    var an = IsHomeOutRunner(idx) ? ArriveSlideSafe : SelectArrive(closeCall, outAtEnd, force, returning, AlwaysSlides(r));
                    float tStart = t1 - an.Touch;
                    if (t >= tStart)
                    {
                        var clip = LoadClip(an.Clip);
                        if (clip != null)
                        {
                            // 頭出し。**負になってはいけない**（負＝塁に触る芝居が着く前に終わっている）
                            _runnerHeadMin = Mathf.Min(_runnerHeadMin, t - tStart);
                            SetActorClip(a, clip, t - tStart, an.Touch + ArriveFollowSeconds);
                            a.Speed = 1f;
                            a.HoldSeconds = ArriveHoldSeconds;
                            st.Ladder = int.MinValue;
                            st.ArriveUntil = t1 + ArriveFollowSeconds + ArriveHoldSeconds;
                            // 滑り込んでアウトになった走者は、プレーが終わるまで倒れたまま（1コマで立ち上がっていた・issue #3537）
                            if (outAtEnd && an.Clip != ArriveRunThrough.Clip) { a.HoldSeconds = float.MaxValue; st.ArriveUntil = float.MaxValue; }
                            // 塁へ触れる手足が塁の方を向くように体を回す（F5 のグラブ・F6 の手と同型）
                            var th = new Vector2(an.TouchX, an.TouchZ);
                            var to = new Vector2((float)r.Segs[r.Segs.Count - 1].To.X,
                                (float)r.Segs[r.Segs.Count - 1].To.Y);
                            var from = new Vector2((float)r.Segs[r.Segs.Count - 1].From.X,
                                (float)r.Segs[r.Segs.Count - 1].From.Y);
                            var dir = to - from;
                            if (dir.sqrMagnitude > 1e-6f && th.magnitude > 0.05f)
                                st.Yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg
                                         - Mathf.Atan2(th.x, th.y) * Mathf.Rad2Deg;
                            st.Started = true;
                        }
                        st.ArriveFired = true;
                    }
                }
            }

            if (t < st.ArriveUntil)
            {
                if (firstBaseArrival && st.ArriveFired)
                {
                    // オーバーラン中は、いま走っているレッグの方向へ毎コマ寄せる（issue #443③。ハードスナップしない）。
                    // 一塁回り（#1765）は弧の数本＝いまの時刻が入るレッグ（止まったあと・歩き出す前は止まるレッグ）の向き。
                    BatterOverrunSpan(r, out var bagNow, out var lastNow);
                    var last = r.Segs[lastNow];
                    for (int k = bagNow; k <= lastNow; k++)
                        if (t < r.Segs[k].T1) { last = r.Segs[k]; break; }
                    var dir = new Vector2((float)(last.To.X - last.From.X), (float)(last.To.Y - last.From.Y));
                    if (dir.sqrMagnitude > 1e-6f)
                    {
                        var overrunTargetYaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg - OverrunMoveDirDeg;
                        st.Yaw = Mathf.MoveTowardsAngle(st.Yaw, overrunTargetYaw, FielderYawRateDegPerSec * Mathf.Max(0f, dt));
                    }
                }
                // 到達の芝居の間は位置だけ engine の真値へ置き続ける
                if (dt > 0f && _runnerTrace.Count < 2000)
                {
                    Vector2 pp;
                    float vv = RunnerXZ(r, Mathf.Max(0f, t - dt), out pp) ? (cur - pp).magnitude / dt : 0f;
                    _runnerTrace.Add((r.Label, t, vv, firstBaseArrival ? -2 : -3, a.Speed, 0f));
                }
                PlaceRunner(a, cur.x, cur.y, st.Yaw);
                _runnerMotion[idx] = st;
                return;
            }

            // 速度は中央差分（engine は位置しか返さない）
            Vector2 pa, pb;
            float ta = Mathf.Max(0f, t - LocoSampleDt), tb = t + LocoSampleDt;
            if (!RunnerXZ(r, ta, out pa) || !RunnerXZ(r, tb, out pb)) { _runnerMotion[idx] = st; return; }
            var v = (pb - pa) / Mathf.Max(1e-4f, tb - ta);
            float speed = v.magnitude;

            int want = -1;
            float mul = 1f;
            if (speed >= FielderIdleSpeedMps)
            {
                float best = float.MaxValue;
                for (int i = 0; i < RunnerLadder.Length; i++)
                {
                    float m = Mathf.Clamp(speed / RunnerLadder[i].VClip, LocoSpeedMin, LocoSpeedMax);
                    float err = Mathf.Abs(Mathf.Log(speed / (RunnerLadder[i].VClip * m)));
                    if (err < best - 1e-4f) { best = err; want = i; mul = m; }
                }
                if (dt > 0f)
                {
                    float ratio = speed / Mathf.Max(0.01f, RunnerLadder[want].VClip * mul);
                    _runnerSlipMax = Mathf.Max(_runnerSlipMax, ratio);
                    _runnerSlipMin = Mathf.Min(_runnerSlipMin, ratio);
                    if (_runnerTrace.Count < 2000) _runnerTrace.Add((r.Label, t, speed, want, mul, ratio));
                }
            }

            // 動かない走者は投手（マウンド）を見る（初期値の Yaw=0 だと常に中堅を向く）
            float targetYaw = want >= 0
                ? Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg - RunnerLadder[want].MoveDirDeg
                : st.Started ? st.Yaw
                : Mathf.Atan2((float)FieldDiagramGeometry.Mound.X - cur.x,
                              (float)FieldDiagramGeometry.Mound.Y - cur.y) * Mathf.Rad2Deg;
            st.Yaw = st.Started
                ? Mathf.MoveTowardsAngle(st.Yaw, targetYaw, FielderYawRateDegPerSec * Mathf.Max(0f, dt))
                : targetYaw;
            st.Started = true;

            if (want != st.Ladder)
            {
                var clip = want < 0 ? LoadClip(RunnerIdleClipName) : LoadClip(RunnerLadder[want].Name);
                if (clip != null && clip != a.Clip)
                {
                    float phase = a.Clip != null && a.Clip.length > 0.01f
                        ? Mathf.Repeat(a.Time / a.Clip.length, 1f) : 0f;
                    // 止まるときは短くつなぐ。滑り込んだ形からは、起き上がる間をとる（1コマで替えると体が跳ぶ・issue #3537）
                    if (want < 0 && st.Started && st.Ladder != -1)
                        CrossfadeActorToClip(a, clip, 0f, 0f, st.Ladder == int.MinValue ? RunnerRiseFadeSeconds : RunnerStopFadeSeconds);
                    else SetActorClip(a, clip, phase * clip.length, 0f);
                    a.IdleClip = clip;
                    a.IdleEndAt = 0f;
                }
                st.Ladder = want;
            }
            a.Speed = want < 0 ? 1f : mul;   // ⚠ SetActorClip では戻らない（毎コマ入れ直す）

            PlaceRunner(a, cur.x, cur.y, st.Yaw);

            if (dt > 0f)
            {
                var lp = a.Go.transform.localPosition;
                _runnerMaxPosErr = Mathf.Max(_runnerMaxPosErr,
                    new Vector2(lp.x - cur.x, lp.z - cur.y).magnitude);
            }
            _runnerMaxSpeed = Mathf.Max(_runnerMaxSpeed, speed);
            _runnerMotion[idx] = st;
        }

        /// <summary>走者を置く（守備の <see cref="PlaceFielder"/> と同じ。接地はマウンド以外は平ら）。
        /// 縦を基準へ焼かないのも同じ理由（issue #607。走者は毎コマ基準から書き直す相手が今は居ないが、
        /// 「<see cref="PlaceFielder"/> と同じ」と書いてある以上ここだけ違う規則にしない）。</summary>
        private void PlaceRunner(Actor a, float x, float z, float yawDeg)
        {
            if (a == null || a.Go == null) return;
            var lp = a.Go.transform.localPosition;
            a.Go.transform.localPosition = new Vector3(x, lp.y, z);
            a.Go.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
            a.BasePos = new Vector3(x, a.BasePos.y, z);   // ⚠ 縦は据え置き（PlaceFielder の項）
            a.BaseRot = a.Go.transform.localRotation;
            a.GroundY = FieldGroundY(x, z);
            GroundFix(a);
        }

        /// <summary>
        /// 【撮影ハーネス用】走者の受け入れ実測。
        ///
        /// <c>posErr</c> は engine の言う位置との差＝写しているだけなので 0.000 のはず。
        /// <c>着塁ずれ</c> は<b>レッグの終端時刻ちょうど</b>での「走者の位置 → その塁」の差。
        /// ⚠ ここを「最後に描いたコマ」で測ってはいけない。ポーズは12fpsなので最後のコマは
        /// 終端の最大83ms手前＝6.6m/s なら 0.55m 残っており、**サンプリングの粗さを
        /// 誤差として読んでしまう**（2026-08-01 実測でそう出た）。
        /// <c>頭出し</c> は到達クリップの頭をどれだけ捨てたか＝**負になってはいけない**。
        /// <c>slip</c> は足と地面の食い違い（1.0=一致 / &gt;1=前へ滑る）。
        /// </summary>
        public string RunnerDiagForCapture()
        {
            float arriveErr = 0f;
            if (_fieldPlay?.Runners != null)
            {
                foreach (var r in _fieldPlay.Runners)
                {
                    float t1;
                    bool o, c, f, ret;
                    if (!RunnerFinal(r, out t1, out o, out c, out f, out ret)) continue;
                    Vector2 at;
                    if (!RunnerXZ(r, t1, out at)) continue;
                    var to = r.Segs[r.Segs.Count - 1].To;
                    arriveErr = Mathf.Max(arriveErr,
                        new Vector2(at.x - (float)to.X, at.y - (float)to.Y).magnitude);
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "走者={0}人\tposErrMax={1:F3}m\t着塁ずれ={2:F3}m\t頭出しの最小={3:F2}s\tvMax={4:F2}m/s\tslip={5:F2}〜{6:F2}",
                _runnerMotion.Count, _runnerMaxPosErr, arriveErr,
                _runnerHeadMin > 1e6f ? 0f : _runnerHeadMin, _runnerMaxSpeed,
                _runnerSlipMin > 1e6f ? 1f : _runnerSlipMin, _runnerSlipMax));
            sb.AppendLine("走者\tt1\t結果\tclip\tHideAt");
            if (_fieldPlay?.Runners != null)
            {
                for (int i = 0; i < _fieldPlay.Runners.Count; i++)
                {
                    var r = _fieldPlay.Runners[i];
                    float t1;
                    bool o, c, f, ret;
                    if (!RunnerFinal(r, out t1, out o, out c, out f, out ret)) { sb.AppendLine(r.Label + "\t(移動なし)"); continue; }
                    var clipName = IsBatterArrivingAtFirst(r) ? OverrunClipName : SelectArrive(c, o, f, ret, AlwaysSlides(r)).Clip;
                    sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "{0}\t{1:F2}\t{2}\t{3}\t{4}", r.Label, t1,
                        o ? (f ? "アウト(フォース)" : "アウト(タッチ)") : c ? "際どいセーフ" : "セーフ",
                        clipName.Replace("AA_Baseball_Offense_", ""),
                        r.HideAt.HasValue ? r.HideAt.Value.ToString("F2") : "—"));
                }
            }
            if (_fieldPlay?.Runners != null)
                foreach (var r in _fieldPlay.Runners)
                    for (int k = 0; k < r.Segs.Count; k++)
                    {
                        var sg = r.Segs[k];
                        double dur = sg.T1 - sg.T0, dist = System.Math.Sqrt(
                            (sg.To.X - sg.From.X) * (sg.To.X - sg.From.X) + (sg.To.Y - sg.From.Y) * (sg.To.Y - sg.From.Y));
                        sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "seg\t{0}\t#{1}\tT0={2:F2}\tT1={3:F2}\tdist={4:F1}m\tv={5:F2}m/s",
                            r.Label, k, sg.T0, sg.T1, dist, dur > 1e-4 ? dist / dur : 0));
                    }
            sb.AppendLine("走者(毎コマ)\tt\tspeed\t段\t倍率\tslip");
            foreach (var e in _runnerTrace)
                sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}\t{1:F2}\t{2:F2}\t{3}\t{4:F2}\t{5:F2}", e.label, e.t, e.speed, e.ladder, e.mul, e.ratio));
            return sb.ToString();
        }

        // ---- ビルド同梱のための名前表（F8） --------------------------------------

        /// <summary>
        /// このリグが使うクリップ名を全部返す。**名前の単一ソースはコード側の表のまま**で、
        /// ビルド同梱の索引（<see cref="DuelAssetCatalog"/>）はここを読んで自動で埋める。
        ///
        /// ⚠ クリップを使う所を足したら**必ずここへ足す**。足し忘れは
        /// エディタでは AssetDatabase が拾ってしまうので絵に出ず、**Player ビルドでだけ**
        /// そのクリップが消える（＝手元では絶対に気づけない類の壊れ方）。
        /// </summary>
        public static System.Collections.Generic.IEnumerable<string> RequiredClipNames()
        {
            // 対決4体
            yield return PitcherClipName;
            yield return BatterClipName;
            yield return BatterOwnIdleClipName;
            yield return CatcherIdleClipName;
            yield return UmpireIdleClipName;
            yield return UmpireStrikeClipName;
            yield return UmpireStrikeOutClipName;   // 見逃し三振専用コール（issue #533）
            yield return BatterHbpClipName;
            yield return HbBackClipName;      // 死球の避け方（背中・腕。issue #3306）
            yield return HbLegClipName;       // 死球の避け方（足）
            yield return UmpireTimeClipName;  // 球審のタイム
            yield return PitcherFrontClipName;   // 動揺した投手の汗ぬぐい（issue #3312）
            yield return PitcherTurnClipName;
            yield return CatcherReturnClipName;   // 捕手から投手への返球（issue #3296）
            yield return BatterIdleToBuntClipName;   // バント構え一式（issue #490）
            yield return BatterBuntLoopClipName;
            yield return BatterBuntHitClipName;
            yield return BatterBuntMissClipName;
            yield return BatterRiseClipName;
            foreach (var c in CatchAnchors) yield return c.Clip;
            foreach (var c in PassedBallAnchors) yield return c.Clip;   // 捕逸

            // 守備（F2・F4・F5・F6）
            yield return InfielderIdleClipName;
            yield return OutfielderIdleClipName;
            foreach (var n in PostHomeRunIdleClipNames) yield return n;   // 本塁打の一周の待機（issue #978）
            foreach (var l in LocoLadder) yield return l.Name;
            // 走りの向き違い（振り返り・背走・横歩き）と走り出し。ここが漏れていてビルドでだけ外野手が
            // 待機の姿勢のまま滑っていた（ブラウザ版で発覚・#1323）。DuelStageGuardTests が表の漏れを見張る
            foreach (var n in BaseCrewClipNames()) yield return n;   // 塁審（issue #1595）
            foreach (var l in LocoLadderLookLeft) yield return l.Name;
            foreach (var l in LocoLadderLookRight) yield return l.Name;
            foreach (var l in LocoLadderBack) yield return l.Name;
            yield return ShuffleToLeft.Name;
            yield return ShuffleToRight.Name;
            foreach (var s in StartClips) yield return s.Name;
            foreach (var a in FieldCatchAnchors) yield return a.Clip;
            foreach (var a in FieldDiveAnchors) yield return a.Clip;     // 背走からのジャンピングキャッチ
            foreach (var a in FieldFumbleAnchors) yield return a.Clip;   // はじく
            foreach (var a in FieldThrowAnchors) yield return a.Clip;
            yield return CatcherThrowAnchor.Clip;
            yield return DefenderTagOut.Clip;   // タッチアウトの受け手（issue #489）

            // 走者（F7）
            yield return RunnerIdleClipName;
            foreach (var l in RunnerLadder) yield return l.Name;
            yield return ArriveRunThrough.Clip;
            yield return ArriveSlideSafe.Clip;
            yield return ArriveSlideOut.Clip;
            yield return ArriveDiveBack.Clip;   // 帰塁（issue #524）
            yield return OverrunClipName; // 一塁駆け抜け（issue #443）

            // 伝令の場面（守備＝issue #1174・攻撃＝issue #1175）
            yield return TimeoutRunClipName;
            yield return TimeoutWalkClipName;
            yield return TimeoutPitcherIdleClipName;
            yield return TimeoutNod1ClipName;
            yield return TimeoutNod2ClipName;
            yield return TimeoutUmpireClipName;
            yield return TimeoutCrouchToStandClipName;
            yield return OtBatterWalkClipName;
            yield return OtBatterIdleClipName;
            yield return OtMessengerIdleClipName;
            yield return OtBatterStandClipName;
            // サヨナラの場面（issue #1176）
            yield return WoSprintClipName;
            foreach (var c in WoCheers) yield return c.Clip;
            yield return WoPitcherDefeatedClipName;
            yield return WoCatcherDefeatedClipName;
        }

        /// <summary>その役の本来の待機クリップ（走行中は <c>IdleClip</c> が差し替わっているため別に持つ）。</summary>
        private AnimationClip IdleClipFor(FieldPosition pos)
        {
            AnimationClip c;
            // 本塁のカバーに来た投手は、棒立ちでなく内野手の低い構えで待つ（issue #3555）
            if (pos == FieldPosition.Pitcher && _ht is { Tag: true, Home: true }) pos = FieldPosition.Shortstop;
            return _fieldIdleClip.TryGetValue(pos, out c) ? c : null;
        }

        // ---- 球場の面（内野の土・刈り分け・フェンス。S2/S3・監督決定 2026-08-01） -----
        //
        // 一様な芝だけだと、寄った守備カメラの絵が「緑の虚無に立つ人」になり、
        // 大きさの基準も向きも読めない（F3 の撮影で判明）。2D俯瞰が描いている
        // フェア芝／刈り込みストライプ／内野ダート／ウォーニングトラック／フェンス弧を
        // **同じ幾何・同じ色**で3Dへ起こす（Match2DPlaybackElement.DrawField と対応）。
        // 弧の式は engine の FieldDiagramGeometry が単一ソース＝2Dと3Dで形がずれない。

        /// <summary>
        /// 生成前に一度だけ渡す試合の球場寸法（issue #771）。判定（<c>GameContext.Field</c>）と同じものを渡す。
        /// null なら engine の既定（<see cref="KokoSim.Engine.Match.Field.FieldGeometry"/> の初期値）。
        /// </summary>
        public static KokoSim.Engine.Match.Field.FieldGeometry InitialField { get; set; }

        /// <summary>
        /// 生成前に一度だけ渡す試合の球場ID（<c>GameContext.StadiumId</c>。issue #905）。<see cref="InitialField"/> と
        /// 同じ静的窓で、使ったら呼び出し側が閉じる。どの球場の3Dメッシュを使うかを決める（<see cref="LoadStadiumAsset"/>・
        /// issue #904）。null＝割当なし＝standard。
        /// </summary>
        public static string InitialStadiumId { get; set; }

        /// <summary>この試合の球場ID（<see cref="InitialStadiumId"/> の写し）。</summary>
        public string StadiumId { get; private set; }

        /// <summary>この球場の判定寸法（フェンス距離・高さ）。3D のフェンスはここから描く＝判定と食い違わない。</summary>
        private KokoSim.Engine.Match.Field.FieldGeometry _field = new KokoSim.Engine.Match.Field.FieldGeometry();

        // フェンス高さも判定と同じ値を使う（issue fence-carom-and-over-the-head-cues・#771）。
        // 絵で越えているのに越えていない（逆も）を起こさない。
        private float FenceHeightM => (float)_field.FenceHeightM;

        // 焼いた球場メッシュの寸法。ここを基準に、試合の球場寸法へ外野側を変形する。
        // 値は使う球場メッシュの資産が持つ（issue #904。standard＝95/118/3.2、神宮＝97.5/120/3.5）。
        // 既定値は持たない＝BuildStadiumMesh が資産から入れた後でしか使わない（出どころは OBJ 先頭の `# kokosim:` 行）。
        // 左右非対称の球場（北海道ボールパーク＝左97・右99）は左右別（issue #959）。
        // DuelStadiumBaker.Verify が両翼・中堅を engine の弧と照合している。
        private float BakedLeftM;
        private float BakedRightM;
        private float BakedCenterM;
        private float BakedFenceHeightM;

        /// <summary>変形を始める本塁からの距離[m]。内野（塁・マウンド・ダート・グラスライン29m）には触らない。</summary>
        private const float WarpInnerM = 50f;
        /// <summary>フェンスのこれだけ手前[m]から先は丸ごとずらす（ウォーニングトラック3.5m＋余白）。</summary>
        private const float WarpFullBeforeFenceM = 6f;
        /// <summary>ファウル側でずらしを消し切る方位[rad]。ポール（±45°）から外へ向けて徐々に弱める。</summary>
        private const float WarpFoulFadeRad = 70f * Mathf.Deg2Rad;

        private const float WarningTrackM = 3.5f;
        private const float HomeCircleM = 4.3f;
        private const float FoulQuarterRad = Mathf.PI / 4f;   // フェア領域は ±45°

        /// <summary>球場メッシュが無くて旧球場へ落ちた警告は1回だけ（試合ごとに出すと埋もれる）。</summary>
        private static bool _stadiumFallbackWarned;

        /// <summary>
        /// 焼いた球場メッシュ（<see cref="DuelStadiumMesh"/>）で球場を組む。無ければ false を返し、
        /// 呼び出し側が下の手続き生成へ落ちる＝**資産を焼いていない環境でも絵は出る**
        /// （購入資産と違ってこれは生成物なので普段は必ず在るが、焼き忘れで手元が止まらないように）。
        ///
        /// メッシュは資産の一部なので <c>_meshes</c> へ入れない（入れると Dispose で
        /// **プロジェクトの資産を壊す**）。マテリアルだけは実行時生成なので従来どおり登録する。
        /// </summary>
        private bool BuildStadiumMesh(int layer)
        {
            var asset = LoadStadiumAsset();
            if (asset == null || asset.Parts == null || asset.Parts.Length == 0)
            {
                // ⚠ 黙って落ちない。焼いた資産は Resources ごと gitignore なので、**clone 直後や
                //   焼き忘れでは必ずここを通る**。旧球場（手続き生成）は形も色も別物だが、
                //   絵を見ても「そういう球場」に見えるだけで気づけない
                if (!_stadiumFallbackWarned)
                {
                    _stadiumFallbackWarned = true;
                    Debug.LogWarning("球場メッシュが無いので手続き生成の旧球場へ落ちた。"
                                     + "メニュー「KokoSim/Duel/球場メッシュを焼く」で焼くこと");
                }
                return false;
            }

            BakedLeftM = asset.BakedLeftM;
            BakedRightM = asset.EffectiveBakedRightM;
            BakedCenterM = asset.BakedCenterM;
            BakedFenceHeightM = asset.BakedFenceHeightM;

            // 色は17種しか無いのにサブメッシュは60超あるので、色で使い回す（毎回 new すると材質が60個できる）
            var byColor = new Dictionary<Color, Material>();
            foreach (var part in asset.Parts)
            {
                if (part == null || part.Mesh == null) continue;
                var go = new GameObject(part.Name);
                go.transform.SetParent(_root.transform, false);
                go.layer = layer;
                var mesh = WarpMeshToField(part.Mesh, part.Name);   // 試合の球場寸法へ（issue #771）
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mats = new Material[mesh.subMeshCount];
                for (int i = 0; i < mats.Length; i++)
                {
                    var c = i < part.Colors.Length ? part.Colors[i] : Color.magenta;
                    if (!byColor.TryGetValue(c, out var mat))
                    {
                        mat = FlatMaterial(c);
                        byColor[c] = mat;
                    }
                    mats[i] = mat;
                }
                go.AddComponent<MeshRenderer>().sharedMaterials = mats;
                if (part.Name == "pitcher_rubber") FlattenRubber(go.transform, mesh.bounds);
                if (TryCrowdLayer(part.Name, out var crowdLayer))
                {
                    _crowdLayers.Add((crowdLayer, go));
                    go.SetActive(crowdLayer < CrowdLayersShown);
                }
                else if (TryCrowdSpriteLayer(part.Name, out var spriteLayer))
                    RegisterCrowdSpriteLayer(spriteLayer, go);   // 板人形の観客
                // 本塁打の球を止める面（issue #704）。描いているメッシュそのものに当てる＝形の二重持ちをしない
                if (IsBallStopPart(part.Name))
                {
                    var col = go.AddComponent<MeshCollider>();
                    col.sharedMesh = mesh;   // 描いている（変形後の）面に当てる
                    _standColliders.Add(col);
                }
            }
            return true;
        }

        /// <summary>
        /// この試合の球場の3Dメッシュ（issue #904）。球場ID → data/stadiums.yaml の model → 焼いた資産。
        /// モデルを持たない球場・焼いていないモデルは standard（判定寸法へ伸縮）へ落ちる。
        /// </summary>
        private DuelStadiumMesh LoadStadiumAsset()
        {
            var model = KokoSim.Unity.Shell.StadiumCatalogProvider.Find(StadiumId)?.Model;
            if (!string.IsNullOrEmpty(model))
            {
                var own = Resources.Load<DuelStadiumMesh>(DuelStadiumMesh.ResourceNameFor(model));
                if (own != null) return own;
                if (_missingModelsWarned.Add(model))
                    Debug.LogWarning($"球場モデル「{model}」が焼かれていないので standard で描く。"
                                     + "メニュー「KokoSim/Duel/球場メッシュを焼く」で焼くこと");
            }
            return Resources.Load<DuelStadiumMesh>(DuelStadiumMesh.ResourceName);
        }

        private static readonly HashSet<string> _missingModelsWarned = new HashSet<string>();

        // 高さの積み順（本塁プレート0.012・打席0.011 より下に収める）
        private const float YFair = 0.002f;
        private const float YStripe = 0.003f;
        private const float YWarning = 0.004f;
        private const float YDirt = 0.005f;
        private const float YHomeCircle = 0.006f;

        // ⚠ **2D俯瞰のパレットをそのまま持ち込めない**（2026-08-01 実測）。
        // 対決ビューはポスタライズ6段のポストを通すので、出力は 38/84/128/171/214 付近の段に丸められる。
        //   ・2Dの clay 0xA26E44 は緑が1段落ちて (171,84,84)＝**ピンク**に見える
        //     （マウンドの既存色 (0.63,0.47,0.33) は (171,128,84) の正しい茶）
        //   ・2Dの芝 0x4F7C3B と刈り込み 0x578646 は**同じ段に丸められて縞が完全に消える**
        //     （明暗どちらも実測 (84,128,38)）
        // ＝色は「2Dと同じ見た目」でなく「**段に乗る**」ことを基準に選ぶ。幾何だけ2Dと共有する。

        /// <summary>内野ダート・ウォーニングトラック。マウンドの既存色と同値＝段に乗る茶。</summary>
        private static readonly Color ClayColor = new(0.63f, 0.47f, 0.33f);
        /// <summary>フェア芝（刈り込みの暗側）。素の地面より1段暗い緑。</summary>
        private static readonly Color FairTurfColor = new(0.30f, 0.50f, 0.24f);
        /// <summary>刈り込みの明側。緑を1段上へ跨がせないと縞が消える。</summary>
        private static readonly Color StripeTurfColor = new(0.36f, 0.64f, 0.30f);
        /// <summary>外野フェンス。</summary>
        private static readonly Color FenceColor = new(0.14f, 0.26f, 0.18f);
        /// <summary>フェンスの外側を塞ぐ暗インク壁（バックネット書き割りと同じ思想）。</summary>
        private static readonly Color BackdropColor = new(0.12f, 0.20f, 0.16f);

        /// <summary>本塁からの距離[m]（方位角θ・+Z=センターから+X側が正）。2Dの FencePoint と同式。</summary>
        private float FenceR(float th) => (float)_field.FenceDistance(th);

        /// <summary>水平の寸法（左右中のフェンス距離）が焼いたままか。</summary>
        private bool FieldPlanIsBaked =>
            Mathf.Approximately((float)_field.LeftFenceM, BakedLeftM)
            && Mathf.Approximately((float)_field.RightFenceM, BakedRightM)
            && Mathf.Approximately((float)_field.CenterFenceM, BakedCenterM);

        /// <summary>フェンス高が焼いたままか（高さが変わるのは fence_outfield だけ）。</summary>
        private bool FenceHeightIsBaked =>
            Mathf.Approximately((float)_field.FenceHeightM, BakedFenceHeightM);

        /// <summary>この部品が変形の複製を要するか（#3096）。水平が焼いたままなら、高さだけ違っても fence_outfield 以外は元のまま。</summary>
        internal bool PartNeedsWarp(string partName) =>
            !FieldPlanIsBaked || (!FenceHeightIsBaked && partName == "fence_outfield");

        /// <summary>
        /// 焼いた寸法の球場の点を、この試合の球場寸法へ写す（issue #771）。方位ごとのフェンス差
        /// （試合のフェンス − 焼いたフェンス）だけ半径方向へずらす。内野（<see cref="WarpInnerM"/> まで）は
        /// 動かさず、フェンスの <see cref="WarpFullBeforeFenceM"/> 手前から先（トラック・フェンス・スタンド・
        /// 外壁）は丸ごとずらし、間の外野芝で伸び縮みを吸収する。ファウル側はポールの外で徐々に弱め、
        /// 本塁の後ろ（バックネット・内野スタンド）は動かさない。
        /// <paramref name="isOutfieldFence"/> のときだけ高さも判定のフェンス高へ合わせる。
        /// </summary>
        internal Vector3 WarpToField(Vector3 p, bool isOutfieldFence)
        {
            float r = Mathf.Sqrt(p.x * p.x + p.z * p.z);
            if (r < WarpInnerM) return p;
            float th = Mathf.Atan2(p.x, p.z);
            float thc = Mathf.Clamp(th, -Mathf.PI / 4f, Mathf.PI / 4f);
            float r0 = (float)FieldDiagramGeometry.FenceRadius(thc, BakedLeftM, BakedRightM, BakedCenterM);
            float delta = FenceR(thc) - r0;
            float wa = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Mathf.PI / 4f, WarpFoulFadeRad, Mathf.Abs(th)));
            float wr = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(WarpInnerM, r0 - WarpFullBeforeFenceM, r));
            float nr = r + delta * wa * wr;
            float k = nr / r;
            float y = isOutfieldFence ? p.y * FenceHeightM / BakedFenceHeightM : p.y;
            return new Vector3(p.x * k, y, p.z * k);
        }

        /// <summary>
        /// 焼いたメッシュをこの試合の球場寸法へ変形した複製を返す（寸法が焼いたままなら元をそのまま）。
        /// 複製は実行時生成なので <c>_meshes</c> へ入れて Dispose で消す（元の資産には触らない）。
        /// 法線は再計算しない（掟: 非溶接メッシュでハードエッジ化する）。伸び縮みは数%なので元の法線で足りる。
        /// </summary>
        private Mesh WarpMeshToField(Mesh src, string partName)
        {
            if (!PartNeedsWarp(partName)) return src;
            // 内野だけの部品（塁・マウンド等）は変形しない＝複製もしない
            var b = src.bounds;
            float farX = Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x));
            float farZ = Mathf.Max(Mathf.Abs(b.min.z), Mathf.Abs(b.max.z));
            if (farX * farX + farZ * farZ < WarpInnerM * WarpInnerM) return src;
            var mesh = Object.Instantiate(src);
            mesh.name = src.name + "~field";
            var v = mesh.vertices;
            bool fence = partName == "fence_outfield";
            for (int i = 0; i < v.Length; i++) v[i] = WarpToField(v[i], fence);
            mesh.vertices = v;
            mesh.RecalculateBounds();
            _meshes.Add(mesh);
            return mesh;
        }

        /// <summary>
        /// 球場の面を組む。<c>BuildGround</c> の後（＝地面プレーンの上）に重ねる。
        /// </summary>
        private void BuildFieldSurface(int layer)
        {
            // ② フェア芝（本塁→フェンス弧の扇）
            AddFan("turf-fair", th => FenceR(th), YFair, FairTurfColor, layer);

            // ④ 放射ストライプ（刈り込み）。±45°を8ウェッジに割り、奇数番だけ明側で重ね塗り
            for (int w = 1; w < 8; w += 2)
            {
                float t0 = -FoulQuarterRad + FoulQuarterRad * 2f * w / 8f;
                float t1 = -FoulQuarterRad + FoulQuarterRad * 2f * (w + 1) / 8f;
                AddFan("turf-stripe-" + w, th => FenceR(th), YStripe, StripeTurfColor, layer, t0, t1, 8);
            }

            // ウォーニングトラック（フェンス手前の土帯）
            AddBand("warning-track", th => FenceR(th) - WarningTrackM, th => FenceR(th),
                YWarning, ClayColor, layer);

            // ⑤ 内野ダート扇（甲子園様式＝内野は全面ダート）。境界弧はマウンド中心のグラスライン
            AddFan("infield-dirt", th => (float)FieldDiagramGeometry.InfieldDirtRadius(th),
                YDirt, ClayColor, layer);

            // 本塁の土円（既存の dirt-home より一回り大きい2D基準の半径へ）
            AddFan("home-circle", _ => HomeCircleM, YHomeCircle, ClayColor, layer,
                -Mathf.PI, Mathf.PI, 48);

            // 外野フェンス（弧に沿った垂直の帯）＋その外側の暗インク壁（世界の果てを塞ぐ）
            AddWall("fence", th => FenceR(th), 0f, FenceHeightM, FenceColor, layer);
            // 壁は「フェンスの向こうを塞ぐ」だけの書き割り。高すぎると画面上端を黒く占領する
            AddWall("fence-backdrop", th => FenceR(th) + 3f, 0f, 7f, BackdropColor, layer);
        }

        private delegate float RadiusAt(float thetaRad);

        /// <summary>本塁を中心とした扇（θ範囲・半径関数）の平らなメッシュ。</summary>
        private void AddFan(string name, RadiusAt r, float y, Color color, int layer,
            float th0 = -FoulQuarterRad, float th1 = FoulQuarterRad, int seg = 48)
        {
            var verts = new Vector3[seg + 2];
            var tris = new int[seg * 3];
            verts[0] = Vector3.zero;
            for (int i = 0; i <= seg; i++)
            {
                float th = Mathf.Lerp(th0, th1, i / (float)seg);
                float rad = r(th);
                verts[i + 1] = new Vector3(rad * Mathf.Sin(th), 0f, rad * Mathf.Cos(th));
            }
            for (int i = 0; i < seg; i++)
            {
                tris[i * 3] = 0; tris[i * 3 + 1] = i + 1; tris[i * 3 + 2] = i + 2;
            }
            AddSurface(name, verts, tris, y, color, layer);
        }

        /// <summary>2つの半径関数に挟まれた帯（ウォーニングトラック等）。</summary>
        private void AddBand(string name, RadiusAt rIn, RadiusAt rOut, float y, Color color, int layer,
            float th0 = -FoulQuarterRad, float th1 = FoulQuarterRad, int seg = 48)
        {
            var verts = new Vector3[(seg + 1) * 2];
            var tris = new int[seg * 6];
            for (int i = 0; i <= seg; i++)
            {
                float th = Mathf.Lerp(th0, th1, i / (float)seg);
                float s = Mathf.Sin(th), c = Mathf.Cos(th);
                verts[i * 2] = new Vector3(rIn(th) * s, 0f, rIn(th) * c);
                verts[i * 2 + 1] = new Vector3(rOut(th) * s, 0f, rOut(th) * c);
            }
            for (int i = 0; i < seg; i++)
            {
                int b = i * 2, t = i * 6;
                tris[t] = b; tris[t + 1] = b + 1; tris[t + 2] = b + 3;
                tris[t + 3] = b; tris[t + 4] = b + 3; tris[t + 5] = b + 2;
            }
            AddSurface(name, verts, tris, y, color, layer);
        }

        /// <summary>弧に沿った垂直の帯（フェンス・背景壁）。内側から見えるよう両面で作る。</summary>
        private void AddWall(string name, RadiusAt r, float y0, float y1, Color color, int layer,
            float th0 = -FoulQuarterRad - 0.12f, float th1 = FoulQuarterRad + 0.12f, int seg = 48)
        {
            var verts = new Vector3[(seg + 1) * 2];
            var normals = new Vector3[(seg + 1) * 2];
            var tris = new int[seg * 12];   // 表裏の2枚
            for (int i = 0; i <= seg; i++)
            {
                float th = Mathf.Lerp(th0, th1, i / (float)seg);
                float rad = r(th);
                float s = Mathf.Sin(th), c = Mathf.Cos(th);
                verts[i * 2] = new Vector3(rad * s, y0, rad * c);
                verts[i * 2 + 1] = new Vector3(rad * s, y1, rad * c);
                // 縦の壁の法線は水平（本塁側＝内向き）。上向きだと地面と同じ明るさで照らされる（issue #1264⑦）
                normals[i * 2] = normals[i * 2 + 1] = new Vector3(-s, 0f, -c);
            }
            for (int i = 0; i < seg; i++)
            {
                int b = i * 2, t = i * 12;
                tris[t] = b; tris[t + 1] = b + 1; tris[t + 2] = b + 3;
                tris[t + 3] = b; tris[t + 4] = b + 3; tris[t + 5] = b + 2;
                // 裏面（巻き順を逆に）。片面だとカメラ側から抜けて見える
                tris[t + 6] = b; tris[t + 7] = b + 3; tris[t + 8] = b + 1;
                tris[t + 9] = b; tris[t + 10] = b + 2; tris[t + 11] = b + 3;
            }
            AddSurface(name, verts, tris, 0f, color, layer, normals);
        }

        private void AddSurface(string name, Vector3[] verts, int[] tris, float y, Color color, int layer, Vector3[] normals = null)
        {
            var mesh = new Mesh { name = name };
            // ⚠ RecalculateNormals は呼ばない（design-18 の掟）。水平面は法線が一定＝上向き。縦の壁は呼び元が渡す
            mesh.vertices = verts;
            mesh.triangles = tris;
            if (normals == null)
            {
                normals = new Vector3[verts.Length];
                for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
            }
            mesh.normals = normals;
            mesh.RecalculateBounds();
            _meshes.Add(mesh);

            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            go.transform.localPosition = new Vector3(0f, y, 0f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = FlatMaterial(color);
            go.layer = layer;
        }

        // ---- 守備カメラ ---------------------------------------------------------
        //
        // **既存の打球追随カメラ（engine CameraPlanBuilder・issue #119）をそのまま使う。**
        // あれが返す `CameraViewport(Cx, Cy, ZoomMult)` は「フィールド上の注視点とズーム」なので、
        // 3Dでは注視点 (Cx, AimY, Cy)・縦に収めたい実寸 155.2/ZoomMult へそのまま写る。
        // 演出の判断（投球区間は固定フレーム／送球は始終点を収める／打球は0.6秒先読みで追う／
        // 決着に絡む走塁レッグはボールと目標塁の中点／ResAt+0.9sで全景へ戻す）と
        // レート制限（ズーム2.0/s・パン45m/s＝酔い防止）が丸ごと効く。
        //
        // **カメラは平行移動しない**＝中継の三脚カメラと同じくパン・チルト・ズームだけ。
        // 視差が出ないので酔わず、station の切り替えは対決構図→守備カメラの1回だけで済む
        // （対決カメラは z=+78.44 から −z を向くので外野が背後にあり、パンでは届かない）。



        /// <summary>
        /// 外野の据え位置へ切り替える被写体の深さ[m]（本塁からの距離）。
        /// 二塁が 38.8m なので、内野のプレーが全部おさまる外側に置く。
        /// </summary>
        private const float StationSwitchDepthM = 45f;

        /// <summary>
        /// 切り替え判定の先読み[s]。**今どこかでなく、これからどこへ行くか**で決める。
        /// これが無いと外野フライで「打球が45mを通過した瞬間」に切れる＝飛んでいる最中のカットになる。
        /// 先読みしておけば打った直後（対決→守備のカットと同時）に外野側で始まるので、
        /// 実質カットが増えない。
        /// </summary>
        private const float StationLeadSeconds = 1.2f;

        /// <summary>最小滞在[s]。これより短い切り替えは前の据え位置を延長して潰す（チカチカ防止）。</summary>
        private const float StationMinDwellSeconds = 0.8f;

        private const float StationSampleStepSeconds = 0.05f;

        /// <summary>注視点の高さの下限[m]。地面でなく腰の高さに取ると、寄ったときに人が下に切れない。</summary>
        private const float FieldAimYMin = 1.0f;


        /// <summary>
        /// ZoomMult=1（全景）で縦に収まる実寸[m]。engine 側のデザインキャンバス
        /// （DesignH=520 / S=3.35 px/m）と同じ定義＝2Dの全景と同じ広さから始まる。
        /// **この3定数は engine の CameraPlanBuilder と同期している**（片方だけ変えない）。
        /// </summary>
        private const float FieldWideHeightM = 520f / 3.35f;   // ≒155.2











        private static readonly Vector3 InfieldFixedAim = new(0f, 1.2f, 24f);
        private const float InfieldFixedFrameH = 44f;
        /// <summary>アウトの瞬間に寄せる枠の縦[m]。ズーム速度上限（12m/s）で追える範囲に収める。</summary>
        private const float InfieldOutFrameH = 22f;
        /// <summary>最後の送球の到達後も寄せ続ける秒数（据え置きの収束余白）。</summary>
        private const float InfieldOutSettleSeconds = 0.3f;


        /// <summary>球追いのパン速度の安全上限[m/s]（送球 ~40m/s を追えること）。</summary>
        private const float InfieldBallFollowPanCapMPerSecond = 90f;
        private bool _fieldInfieldFollow;
        private bool _fieldInfieldFixed;
        private bool _fieldInfieldHasOut;
        private float _fieldInfieldOutT0, _fieldInfieldOutT1;
        private Vector3 _fieldInfieldOutAim;

        /// <summary>転がる打球で、球も送球も内野に収まるプレーか（本塁からの距離が45m以内かで見る。奥行きだけで見ると、線際で本塁から60mの外野手が拾うゴロも内野ゴロの枠になる・issue #3008）。</summary>
        internal static bool IsInfieldGrounder(PlaybackPlay play)
        {
            if (play?.Ball == null) return false;
            var rolled = false;
            foreach (var seg in play.Ball)
            {
                if (seg is not EndpointBallSegment eb) continue;
                if (eb.Kind == BallSegmentKind.Flight) return false;
                if (eb.Kind == BallSegmentKind.Roll || eb.Kind == BallSegmentKind.Bounce) rolled = true;
                var a = eb.At(0);
                var b = eb.At(eb.T1 - eb.T0);
                double r2 = CameraPlanBuilder.InfieldRadiusM * CameraPlanBuilder.InfieldRadiusM;
                if (a.X * a.X + a.Y * a.Y > r2 || b.X * b.X + b.Y * b.Y > r2) return false;
            }
            return rolled;
        }

        private System.Collections.Generic.IReadOnlyList<CameraKeyframe> _fieldPlan;

        /// <summary>
        /// engine の追随カメラのプランを、この rig の守備カメラ用に組む。
        ///
        /// <paramref name="startSeconds"/> は**このビューが実際に見せ始める時刻**。守備ビューは
        /// 打球なら接触の瞬間、打席途中プレー（盗塁）なら投球が捕手へ届いた後から始まる＝その手前は
        /// 対決ビューで見せ終わっている。プランを t=0 から組むとレート制限（ズーム 2倍/秒）の履歴を
        /// 引きずり、**頭が全景のまま**になって寄り切る前にプレーが終わる
        /// （実測 2026-08-06: 盗塁の頭1.5秒が枠64.7m＝人18px／バント打球も頭が枠64.3m）。
        ///
        /// 暴投・捕逸の**投げ返し**（issue #566）だけは <see cref="DuelTuning.FieldThrowFollowsBall"/> を使わず、
        /// 2D俯瞰と同じ「始点・終点を両方収める」枠にする。捕手がバックネット（本塁後方6m）で
        /// 拾ってマウンド（本塁前18.4m）へ返す24mの送球1本で、球を追うと枠4〜5mのまま毎秒12画面ぶんの
        /// 速さで地面を舐める＝投げ手も受け手も枠外の区間ができる（実測 2026-08-10: 0.15秒）。
        /// 見分けは「送球が1本だけで、その受け手が投手」＝球を投手へ戻すだけの送球。盗塁（捕手→二塁）・
        /// 振り逃げ（捕手→一塁）は受け手が塁なので従来どおり球を追う。
        /// </summary>
        private void BuildFieldCameraPlan(PlaybackPlay play, float startSeconds)
        {
            _fieldPlan = play == null ? null
                : CameraPlanBuilder.Build(play, FieldFramingFor(play), startSeconds);
        }

        /// <summary>
        /// 守備カメラの枠の詰め方（この rig が engine へ渡すもの）。
        /// 枠の実測は、リグを建てて <c>FieldFrameDiagForCapture</c> を読む（撮影レシピの probes）。
        /// 本番のカメラ計算の写しで測るツールは持たない（#3097 で撤去）。
        /// </summary>
        public static CameraFraming FieldFramingFor(PlaybackPlay play)
            => new CameraFraming(
                play?.FoulView == KokoSim.Engine.Match.Fielding.FoulViewKind.BigFoul ? DuelTuning.BigFoulMaxZoom : DuelTuning.FieldMaxZoom,
                DuelTuning.FieldMarginM, CameraFraming.Default.PitchZoom,
                ThrowFollowsBall: !IsEndpointFramedThrow(play) && DuelTuning.FieldThrowFollowsBall,
                HeldBallFollowsRunner: true,
                LooseBallFollowsChaser: true,
                ThrowBoxGrowsWithBall: DuelTuning.FieldThrowBoxGrows,
                KeepSubjectFramed: DuelTuning.FieldKeepSubjectFramed && !IsHomeRun(play),
                ReturnsToWide: DuelTuning.FieldReturnsToWide,
                InfieldCatchMinFrameH: DuelTuning.InfieldFollowFrameH ?? 0f);

        /// <summary>
        /// 本塁打（誰にも処理されない打球）か（issue fence-camera-zoom-and-outfielder-facing）。
        ///
        /// <para>本塁打では守備9人全員が「各塁のカバーへ入る」演出で <see cref="PlaybackPlay.Moves"/> に
        /// 登録され、常に「動いている」扱いになる。<see cref="CameraPlanBuilder.ZoomKeepingSomeoneFramed"/>
        /// （issue #566・枠に人が1人も居ないコマだけ広げる機構）はこの内野〜捕手陣も候補にするため、
        /// 球が外野の奥（60〜130m）へ飛んでいく間、常に本塁付近の内野手までを収めようとして
        /// 寄り切れない（実測: センター方向へ直線的に飛ぶサンプルでズームが 6.88→3.72 倍のあいだで
        /// 振動し続け、6.88倍で頭打ちのまま着地まで寄らなかった）。誰も捕れない本塁打では
        /// 「守備の誰かを収める」こと自体が不要な絵の要求なので、この打球だけ機構を切る。</para>
        /// </summary>
        private static bool IsHomeRun(PlaybackPlay play) => play?.HomeRun != null;   // 表示文言でなく engine の値（本塁打だけが持つ）


        /// <summary>
        /// 「始点と終点を両方収める」枠にすべき短い送球1本のプレーか（暴投・捕逸の
        /// 投げ返し issue #566）。球を追う枠は、投げ手と受け手のどちらも枠に入らない瞬間を作る。
        /// </summary>
        private static bool IsEndpointFramedThrow(PlaybackPlay play)
        {
            if (play?.Ball == null) return false;
            PlaybackBallSegment only = null;
            foreach (var seg in play.Ball)
            {
                if (!IsThrowSegment(seg)) continue;
                if (only != null) return false;   // 送球が2本以上＝打球処理のプレー
                only = seg;
            }
            if (only == null) return false;
            // 投手が投げる／投げ返し＝受け手が投手。
            return only.FromRole == FieldPosition.Pitcher || only.ToRole == FieldPosition.Pitcher;
        }

        /// <summary>
        /// 時刻 t の構図（注視点と縦に収める実寸）を求める。**速度上限をかける前の生の目標値**
        /// （issue #399②-2の速度上限は <see cref="ApplyFieldCamera"/> 側の状態で別途かける）。
        ///
        /// 水平（<c>Cx,Cy</c>）とズームは engine の追随カメラのプランそのもの。**高さだけは 2D の俯瞰に
        /// 存在しない＝プランが持っていない**ので、ここで足す。無いと寄った瞬間にフライが画面の上へ抜ける
        /// （枠 19m の構図に対し打球の頂点は 30m 級＝1枠ぶん以上うわを通る）。
        ///
        /// 滞空中（<see cref="BallSegmentKind.Flight"/>）の**上昇中**は現在高度を追わない（issue #399②-1）。
        /// 現在高度＋0.6秒先読みで決めると、上昇中はほぼ同じ高さへ貼り付き続けて上昇が絵から消える
        /// （ライナーに見える症状の主因）。代わりに**そのセグメントの頂点・着地点（0とApexHeightM）を
        /// 両端とする箱**を取る＝engine 側 FitBox の縦版で、上昇中は枠が一定のまま球がその中で弧を描いて見える。
        /// 頂点は <c>apex·4u(1−u)</c>（u=0.5で最大）の性質からセグメント中央の値をそのまま読むだけで求まる
        /// （式を Unity 側で持ち直さない）。
        ///
        /// **頂点を過ぎた下降中は、その時点の現在高度を基準に切り替える**（issue
        /// fence-camera-zoom-and-outfielder-facing）。頂点固定のままだとフェンス際・本塁打の着地・
        /// 頭越えの瞬間まで頂点ぶんの縦枠（本塁打級で20〜30m）を引きずり、寄れない。高さは着地へ向けて
        /// 単調に下がるので現在高度をそのまま使っても上昇時の問題（貼り付いて絵から消える）は起きない。
        /// frameH の変化自体は <see cref="ApplyFieldCamera"/> 側のレート制限（毎秒 <see cref="DuelTuning.FieldZoomSpeedCapMPerSecond"/>）
        /// で滑らかに追いつく＝段差では跳ばない。
        /// それ以外の区間（保持中・ゴロ・送球等）は従来どおり現在＋先読みの箱に落ちる。
        /// </summary>
        private void ComputeFieldFrame(float t, out Vector3 aim, out float frameH)
        {
            var vp = CameraEvaluator.ViewportAt(_fieldPlan, t);
            float zoom = (float)System.Math.Max(vp.ZoomMult, 0.01);
            frameH = FieldWideHeightM / zoom;

            float aimY = FieldAimYMin;
            var flight = FieldFlightSegmentAt(t);
            if (flight != null)
            {
                double half = (flight.T1 - flight.T0) * 0.5;
                float apex = Mathf.Max(0f, (float)flight.At(half).H);
                double rel = t - flight.T0;
                // 追ったファウルフライは落ちるまで頂点基準の枠を据える（issue #1766）。下降で枠を詰めると、球が枠の
                // 端へ寄る向きにも拡大が掛かって画面の中で横へ滑って戻る（高いフライで10〜25px）。インプレーは従来どおり詰める
                bool chased = _fieldPlay != null && _fieldPlay.FoulView == KokoSim.Engine.Match.Fielding.FoulViewKind.ChasedFly;
                float h = rel > half && !chased ? Mathf.Max(0f, (float)flight.At(rel).H) : apex;
                aimY = Mathf.Max(FieldAimYMin, h * 0.5f);
                float flightGain = chased ? DuelTuning.FoulFlightFrameGain : 1f;
                frameH = Mathf.Max(frameH, h * flightGain + DuelTuning.FieldMarginM * 2f);
            }
            else
            {
                var b0 = PlaybackEvaluator.BallAt(_fieldPlay, t);
                if (b0.HasValue)
                {
                    var b1 = PlaybackEvaluator.BallAt(_fieldPlay, t + (float)CameraPlanBuilder.LookaheadSeconds);
                    float h0 = (float)b0.Value.H;
                    float h1 = b1.HasValue ? (float)b1.Value.H : h0;
                    aimY = Mathf.Max(FieldAimYMin, (h0 + h1) * 0.5f);
                    frameH = Mathf.Max(frameH, Mathf.Abs(h0 - h1) + DuelTuning.FieldMarginM * 2f);
                }
            }
            // スタンドに当たった本塁打は、地面まで沈む engine の高さでなく止まった球の高さを収める。
            // 打球区間が終わった後（flight==null）も効かせる＝球がスタンドに残っている間は枠から外さない（issue #704）
            if (StandHitBallPoint(t) is { } onStand)
            {
                aimY = Mathf.Max(FieldAimYMin, onStand.y * 0.5f);
                frameH = Mathf.Max(frameH, onStand.y + DuelTuning.FieldMarginM * 2f);
            }
            aim = new Vector3((float)vp.Cx, aimY, (float)vp.Cy);
            ApplyHomeRunStyleFrame(t, ref aim, ref frameH);   // 当たりの種類ごとの見せ方（issue #704）
            if (_fieldInfieldFollow && DuelTuning.InfieldFollowFrameH is { } followH)
            {
                frameH = followH;   // 縦の実寸を据える（issue #742）
                if (DuelTuning.InfieldFollowOnBall
                    && PlaybackEvaluator.BallAt(_fieldPlay, t + DuelTuning.InfieldBallFollowTauS) is { } ball)
                    aim = new Vector3((float)ball.X, Mathf.Max(FieldAimYMin, (float)ball.H * 0.5f), (float)ball.Y);
                return;
            }
            if (_fieldInfieldFixed)
            {
                aim = InfieldFixedAim; frameH = InfieldFixedFrameH;
                if (_fieldInfieldHasOut && t > _fieldInfieldOutT0)
                {
                    var u = Mathf.Clamp01((t - _fieldInfieldOutT0) / Mathf.Max(0.01f, _fieldInfieldOutT1 - _fieldInfieldOutT0));
                    var w = u * u * (3f - 2f * u);   // smoothstep
                    aim = Vector3.Lerp(InfieldFixedAim, _fieldInfieldOutAim, w);
                    frameH = Mathf.Lerp(InfieldFixedFrameH, InfieldOutFrameH, w);
                }
                return;
            }

            // びっくりマーク表示中は**据えた固定枠**へ切り替える（2026-08-05 監督報告2件:
            // 「マークが出てない」＝球だけ追うプランが野手を画角外へ置き去り（レフトで実測0/7画角内）、
            // 「カメラが見づらい・切り替えが早い」＝窓の間も球追いパンが続き静止する瞬間が無い
            // （実測: 回転9→35°/s・画角30→51°/sと加速し続ける）。
            // 固定枠は PlanErrorMark が先に計算した「野手＋エラー時の球＋転がり先の球」を収める箱
            // （<see cref="_errorCamAim"/>/<see cref="_errorCamFrameH"/>）。窓の間これに据えると
            // 球が枠の中で転がり、誰が何をこぼしたかが読める。出入りは台形ブレンドでなじませる。
            // 内野エラーは球と野手が近く枠がほぼ変わらない＝実質不変。
            if (_errorMarkRole.HasValue && !float.IsPositiveInfinity(_errorMarkAt) && _errorCamFrameH > 0f
                && t <= _errorMarkAt + ErrorMarkSeconds + 1e-4f)   // 全景カット後の ct=プラン終端 を弾く
            {
                float w = Mathf.Clamp01((t - _errorMarkAt) / ErrorMarkCamBlendSeconds);
                // 窓明けに全景カット（BeginFieldPlay が窓の終わりへ遅らせたもの）が控えているなら、
                // 据えたまま切る。イーズアウトで球追いへ戻してから切ると「戻す→即カット」の無駄な
                // 動きが1拍増えるだけ（実測: 窓終端で画角2333°/sのカットの直前に0.35sのパンが挟まる）
                bool cutAtEnd = Mathf.Abs(_fieldCamCutT - (_errorMarkAt + ErrorMarkSeconds)) < 0.01f;
                if (!cutAtEnd)
                    w = Mathf.Min(w, Mathf.Clamp01((_errorMarkAt + ErrorMarkSeconds - t) / ErrorMarkCamBlendSeconds));
                if (w > 0f)
                {
                    aim = Vector3.Lerp(aim, _errorCamAim, w);
                    frameH = Mathf.Lerp(frameH, _errorCamFrameH, w);
                }
            }
        }

        /// <summary>マーク窓の出入りでカメラ枠をなじませる秒数（急なパン・ズームにしない）。</summary>
        private const float ErrorMarkCamBlendSeconds = 0.35f;

        /// <summary>マーク窓の据え枠（注視点と縦寸）。<see cref="PlanErrorMark"/> が前計算する。0=無効。</summary>
        private Vector3 _errorCamAim;
        private float _errorCamFrameH;

        /// <summary>時刻 t を覆う滞空セグメント（外野フライ等）。無ければ null（issue #399②-1）。</summary>
        private EndpointBallSegment FieldFlightSegmentAt(float t)
        {
            if (_fieldPlay == null) return null;
            foreach (var s in _fieldPlay.Ball)
            {
                if (t < s.T0) return null;
                if (t <= s.T1) return s is EndpointBallSegment { Kind: BallSegmentKind.Flight } eb ? eb : null;
            }
            return null;
        }

        /// <summary>
        /// 据え位置の切り替え計画。<c>(切り替わる時刻, 外野側か)</c> の列で、先頭は必ず T=0。
        /// **再生前に一度だけ組む**（毎フレームの判定にしない）＝どの時刻から再生を始めても
        /// 同じ絵になり、閾値付近で往復してもチカチカしない。
        /// </summary>
        private readonly System.Collections.Generic.List<(float T, bool Outfield)> _fieldStationCuts
            = new System.Collections.Generic.List<(float, bool)>();

        /// <param name="t0">
        /// 守備カメラが映り始める時刻（＝対決ビューから切り替わる打球の瞬間）。
        /// **これより前は判定に入れない**。打球が出るのは t≈0.5s なので、0 から数えると
        /// 「カットした直後に0.4秒だけ内野カメラが挟まってすぐ外野へ飛ぶ」＝チラつきになる。
        /// </param>
        private void BuildFieldStationPlan(PlaybackPlay play, float t0)
        {
            _fieldStationCuts.Clear();
            if (play == null || _fieldPlan == null || _fieldPlan.Count == 0) return;

            // 決着（ResAt）までで決め、そのあとは据え置く。全景へ戻る区間まで判定に入れると
            // 「引きの中心は常に外野寄り（WideCy=69m）」なので、内野のプレーが終わるたびに
            // 最後の最後で外野側へ切り替わる＝要らないカットが1回増える。
            float end = (float)System.Math.Min(play.Dur, 120.0);
            if (double.IsFinite(play.ResAt)) end = Mathf.Min(end, (float)play.ResAt);
            float start = Mathf.Clamp(t0, 0f, end);
            if (end <= start) { _fieldStationCuts.Add((start, false)); return; }

            var runs = new System.Collections.Generic.List<(float T0, float T1, bool O)>();
            bool cur = false;
            float runStart = start;
            bool started = false;
            for (float t = start; ; t += StationSampleStepSeconds)
            {
                if (t > end) t = end;
                float lead = Mathf.Min(t + StationLeadSeconds, end);
                bool o = CameraEvaluator.ViewportAt(_fieldPlan, lead).Cy > StationSwitchDepthM;
                if (!started) { cur = o; runStart = t; started = true; }
                else if (o != cur)
                {
                    float cutT = SnapStationCutOutsideFlight(play, t, start, end);
                    runs.Add((runStart, cutT, cur));
                    cur = o; runStart = cutT;
                }
                if (t >= end) break;
            }
            runs.Add((runStart, end, cur));

            // 先頭の短い区間は**次のほうへ譲る**（後ろの短い区間は前を延長して潰すのと逆向き）。
            // 頭だけは「前」が無いので、同じ扱いにすると必ず1コマぶんのチラつきが残る。
            int i0 = 0;
            while (i0 + 1 < runs.Count && runs[i0].T1 - runs[i0].T0 < StationMinDwellSeconds) i0++;

            for (int i = i0; i < runs.Count; i++)
            {
                var r = runs[i];
                if (_fieldStationCuts.Count == 0) { _fieldStationCuts.Add((start, r.O)); continue; }
                if (r.T1 - r.T0 < StationMinDwellSeconds) continue;   // 短すぎ＝前を延長
                if (r.O == _fieldStationCuts[_fieldStationCuts.Count - 1].Outfield) continue;
                _fieldStationCuts.Add((r.T0, r.O));
            }

            // 据え位置カットもびっくりマークの窓の中で切らない（全景カットと同じ理由＝
            // マークを見せている1.5秒の間に視点そのものを変えない。窓の終わりへ寄せる）。
            // ⚠ 呼び出し順は BeginFieldPlay で PlanErrorMark → 本メソッドの順（_errorMarkAt が要る）
            if (_errorMarkRole.HasValue && !float.IsPositiveInfinity(_errorMarkAt) && !_errorOnRelease)
            {
                for (int i = 0; i < _fieldStationCuts.Count; i++)
                {
                    if (_fieldStationCuts[i].T > _errorMarkAt - ErrorMarkCamBlendSeconds
                        && _fieldStationCuts[i].T < _errorMarkAt + ErrorMarkSeconds)
                    {
                        _fieldStationCuts[i] = (_errorMarkAt + ErrorMarkSeconds, _fieldStationCuts[i].Outfield);
                    }
                }
            }
        }

        /// <summary>
        /// 据え位置カットの時刻を、滞空セグメント（外野フライ等）の外へ寄せる（issue #399②-3）。
        /// セグメントの途中で切ると、球がまだ弧を描いている最中にカメラの角度（内野／外野の据え位置）が
        /// 変わり、上昇／下降の連続性が絵から切れる。①（頂点・着地点基準）で枠自体は段差なしになった
        /// あとも、視点そのものが変わる据え位置カットは残る問題なので別立てで直す。
        /// 元の切り替え時刻に近いほう（頂点より前＝セグメント開始／着地の後＝セグメント終了）へ寄せ、
        /// ずれを最小にする。
        /// </summary>
        private static float SnapStationCutOutsideFlight(PlaybackPlay play, float t, float start, float end)
        {
            foreach (var s in play.Ball)
            {
                if (!(s is EndpointBallSegment { Kind: BallSegmentKind.Flight })) continue;
                if (t <= s.T0 || t >= s.T1) continue;   // セグメントの外＝そのまま
                float toStart = t - (float)s.T0, toEnd = (float)s.T1 - t;
                float snapped = toStart <= toEnd ? (float)s.T0 : (float)s.T1;
                return Mathf.Clamp(snapped, start, end);
            }
            return t;
        }

        /// <summary>時刻 t に使う据え位置。</summary>
        private Vector3 FieldStationAt(float t)
        {
            bool outfield = false;
            for (int i = 0; i < _fieldStationCuts.Count; i++)
            {
                if (_fieldStationCuts[i].T > t) break;
                outfield = _fieldStationCuts[i].Outfield;
            }
            return outfield ? DuelTuning.FieldStationOutfield : DuelTuning.FieldStationInfield;
        }

        /// <summary>
        /// 全景へ戻し始める時刻（＝決着＋<c>ReturnToWideDelaySeconds</c>）と、プランの終端時刻。
        ///
        /// <b>何を直しているか</b>: プランはこの時刻から全景（<c>WideCy</c>=69m・縦155m）へ戻り始めるが、
        /// ズーム変化率の上限のせいで戻り切るのに約1.5秒かかる。2Dの俯瞰は全景に盤面が全部入るので
        /// 途中も絵として成立するが、寄っている3Dでは**球も決着の場所も枠の外**＝
        /// 「用のないところを見ている1.5秒」になる（F3 の申し送り）。
        ///
        /// <b>直し方は「据え置き」ではなく「カット」</b>。一度は据え置きで実装したが、実測で
        /// **走者が残るプレー2.7秒・本塁打9.5秒**のあいだ止まった枠がフェンス際を映し続けると分かった
        /// （凡打は決着+0.9秒でプレー自体が終わるので据え置きに入らず、短いプレーだけ見ていると気づけない）。
        /// 戻り先そのものは正しい＝**流れるのをやめて一気に切り替える**。中継のカットと同じで、
        /// 全景では走者が塁を回っているのが見える（F9 以前に俯瞰で見せていたものと同じ）。
        ///
        /// ⚠ 寄りのピークは決着の0.6秒後（同じくズーム変化率の上限）なので、決着ちょうどで切ると
        /// 一番寄った絵を捨てることになる。切るのは戻し始める瞬間で、そこまでは追わせる。
        /// </summary>
        private float _fieldCamCutT = float.PositiveInfinity;
        private float _fieldPlanEndT;

        /// <summary>
        /// カメラが使う時刻。全景へ戻し始める瞬間から先は**プランの終端**（＝レート制限が収束した後の
        /// 全景そのもの）を引く＝流れずに切り替わる。**実測の窓もこれを通す**。
        /// 素の t で測ると数値だけ滑らかに動き、カットになっているのか流れているのか区別できない。
        /// </summary>
        private float FieldCamTime(float t) => t < _fieldCamCutT ? t : _fieldPlanEndT;

        /// <summary>
        /// 注視点の高さの**表示値**（速度上限を通した後。issue #399②-2）。<see cref="FieldFrameDiagForCapture"/>
        /// はこれを読む＝実測が「画面に出ている枠そのもの」になる（<see cref="ComputeFieldFrame"/> は生の目標値）。
        /// </summary>
        private float _fieldAimY = FieldAimYMin;



        /// <summary>検査用: いま画面に出ている守備カメラの枠（縦の実寸 m・注視点の高さ m）。</summary>
        public (float FrameH, float AimY) FieldFrameShownForCapture => (_fieldFrameHShown, _fieldAimY);

        /// <summary>ズーム表示値（速度上限を通した後）。0未満＝未初期化（プレー頭で目標へ直接合わせる）。</summary>
        private float _fieldFrameHShown = -1f;
        private float _fieldAimXShown, _fieldAimZShown;
        private Vector3 _fieldStationShown;

        /// <summary>
        /// 時刻 t の視野を守備カメラへ流す。据え位置は切り替え計画から採り、
        /// 同じ据え位置でいる間は**位置が動かない**（向きと画角だけが動く＝中継の三脚と同じ）。
        /// </summary>
        /// <param name="dt">前フレームからの経過秒（注視点・ズームの速度上限に使う）。</param>
        private void ApplyFieldCamera(float t, float dt)
        {
            if (_fieldPlan == null || _fieldPlan.Count == 0) return;
            float ct = FieldCamTime(t);
            Vector3 target;
            float frameH;
            ComputeFieldFrame(ct, out target, out frameH);

            // 「カット」（全景へ戻る瞬間・据え位置の切り替え・プレーの頭）は上限を通さず一気に切り替える
            // （カットはカットのまま＝流し始めない。上の申し送り）。それ以外は段差へ即座に飛ばず、
            // 速度上限つきで寄せる（高さ=issue #399②-2、水平・ズーム=2026-08-05 監督報告で追加）。
            var station = FieldStationAt(ct);
            bool cut = t >= _fieldCamCutT || _fieldFrameHShown < 0f || station != _fieldStationShown;
            _fieldStationShown = station;
            if (cut)
            {
                _fieldAimY = target.y;
                _fieldAimXShown = target.x;
                _fieldAimZShown = target.z;
                _fieldFrameHShown = frameH;
            }
            else
            {
                float step = Mathf.Max(dt, 0f) * HomeRunCamSpeedScale;   // 弾丸ライナーは速く追う（issue #704）
                _fieldAimY = Mathf.MoveTowards(_fieldAimY, target.y, DuelTuning.FieldAimYSpeedCapMPerSecond * step);
                if (_fieldInfieldFollow && DuelTuning.InfieldFollowOnBall && DuelTuning.InfieldFollowFrameH.HasValue)
                {
                    // 球追い: 一次遅れ（先読みと同じ時定数）＋安全上限。速度上限だけだと速いゴロに置いていかれる
                    float k = 1f - Mathf.Exp(-Mathf.Max(dt, 0f) / Mathf.Max(0.01f, DuelTuning.InfieldBallFollowTauS));
                    float cap = InfieldBallFollowPanCapMPerSecond * Mathf.Max(dt, 0f);
                    _fieldAimXShown = Mathf.MoveTowards(_fieldAimXShown, Mathf.Lerp(_fieldAimXShown, target.x, k), cap);
                    _fieldAimZShown = Mathf.MoveTowards(_fieldAimZShown, Mathf.Lerp(_fieldAimZShown, target.z, k), cap);
                }
                else
                {
                    _fieldAimXShown = Mathf.MoveTowards(_fieldAimXShown, target.x, DuelTuning.FieldPanSpeedCapMPerSecond * step);
                    _fieldAimZShown = Mathf.MoveTowards(_fieldAimZShown, target.z, DuelTuning.FieldPanSpeedCapMPerSecond * step);
                }
                _fieldFrameHShown = Mathf.MoveTowards(_fieldFrameHShown, frameH, DuelTuning.FieldZoomSpeedCapMPerSecond * step);
            }

            FramePreview(station, new Vector3(_fieldAimXShown, _fieldAimY, _fieldAimZShown), _fieldFrameHShown);
        }

        // ---- 打球プレーの再生 ---------------------------------------------------

        private PlaybackPlay _fieldPlay;
        private float _fieldT;
        private float _fieldT0;
        private int _fieldPoseGen = -1;

        /// <summary>
        /// 打球プレー中だけ差し替える投手・捕手の状態。対決の状態機械（セット姿勢で待つ・
        /// フォロースルーで打ち切る等）をそのまま踏むと戻せなくなるので、丸ごと控えて戻す。
        /// </summary>
        private struct DuelActorSnapshot
        {
            public AnimationClip Clip, IdleClip;
            public float Time, Speed, EndAt, DefaultEndAt, IdleEndAt, GroundY;
            public float HoldSeconds, HoldRemaining;   // 捕手の捕球の据え置き（伝令の場面を挟んでも切らさない）
            public bool HoldAtEnd, Holding, Valid;
            /// <summary>
            /// ルートモーションの入切（フェード中なら「フェードが無ければこうなっている」値）。
            /// 守備ビューの捕球・走りは投手を含む役者のルートモーションを切る（<see cref="SetRootMotion"/>）。
            /// 戻さないと、次の打席から投手の踏み込みと体の回転（リリース後に約150°）が丸ごと抜け、
            /// セットの向き（三塁側）のまま横へ倒れ込んで投げる（2026-11-24 実害・PitcherDiag で切れたままを実測）。
            /// </summary>
            public bool RootMotion;
            /// <summary>
            /// **立ち位置の基準**（<c>Actor.BasePos/BaseRot</c>）であって、控えた瞬間の transform ではない。
            /// 打球が出るのはリリースの約0.9秒後＝投手はフォロースルーの途中で、transform は
            /// ルートモーションぶん前へ出て回っている。そこを基準として戻すと、次の打席以降
            /// <c>RewindActor</c> が毎回その「振り終わりの向き」へ戻す＝**投手が変な向きで投げ始める**
            /// （2026-08-01 実害。F9 で初めて実際の打席の中を通って出た）。
            /// </summary>
            public Vector3 BasePos;
            public Quaternion BaseRot;
        }

        private DuelActorSnapshot _pitcherSnap, _catcherSnap;

        /// <summary>打球プレーを再生中か（守備カメラが効いているか）。</summary>
        public bool FieldPlayActive => _fieldPlay != null;

        /// <summary>検査用: 見えている守備陣（7人）の人数。</summary>
        internal int FieldCastVisibleCountForCapture
        {
            get
            {
                int n = 0;
                foreach (var kv in _fieldCast) if (kv.Value?.Go != null && kv.Value.Go.activeSelf) n++;
                return n;
            }
        }

        /// <summary>engine の一塁駆け抜けレッグ（<c>TimelineBuilder.FirstBaseOverrunDistanceM</c>）と同じ、塁の先まで走り抜ける距離[m]。</summary>
        private const float BatterOverrunDistanceM = 3.5f;

        /// <summary>
        /// 打者走者の本塁→一塁レッグだけで終わっているプレー（バント・振り逃げ等。engine は打球の内野ゴロでしか
        /// 一塁駆け抜けのレッグを積まない）に、engine と同じ式の駆け抜けレッグを足す（issue #1734・表示専用）。
        ///
        /// 足さないと <see cref="IsBatterArrivingAtFirst"/> が「最終レッグの起点＝本塁」のレッグ全体を駆け抜けの
        /// 減速クリップ（全長2.67s）で流す＝約4秒かけて走り→歩きへ減速する足の運びのまま27mを進み、足が地面を滑る。
        /// 足すと本塁→一塁は走りの段で流れ、塁を通過してから減速クリップへ移る（内野ゴロと同じ）。
        /// 判定の時刻・位置は変わらない（足すのは終端より後の区間だけ）。
        /// </summary>
        private static PlaybackPlay AddBatterOverrunLeg(PlaybackPlay play)
        {
            if (play.Runners == null || play.Runners.Count == 0) return play;
            List<PlaybackRunner> list = null;
            for (int i = 0; i < play.Runners.Count; i++)
            {
                var r = play.Runners[i];
                if (!IsBatterArrivingAtFirst(r)) continue;
                var last = r.Segs[r.Segs.Count - 1];
                // 一塁から出るレッグがすでにある＝駆け抜け（#443）や一塁回り（#1765）を engine が積んでいる
                bool leavesFirst = false;
                for (int k = 1; k < r.Segs.Count && !leavesFirst; k++)
                {
                    double fx = r.Segs[k].From.X - FieldDiagramGeometry.First.X, fz = r.Segs[k].From.Y - FieldDiagramGeometry.First.Y;
                    leavesFirst = fx * fx + fz * fz < 1.0;
                }
                if (leavesFirst) continue;
                double dx = last.To.X - last.From.X, dz = last.To.Y - last.From.Y;
                double len = System.Math.Sqrt(dx * dx + dz * dz);
                if (len < 1e-6) continue;
                double approachSpeed = len / System.Math.Max(0.05, last.T1 - last.T0);
                double overrunSeconds = System.Math.Max(0.3, 2.0 * BatterOverrunDistanceM / System.Math.Max(1.0, approachSpeed));
                var segs = new List<PlaybackRun>(r.Segs)
                {
                    new PlaybackRun(last.T1, last.T1 + overrunSeconds, last.To,
                        new PlaybackVec(last.To.X + dx / len * BatterOverrunDistanceM, last.To.Y + dz / len * BatterOverrunDistanceM)),
                };
                list ??= new List<PlaybackRunner>(play.Runners);
                list[i] = r with { Segs = segs };
            }
            return list == null ? play : play with { Runners = list };
        }

        /// <summary>余裕で還った走者が、本塁の先まで駆け抜ける距離[m]と、続けて還る走者どうしの間[m]。</summary>
        private const float HomeOverrunDistanceM = 4.0f, HomeOverrunGapM = 1.6f;

        /// <summary>あとの走者が本塁で勝負する場面で、先に還った走者が抜ける距離[m]。近いと、アップの中でカバーの投手と重なって見える。</summary>
        private const float HomeOverrunBeforeCloseM = 8.0f;

        /// <summary>
        /// 余裕のセーフ（<see cref="PlaybackPlay.HomeEasySafe"/>）で還る走者に、本塁を踏んで駆け抜けるレッグを足す（表示専用）。足さないと、
        /// 走者は本塁の上で止まる。先に還った走者ほど遠くまで抜ける＝続けて還っても重ならない。得点の時刻は engine の本塁に着く時刻のまま。
        /// 余裕のセーフでなくても、あとから別の走者が本塁へ来るなら（際どい勝負・アウトも）、先に還った走者は駆け抜けて場所を空ける。残っていると、
        /// 本塁のアップで捕手・次の走者と体が重なる。本塁打は、返球も勝負も無いので変えない。
        /// </summary>
        private static PlaybackPlay AddHomeOverrunLegs(PlaybackPlay play)
        {
            if (play.HomeRun != null || play.Runners == null) return play;
            var home = new List<int>(); double lastAt = double.NegativeInfinity;
            for (int i = 0; i < play.Runners.Count; i++)
            {
                var s = play.Runners[i].Segs; if (s == null || s.Count == 0) continue;
                var l = s[s.Count - 1];
                if (System.Math.Abs(l.To.X) + System.Math.Abs(l.To.Y) >= 0.5 || PlaybackDisplaySync.IsStationaryLeg(l)) continue;
                lastAt = System.Math.Max(lastAt, l.T1);
                if (!l.OutAtEnd && !l.CloseCall) home.Add(i);
            }
            if (!play.HomeEasySafe) home.RemoveAll(i => play.Runners[i].Segs[play.Runners[i].Segs.Count - 1].T1 >= lastAt - 1e-6);
            if (home.Count == 0) return play;
            home.Sort((a, b) => play.Runners[b].Segs[play.Runners[b].Segs.Count - 1].T1.CompareTo(play.Runners[a].Segs[play.Runners[a].Segs.Count - 1].T1));
            var list = new List<PlaybackRunner>(play.Runners);
            for (int k = 0; k < home.Count; k++)
            {
                var r = list[home[k]]; var l = r.Segs[r.Segs.Count - 1];
                double dx = l.To.X - l.From.X, dz = l.To.Y - l.From.Y, len = System.Math.Sqrt(dx * dx + dz * dz); if (len < 1e-6) continue;
                double far = (play.HomeEasySafe ? HomeOverrunDistanceM : HomeOverrunBeforeCloseM) + HomeOverrunGapM * k, speed = len / System.Math.Max(0.05, l.T1 - l.T0);
                var segs = new List<PlaybackRun>(r.Segs)
                {
                    new PlaybackRun(l.T1, l.T1 + System.Math.Max(0.3, 2.0 * far / System.Math.Max(1.0, speed)), l.To,
                        new PlaybackVec(l.To.X + dx / len * far, l.To.Y + dz / len * far)),
                };
                list[home[k]] = r with { Segs = segs };
            }
            return play with { Runners = list };
        }

        /// <summary>
        /// 3Dの守備ビュー用に、決着後の定位置復帰レッグ（Backup/Cutoff の戻り・寄った内野手の戻り
        /// [Issue #336②]）を取り除いた <see cref="PlaybackPlay"/> を作る（issue #406①）。
        ///
        /// このレッグは TimelineBuilder が <c>Math.Max(resolvedAt, ...) + 0.3</c> でしか積まない
        /// ＝<c>T0 &gt;= play.ResAt</c> であることが唯一かつ確実な見分け方（<see cref="FielderTask"/> は
        /// <see cref="PlaybackMove"/> に運ばれておらず、ここでは読めない）。プレーは既に決まっているのに
        /// 野手が定位置へ歩いて戻るだけの絵を待たされる（テンポが悪い）のが症状で、直し方は
        /// 「エンジンのタイムラインからは消さない」こと＝2D俯瞰（デバッグ）はこのレッグを見せ続ける
        /// （"寄ったまま"を防ぐ元の目的は2Dでは今も有効。issue #406 の申し送り）。<see cref="EndFieldPlay"/>
        /// が <c>PlaceFieldCastAtDefault</c> で全員を定位置へ置き直すので、歩いて戻る絵を1コマも
        /// 描かなくても次の打席の配置は狂わない。
        /// </summary>
        private static PlaybackPlay StripPostResolutionReturnMoves(PlaybackPlay play)
        {
            if (play.FoulView is KokoSim.Engine.Match.Fielding.FoulViewKind.LineFoul or KokoSim.Engine.Match.Fielding.FoulViewKind.Backstop) return play;   // ファウルは、判定のあとの動きも見せる（issue #3675）
            if (play.Moves == null || play.Moves.Count == 0) return play;
            // エラー出塁（issue #439）は決着（ResAt=処理時刻）の後もプレーが続く＝こぼれ球・逸れた球を
            // 追いかけて拾うレッグ（T0 >= ResAt）が本編なので剥がさない。「決着後レッグ＝退屈な定位置復帰」
            // の前提はエラーでは成り立たない
            if (play.Judgements != null)
                foreach (var j in play.Judgements)
                    if (j.Kind == JudgementKind.Error || play.Fumbled && j.Kind == JudgementKind.InfieldFly) return play;   // 落球の宣告も拾い直しが続く（issue #3531）
            // 本塁への送球を横へ動いて捕り、戻ってタッチする捕手（issue #3550）も本編＝剥がさない
            EndpointBallSegment homeTag = null;
            if (play.Ball != null)
                foreach (var b in play.Ball)
                    if (b is EndpointBallSegment { TagSeconds: not null } h) homeTag = h;
            var resAt = play.ResAt;
            var filtered = new Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>>();
            var changed = false;
            foreach (var kv in play.Moves)
            {
                var segs = kv.Value;
                var kept = new List<PlaybackMove>(segs.Count);
                foreach (var m in segs)
                {
                    // 走りながら掬った後に勢いのまま運ぶ移動（RunOut。issue #1079）は定位置への戻りではない＝
                    // 捕球の瞬間（決着の後）に始まっても剥がさない。剥がすと野手が捕球点に残り、送球の始点
                    // （運んで止まった点）から最大4m離れた所で投げていた
                    bool tagging = homeTag != null && kv.Key == homeTag.ToRole && m.T0 >= homeTag.T0 - 1e-6 && m.T0 <= homeTag.T1 + homeTag.TagSeconds;
                    if (m.T0 >= resAt && m.Profile != MoveProfile.RunOut && !tagging) { changed = true; continue; }
                    kept.Add(m);
                }
                if (kept.Count > 0) filtered[kv.Key] = kept;
            }
            return changed ? play with { Moves = filtered } : play;
        }

        /// <summary>
        /// 打球プレーの再生を始める。<paramref name="t0"/> は対決ビューで既に見せたぶんの続き
        /// （<c>MatchLiveController.ContactMomentOf</c> と同じ時計）。
        /// </summary>
        public void BeginFieldPlay(PlaybackPlay play, float t0)
        {
            if (!Available || play == null) return;
            RtnStop();   // 返球の途中なら、投手・捕手・球を元へ戻してから基準を控える（issue #3296）
            if (_woArmed || _woActive) EndWalkoffScene();   // 前の試合のサヨナラの場面を持ち越さない（issue #1176）
            // 再入: 前のプレーを先に畳む。畳まないと PlaceFielder に汚された投手・捕手の基準を Snapshot してしまう
            if (_fieldPlay != null) EndFieldPlay();
            _ballGrowW = 1f;   // 前のプレーの終わりに持っていた球の大きさを持ち越さない
            play = StripPostResolutionReturnMoves(play);
            // 走りながら投げる野手（issue #3288）の通り道を作り直す（捕る・投げる・着く時刻は engine のまま）
            play = RunningThrowPath.Apply(play, out _rt, play.RunningThrowBy is { } rtWho && ThrowsLeftNow(rtWho));
            play = HomeTagPath(play);     // 本塁のタッチの送球を受ける捕手は、送球へ正対して捕れる所へ入る（issue #3555）
            play = SlideMissPath(play);   // あと一歩で抜けた打球を、滑り込んで追う道に差し替える（design-18 §4.5-㊵）
            play = GloveReachPath(play);  // それより遠い打球は、全力で走り込んで、抜けた後も勢いのまま流れる（design-18 §4.5-65）
#if UNITY_EDITOR
            if (!DuelTuning.BatterOverrunLegOffForCapture)
#endif
                play = AddBatterOverrunLeg(play);
            play = AddHomeOverrunLegs(play);   // 余裕で還る走者は、本塁を踏んで駆け抜ける
            // 走りながら投げる野手は持ち替えでもたつかない（握り替えの窓が短い場面だけが対象・issue #3288）
            _stepThrow = PlanStepThrow(ref play);
            play = PivotPath(play);       // 併殺で二塁に入る野手は、ベースの横に立って半身で受ける
            if (!_stepThrow.On) _stepThrow = PlanRelayThrow(ref play);   // 半身で受けた中継は、軸足を置いて踏み出して投げる（issue #3642）
            _bobble = DuelTuning.HandleBobbleEnabled && !_rt.Active && !_stepThrow.On && (DiveOff || play.Dive == KokoSim.Engine.Match.Fielding.InfieldDive.None) ? HandleBobblePlanner.Plan(play) : HandleBobble.NoneValue;
            _sideStep = (FieldPosition.Pitcher, -1f, -1f);
            _holdFollow = (FieldPosition.Pitcher, 0f, -1f, -1f);
            if (_bobble.Kind == HandleBobbleKind.Fumble)
            {
                var fumbleAn = FieldFumbleAnchors[FumbleSideFor(play, _bobble)];
                // 拾うのはゴロをその場で捕る収録（低い構え）。その収録のグラブが届く距離に球を置く
                var pickAn = FieldCatchAnchors[SelectFieldCatch(CatchHeightFor(BallSegmentKind.Roll), CatchApproach.Still)];
                play = HandleBobblePlanner.ApplyFumble(play, _bobble, DiveTailSeconds(fumbleAn),
                    AnchorReach(fumbleAn), AnchorReach(pickAn));
            }
            EnsureFieldCast();
            SetFieldCastVisible(true);
            _fieldPlay = play;
            _fieldT0 = t0;
            // 対決ビュー据え置きの送球（盗塁）から続く場合、投げ手の基準を対決の構えへ戻してから控える
            // （呼び出し側も EndDuelThrow を先に呼ぶが、順序を構造で保証する。EndDuelThrow の項）
            EndDuelThrow();
            PwStop();   // 本塁打を振り返ったまま控えると、次の打席まで後ろを向いたまま戻ってくる（issue #3471）
            // EndDuelThrow は見えている送球の姿勢（Clip/Time）をあえて触らない＝ここで素直に Snapshot すると
            // 送球フォロースルーの途中を「対決ビューへ戻る先」として焼いてしまい、EndFieldPlay で復元した
            // 後もその続きが再生され続ける（守備ビューへ切り替わった後もモーションが止まらない実害）。
            // 対決ビュー据え置きの送球が実際に発火した投げ手だけ、アイドルへすり替えて控える。
            _pitcherSnap = Snapshot(_pitcher);
            // 振り逃げ・暴投・捕逸は投球の途中（捕手が逸らしている最中）で守備ビューへ切り替わる＝
            // 逸らしクリップの途中を控えると、戻った後にその続きが再生される。戻り先は待機の姿勢（issue #972）。
            _catcherSnap = _duelThrowFiredCatcher || IsPassedBallClipPlaying()
                ? IdleSnapshot(_catcher) : Snapshot(_catcher);
            _passedBallCountdown = -1f;
            _passedBallIndex = -1;
            _duelThrowFiredCatcher = false;
            // ⚠ 投手は対決の「末尾で頭姿勢のまま止まる」（HoldAtEnd）を持ったまま守備に入る＝走りのループが
            //    1周したところで固まり、クリップ内時刻 0.00 のまま位置だけ動いて足が滑る（実測: ピッチャーフライで
            //    約2.6秒張り付いていた）。守備の間はループさせる。対決の値は EndFieldPlay の Restore が控えから戻す
            if (_pitcher != null)
            {
                _pitcher.HoldAtEnd = false;
                _pitcher.Holding = false;
            }

            PlanStepOnBag(play);   // 走り抜けて塁を踏む内野手（捕球の予定が読む）
            play = ReadStepsPath(play); _fieldPlay = play;   // 弱いゴロの行方を読む間も、細かく動き出す（ほかの道の差し替えが済んだ後）
            _fc = default;         // 前のプレーの「オーライ」を持ち越さない（捕球の予定が読む）
            // 捕球予定・送球予定を先に組む（_loco の初期 Yaw 種付けに使う＝下記。issue #511）。
            BuildFieldCatchPlan(play);
            // 誰が捕るか曖昧なフライは、捕る野手が先に落下点へ入って声をかけ、追ってきたもう1人が譲る。道が変わるので捕球の予定を組み直す（design-18 §4.5-㊹）
            var called = FlyCallPath(play);
            if (!ReferenceEquals(called, play)) { play = called; _fieldPlay = play; BuildFieldCatchPlan(play); }
            // 長く持つ内野手の立ち止まりを埋める（捕球の収録を流し切る＋余れば横歩き）。どの収録で捕るかを
            // 予定表から引くので捕球予定の後。横歩きを足したらプレーが変わる＝捕球予定を組み直す
            if (DuelTuning.HandleBobbleEnabled && DuelTuning.StepBeforeThrowEnabled && _bobble.Kind != HandleBobbleKind.Fumble)
            {
                var stepped = ApplyStepBeforeThrow(play);
                if (!ReferenceEquals(stepped, play))
                {
                    play = stepped;
                    _fieldPlay = play;
                    BuildFieldCatchPlan(play);
                }
            }
            PlanCaromWatch(play);              // ⚠ 捕球の後（捕る野手と時刻を捕球の予定表から引く）
            BuildFieldThrowPlan(play);         // ⚠ 捕球の後（投げ始めの下限に「その野手の捕球時刻」を使う）
            BuildFieldTagPlan(play);           // ⚠ 捕球の後（タッチする野手を捕球の予定表から引く。issue #489）
            EndFoulGesture(); BuildBaseCallPlan(play);           // 塁審のアウト／セーフの演技（issue #1595）
            BuildInfieldFlyCall(play);         // インフィールドフライの宣告（issue #3531）
            PlanSlideStop(play);               // ⚠ 捕球・送球の後（予定表から引く）。内野手の逆シングルのスライディング捕球（design-18 §4.5-㊵）
            PlanGloveReach();                  // ⚠ 滑り込みの後。届かない内野手が、走りながらグラブを出す
            PlanHomeTag();                     // ⚠ タッチ・送球の予定の後（本塁のタッチは、捕る所から捕手の芝居をまとめて決める・issue #3555）
            PlanHomeRunStandHit(play);         // 本塁打の球が外野スタンドに当たる点（issue #704）
            _hrWatchPoint = HomeRunWatchPoint(play);   // 外野手が見送る先（issue #921）
            _hrDeadT = HomeRunDeadTime(play);          // ⚠ PlanHomeRunStandHit の後（当たった時刻を使う。issue #978）

            // 立ち位置の不連続を控える。engine の言う定位置と実際の立ち位置の差を
            // **プレーの頭で1回だけ**採り、0.3秒かけて 0 へ落とす（投手1.347m・捕手1.200m）。
            // 対象は対決ステージに居る投手・捕手だけ。他の野手は対決ビューに映っておらず、守備ビューへ
            // 切り替わる瞬間に engine の位置（陣形込み）へ最初から置く＝0 にする（陣形で最大約10m
            // 動く差を0.3秒で滑らせない。issue #1936）
            _loco.Clear();
            ResetPoseBlend();   // 前のプレーの姿勢とはつながない
            _fenceInset.Clear();
            _locoMaxPosErr = _locoMaxYawStep = _locoMaxSpeed = _locoMaxShift = 0f;
            _locoMoveFrames = _locoClampFrames = 0;
            _locoSlipMax = 0f; _locoSlipMin = float.MaxValue;
            for (int i = 0; i < _facingFrames.Length; i++) _facingFrames[i] = 0;
            _startFired = _startFrames = 0;
            _startSlipMax = 0f; _startSlipMin = float.MaxValue;
            BuildFieldStartPlan(play, t0);     // 発進の予定表（issue wire-defender-locomotion-motions）
            foreach (var pos in AllFieldPositions)
            {
                var a = FielderActor(pos);
                if (a == null || a.Go == null) continue;
                var want = PlaybackEvaluator.FielderAt(play, pos, t0);
                var lp = StagePos(a);
                var motion = new FielderMotion
                {
                    Ladder = -1,
                    CatchEvent = -1,
                    StartClip = -1,
                    Entry = pos == FieldPosition.Pitcher || pos == FieldPosition.Catcher
                        ? new Vector2(lp.x - (float)want.Pos.X, lp.z - (float)want.Pos.Y)
                        : Vector2.zero,
                };
                PlanEntry(play, pos, t0, ref motion);
                // 対決ビューから続く送球（盗塁の送球）は、的へ向く「前」のコマを
                // 一枚も見せていない＝カットの初手がそのまま送球の全て（issue #511）。
                // 未初期化の 0° を渡すと FireDueThrows が的とのズレ全部を回頭レートへ乗せる上、
                // 間に合わないぶんはこの最初のコマにそのまま出る（実測: 投手の送球で腰が的から68°
                // ずれて残り87°/最大1046°/sの回頭要求＝1コマ目は絵で見える形で外れる）。
                // ここで的へ直接種付けする＝前の姿を見せていないので「瞬間移動」にはならない。
                if (TryDueThrowYaw(pos, t0, out var dueYaw))
                {
                    motion.Yaw = dueYaw;
                    motion.Started = true;
                }
                _loco[pos] = motion;
            }

            // 打者は走者としてやり直す。打席の較正（バット・左打者のミラー親）を引きずったまま
            // 走らせるより、右利き前提の走者プールへバトンタッチするほうが安全（設計の既定路線）
            if (_batter?.Go != null) _batter.Go.SetActive(false);
            LayBatOnGround(play);
            PlanStealCamera(play);
            PlanBackstop(play);            // バックネットに当たるファウル（issue #3675）
            SetRunnerCastForPlay(play);
            _runnerMaxPosErr = _runnerMaxSpeed = 0f;
            _runnerHeadMin = float.MaxValue;
            _runnerSlipMax = 0f; _runnerSlipMin = float.MaxValue;
            _runnerTrace.Clear();

            _fieldInfieldFixed = DuelTuning.FieldInfieldFixedFrame && IsInfieldGrounder(play);
            _fieldInfieldFollow = !DuelTuning.FieldInfieldFixedFrame && DuelTuning.InfieldFollowFrameH.HasValue && IsInfieldGrounder(play);
            _fieldInfieldHasOut = false;
            if (_fieldInfieldFixed)
            {
                // 最後の送球（併殺なら一塁への2本目）の終点へ寄せる。送球が無いプレーは固定枠のまま。
                EndpointBallSegment lastThrow = null;
                foreach (var seg in play.Ball)
                    if (seg is EndpointBallSegment { Kind: BallSegmentKind.Throw } eb) lastThrow = eb;
                if (lastThrow != null)
                {
                    var end = lastThrow.At(lastThrow.T1 - lastThrow.T0);
                    _fieldInfieldHasOut = true;
                    _fieldInfieldOutT0 = (float)lastThrow.T0;
                    _fieldInfieldOutT1 = (float)lastThrow.T1 + InfieldOutSettleSeconds;
                    _fieldInfieldOutAim = new Vector3((float)end.X, FieldAimYMin, (float)end.Y);
                }
            }
            PlanErrorMark(play);               // びっくりマーク（issue #439 ②）
            BuildFieldCameraPlan(play, t0);    // ⚠ 見せ始める時刻から組む（頭が全景になるのを防ぐ）
            BuildFieldStationPlan(play, t0);   // ⚠ プランを組んだ後（据え位置の判定が視野プランを引く）
            // 全景へ戻し始める時刻は engine のプラン（BuildFieldCameraPlan＝CameraPlanBuilder.Build）と
            // 同じ CameraPlanBuilder.WideStartTime を単一ソースにする（issue #406②/#441。片方だけ
            // 変えるとプランと実カットがずれる）。死んだ球に走者レッグだけが残るプレー（本塁打の一周）
            // では着弾＋余韻へ前倒しされる＝カットも同じ瞬間に跳ぶので、プランの「全景への移動走行」
            // （3Dでは用のないところを見ている travel）は実カットに乗らない。
            var wideStart = CameraPlanBuilder.WideStartTime(play);
            // 全景へ戻さない設定（issue field-view-cut-back-sooner ④）ではカットそのものを打たない。
            // プランも全景へ戻らない（ReturnsToWide:false）ので、ここで切ると**戻り先ではない枠**へ跳ぶ。
            _fieldCamCutT = DuelTuning.FieldReturnsToWide && double.IsFinite(wideStart)
                ? (float)wideStart
                : float.PositiveInfinity;
            // 全景カットをびっくりマークの窓の中で切らない（2026-08-05 監督報告「カメラが見づらい・
            // 切り替えが早い」。実測: エラーの1秒後＝窓のど真ん中で回転298°/s・画角2273°/sのカットが
            // 直撃していた）。窓の終わり＝マーク消灯と同時に切る（据え→カットの2拍子に整える）
            if (_errorMarkRole.HasValue && !float.IsPositiveInfinity(_errorMarkAt) && !_errorOnRelease
                && _fieldCamCutT > _errorMarkAt - ErrorMarkCamBlendSeconds
                && _fieldCamCutT < _errorMarkAt + ErrorMarkSeconds)
            {
                _fieldCamCutT = _errorMarkAt + ErrorMarkSeconds;
            }
            // プランの終端はレート制限の収束余白（WideSettleBufferSeconds）ぶん後ろにあり、
            // そこを引けば「戻り切った全景」がそのまま出る＝Unity側で全景の値を持ち直さない
            _fieldPlanEndT = _fieldPlan != null && _fieldPlan.Count > 0
                ? (float)_fieldPlan[_fieldPlan.Count - 1].T : 0f;

            // 前のプレーの枠を引きずらない＝プレーの頭は速度上限を経由せず目標へ直接合わせる
            // （速度上限が効くのは次フレーム以降の段差だけ。issue #399②-2）。
            // 水平・ズームの表示値も未初期化へ戻す（ApplyFieldCamera が最初のフレームで一気に合わせる）
            _fieldFrameHShown = -1f;
            if (_fieldPlan != null && _fieldPlan.Count > 0)
            {
                ComputeFieldFrame(FieldCamTime(t0), out var aim0, out _);
                _fieldAimY = aim0.y;
            }
            else _fieldAimY = FieldAimYMin;

            _fieldT = t0;
            SetFieldTime(t0);
        }

        /// <summary>
        /// 打球プレーの再生をやめ、対決ビューの構図へ戻す。
        /// ⚠ 走っていないときに呼んでも何もしない＝**投手・捕手を古い控えで上書きしない**
        /// （二度呼ぶと前のプレーの途中姿勢へ巻き戻る）。
        /// </summary>
        public void EndFieldPlay()
        {
            // サヨナラの場面（issue #1176）は場面が流れているときだけ、場面ごと畳む（場面は守備ビューの役者を握っている。
            // EndWalkoffScene が中で再生も畳む）。予約しただけなら予約を消して、そのまま通常の後始末へ進む（#3027）
            if (_woActive) { EndWalkoffScene(); return; }
            if (_woArmed) EndWalkoffScene();
            if (_fieldPlay == null) return;
            _fieldPlay = null;
            _fieldPlan = null; EndStealCamera(); EndBackstop(); EndFoulGesture();
            EndRunningThrowOverlay(); _rf = default;
            if (_rt.Active && FielderActor(_rt.Who) is { } rtDone) rtDone.LoopCarry = false;
            if (_step.Active && FielderActor(_step.Who) is { } stepped) stepped.LoopCarry = false;
            _step = default; _reach = default; _rt = RunningThrowPath.Plan.None; _sl = null; EndHomePlay();
            _stepThrow = default;
            _stepThrowWritten = _stepArmWritten = false;
            _bareGaitCycles = -1f;
            _rtCatchHipsY = -1f;
            _bobble = HandleBobble.NoneValue;
            _sideStep = (FieldPosition.Pitcher, -1f, -1f);
            _holdFollow = (FieldPosition.Pitcher, 0f, -1f, -1f);
            _hrHit = false;
            _hrFence = false;
            _hrStyle = KokoSim.Engine.Match.Timeline.HomeRunStyle.Standard;
            _hrWatchPoint = null;
            _hrDeadT = float.PositiveInfinity;
            _fieldStationCuts.Clear();
            _loco.Clear();
            ResetPoseBlend();   // 前のプレーの姿勢とはつながない
            _fenceInset.Clear();
            _catchEvents.Clear();
            _throwEvents.Clear();
            _runnerMotion.Clear();
            ResetBaseCrew();
            // びっくりマーク（issue #439 ②）はプレー打ち切りでも必ず消す（器は使い回す）
            if (_errorMark != null) _errorMark.SetActive(false);
            _errorMarkRole = null;
            _errorMarkAt = float.PositiveInfinity;
            foreach (var a in _runnerCast)
            {
                if (a?.Go == null) continue;
                ResetRunnerActor(a);
                a.Go.SetActive(false);
                a.Enabled = false;
            }
            if (_batter?.Go != null)
            {
                _batter.Go.SetActive(true);
                // 隠していた間に骨が待機の姿勢から外れる。AlignBat だけだと、次に姿勢が進むまで（最大1コマ）
                // 補正の無い姿勢が映る＝骨を収録の姿勢で書き直してから補正を当て直す（issue #3633・#3008 と同型）
                if (!_standingPreview && _batter.Animator != null && _batter.IdleClip != null && _batter.Clip == _batter.IdleClip)
                {
                    SetActorClip(_batter, _batter.IdleClip, _batter.Time, _batter.IdleEndAt);
                    RebaseActorXZ(_batter);   // 頭出しは構えの収録の横ずれ（数ミリ）まで足す。ふだんは毎コマ戻している（#291・issue #3653）
                    _batter.Speed = 1f;
                    FixBatterPose();
                    AlignBat();
                    PoseBatterStance(true);
                    ApplyBatGrip(true);   // 順序は Tick・ResetBatterToStance と同じ（ここで AlignBat を足さない）
                }
                else AlignBat();   // 地面に置いたバットを手へ戻す
            }
            // 走行クリップのまま伏せると、次の打席の頭で走っている投手が出る
            Restore(_pitcher, _pitcherSnap);
            Restore(_catcher, _catcherSnap);
            foreach (var kv in _fieldCast)
            {
                var idle = IdleClipFor(kv.Key);
                if (idle == null || kv.Value == null) continue;
                SetActorClip(kv.Value, idle, 0f, 0f);
                kv.Value.IdleClip = idle;
                kv.Value.Speed = 1f;
            }
            PlaceFieldCastAtDefault();
            ApplyFielderHandedness();   // プレー中に守備交代があれば、ここで当て直す（issue #795）
            ApplyDefenseBuilds();
            SetFieldCastVisible(false);
            HideBall();
            ClearPreviewFrame();
            ApplyCalibration(_cal);   // ⚠ 画角だけでなくカメラの位置・向きも戻す（ClearPreviewFrame は画角のみ）
        }

        private static DuelActorSnapshot Snapshot(Actor a)
        {
            if (a == null || a.Go == null) return default;
            return new DuelActorSnapshot
            {
                Valid = true,
                Clip = a.Clip, IdleClip = a.IdleClip, Time = a.Time, Speed = a.Speed,
                EndAt = a.EndAt, DefaultEndAt = a.DefaultEndAt, IdleEndAt = a.IdleEndAt,
                GroundY = a.GroundY, HoldAtEnd = a.HoldAtEnd, Holding = a.Holding,
                HoldSeconds = a.HoldSeconds, HoldRemaining = a.HoldRemaining,
                // ⚠ transform ではなく基準を控える（上の項。フォロースルーの途中の姿勢を
                // 「立ち位置」として焼くと投手の向きが恒久的に狂う）
                BasePos = a.BasePos, BaseRot = a.BaseRot,
                RootMotion = RootMotionOf(a),
            };
        }

        private bool IsPassedBallClipPlaying()
        {
            if (_catcher == null || _passedBallClips == null) return false;
            for (int i = 0; i < _passedBallClips.Length; i++)
                if (_passedBallClips[i] != null && _catcher.Clip == _passedBallClips[i]) return true;
            return false;
        }

        /// <summary>
        /// <see cref="Snapshot"/> の亜種＝いま再生中のクリップではなく、その役者のアイドル姿勢を
        /// 「対決ビューへ戻る先」として控える（対決ビュー据え置きの送球が発火した投げ手専用。上の項）。
        /// </summary>
        private static DuelActorSnapshot IdleSnapshot(Actor a)
        {
            if (a == null || a.Go == null) return default;
            return new DuelActorSnapshot
            {
                Valid = true,
                Clip = a.IdleClip, IdleClip = a.IdleClip, Time = 0f, Speed = 1f,
                EndAt = a.IdleEndAt, DefaultEndAt = a.DefaultEndAt, IdleEndAt = a.IdleEndAt,
                GroundY = a.GroundY, HoldAtEnd = false, Holding = false,
                BasePos = a.BasePos, BaseRot = a.BaseRot,
                RootMotion = RootMotionOf(a),
            };
        }

        private void Restore(Actor a, DuelActorSnapshot s)
        {
            if (a == null || a.Go == null || !s.Valid) return;
            a.Go.transform.localPosition = s.BasePos;
            a.Go.transform.localRotation = s.BaseRot;
            a.BasePos = s.BasePos;
            a.BaseRot = s.BaseRot;
            a.GroundY = s.GroundY;
            a.IdleClip = s.IdleClip;
            a.IdleEndAt = s.IdleEndAt;
            a.DefaultEndAt = s.DefaultEndAt;
            if (s.Clip != null) SetActorClip(a, s.Clip, s.Time, s.EndAt);
            a.Speed = s.Speed;          // ⚠ SetActorClip の後（差し替えで戻らない）
            a.HoldAtEnd = s.HoldAtEnd;
            a.Holding = s.Holding;
            a.HoldSeconds = s.HoldSeconds;      // ⚠ SetActorClip は据え置きを打ち消す＝その後に戻す
            a.HoldRemaining = s.HoldRemaining;
            SetRootMotion(a, s.RootMotion);     // ⚠ SetActorClip（CancelFade）の後＝フェードの控えで上書きされない
            GroundFix(a);
        }

        /// <summary>
        /// 時刻 t のフレームを作る。**ボール・カメラはフルレート**（ポーズだけが12fps量子化＝design-18 §4.5-②）。
        /// 位置は engine の評価値を写すだけで、Unity 側で軌道を積分し直さない（不変条件#1）。
        /// </summary>
        public void SetFieldTime(float t)
        {
            if (_fieldPlay == null) return;
            float dt = t - _fieldT;
            _fieldT = t;
            UndoStepTakeBall(); UndoReachFeet();
            UndoPivotSnapArms(); UndoPivotFeet(); UndoLookBack();
            UndoPoseBlend(); UndoGloveReach(); UndoSlideStop();   // 前のコマで足したつなぎを外す（下の処理は、つなぎの無い元の姿勢だけを見る）
            UndoStepThrowPose();
            // サヨナラの場面（issue #1176）: 集まり始める時刻に達したら場面へ。以降は場面の時計で進む（Tick）
            if (_woArmed && !_woActive && t >= _woTGather) BeginArmedWalkoff(t);
            if (_woActive) return;

            // 捕球・送球の予定は**位置を置く前**に発火させる（クリップ差し替えは頭出しで位置を動かすため）。
            // 送球を後に置くのは、同じ野手が「捕る→投げる」と続くとき投げるほうが後勝ちであるべきだから
            FireDueCatches(t);
            FireDueThrows(t);
            StepRunningThrowOverlay(t);   // 走りながら投げる上半身（issue #3288）
            // タッチは最後（同じ野手が「捕る→タッチする」と続くとき、タッチが後勝ちであるべき。
            // 送球より後なのも同じ理由＝タッチする野手はもう投げない。issue #489）
            FireDueTags(t);
            // 発進は最後（捕る・投げる・タッチが同じ野手に入っていたらそちらが勝つ）
            FireDueStarts(t);
            FireDueBaseCalls(t);
            FieldFoulGesture(t);

            // 守備9人（投手・捕手を含む）。位置は engine の真値、足と向きは Unity が合わせる
            foreach (var pos in AllFieldPositions)
                StepFielderMotion(pos, FielderActor(pos), t, dt);

            // 走者（そのプレーに出る人数だけ）
            for (int i = 0; i < _runnerMotion.Count; i++) StepRunnerMotion(i, t, dt);

            // 一塁手の受け: 体を回す・姿勢が進むぶんの足のずれを、体の側で打ち消す（グラブの寄せより前＝体の位置が決まってから手を球へ）
            HoldStretchFoot();
            // グラブを球へ寄せるのは**ポーズが進んだ回だけ**。毎フレーム当てると、同じポーズに
            // 二度当たって寄りすぎる（重み<1 は今の手の位置からの補間だから。design-18 §4.5-③）
            if (_poseGen != _fieldPoseGen)
            {
                _fieldPoseGen = _poseGen;
                FixFielderCatchPose(t);
                PoseRelayCatch(t);       // 中継の内野手: 顔で球を追い、捕ったら投げる先を見る（issue #3642）
                PoseHomeTag(t);          // 三塁側で捕った捕手: 目の前の走者の足へグラブを下ろす（issue #3555）
                PoseRunningThrow(t);     // 低い姿勢のまま、胸を閉じて一塁へ開く（issue #3288）
                MeasureThrowFacing(t);   // 描かれている体の向きの実測（issue #505 ②）
            }
            else PoseRunningThrow(t);    // 収録の切り替えで骨が書き直されたコマにも当てる
            PoseSlideStop(t);    // 逆シングルのスライディング捕球
            PoseRunningFly(t);   // 走りながら捕る外野手: 体・グラブ・顔
            PoseStepOnBag(t);    // 走り抜けながらすくい、塁を踏む
            PoseGloveReach(t);   // 届かない内野手が、走りながらグラブを出す
            PoseStepThrow(t);    // 二塁を踏みながら投げる遊撃手（軸足をベースに固定する）
            PoseCatcherQuick(t); // 捕手の素早い送球（腕・足・腰）
            PoseFlyCall(t);      // 落下点に入って、両手を広げて声をかける
            PoseFlyMixup(t);     // お見合い: 手前で止まって顔を見合わせる
            PoseInfieldFlyCall(t);   // 塁審がインフィールドフライを宣告する
            ApplyPoseBlend(t);   // 収録の切り替わりをつなぐ。フェンスの離しと球はこの後＝描かれている体で見る
            FixReachFeet(t);     // 走りながらグラブを出す内野手: 潜った足を地面の上へ
            PoseLookBack(t);     // 真後ろのファウルで振り向く捕手の、足の踏み替えと顔
            PosePivotFeet(t);    // 併殺で二塁に入った野手: ベースの足と、踏み出す足
            PosePivotSnapArms(t);   // 併殺で二塁に入った野手: 持ち替えてすぐトップを作る腕
            StepTakeBall(t);     // 二塁を踏みながら投げる野手が、グラブから球をつかむ手
            // フェンス際の離しは、体の動きが全部済んだ後にもう一度見る。Tick の側はポーズが進むコマ（1/12秒）だけなので、
            // その後の収録の切り替え・位置の置き直し・グラブの寄せで、頭や足が最大17cmフェンスへ入っていた
            KeepOutfieldersInsideFence();

            // ボール
            var ball = PlaybackEvaluator.BallAt(_fieldPlay, t);
            // スタンドに当たった本塁打は、engine の打球区間が終わった後も止まった位置に球を残す（issue #704）
            var onStand = StandHitBallPoint(t);
            if (_ball != null)
            {
                if (ball.HasValue || onStand.HasValue)
                {
                    var p = onStand ?? FieldBallPoint(new Vector3((float)ball.Value.X, (float)ball.Value.H, (float)ball.Value.Y), t);
                    _ball.transform.SetParent(_root.transform, false);
                    _ball.transform.localPosition = p;
                    _ball.SetActive(true);
                    // 守備ビューの残像はここで一本化する（issue #398 ①）。対決ビュー側の打球ステッパ
                    // （UpdateBattedBall）は _fieldPlay が立つと呼ばれなくなるので、二重に積む心配はない。
                    // ⚠ 送球は種別で外す（issue #505 ①）。外すときも**時計だけは進める**＝
                    //    進めないと打球の尾が刈られず、送球のあいだ宙に浮いたまま残る
                    bool onThrow = IsThrowAt(t);
                    // もたつきのお手玉は弾いた後に残像を出さない（こぼれた球・拾い上げは打球ではない）
                    bool bobbled = _bobble.Kind == HandleBobbleKind.Fumble && t >= _bobble.CatchT || t >= _outfieldFumbleAt;
                    // 積むのは打球の間だけ（IsBattedBallAt）。野手が触った後は持っている球・送球・捕球のどれにも出さない
                    if (!bobbled && (IsBattedBallAt(t) || (DuelTuning.FieldTrailOnThrow && onThrow))) PushTrailPoint(p, t, DuelTuning.FieldBattedTrailSeconds);
                    else if (_trail.Count > 0) TrimTrail(t, DuelTuning.FieldBattedTrailSeconds);
                    // 受け入れ実測（issue #505 ①）: 送球中に線が**描かれた**コマ数。
                    // ⚠ 0 にはならないのが正しい。積むのを止めても、直前まで積んだ打球の尾が
                    //    FieldBattedTrailSeconds かけて消えるため＝健全な値は「送球1本あたり
                    //    描画レート×FieldBattedTrailSeconds」（当時の 0.35s で F3 の 12fps 送りが4コマ／実試合の
                    //    30fps 送りが10コマ。2026-08-06 実測で両方とも一致）。これを大きく超えたら送球そのものに
                    //    線が積まれている（IsThrowAt の取りこぼし）
                    if (onThrow && _trail.Count >= 2) _trailOnThrowFrames++;
                    // 手・グラブに収まっている球には影を落とさない（issue #1081）。本塁打のスタンドの球は
                    // onStand で FieldBallPoint を通らない＝前のコマの値が残らないよう、ここで改めて見る
                    if (onStand != null) _ballHeldNow = false;
                    if (_ballHeldNow) { if (_ballShadow != null) _ballShadow.SetActive(false); }
                    else UpdateBallShadow(p.x, p.z);
                }
                else
                {
                    _ball.SetActive(false);
                    if (_ballShadow != null) _ballShadow.SetActive(false);
                    // 球が消えた（捕球・失投等）後も尾は自然に消えるよう時計だけ進める。進めないと
                    // 尾の最後の点が刈られず、次にこの残像枠を使うプレーまで宙に浮いたまま残る
                    if (_trail.Count > 0) TrimTrail(t, DuelTuning.FieldBattedTrailSeconds);
                }
            }

            SideCatchDiagSample(t, dt);   // 撮影用（issue #2243）: 横へ動きながら捕るゴロの滑り・吸い込み
            ApplyFieldCamera(t, dt);
            ApplyHomePlayCamera(t);
            ApplyStealCamera(t);
            ApplyBackstopView(t);
            // 撮影専用（issue #859 の確認）: 守備ビューのカメラを固定する。null の間は何もしない
            if (FieldCameraOverrideForCapture is { } co) FramePreview(co.Pos, co.Look, co.FrameH);
            // びっくりマーク（issue #439 ②）はカメラを動かした後＝このフレームの視点へ正対させる
            UpdateErrorMark(t);
            if (_ball != null && _ball.activeSelf) ApplyBallReadability(dt);
        }

        // ── エラーのびっくりマーク（issue #439 ②）──
        // エラーした野手の頭上に「！」を出す。文字グリフに頼らず棒＋点の2箱で組む
        // （のっぺらぼう抽象方針 design-08 と同じ流儀）。表示はプレー時刻の純関数
        // （[エラー確定, +1.5s] の窓）で、位置・正対はフルレート追従＝ポーズ量子化の対象にしない
        // （ボール・カメラと同じ側。design-18 §4.5-②）。
        private GameObject _errorMark;
        private Material[] _errorMarkMats;
        private FieldPosition? _errorMarkRole;
        private float _errorMarkAt = float.PositiveInfinity;
        /// <summary>内野手の悪送球（「！」は球を離した瞬間・カメラは球を追ったまま。issue #3582）。</summary>
        private bool _errorOnRelease;
        private const float ErrorMarkSeconds = 1.5f;
        /// <summary>撮影レシピの probes 用: エラーの「！」を付ける役と時刻（issue #1247 項目2）。</summary>
        public string ErrorMarkForCapture => _errorMarkRole == null ? "なし" : _errorMarkRole + " @" + _errorMarkAt.ToString("0.00");
        /// <summary>検査用: 「！」の画面上の高さ[px]。出ていなければ 0。</summary>
        public float ErrorMarkScreenPxForTest => _errorMark == null || !_errorMark.activeSelf || _camera == null ? 0f
            : ((Vector2)(_camera.WorldToScreenPoint(_errorMark.transform.position + _camera.transform.up * (ErrorMarkHeightM * _errorMark.transform.localScale.y))
                         - _camera.WorldToScreenPoint(_errorMark.transform.position))).magnitude;

        /// <summary>撮影レシピの probes 用: 「！」と球が画面のどこにあるか（0〜1の外＝画面の外。issue #3582）。</summary>
        public string ErrorMarkViewForCapture()
        {
            string At(Vector3 w)
            {
                var v = _camera.WorldToViewportPoint(w);
                bool inside = v.z > 0f && v.x > 0f && v.x < 1f && v.y > 0f && v.y < 1f;
                return v.x.ToString("0.00") + "," + v.y.ToString("0.00") + (inside ? " 中" : " 外");
            }
            if (_camera == null) return "なし";
            return "！=" + (_errorMark != null && _errorMark.activeSelf ? At(_errorMark.transform.position) : "なし")
                 + " 球=" + (_ball != null && _ball.activeSelf ? At(_ball.transform.position) : "なし");
        }
        private const float ErrorMarkAboveHeadM = 0.35f;
        /// <summary>マークの見た目の全高[m]（可読性スケールの基準。棒0.75+点=原点〜0.75）。</summary>
        private const float ErrorMarkHeightM = 0.75f;
        /// <summary>画面上で保証するマークの高さ[px]（球の BallMinScreenPx と同じ考え方の下限）。</summary>
        private const float ErrorMarkMinScreenPx = 28f;
        /// <summary>同・内野手の悪送球。カメラが球を追って約0.5秒で画面から出るので、2倍にして目に入るようにする（オーナー決定 2026-12-31「B」・issue #3582）。</summary>
        private const float WildThrowMarkMinScreenPx = 56f;
        /// <summary>見かけ倍率の上限（全景で巨大な棒にならないための歯止め）。</summary>
        private const float ErrorMarkMaxScaleGain = 6f;

        /// <summary>
        /// 時刻 t に球が内野手のグラブの下を抜けたトンネルか（issue #2285）。engine は送球でない区間の終端に
        /// 「捕り損ねる野手」（MissedBy）を載せてトンネルを表す（区間は捕球点＝抜かれる瞬間で切れている）。
        /// </summary>
        private static bool IsTunnelAt(PlaybackPlay play, float t)
        {
            if (play?.Ball == null) return false;
            foreach (var seg in play.Ball)
            {
                if (!seg.MissedBy.HasValue) continue;
                bool isThrow = seg is EndpointBallSegment eb ? eb.Kind == BallSegmentKind.Throw : seg is ThrowSegment;
                if (isThrow) continue;
                if (Mathf.Abs((float)(seg.T0 + seg.MissAfter) - t) < 0.05f) return true;
            }
            return false;
        }

        /// <summary>このプレーのエラー確定時刻と「エラーした野手」を控える（BeginFieldPlay から）。</summary>
        private void PlanErrorMark(PlaybackPlay play)
        {
            _errorMarkRole = null;
            _errorMarkAt = float.PositiveInfinity;
            if (play?.Judgements == null) return;
            foreach (var j in play.Judgements)
                if (j.Kind == JudgementKind.Error) _errorMarkAt = (float)j.T;
            if (float.IsPositiveInfinity(_errorMarkAt) || play.Ball == null) return;
            // 「誰がエラーしたか」は TimelineBuilder が球側に載せる（特定は engine の ErrorFielderFromBall）
            _errorMarkRole = PlaybackEvaluator.ErrorFielderFromBall(play, _errorMarkAt);
            if (_errorMarkRole == null)
            {
                // 落球（フライをこぼす）は球列が Flight のまま errT ちょうどで終わり、弾きロールも
                // 悪送球も持たない＝上の球側ヒューリスティックでは誰も特定できず、マーク自体が
                // 一度も出ていなかった（2026-08-05 監督報告の実体。レフトのエラーで markAt=∞ を実測）。
                // 球側に手掛かりが無いときは、エラー確定時刻に**球へ最も近い野手**を採る。落球も弾きも
                // エラーした本人は定義上球のそばに居る。6m 超しか居なければ「特定できない」＝出さない（安全側）
                var ball = PlaybackEvaluator.BallAt(play, _errorMarkAt);
                if (ball.HasValue)
                {
                    float best = 6f * 6f;
                    foreach (var pos in AllFieldPositions)
                    {
                        var f = PlaybackEvaluator.FielderAt(play, pos, _errorMarkAt);
                        float dx = (float)(f.Pos.X - ball.Value.X);
                        float dz = (float)(f.Pos.Y - ball.Value.Y);
                        float d2 = dx * dx + dz * dz;
                        if (d2 < best) { best = d2; _errorMarkRole = pos; }
                    }
                }
            }
            if (_errorMarkRole == null) _errorMarkAt = float.PositiveInfinity;

            // 表示はワンテンポ遅らせる（2026-08-05 監督指示。engine の演出定数が単一ソース）。テロップは
            // これより後の「打者が一塁でセーフになった瞬間」に出る（issue #806）＝「！」→「エラー」の順。
            // ⚠ ここより上の「誰がエラーしたか」の特定は**物理時刻**で行う（弾きロールの T0 は物理時刻）＝
            // 遅らせるのは特定が終わった後。以降の据え枠・カメラ窓・カット遅延はみな遅延後の時刻に乗る
            // トンネル（issue #2285）は遅らせない＝球がグラブの下を抜けた瞬間に「！」を出す（オーナー指示 2026-12-12）。
            // 抜かれた野手は構えたまま振り返るだけなので、遅らせると「抜けた後しばらくして出る」絵になる
            // 悪送球（内野手・外野手とも）は、球を離した瞬間に出し、カメラは球を追い続ける（issue #3582・オーナー決定 2026-12-31。それまでは球が塁を抜けた
            // 0.5秒後に投げた野手へ切り替えて出していて、球がどうなったか分からなかった・#2592）
            _errorOnRelease = false;
            if (!float.IsPositiveInfinity(_errorMarkAt))
            {
                if (PlaybackEvaluator.WildThrowReleaseTime(play, _errorMarkAt) is { } release)
                {
                    _errorMarkAt = (float)release;
                    _errorOnRelease = true;
                }
                else if (!IsTunnelAt(play, _errorMarkAt)) _errorMarkAt += (float)PlaybackEvaluator.ErrorMarkDelaySeconds;
            }

            // マーク窓の据え枠を前計算する（ComputeFieldFrame が窓の間これに据える）。
            // 収めるのは①エラーした野手 ②エラー時刻の球 ③窓終端の球（転がり先。球が先に消える
            // プレーでは手前の時刻へ落ちる）。枠は動かさない＝球は枠の中で転がる
            _errorCamFrameH = 0f;
            if (_errorMarkRole != null && !_errorOnRelease)
            {
                var pts = new System.Collections.Generic.List<Vector2>(3);
                var fp = PlaybackEvaluator.FielderAt(play, _errorMarkRole.Value, _errorMarkAt);
                pts.Add(new Vector2((float)fp.Pos.X, (float)fp.Pos.Y));
                foreach (var dt in new[] { 0f, ErrorMarkSeconds, ErrorMarkSeconds * 0.5f })
                {
                    var b = PlaybackEvaluator.BallAt(play, _errorMarkAt + dt);
                    if (b.HasValue) pts.Add(new Vector2((float)b.Value.X, (float)b.Value.Y));
                }
                var min = pts[0]; var max = pts[0];
                foreach (var p in pts) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
                var c = (min + max) * 0.5f;
                _errorCamAim = new Vector3(c.x, FieldAimYMin, c.y);
                // 対角で収める＝縦横どちらへ散っても入る。縦寸へは最悪アスペクト(4:3)換算（安全側）
                _errorCamFrameH = Mathf.Max(12f,
                    (Vector2.Distance(min, max) + DuelTuning.FieldMarginM * 2f) / 1.33f);
            }
        }

        private void UpdateErrorMark(float t)
        {
            var on = _errorMarkRole.HasValue && t >= _errorMarkAt && t <= _errorMarkAt + ErrorMarkSeconds;
            if (!on)
            {
                if (_errorMark != null && _errorMark.activeSelf) _errorMark.SetActive(false);
                return;
            }
            var a = FielderActor(_errorMarkRole.Value);
            if (a?.Go == null) return;
            EnsureErrorMark(a.Go.layer);
            var head = a.Animator != null ? a.Animator.GetBoneTransform(HumanBodyBones.Head) : null;
            var basePos = head != null ? head.position : a.Go.transform.position + Vector3.up * 1.7f;
            _errorMark.transform.position = basePos + Vector3.up * ErrorMarkAboveHeadM;
            if (_camera != null)
            {
                var fwd = _errorMark.transform.position - _camera.transform.position;
                if (fwd.sqrMagnitude > 1e-6f) _errorMark.transform.rotation = Quaternion.LookRotation(fwd);

                // 引きの構図でも読めるよう最低画面高を保証（球の可読性補正 ApplyBallReadability と同じ流儀
                // ＝位置は真値のまま・見かけの大きさだけ）。マークは原点から上側だけへ伸びる構成なので、
                // 拡大しても頭へ食い込まない
                var sa = _camera.WorldToScreenPoint(_errorMark.transform.position);
                var sb = _camera.WorldToScreenPoint(_errorMark.transform.position + _camera.transform.up * ErrorMarkHeightM);
                var scale = 1f;
                if (sa.z > 0f)
                {
                    var px = Mathf.Abs(sb.y - sa.y);
                    if (px > 0.001f) scale = Mathf.Min(Mathf.Max(1f, (_errorOnRelease ? WildThrowMarkMinScreenPx : ErrorMarkMinScreenPx) / px), ErrorMarkMaxScaleGain);
                }
                _errorMark.transform.localScale = Vector3.one * scale;
            }
            if (!_errorMark.activeSelf)
            {
                // 全明度は**点灯のたびに**張り直す。ApplyCalibration が _materials 全部へ cal.Ambient を
                // 流し込み直すので、作成時に一度張るだけでは次の較正適用（打席替わり等）で沼色へ戻る
                // （2026-08-05 実測: 同一rigの2プレー目＝悪送球側だけ暗いマークで再発）
                if (_errorMarkMats != null)
                    foreach (var m in _errorMarkMats) { if (m != null) m.SetFloat("_Ambient", 1f); }
                _errorMark.SetActive(true);
            }
        }

        private void EnsureErrorMark(int layer)
        {
            if (_errorMark != null) return;
            _errorMark = new GameObject("ErrorMark");
            _errorMark.transform.SetParent(_root.transform, false);
            _errorMark.layer = layer;
            // アンバーは tokens.uss --accent と同値（盤面ビューの色は状態コード＝注目。UI原則の適用範囲例外）。
            // FlatMaterial(_BaseColor)は宣言済みプロパティ＝SetColorのガンマ→リニアは自動で正しい
            // 原点（頭上のアンカー）から**上側だけ**へ伸びる配置＝可読性スケールで拡大しても頭へ食い込まない
            var amber = (Color)new Color32(0xF5, 0xC6, 0x4A, 0xFF);
            var bar = Primitive(PrimitiveType.Cube, "ErrorMarkBar",
                Vector3.zero, new Vector3(0.16f, 0.45f, 0.05f), amber, layer);
            bar.transform.SetParent(_errorMark.transform, false);
            bar.transform.localPosition = new Vector3(0f, 0.525f, 0f);
            var dot = Primitive(PrimitiveType.Cube, "ErrorMarkDot",
                Vector3.zero, new Vector3(0.16f, 0.14f, 0.05f), amber, layer);
            dot.transform.SetParent(_errorMark.transform, false);
            dot.transform.localPosition = new Vector3(0f, 0.15f, 0f);
            // マークは盤面の物体ではなく計器（状態コード）＝照明を受けさせない。既定のLambert陰影だと
            // ビルボード法線とライトの内積次第で (172,138,49) の沼色まで沈み、芝・土に埋もれて
            // 「マークが出ていない」ように見える（2026-08-05 実測。FlatMaterial は呼び出しごとに
            // 独立インスタンスなので、_Ambient=1 にしても他の物は沈まない）。
            // マテリアルは控えて UpdateErrorMark の点灯時にも張り直す（ApplyCalibration が戻すため）
            var rends = _errorMark.GetComponentsInChildren<MeshRenderer>(true);
            _errorMarkMats = new Material[rends.Length];
            for (int i = 0; i < rends.Length; i++)
            {
                _errorMarkMats[i] = rends[i].sharedMaterial;
                _errorMarkMats[i].SetFloat("_Ambient", 1f);
            }
            _errorMark.SetActive(false);
        }

        /// <summary>
        /// 球を捕球点へ寄せた位置（<paramref name="w"/> は 0→1 の重み）。送球は従来どおり捕球点へ補間する。
        /// 空中の球（issue #1336）とゴロ（issue #1768）は engine の軌跡に「捕球の瞬間の残り差」を重みつきで足す＝
        /// 終端の速度が放物線の落下速度・転がる速さのまま残る（捕球点へ補間すると終端速度が0になり、
        /// 球が減速しながら止まった点へ寄って吸い込まれて見えた）。
        /// </summary>
        private static Vector3 BlendBallToCatch(FieldCatchEvent e, Vector3 enginePos, float w)
            => e.AdditiveBlend
                ? enginePos + (e.Point - e.EngineAtCatch) * w
                : Vector3.Lerp(enginePos, e.Point, w);

        /// <summary>
        /// 空中捕球の捕球時刻を、区間の終点から遡らせてよい水平距離の上限[m]（issue #1724）。
        /// 低く強いライナーは、捕る付近ではずっとグラブの高さより下を飛ぶので、遡ると「打った直後の上がり際」まで
        /// 行き着く（実測: 0.23秒・5.9m）。捕球点が engine の野手から届かない所へずれ、体を寄せて捕ってから
        /// 保持の後に元の位置へ平行移動で戻す＝足を動かさずに滑って見えた。急に落ちるフライが遡る分
        /// （数十cm〜1m）は従来どおり許し、それより大きく遡るなら付け替えない（終点で捕る）。
        /// </summary>
        private static double AerialGloveRewindMaxM = 1.0;   // 撮影の見比べ（captures.yaml overrides）で書き換えるので const にしない

        /// <summary>フライ（捕る直前の滞空が収録のグラブの高さより <see cref="FlyAboveGloveM"/> 以上高い）か。低く強いライナーは false。</summary>
        internal static bool IsFlyAboveGlove(PlaybackBallSegment seg, double endLocal, float gloveY)
            => seg.At(System.Math.Max(0.0, endLocal - FlyLookbackSeconds)).H >= gloveY + FlyAboveGloveM;

        private const double FlyLookbackSeconds = 0.5;
        private const float FlyAboveGloveM = 1.0f;

        /// <summary>
        /// 飛球の区間 <paramref name="seg"/> が下りながら高さ <paramref name="gloveY"/>[m] を通る、区間内の時刻[s]。
        /// 通らなければ（弾道が低く最後までグラブより下）、または終点から水平に
        /// <see cref="AerialGloveRewindMaxM"/> を超えて遡るなら <paramref name="endLocal"/> をそのまま返す。
        /// その場合の球は低い（終点の高さ）ので、呼び出し側が捕球の収録を低いものへ選び直し、
        /// グラブが球の高さへ下りて迎える（issue #1858。球を持ち上げない）。
        /// </summary>
        private static double AerialGloveCrossLocalT(PlaybackBallSegment seg, double gloveY, double endLocal)
        {
            const double step = 0.005, maxBack = 0.5;
            var endPos = seg.At(endLocal);
            if (endPos.H >= gloveY) return endLocal;
            double hi = endLocal;
            for (double back = step; back <= maxBack && endLocal - back >= 0.0; back += step)
            {
                double lo = endLocal - back;
                var p = seg.At(lo);
                if (System.Math.Sqrt((p.X - endPos.X) * (p.X - endPos.X) + (p.Y - endPos.Y) * (p.Y - endPos.Y)) > AerialGloveRewindMaxM)
                    return endLocal;
                if (p.H >= gloveY)
                {
                    double hl = p.H, hh = seg.At(hi).H;
                    return hl > hh ? lo + (hi - lo) * (hl - gloveY) / (hl - hh) : lo;
                }
                hi = lo;
            }
            return endLocal;
        }

        /// <summary>
        /// 捕球の直前から保持の終わりまで、球を**捕球点**へ寄せる。
        ///
        /// グラブの狙点と球の描画位置が別々だと、寄せたグラブの横で球が地面へ落ちる
        /// （engine の滞空は端点で高さ0へ戻るため）。**同じ1つの値から出す**のが掟
        /// （design-18 §4.5-⑨ の「投球の終わり・打球の始まり・バットの狙点」と同型）。
        /// 水平は engine の真値のまま＝判定にも帯にも触れない（動かすのは高さと、捕球後の
        /// 保持中だけ**描かれているグラブへの追従**）。
        /// </summary>
        private Vector3 BlendToCatchPoint(Vector3 enginePos, float t, int first = 0)
        {
            for (int i = first; i < _catchEvents.Count; i++)
            {
                var e = _catchEvents[i];
                if (IsBobbleFumble(e) || e.OutfieldFumble || e.Kind == FieldCatchKind.Drop)
                {
                    // 落球（issue #813）はグラブの高さから落ちるので、跳ねて落ちるまでを長めに取る
                    float popS = e.Kind == FieldCatchKind.Drop ? DropPopS : e.OutfieldFumble ? Mathf.Max(1e-3f, e.PopS) : FumblePopS;
                    float popH = e.Kind == FieldCatchKind.Drop ? DropPopHeightM : FumblePopHeightM;
                    // もたつきのお手玉: 球は一度グラブ（捕球点）へ着き、そこから跳ねて地面へ落ちる。
                    // 落ちた後は engine のこぼれ区間（グラブの所から外へ転がる）そのまま
                    if (t >= e.TCatch - CatchBallBlendSeconds && t < e.TCatch)
                    {
                        float ub = Mathf.InverseLerp(e.TCatch - CatchBallBlendSeconds, e.TCatch, t);
                        return BlendBallToCatch(e, enginePos, ub * ub * (3f - 2f * ub));
                    }
                    if (t >= e.TCatch && t < e.TCatch + popS)
                    {
                        float up = (t - e.TCatch) / popS;
                        if (e.OutfieldFumble)
                        {
                            // 落ちる先は拾い直しの寄せまで含めた位置＝遅れが短くても、跳ねの終わりで球がグラブへ飛ばない
                            var land = BlendToCatchPoint(enginePos, t, i + 1);
                            _ballHeldNow = false;
                            float ue = up * up * (3f - 2f * up);
                            return new Vector3(Mathf.Lerp(e.Point.x, land.x, ue),
                                Mathf.Lerp(e.Point.y, land.y, up) + 4f * popH * up * (1f - up), Mathf.Lerp(e.Point.z, land.z, ue));
                        }
                        var flat = Vector3.Lerp(new Vector3(e.Point.x, 0f, e.Point.z), enginePos, up * up * (3f - 2f * up));
                        return flat + new Vector3(0f, e.Point.y * (1f - up) + 4f * popH * up * (1f - up), 0f);
                    }
                    continue;
                }
                if (t > e.HoldUntil) continue;
                if (t >= e.TCatch)   // 捕ってから次の区間まではグラブに追従
                {
                    _ballHeldNow = true;
                    return CatchGloveNow(e, t) + JuggleOffset(e, t);
                }
                if (t < e.TCatch - CatchBallBlendSeconds) continue;
                float u = Mathf.InverseLerp(e.TCatch - CatchBallBlendSeconds, e.TCatch, t);
                return BlendBallToCatch(e, enginePos, u * u * (3f - 2f * u));
            }
            return enginePos;
        }

        /// <summary>
        /// 握り直し（<see cref="HandleBobbleKind.Juggle"/>）の間だけ、球をグラブから上へ小さく浮かせる
        /// （放物線で浮いて同じグラブへ戻る）。それ以外は 0。
        /// </summary>
        private Vector3 JuggleOffset(FieldCatchEvent e, float t)
        {
            if (_bobble.Kind != HandleBobbleKind.Juggle || e.Pos != _bobble.Fielder
                || Mathf.Abs(e.TCatch - (float)_bobble.CatchT) > 0.05f) return Vector3.zero;
            float u = (t - e.TCatch - JuggleStartAfterCatchS) / JuggleAirS;
            if (u <= 0f || u >= 1f) return Vector3.zero;
            return new Vector3(0f, 4f * JuggleHeightM * u * (1f - u), 0f);
        }

        /// <summary>
        /// 捕球後・保持中の球の位置（stage-local）＝**描かれているグラブのくぼみ**（捕った瞬間は手の中心で、短い間に収まる）。
        /// 送球の保持区間で既に「描かれている手」を使っている <see cref="ThrowHandNow"/> と同型
        /// （捕手の <c>TryPutBallInMitt</c>＝球をミットの子にするのと同じ意図。design-18 §4.5-③）。
        /// これが無いと、捕球後は空間固定の <see cref="FieldCatchEvent.Point"/> に球が置き去りになり、
        /// 待機へ戻っていくグラブから球だけが微妙にずれて見える（issue #399 ①）。
        /// アニメータが無い（未生成・破棄済み等）ときだけ、確定済みの捕球点へフォールバックする。
        /// </summary>
        private Vector3 CatchGloveNow(FieldCatchEvent e, float t)
        {
            var a = FielderActor(e.Pos);
            if (a == null || a.Animator == null) return e.Point;
            var hand = a.Animator.GetBoneTransform(HumanBodyBones.LeftHand);
            if (hand == null) return e.Point;
            var palm = _root.transform.InverseTransformPoint(DuelCatcherPose.MittCenter(a.Animator));
            return e.BareHand ? palm : Vector3.Lerp(palm, GlovePocketNow(a), Mathf.SmoothStep(0f, 1f, (t - e.TCatch) / PocketSettleSeconds));
        }

        /// <summary>
        /// 球が画面上で最低 <see cref="BallMinScreenPx"/> になるまで**見かけの大きさだけ**上げる
        /// （監督決定 2026-08-01）。硬式球7.4cmは縦24mの構図で0.8px＝実質見えない。
        /// **位置・軌道は engine の真値のまま**で、触るのはスケールだけ＝当たり所も帯も動かない。
        /// 寄った構図では 1.0 に戻る（近いところで膨らませない）。
        /// **グラブ・手に収まっている球は実寸**（<see cref="BallGrowth"/>）。飛んでいる球を見失わないための拡大なので、
        /// 持っている間も掛けるとグラブに対して大きすぎる（オーナー指摘 2026-12-30「ソフトボールかと思った」。引いた構図で最大5倍）。
        /// </summary>
        private void ApplyBallReadability(float dt)
        {
            if (_camera == null || _ball == null) return;
            var p = _ball.transform.position;
            var a = _camera.WorldToScreenPoint(p);
            var b = _camera.WorldToScreenPoint(p + _camera.transform.up * BallRealDiameterM);
            if (a.z <= 0f) return;
            float px = Mathf.Abs(b.y - a.y);
            float k = px > 0.001f ? Mathf.Max(1f, BallMinScreenPx / px) : 1f;
            _ball.transform.localScale = Vector3.one * (BallRealDiameterM * Mathf.Lerp(1f, Mathf.Min(k, BallMaxScaleGain), BallGrowth(dt)));
        }

        /// <summary>硬式球の実寸[m]。</summary>
        private const float BallRealDiameterM = 0.074f;
        /// <summary>画面上で保証する球の直径[px]。読める下限として監督が採った値。</summary>
        private const float BallMinScreenPx = 3f;
        /// <summary>見かけ倍率の上限（引きの絵で球が人より大きくならないための歯止め）。</summary>
        private const float BallMaxScaleGain = 12f;

        /// <summary>
        /// 打球の影を球のXZ位置へ追従させる（守備ビュー限定・issue #401①・監督決定2026-08-03）。
        /// <see cref="ApplyBallReadability"/> の可読性スケールは掛けない＝影は常に実寸のまま地面に張り付き、
        /// 球だけが遠いほど拡大される。この「影に対して球がどれだけ浮いているか」が高さの手がかりになる
        /// （②可読性スケール自体の見直しは別issueで判断・同時変更しない）。
        /// </summary>
        private void UpdateBallShadow(float x, float z)
        {
            if (_ballShadow == null) return;
            _ballShadow.transform.localPosition = new Vector3(x, FieldGroundY(x, z) + BallShadowGroundOffsetM, z);
            _ballShadow.SetActive(true);
        }

        /// <summary>影の厚み[m]。薄い球を地面へ半分埋めて「楕円プリミティブ（ブロブ影）」の見た目にする。</summary>
        private const float BallShadowThicknessM = 0.01f;
        /// <summary>影を地面から持ち上げる高さ[m]。塁・打席と同じ z-fighting 回避の作法。</summary>
        private const float BallShadowGroundOffsetM = 0.006f;
        /// <summary>影の色。芝・土のどちらの上でも沈んで見えるよう暗くほぼ無彩色にする。</summary>
        private static readonly Color BallShadowColor = new Color(0.05f, 0.07f, 0.05f);

        // ---- 実測窓（撮影ハーネス用） -------------------------------------------

        /// <summary>
        /// 【撮影ハーネス用】守備9人の「engine が言う位置」と「実際に置かれた位置」をTSVで返す。
        ///
        /// この差は**絵では絶対に読めない**（どちらも野手が立っているだけ）ので、
        /// 位置駆動の受け入れは必ずこの実測で採る。写しているだけなので差は 0.000 のはずだが、
        /// **体の寄せ（#782）とフェンス際のずらし（#2451）の分は diffM に出る**（走りの経路の見張りは
        /// <see cref="FielderRunDiagForCapture"/> の posErr。こちらは寄せ・ずらしを引かない）。
        /// 投手・捕手だけは対決ステージ側の立ち位置（マウンド z=18.44・捕手 z=-1.0）で置かれており、
        /// engine の定位置（17.4 / -2.2）と**構造的にずれる**＝この行の差が 0 でないのは正常。
        /// </summary>
        public string FielderDiagForCapture()
        {
            var sb = new StringBuilder();
            sb.AppendLine("pos\tengineX\tengineZ\tactualX\tactualZ\tdiffM\tv_mps\tspeedMul\tpx\tclip\tyaw");
            foreach (var pos in AllFieldPositions)
            {
                var a = FielderActor(pos);
                // 再生中は「その時刻に engine が言う位置」、それ以外は定位置と比べる
                PlaybackVec want;
                float v = 0f;
                if (_fieldPlay != null)
                {
                    want = PlaybackEvaluator.FielderAt(_fieldPlay, pos, _fieldT).Pos;
                    float ta = Mathf.Max(0f, _fieldT - LocoSampleDt), tb = _fieldT + LocoSampleDt;
                    var pa = PlaybackEvaluator.FielderAt(_fieldPlay, pos, ta).Pos;
                    var pb = PlaybackEvaluator.FielderAt(_fieldPlay, pos, tb).Pos;
                    v = new Vector2((float)(pb.X - pa.X), (float)(pb.Y - pa.Y)).magnitude
                        / Mathf.Max(1e-4f, tb - ta);
                }
                else want = FieldHomeSpot(pos);

                if (a == null || a.Go == null)
                {
                    sb.AppendLine(pos + "\t" + want.X.ToString("F2") + "\t" + want.Y.ToString("F2") + "\t(未生成)");
                    continue;
                }
                var lp = StagePos(a);
                float dx = lp.x - (float)want.X, dz = lp.z - (float)want.Y;
                sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}\t{1:F2}\t{2:F2}\t{3:F2}\t{4:F2}\t{5:F3}\t{6:F2}\t{7:F2}\t{8}\t{9}\t{10:F1}",
                    pos, want.X, want.Y, lp.x, lp.z, Mathf.Sqrt(dx * dx + dz * dz), v, a.Speed,
                    ScreenHeightPx(a),
                    a.Clip != null ? a.Clip.name.Replace("AA_Baseball_Defender_Movement_", "") : "(null)",
                    a.Go.transform.localEulerAngles.y));
            }
            return sb.ToString();
        }

        /// <summary>
        /// 【撮影ハーネス用】打球プレー1コマの実測を1行のTSVで返す。
        /// 「打球の行方が読めるか」は絵で見るが、**なぜ読めないのか**（枠が広すぎる／球が小さすぎる／
        /// 追えていない）は絵では切り分けられないので、枠の実寸と画面pxを並べて出す。
        /// </summary>
        /// <summary><see cref="FieldFrameDiagForCapture"/> が返す行の見出し（列の並びはその string.Format と同じ。issue #3006）。</summary>
        public const string FieldFrameDiagHeader = "play\tmaxZoom\tmarginM\tt\tballX\tballZ\tballH\tframeH_m\taimY\taimPx\tballPx\tballU\tballV\tstationY";

        public string FieldFrameDiagForCapture(float t)
        {
            var ball = _fieldPlay == null ? null : PlaybackEvaluator.BallAt(_fieldPlay, t);
            float frameH = -1f;
            var aim = Vector3.zero;
            // ⚠ 球は素の t、枠は**据え置き後の時刻**で採る（＝画面に出ている枠そのもの）。
            float ct = FieldCamTime(t);
            if (_fieldPlan != null && _fieldPlan.Count > 0)
            {
                ComputeFieldFrame(ct, out aim, out frameH);
                // 注視点の高さは速度上限を通した表示値に差し替える（生の目標値のままだと
                // 実測がカメラの実際の動きとずれる。issue #399②-2）
                aim.y = _fieldAimY;
            }

            // **注視点にいる人**の大きさ＝この構図の読みやすさそのもの。
            // 特定の役（中堅手など）で測ると、その役がプレーに絡まない時に意味のない数になる。
            int aimPx = frameH > 0.01f && Target != null
                ? Mathf.RoundToInt(TargetHeight / frameH * Target.height) : -1;

            // 球が枠の中か（0〜1で画面内）。**寄るほど「枠の外に置き去り」が起きる**が、
            // 絵では「球が写っていない」としか見えず、追えていないのか小さすぎるのかを切り分けられない。
            float bu = -1f, bv = -1f;
            if (_camera != null && _ball != null && _ball.activeSelf && Target != null)
            {
                var sp = _camera.WorldToScreenPoint(_ball.transform.position);
                if (sp.z > 0f) { bu = sp.x / Target.width; bv = sp.y / Target.height; }
            }

            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0}\t{1:F1}\t{2:F1}\t{3:F2}\t{4}\t{5}\t{6}\t{7:F1}\t{8:F1}\t{9}\t{10}\t{11:F2}\t{12:F2}\t{13:F0}",
                _fieldPlay != null ? _fieldPlay.Name : "(none)", DuelTuning.FieldMaxZoom, DuelTuning.FieldMarginM, t,
                ball.HasValue ? ball.Value.X.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) : "-",
                ball.HasValue ? ball.Value.Y.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) : "-",
                ball.HasValue ? ball.Value.H.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) : "-",
                frameH, aim.y, aimPx, BallScreenPx(), bu, bv, FieldStationAt(t).y);
        }

        /// <summary>
        /// 【撮影ハーネス用】<b>打球プレーから戻したあとの状態</b>を1行で返す。
        ///
        /// <b>なぜ要るか</b>: 守備ビューは対決ビューの持ち物（投手・捕手の立ち位置と向き、球の見かけ倍率、
        /// 打者の在／不在）を一時的に借りて書き換える。借りっぱなしの取りこぼしは
        /// **次の打席になって初めて絵に出る**うえ、「投手が変な向き」「球がやたら大きい」という
        /// 症状からは原因の箇所を切り分けられない（2026-08-01 に実際に2件出た）。
        /// プレーの前後でこの1行が**完全に一致する**ことを受け入れ条件にすれば、
        /// 新しい借り物が増えても同じ窓で捕まる。
        /// </summary>
        public string DuelRestoreDiagForCapture()
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            // ⚠ 横位置は**打者の側で割って**出す。捕手・球審は左右打席で寄る側が入れ替わる
            //（`CatcherX * BatterSideSign`）ので、生の x で比べると**左打者の打席が毎回「ずれ」に見える**
            // ＝本当の戻し漏れが埋もれる（実測で ±0.02 の往復として出た）。左右に依らない量で比べる。
            float side = BatterSideSign;
            System.Func<Actor, string> one = a =>
                a == null || a.Go == null ? "-"
                : string.Format(ci, "{0:F2},{1:F2}/{2:F1}", a.BasePos.x * side, a.BasePos.z, a.BaseRot.eulerAngles.y);
            return string.Format(ci, "投={0}\t捕={1}\t球={2:F3}\t打者={3}",
                one(_pitcher), one(_catcher),
                _ball != null ? _ball.transform.localScale.x : -1f,
                _batter != null && _batter.Go != null && _batter.Go.activeSelf ? "在" : "不在");
        }

        /// <summary>
        /// 【撮影ハーネス用】据え位置の切り替え計画を1行で返す（例 <c>"0.00:内野 3.05:外野"</c>）。
        ///
        /// **カットは1コマの絵では見えない**（切り替わった後の絵しか残らない）ので、
        /// 「何回・いつ切れるか」は必ずこの実測で採る。要らないカットが増えていないかの唯一の窓。
        /// </summary>
        public string FieldStationPlanForCapture()
        {
            if (_fieldStationCuts.Count == 0) return "(none)";
            var sb = new StringBuilder();
            for (int i = 0; i < _fieldStationCuts.Count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(_fieldStationCuts[i].T.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(_fieldStationCuts[i].Outfield ? ":外野" : ":内野");
            }
            return sb.ToString();
        }

        /// <summary>スケール補正後の球が画面上で何pxか（補正が効いているかの裏取り）。</summary>
        private int BallScreenPx()
        {
            if (_camera == null || _ball == null || !_ball.activeSelf) return -1;
            var p = _ball.transform.position;
            var a = _camera.WorldToScreenPoint(p);
            var b = _camera.WorldToScreenPoint(p + _camera.transform.up * _ball.transform.localScale.y);
            if (a.z <= 0f) return -1;
            return Mathf.RoundToInt(Mathf.Abs(b.y - a.y));
        }

        /// <summary>
        /// その構図で「立位1.75mの人」が RT 上で何pxになるかを実測する。
        /// 捕球の芝居が読めるかの判断に直結する数だが目測では出せないので実測で持つ。
        /// カメラの背後（＝映らない）なら -1。
        ///
        /// ⚠ **レンダラのバウンズでは測れない**。守備陣は <c>tightBounds</c> で
        /// ±5m の固定箱に差し替えてある（毎フレームのフルスキニングを止めるため）ので、
        /// 包含AABBを投影すると桁が1つ違う値が出る（実測207px＝実際の約13倍。2026-08-01）。
        /// 足元と頭上の2点だけを投影する＝バウンズの作りに依存しない。
        /// 姿勢（内野のクラウチ等）は反映しない公称値で、役をまたいで比べられるのが利点。
        /// </summary>
        private int ScreenHeightPx(Actor a)
        {
            if (_camera == null || a == null || a.Go == null) return -1;
            var foot = a.Go.transform.position;
            var head = foot + Vector3.up * TargetHeight;
            var p0 = _camera.WorldToScreenPoint(foot);
            var p1 = _camera.WorldToScreenPoint(head);
            if (p0.z <= 0f || p1.z <= 0f) return -1;
            return Mathf.RoundToInt(Mathf.Abs(p1.y - p0.y));
        }
    }
}
