using KokoSim.Engine.Match.Broadcast;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Match.Telops
{
    /// <summary>
    /// 申告敬遠（issue #1856）。画面中央に画像のテロップ（Calls/call_intentionalwalk.png・緑）を出す。動きは判定テロップと同じ
    /// （拡大率 1.45→1 で弾んで出て、止めて見せ、拡大率 1→1.04 で消える＝<see cref="CallTelopView"/> をそのまま使う）。
    /// 寿命の正典は <see cref="IntentionalWalkTelop.DurationSeconds"/>（約1.9秒）、時計は呼び出し側（MatchLiveController）が
    /// 再生速度で縮めて持つ＝ここは渡された経過秒を動きへ変換するだけ。このときは「フォアボール」を重ねない
    /// （投球が無いので1球の判定テロップは出ない）。
    /// </summary>
    public sealed class IntentionalWalkTelopView
    {
        private const string Face = "tl-call-intentionalwalk";
        // 入り・出の秒数は1球の判定テロップと同じ（MatchLiveController.PitchCallInSeconds/OutSeconds）。
        private const double InSeconds = 0.12;
        private const double OutSeconds = 0.12;

        private readonly VisualElement _root;
        private readonly CallTelopView _call;

        public IntentionalWalkTelopView(VisualElement root)
        {
            _root = root;
            _call = new CallTelopView(root.Q<VisualElement>("ibb-image"));
        }

        public void Play()
        {
            _call.SetFace(Face);
            _root.style.display = DisplayStyle.Flex;
            Tick(0.0);
        }

        public void Hide()
        {
            _call.Hide();
            _root.style.display = DisplayStyle.None;
        }

        public void Tick(double elapsed)
            => _call.Tick(elapsed, IntentionalWalkTelop.DurationSeconds, InSeconds, OutSeconds);
    }
}
