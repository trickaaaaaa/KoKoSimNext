using System;
using KokoSim.Unity.Components;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Home
{
    /// <summary>
    /// 大会の開幕の幕（設計書06 §3.10c・2026-12-30 オーナー決定「A 入場行進の幕」）。ホームの全画面の幕。
    /// 帯（自校の色）に大会名、下に出場校の数・勝ち上がれる数・初戦の日と相手。押せばすぐ、何もしなければ
    /// <see cref="EndSec"/> 秒で閉じる。中身は <see cref="TournamentOpeningFacts"/>。
    /// </summary>
    public sealed class TournamentOpeningView
    {
        private const float ShadeSec = 0.20f, BandSec = 0.45f, TitleFrom = 0.25f, FactsFrom = 0.45f, FadeSec = 0.35f;
        /// <summary>この時刻から消え始める[秒]。</summary>
        public const float HoldUntil = 2.6f;
        /// <summary>閉じる時刻[秒]。</summary>
        public const float EndSec = HoldUntil + 0.3f;
        private const float MaxStep = 0.05f;    // 重いコマの後に場面が飛ばないようにする[秒]

        private readonly VisualElement _host, _band, _title, _facts, _goalBox, _opponentBox, _opponentRank;
        private readonly Label _season, _name, _schools, _goalLabel, _goal, _first, _opponent;
        private readonly Action _onClosed;
        private bool _open;
        private float _clock;

        public TournamentOpeningView(VisualElement host, Action onClosed)
        {
            _host = host;
            _onClosed = onClosed;
            if (_host == null) return;
            _band = _host.Q("to-band");
            _title = _host.Q("to-title");
            _facts = _host.Q("to-facts");
            _season = _host.Q<Label>("to-season");
            _name = _host.Q<Label>("to-name");
            _schools = _host.Q<Label>("to-schools");
            _goalBox = _host.Q("to-goal-box");
            _goalLabel = _host.Q<Label>("to-goal-label");
            _goal = _host.Q<Label>("to-goal");
            _first = _host.Q<Label>("to-first");
            _opponentBox = _host.Q("to-opponent-box");
            _opponent = _host.Q<Label>("to-opponent");
            _opponentRank = _host.Q("to-opponent-rank");
            _host.RegisterCallback<PointerDownEvent>(OnPress);
        }

        public bool IsOpen => _open;

        /// <summary>画面を離れるときの後始末（多重登録の防止＝OnDisable から呼ぶ）。</summary>
        public void Dispose()
        {
            _host?.UnregisterCallback<PointerDownEvent>(OnPress);
            _open = false;
        }

        /// <summary>幕を開く。中身が無ければ何もせず false。</summary>
        public bool Open(TournamentOpeningFacts facts, Color accent)
        {
            if (_host == null || facts == null) return false;
            _season.text = facts.Season;
            _name.text = facts.Name;
            _name.EnableInClassList("to-name--long", facts.Name.Length > 12);
            _band.style.backgroundColor = accent;
            _schools.text = facts.Schools.ToString();
            Show(_goalBox, facts.GoalLabel != "");
            _goalLabel.text = facts.GoalLabel;
            _goal.text = facts.GoalSchools.ToString();
            _first.text = facts.FirstMatch;
            Show(_opponentBox, facts.Opponent != "");
            _opponent.text = facts.Opponent;
            _opponent.EnableInClassList("to-opponent--long", facts.Opponent.Length > 7);
            _opponentRank.Clear();
            if (facts.OpponentGrade != "") _opponentRank.Add(UiComponents.RankChip(facts.OpponentGrade));

            _clock = 0f;
            _open = true;
            _host.style.display = DisplayStyle.Flex;
            Pose();
            return true;
        }

        /// <summary>毎コマ呼ぶ（ホームの Update）。</summary>
        public void Tick(float dt)
        {
            if (!_open) return;
            _clock += Mathf.Clamp(dt, 0f, MaxStep);
            if (_clock >= EndSec) { Close(); return; }
            Pose();
        }

        private void OnPress(PointerDownEvent _)
        {
            if (_open) Close();
        }

        private void Close()
        {
            _open = false;
            _host.style.display = DisplayStyle.None;
            _onClosed?.Invoke();
        }

        private void Pose()
        {
            _host.style.opacity = Mathf.Min(Mathf.Clamp01(_clock / ShadeSec), Mathf.Clamp01((EndSec - _clock) / (EndSec - HoldUntil)));
            _band.style.scale = new Scale(new Vector2(1f - Mathf.Pow(1f - Mathf.Clamp01(_clock / BandSec), 3f), 1f));
            _title.style.opacity = Mathf.Clamp01((_clock - TitleFrom) / FadeSec);
            var f = Mathf.Clamp01((_clock - FactsFrom) / FadeSec);
            _facts.style.opacity = f;
            _facts.style.translate = new Translate(0f, 40f * Mathf.Pow(1f - f, 3f));
        }

        private static void Show(VisualElement e, bool on) => e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
