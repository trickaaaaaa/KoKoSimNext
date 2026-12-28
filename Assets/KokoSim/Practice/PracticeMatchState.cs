using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Practice;
using KokoSim.Unity.Players;   // AbilityBar / RadarAxis を共用
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Practice
{
    /// <summary>申込先一覧の1行（データ濃密テーブル・行高32px）。</summary>
    public sealed class PracticeOpponentRow
    {
        public int SchoolId;
        public string Name = "";
        public string TierLetter = "D";
        public int Overall;
        public string Tradition = "";
        public int AcceptPercent;
        /// <summary>県外（遠征先）の相手なら県名。県内は空文字＝校名だけ出す。</summary>
        public string PrefectureName = "";
    }

    /// <summary>選択中の相手校の詳細（6角形＋指標＋申込条件）。</summary>
    public sealed class PracticeOpponentDetail
    {
        public string Name = "";
        public string TierLetter = "D";
        public int Overall;
        public int AcceptPercent;
        public List<AbilityBar> Factors = new List<AbilityBar>();
        public List<RadarAxis> Radar = new List<RadarAxis>();
    }

    /// <summary>練習試合画面に表示する一式（スナップショット）。</summary>
    public sealed class PracticeMatchView
    {
        public string WeekLabel = "";
        public string OwnLabel = "";              // 自校名（総合 X / 値）
        public string CostText = "";
        public List<PracticeOpponentRow> Opponents = new List<PracticeOpponentRow>();
        /// <summary>県外の相手が並んでいるか（年契約「遠征」を結んだ年だけ true）。</summary>
        public bool IncludesAwaySchools;
        public PracticeOpponentDetail Selected;   // null=未選択
        /// <summary>選択中の学校ID（未選択は int.MinValue）。一覧の選択色は詳細と同じここから決める。</summary>
        public int SelectedSchoolId = int.MinValue;
        public bool ActionEnabled;
        public string ActionLabel = "練習試合を申し込む";
        public string StatusText = "";            // 申込条件・直近結果のメッセージ
        public bool StatusIsWarning;
    }

    /// <summary>
    /// 練習試合画面の状態（設計書03 §週ターン③ 週末アクション・設計書04 §名声）。
    /// 申込先は同県内の全高校。相手の6指標は自校と同じ <see cref="TeamStrengthProfile"/> を通して出すので
    /// レーダーの意味とスケールが自校のチーム総合力パネルと一致する。
    /// 週1制約・資金・受諾判定はエンジン（<see cref="PracticeMatchScheduler"/>）が持ち、ここは表示と入力の中継だけ。
    /// UnityEngine 非依存（設計書06 §1）。
    /// </summary>
    public sealed class PracticeMatchState
    {


        private int _selectedId = int.MinValue;
        private string _message = "";
        private bool _messageIsWarning;
        private int _messageWeek = int.MinValue;   // メッセージを出した週（AbsoluteWeek）。週が変わったら出さない

        /// <summary>行クリックで相手を選ぶ。</summary>
        public void Select(int schoolId)
        {
            _selectedId = schoolId;
            _message = "";
            _messageIsWarning = false;
        }

        public PracticeMatchView BuildView()
        {
            var manager = ManagerService.Manager;
            var own = NationService.ManagerSchool();
            var scheduler = ManagerService.Practice;

            var v = new PracticeMatchView
            {
                WeekLabel = GameClock.CurrentLabel(),
                OwnLabel = OwnLabelFor(own),
                CostText = "¥" + scheduler.Cost.ToString("0") + "万",
            };

            foreach (var s in NationService.PrefectureSchools) v.Opponents.Add(Row(s, "", manager, own, scheduler));

            // 年契約「遠征」（設計書04 §1.4a）を結んでいる年だけ、県外の相手も申込先に並ぶ。
            v.IncludesAwaySchools = ManagerService.ContractEffects.OutOfPrefectureOpponents;
            if (v.IncludesAwaySchools)
                foreach (var s in NationService.AwaySchools)
                    v.Opponents.Add(Row(s, NationService.PrefectureName(s.PrefectureId), manager, own, scheduler));

            var selected = Find(_selectedId);
            if (selected != null)
            {
                v.Selected = BuildDetail(selected, own);
                v.SelectedSchoolId = selected.Id;
            }

            // 申込条件（エンジンの判定をそのまま文言化する）。
            var block = scheduler.CanRequest(manager, ManagerService.AbsoluteWeek);
            var inTournament = GameSession.Current.InTournament;

            v.ActionEnabled = selected != null && block == PracticeMatchRejection.None && !inTournament;
            v.ActionLabel = selected == null
                ? "相手校を選んでください"
                : "練習試合を申し込む（" + v.CostText + "）";

            if (!string.IsNullOrEmpty(_message) && _messageWeek == ManagerService.AbsoluteWeek)
            {
                v.StatusText = _message;
                v.StatusIsWarning = _messageIsWarning;
            }
            else if (inTournament)
            {
                v.StatusText = "大会期間中は練習試合を組めません。";
                v.StatusIsWarning = true;
            }
            else if (block == PracticeMatchRejection.AlreadyPlayedThisWeek)
            {
                v.StatusText = "今週の練習試合は消化済みです（週1回まで）。";
                v.StatusIsWarning = true;
            }
            else if (block == PracticeMatchRejection.InsufficientFunds)
            {
                v.StatusText = "資金が足りません（必要 " + v.CostText + "）。";
                v.StatusIsWarning = true;
            }
            else
            {
                v.StatusText = "週1回まで";
            }

            return v;
        }

        /// <summary>
        /// 選択中の相手へ申し込む（issue #269）。ここでは<b>受諾判定まで</b>で、成立したら
        /// 大会戦と同じ試合開始フロー（スタメン設定→対戦カード→ライブ観戦）へ回す。
        /// 費用と週枠はライブ開始時（<see cref="GameSession.BeginPracticeMatch"/>）に確定する。
        /// 断られた場合・資金不足・週枠消化済みは従来どおり画面内メッセージだけを更新する。
        /// </summary>
        public void Request()
        {
            var opponent = Find(_selectedId);
            if (opponent == null) return;

            var own = NationService.ManagerSchool();
            var week = ManagerService.AbsoluteWeek;
            // シードは「相手校ID＋絶対週」から導く決定論（不変条件#2）。同じ週に同じ相手なら同じ試合になる。
            // 開始時（BeginPracticeMatch）も同じ種を作り直して受諾判定を同じ順で再消費するため、
            // 観戦しても一括消化しても同じ試合になる契約が保たれる。
            var rng = GameSession.PracticeMatchRng(opponent.Id, week);

            var acceptance = ManagerService.Practice.TryAccept(
                ManagerService.Manager, own, opponent, week, rng, OwnTier(own), OpponentRank.Of(opponent));
            _messageIsWarning = !acceptance.Accepted;
            _messageWeek = week;
            switch (acceptance.Rejection)
            {
                case PracticeMatchRejection.AlreadyPlayedThisWeek:
                    _message = "今週の練習試合は消化済みです（週1回まで）。";
                    return;
                case PracticeMatchRejection.InsufficientFunds:
                    _message = "資金が足りません。";
                    return;
                case PracticeMatchRejection.Declined:
                    _message = opponent.Name + " に申込を断られた（受諾見込み "
                               + Percent(acceptance.AcceptChance) + "％）。名声を上げれば格上とも組める。";
                    return;
            }

            // 成立 → 大会戦と同じ導線へ。スタメン設定OK→対戦カード→ホーム経由で MatchLive が始まる。
            _message = "";
            GameSession.Current.EnterPracticeMatchFlow(opponent, week);
            // 最初の1試合なら、スタメン設定の前にホームで采配の説明を読む（issue #1496・公式戦の開始確認の前と同じ流れ）。
            // 読み終えたらホームがスタメン設定へ進める（TutorialService.TakeLineupAfterNovel）。
            if (TutorialService.RaiseBeforePracticeMatch())
            {
                ScreenRouter.Instance?.ShowDeferred("HomeDashboard");
                return;
            }
            ScreenRouter.Instance?.ShowDeferred("LineupSetting");
        }

        private static PracticeOpponentDetail BuildDetail(School s, School own)
        {
            var strength = Profile(s);
            var d = new PracticeOpponentDetail
            {
                Name = s.Name,
                Overall = Tiers.DisplayPoints(strength.Overall),
                TierLetter = Tiers.FromDisplayed(strength.Overall).ToString(),
                AcceptPercent = Percent(ManagerService.Practice.AcceptChance(ManagerService.Manager, own, s, OwnTier(own), OpponentRank.Of(s))),
            };

            // 軸順はチーム総合力パネルと同一（並べて比較できる）。
            Add(d, "打撃力", strength.Batting);
            Add(d, "投手力", strength.Pitching);
            Add(d, "守備力", strength.Defense);
            Add(d, "機動力", strength.Mobility);
            Add(d, "選手層", strength.Depth);
            Add(d, "精神力", strength.Mental);
            return d;
        }

        // 相手校の6指標は実際に戦うチームから（issue #737。一覧の格・総合と詳細とホーム・試合前画面で同じ値）。
        private static TeamStrength Profile(School s) => OpponentRank.ProfileOf(s);

        private static void Add(PracticeOpponentDetail d, string label, double value)
        {
            var pct = (float)Math.Max(0.0, Math.Min(1.0, value / 100.0));
            var grade = Tiers.FromDisplayed(value).ToString();
            d.Factors.Add(new AbilityBar
            {
                Label = label,
                Value = Tiers.DisplayPoints(value),
                Grade = grade,
                Pct = pct,
            });
            d.Radar.Add(new RadarAxis
            {
                Label = label,
                Value01 = pct,
                ValueText = Tiers.DisplayPoints(value).ToString(),
            });
        }

        private static PracticeOpponentRow Row(
            School s, string prefName, KokoSim.Engine.Career.Manager manager, School own,
            PracticeMatchScheduler scheduler) => new PracticeOpponentRow
        {
            SchoolId = s.Id,
            Name = s.Name,
            TierLetter = Tiers.FromDisplayed(Profile(s).Overall).ToString(),
            Overall = Tiers.DisplayPoints(Profile(s).Overall),
            Tradition = TraditionLabel(s.Tradition),
            AcceptPercent = Percent(scheduler.AcceptChance(manager, own, s, OwnTier(own), OpponentRank.Of(s))),
            PrefectureName = prefName,
        };

        // 申込先は県内＋（遠征契約中なら）県外の強豪。選択の解決も同じ2つを見る
        // ＝契約を解いた週に選択が残っていても null になって申込ボタンが落ちるだけで壊れない。
        /// <summary>自校の画面上のランク（点の四捨五入と同じ丸め）。受諾判定・開始時の再判定（GameSession.BeginPracticeMatch）と共通（#3094）。</summary>
        public static Tier OwnTier(School own) => Tiers.FromDisplayed(own.Strength);

        /// <summary>自校の見出し「校名　総合 X（点）」。ランクと点は同じ丸めで揃える（#3094）。</summary>
        internal static string OwnLabelFor(School own)
            => own.Name + "　総合 " + OwnTier(own) + "（" + Tiers.DisplayPoints(own.Strength) + "）";

        private static School Find(int schoolId)
        {
            foreach (var s in NationService.PrefectureSchools)
                if (s.Id == schoolId) return s;
            if (ManagerService.ContractEffects.OutOfPrefectureOpponents)
                foreach (var s in NationService.AwaySchools)
                    if (s.Id == schoolId) return s;
            return null;
        }

        private static int Percent(double p) => (int)Math.Round(p * 100.0);

        private static string TraditionLabel(Tradition t)
        {
            switch (t)
            {
                case Tradition.Storied: return "名門";
                case Tradition.Midlevel: return "中堅";
                default: return "新興";
            }
        }
    }
}
