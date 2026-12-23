using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 練習の週テンプレートの置き場（issue #2583）。以前は練習の画面が持っていて、別のタブへ移るだけで消えていた。
    /// セーブに載せ、はじめから・転任では空に戻す（前の学校・前の進行のものを持ち込まない）。
    /// </summary>
    public static class TrainingTemplateService
    {
        private static readonly List<TrainingTemplate> _templates = new List<TrainingTemplate>();

        /// <summary>保存した順。</summary>
        public static IReadOnlyList<TrainingTemplate> All => _templates;

        /// <summary>名前を付けて足す。「テンプレ1」から、空いているいちばん若い番号を使う（消した後に同じ名前が2つできない）。</summary>
        public static TrainingTemplate Add(TrainingPlan plan)
        {
            var n = 1;
            while (_templates.Any(t => t.Name == "テンプレ" + n)) n++;
            var added = new TrainingTemplate("テンプレ" + n, plan);
            _templates.Add(added);
            return added;
        }

        /// <summary>名前で引く。無ければ null。</summary>
        public static TrainingTemplate Find(string name) => _templates.FirstOrDefault(t => t.Name == name);

        public static void Remove(string name) => _templates.RemoveAll(t => t.Name == name);

        public static void Clear() => _templates.Clear();

        public static void Capture(SaveState s) => s.TrainingTemplates = new List<TrainingTemplate>(_templates);

        public static void Restore(SaveState s)
        {
            _templates.Clear();
            _templates.AddRange(s.TrainingTemplates);
        }
    }
}
