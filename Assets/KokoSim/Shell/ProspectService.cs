using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 入部予定者の単一ソース（設計書04 §2.1・issue #587）。従来は「年度替わりで新入生がその場で湧く」
    /// だけだったのを、<b>3月に確定（予定者として保持）→ 4月に仮入部（ロスターへ合流）</b>の2段にする。
    ///
    /// <para>生成そのものは <see cref="RosterLifecycle.ConfirmIncoming"/>（＝年度替わりが呼んでいた
    /// <see cref="ProspectGenerator.Intake"/> と同じ入力・同じ乱数消費）で、<b>確定を前に倒すだけ</b>。
    /// 人数の抽選規則も才能の配り方も変えていないので、同じ母種なら同じ新入生が来る。</para>
    ///
    /// <para>監督に見えるのは <see cref="IncomingClass.Reports"/> の見立てだけで、実能力は入部するまで
    /// 分からない。見立ての抽選は<b>生成とは別ストリーム</b>で引く（不変条件#2）＝スカウト網の段を
    /// 変えても、来る選手そのものは1ビットも動かない（動くのは「どこまで見えるか」だけ）。</para>
    /// </summary>
    public static class ProspectService
    {
        /// <summary>予定者の生成に使う決定論ストリーム（<see cref="RosterService.YearRolloverStream"/> と同一）。
        /// 年度替わりでその場生成していた頃と<b>同じ乱数源</b>を使う＝確定を前に倒しても新入生は変わらない。</summary>
        // （実体は RosterService 側の単一ソースを使う。ここでは別に持たない。）

        /// <summary>見立て（下見）の抽選に使う独立ストリーム。生成列を乱さないため専用IDを持つ。</summary>
        private const ulong SurveyStream = 0x5587_0000UL;

        /// <summary>口説き落とした候補の見立ての引き直し用ストリーム（issue #2484）。</summary>
        private const ulong RecruitSurveyStream = 0x5587_0001UL;

        /// <summary>差し替えのあと自動の子の下の名前を引き直す専用ストリーム（issue #3001）。</summary>
        private const ulong RecruitNameStream = 0x5587_0002UL;

        private static readonly ProspectScoutingCoefficients ScoutCoeff = new ProspectScoutingCoefficients();
        private static readonly TeamStrengthCoefficients StrengthCoeff = new TeamStrengthCoefficients();

        /// <summary>
        /// いま抱えている学年1つぶん。null＝まだ一度も3月を跨いでいない。4月に合流した後も
        /// <see cref="IncomingClass.Joined"/> を立てたまま残り、「事前にどう見えていたか」を次の3月まで見せる。
        /// </summary>
        public static IncomingClass Current { get; private set; }

        /// <summary>確定済みでまだ入部していない予定者が居るか（スカウト画面の主表示の切り替え）。</summary>
        public static bool HasPending => Current != null && !Current.Joined;

        /// <summary>
        /// 3月の確定フック（<see cref="SeasonCalendar.IsProspectConfirmWeek"/> の週に呼ぶ）。
        /// すでに同じ年度ぶんを確定していれば何もしない＝冪等（週を巻き戻して再入場しても二重に引かない）。
        /// </summary>
        /// <param name="joinYearIndex">合流する年度（＝確定した年度の翌年度）。</param>
        /// <returns>この呼び出しで新たに確定したら true。</returns>
        public static bool Confirm(int joinYearIndex)
        {
            if (Current != null && Current.YearIndex == joinYearIndex) return false;

            var coefficients = new RosterCoefficients();
            var players = RosterLifecycle.ConfirmIncoming(
                RosterService.Roster, joinYearIndex, coefficients,
                RosterService.YearRng(joinYearIndex), talentCenter: RosterService.TalentCenter());

            // 事前開示精度は年契約「スカウト網」の段（design-04 §2.1 効果2）。確定した時点の段で焼き、
            // 後から契約を上げても「もう見た予定者」の見え方は変わらない（＝毎年3月に効く投資）。
            // 監督の育成眼は見立ての精度に上乗せする（設計書04 §1.1）。画面の「契約の有無」に使う Disclosure には混ぜない。
            var disclosure = ManagerService.ContractEffects.ProspectDisclosure;
            var surveyDisclosure = ProspectScouting.EffectiveDisclosure(
                disclosure, ManagerService.Manager.TalentEye, ScoutCoeff);
            var reports = ProspectScouting.Survey(
                players, surveyDisclosure, StrengthCoeff, ScoutCoeff,
                new Xoshiro256Random(GameSeed.Master ^ (SurveyStream ^ (ulong)joinYearIndex)));

            Current = new IncomingClass
            {
                YearIndex = joinYearIndex,
                Disclosure = disclosure,
                Players = new List<DevelopingPlayer>(players),
                Reports = reports,
            };
            return true;
        }

        /// <summary>
        /// スカウトに成功した候補を入部予定者へ<b>差し替える</b>（設計書04 §2.4・issue #867）。
        /// 入部の総数は受動枠の抽選どおり（名声で増やさない＝オーナー決定）なので、<b>追加しない</b>。
        /// 成功した人数ぶんだけ受動枠の末尾（自動の子）を外し、代わりにスカウトした本人を足す
        /// ＝口説き損ねた分は通常どおり自動の子が残る（「失敗しても人数は詰まらない」）。
        /// <b>選手を作り直さない</b>＝秋のリストで見ていた本人がそのまま4月に入部する。
        /// 確定済み（未合流）の学年が無い／すでに合流済みなら何もしない。
        /// </summary>
        public static void AbsorbScouted(IReadOnlyList<ScoutCandidate> won)
        {
            if (Current == null || Current.Joined || won == null || won.Count == 0) return;
            var n = System.Math.Min(won.Count, Current.Players.Count);
            if (n > 0)
            {
                Current.Players.RemoveRange(Current.Players.Count - n, n);
                Current.Reports.RemoveRange(Current.Reports.Count - n, n);
            }
            // 段1の候補は4分野の見立てを持たない＝契約の開示で引き直す（issue #2484）。専用ストリーム。
            var surveyDisclosure = ProspectScouting.EffectiveDisclosure(
                Current.Disclosure, ManagerService.Manager.TalentEye, ScoutCoeff);
            var rng = new Xoshiro256Random(GameSeed.Master ^ (RecruitSurveyStream ^ (ulong)Current.YearIndex));
            for (var i = 0; i < n; i++)
            {
                var c = won[i];
                var r = ProspectScouting.FromRecruit(c.Player, c.Report, surveyDisclosure, StrengthCoeff, ScoutCoeff, rng);
                r.Recruited = true;   // 受動枠で降ってきた子と区別して見せる（能力には影響しない）
                Current.Players.Add(c.Player);
                Current.Reports.Add(r);
            }
            // 同じ年の新入生（自動の子）の下の名前が、在籍部員やスカウトで入る子と被っていたら自動の子の側を引き直す（issue #3001）。
            // 候補の名前は秋から画面に出ているので動かさない。名前は専用ストリーム＝能力は動かない。
            ProspectGenerator.AvoidGivenNameClashes(
                Current.Players, Current.Reports, Current.Players.Count - n,
                ScoutService.SurvivorNames(),
                new Xoshiro256Random(GameSeed.Master ^ (RecruitNameStream ^ (ulong)Current.YearIndex)));
        }

        /// <summary>
        /// 4月の合流で取り出す（<see cref="RosterService.AdvanceYear"/> から呼ぶ）。年度が違う／すでに合流済み
        /// ／そもそも確定していない場合は null を返し、呼び出し側は従来どおりその場生成へ落ちる。
        /// </summary>
        public static IReadOnlyList<DevelopingPlayer> TakeFor(int joinYearIndex)
        {
            if (Current == null || Current.Joined || Current.YearIndex != joinYearIndex) return null;
            return Current.Players;
        }

        /// <summary>合流の後始末（見立てへ安定IDを写し、選手の実体を手放す）。</summary>
        public static void MarkJoined(IReadOnlyList<DevelopingPlayer> joined)
        {
            if (Current == null || Current.Joined) return;
            Current.MarkJoined(joined);
        }

        /// <summary>セーブ保存。</summary>
        public static void Capture(KokoSim.Engine.Saves.SaveState s) { s.Incoming = Current; }

        /// <summary>セーブ復元（v4 以前は null＝予定者を持たない進行）。</summary>
        public static void Restore(KokoSim.Engine.Saves.SaveState s) { Current = s.Incoming; }

        /// <summary>新規ゲームの完全リセット。</summary>
        public static void Reset() { Current = null; }
    }
}
