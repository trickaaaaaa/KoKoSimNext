using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>訪問の結果（画面へ返す理由付きの返事）。</summary>
    public enum VisitResult
    {
        /// <summary>訪問できた（争奪戦は起きなかった）。</summary>
        Visited,
        /// <summary>訪問できたが、競合校が動いた（争奪戦）。</summary>
        VisitedWithRivalMove,
        /// <summary>いまは訪問できない時期（秋〜冬の外）。</summary>
        OutOfSeason,
        /// <summary>枠が埋まっている（他の対象を外さないと追加できない）。</summary>
        SlotsFull,
        /// <summary>部費が足りない。</summary>
        NotEnoughFunds,
    }

    /// <summary>
    /// スカウト（設計書04 §2.4・issue #867）の単一ソース。年契約「スカウト網」の段が枠数と見立ての段を兼ね、
    /// 秋に候補リストが出て、秋〜冬に訪問を重ね、<b>3月の確定週に成否が決まる</b>。
    /// 成功した候補は受動枠の自動の子と差し替わる（<see cref="ProspectService.AbsorbScouted"/>）。
    ///
    /// <para>乱数は<b>受動枠とは別のストリーム</b>で引く（不変条件#2）＝スカウトを何回試しても
    /// 毎年の新入生は1ビットも動かない。ロジックの実体は engine の <see cref="ScoutModel"/>。</para>
    ///
    /// <para>旧 <c>RecruitService</c>（寮で解禁の能動勧誘・issue #588）を置き換える。</para>
    /// </summary>
    public static class ScoutService
    {
        private const ulong VisitStream = 0x5589_0000UL;
        private const ulong PromiseStream = 0x558B_0000_0000_0000UL;

        private static readonly ScoutCoefficients Coeff = new ScoutCoefficients();
        private static readonly TeamStrengthCoefficients StrengthCoeff = new TeamStrengthCoefficients();
        private static readonly SeasonCalendar Calendar = new SeasonCalendar();

        /// <summary>いま抱えているスカウトの状態。null＝未契約／まだ秋を跨いでいない。</summary>
        public static ScoutingState Current { get; private set; }

        /// <summary>探す分野（次のリスト生成に使う。いつでも変えられる＝生成時に凍結）。</summary>
        public static ScoutField SelectedField { get; set; } = ScoutField.Omakase;

        /// <summary>
        /// 探す分野を選べるか。今年ぶんの候補リスト（合流年度＝今年度＋1）が出ると凍結される。
        /// 前年度のリストが残っているだけなら選べる（リストの有無でなく年度で見る）。
        /// </summary>
        public static bool FieldChoosable => ScoutMilestones.CanChooseField(Current, GameClock.YearIndex);

        /// <summary>解禁されている枠数（スカウト網の契約段から。0＝スカウトできない）。</summary>
        public static int Slots => ManagerService.ContractEffects.ScoutSlots;

        /// <summary>スカウト網の契約段（0〜3）。</summary>
        public static int Level => ManagerService.Contracts.LevelOf("scouting");

        /// <summary>いま訪問できる時期か（秋〜冬）。</summary>
        public static bool InSeason => Calendar.IsRecruitingSeason(GameClock.Week);

        /// <summary>
        /// いま訪問できるか。時期（秋〜冬）に加えて、決着済みの前年度のリストが残っているだけの間
        /// （新しいリストが出ない＝未契約など）は訪問できない（issue #1249）。
        /// </summary>
        public static bool CanVisit => InSeason && Current != null && !Current.Resolved;

        /// <summary>係数（画面が費用を出すために読む）。</summary>
        public static ScoutCoefficients Coefficients => Coeff;

        /// <summary>
        /// 秋のリスト生成フック（<see cref="SeasonCalendar.IsRecruitListWeek"/> の週に呼ぶ）。
        /// 未契約（枠0）なら何もしない。同じ年度ぶんを作り直さない＝冪等。
        /// </summary>
        /// <param name="joinYearIndex">合流する年度（＝入部予定者と同じ年度）。</param>
        /// <returns>この呼び出しで新たにリストが出たら true。</returns>
        public static bool BuildList(int joinYearIndex)
        {
            var slots = Slots;
            if (slots <= 0) return false;
            if (Current != null && Current.YearIndex == joinYearIndex) return false;

            var rng = new Xoshiro256Random(GameSeed.Master ^ (YearStreams.ScoutList ^ (ulong)joinYearIndex));
            Current = ScoutModel.BuildCandidates(
                joinYearIndex, SelectedField, Level, slots, NationService.PrefectureId, HomeTier(),
                RosterService.TalentCenterFromFameOnly(), ManagerService.ContractEffects.ScoutTalentAdd,
                new RosterCoefficients(), Coeff, StrengthCoeff, rng,
                existingNames: SurvivorNames());
            return true;
        }

        /// <summary>
        /// 1回訪問する。まだ対象にしていなければ、枠に空きがある限り<b>自動で対象にする</b>
        /// （画面のボタンは1つだけ・オーナー決定のワイヤー案A）。距離に応じた費用を部費から引き、
        /// 確率で争奪戦を起こす。引き落としは<b>ここだけ</b>が持つ（engine は金庫を持たない）。払えないときは何も変えない。
        /// </summary>
        public static VisitResult Visit(int index)
        {
            var outcome = ScoutModel.TryVisit(
                Current, index, InSeason, ManagerService.Manager.Funds, Coeff, GameSeed.Master ^ VisitStream, out var cost);
            if (cost > 0.0) ManagerService.Manager.Funds -= cost;
            // 訪問が成立したら、その時点の手応えを候補へ残す（争奪戦で競合校が動いた後の値）。
            if (outcome == ScoutVisitOutcome.Visited || outcome == ScoutVisitOutcome.VisitedWithRivalMove)
            {
                SaveGameIO.MarkProgress();   // 日も週も進まない進行（issue #2934）
                var p = At(index);
                UpdateResponse(p);
                AskPromise(p, index);
            }
            switch (outcome)
            {
                case ScoutVisitOutcome.Visited: return VisitResult.Visited;
                case ScoutVisitOutcome.VisitedWithRivalMove: return VisitResult.VisitedWithRivalMove;
                case ScoutVisitOutcome.SlotsFull: return VisitResult.SlotsFull;
                case ScoutVisitOutcome.NotEnoughFunds: return VisitResult.NotEnoughFunds;
                default: return VisitResult.OutOfSeason;
            }
        }

        private static void UpdateResponse(ScoutCandidate p)
            => ScoutModel.UpdateResponse(
                p, ManagerService.Manager.Fame, HomeTier(), HasDorm, RosterService.Active, StrengthCoeff, Coeff);

        /// <summary>
        /// 訪問のとき、たまに入部の条件を出してくる（設計書04 §2.4・候補1人につき一度きり）。出たらスカウトとの会話を積み、
        /// ホームで読んで返事をしたらスカウト画面の同じ候補へ戻る。乱数は訪問と同じ鍵の別ストリーム
        /// ＝訪問の順番・保存/読み直しで結果が変わらない。
        /// </summary>
        private static void AskPromise(ScoutCandidate p, int index)
        {
            var rng = new Xoshiro256Random(
                GameSeed.Master ^ PromiseStream ^ ScoutModel.VisitStreamKey(Current.YearIndex, index, p.Visits));
            var roster = RosterService.Active;
            var asked = ScoutPromises.TryAsk(
                p, roster, HasDorm, ScoutPromises.Taken(roster, Current, p), StrengthCoeff, Coeff, rng);
            if (asked == ScoutPromiseKind.None) return;
            if (!ScoutPromiseService.Raise(p, () => UpdateResponse(p))) return;
            NavigatePending = true;
            _returnSelection = index;
        }

        private static int _returnSelection = -1;

        /// <summary>条件の会話から戻ったとき、同じ候補を選び直すための添字（無ければ -1）。読んだら下ろす。</summary>
        public static int TakeReturnSelection()
        {
            var was = _returnSelection;
            _returnSelection = -1;
            return was;
        }

        // ── 節目の強制イベント（issue #1035。判定は engine の ScoutMilestones に1箇所） ──

        /// <summary>節目の会話を読み終えたらスカウト画面へ移る待ち（ホームが会話の消化後に見る）。</summary>
        public static bool NavigatePending { get; private set; }


        /// <summary>
        /// 新チーム発足の流れ（引退→主将指名→背番号決定）が終わった直後に呼ぶ。スカウトの一年の入口の会話
        /// （①スカウト網の契約 → ②探す分野・<see cref="ScoutPitchService"/>）を積む。未契約の学校にも聞く（issue #1064）。
        /// 会話の中で決めて終わる＝読み終えてもスカウト画面へは移らない。
        /// </summary>
        public static void RaiseAfterNewTeamStarted()
        {
            var ever = HasEverContracted;
            var m = ScoutMilestones.AfterNewTeamStarted(Calendar, GameClock.Week, GameClock.YearIndex, Current, ever);
            if (m == ScoutMilestone.None)
            {
                // 一度も契約していない学校には強制の入口を出さない（issue #1594）。説明だけは同じ時期に読ませる＝契約はスカウト画面から。
                if (!ever && CanContractNow) TutorialService.Raise(KokoSim.Engine.Career.TutorialScene.Scouting);
                return;
            }
            SelectedField = ScoutField.Omakase;   // 選ばずに閉じたらお任せ（前年の選択を引きずらない）
            // 初めてのスカウトの時期: スカウトと新入生の説明（issue #1496）。契約の会話より先に読む。
            TutorialService.Raise(KokoSim.Engine.Career.TutorialScene.Scouting);
            ScoutPitchService.Raise();
        }

        /// <summary>この学校でスカウト網を一度でも契約したことがあるか（転任で新しい学校に移ると戻る・issue #1594）。</summary>
        public static bool HasEverContracted => ManagerService.Contracts.HasEverContracted(ScoutPitch.ContractId);

        /// <summary>スカウト画面の「スカウトと契約する」を出せるか（未契約で、今年ぶんの候補リストが生成される前）。</summary>
        public static bool CanContractNow => ScoutMilestones.CanContractNow(Calendar, GameClock.Week, Slots);

        /// <summary>ホームの通知フィードに契約の案内を出す時期か。</summary>
        public static bool ContractHintVisible
            => ScoutMilestones.ShowContractHint(Calendar, GameClock.Week, Slots, HasEverContracted);

        /// <summary>
        /// スカウト画面の「スカウトと契約する」を押した。既存の契約→分野の会話を積み、読み終えたらスカウト画面へ戻る
        /// （issue #1594）。積めなかったら false。
        /// </summary>
        public static bool RaiseContractFromScreen()
        {
            if (!CanContractNow) return false;
            SelectedField = ScoutField.Omakase;
            if (!ScoutPitchService.Raise()) return false;
            NavigatePending = true;
            return true;
        }

        /// <summary>週に入った直後（候補リスト生成の後）に呼ぶ。リスト到着・念押しの会話を積む。</summary>
        public static void RaiseForWeek()
        {
            var m = ScoutMilestones.AtWeek(Calendar, GameClock.Week, GameClock.YearIndex, Slots, Current);
            if (m != ScoutMilestone.None) Raise(m);
        }

        private static void Raise(ScoutMilestone m)
        {
            var id = ScoutMilestones.EventId(m);
            // 表に無いイベントで待ちだけ立てると、ホームが消化できず回送が居座る＝先に存在を確かめる。
            if (id == null || EventService.Scheduler.Find(id) == null) return;
            EventService.PushMilestone(id);
            NavigatePending = true;
        }

        /// <summary>待ちを下ろして、スカウト画面へ移ってよいか返す（ホームが会話を読み終えたとき呼ぶ）。</summary>
        public static bool TakeNavigation()
        {
            var was = NavigatePending;
            NavigatePending = false;
            return was;
        }

        /// <summary>訪問1回の費用[万円]。</summary>
        public static double VisitCost(int index)
        {
            var p = At(index);
            return p == null ? 0.0 : ScoutModel.VisitCost(p.Distance, Coeff);
        }

        /// <summary>入部時に在籍している部員（1・2年）の氏名。下の名前の重複よけに渡す（issue #3001）。</summary>
        internal static List<string> SurvivorNames()
        {
            var names = new List<string>();
            foreach (var p in RosterService.Roster) if (p.Grade <= 2) names.Add(p.Name);
            return names;
        }

        /// <summary>
        /// 3月の判定（入部予定者の確定と同じ週）。成功した候補を<b>受動枠の自動の子と差し替える</b>。
        /// <see cref="ProspectService.Confirm"/> の<b>後</b>に呼ぶこと（受動枠の器ができてから差し替える）。
        /// </summary>
        /// <returns>スカウトに成功した人数。</returns>
        public static int Resolve(int joinYearIndex)
        {
            if (Current == null || Current.Resolved || Current.YearIndex != joinYearIndex) return 0;

            var rng = new Xoshiro256Random(GameSeed.Master ^ (YearStreams.ScoutResolve ^ (ulong)joinYearIndex));
            var won = ScoutModel.Resolve(
                Current, ManagerService.Manager.Fame, HomeTier(), HasDorm, RosterService.Active, StrengthCoeff, Coeff, rng);

            var list = new List<ScoutCandidate>(won);
            ProspectService.AbsorbScouted(list);
            return list.Count;
        }

        /// <summary>
        /// 今年入った部員 <paramref name="p"/> が、スカウトで来た子ならその候補（出身・訪問・寸評・約束）。違えば null。
        /// 候補の本人はセーブを挟むと名簿の本人と別の実体になるので、見立てに写した安定IDで引く。スカウトで入った子は
        /// 見立ての末尾に、口説き落とした順で並んでいる（<see cref="ProspectService.AbsorbScouted"/>）。
        /// 記録は次の秋のリストが出るまで残る。
        /// </summary>
        public static ScoutCandidate JoinedCandidateOf(DevelopingPlayer p)
        {
            var cls = ProspectService.Current;
            if (p == null || cls == null || !cls.Joined || Current == null || Current.YearIndex != cls.YearIndex) return null;
            var nth = -1;
            foreach (var r in cls.Reports)
            {
                if (!r.Recruited) continue;
                nth++;
                if (r.PlayerId != p.Id || r.Name != p.Name) continue;
                foreach (var c in Current.Candidates)
                    if (c.Succeeded && nth-- == 0) return c.Player.Name == p.Name ? c : null;
                return null;
            }
            return null;
        }

        /// <summary>寮を持っているか（距離の減点が和らぐ）。</summary>
        public static bool HasDorm => ManagerService.Facilities.LevelOf("dorm") > 0;

        /// <summary>自校の格（競合校の格と比べる基準）。</summary>
        private static Tier HomeTier() => Tiers.FromStrength(TeamOverall.Of(RosterService.Active));

        private static ScoutCandidate At(int index)
            => Current != null && index >= 0 && index < Current.Candidates.Count ? Current.Candidates[index] : null;

        /// <summary>セーブ保存。</summary>
        public static void Capture(KokoSim.Engine.Saves.SaveState s)
        {
            s.Scouting = Current;
            s.ScoutFieldSelection = SelectedField;
        }

        /// <summary>セーブ復元（旧セーブは null／おまかせ で補われる）。</summary>
        public static void Restore(KokoSim.Engine.Saves.SaveState s)
        {
            Current = s.Scouting;
            SelectedField = s.ScoutFieldSelection;
            NavigatePending = false; _returnSelection = -1;
            ScoutPromiseTracker.Reset();
        }

        /// <summary>新規ゲームの完全リセット。</summary>
        public static void Reset()
        {
            Current = null;
            SelectedField = ScoutField.Omakase;
            NavigatePending = false; _returnSelection = -1;
            ScoutPromiseTracker.Reset();
        }
    }
}
