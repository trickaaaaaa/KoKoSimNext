#if UNITY_EDITOR
using System.Collections;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 【開発用・エディタ限定】録画・撮影ハーネスが書き換える「ScreenRouter の有効/無効」と
    /// <see cref="MatchLiveController.CaptureMode"/> を、ハーネスの終わり・途中の打ち切り・破棄で元へ戻す（issue #3009）。
    /// 使い方: Start の本体を別の IEnumerator へ移し、<c>Start</c> は <see cref="Wrap"/> で包む。
    /// OnDestroy からも <see cref="Restore"/> を呼ぶ（二重に呼んでも害は無い）。
    /// </summary>
    public sealed class CaptureHarnessGuard
    {
        private readonly bool _captureMode;
        private readonly bool _routerEnabled;
        private bool _restored;

        public CaptureHarnessGuard()
        {
            _captureMode = MatchLiveController.CaptureMode;
            var router = KokoSim.Unity.Shell.ScreenRouter.Instance;
            _routerEnabled = router == null || router.enabled;
        }

        /// <summary>録画前に控えた値へ戻す。</summary>
        public void Restore()
        {
            if (_restored) return;
            _restored = true;
            MatchLiveController.CaptureMode = _captureMode;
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
