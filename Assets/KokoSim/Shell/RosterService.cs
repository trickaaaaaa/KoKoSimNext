using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 自校部員（DevelopingPlayer 群）の単一ソース。従来は各画面が seed=42 で別インスタンスの
    /// ロスターを毎回再生成していたため、背番号など可変状態が画面間で共有できなかった。ここで
    /// 1回だけ生成した同一リストを全画面へ供給し、メンバー設定で割り当てた背番号が練習など他画面へ
    /// 一貫して反映されるようにする（設計書06 §3.3b）。
    ///
    /// 生成レシピは従来の PlayerListState/TrainingPlanState と同一（seed=42・grade 1〜3・
    /// ProspectGenerator.Intake）。生成直後に UniformNumberAssigner.AutoAssign で初期背番号（能力順）を振る。
    /// エンジン非依存の純データを保持するだけで、UnityEngine には依存しない。
    ///
    /// <para>年度替わり（4月）の進級・卒業・新入生は <see cref="AdvanceYear"/> で適用する（issue #535）。
    /// ロジックの実体は engine の <see cref="RosterLifecycle.AdvanceYear"/> に集約し、SeasonEngine と1ビット一致で
    /// 回す。卒業生は <see cref="Roster"/> からは外れるが、通算/大会別成績（#77）の名前解決のため
    /// <see cref="Graduated"/> へ退避して残す。</para>
    /// </summary>
    public static class RosterService
    {
        public const ulong DefaultSeed = 42;

        /// <summary>
        /// 新設校の初年度の部員数（issue #585・確定事項1）。1年生ちょうどこの人数だけで始める
        /// （<c>IntakeMean/Min/Max</c> の抽選ではない）。9人を割らない最小限＋控え1人。
        /// </summary>
        public const int NewSchoolIntake = 10;

        /// <summary>新規ゲーム開始のたびの新設校ロスター生成に使う決定論ストリームの識別子（<see cref="GameSeed.Master"/> と混合）。</summary>
        private const ulong NewSchoolRosterStream = 0x4E53_0000UL;

        /// <summary>転任のたびの新規ロスター生成に使う決定論ストリームの識別子（<see cref="GameSeed.Master"/> と混合）。</summary>
        private const ulong TransferRosterStream = YearStreams.TransferRoster;

        /// <summary>年度替わりの新入生生成に使う決定論ストリームの識別子（<see cref="GameSeed.Master"/> と混合, issue #535）。</summary>
        private const ulong YearRolloverStream = YearStreams.YearRollover;

        /// <summary>
        /// その年度の新入生生成に使う乱数源（issue #535 / #587）。3月の確定（<see cref="ProspectService"/>）と
        /// 4月のその場生成が<b>同じ母種・同じストリーム</b>を使うための単一ソース。ここを分けると
        /// 「確定を前に倒しただけ」のはずが別の新入生になる。
        /// </summary>
        public static IRandomSource YearRng(int newYearIndex)
            => new Xoshiro256Random(GameSeed.Master ^ (YearRolloverStream ^ (ulong)newYearIndex)
                ^ (newYearIndex == _transferSaltYear ? _transferSalt : 0UL));

        // 転任した年だけ年度替わりの乱数列を旧校と分ける塩（issue #2542）。転任していない進行は 0 のまま＝1ビットも変わらない。
        // セーブに載せ、ロードでは必ずセーブの値へ戻す（無ければ塩なし）。確定済みの学年は ProspectService が持つが、
        // 4月の克服の抽選（SkillOvercomeStream）もこの列から分けるので、塩が抜けるとロードを挟んだだけで結果が変わる。
        private static int _transferSaltYear;
        private static ulong _transferSalt;

        private static void ClearTransferSalt() { _transferSaltYear = 0; _transferSalt = 0UL; }

        /// <summary>
        /// 新入生の才能中心値（design-04 §1「名声 → 新入生の質」＋年契約スカウト網の上乗せ）。名声は
        /// 飽和カーブで頭打ちなのに対し、スカウト網は毎年払い続ける固定費＝「金で買う上振れ」として別軸で足す。
        /// 3月の確定と4月のその場生成が同じ値を使うためにここへ集約する（issue #587）。
        /// </summary>
        public static double TalentCenter()
            => TalentCenterFromFameOnly() + ManagerService.ContractEffects.ScoutTalentAdd;

        /// <summary>
        /// 名声だけの才能中心値（契約の質加算を含まない）。スカウト候補の生成は契約の質加算を
        /// <see cref="ScoutModel.BuildCandidates"/> 側で別引数として足すので、こちらを渡す（issue #2481・二重加算を防ぐ）。
        /// </summary>
        public static double TalentCenterFromFameOnly()
            => new RosterCoefficients().TalentCenterFromFame(ManagerService.Manager.Fame);

        /// <summary>
        /// 新設校モード（issue #585）。true なら初回生成が「1年生 <see cref="NewSchoolIntake"/> 人だけ」になる。
        /// 新規ゲーム設定画面の確定で立ち、初年度の生成に一度だけ効く（翌年度からは通常の
        /// <see cref="AdvanceYear"/> ＝新入生 Intake に合流する）。
        /// </summary>
        private static bool _newSchool;

        private static List<DevelopingPlayer> _roster;
        private static GraduateRoll _graduates;
        // いまの学校が新設校（歴史なし）として始まったか。Build が <see cref="_newSchool"/> から据え、セーブに載る（issue #1615）。
        // _newSchool は初年度の生成にしか効かない一時フラグなので、OB の判定には使えない。
        private static bool _foundedNew;
        // 新入生へ振る安定ID（成績集計の帰属キー）の次の値。単調増加＝既存・卒業生の Id と衝突しない（issue #535）。
        private static int _nextId;

        // 次回生成（Build）に使うシードと才能中心値の上書き。既定は新規ゲーム開始時と同じ固定シード/既定中心値
        // （従来どおり）。転任時だけ ResetForTransfer が年度依存のシードと名声反映の中心値に差し替える。
        private static ulong _rosterSeed = DefaultSeed;
        private static double? _rosterTalentCenterOverride;

        /// <summary>部員が生成済みか。副作用なし（<see cref="Roster"/> と違い、参照しても既定ロスターを作らない。issue #2633）。</summary>
        public static bool IsGenerated => _roster != null;

        /// <summary>共有ロスター（セッション内で同一インスタンス・順序安定）。初回アクセスで生成。夏引退者は含むが卒業生は含まない。</summary>
        public static IReadOnlyList<DevelopingPlayer> Roster => _roster ??= Build(_rosterSeed, _rosterTalentCenterOverride);

        /// <summary>
        /// 卒業してロスターを外れた選手の名前の表（年度替わりで Grade&gt;3 になり除去された者）。成績の名前解決
        /// （記録画面の個人記録）で当時の氏名を引くための単一ソース（issue #535）。選手データ本体は持たず
        /// ID・名前・入学/卒業年度だけを残す（issue #1414・本体を持ち続けるとセーブが際限なく重くなる）。
        /// </summary>
        public static GraduateRoll Graduated
        {
            get { _ = Roster; return _graduates; }
        }

        /// <summary>
        /// この学校に OB（野球部の卒業生）が居るか（issue #1615）。転任で引き継いだ学校（もともと AI 校）は歴史があるので常に居る。
        /// 新設校は卒業生が1人以上出る（最初の卒業は3年目の年度末）まで居ない。
        /// OB 会の寄付・OB の来訪のようにOBが出てくるイベントの出し分けに使う。
        /// </summary>
        public static bool HasOb
        {
            get { _ = Roster; return !_foundedNew || _graduates.Count > 0; }
        }

        /// <summary>
        /// 在籍中の部員だけを抜き出したロスター（夏で引退した3年を除く, RosterLifecycle）。
        /// 選手一覧・メンバー設定・スタメン・練習・試合編成はこちらを単一ソースにする
        /// （引退者は「フラグを立てて残す」方式なので <see cref="Roster"/> には残り続ける）。
        /// 呼ぶたびに元ロスター順のスナップショットを作る＝画面をまたいでも index が一致する。
        /// </summary>
        public static IReadOnlyList<DevelopingPlayer> Active => RosterLifecycle.Active(Roster);

        /// <summary>
        /// 画面の State が生成時に掴んだ在籍一覧（<see cref="Active"/> のスナップショット）が、いまの在籍と
        /// 食い違っていたら引き直す。週送りで年度が替わる（新入生・卒業）と、開いたままの画面の一覧が古くなる
        /// ＝新入生が出ず配分・背番号も触れない（issue #1250）。変わっていなければ何もしない（false）。
        /// </summary>
        public static bool RefreshActive(ref IReadOnlyList<DevelopingPlayer> snapshot)
        {
            var current = Active;
            if (snapshot != null && snapshot.SequenceEqual(current)) return false;
            snapshot = current;
            return true;
        }

        /// <summary>年度替わりの克服判定のストリーム（issue #1471）。</summary>
        private const ulong SkillOvercomeStream = 0x5C12_0000UL;

        private static readonly List<SkillChangeNotice> _skillNotices = new List<SkillChangeNotice>();

        /// <summary>年度替わりで起きたスキルの克服（issue #1471）を取り出して空にする（通知フィード・ノベルへ流す用）。</summary>
        public static List<SkillChangeNotice> DrainSkillNotices()
        {
            var list = new List<SkillChangeNotice>(_skillNotices);
            _skillNotices.Clear();
            return list;
        }

        /// <summary>
        /// 年度替わり（4月・設計書03 §2）: 自校ロスターへ昇級・卒業・新入生を適用する（issue #535）。
        /// ロジックの実体は engine の <see cref="RosterLifecycle.AdvanceYear"/>（SeasonEngine と共有＝二重実装なし）。
        /// 卒業生は <see cref="Graduated"/> へ退避し、新入生には単調増加の安定 Id を振る（既存・卒業生と非衝突）。
        /// 名声（<see cref="ManagerService"/> の Fame）で新入生の質（talentCenter）が変わる（design-04 §1）。
        /// 乱数は年度ごとの決定論ストリーム（<see cref="GameSeed.Master"/> ^ 年度）＝Build の seed=42 を使い回さない（不変条件#2）。
        /// </summary>
        public static void AdvanceYear(int newYearIndex)
        {
            _ = Roster;   // 初回アクセスなら生成（_roster / _graduates / _nextId を確定させる）

            var coefficients = new RosterCoefficients();

            // 3月に確定済みの入部予定者（issue #587）を合流させる。null＝3月を跨いでいない進行・旧セーブで、
            // その場合だけ従来どおり年度替わりでその場生成する（乱数源は同じ YearRng）。
            var incoming = ProspectService.TakeFor(newYearIndex);

            // 入部の条件（約束）の年度末の決着（設計書04 §2.4）。昇級・卒業の前の学年で見る。
            ScoutPromiseTracker.AtYearEnd(_roster);

            var rollover = RosterLifecycle.AdvanceYear(
                _roster, newYearIndex, coefficients, YearRng(newYearIndex),
                talentCenter: TalentCenter(), nextId: _nextId, incoming: incoming);
            _nextId = rollover.NextId;
            if (incoming != null)
            {
                ProspectService.MarkJoined(rollover.Newcomers);
                GameClock.ProspectJoined = true;   // ホームが通知フィードへ流す（遷移とUI提示の分離）
            }
            ScoutPromiseTracker.AtJoin(rollover.Newcomers);   // 寮の約束は入部の時点で決着する
            _graduates.AddGraduated(rollover.Graduated, newYearIndex);   // 卒業生は名前の表へ（本体は捨てる）。

            // 体質の負スキル（サボり癖・ケガしやすい）の克服（issue #1471・設計書10 §3）。新入生生成とは別の
            // ストリーム（YearRng の Fork は状態を進めない）＝新入生の顔ぶれは1ビットも動かない。通知はホームが引き取る。
            _skillNotices.AddRange(SkillAcquisitionModel.OnYearAdvanced(
                _roster, YearRng(newYearIndex).Fork(SkillOvercomeStream), new SkillAcquisitionCoefficients()));

            // 卒業・引退で空いた背番号を、在籍部員（新入生含むベンチ外）へ小さい番号から詰める
            // （#531 と同型・既存割当は壊さない非破壊。監督はメンバー設定画面で後から自由に振り直せる）。
            UniformNumberAssigner.FillVacancies(RosterLifecycle.Active(_roster));
            ClearTransferSalt();   // 転任の塩はその年度かぎり（issue #2542）
        }

        /// <summary>セーブ保存: 現在の共有ロスターと卒業生の名前の表を DTO へ写す（issue #507 / #535 / #1414）。</summary>
        public static void Capture(KokoSim.Engine.Saves.SaveState s)
        {
            _ = Roster;
            s.Roster = new List<DevelopingPlayer>(_roster);
            s.Graduates = _graduates;
            s.SchoolFoundedNew = _foundedNew;
            s.NextPlayerId = _nextId;   // 採番の続き（issue #644。転任後はロスターの最大Idより大きい）
            s.TransferSaltYear = _transferSaltYear;   // 転任した年の乱数の塩（issue #2542）
            s.TransferSalt = _transferSalt;
        }

        /// <summary>セーブ復元: 保存したロスターと卒業生の名前の表を据える（旧版の卒業生本体は読み込み時に
        /// engine が表へ変換済み・issue #1414）。背番号・成長・怪我・引退フラグを丸ごと持ち越し、安定 Id カウンタも
        /// 再開する（保存した続き番号・ロスター・卒業生の表・成績ストアの最大Idのうち大きい方の次から。issue #644）。</summary>
        public static void Restore(KokoSim.Engine.Saves.SaveState s)
        {
            _roster = s.Roster.ToList();
            _graduates = s.Graduates;
            _foundedNew = s.SchoolFoundedNew;
            _nextId = PlayerIdCounter.Resume(s.NextPlayerId, s.Roster, s.Stats, s.Graduates);
            // 塩なしのセーブ（転任していない・旧セーブ）でも必ず上書きする＝読み込む前の進行の塩を残さない（issue #2542）。
            _transferSaltYear = s.TransferSaltYear;
            _transferSalt = s.TransferSalt;
        }

        private const ulong WeeklyConditionRerollStream = 0xF0F0_1855_0000_0000UL;

        /// <summary>
        /// セーブを読み直すたびに、自校の部員の今週の調子の波を引き直す（issue #1855）。ロードの後始末の1か所だけから呼ぶ。
        /// 乱数は母種とロードの塩から導く＝同じ塩なら同じ値。前週までの波と、波のあとの上下（試合の結果・イベント）は保つ。
        /// 他校（AI校）の調子は校ID×年度で引くので触れない。
        /// </summary>
        public static void RerollWeeklyCondition()
        {
            var rng = new Xoshiro256Random(GameSeed.Master ^ WeeklyConditionRerollStream ^ GameSeed.LoadSalt);
            KokoSim.Engine.Season.WeeklyConditionReroll.Reroll(Roster, rng, new KokoSim.Engine.Players.FormCoefficients());
        }

        /// <summary>新規ゲームの完全リセット: 次アクセスで既定シード（42）から再生成させる。</summary>
        public static void Reset()
        {
            ClearTransferSalt();
            _roster = null; _graduates = null; _nextId = 0; _newSchool = false; _foundedNew = false;
            _skillNotices.Clear();
            _rosterSeed = DefaultSeed;
            _rosterTalentCenterOverride = null;
            ProspectService.Reset();   // 予定者もこの進行のものなので一緒に捨てる（issue #587）
            ScoutService.Reset();    // スカウト候補リストも同じ（issue #867）
            DraftService.Reset();      // 教え子名鑑（過年度の指名確定）も同じ（issue #586）
        }

        /// <summary>
        /// 新設校として作り直す（issue #585）。次アクセスの生成が「1年生 <see cref="NewSchoolIntake"/> 人だけ」になる。
        /// 新規ゲーム設定の確定から呼ぶ。
        ///
        /// <para>
        /// シードは <see cref="GameSeed.Master"/> 由来にする（2026-08-29 ユーザー指摘で修正）。<see cref="DefaultSeed"/>
        /// 固定のままだと「最初から」を選ぶたびに<b>毎回同じ新入生10人</b>になっていた（<see cref="Reset"/> が既定シードへ
        /// 戻すだけで、新規ゲームであることを新入生生成へ反映していなかった）。<see cref="GameSeed.Master"/> は
        /// プロセス起動ごとに変わる（<see cref="GameSeed"/>）ので、これを混ぜることで新規ゲームのたびに新入生が変わる。
        /// </para>
        /// </summary>
        /// <param name="talentCenter">
        /// 1年生の才能中心。null＝既定（<see cref="RosterCoefficients.TalentCenterDefault"/>＝今までどおり）。
        /// 体験版で中堅・強豪を選んだときだけ上げる（issue #2288・<see cref="StartStrengths.TalentCenter"/>）。
        /// 乱数のシード・ストリームは変えない＝同じ母種なら同じ名前・同じ人数で、能力だけが変わる。
        /// </param>
        public static void ResetAsNewSchool(double? talentCenter = null)
        {
            Reset();
            _newSchool = true;
            _rosterSeed = GameSeed.Master ^ NewSchoolRosterStream;
            _rosterTalentCenterOverride = talentCenter;
        }

        /// <summary>
        /// 転任先の新校として作り直す（設計書04 §1.3）。issue #641 以降は転任先 AI校の部員を引き継ぐ
        /// （<see cref="AdoptTransferRoster"/>）ので、これは転任先が全国に見つからない場合の保険としてだけ残る。部員は旧校に残る想定（issue「監督の転任システムが
        /// 実ゲームに完全未配線」の決定）なので、新設校と同じ「1年生 <see cref="NewSchoolIntake"/> 人だけ」で
        /// 作り直す。<see cref="Reset"/> と違い <see cref="DraftService.Reset"/> は呼ばない＝教え子名鑑
        /// （プロ入りOB台帳）はキャリア横断の記録なので転任では捨てない（design-04 §1.3「監督能力と名声は持ち越し」）。
        ///
        /// <para>
        /// シードは<paramref name="yearIndex"/>依存にする（2026-08-23 ユーザー指摘で修正）。<see cref="DefaultSeed"/>
        /// 固定のままだと、新設校と同じ生成経路を使い回す都合上<b>何年目の転任でも同じ10人</b>が出てしまう
        /// （新規ゲーム開始は一度きりなので問題が出ないが、転任は1キャリアで何度も起きるため実害になる）。
        /// 才能中心値も<see cref="TalentCenter"/>（名声＋スカウト網反映）へ差し替える＝持ち越した名声が
        /// 転任先の1年生の質にも効くようにする（従来は<c>talentCenter</c>省略でFame非依存の既定32.0固定だった）。
        /// </para>
        /// </summary>
        public static void ResetForTransfer(int yearIndex)
        {
            // 採番（_nextId）は戻さない（issue #644）。成績ストアは学校に紐づかず転任をまたいで残るので、
            // 1 から振り直すと転任先の新入生に旧校の同じIdの選手の成績が出る。
            _ = Roster;   // 未生成なら先に確定させ、旧校が使った Id の続きを _nextId に持たせる
            _roster = null; _graduates = null; _newSchool = true;
            _rosterSeed = GameSeed.Master ^ (TransferRosterStream ^ (ulong)yearIndex);
            _rosterTalentCenterOverride = TalentCenter();
            ProspectService.Reset();   // 旧校の入部予定者は同行しない
            ScoutService.Reset();    // 旧校でスカウト中だった候補リストも同様
        }

        /// <summary>次に振る安定ID（転任の変換で新しい部員へ振る続き番号。issue #641）。</summary>
        public static int NextPlayerId
        {
            get { _ = Roster; return _nextId; }
        }

        /// <summary>
        /// 転任先 AI校の部員を自校の部員として据える（設計書04 §1.3・issue #641）。部員は学校に所属する＝
        /// 旧校の部員は旧校（AI校）に残り、転任先の部員を引き継ぐ。変換は engine の
        /// <see cref="KokoSim.Engine.Career.TransferRosterConversion"/>。<paramref name="nextId"/> は変換で
        /// 振った続き番号（採番は転任をまたいで単調増加・issue #644）。卒業生の退避先は空から（旧校の卒業生は
        /// 旧校のもの）。教え子名鑑（<see cref="DraftService"/>）はキャリア横断の記録なので捨てない。
        /// </summary>
        public static void AdoptTransferRoster(List<DevelopingPlayer> roster, int nextId)
        {
            _roster = roster;
            _graduates = new GraduateRoll();
            _nextId = nextId;
            _foundedNew = false;   // 転任先はもともとAI校＝歴史がありOBが居る（issue #1615）
            // 転任先の部員はAI校の選手から作り直したもの＝推移はここから始まる（issue #1027）。
            AbilityHistory.EnsureStarted(_roster, GameClock.Week);
            _newSchool = false;
            ProspectService.Reset();   // 旧校の入部予定者は同行しない
            ScoutService.Reset();    // 旧校でスカウト中だった候補リストも同様
        }

        /// <summary>
        /// 転任の確定の最後（自校の同定を <see cref="NationService.SetSchoolIdentity"/> で切り替えた後）に呼ぶ（issue #2542）。
        /// 3月の確定週以降の転任なら、転任先の入部予定者をここで作り直す＝スカウト画面の名簿が空にならない。
        /// 乱数列は転任先の校IDで旧校と分け、4月の生成も同じ <see cref="YearRng"/> を通るので3月に見せた子がそのまま入部する（#587）。
        /// 確定週より前の転任は何もしない（その年の3月に通常どおり確定する）。
        /// </summary>
        public static void RebuildProspectsAfterTransfer(int schoolId)
        {
            if (GameClock.Week < new KokoSim.Engine.Season.SeasonCalendar().ProspectConfirmWeek) return;
            var year = GameClock.YearIndex;
            _transferSaltYear = year + 1;
            _transferSalt = 0x2542_0000UL ^ ((ulong)(uint)schoolId * 0x9E37_79B9UL);
            ProspectService.Confirm(year + 1);
        }

        private static List<DevelopingPlayer> Build(ulong seed, double? talentCenterOverride = null)
        {
            var rng = new Xoshiro256Random(seed);
            var coefficients = new RosterCoefficients();
            var list = new List<DevelopingPlayer>();
            // 新設校の初年度は1年生だけ（2・3年は作らない）。人数も抽選せず固定する（issue #585 確定事項1）。
            // 投手・捕手の供給下限（#377 / #589）は Intake の中で効くので、10人でも役が必ず立つ。
            var lastGrade = _newSchool ? 1 : 3;
            for (var grade = 1; grade <= lastGrade; grade++)
            {
                var intake = ProspectGenerator.Intake(
                    grade, coefficients, rng, talentCenter: talentCenterOverride,
                    fixedCount: _newSchool ? NewSchoolIntake : (int?)null);
                foreach (var p in intake)
                {
                    p.Grade = grade;
                    list.Add(p);
                }
            }
            // 2・3年生は入学から今日までの練習を済ませた能力にする（issue #865。乱数は使わない）。
            StartingRoster.PreTrain(list);

            // 成績集計の帰属キー（安定ID）を連番付与。生成順＝安定順なので決定論（乱数不使用）。
            // 新規ゲーム（_nextId=0）は 1 から、転任後は旧校で使った Id の続きから振る（issue #535 / #644）。
            _nextId = PlayerIdCounter.AssignSequential(list, _nextId);
            _graduates = new GraduateRoll();  // 卒業生の名前の表（初期は空）。
            _foundedNew = _newSchool;         // 新設校（転任先が見つからない保険の作り直しを含む）は卒業生が出るまで OB が居ない（issue #1615）。

            UniformNumberAssigner.AutoAssign(list);   // 初期背番号を能力順で仮割当（プレイヤーが後で編集）

            // 主将（設計書09 §8）: ゲーム開始時点で必ず1名決まっている（最上級生の統率力最大）。
            // プレイヤーが選び直せるのは夏の3年引退後＝新チーム発足時だけ（CaptainSelector.IsDesignationWindow）。
            CaptainSelector.EnsureCaptain(list);

            // 成長推移の始点（issue #1027）。2・3年生は入学からでなくゲーム開始時点から線が始まる
            // （PreTrain は能力だけを作り、過去の推移は持っていない）。
            AbilityHistory.EnsureStarted(list, GameClock.Week);
            return list;
        }
    }
}
