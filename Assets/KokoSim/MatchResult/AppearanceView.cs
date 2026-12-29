using System.Text;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Stats;

namespace KokoSim.Unity.MatchResult
{
    /// <summary>
    /// 公式戦1試合の出場のしかたの表示（打順・途中出場の種類・就いた位置。issue #3454）。
    /// 判定は engine の <see cref="GameAppearance"/> が行い、ここは文字にするだけ。
    /// </summary>
    public sealed class AppearanceView
    {
        /// <summary>「4番」。打順に入っていなければ空（DHのある試合の投手）。</summary>
        public string Order = "";
        /// <summary>途中出場の種類（「リリーフ」「代打」「代走」「守備」）。先発は空。</summary>
        public string How = "";
        /// <summary>就いた位置を順番どおりにつなげた文字（「中投」）。守備に就かなかった代打・代走は空。</summary>
        public string Positions = "";
        /// <summary>位置の札の色＝最後に就いた位置の系統。</summary>
        public MatchResultPosKind PositionKind = MatchResultPosKind.Entry;

        public static AppearanceView Of(GameAppearance a)
        {
            var text = new StringBuilder();
            foreach (var p in a.Positions) text.Append(FieldPositionNames.Abbr(p));
            return new AppearanceView
            {
                Order = a.Order > 0 ? a.Order + "番" : "",
                How = HowText(a.Entry),
                Positions = text.ToString(),
                PositionKind = a.Positions.Count > 0
                    ? MatchResultState.KindOf(a.Positions[a.Positions.Count - 1]) : MatchResultPosKind.Entry,
            };
        }

        /// <summary>途中出場の種類の文字。先発は空（札を出さない）。</summary>
        public static string HowText(AppearanceEntry e) => e switch
        {
            AppearanceEntry.Relief => "リリーフ",
            AppearanceEntry.PinchHit => "代打",
            AppearanceEntry.PinchRun => "代走",
            AppearanceEntry.Defense => "守備",
            _ => "",
        };
    }
}
