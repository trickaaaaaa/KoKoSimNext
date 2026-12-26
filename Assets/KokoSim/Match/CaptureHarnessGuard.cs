#if UNITY_EDITOR
using System.Collections;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 【開発用・エディタ限定】録画・撮影ハーネスが書き換える「ScreenRouter の有効/無効」・
    /// <see cref="MatchLiveController.CaptureMode"/>・固定フレーム時間（<c>Time.captureDeltaTime</c>）・
    /// <c>Application.runInBackground</c> を、ハーネスの終わり・途中の打ち切り・破棄で元へ戻す（issue #3009）。
    /// 使い方: Start の本体を別の IEnumerator へ移し、<c>Start</c> は <see cref="Wrap"/> で包む。
    /// OnDestroy からも <see cref="Restore"/> を呼ぶ（二重に呼んでも害は無い）。
    /// </summary>
    public sealed class CaptureHarnessGuard
    {
        private readonly bool _captureMode;
        private readonly bool _routerEnabled;
        private readonly float _captureDeltaTime;
        private readonly bool _runInBackground;
        private bool _restored;

        public CaptureHarnessGuard()
        {
            _captureMode = MatchLiveController.CaptureMode;
            var router = KokoSim.Unity.Shell.ScreenRouter.Instance;
            _routerEnabled = router == null || router.enabled;
            _captureDeltaTime = UnityEngine.Time.captureDeltaTime;
            _runInBackground = UnityEngine.Application.runInBackground;
        }

        /// <summary>録画前に控えた値へ戻す。</summary>
        public void Restore()
        {
            if (_restored) return;
            _restored = true;
            MatchLiveController.CaptureMode = _captureMode;
            UnityEngine.Time.captureDeltaTime = _captureDeltaTime;   // 戻さないと同じ Play の間じゅう1フレーム=固定秒で進み、試合の速さが狂う（issue #3028）
            UnityEngine.Application.runInBackground = _runInBackground;
            var router = KokoSim.Unity.Shell.ScreenRouter.Instance;
            if (router != null) router.enabled = _routerEnabled;
        }

        /// <summary>本体を最後まで（打ち切りでも）流し、終わりで値を戻す。</summary>
        public IEnumerator Wrap(IEnumerator body)
        {
            try { yield return body; }
            finally { Restore(); }
        }
    }
}
#endif
