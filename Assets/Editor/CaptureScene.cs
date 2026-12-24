using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace KokoSim.UnityEditorTools
{
    /// <summary>
    /// 撮影レシピ（<see cref="CaptureRunner"/>・<see cref="ScreenCaptureRunner"/>）を始める前に、ゲームのシーンを開いておく。
    /// 別のシーンや空のシーンのまま Play すると「MatchLive のコントローラが見つからない」で全部失敗する
    /// （2026-12-24 の夜間で #2590 の撮影ができなかった）。
    /// </summary>
    internal static class CaptureScene
    {
        private const string Path = "Assets/Scenes/SampleScene.unity";

        /// <summary>始められない理由。null＝ゲームのシーンが開いている。</summary>
        public static string EnsureOpen()
        {
            var active = SceneManager.GetActiveScene();
            if (active.path == Path) return null;
            // 名前の付いたシーンの保存していない変更は捨てない
            if (active.isDirty && active.path.Length > 0) return "保存していないシーンがある（" + active.path + "）。保存するか捨ててから呼ぶ";
            return EditorSceneManager.OpenScene(Path).IsValid() ? null : "ゲームのシーンを開けない: " + Path;
        }
    }
}
