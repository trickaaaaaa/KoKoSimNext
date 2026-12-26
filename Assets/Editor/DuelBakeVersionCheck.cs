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

        /// <summary>焼きの状態（メニューの案内を分ける）。</summary>
        internal enum BakeState { NoBody, NotBaked, Stale, Fresh }

        [MenuItem("KokoSim/Duel/焼きの版を確かめる")]
        private static void CheckFromMenu()
        {
            switch (Evaluate(out var baked))
            {
                case BakeState.NoBody:
                    Debug.Log("[DuelBake] 購入素体が入っていない（" + DuelVendorRegionBaker.Fbx + "）。焼く対象がありません");
                    break;
                case BakeState.NotBaked:
                    Debug.LogWarning("[DuelBake] まだ焼いていない。メニュー「KokoSim/Duel/選手の顔と領域を作り直す」を実行してください"
                        + "（焼かないと対決ビューの選手が肌色一色の代わりの表示になる）");
                    break;
                case BakeState.Stale:
                    Check();
                    break;
                default:
                    Debug.Log("[DuelBake] 焼きは最新（版 " + DuelVendorRegionBaker.BakeVersion + "・焼いた版 " + baked + "）");
                    break;
            }
        }

        /// <summary>
        /// 素体の有無・焼いたメッシュの有無・書いた版から状態を決める（純関数）。
        /// 焼いたメッシュが無ければ、版ファイルや置き場のフォルダがあっても「まだ焼いていない」（索引だけ焼くと置き場ができる）。
        /// </summary>
        internal static BakeState Classify(bool bodyExists, bool hasBakedMeshes, string versionText, int current)
        {
            if (!bodyExists) return BakeState.NoBody;
            if (!hasBakedMeshes) return BakeState.NotBaked;
            return DuelVendorRegionBaker.IsBakeStale(versionText, current) ? BakeState.Stale : BakeState.Fresh;
        }

        internal static BakeState Evaluate(out string bakedVersion)
        {
            bakedVersion = null;
            var dir = Path.GetDirectoryName(DuelVendorRegionBaker.BakeVersionFile);
            bool hasMeshes = !string.IsNullOrEmpty(dir) && Directory.Exists(dir)
                && Directory.GetFiles(dir, "*_Regions.asset").Length > 0;
            var text = File.Exists(DuelVendorRegionBaker.BakeVersionFile) ? File.ReadAllText(DuelVendorRegionBaker.BakeVersionFile) : null;
            bakedVersion = text == null ? "なし" : text.Trim();
            return Classify(File.Exists(DuelVendorRegionBaker.Fbx), hasMeshes, text, DuelVendorRegionBaker.BakeVersion);
        }

        /// <summary>
        /// 焼きが古いか（焼いたメッシュがあり、書いた版が今より小さい・無い）。素体が無い・まだ一度も焼いていない所は false。
        /// ビルド前の確認（<c>PlayerBuilder.MissingContent</c>・issue #2938）と Play 時の警告が同じ判定を使う。
        /// </summary>
        internal static bool IsStale(out string bakedVersion) => Evaluate(out bakedVersion) == BakeState.Stale;

        /// <summary>古ければ警告を出して true。</summary>
        internal static bool Check()
        {
            if (!IsStale(out var baked)) return false;
            Debug.LogWarning("[DuelBake] 選手のメッシュの焼きが古い（焼いた版 " + baked
                + " ＜ 今の版 " + DuelVendorRegionBaker.BakeVersion + "）。メニュー「KokoSim/Duel/選手の顔と領域を作り直す」を実行してください"
                + "（縦縞などの直しが絵に出ない）");
            return true;
        }
    }
}
