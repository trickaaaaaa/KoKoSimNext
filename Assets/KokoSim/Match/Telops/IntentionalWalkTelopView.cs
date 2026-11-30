using KokoSim.Engine.Match.Broadcast;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Match.Telops
{
    /// <summary>
    /// 申告敬遠（issue #1856）。対決ビューの中央に文字のテロップを短く出す。
    /// 寿命の正典は <see cref="IntentionalWalkTelop.DurationSeconds"/>、時計は呼び出し側（MatchLiveController）が
    /// 再生速度で縮めて持つ（プレイボール・ゲームセットと同じ）＝ここは渡された経過秒を動きへ変換するだけ。
    /// </summary>
    public sealed class IntentionalWalkTelopView
    {
        private const double InSeconds = 0.25;
        private const double OutSeconds = 0.30;
        private const float SlideFromPx = 160f;

        private readonly VisualElement _root;
        private readonly VisualElement _band;
        private readonly Label _text;

        public IntentionalWalkTelopView(VisualElement root)
        {
            _root = root;
            _band = root.Q<VisualElement>("ibb-band");
            _text = root.Q<Label>("ibb-text");
        }

        public void Play()
        {
            _text.text = IntentionalWalkTelop.Text;
            _root.style.display = DisplayStyle.Flex;
            Tick(0.0);
        }

        public void Hide() => _root.style.display = DisplayStyle.None;

        public void Tick(double elapsed)
        {
            var dur = IntentionalWalkTelop.DurationSeconds;
            double opacity, slide;
            if (elapsed < InSeconds)
            {
                var e = TelopEasing.Segment(elapsed, 0.0, InSeconds, 0.0, 1.0, TelopEasing.OutExpo);
                opacity = e;
                slide = SlideFromPx * (1.0 - e);
            }
            else if (elapsed < dur - OutSeconds)
            {
                opacity = 1.0;
                slide = 0.0;
            }
            else
            {
                var e = TelopEasing.Segment(elapsed, dur - OutSeconds, dur, 0.0, 1.0, TelopEasing.InQuad);
                opacity = 1.0 - e;
                slide = -SlideFromPx * e;
            }
            _band.style.opacity = (float)opacity;
            _text.style.translate = new Translate(new Length((float)slide), 0, 0);
        }
    }
}
