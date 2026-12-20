using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 絵に出ない描画が動いていない（issue #2443）。3D のシェーダは光を自前で計算し、影も SSAO も読まない。
    /// 影や SSAO を使うシェーダを足すときは、重さを測ってからこのテストと一緒に変える。
    /// </summary>
    public class UnusedRenderingTests
    {
        [Test]
        public void EveryRenderPipelineAsset_DoesNotComputeWhatNoShaderReads()
        {
            var assets = Enumerable.Range(0, QualitySettings.names.Length).Select(QualitySettings.GetRenderPipelineAssetAt)
                .Append(GraphicsSettings.defaultRenderPipeline).OfType<UniversalRenderPipelineAsset>().Distinct().ToArray();
            Assert.That(assets, Is.Not.Empty);
            foreach (var asset in assets)
            {
                Assert.IsFalse(asset.supportsMainLightShadows, asset.name + ": 影");
                Assert.IsFalse(asset.supportsAdditionalLightShadows, asset.name + ": 追加の光の影");
                Assert.IsFalse(asset.supportsCameraDepthTexture, asset.name + ": 深度の写し");
                Assert.IsFalse(asset.supportsCameraOpaqueTexture, asset.name + ": 不透明の写し");
                var list = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList", BindingFlags.Instance | BindingFlags.NonPublic);
                foreach (var data in ((ScriptableRendererData[])list.GetValue(asset)).Where(d => d != null))
                    foreach (var feature in data.rendererFeatures.Where(f => f != null))
                        Assert.IsFalse(feature.isActive, asset.name + ": " + feature.name);
            }
        }

        [Test]
        public void SceneCamera_OnlyClearsTheScreenBehindTheUi()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/SampleScene.unity");
            try
            {
                var camera = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Camera>(true)).Single();
                Assert.AreEqual(0, camera.cullingMask, "UI の裏で何も描かない");
                Assert.AreEqual(CameraClearFlags.SolidColor, camera.clearFlags, "空を描かず1色で塗る");
                var data = camera.GetComponent<UniversalAdditionalCameraData>();
                Assert.IsFalse(data.renderPostProcessing, "ポスト処理");
                Assert.IsFalse(data.renderShadows, "影");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
