using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 観客の板ポリ（issue #1978・案E）が貼る人型の型抜き。手続きで作る＝画像資産もバイナリも持たない。
    /// A=輪郭（アルファテスト）・R=頭の肌・G=髪／帽子（頭の上側）。正面はのっぺらぼう（設計書08）。
    /// 板の縦横比は <see cref="Aspect"/>（高さ÷幅）＝焼く側（DuelCrowdBaker）と絵の円がずれないよう1か所で持つ。
    /// </summary>
    public static class DuelCrowdBillboardTexture
    {
        public const int Width = 64;
        public const int Height = 128;

        /// <summary>板の高さ÷幅。頭の円が真円になるよう、絵の寸法（メートル）をこの比で持つ。</summary>
        public const float Aspect = 1.7f;

        // 板の幅を1としたときの寸法（高さは Aspect）。体は下端から肩まで、頭は肩の少し上に丸く載る
        private const float BodyTop = 0.70f;       // 肩の高さ（v）
        private const float ShoulderR = 0.30f;     // 肩の丸み（幅に対する半径）
        private const float BodyHalfW = 0.48f;
        private const float HeadCenterV = 0.835f;  // 頭の中心（v）
        private const float HeadR = 0.225f;        // 頭の半径（幅に対する）
        private const float HairLineV = 0.30f;     // 頭の上から何割までを髪／帽子にするか

        public static Texture2D Create()
        {
            var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, true, true)
            {
                name = "DuelCrowdBillboard",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            const int ss = 4;   // 4×4 の重ね取りで縁をなめらかに（アルファテストの縁が階段にならない）
            var px = new Color32[Width * Height];
            for (var y = 0; y < Height; y++)
                for (var x = 0; x < Width; x++)
                {
                    float a = 0f, skin = 0f, hair = 0f;
                    for (var sy = 0; sy < ss; sy++)
                        for (var sx = 0; sx < ss; sx++)
                        {
                            var u = (x + (sx + 0.5f) / ss) / Width;
                            var v = (y + (sy + 0.5f) / ss) / Height;
                            Sample(u, v, out var inside, out var isHead, out var isHair);
                            if (!inside) continue;
                            a += 1f;
                            if (isHead) skin += 1f;
                            if (isHair) hair += 1f;
                        }
                    var n = ss * ss;
                    // 縁の色が黒に引かれないよう、R/G は「輪郭の中での割合」で持つ
                    var inv = a > 0f ? 1f / a : 0f;
                    px[y * Width + x] = new Color32(
                        (byte)Mathf.RoundToInt((skin - hair) * inv * 255f),
                        (byte)Mathf.RoundToInt(hair * inv * 255f),
                        0,
                        (byte)Mathf.RoundToInt(a / n * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply(true, false);   // 小さい（約43KB）ので読める形のまま残す＝検査が画素を読む
            return tex;
        }

        private static void Sample(float u, float v, out bool inside, out bool isHead, out bool isHair)
        {
            // 横は幅1、縦は Aspect 倍のメートル相当に直して円を真円にする
            var x = (u - 0.5f);
            var y = v * Aspect;

            // 頭（円）。上側 HairLineV が髪／帽子
            var hc = HeadCenterV * Aspect;
            var dx = x;
            var dy = y - hc;
            isHead = dx * dx + dy * dy <= HeadR * HeadR;
            isHair = isHead && dy >= HeadR * (1f - 2f * HairLineV);

            // 体（肩が丸い長方形）。下端は座面の奥へ消える＝四角でよい
            var top = BodyTop * Aspect;
            var inBody = false;
            if (Mathf.Abs(x) <= BodyHalfW && y <= top)
            {
                inBody = true;
                var cornerY = top - ShoulderR;
                if (y > cornerY)
                {
                    var cx = Mathf.Abs(x) - (BodyHalfW - ShoulderR);
                    if (cx > 0f)
                    {
                        var cy = y - cornerY;
                        inBody = cx * cx + cy * cy <= ShoulderR * ShoulderR;
                    }
                }
            }
            // 首: 頭と体のあいだを細くつなぐ（頭が宙に浮いて見えない）
            var inNeck = Mathf.Abs(x) <= 0.10f && y > top - 0.05f && y < hc;
            inside = isHead || inBody || inNeck;
            if (inNeck && !isHead && !inBody) isHead = true;   // 首は肌
        }
    }
}
