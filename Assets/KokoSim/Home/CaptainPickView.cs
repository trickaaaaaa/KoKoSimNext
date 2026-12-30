using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Unity.Audio;
using KokoSim.Unity.Components;
using KokoSim.Unity.Players;
using KokoSim.Unity.Shell;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Home
{
    /// <summary>
    /// 主将を決める画面（設計書06 §3.10b・2026-12-30 オーナー決定「A 名簿と1人」）。ホームの全画面の幕。
    /// 左＝候補の名簿と効き目、右＝選んだ1人。決めると名前に「主」の判子が押されて閉じる。
    /// 効き目の言葉は <see cref="CaptainEffectDisplay"/>、候補は <see cref="NewTeamService"/>。
    /// 主将が変わるのは判子の場面が終わったとき（飛ばしても同じ）。先に反映すると、背番号決定への自動の画面送り
    /// （<see cref="ScreenRouter"/>）が次のコマに働いて、判子の場面が飛ばされる。
    /// </summary>
    public sealed class CaptainPickView
    {
        private enum Phase { Closed, Pick, Stamp }

        // ── 判子の場面[秒] ──
        private const float NameSec = 0.30f;
        private const float StampFrom = 0.38f;
        /// <summary>判子が紙に着く時刻。</summary>
        public const float StampAt = 0.62f;
        public const float EndSec = 1.60f;
        private const float MaxStep = 0.05f;    // 重いコマの後に場面が飛ばないようにする[秒]

        // ── 名簿の行の高さ[px]。候補が多い年は詰めて、全員をスクロールなしで見せる ──
        private const float RowsHeight = 740f, RowMax = 72f, RowMin = 46f;

        private static readonly string[] PowerLabels = { "打撃力", "走力", "守備力", "投手力" };
        private static readonly string[] OfficialKeys = { "打率", "本塁打", "打点", "防御率", "奪三振" };

        private readonly VisualElement _host, _cam, _effects, _powers, _officialBox, _official, _end, _stamp;
        private readonly ScrollView _rowsHost, _skills;
        private readonly Label _retired, _name, _hand, _skillsEmpty, _endName;
        private readonly Button _ok;
        private readonly Func<int, bool> _confirm;
        private readonly Action _onClosed;

        private readonly List<VisualElement> _rows = new List<VisualElement>();
        private List<CaptainCandidateRow> _people = new List<CaptainCandidateRow>();
        private Dictionary<int, PlayerPower[]> _powersOf = new Dictionary<int, PlayerPower[]>();
        private PlayerDetailState _details;
        private Phase _phase = Phase.Closed;
        private int _current = -1;
        private float _clock;

        /// <param name="confirm">決めた候補（<see cref="CaptainCandidateRow.ActiveIndex"/>）を主将にする。</param>
        /// <param name="onClosed">判子の場面が終わって閉じた。</param>
        public CaptainPickView(VisualElement host, Func<int, bool> confirm, Action onClosed)
        {
            _host = host;
            _confirm = confirm;
            _onClosed = onClosed;
            if (_host == null) return;
            _cam = _host.Q("cp-cam");
            _rowsHost = _host.Q<ScrollView>("cp-rows");
            _retired = _host.Q<Label>("cp-retired");
            _name = _host.Q<Label>("cp-name");
            _hand = _host.Q<Label>("cp-hand");
            _effects = _host.Q("cp-effects");
            _powers = _host.Q("cp-powers");
            _officialBox = _host.Q("cp-official-box");
            _official = _host.Q("cp-official");
            _skills = _host.Q<ScrollView>("cp-skills");
            _skillsEmpty = _host.Q<Label>("cp-skills-empty");
            _ok = _host.Q<Button>("cp-ok");
            _end = _host.Q("cp-end");
            _endName = _host.Q<Label>("cp-end-name");
            _stamp = _host.Q("cp-end-stamp");
            var head = _host.Q("cp-head");
            foreach (var h in CaptainEffectDisplay.Heads) head.Add(Text(h, "cp-c-eff", "cp-head__t", "f-body-bd"));
            _ok.clicked += Decide;
            _end.RegisterCallback<PointerDownEvent>(OnEndPress);
        }

        public bool IsOpen => _phase != Phase.Closed;

        /// <summary>画面を離れるときの後始末（多重登録の防止＝OnDisable から呼ぶ）。</summary>
        public void Dispose()
        {
            if (_host == null) return;
            _ok.clicked -= Decide;
            _end.UnregisterCallback<PointerDownEvent>(OnEndPress);
            _phase = Phase.Closed;
        }

        /// <summary>候補を並べて開く。最初に選んであるのは、自動で選ばれた暫定の主将。候補が居なければ何もせず false。</summary>
        public bool Open()
        {
            if (_host == null) return false;
            var view = NewTeamService.BuildView();
            return Open(view.Candidates, view.RetiredLabel);
        }

        private bool Open(List<CaptainCandidateRow> candidates, string retired)
        {
            if (candidates.Count == 0) return false;
            _people = candidates;
            _details = new PlayerDetailState();
            _powersOf = new PlayerListState().BuildView().Rows.ToDictionary(r => r.Index, r => r.Powers);
            _retired.text = retired;
            // まだ誰も公式戦に出ていない（ゲームを始めた日）なら、欄ごと出さない
            _officialBox.style.display = _people.Any(c => !_details.BuildTotals(c.ActiveIndex, false).IsEmpty) ? DisplayStyle.Flex : DisplayStyle.None;
            _end.style.display = DisplayStyle.None;
            _host.style.display = DisplayStyle.Flex;
            _phase = Phase.Pick;
            BuildRows();
            Choose(Mathf.Max(0, _people.FindIndex(c => c.IsInterim)));
            return true;
        }

        private void BuildRows()
        {
            _rowsHost.Clear();
            _rows.Clear();
            var height = Mathf.Clamp(Mathf.Floor(RowsHeight / _people.Count), RowMin, RowMax);
            for (var i = 0; i < _people.Count; i++)
            {
                var c = _people[i];
                var row = Box("cp-line", "cp-row");
                row.name = "cp-row-" + i;
                row.style.height = height;
                row.Add(Text(c.Number, "cp-c-no", "cp-row__no", "f-num-bd"));
                row.Add(Text(c.Name, "cp-c-name", "cp-row__name", "f-display"));
                foreach (var e in c.Effects) row.Add(Text(e.Word, "cp-c-eff", "cp-row__eff", "cp-lv" + e.Level, e.Level > 0 ? "f-body-bd" : "f-body"));
                var frame = Box("cp-row__frame");
                frame.pickingMode = PickingMode.Ignore;
                row.Add(frame);
                var index = i;
                row.RegisterCallback<ClickEvent>(_ => Choose(index));
                _rowsHost.Add(row);
                _rows.Add(row);
            }
        }

        /// <summary>この候補を右に出す（まだ決めない）。</summary>
        internal void Choose(int i)
        {
            if (_phase != Phase.Pick || i < 0 || i >= _people.Count) return;
            _current = i;
            for (var k = 0; k < _rows.Count; k++) _rows[k].EnableInClassList("cp-row--on", k == i);
            var c = _people[i];
            var v = _details.BuildView(c.ActiveIndex);
            _name.text = c.Name;
            _hand.text = c.GradeYear + "年　" + v.ThrowsBats;
            _ok.text = c.Name.Replace("　", "").Replace(" ", "") + "を主将にする";

            _effects.Clear();
            for (var k = 0; k < c.Effects.Length; k++)
            {
                var card = Box("cp-effect", "cp-lv" + c.Effects[k].Level);
                card.Add(Text(CaptainEffectDisplay.Heads[k].Replace("\n", "、"), "cp-effect__k", "f-body-bd"));
                card.Add(Text(c.Effects[k].Word, "cp-effect__v", "f-display"));
                _effects.Add(card);
            }

            _powers.Clear();
            var powers = _powersOf[c.ActiveIndex];
            for (var k = 0; k < PowerLabels.Length; k++)
            {
                var cell = Box("cp-power");
                cell.Add(Text(PowerLabels[k], "cp-power__k", "f-body"));
                cell.Add(UiComponents.RankChip(powers[k].Grade));
                cell.Add(Text(powers[k].Value.ToString(), "cp-power__v", "f-num-bd"));
                _powers.Add(cell);
            }

            _official.Clear();
            var totals = _details.BuildTotals(c.ActiveIndex, false);
            foreach (var t in totals.Batting.Concat(totals.Pitching).Where(t => OfficialKeys.Contains(t.Label)))
            {
                var cell = Box("cp-stat");
                cell.Add(Text(t.Label, "cp-stat__k", "f-body"));
                cell.Add(Text(t.Value, "cp-stat__v", "f-num-bd"));
                _official.Add(cell);
            }
            if (totals.IsEmpty) _official.Add(Text("出場なし", "cp-stat__k", "f-body"));

            _skills.Clear();
            foreach (var s in v.Skills)
            {
                var row = Box("pl-skill");
                row.Add(Text(s.Name, "pl-skill__name", "f-body-bd"));
                row.Add(Text(s.Desc, "pl-skill__desc", "f-body"));
                _skills.Add(row);
            }
            _skills.style.display = v.HasSkills ? DisplayStyle.Flex : DisplayStyle.None;
            _skillsEmpty.style.display = v.HasSkills ? DisplayStyle.None : DisplayStyle.Flex;
        }

        // ===== 決める =====

        internal void Decide()
        {
            if (_phase != Phase.Pick || _current < 0) return;
            _phase = Phase.Stamp;
            _clock = 0f;
            _endName.text = _people[_current].Name;
            _end.style.display = DisplayStyle.Flex;
            Pose();
        }

        /// <summary>毎コマ呼ぶ（ホームの Update）。判子の場面だけが時計で進む。</summary>
        public void Tick(float dt)
        {
            if (_phase != Phase.Stamp) return;
            var before = _clock;
            _clock += Mathf.Clamp(dt, 0f, MaxStep);
            Pose();
            if (before < StampAt && _clock >= StampAt) MatchSfx.PlayCaptainStamp();
            if (_clock >= EndSec) Close();
        }

        private void OnEndPress(PointerDownEvent _)
        {
            if (_phase == Phase.Stamp) Close();
        }

        private void Close()
        {
            _phase = Phase.Closed;
            _host.style.display = DisplayStyle.None;
            _confirm?.Invoke(_people[_current].ActiveIndex);
            _onClosed?.Invoke();
        }

        private void Pose()
        {
            var n = Mathf.Clamp01(_clock / NameSec);
            _end.style.opacity = Mathf.Clamp01(_clock / 0.10f);
            _endName.style.translate = new Translate(0f, -40f * Mathf.Pow(1f - n, 3f));
            _endName.style.opacity = n;

            var s = Mathf.Clamp01((_clock - StampFrom) / (StampAt - StampFrom));
            var scale = Mathf.Lerp(3.2f, 1f, s * s);
            _stamp.style.scale = new Scale(new Vector2(scale, scale));
            _stamp.style.opacity = Mathf.Clamp01(s * 2.5f);

            var k = _clock < StampAt ? 0f : 9f * Mathf.Clamp01(1f - (_clock - StampAt) / 0.16f);
            _cam.style.translate = new Translate(0f, k * Mathf.Cos(_clock * 140f));
        }

        // ===== 補助 =====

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

        // ===== 検査用 =====

        internal int CurrentForTest => _current;
        internal bool OpenForTest(List<CaptainCandidateRow> candidates) => Open(candidates, "3年生 13人が引退");
        internal bool StampingForTest => _phase == Phase.Stamp;
    }
}
