#if KOKOSIM_DEBUG || UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Debugging
{
    /// <summary>デバッグ開始で用意する大会の場面（issue #2039）。</summary>
    public enum DebugStartScene { Regional, Jingu, Senbatsu, Koshien }

    /// <summary>センバツの選考結果の指定（選考そのものは重み付き抽選なので、発表の直前に控えの32校をこれに合わせる）。</summary>
    public enum DebugSenbatsuResult { Selected, NotSelected, Century }

    public sealed class DebugStartRequest
    {
        public DebugStartScene Scene = DebugStartScene.Regional;
        public int PrefectureId = NationService.DefaultPrefectureId;
        /// <summary>true＝場面に入ったあとも部員を強いままにする（先の場面まで勝ち進む用）。false＝途中だけ強くして、入る直前に元へ戻す。</summary>
        public bool StrongRoster;
        public DebugSenbatsuResult SenbatsuResult = DebugSenbatsuResult.Selected;
        public ulong Seed = 1;
    }

    public sealed class DebugStartReport
    {
        public bool Succeeded;
        public string Error;
        public int Attempts;
        public readonly List<string> Notes = new List<string>();
        /// <summary>いま何をしているか（ロードの幕の一言に出す）。</summary>
        public Action<string> OnStatus;

        internal void Status(string text)
        {
            Notes.Add(text);
            OnStatus?.Invoke(text);
        }
    }

    /// <summary>
    /// 「デバッグ開始」（issue #2039）。新設校で新規ゲームを始め、本番と同じ入口（週送り・日送り・試合・結果を閉じる）だけで
    /// 目的の大会の場面の直前まで進める。状態を直接組まない＝出場校・シード・会話は実プレイと同じ経路で決まる。
    /// 県大会の勝ち抜きが要る場面は、途中だけ部員を強くして確実に勝ち、入る直前に元へ戻す
    /// （<see cref="DebugStartRequest.StrongRoster"/> を立てれば戻さない）。
    ///
    /// <para>止める位置: 夏の甲子園・秋の地区大会・明治神宮は「前の大会の決勝を戦い終え、結果モーダルを閉じる前」
    /// （ホームが結果を出し、OK を押すと本番どおり激励金・会話・開幕へ続く）。センバツは「選考発表の1週前」
    /// （次の週へで発表・激励金、さらに進めて抽選会）。</para>
    ///
    /// <para>手順は <see cref="IEnumerator"/>。<c>null</c>＝次のコマまで・<see cref="Func{Boolean}"/>＝true まで待つ
    /// （<see cref="LoadingJob"/> がそのまま進められる）。</para>
    /// </summary>
    public static class DebugStartFlow
    {
        private const int MaxAttempts = 4;
        private const int MaxSteps = 4000;
        private const int MaxWeeks = 150;
        private const int BoostLevel = 95;
        private const int BoostCap = 99;

        public static IEnumerator Run(DebugStartRequest req, DebugStartReport report)
        {
            for (var attempt = 0; attempt < MaxAttempts; attempt++)
            {
                report.Attempts = attempt + 1;
                report.Error = null;
                var seed = req.Seed + (ulong)attempt;
                foreach (var step in RunOnce(req, seed, report)) yield return step;
                if (report.Succeeded || report.Error != null) yield break;
                report.Status("目的の大会で優勝できなかったので、別の母種でやり直します");
            }
            report.Error = $"{MaxAttempts} 回やり直しても、目的の大会で優勝できなかった";
        }

        /// <summary>この場面の直前を決める大会（これを優勝して初めて場面へ入れる）。</summary>
        public static TournamentKind GateKind(DebugStartScene scene, int prefectureId)
        {
            switch (scene)
            {
                case DebugStartScene.Koshien: return TournamentKind.Summer;
                case DebugStartScene.Regional: return TournamentKind.Autumn;
                default:
                    // 都大会・全道大会が地区大会を兼ねる地区は、県大会の優勝がそのまま地区の優勝
                    var fmt = RegionalFormatProvider.ForRegion(PrefectureNames.RegionOf(prefectureId));
                    return fmt != null && fmt.SinglePrefecture ? TournamentKind.Autumn : TournamentKind.Regional;
            }
        }

        private static IEnumerable RunOnce(DebugStartRequest req, ulong seed, DebugStartReport report)
        {
            report.Succeeded = false;
            OtherDistrictBackgroundSim.Cancel();   // 前の進行の地区予選の残りは要らない（issue #2497）
            yield return (Func<bool>)(() => !BackgroundGameOp.Running && !BackgroundSims.AnyRunning);

            report.Status("新しい学校を作っています");
            yield return null;
            SaveGameIO.StartNewSchool(NationService.DefaultSchoolName, req.PrefectureId, null, seed);
            HomeState.Reset();
            HomeState.Current.PushNewTeamStartedFeed();   // 新規開始の最初の通知欄を従来どおりにする（#3007）
            var boost = RosterBoost.Apply(BoostLevel, BoostCap);

            var gate = GateKind(req.Scene, req.PrefectureId);
            var announceWeek = new SeasonCalendar().SenbatsuAnnounceWeek;
            var weeks = 0;

            for (var step = 0; step < MaxSteps; step++)
            {
                // 週送りの途中で積まれた会話を残さない（実プレイでは都度読んで閉じている＝場面の直前に古い会話が並ばないように）
                EventService.Clear();

                if (GameSession.Current.InTournament)
                {
                    HomeState.Current.ConsumeBanner();
                    var days = 0;
                    while (GameSession.Current.InTournament && !GameSession.Current.ReachedMatchDay && days++ < 60)
                    {
                        HomeState.Current.AdvanceDay();
                        yield return null;
                    }
                    if (!GameSession.Current.InTournament) continue;
                    if (!GameSession.Current.ReachedMatchDay) { report.Error = "60日送っても試合の日にならない"; yield break; }

                    var round = GameSession.Current.Runner?.RoundName ?? "";
                    report.Status($"{GameSession.Current.Title} {round}");
                    Exception failure = null;
                    yield return Background(() => HomeState.Current.PlayMatch(), "試合中", GameSession.Current.Title, e => failure = e);
                    if (failure != null) { report.Error = "試合を解けなかった: " + failure.Message; yield break; }

                    var w = GameSession.Current.PendingTournamentWrapUp;
                    if (w == null) continue;   // 大会は続く

                    var isGate = w.Kind == gate && !w.IsRegionalPlayoff;
                    if (isGate && !w.IsChampion) { boost.Restore(); yield break; }   // 負けた＝母種を変えてやり直す
                    if (isGate && req.Scene != DebugStartScene.Senbatsu)
                    {
                        // 結果モーダルを開いたまま止める（OK を押すと実プレイと同じ後始末が走る）
                        if (!req.StrongRoster) boost.Restore();
                        report.Status("場面の直前に着きました");
                        report.Succeeded = true;
                        yield break;
                    }

                    report.Status("結果を閉じています");
                    yield return Background(() => HomeState.Current.DismissResult(), "集計中", "他地区の結果を待っています", e => failure = e);
                    if (failure != null) { report.Error = "大会の後始末に失敗した: " + failure.Message; yield break; }
                    yield return LoadingJob.WaitBackgroundIdle();
                    SettlePending(null);
                    continue;
                }

                // 通常の週
                if (req.Scene == DebugStartScene.Senbatsu && GameClock.Week >= announceWeek - 1
                    && GameSession.Current.PendingSenbatsuFieldIds.Count > 0)
                {
                    ApplySenbatsuResult(req.SenbatsuResult, report);
                    if (!req.StrongRoster) boost.Restore();
                    EventService.Clear();
                    report.Status("場面の直前に着きました");
                    report.Succeeded = true;
                    yield break;
                }
                if (++weeks > MaxWeeks) { report.Error = "週を送り続けても場面に着かなかった"; yield break; }

                report.Status($"{GameClock.YearIndex}年目 第{GameClock.Week}週");
                HomeState.Current.AdvanceWeek();
                yield return null;
                yield return (Func<bool>)(() => !BackgroundGameOp.Running);
                SettlePending(null);
            }
            report.Error = "手順が長すぎて止めた";
        }

        private static Func<bool> Background(Action work, string title, string message, Action<Exception> onError)
        {
            var done = false;
            var started = BackgroundGameOp.Run(() =>
            {
                try { work(); }
                catch (Exception e) { onError(e); }
            }, () => done = true, title, message);
            if (!started) onError(new InvalidOperationException("別の裏処理が走っていて始められない"));
            return () => done || !started;
        }

        /// <summary>
        /// センバツの選考結果を指定どおりにする。選考は一般枠（秋の成績）＋21世紀枠（重み付き抽選）で決まり、強さでは
        /// 狙えないので、発表の直前に控えの32校だけを書き換える（発表の会話・激励金・開幕は本番の経路のまま走る）。
        /// </summary>
        private static void ApplySenbatsuResult(DebugSenbatsuResult result, DebugStartReport report)
        {
            var ids = new List<int>(GameSession.Current.PendingSenbatsuFieldIds);
            var manager = NationService.ManagerSchoolId;
            var has = ids.Contains(manager);
            if (result == DebugSenbatsuResult.NotSelected)
            {
                if (has)
                {
                    var other = 0;
                    foreach (var s in NationService.Nation.Schools)
                        if (!ids.Contains(s.Id) && s.Id != manager) { other = s.Id; break; }
                    ids[ids.IndexOf(manager)] = other;
                }
            }
            else if (!has)
            {
                ids[ids.Count - 1] = manager;
            }
            GameSession.Current.SetPendingSenbatsuField(
                ids, GameSession.Current.PendingSenbatsuJinguRegion, result == DebugSenbatsuResult.Century);
            // 大会展望の「21世紀枠」の印（issue #1937）も選考結果に揃える＝自校は21世紀枠のときだけ印が付く。
            var century = new List<int>(GameSession.Current.SenbatsuCenturyIds);
            century.RemoveAll(id => !ids.Contains(id) || id == manager);
            if (result == DebugSenbatsuResult.Century) century.Add(manager);
            GameSession.Current.SetSenbatsuCenturyIds(century);
            report.Notes.Add("センバツの選考結果: " + result);
        }

        /// <summary>春季大会の参加確認に「出場する」と答えるか。既定 false＝辞退（<see cref="SettlePending"/>）。</summary>
        public static bool SpringEnters { get; set; }

        /// <summary>
        /// 週送りの途中でホームが順に出す「答え待ち」に、本番の既定どおり答える（プレイヤーが既定のまま決定を押すのと同じ）。
        /// 新チームの主将（暫定主将＝画面の初期選択、無ければ候補の先頭）／背番号の振り直し／年契約の更新（いまの段のまま）／
        /// 転任の打診（残留。強制転任なら最初の候補）。答えずに進めると、ホームが答え待ちの画面を出し続けて先へ進めない。
        /// </summary>
        public static void SettlePending(Action<string> note)
        {
            // 春季大会の参加確認（issue #1813）。撮影・場面ジャンプは夏・秋の場面に着くのが目的なので、既定は辞退して
            // 春の大会に入らず進む（春そのものを撮る手順だけ SpringEnters を立てる）。
            foreach (var e in new List<PresentedEvent>(EventService.Pending))
            {
                if (e.Id != "spring_entry" || !e.AwaitingChoice) continue;
                EventService.Choose(e, SpringEnters ? KokoSim.Engine.Season.Events.EventStance.SpringEnter
                                                    : KokoSim.Engine.Season.Events.EventStance.SpringDecline);
                note?.Invoke(SpringEnters ? "自動: 春季大会に出場" : "自動: 春季大会を辞退");
            }
            // 創部した年は本番では春季大会に出ない（出場確認が出ない）。春そのものを撮る手順（SpringEnters）だけ、
            // 1年目でも出場にして春季大会へ入れる。
            if (SpringEnters && GameClock.YearIndex == 1 && GameSession.Current.SpringDeclinedThisYear)
            {
                GameSession.Current.DecideSpring(true);
                note?.Invoke("自動: 1年目の春季大会に出場（撮影用）");
            }
            if (NewTeamService.Pending)
            {
                var view = NewTeamService.BuildView();
                var pick = -1;
                foreach (var c in view.Candidates) if (c.IsInterim) pick = c.ActiveIndex;
                if (pick < 0 && view.Candidates.Count > 0) pick = view.Candidates[0].ActiveIndex;
                if (pick >= 0 && NewTeamService.Confirm(pick)) note?.Invoke($"自動: 新チームの主将を指名（{GameClock.YearIndex}年度 第{GameClock.Week}週）");
                else { NewTeamService.Skip(); note?.Invoke("自動: 主将の指名を見送った"); }
            }
            if (UniformNumberService.Pending)
            {
                UniformNumberService.Confirm();
                note?.Invoke($"自動: 背番号を既定のまま確定（第{GameClock.Week}週）");
            }
            if (YearSummaryService.Pending) YearSummaryService.Clear();   // 見せるだけの画面（issue #3571）
            if (ContractRenewalService.Pending)
            {
                ContractRenewalService.Confirm();
                note?.Invoke($"自動: 年契約をいまの段のまま更新（第{GameClock.Week}週）");
            }
            if (ManagerTransferService.Pending)
            {
                if (ManagerTransferService.Confirm(null)) note?.Invoke("自動: 転任の打診は残留");
                else
                {
                    int? first = null;
                    foreach (var c in ManagerTransferService.BuildView().Offers) if (c.SchoolId != null) { first = c.SchoolId; break; }
                    ManagerTransferService.Confirm(first);
                    note?.Invoke("自動: 強制転任で最初の候補へ");
                }
            }
        }

        /// <summary>自校の部員の全能力を引き上げ、元の値を控える（勝ち抜きを確実にするための途中だけの細工）。</summary>
        public sealed class RosterBoost
        {
            private readonly List<(DevelopingPlayer P, int[] Level, int[] Cap, int Mental, double Condition)> _rows
                = new List<(DevelopingPlayer, int[], int[], int, double)>();

            public static RosterBoost Apply(int level, int cap)
            {
                var b = new RosterBoost();
                foreach (var p in RosterService.Roster)
                {
                    var kinds = new List<AbilityKind>(AbilityKinds.All);
                    var lv = new int[kinds.Count];
                    var cp = new int[kinds.Count];
                    for (var i = 0; i < kinds.Count; i++) { lv[i] = p.Level(kinds[i]); cp[i] = p.Cap(kinds[i]); }
                    b._rows.Add((p, lv, cp, p.Mental, p.ConditionValue));
                    foreach (var k in kinds) { p.SetCap(k, cap); p.SetLevel(k, level); }
                    p.Mental = Math.Min(95, level);
                    p.ConditionValue = 1.0;
                }
                return b;
            }

            public void Restore()
            {
                foreach (var (p, lv, cp, mental, cond) in _rows)
                {
                    var i = 0;
                    foreach (var k in AbilityKinds.All) { p.SetCap(k, cp[i]); p.SetLevel(k, lv[i]); i++; }
                    p.Mental = mental;
                    p.ConditionValue = cond;
                }
                _rows.Clear();
            }
        }
    }
}
#endif
