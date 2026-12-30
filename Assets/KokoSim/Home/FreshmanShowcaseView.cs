using System;
using System.Collections.Generic;
using KokoSim.Unity.Audio;
using KokoSim.Unity.Components;
using KokoSim.Unity.Players;
using KokoSim.Unity.Scout;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Home
{
    /// <summary>
    /// 新入部員のお披露目（2026-12-30 オーナー決定）。入学式の会話と監督のひとことの後に、ホームの全画面の幕として出る。
    /// <list type="number">
    /// <item>名札が上から次々に降って下から積み上がり、最後の1枚で全員が虹に変わる。</item>
    /// <item>名簿の部員にカーソルを当てる（か押す）と、4つの力のリールが回り、最後にその部員の一番の武器が大きく出る。</item>
    /// <item>選手一覧と同じ能力の紙に替わる。全員を見ると「練習をはじめる」で閉じる。</item>
    /// </list>
    /// 時間割と中身は <see cref="FreshmanShowcasePlan"/>。動きは <see cref="Tick"/> の時計だけで進む＝
    /// 途中で飛ばしても（押す・次の部員へ移る）最後の形は同じ。表示だけで、選手の能力や乱数には触れない。
    /// </summary>
    public sealed class FreshmanShowcaseView
    {
        private enum Phase { Closed, Drop, Main }

        private const int ReelLength = 15;      // リール1本の絵の数（最後に止まる1枚を含む）
        private const int SparkCount = 90;
        private const float MaxStep = 0.05f;    // 重いコマの後に演出が飛ばないようにする[秒]
        private const string Grades = "GFEDCBAS";

        private readonly VisualElement _host, _cam, _list, _rowsHost, _one, _board, _sheet, _reels, _gem, _sparkLayer, _flash;
        private readonly Label _title, _left;
        private readonly Button _go;
        private readonly RaysElement _rays, _boardRays;
        private readonly FieldDefenseMap _field;
        private readonly PitchChartView _chart;
        private readonly Action _onClosed;

        private readonly List<Row> _rows = new List<Row>();
        private readonly List<Spark> _sparks = new List<Spark>();
        private readonly List<Track> _tracks = new List<Track>();
        private readonly HashSet<int> _seen = new HashSet<int>();   // 見終わった行
        private List<PlayerRow> _people = new List<PlayerRow>();
        private readonly List<ScoutRecall> _scouted = new List<ScoutRecall>();   // 行と同じ並び。スカウトの子でなければ null
        private PlayerDetailState _details;

        private Phase _phase = Phase.Closed;
        private float _clock, _shine;
        private int _version;        // Clear のたびに進む（時計の処理の途中で場面が替わったことの印）
        private int _current = -1;   // 右に出している行
        private bool _rolling;       // リールが回っている（能力の紙に替わる前）
        private int _want = -1;      // カーソルが乗っている、まだ開いていない行
        private float _dwell;
        private uint _dice = 1;

        private sealed class Row
        {
            public VisualElement Root;
            public ShineBand Shine;
            public VisualElement[] Powers;
        }

        private sealed class Spark
        {
            public SparkElement Element;
            public Vector2 From, Reach;
            public float Age, Life, Size;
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
            _list = _host.Q("fs-list");
            _rowsHost = _host.Q("fs-rows");
            _one = _host.Q("fs-one");
            _board = _host.Q("fs-board");
            _sheet = _host.Q("fs-sheet");
            _reels = _host.Q("fs-reels");
            _gem = _host.Q("fs-gem");
            _sparkLayer = _host.Q("fs-sparks");
            _flash = _host.Q("fs-flash");
            _title = _host.Q<Label>("fs-title");
            _left = _host.Q<Label>("fs-left");
            _go = _host.Q<Button>("fs-go");
            _host.Q("fs-rays").Add(_rays = new RaysElement());
            _host.Q("fs-board-rays").Add(_boardRays = new RaysElement());
            _host.Q("fs-field").Add(_field = new FieldDefenseMap(new Vector2(78f, 28f)));
            _chart = new PitchChartView(_host.Q("fs-chart"));
            for (var i = 0; i < SparkCount; i++)
            {
                var s = new Spark { Element = new SparkElement(), Age = 1f, Life = 0f };
                s.Element.style.display = DisplayStyle.None;
                _sparkLayer.Add(s.Element);
                _sparks.Add(s);
            }
            _go.clicked += Close;
            _cam.RegisterCallback<PointerDownEvent>(OnPress);
        }

        public bool IsOpen => _phase != Phase.Closed;

        /// <summary>画面を離れるときの後始末（多重登録の防止＝OnDisable から呼ぶ）。</summary>
        public void Dispose()
        {
            if (_host == null) return;
            _go.clicked -= Close;
            _cam.UnregisterCallback<PointerDownEvent>(OnPress);
            _phase = Phase.Closed;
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
            _rolling = false;
            _host.style.display = DisplayStyle.Flex;
            _title.text = "新入部員 " + _people.Count + "名";
            BuildRows();
            ShowIdleBoard();
            StartDrop();
            RenderBand();
            return true;
        }

        private void Close()
        {
            if (_phase != Phase.Main || _seen.Count < _people.Count) return;
            _phase = Phase.Closed;
            Clear();
            _host.style.display = DisplayStyle.None;
            _onClosed?.Invoke();
        }

        // ===== 時計 =====

        /// <summary>毎コマ呼ぶ（ホームの Update）。閉じている間は何もしない。</summary>
        public void Tick(float dt)
        {
            if (_phase == Phase.Closed) return;
            dt = Mathf.Clamp(dt, 0f, MaxStep);
            // 幕を開いた最初のコマは、まだ寸法が決まっていない（名札を中央へ寄せる量が出せない）。
            if (_phase == Phase.Drop && !(_cam.layout.width > 0f)) return;
            _clock += dt;
            _shine += dt;
            _rays.Spin(dt);
            _boardRays.Spin(dt);
            if (_phase == Phase.Drop) CenterList(1f);
            foreach (var r in _rows) r.Shine.Flow(_shine / (r.Shine.Rainbow ? 1.6f : 1.3f));
            TickSparks(dt);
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
            _cam.style.translate = new Translate(0f, 0f);
            _flash.style.opacity = 0f;
        }

        private void At(float delay, Action run) => _tracks.Add(new Track { At = _clock + delay, End = run });

        /// <summary>動きを1つ足す。始まるまでは最初の形で待つ。</summary>
        private void Move(float delay, float seconds, Action<float> step)
        {
            step(0f);
            _tracks.Add(new Track { At = _clock + delay, Seconds = seconds, Step = step });
        }

        // ===== 名札が降ってくる場面 =====

        private void BuildRows()
        {
            _rowsHost.Clear();
            _rows.Clear();
            for (var j = 0; j < _people.Count; j++)
            {
                var row = new Row { Root = Box("fs-line", "fs-row"), Shine = new ShineBand(), Powers = new VisualElement[4] };
                var shine = Box("fs-row__shine");
                shine.pickingMode = PickingMode.Ignore;
                shine.Add(row.Shine);
                row.Root.Add(shine);
                var who = Box("fs-c-name", "fs-row__who");
                who.Add(Text(_people[j].Name, "fs-row__name", "f-display"));
                if (_scouted[j] != null) who.Add(Text("スカウト", "fs-scouted", "f-body-bd"));
                row.Root.Add(who);
                for (var k = 0; k < 4; k++)
                {
                    var cell = row.Powers[k] = Box("fs-c-power", "fs-row__power");
                    cell.Add(Text("？", "fs-row__q", "f-num-bd"));
                    row.Root.Add(cell);
                }
                var frame = Box("fs-row__frame");
                frame.pickingMode = PickingMode.Ignore;
                row.Root.Add(frame);

                row.Root.name = "fs-row-" + j;
                var index = j;
                // 動かしたときだけ数える＝名簿が左へ寄ってカーソルの下に来ただけでは開かない。
                row.Root.RegisterCallback<PointerMoveEvent>(_ => Point(index));
                row.Root.RegisterCallback<PointerLeaveEvent>(_ => { if (_want == index) _want = -1; });
                row.Root.RegisterCallback<ClickEvent>(_ => Show(index));
                _rowsHost.Add(row.Root);
                _rows.Add(row);
            }
        }

        private void StartDrop()
        {
            Clear();
            _phase = Phase.Drop;
            _cam.AddToClassList("fs--drop");
            _rays.Rainbow = false;
            _one.style.display = DisplayStyle.None;
            var n = _rows.Count;
            for (var order = 0; order < n; order++)
            {
                var j = n - 1 - order;
                var row = _rows[j].Root;
                var last = order == n - 1;
                var from = 56f * j + 360f;   // 上の帯の裏に隠れる高さ
                Move(FreshmanShowcasePlan.DropStart(order, n), FreshmanShowcasePlan.FallSecOf(order, n), u =>
                    row.style.translate = new Translate(0f, FreshmanShowcasePlan.FallY(u, from, last ? 24f : 10f)));
                var progress = n > 1 ? order / (float)(n - 1) : 1f;
                At(FreshmanShowcasePlan.LandTime(order, n), () => { if (last) Light(); else Land(row, progress); });
            }
            At(FreshmanShowcasePlan.MainTime(n), EnterMain);
        }

        private void Land(VisualElement row, float progress)
        {
            MatchSfx.PlayShowcaseLand(progress);
            Shake(5f, 0.11f);
            var b = InCam(row);
            Burst(new Vector2(b.xMin + 14f, b.yMax), 5, 130f);
            Burst(new Vector2(b.xMax - 14f, b.yMax), 5, 130f);
        }

        /// <summary>最後の1枚が積み上がった＝全員まとめて虹に変わる。</summary>
        private void Light()
        {
            MatchSfx.PlayShowcaseLit();
            SetRainbow();
            Flash(1f, 0.7f);
            Shake(22f, 0.46f);
            var b = InCam(_rowsHost);
            for (var i = 0; i < 4; i++)
                Burst(new Vector2(Mathf.Lerp(b.xMin, b.xMax, (i + 0.5f) / 4f), Mathf.Lerp(b.yMin, b.yMax, (i + 0.5f) / 4f)), 20, 640f);
        }

        private void SetRainbow()
        {
            _rays.Rainbow = true;
            foreach (var r in _rows) r.Shine.Rainbow = true;
        }

        /// <summary>名簿と右の1人の画面へ。名簿は中央から左へ、右の1人は右から滑り込む。</summary>
        private void EnterMain()
        {
            Clear();
            _phase = Phase.Main;
            _want = -1;   // 降っている間にカーソルが触れた名札を、着いた途端に開かない
            SetRainbow();
            foreach (var r in _rows) r.Root.style.translate = new Translate(0f, 0f);
            _cam.RemoveFromClassList("fs--drop");
            _one.style.display = DisplayStyle.Flex;
            Flash(0.9f, 0.45f);
            Move(0f, 0.45f, u => CenterList(1f - EaseOut(u)));
            Move(0f, 0.45f, u =>
            {
                _one.style.translate = new Translate(960f * (1f - EaseOut(u)), 0f);
                _one.style.opacity = u;
            });
            RenderBand();
        }

        /// <summary>名簿を画面の中央へ寄せる（1＝中央・0＝置き場所の左）。</summary>
        private void CenterList(float t01)
        {
            var w = _cam.layout.width;
            if (!(w > 0f)) return;
            var dx = w * 0.5f - _list.layout.center.x;
            _list.style.translate = new Translate(float.IsNaN(dx) ? 0f : dx * t01, 0f);
        }

        // ===== 1人を開く場面 =====

        private void TickDwell(float dt)
        {
            if (_phase != Phase.Main || _want < 0 || _want == _current) return;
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

        /// <summary>右にこの部員を出す。初めてならリールから、見た部員なら能力の紙をすぐに出す。</summary>
        internal void Show(int j)
        {
            if (_phase != Phase.Main || j < 0 || j >= _rows.Count || j == _current) return;
            // 回っている途中で次へ移った＝前の部員は見終わったことにする。約束のある部員だけは、約束を見るまで終わらない。
            if (_rolling && _scouted[_current]?.Promise.Length > 0) _rolling = false;
            else if (_rolling) Finish(false);
            Clear();
            CenterList(0f);
            _one.style.translate = new Translate(0f, 0f);
            _one.style.opacity = 1f;
            _current = j;
            for (var i = 0; i < _rows.Count; i++) _rows[i].Root.EnableInClassList("fs-row--on", i == j);
            var v = _details.BuildView(_people[j].Index);
            if (_seen.Contains(j)) ShowSheet(v, false);
            else Roll(v);
        }

        private void ShowIdleBoard()
        {
            _board.style.display = DisplayStyle.Flex;
            _sheet.style.display = DisplayStyle.None;
            _boardRays.Rainbow = false;
            _board.Q<Label>("fs-board-name").text = "";
            _board.Q<Label>("fs-board-tb").text = "";
            FillRecall(_board.Q("fs-board-recall"), null, false);
            _reels.Clear();
            _gem.Clear();
            foreach (var label in PowerLabels)
            {
                var reel = ReelColumn(label, out var window);
                window.Add(Text("？", "fs-reel__q", "f-num-bd"));
                _reels.Add(reel);
            }
        }

        private static readonly string[] PowerLabels = { "打撃力", "走力", "守備力", "投手力" };

        private static VisualElement ReelColumn(string label, out VisualElement window)
        {
            var reel = Box("fs-reel");
            reel.Add(Text(label, "fs-reel__k", "f-body-bd"));
            window = Box("fs-reel__win");
            reel.Add(window);
            return reel;
        }

        /// <summary>4つのリールが上から下へ回って順に止まり、最後にその部員の一番の武器が出る（全員同じ演出）。</summary>
        private void Roll(PlayerDetailView v)
        {
            _rolling = true;
            _board.style.display = DisplayStyle.Flex;
            _sheet.style.display = DisplayStyle.None;
            _boardRays.Rainbow = true;
            _board.Q<Label>("fs-board-name").text = v.Name;
            _board.Q<Label>("fs-board-tb").text = v.ThrowsBats;
            FillRecall(_board.Q("fs-board-recall"), _scouted[_current], false);
            _reels.Clear();
            var powers = _people[_current].Powers;
            for (var k = 0; k < 4; k++)
            {
                var reel = ReelColumn(PowerLabels[k], out var window);
                var strip = new VisualElement();
                strip.Add(UiComponents.RankChip(powers[k].Grade));   // 止まる1枚はいちばん上＝上から降りてくる
                for (var i = 1; i < ReelLength; i++)
                    strip.Add(UiComponents.RankChip(Grades[(int)(Dice() * Grades.Length) % Grades.Length].ToString()));
                window.Add(strip);
                var value = Text(powers[k].Value.ToString(), "fs-reel__v", "f-num-bd");
                reel.Add(value);
                _reels.Add(reel);

                var stop = FreshmanShowcasePlan.ReelStops[k];
                Move(0f, stop, u => strip.style.translate = new Translate(0f, Length.Percent(-100f * (ReelLength - 1f) / ReelLength * (1f - EaseReel(u)))));
                Stamp(value, stop, 2.4f, 0.24f);
                At(stop, () => { MatchSfx.PlayShowcaseStop(); Shake(4f, 0.12f); });
            }

            _gem.Clear();
            var gem = FreshmanShowcasePlan.Gem(v);
            if (gem != null)
            {
                _gem.Add(Text(gem.Label, "fs-gem__k", "f-display"));
                _gem.Add(UiComponents.RankChip(gem.Grade));
                _gem.Add(Text(gem.Value.ToString(), "fs-gem__v", "f-num-bd"));
                Stamp(_gem, FreshmanShowcasePlan.GemAt, 4f, 0.5f);
                At(FreshmanShowcasePlan.GemAt + 0.06f, () =>
                {
                    MatchSfx.PlayShowcaseGem();
                    Flash(0.85f, 0.42f);
                    Shake(18f, 0.42f);
                    Burst(InCam(_gem).center, 70, 640f);
                });
            }
            At(FreshmanShowcasePlan.SheetAt, () => Finish(true));
        }

        /// <summary>この部員を見終わった。<paramref name="show"/> なら右を能力の紙に替える。</summary>
        private void Finish(bool show)
        {
            Clear();
            _rolling = false;
            _seen.Add(_current);
            FillRow(_current);
            RenderBand();
            if (!show) return;
            Flash(0.6f, 0.35f);
            ShowSheet(_details.BuildView(_people[_current].Index), true);
        }

        private void FillRow(int j)
        {
            var row = _rows[j];
            row.Root.AddToClassList("fs-row--done");
            for (var k = 0; k < 4; k++)
            {
                var p = _people[j].Powers[k];
                row.Powers[k].Clear();
                row.Powers[k].Add(UiComponents.RankChip(p.Grade, RankChipSize.Small));
                row.Powers[k].Add(Text(p.Value.ToString(), "fs-row__v", "f-num-bd"));
            }
        }

        /// <summary>能力の紙（選手一覧と同じ部品）。<paramref name="fresh"/> なら中身が上から降りてくる。</summary>
        private void ShowSheet(PlayerDetailView v, bool fresh)
        {
            _board.style.display = DisplayStyle.None;
            _sheet.style.display = DisplayStyle.Flex;
            _sheet.Q<Label>("fs-name").text = v.Name;
            _sheet.Q<Label>("fs-tb").text = v.ThrowsBats;
            var promise = FillRecall(_sheet.Q("fs-recall"), _scouted[_current], true);
            _sheet.EnableInClassList("fs-sheet--scouted", _scouted[_current] != null);

            var pour = new List<VisualElement>();
            var powers = _sheet.Q("fs-powers");
            powers.Clear();
            for (var k = 0; k < 4; k++)
            {
                var p = _people[_current].Powers[k];
                var cell = Box("fs-power");
                cell.Add(Text(PowerLabels[k], "fs-power__k", "f-body"));
                var line = Box("fs-power__row");
                line.Add(UiComponents.RankChip(p.Grade));
                line.Add(Text(p.Value.ToString(), "fs-power__v", "f-num-bd"));
                cell.Add(line);
                powers.Add(cell);
                pour.Add(line);
            }
            FillAbilities("fs-fielder", v.FielderAbilities, pour);
            FillAbilities("fs-pitcher", v.PitcherAbilities, pour);
            _field.SetCards(v.Field);
            _chart.SetData(v.HasPitchData ? PitchData.ToPitchChartData(v.Pitches, v.TopVelocityKmh) : null);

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
            _sheet.Q("fs-skills-empty").style.display = v.HasSkills ? DisplayStyle.None : DisplayStyle.Flex;

            // 降りてくる間は中身が欄の外へはみ出す＝送りの棒が一瞬出るので、着くまで隠す。
            skills.verticalScrollerVisibility = fresh ? ScrollerVisibility.Hidden : ScrollerVisibility.Auto;
            if (!fresh) return;
            var landed = pour.Count * 0.024f + 0.35f;
            At(landed, () => skills.verticalScrollerVisibility = ScrollerVisibility.Auto);
            if (promise != null)
            {
                // 能力が全部降りてから、最後に約束を置く＝忘れていた約束に目が行く
                Stamp(promise, landed, 2.2f, 0.26f);
                At(landed + 0.12f, () => { MatchSfx.PlayShowcaseStop(); Shake(6f, 0.14f); });
            }
            for (var i = 0; i < pour.Count; i++)
            {
                var e = pour[i];
                Move(i * 0.024f, 0.30f, u =>
                {
                    e.style.translate = new Translate(0f, -140f * (1f - EaseOut(u)));
                    e.style.opacity = Mathf.Clamp01(u * 2f);
                });
            }
        }

        /// <summary>
        /// スカウトで来た子の手がかり（印・出身・訪問の足あと・寸評）と、その下に約束。スカウトの子でなければ場所ごと畳む。
        /// 約束の行を返す（<paramref name="withPromise"/> が偽か、約束が無ければ null）。
        /// </summary>
        private static VisualElement FillRecall(VisualElement recall, ScoutRecall r, bool withPromise)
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
            if (!withPromise || r.Promise.Length == 0) return null;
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
            var main = _phase == Phase.Main;
            _left.text = "あと" + left + "人";
            _left.style.display = main && left > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _go.style.display = main && left == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // ===== 押す =====

        /// <summary>降ってくる途中に押したら名簿へ飛ばす。リールの途中に押したら能力の紙へ飛ばす。</summary>
        private void OnPress(PointerDownEvent e)
        {
            if (_phase == Phase.Drop) { SkipDrop(); return; }
            if (_rolling && e.target is VisualElement t && (t == _one || _one.Contains(t))) Finish(true);
        }

        internal void SkipDrop()
        {
            if (_phase == Phase.Drop) EnterMain();
        }

        // ===== 光と揺れ =====

        private void Flash(float opacity, float seconds) => Move(0f, seconds, u => _flash.style.opacity = opacity * (1f - u) * (1f - u));

        private void Shake(float px, float seconds) => Move(0f, seconds, u =>
        {
            var k = px * (1f - u);
            _cam.style.translate = new Translate(Mathf.Sin(u * 17f) * k * 0.5f, Mathf.Cos(u * 23f) * k);
        });

        /// <summary>大きく出て、置き場所へ縮んで止まる。</summary>
        private void Stamp(VisualElement e, float delay, float from, float seconds) => Move(delay, seconds, u =>
        {
            var s = Mathf.LerpUnclamped(from, 1f, EaseBack(u));
            e.style.scale = new Scale(new Vector2(s, s));
            e.style.opacity = u <= 0f ? 0f : Mathf.Clamp01(u * 2.5f);
        });

        private static readonly Color[] SparkColors =
        {
            new Color32(0xFF, 0xD8, 0x4D, 0xFF), new Color32(0xFF, 0x7F, 0xB0, 0xFF), new Color32(0x7F, 0xE0, 0xFF, 0xFF),
            new Color32(0xA6, 0xF5, 0x8C, 0xFF), Color.white,
        };

        private void Burst(Vector2 at, int count, float reach)
        {
            if (float.IsNaN(at.x) || float.IsNaN(at.y)) return;
            foreach (var s in _sparks)
            {
                if (count == 0) return;
                if (s.Age < s.Life) continue;
                var a = Dice() * Mathf.PI * 2f;
                var r = reach * (0.35f + Dice() * 0.65f);
                s.From = at;
                s.Reach = new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r + reach * 0.25f);   // 少し下へ落ちる
                s.Age = 0f;
                s.Life = 0.5f + Dice() * 0.5f;
                s.Size = 0.5f + Dice() * 1.4f;
                s.Element.Tint = SparkColors[count % SparkColors.Length];
                s.Element.style.display = DisplayStyle.Flex;
                count--;
            }
        }

        private void TickSparks(float dt)
        {
            foreach (var s in _sparks)
            {
                if (s.Age >= s.Life) continue;
                s.Age += dt;
                if (s.Age >= s.Life) { s.Element.style.display = DisplayStyle.None; continue; }
                var u = s.Age / s.Life;
                var p = s.From + s.Reach * EaseOut(u);
                var k = s.Size * (1f - u);
                s.Element.style.translate = new Translate(p.x - 13f, p.y - 13f);
                s.Element.style.scale = new Scale(new Vector2(k, k));
                s.Element.style.rotate = new Rotate(new Angle(u * 200f, AngleUnit.Degree));
            }
        }

        // ===== 補助 =====

        private static float EaseOut(float u) => 1f - Mathf.Pow(1f - u, 3f);
        /// <summary>止まる直前まで勢いを残す（早くから答えが見えないように）。</summary>
        private static float EaseReel(float u) => 1f - Mathf.Pow(1f - u, 1.2f);

        /// <summary>行き過ぎて戻る。</summary>
        private static float EaseBack(float u)
        {
            const float c = 1.4f;
            var x = u - 1f;
            return 1f + (c + 1f) * x * x * x + c * x * x;
        }

        /// <summary>見た目だけのばらつき（試合・選手の乱数とは無関係）。</summary>
        private float Dice()
        {
            _dice = unchecked(_dice * 1664525u + 1013904223u);
            return (_dice >> 8) / 16777216f;
        }

        private Rect InCam(VisualElement e) => e.ChangeCoordinatesTo(_cam, e.contentRect);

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

        internal string PhaseForTest => _phase.ToString() + (_rolling ? "/Roll" : "");
        internal int SeenForTest => _seen.Count;
        internal int CountForTest => _people.Count;
        internal bool CanCloseForTest => _phase == Phase.Main && _seen.Count == _people.Count;
        internal void CloseForTest() => Close();
    }
}
