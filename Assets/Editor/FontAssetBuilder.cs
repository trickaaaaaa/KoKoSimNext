using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;

namespace KokoSim.EditorTools
{
    /// <summary>
    /// UI Toolkit 用 SDF フォントアセット（<see cref="FontAsset"/>）の生成ツール（設計書16 F0）。
    ///
    /// UI Toolkit の -unity-font-definition が取るのは TextMeshPro の TMP_FontAsset ではなく
    /// UnityEngine.TextCore.Text.FontAsset。設計書16 F0 の条件（64pt / padding 6 / SDFAA /
    /// 4096角 / Static）で作り、書体を差し替えても文字の鮮鋭度が変わらないようにする。
    ///
    /// Atlas は必ず Static で保存する。Dynamic のままだと Editor 終了時にアトラスが自動クリアされ、
    /// .asset が空のまま git に残る事故が起きる（2026-07-21 に KokoSimFont で発生・対処済み）。
    /// </summary>
    public static class FontAssetBuilder
    {
        // サンプリング解像度は「実際に描く最大サイズ」を基準に決める。SDF は輪郭を距離場で持つので
        // 描画サイズの2倍程度あれば十分で、過剰に上げるとアトラス面積＝アセット容量だけが膨らむ。
        // 既存 KokoSimFont は 90pt だったが、本文は最大16px・見出しでも32pxしか描かないため過剰だった
        // （1615字を90ptで焼くと1書体66MB・6書体で396MBになった）。
        private const int SamplingPointSize = 64;   // 本文・見出し（最大32px描画）
        private const int AtlasPadding = 6;         // 概ねサンプリングの10%
        // 掲示板（DotGothic16）も 64pt に揃える。最大描画は48pxで 0.75倍の縮小に収まり、
        // 90pt にするとアトラスが2枚になって1書体だけ64MBに膨らむ割に見た目が変わらない。
        private const int DotSamplingPointSize = 64;
        private const int DotAtlasPadding = 6;

        // アトラスは「必要なグリフが入る最小の面」にする。64pt＋padding 6 のセルは約76px角（64＋6×2）なので、
        // 4096角だと1400字ぶんの面を確保してしまい 1書体 34MB になる（検証用15書体で500MB超）。
        // 和文（約400字）は 2048×4096、欧文（ASCIIのみ約95字）は 1024×2048 で足りる。
        private const int JpAtlasW = 2048, JpAtlasH = 4096;
        private const int LatinAtlasW = 1024, LatinAtlasH = 2048;

        // 本番用。約1600字を 64pt のまま収めるため 4096角＋複数アトラス許可にする
        // （サンプリングを落として1枚に詰めると鮮鋭度が変わってしまう）。
        private const int ProdJpAtlas = 4096;

        private const string FontDir = "Assets/UI/Fonts";
        private const string OutDir = "Assets/UI/Fonts/Generated";

        /// <summary>
        /// 本番用。F0 で確定した6書体（明朝2・ドット1・Noto Sans JP 3）だけを、data/ の語彙を含む全文字セットで焼き直す（設計書16 F0ゲート後）。
        /// 語彙（校名・選手名）を増やしたら必ずこれを回す＝豆腐の再発防止。
        /// </summary>
        [MenuItem("KokoSim/Fonts/本番用の SDF を生成（採用書体・全語彙）")]
        public static void BuildProductionSet()
        {
            var sources = new[]
            {
                // 本文・数字の Plex / Oswald は design-22 で Noto Sans JP（ScorebookSources）に置き換えて削除した（2026-11-10）。
                "ShipporiMinchoB1-Bold", "ShipporiMinchoB1-ExtraBold",
                "DotGothic16-Regular",
            }.Concat(ScorebookSources).Append(TalkFontSource).ToArray();

            if (!AssetDatabase.IsValidFolder(OutDir)) AssetDatabase.CreateFolder(FontDir, "Generated");

            var chars = ProductionCharacterSet();
            var log = new StringBuilder();
            log.AppendLine("文字セット " + chars.Length + " 字（data/ の語彙を含む）");

            BuildMany("SDF生成（本番）", sources, chars, production: true, log);
        }

        /// <summary>
        /// スコアブック試作スキン（オーダー画面・scorebook.uss）の本文・数字の書体 Noto Sans JP（OFL）。
        /// 可変フォント NotoSansJP[wght].ttf から 400/500/700 を静的に切り出したもの（fontTools の instancer）。
        /// </summary>
        private static readonly string[] ScorebookSources =
        {
            "NotoSansJP-Regular", "NotoSansJP-Medium", "NotoSansJP-Bold",
        };

        /// <summary>会話イベントのせりふの書体（Zen Maru Gothic・OFL。issue #3573）。</summary>
        public const string TalkFontSource = "ZenMaruGothic-Black";
        /// <summary>会話の書体に無い字（― ▶ ‼ など）を補う書体。</summary>
        public const string TalkFallback = "NotoSansJP-Bold";

        /// <summary>会話の書体だけを本番の文字セットで焼く（他の書体は触らない）。</summary>
        [MenuItem("KokoSim/Fonts/会話用の SDF を生成（Zen Maru Gothic）")]
        public static void BuildTalkSet()
        {
            if (!AssetDatabase.IsValidFolder(OutDir)) AssetDatabase.CreateFolder(FontDir, "Generated");
            var chars = ProductionCharacterSet();
            var log = new StringBuilder();
            log.AppendLine("文字セット " + chars.Length + " 字（data/ の語彙を含む）");
            BuildMany("SDF生成（Zen Maru Gothic）", new[] { TalkFontSource }, chars, production: true, log);
        }

        /// <summary>試作スキン用の Noto Sans JP 3書体だけを本番の文字セットで焼く（他の書体は触らない）。</summary>
        [MenuItem("KokoSim/Fonts/スコアブック試作用の SDF を生成（Noto Sans JP）")]
        public static void BuildScorebookSet()
        {
            if (!AssetDatabase.IsValidFolder(OutDir)) AssetDatabase.CreateFolder(FontDir, "Generated");
            var chars = ProductionCharacterSet();
            var log = new StringBuilder();
            log.AppendLine("文字セット " + chars.Length + " 字（data/ の語彙を含む）");
            BuildMany("SDF生成（Noto Sans JP）", ScorebookSources, chars, production: true, log);
        }

        /// <summary>
        /// 複数の書体を順に焼く共通の枠。1書体が例外で失敗してもその名前をログに残して残りを続け、
        /// 進捗バーは必ず閉じ、焼けた分は保存する（途中で抜けて Editor が進捗バーのまま固まらない）。
        /// </summary>
        private static void BuildMany(string title, string[] sources, string chars, bool production, StringBuilder log)
        {
            try
            {
                for (var i = 0; i < sources.Length; i++)
                {
                    EditorUtility.DisplayProgressBar(title, sources[i], (float)i / sources.Length);
                    try
                    {
                        log.AppendLine(Build(sources[i], chars, production));
                    }
                    catch (System.Exception e)
                    {
                        log.AppendLine("  失敗 " + sources[i] + ": " + e.GetType().Name + " " + e.Message);
                        Debug.LogError("[FontAssetBuilder] 失敗 " + sources[i] + ": " + e);
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[FontAssetBuilder]\n" + log);
            }
        }

        /// <summary>ランクの文字（S〜G）だけに使う書体（試合開始前の画面・Dela Gothic One／OFL）。</summary>
        public const string RankFontSource = "DelaGothicOne-Regular";

        /// <summary>ランクの文字。この8字しか描かない＝アトラスは最小の面で足りる。</summary>
        public const string RankCharacters = "SABCDEFG";

        /// <summary>
        /// ランクの文字用の SDF（Dela Gothic One）を焼く。描くのは S〜G の8字だけなので 512 角1枚に収める
        /// （和文の既定 2048×4096 で焼くと8字のために十数MBのアセットになる）。
        /// </summary>
        [MenuItem("KokoSim/Fonts/ランク用の SDF を生成（Dela Gothic One）")]
        public static void BuildRankSet()
        {
            if (!AssetDatabase.IsValidFolder(OutDir)) AssetDatabase.CreateFolder(FontDir, "Generated");
            var line = Build(RankFontSource, RankCharacters, production: false, atlasSize: 512);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[FontAssetBuilder]\n" + line);
        }

        /// <summary>欧文専用フォント（和文グリフを持たない＝ASCIIだけ焼けばよい）。</summary>
        public static bool IsLatinOnly(string fontFileName)
            => fontFileName.StartsWith("Oswald") || fontFileName.StartsWith("BarlowSemiCondensed");

        /// <summary>1書体ぶんを生成して保存する。戻り値はログ1行。</summary>
        /// <param name="atlasSize">0 以外ならアトラスをこの正方形にする（描く字が数字ぶんしか無い書体用）。</param>
        public static string Build(string fontFileName, string characters, bool production = false, int atlasSize = 0)
        {
            var ttf = AssetDatabase.LoadAssetAtPath<Font>(FontDir + "/" + fontFileName + ".ttf");
            if (ttf == null) return "  失敗 " + fontFileName + ": TTF が見つからない";

            var latin = IsLatinOnly(fontFileName);
            if (latin) characters = AsciiSet();

            var dot = fontFileName.StartsWith("DotGothic");
            var pt = dot ? DotSamplingPointSize : SamplingPointSize;
            var pad = dot ? DotAtlasPadding : AtlasPadding;
            var w = latin ? LatinAtlasW : (production ? ProdJpAtlas : JpAtlasW);
            var h = latin ? LatinAtlasH : (production ? ProdJpAtlas : JpAtlasH);
            if (atlasSize > 0) { w = atlasSize; h = atlasSize; }
            var asset = FontAsset.CreateFontAsset(
                ttf, pt, pad, GlyphRenderMode.SDFAA,
                w, h, AtlasPopulationMode.Dynamic, enableMultiAtlasSupport: production && !latin);
            if (asset == null) return "  失敗 " + fontFileName + ": CreateFontAsset が null";

            asset.name = fontFileName;
            string missing;
            asset.TryAddCharacters(characters, out missing);
            // TTF を同じ GUID のまま差し替えた直後は、Unity が前の書体の読み込み結果を持ったままで1字も焼けない（#3573）。空のまま上書きしない。
            if (asset.characterTable.Count == 0) return "  失敗 " + fontFileName + ": 1字も焼けなかった（Unity を立て直してから焼く）";

            // 追加が終わってから Static へ固定する（Dynamic のままだと終了時にクリアされる）。
            asset.atlasPopulationMode = AtlasPopulationMode.Static;

            if (fontFileName == TalkFontSource)
                asset.fallbackFontAssetTable = new List<FontAsset> { AssetDatabase.LoadAssetAtPath<FontAsset>(OutDir + "/" + TalkFallback + ".asset") };

            var path = OutDir + "/" + fontFileName + ".asset";
            // 焼き直しても GUID を変えない（USS は GUID で書体を指している）。
            var meta = File.Exists(path + ".meta") ? File.ReadAllText(path + ".meta") : null;
            AssetDatabase.DeleteAsset(path);
            if (meta != null) File.WriteAllText(path + ".meta", meta);
            AssetDatabase.CreateAsset(asset, path);

            // アトラステクスチャとマテリアルはサブアセットとして同じ .asset に格納する
            // （別ファイルにすると参照が切れて豆腐になる）。
            if (asset.atlasTextures != null)
            {
                for (var i = 0; i < asset.atlasTextures.Length; i++)
                {
                    if (asset.atlasTextures[i] == null) continue;
                    asset.atlasTextures[i].name = fontFileName + " Atlas" + (i == 0 ? "" : " " + i);
                    AssetDatabase.AddObjectToAsset(asset.atlasTextures[i], asset);
                }
            }
            if (asset.material != null)
            {
                asset.material.name = fontFileName + " Material";
                AssetDatabase.AddObjectToAsset(asset.material, asset);
            }
            EditorUtility.SetDirty(asset);

            var missingCount = string.IsNullOrEmpty(missing) ? 0 : missing.Length;
            return "  OK " + fontFileName + ": " + asset.characterTable.Count + " 字 / アトラス "
                   + (asset.atlasTextures == null ? 0 : asset.atlasTextures.Length) + " 枚"
                   + (missingCount > 0 ? "（未収録 " + missingCount + " 字）" : "");
        }

        /// <summary>
        /// 本番用の文字セット。ASCII＋かな全域＋記号に加え、<c>data/</c> の YAML から
        /// 実際に使う漢字（校名語彙・選手名・県名・イベント文・特殊能力名・球場名）を全部拾う。
        ///
        /// ここを固定文字列にしないのは、語彙を増やしたときに豆腐（□）が出るのを防ぐため。
        /// 現行 KokoSimFont は「動的生成された分だけ Static 固定」された結果、data/ が要求する
        /// 1206字のうち758字が欠けていた（2026-07-21 に判明）。同じ事故を繰り返さない。
        /// </summary>
        public static string ProductionCharacterSet()
        {
            var set = new HashSet<char>();
            void Add(string s) { if (s != null) foreach (var c in s) set.Add(c); }

            for (var c = ' '; c <= '~'; c++) set.Add(c);           // ASCII 印字可能
            for (var c = '぀'; c <= 'ヿ'; c++) set.Add(c); // ひらがな＋カタカナ全域
            Add("　、。・ー「」『』（）〔〕％￥±—…‐×÷≦≧←→↑↓△▲▽▼○●◯□■☆★§¶†");
            Add("０１２３４５６７８９");                            // 全角数字（YAML 由来の表記ゆれ対策）

            // data/ の YAML の非 ASCII 文字を総取りする（コメント行は除く。プロジェクト直下の data/）。
            // 漢字・かな・CJK 記号・全角形だけだと、本文に書いた ※ ² ≤ などの記号が焼かれず □ になる（issue #2358）。
            var dataDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "data"));
            if (Directory.Exists(dataDir))
            {
                foreach (var path in Directory.GetFiles(dataDir, "*.yaml", SearchOption.AllDirectories))
                {
                    foreach (var line in File.ReadAllLines(path))
                    {
                        if (line.TrimStart().StartsWith("#")) continue;
                        foreach (var c in line) if (IsTextCharacter(c)) set.Add(c);
                    }
                }
            }
            else
            {
                Debug.LogWarning("[FontAssetBuilder] data/ が見つからない: " + dataDir + "（校名・選手名の漢字が焼けない）");
            }

            // UI 側の固定文言（画面見出し・ラベル・状態語）。data/ には出てこないので明示する。
            Add(VerificationCharacterSet());

            // 画面のコードに直書きした文字（C# の文字列・UXML の text）。▶ ¥ ℃ ① や会話の漢字が
            // data/ だけでは拾えず、ブラウザ版で □ になった（2026-11-23。Editor/Mac は OS のフォントで代わりに描くので気づけない）。
            Add(UiTextCharacters());

            // engine の C# の文字列（県名・性格名・指標名・実況の語など）。engine は DLL で取り込むので Assets を歩いても出てこない
            // ＝「愛媛県」の媛・「努力家」の努などが焼かれず □ になった（issue #2358）。
            Add(EngineTextCharacters());

            var sb = new StringBuilder(set.Count);
            foreach (var c in set) sb.Append(c);
            return sb.ToString();
        }

        public static bool IsTextCharacter(char c)
            => c > '~' && !char.IsWhiteSpace(c) && !char.IsSurrogate(c) && !char.IsControl(c);

        private static readonly System.Text.RegularExpressions.Regex StringLiteral =
            new System.Text.RegularExpressions.Regex("\"((?:[^\"\\\\]|\\\\.)*)\"");

        /// <summary>C# の文字列リテラルにある非 ASCII 文字を足す（行コメントは除く）。</summary>
        private static void TakeLiterals(string path, HashSet<char> set)
        {
            foreach (var line in File.ReadAllLines(path))
            {
                var t = line.TrimStart();
                if (t.StartsWith("//")) continue;
                var cut = t.IndexOf(" //", System.StringComparison.Ordinal);
                if (cut >= 0) t = t.Substring(0, cut);
                foreach (System.Text.RegularExpressions.Match m in StringLiteral.Matches(t))
                    foreach (var c in m.Groups[1].Value) if (IsTextCharacter(c)) set.Add(c);
            }
        }

        /// <summary>
        /// 実行時コード（Assets の C# 文字列リテラルと UXML の text/label/tooltip）に出てくる非 ASCII 文字。
        /// Editor 専用（Editor/ 配下・*Shooter・*Probe・*Verifier）と行コメントは除く。絵文字（サロゲート）は書体に無いので拾わない。
        /// </summary>
        public static string UiTextCharacters()
        {
            var set = new HashSet<char>();
            foreach (var raw in Directory.GetFiles("Assets", "*.cs", SearchOption.AllDirectories))
            {
                var p = raw.Replace('\\', '/');
                if (p.Contains("/Editor/") || p.EndsWith("Shooter.cs") || p.EndsWith("Probe.cs") || p.EndsWith("Verifier.cs")) continue;
                TakeLiterals(p, set);
            }

            var attr = new System.Text.RegularExpressions.Regex("(?:text|label|tooltip)=\"([^\"]*)\"");
            foreach (var p in Directory.GetFiles("Assets", "*.uxml", SearchOption.AllDirectories))
                foreach (System.Text.RegularExpressions.Match m in attr.Matches(File.ReadAllText(p)))
                    foreach (var c in m.Groups[1].Value) if (IsTextCharacter(c)) set.Add(c);

            var sb = new StringBuilder(set.Count);
            foreach (var c in set) sb.Append(c);
            return sb.ToString();
        }

        /// <summary>
        /// engine/KokoSim.Engine の C# 文字列リテラルにある非 ASCII 文字（行コメント・obj/・bin/ は除く）。
        /// 例外文・セーブ・デバッグの文言も拾う（画面に出ないかもしれないが、余計に焼くだけで害は無い）。
        /// </summary>
        public static string EngineTextCharacters()
        {
            var set = new HashSet<char>();
            var engineDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "engine", "KokoSim.Engine"));
            if (!Directory.Exists(engineDir))
            {
                Debug.LogWarning("[FontAssetBuilder] engine/KokoSim.Engine が見つからない: " + engineDir + "（engine の文字列の字が焼けない）");
                return string.Empty;
            }
            foreach (var raw in Directory.GetFiles(engineDir, "*.cs", SearchOption.AllDirectories))
            {
                var p = raw.Replace('\\', '/');
                if (p.Contains("/obj/") || p.Contains("/bin/")) continue;
                TakeLiterals(p, set);
            }

            var sb = new StringBuilder(set.Count);
            foreach (var c in set) sb.Append(c);
            return sb.ToString();
        }

        public static string AsciiSet()
        {
            var sb = new StringBuilder();
            for (var c = ' '; c <= '~'; c++) sb.Append(c);
            return sb.ToString();
        }

        /// <summary>
        /// 検証ボードに出す文字だけの文字セット。本番の文字集め（<see cref="ProductionCharacterSet"/>）の土台にも使う。
        /// 欧文フォント（Oswald / Barlow）は和文グリフを持たないので未収録が出るが、それが正しい
        /// （和文は本文フォントへフォールバックさせる設計）。
        /// </summary>
        public static string VerificationCharacterSet()
        {
            var set = new HashSet<char>();
            void Add(string s) { foreach (var c in s) set.Add(c); }

            for (var c = ' '; c <= '~'; c++) set.Add(c);          // ASCII 印字可能
            for (var c = 'ぁ'; c <= 'ん'; c++) set.Add(c);         // ひらがな
            for (var c = 'ァ'; c <= 'ヶ'; c++) set.Add(c);         // カタカナ
            Add("、。・ー「」（）　％￥±—…‐");

            // 画面に実際に出ている語（校名・大会名・見出し・ラベル・状態）。
            Add("県立桜丘高校北都大付属享栄神奈川");
            Add("年月週日目残選手権秋季大会甲子園回戦優勝敗退開幕");
            Add("部実力成績内順位個別指導故障者今出来事次試合通知");
            Add("入替比較控先発背番主将選手学年右左指名決定能力弾道型肩送走塁捕球精神力適性順");   // オーダー画面（スコアブック試作）
            Add("打率本塁安点防御奪三振投球盗勝利通算公式総合撃守備機動層精神");
            Add("軽度中重肩肘腰膝足首復帰名該当無");
            Add("練習計画配分育成能値上限春夏冬合宿");
            Add("部費残高声信頼進検証見本組");

            var sb = new StringBuilder(set.Count);
            foreach (var c in set) sb.Append(c);
            return sb.ToString();
        }
    }
}
