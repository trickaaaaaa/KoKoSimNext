using System.Collections.Generic;
using System.Linq;
using KokoSim.EditorTools;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>選手の体つき（design-18 §3.5.1c）。形の決まりは素体が無い端末でも見る。リグの検査は、素体が無いか焼きが古ければ Ignore する。</summary>
    public class BodyBuildViewTests
    {
        private DuelStageRig _rig;

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        private static IEnumerable<DuelVendorPhysique.Shape> Shapes => new[] { DuelVendorPhysique.Slender, DuelVendorPhysique.Solid };

        /// <summary>尻と胸板が減り、腰の後ろのえぐれが浅くなる。元は尻 14cm・腰の後ろ 8.5cm・背中 15cm。</summary>
        [Test]
        public void BothShapes_FlattenTheSeat_AndFillTheSmallOfTheBack()
        {
            foreach (var shape in Shapes)
            {
                float Back(float z, float y) => DuelVendorPhysique.Torso(new Vector3(0.05f, y, z), shape).y;
                float seat = Back(0.90f, 0.140f), waist = Back(1.05f, 0.085f), upper = Back(1.35f, 0.155f);
                Assert.That(seat, Is.LessThan(0.115f), "尻の出"); Assert.That(waist, Is.GreaterThan(0.092f), "腰の後ろ"); Assert.That(upper, Is.LessThan(0.14f), "背中の厚み");
                Assert.That(seat - waist, Is.LessThan(0.02f), "尻と腰の段（元は5.5cm）");
                float Wide(float z, float x) => DuelVendorPhysique.Torso(new Vector3(x, 0f, z), shape).x * 2f;
                Assert.That(Wide(1.44f, 0.215f) / Wide(1.05f, 0.16f), Is.LessThan(1.22f), "肩と腰の幅の比（元は1.34）");
            }
            Assert.That(DuelVendorPhysique.Torso(new Vector3(0.18f, 0f, 1.3f), DuelVendorPhysique.Slender).x, Is.LessThan(DuelVendorPhysique.Torso(new Vector3(0.18f, 0f, 1.3f), DuelVendorPhysique.Solid).x), "細身のほうが細い");
        }

        /// <summary>高さで急に変わらず、裏返りもしない＝上衣とズボンとベルトの重なりが崩れない。</summary>
        [Test]
        public void TheFieldIsSmooth_AndNeverFolds()
        {
            foreach (var shape in Shapes)
                for (float z = 0.3f; z < 1.6f; z += 0.005f)
                {
                    float last = float.NegativeInfinity;
                    for (float y = -0.16f; y <= 0.16f; y += 0.005f) { float to = DuelVendorPhysique.Torso(new Vector3(0.1f, y, z), shape).y; Assert.That(to, Is.GreaterThan(last), $"z={z:F2} y={y:F2} で前後が裏返る"); last = to; }
                    var a = DuelVendorPhysique.Torso(new Vector3(0.18f, 0.14f, z), shape); var b = DuelVendorPhysique.Torso(new Vector3(0.18f, 0.14f, z + 0.005f), shape);
                    Assert.That(new Vector2(b.x - a.x, b.y - a.y).magnitude, Is.LessThan(0.005f), $"z={z:F2} に段ができる");
                }
        }

        private DuelStageRig Rig()
        {
            _rig = new DuelStageRig(); if (!_rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            _rig.EnsureSize(64, 48); for (int i = 0; i < 6; i++) _rig.Tick(1f / 30f);
            if (_rig.BuildForTest("batter") < -0.5f) Assert.Ignore("素体の焼きが古い（KokoSim/Duel/選手の顔と領域を作り直す）");
            return _rig;
        }

        /// <summary>打者・投手・捕手・野手に、それぞれの体つきが当たる。上衣・ズボン・バックルがそろって変わる。</summary>
        [Test]
        public void EachActor_WearsHisOwnBuild()
        {
            var rig = Rig(); rig.BatterBuild = 1f;
            rig.SetDefenseBuilds(new DuelFieldIdentity(new Dictionary<FieldPosition, DuelPlayerIdentity>
            {
                [FieldPosition.Pitcher] = new("投手", 1) { Build = 0.0 }, [FieldPosition.Catcher] = new("捕手", 2) { Build = 1.0 }, [FieldPosition.Shortstop] = new("遊撃手", 6) { Build = 0.5 }, [FieldPosition.LeftField] = new("左翼手", 7) { Build = 0.0 },
            }));
            rig.EnsureFieldCast();   // 野手は守備の場面で初めて作られる。先に渡してあった体つきが、作った直後に当たる
            Assert.That(rig.BuildForTest("batter"), Is.EqualTo(1f)); Assert.That(rig.BuildForTest("pitcher"), Is.EqualTo(0f)); Assert.That(rig.BuildForTest("catcher"), Is.EqualTo(1f));
            Assert.That(rig.BuildForTest("Shortstop"), Is.EqualTo(0.5f).Within(1e-3f)); Assert.That(rig.BuildForTest("LeftField"), Is.EqualTo(0f));
            rig.BatterBuild = 0f; Assert.That(rig.BuildForTest("batter"), Is.EqualTo(0f), "次の打者へ持ち越さない");
        }

        /// <summary>がっしりは、細身より胴と腰が太い。手足の骨の場所は変わらない。</summary>
        [Test]
        public void SolidIsThicker_AndTheBonesStay()
        {
            var rig = Rig(); var an = rig.BatterAnimatorForTest;
            (float Size, Vector3 Hand) Look(float build)
            {
                rig.BatterBuild = build; float size = 0f;
                foreach (var smr in an.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    if (!smr.name.Contains("Suit") && !smr.name.Contains("Pants")) continue; var m = new Mesh(); smr.BakeMesh(m, true); var v = m.vertices; var c = v.Aggregate(Vector3.zero, (a, b) => a + b) / v.Length;
                    size += v.Average(p => Vector3.Distance(p, c)); Object.DestroyImmediate(m);
                }
                return (size, an.GetBoneTransform(HumanBodyBones.LeftHand).position);
            }
            var slim = Look(0f); var solid = Look(1f);
            Assert.That(solid.Size, Is.GreaterThan(slim.Size + 0.002f)); Assert.That(Vector3.Distance(slim.Hand, solid.Hand), Is.LessThan(1e-4f));
        }
    }
}
