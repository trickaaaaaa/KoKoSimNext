// ViewModel層（設計書06 §1: エンジン→ViewModel→UXML）。UnityEngine 非依存に保つ。
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 結束を画面に出すための値（設計書23 §4・issue #935）。計算は engine の単一ソース
    /// （<see cref="Cohesion.ForTeam(Team, CohesionCoefficients)"/>）を呼ぶだけで、
    /// 画面は値を数字で出さず「チーム状態」の言葉5段にする（issue #1600・#731）。自校だけ（相手校には出さない＝Q37）。
    /// バッテリーの相性は画面に出さない（説明なしのランクは何か分からない・issue #1590）。
    /// 言葉の境目は 85／60／40／30。いちばん下の 30 だけ試合の効きの境目（<see cref="CohesionCoefficients.LowThreshold"/>）から引く。
    /// </summary>
    /// <summary>チーム状態（結束の言葉5段）。良い順。</summary>
    public enum TeamStateLevel { Best, Good, Normal, Bad, Worst }

    public static class ChemistryDisplay
    {
        private static readonly CohesionCoefficients CohesionCoeff = new CohesionCoefficients();

        /// <summary>いまの自校の結束 U（試合で使うのと同じチーム＝ベンチ入りの顔ぶれ・主将・合宿などの上下）。</summary>
        public static double CurrentCohesion() => CohesionOf(ManagerTeam());

        /// <summary>このチームの結束 U。試合の士気（<see cref="Team.Morale"/>）と画面のチーム状態が同じ値を見る単一ソース。</summary>
        public static double CohesionOf(Team team) => Cohesion.ForTeam(team, CohesionCoeff);

        /// <summary>この部員を主将にした場合の結束 U（主将指名画面の見込み）。</summary>
        public static double CohesionIfCaptain(DevelopingPlayer candidate)
        {
            var team = ManagerTeam();
            var captain = FindPlayer(team, candidate.Id) ?? RosterTeamBuilder.ToPlayer(candidate, FieldPosition.FirstBase);
            return Cohesion.ForTeam(team, captain, CohesionCoeff);
        }

        /// <summary>
        /// 言葉の段の境目（表示用・issue #2038）。ふつうの部（U0≈50）が「まあまあ」の真ん中（40〜60）に居るよう
        /// 「ええ感じ」は60から・「まあまあ」は40から。試合の効きの境目（HighThreshold 70／LowThreshold 30）とは別で、
        /// 効きの境目は動かしていない（動揺の起きやすさ＝Heavy の帯は不変）。
        /// </summary>
        public const double BestFrom = 85.0;
        public const double GoodFrom = 60.0;
        public const double NormalFrom = 40.0;

        /// <summary>結束 U（0〜100）の段。境目は 85／60／40／30（30 は係数＝試合の効きの境目）。</summary>
        public static TeamStateLevel TeamStateOf(double u, CohesionCoefficients c = null)
        {
            c = c ?? CohesionCoeff;
            if (u >= BestFrom) return TeamStateLevel.Best;
            if (u >= GoodFrom) return TeamStateLevel.Good;
            if (u >= NormalFrom) return TeamStateLevel.Normal;
            if (u >= c.LowThreshold) return TeamStateLevel.Bad;
            return TeamStateLevel.Worst;
        }

        /// <summary>段の言葉（チーム状態に出す文字）。</summary>
        public static string TeamStateWord(TeamStateLevel level)
        {
            switch (level)
            {
                case TeamStateLevel.Best: return "めっちゃええ感じ";
                case TeamStateLevel.Good: return "ええ感じ";
                case TeamStateLevel.Normal: return "まあまあ";
                case TeamStateLevel.Bad: return "ちょっとギクシャク";
                default: return "バラバラ";
            }
        }

        /// <summary>結束 U（0〜100）のチーム状態の言葉。</summary>
        public static string TeamStateWord(double u, CohesionCoefficients c = null) => TeamStateWord(TeamStateOf(u, c));

        /// <summary>いまの自校のチーム状態の言葉（共通トップバー用）。</summary>
        public static string CurrentTeamStateWord() => TeamStateWord(CurrentCohesion());

        /// <summary>いまの自校の練習の伸びに掛ける倍率（効き先④・issue #1601・自校だけ）。週次練習の単一ソース。</summary>
        public static double CurrentTrainingMultiplier() => Cohesion.TrainingMultiplier(CurrentCohesion(), CohesionCoeff);

        /// <summary>いまの自校の選択肢つき選手間イベントの抽選重みに掛ける倍率（効き先⑤・issue #1601・自校だけ）。週次イベントの単一ソース。</summary>
        public static double CurrentEventWeightMultiplier() => Cohesion.EventWeightMultiplier(CurrentCohesion(), CohesionCoeff);

        private static Team ManagerTeam() => PlayerMatchResolver.BuildManagerTeam(NationService.ManagerSchoolDisplayName);

        private static Player FindPlayer(Team team, int id)
            => team.BattingOrder.Concat(team.Reserves).FirstOrDefault(p => p.SourceId == id)
               ?? (team.StartingPitcher != null && team.StartingPitcher.SourceId == id ? team.StartingPitcher : null);
    }
}
