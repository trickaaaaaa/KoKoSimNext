using KokoSim.Engine.Match.Field;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 捕手の素早い送球。捕ったらミットごと耳の横へ引いて握り替え、膝を曲げたまま横を向き、腕は遠回りさせずに耳の後ろで
    /// トップを作る。左足を着いてから一気に振る（オーナー「取ったらすぐ腕をトップに持って行って送球して欲しい」・2027-01-02）。
    ///
    /// 収録は、しゃがみからゆっくり立ち上がってから腕を横へ伸ばして回す。全体を1.3〜1.9倍に早回ししていたのでモタモタして見えた。
    /// 立ち上がりを捨てて、捕った姿勢から横向きの構えへつなぐ（早回しが要らなくなる）。両手の通り道・足の踏みかえ・腰の高さはここで決める。
    /// 絵だけで、離す時刻と球の道は変えない。割合 c は「投げ始め 0 → 離す 1」。手本: 大リーグと日本のプロの捕手の二塁送球のスロー映像。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>割合 c → 収録の秒。トップ（収録0.90秒）を6割で作り、足が着くのを待ってから振る。</summary>
        private static readonly Vector2[] CqClock = { new(0f, 0.50f), new(0.30f, 0.64f), new(0.50f, 0.80f), new(0.62f, 0.90f), new(0.78f, 1.00f), new(1f, 1.16f) };
        /// <summary>捕った姿勢から収録へつなぎ終える割合。</summary>
        private const float CqFade = 0.32f;
        /// <summary>球をミットから投げる手へ移す割合（始め・終わり）。</summary>
        private const float CqTake0 = 0.24f, CqTake1 = 0.31f;
        /// <summary>腰の高さの上限（割合, 足元から[m]）。立ち上がらずに投げる。</summary>
        private static readonly Vector2[] CqHips = { new(0.15f, 0.40f), new(0.32f, 0.50f), new(0.50f, 0.545f), new(0.75f, 0.555f), new(1f, 0.60f), new(1.2f, 0.72f) };
        /// <summary>投げる手の通り道（割合, 肩から 外・上・前[m]。腕の長さ50cmの体での値）。始めは捕ったときの手の位置。</summary>
        private static readonly Vector4[] CqThrowHand = { new(0.12f, 0.00f, -0.12f, 0.20f), new(0.24f, -0.03f, 0.03f, 0.19f), new(0.31f, 0.01f, 0.05f, 0.17f), new(0.44f, 0.15f, 0.08f, 0.12f), new(0.56f, 0.24f, 0.17f, 0.06f), new(0.66f, 0.21f, 0.27f, 0.04f) };
        private static readonly Vector4[] CqThrowElbow = { new(0f, 0.4f, -1f, 0f), new(0.24f, 0.7f, -1f, 0f), new(0.44f, 1f, -0.3f, -0.5f), new(0.62f, 1f, -0.7f, -0.2f) };
        /// <summary>ミットの手の通り道。</summary>
        private static readonly Vector4[] CqMittHand = { new(0.12f, -0.16f, 0.00f, 0.25f), new(0.24f, -0.24f, 0.05f, 0.21f), new(0.31f, -0.22f, 0.05f, 0.22f), new(0.44f, 0.10f, 0.04f, 0.24f), new(0.58f, 0.42f, 0.03f, 0.08f), new(0.68f, 0.38f, 0.00f, 0.16f), new(0.79f, 0.20f, -0.07f, 0.33f), new(0.89f, -0.01f, -0.12f, 0.37f) };
        private static readonly Vector4[] CqMittElbow = { new(0f, 0.6f, -1f, 0f), new(0.30f, 1f, -0.5f, 0f), new(0.55f, 0.2f, -1f, 0f), new(0.68f, 0.4f, -1f, 0f), new(0.84f, 1f, -0.8f, -0.3f) };
        /// <summary>手を収録の腕へ返す割合（始め・終わり）。投げる手はトップの手前から、ミットは胸へたたむ所から。</summary>
        private static readonly Vector2 CqThrowOut = new(0.60f, 0.74f), CqMittOut = new(0.86f, 1f);
        /// <summary>足の着く所（投げる向きから見て 右・前[m]、捕った所から）と、動かし始める・着く割合。軸足を体の下へ踏みかえてから、反対の足を踏み出す。</summary>
        private static readonly Vector2 CqPivotAt = new(-0.12f, -0.21f), CqStrideAt = new(-0.40f, 0.42f);
        private const float CqPivot0 = 0.05f, CqPivot1 = 0.32f, CqStride0 = 0.33f, CqStride1 = 0.74f, CqFootLiftM = 0.08f;

        /// <summary>捕ったときの前かがみを起こし終える割合と、保つ前かがみの上限[度]。</summary>
        private const float CqLeanOut = 0.5f, CqLeanMaxDeg = 75f;

        private struct CatcherQuick
        {
            /// <summary><see cref="On"/>＝収録を流している間。<see cref="Used"/>＝投げ終えて元の位置へ返すまでも含む。</summary>
            public bool On, Used;
            public float HipsY, Yaw, Lean;
            public Vector3 FootR, FootL, HandR, HandL;
            public Quaternion RotR, RotL;
            /// <summary>捕った所と、いま置いている所（ステージの座標）。</summary>
            public Vector2 From, At;
            public Transform Mitt;
        }
        private CatcherQuick _cq;
        private Vector3 _cqHips; private Quaternion _cqSpine;

        private static float CqWarp(float c) => c <= 0f ? CqClock[0].y : c >= 1f ? CatcherThrowAnchor.Release * c : CqCurve(CqClock, c);

        /// <summary>収録の秒 → 割合（<see cref="CqWarp"/> の逆）。</summary>
        private static float CqUnwarp(float clip)
        {
            if (clip >= CatcherThrowAnchor.Release) return clip / CatcherThrowAnchor.Release;
            float lo = 0f, hi = 1f; for (int i = 0; i < 20; i++) { float m = (lo + hi) * 0.5f; if (CqWarp(m) < clip) lo = m; else hi = m; }
            return hi;
        }

        /// <summary>点を通る、行き過ぎない曲線（傾きは両隣の調和平均）。</summary>
        private static float CqCurve(Vector2[] k, float x)
        {
            int n = k.Length; if (x <= k[0].x) return k[0].y; if (x >= k[n - 1].x) return k[n - 1].y;
            int i = 1; while (x > k[i].x) i++;
            float S(int j) => (k[j].y - k[j - 1].y) / (k[j].x - k[j - 1].x);
            float M(int j) { if (j == 0) return S(1); if (j == n - 1) return S(n - 1); float p = S(j), q = S(j + 1); return p * q <= 0f ? 0f : 2f * p * q / (p + q); }
            float h = k[i].x - k[i - 1].x, u = (x - k[i - 1].x) / h, u2 = u * u, u3 = u2 * u;
            return (2f * u3 - 3f * u2 + 1f) * k[i - 1].y + (u3 - 2f * u2 + u) * h * M(i - 1) + (-2f * u3 + 3f * u2) * k[i].y + (u3 - u2) * h * M(i);
        }

        /// <summary>手の通り道（<paramref name="first"/> から始めて点をなめらかにつなぐ）。</summary>
        private static Vector3 CqPath(Vector4[] k, Vector3 first, float c)
        {
            Vector3 P(int j) => j <= 0 ? first : new Vector3(k[Mathf.Min(j, k.Length) - 1].y, k[Mathf.Min(j, k.Length) - 1].z, k[Mathf.Min(j, k.Length) - 1].w); float T(int j) => j <= 0 ? 0f : k[Mathf.Min(j, k.Length) - 1].x;
            if (c >= T(k.Length)) return P(k.Length); int i = 1; while (c > T(i)) i++;
            Vector3 M(int j) => j <= 0 || j >= k.Length ? Vector3.zero : (P(j + 1) - P(j - 1)) / (T(j + 1) - T(j - 1));
            float h = T(i) - T(i - 1), u = Mathf.Clamp01((c - T(i - 1)) / h), u2 = u * u, u3 = u2 * u;
            return (2f * u3 - 3f * u2 + 1f) * P(i - 1) + (u3 - 2f * u2 + u) * h * M(i - 1) + (-2f * u3 + 3f * u2) * P(i) + (u3 - u2) * h * M(i);
        }

        private static Vector3 CqLinear(Vector4[] k, float c)
        {
            if (c <= k[0].x) return new Vector3(k[0].y, k[0].z, k[0].w);
            for (int i = 1; i < k.Length; i++) if (c <= k[i].x) { var v = Vector4.Lerp(k[i - 1], k[i], Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(k[i - 1].x, k[i].x, c))); return new Vector3(v.y, v.z, v.w); }
            var e = k[k.Length - 1]; return new Vector3(e.y, e.z, e.w);
        }

        /// <summary>いま捕手が素早い送球の収録を流しているか。</summary>
        private bool CqRunning => _cq.On && _catcher?.Clip != null && _catcher.Clip.name == CatcherThrowAnchor.Clip;

        /// <summary>収録を進める量（<see cref="StepActor"/> から）。割合で進めて、収録の秒へ直す。</summary>
        private float CatcherQuickStep(float adv) => !CqRunning ? adv : CqWarp(CqUnwarp(_catcher.Time) + adv / CatcherThrowAnchor.Release) - _catcher.Time;

        /// <summary>投げ始め: 捕った姿勢（手・足・腰）を控えて、収録へつなぐ。収録に切り替える前に呼ぶ。捕手は左投げを作らない（<see cref="SetFielderHandedness"/>）ので、左右の反転は見ない。</summary>
        private void StartCatcherQuick(in FieldThrowEvent e, AnimationClip clip, float t)
        {
            var a = _catcher; _cq = default; if (a?.Animator == null || clip == null) return;
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b); var root = _root.transform; var at = StagePos(a);
            _cq.From = new Vector2(at.x, at.z); _cq.Yaw = e.Yaw; _cq.HipsY = root.InverseTransformPoint(B(HumanBodyBones.Hips).position).y - a.GroundY;
            _cq.FootR = root.InverseTransformPoint(B(HumanBodyBones.RightFoot).position); _cq.FootL = root.InverseTransformPoint(B(HumanBodyBones.LeftFoot).position);
            _cq.RotR = Quaternion.Inverse(root.rotation) * B(HumanBodyBones.RightFoot).rotation; _cq.RotL = Quaternion.Inverse(root.rotation) * B(HumanBodyBones.LeftFoot).rotation;
            _cq.HandR = CqFromShoulder(a, true); _cq.HandL = CqFromShoulder(a, false); _cq.Lean = TrunkLean(a, out float lean, out _) ? Mathf.Min(lean, CqLeanMaxDeg) : 0f; _cq.Mitt = FindCatcherMitt(); _cq.On = _cq.Used = true; _cqHips = Vector3.positiveInfinity;
            float c = (t - e.TStart) * e.Rate / e.Anchor.Release, fade = Mathf.Max(0f, CqFade - c) * e.Anchor.Release / Mathf.Max(1e-3f, e.Rate);
            // 収録の途中から入ると、そこまでに進んだ体の向きと位置まで乗る。置き場所は変えない
            var go = a.Go.transform; Vector3 pos = go.localPosition; Quaternion rot = go.localRotation;
            CrossfadeActorToClip(a, clip, CqWarp(c), e.Anchor.Release + ThrowFollowSeconds, fade); go.localPosition = pos; go.localRotation = rot;
        }

        /// <summary>胸の向き（右・上・前）。肩の線と背骨から取る。</summary>
        private static void CqChest(Actor a, out Vector3 x, out Vector3 y, out Vector3 z)
        {
            x = (a.Animator.GetBoneTransform(HumanBodyBones.RightUpperArm).position - a.Animator.GetBoneTransform(HumanBodyBones.LeftUpperArm).position).normalized;
            z = Vector3.Cross(x, a.Animator.GetBoneTransform(HumanBodyBones.Neck).position - a.Animator.GetBoneTransform(HumanBodyBones.Hips).position).normalized; y = Vector3.Cross(z, x);
        }

        private static float CqArmScale(Transform upper, Transform fore, Transform hand) => (Vector3.Distance(upper.position, fore.position) + Vector3.Distance(fore.position, hand.position)) / 0.50f;

        private static Vector3 CqFromShoulder(Actor a, bool right)
        {
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b); CqChest(a, out var x, out var y, out var z);
            Transform u = B(right ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm), f = B(right ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm), h = B(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            var d = (h.position - u.position) / CqArmScale(u, f, h); return new Vector3(Vector3.Dot(d, x) * (right ? 1f : -1f), Vector3.Dot(d, y), Vector3.Dot(d, z));
        }

        /// <summary>素早い送球の姿勢を仕上げる（毎コマ、位置を置いた後に呼ぶ。収録が書き直したコマにだけ当てる）。</summary>
        private void PoseCatcherQuick(float t)
        {
            if (!_cq.On) return; var a = _catcher; if (!CqRunning || a.Animator == null) { if (a?.Clip == null || a.Clip.name != CatcherThrowAnchor.Clip) _cq.On = false; return; }
            var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips); var spine = a.Animator.GetBoneTransform(HumanBodyBones.Spine);
            if (hips.localPosition == _cqHips && Mathf.Abs(Quaternion.Dot(spine.localRotation, _cqSpine)) > 0.9999999f) return;
            float c = CqUnwarp(a.Time);
            CqLegs(a, c); CqLean(a, c); CqArm(a, c, true); CqArm(a, c, false); CqLook(a, c);
            TurnSleeves(a); _cqHips = hips.localPosition; _cqSpine = spine.localRotation;
        }

        /// <summary>腰を低く保ち、両足を決めた所へ運ぶ。</summary>
        private void CqLegs(Actor a, float c)
        {
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b); var root = _root.transform; var hips = B(HumanBodyBones.Hips);
            Transform ru = B(HumanBodyBones.RightUpperLeg), rl = B(HumanBodyBones.RightLowerLeg), rf = B(HumanBodyBones.RightFoot), lu = B(HumanBodyBones.LeftUpperLeg), ll = B(HumanBodyBones.LeftLowerLeg), lf = B(HumanBodyBones.LeftFoot);
            Vector3 rp = root.InverseTransformPoint(rf.position), lp = root.InverseTransformPoint(lf.position); Quaternion rr = Quaternion.Inverse(root.rotation) * rf.rotation, lr = Quaternion.Inverse(root.rotation) * lf.rotation;
            float ground = a.GroundY + a.AnkleOffset, y = root.InverseTransformPoint(hips.position).y - a.GroundY, cap = c < CqHips[0].x ? Mathf.Lerp(_cq.HipsY, CqHips[0].y, Mathf.SmoothStep(0f, 1f, c / CqHips[0].x)) : CqCurve(CqHips, c);
            if (c < CqHips[CqHips.Length - 1].x && y > cap) hips.position += root.up * (cap - y);

            Vector3 At(Vector2 p) { var q = _cq.From + HtTurn(p, _cq.Yaw); return new Vector3(q.x, ground, q.y); }
            Vector3 Move(Vector3 from, Vector3 to, float u) { float s = Mathf.SmoothStep(0f, 1f, u); var p = Vector3.Lerp(from, to, s); p.y += CqFootLiftM * Mathf.Sin(Mathf.PI * s); return p; }
            float pu = Mathf.InverseLerp(CqPivot0, CqPivot1, c), su = Mathf.InverseLerp(CqStride0, CqStride1, c), pOut = Ssr(0.86f, 1.02f, c), sOut = Ssr(1.0f, 1.25f, c);
            var fwd = hips.rotation * Vector3.forward;
            void Put(Transform u, Transform l, Transform f, Vector3 p, Quaternion r) { DuelIk.TwoBoneIk(u, l, f, root.TransformPoint(p), 0f, null, fwd); f.rotation = root.rotation * r; }
            Put(ru, rl, rf, Vector3.Lerp(Move(_cq.FootR, At(CqPivotAt), pu), rp, pOut), Quaternion.Slerp(_cq.RotR, rr, Mathf.SmoothStep(0f, 1f, pu)));
            Put(lu, ll, lf, Vector3.Lerp(Move(_cq.FootL, At(CqStrideAt), su), lp, sOut), Quaternion.Slerp(_cq.RotL, lr, Mathf.SmoothStep(0f, 1f, su)));
        }

        /// <summary>上体: 捕ったときの前かがみから、横を向きながら少しずつ起こす（拾った低い姿勢から1コマで起き上がらない）。</summary>
        private void CqLean(Actor a, float c)
        {
            float want = _cq.Lean * (1f - Ssr(0f, CqLeanOut, c)); if (want <= 0f || !TrunkLean(a, out float lean, out var side) || lean >= want) return;
            RotateBone(a, HumanBodyBones.Spine, side, (want - lean) * 0.5f); RotateBone(a, HumanBodyBones.Chest, side, (want - lean) * 0.5f);
        }

        /// <summary>腕: 手を通り道へ運び、ひじの向きも決める。終わりは収録の腕へ返す。</summary>
        private void CqArm(Actor a, float c, bool right)
        {
            var o = right ? CqThrowOut : CqMittOut; float w = 1f - Ssr(o.x, o.y, c); if (w <= 0f) return; Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b); CqChest(a, out var x, out var y, out var z); if (!right) x = -x;
            Transform u = B(right ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm), f = B(right ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm), h = B(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            Vector3 W(Vector3 v) => x * v.x + y * v.y + z * v.z; var to = u.position + W(CqPath(right ? CqThrowHand : CqMittHand, right ? _cq.HandR : _cq.HandL, c)) * CqArmScale(u, f, h);
            var pole = W(CqLinear(right ? CqThrowElbow : CqMittElbow, c)).normalized;
            DuelIk.TwoBoneIk(u, f, h, Vector3.Lerp(h.position, to, w), 0f, Vector3.Slerp((f.position - u.position).normalized, pole, w));
        }

        /// <summary>顔は、捕ったらすぐ投げる塁を見る。</summary>
        private void CqLook(Actor a, float c)
        {
            float w = Ssr(0f, 0.25f, c) * (1f - Ssr(1.1f, 1.4f, c)); if (w <= 0f) return;
            var d = HtTurn(new Vector2(0f, 1f), _cq.Yaw); TurnHeadTo(a, _root.transform.TransformDirection(new Vector3(d.x, 0.02f, d.y)).normalized, w);
        }

        /// <summary>球の場所（ステージの座標）: 握り替えるまではミットの中、そのあとは投げる手の中。</summary>
        private Vector3 CatcherQuickBall(Vector3 hand)
        {
            if (!CqRunning || _cq.Mitt == null) return hand; float w = Ssr(CqTake0, CqTake1, CqUnwarp(_catcher.Time));
            return w >= 1f ? hand : Vector3.Lerp(_root.transform.InverseTransformPoint(_cq.Mitt.TransformPoint(MittPocketBallLocal)), hand, w);
        }

        /// <summary>【テスト用】捕手の骨と、ミットのくぼみの場所（ステージの座標）。</summary>
        internal Vector3 CatcherBoneForTest(HumanBodyBones b) => _root.transform.InverseTransformPoint(_catcher.Animator.GetBoneTransform(b).position);
        internal Vector3 CatcherMittPocketForTest => _root.transform.InverseTransformPoint(FindCatcherMitt().TransformPoint(MittPocketBallLocal));
    }
}
