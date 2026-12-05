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
        private string _groundDecalBuilt;
        private string _groundDecalFailed;

        private void UpdateGroundDecal()
        {
            if (_root == null) return;
            string decal = UsesStandardStadiumModel() ? GroundDecalName : "";
            // 球場を組み直すと子の板も消えるので、名前が同じでも板が無ければ作り直す（読めなかった名前は繰り返さない）
            bool want = !string.IsNullOrEmpty(decal) && _groundDecalFailed != decal;
            if (_groundDecalBuilt == decal && (_groundDecal != null) == want) return;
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
            var mr = _groundDecal.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        /// <summary>この試合の球場が標準球場のモデル（伸縮）で描かれるか。専用モデルなら false。</summary>
        private bool UsesStandardStadiumModel()
        {
            var model = KokoSim.Unity.Shell.StadiumCatalogProvider.Find(StadiumId)?.Model;
            return string.IsNullOrEmpty(model) || model == "standard";
        }
    }
}
