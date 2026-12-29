#if UNITY_EDITOR
using System.Collections.Generic;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Debugging
{
    /// <summary>
    /// 選手一覧の見本（issue #3454）。実際に進めても滅多にそろわない、崩れやすい中身を部員へ入れる。
    /// 撮影レシピから <c>call: PlayerListSamples.Apply()</c> で呼ぶ（新規ゲームの直後・10人）。
    /// 0番＝長い名前・主将・重い故障・約束・特殊能力6つ・隠しパラメータが全部判明（性格の軸は言葉が最長）・持ち球6つ。
    /// 1番＝3年間のすべての大会に出た選手（打席7つ以上・2度の登板・位置3つ・代打／代走／守備／リリーフ・長い校名と回戦名）。
    /// 2番＝背番号なし。
    /// </summary>
    public static class PlayerListSamples
    {
        public static void Apply()
        {
            var roster = RosterService.Active;
            foreach (var x in roster) x.IsCaptain = false;

            var p = roster[0];
            p.Name = "小笠原　龍之介";
            p.IsCaptain = true;
            p.Injury = InjurySeverity.Severe;
            p.InjuryType = InjuryType.LigamentTear;
            p.InjurySite = InjurySite.Knee;
            p.InjuryWeeksRemaining = 35;
            p.Promise = ScoutPromiseKind.PlayAsFreshman;
            p.PromiseStatus = ScoutPromiseStatus.Active;
            p.PitcherSenseReading = 82;
            p.PotentialKnown = p.InjuryResistanceKnown = p.GrowthTypeKnown = true;
            foreach (var f in new[] { "pitching", "batting", "defense" }) p.SetGrowthTypeReading(f, GrowthType.Late);
            p.PersonalityReading = new PersonalityReading()
                .With(PersonalityAxis.Leadership, true).With(PersonalityAxis.Receptiveness, true)
                .With(PersonalityAxis.Diligence, true).With(PersonalityAxis.Selflessness, false);
            p.Skills = new SkillSet(new[]
            {
                Skill.SlowStarterBat, Skill.Streaky, Skill.Grinder, Skill.ClutchHitter, Skill.OppositeFieldHitter, Skill.TeamBatting,
            }, System.Array.Empty<Skill>());
            p.LearnedPitches.Clear();
            foreach (var t in new[] { PitchType.Slider, PitchType.Curve, PitchType.Fork, PitchType.Changeup, PitchType.Shuuto })
                p.LearnedPitches.Add(new LearnedPitch(t, 0, 0));

            roster[2].UniformNumber = 0;
            AddGames(roster[1]);
        }

        /// <summary>隠しパラメータが一部だけ分かっている選手（issue #3455・#3465）。先頭の部員に、下見1つ・気づき5つぶんを入れる。</summary>
        public static void ApplyPartlyKnown()
        {
            var p = RosterService.Active[0];
            p.GrowthTypeKnown = true;
            p.SetGrowthTypeReading("pitching", GrowthType.Late);
            p.PotentialReading = KokoSim.Engine.Nation.Tier.C;
            p.InjuryResistanceReading = InjuryResistanceLevel.Strong;
            p.PersonalityReading = new PersonalityReading()
                .With(PersonalityAxis.Receptiveness, true).With(PersonalityAxis.Selflessness, false);
        }

        private static void AddGames(DevelopingPlayer p)
        {
            p.Name = "北大路　虎次郎";
            p.Grade = 3;
            var book = GameSession.Current.MatchHistory;
            var kinds = new[]
            {
                (TournamentKind.Spring, 4, 20, "準々決勝"), (TournamentKind.Summer, 7, 14, "1回戦"),
                (TournamentKind.SummerKoshien, 8, 12, "2回戦"), (TournamentKind.AutumnDistrict, 9, 15, "リーグ第3戦"),
                (TournamentKind.Regional, 10, 27, "出場校決定戦"), (TournamentKind.SenbatsuKoshien, 3, 22, "準決勝"),
            };
            var i = 0;
            for (var year = GameClock.YearIndex - 2; year <= GameClock.YearIndex; year++)
                foreach (var (kind, month, day, round) in kinds)
                    book.Add(Game(p.Name, i++, year, kind, month, day, round));
        }

        // 出場のしかたを順に変える（8通りを一巡する）
        private static MatchRecord Game(string name, int i, int year, TournamentKind kind, int month, int day, string round)
        {
            const FieldPosition P = FieldPosition.Pitcher;
            var (order, entry, positions, pas, outings) = (i % 8) switch
            {
                0 => (1, BoxEntry.Starter, new[] { P, FieldPosition.LeftField, P }, 7, new[] { 40, 5 }),
                1 => (4, BoxEntry.Starter, new[] { FieldPosition.CenterField, P }, 5, new[] { 1 }),
                2 => (9, BoxEntry.PinchHit, new FieldPosition[0], 1, new int[0]),
                3 => (6, BoxEntry.PinchHit, new[] { FieldPosition.ThirdBase }, 2, new int[0]),
                4 => (2, BoxEntry.PinchRun, new FieldPosition[0], 0, new int[0]),
                5 => (8, BoxEntry.DefensiveSub, new[] { FieldPosition.RightField }, 1, new int[0]),
                6 => (9, BoxEntry.DefensiveSub, new[] { P, FieldPosition.Shortstop, FieldPosition.FirstBase }, 3, new[] { 10 }),
                _ => (3, BoxEntry.Starter, new[] { FieldPosition.Shortstop }, 8, new int[0]),
            };
            var results = new[]
            {
                PlateAppearanceResult.HomeRun, PlateAppearanceResult.Double, PlateAppearanceResult.Strikeout, PlateAppearanceResult.Triple,
                PlateAppearanceResult.Walk, PlateAppearanceResult.ReachedOnError, PlateAppearanceResult.Single, PlateAppearanceResult.HitByPitch,
            };
            var cells = new List<MatchRecordPa>();
            for (var k = 0; k < pas; k++) cells.Add(new MatchRecordPa(k + 1, results[(k + i) % results.Length], false, false, false));

            var batting = new List<MatchRecordBatter>();
            var starts = entry == BoxEntry.Starter;
            if (!starts) batting.Add(new MatchRecordBatter(order, P, BoxEntry.Starter, new[] { P }, "先発の選手", 2, 0, 0, 0, 0, 0, 0, 1, 0));
            batting.Add(new MatchRecordBatter(order, positions.Length > 0 ? positions[positions.Length - 1] : P, entry, positions, name,
                System.Math.Min(4, pas), System.Math.Min(2, pas), 1, 0, 0, 0, 0, 0, 0));

            var pitching = new List<MatchRecordPitcher>();
            var opensGame = starts && positions[0] == P;
            if (!opensGame) pitching.Add(new MatchRecordPitcher("先発の選手", 12, 60, 5, 3, 2, 4));
            foreach (var outs in outings) pitching.Add(new MatchRecordPitcher(name, outs, outs * 5, outs / 3 + 1, outs / 3, 2, outs / 4));

            var own = new MatchRecordSide(3, 7, 0, new[] { 0, 1, 0, 2 }, batting, pitching, new[] { new MatchRecordPaRow(order, name, cells) });
            var opp = new MatchRecordSide(12, 14, 1, new[] { 4, 4, 4, 0 }, new MatchRecordBatter[0], new MatchRecordPitcher[0], new MatchRecordPaRow[0]);
            var won = i % 3 == 0;
            return new MatchRecord
            {
                Year = year, Kind = kind, Month = month, Day = day, RoundName = round, OpponentId = -1000 - i,
                OwnName = "桜丘高校", OpponentName = i % 2 == 0 ? "五所川原農林商業高校" : "北嶺高校",
                ManagerIsAway = true, OwnRuns = won ? 13 : 3, OpponentRuns = won ? 11 : 12, Away = own, Home = opp,
            };
        }
    }
}
#endif
