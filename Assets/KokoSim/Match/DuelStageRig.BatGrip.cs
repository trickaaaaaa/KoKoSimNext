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
        /// <summary>各関節が芯から離れる距離[m]（親指／ほかの4本）。</summary>
        private const float GripThumbRadiusM = 0.027f, GripFingerRadiusM = 0.0245f;
        /// <summary>片手になる手前から重みを絞り始める割合（<see cref="DuelCalibration.BatHandsApartM"/> に対して）。</summary>
        private const float GripFadeStart = 0.7f;

        /// <summary>握りの補正を外す（比較・テスト用）。</summary>
        internal static bool BatGripOff;

        private Vector3 _gripBatP; private Quaternion _gripBatR; private bool _gripHave;
        /// <summary>直近の効き具合（0..1）。テスト用。</summary>
        internal float BatGripWeightForTest { get; private set; }
        internal Animator BatterAnimatorForTest => _batter?.Animator;
        internal Transform BatTransformForTest => _bat != null ? _bat.transform : null;
        internal float BatHalfLengthForTest => Mathf.Max(0.1f, _cal.BatLengthM) * 0.5f;

        /// <summary>
        /// <see cref="AlignBat"/> の直後に呼ぶ。<paramref name="fresh"/> は「骨をいま書き直したばかり」（頭出し・フェード開始など）。
        /// ポーズが進まないコマでは、直した手から <see cref="AlignBat"/> が採り直してバットがずれるので前のコマの位置へ戻す。
        /// </summary>
        private void ApplyBatGrip(bool fresh = false)
        {
            BatGripWeightForTest = 0f;
            if (BatGripOff || _bat == null || _batter?.Animator == null || !_bat.activeSelf || _batOneHand
                || (_hbOn && _hbStage >= 1) || _standingPreview) { _gripHave = false; return; }
            float w = 1f - BuntBatFlatWeight();
            var an = _batter.Animator;
            var lhT = an.GetBoneTransform(HumanBodyBones.LeftHand); var rhT = an.GetBoneTransform(HumanBodyBones.RightHand);
            if (lhT == null || rhT == null) { _gripHave = false; return; }
            // 片手になる手前から重みを絞る（片手追従へ切り替わる瞬間に手が飛ばない）
            if (_batter.Clip == _swingMissClip && _batter.Time >= BatterSwingStart)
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

            // 両手の並び: 下の手（骨の左手）をグリップエンド側、上の手をそのすぐ上へ。1つの拳に重ねない
            float knob = -_cal.BatLengthM * 0.5f; var along = new float[2]; float width = 0f;
            for (int s = 0; s < 2; s++)
            {
                bool L = s == 0;
                var h0 = L ? lhT : rhT; var m0 = an.GetBoneTransform(L ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                along[s] = Vector3.Dot(HandCenter(h0, m0, FistGripT) - _gripBatP, axis);
                var ix = an.GetBoneTransform(L ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                var lt = an.GetBoneTransform(L ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
                if (ix == null || lt == null) return;
                width = Mathf.Max(width, (ix.position - lt.position).magnitude + GripSkinM);
            }
            {
                float c = (along[0] + along[1]) * 0.5f; float lowest = knob + GripKnobMarginM + width * 0.5f;
                along[0] = Mathf.Max(lowest, c - width * 0.5f); along[1] = along[0] + width;
            }
            for (int s = 0; s < 2; s++)
            {
                bool left = s == 0;
                var hd = left ? lhT : rhT;
                var mid = an.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                var idx = an.GetBoneTransform(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                var lit = an.GetBoneTransform(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
                var ua = an.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                var la = an.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                if (mid == null || idx == null || lit == null || ua == null || la == null) continue;
                var fist = HandCenter(hd, mid, FistGripT); var rot0 = hd.rotation; var pos0 = hd.position;
                Vector3 Up() => (mid.position - hd.position).normalized;
                Vector3 Lat() => Vector3.ProjectOnPlane(idx.position - lit.position, Up()).normalized;
                var lat = Lat(); var up = Up(); var nr = Vector3.Cross(up, lat);
                bool flip = left != _batter.Mirrored; if (flip) nr = -nr;   // 握る側（右手＝指先×人差し指側）
                // 1) 手の向き: 指の付け根の並び＝バット、指先＝前腕の延長（手首は少しだけ傾いてよい）
                var fore = (fist - la.position).normalized; var flatUp = Vector3.ProjectOnPlane(fore, axis).normalized;
                if (flatUp.sqrMagnitude < 0.5f) continue;
                float tilt = Mathf.Clamp(Vector3.SignedAngle(flatUp, fore, Vector3.Cross(flatUp, axis)), -GripWristTiltMaxDeg, GripWristTiltMaxDeg);
                var tq = Quaternion.AngleAxis(tilt, Vector3.Cross(flatUp, axis)); var upW = tq * flatUp; var latW = tq * axis;
                float chir = flip ? -1f : 1f; var nrW = Vector3.Cross(upW, latW) * chir;
                var full = Quaternion.LookRotation(upW, latW) * Quaternion.Inverse(Quaternion.LookRotation(up, lat));
                hd.rotation = Quaternion.Slerp(Quaternion.identity, full, w) * hd.rotation; nr = Vector3.Slerp(nr, nrW, w).normalized;
                // 2) 手のひらの面がバットの芯から半径ぶん離れるように置く
                var on = _gripBatP + axis * along[s];
                var off = -nrW * GripPalmOffM - upW * GripPalmDeepM;
                var fistWant = on + (off - axis * Vector3.Dot(off, axis));   // 手首の傾きぶん芯の方向へずれないよう、バットの軸に直交させる
                var r = hd.rotation; var wrist = fistWant - (HandCenter(hd, mid, FistGripT) - hd.position);
                DuelIk.TwoBoneIk(ua, la, hd, Vector3.Lerp(pos0, wrist, w), 0f);
                // 前腕のひねり: 手の回りの半分を前腕に持たせる（手首でねじれて見えない）
                hd.rotation = r;
                {
                    var fa = (hd.position - la.position).normalized; var hb = Vector3.ProjectOnPlane(nr, fa).normalized;
                    float before = Vector3.SignedAngle(Vector3.ProjectOnPlane(rot0 * (Quaternion.Inverse(r) * nr), fa), hb, fa); var hp = hd.position;
                    la.rotation = Quaternion.AngleAxis(Mathf.Clamp(before, -90f, 90f) * GripForeShare * w, fa) * la.rotation; hd.position = hp; hd.rotation = r;
                }
                // 3) 指を巻き付ける
                GripShapeHand(an, left, HandShapes.Grip, w, nrW); WrapFingers(an, left, axis, nrW, upW, w);
            }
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
