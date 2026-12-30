using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// トップの形と、そこへ入る途中の動き（design-18 §4.5-㊽）。トップは <see cref="SwingTopAxis"/> と <see cref="SwingTopGrip"/> が組む。
    /// 振り出しでは手を収録の位置へ戻すので、当たる瞬間の手・バット・球はどの動かし方でも同じ。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        internal struct LoadPose
        {
            /// <summary>トップのバットの仰角と、投手側から背中側へ回す角度[度]。前の腕の伸び（1で伸び切り）。</summary>
            public float Elev, Wrap, Reach;
            /// <summary>トップで握りを上げる量[m]。</summary>
            public float Raise;
            /// <summary>途中で握りを下げる量[m]と、そのときバットの先を投手側へ倒す角度[度]。</summary>
            public float Drop, Tip;
            /// <summary>途中でバットの先を回す大きさ[度]。</summary>
            public float Loop;
            /// <summary>トップへ入り始め・入り切り[クリップ秒]。</summary>
            public float From, Full;
        }

        internal static LoadPose LoadPoseOf(BatterLoadKind kind) => kind switch
        {
            BatterLoadKind.Hitch => new LoadPose { Elev = 45f, Wrap = 34f, Reach = 0.93f, Drop = 0.17f, Tip = 22f, From = 0.30f, Full = 0.66f },
            BatterLoadKind.Quiet => new LoadPose { Elev = 66f, Wrap = 75f, Reach = 0.80f, From = 0.24f, Full = 0.70f },
            BatterLoadKind.HighLift => new LoadPose { Elev = 52f, Wrap = 30f, Reach = 0.90f, Raise = 0.15f, From = 0.14f, Full = 0.60f },
            BatterLoadKind.Loop => new LoadPose { Elev = 42f, Wrap = 36f, Reach = 0.93f, Loop = 34f, From = 0.26f, Full = 0.66f },
            BatterLoadKind.Wrap => new LoadPose { Elev = 22f, Wrap = 52f, Reach = 0.95f, Raise = 0.04f, From = 0.16f, Full = 0.62f },
            _ => new LoadPose { Elev = SwingTopBatElevDeg, Wrap = SwingTopBatWrapDeg, Reach = SwingTopLeadReach, From = SwingTopFrom, Full = SwingTopFull },
        };

        private LoadPose _load = LoadPoseOf(BatterLoadKind.Standard); private BatterLoadKind _loadKind;

        /// <summary>いまの打者の、トップへの入り方。構えとセットなので、<see cref="Stance"/> を入れると決まる（単独で変えるのは見比べと検査だけ）。</summary>
        internal BatterLoadKind Load { get => _loadKind; set { _loadKind = value; _load = LoadPoseOf(value); } }

        private const float LoadBumpFrom = 0.08f, LoadBumpTop = 0.32f, LoadBumpHold = 0.36f, LoadBumpTo = 0.68f;

        /// <summary>途中の下げの効き（0..1）。足上げの収録の間だけ。</summary>
        private float LoadBump() => _batter.Clip != _swingMissClip ? 0f : Ssr(LoadBumpFrom, LoadBumpTop, _batter.Time) * (1f - Ssr(LoadBumpHold, LoadBumpTo, _batter.Time));

        /// <summary>途中の動きをバットの向きへ足す。</summary>
        private Vector3 LoadAxis(Vector3 axis)
        {
            float bump = LoadBump(); if (bump <= 0.001f || (_load.Tip == 0f && _load.Loop == 0f)) return axis;
            var root = _root.transform; Vector3 mound = root.forward, plate = root.right * -BatterBack;
            if (_load.Tip != 0f) axis = Quaternion.AngleAxis(_load.Tip * bump, Vector3.Cross(Vector3.up, mound)) * axis;
            if (_load.Loop != 0f)
            {
                // 投手側 → 本塁側 → 捕手側と回して、頭の上へ
                float a = 2f * Mathf.PI * Mathf.InverseLerp(LoadBumpFrom, LoadBumpTo, _batter.Time); var lean = mound * Mathf.Sin(a) + plate * (0.5f - 0.5f * Mathf.Cos(a));
                axis = (axis + lean * Mathf.Tan(_load.Loop * Mathf.Deg2Rad) * bump).normalized;
            }
            return axis.normalized;
        }

        private Vector3 _loadShift;   // このコマで握りを上げ下げした量（ワールド）。手も同じだけ動かす

        /// <summary>トップの高さと途中の下げを、握りの場所へ足す（w=トップの効き）。</summary>
        private Vector3 LoadGrip(Vector3 grip, float w)
        {
            _loadShift = Vector3.up * (_load.Raise * w) + (Vector3.down * _load.Drop - _root.transform.forward * (_load.Drop * 0.15f)) * LoadBump();
            return grip + _loadShift;
        }

        /// <summary>上げ下げしたぶん、両手をバットと一緒に動かす。手を置いたままだと、握り直し（<see cref="ApplyBatGrip"/>）が手をバットの上で滑らせる。</summary>
        private void CarryHandsWithLoad()
        {
            var by = _loadShift; _loadShift = Vector3.zero; if (by.sqrMagnitude < 1e-8f) return;
            var an = _batter.Animator;
            for (int k = 0; k < 2; k++)
            {
                var upper = an.GetBoneTransform(k == 0 ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm); var fore = an.GetBoneTransform(k == 0 ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm); var hand = an.GetBoneTransform(k == 0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                var rot = hand.rotation; DuelIk.TwoBoneIk(upper, fore, hand, hand.position + by, 0f, (fore.position - upper.position).normalized); hand.rotation = rot;
            }
        }
    }
}
