using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;      // Tiers（ランクの単一ソース）
using KokoSim.Engine.Players;
using KokoSim.Unity.Components;   // 部品辞書（RankChip / AbilityRow / StatTable / PitchChartView / PositionChip / MemberFieldArtElement）
using KokoSim.Unity.Shell;        // ConditionFace
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 試合中の選手能力ビューア（issue #602 → #923 → #3432 で作り直し・案A「1人を大きく」）。<c>scout-modal</c> にバインドする。
    /// タイム（<c>pause-modal</c>）から開き、閉じるとポップアップへ戻る（交代モーダルと同じ構造）。
    ///
    /// <para>左は選ぶための名簿だけ（打順・守備位置・背番号・名前・調子の顔・学年。能力の列は無い）。右は選んだ1人を大きく:
    /// 見出し／<b>野手能力</b>（ランク＋数字）／<b>守備力</b>（球場の図）／<b>投手能力</b>（＋持ち球チャート）／成績（打撃と投球）。
    /// 野手・投手の切り替えは無く、全員に両方を出す（役割でゲートしない・#93/#381）。何も当てていないときは1番打者を出す。
    /// 見た目は選手交代（<c>sx-*</c>）にそろえ、局面と得点は出さない。</para>
    ///
    /// <para><b>守備力の図</b>（<see cref="MemberFieldArtElement"/>＝メンバー設定と同じ絵）: 自校は9つの位置すべてに値を出す
    /// （選手交代と同じ <see cref="MatchLiveStatsProvider.AptitudeValuesOf"/>）。相手校は守備力が位置の適性を掛けず地力のまま（#1268）
    /// なので、<b>いま守っている位置</b>だけ値を出し、ほかは位置のチップだけの半透明のカード。いま守っている位置は赤い枠
    /// （DH・控えには付かない）。「この位置が向いている」と勧める印は付けない。何を出すかは engine の
    /// <see cref="MatchScoutView"/> が決める。</para>
    ///
    /// <para><b>出さないもの</b>: ゲームが選手に付けた本来の守備位置（位置は「いま試合で就いている位置」だけ＝DH の打者は「指」・
    /// issue #931）・相手校の特殊能力（試合中は開示しない）。</para>
    ///
    /// <para><b>開示度</b>: 相手校も自校と同じく数値まで全開示する（見極め/Insight によるぼかしはしない・issue #602 確認済み仕様）。</para>
    ///
    /// <para><b>読むだけ</b>＝エンジンに一切触れない。<see cref="MatchProgression.SubstitutionOptions"/> と
    /// 今日の成績（<see cref="MatchProgression.TodayBattingOf"/> 等）は観測データを組んで返すだけで状態を変えず、
    /// 乱数も引かない＝伝令は減らず、開閉・カーソル移動が試合結果に影響しない（不変条件#2）。
    /// 能力の列・並び・ラベルは <see cref="MatchAbilityColumns"/> が単一ソース。</para>
    /// </summary>
    public sealed class MatchScoutPanel
    {
        private readonly VisualElement _root;
        private readonly MatchLiveStatsProvider _stats;

        private VisualElement _scrim, _teams, _detailHost;
        private ScrollView _rowsHost;

        private MatchProgression _prog;
        private bool _managerIsAway;
        private string _awayName = "", _homeName = "";
        private int _awaySchoolId = int.MinValue, _homeSchoolId = int.MinValue;
        private bool _open;

        /// <summary>true＝自校／false＝相手を名簿に出している。</summary>
        private bool _ownTeam = true;

        // 名簿の行と、その見た目（詳細に出している行の印を付け替えるため）。
        private IReadOnlyList<ScoutRosterRow> _rows = new List<ScoutRosterRow>();
        private readonly List<VisualElement> _rowEls = new List<VisualElement>();

        /// <summary>詳細に出している行（-1＝まだ当てていない＝1番打者）。</summary>
        private int _shown = -1;

        // 球場の図（描き直しのたびに作り直す。レイアウト確定後にカードを置く）。
        private MemberFieldArtElement _fieldArt;
        private VisualElement _fieldSlots;

        private const float CardW = 98f;
        private const float EmptyCardW = 42f;   // 値の無い位置＝位置のチップだけ
        private const float CardH = 38f;

        public MatchScoutPanel(VisualElement root, MatchLiveStatsProvider stats)
        {
            _root = root;
            _stats = stats;
        }

        /// <summary>開いている間は裏の進行（自動再生・次の打席へ）を止める（交代モーダルと同じ扱い）。</summary>
        public bool IsOpen => _open;

        public void Bind()
        {
            _scrim = _root.Q<VisualElement>("scout-modal");
            _teams = _root.Q<VisualElement>("mscout-teams");
            _rowsHost = _root.Q<ScrollView>("mscout-rows");
            _detailHost = _root.Q<VisualElement>("mscout-detail");

            _closeButton = _root.Q<Button>("mscout-close");
            if (_closeButton != null)
            {
                if (_closeButton.Q<LineIcon>() == null) _closeButton.Add(new LineIcon(LineIcon.Kind.Close));
                _closeButton.clicked += Close;
            }
            Close();
        }

        private Button _closeButton;

        /// <summary>Bind で登録した購読を外す（画面を離れるたびに呼ぶ。外さないと OnEnable の往復で積み上がる）。</summary>
        public void Unbind()
        {
            if (_closeButton != null) _closeButton.clicked -= Close;
            _closeButton = null;
            _open = false;
        }

        /// <summary>この試合の進行体・自校の攻守・両校の表示名と校IDを差し替える（試合ごとに呼ぶ）。</summary>
        public void SetMatch(MatchProgression prog, bool managerIsAway, string awayName, string homeName,
            int awaySchoolId, int homeSchoolId, System.Func<bool?> shownOffenseIsTop = null)
        {
            _shownOffenseIsTop = shownOffenseIsTop;
            _prog = prog;
            _managerIsAway = managerIsAway;
            _awayName = awayName ?? "";
            _homeName = homeName ?? "";
            _awaySchoolId = awaySchoolId;
            _homeSchoolId = homeSchoolId;
            Close();
        }

        public void Open()
        {
            if (_prog == null || _scrim == null) return;
            _open = true;
            _ownTeam = true;   // 開くたびに自校の1番打者から
            _shown = -1;
            _scrim.style.display = DisplayStyle.Flex;
            Render();
        }

        public void Close()
        {
            _open = false;
            if (_scrim != null) _scrim.style.display = DisplayStyle.None;
        }

        // ── いま名簿に出している校 ──────────────────────────────

        // engine の観測 seam は「先攻(away)か」で引くので、自校の攻守から相手を出す。
        private System.Func<bool?> _shownOffenseIsTop;   // 画面の半回（issue #2926。交代パネルと同じ）
        private bool TeamIsAway => _ownTeam ? _managerIsAway : !_managerIsAway;
        private int SchoolId => TeamIsAway ? _awaySchoolId : _homeSchoolId;

        private string OwnName => _managerIsAway ? _awayName : _homeName;
        private string OppName => _managerIsAway ? _homeName : _awayName;

        // ── 描画 ────────────────────────────────────────────────

        private void Render()
        {
            if (_prog == null) return;

            // 校名のタブ（自校・相手）。局面と得点は出さない。
            if (_teams != null)
            {
                _teams.Clear();
                AddTeamTab(OwnName, true);
                AddTeamTab(OppName, false);
            }

            _rows = MatchScoutView.Roster(_prog.SubstitutionOptions(TeamIsAway, _shownOffenseIsTop?.Invoke()));
            if (_shown >= _rows.Count) _shown = -1;
            RenderList();
            RenderDetail();
        }

        private void AddTeamTab(string name, bool own)
        {
            var tab = new Label(name);
            tab.AddToClassList("sx-kinds__item");
            tab.AddToClassList("f-display");
            if (own == _ownTeam) tab.AddToClassList("sx-kinds__item--on");
            tab.RegisterCallback<ClickEvent>(_ =>
            {
                if (own == _ownTeam) return;
                _ownTeam = own;
                _shown = -1;   // 校を替えたらその校の1番打者から
                Render();
            });
            _teams.Add(tab);
        }

        private void RenderList()
        {
            if (_rowsHost == null) return;
            _rowsHost.Clear();
            _rowEls.Clear();

            ScoutSection? section = null;
            var shown = ShownIndex();
            for (var i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                if (section != r.Section)
                {
                    section = r.Section;
                    var label = SectionLabel(r.Section);
                    if (label != null) _rowsHost.Add(Section(label));
                }
                var el = Row(r);
                el.EnableInClassList("mscout-row--shown", i == shown);
                var index = i;
                // 当てた行を詳細に出す。外しても戻さない＝詳細へカーソルを動かす途中で別の行を
                // 通っても、最後に当てた1人が残る。
                el.RegisterCallback<PointerEnterEvent>(_ => Show(index));
                el.RegisterCallback<ClickEvent>(_ => Show(index));
                _rowsHost.Add(el);
                _rowEls.Add(el);
            }

            var hasReserves = false;
            foreach (var r in _rows) if (r.Section == ScoutSection.Reserves) { hasReserves = true; break; }
            if (!hasReserves)
            {
                _rowsHost.Add(Section(SectionLabel(ScoutSection.Reserves)));
                _rowsHost.Add(UiComponents.EmptyState("控えはいない。"));
            }
        }

        private void Show(int index)
        {
            if (index == ShownIndex()) return;
            var prev = ShownIndex();
            _shown = index;
            if (prev >= 0 && prev < _rowEls.Count) _rowEls[prev].RemoveFromClassList("mscout-row--shown");
            if (index >= 0 && index < _rowEls.Count) _rowEls[index].AddToClassList("mscout-row--shown");
            RenderDetail();
        }

        /// <summary>詳細に出す行の添字（まだ当てていなければ1番打者）。</summary>
        private int ShownIndex()
        {
            if (_shown >= 0 && _shown < _rows.Count) return _shown;
            var def = MatchScoutView.DefaultRow(_rows);
            if (def == null) return -1;
            for (var i = 0; i < _rows.Count; i++)
                if (ReferenceEquals(_rows[i], def)) return i;
            return -1;
        }

        /// <summary>打線の上には見出しを置かない（打順9人が先頭）。</summary>
        private static string SectionLabel(ScoutSection s) => s switch
        {
            ScoutSection.Lineup => null,
            ScoutSection.Pitcher => "投手",
            _ => "控え",
        };

        // ── 詳細（右） ──────────────────────────────────────────

        private void RenderDetail()
        {
            if (_detailHost == null) return;
            _detailHost.Clear();
            _fieldArt = null;
            _fieldSlots = null;

            var index = ShownIndex();
            if (index < 0) return;
            var row = _rows[index];
            var p = row.Player;
            var schoolId = SchoolId;

            var d = MatchScoutView.Detail(row, own: _ownTeam,
                _prog.TodayBattingOf(TeamIsAway, p), _prog.TodayPitchingOf(TeamIsAway, p),
                _stats?.CareerBatting(schoolId, p.SourceId), _stats?.CareerPitching(schoolId, p.SourceId));

            _detailHost.Add(DetailHead(d, schoolId));

            var cols = new VisualElement();
            cols.AddToClassList("mscout-cols");

            // 持ち球チャート（両校）。球速はストレートに出るので、チャートが出るときは能力の行から落とす
            // （交代モーダルと同じ・issue #560）。
            var chart = _stats?.PitchChartOf(schoolId, p);
            var hasChart = chart != null && chart.Count > 0;

            cols.Add(Pane("野手能力", "mscout-pane--abil", AbilityRows(MatchAbilityColumns.Fielder, p, hasChart, skipMental: false)));
            cols.Add(Pane("守備力", "mscout-pane--field", FieldPane(row, d, schoolId)));
            var pitch = AbilityRows(MatchAbilityColumns.Pitcher, p, hasChart, skipMental: true);
            if (hasChart)
            {
                var host = new VisualElement();
                host.AddToClassList("mscout-pitch");
                new PitchChartView(host).SetData(chart);
                pitch.Add(host);
            }
            cols.Add(Pane("投手能力", "mscout-pane--pitch", pitch));
            _detailHost.Add(cols);

            _detailHost.Add(StatsSection(d));
        }

        /// <summary>見出し: 背番号・名前（大きく）・調子の顔・いまの守備位置・学年・投打・特殊能力（自校だけ）。</summary>
        private VisualElement DetailHead(ScoutDetail d, int schoolId)
        {
            var p = d.Player;
            var head = new VisualElement();
            head.AddToClassList("mscout-head");

            if (p.UniformNumber > 0)
            {
                var no = new Label(p.UniformNumber.ToString());
                no.AddToClassList("sx-num");
                no.AddToClassList("sx-num--card");
                no.AddToClassList("f-num-bd");
                head.Add(no);
            }
            var name = new Label(p.Name);
            name.AddToClassList("mscout-head__name");
            name.AddToClassList("f-display");   // 人名は明朝（書体3役）
            head.Add(name);

            var face = Face(schoolId, p, "sx-face24");
            if (face != null) head.Add(face);
            // 位置は「いま試合で就いている位置」だけ（控えは無し）。ゲームが付けた本来の位置は出さない（#931）。
            if (d.Position is { } pos)
            {
                var chip = new PositionChip(MatchLiveStatsProvider.PosAbbr(pos));
                chip.AddToClassList("sx-pos24");
                head.Add(chip);
            }
            if (p.Grade > 0)
            {
                var grade = UiComponents.GradeChip(p.Grade, UiComponents.GradeChipSize.Md);
                grade.AddToClassList("mscout-head__grade");
                head.Add(grade);
            }
            // 投打だけ（投法は出さない＝試合中の画面は「右投右打」に揃える。選手詳細は投法つきのまま・issue #2248）
            var hand = new Label(HandednessLabels.Combined(p.Throws, p.Bats));
            hand.AddToClassList("sx-hand");
            head.Add(hand);

            if (d.ShowSkills)
            {
                var skills = UiComponents.SkillChipsFor(_stats?.OwnSkills(schoolId, p.SourceId), 6, "mscout-head__skills");
                if (skills != null) head.Add(skills);
            }
            return head;
        }

        private ConditionFace Face(int schoolId, Player p, string cls)
        {
            if (_stats == null || p == null) return null;
            var face = new ConditionFace();
            face.AddToClassList(cls);
            face.Set(_stats.ConditionOf(schoolId, p.SourceId, p.ConditionValue, p.Name));
            face.SetEstimated(_stats.IsConditionEstimated(schoolId));
            return face;
        }

        private static VisualElement Pane(string title, string cls, VisualElement body)
        {
            var pane = new VisualElement();
            pane.AddToClassList("mscout-pane");
            pane.AddToClassList(cls);
            var head = new VisualElement();
            head.AddToClassList("sx-colhead");
            var name = new Label(title);
            name.AddToClassList("sx-colhead__name");
            name.AddToClassList("f-display");
            head.Add(name);
            pane.Add(head);
            body.AddToClassList("mscout-pane__body");
            pane.Add(body);
            return pane;
        }

        // ── 能力（ランク＋数字。横棒は無い） ──

        private static VisualElement AbilityRows(IReadOnlyList<AbilityColumn> columns, Player p, bool hasChart, bool skipMental)
        {
            var host = new VisualElement();
            foreach (var c in columns)
            {
                if (c.OnPitchChart && hasChart) continue;
                if (skipMental && c.Label == "精神力") continue;   // 野手能力の欄に出ている
                host.Add(AbilityRowOf(c, p));
            }
            return host;
        }

        /// <summary>
        /// 能力1行（部品 AbilityRow・行高32pxの組・横棒なし）。優劣軸＝ランクチップ＋数字。球速は km/h の実寸（ランク化しない・issue #94）。
        /// </summary>
        private static VisualElement AbilityRowOf(AbilityColumn c, Player p)
        {
            var v = c.Get(p);
            var data = new AbilityRowData { Label = c.Label, Size = AbilityRowSize.Compact, HideBar = true, ValueWithoutBar = true, KeepChipSlot = true };
            if (v < 0)
            {
                data.Value = "—";
                return UiComponents.AbilityRow(data);
            }
            switch (c.Kind)
            {
                case AbilityColumnKind.Unit:
                    data.Value = v.ToString();
                    data.Unit = "km/h";
                    data.ValueWithoutBar = false;
                    break;
                default:
                    data.Grade = Tiers.FromStrength(v).ToString();
                    data.Value = v.ToString();
                    break;
            }
            return UiComponents.AbilityRow(data);
        }

        // ── 守備力（球場の図） ──

        private VisualElement FieldPane(ScoutRosterRow row, ScoutDetail d, int schoolId)
        {
            var field = new VisualElement();
            field.AddToClassList("mscout-field");

            _fieldArt = new MemberFieldArtElement();
            field.Add(_fieldArt);
            _fieldSlots = new VisualElement();
            _fieldSlots.AddToClassList("mscout-field__slots");
            _fieldSlots.pickingMode = PickingMode.Ignore;
            field.Add(_fieldSlots);

            // 自校だけ9つの位置の値（選手交代と同じ源）。相手校・名簿外は null＝いま守っている位置だけ。
            var own = _stats?.AptitudeValuesOf(schoolId, row.Player.SourceId);
            var cards = MatchScoutView.FieldCards(row.Position, own, row.Player.Fielding);
            for (var i = 0; i < cards.Count; i++) _fieldSlots.Add(FieldCard(cards[i], i));

            var art = _fieldArt;
            art.RegisterCallback<GeometryChangedEvent>(_ => PositionFieldCards(art, _fieldSlots));
            return field;
        }

        private static PositionChip CardChip(FieldPosition pos)
        {
            var chip = new PositionChip(MatchLiveStatsProvider.PosAbbr(pos));
            chip.AddToClassList("sx-pos24");
            return chip;
        }

        private static VisualElement FieldCard(ScoutFieldCard c, int index)
        {
            var card = new VisualElement { userData = index };
            card.AddToClassList("mscout-fcard");
            card.pickingMode = PickingMode.Ignore;
            if (c.IsNow) card.AddToClassList("mscout-fcard--now");
            if (c.Value is not { } v)
            {
                card.AddToClassList("mscout-fcard--empty");   // 位置のチップだけの小さい半透明のカード
                card.Add(CardChip(c.Position));
                return card;
            }
            card.Add(CardChip(c.Position));
            card.Add(UiComponents.RankChip(Tiers.FromStrength(v).ToString(), RankChipSize.Small));
            var num = new Label(v.ToString());
            num.AddToClassList("mscout-fcard__v");
            num.AddToClassList("f-num-bd");
            card.Add(num);
            return card;
        }

        // カードの中心を球場の絵の座標へ合わせる（絵が縮めば置き場所も同じ倍率で動く。カードの大きさは変えない）。
        private static void PositionFieldCards(MemberFieldArtElement art, VisualElement slots)
        {
            if (art == null || slots == null || art.Scale <= 0f) return;
            foreach (var child in slots.Children())
            {
                if (!(child.userData is int n) || n < 0 || n >= MemberFieldArtElement.CardCenter.Length) continue;
                var c = art.ToLocal(MemberFieldArtElement.CardCenter[n]);
                child.style.left = c.x - (child.ClassListContains("mscout-fcard--empty") ? EmptyCardW : CardW) * 0.5f;
                child.style.top = c.y - CardH * 0.5f;
            }
        }

        // ── 成績（左＝打撃・右＝投球。指標を横に並べ、行は今日・通算。記録の無い側・行は出さない） ──

        private static VisualElement StatsSection(ScoutDetail d)
        {
            var section = new VisualElement();
            section.AddToClassList("mscout-stats");   // 高さを固定＝行数が変わっても上の線が動かない
            // 片側しか無くても器は2つ置く＝打撃はいつも左半分、投球はいつも右半分
            section.Add(StatsSide(d.HasBatting ? d.BattingStats : null, d.StatScopes, right: false));
            section.Add(StatsSide(d.HasPitching ? d.PitchingStats : null, d.StatScopes, right: true));
            return section;
        }

        private static VisualElement StatsSide(IReadOnlyList<ScoutStatRow> stats, IReadOnlyList<string> scopes, bool right)
        {
            var side = new VisualElement();
            side.AddToClassList("mscout-stats__side");
            if (right) side.AddToClassList("mscout-stats__side--right");
            if (stats == null) return side;

            var labels = new List<string>(stats.Count);
            var today = new List<string>(stats.Count);
            var career = new List<string>(stats.Count);
            foreach (var s in stats)
            {
                labels.Add(s.Label);
                today.Add(s.Today);
                career.Add(s.Career);
            }
            var rows = new List<(string, IReadOnlyList<string>)>(2);
            if (HasRecord(today)) rows.Add((scopes[0], today));
            if (HasRecord(career)) rows.Add((scopes[1], career));
            side.Add(UiComponents.StatTable(labels, rows));
            return side;
        }

        private static bool HasRecord(List<string> values)
        {
            foreach (var v in values) if (v != "—") return true;
            return false;
        }

        // ── 名簿（左） ──────────────────────────────────────────

        private static VisualElement Section(string text)
        {
            var label = new Label(text);
            label.AddToClassList("mscout-section");
            return label;
        }

        private VisualElement Row(ScoutRosterRow r)
        {
            var p = r.Player;
            var row = new VisualElement();
            row.AddToClassList("mscout-row");
            if (r.IsNow) row.AddToClassList("mscout-row--now");
            if (r.IsUsed) row.AddToClassList("mscout-row--used");

            row.Add(Cell(r.Order > 0 ? r.Order.ToString() : "", "mscout-row__ord", numeric: true));

            // 位置は engine が決めた「いま試合で就いている位置」だけ（DH の枠は「指」・控えは無し。issue #931）。
            var pos = new VisualElement();
            pos.AddToClassList("mscout-row__pos");
            if (r.Position is { } fp)
            {
                var chip = new PositionChip(MatchLiveStatsProvider.PosAbbr(fp));
                chip.AddToClassList("sx-pos24");
                pos.Add(chip);
            }
            row.Add(pos);

            var no = new Label(p != null && p.UniformNumber > 0 ? p.UniformNumber.ToString() : "");
            no.AddToClassList("sx-num");
            no.AddToClassList("f-num-bd");
            no.AddToClassList("mscout-row__no");
            row.Add(no);

            row.Add(Cell(p?.Name ?? "—", "mscout-row__name", display: true));

            var face = Face(SchoolId, p, "sx-face22");
            if (face != null) row.Add(face);

            var gradeCell = new VisualElement();
            gradeCell.AddToClassList("mscout-row__grade");
            gradeCell.Add(UiComponents.GradeChip(p?.Grade ?? 0, UiComponents.GradeChipSize.Sm));
            row.Add(gradeCell);
            return row;
        }

        private static Label Cell(string text, string cls, bool numeric = false, bool display = false)
        {
            var label = new Label(text);
            label.AddToClassList(cls);
            if (numeric) label.AddToClassList("f-num");
            if (display) label.AddToClassList("f-display");   // 人名は明朝（書体3役）
            return label;
        }

        // ── スクショハーネス用（バッチ撮影から叩く） ──
        public void SelectTeamForCapture(bool own)
        {
            _ownTeam = own;
            _shown = -1;
            if (_open) Render();
        }

        /// <summary>名簿の index 行目（見出しを除いた選手の行）にカーソルを当てた状態にする。</summary>
        public void HoverRowForCapture(int index)
        {
            if (!_open || index < 0 || index >= _rows.Count) return;
            Show(index);
        }
    }
}
