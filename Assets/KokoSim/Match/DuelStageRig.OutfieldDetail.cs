using System.Collections.Generic;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 外野の見え方を整える2つ（既定オン・監督決定 2026-12-05）。どちらも守備カメラ（動くカメラ）で破綻しないよう、一枚絵でなく3Dのまま描く。
    /// <list type="bullet">
    /// <item>フェンス: 外野フェンスの緑の面の材質を <c>KokoSim/DuelFenceDetail</c> へ差し替える（板の継ぎ目・足元の汚れ・むら・距離の数字）。</item>
    /// <item>観客: 焼いた球場の板人形の層（<c>crowdsprite_0..2</c>・<c>DuelCrowdBaker.BakeSprites</c>）を箱の層の代わりに見せる。</item>
    /// </list>
    /// 絵は <c>tools/duel-fence-digits.py</c>（Resources/DuelFenceDigits）・<c>tools/duel-crowd-atlas-render.py</c>（Resources/DuelCrowdAtlas）。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>外野フェンスに質感と距離の数字を乗せるか（既定オン・監督決定 2026-12-05。オフ＝従来の単色）。</summary>
        public static bool FenceDetail = true;
        /// <summary>観客を板人形で描くか（既定オン・監督決定 2026-12-05。オフ＝従来の箱の人形）。球場を組むときに読む。焼いた資産に板人形の層が無ければ箱のまま。</summary>
        public static bool CrowdSprites = true;
        /// <summary>板人形の絵に場の光をどれだけ掛けるか（0＝絵の陰影のまま・1＝箱と同じ光）。</summary>
        public static float CrowdSpriteLightMix = 0.5f;
        /// <summary>板人形の明るさの倍率。</summary>
        public static float CrowdSpriteGain = 1.0f;

        private const string CrowdSpritePrefix = "crowdsprite_";
        private readonly List<(int layer, GameObject go)> _crowdSpriteLayers = new();
        private Material _crowdSpriteMaterial;

        private static bool TryCrowdSpriteLayer(string partName, out int layer)
        {
            layer = -1;
            return partName != null && partName.StartsWith(CrowdSpritePrefix)
                   && int.TryParse(partName.Substring(CrowdSpritePrefix.Length), out layer);
        }

        /// <summary>板人形の層を登録する（BuildStadiumMesh から）。材質は絵を貼るものへ差し替える。</summary>
        private void RegisterCrowdSpriteLayer(int layer, GameObject go)
        {
            if (_crowdSpriteMaterial == null)
            {
                var shader = Shader.Find("KokoSim/DuelCrowdSprite");
                var atlas = Resources.Load<Texture2D>("DuelCrowdAtlas");
                if (shader == null || atlas == null)
                {
                    Debug.LogWarning("板人形の絵が見つからない（シェーダ KokoSim/DuelCrowdSprite か Resources/DuelCrowdAtlas）");
                    go.SetActive(false);
                    return;
                }
                _crowdSpriteMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                _crowdSpriteMaterial.mainTexture = atlas;
                _crowdSpriteMaterial.SetFloat("_LightMix", CrowdSpriteLightMix);
                _crowdSpriteMaterial.SetFloat("_Gain", CrowdSpriteGain);
                _materials.Add(_crowdSpriteMaterial);   // 光（_Ambient・_LightDir）と後始末は既存の一覧に乗せる
            }
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = _crowdSpriteMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _crowdSpriteLayers.Add((layer, go));
            ApplyCrowdVisibility();
        }

        /// <summary>箱と板人形のどちらの層を見せるか・何層まで見せるか。</summary>
        private void ApplyCrowdVisibility()
        {
            bool sprites = CrowdSprites && _crowdSpriteLayers.Count > 0;
            foreach (var (layer, go) in _crowdLayers)
                if (go != null) go.SetActive(!sprites && layer < CrowdLayersShown);
            foreach (var (layer, go) in _crowdSpriteLayers)
                if (go != null) go.SetActive(sprites && layer < CrowdLayersShown);
        }

        private bool _fenceDetailApplied;
        private readonly List<(MeshRenderer mr, Material[] original)> _fenceDetailSwapped
            = new List<(MeshRenderer, Material[])>();

        private void UpdateFenceDetail()
        {
            if (_root == null) return;
            if (_fenceDetailApplied && _fenceDetailSwapped.Count > 0 && _fenceDetailSwapped[0].mr == null)
            {
                _fenceDetailSwapped.Clear();
                _fenceDetailApplied = false;
            }
            if (_fenceDetailApplied == FenceDetail) return;

            foreach (var (mr, original) in _fenceDetailSwapped)
                if (mr != null) mr.sharedMaterials = original;
            _fenceDetailSwapped.Clear();
            _fenceDetailApplied = FenceDetail;
            if (!FenceDetail || _field == null) return;

            var shader = Shader.Find("KokoSim/DuelFenceDetail");
            var digits = Resources.Load<Texture2D>("DuelFenceDigits");
            var macro = Resources.Load<Texture2D>("DuelGroundTex_macro");
            if (shader == null || digits == null)
            {
                Debug.LogWarning("フェンスの質感が見つからない（シェーダ KokoSim/DuelFenceDetail か Resources/DuelFenceDigits）");
                return;
            }

            var fence = _root.transform.Find("fence_outfield");
            var fmr = fence != null ? fence.GetComponent<MeshRenderer>() : null;
            if (fmr == null) return;
            var original0 = fmr.sharedMaterials;
            // 緑の面＝緑がかった材質のうち一番暗いもの（standard の fence。上の黄色い線・天端の明るい緑は残す）
            int face = -1;
            float best = float.MaxValue;
            for (int i = 0; i < original0.Length; i++)
            {
                var m = original0[i];
                if (m == null || !m.HasProperty("_BaseColor")) continue;
                var c = m.GetColor("_BaseColor");
                if (c.g < c.r + 0.06f || c.g < c.b + 0.06f) continue;
                float lum = c.r + c.g + c.b;
                if (lum < best) { best = lum; face = i; }
            }
            if (face < 0) return;

            var src = original0[face];
            var mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            mat.SetColor("_BaseColor", src.GetColor("_BaseColor"));
            mat.SetFloat("_Ambient", src.GetFloat("_Ambient"));
            mat.SetVector("_LightDir", src.GetVector("_LightDir"));
            if (macro != null) mat.SetTexture("_MacroTex", macro);
            mat.SetTexture("_Digits", digits);
            float h = FenceHeightM;
            mat.SetFloat("_DigitH", h * 0.36f);
            mat.SetFloat("_DigitY", h * 0.30f);
            // 距離の数字: 両翼（ポールの少し内側）・左右中間・中堅。
            // 両端は公称の両翼（球場データの LeftFenceM/RightFenceM）を書く（#2967・オーナー決定）。中間と中堅は試合の判定と同じフェンス距離
            float[] marksDeg = { -43f, -22.5f, 0f, 22.5f, 43f };
            var marks = new Vector4[8];
            for (int k = 0; k < marksDeg.Length; k++)
            {
                float th = marksDeg[k] * Mathf.Deg2Rad;
                int v = FenceMarkValue(k, marksDeg.Length, th);
                marks[k] = new Vector4(th, v, v >= 100 ? 3 : 2, 0);
            }
            mat.SetVectorArray("_Marks", marks);
            mat.SetFloat("_MarkCount", marksDeg.Length);
            _materials.Add(mat);

            var mats = (Material[])original0.Clone();
            mats[face] = mat;
            fmr.sharedMaterials = mats;
            _fenceDetailSwapped.Add((fmr, original0));
        }

        /// <summary>フェンスに描く数字。両端は公称の両翼（左=先頭・右=末尾）、それ以外は方位の実距離（#2967）。</summary>
        internal int FenceMarkValue(int index, int count, float th)
        {
            if (index == 0) return Mathf.RoundToInt((float)_field.LeftFenceM);
            if (index == count - 1) return Mathf.RoundToInt((float)_field.RightFenceM);
            return Mathf.RoundToInt(FenceR(th));
        }
    }
}
