using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using KokoSim.Engine.Match.Field;
using KokoSim.Unity.Match;
using UnityEditor;
using UnityEngine;

namespace KokoSim.UnityEditorTools
{
    /// <summary>
    /// <c>data/stadiums/&lt;name&gt;.obj</c> ＋ <c>.mtl</c> を <see cref="DuelStadiumMesh"/> へ焼く（全モデル。issue #904）。
    /// 形の単一ソースは <c>tools/stadium-gen.py</c>（standard）／<c>tools/stadium-import.py</c>（外部モデルの変換）で、
    /// ここはその出力を Unity の Mesh へ写すだけ。**寸法をここで足したり丸めたりしない。**
    ///
    /// OBJ は自前で読む（Unity のモデルインポータを通さない）。理由は <see cref="DuelStadiumMesh"/> の説明。
    /// 書式は生成側が出す形に限定してよい: <c>v</c> / <c>vn</c> / <c>o</c> / <c>usemtl</c> /
    /// <c>f a//na b//nb c//nc</c>（三角形・法線は面ごとに1つ）。
    ///
    /// ⚠ **焼いたら必ず「球場メッシュを検証する」を回す**。判定に使う寸法（フェンス弧・塁・投手板・
    /// マウンド）が engine の値とずれていても、**絵ではまず気づけない**（フェンスが1m手前でも
    /// 「そういう球場」に見える）。ずれたまま出すと「フェンス直撃なのに本塁打」が起きる。
    /// </summary>
    public static class DuelStadiumBaker
    {
        private const string SourceDirRel = "data/stadiums";
        private const string AssetDir = "Assets/KokoSim/Resources";

        /// <summary>フェンス弧を照合する方位[度]（+Z=センターから+X側が正）。生成側の報告と同じ9点。</summary>
        private static readonly double[] FenceCheckDeg = { 0, 11.25, 22.5, 33.75, 45, -11.25, -22.5, -33.75, -45 };

        /// <summary>照合の許容[m]。生成側は倍精度・OBJ は %g（6桁）なので丸めぶんだけ見る。</summary>
        private const double TolM = 0.01;

        /// <summary>焼き方の版。焼いた結果が変わる直しをしたら +1 する（前の版で焼いたものは「古い」になる）。</summary>
        private const int BakeVersion = 1;

        private static string AssetPathFor(string model) => $"{AssetDir}/{DuelStadiumMesh.ResourceNameFor(model)}.asset";

        /// <summary>
        /// <c>data/stadiums/*.obj</c> を全部焼く（issue #904）。ファイル名がモデル名（standard / jingu …）。
        /// standard は tools/stadium-gen.py、ほかは tools/stadium-import.py の出力。
        /// </summary>
        [MenuItem("KokoSim/Duel/球場メッシュを焼く")]
        public static void Bake()
        {
            var dir = FullPath(SourceDirRel);
            var objs = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.obj") : new string[0];
            if (objs.Length == 0)
            {
                Debug.LogError($"球場OBJが無い: {dir}\n先に `python3 tools/stadium-gen.py data/stadiums/standard` を回す");
                return;
            }
            System.Array.Sort(objs, System.StringComparer.Ordinal);
            foreach (var src in objs) BakeOne(src);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Verify();
        }

        /// <summary>
        /// 観客の丸め方（<see cref="DuelCrowdBaker.CrowdStyle"/>）を指定して焼く（issue #1844・比較用。MCP execute_code から呼ぶ）。
        /// <paramref name="models"/> はカンマ区切りのモデル名（null か空＝全部）。焼いたあと既定の丸め方へ戻す。
        /// 戻り値は モデルごとの「観客人数・観客の三角形・球場全体の三角形」の表（タブ区切り）。
        /// ⚠ 焼いた資産は比較用のまま残る（static の値を戻すだけ）。<see cref="StaleModels"/> は「古い」と返すので、
        /// 比べ終わったら最後に「球場メッシュを焼く」を回して既定の焼き方へ戻すこと。
        /// </summary>
        public static string BakeCrowdStyle(string style, string models = null)
        {
            var prev = DuelCrowdBaker.Style;
            try
            {
                DuelCrowdBaker.Style = (DuelCrowdBaker.CrowdStyle)System.Enum.Parse(typeof(DuelCrowdBaker.CrowdStyle), style, true);
                var want = string.IsNullOrEmpty(models) ? null : new HashSet<string>(models.Split(','));
                var dir = FullPath(SourceDirRel);
                var objs = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.obj") : new string[0];
                System.Array.Sort(objs, System.StringComparer.Ordinal);
                var sb = new StringBuilder();
                foreach (var src in objs)
                {
                    var model = Path.GetFileNameWithoutExtension(src);
                    if (want != null && !want.Contains(model)) continue;
                    sb.AppendLine($"{DuelCrowdBaker.Style}\t{BakeOne(src)}");
                }
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                return sb.ToString();
            }
            finally { DuelCrowdBaker.Style = prev; }
        }

        /// <summary>
        /// 焼き元（OBJ・MTL・座席の TSV）の中身と焼き方の版から作る印。焼いたメッシュは Git 管理外なので、main を取り込んだだけでは
        /// 新しくならない。日時では比べない＝checkout しただけで OBJ のほうが新しくなる。
        /// </summary>
        internal static string SourceKey(string objPath) => SourceKey(objPath, DuelCrowdBaker.Style, DuelCrowdBaker.BakeSprites);

        /// <summary>
        /// 既定（<see cref="DuelCrowdBaker.DefaultStyle"/>・板人形あり）と違う焼き方には印の末尾に焼き方を足す＝
        /// 比較用に焼いた球場は「古い」になる（issue #3006）。既定で焼いた印は従来と同じ。
        /// </summary>
        internal static string SourceKey(string objPath, DuelCrowdBaker.CrowdStyle style, bool bakeSprites)
        {
            var stem = Path.ChangeExtension(objPath, null);
            using var sha = SHA256.Create();
            using var all = new MemoryStream();
            foreach (var f in new[] { objPath, stem + ".mtl", stem + ".seats.tsv" })
            {
                if (!File.Exists(f)) continue;
                var hash = sha.ComputeHash(File.ReadAllBytes(f));
                all.Write(hash, 0, hash.Length);
            }
            var key = BakeVersion + ":" + System.BitConverter.ToString(sha.ComputeHash(all.ToArray())).Replace("-", "").Substring(0, 16);
            if (style != DuelCrowdBaker.DefaultStyle) key += ":style=" + style;
            if (!bakeSprites) key += ":nosprites";
            return key;
        }

        /// <summary>
        /// まだ焼いていない・焼いた後に元が変わった球場（モデル名の一覧）。空＝全部そろっている（issue #2706）。
        /// 欠けたままだと、その球場は試合で標準の球場の形で描かれ、エラーも出ない。
        /// </summary>
        public static List<string> StaleModels() => StaleModels(FullPath(SourceDirRel), AssetPathFor);

        internal static List<string> StaleModels(string objDir, System.Func<string, string> assetPathFor)
        {
            var stale = new List<string>();
            if (!Directory.Exists(objDir)) return stale;
            foreach (var src in Directory.GetFiles(objDir, "*.obj").OrderBy(f => f, System.StringComparer.Ordinal))
            {
                var model = Path.GetFileNameWithoutExtension(src);
                var asset = AssetDatabase.LoadAssetAtPath<DuelStadiumMesh>(assetPathFor(model));
                if (asset == null || asset.SourceKey != SourceKey(src, DuelCrowdBaker.DefaultStyle, DuelCrowdBaker.DefaultBakeSprites)) stale.Add(model);
            }
            return stale;
        }

        private static string BakeOne(string src)
        {
            var model = Path.GetFileNameWithoutExtension(src);
            var obj = Parse(src);
            var assetPath = AssetPathFor(model);
            if (!Directory.Exists(AssetDir)) Directory.CreateDirectory(AssetDir);
            if (AssetDatabase.LoadAssetAtPath<DuelStadiumMesh>(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);   // サブメッシュの残骸を持ち越さない

            var asset = ScriptableObject.CreateInstance<DuelStadiumMesh>();
            asset.SourceObj = $"{SourceDirRel}/{model}.obj";
            asset.SourceKey = SourceKey(src);
            asset.Model = model;
            asset.BakedLeftM = obj.BakedLeftM;
            asset.BakedRightM = obj.BakedRightM;
            asset.BakedCenterM = obj.BakedCenterM;
            asset.BakedFenceHeightM = obj.BakedFenceHeightM;
            var parts = new List<DuelStadiumMesh.Part>();
            var tris = 0;
            foreach (var g in obj.Groups)
            {
                var part = BuildPart(obj, g);
                if (part == null) continue;
                parts.Add(part);
                tris += part.Mesh.triangles.Length / 3;
            }
            // 観客（issue #705）。座れる場所は生成スクリプトが書いた座席TSVから
            var crowd = DuelCrowdBaker.Build(Path.ChangeExtension(src, null) + ".seats.tsv", out var people, out var crowdTris);
            parts.AddRange(crowd);
            tris += crowdTris;
            asset.Parts = parts.ToArray();
            asset.Triangles = tris;
            asset.CrowdPeople = people;
            asset.CrowdTriangles = crowdTris;

            AssetDatabase.CreateAsset(asset, assetPath);
            foreach (var p in asset.Parts) AssetDatabase.AddObjectToAsset(p.Mesh, asset);

            Debug.Log($"球場メッシュを焼いた［{model}］: {asset.Parts.Length} 部位 / {tris} 三角形"
                      + $"（うち観客 {people} 人・{crowdTris} 三角形）／焼いた寸法 {obj.BakedLeftM}/{obj.BakedRightM}/{obj.BakedCenterM}/{obj.BakedFenceHeightM} → {assetPath}");
            return $"{model}\t{people}\t{crowdTris}\t{tris}";
        }

        /// <summary>焼いた球場メッシュを全部検証する。</summary>
        [MenuItem("KokoSim/Duel/球場メッシュを検証する")]
        public static void Verify()
        {
            var guids = AssetDatabase.FindAssets("t:DuelStadiumMesh", new[] { AssetDir });
            if (guids.Length == 0) { Debug.LogError("球場メッシュがまだ焼かれていない"); return; }
            foreach (var guid in guids)
                VerifyOne(AssetDatabase.LoadAssetAtPath<DuelStadiumMesh>(AssetDatabase.GUIDToAssetPath(guid)));
        }

        private static void VerifyOne(DuelStadiumMesh asset)
        {
            if (asset == null) return;
            var sb = new StringBuilder();
            sb.AppendLine($"球場メッシュ検証［{asset.Model}］ — {asset.Parts.Length} 部位 / {asset.Triangles} 三角形");
            var bad = 0;

            // ---- フェンス弧（本塁打判定の距離そのもの）。焼いた両翼・中堅で engine の弧と照合する ----
            foreach (var deg in FenceCheckDeg)
            {
                var want = FieldDiagramGeometry.FenceRadius(deg * Mathf.Deg2Rad, asset.BakedLeftM, asset.EffectiveBakedRightM, asset.BakedCenterM);
                var got = RadiusAt(asset, deg);
                var d = System.Math.Abs(got - want);
                if (d > TolM) bad++;
                sb.AppendLine($"  フェンス {deg,7:F2}°  実測 {got,8:F3} m / engine {want,8:F3} m  差 {d:F4}"
                              + (d > TolM ? "  ← ずれている" : ""));
            }

            // ---- フェンス高（WarpToField が p.y × 判定の高さ / BakedFenceHeightM で伸ばす倍率の分母） ----
            // OBJ ヘッダの fence_h がメッシュと違うと、絵のフェンス高と本塁打の判定が食い違う
            var bodyH = FenceBodyHeight(asset);
            var dh = System.Math.Abs(bodyH - asset.BakedFenceHeightM);
            if (!(dh <= TolM)) bad++;
            sb.AppendLine($"  フェンス高  実測 {bodyH,6:F3} m / 焼いた寸法 {asset.BakedFenceHeightM,6:F3} m  差 {dh:F4}"
                          + (dh <= TolM ? "" : "  ← ずれている"));

            // ---- 塁・投手板（走者の到達点と投手の立ち位置） ----
            // 一塁・三塁は中心を見ない。engine の座標は**塁線と塁間線の交点＝塁の外側の辺**で、
            // 中心はそこから半辺ぶんフェア側に寄る（実物も90フィートは塁の外角まで）
            bad += CheckCornerBase(sb, asset, "base_first", +1.0, FieldDiagramGeometry.First);
            bad += CheckCornerBase(sb, asset, "base_third", -1.0, FieldDiagramGeometry.Third);
            bad += CheckSpot(sb, asset, "base_second", FieldDiagramGeometry.Second);
            var p = FieldGeometry.StandardPosition(FieldPosition.Pitcher);
            bad += CheckSpot(sb, asset, "pitcher_rubber", (p.X, p.Z));

            // ---- マウンドの断面（Unity 側の接地高 FieldGroundY と同じ形でなければならない） ----
            var mound = Points(asset, "mound", _ => true);
            if (mound.Count > 0)
            {
                float apex = 0f, rmax = 0f;
                foreach (var v in mound)
                {
                    if (v.y > apex) apex = v.y;
                    var r = Mathf.Sqrt(v.x * v.x + (v.z - 18.44f) * (v.z - 18.44f));
                    if (r > rmax) rmax = r;
                }
                var okA = Mathf.Abs(apex - 0.254f) <= TolM;
                var okR = Mathf.Abs(rmax - 2.74f) <= TolM;
                if (!okA || !okR) bad++;
                sb.AppendLine($"  マウンド 頂点高 {apex:F3} m（要 0.254）／落ち切り半径 {rmax:F3} m（要 2.74）"
                              + (okA && okR ? "" : "  ← ずれている"));
            }
            else { bad++; sb.AppendLine("  マウンドの部位が無い"); }

            if (bad == 0) Debug.Log(sb.ToString());
            else Debug.LogError(sb.ToString() + $"\n{bad} 件ずれている。生成側（tools/stadium-gen.py / stadium-import.py）の寸法と engine の値を突き合わせること");
        }

        /// <summary>
        /// 一塁・三塁の置き方を見る。中心の一致ではなく、次の3つ:
        ///   ①塁の全部がフェア地域にある（塁線をまたがない） ②外側の辺が塁線に乗っている
        ///   ③塁線に沿った位置が engine の座標と一致する
        /// 中心で照合すると「塁線に半分はみ出した正しくない置き方」が合格してしまう。
        /// </summary>
        /// <param name="sx">一塁側なら +1、三塁側なら −1。塁線方向 u=(sx,1)/√2・フェア側法線 n=(−sx,1)/√2</param>
        private static int CheckCornerBase(StringBuilder sb, DuelStadiumMesh a, string group,
            double sx, (double X, double Y) want)
        {
            var pts = Points(a, group, _ => true);
            if (pts.Count == 0) { sb.AppendLine($"  {group} の部位が無い"); return 1; }

            var q = System.Math.Sqrt(2.0) / 2.0;
            double ux = sx * q, uz = q;        // 塁線方向
            double nx = -sx * q, nz = q;       // フェア側
            double minN = double.MaxValue, sumU = 0.0;
            foreach (var v in pts)
            {
                var dn = v.x * nx + v.z * nz;
                if (dn < minN) minN = dn;
                sumU += v.x * ux + v.z * uz;
            }
            var alongU = sumU / pts.Count;
            var wantU = want.X * ux + want.Y * uz;

            var fair = minN >= -TolM;                       // またいでいない
            var onLine = System.Math.Abs(minN) <= TolM;     // 外側の辺が線に乗っている
            var along = System.Math.Abs(alongU - wantU) <= TolM;
            var ok = fair && onLine && along;
            sb.AppendLine($"  {group,-16} 塁線からの最小 {minN,6:F3} m（要 0・負ならファウル側へはみ出し）"
                          + $"／線に沿った位置 {alongU,7:F3} m（engine {wantU:F3}）" + (ok ? "" : "  ← ずれている"));
            return ok ? 0 : 1;
        }

        private static int CheckSpot(StringBuilder sb, DuelStadiumMesh a, string group, (double X, double Y) want)
        {
            var pts = Points(a, group, _ => true);
            if (pts.Count == 0) { sb.AppendLine($"  {group} の部位が無い"); return 1; }
            double sx = 0, sz = 0;
            foreach (var v in pts) { sx += v.x; sz += v.z; }
            sx /= pts.Count; sz /= pts.Count;
            var d = System.Math.Sqrt((sx - want.X) * (sx - want.X) + (sz - want.Y) * (sz - want.Y));
            var ok = d <= TolM;
            sb.AppendLine($"  {group,-16} 実測 ({sx,7:F3}, {sz,7:F3}) / engine ({want.X,7:F3}, {want.Y,7:F3})  差 {d:F4}"
                          + (ok ? "" : "  ← ずれている"));
            return ok ? 0 : 1;
        }

        /// <summary>
        /// 方位[度]における、フェンスの**打球が当たる面**までの本塁からの距離。
        /// 本塁からその方位へ光線を出し、フェンスの地面の辺（両端が y≈0 の辺）に**最初に当たる**距離を採る。
        ///
        /// ⚠ 頂点の半径で測らない。standard は内面と外面の頂点が同じ方位に並ぶが、外部モデル（神宮）は
        /// 厚み0.86mのフェンスの内面と外面の頂点が別の方位に並ぶ＝「方位がいちばん近い頂点」は外面を拾い、
        /// 正しく置いたフェンスが0.9mずれて見えた（2026-11-14 実測・issue #904）。光線なら形に依らない。
        /// </summary>
        private static double RadiusAt(DuelStadiumMesh a, double deg)
        {
            var dx = System.Math.Sin(deg * System.Math.PI / 180.0);
            var dz = System.Math.Cos(deg * System.Math.PI / 180.0);
            var best = double.MaxValue;
            foreach (var part in a.Parts)
            {
                if (part.Name != "fence_outfield" || part.Mesh == null) continue;
                var v = part.Mesh.vertices;
                var t = part.Mesh.triangles;
                for (var i = 0; i < t.Length; i += 3)
                {
                    for (var k = 0; k < 3; k++)
                    {
                        var p0 = v[t[i + k]];
                        var p1 = v[t[i + (k + 1) % 3]];
                        if (p0.y > 0.01f || p1.y > 0.01f) continue;
                        double ex = p1.x - p0.x, ez = p1.z - p0.z;
                        var den = dx * ez - dz * ex;
                        if (System.Math.Abs(den) < 1e-12) continue;
                        var along = (p0.x * ez - p0.z * ex) / den;
                        var u = (p0.x * dz - p0.z * dx) / den;
                        if (u >= -1e-6 && u <= 1 + 1e-6 && along > 0 && along < best) best = along;
                    }
                }
            }
            return best;
        }

        /// <summary>
        /// 材質名がこの接頭辞で始まる面は「フェンスの上端のライン」（元の部位名 outfield_fence_top_line）。
        /// tools/stadium-import.py の FENCE_TOP_PREFIX と揃える（issue #2920）
        /// </summary>
        public const string FenceTopMaterialPrefix = "fencetop__";

        // 印の付く前に取り込んだ球場の上端ライン（材質名で見分けていたもの）。stadium-import.py の FENCE_TOP_MATERIAL_KEYS と揃える
        private static readonly string[] FenceTopMaterialKeys = { "yellow", "fencetop", "fence_top", "topline", "top_line" };

        public static bool IsFenceTopMaterial(string mat)
        {
            var n = (mat ?? "").ToLowerInvariant();
            if (n.StartsWith(FenceTopMaterialPrefix)) return true;
            foreach (var k in FenceTopMaterialKeys) if (n.Contains(k)) return true;
            return false;
        }

        /// <summary>
        /// フェンス本体の高さ。fence_outfield のサブメッシュのうち**上端のライン（材質名が fencetop__ で始まる）を除いた**最大の高さ。
        /// 上段の金網・支柱など地面に届かない本体は数える（判定の高さは京都4.4m・福岡5.2mのように上段まで含む）。
        /// 取り込み側（stadium-import.py の fence_height）と同じ定義＝同じ印で除く。
        /// </summary>
        public static float FenceBodyHeight(DuelStadiumMesh a)
        {
            var h = 0f;
            foreach (var part in a.Parts)
            {
                if (part.Name != "fence_outfield" || part.Mesh == null) continue;
                var v = part.Mesh.vertices;
                for (var sub = 0; sub < part.Mesh.subMeshCount; sub++)
                {
                    if (part.TopLine != null && sub < part.TopLine.Length && part.TopLine[sub]) continue;
                    foreach (var i in part.Mesh.GetTriangles(sub)) h = Mathf.Max(h, v[i].y);
                }
            }
            return h;
        }

        private static List<Vector3> Points(DuelStadiumMesh a, string group, System.Func<float, bool> yFilter)
        {
            var outp = new List<Vector3>();
            foreach (var part in a.Parts)
            {
                if (part.Name != group || part.Mesh == null) continue;
                foreach (var v in part.Mesh.vertices) if (yFilter(v.y)) outp.Add(v);
            }
            return outp;
        }

        // ---- OBJ / MTL の読み取り -------------------------------------------------

        private sealed class ObjFile
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Vector3> N = new List<Vector3>();
            public readonly List<Group> Groups = new List<Group>();
            public readonly Dictionary<string, Color> Mtl = new Dictionary<string, Color>();
            // 焼いた寸法（`# kokosim: wing=.. center=.. fence_h=..`、左右非対称は `left=.. right=..`）。
            // OBJ 先頭のこの行が唯一の出どころ。無ければ NaN のまま Parse が落とす（既定値は持たない）
            public float BakedLeftM = float.NaN, BakedRightM = float.NaN, BakedCenterM = float.NaN, BakedFenceHeightM = float.NaN;
        }

        private sealed class Group
        {
            public string Name;
            /// <summary>マテリアル名 → 面（v,n の添字を3組）。並び順を保つため List で持つ</summary>
            public readonly List<string> MatOrder = new List<string>();
            public readonly Dictionary<string, List<int>> Faces = new Dictionary<string, List<int>>();
        }

        private static ObjFile Parse(string objPath)
        {
            var o = new ObjFile();
            var mtlPath = Path.ChangeExtension(objPath, ".mtl");
            if (File.Exists(mtlPath))
            {
                string cur = null;
                foreach (var raw in File.ReadAllLines(mtlPath))
                {
                    var t = raw.Split(' ');
                    if (t[0] == "newmtl") cur = t[1];
                    else if (t[0] == "Kd" && cur != null)
                        o.Mtl[cur] = new Color(F(t[1]), F(t[2]), F(t[3]));
                }
            }

            Group g = null;
            string mat = null;
            foreach (var raw in File.ReadAllLines(objPath))
            {
                if (raw.StartsWith("# kokosim:"))
                {
                    foreach (var kv in raw.Substring(10).Split(' '))
                    {
                        var pair = kv.Split('=');
                        if (pair.Length != 2) continue;
                        if (pair[0] == "wing") o.BakedLeftM = o.BakedRightM = F(pair[1]);
                        else if (pair[0] == "left") o.BakedLeftM = F(pair[1]);
                        else if (pair[0] == "right") o.BakedRightM = F(pair[1]);
                        else if (pair[0] == "center") o.BakedCenterM = F(pair[1]);
                        else if (pair[0] == "fence_h") o.BakedFenceHeightM = F(pair[1]);
                    }
                    continue;
                }
                if (raw.Length == 0 || raw[0] == '#') continue;
                var t = raw.Split(' ');
                switch (t[0])
                {
                    case "v": o.V.Add(new Vector3(F(t[1]), F(t[2]), F(t[3]))); break;
                    case "vn": o.N.Add(new Vector3(F(t[1]), F(t[2]), F(t[3]))); break;
                    case "o":
                        g = new Group { Name = t[1] };
                        o.Groups.Add(g);
                        mat = null;
                        break;
                    case "usemtl":
                        mat = t[1];
                        if (g != null && !g.Faces.ContainsKey(mat))
                        {
                            g.Faces[mat] = new List<int>();
                            g.MatOrder.Add(mat);
                        }
                        break;
                    case "f":
                        if (g == null || mat == null) break;
                        var list = g.Faces[mat];
                        for (var k = 1; k <= 3; k++)
                        {
                            var s = t[k].Split('/');            // "v//n"
                            list.Add(int.Parse(s[0], CultureInfo.InvariantCulture));
                            list.Add(int.Parse(s[2], CultureInfo.InvariantCulture));
                        }
                        break;
                }
            }
            if (float.IsNaN(o.BakedLeftM) || float.IsNaN(o.BakedRightM) || float.IsNaN(o.BakedCenterM) || float.IsNaN(o.BakedFenceHeightM))
                throw new InvalidDataException(
                    $"{objPath} に `# kokosim: wing=.. center=.. fence_h=..` 行が無い（または欠けている）。"
                    + "tools/stadium-gen.py / stadium-import.py で作り直すこと");
            return o;
        }

        private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        /// <summary>
        /// 1グループ＝1メッシュ。マテリアルごとにサブメッシュへ割る。
        /// 面ごとの法線をそのまま使う＝**フラットシェード**なので、頂点は (位置, 法線) の組で作る
        /// （<c>RecalculateNormals</c> は呼ばない。design-18 の掟）。
        /// </summary>
        private static DuelStadiumMesh.Part BuildPart(ObjFile o, Group g)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var index = new Dictionary<long, int>();
            var subs = new List<int[]>();
            var colors = new List<Color>();
            var topLine = new List<bool>();

            foreach (var m in g.MatOrder)
            {
                var flat = g.Faces[m];
                if (flat.Count == 0) continue;
                var idx = new int[flat.Count / 2];
                for (var i = 0; i < idx.Length; i++)
                {
                    var vi = flat[i * 2] - 1;
                    var ni = flat[i * 2 + 1] - 1;
                    var key = (long)vi * 1000003L + ni;
                    if (!index.TryGetValue(key, out var at))
                    {
                        at = verts.Count;
                        verts.Add(o.V[vi]);
                        norms.Add(o.N[ni]);
                        index[key] = at;
                    }
                    idx[i] = at;
                }
                subs.Add(idx);
                colors.Add(o.Mtl.TryGetValue(m, out var c) ? c : Color.magenta);
                topLine.Add(IsFenceTopMaterial(m));
            }
            if (subs.Count == 0) return null;

            var mesh = new Mesh { name = g.Name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.subMeshCount = subs.Count;
            for (var i = 0; i < subs.Count; i++) mesh.SetTriangles(subs[i], i);
            mesh.RecalculateBounds();

            return new DuelStadiumMesh.Part { Name = g.Name, Mesh = mesh, Colors = colors.ToArray(), TopLine = topLine.ToArray() };
        }

        private static string FullPath(string rel) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", rel));
    }
}
