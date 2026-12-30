using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.Unity.Match;
using KokoSim.Unity.Shell;
using UnityEditor;
using UnityEngine;

namespace KokoSim.UnityEditorTools
{
    /// <summary>
    /// 大会の開幕の背景に使う、球場の全景の絵を焼く（設計書06 §3.10c）。試合に出る3Dの球場を、本塁の後ろの高い所から写す。
    /// 球場モデル1つにつき1枚の JPEG（<see cref="StadiumPhotos"/>）。球場の形・色・観客を作り直したら焼き直す。
    /// 1コマに1球場ずつ進める（49球場で1〜2分）。
    /// </summary>
    public static class StadiumPhotoBaker
    {
        // 幕が見せるのは上の約半分だけ＝そこだけを切り出して持つ。
        private const int ShotWidth = 1920, ShotHeight = 1080, CropTop = 88, CropHeight = 512, Quality = 82;

        private static readonly Vector3 Camera = new Vector3(0f, 40f, -32f), Look = new Vector3(0f, 4f, 70f);
        private const float FrameHeight = 120f;

        private static Queue<string> _left;

        [MenuItem("KokoSim/Duel/球場の全景の絵を焼く")]
        public static void BakeAll() => Bake(StadiumCatalogProvider.All.Select(s => s.Model ?? StadiumPhotos.StandardModel).Distinct());

        public static void Bake(IEnumerable<string> models)
        {
            Directory.CreateDirectory(StadiumPhotos.ResourceDir);
            _left = new Queue<string>(models);
            EditorApplication.update -= Step;
            EditorApplication.update += Step;
        }

        private static void Step()
        {
            if (_left.Count == 0)
            {
                EditorApplication.update -= Step;
                AssetDatabase.Refresh();
                Debug.Log("[球場の絵] 全部焼いた");
                return;
            }
            var model = _left.Dequeue();
            try { BakeOne(model); }
            catch (Exception e) { Debug.LogError("[球場の絵] " + model + " に失敗: " + e); }
        }

        private static void BakeOne(string model)
        {
            var stadium = StadiumCatalogProvider.All.First(s => (s.Model ?? StadiumPhotos.StandardModel) == model);
            var crowd = DuelStageRig.CrowdLayersShown;
            DuelStageRig.InitialStadiumId = stadium.Id;
            DuelStageRig.CrowdLayersShown = 3;
            var rig = new DuelStageRig();
            try
            {
                if (!rig.Available) throw new InvalidOperationException("球場を組めない（素体か焼いた球場が無い）");
                rig.EnsureSize(ShotWidth, ShotHeight);
                rig.FramePreview(Camera, Look, FrameHeight);
                rig.RenderNow();
                var shot = rig.Target;
                var keep = RenderTexture.active;
                RenderTexture.active = shot;
                var scale = shot.height / (float)ShotHeight;
                var picture = new Texture2D(shot.width, Mathf.RoundToInt(CropHeight * scale), TextureFormat.RGB24, false);
                picture.ReadPixels(new Rect(0, shot.height - Mathf.RoundToInt((CropTop + CropHeight) * scale), picture.width, picture.height), 0, 0);
                picture.Apply();
                RenderTexture.active = keep;
                File.WriteAllBytes(Path.Combine(StadiumPhotos.ResourceDir, StadiumPhotos.NameOf(model) + ".bytes"), picture.EncodeToJPG(Quality));
                Debug.Log("[球場の絵] " + model + " " + picture.width + "x" + picture.height);
                UnityEngine.Object.DestroyImmediate(picture);
            }
            finally
            {
                rig.Dispose();
                DuelStageRig.InitialStadiumId = null;
                DuelStageRig.CrowdLayersShown = crowd;
            }
        }
    }
}
