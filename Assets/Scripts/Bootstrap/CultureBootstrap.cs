using System.Globalization;
using UnityEngine;

namespace KokoSim.Bootstrap
{
    /// <summary>
    /// 起動時に文化圏を InvariantCulture へ固定する（issue #3009）。小数点にカンマを使う OS の地域設定
    /// （ドイツ語など）で、打率が「,342」・防御率が「2,14」と出て数字用の書体も外れるのを、
    /// 書式を1か所ずつ固定する漏れなしに防ぐ。裏のスレッドで文を組む所にも <see cref="CultureInfo.DefaultThreadCurrentCulture"/> が効く。
    /// 日付・並べ替えの表示は、固定していない所が元々 InvariantCulture 相当（ゲームは和暦・西暦とも自前で組む）。
    /// </summary>
    public static class CultureBootstrap
    {
        public static void Apply()
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void OnRuntimeLoad() => Apply();
    }
}
