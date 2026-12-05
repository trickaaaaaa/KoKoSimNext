using System.Collections.Generic;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 【試作】球場全体の地面（土・芝）に質感を乗せる。焼いた球場の地面の部品の材質を、
    /// 同じ色・同じ光のまま「細かい質感（敷き詰め）＋球場全体のむら」を掛けるものへ差し替える。
    /// 地面そのものの材質なので、対決の構図でも守備カメラでも同じ地面になる。
    /// 絵は <c>tools/duel-ground-textures.py</c>・<c>tools/duel-ground-photo-to-detail.py</c>（Resources/DuelGroundTex_*・Git 管理外）。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>地面の質感を乗せるか（オフ＝従来の単色）。</summary>
        public static bool GroundDetail = true;
        /// <summary>細かい質感の濃さ（1＝絵のまま）。</summary>
        public static float GroundDetailStrength = 1f;
        /// <summary>球場全体のむらの濃さ（1＝絵のまま）。</summary>
        public static float GroundMacroStrength = 1f;
        /// <summary>土だけに掛ける濃さの倍率（質感・むらの両方。1＝芝と同じ扱い）。</summary>
        public static float GroundDirtStrength = 0.7f;

        // 焼いた球場の地面の部品名。標準球場（tools/stadium-gen.py）と専用モデル（tools/stadium-import.py＝甲子園・神宮ほか）の両方。
        // 専用モデルの芝の大半は turf_base・土は infield_brown（漏れると刈り目の帯だけに質感が乗りまだらに見えた）。
        // 塁のまわりの土（base_cutout_*）も漏らすと、塁のまわりだけモデルの暗い土の色の丸が残る。
        // ground_apron（専用モデルの舗装）は地面の質感を掛けない
        private static readonly HashSet<string> DirtParts = new HashSet<string>
            { "infield_dirt", "warning_track", "home_circle", "mound",
              "infield_brown", "warning_zone", "mound_circle", "bullpen_mounds",
              "base_cutout_1b", "base_cutout_2b", "base_cutout_3b" };
        private static readonly HashSet<string> TurfParts = new HashSet<string>
            { "turf_fair", "turf_stripes", "turf_foul", "ground_outer",
              "turf_base", "infield_grass" };

        // 球場全体のむらの絵が覆う範囲[m]（tools/duel-ground-textures.py と同じ値）
        private const float MacroX0 = -130f, MacroZ0 = -40f, MacroSizeM = 260f;
        /// <summary>細かい質感の絵（Resources の名前）。土は写真（ComfyUI）から作った絵
        /// （tools/duel-ground-photo-to-detail.py）、芝は計算で作った絵（tools/duel-ground-textures.py）。</summary>
        public static string DirtDetailTex = "DuelGroundTex_dirt_photo", TurfDetailTex = "DuelGroundTex_grass";
        /// <summary>細かい質感の絵1枚が覆う大きさ[m]（土・芝）。写真の土は小石が大きく見えないよう狭く敷く。</summary>
        public static float DirtTileM = 2f, TurfTileM = 3f;

        /// <summary>土の色（data/stadiums.yaml の <c>soil:</c> の名前 → 表示色）。省略された球場はモデルの土の色のまま。</summary>
        public static string SoilBlackColor = "#5C4C40", SoilMixedColor = "#66503F";
        /// <summary>撮影用: 球場データの soil を上書きする（null＝球場データどおり・"model"＝モデルの色のまま・"black"・"mixed"）。</summary>
        public static string GroundSoilOverride = null;

        /// <summary>この試合の土の表示色。null＝モデルの土の色のまま。</summary>
        private Color? SoilColor()
        {
            string soil = GroundSoilOverride
                          ?? KokoSim.Unity.Shell.StadiumCatalogProvider.Find(StadiumId)?.Soil;
            string hex = soil == "black" ? SoilBlackColor : soil == "mixed" ? SoilMixedColor : null;
            return hex != null && ColorUtility.TryParseHtmlString(hex, out var c) ? c : (Color?)null;
        }

        private bool _groundDetailApplied;
        private Color? _groundDetailSoil;
        private readonly List<(MeshRenderer mr, Material[] original)> _groundDetailSwapped
            = new List<(MeshRenderer, Material[])>();

        private void UpdateGroundDetail()
        {
            if (_root == null) return;
            // 球場を組み直すと差し替えた部品ごと消える＝消えていたら付け直す
            if (_groundDetailApplied && _groundDetailSwapped.Count > 0 && _groundDetailSwapped[0].mr == null)
            {
                _groundDetailSwapped.Clear();
                _groundDetailApplied = false;
            }
            var soilColor = SoilColor();
            if (_groundDetailApplied == GroundDetail && (!GroundDetail || _groundDetailSoil == soilColor)) return;

            // 一度元の材質へ戻してから付け直す（球場が変わって土の色だけ変わった場合も同じ道）
            foreach (var (mr, original) in _groundDetailSwapped)
                if (mr != null) mr.sharedMaterials = original;
            _groundDetailSwapped.Clear();
            _groundDetailApplied = GroundDetail;
            _groundDetailSoil = soilColor;
            if (!GroundDetail) return;

            var shader = Shader.Find("KokoSim/DuelGroundDetail");
            var dirt = Resources.Load<Texture2D>(DirtDetailTex);
            var turf = Resources.Load<Texture2D>(TurfDetailTex);
            var macro = Resources.Load<Texture2D>("DuelGroundTex_macro");
            if (shader == null || dirt == null || turf == null || macro == null)
            {
                Debug.LogWarning("地面の質感が見つからない（シェーダ KokoSim/DuelGroundDetail か Resources/DuelGroundTex_*）");
                return;
            }

            var cache = new Dictionary<(Color, bool), Material>();
            foreach (Transform child in _root.transform)
            {
                bool isDirt = DirtParts.Contains(child.name);
                if (!isDirt && !TurfParts.Contains(child.name)) continue;
                var mr = child.GetComponent<MeshRenderer>();
                if (mr == null) continue;
                var original = mr.sharedMaterials;
                var mats = new Material[original.Length];
                for (int i = 0; i < mats.Length; i++)
                {
                    var src = original[i];
                    if (src == null || !src.HasProperty("_BaseColor")) { mats[i] = src; continue; }
                    // 土は球場の土の色（soil）があればそれで塗る。光・質感は同じ
                    var key = (isDirt && soilColor.HasValue ? soilColor.Value : src.GetColor("_BaseColor"), isDirt);
                    if (!cache.TryGetValue(key, out var mat))
                    {
                        mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                        mat.SetColor("_BaseColor", key.Item1);
                        mat.SetFloat("_Ambient", src.GetFloat("_Ambient"));
                        mat.SetVector("_LightDir", src.GetVector("_LightDir"));
                        mat.SetTexture("_DetailTex", isDirt ? dirt : turf);
                        mat.SetFloat("_DetailTileM", isDirt ? DirtTileM : TurfTileM);
                        float part = isDirt ? GroundDirtStrength : 1f;
                        mat.SetFloat("_DetailStrength", GroundDetailStrength * part);
                        mat.SetFloat("_CoarseStrength", 0.6f * GroundDetailStrength * part);
                        mat.SetTexture("_MacroTex", macro);
                        mat.SetVector("_MacroRect", new Vector4(MacroX0, MacroZ0, 1f / MacroSizeM, 1f / MacroSizeM));
                        mat.SetFloat("_MacroStrength", GroundMacroStrength * part);
                        _materials.Add(mat);   // 光の調整（_Ambient・_LightDir）と後始末は既存の一覧に乗せる
                        cache[key] = mat;
                    }
                    mats[i] = mat;
                }
                mr.sharedMaterials = mats;
                _groundDetailSwapped.Add((mr, original));
            }
        }
    }
}
