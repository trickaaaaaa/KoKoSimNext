using System;
using System.Collections.Generic;
using KokoSim.Engine.Season;
using UnityEngine;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 見えない能力（選球眼・弾道・球威・盗塁）の伸びの言葉（issue #2068）の文言の単一ソース。通知フィードの1行・ノベルのイベントID・
    /// 会話の最終行の結果行・覚醒の結果行に並べる言い切りを、ここだけで決める（<see cref="PitcherTalentText"/> と同じ作法）。
    /// 語彙は data/hidden-growth-words.yaml（<see cref="HiddenGrowthWordsParser"/>）。数字は出さない・監督には語らせない。
    /// </summary>
    public static class HiddenGrowthWordText
    {
        private const string RelativePath = "KokoSim/hidden-growth-words.yaml";
        private static HiddenGrowthWords _words;

        public static HiddenGrowthWords Words => _words ??= Load();

        /// <summary>テスト・リセット用。</summary>
        public static void Clear() => _words = null;

        private static HiddenGrowthWords Load()
        {
            try
            {
                if (DataFiles.TryReadText(RelativePath, out var text)) return HiddenGrowthWordsParser.Parse(text);
                Debug.LogWarning("[見えない能力の言葉] Resources に hidden-growth-words.yaml が無い（" + DataFiles.Describe(RelativePath) + "）。言葉なしで継続。");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[見えない能力の言葉] 読込失敗（" + e.Message + "）。言葉なしで継続。");
            }
            return HiddenGrowthWords.Empty;
        }

        /// <summary>data/events.yaml のイベントID（「はっきり」のノベル）。</summary>
        public static string EventId(HiddenGrowthKind kind) => "hidden_growth_" + HiddenGrowthWordModel.KeyOf(kind).Replace('.', '_');

        /// <summary>通知フィードの1行。「少し」は feed_small、「はっきり」は結果行と同じ文。</summary>
        public static string Feed(HiddenGrowthWordNotice n)
            => Fill(Words.Line(n.Kind, n.Size == HiddenGrowthSize.Big ? HiddenWordLine.ResultBig : HiddenWordLine.FeedSmall), n.Player.Name);

        /// <summary>ノベルの最終行の結果行（「はっきり」）。</summary>
        public static PresentedEffect Effect(HiddenGrowthWordNotice n)
            => PresentedEffect.Good(Fill(Words.Line(n.Kind, HiddenWordLine.ResultBig), n.Player.Name));

        /// <summary>覚醒・大舞台の結果行に並べる言い切り（主語なし・複数は「、」で並べる）。語彙が無ければ空。</summary>
        public static string EventPhrases(IReadOnlyList<(HiddenGrowthKind Kind, HiddenGrowthSize Size)> words)
        {
            var parts = new List<string>();
            foreach (var (kind, size) in words)
            {
                var s = Words.Line(kind, size == HiddenGrowthSize.Big ? HiddenWordLine.PhraseBig : HiddenWordLine.PhraseSmall);
                if (s.Length > 0) parts.Add(s);
            }
            return string.Join("、", parts);
        }

        /// <summary>覚醒などが見えない能力だけを上げたときの結果行（1つで「はっきり」なら語彙の結果行をそのまま）。語彙が無ければ空。</summary>
        public static string EventOnlyLine(string who, IReadOnlyList<(HiddenGrowthKind Kind, HiddenGrowthSize Size)> words)
        {
            if (words.Count == 1 && words[0].Size == HiddenGrowthSize.Big)
            {
                var full = Words.Line(words[0].Kind, HiddenWordLine.ResultBig);
                if (full.Length > 0) return Fill(full, who);
            }
            var phrases = EventPhrases(words);
            return phrases.Length > 0 ? who + " は、" + phrases + "！" : "";
        }

        private static string Fill(string line, string who) => line.Replace("{player}", who);

        /// <summary>通算週（週次判定の「同じ能力は4週あける」と、会話の選び方の種）。</summary>
        public static int AbsoluteWeek => GameClock.AbsoluteWeekOf(GameClock.YearIndex, GameClock.Week);
    }
}
