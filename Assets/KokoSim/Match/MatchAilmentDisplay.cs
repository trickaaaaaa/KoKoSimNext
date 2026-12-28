using System.Collections.Generic;
using KokoSim.Engine.Match.Broadcast;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 試合中の怪我・足つりの文言（issue #3305・見せ方はオーナー決定 2026-12-28）。帯・実況履歴・交代パネルの案内文と札が
    /// 同じ言い方になるよう、ここだけで組む。部位・程度・傷病名は <see cref="InjuryLabel"/>（傷病名は data/injuries.yaml）。
    /// </summary>
    public static class MatchAilmentDisplay
    {
        public const string InjuryHead = "負傷";
        public const string CrampText = "足がつった";
        /// <summary>続けられないのに控えがいなくて残るときに足す文。</summary>
        public const string PlaysThroughText = "控えがいないため続行";

        /// <summary>「足首 捻挫（中度）」。</summary>
        public static string Diagnosis(InjuryDraw d)
        {
            var type = InjuryLabel.Type(d.Type);
            return InjuryLabel.Site(d.Site) + (type.Length > 0 ? " " + type : "") + "（" + InjuryLabel.Severity(d.Severity) + "）";
        }

        /// <summary>帯1枚。交代テロップと同じ帯で、1行目に見出し・背番号・名前、2行目に傷病名。</summary>
        public static TelopCard Card(MatchAilmentEvent e)
            => new TelopCard(e.IsAway, new[]
            {
                new TelopRow(HeadOf(e), "", e.Player.Number, e.Player.Name, "", null) { Detail = DetailOf(e) },
            });

        /// <summary>実況履歴の1行（「5回表 負傷 浅沼 琉惺 足首 捻挫（中度）」「8回裏 足がつった 浅沼 琉惺」）。</summary>
        public static string HistoryLine(MatchAilmentEvent e)
        {
            var detail = DetailOf(e);
            return e.Inning + "回" + (e.IsTop ? "表" : "裏") + " " + HeadOf(e) + " " + e.Player.Name
                   + (detail.Length > 0 ? " " + detail : "");
        }

        /// <summary>交代パネルの赤い案内文。</summary>
        public static string ForcedGuide(ForcedSubRequest r)
            => r.Player.Name + (r.Reason == MatchAilmentKind.Cramp
                ? " は足がつって続けられない：交代してください"
                : " は負傷で続けられない：交代してください");

        /// <summary>
        /// この試合で怪我をした・足がつった選手の札（どちらも無ければ空）。怪我が足つりより先、同じ種類なら新しい方。
        /// </summary>
        public static InjuryChipView Chip(IReadOnlyList<MatchAilmentEvent> ailments, bool teamIsAway, Player p)
        {
            if (ailments == null || p == null) return InjuryChipView.None;
            MatchAilmentEvent found = null;
            foreach (var e in ailments)
            {
                if (e.IsAway != teamIsAway || e.Player.SourceId != p.SourceId
                    || e.Player.Number != p.UniformNumber || e.Player.Name != p.Name) continue;
                if (found == null || e.Kind == MatchAilmentKind.Injury || found.Kind == MatchAilmentKind.Cramp) found = e;
            }
            if (found == null) return InjuryChipView.None;
            var text = found.Injury is { } d ? InjuryLabel.Type(d.Type) + "・" + InjuryLabel.Severity(d.Severity) : CrampText;
            return new InjuryChipView { Head = text, RowHead = text };
        }

        private static string HeadOf(MatchAilmentEvent e) => e.Kind == MatchAilmentKind.Cramp ? CrampText : InjuryHead;

        private static string DetailOf(MatchAilmentEvent e)
        {
            var s = e.Injury is { } d ? Diagnosis(d) : "";
            if (e.Outcome != MatchAilmentOutcome.PlaysThrough) return s;
            return s.Length > 0 ? s + "　" + PlaysThroughText : PlaysThroughText;
        }
    }
}
