using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using KokoSim.Engine.Saves;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// セーブスロット一覧行の表示用スナップショット（issue #508）。存在しない/壊れているスロットも
    /// 例外にせずこの形で表す（<see cref="Exists"/>/<see cref="Corrupt"/> で区別）。
    /// </summary>
    public readonly struct SaveSlotInfo
    {
        public string SlotId { get; }
        public bool Exists { get; }
        public bool Corrupt { get; }
        public int Week { get; }
        public int YearIndex { get; }
        public DateTime SavedAt { get; }

        /// <summary>
        /// そのセーブに保存されている自校名（issue #624）。<b>実行中の自校名ではない</b>＝
        /// スロットごとに別の校名が出る。v3以前の旧セーブには入っていないので
        /// <see cref="SchoolNameOrDefault"/> が既定（桜丘）へ落とす。
        /// </summary>
        public string SchoolName { get; }

        /// <summary>表示用の校名。旧セーブ（校名なし）は Migrate と同じ既定「桜丘」。</summary>
        public string SchoolNameOrDefault =>
            string.IsNullOrEmpty(SchoolName) ? "桜丘" : SchoolName;

        /// <summary>
        /// 表示用の週（"M月W週"）。<see cref="Week"/> は0基点の内部値（0＝4月1週）なので生で出さず、
        /// トップバーと同じ <see cref="SeasonClock.CompactLabel"/> を通す（issue #1528）。
        /// </summary>
        public string WeekLabel => SeasonClock.CompactLabel(YearIndex, Week);

        /// <summary>一覧行の「年度/週」欄（"1/4月1週"）。週は <see cref="WeekLabel"/>。</summary>
        public string ListLabel => YearIndex + "/" + WeekLabel;

        /// <summary>本拠県（JIS順0基点）。v3以前のセーブには無い＝null（画面は「—」）。</summary>
        public int? PrefectureId { get; }

        /// <summary>保存した時点の概要（時期・チーム総合・監督通算・甲子園出場）。概要を書く前のセーブは null（画面は「—」）。</summary>
        public SaveSummary Summary { get; }

        public SaveSlotInfo(string slotId, bool exists, bool corrupt, int week, int yearIndex,
            DateTime savedAt, string schoolName = null, int? prefectureId = null, SaveSummary summary = null)
        {
            PrefectureId = prefectureId;
            Summary = summary;
            SlotId = slotId;
            Exists = exists;
            Corrupt = corrupt;
            Week = week;
            YearIndex = yearIndex;
            SavedAt = savedAt;
            SchoolName = schoolName;
        }
    }

    /// <summary>
    /// セーブスロット選択画面（<c>SaveSlotsController</c>）をどこから開いたか（issue #509 ／ タブは #565）。
    /// 同じ1画面を2つの入口から開くため、呼び出し側が遷移前に必ずこれを設定する
    /// （既定 <see cref="Title"/>＝安全側フォールバック）。
    ///
    /// <list type="bullet">
    /// <item><see cref="Title"/> — タイトルの「つづきから」。読込／削除だけ。まだどのシェルサービスも
    /// 遅延初期化されていないので<b>共通トップバーを出せない</b>（値を引くと初期化が走ってしまう）</item>
    /// <item><see cref="Tab"/> — 共通ナビの「システム」タブ。保存と「タイトルへ戻る」も出す（issue #730 でホームの
    /// ≡メニューから移設）。<b>トップバー（タブ帯）を出す</b>＝他のタブと同じ見え方にし、移動はタブで行う</item>
    /// </list>
    /// </summary>
    public enum SaveSlotsEntry { Title, Tab }

    /// <summary>読み込みの結果（<see cref="SaveSlots.LoadRoutine"/>）。</summary>
    public enum SaveLoadOutcome
    {
        /// <summary>読み込めた。</summary>
        Loaded,
        /// <summary>ファイルが読めない。遊んでいた進行には触っていない。</summary>
        Unreadable,
        /// <summary>戻す途中で失敗し、初期状態へ戻した（issue #2509）。遊んでいた進行はもう無い＝タイトルへ移すこと。</summary>
        Discarded,
    }

    /// <summary>
    /// セーブスロットの一覧・メタ読み取り・削除（issue #508 F1）。<b>手動3枠だけ</b>を固定で持つ
    /// （オート枠は廃止・監督決定 2026-08-09。保存はプレイヤーの明示操作だけにする）。
    /// 「形」は <see cref="SaveCodec"/>、ファイルIOは <see cref="SaveGameIO"/> に任せ、ここはスロットの
    /// 並び・存在確認・削除・保存/上書きの入口だけを持つ。
    ///
    /// <para>保存/上書きはゲーム中（<see cref="Entry"/> が <see cref="SaveSlotsEntry.Tab"/>）だけ UI に出す。タイトル経由（<see cref="SaveSlotsEntry.Title"/>）
    /// では「今保存すべき進行中のゲーム状態」が無いため出さない（オーナー判断・issue #508）。</para>
    /// </summary>
    public static class SaveSlots
    {
        /// <summary>直近の画面遷移元（<see cref="TitleController"/> / <c>ScreenRouter</c>（システムタブ）が
        /// <c>ShowDeferred("SaveSlots")</c> の直前に設定する）。</summary>
        public static SaveSlotsEntry Entry { get; set; } = SaveSlotsEntry.Title;

        /// <summary>次に画面を開いたとき警告の行に出す文（読み込みに失敗してタイトルのつづきからへ移すとき・issue #2509）。開いたら消える。</summary>
        public static string NoticeOnOpen { get; set; } = "";

        /// <summary>一覧の表示順（手動1〜3）。オート枠は廃止した（監督決定 2026-08-09）。</summary>
        public static readonly string[] AllSlotIds = { "manual1", "manual2", "manual3" };

        /// <summary>旧オートセーブのファイル名（廃止前の生成物。<see cref="PurgeLegacyAutoSave"/> だけが使う）。</summary>
        private const string LegacyAutoSlotId = "auto";

        public static string PathFor(string slotId) => SaveGameIO.PathForSlot(slotId);

        /// <summary>
        /// 旧オート枠のファイルを消す（オートセーブ廃止・2026-08-09）。一覧に出ない枠のファイルが残ると
        /// 「消せないのに容量だけ食う」＋「つづきからが活性なのに一覧が空」になるため、
        /// 活性判定（<see cref="AnySaveExists"/>）に入るたび片付ける。消せなくてもタイトルは開く＝
        /// <see cref="Delete"/> と同じ例外を握ってログだけ出す（issue #3012）。
        /// </summary>
        public static void PurgeLegacyAutoSave()
        {
            var path = PathFor(LegacyAutoSlotId);
            try
            {
                if (File.Exists(path)) { File.Delete(path); WebStorage.Flush(); }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                UnityEngine.Debug.LogException(e);
            }
        }

        /// <summary>どれか1枠にセーブのファイルがあるか（タイトル「つづきから」の活性判定）。壊れた枠でも true（中身は見ていない）。</summary>
        public static bool AnySaveExists()
        {
            PurgeLegacyAutoSave();
            foreach (var id in AllSlotIds)
                if (File.Exists(PathFor(id))) return true;
            return false;
        }

        /// <summary>
        /// スロット1枠ぶんの一覧行メタを読む（存在しない/壊れていても例外を投げない）。
        ///
        /// <para>同じファイル（更新時刻とサイズが同じ）は2回目から読み直さない（issue #660）。一覧画面は1回の
        /// 表示で既定スロット選び・一覧・詳細と同じ枠を何度も読むうえ、セーブは展開後 20MB 級になる。
        /// 保存・削除でファイルが変われば時刻かサイズが変わるので、自然に読み直される。</para>
        /// </summary>
        public static SaveSlotInfo ReadInfo(string slotId)
        {
            var path = PathFor(slotId);
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                InfoCache.Remove(path);
                return new SaveSlotInfo(slotId, exists: false, corrupt: false, week: 0, yearIndex: 0, savedAt: default);
            }

            var stamp = (file.LastWriteTimeUtc, file.Length);
            if (InfoCache.TryGetValue(path, out var hit) && hit.Stamp == stamp) return hit.Info;

            var savedAt = file.LastWriteTime;
            var info = SaveGameIO.TryPeekHeader(path) is { } header
                       && header.Version >= 1 && header.Version <= SaveCodec.CurrentVersion
                ? new SaveSlotInfo(slotId, exists: true, corrupt: false, header.Week, header.YearIndex,
                    savedAt, header.SchoolName, header.PrefectureId, header.Summary)
                : new SaveSlotInfo(slotId, exists: true, corrupt: true, week: 0, yearIndex: 0, savedAt);
            InfoCache[path] = (stamp, info);
            return info;
        }

        /// <summary>一覧行メタの控え（パス→読んだ時点の更新時刻・サイズと結果）。</summary>
        private static readonly Dictionary<string, ((DateTime, long) Stamp, SaveSlotInfo Info)> InfoCache = new();

        /// <summary>スロットへ現在状態を保存する（同期版。画面は SaveRoutine を使い、これを呼ぶのは Editor の SaveRoundTripProbe だけ）。</summary>
        public static bool Save(string slotId) => SaveGameIO.Save(PathFor(slotId));

        /// <summary>スロットから読み込んで全サービスへ復元する。</summary>
        public static bool Load(string slotId, out string error) => SaveGameIO.Load(PathFor(slotId), out error);

        /// <summary>
        /// 保存の手順（<see cref="LoadingJob"/> で回す）。裏のシムが止まるのをコマをまたいで待ち（絵が動く）、
        /// 状態を写すのはメインスレッド、変換・圧縮・書き出しは別スレッド。結果は <paramref name="done"/> へ
        /// （メインスレッドで）。中身は <see cref="Save"/> と同じ＝書き出すものは変わらない。
        /// </summary>
        public static IEnumerator SaveRoutine(string slotId, Action<bool> done)
        {
            yield return LoadingJob.WaitBackgroundIdle(rostersMayChange: false);
            var path = PathFor(slotId);
            var state = SaveGameIO.BeginSave();
            if (state == null) { done?.Invoke(false); yield break; }
            var ok = false;
            var write = LoadingJob.OnWorker(() => ok = SaveGameIO.WriteState(path, state));
            yield return write;
            if (write.Exception != null)
            {
                UnityEngine.Debug.LogException(write.Exception.GetBaseException());
                ok = false;
            }
            if (ok) SaveGameIO.CompleteSave(path, state);
            done?.Invoke(ok);
        }

        /// <summary>
        /// 読み込みの手順（<see cref="LoadingJob"/> で回す）。読み込み・展開・変換は別スレッドで先に済ませ、読めたときだけ
        /// 旧進行の裏のシムを畳んで、メインスレッドで全サービスへ戻す。結果は <paramref name="done"/> へ（失敗時は理由つき）。
        /// </summary>
        public static IEnumerator LoadRoutine(string slotId, Action<SaveLoadOutcome, string> done)
        {
            var path = PathFor(slotId);
            SaveState state = null;
            string error = null;
            var ok = false;
            var read = LoadingJob.OnWorker(() =>
            {
                ok = SaveGameIO.TryReadState(path, out var s, out var e);
                state = s;
                error = e;
            });
            yield return read;
            if (read.Exception != null)
            {
                UnityEngine.Debug.LogException(read.Exception.GetBaseException());
                ok = false;
            }
            if (!ok) { done?.Invoke(SaveLoadOutcome.Unreadable, error); yield break; }

            OtherDistrictBackgroundSim.Cancel();   // 旧進行の地区予選の残りは解き切らずに捨てる（issue #2497）
            yield return LoadingJob.WaitBackgroundIdle();
            var applied = SaveGameIO.TryApplyLoaded(path, state, out var applyError);
            done?.Invoke(applied ? SaveLoadOutcome.Loaded : SaveLoadOutcome.Discarded, applyError);
        }

        /// <summary>
        /// いま遊んでいる進行の枠か（この進行で最後に保存／読込した枠）。新しく始めてまだ保存していない間は
        /// どの枠でもない。
        /// </summary>
        public static bool IsActive(string slotId) => SaveGameIO.ActivePath == PathFor(slotId);

        /// <summary>スロットを削除する（存在しなければ何もしない）。ファイルを消せなければ false（枠はそのまま残る）。</summary>
        public static bool Delete(string slotId)
        {
            var path = PathFor(slotId);
            try
            {
                if (File.Exists(path)) { File.Delete(path); WebStorage.Flush(); }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                UnityEngine.Debug.LogException(e);
                return false;
            }
            if (IsActive(slotId)) SaveGameIO.ForgetActivePath();
            return true;
        }
    }
}
