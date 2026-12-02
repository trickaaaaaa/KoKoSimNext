using System.Diagnostics;
using System.IO;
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

        public static string Run(string model, bool withCrowd = true)
        {
            var asset = Resources.Load<DuelStadiumMesh>(DuelStadiumMesh.ResourceNameFor(model));
            if (asset == null) return "球場メッシュが無い: " + model;
            var shader = Shader.Find("KokoSim/DuelStageProxyLambert");
            var root = new GameObject("DuelCrowdBench") { hideFlags = HideFlags.HideAndDontSave };
            var camGo = new GameObject("cam") { hideFlags = HideFlags.HideAndDontSave };
            var rt = new RenderTexture(Width, Height, 24);
            var tex = new Texture2D(1, 1);
            var sb = new StringBuilder();
            Texture2D billboardTex = null;
            try
            {
                foreach (var part in asset.Parts)
                {
                    // 観客を抜いた球場だけの床（スタンド・芝・フェンス）。観客が増やした分を切り分けて読むため
                    if (!withCrowd && part.Name.StartsWith(DuelCrowdBaker.PartPrefix)) continue;
                    var go = new GameObject(part.Name) { hideFlags = HideFlags.HideAndDontSave };
                    go.transform.SetParent(root.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = part.Mesh;
                    var mats = new Material[part.Billboard ? 1 : part.Colors.Length];
                    if (part.Billboard)
                    {
                        // 案E（issue #1978）: 型抜きの材質。ゲームと同じシェーダ・同じ手続きテクスチャ
                        mats[0] = new Material(Shader.Find("KokoSim/DuelCrowdBillboard")) { hideFlags = HideFlags.HideAndDontSave };
                        mats[0].mainTexture = billboardTex ??= DuelCrowdBillboardTexture.Create();
                        mats[0].SetColor("_Skin", new Color(0xC9 / 255f, 0x95 / 255f, 0x6E / 255f));
                    }
                    else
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
                    sb.AppendLine($"{model}{(withCrowd ? "" : "(観客なし)")}\tview{v}\t{times[1]:F2} ms/frame（3回の中央値。{times[0]:F2}〜{times[2]:F2}）");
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

        /// <summary>
        /// 焼いた球場メッシュ（観客込み）を任意のカメラ位置から1枚撮って PNG にする（issue #1978・近いスタンドの寄り／通路沿いの横からの角度）。
        /// ゲームの描画（光の較正・ポスト）は含まない＝形と型抜きの縁を見る用。<paramref name="path"/> は絶対パス。
        /// 光は DuelStageRig と同じ既定（_LightDir/_Ambient はシェーダの既定値）。
        /// </summary>
        public static string Shoot(string model, string path, float px, float py, float pz, float lx, float ly, float lz, float fov, int width, int height)
        {
            var asset = Resources.Load<DuelStadiumMesh>(DuelStadiumMesh.ResourceNameFor(model));
            if (asset == null) return "球場メッシュが無い: " + model;
            var root = new GameObject("DuelCrowdShot") { hideFlags = HideFlags.HideAndDontSave };
            var camGo = new GameObject("cam") { hideFlags = HideFlags.HideAndDontSave };
            var rt = new RenderTexture(width, height, 24);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            Texture2D billboardTex = null;
            try
            {
                foreach (var part in asset.Parts)
                {
                    var go = new GameObject(part.Name) { hideFlags = HideFlags.HideAndDontSave };
                    go.transform.SetParent(root.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = part.Mesh;
                    var mats = new Material[part.Billboard ? 1 : part.Colors.Length];
                    if (part.Billboard)
                    {
                        mats[0] = new Material(Shader.Find("KokoSim/DuelCrowdBillboard")) { hideFlags = HideFlags.HideAndDontSave };
                        mats[0].mainTexture = billboardTex ??= DuelCrowdBillboardTexture.Create();
                        mats[0].SetColor("_Skin", new Color(0xC9 / 255f, 0x95 / 255f, 0x6E / 255f));
                    }
                    else
                        for (var i = 0; i < mats.Length; i++)
                        {
                            mats[i] = new Material(Shader.Find("KokoSim/DuelStageProxyLambert")) { hideFlags = HideFlags.HideAndDontSave };
                            mats[i].SetColor("_BaseColor", part.Colors[i]);
                        }
                    go.AddComponent<MeshRenderer>().sharedMaterials = mats;
                }
                var cam = camGo.AddComponent<Camera>();
                cam.targetTexture = rt;
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.2f;
                cam.farClipPlane = 600f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.55f, 0.72f, 0.9f);
                camGo.transform.position = new Vector3(px, py, pz);
                camGo.transform.LookAt(new Vector3(lx, ly, lz));
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, tex.EncodeToPNG());
                return path;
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
                if (billboardTex != null) Object.DestroyImmediate(billboardTex);
            }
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
