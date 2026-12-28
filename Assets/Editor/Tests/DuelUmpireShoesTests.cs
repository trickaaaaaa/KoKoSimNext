using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 審判の革靴と裾（issue #3325）の見張り。素足のメッシュが残る・靴底が地面に沈む／浮く・選手用メッシュが巻き込まれる、は
    /// どれも例外もログも出ず絵が少し変になるだけ。回し方: python3 tools/run-editmode-tests.py DuelUmpireShoesTests
    /// </summary>
    public class DuelUmpireShoesTests
    {
        private const string BodyFbx = "Assets/DuelSpike/UBC/SuperheroMale.fbx";
        private const string GenDir = "Assets/DuelSpike/Generated/";

        private static SkinnedMeshRenderer LoadBody()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BodyFbx);
            if (prefab == null) Assert.Ignore("素体FBXが無い端末");
            foreach (var smr in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (smr.name == "SuperHero_Male") return smr;
            Assert.Ignore("素体のメッシュが無い");
            return null;
        }

        /// <summary>裾より下に、元の素足の面が1枚も残らないこと（残るのは裾の高さ以上の面と、新しく作った靴・裾だけ）。</summary>
        [Test]
        public void Stout_HasNoBareFootFacesBelowTheHem()
        {
            var body = LoadBody();
            var p = DuelUniformMeshBuilder.Stout();
            Assert.That(p.UmpireShoes, "Stout が靴を作る設定になっていない");
            p.UmpireShoes = false;
            var bare = DuelUniformMeshBuilder.Build(body, p);
            var bt = bare.triangles; var bv = bare.vertices;
            int bareBelow = 0;
            for (int i = 0; i < bt.Length; i += 3)
                if (bv[bt[i]].z < DuelUmpireShoes.CutZ && bv[bt[i + 1]].z < DuelUmpireShoes.CutZ && bv[bt[i + 2]].z < DuelUmpireShoes.CutZ) bareBelow++;
            Assert.That(bareBelow, Is.GreaterThan(0), "素足の面がそもそも無い（検査が空振りしている）");

            var names = new string[body.bones.Length];
            for (int i = 0; i < names.Length; i++) names[i] = body.bones[i].name;
            var shod = DuelUmpireShoes.Apply(bare, names, out int kept);
            Assert.That(shod.vertexCount, Is.GreaterThan(kept), "靴と裾が足されていない");
            var t = shod.triangles; var v = shod.vertices;
            int keptBelow = 0, newTris = 0;
            for (int i = 0; i < t.Length; i += 3)
            {
                bool allKept = t[i] < kept && t[i + 1] < kept && t[i + 2] < kept;
                if (!allKept) { newTris++; continue; }
                if (v[t[i]].z < DuelUmpireShoes.CutZ - 1e-4f || v[t[i + 1]].z < DuelUmpireShoes.CutZ - 1e-4f || v[t[i + 2]].z < DuelUmpireShoes.CutZ - 1e-4f) keptBelow++;
            }
            Assert.That(keptBelow, Is.Zero, "裾より下に元の素足の面が " + keptBelow + " 枚残っている");
            Assert.That(newTris, Is.GreaterThan(1000), "靴と裾の面が少なすぎる");
            Assert.That(shod.bounds.min.z, Is.EqualTo(DuelUmpireShoes.SoleZ).Within(0.001f), "靴底のいちばん低い所が SoleZ でない");
        }

        /// <summary>焼いた球審メッシュが靴つきであること（古い素足の資産のまま出さない）。</summary>
        [Test]
        public void StoutAsset_IsBakedWithShoes()
        {
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(GenDir + "Body_Uniform_Stout.asset");
            Assert.That(m, Is.Not.Null);
            Assert.That(m.bounds.min.z, Is.EqualTo(DuelUmpireShoes.SoleZ).Within(0.001f), "Stout の資産が焼き直されていない");
        }

        /// <summary>選手用（Slim0〜2）は変えない。頂点数・三角形数・頂点座標の重み付き和を、焼いた時点の値に固定する。</summary>
        [TestCase("Slim0", 40314, 40314, 143854.893)]
        [TestCase("Slim1", 40314, 40314, 143825.864)]
        [TestCase("Slim2", 40314, 40314, 143813.415)]
        public void PlayerMeshes_AreUnchanged(string name, int verts, int tris, double checksum)
        {
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(GenDir + "Body_Uniform_" + name + ".asset");
            Assert.That(m, Is.Not.Null);
            Assert.That(m.vertexCount, Is.EqualTo(verts));
            Assert.That(m.triangles.Length, Is.EqualTo(tris));
            var v = m.vertices; double s = 0;
            for (int i = 0; i < v.Length; i++) s += (double)v[i].x + 2.0 * v[i].y + 3.0 * v[i].z;
            Assert.That(s, Is.EqualTo(checksum).Within(0.01), name + " の頂点が変わった");
        }

        /// <summary>
        /// 立ち姿（塁審）と球審の構えで、左右の靴底のいちばん低い所が地面から ±5mm 以内。
        /// 足首の骨でなく、スキニングした実メッシュの足の頂点（足・つま先の骨が支配）の最低点で測る。
        /// </summary>
        [TestCase(0, TestName = "Umpire_Plate_SolesOnGround")]
        [TestCase(1, TestName = "Umpire_Base_SolesOnGround")]
        public void SolesTouchTheGround(int kind)
        {
            var rig = new DuelStageRig();
            try
            {
                if (!rig.Available) Assert.Ignore("DuelStageRig が組めない端末");
                rig.EnsureSize(320, 180);
                float step = 1f / DuelStageRig.PoseFps;
                for (int i = 0; i < 24; i++) rig.Tick(step);
                Animator animator; float ground;
                if (kind == 0)
                {
                    animator = rig.ActorAnimatorForCapture(4);
                    ground = rig.ActorGroundYForTest(4) ?? 0f;
                }
                else
                {
                    rig.BeginFieldPlay(new KokoSim.Engine.Match.Timeline.Playback.PlaybackPlay
                    {
                        Name = "t", Dur = 4, Result = "x", ResAt = 1,
                        Ball = new KokoSim.Engine.Match.Timeline.Playback.PlaybackBallSegment[0],
                        Runners = new KokoSim.Engine.Match.Timeline.Playback.PlaybackRunner[0],
                        Judgements = new KokoSim.Engine.Match.Timeline.Playback.PlaybackJudgement[0],
                    }, 0f);
                    for (int i = 0; i < 12; i++) rig.Tick(step);
                    var u = rig.BaseUmpAnimatorForTest(0);
                    Assert.That(u.HasValue, "塁審が組めていない");
                    animator = u.Value.Animator; ground = u.Value.GroundY;
                }
                Assert.That(animator, Is.Not.Null);
                SkinnedMeshRenderer body = null;
                foreach (var smr in animator.GetComponentsInChildren<SkinnedMeshRenderer>())
                    if (smr.gameObject.activeInHierarchy && smr.sharedMesh != null && smr.sharedMesh.name.Contains("Uniform")) body = smr;
                Assert.That(body, Is.Not.Null, "審判の着衣メッシュが見つからない");
                var baked = new Mesh();
                body.BakeMesh(baked);
                var verts = baked.vertices; var bw = body.sharedMesh.boneWeights; var bones = body.bones;
                float lowL = float.MaxValue, lowR = float.MaxValue;
                // BakeMesh はレンダラーのローカル空間（スケール込みでない）で返すので、ワールドへ変換して測る
                var l2w = body.transform.localToWorldMatrix;
                for (int i = 0; i < verts.Length; i++)
                {
                    var nm = bones[bw[i].boneIndex0].name.ToLowerInvariant();
                    bool left = nm.EndsWith("_l"), right = nm.EndsWith("_r");
                    if (!(nm.StartsWith("foot_") || nm.StartsWith("ball_"))) continue;
                    float y = l2w.MultiplyPoint3x4(verts[i]).y - ground;
                    if (left) lowL = Mathf.Min(lowL, y); else if (right) lowR = Mathf.Min(lowR, y);
                }
                UnityEngine.Debug.Log("[soles] kind=" + kind + " L=" + lowL + " R=" + lowR + " ground=" + ground + " scale=" + body.transform.lossyScale);
                Assert.That(lowL, Is.EqualTo(0f).Within(0.005f), "左の靴底の最低点が地面から外れた(m)");
                Assert.That(lowR, Is.EqualTo(0f).Within(0.005f), "右の靴底の最低点が地面から外れた(m)");
            }
            finally { rig.Dispose(); }
        }
    }
}
