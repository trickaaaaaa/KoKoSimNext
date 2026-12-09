using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 夏の県大会のシードの根拠＝春季県大会の順位（issue #1816・計画書 design-05-spring-tournament-plan §4）を引く窓口。
    /// 並べ方そのものは engine の <see cref="SeedRanking"/>（抽選と大会展望が同じ序列を見る）。
    ///
    /// <para>返すのは校ID→順位（0＝優勝）。<b>null＝春の順位が無い</b>（春季大会を行わなかった・まだ決まっていない）＝強さ順。</para>
    /// <list type="bullet">
    /// <item>自校が春季県大会に出た年: 対話で戦った順位（<see cref="GameSession.LastSpringPlacementIds"/>）をそのまま使う。</item>
    /// <item>自校が辞退した年: 自県の他校だけで集計モデルを解いた順位（AI校は辞退しない＝自校のスキップは他校の順位に影響しない）。
    /// 自校はそこに居ない＝順位を持たず最後尾（ノーシード）になる。</item>
    /// </list>
    /// 同じ地区の他県の夏の裏試合（背景シム）は強さ順のまま（セーブへ順位を載せる春季大会⑦で寄せる＝
    /// ロードで順位が消えると背景の結果が食い違うため、いまは広げない）。
    /// </summary>
    public static class SpringSeeding
    {
        private static readonly NationCoefficients NationCoeff = new NationCoefficients();

        /// <summary>夏の県大会（今年度）のシード用の春の順位。春の順位が無ければ null。</summary>
        public static IReadOnlyDictionary<int, int> RanksForSummer()
        {
            var session = GameSession.Current;
            var yearIndex = GameClock.YearIndex;
            if (session.SpringSeedRanksYear == yearIndex && session.SpringSeedRanks != null)
                return session.SpringSeedRanks;
            if (!session.SpringDeclinedThisYear) return null;

            var ranks = DeclinedRanks(yearIndex);
            session.SetSpringSeedRanks(yearIndex, ranks);
            return ranks;
        }

        /// <summary>自校が春を辞退した年の、自県の春季県大会の順位（自校を除く）。</summary>
        internal static Dictionary<int, int> DeclinedRanks(int yearIndex)
        {
            var rng = new Xoshiro256Random(GameSeed.Master ^ (ulong)(9600 + yearIndex * 10 + (int)TournamentKind.Spring));
            var result = SpringRegionalEngine.RunPrefectures(
                NationService.Nation, new[] { NationService.PrefectureId }, NationCoeff, rng).FirstOrDefault();
            return result == null
                ? new Dictionary<int, int>()
                : SeedRanking.RanksFromPlacement(result.PlacementIds);
        }
    }
}
