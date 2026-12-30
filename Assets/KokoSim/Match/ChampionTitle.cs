using KokoSim.Engine.Season;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 優勝がかかった試合（決勝）で、勝ったときに見せる物。試合を始めるときに大会の側から渡す（表示専用・試合の結果には触れない）。
    /// null＝決勝ではない試合。
    /// </summary>
    public sealed class ChampionTitle
    {
        /// <summary>大会名（「選手権神奈川大会」）。</summary>
        public string Tournament { get; }
        /// <summary>全国大会（夏の甲子園・センバツ）の決勝か。</summary>
        public bool IsNational { get; }
        /// <summary>優勝で決まること（夏の県大会＝「甲子園出場決定」）。無ければ空。</summary>
        public string Reward { get; }

        public ChampionTitle(string tournament, bool isNational, string reward = "")
        {
            Tournament = tournament ?? "";
            IsNational = isNational;
            Reward = reward ?? "";
        }

        /// <summary>
        /// この試合に勝てば優勝か。決勝（残り1回戦）だけ。3位決定戦は残り2回戦の扱いなので入らない。地区予選（代表は何校もある）と、
        /// 地区大会の出場校決定戦（2校の一発勝負・<paramref name="isPlayoff"/>）は、勝っても優勝とは言わない。
        /// </summary>
        public static ChampionTitle For(TournamentKind kind, string title, int? roundsRemaining, bool isPlayoff)
        {
            if (roundsRemaining != 1 || isPlayoff) return null;
            if (kind is TournamentKind.AutumnDistrict or TournamentKind.SpringDistrict) return null;
            bool national = kind is TournamentKind.SummerKoshien or TournamentKind.SenbatsuKoshien;
            return new ChampionTitle(title, national, kind == TournamentKind.Summer ? DisplayNames.Current.Koshien + "出場決定" : "");
        }
    }
}
