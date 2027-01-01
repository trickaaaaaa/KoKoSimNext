using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 捕手の送球の体のひねりと踏み出し。収録は体を約100度ひねって（グラブの腕を的へ向けて）振りかぶり、離すときに戻す。
    /// 役者は収録をその場で流すので、このひねりが抜けて胸が正面を向いたままになり、二塁へ投げるのにグラブの腕が三塁を指していた
    /// （本塁のタッチのあとの送球でオーナーが指摘・2026-12-31。盗塁を刺す送球も同じ収録）。実測した表を、置く向きと位置に足す。
    /// 絵だけで、離す時刻と球の道は変えない。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>捕手の送球の収録（<see cref="CatcherThrowAnchor"/>）の体の進み方（秒, 右, 前, 向き[度]）。実測 2026-12-31。</summary>
        private static readonly Vector4[] CatcherThrowRoot =
        {
            new(0.00f, 0f, 0f, 0f), new(0.10f, -0.012f, -0.024f, 0f), new(0.15f, -0.023f, -0.043f, 3f), new(0.20f, -0.037f, -0.065f, 8f),
            new(0.25f, -0.052f, -0.089f, 16f), new(0.30f, -0.068f, -0.115f, 26f), new(0.35f, -0.082f, -0.148f, 36f),
            new(0.40f, -0.093f, -0.179f, 44f), new(0.45f, -0.103f, -0.210f, 49f), new(0.50f, -0.114f, -0.243f, 53f), new(0.55f, -0.124f, -0.275f, 58f),
            new(0.60f, -0.134f, -0.297f, 65f), new(0.65f, -0.146f, -0.307f, 72f), new(0.70f, -0.160f, -0.304f, 80f), new(0.75f, -0.177f, -0.288f, 88f),
            new(0.80f, -0.195f, -0.260f, 95f), new(0.85f, -0.213f, -0.224f, 100f), new(0.90f, -0.234f, -0.183f, 100f), new(0.95f, -0.255f, -0.138f, 94f),
            new(1.00f, -0.276f, -0.090f, 78f), new(1.05f, -0.284f, -0.035f, 47f), new(1.10f, -0.274f, 0.037f, 3f), new(1.15f, -0.282f, 0.101f, -27f),
            new(1.20f, -0.283f, 0.151f, -37f), new(1.25f, -0.279f, 0.190f, -47f), new(1.30f, -0.275f, 0.221f, -56f), new(1.35f, -0.271f, 0.249f, -62f),
            new(1.40f, -0.265f, 0.271f, -65f), new(1.45f, -0.258f, 0.289f, -65f), new(1.50f, -0.248f, 0.302f, -64f), new(1.55f, -0.234f, 0.312f, -61f),
            new(1.60f, -0.216f, 0.318f, -58f), new(1.65f, -0.192f, 0.322f, -54f), new(1.70f, -0.163f, 0.325f, -52f), new(1.75f, -0.135f, 0.328f, -49f),
            new(1.80f, -0.110f, 0.330f, -45f),
        };
        /// <summary>捕った向きから投げる向きへ回し終える秒。離すまでが短いときは、その何割で回し終えるか。</summary>
        private const float CtTurnSeconds = 0.25f, CtTurnShare = 0.6f;
        /// <summary>ひねりをそのまま足してよい早回しの倍率（盗塁は1.3〜1.9倍）。これより急ぐ送球は、戻すときに1コマで40〜50度回って見えるので、ひねりと踏み出しを浅くする。</summary>
        private const float CtFullTwistRate = 2f;
        /// <summary>投げ終わったあと、踏み出した分を engine の位置へ返す秒。</summary>
        private const float CtReturnSeconds = 0.8f;

        // いま流している捕手の送球（始めた時刻で見分ける）と、始めたときの体の向き。対決ビューから守備ビューへ渡しても続きになる
        private float _ctFire = float.NaN, _ctYawIn;

        private void BeginCatcherThrow(in FieldThrowEvent e, float yawNow) { if (_ctFire == e.TFire) return; _ctFire = e.TFire; _ctYawIn = yawNow; }

        /// <summary>時刻 t に描く収録の秒。素早い送球は、いま描かれている姿勢の時刻に合わせる（姿勢は描画より粗い刻みで進むので、描画の時刻で体を回すと足が滑って震える）。</summary>
        private float CtClip(in FieldThrowEvent e, float t) => !CqRunning ? (t - e.TStart) * e.Rate : t <= e.TFire ? CqWarp((t - e.TStart) * e.Rate / e.Anchor.Release) : _catcher.Time;
        /// <summary>姿勢の時刻（<see cref="CtClip"/> と同じ刻み）。</summary>
        private float CtNow(in FieldThrowEvent e, float t) => !CqRunning ? t : Mathf.Min(t, e.TStart + CqUnwarp(_catcher.Time) * e.Anchor.Release / Mathf.Max(1e-3f, e.Rate));

        private static float CtShare(in FieldThrowEvent e) { float s = Mathf.Min(1f, CtFullTwistRate / Mathf.Max(1e-3f, e.Rate)); return s * s; }
        private float CtTwist(in FieldThrowEvent e, float t) => HtRootAt(CatcherThrowRoot, CtClip(e, t)).z * CtShare(e);

        /// <summary>時刻 t の体の向き。始めた向きから的の向きへ回しながら、収録のひねりを足す。</summary>
        private float CatcherThrowYawAt(in FieldThrowEvent e, float t, float mirror)
        {
            float turn = Mathf.Min(CtTurnSeconds, (e.TRelease - e.TFire) * CtTurnShare), from = _ctYawIn - CtTwist(e, e.TFire) * mirror;
            return Mathf.LerpAngle(from, e.Yaw, Ssr(e.TFire, e.TFire + turn, CtNow(e, t))) + CtTwist(e, t) * mirror;
        }

        /// <summary>時刻 t までの踏み出し（ステージの座標・投げ始めからの差）。</summary>
        private Vector2 CatcherThrowStepAt(in FieldThrowEvent e, float t, float mirror)
        {
            if (CqRunning)
            {
                // 立ち上がりを捨てた分も含めて、捕った所から踏み出した所までを続けて運ぶ。後ろへ下がる分は浅くする
                var q = HtRootAt(CatcherThrowRoot, CtClip(e, t)); float w = Ssr(0f, CqFade, CqUnwarp(_catcher.Time)); return HtTurn(new Vector2(q.x * mirror, q.y < 0f ? q.y * 0.35f : q.y), e.Yaw) * (w * CtShare(e));
            }
            Vector3 r0 = HtRootAt(CatcherThrowRoot, CtClip(e, e.TFire)), r = HtRootAt(CatcherThrowRoot, CtClip(e, t));
            return HtTurn(new Vector2((r.x - r0.x) * mirror, r.y - r0.y), e.Yaw) * CtShare(e);
        }

        /// <summary>捕手がその場で投げる送球か（本塁で触ったあとの送球と、走りながらの送球は別の作り）。</summary>
        private bool CatcherThrowsQuick(in FieldThrowEvent e) => e.From == KokoSim.Engine.Match.Field.FieldPosition.Catcher && e.Anchor.Clip == CatcherThrowAnchor.Clip && !IsRunningThrowEvent(e.From, e.TRelease) && !(_ht is { } h && !float.IsNaN(h.ThrowYaw) && h.Who == e.From);

        /// <summary>守備ビューで、いま流している捕手の送球を探す。本塁で触ったあとの送球（<see cref="HomeTagThrowYaw"/>）と走りながらの送球は受け持たない。</summary>
        private bool CatcherThrowNow(float t, out FieldThrowEvent e)
        {
            e = default; if (float.IsNaN(_ctFire) || _ht is { } h && !float.IsNaN(h.ThrowYaw)) return false;
            foreach (var th in _throwEvents)
                if (th.From == KokoSim.Engine.Match.Field.FieldPosition.Catcher && th.Fired && th.TFire == _ctFire && t >= th.TFire && th.Anchor.Clip == CatcherThrowAnchor.Clip && !IsRunningThrowEvent(th.From, th.TRelease)) { e = th; return true; }
            return false;
        }

        private bool CatcherThrowYaw(KokoSim.Engine.Match.Field.FieldPosition pos, float t, out float yaw)
        {
            yaw = 0f; if (pos != KokoSim.Engine.Match.Field.FieldPosition.Catcher || !CatcherThrowNow(t, out var e)) return false;
            yaw = CatcherThrowYawAt(e, t, MirrorSign(FielderActor(pos))); return true;
        }

        private void CatcherThrowPlace(Actor a, ref float x, ref float z)
        {
            if (a == null || a != _catcher || !CatcherThrowNow(_fieldT, out var e)) return;
            float end = e.TRelease + ThrowFollowSeconds + ThrowHoldSeconds, w = 1f - Ssr(end, end + CtReturnSeconds, _fieldT); if (w <= 0f) return;
            if (_cq.Used)
            {
                // 捕った所から測って置く。対決ビューから替わった直後は、渡された位置に踏み出した分がもう入っている（足すと二重になって体が跳ぶ）
                if (CqRunning) _cq.At = _cq.From + CatcherThrowStepAt(e, _fieldT, MirrorSign(a));
                x = Mathf.Lerp(x, _cq.At.x, w); z = Mathf.Lerp(z, _cq.At.y, w); return;
            }
            var d = CatcherThrowStepAt(e, _fieldT, MirrorSign(a)) * w; x += d.x; z += d.y;
        }
    }
}
