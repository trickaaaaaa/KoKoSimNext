#if UNITY_EDITOR
using System.Collections;
using System.Text;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using UnityEngine;

namespace KokoSim.Unity.Tournament
{
    /// <summary>
    /// 【開発用・エディタ限定】春のセンバツの実プレー経路を通しで確かめる（設計書05 §1.5b）。
    /// 秋季県大会 → 地区大会 → 明治神宮大会 → センバツ選考発表 → センバツ本戦、の連鎖を1本で追う。
    /// 使い捨て。<c>Debug.Log</c> に PASS/FAIL を出すだけで、ゲーム状態は書き換えたまま止まる。
    /// </summary>
    public sealed class SenbatsuFlowCheck : MonoBehaviour
    {
        private readonly StringBuilder _log = new StringBuilder();
        private int _fail;

        private IEnumerator Start()
        {
            Application.runInBackground = true;
            yield return null;

            // 自校を圧倒的に強くして各大会を確実に勝ち抜かせる（分岐①＝全大会に出場する年を見るため）。
            // 「途中で観戦/選外に落ちる」分岐（RegionalEntry の !qualifies・JinguEntry の
            // championIsManager=false・SenbatsuEntry の非選出）を確かめたいときは、下の BoostLevel を
            // 0（無敗ブーストなし）や中間値へ書き換え、必要なら GameSeed.Reset(0x...) で母種も固定して使う
            // （GameSeed.Master は起動ごとに非決定的＝DateTime.UtcNow.Ticks 由来なので、特定の分岐を
            // 再現よく狙うには母種の固定が要る。2026-08-22 の検証で3分岐とも実機確認済み）。
            BoostManagerRoster(BoostLevel, BoostCap);
            var cal = new SeasonCalendar();

            GameClock.Reset();
            GameSession.Current.DecideSpring(false);   // 春季大会は辞退して夏から確かめる（issue #1813）
            // 第13週＝夏の県大会の開幕週。秋季(23週)より前にここを跨ぐため、夏を消化しないまま23週へ
            // 直行すると「夏の県大会が対話モードのまま止まっている」状態で足止めされる（Mode!=Normal の間は
            // 週ループの大会開幕フックが働かない）。夏→(甲子園) を先に片づけてから秋へ進む。
            GameClock.Advance(cal.SummerTournamentStartWeek);
            Check("夏の県大会に入った", GameSession.Current.InTournament);
            Check("種別が夏の県大会", GameSession.Current.Kind == TournamentKind.Summer);
            GameSession.Current.ConsumeBanner();
            EventService.Clear();
            yield return StartCoroutine(PlayChainToCompletion());
            Note("週: " + GameClock.Week + "（夏の大会後の連鎖が済んだ時点）");

            GameClock.Advance(cal.AutumnTournamentStartWeek - GameClock.Week);   // 秋季県大会の開幕週まで進める
            Check("秋季県大会に入った", GameSession.Current.InTournament);
            // 秋の開幕週の種別は県で違う＝地区予選のある県（神奈川など）は秋季地区予選から、無い県はいきなり秋季県大会
            // （DistrictPlanProvider.AutumnDistrictsOf。設計書05 §1.5・§1.5b）。
            var districted = DistrictPlanProvider.AutumnDistrictsOf(NationService.PrefectureId) > 0;
            var openingKind = districted ? TournamentKind.AutumnDistrict : TournamentKind.Autumn;
            Check("種別が" + (districted ? "秋季地区予選" : "秋季県大会"),
                GameSession.Current.Kind == openingKind, "kind=" + GameSession.Current.Kind);
            GameSession.Current.ConsumeBanner();

            EventService.Clear();
            _seenKinds.Clear();
            yield return StartCoroutine(PlayChainToCompletion());
            if (districted)
                Check("地区予選を消化した後に秋季県大会へ入った", _seenKinds.Contains(TournamentKind.Autumn),
                    "seen=" + string.Join(",", _seenKinds));

            Note("週: " + GameClock.Week + "（秋季大会後の連鎖が済んだ時点） mode=" + GameSession.Current.Mode
                + " inTournament=" + GameSession.Current.InTournament
                + (GameSession.Current.InTournament ? " kind=" + GameSession.Current.Kind : ""));
            // 県大会の順位で地区大会へ進む会話は、県大会が終わった直後に積まれる（issue #1846・#1847でも
            // 即座のまま＝「決まった」と「開幕する」を分けた＝PushQualifyScene 参照）。
            // 都大会・全道大会が地区大会を兼ねる地区では地区大会の会話は出ない。
            var singlePref = RegionalFormatProvider.ForRegion(
                KokoSim.Engine.Nation.PrefectureNames.RegionOf(NationService.PrefectureId))?.SinglePrefecture == true;
            Check("地区大会へ進む会話が" + (singlePref ? "出ない（単独県開催）" : "1回だけ積まれた"),
                CountQueued(RegionalQualifyScene.RegionalEventId) == (singlePref ? 0 : 1),
                "count=" + CountQueued(RegionalQualifyScene.RegionalEventId));
            foreach (var e in EventService.Pending)
                if (e.Id == RegionalQualifyScene.RegionalEventId)
                    Note(e.Id + " 結果行: " + (e.Effect != null ? e.Effect.Sentence : "(なし)") + " ／ 要約: " + e.FeedText);

            // 地区大会・神宮大会は、開幕日までの間隔が1週以上空くときは通常モードへ戻り、開幕週まで待つ
            // （issue #1847）。会話（上）は決まった直後に出るが、実際の開幕は週を挟んでから（1つずつ順に進む）。
            Check("秋季大会後は通常モードへ戻った（地区大会の間隔待ち）",
                GameSession.Current.Mode == GameMode.Normal, "mode=" + GameSession.Current.Mode);
            yield return StartCoroutine(AdvanceThroughPendingOpening(TournamentKind.Regional, cal));
            Note("週: " + GameClock.Week + "（地区大会の開幕待ちを消化した時点）");

            // 地区王者として神宮大会へ進む会話は、地区大会が実際に決着した時点（即座連鎖 or 開幕週消化後）で積まれる。
            Check("神宮大会へ進む会話が1回だけ積まれた", CountQueued(RegionalQualifyScene.JinguEventId) == 1,
                "count=" + CountQueued(RegionalQualifyScene.JinguEventId));
            foreach (var e in EventService.Pending)
                if (e.Id == RegionalQualifyScene.JinguEventId)
                    Note(e.Id + " 結果行: " + (e.Effect != null ? e.Effect.Sentence : "(なし)") + " ／ 要約: " + e.FeedText);

            yield return StartCoroutine(AdvanceThroughPendingOpening(TournamentKind.Jingu, cal));
            Note("週: " + GameClock.Week + "（神宮大会の開幕待ちを消化した時点）");

            var pending = GameSession.Current.PendingSenbatsuFieldIds;
            Check("センバツ32校が確定した", pending != null && pending.Count == 32,
                "count=" + (pending == null ? 0 : pending.Count));

            // 選出校の地区大会成績の打ち直し（SenbatsuQualifierStatsSim）を待って、非自校の1校に
            // 実測が入ったか確かめる（設計書05 §1.5b 計画の残課題①・2026-08-22 追加検証）。
            if (pending != null && pending.Count > 0)
            {
                SenbatsuQualifierStatsSim.EnsureCompleted();
                var lookup = NationService.StatsLookup;
                var filled = 0;
                var checkedNonSelf = 0;
                foreach (var id in pending)
                {
                    if (id == -1) continue;
                    checkedNonSelf++;
                    var book = lookup.RegionalQualifierBook(id);
                    if (book != null && book.Players.Count > 0) filled++;
                }
                Check("選出校（非自校）の地区大会成績が実測で埋まった", filled > 0,
                    "filled=" + filled + "/" + checkedNonSelf);
            }

            var toGo = cal.SenbatsuAnnounceWeek - GameClock.Week;
            Note("選考発表週まで " + toGo + " 週");
            if (toGo > 0)
            {
                var fundsBefore = ManagerService.Manager.Funds;
                EventService.Clear();
                GameClock.Advance(toGo);
                yield return null;
                Check("選考発表週に到達", GameClock.Week == cal.SenbatsuAnnounceWeek,
                    "week=" + GameClock.Week);

                // 発表週は通常モードのまま（issue #1864）＝大会モードへは入らず、開幕週まで控える。
                Check("発表週は通常モードのまま", GameSession.Current.Mode == GameMode.Normal,
                    "mode=" + GameSession.Current.Mode);
                var selected = GameSession.Current.PendingSenbatsuOpeningHasManager;
                Note("センバツ: " + (selected ? "選出（開幕週待ち）" : "選外/観戦（開幕週待ち）"));

                if (selected)
                {
                    Check("激励金で部費が増えた", ManagerService.Manager.Funds > fundsBefore,
                        fundsBefore + " → " + ManagerService.Manager.Funds);
                    CheckQueued("senbatsu_berth_donation");
                }
                else
                {
                    var notSelected = HasQueued("senbatsu_not_selected");
                    var notEntered = HasQueued("senbatsu_not_entered");
                    // 秋の地区大会に出た年は選外の場面、出ていない年は短い場面（どちらか1つだけ・#1732）。
                    Check("選外の場面と地区大会に出ていない年の場面は、どちらか1つだけ",
                        notSelected != notEntered,
                        "not_selected=" + notSelected + " not_entered=" + notEntered);
                }

                // 開幕週（既定3月19日が入る暦週）まで、通常の週を挟んで進める（issue #1864。練習・練習試合・
                // 入部予定者の確定［第46週］などが普通に回ることの確認を兼ねる）。
                var openWeek = TournamentDate.OpeningWeek(TournamentEntry.Schedule, cal, TournamentKind.SenbatsuKoshien);
                var toOpen = openWeek - GameClock.Week;
                Note("開幕週まで " + toOpen + " 週（選考発表からの通常運行）");
                EventService.Clear();
                if (toOpen > 0) GameClock.Advance(toOpen);
                yield return null;
                Check("開幕週に到達", GameClock.Week == openWeek, "week=" + GameClock.Week);

                if (selected)
                {
                    Check("開幕週に対話モードへ入った",
                        GameSession.Current.InTournament && GameSession.Current.Kind == TournamentKind.SenbatsuKoshien,
                        "mode=" + GameSession.Current.Mode);
                    CheckQueued("senbatsu_draw");
                    Check("出場校が32校", GameSession.Current.Field.Count == 32,
                        "field=" + GameSession.Current.Field.Count);
                    yield return StartCoroutine(PlayChainToCompletion());
                }
                else
                {
                    var spectated = GameSession.Current.HasSpectatedSenbatsu;
                    Check("開幕週に観るだけのセンバツへ入った", spectated, "spectated=" + spectated);
                    if (spectated)
                        Check("観戦の出場校が32校", GameSession.Current.SenbatsuField.Count == 32,
                            "field=" + GameSession.Current.SenbatsuField.Count);
                }
            }

            // 出場歴の文言（春）が付いていること。
            var recordsBook = GameSession.Current.Records;
            var missing = 0;
            var checkedCount = 0;
            foreach (var id in pending ?? new System.Collections.Generic.List<int>())
            {
                checkedCount++;
                if (string.IsNullOrEmpty(recordsBook.For(id).SpringAppearanceLabel)) missing++;
            }
            Check("センバツ32校に出場歴の文言が付いた", missing == 0,
                "未記録 " + missing + "/" + checkedCount + " 校");

            Debug.Log("[SBFLOW] " + (_fail == 0 ? "PASS" : "FAIL(" + _fail + ")") + "\n" + _log);
        }

        /// <summary>
        /// 対話中の大会があれば決着まで消化し、結果を閉じる（連鎖で次の大会へ入ればそれも消化する）。
        /// 秋季県大会→地区大会→神宮大会の連鎖を1本のループで追う。
        /// </summary>
        /// <summary>連鎖の途中で入った大会の種別（地区予選→県大会の順に入ったかの確認用）。</summary>
        private readonly System.Collections.Generic.HashSet<TournamentKind> _seenKinds
            = new System.Collections.Generic.HashSet<TournamentKind>();

        private IEnumerator PlayChainToCompletion()
        {
            var guard = 0;
            while (guard++ < 10)
            {
                if (GameSession.Current.InTournament)
                {
                    _seenKinds.Add(GameSession.Current.Kind);
                    LogPreview();
                }
                // 秋季県大会は夏の分割地区(SummerRegions)と違い県全体が1本の裏ブラケット（神奈川で212校規模）。
                // 背景解決はフレーム毎にスロットルされるため、自校の1ラウンド進行に複数フレームかかることがある
                // （実測: コルーチンでは60回試行してラウンド2までしか進まないが、フレーム制約のない直接呼び出しでは
                // 1呼び出し1ラウンドで即決着する＝ロジック自体は正しく、この上限だけが小さすぎた）。
                var matchGuard = 0;
                while (GameSession.Current.InTournament && !GameSession.Current.Runner.Finished && matchGuard++ < 400)
                {
                    GameSession.Current.PlayMatch();
                    GameSession.Current.ConsumeResult();
                    yield return null;
                }
                if (GameSession.Current.PendingTournamentWrapUp == null) yield break;
                var kind = GameSession.Current.PendingTournamentWrapUp.Kind;
                var champ = GameSession.Current.LastOutcome != null && GameSession.Current.LastOutcome.IsChampion;
                Note(kind + " の結果: " + (champ ? "優勝" : "敗退"));
                HomeState.Current.DismissResult();
                yield return null;
            }
        }

        /// <summary>
        /// 地区大会・神宮大会の開幕待ち（issue #1847）を1つ分進める。前段の大会の後始末時点で間隔が
        /// 空かず既に即座連鎖済み（控えが空）なら何もしない。控えがあれば通常モードのまま開幕週まで進め、
        /// 開幕週で対話（自校出場）／観ずに同期解決（非出場）のどちらに入ったかを確かめる。
        /// </summary>
        private IEnumerator AdvanceThroughPendingOpening(TournamentKind kind, SeasonCalendar cal)
        {
            int fieldCount;
            bool hasManager;
            switch (kind)
            {
                case TournamentKind.Regional:
                    fieldCount = GameSession.Current.PendingRegionalOpeningFieldIds.Count;
                    hasManager = GameSession.Current.PendingRegionalOpeningHasManager;
                    break;
                case TournamentKind.Jingu:
                    fieldCount = GameSession.Current.PendingJinguOpeningFieldIds.Count;
                    hasManager = GameSession.Current.PendingJinguOpeningHasManager;
                    break;
                default:
                    yield break;
            }

            if (fieldCount == 0)
            {
                Note(kind + ": 控えなし（間隔が空かず既に即座連鎖済み、または自地区が未整備）");
                yield break;
            }

            var openWeek = TournamentDate.OpeningWeek(TournamentEntry.Schedule, cal, kind);
            var toOpen = openWeek - GameClock.Week;
            Note(kind + ": 開幕週まで " + toOpen + " 週（控え=" + fieldCount + "校・自校出場=" + hasManager + "）");
            EventService.Clear();
            if (toOpen > 0) GameClock.Advance(toOpen);
            yield return null;
            Check(kind + " 開幕週に到達", GameClock.Week == openWeek, "week=" + GameClock.Week);

            if (hasManager)
            {
                Check(kind + " 開幕週に対話モードへ入った",
                    GameSession.Current.InTournament && GameSession.Current.Kind == kind,
                    "mode=" + GameSession.Current.Mode);
                yield return StartCoroutine(PlayChainToCompletion());
            }
            else
            {
                Check(kind + " 開幕週に観ずに同期解決した（対話モードへ入らない）",
                    GameSession.Current.Mode == GameMode.Normal, "mode=" + GameSession.Current.Mode);
            }
        }

        /// <summary>0＝ブーストしない（平均的な強さのまま＝途中で観戦/選外へ落ちる分岐を確かめる用）。
        /// 実行前に書き換えて使う使い捨てのつまみ（本体コードには出てこない）。</summary>
        private const int BoostLevel = 95;
        private const int BoostCap = 99;

        private static void BoostManagerRoster(int level, int cap)
        {
            if (level <= 0) return;
            foreach (var p in RosterService.Roster)
            {
                foreach (var k in AbilityKinds.All)
                {
                    p.SetCap(k, cap);
                    p.SetLevel(k, level);
                }
                p.Mental = System.Math.Min(95, level);
                p.ConditionValue = 1.0;
            }
        }

        private void Check(string what, bool ok, string detail = null)
        {
            if (!ok) _fail++;
            _log.Append(ok ? "  ok   " : "  FAIL ").Append(what);
            if (!string.IsNullOrEmpty(detail)) _log.Append("  [").Append(detail).Append(']');
            _log.Append('\n');
        }

        private static int CountQueued(string eventId)
        {
            var n = 0;
            foreach (var e in EventService.Pending) if (e.Id == eventId) n++;
            return n;
        }

        private bool HasQueued(string eventId)
        {
            foreach (var e in EventService.Pending) if (e.Id == eventId) return true;
            return false;
        }

        private void CheckQueued(string eventId) => Check("ノベルに " + eventId + " が積まれた", HasQueued(eventId),
            "pending=" + EventService.Pending.Count);

        private void Note(string text) => _log.Append("  ・    ").Append(text).Append('\n');

        /// <summary>
        /// 大会展望（TournamentPreviewState.Build）を今の対話中大会に対して1回組んでみる（設計書05 §1.5b
        /// 計画F6の検証）。地区大会・神宮大会・センバツ本戦それぞれの見出し文言・出場校一覧の有無だけ確かめる
        /// （UIのレイアウトはControllerが既存のまま描くだけなので、ここではUnityEngine非依存のViewModelを見る）。
        /// </summary>
        private void LogPreview()
        {
            var kind = GameSession.Current.Kind;
            var v = new TournamentPreviewState().Build();
            Check(kind + " の展望が組めた", v != null, "kind=" + kind);
            if (v == null) return;
            Note("展望[" + kind + "]: " + v.Title + " ／ " + v.Meta
                + " ／ 出場一覧=" + v.Entrants.Count + "件");
        }

    }
}
#endif
