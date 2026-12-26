using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using KokoSim.EditorTools;
using KokoSim.Unity.Match;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>Unity Editor ツールの軽いバグ（issue #3005）の見張り。</summary>
    public class DuelEditorToolsLightBugTests
    {
        [Test]
        public void ClearCatalogCache_ForgetsTheTriedFlag_SoNextAccessReloads()
        {
            var tried = typeof(DuelStageRig).GetField("_catalogTried", BindingFlags.NonPublic | BindingFlags.Static);
            var _ = DuelStageRig.Catalog;   // 無くても「引いた」印が立つ
            Assert.That((bool)tried.GetValue(null), Is.True);
            DuelStageRig.ClearCatalogCache();
            Assert.That((bool)tried.GetValue(null), Is.False, "捨てたら次は Resources から読み直す");
        }

        [Test]
        public void BakeState_DistinguishesNoBodyNotBakedStaleFresh()
        {
            const int v = 2;
            Assert.That(DuelBakeVersionCheck.Classify(false, false, null, v), Is.EqualTo(DuelBakeVersionCheck.BakeState.NoBody));
            Assert.That(DuelBakeVersionCheck.Classify(true, false, null, v), Is.EqualTo(DuelBakeVersionCheck.BakeState.NotBaked));
            Assert.That(DuelBakeVersionCheck.Classify(true, false, "2", v), Is.EqualTo(DuelBakeVersionCheck.BakeState.NotBaked),
                "焼いたメッシュが無ければ版ファイルがあっても未焼き");
            Assert.That(DuelBakeVersionCheck.Classify(true, true, "1", v), Is.EqualTo(DuelBakeVersionCheck.BakeState.Stale));
            Assert.That(DuelBakeVersionCheck.Classify(true, true, null, v), Is.EqualTo(DuelBakeVersionCheck.BakeState.Stale));
            Assert.That(DuelBakeVersionCheck.Classify(true, true, "2", v), Is.EqualTo(DuelBakeVersionCheck.BakeState.Fresh));
        }

        [Test]
        public void ResetBattingForm_ResetsEveryKnobDrawn_AndLeavesTheRest()
        {
            // 描く項目（cal.X = / ref cal.X）を DuelFormGui.cs の字面から集め、戻す一覧と突き合わせる＝足して戻し忘れたら赤
            var src = File.ReadAllText("Assets/Editor/DuelFormGui.cs");
            var drawn = Regex.Matches(src, @"(?:ref )?cal\.([A-Za-z0-9]+)(\s=[^=]|,|\))")
                .Cast<Match>().Where(m => m.Value.StartsWith("ref ") || m.Groups[2].Value.Trim().StartsWith("="))
                .Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.That(drawn.Count, Is.GreaterThanOrEqualTo(70));
            Assert.That(DuelFormGui.BattingFormFields, Is.SupersetOf(drawn), "つまみを足したら BattingFormFields にも足す");

            var d = DuelCalibration.Default;
            var cal = d;
            cal.SwingPlaneTiltDeg += 10f;
            cal.SwingSpeed += 0.5f;
            cal.TorsoToSec += 0.3f;
            cal.ZoneLineM += 0.01f;
            cal.BatLengthM += 0.1f;
            cal.GripGapM += 0.01f;
            var camField = typeof(DuelCalibration).GetFields().First(f => f.FieldType == typeof(float)
                && !DuelFormGui.BattingFormFields.Contains(f.Name));
            camField.SetValueDirect(__makeref(cal), (float)camField.GetValue(d) + 1f);
            DuelFormGui.ResetBattingForm(ref cal, d);
            foreach (var n in DuelFormGui.BattingFormFields)
            {
                var f = typeof(DuelCalibration).GetField(n);
                Assert.That(f.GetValue(cal), Is.EqualTo(f.GetValue(d)), n);
            }
            Assert.That((float)camField.GetValue(cal), Is.Not.EqualTo((float)camField.GetValue(d)), "窓に出ない項目は触らない");
        }
    
        [Test]
        public void MergeTsv_SplitRunsEqualOneRun_AndRerunDoesNotDuplicate()
        {
            const string h = "clip\tframes\n";
            var all = KokoSim.EditorTools.DuelMotionCatalog.MergeTsv(null, h + "a\t1\nb\t2\nc\t3\nd\t4\n");
            var first = KokoSim.EditorTools.DuelMotionCatalog.MergeTsv(null, h + "c\t3\nd\t4\n");
            var split = KokoSim.EditorTools.DuelMotionCatalog.MergeTsv(first, h + "a\t1\nb\t2\n");
            Assert.That(split, Is.EqualTo(all));
            var again = KokoSim.EditorTools.DuelMotionCatalog.MergeTsv(split, h + "a\t1\nb\t9\n");
            Assert.That(again.Split('\n').Count(l => l.StartsWith("b\t")), Is.EqualTo(1));
            Assert.That(again, Does.Contain("b\t9"));
        }
    
        [Test]
        public void YawFromPlusZ_ZeroForPlusZ_Plus90ForPlusX()
        {
            Assert.That(KokoSim.EditorTools.DuelMotionSpike.YawFromPlusZ(UnityEngine.Vector3.forward), Is.EqualTo(0f).Within(0.01f));
            Assert.That(KokoSim.EditorTools.DuelMotionSpike.YawFromPlusZ(UnityEngine.Vector3.right), Is.EqualTo(90f).Within(0.01f));
            Assert.That(KokoSim.EditorTools.DuelMotionSpike.YawFromPlusZ(UnityEngine.Vector3.back), Is.EqualTo(180f).Within(0.01f));
        }

        [Test]
        public void BodyLocal_IsInMeters_IgnoringBodyScale()
        {
            var go = new UnityEngine.GameObject("bodyscale");
            try
            {
                go.transform.position = new UnityEngine.Vector3(1f, 0f, 2f);
                go.transform.rotation = UnityEngine.Quaternion.Euler(0f, 90f, 0f);
                go.transform.localScale = UnityEngine.Vector3.one * 0.96f;
                var world = go.transform.position + go.transform.rotation * new UnityEngine.Vector3(0f, 1f, 0.718f);
                var local = KokoSim.EditorTools.DuelMotionSpike.BodyLocal(go, world);
                Assert.That(local.z, Is.EqualTo(0.718f).Within(1e-4f), "縮尺で割らない（メートルのまま）");
                Assert.That(go.transform.InverseTransformPoint(world).z, Is.Not.EqualTo(0.718f).Within(1e-3f));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }
    }
}
