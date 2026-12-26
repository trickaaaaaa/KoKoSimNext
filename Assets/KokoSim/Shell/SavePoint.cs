using System;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 進行の中の1つの時点（保存した時点・いまの時点）。どれだけ進んだかを言葉にするために使う（issue #2577）。
    /// 大会は日で進み、暦の週は開幕の週で止まる＝週だけを比べると、大会中に何日進めても「進んでいない」に見える。
    /// 大会中は実際の月日も持つ。
    /// </summary>
    public readonly struct SavePoint
    {
        public int YearIndex { get; }
        public int Week { get; }

        /// <summary>大会中なら、その日の1月1日からの日数。大会中でなければ null。</summary>
        private readonly int? _dayOfYear;
        /// <summary>大会中なら、開幕からの日数。</summary>
        private readonly int _tournamentDay;

        private SavePoint(int yearIndex, int week, (TournamentKind Kind, int Day, int Offset)? tournament)
        {
            YearIndex = yearIndex;
            Week = week;
            _dayOfYear = null;
            _tournamentDay = 0;
            if (tournament is not { } t) return;
            var (m, d) = TournamentDate.DateOf(TournamentEntry.Schedule, t.Kind, t.Day, t.Offset);
            _dayOfYear = new DateTime(2001, m, d).DayOfYear;   // 年は何でもよい（同じ年度の中の差だけを見る）
            _tournamentDay = t.Day;
        }

        /// <summary>セーブに載っている時点。</summary>
        public static SavePoint Of(SaveState s) => new SavePoint(s.YearIndex, s.Week,
            s.Tournament is { } t ? (t.Kind, t.TournamentDay, t.StartOffsetDays) : ((TournamentKind, int, int)?)null);

        /// <summary>いまの時点。</summary>
        public static SavePoint Now()
        {
            var g = GameSession.Current;
            return new SavePoint(GameClock.YearIndex, GameClock.Week,
                g.InTournament ? (g.Kind, g.TournamentDay, g.TournamentStartOffsetDays) : ((TournamentKind, int, int)?)null);
        }

        /// <summary>
        /// この時点から <paramref name="now"/> までの経過。「12週前」「3日前」、進んでいなければ「保存済み」。
        /// 週が進んでいれば週で、同じ週のまま大会の日だけ進んでいれば日で言う（オーナー決定 2026-12-23）。
        /// 同じ日・同じ週のまま <paramref name="unsavedProgress"/> なら「保存していない進行があります」（オーナー決定 2026-12-25・issue #2934）。
        /// </summary>
        public string ElapsedTo(SavePoint now, bool unsavedProgress = false)
        {
            var weeks = GameClock.AbsoluteWeekOf(now.YearIndex, now.Week) - GameClock.AbsoluteWeekOf(YearIndex, Week);
            if (weeks > 0) return weeks + "週前";
            if (now._dayOfYear is not { } today) return Same();
            // 保存したのが大会に入る前なら、開幕からの日数
            var days = _dayOfYear is { } saved ? today - saved : now._tournamentDay;
            return days > 0 ? days + "日前" : Same();

            // 同じ日・同じ週のうちに進めた分（試合・イベントの選択）があれば「保存済み」と言わない（issue #2934）
            string Same() => unsavedProgress ? "保存していない進行があります" : "保存済み";
        }
    }
}
