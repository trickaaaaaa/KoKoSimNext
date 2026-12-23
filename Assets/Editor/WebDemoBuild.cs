#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.EditorTools;
using KokoSim.Unity.Match;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace KokoSim.UnityEditorTools
{
    /// <summary>
    /// ブラウザ体験版（unityroom 向け）のビルド（Web 体験版 #1323・steam-roadmap 段階5）。
    ///
    /// 容量を削るために、**ビルドの間だけ**次を変えて、終わったら必ず元へ戻す（製品版＝Windows には効かせない）:
    ///   ・球場メッシュは <see cref="KeptStadiumModels"/> だけ残す（ほかは Resources の外へ退避＝ビルドに入らない。
    ///     試合では標準の球場を寸法へ伸縮して描く既存の代わりに落ちる＝DuelStageRig.LoadStadiumAsset）
    ///   ・Windows 体験版（PlayerBuilder）の DemoExcludedResourceDirs と、ブラウザ版だけで外す <see cref="WebExcludedResourceDirs"/> を隠す
    ///     （場内放送の声。ブラウザ版では MatchAnnouncer.Available=false で鳴らさない）
    ///   ・曲の取り込みの品質とサンプルレートを下げる（Web には音の機種別設定が無いので既定値を一時的に書き換える。
    ///     効くのは品質で、サンプルレートだけ下げても変わらなかった。品質0.6/22.05kHz の音をオーナーが聞いて確認済み）
    ///   ・写真系の画像（イベント背景・立ち絵・タイトルの水彩）の WebGL 向け最大サイズを下げる（<see cref="TextureCaps"/>）。
    ///     Web の画面は 960×600 で、背景を 1600px・立ち絵（表示幅 208px）を 1024px のまま積む意味が無い
    ///   ・球場の絵（地面・外野の背景・観客）を WebGL 向けに圧縮する（同じく <see cref="TextureCaps"/>）。
    ///     取り込みが「圧縮なし」のままで、生の RGBA で約137MB（圧縮前）を積んでいた（2026-12-06 実測・Web 版 143MB）
    ///   ・弾道の判定テーブルを作って同梱する（<see cref="PackTrajectoryTables"/>。ブラウザで作ると最初の試合の前に約23秒待つ・#2409）
    ///   ・IL2CPP のコード生成を「サイズ優先」（wasm 13.7MB→11.1MB）
    /// 途中で落ちて戻し損ねても、次に回したときに最初に戻す（<see cref="RestoreLeftovers"/>）。
    ///
    /// 出力は2通り（どちらも Gzip。unityroom は Brotli を受け付けないため）:
    ///   ・手元で確かめる用: out/webdemo（Decompression Fallback あり＝素の http サーバでも開ける）
    ///   ・unityroom へ上げる用: out/unityroom（Decompression Fallback なし＝unityroom のアップロード画面の指定。
    ///     上げるのは中の Build フォルダ）
    /// 実行: メニュー「KokoSim/Build/ブラウザ体験版をビルド」「…（unityroom へ上げる用）」か
    ///   Unity -batchmode -quit -projectPath . -buildTarget WebGL -executeMethod KokoSim.UnityEditorTools.WebDemoBuild.Build
    ///   （unityroom 用は末尾を BuildForUnityroom に）
    /// </summary>
    public static class WebDemoBuild
    {
        /// <summary>残す球場モデル（それ以外の DuelStadiumMesh_*.asset は外す）。standard は Resources 名に接尾辞が無い。</summary>
        internal static readonly string[] KeptStadiumModels = { DuelStadiumMesh.StandardModel, "koshien" };

        /// <summary>
        /// ブラウザ版だけビルドから外すフォルダ（Windows 体験版には入る）。隠し方は PlayerBuilder.DemoExcludedResourceDirs と同じ。
        /// 場内放送の声（VOICEVOX:九州そら・約1,300本）は 2026-12-06 にオーナー判断で外した。ブラウザ版の音は1本ずつ
        /// AAC・44.1kHz に作り直され、品質を 0.4→0.2 に落としても 3.7MB しか減らない（0.1 も 0.2 と同じ＝ビットレートの下限）。
        /// 声を入れると 112〜116MB、外すと約90MB。
        /// </summary>
        internal static readonly string[] WebExcludedResourceDirs =
        {
            "Assets/KokoSim/Audio/Vendor/VoiceVox/Resources",
        };

        /// <summary>ビルドの間だけ隠すフォルダの全部（Windows 体験版と同じもの＋ブラウザ版だけのもの）。</summary>
        internal static string[] HiddenResourceDirs =>
            PlayerBuilder.DemoExcludedResourceDirs.Concat(WebExcludedResourceDirs).Distinct().ToArray();

        /// <summary>音のフォルダ → ビルドの間だけ使う品質とサンプルレート。</summary>
        internal static readonly (string Dir, float Quality, uint Rate)[] AudioRates =
        {
            ("Assets/KokoSim/Audio/Vendor/Suno", 0.6f, 22050),       // 応援の曲（素材は 44.1kHz）
        };

        /// <summary>
        /// 画像のフォルダと検索語 → ビルドの間だけ使う WebGL 向けの設定。
        /// MaxSize＝最大サイズ（長辺・0 は元のまま）、Compress＝「圧縮なし」の画像を圧縮する（形式は Automatic＝Web の既定）。
        /// どちらも指定が無ければ形式・圧縮・大きさは元のまま。
        /// タイトルのロゴは文字の輪郭が甘くなるうえ gzip で 0.5MB しかないので触らない（水彩だけ）。
        /// 球場の外野フェンスの数字（DuelFenceDigits）も同じ理由で圧縮しない（検索語に掛からない名前）。
        /// </summary>
        internal static readonly (string Dir, string Filter, int MaxSize, bool Compress)[] TextureCaps =
        {
            ("Assets/UI/Images/event-bg", "t:Texture2D", 1024, false),                            // イベント会話の背景（画面いっぱい・元は 1600×893）
            ("Assets/UI/Images/title", "t:Texture2D title-koshien-watercolor", 1024, false),     // タイトルの水彩（画面いっぱい・元は 1376×768）
            ("Assets/UI/Images/portraits", "t:Texture2D", 512, false),                           // 立ち絵（表示は幅 208px・元は 768×1024 前後）
            (StadiumDir, "t:Texture2D DuelGround", 0, true),     // 地面（DuelGround_standard 2048×4096・DuelGroundTex_*）
            (StadiumDir, "t:Texture2D DuelBackdrop", 0, true),   // 外野の背景（観客の入り3段ぶん・各 2048 角）
            (StadiumDir, "t:Texture2D DuelCrowdAtlas", 0, true), // 外野の観客の絵（1024×2048）
        };

        private const string StadiumDir = "Assets/KokoSim/Resources";
        /// <summary>退避先（Resources の外・gitignore）。中身が残っていれば前回の戻し損ね。</summary>
        internal const string ParkDir = "Assets/WebDemoParked";
        /// <summary>ビルドの間だけ置く生成物（弾道の表・gitignore）。終わったら消す。</summary>
        internal const string GeneratedDir = "Assets/WebDemoGenerated";
        /// <summary>音の設定の戻し用メモ（前回の戻し損ねを戻すため、ファイルに残す）。</summary>
        private const string AudioMemo = "Temp/webdemo-audio-restore.txt";
        /// <summary>
        /// 画像の設定の戻し先。書き換える前の .meta をそのまま写しておき、戻すときはファイルごと書き戻す
        /// （設定を API で戻すと、Unity が既定の機種別の項目を書き足して .meta に差分が残るため）。
        /// </summary>
        private const string TextureMetaBackupDir = "Temp/webdemo-texture-meta";
        private const string WebGLPlatform = "WebGL";

        [MenuItem("KokoSim/Build/ブラウザ体験版をビルド")]
        public static void Build() => Build("webdemo", decompressionFallback: true);

        [MenuItem("KokoSim/Build/ブラウザ体験版をビルド（unityroom へ上げる用）")]
        public static void BuildForUnityroom() => Build("unityroom", decompressionFallback: false);

        private static void Build(string outName, bool decompressionFallback)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var outDir = Path.Combine(root, "out", outName);
            bool batch = Application.isBatchMode;
            BuildSummary summary = default;
            bool ok = false;

            RestoreLeftovers();
            DuelAssetCatalogBaker.Bake();   // 索引は gitignore＝端末ごとに古いことがある（装備・素体の欠けを防ぐ）

            var codeGen = PlayerSettings.GetIl2CppCodeGeneration(NamedBuildTarget.WebGL);
            bool fallbackBefore = PlayerSettings.WebGL.decompressionFallback;
            string[] hidden = Array.Empty<string>();
            try
            {
                hidden = PlayerBuilder.HideDirs(HiddenResourceDirs);
                ParkStadiums();
                LowerAudioRates();
                CapTextureSizes();
                PackTrajectoryTables();
                PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, Il2CppCodeGeneration.OptimizeSize);
                PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
                PlayerSettings.WebGL.decompressionFallback = decompressionFallback;

                if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                    locationPathName = outDir,
                    target = BuildTarget.WebGL,
                    targetGroup = BuildTargetGroup.WebGL,
                    options = BuildOptions.None,
                    extraScriptingDefines = new[] { "KOKOSIM_DEMO" },
                });
                summary = report.summary;
                ok = summary.result == BuildResult.Succeeded;
            }
            finally
            {
                PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, codeGen);
                PlayerSettings.WebGL.decompressionFallback = fallbackBefore;
                PlayerBuilder.RestoreDirs(hidden);
                RestoreLeftovers();
            }

            long files = ok ? Directory.GetFiles(Path.Combine(outDir, "Build")).Sum(f => new FileInfo(f).Length) : 0;
            Debug.Log($"[WebDemo] result={summary.result} errors={summary.totalErrors} "
                      + $"download={files / 1048576.0:F1}MB out={outDir}");
            if (batch) EditorApplication.Exit(ok ? 0 : 1);
        }

        // ---- 弾道の表 --------------------------------------------------------------

        /// <summary>弾道の判定テーブルを全部作り、Resources へ置く（毎回作り直す＝いまの係数と必ず合う）。</summary>
        internal static void PackTrajectoryTables()
        {
            var path = GeneratedDir + "/Resources/" + KokoSim.Unity.Shell.TrajectoryTableWarmup.PackResource + ".bytes";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            int count;
            using (var file = File.Create(path)) count = KokoSim.Unity.Shell.TrajectoryTableWarmup.WritePack(file);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            Debug.Log($"[WebDemo] 弾道の表 {count}枚 {new FileInfo(path).Length / 1024}KB");
        }

        // ---- 球場 ----------------------------------------------------------------

        /// <summary>外す球場の Resources 内のパス（残すもの以外の DuelStadiumMesh*.asset）。</summary>
        internal static List<string> StadiumsToPark()
        {
            var kept = new HashSet<string>(KeptStadiumModels.Select(m => DuelStadiumMesh.ResourceNameFor(m) + ".asset"));
            return AssetDatabase.FindAssets("t:DuelStadiumMesh", new[] { StadiumDir })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !kept.Contains(Path.GetFileName(p)))
                .ToList();
        }

        /// <summary>外す球場ごとの背景の絵（残す球場以外の <c>DuelBackdrop_&lt;モデル名&gt;_&lt;入り&gt;</c>）。</summary>
        internal static List<string> BackdropsToPark()
        {
            var kept = KeptStadiumModels.Select(m => "DuelBackdrop_" + m + "_").ToArray();
            return AssetDatabase.FindAssets("t:Texture2D DuelBackdrop_", new[] { StadiumDir })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !kept.Any(k => Path.GetFileName(p).StartsWith(k)))
                .ToList();
        }

        private static void ParkStadiums()
        {
            if (!AssetDatabase.IsValidFolder(ParkDir)) AssetDatabase.CreateFolder("Assets", ParkDir.Substring("Assets/".Length));
            foreach (var p in StadiumsToPark().Concat(BackdropsToPark()))
            {
                var err = AssetDatabase.MoveAsset(p, ParkDir + "/" + Path.GetFileName(p));
                if (!string.IsNullOrEmpty(err)) throw new InvalidOperationException("球場の退避に失敗: " + p + " " + err);
            }
        }

        // ---- 音 ------------------------------------------------------------------

        private static void LowerAudioRates()
        {
            var memo = new List<string>();
            try
            {
                foreach (var (dir, quality, rate) in AudioRates)
                {
                    foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { dir }))
                    {
                        var path = AssetDatabase.GUIDToAssetPath(guid);
                        var imp = AssetImporter.GetAtPath(path) as AudioImporter;
                        if (imp == null) continue;
                        var s = imp.defaultSampleSettings;
                        memo.Add(string.Join("\t", path, (int)s.sampleRateSetting, s.sampleRateOverride,
                            s.quality.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
                        s.quality = quality;
                        s.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate;
                        s.sampleRateOverride = rate;
                        imp.defaultSampleSettings = s;
                        imp.SaveAndReimport();
                    }
                }
            }
            finally
            {
                // 途中で落ちても、書き換えた分は必ず戻せるようにメモを残す
                Directory.CreateDirectory(Path.GetDirectoryName(AudioMemo));
                File.WriteAllLines(AudioMemo, memo);
            }
        }

        // ---- 画像 ----------------------------------------------------------------

        internal static void CapTextureSizes()
        {
            Directory.CreateDirectory(TextureMetaBackupDir);
            foreach (var (dir, filter, maxSize, compress) in TextureCaps)
            {
                foreach (var guid in AssetDatabase.FindAssets(filter, new[] { dir }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (imp == null) continue;
                    var after = imp.GetPlatformTextureSettings(WebGLPlatform);
                    if (!after.overridden)
                    {
                        // 上書きが無い画像は既定の設定で焼かれている＝既定を写して大きさだけ変える
                        var def = imp.GetDefaultPlatformTextureSettings();
                        after.format = TextureImporterFormat.Automatic;
                        after.textureCompression = def.textureCompression;
                        after.compressionQuality = def.compressionQuality;
                        after.crunchedCompression = def.crunchedCompression;
                        after.resizeAlgorithm = def.resizeAlgorithm;
                        after.maxTextureSize = def.maxTextureSize;
                        after.overridden = true;
                    }
                    var shrink = maxSize > 0 && after.maxTextureSize > maxSize;
                    var pack = compress && after.textureCompression == TextureImporterCompression.Uncompressed;
                    if (!shrink && !pack) continue;
                    // 書き換える前に .meta を写す（ファイル名は GUID・中身は元の .meta そのまま）
                    File.Copy(path + ".meta", Path.Combine(TextureMetaBackupDir, guid), overwrite: true);
                    if (shrink) after.maxTextureSize = maxSize;
                    if (pack)
                    {
                        after.format = TextureImporterFormat.Automatic;
                        after.textureCompression = TextureImporterCompression.Compressed;
                    }
                    imp.SetPlatformTextureSettings(after);
                    imp.SaveAndReimport();
                }
            }
        }

        // ---- 後始末 ----------------------------------------------------------------

        /// <summary>隠した声・退避した球場・書き換えた音と画像の設定を元へ戻す。何も残っていなければ何もしない。</summary>
        internal static void RestoreLeftovers()
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var leftHidden = HiddenResourceDirs
                .Where(d => Directory.Exists(Path.Combine(root, d) + "~")).ToArray();
            if (leftHidden.Length > 0) PlayerBuilder.RestoreDirs(leftHidden);

            if (AssetDatabase.IsValidFolder(ParkDir))
            {
                foreach (var guid in AssetDatabase.FindAssets("", new[] { ParkDir }))
                {
                    var p = AssetDatabase.GUIDToAssetPath(guid);
                    var err = AssetDatabase.MoveAsset(p, StadiumDir + "/" + Path.GetFileName(p));
                    if (!string.IsNullOrEmpty(err)) Debug.LogError("[WebDemo] 球場を戻せない: " + p + " " + err);
                }
                AssetDatabase.DeleteAsset(ParkDir);
            }

            if (Directory.Exists(GeneratedDir)) AssetDatabase.DeleteAsset(GeneratedDir);

            if (File.Exists(AudioMemo))
            {
                foreach (var line in File.ReadAllLines(AudioMemo))
                {
                    var f = line.Split('\t');
                    if (f.Length != 4) continue;
                    var imp = AssetImporter.GetAtPath(f[0]) as AudioImporter;
                    if (imp == null) continue;
                    var s = imp.defaultSampleSettings;
                    s.sampleRateSetting = (AudioSampleRateSetting)int.Parse(f[1]);
                    s.sampleRateOverride = uint.Parse(f[2]);
                    s.quality = float.Parse(f[3], System.Globalization.CultureInfo.InvariantCulture);
                    imp.defaultSampleSettings = s;
                    imp.SaveAndReimport();
                }
                File.Delete(AudioMemo);
            }

            if (Directory.Exists(TextureMetaBackupDir))
            {
                foreach (var backup in Directory.GetFiles(TextureMetaBackupDir))
                {
                    var path = AssetDatabase.GUIDToAssetPath(Path.GetFileName(backup));
                    if (string.IsNullOrEmpty(path)) { Debug.LogError("[WebDemo] 画像の設定を戻せない: " + backup); continue; }
                    File.Copy(backup, path + ".meta", overwrite: true);
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                }
                Directory.Delete(TextureMetaBackupDir, true);
            }
        }
    }
}
#endif
