using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 選手ごとの体つき（design-18 §3.5.1c）。素体は細身で焼いてあり、「がっしり」との差を足し具合（ブレンドシェイプ <see cref="BuildShape"/>）で持つ。
    /// 骨・動き・装備の位置は同じ。どの選手がどの体かは <see cref="KokoSim.Engine.Match.Timeline.Playback.BodyBuild"/> が決める（見た目だけ）。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>焼いたメッシュに入っている差の名前（<c>DuelVendorPhysique</c> と同じ）。</summary>
        internal const string BuildShape = "Build";

        private float _batterBuild; private DuelFieldIdentity _defenseBuilds;

        /// <summary>いまの打者の体つき（0＝細身〜1＝がっしり）。</summary>
        public float BatterBuild { get => _batterBuild; set { _batterBuild = value; SetBuild(_batter, value); } }

        /// <summary>守備側9人の体つき・グラブの色・背番号を渡す。交代で変わるので打席の頭ごとに呼ぶ。</summary>
        public void SetDefenseBuilds(DuelFieldIdentity defense) { _defenseBuilds = defense; ApplyDefenseBuilds(); }

        private void ApplyDefenseBuilds()
        {
            if (_defenseBuilds == null) return;
            foreach (var kv in _defenseBuilds.Defense)
            {
                var actor = kv.Key == FieldPosition.Pitcher ? _pitcher : kv.Key == FieldPosition.Catcher ? _catcher : _fieldCast.TryGetValue(kv.Key, out var a) ? a : null;
                SetBuild(actor, (float)kv.Value.Build); SetGloveLeather(actor, kv.Value.Glove); SetBackNumber(actor, kv.Value.Number);
            }
        }

        /// <summary>名前の分からない脇役（サヨナラで駆け寄る選手など）の体つき。10人に3人ほどをがっしりに。</summary>
        private static float ExtraBuild(int index) => index % 10 is 2 or 5 or 8 ? 1f : 0f;

        /// <summary>体つきを当てる。差の入っていないメッシュ（古い焼き・球審の素体）では何もしない。</summary>
        private static void SetBuild(Actor actor, float build)
        {
            if (actor?.Go == null) return;
            foreach (var smr in actor.Go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh; int i = mesh == null || mesh.blendShapeCount == 0 ? -1 : mesh.GetBlendShapeIndex(BuildShape);
                if (i >= 0) smr.SetBlendShapeWeight(i, Mathf.Clamp01(build) * 100f);
            }
            // 背番号の布は、体が太くても同じ大きさ（DuelStageRig.BackNumber）
            if (actor.RegionMat != null && actor.RegionMat.HasProperty("_BackBuild")) actor.RegionMat.SetFloat("_BackBuild", Mathf.Clamp01(build));
        }

        /// <summary>撮影レシピの probes 用: 打者・投手・捕手の体つき（%）。差の入っていないメッシュなら -100。</summary>
        public string BodyBuildsForCapture => $"打{BuildForTest("batter") * 100f:F0} 投{BuildForTest("pitcher") * 100f:F0} 捕{BuildForTest("catcher") * 100f:F0}";

        /// <summary>検査用: 役者の体つき（0〜1）。差の入っていないメッシュなら -1。</summary>
        internal float BuildForTest(string who)
        {
            var actor = who == "batter" ? _batter : who == "pitcher" ? _pitcher : who == "catcher" ? _catcher : System.Enum.TryParse<FieldPosition>(who, out var p) && _fieldCast.TryGetValue(p, out var f) ? f : null;
            float w = -1f; if (actor?.Go == null) return w;
            foreach (var smr in actor.Go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                int i = smr.sharedMesh == null || smr.sharedMesh.blendShapeCount == 0 ? -1 : smr.sharedMesh.GetBlendShapeIndex(BuildShape); if (i < 0) continue;
                float v = smr.GetBlendShapeWeight(i) / 100f; if (w >= 0f && Mathf.Abs(v - w) > 1e-3f) return -2f; w = v;   // 上衣とズボンで食い違ったら -2
            }
            return w;
        }
    }
}
