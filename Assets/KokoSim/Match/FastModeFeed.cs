using System;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.MatchResult;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 高速試合モードの勝率バーとテキスト速報（issue #1494・design-06 §3.4）。表示専用＝乱数を引かず、試合の進行にも触れない。
    /// 勝率は engine の <see cref="LiveWinProbability"/>（直前の打席の直後の場面から出す簡易の期待勝率）、
    /// 速報は実況ログ（<see cref="MatchProgression.PlayLog"/>）の打席結果を1行ずつ、新しいものを上に積む。
    /// </summary>
    internal sealed class FastModeFeed
    {
        private const int MaxLines = 12;

        private readonly Label _awayPct;
        private readonly Label _homePct;
        private readonly VisualElement _awaySeg;
        private readonly VisualElement _homeSeg;
        private readonly VisualElement _feed;
        private int _shown;
        // 交代・伝令の1行（issue #2968）。打席の記録（PlayLog）には載らないので、積んだ時点の PlayLog 件数を添えて時系列に差し込む。
        private readonly System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<int, string>> _notes =
            new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<int, string>>();

        public FastModeFeed(VisualElement board)
        {
            _awayPct = board.Q<Label>("fm-wp-away-pct");
            _homePct = board.Q<Label>("fm-wp-home-pct");
            _awaySeg = board.Q<VisualElement>("fm-wp-away");
            _homeSeg = board.Q<VisualElement>("fm-wp-home");
            _feed = board.Q<VisualElement>("fm-feed");
        }

        /// <summary>高速モードに入るとき。それまでの打席は積まず、ここから先だけを速報にする。</summary>
        public void Begin(MatchProgression prog)
        {
            _shown = prog?.PlayLog.Count ?? 0;
            _notes.Clear();
            _feed?.Clear();
        }

        /// <summary>
        /// 交代・伝令の1行を速報に足す（高速モード中だけ呼ぶ）。<paramref name="position"/> は「PlayLog の何打席目の結果の前に並べるか」
        /// （交代・伝令の記録が持つ打席の添字）。負なら、いまの打席の記録の数（末尾）。位置の昇順を保って積む。
        /// もう出し終えた打席より前の位置（高速に入る前に起きて、後から取り込んだもの）は出さない。
        /// </summary>
        public void AddNote(MatchProgression prog, string text, int position = -1)
        {
            if (string.IsNullOrEmpty(text) || prog == null) return;
            AddNoteAt(position < 0 ? prog.PlayLog.Count : position, text);
        }

        internal void AddNoteAt(int key, string text)
        {
            if (key < _shown) return;
            var at = _notes.Count;
            while (at > 0 && _notes[at - 1].Key > key) at--;
            _notes.Insert(at, new System.Collections.Generic.KeyValuePair<int, string>(key, text));
        }

        public void Update(MatchProgression prog, string awayName, string homeName, double homePrior)
        {
            if (prog == null) return;
            var log = prog.PlayLog;
            UpdateBar(prog, log, awayName, homeName, homePrior);
            AppendLines(log);
        }

        private void UpdateBar(MatchProgression prog, System.Collections.Generic.IReadOnlyList<PlayLogEntry> log,
            string awayName, string homeName, double homePrior)
        {
            if (_awaySeg == null || _homeSeg == null) return;
            // 盗塁死・牽制死で打席が確定しないまま攻撃が終わると PlayLog は増えない。次の半回の窓で止まっているなら、
            // その窓の場面（CurrentAtBat）から出す。窓で止まっていないときだけ CurrentAtBat は信用できない（SetFastMode の罠）ので読まない（#3009）。
            var home = prog.IsAtPitchWindow && prog.CurrentAtBat is { } window
                ? LiveWinProbability.HomeWinProbabilityAtWindow(window, prog.AwayScore, prog.HomeScore,
                    prog.RegulationInnings, homePrior, prog.TieBreakStartInning)
                : LiveWinProbability.HomeWinProbability(
                    log.Count > 0 ? log[log.Count - 1] : null, prog.AwayScore, prog.HomeScore,
                    prog.RegulationInnings, homePrior, prog.TieBreakStartInning);
            var homePct = Math.Min(99, Math.Max(1, (int)Math.Round(home * 100.0)));
            var awayPct = 100 - homePct;
            _awaySeg.style.flexGrow = awayPct;
            _homeSeg.style.flexGrow = homePct;
            if (_awayPct != null) _awayPct.text = awayName + "　" + awayPct + "%";
            if (_homePct != null) _homePct.text = homePct + "%　" + homeName;
        }

        internal void AppendLines(System.Collections.Generic.IReadOnlyList<PlayLogEntry> log)
        {
            if (_feed == null) { _notes.Clear(); return; }
            if (log.Count < _shown) _shown = log.Count;
            for (var i = _shown; i < log.Count; i++)
            {
                FlushNotes(i);
                var e = log[i];
                var text = e.Inning + "回" + (e.IsTop ? "表" : "裏") + "　" + e.BatterName + "　" + MatchResultState.PaText(e)
                    + (e.RunsScored > 0 ? "　" + e.RunsScored + "点" : "");
                AddLine(text, e.RunsScored > 0);
            }
            FlushNotes(int.MaxValue);
            _shown = log.Count;
            while (_feed.childCount > MaxLines) _feed.RemoveAt(_feed.childCount - 1);
        }

        // 位置が i 以下の交代・伝令を、打席 i の結果より先に積む。
        private void FlushNotes(int i)
        {
            var n = 0;
            while (n < _notes.Count && _notes[n].Key <= i) { AddLine(_notes[n].Value, false); n++; }
            if (n > 0) _notes.RemoveRange(0, n);
        }

        private void AddLine(string text, bool run)
        {
            var line = new Label(text) { pickingMode = PickingMode.Ignore };
            line.AddToClassList("fm-feed__line");
            line.AddToClassList("f-body");
            if (run) line.AddToClassList("fm-feed__line--run");
            _feed.Insert(0, line);
        }
    }
}
