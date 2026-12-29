using KokoSim.Unity.MatchResult;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 1試合の成績に付ける札（打席の結果・実際に就いた守備位置・途中出場の種類・勝敗）。
    /// 試合結果画面・選手一覧の［成績］・選手分析の試合の表が同じ札を出す（issue #3454）。
    /// 見た目は components.uss の <c>.atbat-tag</c>／<c>.mside-pos</c>／<c>.appearance</c>。幅は使う画面が足す。
    /// </summary>
    public static class BoxChips
    {
        /// <summary>打席の札（安打・四球・三振…）。</summary>
        public static Label PlateAppearance(MatchResultPaCell c)
        {
            var cls = c.Kind switch
            {
                MatchResultPaKind.Hit => "atbat-tag--hit",
                MatchResultPaKind.HomeRun => "atbat-tag--hr",
                MatchResultPaKind.Walk => "atbat-tag--walk",
                MatchResultPaKind.Error => "atbat-tag--err",
                MatchResultPaKind.Other => "atbat-tag--other",
                _ => "atbat-tag--none",
            };
            var strong = c.Kind is MatchResultPaKind.Hit or MatchResultPaKind.HomeRun or MatchResultPaKind.Walk or MatchResultPaKind.Error;
            return Tag(c.Text, "atbat-tag", cls, strong ? "f-body-bd" : "f-minor");
        }

        /// <summary>
        /// 就いた守備位置の札（「中投」＝センターで先発して途中から投げた）。位置が2つ以上つながるときは文字数ぶん
        /// 欄を広げる（文字は詰めない）。4字以上は欄の幅（3字）で折り返して全部出す（欄からはみ出さない）。
        /// </summary>
        public static Label PlayedPositions(string text, MatchResultPosKind kind)
        {
            var cls = kind switch
            {
                MatchResultPosKind.Pitcher => "mside-pos--p",
                MatchResultPosKind.Catcher => "mside-pos--c",
                MatchResultPosKind.Infield => "mside-pos--if",
                MatchResultPosKind.Outfield => "mside-pos--of",
                MatchResultPosKind.Dh => "mside-pos--dh",
                _ => "played-pos--entry",
            };
            var lines = MatchResultState.WrapPos(text, 3).Split('\n');
            var chip = Tag(string.Join("\n", lines), "mside-pos", cls, "f-body-bd");
            var longest = 0;
            foreach (var l in lines) if (l.Length > longest) longest = l.Length;
            if (longest >= 2) chip.AddToClassList(longest == 2 ? "played-pos--w2" : "played-pos--w3");
            if (lines.Length > 1) chip.AddToClassList("played-pos--multi");
            return chip;
        }

        /// <summary>
        /// 出場のしかた＝途中出場の札（リリーフ・代打・代走・守備。先発は無し）＋就いた位置の札。
        /// <paramref name="withHow"/>＝false は位置だけ（登板の記録＝リリーフは隣の「登板」の列で分かる）。
        /// </summary>
        public static VisualElement Appearance(AppearanceView a, bool withHow = true)
        {
            var row = new VisualElement();
            row.AddToClassList("appearance");
            if (a == null) return row;
            if (withHow && a.How.Length > 0) row.Add(Tag(a.How, "appearance__how", "f-body-bd"));
            if (a.Positions.Length > 0) row.Add(PlayedPositions(a.Positions, a.PositionKind));
            return row;
        }

        /// <summary>勝敗の札（勝・負・分）。</summary>
        public static Label Outcome(GameOutcome o)
            => o == GameOutcome.Win ? Tag("勝", "wl-tag", "wl-tag--w", "f-body-bd")
                : o == GameOutcome.Loss ? Tag("負", "wl-tag", "wl-tag--l", "f-body-bd")
                : Tag("分", "wl-tag", "wl-tag--d", "f-body-bd");

        private static Label Tag(string text, params string[] classes)
        {
            var l = new Label(text ?? "");
            foreach (var c in classes) l.AddToClassList(c);
            return l;
        }
    }
}
