using System.Diagnostics;
using System.Text;
using KokoSim.Unity.Match;
using UnityEngine;

namespace KokoSim.UnityEditorTools
{
    /// <summary>
    /// 焼いた球場メッシュ（観客込み）だけを同じカメラで繰り返し描いて1フレームあたりの時間を測る（issue #1844・観客の丸め方の比較用）。
    /// ゲームの描画（ポスト・選手）は含まない＝案どうしの差を見るための計測で、絶対値はブラウザ版の目安にならない。
    /// MCP execute_code から <c>DuelCrowdBench.Run("koshien")</c> で呼ぶ。Edit モードで動く。
    /// </summary>
    public static class DuelCrowdBench
    {
        private const int Warmup = 20, Frames = 120, Width = 1600, Height = 900;

        // 本塁＝原点・+Z＝中堅方向。(位置, 見る点)。外野の守備位置から両翼・中堅のスタンドを見る2視点
        private static readonly (Vector3 pos, Vector3 look)[] Views =
        {
            (new Vector3(0f, 9f, 6f), new Vector3(0f, 12f, 110f)),
            (new Vector3(-30f, 7f, 50f), new Vector3(70f, 14f, 80f)),
        };

        /// <summary>ゲームの既定（板人形）で測る。</summary>
        public static string Run(string model) => Run(model, "sprite");

        /// <summary>
        /// <paramref name="crowd"/>＝"box"（箱の人形 <c>crowd_*</c>）／"sprite"（板人形 <c>crowdsprite_*</c>・ゲームと同じシェーダと絵）／
        /// "none"（観客なし＝球場だけの時間）。選ばなかった側の部位は描かない（ゲームはどちらか片方しか見せない・issue #3005）。
        /// </summary>
        public static string Run(string model, string crowd)
        {
            if (crowd != "box" && crowd != "sprite" && crowd != "none") return "crowd は box / sprite / none: " + crowd;
            var asset = Resources.Load<DuelStadiumMesh>(DuelStadiumMesh.ResourceNameFor(model));
            if (asset == null) return "球場メッシュが無い: " + model;
            var shader = Shader.Find("KokoSim/DuelStageProxyLambert");
            Material spriteMat = null;
            if (crowd == "sprite")
            {
                var spriteShader = Shader.Find("KokoSim/DuelCrowdSprite");
                var atlas = Resources.Load<Texture2D>("DuelCrowdAtlas");
                if (spriteShader == null || atlas == null) return "板人形のシェーダか Resources/DuelCrowdAtlas が無い";
                spriteMat = new Material(spriteShader) { hideFlags = HideFlags.HideAndDontSave, mainTexture = atlas };
                spriteMat.SetFloat("_LightMix", DuelStageRig.CrowdSpriteLightMix);
                spriteMat.SetFloat("_Gain", DuelStageRig.CrowdSpriteGain);
            }
            var root = new GameObject("DuelCrowdBench") { hideFlags = HideFlags.HideAndDontSave };
            var camGo = new GameObject("cam") { hideFlags = HideFlags.HideAndDontSave };
            var rt = new RenderTexture(Width, Height, 24);
            var tex = new Texture2D(1, 1);
            var sb = new StringBuilder();
            try
            {
                foreach (var part in asset.Parts)
                {
                    bool isSprite = part.Name.StartsWith(DuelCrowdBaker.SpritePartPrefix);
                    bool isBox = part.Name.StartsWith(DuelCrowdBaker.PartPrefix);
                    if ((isSprite && crowd != "sprite") || (isBox && crowd != "box")) continue;
                    // 層はゲームと同じく CrowdLayersShown（既定3＝満員）までだけ描く
                    int layer;
                    var suffix = part.Name.Substring(part.Name.LastIndexOf('_') + 1);
                    if (isSprite || isBox) { if (int.TryParse(suffix, out layer) && layer >= DuelStageRig.CrowdLayersShown) continue; }
                    var go = new GameObject(part.Name) { hideFlags = HideFlags.HideAndDontSave };
                    go.transform.SetParent(root.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = part.Mesh;
                    if (isSprite)
                    {
                        var smr = go.AddComponent<MeshRenderer>();
                        smr.sharedMaterial = spriteMat;
                        smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // ゲームと同じ（影を落とさない）
                        continue;
                    }
                    var mats = new Material[part.Colors.Length];
                    for (var i = 0; i < mats.Length; i++)
                    {
                        mats[i] = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                        mats[i].SetColor("_BaseColor", part.Colors[i]);
                    }
                    go.AddComponent<MeshRenderer>().sharedMaterials = mats;
                }
                var cam = camGo.AddComponent<Camera>();
                cam.targetTexture = rt;
                cam.fieldOfView = 50f;
                cam.nearClipPlane = 0.3f;
                cam.farClipPlane = 600f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                for (var v = 0; v < Views.Length; v++)
                {
                    camGo.transform.position = Views[v].pos;
                    camGo.transform.LookAt(Views[v].look);
                    for (var i = 0; i < Warmup; i++) cam.Render();
                    Sync(rt, tex);
                    var times = new double[3];
                    for (var rep = 0; rep < times.Length; rep++)
                    {
                        var sw = Stopwatch.StartNew();
                        for (var i = 0; i < Frames; i++) cam.Render();
                        Sync(rt, tex);
                        times[rep] = sw.Elapsed.TotalMilliseconds / Frames;
                    }
                    System.Array.Sort(times);
                    sb.AppendLine($"{model}\t{crowd}\tview{v}\t{times[1]:F2} ms/frame（3回の中央値。{times[0]:F2}〜{times[2]:F2}）");
                }
            }
            finally
            {
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
                    foreach (var m in r.sharedMaterials) if (m != null) Object.DestroyImmediate(m);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(camGo);
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
            }
            return sb.ToString();
        }

        /// <summary>GPU の完了を待つ（1画素を読む）。</summary>
        private static void Sync(RenderTexture rt, Texture2D tex)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
            RenderTexture.active = prev;
        }
    }
}
