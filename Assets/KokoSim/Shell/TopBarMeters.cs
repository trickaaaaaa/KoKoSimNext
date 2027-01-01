using KokoSim.Engine.Nation;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 共通トップバーの動的値（自校の表札＋部費残高・名声）の一括埋め（issue #172 追補 / #585）。
    /// 値は <see cref="ManagerService.Manager"/> と <see cref="NationService"/> が単一ソースで、
    /// 名声は全画面共通の <see cref="Tiers.FromStrength"/>（S〜G）で等級化し、
    /// 選手能力と同じレター画像チップ（KokoSimTheme.uss .grade--X）で表示する。
    /// 各画面のコントローラが ScoreboardStrip.Fill と並べて呼ぶ。
    ///
    /// <para><b>自校の表札（校章・校名・県名）もここが埋める</b>（issue #585）。校名・本拠県が
    /// プレイヤーの選択で変わるようになったため、UXML の既定値（「県立桜丘高校」）のままだと
    /// ホーム以外の全画面が別の学校の名前を出す＝実際にそうなっていた。</para>
    /// </summary>
    public static class TopBarMeters
    {
        private static readonly string[] Grades = { "S", "A", "B", "C", "D", "E", "F", "G" };

        public static void Fill(VisualElement root)
        {
            if (root == null) return;
            Set(root, "badge", BadgeOf(NationService.ManagerSchoolName));
            Set(root, "school-name", NationService.ManagerSchoolDisplayName);
            Set(root, "pref", PrefectureNames.JapaneseOf(NationService.PrefectureId));

            var m = ManagerService.Manager;
            Set(root, "funds", "¥" + FundsText.Floor(m.Funds) + "万");
            SetRank(root, "fame", Tiers.FromStrength(m.Fame).ToString());

            // チーム総合（ランクのチップ＋数字）。各画面のコントローラも team-rank を埋めるが、値は同じ単一ソース。
            var overall = TeamOverall.Of(RosterService.Active);
            var chip = root.Q<VisualElement>("team-rank");
            if (chip != null)
            {
                chip.Clear();
                chip.Add(KokoSim.Unity.Components.UiComponents.RankChipLegacy(Tiers.FromDisplayed(overall).ToString()));
            }
            Set(root, "team-rank-value", Tiers.DisplayPoints(overall).ToString());
            Set(root, "team-state", ChemistryDisplay.CurrentTeamStateWord());

            FillContract(root, m.Contract);

            // 校章のマスはスクールカラー（表示用の色）の地に白い頭文字。
            var badge = root.Q<Label>("badge");
            if (badge != null) badge.style.backgroundColor = SchoolAccent.ForManager();
        }

        /// <summary>監督契約（帯の真ん中・フリー監督だけ。issue #3638）: 夏の目標と、3年ぶんの「達成・未達成」。まだ夏が終わっていない年は「―」。</summary>
        private static void FillContract(VisualElement root, KokoSim.Engine.Career.ManagerContract c)
        {
            var box = root.Q<VisualElement>("tb-contract");
            if (box == null) return;
            box.EnableInClassList("sb2-contract--off", c == null);
            if (c == null) return;
            Set(root, "tb-contract-target", ManagerContractText.Target(c.Target));
            var years = root.Q<VisualElement>("tb-contract-years");
            years.Clear();
            for (var i = 0; i < KokoSim.Engine.Career.ManagerContract.Years; i++)
            {
                var col = new VisualElement();
                col.AddToClassList("sb2-contract__year");
                var head = new Label((i + 1) + "年目");
                head.AddToClassList("sb2-date__k");
                col.Add(head);
                var row = new VisualElement();
                row.AddToClassList("sb2-contract__row");
                var done = i < c.YearsDone;
                if (done)
                {
                    var mark = new VisualElement();
                    mark.AddToClassList("sb2-contract__mark");
                    mark.EnableInClassList("sb2-contract__mark--hit", c.Hit(i));
                    row.Add(mark);
                }
                var word = new Label(!done ? "―" : c.Hit(i) ? "達成" : "未達成");
                word.AddToClassList("sb2-contract__word");
                word.AddToClassList("f-body-bd");
                word.EnableInClassList("sb2-contract__word--hit", done && c.Hit(i));
                row.Add(word);
                col.Add(row);
                years.Add(col);
            }
        }

        /// <summary>校章代わりの1文字（校名の先頭字）。空なら「校」。</summary>
        private static string BadgeOf(string name)
            => string.IsNullOrEmpty(name) ? "校" : name.Substring(0, 1);

        private static void Set(VisualElement root, string name, string text)
        {
            var label = root.Q<Label>(name);
            if (label != null) label.text = text;
        }

        /// <summary>名声をレター画像チップにする（文字はレイアウト用に残し透明化）。</summary>
        private static void SetRank(VisualElement root, string name, string grade)
        {
            var label = root.Q<Label>(name);
            if (label == null) return;
            label.text = grade;
            foreach (var g in Grades) label.RemoveFromClassList("grade--" + g);
            label.AddToClassList("grade");
            label.AddToClassList("grade--" + grade);
            // .sb2-meter__v の文字色指定が .grade の透明化に勝つことがあるため、インラインで確実に消す。
            label.style.color = Color.clear;
        }
    }
}
