using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using KokoSim.Unity.MatchResult;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Components;

namespace KokoSim.Unity.Players
{
    /// <summary>
    /// 選手の詳細（設計書06 §3.2・PlayerList.uxml の右）。PlayerSelection.Index の1名を PlayerDetailState から
    /// 整形してバインドする。［能力］はスクロールなしの1画面、［成績］は通算の決め手の数字と「公式戦の歩み」（issue #3454）。
    /// マスターディテール化（issue #131）: 独立画面ではなく、PlayerList と同じ GameObject・同じ UIDocument に
    /// 同居させる。切替入口は <see cref="RenderForSelection"/>（PlayerListController が選手を替えるたびに呼ぶ）。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class PlayerDetailController : MonoBehaviour
    {
        private PlayerDetailState _state;
        private VisualElement _root;
        private RadarChartView _radar;
        private GrowthChartView _growth;
        private FieldDefenseMap _field;
        // 成長推移の分野タブ（0=打撃/1=投手/2=守備・走塁）。選手を替えても選んだ分野を保つ。
        private int _growthTab;
        private static readonly string[] GrowthTabNames = { "growth-tab-batting", "growth-tab-pitching", "growth-tab-defense" };

        // タブ: 0=能力 / 1=成績。通算の範囲: false=公式戦 / true=練習試合も含む。
        private int _tab;
        private bool _withPractice;
        private PlayerDetailView _view;

        // 試合結果を開いた選手と、そのときの「公式戦の歩み」の送り位置（戻ったら同じ所を見せる）。
        private int _walkReturnIndex = -1;
        private float _walkReturnOffset;

        // 能力バランスの半径比と軸ラベルの距離比（issue #1534: ホームのチームランクの6角形と同じく項目名を出す）。
        // 器は192×172＝短辺は高さ。頂点は 0.34（≒58px）、項目名の中心はその 1.32 倍に置く。
        private const float RadiusFactor = 0.34f;
        private const float LabelOffset = 1.32f;

        // 球種変化チャートは部品辞書（issue #94）。描画実体は PitchChartView。ここは器への差し込みだけを持つ。
        private PitchChartView _pitchChart;

        private void OnEnable()
        {
            _state = new PlayerDetailState();
            _root = GetComponent<UIDocument>().rootVisualElement;

            // レーダーは部品辞書の共通部品（チーム総合力・練習試合・試合開始前と同一の描画）。
            _radar = new RadarChartView(_root.Q<VisualElement>("radar"), RadiusFactor, LabelOffset,
                RadarLabelSize.Normal);

            _pitchChart = new PitchChartView(_root.Q<VisualElement>("pitch-chart"));

            _field = new FieldDefenseMap(new Vector2(78f, 28f));
            var field = _root.Q<VisualElement>("field-map");
            field?.Clear();
            field?.Add(_field);

            _growth = new GrowthChartView(_root.Q<VisualElement>("growth"), new[] { "1年", "2年", "3年" });
            for (var i = 0; i < GrowthTabNames.Length; i++)
            {
                var idx = i;
                WireClick(GrowthTabNames[i], () => { _growthTab = idx; ApplyGrowth(); });
            }

            WireClick("tab-abilities-btn", () => { _tab = 0; ApplyTab(); });
            WireClick("tab-stats-btn", () => { _tab = 1; ApplyTab(); });
            WireClick("scope-official", () => { _withPractice = false; RenderTotals(); });
            WireClick("scope-career", () => { _withPractice = true; RenderTotals(); });

            // 別画面「選手分析」への入口（設計書24 §14・issue #1959）。選手・タブの選択はこの画面に
            // そのまま残るので、戻り先は何もせず自然に元の選手・元のタブへ戻る。
            var openAnalytics = _root.Q<Button>("open-analytics");
            if (openAnalytics != null) openAnalytics.clicked += () => ScreenRouter.Instance?.ShowDeferred("PlayerAnalytics");

            Render();
            ApplyTab();
            RestoreWalk();
        }

        /// <summary>
        /// 名簿（PlayerListController）が選手を替えるたびに呼ぶ入口。PlayerSelection.Index は呼び出し側が更新済みの前提。
        /// 成績タブを出している間は、成績も描き直さないと数値が前の選手のまま残る。
        /// </summary>
        public void RenderForSelection()
        {
            Render();
            if (_tab == 1) RenderStats();
        }

        private void Render()
        {
            var v = _state.BuildView(PlayerSelection.Index);
            _view = v;

            Fill("number", int.TryParse(v.Number, out var number) ? new NumberPatch(number) : null);
            SetText("name", v.Name);
            SetDisplay("captain-badge", v.IsCaptain);
            Fill("meta-grade", UiComponents.GradeChip(v.GradeYear, UiComponents.GradeChipSize.Md));
            SetText("meta-tb", v.ThrowsBats);
            // 故障（設計書03 §3.5）: 怪我している時だけ警告色で出す（UI原則②）。
            SetDisplay("meta-injury", v.Injury.Length > 0);
            SetText("meta-injury", v.Injury);
            // 入部の条件（約束・設計書04 §2.4）: スタメン設定・交代画面と同じ共通のタグ。約束が無ければ出さない。
            Fill("meta-promise", v.Promise.Length > 0 ? UiComponents.PromiseTag(v.Promise, breaks: false) : null);

            BuildList("fielder-abils", v.FielderAbilities, BuildAbil);
            BuildList("pitcher-abils", v.PitcherAbilities, BuildAbil);
            _field.SetCards(v.Field);
            BuildList("hidden-list", v.Hidden, BuildHidden);

            // 球種変化チャート（全選手・未習得ならストレートのみ, Issue #93）。球速の表示はここだけ（issue #560）。
            _pitchChart?.SetData(v.HasPitchData ? PitchData.ToPitchChartData(v.Pitches, v.TopVelocityKmh) : null);

            BuildList("skills-list", v.Skills, BuildSkill);
            SetDisplay("skills-list", v.HasSkills);
            SetDisplay("skills-empty", !v.HasSkills);

            // レーダー描画データ更新（塗り色は総合ランク連動＝部品辞書の既定）。
            _radar.SetData(v.Radar, v.OverallGrade);

            ApplyGrowth();
        }

        private void ApplyGrowth()
        {
            for (var i = 0; i < GrowthTabNames.Length; i++)
                Toggle(GrowthTabNames[i], _growthTab == i);
            if (_view != null && _growthTab < _view.GrowthTabs.Count)
                _growth.SetData(_view.GrowthTabs[_growthTab]);
        }

        // ===== ［成績］（issue #3454） =====

        private void ApplyTab()
        {
            SetDisplay("tab-abilities", _tab == 0);
            SetDisplay("tab-stats", _tab == 1);
            Toggle("tab-abilities-btn", _tab == 0);
            Toggle("tab-stats-btn", _tab == 1);
            if (_tab == 1) RenderStats();
        }

        private void RenderStats()
        {
            RenderTotals();
            RenderWalk();
        }

        /// <summary>通算＝決め手の数字（打撃と投手。片方の記録しか無ければその側だけ）。</summary>
        private void RenderTotals()
        {
            Toggle("scope-official", !_withPractice);
            Toggle("scope-career", _withPractice);
            var totals = _state.BuildTotals(PlayerSelection.Index, _withPractice);
            var host = _root.Q<VisualElement>("career-totals");
            host?.Clear();
            SetDisplay("career-totals", !totals.IsEmpty);
            SetDisplay("stats-empty", totals.IsEmpty);
            if (host == null) return;
            foreach (var side in new[] { totals.Batting, totals.Pitching })
            {
                if (side.Count == 0) continue;
                var box = Box("pl-totals__side");
                box.style.flexGrow = side.Count;
                if (host.childCount > 0) box.AddToClassList("pl-totals__side--next");
                foreach (var t in side) box.Add(BuildTotal(t));
                host.Add(box);
            }
        }

        private static VisualElement BuildTotal(CareerTotal t)
        {
            var box = Box("pl-total");
            box.Add(Text(t.Label, "pl-total__k", "f-body"));
            var value = Box("pl-total__v");
            value.Add(UiComponents.SetInnings(Text("", "f-num-bd"), t.Value));
            if (t.Unit.Length > 0) value.Add(Text(t.Unit, "nu-unit", "f-minor"));
            box.Add(value);
            if (t.TeamRank > 0)
            {
                var rank = Text("チーム" + t.TeamRank + "位", "pl-rank", "f-body-bd");
                if (t.TeamRank == 1) rank.AddToClassList("pl-rank--1");
                box.Add(rank);
            }
            return box;
        }

        /// <summary>公式戦の歩み＝大会ごとの見出しと、1試合1行。行を押すとその試合の結果画面を開く。</summary>
        private void RenderWalk()
        {
            var list = _root.Q<ScrollView>("career-walk");
            if (list == null) return;
            list.Clear();
            list.scrollOffset = Vector2.zero;
            var cups = _state.BuildCups(PlayerSelection.Index);
            SetDisplay("career-walk-panel", cups.Count > 0);
            foreach (var cup in cups)
            {
                list.Add(BuildCup(cup));
                foreach (var g in cup.Games) list.Add(BuildGame(g));
            }
        }

        private static VisualElement BuildCup(CareerCup cup)
        {
            var head = Box("pl-cup");
            head.Add(UiComponents.GradeChip(cup.GradeYear));
            head.Add(Text(cup.Title, "pl-cup__title", "f-display"));
            head.Add(Text(cup.Result, "pl-cup__result", "f-body-bd"));
            if (cup.UniformNumber > 0) head.Add(new NumberPatch(cup.UniformNumber));
            var sum = Box("pl-cup__sum");
            foreach (var c in cup.Summary)
            {
                sum.Add(Text(c.Label, "pl-cup__k", "f-body"));
                sum.Add(Text(c.Value, "pl-cup__v", "f-num-bd"));
            }
            head.Add(sum);
            return head;
        }

        private VisualElement BuildGame(CareerGameRow g)
        {
            var row = Box("pl-game");
            row.Add(Text(g.Date, "pl-game__date", "f-num"));
            row.Add(Text(g.Round, "pl-game__round", "f-body"));
            var opp = Box("pl-game__opp");
            var oppName = Text(g.Opponent, "f-body-bd");
            opp.Add(oppName);
            UiComponents.ShrinkToFit(oppName);
            row.Add(opp);
            var score = Box("pl-game__score");
            score.Add(BoxChips.Outcome(g.Outcome));
            score.Add(Text(g.Score, "pl-game__runs", "f-num-bd"));
            row.Add(score);
            row.Add(Text(g.Appearance.Order, "pl-game__order", "f-body-bd"));
            row.Add(BoxChips.Appearance(g.Appearance));
            var pas = Box("pl-game__pas");
            foreach (var c in g.PlateAppearances) pas.Add(BoxChips.PlateAppearance(c));
            row.Add(pas);
            if (g.Pitching.Count > 0)
            {
                var pitching = new VisualElement();
                foreach (var p in g.Pitching) pitching.Add(BuildOuting(p));
                row.Add(pitching);
            }
            var record = g.Record;
            row.RegisterCallback<ClickEvent>(_ => OpenGame(record));
            return row;
        }

        // 投球の内容（回・被安打・奪三振・失点）。同じ試合で2度登板したら2段になる。
        private static VisualElement BuildOuting(KokoSim.Engine.Stats.MatchRecordPitcher p)
        {
            var line = Box("pl-outing");
            line.Add(Outing(p.InningsText, "回", "pl-outing__inn", "f-num"));
            line.Add(Outing(p.Hits.ToString(), "安", "pl-outing__h", "f-num"));
            line.Add(Outing(p.StrikeOuts.ToString(), "振", "pl-outing__k", "f-num"));
            line.Add(Outing(p.Runs.ToString(), "失点", "pl-outing__r", "f-num-bd"));
            return line;
        }

        private static VisualElement Outing(string value, string unit, string column, string font)
        {
            var c = Box("pl-outing__c");
            c.AddToClassList(column);
            c.Add(UiComponents.SetInnings(Text("", font), value, fracPx: 12));
            c.Add(Text(unit, "f-minor"));
            return c;
        }

        /// <summary>その試合の結果画面を開く（記録画面の戦績と同じ入口）。閉じると同じ選手・同じタブ・同じ送り位置へ戻る。</summary>
        private void OpenGame(KokoSim.Engine.Stats.MatchRecord record)
        {
            _walkReturnIndex = PlayerSelection.Index;
            _walkReturnOffset = _root.Q<ScrollView>("career-walk")?.scrollOffset.y ?? 0f;
            MatchResultController.ShowPast(record, () =>
            {
                PlayerSelection.Pinned = true;
                ScreenRouter.Instance?.ShowDeferred("PlayerList");
            });
        }

        private void RestoreWalk()
        {
            var back = _tab == 1 && _walkReturnIndex == PlayerSelection.Index;
            _walkReturnIndex = -1;
            var list = _root.Q<ScrollView>("career-walk");
            if (!back || list == null || _walkReturnOffset <= 0f) return;
            void OnLayout(GeometryChangedEvent _)
            {
                list.contentContainer.UnregisterCallback<GeometryChangedEvent>(OnLayout);
                list.scrollOffset = new Vector2(0f, _walkReturnOffset);
            }
            list.contentContainer.RegisterCallback<GeometryChangedEvent>(OnLayout);
        }

        // ===== 行ビルダー =====

        private static VisualElement BuildAbil(AbilityBar a)
            => UiComponents.AbilityRow(new AbilityRowData
            {
                Label = a.Label,
                Value = a.Value.ToString(),
                Pct = a.Pct,
                Grade = a.Grade,
                ValueBeforeBar = true,
            });

        private static VisualElement BuildHidden(HiddenParam h)
        {
            var row = HiddenRow(h.Key, h.Known ? h.Value : null);
            if (h.Axes == null && h.Fields == null) return row;

            var block = new VisualElement();
            block.Add(row);
            if (h.Fields != null)
            {
                // 成長タイプの行は、その下に分野ごとの見立てを横に並べる（issue #3455）
                var fields = Box("pl-hidfields");
                foreach (var f in h.Fields)
                {
                    var cell = Box("pl-hidfields__c");
                    cell.Add(Text(f.Key, "pl-hid__k", "f-body"));
                    cell.Add(HiddenValue(f.Known ? f.Value : null));
                    fields.Add(cell);
                }
                block.Add(fields);
                return block;
            }

            // 性格の行は、その下に4軸の見立てを並べる（設計書23 §4・issue #935）。見誤ることもあるので値は出さず、
            // 高い側か低い側かの言葉だけ（未判明は「？」）
            var axes = Box("pl-axes");
            foreach (var a in h.Axes)
                axes.Add(HiddenRow(a.AxisName, a.SeenHigh is { } high ? (high ? a.HighWord : a.LowWord) : null));
            block.Add(axes);
            return block;
        }

        private static VisualElement HiddenRow(string key, string value)
        {
            var row = Box("pl-hid");
            row.Add(Text(key, "pl-hid__k", "f-body"));
            row.Add(HiddenValue(value));
            return row;
        }

        private static Label HiddenValue(string value)
            => value != null ? Text(value, "pl-hid__v", "f-body-bd") : Text("？", "pl-hid__unknown", "f-minor");

        private static VisualElement BuildSkill(SkillInfo s)
        {
            var row = Box("pl-skill");
            row.Add(Text(s.Name, "pl-skill__name", "f-body-bd"));
            row.Add(Text(s.Desc, "pl-skill__desc", "f-body"));
            return row;
        }

        // ===== 補助 =====

        private void WireClick(string name, System.Action onClick)
            => _root.Q<Label>(name)?.RegisterCallback<ClickEvent>(_ => onClick());

        private void Toggle(string name, bool on) => _root.Q(name)?.EnableInClassList("sbk-seg__opt--on", on);

        private static VisualElement Box(string cls)
        {
            var e = new VisualElement();
            e.AddToClassList(cls);
            return e;
        }

        private static Label Text(string text, params string[] classes)
        {
            var l = new Label(text ?? "");
            foreach (var c in classes) l.AddToClassList(c);
            return l;
        }

        /// <summary>器の中身を1つに入れ替える（null なら空にして消す）。</summary>
        private void Fill(string host, VisualElement content)
        {
            var box = _root.Q<VisualElement>(host);
            if (box == null) return;
            box.Clear();
            if (content != null) box.Add(content);
            box.style.display = content != null ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void SetText(string name, string text)
        {
            var l = _root.Q<Label>(name);
            if (l != null) l.text = text;
        }

        private void SetDisplay(string name, bool visible)
        {
            var e = _root.Q<VisualElement>(name);
            if (e != null) e.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void BuildList<T>(string container, List<T> items, System.Func<T, VisualElement> builder)
        {
            var box = _root.Q<VisualElement>(container);
            if (box == null) return;
            box.Clear();
            foreach (var it in items) box.Add(builder(it));
        }
    }
}
