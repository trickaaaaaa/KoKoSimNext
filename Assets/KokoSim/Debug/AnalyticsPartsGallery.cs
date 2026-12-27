#if UNITY_EDITOR
using System.Collections.Generic;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Unity.Components;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Debugging
{
    /// <summary>
    /// 選手分析の部品（打球の点・指標タイル）の見本帳（設計書24 §14・issue #1958）。撮影レシピから
    /// <c>call: AnalyticsPartsGallery.Show("PlayerList")</c> で、表示中の画面の上に通常・分母0・サンプル不足を並べる。
    /// 製品の画面には載せない。値は見た目の確認用の作り物。
    /// </summary>
    public static class AnalyticsPartsGallery
    {
        private static readonly AnalyticsCoefficients Coeff = new AnalyticsCoefficients();

        public static void Show(string screen)
        {
            var go = GameObject.Find(screen);
            var doc = go != null ? go.GetComponent<UIDocument>() : null;
            if (doc == null) { Debug.LogError("[AnalyticsPartsGallery] screen not found: " + screen); return; }
            var root = doc.rootVisualElement;
            root.Q<VisualElement>("analytics-parts-gallery")?.RemoveFromHierarchy();

            var g = new VisualElement { name = "analytics-parts-gallery" };
            g.AddToClassList("ui-root");
            g.AddToClassList("sbk");
            g.style.position = Position.Absolute;
            g.style.left = 0; g.style.top = 0; g.style.right = 0; g.style.bottom = 0;
            g.style.backgroundColor = (Color)new Color32(0xf2, 0xef, 0xe8, 0xff);
            g.style.paddingLeft = 24; g.style.paddingTop = 20;
            root.Add(g);

            // 打球の点（塁の上に落ちた打球が塁の絵に重なること・#1996）
            var dotsRow = Row(g);
            dotsRow.Add(Cell("塁の上・外野", SprayDotsOnBases(), 380));

            // 指標タイル
            var tiles = Row(g);
            tiles.Add(Cell("順位＋分位", Tile("A12", 0.298, 88, MetricState.Normal, 2)));
            tiles.Add(Cell("順位のみ（分位なし）", Tile("A17", 0.150, 88, MetricState.Normal, 1, noQuantile: true)));
            tiles.Add(Cell("優劣なし", Tile("B6", 0.481, 132, MetricState.Normal, null)));
            tiles.Add(Cell("低いほど良い", Tile("D2", 2.95, 126, MetricState.Normal, 3)));
            tiles.Add(Cell("サンプル不足", Tile("A12", 0.400, 8, MetricState.Insufficient, null)));
            tiles.Add(Cell("分母0", Tile("A12", null, 0, MetricState.None, null)));
            g.BringToFront();
        }

        private static VisualElement Row(VisualElement g)
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            r.style.flexWrap = Wrap.Wrap;
            r.style.marginBottom = 18;
            r.style.flexShrink = 0;
            g.Add(r);
            return r;
        }

        private static VisualElement Cell(string label, VisualElement part, float? width = null)
        {
            var c = new VisualElement();
            c.style.marginRight = 18;
            c.style.flexShrink = 0;
            if (width is { } w) c.style.width = w;
            var t = new Label(label);
            t.style.fontSize = 14;
            t.style.color = (Color)new Color32(0x6f, 0x6a, 0x60, 0xff);
            c.Add(t);
            c.Add(part);
            return c;
        }

        private static MetricValue V(string id, double? v, int? denominator, MetricState s, int? rank = null)
            => new MetricValue(id, v, null, denominator, s, rank);

        private static VisualElement SprayDotsOnBases()
        {
            var v = new SprayDotsView();
            v.style.width = 340; v.style.height = 340;
            v.SetDots(new[]
            {
                (19.4f, 19.4f, SprayDotStyle.Single), (0f, 38.8f, SprayDotStyle.ExtraBase), (-19.4f, 19.4f, SprayDotStyle.Out),
                (0f, 0f, SprayDotStyle.Out), (-40f, 60f, SprayDotStyle.Single), (30f, 70f, SprayDotStyle.Out), (0f, 120f, SprayDotStyle.HomeRun),
            });
            return v;
        }

        private static VisualElement Tile(string id, double? value, int denominator, MetricState state, int? rank, bool noQuantile = false)
        {
            var tile = new MetricTileView();
            var coeff = noQuantile ? new AnalyticsCoefficients { Quantiles = new Dictionary<string, IReadOnlyList<double>>() } : Coeff;
            tile.SetMetric(MetricCatalog.Default[id], V(id, value, denominator, state, rank), coeff);
            return tile;
        }
    }
}
#endif
