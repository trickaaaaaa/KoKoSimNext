using System.Collections.Generic;
using System.Linq;
using KokoSim.Unity.Components;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Squad;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Home
{
    /// <summary>
    /// ホームの「チームランク」を押すと、その場で広がるパネル（設計書06 §3.1a・2026-12-30 オーナー決定「A ホームに畳む」）。
    /// 左＝6角形（次の相手・県の上位・甲子園に出る学校を重ねられる）、右＝6つの力と、支えている選手3人ずつ。
    /// 前にあった「チーム総合力」の画面は、これに置き換えて無くした。中身は <see cref="TeamStrengthState"/>。
    /// </summary>
    public sealed class TeamRankPanel
    {
        /// <summary>広がる前の幅（チームランクのカードの幅）[px]。</summary>
        private const float CardWidth = 372f;
        private const int OpenMs = 160;

        private readonly VisualElement _host, _chip, _rows, _seg;
        private readonly Label _value;
        private readonly Button _close;
        private readonly RadarChartView _radar;
        private List<TeamCompareTarget> _targets = new List<TeamCompareTarget>();
        private int _target;

        public TeamRankPanel(VisualElement host)
        {
            _host = host;
            if (_host == null) return;
            _chip = _host.Q("tr-chip");
            _value = _host.Q<Label>("tr-value");
            _rows = _host.Q("tr-rows");
            _seg = _host.Q("tr-seg");
            _close = _host.Q<Button>("tr-close");
            _radar = new RadarChartView(_host.Q("tr-radar"), 0.38f, 1.16f, RadarLabelSize.Large);
            _close.clicked += Close;
        }

        public bool IsOpen { get; private set; }

        /// <summary>画面を離れるときの後始末（多重登録の防止＝OnDisable から呼ぶ）。</summary>
        public void Dispose()
        {
            if (_close != null) _close.clicked -= Close;
            IsOpen = false;
        }

        public void Open(Color accent)
        {
            if (_host == null || IsOpen) return;
            IsOpen = true;
            _target = 0;
            Render(accent);
            _host.style.display = DisplayStyle.Flex;
            var folded = _host.parent != null ? Mathf.Max(0f, _host.parent.contentRect.width - CardWidth) : 0f;
            if (float.IsNaN(folded)) folded = 0f;
            _host.experimental.animation.Start(1f, 0f, OpenMs, (e, v) => e.style.marginRight = folded * v)
                .Ease(UnityEngine.UIElements.Experimental.Easing.OutCubic);
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            _host.style.display = DisplayStyle.None;
        }

        /// <summary>週や日が進んだときに、開いたまま中身だけ新しくする。</summary>
        public void Refresh(Color accent)
        {
            if (IsOpen) Render(accent);
        }

        private void Render(Color accent)
        {
            var v = new TeamStrengthState().BuildDetail();
            _chip.Clear();
            _chip.Add(UiComponents.RankChipLegacy(v.OverallGrade));
            _value.text = v.OverallValue.ToString();
            foreach (var a in v.Radar) a.ValueText = "";   // 数字は右の行に出す
            _radar.SetData(v.Radar, v.OverallGrade);
            _radar.SetAccent(accent);

            _rows.Clear();
            foreach (var f in v.Factors) _rows.Add(FactorRow(f));

            _targets = TeamStrengthState.CompareTargets();
            _target = Mathf.Clamp(_target, 0, _targets.Count - 1);
            RenderCompare();
        }

        internal void Compare(int index)
        {
            _target = index;
            RenderCompare();
        }

        private void RenderCompare()
        {
            _seg.Clear();
            for (var i = 0; i < _targets.Count; i++)
            {
                var index = i;
                var b = new Button(() => Compare(index)) { text = _targets[i].Label, name = "tr-compare-" + i };
                b.AddToClassList("tr-seg__btn");
                b.AddToClassList(i == _target ? "f-body-bd" : "f-body");
                b.EnableInClassList("tr-seg__btn--on", i == _target);
                _seg.Add(b);
            }
            _radar.SetCompare(TeamRadarAxes.WithoutNumbers(_targets[_target].Profile()).Select(a => a.Value01).ToList());
        }

        private static VisualElement FactorRow(TeamFactorRow f)
        {
            var row = Box("tr-row");
            row.Add(Text(f.Label, "tr-row__k", "f-body-bd"));
            row.Add(UiComponents.RankChip(f.Grade));
            row.Add(Text(f.Value.ToString(), "tr-row__v", "f-num-bd"));
            var who = Box("tr-row__who");
            foreach (var s in f.Supporters)
            {
                var p = Box("tr-who");
                p.Add(Text(s.Name.Replace('　', ' '), "tr-who__n", "f-display"));
                p.Add(UiComponents.RankChip(s.Grade, RankChipSize.Small));
                p.Add(Text(s.Value.ToString(), "tr-who__v", "f-num-bd"));
                who.Add(p);
            }
            row.Add(who);
            return row;
        }

        private static VisualElement Box(string cls)
        {
            var e = new VisualElement();
            e.AddToClassList(cls);
            return e;
        }

        private static Label Text(string text, params string[] classes)
        {
            var l = new Label(text);
            foreach (var c in classes) l.AddToClassList(c);
            return l;
        }
    }
}
