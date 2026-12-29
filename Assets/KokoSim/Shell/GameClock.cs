using System;
using System.Collections;
using System.Threading.Tasks;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// セッション単位の「現在週」を保持する単一ソース（全画面が共有）。
    /// 4月始まり・50週/年（設計書03 §2）。ホーム/練習/選手など全トップバーはここから週を読み、
    /// 「今週を進める」はどの画面から押しても Advance() でこの共有週を進める。
    /// ※ 部員データは RosterService が単一の持ち主。ここが持つのは「現在週」と年度。
    /// エディタは Play 開始時のドメインリロードで静的値が初期化され、Week=0/YearIndex=1（＝2026年4月1週目）から始まる。
    ///
    /// 週送りに伴うシーズン遷移（夏の3年引退＝新チーム発足）もここに集約する。ホーム・練習・大会・練習試合と
    /// 週を進める入口は複数あるが、遷移フックを各画面に散らさずこの1経路（<see cref="EnterWeek"/>）だけに置く。
    /// </summary>
    public static class GameClock
    {
        internal static readonly SeasonCalendar Calendar = new SeasonCalendar();

        /// <summary>現在週（0基点・0=シーズン頭4月1週目）。</summary>
        public static int Week { get; private set; }

        /// <summary>年度（1..）。週が年をまたぐと繰り上がる。</summary>
        public static int YearIndex { get; private set; } = 1;

        /// <summary>
        /// 共有週を delta 進める（負も可）。50週で年度をまたぐ。年度1の前には戻らない。
        /// 前進のときは1週ずつ入り直し、通過した週それぞれでシーズン遷移フックを回す
        /// （複数週まとめて進めても引退週を跳び越さない）。
        /// </summary>
        public static void Advance(int delta = 1) => RunToEnd(AdvanceSteps(delta));

        /// <summary>
        /// <see cref="Advance"/> の手順版（issue #3151）。AI校の全校処理だけを別スレッドに出し、終わるまで <see cref="Task"/> を返す
        /// ＝<see cref="LoadingJob"/> に載せれば待つ間もコマが回る。順番は一括版と同じ（一括版もこれを最後まで回すだけ）。
        /// </summary>
        public static IEnumerator AdvanceSteps(int delta = 1)
        {
            Advancing = true;
            try
            {
                for (var s = AdvanceCore(delta); s.MoveNext();) yield return s.Current;
            }
            finally { Advancing = false; }
        }

        /// <summary>
        /// 週送りの途中か。途中のコマでは新チーム発足などの印がもう立っているので、<see cref="ScreenRouter"/> はこの間
        /// 画面を切り替えない（半分だけ進んだ週を見せない）。
        /// </summary>
        public static bool Advancing { get; private set; }

        /// <summary>手順をその場で最後まで回す（別スレッドの段は終わるまで待つ）。失敗は手順の側が投げ直す。</summary>
        internal static void RunToEnd(IEnumerator steps)
        {
            while (steps.MoveNext())
                if (steps.Current is Task t) Task.WaitAny(t);
        }

        /// <summary>
        /// AI校の全校処理を別スレッドで走らせる1段。裏の全シムを止めてから出す（<see cref="BackgroundSims.EnsureAllCompleted"/>）＝
        /// 終わるまで、メインスレッドも裏の仕事も AI校の部員に触らない。
        /// </summary>
        private static IEnumerator OnWorker(Action work)
        {
            var task = LoadingJob.OnWorker(work);
            yield return task;
            task.GetAwaiter().GetResult();   // 失敗はここで投げ直す
        }

        private static IEnumerator AdvanceCore(int delta)
        {
            if (delta >= 0)
            {
                for (var i = 0; i < delta; i++)
                {
                    var prevYear = YearIndex;
                    Step(1);
                    if (YearIndex != prevYear)
                    {
                        // 年度替わり（4月）: AI校も進級・新入生加入・逆算配分成長（#80）。裏の全シムを
                        // 完了させてからロスターを触る（背景タスクとロスター変更を重ねない。issue #1226）。
                        BackgroundSims.EnsureAllCompleted();
                        // AI校の年次進化（issue wire-ai-school-evolve-into-game・設計書05 §2.3）: 終了年度の勝数で
                        // Strength/Fame を動かす。AdvanceAiYear の**前**＝逆算配分の目標を進化後の値にする。
                        NationService.EvolveAiSchools(prevYear);
                        for (var s = OnWorker(() => NationService.AdvanceAiYear(YearIndex)); s.MoveNext();) yield return s.Current;
                        // 終了した年度ぶんの監督メタ更新（指導力・采配・名声・信頼度・節目イベント, issue #171）。
                        // 通常は3月の総括（EnterWeek の確定週フック・issue #587）で済んでいるので、ここは
                        // 二重適用ガードで no-op になる。3月を跨がずに年度替わりへ来た進行（旧セーブの
                        // 読み込み位置が3月より後 など）のための取りこぼし防止として残す。
                        ManagerService.ApplyYearlyGrowth(prevYear);
                        // issue #535: 自校ロスターも進級・卒業・新入生を適用する（従来は AI校だけで、自校は
                        // 年度替わりで一切触られず学年が固定されていた）。ロジックは engine の RosterLifecycle.AdvanceYear。
                        // 監督成長（名声更新）の後に呼ぶ＝今季の成績で上がった名声が新入生の質へ効く（design-04 §1）。
                        RosterService.AdvanceYear(YearIndex);
                        // 週次イベントの年次フラグを落とす（issue #609）。「今年はもう出た」印を
                        // 年度替わりで解除しないと、一度出たイベントが二度と出なくなる。
                        EventService.OnYearChanged();
                        // 「今の年度」をセッションにもそろえる（issue #2496）。Year は大会に入るときしか更新されず、
                        // 次の大会まで前年度のまま＝上の帯の今季の勝敗・練習試合の相手校の年度・再生データの年度が前年扱いだった。
                        GameSession.Current.Year = YearIndex;
                    }
                    for (var s = EnterWeek(); s.MoveNext();) yield return s.Current;
                }
                // オートセーブは廃止（監督決定 2026-08-09）。保存はプレイヤーが手動3枠へ行うものだけにする＝
                // 週送りはファイル IO を一切起こさない。以前はここでオート枠を上書きしていたが、
                // 「大会に入った週だけ CanSave が false で黙って書かれない」という穴があり、
                // オートを当てにすると大会前まで巻き戻る事故になっていた（issue #509 の一部を撤回）。
                yield break;
            }
            Step(delta);   // 巻き戻し（練習画面のプレビュー）は遷移フックを回さない
        }

        /// <summary>
        /// 次の1週に入るとき、重い節目の処理（裏シムの完了待ち・AI校の成長や進級・大会入り・センバツ選考）が走るか。
        /// 週送りがロードのポップアップを出すかの判定だけに使う（毎週出すと最低表示時間ぶん週送りが遅くなる）。
        /// 判定は <see cref="Advance"/>／<see cref="EnterWeek"/> の分岐と同じ暦の問い合わせ＝節目を足したらここにも足す。
        /// </summary>
        public static bool NextWeekIsHeavy()
        {
            var w = Week + 1;
            if (w >= Calendar.WeeksPerYear) return true;   // 年度替わり
            return Calendar.TournamentStartingAt(w, GameSession.Current.SpringDeclinedThisYear) != null
                   || Calendar.IsRecruitListWeek(w)
                   || Calendar.IsSenbatsuAnnounceWeek(w)
                   || IsSenbatsuOpenWeek(w)
                   || IsRegionalOpenWeek(w)
                   || IsJinguOpenWeek(w)
                   || IsSpringRegionalOpenWeek(w)
                   || Calendar.IsWinterGrowthNodeWeek(w)
                   || CaptainSelector.IsNewTeamStartWeek(w, Calendar)
                   || SpectatedRoundsDueNextWeek();
        }

        /// <summary>
        /// 次の1週で観るだけの甲子園／センバツのラウンドを解くか（issue #2239）。1回戦負けの年の最初の週送りは
        /// 1〜3回戦の41試合をフルシムで解く＝「進行中」を出す。ブラウザ版は裏カードを集計モデルで解く（軽い）ので出さない。
        /// 判定は <see cref="EnterWeek"/> の <c>AdvanceSpectatedKoshien(7)</c>／<c>AdvanceSpectatedSenbatsu(7)</c> と同じ日程の問い合わせ。
        /// </summary>
        private static bool SpectatedRoundsDueNextWeek()
            => BackgroundWork.RunsFullBackgroundGames && GameSession.Current.SpectatedRoundDueWithin(7);

        /// <summary>次の1週が年度替わりか（ポップアップの一言を選ぶのに使う）。</summary>
        public static bool NextWeekIsNewYear() => Week + 1 >= Calendar.WeeksPerYear;

        /// <summary>
        /// センバツの開幕週か（issue #1864）。開幕日（<see cref="TournamentEntry.Schedule"/> の
        /// <c>SenbatsuOpenMonth/Day</c>・既定3月19日）が入る暦週を <see cref="TournamentDate.OpeningWeek"/>
        /// （単一口）で引く。選考発表週（<see cref="SeasonCalendar.SenbatsuAnnounceWeek"/>）とは別の週。
        /// </summary>
        private static bool IsSenbatsuOpenWeek(int week)
            => week == TournamentDate.OpeningWeek(TournamentEntry.Schedule, Calendar, TournamentKind.SenbatsuKoshien);

        /// <summary>
        /// 地区大会・明治神宮大会の開幕週か（issue #1847）。開幕日（既定10月18日／11月15日）が入る暦週を
        /// <see cref="TournamentDate.OpeningWeek"/>（単一口）で引く。前段の大会の後始末から開幕まで間隔が
        /// 空かなかった年（固定行事と重なった等）は既に即座連鎖済み＝控え（PendingRegionalOpeningFieldIds等）
        /// が空なので、この週に来ても <see cref="RegionalEntry.OpenIfPending"/>／<see cref="JinguEntry.OpenIfPending"/>
        /// は何もしない。
        /// </summary>
        private static bool IsRegionalOpenWeek(int week)
            => week == TournamentDate.OpeningWeek(TournamentEntry.Schedule, Calendar, TournamentKind.Regional);

        private static bool IsJinguOpenWeek(int week)
            => week == TournamentDate.OpeningWeek(TournamentEntry.Schedule, Calendar, TournamentKind.Jingu);

        /// <summary>春季地区大会の開幕週か（issue #2300）。開幕日（既定5月17日）が入る暦週。秋の地区大会と同じ判定。</summary>
        private static bool IsSpringRegionalOpenWeek(int week)
            => week == TournamentDate.OpeningWeek(TournamentEntry.Schedule, Calendar, TournamentKind.SpringRegional);

        /// <summary>週インデックスの加算だけ（遷移フックなし）。</summary>
        private static void Step(int delta)
        {
            var w = Week + delta;
            while (w >= Calendar.WeeksPerYear) { w -= Calendar.WeeksPerYear; YearIndex++; }
            while (w < 0 && YearIndex > 1) { w += Calendar.WeeksPerYear; YearIndex--; }
            Week = w < 0 ? 0 : w;
        }

        /// <summary>
        /// 週に入った直後のシーズン遷移（設計書03 §2 / 05 §1.1 / 09 §8）。大会開幕週と新チーム発足週
        /// （夏の引退）を単一フック <see cref="SeasonTransitions.OnWeekEntered"/> でまとめて拾い、
        /// どのタブから週を進めても同じ地点で処理する（issue #134: 大会入りをホーム限定にしない）。
        /// UI演出（開幕バナー・試合ダイアログ）はここでは行わず、Home 側が <see cref="GameSession"/> の
        /// フラグを見て出す（遷移とUI提示を分離）。非Homeタブからの遷移は BannerPending を見て
        /// <see cref="ScreenRouter"/> がホームへ回送する。
        /// </summary>
        private static IEnumerator EnterWeek()
        {
            // 夏の敗退直後に新チームを発足させた年（issue #954・SummerRetirementService）は、第18週の引退は
            // 安全網として素通りする（指名済みの主将を自動選出で上書きせず、指名モーダルを二度開かない）。
            var t = SeasonTransitions.OnWeekEntered(RosterService.Roster, Week, Calendar,
                newTeamAlreadyStarted: NewTeamService.IsStartedThisYear,
                springDeclined: GameSession.Current.SpringDeclinedThisYear);

            // 成長推移（設計書06 §3.2・issue #1027）: 月の頭に部員の能力を1点残す。観測だけ＝乱数・能力に触れない。
            // 引退フラグ（上の OnWeekEntered）の後に呼ぶ＝引退した週の3年生は引退時の値で線を閉じる。
            AbilityHistory.OnWeekEntered(RosterService.Roster, Week, Calendar);

            // チームの結束の上下（設計書23 §3.3・issue #934）: 週ごとに10%戻し、合宿の週なら上乗せする。
            GameSession.Current.AdvanceCohesionWeek(Week, Calendar);

            // 年度の総括＋入部予定者の確定（3月・設計書04 §2.1 / issue #587）。
            // 総括を4月でなくここで回すのは順序のため: この年度の夏・秋の結果はもう出ているので、
            // 上がった名声をその場で来年度の新入生の質へ効かせられる（4月に総括すると1年遅れる）。
            if (Calendar.IsProspectConfirmWeek(Week))
            {
                ManagerService.ApplyYearlyGrowth(YearIndex);
                ProspectConfirmed = ProspectService.Confirm(YearIndex + 1);
                // スカウトの成否も同じ週に決まる（設計書04 §2.4・issue #867）。受動枠の器ができた
                // 後に呼ぶ＝成功した候補はその器（受動枠の末尾）と差し替わる。
                RecruitsWon = ScoutService.Resolve(YearIndex + 1);
            }

            // スカウト候補リストが出る週（秋の大会の直後）。スカウト網が未契約なら何も起きない。
            if (Calendar.IsRecruitListWeek(Week))
            {
                RecruitListOpened = ScoutService.BuildList(YearIndex + 1);
                // AI校の節目成長・秋大会後（issue #843・Phase C）。ロスターを触るので裏の全シムの
                // 完了を待つ（週18の夏ノードと同じ作法。issue #1226）。
                BackgroundSims.EnsureAllCompleted();
                for (var s = OnWorker(() => NationService.ApplyAiGrowthNode(AiGrowthNode.Autumn, YearIndex)); s.MoveNext();) yield return s.Current;
            }

            // スカウトの節目の強制イベント（候補リスト到着・締切前の念押し・issue #1035）。リスト生成の後に判定する。
            // 未契約の年は何も出ない。判定は engine の ScoutMilestones に1箇所。
            ScoutService.RaiseForWeek();

            // 年契約の更新（issue #1034）。総括（第46週）の前週に会話を積み、読み終えたら段の選び直しの画面を出す。
            // 契約中の年契約が無い年は何も出ない。判定は engine の ContractRenewal に1箇所。
            ContractRenewalService.RaiseForWeek();

            // ドラフト（設計書20 §4・issue #586）。注目度の再評価は毎週（候補入り／評価の増減を拾うため）、
            // 指名の確定と会話は10月4週目だけ（issue #1731）。どの週送りも1週ずつここを通るので、大会の後始末でまとめて
            // 進む週送りでも拾える。大会の最中は大会の日送り（GameSession.AdvanceDay）が先に確定し、ここは二度目で何もしない。
            // どちらも母種由来の独立ストリームで、本編の乱数列は進めない＝帯不変。
            DraftService.RefreshBands();
            DraftService.OnWeekEntered(YearIndex, Week, DraftYear());

            // 大会開幕週なら大会モードへ入る（要件1）。二重入場を避けるため通常モードのときだけ。
            // 甲子園はここでは始まらない（暦の週を持たず、夏の県大会の後始末から直接つなぐ・設計書05 §1.1a）。
            if (t.TournamentStarting is { } kind && GameSession.Current.Mode == GameMode.Normal)
                TournamentEntry.Enter(kind);

            // 観るだけの甲子園（自校が出場していない年）を1週ぶん進める。実際の日程どおりに
            // ラウンドが埋まっていき、決着したら優勝校が通知フィードへ出る。
            GameSession.Current.AdvanceSpectatedKoshien(7);

            // センバツ選考発表（設計書05 §1.5b）。地区大会・神宮大会が終わった時点で32校は確定済み
            // （GameSession.PendingSenbatsuFieldIds）＝ここでは読み上げるだけで大会モードへは入らない
            // （issue #1864。開幕は下の IsSenbatsuOpenWeek まで待つ）。
            if (Calendar.IsSenbatsuAnnounceWeek(Week) && GameSession.Current.Mode == GameMode.Normal)
                SenbatsuEntry.Announce();

            // センバツ開幕（issue #1864）。選考発表（上）で控えた32校を、開幕日（既定3月19日）が入る
            // 暦週になったら実際の大会（対話／観るだけのセンバツ）へ入れる。発表〜開幕の間の週
            // （練習・練習試合・入部予定者の確定など）は通常どおりここより上のフックで普通に回る。
            // 開いた週に観るだけのセンバツを進めないよう、開く前の有無を控える（issue #2501）。
            var senbatsuWasOpen = GameSession.Current.HasSpectatedSenbatsu;
            if (IsSenbatsuOpenWeek(Week) && GameSession.Current.Mode == GameMode.Normal)
                SenbatsuEntry.OpenIfPending();

            // 地区大会・明治神宮大会の開幕（issue #1847）。秋季県大会・地区大会の後始末で控えた出場校・
            // シードを、開幕日（既定10月18日／11月15日）が入る暦週になったら実際の大会（対話／観ずに
            // 同期解決）へ入れる。固定行事（ドラフト・スカウト・年契約更新・センバツ選考発表等。いずれも
            // 上のフック）と開幕週が重なったときは、必ず固定行事を先にこなしてから入る
            // （オーナー決定 2026-11-29）＝この2行は上の固定行事フック群より下に置く。
            // 間隔が空かなかった年（控えが空）は何もしない＝既に即座連鎖済み。
            if (IsRegionalOpenWeek(Week) && GameSession.Current.Mode == GameMode.Normal)
                RegionalEntry.OpenIfPending();
            if (IsJinguOpenWeek(Week) && GameSession.Current.Mode == GameMode.Normal)
                JinguEntry.OpenIfPending();
            // 春季地区大会の開幕（issue #2300）。春季県大会の後始末で控えた出場校を、開幕日（既定5月17日）が入る
            // 暦週になったら大会へ入れる。秋と同じく固定行事のフックより下に置く。
            if (IsSpringRegionalOpenWeek(Week) && GameSession.Current.Mode == GameMode.Normal)
                SpringRegionalEntry.OpenIfPending();

            // AI校の節目成長・冬明け（issue #843・Phase C）。4月の年度替わりより前に、夏の節目で翌夏に向けて
            // 積んだ成長予算（PendingBudget）を使い切る（issue #1058）。センバツ選考発表と同週（上の
            // SenbatsuEntry.Announce が同じ EnterWeek 内で SenbatsuQualifierStatsSim.Start を起こす）＝
            // そのまま書くとロスターの読み（打ち直し）と書き（成長）が重なる。裏の全シムの完了を待ってから
            // 書く＝同週に重ねても壊れない（issue #1226。以前は「互いに無関係」としていたが誤り）。
            if (Calendar.IsWinterGrowthNodeWeek(Week))
            {
                BackgroundSims.EnsureAllCompleted();
                for (var s = OnWorker(() => NationService.ApplyAiGrowthNode(AiGrowthNode.Winter, YearIndex)); s.MoveNext();) yield return s.Current;
            }

            // 観るだけのセンバツ（自校が選ばれていない年）を1週ぶん進める（AdvanceSpectatedKoshien と同型）。
            // 開いた同じ週は進めない（組み合わせを見せる）。翌週に決勝まで進める（issue #2501）。
            if (senbatsuWasOpen) GameSession.Current.AdvanceSpectatedSenbatsu(7);

            // 新チーム発足（夏の3年引退の翌週）: 自校がまだ発足していなければ主将指名の導線（NewTeamService）を
            // 開く（安全網。通常は夏の敗退直後に SummerRetirementService が済ませている・issue #954）。
            if (t.NewTeam != null)
            {
                NewTeamService.Open(t.NewTeam);
                // 引退で枠の大半が穴になった前チームのスタメンは捨てる＝初試合は背番号どおりの既定で組む（issue #955）。
                // 誰も引退しない夏（1年目）は顔ぶれが変わらないので残す。
                if (t.NewTeam.Retired.Count > 0) GameSession.Current.LastLineup = null;
            }
            // AI校の代替わりは第18週のまま（自校の発足時期とは無関係。全国裏試合の完了待ちと結びついている）。
            if (CaptainSelector.IsNewTeamStartWeek(Week, Calendar))
            {
                // AI校も夏後に代替わり: 裏の全シムを完了させてから3年生を引退させる
                // （#80・秋は下級生のみ。同じロスターを読む背景すべてを待つ・issue #1226）。
                BackgroundSims.EnsureAllCompleted();
                NationService.RetireAiGraduates();
                // AI校の節目成長・夏大会後（issue #843・Phase C）。引退（代替わり）の直後＝新チームに残る1・2年について、
                // 翌夏のチームがターゲットに届くよう年間予算を逆算して積み直し、夏の割合ぶんを乗せる（issue #1058）。
                for (var s = OnWorker(() => NationService.ApplyAiGrowthNode(AiGrowthNode.Summer, YearIndex)); s.MoveNext();) yield return s.Current;
            }
        }

        /// <summary>
        /// 直前の週送りで入部予定者が確定したか（issue #587）。ホームが通知フィードへ流したら下ろす
        /// ＝大会開幕バナー（<c>GameSession.BannerPending</c>）と同じ「遷移とUI提示の分離」。
        /// </summary>
        public static bool ProspectConfirmed { get; set; }

        /// <summary>
        /// 指定年度が、夏の3年引退（AI校の代替わり）を過ぎた時点か。引退後に初めて作る AI校のロスターから
        /// 3年生を外すのに使う（<see cref="KokoSim.Engine.Nation.Roster.NationRosters.GraduatesRetiredFor"/>）。
        /// </summary>
        public static bool GraduatesRetired(int yearIndex)
            => yearIndex == YearIndex && Week > Calendar.SummerRetireWeek;

        /// <summary>
        /// 直前の週送りで入部予定者がロスターへ合流したか（issue #587）。年度替わりで
        /// <see cref="RosterService.AdvanceYear"/> が合流させたときに立つ。
        /// </summary>
        public static bool ProspectJoined { get; set; }

        /// <summary>
        /// 直前の週送りでスカウト候補リストが出たか（issue #867）。ホームが通知フィードへ流したら下ろす。
        /// </summary>
        public static bool RecruitListOpened { get; set; }

        /// <summary>直前の3月の判定で勧誘に成功した人数（issue #588）。フィードへ流したら0へ戻す。</summary>
        public static int RecruitsWon { get; set; }

        /// <summary>
        /// 指名週（10月最終週）の暦年（issue #586）。暦年の起点は Shell 側の
        /// <see cref="SeasonClock.SeasonBaseYear"/> にしか無いので、engine へ渡す値をここで作る。
        /// </summary>
        internal static int DraftYear() => SeasonClock.CalendarYear(YearIndex, Week);

        /// <summary>シーズン頭（週0・年度1）へ戻す。監督成長の年度ガードも初期化する（issue #171）。</summary>
        public static void Reset()
        {
            Week = 0; YearIndex = 1; ManagerService.ResetGrowth();
            ProspectConfirmed = false; ProspectJoined = false;
            RecruitListOpened = false; RecruitsWon = 0;
        }

        /// <summary>セーブ保存: 暦を DTO へ写す（issue #507）。</summary>
        public static void Capture(KokoSim.Engine.Saves.SaveState s) { s.Week = Week; s.YearIndex = YearIndex; }

        /// <summary>セーブ復元: 暦を据える。セーブに載らない週頭の一時フラグは前の進行のものなので落とす。</summary>
        public static void Restore(KokoSim.Engine.Saves.SaveState s)
        {
            Week = s.Week; YearIndex = s.YearIndex;
            ProspectConfirmed = false; ProspectJoined = false;
            RecruitListOpened = false; RecruitsWon = 0;
        }

        /// <summary>共通トップバー「現在」表示（YYYY年M月W週目）。</summary>
        public static string CurrentLabel() => SeasonClock.CurrentLabel(YearIndex, Week);

        /// <summary>
        /// 大会明けに進める週数（issue #1548）。止まっている現在の週から数えて、最終日の実月日が入る週まで進める
        /// ＝明けのトップバーの週が大会の日付より前に戻って見えない。判定は engine の
        /// <see cref="TournamentDate.ClockWeeksAfter"/> にしかない。
        /// </summary>
        public static int WeeksAfterTournament(TournamentKind kind, int tournamentDay, int startOffsetDays = 0)
            => TournamentDate.ClockWeeksAfter(TournamentEntry.Schedule, Calendar, kind, tournamentDay, Week, startOffsetDays);

        /// <summary>年をまたいでも単調増加する絶対週番号。暦の刻み（<see cref="SeasonCalendar.WeeksPerYear"/>）を
        /// 使う唯一の場所にする（<see cref="ManagerService.AbsoluteWeek"/> もここを通す）。</summary>
        public static int AbsoluteWeekOf(int yearIndex, int week) => (yearIndex - 1) * Calendar.WeeksPerYear + week;

        /// <summary>センバツの選考発表が済み、自校が選ばれて開幕を待っている間（issue #2502）。<see cref="NextTournament"/> が
        /// センバツを返すとき、数えているのが選考発表でなく開幕かどうか。</summary>
        public static bool SenbatsuOpeningPending => GameSession.Current.PendingSenbatsuOpeningHasManager;

        /// <summary>
        /// 次の公式戦と開幕までの残り週（残り0＝開催中）。トップバーのカウントダウンの単一ソース。
        /// 自校の出場が決まった大会（センバツ等）も数える。判定は <see cref="SeasonCalendar.NextTournament(int, System.Collections.Generic.IReadOnlyCollection{TournamentKind})"/> にしかない（画面ごとに引き算を書かない）。
        ///
        /// <para>地区大会・神宮大会の開幕待ち（issue #1847）は <see cref="SeasonCalendar.NextTournament(int, System.Collections.Generic.IReadOnlyCollection{TournamentKind})"/>
        /// の対象外（「決まっていれば残り0＝開催中」という即座連鎖前提のまま・<see cref="GameSession.EnteredUpcomingKinds"/> 参照）
        /// なので、ここで先に開幕週までの残り週を見る。控えが無い（間隔が空かず既に即座連鎖済み）年は通す。</para>
        /// </summary>
        public static (TournamentKind Kind, int WeeksLeft) NextTournament
        {
            get
            {
                if (GameSession.Current.PendingRegionalOpeningHasManager)
                    return (TournamentKind.Regional, Math.Max(0,
                        TournamentDate.OpeningWeek(TournamentEntry.Schedule, Calendar, TournamentKind.Regional) - Week));
                if (GameSession.Current.PendingJinguOpeningHasManager)
                    return (TournamentKind.Jingu, Math.Max(0,
                        TournamentDate.OpeningWeek(TournamentEntry.Schedule, Calendar, TournamentKind.Jingu) - Week));
                if (GameSession.Current.PendingSpringRegionalOpeningHasManager)
                    return (TournamentKind.SpringRegional, Math.Max(0,
                        TournamentDate.OpeningWeek(TournamentEntry.Schedule, Calendar, TournamentKind.SpringRegional) - Week));
                if (GameSession.Current.PendingSenbatsuOpeningHasManager)
                    return (TournamentKind.SenbatsuKoshien, Math.Max(0,
                        TournamentDate.OpeningWeek(TournamentEntry.Schedule, Calendar, TournamentKind.SenbatsuKoshien) - Week));
                return Calendar.NextTournament(Week, GameSession.Current.EnteredUpcomingKinds,
                    GameSession.Current.SpringDeclinedThisYear);
            }
        }
    }
}
