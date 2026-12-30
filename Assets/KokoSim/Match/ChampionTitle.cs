using System.Collections.Generic;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation.Tournaments;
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

        /// <summary>号外の材料（試合の結果のほか）。null＝号外を出さない（試合の画面を単独で開いたときなど）。</summary>
        public ExtraSource Extra { get; set; }

        /// <summary>号外に載せる、大会の側の情報。</summary>
        public sealed class ExtraSource
        {
            public TournamentKind Kind;
            public string OwnName = "", OpponentName = "", Area = "", HomeArea = "", KoshienAppearance = "", TournamentTitle = "";
            public int Year, Month, Day;
            public bool WonBefore, SpringAppearance;
            public ChampionPast Past = ChampionPast.None;
            public IReadOnlyList<ChampionMember> Members = System.Array.Empty<ChampionMember>();
            public IReadOnlyList<ChampionRoadGame> Road = System.Array.Empty<ChampionRoadGame>();
            public IReadOnlyDictionary<int, int> Grades = new Dictionary<int, int>();

            public ChampionExtraInput With(GameResult result, bool ownIsAway) => new ChampionExtraInput
            {
                Result = result, OwnIsAway = ownIsAway, OwnName = OwnName, OpponentName = OpponentName, Kind = Kind, Area = Area, Month = Month, Day = Day,
                KoshienAppearance = KoshienAppearance, WonBefore = WonBefore, SpringAppearance = SpringAppearance, Past = Past, Road = Road, Grades = Grades,
                Year = Year, HomeArea = HomeArea, TournamentTitle = TournamentTitle, Members = Members,
            };
        }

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
