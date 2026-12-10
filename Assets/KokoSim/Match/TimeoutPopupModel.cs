using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// タイム（試合中の中断ポップアップ）の ViewModel。表示する値だけを持つ＝View は詰め替えず描くだけ。
    /// 値は MatchLiveController がエンジンの観測（<c>LiveAtBat</c> / <c>MatchLiveSnapshot</c> /
    /// <c>MatchProgression</c> の伝令）と Shell の単一ソース（通算成績・調子の誤認）から集めて <see cref="Build"/> へ渡す。
    /// 規則（伝令の枠など）はここで決めない＝エンジンから受け取った値をそのまま並べる。
    /// </summary>
    public sealed class TimeoutPopupModel
    {
        /// <summary>対戦欄の1行（打者／投手）。</summary>
        public sealed class PlayerLine
        {
            /// <summary>背番号（空＝番号なし）。</summary>
            public string Number = "";
            public string Name = "";
            /// <summary>「1番 三塁」（打者）／空（投手）。学年と投打は <see cref="Grade"/>・<see cref="Hand"/> で別に出す。</summary>
            public string Detail = "";
            /// <summary>学年（0＝不明）。学年チップで出す。</summary>
            public int Grade;
            /// <summary>投打（「右投左打」）。</summary>
            public string Hand = "";
            /// <summary>右端の成績（打者＝打率・本、投手＝球数）。</summary>
            public IReadOnlyList<(string Label, string Value)> Stats = new List<(string, string)>();
            public Condition Condition = Condition.Normal;
            /// <summary>調子が推定（相手校＝監督の目で見た値）か。</summary>
            public bool ConditionEstimated;
        }

        // ── 状況欄 ──
        public int Inning;
        public bool IsTop;
        /// <summary>アウト数（0〜2）。</summary>
        public int Outs;
        public bool OnFirst, OnSecond, OnThird;
        public string AwayName = "", HomeName = "";
        public int AwayScore, HomeScore;
        public bool ManagerIsAway;

        /// <summary>自校がいま攻撃中か（false＝守備中）。</summary>
        public bool ManagerOnOffense;

        // ── 対戦欄（null＝打席の切れ目で対戦がまだ無い） ──
        public PlayerLine Batter;
        public PlayerLine Pitcher;

        // ── 伝令 ──
        /// <summary>いまの回の伝令の枠（規定回3・延長1。エンジンの <c>TimeoutsPerPeriod</c>）。</summary>
        public int TimeoutCap = 3;
        public int OffenseTimeoutsLeft, DefenseTimeoutsLeft;
        /// <summary>「伝令を送る」を押せるか（残り・解決中・この中断で送信済みをまとめた結果）。</summary>
        public bool TimeoutEnabled;
        /// <summary>この中断で既に伝令を送ったか。</summary>
        public bool TimeoutSent;

        /// <summary>「申告敬遠」を出すか（自校が守備のときだけ）。</summary>
        public bool IntentionalWalkVisible;
        /// <summary>「申告敬遠」を押せるか（打席の途中で、次の1球を投げる前）。伝令の回数とは無関係。</summary>
        public bool IntentionalWalkEnabled;

        /// <summary>選手交代・選手能力・スキップを押せるか（打席の解決中は伏せる）。</summary>
        public bool ActionsEnabled = true;

        /// <summary>いまの攻守の伝令の残り。</summary>
        public int CurrentTimeoutsLeft => ManagerOnOffense ? OffenseTimeoutsLeft : DefenseTimeoutsLeft;
        /// <summary>もう一方（使えない側）の伝令の残り。</summary>
        public int OtherTimeoutsLeft => ManagerOnOffense ? DefenseTimeoutsLeft : OffenseTimeoutsLeft;

        /// <summary>打者行の詳細「1番 三塁」。0・不明の項目は飛ばす。</summary>
        public static string BatterDetail(int order, FieldPosition position)
        {
            var head = new List<string>();
            if (order >= 1) head.Add(order + "番");
            var pos = MatchLiveStatsProvider.PosJp(position);
            if (pos.Length > 0) head.Add(pos);
            return string.Join(" ", head);
        }

        /// <summary>投打の表記「右投右打」。投法（オーバースロー等）は出さない（issue #2248・オーナー決定 2026-12-10）。</summary>
        public static string HandText(Handedness throws, Handedness bats) => HandednessLabels.Combined(throws, bats);
    }
}
