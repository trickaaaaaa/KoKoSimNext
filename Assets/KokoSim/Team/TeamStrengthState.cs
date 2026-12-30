using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Unity.Players; // RadarAxis／選手の4つの力
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Squad
{
    /// <summary>その力を支えている選手1人。</summary>
    public sealed class TeamSupporter
    {
        public string Name = "";
        public string Grade = "";
        public int Value;
    }

    /// <summary>6つの力の1行。</summary>
    public sealed class TeamFactorRow
    {
        public string Label = "";
        public string Grade = "";
        public int Value;
        /// <summary>この力を支えている選手（上から3人）。</summary>
        public List<TeamSupporter> Supporters = new List<TeamSupporter>();
    }

    /// <summary>6角形に重ねて比べる相手。形は選ばれたときに初めて計算する（よその学校の部員を数えるため）。</summary>
    public sealed class TeamCompareTarget
    {
        public string Label = "";
        public Func<TeamStrength> Profile;
    }

    /// <summary>ホームの「チームランク」に出す一式。</summary>
    public sealed class TeamStrengthView
    {
        public string OverallGrade = "D";
        public int OverallValue;
        public List<RadarAxis> Radar = new List<RadarAxis>();
        public List<TeamFactorRow> Factors = new List<TeamFactorRow>();
    }

    /// <summary>
    /// 自校の総合力（6つの力）の状態。共有ロスターをエンジンの <see cref="TeamStrengthProfile"/> に通して整えるだけ
    /// ＝表示専用でゲームバランスには影響しない。ホームのチームランクのカードと、押すと広がるパネルが使う（設計書06 §3.1a）。
    /// </summary>
    public sealed class TeamStrengthState
    {
        private const int Shown = 3;

        public TeamStrengthView BuildView()
        {
            var s = TeamStrengthProfile.Compute(RosterService.Active, TeamStrengthCoeff.Default);
            return new TeamStrengthView
            {
                OverallValue = Tiers.DisplayPoints(s.Overall),
                OverallGrade = Tiers.FromDisplayed(s.Overall).ToString(),
                Radar = TeamRadarAxes.Of(s),
            };
        }

        /// <summary>広がったパネルの中身（6つの力と、支えている選手）。</summary>
        public TeamStrengthView BuildDetail()
        {
            var view = BuildView();
            var s = TeamStrengthProfile.Compute(RosterService.Active, TeamStrengthCoeff.Default);
            var roster = RosterService.Active;
            var rows = new PlayerListState().BuildView().Rows;

            // 選手層＝レギュラー9人と、いちばんの投手を除いた残り。守る位置では分けない（位置はプレイヤーが決める）。
            var regulars = roster.OrderByDescending(p => p.AverageLevel()).Take(9).Select(p => p.Id).ToHashSet();
            var ace = rows.OrderByDescending(r => r.Powers[3].Value).Select(r => roster[r.Index].Id).FirstOrDefault();
            var bench = rows.Where(r => roster[r.Index].Id != ace && !regulars.Contains(roster[r.Index].Id)).ToList();

            view.Factors = new List<TeamFactorRow>
            {
                Row("打撃力", s.Batting, Top(rows, r => r.Powers[0].Value)),
                Row("投手力", s.Pitching, Top(rows, r => r.Powers[3].Value)),
                Row("守備力", s.Defense, Top(rows, r => r.Powers[2].Value)),
                Row("機動力", s.Mobility, Top(rows, r => r.Powers[1].Value)),
                Row("選手層", s.Depth, Top(bench, r => Math.Max(r.Powers[0].Value, r.Powers[3].Value))),
                Row("精神力", s.Mental, Top(rows, r => Tiers.DisplayPoints(roster[r.Index].Mental))),
            };
            return view;
        }

        private static TeamFactorRow Row(string label, double value, List<TeamSupporter> supporters) => new TeamFactorRow
        {
            Label = label,
            Value = Tiers.DisplayPoints(value),
            Grade = Tiers.FromDisplayed(value).ToString(),
            Supporters = supporters,
        };

        private static List<TeamSupporter> Top(IEnumerable<PlayerRow> rows, Func<PlayerRow, int> value)
            => rows.OrderByDescending(value).ThenBy(r => r.Index).Take(Shown).Select(r => new TeamSupporter
            {
                Name = r.Name,
                Value = value(r),
                Grade = Tiers.FromDisplayed(value(r)).ToString(),
            }).ToList();

        /// <summary>6角形に重ねられる相手。次の相手は、大会中で決まっているときだけ。</summary>
        public static List<TeamCompareTarget> CompareTargets()
        {
            var list = new List<TeamCompareTarget>();
            var session = GameSession.Current;
            if (session.InTournament && !session.Runner.Finished && session.Runner.NextOpponent is { } next)
                list.Add(new TeamCompareTarget { Label = "次の相手 " + next.Name, Profile = () => OpponentRank.ProfileOf(next) });
            var area = PrefectureNames.JapaneseOf(NationService.PrefectureId);
            list.Add(new TeamCompareTarget
            {
                Label = area + "のベスト8くらい",
                Profile = () => Average(NationService.PrefectureSchools.OrderByDescending(x => x.Strength).Take(8)),
            });
            list.Add(new TeamCompareTarget
            {
                Label = DisplayNames.Current.Koshien + "に出る学校くらい",
                Profile = () => Average(NationService.Nation.Schools.GroupBy(x => x.PrefectureId)
                    .Select(g => g.OrderByDescending(x => x.Strength).First())),
            });
            return list;
        }

        private static TeamStrength Average(IEnumerable<School> schools)
        {
            var p = schools.Select(OpponentRank.ProfileOf).ToList();
            double Mean(Func<TeamStrength, double> f) => p.Average(f);
            return new TeamStrength(Mean(x => x.Batting), Mean(x => x.Pitching), Mean(x => x.Defense),
                Mean(x => x.Mobility), Mean(x => x.Depth), Mean(x => x.Mental), Mean(x => x.Overall));
        }
    }
}
