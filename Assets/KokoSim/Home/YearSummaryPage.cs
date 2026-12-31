using System;
using KokoSim.Unity.Management;
using KokoSim.Unity.Shell;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Home
{
    /// <summary>
    /// 年度のまとめの画面（issue #3571・2026-12-31 オーナー決定）。ホームの全画面の幕。左＝監督の成長、右＝部費の決算。
    /// 中身は <see cref="YearSummaryService"/>、ここは描画と「次へ」の中継だけ。
    /// </summary>
    public sealed class YearSummaryPage
    {
        private readonly VisualElement _host, _skills, _money;
        private readonly Label _title, _before, _after;
        private readonly Button _ok;
        private readonly Action _onClosed;

        public YearSummaryPage(VisualElement host, Action onClosed)
        {
            _host = host;
            _onClosed = onClosed;
            if (_host == null) return;
            _title = _host.Q<Label>("ys-title");
            _skills = _host.Q("ys-skills");
            _money = _host.Q("ys-money");
            _before = _host.Q<Label>("ys-before");
            _after = _host.Q<Label>("ys-after");
            _ok = _host.Q<Button>("ys-ok");
            _ok.clicked += Close;
        }

        /// <summary>画面を離れるときの後始末（多重登録の防止＝OnDisable から呼ぶ）。</summary>
        public void Dispose()
        {
            if (_ok != null) _ok.clicked -= Close;
        }

        /// <summary>待ちがあれば開く（無ければ何もしない）。開けたら true。</summary>
        public bool OpenIfPending()
        {
            if (_host == null || !YearSummaryService.Pending) return false;
            var v = YearSummaryService.View;
            _title.text = v.Title;
            _skills.Clear();
            foreach (var s in v.Skills) _skills.Add(Skill(s));
            First(_skills, "ys-skill--first");
            _money.Clear();
            foreach (var m in v.Money)
            {
                var row = Box("ys-money__row");
                row.Add(Text(m.Name, "ys-money__k", "f-body-bd"));
                row.Add(Text(Signed(m.Amount), "ys-money__v", "f-num-bd"));
                _money.Add(row);
            }
            First(_money, "ys-money__row--first");
            _before.text = ManagementBoard.Man(v.FundsBefore);
            _after.text = ManagementBoard.Man(v.FundsAfter);
            _host.style.display = DisplayStyle.Flex;
            return true;
        }

        private void Close()
        {
            if (!YearSummaryService.Pending) return;
            YearSummaryService.Clear();
            _host.style.display = DisplayStyle.None;
            _onClosed?.Invoke();
        }

        private static VisualElement Skill(YearSummarySkill s)
        {
            var row = Box("ys-skill");
            row.Add(Box("mn-ic", "mn-ic--" + s.Picture, "ys-skill__ic"));
            row.Add(Text(s.Name, "ys-skill__name", "f-display"));
            var rank = KokoSim.Unity.Components.UiComponents.RankChipLegacy(KokoSim.Engine.Nation.Tiers.FromDisplayed(s.After).ToString());
            rank.AddToClassList("ys-skill__rank");
            row.Add(rank);

            // 棒: 始めの値までが濃い色、増えた分が緑（減った年は濃い色だけ）
            var bar = Box("ys-bar");
            var had = Box("ys-bar__had"); had.style.width = Length.Percent(Math.Min(s.Before, s.After)); bar.Add(had);
            var got = Box("ys-bar__got"); got.style.width = Length.Percent(Math.Max(0, s.Change)); bar.Add(got);
            row.Add(bar);

            row.Add(Text(s.Before.ToString(), "ys-skill__before", "f-num-bd"));
            row.Add(Text("▶", "ys-skill__arrow", "f-body"));
            row.Add(Text(s.After.ToString(), "ys-skill__after", "f-num-bd"));
            var change = Text(s.Change == 0 ? "" : Signed(s.Change), "ys-skill__change", "f-num-bd");
            change.EnableInClassList("ys-skill__change--down", s.Change < 0);
            row.Add(change);

            var marks = Box("ys-skill__marks");
            foreach (var m in s.Marks) marks.Add(Text(m, "ys-mark", "f-body-bd"));
            row.Add(marks);
            return row;
        }

        /// <summary>いちばん上の行（見出しのすぐ下なので罫線を引かない。USS に :first-child は無い）。</summary>
        private static void First(VisualElement list, string cls)
        {
            if (list.childCount > 0) list[0].AddToClassList(cls);
        }

        private static string Signed(int v) => (v < 0 ? "-" : "+") + ManagementBoard.Man(Math.Abs(v));

        private static VisualElement Box(params string[] classes)
        {
            var e = new VisualElement();
            foreach (var c in classes) e.AddToClassList(c);
            return e;
        }

        private static Label Text(string text, params string[] classes)
        {
            var l = new Label(text ?? "") { pickingMode = PickingMode.Ignore };
            foreach (var c in classes) l.AddToClassList(c);
            return l;
        }
    }
}
