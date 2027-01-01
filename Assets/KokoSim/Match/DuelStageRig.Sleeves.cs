using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 肩から腕が動いて見えるようにする（design-18 §3.5.1d・オーナー指摘 2027-01-01「肩の先に腕が生えて、この中で動いてるように見える」）。
    ///
    /// <para>① 袖の付け根のねじれ: 腕は軸のまわりにも回る（打者の前の腕は当たる瞬間に約80度・投手は約50度）。二の腕の骨がそのまま布を回すと、
    /// 付け根が雑巾のように絞られて段になる。素体の二の腕には付け根用の骨（<c>ArmRoll</c>）が入っているが、収録は動かさないので、
    /// ここでねじれの分だけ逆へ回す。布は腕の向きに付いていき、ねじれだけが袖口へ向けて少しずつ増える。全員に効く。</para>
    ///
    /// <para>② 投手の肩: 収録は、腕が真横の近くまで上がっても鎖骨が下がったままで、球を離す直前にやっと上がる。腕の上がりに合わせて鎖骨も上げる。
    /// 腕の向きは変えない＝腕は肩と一緒に少し上がるだけ。球を離す頃には収録の鎖骨が追い付いているので、離す場所は変わらない。</para>
    ///
    /// <para>③ 投げる肩の回旋（しなり）: 収録は、前腕が真上を向いた所（外旋 約95度）で止まり、そのまま前へ振られる。実際の投手は、振り出す直前に
    /// 前腕が背中側へ 160〜180度近くまで倒れ込み、そこから一気に内へ回って球を離す（オーナー指摘 2027-01-01「投げる時、肩が回旋してなくない？」）。
    /// 足りない分だけ二の腕を軸のまわりに回し、球を離す瞬間には戻す。</para>
    ///
    /// <para>④ ひじが背中側に入りすぎない: 収録は、ひじが両肩を結ぶ線より約50度も背中側に残ったまま振り出す。肩を壊しそうな投げ方に見える
    /// （オーナー指摘 2027-01-01）。実際の投手は、足が着くころで20度前後、しなりの瞬間にはほぼ線の上。そこまで前へ出す。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>二の腕のねじれのうち、袖の付け根で戻す割合と、回してよい上限[度]。</summary>
        private const float SleeveUntwist = 0.9f, SleeveUntwistMaxDeg = 110f;

        /// <summary>比較・検査用: 袖のねじれを戻さない／投手の肩を上げない。</summary>
        internal static bool SleeveUntwistOff, PitcherShoulderOff;

        /// <summary>袖の付け根の骨を、いまの二の腕のねじれに合わせて回す。骨を書き直した後に呼ぶ（毎回、元の向きから決め直す＝何度呼んでもよい）。</summary>
        private static void TurnSleeves(Actor a)
        {
            if (a == null || a.Go == null || a.Animator == null || !a.Animator.isHuman) return;
            if (!a.ArmsFound) { a.ArmR = WpFindArm(a, false); a.ArmL = WpFindArm(a, true); a.ArmsFound = true; }
            Turn(a.ArmR); Turn(a.ArmL);

            static void Turn(WpArm arm)
            {
                if (arm == null || !arm.Ready || arm.SleeveRoll == null) return;
                float back = SleeveUntwistOff ? 0f : SleeveTwistBack(arm);
                arm.SleeveRoll.localRotation = Quaternion.AngleAxis(Mathf.Clamp(back * SleeveUntwist, -SleeveUntwistMaxDeg, SleeveUntwistMaxDeg), arm.ArmAxis) * arm.SleeveRollHome;
            }
        }

        /// <summary>素立ちから振っただけの向きへ戻すのに要る、二の腕の軸まわりの回転[度]。</summary>
        private static float SleeveTwistBack(WpArm arm) => WpTwistBack(arm.ArmBind, WpFromClavicle(arm) * arm.Upper.localRotation, arm.ArmAxis, out _);

        /// <summary>検査用: 二の腕のねじれ[度]と、そのうち袖の付け根に残る分[度]。袖の付け根の骨の無い素体では null。</summary>
        internal (float Arm, float Sleeve)? SleeveTwistForTest(bool batter, bool left)
        {
            var a = batter ? _batter : _pitcher; TurnSleeves(a); var arm = left ? a?.ArmL : a?.ArmR;
            if (arm == null || !arm.Ready || arm.SleeveRoll == null) return null;
            float back = SleeveTwistBack(arm); var turned = arm.SleeveRoll.localRotation * Quaternion.Inverse(arm.SleeveRollHome);
            float undone = Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(Vector3.Dot(new Vector3(turned.x, turned.y, turned.z), arm.ArmAxis), turned.w) * Mathf.Rad2Deg);
            return (-back, undone - back);
        }

        // ── 投手の肩 ──

        /// <summary>
        /// 腕の上がり[度]（0＝真下・90＝真横）→ 素立ちから鎖骨を上げる角度[度]。腕を下ろしているときは収録と同じ高さ（−15度）、
        /// 真横で+10度、頭の上へ伸ばすと+20度。収録が球を離すころに届く高さ（+17度）とつながる。
        /// </summary>
        internal static float ShoulderRiseFor(float armDeg)
            => -15f + 25f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(30f, 90f, armDeg)) + 10f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(90f, 130f, armDeg));

        /// <summary>足りない角度がこれより小さいうちは、ほとんど上げない[度]。</summary>
        private const float ShoulderEaseDeg = 3f;

        private ShoulderRest _shoulderR, _shoulderL;

        /// <summary>素立ちでの鎖骨の向きと、胸の骨から見た体の上・前。</summary>
        private sealed class ShoulderRest
        {
            public Transform Chest, Clavicle, Upper, Fore, Hand;
            public Vector3 Up, Front, Out;   // 胸の骨から見た、体の上・前・その腕の側
            public Vector3 UpperAxis, ForeAxis;   // 二の腕の骨から見たひじの向き・前腕の骨から見た手の向き
            public float RestDeg;        // 素立ちの鎖骨の上がり[度]
        }

        private static ShoulderRest FindShoulder(Actor who, bool left)
        {
            var an = who.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            var s = new ShoulderRest
            {
                Clavicle = B(left ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder), Upper = B(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm),
                Fore = B(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm), Hand = B(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand),
            };
            var other = B(left ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm); var hips = B(HumanBodyBones.Hips);
            if (s.Clavicle == null || s.Upper == null || s.Fore == null || s.Hand == null || other == null || hips == null) return new ShoulderRest();
            s.Chest = s.Clavicle.parent; s.UpperAxis = s.Upper.InverseTransformPoint(s.Fore.position).normalized; s.ForeAxis = s.Fore.InverseTransformPoint(s.Hand.position).normalized;
            foreach (var sk in who.Go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (sk.sharedMesh == null) continue;
                int At(Transform t) => System.Array.IndexOf(sk.bones, t); int ic = At(s.Chest), il = At(s.Clavicle), iu = At(s.Upper), io = At(other), ih = At(hips);
                if (ic < 0 || il < 0 || iu < 0 || io < 0 || ih < 0) continue;
                var bp = sk.sharedMesh.bindposes; Vector3 P(int b) => bp[b].inverse.MultiplyPoint3x4(Vector3.zero); var toChest = bp[ic];
                var side = (P(iu) - P(io)).normalized; var up = Vector3.ProjectOnPlane(P(ic) - P(ih), side).normalized; var collar = (P(iu) - P(il)).normalized;
                s.Up = toChest.MultiplyVector(up).normalized; s.Front = toChest.MultiplyVector(Vector3.Cross(side, up) * (left ? -1f : 1f)).normalized; s.Out = toChest.MultiplyVector(side).normalized;
                s.RestDeg = Mathf.Asin(Mathf.Clamp(Vector3.Dot(collar, up), -1f, 1f)) * Mathf.Rad2Deg;
                return s;
            }
            s.Chest = null;
            return s;
        }

        /// <summary>投げている間、腕の上がりに見合うところまで鎖骨を上げる（下げはしない）。二の腕から先の向きは変えない。</summary>
        private void RaisePitcherShoulders()
        {
            if (PitcherShoulderOff || _pitcher?.Animator == null || _pitcher.Clip != _pitchClip) return;
            RaiseShoulder(_shoulderR ??= FindShoulder(_pitcher, false));
            RaiseShoulder(_shoulderL ??= FindShoulder(_pitcher, true));
        }

        /// <summary>比較・検査用: ひじが背中側に入るのを止めない。</summary>
        internal static bool PitcherElbowBehindOff;

        /// <summary>ひじが背中側に入ってよい角度[度]（両肩を結ぶ線の上＝0・背中側が負）。腕を引く間は25度まで、足が着くころ20度まで、しなりの瞬間からは線の上。</summary>
        internal static float ElbowBehindLimit(float sinceRelease)
            => Mathf.Lerp(-25f, -20f, Mathf.InverseLerp(-0.25f, -0.11f, sinceRelease)) + 20f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.13f, -0.045f, sinceRelease));

        /// <summary>限度の近くで、なめらかに効き始める幅[度]。</summary>
        private const float ElbowBehindEaseDeg = 8f;

        /// <summary>投げる腕のひじが、限度より背中側に入っていたら、体の縦の軸のまわりに前へ出す。腕を下ろしている間は効かせない（向きが決まらない）。</summary>
        private void KeepElbowFromBehind()
        {
            if (PitcherElbowBehindOff || PitcherShoulderOff || _pitcher?.Animator == null || _pitcher.Clip != _pitchClip) return;
            var s = _shoulderR ??= FindShoulder(_pitcher, false);
            if (s.Chest == null || ElbowBehind(s) is not { } at) return;
            float limit = ElbowBehindLimit(_pitcher.Time - BallReleaseClipTime), over = limit - at.Deg;
            float more = 0.5f * (over + Mathf.Sqrt(over * over + ElbowBehindEaseDeg * ElbowBehindEaseDeg)) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(20f, 50f, at.Rise));
            // 前へ出しすぎて胸に当たらないように、もう前にある腕には効かせない
            more *= Mathf.Clamp01((60f - at.Deg) / 40f);
            if (more <= 0.01f) return;
            var parent = ParentInChest(s); var hinge = Vector3.Cross(s.Out, s.Front).normalized;   // 外側から前へ回る向き
            s.Upper.localRotation = Quaternion.Inverse(parent) * Quaternion.AngleAxis(more, hinge) * parent * s.Upper.localRotation;
        }

        /// <summary>ひじの向き: 両肩を結ぶ線から前へ何度か（背中側が負）と、腕の上がり[度]（0＝真下・90＝真横）。</summary>
        private static (float Deg, float Rise)? ElbowBehind(ShoulderRest s)
        {
            var arm = (s.Chest.InverseTransformPoint(s.Fore.position) - s.Chest.InverseTransformPoint(s.Upper.position)).normalized;
            float x = Vector3.Dot(arm, s.Out), z = Vector3.Dot(arm, s.Front);
            if (x * x + z * z < 1e-3f) return null;
            return (Mathf.Atan2(z, x) * Mathf.Rad2Deg, 90f + Mathf.Asin(Mathf.Clamp(Vector3.Dot(arm, s.Up), -1f, 1f)) * Mathf.Rad2Deg);
        }

        /// <summary>しなりの、いちばん倒れたときの外旋[度]（前腕が体の前＝0・真上＝90・真後ろ＝180）と、そのときのひじの曲がり[度]の上限。</summary>
        private const float LaybackDeg = 158f, LaybackBendDeg = 86f;
        /// <summary>しなりの時刻: 倒し始め・倒れ切り・戻し始め・戻し切り（球を離す瞬間からの秒・収録の時計）。</summary>
        private const float LayFrom = -0.18f, LayFull = -0.050f, LayBack = -0.036f, LayOut = -0.002f;

        /// <summary>比較・検査用: しなりを入れない。</summary>
        internal static bool PitcherLaybackOff;

        /// <summary>検査用: 投げる肩の外旋[度]・ひじの曲がり[度]・ひじが両肩を結ぶ線から前へ何度か（背中側が負）・腕の上がり[度]。</summary>
        internal (float Rotation, float Bend, float Elbow, float Rise)? ThrowingShoulderForTest()
        {
            var s = _shoulderR ??= FindShoulder(_pitcher, false);
            if (s.Chest == null || ExternalRotation(s) is not { } deg || ElbowBehind(s) is not { } elbow) return null;
            return (deg, Vector3.Angle(s.Fore.position - s.Upper.position, s.Hand.position - s.Fore.position), elbow.Deg, elbow.Rise);
        }

        /// <summary>しなりの効き具合（0〜1）。<paramref name="sinceRelease"/>＝球を離す瞬間からの秒（前が負）。</summary>
        internal static float LaybackWeight(float sinceRelease)
            => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(LayFrom, LayFull, sinceRelease)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(LayBack, LayOut, sinceRelease)));

        /// <summary>
        /// 投げる腕のしなり: 曲がりすぎたひじを直角くらいまで開き、二の腕の軸のまわりに外へ回して前腕を後ろへ倒す。
        /// ひじが背中側に残っていると、倒した前腕が背中を横切る＝先に <see cref="KeepElbowFromBehind"/> を掛けておく。
        /// </summary>
        private void LayThrowingArmBack()
        {
            if (PitcherLaybackOff || PitcherShoulderOff || _pitcher?.Animator == null || _pitcher.Clip != _pitchClip) return;
            float w = LaybackWeight(_pitcher.Time - BallReleaseClipTime);
            var s = _shoulderR ??= FindShoulder(_pitcher, false);
            if (w <= 0f || s.Chest == null) return;
            var parent = ParentInChest(s); var upper = parent * s.Upper.localRotation;

            Vector3 arm = (upper * s.UpperAxis).normalized, fore = (upper * s.Fore.localRotation * s.ForeAxis).normalized;
            float bend = Vector3.Angle(arm, fore);
            if (bend > LaybackBendDeg)
                s.Fore.localRotation = Quaternion.Inverse(upper) * Quaternion.AngleAxis((bend - LaybackBendDeg) * w, Vector3.Cross(fore, arm).normalized) * upper * s.Fore.localRotation;

            s.Upper.localRotation = Quaternion.Inverse(parent) * upper;
            if (ExternalRotation(s) is not { } now || now >= LaybackDeg) return;
            // 前から上へ回る向きが外旋。二の腕の軸のどちらまわりかは腕の左右で変わるので、向きから決める
            float sign = Mathf.Sign(Vector3.Dot(Vector3.Cross(Vector3.ProjectOnPlane(s.Front, arm), Vector3.ProjectOnPlane(s.Up, arm)), arm));
            s.Upper.localRotation = Quaternion.Inverse(parent) * Quaternion.AngleAxis((LaybackDeg - now) * w * sign, arm) * upper;
        }

        /// <summary>
        /// 投げる肩の外旋[度]: ひじから先が、二の腕のまわりのどこを向いているか。胸から見て、体の前＝0・体の上＝90・体の後ろ＝180。
        /// 腕がまっすぐ上か下を向いていて決まらないときは null。
        /// </summary>
        private static float? ExternalRotation(ShoulderRest s)
        {
            Vector3 L(Vector3 world) => s.Chest.InverseTransformPoint(world);
            Vector3 arm = (L(s.Fore.position) - L(s.Upper.position)).normalized, fore = Vector3.ProjectOnPlane(L(s.Hand.position) - L(s.Fore.position), arm);
            Vector3 up = Vector3.ProjectOnPlane(s.Up, arm), front = Vector3.ProjectOnPlane(s.Front, arm);
            if (up.sqrMagnitude < 1e-4f || fore.sqrMagnitude < 1e-8f) return null;
            up.Normalize(); front = Vector3.ProjectOnPlane(front, up).normalized;
            return Mathf.Atan2(Vector3.Dot(fore, up), Vector3.Dot(fore, front)) * Mathf.Rad2Deg;
        }

        private static void RaiseShoulder(ShoulderRest s)
        {
            if (s.Chest == null) return;
            // 左投手は鏡映した親の下にある。親（胸）から見た向きで全部解けば、鏡映でも同じ式になる
            Vector3 Local(Vector3 from, Vector3 to) => s.Chest.InverseTransformPoint(to) - s.Chest.InverseTransformPoint(from);
            Vector3 collar = Local(s.Clavicle.position, s.Upper.position).normalized, arm = Local(s.Upper.position, s.Fore.position).normalized;
            float armDeg = 90f + Mathf.Asin(Mathf.Clamp(Vector3.Dot(arm, s.Up), -1f, 1f)) * Mathf.Rad2Deg;
            float now = Mathf.Asin(Mathf.Clamp(Vector3.Dot(collar, s.Up), -1f, 1f)) * Mathf.Rad2Deg, more = s.RestDeg + ShoulderRiseFor(armDeg) - now;
            if (more <= 0f) return;
            more = more * more / (more + ShoulderEaseDeg);   // 効き始めをなめらかに（足りない分をいきなり全部足すと、その瞬間に手が跳ねる）
            var flat = Vector3.ProjectOnPlane(collar, s.Up); if (flat.sqrMagnitude < 1e-6f) return;
            var hinge = Vector3.Cross(flat.normalized, s.Up);   // この軸で正に回すと、外側の端が上がる
            var lift = Quaternion.AngleAxis(more, hinge);
            // 二の腕の親（鎖骨とのあいだの骨）ごと回るので、二の腕だけ元の向きへ戻す
            var armWas = ChestToArm(s);
            s.Clavicle.localRotation = lift * s.Clavicle.localRotation;
            s.Upper.localRotation = Quaternion.Inverse(ParentInChest(s)) * armWas;
        }

        private static Quaternion ParentInChest(ShoulderRest s)
        {
            var q = Quaternion.identity;
            for (var t = s.Upper.parent; t != null && t != s.Chest; t = t.parent) q = t.localRotation * q;
            return q;
        }

        private static Quaternion ChestToArm(ShoulderRest s) => ParentInChest(s) * s.Upper.localRotation;
    }
}
