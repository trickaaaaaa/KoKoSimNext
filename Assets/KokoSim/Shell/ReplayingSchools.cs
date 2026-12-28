using System.Collections.Concurrent;
using System.Collections.Generic;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 予選の成績を裏で打ち直している学校のうち、まだ終わっていない学校（issue #3427）。成績は1試合ずつ帳簿に積まれるので、
    /// 途中で読むと「2試合の失点を3に抑えた」「県予選 未登板」と、途中の数字を大会の成績として書いてしまう。
    /// 裏のスレッドが外し、画面が見るだけ。
    /// </summary>
    public sealed class ReplayingSchools
    {
        private readonly ConcurrentDictionary<int, byte> _ids = new ConcurrentDictionary<int, byte>();

        /// <summary>これから打ち直す学校に置き換える（裏の計算を始める前に呼ぶ）。</summary>
        public void Begin(IEnumerable<int> schoolIds)
        {
            _ids.Clear();
            foreach (var id in schoolIds) _ids[id] = 0;
        }

        /// <summary>1校の打ち直しが終わった。</summary>
        public void Finish(int schoolId) => _ids.TryRemove(schoolId, out _);

        /// <summary>全部片付いた。</summary>
        public void Clear() => _ids.Clear();

        /// <summary>まだ打ち直しの途中（または順番待ち）か。</summary>
        public bool Contains(int schoolId) => _ids.ContainsKey(schoolId);
    }
}
