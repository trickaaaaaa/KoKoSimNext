#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;
using UnityEngine.UIElements;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Debugging
{
    /// <summary>
    /// 書体の「焼き方」の比較用（issue #1843）。撮影レシピの <c>call: FontCompareVariant.Apply("mincho90")</c> で、
    /// いま表示中の画面の明朝の文字だけを別の焼き方（実行時に作る動的アトラス・保存しない）に差し替える。
    /// 本番の .asset は触らない＝同じ画面・同じ箇所で「いまの焼き方」と並べて撮るためだけの部品。
    /// 値: base（差し替えを戻す）／mincho90（90pt・padding 9）／mincho128（128pt・padding 12）／
    /// gothicSmall（fontSize が 14px 以下の明朝を Noto Sans JP Bold に）。
    /// </summary>
    public static class FontCompareVariant
    {
        private const string FontDir = "Assets/UI/Fonts/";
        private static readonly List<(TextElement el, StyleFontDefinition prev)> Touched = new List<(TextElement, StyleFontDefinition)>();
        private static readonly Dictionary<string, FontAsset> Cache = new Dictionary<string, FontAsset>();

        public static void Apply(string variant)
        {
            Reset();
            if (variant == "base") return;
            var router = ScreenRouter.Instance;
            var screen = router == null ? null : router.CurrentScreen;
            VisualElement root = null;
            foreach (var d in Resources.FindObjectsOfTypeAll<UIDocument>())
                if (d.gameObject.scene.IsValid() && d.gameObject.name == screen && d.gameObject.activeInHierarchy) root = d.rootVisualElement;
            if (root == null) { Debug.LogError("[FontCompareVariant] 表示中の画面が見つからない: " + screen); return; }

            var texts = new Dictionary<string, StringBuilder>();
            var targets = new List<(TextElement el, string src)>();
            root.Query<TextElement>().ForEach(t =>
            {
                if (string.IsNullOrEmpty(t.text) || t.resolvedStyle.display == DisplayStyle.None) return;
                var def = t.resolvedStyle.unityFontDefinition;
                var name = def.fontAsset != null ? def.fontAsset.name : null;
                if (name == null || !name.StartsWith("ShipporiMinchoB1")) return;
                if (variant == "gothicSmall" && t.resolvedStyle.fontSize > 14.5f) return;
                targets.Add((t, name));
                if (!texts.TryGetValue(name, out var sb)) texts[name] = sb = new StringBuilder();
                sb.Append(t.text);
            });

            foreach (var (el, src) in targets)
            {
                var asset = AssetFor(variant, src, texts[src].ToString());
                if (asset == null) continue;
                Touched.Add((el, el.style.unityFontDefinition));
                el.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(asset));
            }
            Debug.Log("[FontCompareVariant] " + variant + ": 明朝の要素 " + Touched.Count + " 個を差し替え");
        }

        public static void Survey()
        {
            var router = ScreenRouter.Instance;
            var screen = router == null ? null : router.CurrentScreen;
            VisualElement root = null;
            foreach (var d in Resources.FindObjectsOfTypeAll<UIDocument>())
                if (d.gameObject.scene.IsValid() && d.gameObject.name == screen && d.gameObject.activeInHierarchy) root = d.rootVisualElement;
            if (root == null) return;
            var hist = new SortedDictionary<string, int>();
            root.Query<TextElement>().ForEach(t =>
            {
                if (string.IsNullOrEmpty(t.text) || t.resolvedStyle.display == DisplayStyle.None) return;
                var def = t.resolvedStyle.unityFontDefinition;
                var name = def.fontAsset != null ? def.fontAsset.name : "?";
                var key = name + " " + Mathf.Round(t.resolvedStyle.fontSize) + "px";
                hist[key] = hist.TryGetValue(key, out var c) ? c + 1 : 1;
            });
            var sb = new StringBuilder("[FontSurvey] " + screen + ": ");
            foreach (var kv in hist) sb.Append(kv.Key).Append('=').Append(kv.Value).Append(", ");
            Debug.Log(sb.ToString());
        }

        public static void Reset()
        {
            foreach (var (el, prev) in Touched) if (el != null) el.style.unityFontDefinition = prev;
            Touched.Clear();
        }

        private static FontAsset AssetFor(string variant, string src, string chars)
        {
            if (variant == "gothicSmall")
                return AssetDatabase.LoadAssetAtPath<FontAsset>("Assets/UI/Fonts/Generated/NotoSansJP-Bold.asset");
            int pt, pad;
            if (variant == "mincho90") { pt = 90; pad = 9; }
            else if (variant == "mincho128") { pt = 128; pad = 12; }
            else { Debug.LogError("[FontCompareVariant] 知らない値: " + variant); return null; }

            var key = variant + "/" + src;
            if (!Cache.TryGetValue(key, out var asset) || asset == null)
            {
                var ttf = AssetDatabase.LoadAssetAtPath<Font>(FontDir + src + ".ttf");
                asset = FontAsset.CreateFontAsset(ttf, pt, pad, GlyphRenderMode.SDFAA, 4096, 4096, UnityEngine.TextCore.Text.AtlasPopulationMode.Dynamic, true);
                asset.name = src + "-" + variant;
                Cache[key] = asset;
            }
            asset.TryAddCharacters(chars, out _);
            return asset;
        }
    }
}
#endif
