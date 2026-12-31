using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using UnityEngine;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// セーブ/ロードの Shell 側入口（issue #507 F0）。「形」（スキーマ・往復）は engine の <see cref="SaveCodec"/> が
    /// 担い、ここは全 static サービスからの収集・復元と、gzip 圧縮＋<c>Application.persistentDataPath</c> への
    /// ファイル IO だけを持つ（設計: 書き出しは Shell・形は engine）。
    ///
    /// <para>スロット管理UI・タイトル接続は F1（issue #508）、ゲーム中のセーブ導線・「タイトルへ戻る」導線は
    /// F2（issue #509）でこの土台（Capture/Restore/Reset＋ファイル読み書き）の上に配線した。
    /// <b>オートセーブは廃止</b>（監督決定 2026-08-09）＝保存はプレイヤーが手動3枠へ行う明示操作だけ。</para>
    ///
    /// <para><b>大会中でも試合と試合の間なら保存できる</b>（issue #565 F1。#483 論点3「大会中は不可」の撤回）。
    /// 進行体 <c>TournamentRunner</c> の可変状態はセーブ DTO に載る。<b>観戦中（MatchProgression を持つ）の
    /// 中断セーブだけは対象外</b>で、これは F2。</para>
    /// </summary>
    public static class SaveGameIO
    {
        public const string Extension = ".sav";

        /// <summary>
        /// 保存できる局面か。大会中でも「試合と試合の間」なら保存できる（issue #565 F1）が、
        /// <b>まだ確定していない副作用を抱えた局面では保存しない</b>。保存すると復元後にその副作用
        /// （週送り・通知・戦績の畳み込み）が失われ、進行が詰まったり戦績が欠けたりする。
        ///
        /// <list type="bullet">
        /// <item>観戦中の自校戦がある（<c>Runner.CanCaptureState</c>）＝F2 の対象</item>
        /// <item>試合結果モーダルの表示待ち（<c>ResultPending</c>）＝結果を見る前に落ちると結果が消える</item>
        /// <item>大会終了の後始末待ち（<c>PendingTournamentWrapUp</c>）＝週送りと通知フィードがここで走る</item>
        /// <item>残りブラケットの背景消化中（<c>BracketFoldPending</c>, issue #529）＝通算戦績が未確定</item>
        /// <item>試合開始フローの途中（<c>AwaitingMatchStart</c>・練習試合フロー）＝スタメンを保存しないため</item>
        /// <item>見せていないイベントの場面がある（<c>EventService.HasPending</c>・issue #1115）＝キューはセーブに載らない。
        /// 選択肢つきイベント・スカウトの分野選び・ドラフト結果の場面が、ロードで選ばれないまま消える</item>
        /// <item>年契約の更新の待ち（<c>ContractRenewalService.Pending</c>）＝待ちはセーブに載らない。
        /// 待ち中に保存してロードすると更新画面が出ず、段を選べないまま自動更新になる</item>
        /// <item>年度のまとめの待ち（<c>YearSummaryService.Pending</c>・issue #3571）＝セーブに載らない</item>
        /// </list>
        /// </summary>
        public static bool CanSave
        {
            get
            {
                var s = GameSession.Current;
                if (s.BracketFoldPending || s.ResultPending || s.PendingTournamentWrapUp != null) return false;
                if (s.AwaitingMatchStart || s.PendingMatchIsPractice) return false;
                if (EventService.HasPending) return false;
                if (ContractRenewalService.Pending || YearSummaryService.Pending) return false;
                if (s.Mode == GameMode.Tournament && (s.Runner == null || !s.Runner.CanCaptureState)) return false;
                return true;
            }
        }

        /// <summary>
        /// <see cref="CanSave"/> が false の理由（UI に1行で出す）。true のときは空文字。
        /// <b>UI 側で条件を書き写さない</b>＝条件が増えたときに片方だけ直して表示と実挙動が食い違う
        /// （実測ではなく構造の問題。issue #565 で条件が2つから5つへ増えたのが契機）。
        /// </summary>
        public static string SaveDisabledReason()
        {
            var s = GameSession.Current;
            if (s.BracketFoldPending) return "大会結果を集計中はセーブできません（集計完了までお待ちください）。";
            if (s.Mode == GameMode.Tournament && s.Runner != null && !s.Runner.CanCaptureState)
                return "試合の観戦中はセーブできません（試合を終えるとセーブできます）。";
            if (s.ResultPending || s.PendingTournamentWrapUp != null)
                return "試合結果を確認するとセーブできます。";
            if (s.AwaitingMatchStart || s.PendingMatchIsPractice)
                return "試合の準備中はセーブできません（ホームに戻るとセーブできます）。";
            if (EventService.HasPending)
                return "イベントの場面が残っています（ホームで見終えるとセーブできます）。";
            if (YearSummaryService.Pending)
                return "年度のまとめが残っています（ホームで見終えるとセーブできます）。";
            if (ContractRenewalService.Pending)
                return "年契約の更新が残っています（ホームで確定するとセーブできます）。";
            return "";
        }

        /// <summary>
        /// この進行を最後に保存／読込した時点（null＝一度も保存していない・保存した枠を消した）。オートセーブを廃止した
        /// （監督決定 2026-08-09）ぶん「保存しないと失う進行」が見えなくなるため、「タイトルへ戻る」の
        /// 確認ダイアログがここを読んで経過を出す。<b>セーブ対象ではない</b>（セッション内の目安）。
        /// </summary>
        public static SavePoint? LastSavedAt { get; private set; }

        /// <summary>
        /// 最後の保存・読込の後に、日も週も進まない進行（試合の消化・イベントの選択・部費や契約の変更）があったか（issue #2934）。
        /// 保存・読込・新規開始で下ろす。<b>セーブ対象ではない</b>（セッション内の目安）。
        /// </summary>
        public static bool UnsavedProgress { get; private set; }

        /// <summary>保存後に進行が動いたことを記す（試合の結果反映・イベントの選択・購入・契約・スカウトの訪問）。</summary>
        public static void MarkProgress() => UnsavedProgress = true;

        /// <summary>
        /// この進行を最後に保存／読込したファイル（null＝新しく始めてまだ保存していない）。セーブデータ画面が
        /// 「プレイ中」の枠を決めるのに使う。<b>セーブ対象ではない</b>（セッション内の目安）。
        /// </summary>
        public static string ActivePath { get; private set; }

        /// <summary>
        /// 「プレイ中」の枠の記録を消す（その枠のファイルを削除したとき）。最後の保存の記録も消す＝消した枠を指して
        /// 「保存済み」と言わない（issue #2577）。
        /// </summary>
        public static void ForgetActivePath()
        {
            ActivePath = null;
            LastSavedAt = null;
            UnsavedProgress = false;
        }

        /// <summary>全 static サービスから現在状態を集めて DTO を組む。</summary>
        public static SaveState Capture()
        {
            var s = new SaveState();
            GameSeed.Capture(s);
            GameClock.Capture(s);
            RosterService.Capture(s);
            ProspectService.Capture(s);
            ScoutService.Capture(s);
            ManagerService.Capture(s);
            NationService.Capture(s);
            GameSession.Current.Capture(s);
            NewTeamService.Capture(s);
            UniformNumberService.Capture(s);
            ManagerTransferService.Capture(s);
            TeamColorProvider.Capture(s);
            DraftService.Capture(s);
            EventService.Capture(s);
            TutorialService.Capture(s);
            TrainingBoostService.Capture(s);
            TrainingTemplateService.Capture(s);
            s.Summary = SaveSummaries.Current();   // 一覧のカード用の概要（表示専用・復元には使わない）
            return s;
        }

        /// <summary>
        /// DTO を全 static サービスへ押し戻す（種→暦→部員→監督→全国→セッション→新チーム→色）。
        /// 大会中のセーブなら最後に進行体を組み直す（issue #565 F1。<b>全国ロスター・今大会成績を
        /// 復元した後</b>でないと resolver が空の全国を掴む＝必ずこの順で呼ぶ）。
        /// </summary>
        public static void Restore(SaveState s)
        {
            OpponentRank.Clear();
            GameSeed.Restore(s);
            GameClock.Restore(s);
            RosterService.Restore(s);
            // 読み直しごとに今週の調子の波を引き直す（issue #1855）。GameSeed.Restore が塩を引いた後・部員を据えた後。
            RosterService.RerollWeeklyCondition();
            ProspectService.Restore(s);   // ロスターの後（合流済み学年は実体をロスター側だけが持つ）
            ScoutService.Restore(s);
            ManagerService.Restore(s);
            NationService.Restore(s);
            GameSession.Current.Restore(s);
            NewTeamService.Restore(s);
            UniformNumberService.Restore(s);
            ManagerTransferService.Restore(s);
            TeamColorProvider.Restore(s);
            // 教え子名鑑はロスター**と**成績の後（issue #586）。復元時にバンドの基準を採り直すため、
            // 部員（RosterService）と公式戦通算（GameSession.Stats）の両方が据わっている必要がある。
            DraftService.Restore(s);
            EventService.Restore(s);
            TutorialService.Restore(s);
            TrainingBoostService.Restore(s);
            TrainingTemplateService.Restore(s);
            if (s.Tournament != null) TournamentEntry.RestoreRunner(s.Tournament);
            // 観るだけの甲子園（自校が出場していない年）。対話モードの大会とは排他なので順序は問わない。
            if (s.Koshien != null) KoshienEntry.RestoreSpectated(s.Koshien);
            // 観るだけのセンバツ（自校が選ばれていない年）。同上。
            if (s.Senbatsu != null) SenbatsuEntry.RestoreSpectated(s.Senbatsu);
            // 代表校の県予選／地区大会成績の積み残しを背景で積み直す（issue #1116）。進行体を組み直した後。
            QualifierStatsRecovery.ResumeAfterLoad(s);
            // 復元の途中で引かれた半端な値が控えに残らないよう、末尾でも捨てる（issue #2561）。
            OpponentRank.Clear();
        }

        /// <summary>
        /// 新規ゲーム開始のための完全リセット（全 static サービスを初期状態へ）。母種は次の非決定採取に任せる。
        /// 自校の同定（校名・県・地区）も既定（桜丘・神奈川・地区なし）へ戻す＝
        /// <see cref="NationService.Reset"/> はキャッシュしか捨てないので明示で戻す。
        /// </summary>
        public static void ResetForNewGame()
        {
            AutumnBackgroundSim.Clear();   // 他県の秋の順位（static に残る）。全国を作り直す前に、走っている分を待って捨てる
            OpponentRank.Clear();
            GameSeed.RerollForNewGame();
            RosterService.Reset();
            ManagerService.Reset();
            NationService.Reset();
            NationService.SetSchoolIdentity(
                NationService.DefaultSchoolName, NationService.DefaultPrefectureId, null);
            GameSession.Current.ResetForNewGame();
            NewTeamService.Clear();
            UniformNumberService.Clear();
            ManagerTransferService.Clear();
            TeamColorProvider.Clear();
            EventService.Clear();
            TutorialService.Reset();
            TrainingBoostService.Clear();
            TrainingTemplateService.Clear();
            GameClock.Reset();
            LastSavedAt = null;   // 新しい進行＝まだ一度も保存していない
            UnsavedProgress = false;
            ActivePath = null;
        }

        /// <summary>
        /// 新設校として新規ゲームを開始する（issue #585）。<see cref="ResetForNewGame"/> の後に
        /// プレイヤーが決めた同定を据え、初回のロスター生成を「1年生10人だけ」に切り替える。
        /// 新規ゲーム設定画面の「この高校ではじめる」がここだけを通る＝開始手順を2箇所に書かない。
        /// </summary>
        public static void StartNewSchool(string schoolName, int prefectureId, int? districtId,
            StartStrength startStrength = StartStrength.Weak)
            => StartNewSchoolCore(schoolName, prefectureId, districtId, null, startStrength);

#if KOKOSIM_BENCHMARK || KOKOSIM_DEBUG || UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>母種を固定して新設校を始める（ベンチマークモード・issue #1314）。ロスター生成が母種を読む前に据える。</summary>
        public static void StartNewSchool(string schoolName, int prefectureId, int? districtId, ulong masterSeed,
            StartStrength startStrength = StartStrength.Weak)
            => StartNewSchoolCore(schoolName, prefectureId, districtId, masterSeed, startStrength);
#endif

        private static void StartNewSchoolCore(string schoolName, int prefectureId, int? districtId, ulong? masterSeed,
            StartStrength startStrength)
        {
            ResetForNewGame();
#if KOKOSIM_BENCHMARK || KOKOSIM_DEBUG || UNITY_EDITOR || DEVELOPMENT_BUILD
            if (masterSeed is { } seed) GameSeed.Reset(seed);
#endif
            NationService.SetSchoolIdentity(schoolName, prefectureId, districtId);
            // 創部した年（新規ゲームの1年目）の春季大会は出ない＝最初から辞退にしておく。ホームの「春の大会まで」も出ず、
            // 出場確認の会話の代わりに見送りの知らせ（data/events.yaml の spring_first_year_skip）が出る。夏はノーシード。
            // ロードではセーブの値で上書きされる。暦は ResetForNewGame で1年目に戻してある。
            GameSession.Current.DecideSpring(false);
            // 始めるときの強さ（体験版だけ選べる・issue #2288）。弱小は何も上書きしない＝製品版の開始と1ビットも変わらない。
            // 中堅・強豪は1年生の才能中心と開始名声だけを上げる（部費・信頼度は新任水準のまま）。才能中心は県の大きさ
            // （夏の区画の出場校数＝区画の学校＋自校。北海道・東京は区画ごと）で決まる（issue #2298・#2365）。
            var startCoeff = new StartStrengthCoefficients();
            // 北海道は校数でなく区画で南北とも「中」に固定（issue #2601）。
            var prefectureSize = startStrength == StartStrength.Weak ? PrefectureSize.Medium
                : StartStrengths.SizeFor(NationService.Nation, prefectureId, districtId, startCoeff);
            RosterService.ResetAsNewSchool(StartStrengths.TalentCenter(startStrength, startCoeff, prefectureSize));
            if (StartStrengths.Fame(startStrength, startCoeff) is { } fame) ManagerService.Manager.Fame = fame;
            // マネージャー（NPC）が1人付く: 新設校は1年（issue #1430）。独立ストリーム（不変条件#2）。
            TeamManagerLifecycle.AssignForNewSchool(
                ManagerService.Manager, new Xoshiro256Random(GameSeed.Master ^ YearStreams.ManagerNewSchool));
        }

        /// <summary>既定のセーブ先（persistentDataPath/kokosim/&lt;slot&gt;.sav）。スロットUI接続は F1。</summary>
        public static string PathForSlot(string slot = "slot0")
            => Path.Combine(SaveDirectory, slot + Extension);

        /// <summary>セーブの置き場所。エディタの撮影・テストの間だけ <see cref="SaveSandbox"/> が別の場所へ離す（issue #2578）。</summary>
        private static string SaveDirectory
        {
            get
            {
#if UNITY_EDITOR
                if (SaveSandbox.Directory != null) return SaveSandbox.Directory;
#endif
                return Path.Combine(Application.persistentDataPath, "kokosim");
            }
        }

        /// <summary>
        /// 現在状態を JSON+gzip でファイルへ書き出す。保存できない局面（<see cref="CanSave"/>）では書かず false。
        ///
        /// <para>大会中は<b>全国裏試合の背景シムを完了まで待ってから</b>写す（issue #565 論点1＝(a)）。
        /// 待たずに保存すると、他46県の途中結果を焼いたセーブができる。ロード後に背景シムを
        /// 再開する手立ては無い（進捗を保存していない）ので、その県の成績は<b>永久に欠ける</b>。
        /// 待ち時間が出るのはこのためで、単なる作法ではない。</para>
        ///
        /// <para>甲子園・センバツの代表校の県予選／地区大会成績を積む背景・残りブラケット消化・自県裏カードの
        /// 先読みも同じ理由で待つ（issue #1116・#1226）。待たないと積みかけの帳簿を写し、
        /// 積む側のスレッドと読む側が同じ帳簿を同時に触る。待つシムの組み合わせは
        /// <see cref="BackgroundSims.EnsureAllCompleted"/> に集約してある。</para>
        /// </summary>
        public static bool Save(string path)
        {
            var state = BeginSave();
            if (state == null) return false;
            if (!WriteState(path, state)) return false;
            CompleteSave(path, state);
            return true;
        }

        // ── セーブの3段（セーブデータ画面は LoadingJob で段ごとにコマをまたぐ＝待つ間も絵が動く） ──
        // 1) BeginSave（メインスレッド）: 裏シムを畳んで全サービスから状態を写す
        // 2) WriteState（別スレッド可）: 変換・圧縮・ファイル書き出し。共有状態には触らない
        // 3) CompleteSave（メインスレッド）: ブラウザ版の書き出し・「プレイ中」の枠の記録
        // 2) の間はメインスレッドが状態を書き換えないこと（幕が操作を塞ぎ、裏シムは 1) で止めてある）。

        /// <summary>セーブの1段目（メインスレッド）。保存できない局面は null。</summary>
        public static SaveState BeginSave()
        {
            if (!CanSave) return null;
            // issue #1226: 待つシムの組み合わせを呼び先ごとに書き分けない。セーブは全国のロスターを書き換えない＝
            // 観るだけの甲子園／センバツで温めた結果は残す（issue #2239）。
            BackgroundSims.EnsureAllCompleted(rostersMayChange: false);
            return Capture();
        }

        /// <summary>セーブの2段目（別スレッドで呼んでよい）。変換・圧縮・原子的な書き出し。失敗は false。</summary>
        public static bool WriteState(string path, SaveState state)
        {
            var raw = Encoding.UTF8.GetBytes(SaveCodec.Serialize(state));
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            return TryWriteAtomic(path, raw);
        }

        /// <summary>セーブの3段目（メインスレッド）。書き出しが成功したときだけ呼ぶ。</summary>
        public static void CompleteSave(string path, SaveState state)
        {
            WebStorage.Flush();   // ブラウザ版は IndexedDB へ書き出さないと開き直しで消える
            LastSavedAt = SavePoint.Of(state);
            UnsavedProgress = false;
            ActivePath = path;
            // セーブの前に止めた自校の山の外の先読み（issue #2240）を続きから始め直す（解き終えた分はキャッシュに当たる）
            GameSession.Current?.ResumeLookahead();
        }

        /// <summary>
        /// 一時ファイルへ gzip を書ききってから本来のパスへ置き換える。<c>File.Create(path)</c> で直接書くと
        /// 既存スロットを先に切り詰めるので、書き込み中のクラッシュ・強制終了・ディスクフルで旧セーブごと壊れる。
        /// 置き換えは同一ディレクトリ内なので、途中で落ちても旧ファイルか新ファイルのどちらかが丸ごと残る。
        /// 失敗は握って false（旧ファイルは無傷）。
        /// </summary>
        private static bool TryWriteAtomic(string path, byte[] raw)
        {
            var tmp = path + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    using (var gz = new GZipStream(fs, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                        gz.Write(raw, 0, raw.Length);
                    fs.Flush(true);   // OS キャッシュ止まりのまま置き換えると、電源断で空ファイルが残り得る
                }
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning($"[セーブ] 書き込み失敗（{path}）: {e.Message}");
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { /* 後始末の失敗は無視 */ }
                return false;
            }
        }

        /// <summary>
        /// ファイルを読み、gunzip→復元して全サービスへ適用する。読めなければ false（例外で落ちない）。
        ///
        /// <para><b>読む前に旧進行の裏シムの完了を待つ</b>（issue #1226）。待たずに static 状態を差し替えると、
        /// 旧ワーカー（全国裏試合・残りブラケット・予選成績の打ち直し・自県裏カードの先読み）が
        /// <see cref="NationService.YearLedger"/> 等の static 経路へ書き込み続け、読み込んだ別セーブの
        /// 結果へ旧進行の値が混ざる。<see cref="BackgroundSims.EnsureAllCompleted"/> で旧進行のぶんを
        /// 先に畳んでから <see cref="Restore"/> する＝旧ワーカーの書き込みは「差し替え前」で確定する。</para>
        /// </summary>
        public static bool Load(string path, out string error)
        {
            return TryReadState(path, out var state, out error) && TryApplyLoaded(path, state, out error);
        }

        /// <summary>ロードの1段目（別スレッドで呼んでよい）。読み込み・展開・変換。共有状態には触らない。</summary>
        public static bool TryReadState(string path, out SaveState state, out string error)
        {
            state = null;
            if (!TryReadText(path, out var json, out error)) return false;
            return SaveCodec.TryDeserialize(json, out state, out error);
        }

        /// <summary>
        /// ロードの2段目（メインスレッド）。旧進行の裏シムを畳んでから全サービスへ戻す。途中で失敗したら
        /// （中身は読めるのに出場校が全国に見つからない等）、半分だけ入れ替わった状態を残さず初期状態へ戻して false を返す
        /// ＝壊れた状態のまま遊ぶ・元のセーブへ上書きすることが起きない（issue #2509）。呼び出し側はタイトルへ移すこと。
        /// </summary>
        public static bool TryApplyLoaded(string path, SaveState state, out string error)
        {
            try
            {
                ApplyLoaded(path, state);
                error = "";
                return true;
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogException(e);
                OtherDistrictBackgroundSim.Cancel();   // 途中まで据えた進行が裏処理を始めていることがある
                BackgroundSims.EnsureAllCompleted();
                ResetForNewGame();
                KokoSim.Unity.Home.HomeState.Reset();
                error = "このデータは読み込めませんでした。";
                return false;
            }
        }

        private static void ApplyLoaded(string path, SaveState state)
        {
            OtherDistrictBackgroundSim.Cancel();   // 旧進行の地区予選の残りは要らない（読み込んだ側が要るなら解き直す・issue #2497）
            BackgroundSims.EnsureAllCompleted();
            Restore(state);
            // 読んだ直後は「その地点が保存済み」＝未保存の経過は0週から数え直す。
            LastSavedAt = SavePoint.Of(state);
            UnsavedProgress = false;
            ActivePath = path;
        }

        /// <summary>
        /// ファイルを読み gunzip して JSON テキストを返す（復元はしない）。読めなければ false（例外で落ちない）。
        /// <see cref="Load"/> の経路（一覧の見出しは <see cref="TryPeekHeader"/> で流し読みする）。
        /// </summary>
        public static bool TryReadText(string path, out string json, out string error)
        {
            json = "";
            error = "";
            try
            {
                if (!File.Exists(path)) { error = "セーブが無い"; return false; }
                using var fs = File.OpenRead(path);
                using var gz = new GZipStream(fs, CompressionMode.Decompress);
                using var reader = new StreamReader(gz, Encoding.UTF8);
                json = reader.ReadToEnd();
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                Debug.LogWarning($"[セーブ] 読み取り失敗（{path}）: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// スロット一覧用の見出しを、gunzip しながら流し読みする（issue #660）。展開後の文字列を作らず、
        /// 中身も組み立てない（<see cref="SaveCodec.PeekHeader(TextReader)"/>）。読めなければ null（例外で落ちない）。
        /// </summary>
        public static SaveHeader? TryPeekHeader(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using var fs = File.OpenRead(path);
                using var gz = new GZipStream(fs, CompressionMode.Decompress);
                using var reader = new StreamReader(gz, Encoding.UTF8);
                return SaveCodec.PeekHeader(reader);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[セーブ] 見出しの読み取り失敗（{path}）: {e.Message}");
                return null;
            }
        }
    }
}
