#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// ブラウザ版の描画領域の画素数を、ブラウザが実際に表示する画素数（CSS の大きさ × devicePixelRatio）に保つ（issue #1843）。
    /// 拡大や縮小をして見せると文字がぼけるため。Windows/Mac/Editor では何もしない。
    /// </summary>
    public static class WebCanvas
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void KokoSim_KeepCanvasAtDevicePixels();

        public static void KeepAtDevicePixels() => KokoSim_KeepCanvasAtDevicePixels();
#else
        public static void KeepAtDevicePixels() { }
#endif
    }
}
