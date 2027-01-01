// 指の形の出典: Handcraft (https://github.com/kevintngo/handcraft) Copyright (c) 2026 Kevin Ngo, MIT License
// （土台の形は HandShapes.Grip。指の角度そのものは下の WrapFingers が節の長さとバットの太さから解き直す）
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 打者の両手をバットに沿わせ、指を巻き付ける（issue #3308・設計書18 握り・バット整列の節）。表示専用＝判定・指紋には関与しない。
    ///
    /// <see cref="AlignBat"/> がバットを置いた<b>後</b>に手だけを直す。バットの位置と向きは動かさない（打点・当たる場所に影響させない）。
    ///  1. 両手の場所: グリップエンド側から、下の手・上の手を、手の幅ちょうどの間隔で並べる（右打者は左手が下、左打者は逆＝骨の左右は変わらない）
    ///  2. 手の向き: 指の付け根の並びをバットに、指先を前腕の延長にそろえる（手首の傾きは <see cref="GripWristTiltMaxDeg"/> まで）
    ///  3. 手のひら: バットの芯から半径ぶん外へ置き、腕は2ボーンIKで付いてこさせる。手の回りの半分は前腕のひねりに持たせる
    ///  4. 指: 節の長さとバットの太さから、各関節が芯から一定の距離に来る角度を解く。親指は反対回り
    /// 効かせる窓は構えと打撃の収録の間だけ。バントの間（<see cref="BuntBatFlatWeight"/>）・片手になる振り終わり（<see cref="_batOneHand"/>）・
    /// 死球の収録（#3306）は効かせない。切り替わりは重みでなめらかにつなぐ。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>手の幅に足す皮ぶん[m]（指の付け根の並び＋これ＝両手の中心の間隔）。</summary>
        private const float GripSkinM = 0.022f;
        /// <summary>下の手の中心がグリップエンドから離れる最小の余白[m]。</summary>
        private const float GripKnobMarginM = 0.035f;
        /// <summary>手首の傾き（バットに対する前腕の傾き）の上限[度]。</summary>
        private const float GripWristTiltMaxDeg = 25f;
        /// <summary>手のひらの面からバットの芯までの距離[m]・手のひらの沈み[m]。</summary>
        private const float GripPalmOffM = 0.019f, GripPalmDeepM = 0.014f;
        /// <summary>手の回りのうち前腕のひねりに持たせる割合。</summary>
        private const float GripForeShare = 0.5f;
        /// <summary>
        /// 手首に残してよいねじれの上限[度]。超えた分は前腕に持たせる。当たる直前の2コマは手を135〜180度回すので、
        /// 割合だけで分けると手首が最大134度ねじれ、袖口がつぶれて肌がのぞく。
        /// </summary>
        internal const float GripWristTwistMaxDeg = 40f;
        /// <summary>各関節が芯から離れる距離[m]（親指／ほかの4本）。</summary>
        private const float GripThumbRadiusM = 0.027f, GripFingerRadiusM = 0.0245f;
        /// <summary>片手になる手前から重みを絞り始める割合（<see cref="DuelCalibration.BatHandsApartM"/> に対して）。</summary>
        private const float GripFadeStart = 0.7f;

        /// <summary>握りの補正を外す（比較・テスト用）。</summary>
        internal static bool BatGripOff;

        private Vector3 _gripBatP; private Quaternion _gripBatR; private bool _gripHave;
        /// <summary>直近の効き具合（0..1）。テスト用。</summary>
        internal float BatGripWeightForTest { get; private set; }
        /// <summary>直近のコマで手首に残したねじれ[度]（左右の大きいほう）。テスト用。</summary>
        internal float BatGripWristTwistForTest { get; private set; }
        internal Animator BatterAnimatorForTest => _batter?.Animator;
        internal Transform BatTransformForTest => _bat != null ? _bat.transform : null;
        internal float BatHalfLengthForTest => Mathf.Max(0.1f, _cal.BatLengthM) * 0.5f;

        /// <summary>
        /// <see cref="AlignBat"/> の直後に呼ぶ。<paramref name="fresh"/> は「骨をいま書き直したばかり」（頭出し・フェード開始など）。
        /// ポーズが進まないコマでは、直した手から <see cref="AlignBat"/> が採り直してバットがずれるので前のコマの位置へ戻す。
        /// </summary>
        private void ApplyBatGrip(bool fresh = false) { GripBat(fresh); if (fresh) TurnBatterArmRoll(true); }

        private void GripBat(bool fresh)
        {
            BatGripWeightForTest = 0f;
            if (RunningToFirst || BatGripOff || _bat == null || _batter?.Animator == null || !_batter.Go.activeSelf || !_bat.activeSelf || _batOneHand
                || (_hbOn && _hbStage >= 1) || _standingPreview) { _gripHave = false; return; }
            float w = Mathf.Max(1f - BuntBatFlatWeight(), RecoverGrip());
            var an = _batter.Animator;
            var lhT = an.GetBoneTransform(HumanBodyBones.LeftHand); var rhT = an.GetBoneTransform(HumanBodyBones.RightHand);
            if (lhT == null || rhT == null) { _gripHave = false; return; }
            // 片手になる手前から重みを絞る（片手追従へ切り替わる瞬間に手が飛ばない）
            if (_batter.Clip == _swingMissClip && _batter.Time >= BatterSwingStart && !LungeOn)
            {
                float apart = Vector3.Distance(Fist(lhT, HumanBodyBones.LeftMiddleProximal), Fist(rhT, HumanBodyBones.RightMiddleProximal));
                float lim = Mathf.Max(0.05f, _cal.BatHandsApartM);
                w *= 1f - Smooth(Mathf.InverseLerp(lim * GripFadeStart, lim, apart));
            }
            if (w <= 0.001f) { _gripHave = false; return; }
            if (!fresh && !_batter.PoseAdvanced)
            {
                if (_gripHave) _bat.transform.SetPositionAndRotation(_gripBatP, _gripBatR);
                BatGripWeightForTest = w;
                return;
            }
            _gripBatP = _bat.transform.position; _gripBatR = _bat.transform.rotation; _gripHave = true;
            BatGripWeightForTest = w;
            var axis = (_gripBatR * Vector3.up).normalized;
            DropRearElbow();   // 手の向きは前腕から決めるので、ひじを先に置く
            SettleArms(_gripBatP + axis * (GripKnobMarginM + 0.04f - _cal.BatLengthM * 0.5f), _gripBatP + axis * (GripKnobMarginM + 0.12f - _cal.BatLengthM * 0.5f));

            // 両手の並び: 下の手（骨の左手）をグリップエンド側、上の手をそのすぐ上へ。1つの拳に重ねない
            float knob = -_cal.BatLengthM * 0.5f; var along = new float[2]; float width = 0f;
            for (int s = 0; s < 2; s++)
            {
                bool L = s == 0;
                var h0 = L ? lhT : rhT; var m0 = an.GetBoneTransform(L ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                along[s] = Vector3.Dot(HandCenter(h0, m0, FistGripT) - _gripBatP, axis);
                var ix = an.GetBoneTransform(L ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                var lt = an.GetBoneTransform(L ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
                if (ix == null || lt == null) { _gripHave = false; BatGripWeightForTest = 0f; return; }
                width = Mathf.Max(width, (ix.position - lt.position).magnitude + GripSkinM);
            }
            {
                float c = SwingFinishAlong((along[0] + along[1]) * 0.5f); float lowest = knob + GripKnobMarginM + width * 0.5f;
                along[0] = Mathf.Max(lowest, c - width * 0.5f); along[1] = along[0] + width;
            }
            // 手の向きを先に決める（腕が届くかは手の向きしだい）。届かないときは両手を軸に沿って寄せて間隔を守る
            var st = new GripSide[2]; float both = w, rearOn = LungeRearOnBat;   // 前へ出された振りは、途中で後ろの手が離れる
            for (int s = 0; s < 2; s++)
            {
                bool left = s == 0; w = left ? both : both * rearOn;
                var g = new GripSide { Left = left, Hd = left ? lhT : rhT };
                g.Mid = an.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                var idx = an.GetBoneTransform(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                var lit = an.GetBoneTransform(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
                g.Ua = an.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                g.La = an.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                if (g.Mid == null || idx == null || lit == null || g.Ua == null || g.La == null) { AbortGrip(st, s); return; }
                var hd = g.Hd; var mid = g.Mid; var la = g.La;
                var fist = HandCenter(hd, mid, FistGripT); g.Rot0 = hd.rotation; g.Pos0 = hd.position;
                var lat = Vector3.ProjectOnPlane(idx.position - lit.position, (mid.position - hd.position).normalized).normalized;
                var up = (mid.position - hd.position).normalized; var nr = Vector3.Cross(up, lat);
                bool flip = left != _batter.Mirrored; if (flip) nr = -nr;   // 握る側（右手＝指先×人差し指側）
                // 1) 手の向き: 指の付け根の並び＝バット、指先＝前腕の延長（手首は少しだけ傾いてよい）
                var fore = (fist - la.position).normalized; var flatUp = Vector3.ProjectOnPlane(fore, axis).normalized;
                if (flatUp.sqrMagnitude < 0.5f) { AbortGrip(st, s); return; }
                float tilt = Mathf.Clamp(Vector3.SignedAngle(flatUp, fore, Vector3.Cross(flatUp, axis)), -GripWristTiltMaxDeg, GripWristTiltMaxDeg);
                var tq = Quaternion.AngleAxis(tilt, Vector3.Cross(flatUp, axis)); g.UpW = tq * flatUp; g.LatW = tq * axis;
                float chir = flip ? -1f : 1f; g.NrW = Vector3.Cross(g.UpW, g.LatW) * chir;
                var full = Quaternion.LookRotation(g.UpW, g.LatW) * Quaternion.Inverse(Quaternion.LookRotation(up, lat));
                hd.rotation = Quaternion.Slerp(Quaternion.identity, full, w) * hd.rotation; g.Nr = Vector3.Slerp(nr, g.NrW, w).normalized;
                g.R = hd.rotation; g.PalmToWrist = HandCenter(hd, mid, FistGripT) - hd.position;
                // 手のひらの面がバットの芯から半径ぶん離れる（手首の傾きぶん芯の方向へずれないよう、オフセットをバットの軸に直交させる）
                var off = -g.NrW * GripPalmOffM - g.UpW * GripPalmDeepM; g.Off = off - axis * Vector3.Dot(off, axis);
                g.L1 = Vector3.Distance(g.Ua.position, g.La.position); g.L2 = Vector3.Distance(g.La.position, hd.position);
                st[s] = g;
            }
            // 腕が届く範囲へ、両手をそろえて軸に沿って寄せる（0に近い寄せ幅から探す）
            float shift = 0f;
            for (int i = 0; i <= 24; i++)
            {
                float cand = i == 0 ? 0f : ((i & 1) == 1 ? 1 : -1) * ((i + 1) / 2) * 0.005f;
                if (along[0] + cand < knob + GripKnobMarginM + width * 0.5f - 1e-4f) continue;   // 下の手がグリップエンドへはみ出さない
                bool ok = true;
                for (int s = 0; s < 2 && ok; s++)
                {
                    if (s == 1 && rearOn < 1f) continue;   // 離れた手は、届かなくてよい
                    var g = st[s]; var tgt = _gripBatP + axis * (along[s] + cand) + g.Off - g.PalmToWrist;
                    ok = Vector3.Distance(g.Ua.position, tgt) <= (g.L1 + g.L2) * 0.99f;
                }
                if (ok) { shift = cand; break; }
            }
            for (int s = 0; s < 2; s++)
            {
                var g = st[s]; var hd = g.Hd; w = g.Left ? both : both * rearOn; if (w <= 0.001f) continue;
                var on = _gripBatP + axis * (along[s] + shift);
                var wrist = on + g.Off - g.PalmToWrist;
                DuelIk.TwoBoneIk(g.Ua, g.La, hd, Vector3.Lerp(g.Pos0, wrist, w), 0f, ElbowPole(s == 0, (g.La.position - g.Ua.position).normalized));
                // 前腕のひねり: 手の回りの半分を前腕に持たせる。手首に残る分が上限を超えるなら、超えた分も前腕へ（手首でねじれて見えない）
                hd.rotation = g.R;
                {
                    var fa = (hd.position - g.La.position).normalized; var hb = Vector3.ProjectOnPlane(g.Nr, fa).normalized;
                    float before = Vector3.SignedAngle(Vector3.ProjectOnPlane(g.Rot0 * (Quaternion.Inverse(g.R) * g.Nr), fa), hb, fa); var hp = hd.position;
                    float stay = Mathf.Clamp(before * (1f - GripForeShare), -GripWristTwistMaxDeg, GripWristTwistMaxDeg);
                    BatGripWristTwistForTest = s == 0 ? Mathf.Abs(stay) : Mathf.Max(BatGripWristTwistForTest, Mathf.Abs(stay));
                    g.La.rotation = Quaternion.AngleAxis((before - stay) * w, fa) * g.La.rotation; hd.position = hp; hd.rotation = g.R;
                }
                // 指を巻き付ける
                GripShapeHand(an, g.Left, HandShapes.Grip, w, g.NrW); WrapFingers(an, g.Left, axis, g.NrW, g.UpW, w);
            }
        }

        /// <summary>途中で抜けるとき、先に回した手の向きを戻し、このコマは握りを効かせなかったことにする（片手だけ回ったまま残さない）。</summary>
        private void AbortGrip(GripSide[] st, int done)
        {
            for (int i = 0; i < done; i++) if (st[i].Hd != null) st[i].Hd.rotation = st[i].Rot0;
            _gripHave = false; BatGripWeightForTest = 0f;
        }

        private struct GripSide
        {
            public bool Left; public Transform Hd, Mid, Ua, La; public Quaternion Rot0, R; public Vector3 Pos0, UpW, LatW, NrW, Nr, PalmToWrist, Off; public float L1, L2;
        }

        /// <summary>指の節をバットの表面に沿わせる。節の長さとバットの太さから、各関節が芯から一定の距離に来る角度を解く。</summary>
        private void WrapFingers(Animator an, bool left, Vector3 axis, Vector3 nr, Vector3 up, float w)
        {
            int o = (int)(left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal);
            nr = Vector3.ProjectOnPlane(nr, axis).normalized; up = Vector3.ProjectOnPlane(up - nr * Vector3.Dot(up, nr), axis).normalized;
            float L3 = 0.02f;
            for (int f = 0; f < 5; f++)
            {
                float rho = f == 0 ? GripThumbRadiusM : GripFingerRadiusM, dir = f == 0 ? 1f : -1f;
                for (int k = 0; k < 3; k++)
                {
                    var t = an.GetBoneTransform((HumanBodyBones)(o + f * 3 + k)); if (t == null) return;
                    if (f == 0 && k == 0) continue;   // 親指の付け根は手のひらの形のまま
                    var nx = k < 2 ? an.GetBoneTransform((HumanBodyBones)(o + f * 3 + k + 1)) : null;
                    var cur = nx != null ? nx.position - t.position : t.childCount > 0 ? t.GetChild(0).position - t.position : (t.position - an.GetBoneTransform((HumanBodyBones)(o + f * 3 + 1)).position).normalized * L3;
                    if (nx == null && t.childCount == 0)
                    {   // 先の節: いまの向きは中節の軸をこの骨の回りで運んだもの
                        var m = an.GetBoneTransform((HumanBodyBones)(o + f * 3 + 1)); cur = t.rotation * (Quaternion.Inverse(m.rotation) * (t.position - m.position)); L3 = cur.magnitude * 0.85f; cur = cur.normalized * L3;
                    }
                    float len = cur.magnitude; if (len < 1e-5f) continue;
                    float ax = Mathf.Clamp(Vector3.Dot(cur, axis), -0.35f * len, 0.35f * len), lp = Mathf.Sqrt(len * len - ax * ax);
                    var c = _gripBatP + axis * Vector3.Dot(t.position - _gripBatP, axis); var rel = t.position - c; float d = Mathf.Max(1e-4f, rel.magnitude);
                    float th = Mathf.Atan2(Vector3.Dot(rel, up), Vector3.Dot(rel, nr));
                    float cos = (d * d + rho * rho - lp * lp) / (2f * d * rho); float phi = Mathf.Acos(Mathf.Clamp(cos, -1f, 1f));
                    float t1 = th + dir * phi; var p1 = c + (nr * Mathf.Cos(t1) + up * Mathf.Sin(t1)) * rho;
                    var want = (p1 - t.position).normalized * lp + axis * ax;
                    DuelIk.RotateAround(t, t.position, Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(cur, want), w));
                }
            }
        }

        /// <summary>手の形の表（<see cref="HandShapes"/>）を当てる。握る側の向きを渡せる版（<c>HbHand</c> と同じ式）。</summary>
        private static void GripShapeHand(Animator an, bool left, Vector3[] shape, float w, Vector3 nr)
        {
            int o = (int)(left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal);
            var hd = an.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            var b = new Transform[15]; for (int i = 0; i < 15; i++) { b[i] = an.GetBoneTransform((HumanBodyBones)(o + i)); if (b[i] == null) return; }
            var up = (b[6].position - hd.position).normalized; var lat = Vector3.ProjectOnPlane(b[3].position - b[12].position, up).normalized;
            nr = Vector3.Cross(up, lat) * Mathf.Sign(Vector3.Dot(Vector3.Cross(up, lat), nr));
            for (int f = 0; f < 5; f++) for (int k = 0; k < 3; k++)
            {
                var t = b[f * 3 + k]; var v = shape[f * 3 + k]; var want = (up * v.x + lat * v.y + nr * v.z).normalized;
                var cur = k < 2 ? b[f * 3 + k + 1].position - t.position : t.childCount > 0 ? t.GetChild(0).position - t.position : t.rotation * (Quaternion.Inverse(b[f * 3 + 1].rotation) * (t.position - b[f * 3 + 1].position));
                if (cur.sqrMagnitude > 1e-10f) DuelIk.RotateAround(t, t.position, Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(cur, want), w));
            }
        }
    }
}
