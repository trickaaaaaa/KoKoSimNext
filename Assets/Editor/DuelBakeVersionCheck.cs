using System.IO;
using UnityEditor;
using UnityEngine;

namespace KokoSim.EditorTools
{
    /// <summary>
    /// Play に入るとき、購入素体の焼き（<see cref="DuelVendorRegionBaker"/>）が古ければ Console に警告する（issue #2242）。
    /// 焼いたメッシュは Git 管理外で checkout しても変わらないので、焼く中身を直した PR を取り込んだだけでは絵が変わらない。
    /// 購入素体が無いクローン（素材を入れていない）と、まだ一度も焼いていない所では黙る（そちらはリグが自分で知らせる）。
    /// </summary>
    [InitializeOnLoad]
    internal static class DuelBakeVersionCheck
    {
        static DuelBakeVersionCheck()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s == PlayModeStateChange.ExitingEditMode) Check();
            };
        }

        [MenuItem("KokoSim/Duel/焼きの版を確かめる")]
        private static void CheckFromMenu()
        {
            if (!Check()) Debug.Log("[DuelBake] 焼きは最新（版 " + DuelVendorRegionBaker.BakeVersion + "）");
        }

        /// <summary>古ければ警告を出して true。</summary>
        internal static bool Check()
        {
            var dir = Path.GetDirectoryName(DuelVendorRegionBaker.BakeVersionFile);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            var text = File.Exists(DuelVendorRegionBaker.BakeVersionFile) ? File.ReadAllText(DuelVendorRegionBaker.BakeVersionFile) : null;
            if (!DuelVendorRegionBaker.IsBakeStale(text, DuelVendorRegionBaker.BakeVersion)) return false;
            Debug.LogWarning("[DuelBake] 選手のメッシュの焼きが古い（焼いた版 " + (text == null ? "なし" : text.Trim())
                + " ＜ 今の版 " + DuelVendorRegionBaker.BakeVersion + "）。メニュー「KokoSim/Duel/選手の顔と領域を作り直す」を実行してください"
                + "（縦縞などの直しが絵に出ない）");
            return true;
        }
    }
}
