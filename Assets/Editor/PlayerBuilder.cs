using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace KokoSim.EditorTools
{
    /// <summary>
    /// 製品ビルドを作る入口（issue #1310・docs/release/steam-roadmap.md 段階1）。
    ///
    /// 対象は Windows x64・Mono（Mac から作れる。IL2CPP の Windows 版は Windows 上でしか作れない）。
    /// 4種類を同じ手順で作り分ける。
    ///   製品版   … define なし
    ///   体験版   … KOKOSIM_DEMO を足す。2年目の夏が終わると週送りが止まり終了画面が出る（DemoGate・steam-roadmap 段階4）。
    ///              タイトルの「はじめから」（強さの選択を挟む）と転任の判定も製品版と変わる＝配る前に区切りまで確かめる
    ///   開発ビルド … Development（DEVELOPMENT_BUILD＝デバッグ HUD・デバッグ試合が入る。Profiler 接続可）
    ///   計測版 … 製品版と同じ設定に KOKOSIM_BENCHMARK を足す（-benchmark で重さを測る。issue #1314）。配布はしない
    ///
    /// 入口は2つ。
    ///   Editor メニュー: KokoSim/ビルド/…（Editor を開いたまま作るとき）
    ///   コマンドライン: tools/build-player.sh（Editor を閉じて batchmode で作るとき）
    ///     -executeMethod KokoSim.EditorTools.PlayerBuilder.BuildFromCommandLine -kokosimFlavor release|demo|dev|bench [-kokosimOut &lt;dir&gt;]
    ///
    /// ProjectSettings は書き換えない（ビルドのたびに差分が出るのを避ける）。
    /// 体験版の define は BuildPlayerOptions.extraScriptingDefines でそのビルドにだけ足す。
    /// </summary>
    public static class PlayerBuilder
    {
        public enum Flavor { Release, Demo, Dev, Bench }

        public const string DemoDefine = "KOKOSIM_DEMO";
        public const string BenchmarkDefine = "KOKOSIM_BENCHMARK";
        private const BuildTarget Target = BuildTarget.StandaloneWindows64;

        // exe 名は英字に固定する（製品名は日本語の「白球監督録」）。exe 名は隣の <名前>_Data フォルダ名にもなり、
        // steamcmd の起動設定やログの場所にも出るので、日本語を通さない。ウィンドウの題名は製品名のまま。
        public const string ExeBaseName = "HakkyuKantokuroku";

        // 体験版のビルドから外すフォルダ（issue #1318）。いまは無い（場内放送は 2026-12-05 に商用可の VOICEVOX:九州そら へ
        // 差し替えて体験版にも入れた。もとの No.7 は商用の相談が要るためここで外していた）。
        // Resources 配下は参照の有無に関係なく全部ビルドに入るため、ビルドの間だけ名前の末尾に ~ を付けて
        // Unity から見えなくし、終わったら必ず戻す（.meta ごと動かすので GUID は変わらず、戻した後の再読み込みは
        // 取り込みキャッシュから復元される）。
        // ブラウザ体験版（WebDemoBuild）も同じ表・同じ隠し方を使う（ブラウザ版だけで外すものは WebDemoBuild.WebExcludedResourceDirs）。
        internal static readonly string[] DemoExcludedResourceDirs =
        {
        };

        // 出力は out/build/（out/ は .gitignore 済み）。
        private static string DefaultOutRoot =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "out", "build"));

        [MenuItem("KokoSim/ビルド/Windows 製品版")]
        private static void MenuRelease() => BuildFromMenu(Flavor.Release);

        [MenuItem("KokoSim/ビルド/Windows 体験版")]
        private static void MenuDemo() => BuildFromMenu(Flavor.Demo);

        [MenuItem("KokoSim/ビルド/Windows 開発ビルド")]
        private static void MenuDev() => BuildFromMenu(Flavor.Dev);

        [MenuItem("KokoSim/ビルド/Windows 計測版（-benchmark）")]
        private static void MenuBench() => BuildFromMenu(Flavor.Bench);

        private static void BuildFromMenu(Flavor flavor)
        {
            var ok = Build(flavor, null, out var message);
            EditorUtility.DisplayDialog(ok ? "ビルド完了" : "ビルド失敗", message, "OK");
            if (ok) EditorUtility.RevealInFinder(message.Split('\n')[0]);
        }

        /// <summary>batchmode 用。失敗したら終了コード 1 で Editor を落とす。</summary>
        public static void BuildFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            var flavorArg = ArgValue(args, "-kokosimFlavor") ?? "release";
            if (!TryParseFlavor(flavorArg, out var flavor))
            {
                Debug.LogError($"[PlayerBuilder] -kokosimFlavor が不正です: {flavorArg}（release / demo / dev / bench）");
                EditorApplication.Exit(1);
                return;
            }
            var ok = Build(flavor, ArgValue(args, "-kokosimOut"), out var message);
            if (ok) Debug.Log("[PlayerBuilder] " + message);
            else Debug.LogError("[PlayerBuilder] " + message);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        public static bool TryParseFlavor(string s, out Flavor flavor)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "release": flavor = Flavor.Release; return true;
                case "demo": flavor = Flavor.Demo; return true;
                case "dev": flavor = Flavor.Dev; return true;
                case "bench": flavor = Flavor.Bench; return true;
                default: flavor = Flavor.Release; return false;
            }
        }

        /// <summary>
        /// ビルドする。成功時の message は1行目が出力フォルダ、以降が要約。
        /// </summary>
        public static bool Build(Flavor flavor, string outRoot, out string message)
        {
            // ブラウザ版のビルドが途中で落ちていると、球場が退避されたまま・声のフォルダが隠れたまま・曲の音質が下がったままになる
            KokoSim.UnityEditorTools.WebDemoBuild.RestoreLeftovers();

            // 3D の索引（素体・クリップ・装備）は gitignore＝端末ごとに古いことがある。ブラウザ版（WebDemoBuild）と同じく
            // ビルドの直前に焼き直し、装備などが欠けた exe を作らない（issue #1248）。
            var missing = MissingContent(KokoSim.UnityEditorTools.DuelAssetCatalogBaker.Bake(),
                KokoSim.UnityEditorTools.DuelStadiumBaker.StaleModels(),
                KokoSim.EditorTools.DuelBakeVersionCheck.IsStale(out var bakedVersion) ? bakedVersion : null);
            var problems = Preflight().Concat(StopsBuild(flavor) ? missing : Array.Empty<string>()).ToArray();
            if (problems.Length > 0)
            {
                message = "ビルド前の確認で止めました:\n- " + string.Join("\n- ", problems);
                return false;
            }

            var outDir = Path.Combine(string.IsNullOrEmpty(outRoot) ? DefaultOutRoot : Path.GetFullPath(outRoot),
                                      FlavorDirName(flavor));
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);   // 前回の残りを混ぜない
            Directory.CreateDirectory(outDir);

            var exeName = ExeBaseName + ".exe";
            var options = new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = Path.Combine(outDir, exeName),
                target = Target,
                targetGroup = BuildTargetGroup.Standalone,
                options = flavor == Flavor.Dev ? BuildOptions.Development : BuildOptions.None,
                extraScriptingDefines = ExtraDefines(flavor),
            };

            var sw = Stopwatch.StartNew();
            BuildReport report;
            var hidden = flavor == Flavor.Demo ? HideDirs(DemoExcludedResourceDirs) : Array.Empty<string>();
            try
            {
                report = BuildPipeline.BuildPlayer(options);
            }
            finally
            {
                RestoreDirs(hidden);
            }
            sw.Stop();
            var summary = report.summary;

            if (summary.result != BuildResult.Succeeded)
            {
                message = $"{FlavorLabel(flavor)}のビルドに失敗しました（{summary.result}・エラー {summary.totalErrors} 件）。Console を見てください。";
                return false;
            }

            var warnings = IdentityWarnings().Concat(missing).ToArray();
            WriteBuildInfo(outDir, flavor, summary, sw.Elapsed, warnings);

            var sb = new StringBuilder();
            sb.AppendLine(outDir);
            sb.AppendLine($"{FlavorLabel(flavor)} v{PlayerSettings.bundleVersion}（{GitCommit() ?? "commit 不明"}）");
            sb.AppendLine($"容量 {FolderSizeMb(outDir):F0} MB・所要 {sw.Elapsed.TotalSeconds:F0} 秒");
            foreach (var w in warnings) sb.AppendLine("注意: " + w);
            message = sb.ToString().TrimEnd();
            return true;
        }

        /// <summary>フォルダ（と隣の .meta）の末尾に ~ を付けて Unity から隠す。隠したものの元の名前を返す。</summary>
        internal static string[] HideDirs(string[] dirs)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var hidden = new System.Collections.Generic.List<string>();
            try
            {
                foreach (var d in dirs)
                {
                    var full = Path.Combine(root, d);
                    if (!Directory.Exists(full)) continue;   // 素材が無い環境（Git 管理外）では何もしない
                    if (Directory.Exists(full + "~"))
                        throw new InvalidOperationException(BothExistMessage(d));
                    Directory.Move(full, full + "~");
                    if (File.Exists(full + ".meta")) File.Move(full + ".meta", full + "~.meta");
                    hidden.Add(d);
                }
            }
            catch
            {
                RestoreDirs(hidden.ToArray());
                throw;
            }
            if (hidden.Count > 0) AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            return hidden.ToArray();
        }

        /// <summary>「~付き」と元のフォルダが両方在るときの案内（issue #3006）。どちらを消すかは人が中身を見て決める。</summary>
        internal static string BothExistMessage(string dir)
            => $"[PlayerBuilder] {dir} と {dir}~ が両方在ります。中身を確かめて、要らないほう（ふつうは {dir}~）を消してください。";

        internal static void RestoreDirs(string[] dirs)
        {
            if (dirs.Length == 0) return;
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            foreach (var d in dirs)
            {
                var full = Path.Combine(root, d);
                if (Directory.Exists(full + "~") && Directory.Exists(full))
                {
                    Debug.LogError(BothExistMessage(d));
                    continue;
                }
                try
                {
                    if (Directory.Exists(full + "~") && !Directory.Exists(full)) Directory.Move(full + "~", full);
                    if (File.Exists(full + "~.meta") && !File.Exists(full + ".meta")) File.Move(full + "~.meta", full + ".meta");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[PlayerBuilder] {d} を元に戻せませんでした。手で末尾の ~ を外してください: {e.Message}");
                }
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        /// <summary>素材の欠けでビルドを止めるか。人に配る版だけ止め、開発・計測版は注意を書いて続ける（issue #2706）。</summary>
        internal static bool StopsBuild(Flavor f) => f == Flavor.Release || f == Flavor.Demo;

        /// <summary>
        /// 欠けている素材（issue #2706）。<paramref name="staleBakeVersion"/> は選手メッシュの焼きが古いときの焼いた版（古くなければ null・issue #2938）。どれも Git 管理外で、欠けていてもビルドは成功し、遊ぶと黙って代わりの表示になる
        /// （球場は標準の形・装備や動きは消える・音は鳴らない）。
        /// </summary>
        internal static string[] MissingContent(System.Collections.Generic.IReadOnlyList<string> catalog,
            System.Collections.Generic.IReadOnlyList<string> staleStadiums,
            string staleBakeVersion = null,
            System.Collections.Generic.IReadOnlyCollection<string> skipAudioDirs = null)
        {
            var list = new System.Collections.Generic.List<string>();
            if (KokoSim.UnityEditorTools.WebDemoBuild.HasLeftovers())
                list.Add("ブラウザ版ビルドの戻し残りがあります。Console のエラーを見てください。");
            if (catalog.Count > 0)
                list.Add($"3D の素材が {catalog.Count} 件欠けています（{Few(catalog)}）。素材リポジトリを取り込んでください（一覧: out/duel-stage/catalog-bake.txt）。");
            if (staleStadiums.Count > 0)
                list.Add($"球場が {staleStadiums.Count} 件、焼かれていないか古いままです（{Few(staleStadiums)}）。メニュー「KokoSim/Duel/球場メッシュを焼く」を実行してください。");
            // 選手メッシュの焼きの版が古い（issue #2938）。購入素体が無い環境は上の「素材が欠けています」で既に止まるので二重に出さない
            if (staleBakeVersion != null && catalog.Count == 0)
                list.Add($"選手メッシュの焼きが古いです（焼いた版 {staleBakeVersion} ＜ 今の版 {KokoSim.EditorTools.DuelVendorRegionBaker.BakeVersion}）。メニュー「KokoSim/Duel/選手の顔と領域を作り直す」を実行してください。");
            list.AddRange(MissingAudio(skipAudioDirs, AssetDatabase.IsValidFolder));
            return list.ToArray();
        }

        /// <summary>
        /// 無い音の置き場。<paramref name="skipDirs"/> はその版で意図して外す置き場（ブラウザ版の場内放送の声・issue #2941）。
        /// <paramref name="exists"/> は端末の素材に左右されずテストするための差し込み口。
        /// </summary>
        internal static string[] MissingAudio(System.Collections.Generic.IReadOnlyCollection<string> skipDirs, Func<string, bool> exists)
        {
            var list = new System.Collections.Generic.List<string>();
            foreach (var (dir, what, _) in RequiredAudioDirs)
                if ((skipDirs == null || !skipDirs.Contains(dir)) && !exists(dir))
                    list.Add($"{what}がありません（{dir}）。素材リポジトリを取り込んでください。");
            return list.ToArray();
        }

        /// <summary>
        /// 欠けると黙って鳴らない音の置き場。<c>Resources</c> は音を読むコード（MatchSfx / MatchBrassBand / MatchAnnouncer）が
        /// 読む Resources 内の頭。コードに音の読み先を足したら、ここにも足す（テスト <c>AudioResourceDirs_AreAllInRequiredAudioDirs</c> が見張る・issue #2940）。
        /// </summary>
        internal static readonly (string Dir, string What, string Resources)[] RequiredAudioDirs =
        {
            ("Assets/KokoSim/Audio/Vendor/Suno", "応援の曲", "Music/Brass/"),
            ("Assets/KokoSim/Audio/Vendor/VoiceVox/Resources", "場内放送の声", "Voice/KyushuSora/Announce/"),
            ("Assets/KokoSim/Audio/Vendor/OnJin", "打球・捕球の効果音", "Sfx/OnJin/"),
            ("Assets/KokoSim/Audio/Vendor/Cheer", "歓声", "Sfx/Cheer/"),
            ("Assets/KokoSim/Audio/Own/Resources", "死球の当たる音", "Sfx/Own/"),
        };

        private static string Few(System.Collections.Generic.IReadOnlyList<string> names)
            => string.Join("、", names.Take(5)) + (names.Count > 5 ? " ほか" : "");

        /// <summary>ビルドに入る前に止めるべき問題。空なら進めてよい。</summary>
        private static string[] Preflight()
        {
            var list = new System.Collections.Generic.List<string>();

            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, Target))
                list.Add("Windows Build Support (Mono) が入っていません。Unity Hub → インストール → この版の「モジュールを加える」で入れてください。");

            list.AddRange(CommonPreflight());

            var backend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone);
            if (backend != ScriptingImplementation.Mono2x)
                list.Add($"Standalone のスクリプトバックエンドが {backend} です。Mac から Windows 版を作るには Mono が要ります。");

            return list.ToArray();
        }

        /// <summary>
        /// 機種に依らない確認（engine DLL・YAML・有効なシーン）。ブラウザ版（WebDemoBuild）も同じ物を通す（issue #2941）。
        /// </summary>
        internal static string[] CommonPreflight()
        {
            var list = new System.Collections.Generic.List<string>();

            // engine DLL と Resources/KokoSimData の YAML は Git 管理外の生成物（issue #785）。無いと起動直後に落ちる。
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            if (!File.Exists(Path.Combine(root, "Assets/Plugins/KokoSim/KokoSim.Engine.dll")))
                list.Add("engine DLL がありません。bash tools/sync-engine-dll.sh を回してください。");
            if (!File.Exists(Path.Combine(root, "Assets/Resources/KokoSimData/school-names.yaml")))
                list.Add("Resources/KokoSimData の YAML がありません。bash tools/sync-engine-dll.sh を回してください。");

            if (!EditorBuildSettings.scenes.Any(s => s.enabled))
                list.Add("Build Settings に有効なシーンがありません。");

            return list.ToArray();
        }

        /// <summary>
        /// 社名・製品名が仮のままなら注意を出す。セーブの置き場（persistentDataPath）はこの2つで決まるので、
        /// 最初に人へ配るビルドより前に確定し、以後は変えない（steam-roadmap 段階1・タイトルは #1308 で決める）。
        /// 確定前でも計測・動作確認用には作れるよう、止めはしない。
        /// </summary>
        private static string[] IdentityWarnings()
        {
            var list = new System.Collections.Generic.List<string>();
            if (PlayerSettings.companyName == "DefaultCompany")
                list.Add("社名が DefaultCompany のままです（人に配る前に確定する。#1308）。");
            if (PlayerSettings.productName == "KoKoSimNext")
                list.Add("製品名が仮の KoKoSimNext のままです（#1308 で「白球監督録」に確定済み。main を取り込んでください）。");
            return list.ToArray();
        }

        private static void WriteBuildInfo(string outDir, Flavor flavor, BuildSummary summary, TimeSpan elapsed, string[] warnings)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"flavor: {flavor.ToString().ToLowerInvariant()}");
            sb.AppendLine($"version: {PlayerSettings.bundleVersion}");
            sb.AppendLine($"commit: {GitCommit() ?? "unknown"}");
            sb.AppendLine($"built_at: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"unity: {Application.unityVersion}");
            sb.AppendLine($"target: {summary.platform}");
            sb.AppendLine($"company: {PlayerSettings.companyName}");
            sb.AppendLine($"product: {PlayerSettings.productName}");
            sb.AppendLine($"size_mb: {FolderSizeMb(outDir):F1}");
            sb.AppendLine($"build_seconds: {elapsed.TotalSeconds:F0}");
            foreach (var w in warnings) sb.AppendLine($"warning: {w}");
            File.WriteAllText(Path.Combine(outDir, "build-info.txt"), sb.ToString(), new UTF8Encoding(false));
        }

        private static string[] ExtraDefines(Flavor f) =>
            f == Flavor.Demo ? new[] { DemoDefine }
            : f == Flavor.Bench ? new[] { BenchmarkDefine }
            : Array.Empty<string>();

        private static string FlavorDirName(Flavor f) => "windows-" + f.ToString().ToLowerInvariant();

        private static string FlavorLabel(Flavor f) =>
            f == Flavor.Release ? "製品版" : f == Flavor.Demo ? "体験版" : f == Flavor.Bench ? "計測版" : "開発ビルド";

        private static string ArgValue(string[] args, string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        private static double FolderSizeMb(string dir) =>
            new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / (1024.0 * 1024.0);

        private static string GitCommit()
        {
            try
            {
                var psi = new ProcessStartInfo("git", "rev-parse --short HEAD")
                {
                    WorkingDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..")),
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using (var p = Process.Start(psi))
                {
                    var s = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit(3000);
                    return p.ExitCode == 0 && s.Length > 0 ? s : null;
                }
            }
            catch { return null; }
        }
    }
}
