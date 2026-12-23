using System.Collections.Generic;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;

namespace KokoSim.Unity.Shell
{
    /// <summary>チーム成績表の1行（項目名＋3スコープの値）。値は整形済み文字列（未計上は「—」）。</summary>
    public sealed class TeamStatRow
    {
        public string Label = "";
        public string Career = "—";
        public string Official = "—";
        public string Tournament = "—";
    }

    /// <summary>チーム内ランキングの1件（該当なしは Empty＝true で「—」を出す）。</summary>
    public sealed class RankEntry
    {
        public string Name = "";
        public string Value = "";
        public bool Empty = true;
    }

    /// <summary>チーム内ランキングの1部門（打率・本塁打…）。<see cref="Top"/> は常に固定長で埋める。</summary>
    public sealed class RankRow
    {
        /// <summary>区分見出し（「打撃」「投手」）。直前の行と変わったときだけ描く。</summary>
        public string Section = "";
        public string Label = "";
        public List<RankEntry> Top = new List<RankEntry>();
    }

    /// <summary>
    /// 自校のチーム成績・チーム内ランキングを組み立てる（ホーム画面の情報構成・2026-07-21）。
    /// 集計元は <see cref="GameSession"/> が持つ <see cref="PlayerStatStore"/>（自校選手のみ・3スコープ）。
    /// エンジンにはチーム集計APIが無いので、選手成績の合算をここ1箇所に集約する
    /// （記録画面が出来たら同じサービスを引く＝2箇所目のコピーを作らない）。
    /// 表示専用＝ゲームバランスには影響しない。UnityEngine 非依存。
    /// </summary>
    /// <summary>チーム内ランキングの集計範囲（ホームの切り替え）。</summary>
    public enum RankingScope { Career, Official, Tournament }

    public static class TeamStatsService
    {
        private const string Dash = "—";

        /// <summary>ランキングに出す人数（1〜2位）。打撃／投手を横2列に並べるぶん枠幅が半分になるため2位まで。</summary>
        public const int TopCount = 2;

        // ===== チーム成績（合算） =====

        /// <summary>チーム成績表（打率／本塁打／打点／防御率／WHIP × 通算・公式戦・今大会）。</summary>
        public static List<TeamStatRow> TeamTotals()
        {
            var store = GameSession.Current.Stats;
            var career = Aggregate(store.Career);
            var official = Aggregate(store.Official);
            var current = Aggregate(store.CurrentTournament);

            var rows = new List<TeamStatRow>();
            rows.Add(Row("打率", career.Avg, official.Avg, current.Avg));
            rows.Add(Row("本塁打", career.HomeRuns, official.HomeRuns, current.HomeRuns));
            rows.Add(Row("打点", career.Rbi, official.Rbi, current.Rbi));
            rows.Add(Row("防御率", career.Era, official.Era, current.Era));
            rows.Add(Row("WHIP", career.Whip, official.Whip, current.Whip));
            return rows;
        }

        private static TeamStatRow Row(string label, string a, string b, string c)
            => new TeamStatRow { Label = label, Career = a, Official = b, Tournament = c };

        /// <summary>1スコープぶんの合算結果（整形済み）。</summary>
        private struct TeamTotal
        {
            public string Avg, HomeRuns, Rbi, Era, Whip;
        }

        private static TeamTotal Aggregate(StatBook book)
        {
            int atBats = 0, hits = 0, hr = 0, rbi = 0;
            var pitchers = new List<PitchingStatLine>();

            foreach (var kv in book.Players)
            {
                var b = kv.Value.Batting;
                atBats += b.AtBats; hits += b.Hits; hr += b.HomeRuns; rbi += b.Rbi;
                pitchers.Add(kv.Value.Pitching);
            }
            // 防御率・WHIP は engine の合算（自責点ベース・issue #2506）から出す
            var pitching = PitchingStatLine.Combine(pitchers);

            return new TeamTotal
            {
                Avg = atBats > 0 ? Avg3((double)hits / atBats) : Dash,
                HomeRuns = atBats > 0 ? hr.ToString() : Dash,
                Rbi = atBats > 0 ? rbi.ToString() : Dash,
                Era = pitching.Outs > 0 ? pitching.EraText : Dash,
                Whip = pitching.Outs > 0 ? pitching.WhipText : Dash,
            };
        }

        /// <summary>試合の記録が1つでもあるか（通算に打席か投球のある選手がいる）。無ければホームは表の代わりに案内を出す。</summary>
        public static bool HasRecords()
        {
            foreach (var kv in GameSession.Current.Stats.Career.Players)
                if (kv.Value.Batting.PlateAppearances > 0 || kv.Value.Pitching.Outs > 0) return true;
            return false;
        }

        // ===== チーム内ランキング（通算／公式戦／今大会） =====

        /// <summary>
        /// チーム内ランキング（既定は通算）。打率・防御率は規定（その範囲のチーム試合数基準）を満たす選手のみ。
        /// 該当者が居ない枠は Empty のまま返す＝呼び出し側は常に固定行数を描ける。
        /// </summary>
        public static List<RankRow> Rankings(RankingScope scope = RankingScope.Career)
        {
            var store = GameSession.Current.Stats;
            var book = scope == RankingScope.Official ? store.Official
                : scope == RankingScope.Tournament ? store.CurrentTournament
                : store.Career;
            var names = NameIndex();

            // 規定打席・規定投球回は engine の単一ソース（RecordRoom＋data/coefficients.yaml の records:）から引く。
            // 記録タブ（issue #600）と同じ閾値＝画面ごとに「チーム試合数×2」を書き直さない。
            var qualification = RecordRoom.QualificationOf(book);
            var paNeeded = qualification.PlateAppearances;
            var outsNeeded = qualification.Outs;

            var rows = new List<RankRow>();

            // 打撃。率系（打率・出塁率・OPS）は規定打席、数系（本塁打・打点）は1以上で載せる。
            rows.Add(Build(book, names, "打撃", "打率", descending: true,
                qualify: s => s.Batting.PlateAppearances >= paNeeded && s.Batting.AtBats > 0,
                key: s => s.Batting.Average,
                text: s => Avg3(s.Batting.Average)));
            rows.Add(Build(book, names, "打撃", "本塁打", descending: true,
                qualify: s => s.Batting.HomeRuns > 0,
                key: s => s.Batting.HomeRuns,
                text: s => s.Batting.HomeRuns.ToString()));
            rows.Add(Build(book, names, "打撃", "打点", descending: true,
                qualify: s => s.Batting.Rbi > 0,
                key: s => s.Batting.Rbi,
                text: s => s.Batting.Rbi.ToString()));
            rows.Add(Build(book, names, "打撃", "出塁率", descending: true,
                qualify: s => s.Batting.PlateAppearances >= paNeeded && s.Batting.AtBats > 0,
                key: s => s.Batting.Obp,
                text: s => Avg3(s.Batting.Obp)));
            rows.Add(Build(book, names, "打撃", "OPS", descending: true,
                qualify: s => s.Batting.PlateAppearances >= paNeeded && s.Batting.AtBats > 0,
                key: s => s.Batting.Ops,
                text: s => Avg3(s.Batting.Ops)));

            // 投手。率系（防御率・WHIP）は規定投球回、数系（奪三振・投球回）は1以上。
            // 勝敗投手は概念ごと撤去（高校野球では主役でない・監督判断2026-08-27）＝
            // RecordRoom.PitchingCategories（記録タブの投手部門）と同じ顔ぶれに揃える。
            rows.Add(Build(book, names, "投手", "防御率", descending: false,
                qualify: s => s.Pitching.Outs >= outsNeeded,
                key: s => s.Pitching.Era,
                text: s => s.Pitching.EraText));
            rows.Add(Build(book, names, "投手", "奪三振", descending: true,
                qualify: s => s.Pitching.StrikeOuts > 0,
                key: s => s.Pitching.StrikeOuts,
                text: s => s.Pitching.StrikeOuts.ToString()));
            rows.Add(Build(book, names, "投手", "WHIP", descending: false,
                qualify: s => s.Pitching.Outs >= outsNeeded,
                key: s => s.Pitching.Whip,
                text: s => s.Pitching.Whip.ToString("0.00")));
            rows.Add(Build(book, names, "投手", "投球回", descending: true,
                qualify: s => s.Pitching.Outs > 0,
                key: s => s.Pitching.Outs,
                text: s => s.Pitching.InningsText));
            return rows;
        }

        /// <summary>データ源が無い部門の空枠（常に「—」）。行が消えないよう固定長で埋める。</summary>
        private static RankRow Placeholder(string section, string label)
        {
            var row = new RankRow { Section = section, Label = label };
            for (var i = 0; i < TopCount; i++) row.Top.Add(new RankEntry { Empty = true });
            return row;
        }

        private static RankRow Build(StatBook book, Dictionary<int, string> names, string section, string label,
            bool descending,
            System.Func<PlayerStats, bool> qualify,
            System.Func<PlayerStats, double> key,
            System.Func<PlayerStats, string> text)
        {
            var pool = new List<PlayerStats>();
            // チーム内ランキング＝今の在籍部員（RosterService.Active）だけ。夏で引退した3年・卒業生は載せない（issue #1411）。
            // 転任すると旧校の部員の通算成績は成績ストアに残るが、Active に居ないので載らない（issue #730）。
            foreach (var kv in book.Players)
                if (names.ContainsKey(kv.Value.SourceId) && qualify(kv.Value)) pool.Add(kv.Value);

            // 同値は選手ID昇順で確定させる（決定論・順序が揺れない）。
            pool.Sort((x, y) =>
            {
                var c = key(x).CompareTo(key(y));
                if (!descending) c = -c;
                if (c != 0) return -c;
                return x.SourceId.CompareTo(y.SourceId);
            });

            var row = new RankRow { Section = section, Label = label };
            for (var i = 0; i < TopCount; i++)
            {
                if (i < pool.Count)
                {
                    var s = pool[i];
                    string name;
                    row.Top.Add(new RankEntry
                    {
                        Name = names.TryGetValue(s.SourceId, out name) ? name : "",
                        Value = text(s),
                        Empty = false,
                    });
                }
                else
                {
                    row.Top.Add(new RankEntry { Empty = true });
                }
            }
            return row;
        }

        /// <summary>成績の帰属キー（DevelopingPlayer.Id）→ 表示名。在籍中の部員だけ（歴代は記録タブ・記録室の役目）。</summary>
        private static Dictionary<int, string> NameIndex()
        {
            var map = new Dictionary<int, string>();
            foreach (var p in RosterService.Active) map[p.Id] = p.Name;
            return map;
        }

        // ===== 整形 =====

        /// <summary>野球慣行の3桁表記（0.312 → .312、1.000 はそのまま）。</summary>
        private static string Avg3(double v)
        {
            var s = v.ToString("0.000");
            return s.StartsWith("0.") ? s.Substring(1) : s;
        }
    }
}
