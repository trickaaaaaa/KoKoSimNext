using KokoSim.EditorTools;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>キャリブレーション窓の上書きの扱い（issue #2939）。</summary>
    public sealed class DuelCalibrationWindowTests
    {
        private DuelCalibration? _saved;

        [SetUp] public void SetUp() { _saved = DuelStageRig.CalibrationOverride; DuelStageRig.CalibrationOverride = null; }
        [TearDown] public void TearDown() { DuelStageRig.CalibrationOverride = _saved; }

        private static DuelCalibrationWindow NewWindow() => ScriptableObject.CreateInstance<DuelCalibrationWindow>();

        private static void Enable(DuelCalibrationWindow w) =>
            typeof(DuelCalibrationWindow).GetMethod("OnEnable",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(w, null);

        [Test]
        public void OpeningTheWindow_DoesNotSetTheOverride()
        {
            var w = NewWindow();
            try { Enable(w); Assert.IsFalse(DuelStageRig.CalibrationOverride.HasValue); }
            finally { Object.DestroyImmediate(w); }
        }

        [Test]
        public void AfterTouching_ReenableKeepsTheValue_AndResetClearsIt()
        {
            var w = NewWindow();
            try
            {
                var so = new SerializedObject(w);
                so.FindProperty("_touched").boolValue = true;
                so.ApplyModifiedPropertiesWithoutUndo();
                DuelStageRig.CalibrationOverride = DuelCalibration.Default;
                Enable(w);
                Assert.IsTrue(DuelStageRig.CalibrationOverride.HasValue);
                w.ResetToDefault();
                Assert.IsFalse(DuelStageRig.CalibrationOverride.HasValue);
                Assert.IsFalse(w.Touched);
            }
            finally { Object.DestroyImmediate(w); }
        }
    }
}
