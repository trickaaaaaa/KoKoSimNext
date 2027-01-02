using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Practice;
using KokoSim.Unity.Match;         // MatchLiveStatsProvider（打率の表記）
using KokoSim.Unity.MatchResult;   // GameOutcome
using KokoSim.Unity.Players;       // RadarAxis
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Practice
{
    /// <summary>目的のタブ1つ。</summary>
    public sealed class PracticeAimTab
    {
        public PracticeAim Aim;
        public string Label = "";
    }

    /// <summary>相手校の注目選手1人（最速 137 km/h／通算 .300 1本）。</summary>
    public sealed class PracticeKeyPlayer
    {
        public string Name = "";
        public int Grade;
        public string Key = "";
        public string Number = "";
        public string Unit = "";
        /// <summary>数字の代わりに出すランク（まだ打席の記録が無い打者の打撃力）。空＝数字を出す。</summary>
        public string RankLetter = "";
    }

    /// <summary>相手校のカード1枚。</summary>
    public sealed class PracticeCard
    {
        public int SchoolId;
        public string Name = "";
        /// <summary>県外（遠征先）の相手なら県名。県内は空。</summary>
        public string PrefectureName = "";
        public string TierLetter = "D";
        public int Overall;
        public int AcceptPercent;
        public List<RadarAxis> Radar = new List<RadarAxis>();
        /// <summary>6角形の右に出す2つの力（目的の力を先頭に、残りは高い順）。</summary>
        public List<(string Label, string Grade)> Highlights = new List<(string Label, string Grade)>();
        /// <summary>直近の春・夏・秋の県大会の最高成績（「夏の準優勝」。空＝無し）。</summary>
        public string CupText = "";
        /// <summary>カップの色（1＝優勝・2＝準優勝・3＝ベスト4・0＝カップなし）。</summary>
        public int CupRank;
        /// <summary>前回の対戦（null＝まだ戦っていない）。</summary>
        public GameOutcome? LastOutcome;
        public string LastScore = "";
        public List<PracticeKeyPlayer> KeyPlayers = new List<PracticeKeyPlayer>();
        /// <summary>今週この学校に断られた。</summary>
        public bool Refused;
        public bool CanRequest;
    }

    /// <summary>練習試合画面に表示する一式（スナップショット）。</summary>
    public sealed class PracticeMatchView
    {
        public List<PracticeAimTab> Tabs = new List<PracticeAimTab>();
        public PracticeAim Aim;
        public List<PracticeCard> Cards = new List<PracticeCard>();
        public string EmptyText = "";
        /// <summary>自校の6指標（0〜1・軸の順は <see cref="TeamRadarAxes"/>）。カードの6角形に重ねる。</summary>
        public List<float> OwnValues01 = new List<float>();

        /// <summary>今週まだ試合を組めるか。</summary>
        public bool WeekOpen;
        /// <summary>今週の練習試合の枠と、残り（白球のアイコンを枠の数だけ並べ、残りのぶんを白くする）。</summary>
        public int WeekSlots, WeekRemaining;
        public string WeekText = "";
        public string CostText = "";
        public bool FundsShort;
        /// <summary>今年度の練習試合の勝敗（古い順）。</summary>
        public List<GameOutcome> Season = new List<GameOutcome>();
    }

    /// <summary>
    /// 練習試合画面の状態（設計書06 §3.3c・設計書03 §週ターン③・設計書04 §名声）。
    /// 目的ごとの顔ぶれは <see cref="PracticeOpponentPicker"/>、週1回・部費・受諾はエンジンの
    /// <see cref="PracticeMatchScheduler"/> が決める。ここは画面に出す形へ直すだけ。
    /// 相手の6指標とランクは実際に戦うチームから出す（<see cref="OpponentRank"/>・issue #737）。
    /// UnityEngine 非依存（設計書06 §1）。
    /// </summary>
    public sealed class PracticeMatchState
    {
        private static readonly (PracticeAim Aim, string Label, string Empty)[] Aims =
        {
            (PracticeAim.EvenMatch, "勝負になる相手", "組める相手がいない"),
            (PracticeAim.Stronger, "格上に挑む", "格上の学校はない"),
            (PracticeAim.GoodPitching, "いい投手と当たる", "組める相手がいない"),
            (PracticeAim.StrongBatting, "強い打線と当たる", "組める相手がいない"),
            (PracticeAim.Revenge, "前に負けた相手", "負けた相手はいない"),
            (PracticeAim.Away, "県外へ遠征", "組める相手がいない"),
        };

        private static readonly PracticeMatchCoefficients Coeff = new PracticeMatchCoefficients();

        public PracticeAim Aim { get; private set; } = PracticeAim.EvenMatch;

        public void SelectAim(PracticeAim aim) => Aim = aim;

        private static bool AwayOpen => ManagerService.ContractEffects.OutOfPrefectureOpponents;

        public PracticeMatchView BuildView()
        {
            // 年契約「遠征」（設計書04 §1.4a）を結んでいる年だけ、県外の相手が出る。
            if (Aim == PracticeAim.Away && !AwayOpen) Aim = PracticeAim.EvenMatch;

            var own = NationService.ManagerSchool();
            var week = ManagerService.AbsoluteWeek;
            var scheduler = ManagerService.Practice;
            var block = scheduler.CanRequest(ManagerService.Manager, week);
            var inTournament = GameSession.Current.InTournament;

            var meetings = OpponentMeetings.Of(GameSession.Current.Analytics);
            var latest = OpponentMeetings.LatestByOpponent(meetings);
            var v = new PracticeMatchView
            {
                Aim = Aim,
                EmptyText = Aims.First(a => a.Aim == Aim).Empty,
                WeekOpen = !inTournament && block != PracticeMatchRejection.WeekFull,
                WeekSlots = Coeff.MatchesPerWeek,
                WeekRemaining = inTournament ? 0 : scheduler.RemainingIn(week),
                CostText = scheduler.Cost.ToString("0"),
                FundsShort = block == PracticeMatchRejection.InsufficientFunds,
                OwnValues01 = TeamRadarAxes.Of(TeamStrengthProfile.Compute(RosterService.Active, TeamStrengthCoeff.Default))
                    .Select(a => a.Value01).ToList(),
                Season = OpponentMeetings.PracticeOf(meetings, GameClock.YearIndex).Select(OutcomeOf).ToList(),
            };
            v.WeekText = inTournament ? "大会期間中" : v.WeekOpen ? "あと" + v.WeekRemaining + "試合" : "試合済み";
            foreach (var a in Aims)
                if (a.Aim != PracticeAim.Away || AwayOpen) v.Tabs.Add(new PracticeAimTab { Aim = a.Aim, Label = a.Label });

            var canRequest = v.WeekOpen && !v.FundsShort;
            foreach (var c in PracticeOpponentPicker.Pick(Aim, Candidates(own, latest), OwnTier(own), own.Strength, Coeff))
            {
                var card = Card(Find(c.SchoolId), c, latest);
                card.Refused = scheduler.WasRefused(c.SchoolId, week);
                card.CanRequest = canRequest && !card.Refused;
                v.Cards.Add(card);
            }
            return v;
        }

        /// <summary>
        /// 申し込む（issue #269）。ここでは<b>受諾判定まで</b>で、成立したら大会戦と同じ試合開始フロー
        /// （スタメン設定→対戦カード→ライブ観戦）へ回す。費用と週枠はライブ開始時
        /// （<see cref="GameSession.BeginPracticeMatch"/>）に確定する。断られたら、その週は同じ学校へ申し込めなくする。
        /// </summary>
        public void Request(int schoolId)
        {
            var opponent = Find(schoolId);
            if (opponent == null || GameSession.Current.InTournament) return;

            var own = NationService.ManagerSchool();
            var week = ManagerService.AbsoluteWeek;
            if (ManagerService.Practice.WasRefused(schoolId, week)) return;
            // シードは「相手校ID＋絶対週」から導く決定論（不変条件#2）。同じ週に同じ相手なら同じ試合になる。
            // 開始時（BeginPracticeMatch）も同じ種を作り直して受諾判定を同じ順で再消費するため、
            // 観戦しても一括消化しても同じ試合になる契約が保たれる。
            var acceptance = ManagerService.Practice.TryAccept(
                ManagerService.Manager, own, opponent, week, GameSession.PracticeMatchRng(opponent.Id, week),
                OwnTier(own), OpponentRank.Of(opponent));
            if (acceptance.Rejection == PracticeMatchRejection.Declined) ManagerService.Practice.MarkRefused(schoolId, week);
            if (!acceptance.Accepted) return;

            // 成立 → 大会戦と同じ導線へ。スタメン設定OK→対戦カード→ホーム経由で MatchLive が始まる。
            GameSession.Current.EnterPracticeMatchFlow(opponent, week);
            // 最初の1試合なら、スタメン設定の前にホームで采配の説明を読む（issue #1496・公式戦の開始確認の前と同じ流れ）。
            // 読み終えたらホームがスタメン設定へ進める（TutorialService.TakeLineupAfterNovel）。
            ScreenRouter.Instance?.ShowDeferred(TutorialService.RaiseBeforePracticeMatch() ? "HomeDashboard" : "LineupSetting");
        }

        // ── 材料 ──

        private static List<PracticeCandidate> Candidates(School own, IReadOnlyDictionary<int, OpponentMeeting> latest)
        {
            var list = new List<PracticeCandidate>();
            foreach (var s in NationService.PrefectureSchools) list.Add(Candidate(s, own, latest, away: false));
            if (AwayOpen)
                foreach (var s in NationService.AwaySchools) list.Add(Candidate(s, own, latest, away: true));
            return list;
        }

        private static PracticeCandidate Candidate(
            School s, School own, IReadOnlyDictionary<int, OpponentMeeting> latest, bool away)
        {
            var st = OpponentRank.ProfileOf(s);
            return new PracticeCandidate(s.Id, OpponentRank.Of(s), st.Overall, st.Batting, st.Pitching,
                ManagerService.Practice.AcceptChance(ManagerService.Manager, own, s, OwnTier(own), OpponentRank.Of(s)),
                latest.TryGetValue(s.Id, out var m) && m.Lost ? m.Sequence : (int?)null, away);
        }

        private PracticeCard Card(School s, PracticeCandidate c, IReadOnlyDictionary<int, OpponentMeeting> latest)
        {
            var strength = OpponentRank.ProfileOf(s);
            var card = new PracticeCard
            {
                SchoolId = s.Id,
                Name = s.Name,
                PrefectureName = c.IsAway ? NationService.PrefectureName(s.PrefectureId) : "",
                TierLetter = c.Tier.ToString(),
                Overall = Tiers.DisplayPoints(strength.Overall),
                AcceptPercent = (int)Math.Round(c.AcceptChance * 100.0),
                Radar = TeamRadarAxes.Of(strength),
                Highlights = HighlightsOf(Aim, strength),
                KeyPlayers = KeyPlayersOf(s),
            };
            if (!c.IsAway) (card.CupText, card.CupRank) = CupOf(s.Id);
            if (latest.TryGetValue(s.Id, out var m))
            {
                card.LastOutcome = OutcomeOf(m);
                card.LastScore = m.OwnRuns + "-" + m.OpponentRuns;
            }
            return card;
        }

        /// <summary>6角形の右に出す2つの力。いい投手・強い打線を探しているときは、その力を必ず先頭に出す。</summary>
        internal static List<(string Label, string Grade)> HighlightsOf(PracticeAim aim, TeamStrength s)
        {
            var values = new[] { s.Batting, s.Pitching, s.Defense, s.Mobility, s.Depth, s.Mental };
            var labels = TeamRadarAxes.Of(s);
            var first = aim == PracticeAim.StrongBatting ? 0 : aim == PracticeAim.GoodPitching ? 1 : -1;
            return Enumerable.Range(0, values.Length)
                .OrderByDescending(i => i == first).ThenByDescending(i => values[i]).Take(2)
                .Select(i => (labels[i].Label, Tiers.FromDisplayed(values[i]).ToString())).ToList();
        }

        /// <summary>直近の春・夏・秋の県大会でいちばん上の成績。同じ成績なら夏・秋・春の順。</summary>
        internal static (string Text, int Rank) CupOf(int schoolId)
        {
            var g = GameSession.Current;
            var best = int.MaxValue;
            var text = "";
            foreach (var (season, ids) in new[]
                     { ("夏", g.LastSummerPlacementIds), ("秋", g.LastAutumnPlacementIds), ("春", g.LastSpringPlacementIds) })
            {
                if (ids == null) continue;
                var place = -1;
                for (var i = 0; i < ids.Count; i++)
                    if (ids[i] == schoolId) { place = i; break; }
                var label = KnockoutPlacement.LabelOf(place);
                if (label == "") continue;
                // 同じ回で負けた学校どうしの並びは細かい順位ではないので、呼び名の段で比べる
                var rank = 0;
                for (var p = place; p > 0; p /= 2) rank++;
                if (rank >= best) continue;
                best = rank;
                text = season + "の" + label;
            }
            return (text, best <= 2 ? best + 1 : 0);
        }

        /// <summary>相手の注目の2人（先発投手と、いちばん打つ打者）。大会・全国の画面も使う。</summary>
        internal static List<PracticeKeyPlayer> KeyPlayersOf(School s)
        {
            var key = OpponentKeyPlayers.Of(PlayerMatchResolver.PeekOpponentTeam(s), TeamStrengthCoeff.Default);
            var batter = new PracticeKeyPlayer { Name = key.Batter.Name, Grade = key.Batter.Grade };
            var record = NationService.StatsLookup.Career(s.Id, key.Batter.SourceId)?.Batting;
            if (record != null && record.AtBats > 0)
            {
                batter.Key = "通算";
                batter.Number = MatchLiveStatsProvider.Avg(record.Average);
                batter.Unit = record.HomeRuns > 0 ? record.HomeRuns + "本" : "";
            }
            else
            {
                batter.Key = "打撃力";
                batter.RankLetter = Tiers.FromStrength(key.BatterStrength).ToString();
            }
            return new List<PracticeKeyPlayer>
            {
                new PracticeKeyPlayer
                {
                    Name = key.Pitcher.Name, Grade = key.Pitcher.Grade, Key = "最速",
                    Number = Math.Round(key.Pitcher.Pitching.MaxVelocityKmh).ToString("0"), Unit = "km/h",
                },
                batter,
            };
        }

        private static GameOutcome OutcomeOf(OpponentMeeting m)
            => m.Won ? GameOutcome.Win : m.Lost ? GameOutcome.Loss : GameOutcome.Draw;

        /// <summary>自校の画面上のランク（点の四捨五入と同じ丸め）。受諾判定・開始時の再判定（GameSession.BeginPracticeMatch）と共通（#3094）。</summary>
        public static Tier OwnTier(School own) => Tiers.FromDisplayed(own.Strength);

        private static School Find(int schoolId)
        {
            foreach (var s in NationService.PrefectureSchools)
                if (s.Id == schoolId) return s;
            if (AwayOpen)
                foreach (var s in NationService.AwaySchools)
                    if (s.Id == schoolId) return s;
            return null;
        }
    }
}
