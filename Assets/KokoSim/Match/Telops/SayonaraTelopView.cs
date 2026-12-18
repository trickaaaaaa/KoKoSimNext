using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Match.Telops
{
    /// <summary>
    /// サヨナラ（ホームランと同じ大きさ・動き。金色のコマ送りなし）。どちらのチームが勝っても同じ演出。盤面クリックで畳める（ほかのテロップと同じ）。
    /// 動きと秒数は <see cref="TelopEasing.Pop"/>（0.00→0.36 で拡大率 0.55→1・不透明度 0→1、2.80 まで表示、2.80→3.20 で 1→1.04・1→0）。
    /// 暗幕（rgba(14,12,10,0.24)）は画像と同じタイミングで出入りする。時計は再生速度で縮めた秒を <see cref="Tick"/> へ渡す。
    /// </summary>
    public sealed class SayonaraTelopView
    {
        public const double TotalSeconds = TelopEasing.PopTotalSeconds;

        private readonly VisualElement _root;
        private readonly VisualElement _dim;
        private readonly VisualElement _image;
        private double _elapsed = -1.0;

        public SayonaraTelopView(VisualElement root)
        {
            _root = root;
            _dim = root.Q<VisualElement>("sy-dim");
            _image = root.Q<VisualElement>("sy-image");
        }

        /// <summary>表示中か（「ゲームセット」はこれが終わってから掲げる）。</summary>
        public bool IsPlaying => _elapsed >= 0.0;

        public void Play()
        {
            _elapsed = 0.0;
            _root.style.display = DisplayStyle.Flex;
            Apply(0.0);
        }

        /// <summary>毎フレーム呼ぶ。<paramref name="deltaTimeSeconds"/> は再生速度で縮めた後の秒数。</summary>
        public void Tick(double deltaTimeSeconds)
        {
            if (_elapsed < 0.0) return;
            _elapsed += deltaTimeSeconds;
            if (_elapsed >= TotalSeconds) { Hide(); return; }
            Apply(_elapsed);
        }

        public void Hide()
        {
            _elapsed = -1.0;
            _root.style.display = DisplayStyle.None;
        }

        private void Apply(double t)
        {
            TelopEasing.Pop(t, TelopEasing.PopInSeconds, TelopEasing.PopHoldUntil, TotalSeconds,
                TelopEasing.PopInScale, TelopEasing.PopOutScale, out var scale, out var opacity);
            _image.style.scale = new Scale(new Vector2((float)scale, (float)scale));
            _image.style.opacity = (float)opacity;
            _dim.style.opacity = (float)opacity;
        }
    }
}
