using System;
using System.Collections.Generic;
using KokoSim.Unity.Components;
using KokoSim.Unity.Players;
using KokoSim.Unity.Scout;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Home
{
    /// <summary>
    /// 新入部員のお披露目（2026-12-30 オーナー決定）。入学式の会話と監督のひとことの後に、ホームの全画面の幕として出る。
    /// 左の名簿が1行ずつ出て、部員にカーソルを当てる（か押す）と、右の紙に4つの力が1つずつ、続けて残りの能力が出る。
    /// 全員を見ると「練習をはじめる」で閉じる。光・揺れ・音は付けない
    /// （虹色のガチャ風だったのを落ち着かせた・2026-12-31 オーナー決定・issue #3586）。
    /// 時間割と中身は <see cref="FreshmanShowcasePlan"/>。動きは <see cref="Tick"/> の時計だけで進む＝
    /// 途中で飛ばしても（押す・次の部員へ移る）最後の形は同じ。表示だけで、選手の能力や乱数には触れない。
    /// </summary>
    public sealed class FreshmanShowcaseView
    {
        private const float MaxStep = 0.05f;    // 重いコマの後に演出が飛ばないようにする[秒]
        private const float SoftPx = 8f;        // 出てくるときに動く量

        private readonly VisualElement _host, _cam, _rowsHost, _one, _sheet;
        private readonly Label _title, _left;
        private readonly Button _go;
        private readonly FieldDefenseMap _field;
        private readonly PitchChartView _chart;
        private readonly Action _onClosed;

        private readonly List<Row> _rows = new List<Row>();
        private readonly List<Track> _tracks = new List<Track>();
        private readonly HashSet<int> _seen = new HashSet<int>();   // 見終わった行
        private List<PlayerRow> _people = new List<PlayerRow>();
        private readonly List<ScoutRecall> _scouted = new List<ScoutRecall>();   // 行と同じ並び。スカウトの子でなければ null
        private PlayerDetailState _details;

        private bool _open;
        private bool _listReady;     // 名簿が出そろった（出てくる途中にカーソルが触れても開かない）
        private float _clock;
        private int _version;        // Clear のたびに進む（時計の処理の途中で場面が替わったことの印）
        private int _current = -1;   // 右に出している行
        private bool _opening;       // 能力が1つずつ出ている途中（まだ見終わっていない）
        private int _want = -1;      // カーソルが乗っている、まだ開いていない行
        private float _dwell;

        private sealed class Row
        {
            public VisualElement Root;
            public VisualElement[] Powers;
        }

        /// <summary>時計の上の1つの動き（<see cref="Step"/> に 0〜1 を渡し、終わったら <see cref="End"/>）。</summary>
        private sealed class Track
        {
            public float At, Seconds;
            public Action<float> Step;
            public Action End;
            public bool Done;
        }

        public FreshmanShowcaseView(VisualElement host, Action onClosed)
        {
            _host = host;
            _onClosed = onClosed;
            if (_host == null) return;
            _cam = _host.Q("fs-cam");
            _rowsHost = _host.Q("fs-rows");
            _one = _host.Q("fs-one");
            _sheet = _host.Q("fs-sheet");
            _title = _host.Q<Label>("fs-title");
            _left = _host.Q<Label>("fs-left");
            _go = _host.Q<Button>("fs-go");
            _host.Q("fs-field").Add(_field = new FieldDefenseMap(new Vector2(78f, 28f)));
            _chart = new PitchChartView(_host.Q("fs-chart"));
            _go.clicked += Close;
            _cam.RegisterCallback<PointerDownEvent>(OnPress);
        }

        public bool IsOpen => _open;

        /// <summary>画面を離れるときの後始末（多重登録の防止＝OnDisable から呼ぶ）。</summary>
        public void Dispose()
        {
            if (_host == null) return;
            _go.clicked -= Close;
            _cam.UnregisterCallback<PointerDownEvent>(OnPress);
            _open = false;
            Clear();
        }

        /// <summary>お披露目を始める。見せる1年生が居なければ何もせず false。</summary>
        public bool Open()
        {
            if (_host == null) return false;
            _people = FreshmanShowcasePlan.Freshmen();
            if (_people.Count == 0) return false;
            _details = new PlayerDetailState();
            _scouted.Clear();
            foreach (var p in _people) _scouted.Add(FreshmanShowcasePlan.Scouted(p));
            _seen.Clear();
            _current = _want = -1;
            _opening = false;
            _open = true;
            _host.style.display = DisplayStyle.Flex;
            _title.text = "新入部員 " + _people.Count + "名";
            BuildRows();
            Clear();
            ShowEmptySheet();
            ListRows();
            RenderBand();
            return true;
        }

        private void Close()
        {
            if (!_open || _seen.Count < _people.Count) return;
            _open = false;
            Clear();
            _host.style.display = DisplayStyle.None;
            _onClosed?.Invoke();
        }

        // ===== 時計 =====

        /// <summary>毎コマ呼ぶ（ホームの Update）。閉じている間は何もしない。</summary>
        public void Tick(float dt)
        {
            if (!_open) return;
            dt = Mathf.Clamp(dt, 0f, MaxStep);
            _clock += dt;
            TickDwell(dt);

            var version = _version;
            for (var i = 0; i < _tracks.Count; i++)
            {
                var t = _tracks[i];
                if (t.Done || _clock < t.At) continue;
                var u = t.Seconds <= 0f ? 1f : Mathf.Clamp01((_clock - t.At) / t.Seconds);
                t.Step?.Invoke(u);
                if (u >= 1f) { t.Done = true; t.End?.Invoke(); }
                if (version != _version) return;   // 場面が替わった＝残りは古い場面の動き
            }
            _tracks.RemoveAll(t => t.Done);
        }

        private void Clear()
        {
            _version++;
            _tracks.Clear();
            _clock = 0f;
            // 出てくる途中で止めた名札は、出そろった形にする
            _listReady = true;
            foreach (var r in _rows) Settle(r.Root);
        }

        private void At(float delay, Action run) => _tracks.Add(new Track { At = _clock + delay, End = run });

        /// <summary>動きを1つ足す。始まるまでは最初の形で待つ。</summary>
        private void Move(float delay, float seconds, Action<float> step)
        {
            step(0f);
            _tracks.Add(new Track { At = _clock + delay, Seconds = seconds, Step = step });
        }

        // ===== 名簿 =====

        private void BuildRows()
        {
            _rowsHost.Clear();
            _rows.Clear();
            for (var j = 0; j < _people.Count; j++)
            {
                var row = new Row { Root = Box("fs-line", "fs-row"), Powers = new VisualElement[4] };
                var who = Box("fs-c-name", "fs-row__who");
                who.Add(Text(_people[j].Name, "fs-row__name", "f-display"));
                if (_scouted[j] != null) who.Add(Text("スカウト", "fs-scouted", "f-body-bd"));
                row.Root.Add(who);
                for (var k = 0; k < 4; k++) row.Root.Add(row.Powers[k] = Box("fs-c-power", "fs-row__power"));
                var frame = Box("fs-row__frame");
                frame.pickingMode = PickingMode.Ignore;
                row.Root.Add(frame);

                row.Root.name = "fs-row-" + j;
                var index = j;
                // 動かしたときだけ数える＝名簿がカーソルの下に出ただけでは開かない。
                row.Root.RegisterCallback<PointerMoveEvent>(_ => Point(index));
                row.Root.RegisterCallback<PointerLeaveEvent>(_ => { if (_want == index) _want = -1; });
                row.Root.RegisterCallback<ClickEvent>(_ => Show(index));
                _rowsHost.Add(row.Root);
                _rows.Add(row);
                HidePowers(j);
            }
        }

        /// <summary>名札が上から1行ずつ出る。</summary>
        private void ListRows()
        {
            _listReady = false;
            for (var j = 0; j < _rows.Count; j++)
                Soft(_rows[j].Root, FreshmanShowcasePlan.RowAt(j), FreshmanShowcasePlan.RowSec);
            At(FreshmanShowcasePlan.ListSec(_rows.Count), () => { _listReady = true; _want = -1; });
        }

        // ===== 1人を開く場面 =====

        private void TickDwell(float dt)
        {
            if (!_listReady || _want < 0 || _want == _current) return;
            _dwell += dt;
            if (_dwell < FreshmanShowcasePlan.DwellSec) return;
            var j = _want;
            _want = -1;
            Show(j);
        }

        /// <summary>カーソルがこの行の上で動いた。</summary>
        internal void Point(int j)
        {
            if (_want == j) return;
            _want = j;
            _dwell = 0f;
        }

        /// <summary>右にこの部員を出す。初めてなら能力が1つずつ、見た部員ならすぐに全部出る。</summary>
        internal void Show(int j)
        {
            if (!_open || j < 0 || j >= _rows.Count || j == _current) return;
            if (_opening)
            {
                // 途中で次へ移った＝前の部員は見終わったことにする。約束のある部員だけは、約束を見るまで終わらない。
                if (_scouted[_current]?.Promise.Length > 0) HidePowers(_current);
                else Finish();
            }
            Clear();
            _opening = !_seen.Contains(j);
            _current = j;
            for (var i = 0; i < _rows.Count; i++) _rows[i].Root.EnableInClassList("fs-row--on", i == j);
            ShowSheet(_opening);
        }

        /// <summary>まだ誰も開いていない紙。4つの力の名前と「？」だけを置く。</summary>
        private void ShowEmptySheet()
        {
            _sheet.Q<Label>("fs-name").text = "";
            _sheet.Q<Label>("fs-tb").text = "";
            FillRecall(_sheet.Q("fs-recall"), null);
            _sheet.EnableInClassList("fs-sheet--scouted", false);
            _sheet.EnableInClassList("fs-sheet--empty", true);
            var powers = _sheet.Q("fs-powers");
            powers.Clear();
            foreach (var label in PowerLabels) powers.Add(PowerCell(label, Text("？", "fs-power__q", "f-minor")));
        }

        private static readonly string[] PowerLabels = { "打撃力", "走力", "守備力", "投手力" };

        private static VisualElement PowerCell(string label, params VisualElement[] contents)
        {
            var cell = Box("fs-power");
            cell.Add(Text(label, "fs-power__k", "f-body"));
            var line = Box("fs-power__row");
            foreach (var e in contents) line.Add(e);
            cell.Add(line);
            return cell;
        }

        /// <summary>この部員を見終わった＝全部が出た形にする。</summary>
        private void Finish()
        {
            _opening = false;
            _seen.Add(_current);
            FillPowers(_current);
            RenderBand();
        }

        /// <summary>名簿の4つの力。まだ見ていない部員は「？」。</summary>
        private void HidePowers(int j)
        {
            foreach (var cell in _rows[j].Powers)
            {
                cell.Clear();
                cell.Add(Text("？", "fs-row__q", "f-minor"));
                Settle(cell);
            }
        }

        private void FillPowers(int j)
        {
            for (var k = 0; k < 4; k++)
            {
                var p = _people[j].Powers[k];
                var cell = _rows[j].Powers[k];
                cell.Clear();
                cell.Add(UiComponents.RankChip(p.Grade, RankChipSize.Small));
                cell.Add(Text(p.Value.ToString(), "fs-row__v", "f-num-bd"));
                Settle(cell);
            }
        }

        /// <summary>能力の紙（選手一覧と同じ部品）。<paramref name="fresh"/> なら4つの力・残りの能力・約束の順に出てくる。</summary>
        private void ShowSheet(bool fresh)
        {
            var v = _details.BuildView(_people[_current].Index);
            _sheet.EnableInClassList("fs-sheet--empty", false);
            _sheet.Q<Label>("fs-name").text = v.Name;
            _sheet.Q<Label>("fs-tb").text = v.ThrowsBats;
            var promise = FillRecall(_sheet.Q("fs-recall"), _scouted[_current]);
            _sheet.EnableInClassList("fs-sheet--scouted", _scouted[_current] != null);

            var pour = new List<VisualElement>();
            var powers = _sheet.Q("fs-powers");
            powers.Clear();
            for (var k = 0; k < 4; k++)
            {
                var p = _people[_current].Powers[k];
                var cell = PowerCell(PowerLabels[k], UiComponents.RankChip(p.Grade), Text(p.Value.ToString(), "fs-power__v", "f-num-bd"));
                powers.Add(cell);
                pour.Add(cell.Q(className: "fs-power__row"));
            }
            FillAbilities("fs-fielder", v.FielderAbilities, pour);
            _field.SetCards(v.Field);
            pour.Add(_sheet.Q("fs-field"));
            FillAbilities("fs-pitcher", v.PitcherAbilities, pour);
            _chart.SetData(v.HasPitchData ? PitchData.ToPitchChartData(v.Pitches, v.TopVelocityKmh) : null);
            pour.Add(_sheet.Q("fs-chart"));

            var skills = _sheet.Q<ScrollView>("fs-skills");
            skills.Clear();
            foreach (var s in v.Skills)
            {
                var row = Box("pl-skill");
                row.Add(Text(s.Name, "pl-skill__name", "f-body-bd"));
                row.Add(Text(s.Desc, "pl-skill__desc", "f-body"));
                skills.Add(row);
                pour.Add(row);
            }
            skills.style.display = v.HasSkills ? DisplayStyle.Flex : DisplayStyle.None;
            var none = _sheet.Q("fs-skills-empty");
            none.style.display = v.HasSkills ? DisplayStyle.None : DisplayStyle.Flex;
            pour.Add(none);

            // 図と案内の1行は部員をまたいで使い回す＝前の部員の途中で止まった形を戻す
            foreach (var e in pour) Settle(e);
            // 動いている間は中身が欄の外へはみ出す＝送りの棒が一瞬出るので、出そろうまで隠す
            skills.verticalScrollerVisibility = fresh ? ScrollerVisibility.Hidden : ScrollerVisibility.Auto;
            if (!fresh) return;
            FillPowers(_current);
            for (var k = 0; k < 4; k++) Soft(_rows[_current].Powers[k], FreshmanShowcasePlan.ItemAt(k), FreshmanShowcasePlan.ItemSec);
            for (var i = 0; i < pour.Count; i++) Soft(pour[i], FreshmanShowcasePlan.ItemAt(i), FreshmanShowcasePlan.ItemSec);
            var shown = FreshmanShowcasePlan.ItemAt(pour.Count - 1) + FreshmanShowcasePlan.ItemSec;
            // 能力が全部出てから、最後に約束を置く＝忘れていた約束に目が行く
            if (promise != null) Soft(promise, shown, FreshmanShowcasePlan.ItemSec);
            At(promise != null ? shown + FreshmanShowcasePlan.ItemSec : shown, () =>
            {
                skills.verticalScrollerVisibility = ScrollerVisibility.Auto;
                Finish();
            });
        }

        /// <summary>
        /// スカウトで来た子の手がかり（印・出身・訪問の足あと・寸評）と、その下に約束。スカウトの子でなければ場所ごと畳む。
        /// 約束の行を返す（無ければ null）。
        /// </summary>
        private static VisualElement FillRecall(VisualElement recall, ScoutRecall r)
        {
            recall.Clear();
            recall.style.display = r != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (r == null) return null;
            var from = Box("fs-from");
            from.Add(Text("スカウト", "fs-scouted", "fs-scouted--big", "f-body-bd"));
            from.Add(Text(r.Hometown, "fs-from__pref", "f-body-bd"));
            from.Add(ScoutBoard.VisitSteps(r.Visits));
            from.Add(Text(r.Blurb, "fs-from__blurb", "f-body"));
            recall.Add(from);
            if (r.Promise.Length == 0) return null;
            var line = Box("fs-promise");
            line.EnableInClassList("fs-promise--broken", r.PromiseBroken);
            line.Add(Text("約束", "fs-promise__k", "f-body-bd"));
            line.Add(Text(r.Promise, "fs-promise__v", "f-display"));
            line.Add(Text(r.PromiseNote, "fs-promise__note", "f-body-bd"));
            recall.Add(line);
            return line;
        }

        private void FillAbilities(string host, List<AbilityBar> bars, List<VisualElement> pour)
        {
            var box = _sheet.Q(host);
            box.Clear();
            foreach (var a in bars)
            {
                var row = UiComponents.AbilityRow(new AbilityRowData
                {
                    Label = a.Label, Value = a.Value.ToString(), Pct = a.Pct, Grade = a.Grade, ValueBeforeBar = true,
                });
                box.Add(row);
                pour.Add(row);
            }
        }

        private void RenderBand()
        {
            var left = _people.Count - _seen.Count;
            _left.text = "あと" + left + "人";
            _left.style.display = left > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _go.style.display = left == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // ===== 押す =====

        /// <summary>能力が出ている途中に右の紙を押したら、最後まで飛ばす。</summary>
        private void OnPress(PointerDownEvent e)
        {
            if (!_opening || !(e.target is VisualElement t) || (t != _one && !_one.Contains(t))) return;
            Clear();
            Finish();
            ShowSheet(false);
        }

        // ===== 動き =====

        /// <summary>薄い所から濃くなり、少しだけ下から上がって止まる。</summary>
        private void Soft(VisualElement e, float delay, float seconds) => Move(delay, seconds, u =>
        {
            var k = 1f - Mathf.Pow(1f - u, 3f);
            e.style.opacity = k;
            e.style.translate = new Translate(0f, SoftPx * (1f - k));
        });

        private static void Settle(VisualElement e)
        {
            e.style.opacity = 1f;
            e.style.translate = new Translate(0f, 0f);
        }

        private static VisualElement Box(params string[] classes)
        {
            var e = new VisualElement();
            foreach (var c in classes) e.AddToClassList(c);
            return e;
        }

        private static Label Text(string text, params string[] classes)
        {
            var l = new Label(text ?? "");
            foreach (var c in classes) l.AddToClassList(c);
            return l;
        }

        // ===== 検査・撮影用（読むだけ・時計を進めるだけ） =====

        internal int CurrentForTest => _current;
        internal bool OpeningForTest => _opening;
        internal int SeenForTest => _seen.Count;
        internal int CountForTest => _people.Count;
        internal bool CanCloseForTest => _open && _seen.Count == _people.Count;
        internal void CloseForTest() => Close();
    }
}
