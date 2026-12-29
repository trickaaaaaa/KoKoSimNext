using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using KokoSim.Engine.Season;
using KokoSim.Unity.Components; // 部品辞書（NumberPatch / GradeChip / RankChip / SortArrow）
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Players
{
    /// <summary>
    /// 選手一覧の名簿（左・設計書06 §3.2）。UIDocument（sourceAsset = PlayerList.uxml）へ
    /// PlayerListState（ViewModel）をバインドする。1人1行の表で、見出しを押すと並べ替える（issue #3454）。
    ///
    /// <para>行に乗せると右の詳細が替わり（issue #131）、<b>押すと固定</b>する。もう一度押すと外れる＝行が細いので、
    /// 右へマウスを動かす途中で別の選手に替わらないようにする。</para>
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class PlayerListController : MonoBehaviour
    {
        private static readonly (PlayerSort Key, string Label, string Column)[] Columns =
        {
            (PlayerSort.Number, "番", "pl-c-no"), (PlayerSort.Name, "選手", "pl-c-name"), (PlayerSort.Grade, "学年", "pl-c-grade"),
            (PlayerSort.Batting, "打撃力", "pl-c-power"), (PlayerSort.Mobility, "走力", "pl-c-power"),
            (PlayerSort.Defense, "守備力", "pl-c-power"), (PlayerSort.Pitching, "投手力", "pl-c-power"),
            (PlayerSort.Injury, "故障", "pl-c-injury"),
        };

        private PlayerListState _state;
        private VisualElement _root;
        private Button _advanceBtn;
        private ScrollView _rowsHost;
        private Label _count;
        private readonly Dictionary<PlayerSort, (Label Text, SortArrow Arrow)> _heads = new Dictionary<PlayerSort, (Label, SortArrow)>();
        private readonly Dictionary<int, VisualElement> _rows = new Dictionary<int, VisualElement>();

        // マスターディテール化（issue #131）: 能力詳細は同じ UIDocument に埋め込まれた
        // PlayerDetailController が担う（別画面・別GameObjectではない。ScreenRouter は
        // 複数UIDocument同居を許さないため、詳細は一覧と同一画面に同居させる設計）。
        private PlayerDetailController _detail;

        // 初回描画で先頭行を既定選択にするための一度きりのフラグ（以降は乗せた・押した行を保つ）。
        private bool _hasHovered;

        /// <summary>押して固定した選手（-1＝固定していない）。固定の間は、ほかの行に乗せても替わらない。</summary>
        private int _locked = -1;

        /// <summary>最後に選んだ選手。部からいなくなっていたら（新しいゲーム・ロード・卒業）選択と固定を最初からにする。</summary>
        private DevelopingPlayer _last;

        private void OnEnable()
        {
            _state = new PlayerListState();
            _root = GetComponent<UIDocument>().rootVisualElement;
            _detail = GetComponent<PlayerDetailController>();
            _rowsHost = _root.Q<ScrollView>("player-rows");
            BuildHead();

            // 共通トップバーの「今週を進める」を配線（issue #134: 以前は未配線で死にボタンだった）。
            // ScreenRouter が SetActive で付け外しするだけなので、OnDisable で必ず外す（多重登録＝多重進週の防止）。
            _advanceBtn = _root.Q<Button>("advance");
            if (_advanceBtn != null) _advanceBtn.clicked += OnAdvance;

            if (_last != null && !_state.Has(_last)) { _last = null; _hasHovered = false; _locked = -1; }
            // 選手を指名して開いた（通知フィード issue #1474・試合結果からの戻り）: 先頭行へ戻さず、その選手の詳細を出す。
            var pinned = PlayerSelection.Pinned;
            if (pinned) { _hasHovered = true; PlayerSelection.Pinned = false; }
            // 固定は、よその画面で別の選手に替わっていたら外す（選手分析の名簿・通知）。
            if (_locked != PlayerSelection.Index) _locked = -1;

            // 詳細は同じ GameObject の PlayerDetailController が自分の OnEnable（この後に走る）で
            // PlayerSelection.Index を描く。ここで RenderForSelection を呼ぶと、初回は Detail の
            // _state が未生成で NullReferenceException になり、2回目以降も前回の古い木へ描くだけ（issue #2639）。
            Render();
            ScrollToSelected();
        }

        private void OnDisable()
        {
            if (_advanceBtn != null) _advanceBtn.clicked -= OnAdvance;
        }

        // 全タブ共通の進週処理へ集約（大会モード中はホームへ回送して日送りへ引き継ぐ）。
        // 年度替わりで部員が入れ替わったら一覧を引き直し、右ペインの選択も先頭へ戻す（issue #1250）。
        private void OnAdvance() => WeekAdvance.FromSideScreen(() =>
        {
            var changed = _state.SyncRoster();
            if (changed) { _hasHovered = false; _locked = -1; }
            Render();
            if (changed) _detail?.RenderForSelection();
        });

        // ===== 見出し（押すと並べ替え） =====

        private void BuildHead()
        {
            var host = _root.Q<VisualElement>("roster-head");
            _heads.Clear();
            if (host == null) return;
            host.Clear();
            foreach (var (key, label, column) in Columns)
            {
                var head = new VisualElement();
                head.AddToClassList("pl-head");
                head.AddToClassList(column);
                var text = Text(label, "pl-head__t", "f-body");
                var arrow = new SortArrow();
                head.Add(text);
                head.Add(arrow);
                if (key == PlayerSort.Name) head.Add(_count = Text("", "pl-head__n", "f-minor"));
                var sort = key;
                head.RegisterCallback<ClickEvent>(_ => PressHead(sort));
                host.Add(head);
                _heads[key] = (text, arrow);
            }
        }

        private void PressHead(PlayerSort column)
        {
            _state.Press(column);
            Render();
            if (_rowsHost != null) _rowsHost.scrollOffset = Vector2.zero;
            _detail?.RenderForSelection();   // まだ選んでいなければ Render が先頭行を選び直すので詳細も合わせる（#3094）
        }

        // ===== 行 =====

        private void Render()
        {
            var v = _state.BuildView();
            if (_count != null) _count.text = v.Total + "人";
            foreach (var kv in _heads)
            {
                var on = kv.Key == v.Sort;
                kv.Value.Text.EnableInClassList("f-body", !on);
                kv.Value.Text.EnableInClassList("f-body-bd", on);
                kv.Value.Arrow.Set(on, v.Descending);
            }

            // 共通トップバー（スコアボード）: 掲示板の升目（週・夏予選までの残り）とチーム総合力ランクを埋める。
            ScoreboardStrip.Fill(_root);
            TopBarMeters.Fill(_root);   // 部費残高・名声（ManagerService 単一ソース）

            if (_rowsHost == null) return;

            // 初回描画（まだ選んでいない）は先頭行を既定選択にする。選んだ後は上書きしない
            // （並び替え等の再描画のたびに選択が先頭へ戻らないようにする）。
            if (!_hasHovered && v.Rows.Count > 0) PlayerSelection.Index = v.Rows[0].Index;

            _rowsHost.Clear();
            _rows.Clear();
            foreach (var r in v.Rows)
            {
                var row = BuildRow(r);
                _rows[r.Index] = row;
                _rowsHost.Add(row);
            }
            MarkRows();
        }

        private VisualElement BuildRow(PlayerRow r)
        {
            var row = new VisualElement();
            row.AddToClassList("pl-line");
            row.AddToClassList("pl-row");

            var no = Column("pl-c-no");
            no.Add(r.UniformNumber > 0 ? new NumberPatch(r.UniformNumber) : Text("—", "pl-row__none", "f-num"));   // ベンチ外は布なし
            row.Add(no);

            var name = Column("pl-c-name");
            name.Add(Text(r.Name, "pl-row__name", "f-display"));
            row.Add(name);

            var grade = Column("pl-c-grade");
            grade.Add(UiComponents.GradeChip(r.GradeYear));
            row.Add(grade);

            foreach (var p in r.Powers)
            {
                var cell = Column("pl-c-power");
                cell.AddToClassList("pl-power");
                cell.Add(UiComponents.RankChip(p.Grade, RankChipSize.Small));
                cell.Add(Text(p.Value.ToString(), "pl-power__v", "f-num-bd"));
                row.Add(cell);
            }

            var injury = Column("pl-c-injury");
            if (r.InjuryWeeks > 0) injury.Add(Text("あと" + r.InjuryWeeks + "週", "pl-row__injury", "f-body-bd"));
            row.Add(injury);

            // 選んでいる行の枠（中身の位置を動かさないよう、上に重ねる）
            var frame = new VisualElement { pickingMode = PickingMode.Ignore };
            frame.AddToClassList("pl-row__frame");
            row.Add(frame);

            var idx = r.Index;
            row.RegisterCallback<PointerEnterEvent>(_ => { if (_locked < 0) Select(idx); });
            row.RegisterCallback<ClickEvent>(_ =>
            {
                _locked = _locked == idx ? -1 : idx;
                Select(idx);
            });
            return row;
        }

        private void Select(int index)
        {
            _hasHovered = true;
            var changed = PlayerSelection.Index != index;
            PlayerSelection.Index = index;
            _last = _state.At(index);
            MarkRows();
            if (changed) _detail?.RenderForSelection();
        }

        private void MarkRows()
        {
            foreach (var kv in _rows)
            {
                kv.Value.EnableInClassList("pl-row--on", kv.Key == PlayerSelection.Index);
                kv.Value.EnableInClassList("pl-row--locked", kv.Key == _locked);
            }
        }

        /// <summary>選んでいる選手の行が見える所まで名簿を送る（通知から指名して開いたとき・試合結果から戻ったとき）。</summary>
        private void ScrollToSelected()
        {
            if (_rowsHost == null || !_rows.TryGetValue(PlayerSelection.Index, out var row)) return;
            void OnLayout(GeometryChangedEvent _)
            {
                row.UnregisterCallback<GeometryChangedEvent>(OnLayout);
                _rowsHost.ScrollTo(row);
            }
            row.RegisterCallback<GeometryChangedEvent>(OnLayout);
        }

        // ===== 補助 =====

        private static VisualElement Column(string column)
        {
            var e = new VisualElement();
            e.AddToClassList(column);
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
