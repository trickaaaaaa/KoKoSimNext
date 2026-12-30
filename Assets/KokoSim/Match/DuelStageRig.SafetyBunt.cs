using UnityEngine;

namespace KokoSim.Unity.Match
{
    // セーフティバントの形（送りバントとは別の絵）。
    // 送りバントは早くから腰を落として正面を向くが、セーフティは奇襲＝球が離れるころにすっとバットを出し、当てながら一塁へ走り出す。
    public sealed partial class DuelStageRig
    {
        /// <summary>いまの構えがセーフティか（送りバント・スクイズの構えと、足腰の形と当てた後が違う）。</summary>
        private bool _buntSafety;
        // 当てるときの体（オーナーのお手本の写真・2026-12-31）。向きと長さはステージの座標（x=一塁側 y=上 z=投手側）。
        //  右打者: 右足を三塁側の斜め後ろへ引いて腰を落とし、左ひざに体重を乗せる。右足→左足の線が一塁を向くので、引いた足がそのまま1歩目になる
        //  左打者: 腰から一塁のほうへ向けて体を倒し、捕手側の足をもう出し始めている。腕とバットだけを本塁側に残す
        private struct SafetyForm
        {
            /// <summary>構えたときと、当てるときの腰の動き[m]。</summary>
            public Vector3 HipsReady, HipsHit;
            /// <summary>体を一塁のほうへ回す角度・倒す角度[度]と、倒す方向。</summary>
            public float TurnReady, TurnHit, LeanReady, LeanHit; public Vector3 LeanTo;
            /// <summary>捕手側の足の動き[m]と、かかとを上げる角度[度]。<see cref="FromFrontFoot"/> なら、動きでなく、踏んでいる足から見た場所（横と前後）。</summary>
            public bool FromFrontFoot;
            /// <summary>送りバントより、さらに本塁へ近づいて立つ量[m]。体を一塁側へ倒しても、腕が球に届くように。</summary>
            public float StandCloser;
            public Vector3 BackFootReady, BackFootHit; public float HeelReady, HeelHit;
            /// <summary>回した腰に対して、胸を投手のほうへ残す割合。</summary>
            public float ChestStays;
            /// <summary>当てるときに、バットの先を下げる角度と、先を捕手のほうへ向ける角度[度]（グリップが胸の前に来る）。</summary>
            public float DroopHit, BatBackHit;
        }

        private static readonly SafetyForm SafetyRight = new()
        {
            HipsReady = new(-0.12f, 0.03f, 0.04f), HipsHit = new(-0.08f, 0.01f, 0.12f), TurnReady = 6f, TurnHit = 12f, LeanReady = 2f, LeanHit = 13f, LeanTo = new(0.7f, 0f, 1f),
            FromFrontFoot = true, BackFootReady = new(-0.35f, 0.03f, -0.46f), BackFootHit = new(-0.37f, 0.035f, -0.47f), HeelReady = 18f, HeelHit = 34f, ChestStays = 0.35f,
        };
        private static readonly SafetyForm SafetyLeft = new()
        {
            HipsReady = new(0.13f, 0.10f, 0.00f), HipsHit = new(0.34f, 0.05f, 0.24f), TurnReady = 6f, TurnHit = 48f, LeanReady = 0f, LeanHit = 18f, LeanTo = new(1f, 0f, 1f),
            BackFootReady = Vector3.zero, BackFootHit = new(0.08f, 0.10f, 0.30f), HeelReady = 0f, HeelHit = 30f, ChestStays = 0.8f, DroopHit = 14f, BatBackHit = 45f, StandCloser = 0.15f,
        };

        /// <summary>高い球で、上体を起こす角度[度]と腰を上げる量[m]。</summary>
        private const float SafetyStandUpDeg = 27f, SafetyStandUpM = 0.09f;

        private SafetyForm Safety => _batter.Mirrored ? SafetyLeft : SafetyRight;

        /// <summary>当てる形への進み（0=構えた所 1=当てる所）。見送る球では途中でやめる。</summary>
        private float SafetyGo()
        {
            if (_buntAim == BuntAim.None || _buntAimSeconds <= 0f) return 0f;
            float t = _ballT >= 0f ? _ballT : _buntAimSeconds; return Ssr(0.25f * _buntAimSeconds, _buntAimSeconds, t) * (_buntAim == BuntAim.Take ? 0.35f : 1f);
        }

        /// <summary>セーフティの足腰。バントの構えの骨（両足をそろえて正面）から、腰・足・頭を動かす。手はこの後でバットへ置く。</summary>
        private void PoseSafetyBody()
        {
            var f = Safety; float go = SafetyGo(); var root = _root.transform; var an = _batter.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            Transform hips = B(HumanBodyBones.Hips), spine = B(HumanBodyBones.Spine), head = B(HumanBodyBones.Head), lf = B(HumanBodyBones.LeftFoot), rf = B(HumanBodyBones.RightFoot);
            Vector3 plant = lf.position, back = rf.position; Quaternion plantR = lf.rotation, backR = rf.rotation, look = head.rotation;
            float turn = Mathf.Lerp(f.TurnReady, f.TurnHit, go); var lean = Quaternion.AngleAxis(Mathf.Lerp(f.LeanReady, f.LeanHit, go), root.TransformDirection(Vector3.Cross(Vector3.up, f.LeanTo.normalized)));
            float high = Mathf.InverseLerp(0.60f, 1.05f, _buntAimAt.y) * go;   // 高い球は体を起こして当てる（前かがみのまま手だけ上げると、手が顔を越え、腕が胸に入る）
            lean = Quaternion.AngleAxis(-SafetyStandUpDeg * high, root.right) * lean;
            hips.position += root.TransformVector(Vector3.Lerp(f.HipsReady, f.HipsHit, go) + Vector3.up * (SafetyStandUpM * high));
            hips.rotation = lean * Quaternion.AngleAxis(turn, Vector3.up) * hips.rotation;
            if (spine != null) spine.rotation = Quaternion.AngleAxis(-f.ChestStays * turn, Vector3.up) * spine.rotation;   // 胸は投手のほうへ残す（腰と同じだけ回すと、バットを持つ腕が胸を通り抜ける）
            head.rotation = Quaternion.AngleAxis(-0.3f * turn, Vector3.up) * look;   // 顔は球のほうへ残す
            // 投手側の足は踏んだまま向きだけ付いていく。捕手側の足は引く（右）・出し始める（左）
            DuelIk.TwoBoneIk(B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.LeftLowerLeg), lf, plant, 0f); lf.rotation = Quaternion.AngleAxis(0.5f * turn, Vector3.up) * plantR;
            var move = Vector3.Lerp(f.BackFootReady, f.BackFootHit, go); var at = (f.FromFrontFoot ? new Vector3(plant.x, back.y, plant.z) : back) + root.TransformVector(move); var swung = Quaternion.AngleAxis(0.8f * turn, Vector3.up) * backR;
            DuelIk.TwoBoneIk(B(HumanBodyBones.RightUpperLeg), B(HumanBodyBones.RightLowerLeg), rf, at, 0f); rf.rotation = swung;
            var toe = B(HumanBodyBones.RightToes); var ahead = toe != null ? Vector3.ProjectOnPlane(toe.position - rf.position, Vector3.up).normalized : root.forward;
            rf.rotation = Quaternion.AngleAxis(Mathf.Lerp(f.HeelReady, f.HeelHit, go), Vector3.Cross(Vector3.up, ahead)) * swung;
        }

        /// <summary>打席から一塁への向き（ステージの向き。左右どちらの打席からも同じ）。</summary>
        private static Vector3 ToFirst() => new Vector3(1f, 0f, 1f).normalized;

        /// <summary>打つ構えからバットを出す途中と、ファウルのあと体を起こす途中で、胸の前へふくらませる量[m]（まっすぐ動かすと、前腕が胸に埋まる）。<paramref name="k"/> はつなぎの残り（1→0）。</summary>
        private Vector3 SafetyBatRound(float k) => _buntSafety && (_batter.Clip == _buntLoopClip || _batter.Clip == _buntMissClip) ? _root.transform.forward * ((_batter.Clip == _buntMissClip ? 0.14f : 0.10f) * 4f * k * (1f - k)) : Vector3.zero;

        // ---- 当てたあとの走り出し ----
        private const float BuntRunTo = 1.80f, BuntRunSpeed = 0.88f, BuntRunBlend = 0.22f;
        /// <summary>収録の走り出しを始める所[クリップ秒]。当てた形の足（捕手側の足がどこまで出ているか）に合わせる。</summary>
        private const float BuntRunFromRight = 0.44f, BuntRunFromLeft = 0.55f;
        /// <summary>バットを離す時と、握り直しにかける時間（走り出してから[秒]）、離すときに外へ逃がす速さ[m/s]、引く間に持つ手を体から離す量[m]。</summary>
        private const float BatReleaseAt = 0.26f, BatTurnSeconds = 0.20f, BatAwaySpeed = 0.7f, BatClearRightM = 0.12f, BatClearLeftM = 0.20f;
        private float _buntRunT, _batDropT = -1f; private Vector3 _batDropP, _batDropV, _batHandWas, _batHoldOff; private Quaternion _batDropR;

        /// <summary>当てたあと、一塁へ走り出しているか（バットは <see cref="RunWithBat"/> が置く）。</summary>
        private bool RunningToFirst => _batter != null && _batter.Clip != null && _batter.Clip == _buntHitClip && _batter.Go.activeSelf;

        private void StartBuntRun()
        {
            _buntRunT = 0f; _batDropT = -1f; _batHoldNew = true;
            EaseBuntInto(_buntHitClip, _batter.Mirrored ? BuntRunFromLeft : BuntRunFromRight, BuntRunTo, BuntWatchHoldSeconds, BuntRunBlend);
        }

        /// <summary>走り出しながら体を一塁（どちらの打席からも約45度）へ回す[度]。収録は27度のほうへ走る。左打者は鏡写しで三塁のほうへ走ってしまうので、大きく回す（鏡の中の向き）。</summary>
        private float BuntRunTurn() => _batter.Mirrored ? -Mathf.Lerp(41f, 72f, Ssr(0f, 0.30f, _buntRunT)) : Mathf.Lerp(10f, 18f, Ssr(0f, 0.35f, _buntRunT));

        /// <summary>
        /// 走り出しのバット。上の手（バットの真ん中寄りを持つ手）で握ったまま一歩出て、腕の振りで離し、重さで落として寝かせる。
        /// 下の手（グリップの端）で持つと、右打者ではバットが走る先に横たわり、体が通り抜ける。骨を混ぜ終えた後に呼ぶ。
        /// </summary>
        private void RunWithBat(bool fresh = false)
        {
            if (!RunningToFirst || _bat == null || _batter.Animator == null || _standingPreview) { _batDropT = -1f; return; }
            bool posed = fresh || _batter.PoseAdvanced; var an = _batter.Animator; var root = _root.transform; float half = Mathf.Max(0.1f, _cal.BatLengthM) * 0.5f;
            var hand = an.GetBoneTransform(HumanBodyBones.RightHand);
            if (posed)
            {   // バットを引く間は、持つ手を体から離す（収録の手は腰をかすめるので、グリップの側が胴に入る）
                Transform upper = an.GetBoneTransform(HumanBodyBones.RightUpperArm), lower = an.GetBoneTransform(HumanBodyBones.RightLowerArm); var turned = hand.rotation;
                float open = Ssr(0f, 0.10f, _buntRunT) * (1f - Ssr(0.16f, BatReleaseAt + 0.04f, _buntRunT));
                DuelIk.TwoBoneIk(upper, lower, hand, hand.position + root.TransformVector(AwayFromRun() * ((_batter.Mirrored ? BatClearLeftM : BatClearRightM) * open)), 0f, (lower.position - upper.position).normalized); hand.rotation = turned;
            }
            var fist = HandCenter(hand, an.GetBoneTransform(HumanBodyBones.RightMiddleProximal), FistGripT);
            float held = 1f - Ssr(BatReleaseAt, BatReleaseAt + 0.10f, _buntRunT);
            if (posed && held > 0f) DuelBatterPose.FixFingers(an, false, held * Ssr(0f, BatTurnSeconds, _buntRunT));
            _bat.SetActive(true);
            if (_buntRunT < BatReleaseAt)
            {
                if (!posed) return;
                _batDropT = -1f; float k = Ssr(0f, BatTurnSeconds, _buntRunT), along = _finHandOnBat[1].y; var from = root.rotation * _finBatR * Vector3.up;
                var thumb = (an.GetBoneTransform(HumanBodyBones.RightIndexProximal).position - an.GetBoneTransform(HumanBodyBones.RightLittleProximal).position).normalized;
                if (_batHoldNew) { _batHoldNew = false; _batHoldOff = root.InverseTransformVector(root.TransformPoint(_finBatP) - (fist - from * along)); _batHandWas = root.InverseTransformPoint(fist); }
                // 先に先端を下げて、グリップを胸の前へ起こす。横に向けたまま手を引くとグリップの側が腹を、下げる方角が悪いと先端が踏み出す脚を、グリップが持つ腕を通り抜ける（方角は9コースのすき間を測って決めた）
                var hang = (Vector3.down * (_batter.Mirrored ? 0.92f : 0.30f) + root.TransformDirection(Quaternion.Euler(0f, _batter.Mirrored ? 180f : 148f, 0f) * Vector3.forward) * 0.81f).normalized;
                var axis = Vector3.Slerp(Vector3.Slerp(from, hang, Ssr(0f, 0.11f, _buntRunT)), thumb, Ssr(0.08f, BatTurnSeconds + 0.02f, _buntRunT)).normalized;   // 親指の側へバットの先が出る
                _bat.transform.SetPositionAndRotation(fist - axis * along + root.TransformVector(_batHoldOff) * (1f - k), Quaternion.FromToRotation(Vector3.up, axis));
                var at = root.InverseTransformPoint(fist); _batDropV = Vector3.ClampMagnitude((at - _batHandWas) * PoseFps, 2.5f); _batHandWas = at;
                return;
            }
            if (_batDropT < 0f) { _batDropP = root.InverseTransformPoint(_bat.transform.position); _batDropR = Quaternion.Inverse(root.rotation) * _bat.transform.rotation; _batDropV = Vector3.ProjectOnPlane(_batDropV, Vector3.up) * 0.5f + AwayFromRun() * BatAwaySpeed; }
            _batDropT = _buntRunT - BatReleaseAt; float fall = Mathf.Sqrt(Mathf.Max(0.01f, 2f * (_batDropP.y - GroundBatHeightM) / 9.8f)), t = Mathf.Min(_batDropT, fall); var up = (_batDropR * Vector3.up).normalized;
            var way = Vector3.Slerp(up, Vector3.ProjectOnPlane(up, Vector3.up).normalized, Ssr(0f, 1.2f * fall, _batDropT)).normalized; var p = _batDropP + _batDropV * t;
            p.y = Mathf.Max(_batDropP.y - 4.9f * _batDropT * _batDropT, GroundBatHeightM + half * Mathf.Abs(way.y));   // 先が先に着いて、そこから寝る
            _bat.transform.SetPositionAndRotation(root.TransformPoint(p), root.rotation * Quaternion.FromToRotation(Vector3.up, way));
        }
        private bool _batHoldNew;

        /// <summary>一塁への道から見て、バットを持つ手の側（ステージの向き）。</summary>
        private Vector3 AwayFromRun() => new Vector3(1f, 0f, -1f).normalized * (_batter.Mirrored ? -1f : 1f);

        /// <summary>検査用: 走り出しのあいだ、バットの芯と脚・胴の骨との一番近い距離[m]。<paramref name="arm"/> はグリップの側と、持つ腕（手首のそばは除く）の骨。走り出していなければ負。</summary>
        internal float RunBatToBodyForTest(out float arm)
        {
            arm = 9f; if (!RunningToFirst) return -1f;
            var an = _batter.Animator; Vector3 B(HumanBodyBones b) => an.GetBoneTransform(b).position; var bat = _bat.transform; float half = Mathf.Max(0.1f, _cal.BatLengthM) * 0.5f, near = 9f;
            void Bone(Vector3 a, Vector3 b) { for (int i = 0; i <= 24; i++) for (int j = 0; j <= 12; j++) near = Mathf.Min(near, Vector3.Distance(bat.position + bat.up * Mathf.Lerp(-half, half, i / 24f), Vector3.Lerp(a, b, j / 12f))); }
            Bone(B(HumanBodyBones.Hips), B(HumanBodyBones.Neck));
            Bone(B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.LeftLowerLeg)); Bone(B(HumanBodyBones.LeftLowerLeg), B(HumanBodyBones.LeftFoot));
            Bone(B(HumanBodyBones.RightUpperLeg), B(HumanBodyBones.RightLowerLeg)); Bone(B(HumanBodyBones.RightLowerLeg), B(HumanBodyBones.RightFoot));
            Vector3 hand = B(HumanBodyBones.RightHand), elbow = B(HumanBodyBones.RightLowerArm), shoulder = B(HumanBodyBones.RightUpperArm); float grip = Vector3.Dot(hand - bat.position, bat.up) - 0.12f;
            for (int i = 0; i <= 16; i++) for (int j = 0; j <= 16; j++)
            {
                var on = bat.position + bat.up * Mathf.Lerp(-half, grip, i / 16f); arm = Mathf.Min(arm, Vector3.Distance(on, Vector3.Lerp(shoulder, elbow, j / 16f)), Vector3.Distance(on, Vector3.Lerp(elbow, hand, 0.6f * j / 16f)));
            }
            return near;
        }
    }
}
