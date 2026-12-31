using System.Collections.Generic;
using System.Text;
using KokoSim.Engine.Season.Events;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 会話の中の大事な言葉の色（設計書06 §3.10・issue #3573・2026-12-31 オーナー決定「3 両方」）。どの言葉かは
    /// <see cref="EventTalkWords"/> が決め、ここは色を当てるだけ。文の途中の色は USS では付けられないので、値はここに置く
    /// （話す人の名前の色は tokens.uss の --ev-who-*）。どれも白い箱の上で読める濃さ（コントラスト比 4.5 以上）。
    /// </summary>
    public static class TalkColors
    {
        public const string Person = "#1F6FC4";
        public const string Number = "#D1410C";
        public const string Place = "#1E8449";

        public static string Of(TalkWord word)
            => word == TalkWord.Person ? Person : word == TalkWord.Number ? Number : word == TalkWord.Place ? Place : null;

        /// <summary>色の印を入れた文。色の付く言葉が無ければ null（ふつうの文のまま出す）。</summary>
        public static string Paint(IReadOnlyList<TalkSpan> spans)
        {
            var sb = new StringBuilder();
            var any = false;
            foreach (var s in spans)
            {
                // 校名や監督名はプレイヤーが付けられる。「<」が入っていても、印と読み違えないように包む
                var text = s.Text.IndexOf('<') >= 0 ? "<noparse>" + s.Text + "</noparse>" : s.Text;
                var color = Of(s.Word);
                any |= color != null;
                if (color == null) sb.Append(text);
                else sb.Append("<color=").Append(color).Append('>').Append(text).Append("</color>");
            }
            return any ? sb.ToString() : null;
        }
    }
}
