using System.Collections.Generic;
using System.Reflection;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 本塁打がバックスクリーン等の垂直な壁に当たったときの停止点（issue #2924）。
    /// 旧実装は当たり点の30m上から真下へレイを撃ち、壁の上面やスコアボードの頂上まで球が登っていた。
    /// </summary>
    public class DuelStageStandHitTests
    {
        private DuelStageRig _rig;
        private GameObject _wall;

        [SetUp]
        public void SetUp()
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; return; }
        }

        [TearDown]
        public void TearDown()
        {
            if (_wall != null) Object.DestroyImmediate(_wall);
            _rig?.Dispose();
        }

        [Test]
        public void WallHit_RestPoint_DoesNotClimbAboveHitPoint()
        {
            if (_rig == null) Assert.Ignore("リグが組めない端末");
            var f = BindingFlags.NonPublic | BindingFlags.Instance;
            var root = (GameObject)typeof(DuelStageRig).GetField("_root", f).GetValue(_rig);
            var list = (List<MeshCollider>)typeof(DuelStageRig).GetField("_standColliders", f).GetValue(_rig);

            // 前面 z=130、厚み 2m、高さ 14m の垂直な壁（上面 y=14）
            _wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var box = _wall.GetComponent<BoxCollider>();
            Object.DestroyImmediate(box);
            _wall.transform.SetParent(root.transform, false);
            _wall.transform.localScale = new Vector3(40f, 14f, 2f);
            _wall.transform.localPosition = new Vector3(0f, 7f, 131f);
            var mc = _wall.AddComponent<MeshCollider>();
            list.Add(mc);
            Physics.SyncTransforms();

            var hit = new Vector3(0f, 4.4f, 130f);
            var rest = _rig.ComputeStandRestPos(hit, new Vector3(0f, 0f, 30f), 1.5f, new Vector3(0f, 0f, -1f));
            Assert.LessOrEqual(rest.y, hit.y + 0.01f, "壁の上面まで登ってはいけない");
            Assert.LessOrEqual(rest.z, hit.z + 0.01f, "壁の手前へ跳ね返す");
        }

        /// <summary>
        /// 実際の球場の面へ、方位と落下点を振った本塁打の放物線を当てる（issue #2924）。
        /// 壁に当たった球は当たり点より上に止まらない。座席に当たった球（段の縦の面を含む）は、直す前と同じ所に止まる
        /// （直す前が奥の壁の頂上だったものだけは、当たった座席に止まる）。
        /// </summary>
        [TestCase("")]
        [TestCase("chiba_final")]
        [TestCase("miyazaki_final")]
        public void HomeRuns_OnRealStadium_WallsDropAndSeatsAreUnchanged(string stadiumId)
        {
            _rig?.Dispose();
            _rig = null;
            DuelStageRig.InitialStadiumId = string.IsNullOrEmpty(stadiumId) ? null : stadiumId;
            var rig = new DuelStageRig();
            DuelStageRig.InitialStadiumId = null;
            try
            {
                if (!rig.Available) Assert.Ignore("リグが組めない端末");
                var f = BindingFlags.NonPublic | BindingFlags.Instance;
                var root = ((GameObject)typeof(DuelStageRig).GetField("_root", f).GetValue(rig)).transform;
                var ray = typeof(DuelStageRig).GetMethod("RaycastStands", f);
                Physics.SyncTransforms();
                bool Cast(Vector3 from, Vector3 to, out Vector3 point, out Vector3 normal)
                {
                    var a = root.TransformPoint(from);
                    var b = root.TransformPoint(to);
                    var args = new object[] { new Ray(a, b - a), (b - a).magnitude, null };
                    var any = (bool)ray.Invoke(rig, args);
                    var h = (RaycastHit)args[2];
                    point = any ? root.InverseTransformPoint(h.point) : default;
                    normal = any ? root.InverseTransformDirection(h.normal) : default;
                    return any;
                }

                int walls = 0, seats = 0, risers = 0, tops = 0;
                for (float azDeg = -40f; azDeg <= 40f; azDeg += 2f)
                for (float land = 110f; land <= 146f; land += 3f)
                {
                    const float run = 1.5f;
                    float az = azDeg * Mathf.Deg2Rad;
                    var dir = new Vector3(Mathf.Sin(az), 0f, Mathf.Cos(az));
                    float tan = Mathf.Tan(32f * Mathf.Deg2Rad);
                    // 打点 y=1 から角度32度で land[m] に落ちる放物線: y = 1 + x*tan - k*x^2
                    float k = (1f + land * tan) / (land * land);
                    Vector3 P(float x) => dir * x + Vector3.up * (1f + x * tan - k * x * x);
                    for (float x = 85f; x < land + 30f; x += 0.1f)
                    {
                        if (!Cast(P(x), P(x + 0.1f), out var hit, out var n)) continue;
                        var rest = rig.ComputeStandRestPos(hit, dir * 30f, run, n);
                        var ahead = hit + dir * run;
                        var old = Cast(ahead + Vector3.up * 30f, ahead + Vector3.down * 60f, out var top, out _) ? top : hit;
                        var where = $"{stadiumId} 方位{azDeg} 落下点{land}: 当たり {hit.y:F1}m → 停止 {rest.y:F1}m（直す前 {old.y:F1}m）";
                        if (rig.HitTallWall(hit, n, old.y - hit.y, run))
                        {
                            walls++;
                            Assert.LessOrEqual(rest.y, hit.y + 0.01f, "壁を登った " + where);
                        }
                        else
                        {
                            seats++;
                            if (Mathf.Abs(n.y) < 0.5f) risers++;
                            var climbed = old.y - hit.y > run + 1f;
                            if (climbed) tops++;
                            Assert.Less(Vector3.Distance(rest, climbed ? hit : old), 0.02f, "座席の止まり方が違う " + where);
                        }
                        break;
                    }
                }
                Debug.Log($"[#2924] {stadiumId}: 壁 {walls}・座席 {seats}（うち段の縦の面 {risers}・直す前は奥の壁の頂上 {tops}）");
                Assert.Greater(walls, 0, "壁に当たる打球が無い");
                Assert.Greater(risers, 0, "座席の縦の面に当たる打球が無い＝取り違えを確かめられていない");
            }
            finally { rig.Dispose(); }
        }
    }
}
