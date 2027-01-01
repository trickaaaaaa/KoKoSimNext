// ViewModel層（設計書06 §1: エンジン→ViewModel→UXML）。UnityEngine 非依存に保つ。
using System.Collections.Generic;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;

namespace KokoSim.Unity.Shell
{
    /// <summary>監督オファーの学校1校（今の学校か、打診の来た学校）。</summary>
    public sealed class TransferOfferRow
    {
        /// <summary>null＝今の学校（残留）。それ以外は <see cref="TransferCandidate.SchoolId"/>。</summary>
        public int? SchoolId;
        public string SchoolName = "";
        public string PrefectureName = "";
        /// <summary>6つの力と総合。いまの部員から出す（よその学校も、転任すれば引き継ぐ部員そのもの）。</summary>
        public TeamStrength Profile;
        /// <summary>甲子園に出た回数（「春1回・夏2回」「なし」）。</summary>
        public string Koshien = "";
        /// <summary>最後に甲子園へ出た大会（「2027年の夏」）。出たことが無ければ「なし」。</summary>
        public string LastKoshien = "";
        /// <summary>部員の数。</summary>
        public int Players;

        public int Overall => Tiers.DisplayPoints(Profile.Overall);
        public string TierLetter => Tiers.FromDisplayed(Profile.Overall).ToString();
    }

    /// <summary>監督オファー画面に表示する一式（スナップショット）。</summary>
    public sealed class TransferOfferView
    {
        public string Headline = "";
        public string Lead = "";
        /// <summary>残留を選べるか（強制転任は不可＝拒否できない, 設計書04 §1.3）。</summary>
        public bool CanStay;
        /// <summary>今の学校に残るボタンの文字。教員への就任の誘いでは「教員のままでいる」（issue #3630）。</summary>
        public string StayLabel = "残る";
        /// <summary>今の学校。</summary>
        public TransferOfferRow Current;
        /// <summary>打診の来た学校。</summary>
        public List<TransferOfferRow> Offers = new List<TransferOfferRow>();
    }

    /// <summary>
    /// 監督の転任判定（設計書04 §1.3）の実ゲーム導線。年度末フック（<see cref="ManagerService.ApplyYearlyGrowth"/>）
    /// から開き、プレイヤーが赴任先（or 残留）を選んで閉じる。<see cref="NewTeamService"/> と同じ
    /// 「セッション静的・UnityEngine非依存・Pending待ちをホームが拾う」作法。
    /// </summary>
    public static class ManagerTransferService
    {
        /// <summary>選択待ちか（オファー画面を出す条件）。</summary>
        public static bool Pending { get; private set; }

        private static TransferEventKind _kind = TransferEventKind.None;
        private static readonly KokoSim.Engine.Season.SeasonCalendar SeasonCalendarInstance =
            new KokoSim.Engine.Season.SeasonCalendar();
        private static List<TransferCandidate> _candidates = new List<TransferCandidate>();
        /// <summary>選ぶ画面の前の校長との会話（issue #3630）を出したか。セーブにも載せる＝読み直しても二重に出ない。</summary>
        private static bool _talked;

        /// <summary>年度末の転任判定フックから呼ぶ。Kind=None（残留・オファーなし）なら何もしない。</summary>
        internal static void Open(TransferResult result)
        {
            if (result.Kind == TransferEventKind.None) return;
            _kind = result.Kind;
            _candidates = new List<TransferCandidate>(result.Candidates);
            _talked = false;
            Pending = true;
        }

        /// <summary>
        /// 選ぶ画面の前の校長との会話を、まだなら会話の列の先頭へ積む（issue #3630）。積んだら true＝先に会話を読ませる。
        /// 会話は判定のとき（<see cref="Open"/>）でなく画面を出す直前に積む: 先に積むと、間に入る年度のまとめより前に読むことになる。
        /// </summary>
        public static bool RaiseTalk()
        {
            if (!Pending || _talked) return false;
            _talked = true;
            var id = TransferTalk.EventIdOf(_kind, ManagerService.Manager.KoshienAppearances, ManagerService.Coefficients);
            if (id == null) return false;
            var from = EventService.Mark();
            EventService.PushUncapped(id, null, null, GameClock.YearIndex);
            var raised = EventService.Mark() > from;   // 文が読めないとき（events.yaml に無い）は、会話なしで画面へ進む
            EventService.MoveToFront(from);
            return raised;
        }

        /// <summary>校長との会話がまだ読み終わっていないか（途中で別の画面へ移って戻ったときも、続きから読ませる）。</summary>
        public static bool TalkWaiting
        {
            get
            {
                if (!Pending || EventService.Peek() is not { } e) return false;
                foreach (var id in TransferTalk.AllEventIds) if (id == e.Id) return true;
                return false;
            }
        }

        /// <summary>テスト・リセット用（新規ゲームの完全リセットも兼ねる）。</summary>
        public static void Clear()
        {
            Pending = false;
            _kind = TransferEventKind.None;
            _candidates.Clear();
            _talked = false;
        }

        /// <summary>セーブ保存: 選択待ちの種別と候補を DTO へ写す。</summary>
        public static void Capture(KokoSim.Engine.Saves.SaveState s)
        {
            s.ManagerTransferPending = Pending;
            s.ManagerTransferKind = (int)_kind;
            s.ManagerTransferCandidates = new List<TransferCandidate>(_candidates);
            s.ManagerTransferTalked = _talked;
        }

        /// <summary>セーブ復元: 選択待ちの種別と候補を据える。</summary>
        public static void Restore(KokoSim.Engine.Saves.SaveState s)
        {
            Pending = s.ManagerTransferPending;
            _kind = (TransferEventKind)s.ManagerTransferKind;
            _candidates = new List<TransferCandidate>(s.ManagerTransferCandidates);
            _talked = s.ManagerTransferTalked;
        }

        public static TransferOfferView BuildView()
        {
            var view = new TransferOfferView { CanStay = _kind != TransferEventKind.ForcedTransfer };
            switch (_kind)
            {
                case TransferEventKind.ForcedTransfer:
                    view.Headline = "強制転任";
                    view.Lead = "今年度をもって転任が決まりました。新しい赴任先です。";
                    break;
                case TransferEventKind.TeacherInvited:
                    view.Headline = "監督就任の誘い";
                    view.Lead = "ほかの県の学校から、監督就任の誘いが届いています。教員のまま、今の学校に残ることもできます。";
                    view.StayLabel = "教員のままでいる";
                    break;
                default:
                    view.Headline = "監督オファー";
                    view.Lead = "他校から監督就任の打診が届いています。今の学校に残ることもできます。";
                    break;
            }

            var own = RosterService.Active;
            view.Current = Row(NationService.ManagerSchoolId, NationService.ManagerSchoolDisplayName, NationService.PrefectureId,
                TeamStrengthProfile.Compute(own, TeamStrengthCoeff.Default), own.Count);
            view.Current.SchoolId = null;

            foreach (var c in _candidates)
            {
                var school = NationService.SchoolById(c.SchoolId);
                if (school == null) continue;
                // 転任すると引き継ぐ部員そのものから出す＝ここで見た総合が、転任した後の上の帯のチーム総合と同じになる
                // （対戦相手としての総合 OpponentRank は、試合に出る布陣から出すので数点ずれる）。
                var arriving = TransferRosterConversion.ToManagerRoster(
                    NationService.Rosters.PeekRoster(school, GameClock.YearIndex), 1, GameSeed.Master).Players;
                // 候補はオファーの時点の校名を持っている＝その後の改名（issue #946）を ID から引き直す。
                view.Offers.Add(Row(c.SchoolId, NationService.DisplayName(c.SchoolId, c.SchoolName), c.PrefectureId,
                    TeamStrengthProfile.Compute(arriving, TeamStrengthCoeff.Default), arriving.Count));
            }
            return view;
        }

        private static TransferOfferRow Row(int schoolId, string name, int prefectureId, TeamStrength profile, int players)
        {
            var record = GameSession.Current.Records.For(schoolId);
            return new TransferOfferRow
            {
                SchoolId = schoolId,
                SchoolName = name,
                PrefectureName = NationService.PrefectureName(prefectureId),
                Profile = profile,
                Koshien = KoshienText(record.SpringAppearances, record.SummerAppearances),
                LastKoshien = LastKoshienText(record.LastSpringYear, record.LastSummerYear),
                Players = players,
            };
        }

        internal static string KoshienText(int spring, int summer)
        {
            var parts = new List<string>();
            if (spring > 0) parts.Add("春" + spring + "回");
            if (summer > 0) parts.Add("夏" + summer + "回");
            return parts.Count == 0 ? "なし" : string.Join("・", parts);
        }

        internal static string LastKoshienText(int? springYear, int? summerYear)
        {
            if (springYear == null && summerYear == null) return "なし";
            // 同じ年なら、春より夏が後
            return summerYear >= (springYear ?? int.MinValue) ? summerYear + "年の夏" : springYear + "年の春";
        }

        /// <summary>
        /// 選択を確定する。<paramref name="schoolId"/>=null は残留（強制転任では不可＝false を返す）。
        /// 転任を選ぶと: 信頼度リセット・施設を置いていく・部員は学校に残る（旧校は AI校として全国に残り、
        /// 転任先 AI校の部員を引き継ぐ。issue #641）・自校の同定を更新する。通算成績と配色も学校に付いて回る
        /// （旧校へ置いていき、転任先のものを引き継ぐ。issue #1261）。
        /// 部費は一部だけ持ち越し（<c>TransferFundsCarryOverRatio</c>・残りは前の学校に残る）、
        /// 名声・指導力・采配・育成眼は監督個人の実績として持ち越す（触らない）。
        /// </summary>
        public static bool Confirm(int? schoolId)
        {
            if (!Pending) return false;

            if (schoolId == null)
            {
                if (_kind == TransferEventKind.ForcedTransfer) return false;
                ManagerTransferModel.ApplyDecision(ManagerService.Manager, _kind, transferred: false, ManagerService.Coefficients);
                Clear();
                return true;
            }

            TransferCandidate target = null;
            foreach (var c in _candidates) if (c.SchoolId == schoolId.Value) { target = c; break; }
            if (target == null) return false;

            // 転任は NationService.TransferManager で NationRosters を直接書き換える＝裏の全シム
            // （同じロスターを読む全国裏試合・予選成績の打ち直し等）の完了を先に待つ（issue #1226）。
            BackgroundSims.EnsureAllCompleted();

            // 歴任校の記録（issue #980）。転任先へ切り替える前に、旧校ぶんの在任区間・校名・戦績を確定して
            // 台帳へ積み、次の赴任の就任年度（退任年度+1）も同時に確定する（通算戦績バケットは転任をまたいでも
            // 単一＝校ID固定・issue #641 の方式なので、ここで基準値からの差分として切り出す）。
            // 退任年度は「いつ確定したか」で決まる: 通常は3月の総括週（週46）に ApplyYearlyGrowth(YearIndex) の
            // 中で開き、その週のうちに確定する＝YearIndex がまだ終わる年度。年度替わり側で開いた取りこぼし経路や、
            // 選ばないまま4月を越えた場合は YearIndex が繰り上がっている＝その前年度（夜間レビュー #1013）。
            var departingSchoolName = NationService.ManagerSchoolDisplayName;
            var departingStartYearIndex = GameSession.Current.PostingHistory.CurrentStartYearIndex;
            var departingEndYearIndex =
                ManagerPostingYears.EndedYearIndexAtConfirm(GameClock.YearIndex, GameClock.Week, SeasonCalendarInstance);
            // センバツの開幕前に去るなら、その年度のセンバツは新しい学校で戦う（控えの32校が残っている間・issue #2929）。
            var pendingSenbatsu = GameSession.Current.PendingSenbatsuOpeningFieldIds;
            var leftBeforeSenbatsu = departingEndYearIndex == GameClock.YearIndex
                && pendingSenbatsu != null && pendingSenbatsu.Count > 0
                && GameSession.Current.PendingSenbatsuOpeningYearIndex == departingEndYearIndex;
            GameSession.Current.PostingHistory.Close(
                departingSchoolName, departingEndYearIndex, GameSession.Current.Records.For(NationService.ManagerSchoolId),
                leftBeforeSenbatsu);
            // 個人成績も旧校ぶんで区切る（issue #1112）。PostingHistory は集計値の差分で済むが、個人成績は
            // 選手単位なので差分できず、複写してから現本体を空にする（新しい赴任先の記録タブに
            // 旧校の選手が混ざらないようにする）。
            GameSession.Current.Stats.CloseForTransfer(departingSchoolName, departingStartYearIndex, departingEndYearIndex);
            // 去る学校の通算帳簿は学校に付いて回る（issue #1261）: いま区切った複写を、全国側の学校別通算へ据える
            // （旧校のロスターは自校の選手IDを引き継ぐのでキーはそのまま使える）。
            var closedStats = GameSession.Current.Stats.ClosedSchools;
            var departingCareer = closedStats[closedStats.Count - 1].Career;
            // 配色も学校に付いて回る: 去る直前の自校の配色を控え、転任後に旧校へ残す。
            var departingColors = TeamColorProvider.ManagerColors;

            ManagerTransferModel.ApplyDecision(ManagerService.Manager, _kind, transferred: true, ManagerService.Coefficients);
            ManagerService.ResetFacilitiesForTransfer();
            ManagerService.ResetScoutingForTransfer();
            // マネージャー（NPC）も入れ替わる: 既存の学校への赴任なので2年か3年（issue #1430）。
            // 独立ストリーム（不変条件#2・年度でずらし転任を重ねても毎回違う抽選にする）。
            TeamManagerLifecycle.AssignForTransfer(
                ManagerService.Manager, new Xoshiro256Random(GameSeed.Master ^ (YearStreams.ManagerTransferChange ^ (ulong)GameClock.YearIndex)));
            // 部員は学校に所属する（issue #641）: 旧校は AI校として全国に残り旧部員もそこに残る。
            // 転任先 AI校の部員を引き継ぎ、転任先は全国から外れる（自校＝専用ID で大会に出る）。
            var targetSchool = NationService.SchoolById(target.SchoolId);
            // 転任先の今の名前（改名していればその名前・issue #946）。全国から外すと生成時の名前へ戻るので先に取る。
            var targetName = targetSchool != null ? targetSchool.Name : target.SchoolName;
            if (targetSchool != null)
            {
                var active = RosterService.Active;
                // 旧校は改名前の名前で全国へ戻す（自校の改名は NationService.TransferManager が改名表へ移す）。
                var departing = new DepartingSchool(
                    NationService.ManagerSchoolGeneratedName, NationService.PrefectureId, NationService.DistrictId,
                    TeamOverall.Of(active));
                var result = NationService.TransferManager(
                    departing, active, targetSchool, GameClock.YearIndex, RosterService.NextPlayerId, departingCareer);
                RosterService.AdoptTransferRoster(result.Roster, result.NextPlayerId);
                // 転任先の AI 時代の通算は、IDを振り直した新しい部員のキーへ付け替えて自校の通算にする（#1261）。
                GameSession.Current.Stats.Career.ReplaceWith(result.ArrivingCareer);
                // 戦績も学校に付いて回る（issue #1413）: 去る学校の試合は旧校へ、転任先がかつて戦った試合は自校へ。
                // 春季地区予選の免除は学校に付く（issue #2362）。県を跨ぐなら空にする（本拠県はこの後の SetSchoolIdentity で替わる）。
                GameSession.Current.HandOverSpringExempt(result.OldSchoolId, target.SchoolId, target.PrefectureId == NationService.PrefectureId);
                // 終わった県大会の順位も学校に付く（大会・全国の画面が、前の大会の結果と県内の学校の成績に使う）
                GameSession.Current.HandOverPrefecturePlacements(result.OldSchoolId, target.SchoolId, target.PrefectureId == NationService.PrefectureId);
                // 発表済みのセンバツの出場権も学校に付く（issue #2464）＝旧校が選ばれていれば旧校が、転任先が選ばれていれば自校が出る。
                GameSession.Current.HandOverSenbatsuField(result.OldSchoolId, target.SchoolId);
                // 年間の勝数と王者も旧校のIDへ（issue #2559）。自校のまま積んだままだと翌4月の進化で旧校は0勝・王者なしになる。
                NationService.YearLedger.HandOverSchool(NationService.ManagerSchoolId, result.OldSchoolId, target.SchoolId);
                GameSession.Current.MatchHistory.HandOverSchool(result.OldSchoolId, target.SchoolId);
                GameSession.Current.MatchReplays.HandOverSchool(result.OldSchoolId, target.SchoolId);
                GameSession.Current.Analytics.HandOverSchool(result.OldSchoolId, target.SchoolId);
                TeamColorProvider.LeaveSchool(result.OldSchoolId, departingColors);
                TeamColorProvider.ArriveAtSchool(target.SchoolId);
            }
            else
            {
                // 候補が全国に見つからない（あり得ないはずの）場合だけ旧挙動＝1年生で作り直す。
                RosterService.ResetForTransfer(GameClock.YearIndex);
            }
            // 候補の校名は全国の表記（「〜高校」込み）。自校の校名は幹で持つ（表示側で「高校」を付ける）。
            NationService.SetSchoolIdentity(SchoolNames.Stem(targetName), target.PrefectureId, target.DistrictId);
            // 3月の確定週以降の転任は転任先の入部予定者を作り直す（issue #2542）。自校の同定を替えた後に呼ぶ。
            RosterService.RebuildProspectsAfterTransfer(target.SchoolId);

            // 学校の状態は新しい学校では0から（issue #2559）: 結束の上下・部全体の練習補正・取材の保留。
            GameSession.Current.ResetSchoolStateForTransfer();
            TrainingBoostService.ClearClubWide();

            // 前の学校で作った練習の週テンプレートは持ち込まない（issue #2583）。
            TrainingTemplateService.Clear();

            // 部員が丸ごと入れ替わるので前校のスタメンは意味を持たない（issue #955）。
            GameSession.Current.LastLineup = null;

            // 前の学校のバンドが残ると転任先の候補が全員「候補入り」と通知される（issue #2931）。
            DraftService.ResetBaseline();

            Clear();
            // 新しい学校のマネージャー（2年か3年）が出迎える（issue #1496）。チュートリアルは転任では出さない。
            TutorialService.OnTransferred();
            return true;
        }
    }
}
