using System.Collections.Generic;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 【試作】本塁まわりの地面の絵。3Dの地面（単色）のすぐ上に1枚貼る。
    /// 板をカメラの前に立てる一枚絵（<c>DuelStageRig.Backdrop.cs</c>）と違い、地面そのものに貼るので
    /// 対決の構図でも守備カメラでも同じ地面が続く。白線・本塁（高さ2cmの別の面）はこの上に乗る。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>地面の絵の名前（空＝使わない）。Resources/DuelGround_&lt;名前&gt;。
        /// 絵は標準球場の形で描いてあるので、専用モデルを持つ球場には貼らない。</summary>
        public static string GroundDecalName = "standard";

        // 絵が覆う範囲[m]（tools の絵作りスクリプトと同じ値。+x=一塁側・+z=センター）
        private const float GroundX0 = -9f, GroundX1 = 9f, GroundZ0 = -20f, GroundZ1 = 15.5f;
        /// <summary>地面（y=0）と白線（y=0.02）の間。</summary>
        private const float GroundDecalY = 0.006f;

        private GameObject _groundDecal;
        private Material _groundDecalMat;   // 板（GameObject）が先に消えても素材を消せるようにフィールドで持つ（#3153）
        private string _groundDecalBuilt;
        private string _groundDecalFailed;

        private void UpdateGroundDecal()
        {
            if (_root == null) return;
            string decal = UsesStandardStadiumModel() ? GroundDecalName : "";
            UpdateGroundDecalTint();
            // 球場を組み直すと子の板も消えるので、名前が同じでも板が無ければ作り直す（読めなかった名前は繰り返さない）
            bool want = !string.IsNullOrEmpty(decal) && _groundDecalFailed != decal;
            if (_groundDecalBuilt == decal && (_groundDecal != null) == want) return;
            DestroyOwnedMaterial(ref _groundDecalMat);
            if (_groundDecal != null) Object.DestroyImmediate(_groundDecal);
            _groundDecal = null;
            _groundDecalBuilt = decal;
            if (string.IsNullOrEmpty(decal)) return;

            var tex = Resources.Load<Texture2D>("DuelGround_" + decal);
            var shader = Shader.Find("KokoSim/DuelGroundDecal");
            if (tex == null || shader == null)
            {
                Debug.LogWarning("地面の絵が見つからない: DuelGround_" + decal
                                 + (shader == null ? "（シェーダ KokoSim/DuelGroundDecal も無い）" : ""));
                _groundDecalFailed = decal;
                return;
            }
            var mesh = new Mesh { name = "duel-ground-decal" };
            mesh.vertices = new[]
            {
                new Vector3(GroundX0, 0f, GroundZ0), new Vector3(GroundX1, 0f, GroundZ0),
                new Vector3(GroundX1, 0f, GroundZ1), new Vector3(GroundX0, 0f, GroundZ1),
            };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateBounds();
            _meshes.Add(mesh);

            _groundDecal = new GameObject("duel-ground-decal");
            _groundDecal.transform.SetParent(_root.transform, false);
            _groundDecal.transform.localPosition = new Vector3(0f, GroundDecalY, 0f);
            _groundDecal.layer = LayerMask.NameToLayer(LayerName);
            _groundDecal.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            mat.mainTexture = tex;
            _groundDecalMat = mat;
            _materials.Add(mat);   // Dispose でまとめて消す（#3153）。この shader は _Ambient 等を持たず光の調整は空振り＝見た目は変わらない
            var mr = _groundDecal.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            DrawMarkingsAfterGroundDecal();
            _groundDecalTint = null;
            UpdateGroundDecalTint();
        }

        /// <summary>絵を描いたときの土の色（tools/stadium-gen.py の dirt＝#A17854）。</summary>
        private static readonly Color DecalPaintedDirt = new Color32(0xA1, 0x78, 0x54, 0xFF);
        private Color? _groundDecalTint;

        /// <summary>
        /// 絵は茶色の土で描いてあり光も当てないので、球場の土の色（soil）が違えばその比で絵の色を掛ける
        /// （掛けないと黒土の中に茶色の四角が浮く）。比はリニアで取る（絵の出力もリニアで混ざる）。
        /// </summary>
        private void UpdateGroundDecalTint()
        {
            if (_groundDecal == null) return;
            var soil = SoilColor();
            var tint = Color.white;
            if (soil.HasValue)
            {
                Color a = soil.Value.linear, b = DecalPaintedDirt.linear;
                tint = new Color(a.r / b.r, a.g / b.g, a.b / b.b, 1f);
            }
            if (_groundDecalTint == tint) return;
            _groundDecalTint = tint;
            _groundDecal.GetComponent<MeshRenderer>().sharedMaterial.SetVector("_Tint", tint);
        }

        // 地面の絵より上に乗る部品（焼いた球場の部品名・焼き忘れ用の手続き生成の名前）
        private static readonly HashSet<string> MarkingParts = new HashSet<string>
        {
            "foul_lines", "coach_boxes", "home_plate", "batter_boxes", "pitcher_rubber",
            "base_first", "base_second", "base_third",
            "foul-line-left", "foul-line-right", "home-plate", "batter-box-L", "batter-box-R",
            "base-first", "base-second", "base-third",
        };

        /// <summary>
        /// 白線・本塁・打席の枠・塁を地面の絵の後に描く。絵は深度を書かず <c>Offset -1,-1</c> で地面に勝たせているので、
        /// 白線（地面から2cm）より後に描くと、地面をなめる角度（守備カメラの三塁線など）では
        /// ずらしの量が2cmを上回って白線の上に塗られ、線が消えて絵の中のぼけた線だけが見えていた。
        /// 白線を後に描けば、深度は地面のものだけなので白線は必ず絵の上に乗る。
        /// </summary>
        private void DrawMarkingsAfterGroundDecal()
        {
            const int queue = (int)UnityEngine.Rendering.RenderQueue.Geometry + 20;   // 絵は Geometry+10
            foreach (Transform child in _root.transform)
            {
                if (!MarkingParts.Contains(child.name)) continue;
                var mr = child.GetComponent<MeshRenderer>();
                if (mr == null) continue;
                foreach (var m in mr.sharedMaterials)
                    if (m != null) m.renderQueue = queue;   // 球場の材質は試合ごとに作る使い捨て＝戻さなくてよい
            }
        }

        /// <summary>見張り用: 地面の絵の描く順と、その上に乗る部品（白線・本塁など）の描く順の最小値。
        /// 絵が無ければ false。部品が1つも無ければ markingQueueMin は int.MaxValue。</summary>
        public bool GroundDecalDrawOrderForCapture(out int decalQueue, out int markingQueueMin, out int markingCount)
        {
            decalQueue = 0;
            markingQueueMin = int.MaxValue;
            markingCount = 0;
            if (_groundDecal == null || _root == null) return false;
            decalQueue = _groundDecal.GetComponent<MeshRenderer>().sharedMaterial.renderQueue;
            foreach (Transform child in _root.transform)
            {
                if (!MarkingParts.Contains(child.name)) continue;
                var mr = child.GetComponent<MeshRenderer>();
                if (mr == null) continue;
                foreach (var m in mr.sharedMaterials)
                {
                    if (m == null) continue;
                    markingCount++;
                    markingQueueMin = Mathf.Min(markingQueueMin, m.renderQueue);
                }
            }
            return true;
        }

        /// <summary>この試合の球場が標準球場のモデル（伸縮）で描かれるか。専用モデルなら false。</summary>
        private bool UsesStandardStadiumModel()
        {
            var model = StadiumModelName();
            return string.IsNullOrEmpty(model) || model == "standard";
        }

        /// <summary>この試合の球場のモデル名（<c>data/stadiums.yaml</c> の <c>model:</c>）。無ければ空。</summary>
        private string StadiumModelName() =>
            KokoSim.Unity.Shell.StadiumCatalogProvider.Find(StadiumId)?.Model ?? "";
    }
}
