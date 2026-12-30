using KokoSim.Engine.Match.Field;
using UnityEngine;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 球場の全景の絵（大会の開幕の背景・設計書06 §3.10c）。試合に出る3Dの球場をそのまま写した JPEG で、
    /// 球場モデル1つにつき1枚（<c>StadiumPhoto_&lt;モデル名&gt;.bytes</c>）。使う1枚だけを読み、閉じたら捨てる。
    /// 焼くのはメニュー「KokoSim/Duel/球場の全景の絵を焼く」（<c>StadiumPhotoBaker</c>）。球場の形や色を作り直したら焼き直す。
    /// ブラウザ体験版は容量の都合でこのフォルダを外す（<c>WebDemoBuild.WebExcludedResourceDirs</c>）＝<see cref="Load"/> は null。
    /// </summary>
    public static class StadiumPhotos
    {
        public const string ResourceDir = "Assets/KokoSim/StadiumPhotos/Resources";
        private const string Prefix = "StadiumPhoto_";
        /// <summary>専用のモデルを持たない球場（市営・県営）の絵の名前。</summary>
        public const string StandardModel = "standard";

        public static string NameOf(string model) => Prefix + (string.IsNullOrEmpty(model) ? StandardModel : model);

        /// <summary>球場の絵。無ければ null。呼んだ側が使い終わったら <c>Object.Destroy</c> する。</summary>
        public static Texture2D Load(Stadium stadium)
        {
            if (stadium == null) return null;
            var data = Resources.Load<TextAsset>(NameOf(stadium.Model));
            if (data == null) return null;
            var texture = new Texture2D(2, 2, TextureFormat.RGB24, false) { wrapMode = TextureWrapMode.Clamp, name = data.name };
            var read = texture.LoadImage(data.bytes, markNonReadable: true);
            Resources.UnloadAsset(data);
            if (read) return texture;
            Object.Destroy(texture);
            return null;
        }
    }
}
