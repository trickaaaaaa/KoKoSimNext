using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Match.Telops
{
    /// <summary>
    /// サヨナラ（ホームランと同じ大きさ・動き。金色のコマ送りなし）。どちらのチームが勝っても同じ演出・途中で打ち切らない。
    /// 0.00→0.36 で拡大率 0.55→1・不透明度 0→1（OutBack）、2.80 まで表示、2.80→3.17 で拡大率 1→1.04・不透明度 1→0（InQuad）。
    /// 暗幕（rgba(14,12,10,0.24)）は画像と同じタイミングで出入りする。時計は再生速度で縮めた秒を <see cref="Tick"/> へ渡す。
    /// </summary>
    public sealed class SayonaraTelopView
    {
        public const double TotalSeconds = 3.17;
        private const double InSeconds = 0.36;
        private const double HoldUntil = 2.80;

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
            double scale, opacity;
            if (t < InSeconds)
            {
                var eased = TelopEasing.OutBack(t / InSeconds);
                scale = 0.55 + (1.0 - 0.55) * eased;
                opacity = System.Math.Clamp(eased, 0.0, 1.0);
            }
            else if (t < HoldUntil)
            {
                scale = 1.0;
                opacity = 1.0;
            }
            else
            {
                var eased = TelopEasing.InQuad((t - HoldUntil) / (TotalSeconds - HoldUntil));
                scale = 1.0 + (1.04 - 1.0) * eased;
                opacity = System.Math.Clamp(1.0 - eased, 0.0, 1.0);
            }
            _image.style.scale = new Scale(new Vector2((float)scale, (float)scale));
            _image.style.opacity = (float)opacity;
            _dim.style.opacity = (float)opacity;
        }
    }
}
