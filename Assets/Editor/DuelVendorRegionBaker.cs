using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Region = KokoSim.Unity.Match.DuelUniformMeshBuilder.Region;

namespace KokoSim.EditorTools
{
    /// <summary>
    /// 購入素体（School Baseball Player 0001）を既存の領域塗り分け（design-18 §3.5）へ載せるベイカ。
    ///
    /// 購入モデルはパーツごとに別メッシュなので、ソックス・靴・バックルは「メッシュ＝1領域」で足りる。
    /// 1メッシュに複数の領域が同居する次の4つだけは、ここで振り分ける（<see cref="BakeAll"/> の分岐と同じ）。
    ///   Suit（上衣）: 三角形単位で元テクスチャの色を見て Shirt / Undershirt（白ユニ本体＋紺アンダーシャツ袖・襟）
    ///   Pants: 三角形単位で本体 / ベルト
    ///   Cap（帽子）: 三角形単位でクラウン / つば（#621）
    ///   Head（頭）: 頂点ごとに髪の濃さを焼く（#916）
    /// 振り分け結果は UV1.x =(id+0.5)/8 に載せる＝DuelStageProxyLambert の _UseRegions/_RegionColors が
    /// 無改修でそのまま効く（マスクテクスチャを別途持たない＝正典どおり「1アクター1マテリアル」を維持）。
    ///
    /// 呼び出しは execute_code から KokoSim.EditorTools.DuelVendorRegionBaker.BakeAll()
    /// （DuelUniformBaker と同じ流儀・Edit mode 完結・シーン非汚染）。
    ///
    /// 出力は購入テクスチャからの派生物なので、購入アセットと同じ gitignore 配下へ置く（design-18 §3.1）。
    /// </summary>
    public static class DuelVendorRegionBaker
    {
        internal const string Fbx =
            "Assets/DuelSpike/Vendor/SchoolBaseballPlayer0001/School_Baseball_Player_0001.fbx";
        private const string SuitTex =
            "Assets/DuelSpike/Vendor/SchoolBaseballPlayer0001/Texture/I_Players_0001_Suit_Co_0001.jpg";
        private const string PantsTex =
            "Assets/DuelSpike/Vendor/SchoolBaseballPlayer0001/Texture/I_Players_0001_Pants_Co_0001.jpg";
        private const string FaceTex =
            "Assets/DuelSpike/Vendor/SchoolBaseballPlayer0001/Texture/I_YM7M_Fb_AR_Face_Co_0001.jpg";
        private const string OutDir = "Assets/DuelSpike/Vendor/Generated";

        /// <summary>
        /// 焼きの版。焼く中身（領域の分け方・縞の刻み座標など）を変えたら 1 上げる（issue #2242）。焼いたメッシュは Git 管理外で
        /// checkout では変わらないため、直したはずの絵を古い焼きで見て判断する事故が2回あった。焼くたびに <see cref="BakeVersionFile"/>
        /// へ書き、Play に入るとき古ければ <see cref="DuelBakeVersionCheck"/> が Console に警告する。
        /// 2＝縞を型紙の座標で解く（#2242）。3＝体つきを細身に直し、「がっしり」との差を持たせる（§3.5.1c）。
        /// 4＝袖を袖口の近くだけ広げ、肩の付け根の布をなだらかにする（§3.5.1d）
        /// </summary>
        internal const int BakeVersion = 4;

        /// <summary>焼いた版を書く場所（焼いたメッシュと同じ Git 管理外の置き場）。</summary>
        internal const string BakeVersionFile = OutDir + "/bake-version.txt";

        /// <summary>書いてある版が <paramref name="current"/> より古い（無い・読めないを含む）なら true。</summary>
        internal static bool IsBakeStale(string fileText, int current) =>
            !int.TryParse(fileText?.Trim(), out int v) || v < current;

        /// <summary>
        /// 紺（アンダーシャツ・襟）判定のしきい値。Suit テクスチャは白地(輝度0.8前後・ほぼ無彩色)と
        /// 濃紺(輝度0.1前後・青優位)の二極で、間にほとんど画素がない＝しきい値は鈍感でよい。
        /// </summary>
        private const float NavyLuma = 0.38f;
        private const float NavyBlueOverRed = 1.12f;

        /// <summary>
        /// ベルト（Pants メッシュ内）判定のしきい値。Pants テクスチャは白地の中に
        /// **ベルト革のUV島だけが濃茶**（輝度0.15前後）で描かれているので、暗いだけで足りる。
        /// バックルの金属帯（輝度0.5前後）・ベルト通し（白）は拾わない。
        /// </summary>
        private const float BeltLuma = 0.35f;

        /// <summary>メッシュ名 → 領域（Suit / Pants / Cap / Head は内部で振り分けるのでここには載せない）。</summary>
        private static readonly Dictionary<string, Region> WholeMeshRegion = new Dictionary<string, Region>
        {
            { "A_Players_0001_Sox_001", Region.Socks },
            { "A_Players_0001_Shoes_0001", Region.Shoes },
            // バックルは帯と同じ領域＝ベルト1本として読ませる（高校球児のベルトは黒が多数派）
            { "A_Players_0001_Beltbuckle_0001", Region.Belt },
            // 頭メッシュ（A_JM7M_AC_0001_Head_0001）は頭部と両手が同居している＝ClassifyHead で振り分ける
            { "LeftEye_Ball_Geo", Region.Skin },
            { "RightEye_Ball_Geo", Region.Skin },
            // 帽子は独立領域（2026-07-29。チームカラーをプレイヤーが領域ごとに決めるため、
            // アンダーと同色に固定していた従来運用をやめた）。
            // クラウンとつばは1メッシュだが、issue #621 で幾何で二分して塗り分けるようにした
            // （ClassifyCap。ここには載せず三角形単位で振り分ける）。
        };

        private const string CapMeshName = "A_Players_0001_Cap_0001";
        internal const string HeadMeshName = "A_JM7M_AC_0001_Head_0001";

        private const string SuitMeshName = "A_Players_0001_Suit_0001";
        private const string PantsMeshName = "A_Players_0001_Pants_0001";
        private const string BuckleMeshName = "A_Players_0001_Beltbuckle_0001";

        public static string BakeAll() => BakeAll(SleeveFlare);

        /// <summary>
        /// メニューから1クリックで焼き直す（顔ののっぺらぼう化・髪・袖など、このベイカの変更を取り込む時）。
        /// 焼き直しは資産を作り直す＝GUID が変わるので、<see cref="BakeAll(float)"/> がビルド同梱の索引（F8）も続けて焼き直す。
        /// </summary>
        [MenuItem("KokoSim/Duel/選手の顔と領域を作り直す")]
        public static void BakeAllFromMenu()
        {
            var report = BakeAll();
            if (report.StartsWith("FAILED"))
            {
                Debug.LogError("[DuelVendorRegionBaker] " + report);
                EditorUtility.DisplayDialog("選手の顔と領域を作り直す", report, "OK");
                return;
            }
            Debug.Log("[DuelVendorRegionBaker]\n" + report);
        }

        /// <summary>
        /// 袖の張り出し倍率を指定してベイクする（issue #368-② の切り分け用）。
        /// 「袖が目立つ」のが袖メッシュのせいか腕の向きのせいかは、<c>1.0</c>（＝張り出しなし）で
        /// 焼いた絵と並べれば1枚で判る。**確認が済んだら必ず既定へ焼き直すこと**。
        /// 既定以外で焼いたときは <see cref="BakeVersionFile"/> を書かない（在れば消す）ので、戻し忘れは Play 時の警告で気づける。
        /// </summary>
        public static string BakeAll(float sleeveFlare)
        {
            _flare = sleeveFlare;
            var sb = new System.Text.StringBuilder();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
            if (prefab == null) return "FAILED: FBX が見つからない " + Fbx;

            var suitTex = LoadReadable(SuitTex);
            if (suitTex == null) return "FAILED: Suit テクスチャが読めない " + SuitTex;
            var pantsTex = LoadReadable(PantsTex);
            if (pantsTex == null) { Object.DestroyImmediate(suitTex); return "FAILED: Pants テクスチャが読めない " + PantsTex; }
            var faceTex = LoadReadable(FaceTex);
            if (faceTex == null)
            {
                Object.DestroyImmediate(suitTex); Object.DestroyImmediate(pantsTex);
                return "FAILED: 顔テクスチャが読めない " + FaceTex;
            }

            Directory.CreateDirectory(OutDir);

            // 袖の張り出し（FlareSleeves）は上腕ボーンの軸が要る。Animator.GetBoneTransform は
            // 実体化したヒエラルキーでないと引けないので、ここだけ一時インスタンスを立てる。
            // メッシュは共有アセットなので、読む先がプレハブでも実体でも同じものになる
            GameObject inst = null;
            // 全メッシュを作り切ってから書き出す＝途中の例外で既存の資産が一部だけ消えた状態を残さない
            var baked = new List<(string Path, Mesh Mesh)>();
            try
            {
                // 開いているシーンに載せない・保存させない（保存すると購入 FBX への参照がシーンに入る）
                inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                inst.hideFlags = HideFlags.HideAndDontSave;
                var anim = inst.GetComponent<Animator>();

                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    var mesh = MeshOf(r);
                    if (mesh == null) continue;

                    var copy = Object.Instantiate(mesh);
                    copy.name = mesh.name;

                    int[] regionPerVertex;
                    float[] hairWeight = null;
                    string note;
                    if (r.name == HeadMeshName)
                    {
                        int headSm = HeadSubmesh(r);
                        regionPerVertex = ClassifyHead(copy, headSm, faceTex, out hairWeight, out note);
                        // 髪の濃さは元の形で引いた後に顔を均す（均した後だと前後比・高さ比がずれる）
                        note += " / " + FlattenFace(copy, headSm);
                    }
                    else if (r.name == SuitMeshName)
                    {
                        regionPerVertex = ClassifySuit(copy, suitTex, out note);
                        note += " / " + FlareSleeves(copy, regionPerVertex, r as SkinnedMeshRenderer, anim);
                        note += " / " + DuelVendorShoulder.SmoothSeam(copy, r as SkinnedMeshRenderer, anim);   // 縞を引く前に形を決める
                    }
                    else if (r.name == PantsMeshName)
                    {
                        regionPerVertex = ClassifyPants(copy, pantsTex, out note);
                    }
                    else if (r.name == CapMeshName)
                    {
                        regionPerVertex = ClassifyCap(copy, out note);
                    }
                    else
                    {
                        Region reg;
                        if (!WholeMeshRegion.TryGetValue(r.name, out reg))
                        {
                            sb.AppendLine(r.name + ": SKIP（領域の割当が未定義）");
                            Object.DestroyImmediate(copy);
                            continue;
                        }
                        regionPerVertex = new int[copy.vertexCount];
                        for (int i = 0; i < regionPerVertex.Length; i++) regionPerVertex[i] = (int)reg;
                        note = "全体=" + reg;
                    }

                    // UV1.x = 領域ID、UV1.y = **バインドポーズの左右座標**（縦縞の刻み座標）。
                    // 縞をスキニング後の頂点位置で刻むと、生地に印刷された縞ではなく
                    // 「空間に固定された縞の中を体が通り抜ける」絵になる（2026-07-29 実害）。
                    // 静止座標をここで焼いておけば、体が曲がっても縞は生地に付いたまま伸び縮みする。
                    //
                    // 上衣とズボンの縞は**型紙の座標**で引き直す（issue #2242）。向きは購入素体の展開図（袖は腕の軸）から取り、
                    // 間隔は立体の上で揃える。袖付けは肩の関節の位置で三角形を割る（縫い目で縞が食い違うのは実物どおり）。
                    var rest = copy.vertices;
                    var uv1 = new Vector2[copy.vertexCount];
                    for (int i = 0; i < uv1.Length; i++)
                        uv1[i] = new Vector2(
                            KokoSim.Unity.Match.DuelUniformMeshBuilder.RegionUv(regionPerVertex[i]), rest[i].x);
                    if (r.name == SuitMeshName)
                        note += " / " + ShirtPatternStripes(copy, ref regionPerVertex, r as SkinnedMeshRenderer, anim, ref uv1);
                    if (r.name == PantsMeshName)
                        note += " / " + PantsPatternStripes(copy, regionPerVertex, uv1);
                    // 髪の領域では UV1.y を髪の濃さに使う（縞は地色の領域にしか乗らないので刻み座標は要らない）
                    if (hairWeight != null)
                        for (int i = 0; i < uv1.Length; i++)
                            if (regionPerVertex[i] == (int)Region.Hair) uv1[i].y = hairWeight[i];
                    copy.uv2 = uv1;   // Mesh.uv2 == UV1（シェーダの TEXCOORD1）

                    // 体つき（design-18 §3.5.1c）。上衣・ズボン・バックルに同じ場を当てる。縞の処理は三角形を割って頂点を足すので、その後で
                    if (r.name == SuitMeshName || r.name == PantsMeshName || r.name == BuckleMeshName)
                        note += " / " + DuelVendorPhysique.Apply(copy, r as SkinnedMeshRenderer, anim);
                    // 肩の付け根（design-18 §3.5.1d）。上の処理は「布がどの骨に付いているか」で袖と胴を見分けるので、付け替えは最後に
                    if (r.name == SuitMeshName)
                        note += " / " + DuelVendorShoulder.Apply(copy, r as SkinnedMeshRenderer, anim);

                    var outPath = OutDir + "/" + r.name + "_Regions.asset";
                    // 実行時に三角形を読めるようにしておく。グラブをはめた手を抜く処理
                    // （DuelStageRig.HideGloveHand・issue #913）が読む。元 FBX の「読めない」設定を
                    // そのまま引き継ぐと、エラーも出ずに手が残るだけになる。
                    // **資産にする前に**立てる: 作った後に SerializedObject で立てても dirty が付かず、
                    // 最後の SaveAssets で書かれない資産が出ていた（2026-11-15 実測: 9枚中7枚が 0 のまま）
                    var so = new SerializedObject(copy);
                    so.FindProperty("m_IsReadable").boolValue = true;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    baked.Add((outPath, copy));
                    sb.AppendLine(r.name + ": " + note);
                }

                foreach (var b in baked)
                {
                    AssetDatabase.DeleteAsset(b.Path);
                    AssetDatabase.CreateAsset(b.Mesh, b.Path);
                    EditorUtility.SetDirty(b.Mesh);
                }
                baked.Clear();
            }
            finally
            {
                foreach (var b in baked) Object.DestroyImmediate(b.Mesh);   // 書き出せなかった複製
                if (inst != null) Object.DestroyImmediate(inst);
                Object.DestroyImmediate(suitTex);
                Object.DestroyImmediate(pantsTex);
                Object.DestroyImmediate(faceTex);
            }
            // 既定以外の倍率で焼いた確認用のメッシュは「最新」と見せない。版ファイルを書かず（在れば消し）、
            // 次に Play へ入るとき IsBakeStale が「焼きが古い」と警告する。既定で焼き直せば書かれて消える。
            if (Mathf.Approximately(sleeveFlare, SleeveFlare))
                File.WriteAllText(BakeVersionFile, BakeVersion.ToString());
            else if (File.Exists(BakeVersionFile))
                File.Delete(BakeVersionFile);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            // 資産を作り直すと GUID が変わる。ビルド同梱の索引（F8）が既にあれば焼き直す
            // （古い GUID のままだと Player ビルドでだけ領域メッシュが外れる）。
            if (AssetDatabase.LoadAssetAtPath<ScriptableObject>(
                    "Assets/KokoSim/Resources/" + KokoSim.Unity.Match.DuelAssetCatalog.ResourceName + ".asset") != null)
                KokoSim.UnityEditorTools.DuelAssetCatalogBaker.Bake();
            return sb.ToString();
        }

        /// <summary>
        /// 帽子を三角形単位で クラウン / つば に振り分ける（issue #621）。
        ///
        /// テクスチャでは分けられない（帽子は無地1色）ので<b>幾何で二分する</b>。実測した
        /// メッシュ空間（Z-up・顔は -y 側）での形は:
        ///   y  -0.169(つば先) 〜 0.114(後頭部) ／ z  1.666(下端) 〜 1.789(天辺)
        ///   前方の1/4（y &lt; min+0.25）かつ下40%（z &lt; min+0.40）にだけ、薄い板状の帯がある＝つば
        /// しきい値は<b>境界箱に対する比</b>で持つ（絶対値で持つと取り込みスケールが変わった瞬間に
        /// 帽子が丸ごと片方の色になる）。
        /// </summary>
        private static int[] ClassifyCap(Mesh mesh, out string note)
        {
            var v = mesh.vertices;
            var tris = mesh.triangles;
            var b = mesh.bounds;

            float yEdge = b.min.y + b.size.y * VisorFrontShare;
            float zEdge = b.min.z + b.size.z * VisorHeightShare;

            var voteCrown = new int[v.Length];
            var voteVisor = new int[v.Length];
            int triCrown = 0, triVisor = 0;
            for (int t = 0; t < tris.Length; t += 3)
            {
                int a = tris[t], b2 = tris[t + 1], c = tris[t + 2];
                var mid = (v[a] + v[b2] + v[c]) / 3f;   // 三角形の重心で判定（頂点だと縁で割れる）
                if (mid.y < yEdge && mid.z < zEdge)
                {
                    triVisor++; voteVisor[a]++; voteVisor[b2]++; voteVisor[c]++;
                }
                else
                {
                    triCrown++; voteCrown[a]++; voteCrown[b2]++; voteCrown[c]++;
                }
            }

            int conflicts = 0;
            var outRegion = new int[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                if (voteCrown[i] > 0 && voteVisor[i] > 0) conflicts++;
                outRegion[i] = voteVisor[i] > voteCrown[i] ? (int)Region.CapVisor : (int)Region.Cap;
            }

            note = "三角形 クラウン=" + triCrown + " つば=" + triVisor
                 + " / 頂点の領域またぎ=" + conflicts + "（多い＝境界がギザつく）";
            return outRegion;
        }

        // ---- 坊主頭の髪（issue #916） ------------------------------------------------------------
        //
        // 購入素体の顔テクスチャ（Face_Co）には**坊主頭（短髪＋額・もみあげ・襟足の生え際）が最初から描かれている**。
        // 領域シェーダはテクスチャを読まず領域ごとの単色で塗るので、頭を丸ごと肌にするとスキンヘッドに見えていた。
        // 髪は別ジオメトリではなく頭蓋の面そのもので、頭・顔・耳・首が1つのUV島に入っている（＝島では分けられない）。
        // 色相は髪も肌も約27°で、**輝度だけで分かれる**（sRGB: 髪0.26〜0.31／生え際のぼかし0.37〜0.45／肌0.50〜0.60）。
        // 幾何で切ると生え際の高さが方位ごとに違う（境界箱の高さ比で 額0.65／耳上0.64／襟足0.34）ので襟足が欠ける。
        //
        // 焼き方: 頭部の頂点は**全部 Hair 領域**にし、UV1.y に髪の濃さ（0=肌〜1=髪）を焼く。シェーダが肌色と髪色を
        // 濃さで混ぜる＝生え際がぼける（監督決定）。髪と肌で領域IDを分けると、頭は溶接メッシュなので境界の頂点が
        // 両側の三角形に共有され、UV1.x が 4.5/8→9.5/8 へ補間されて**途中の領域（靴・帽子・ベルト・つば）の色の帯**が出る。

        /// <summary>これより上（uv.y）は歯・舌の島。髪にしない。</summary>
        internal const float MouthIslandMinV = 0.815f;

        /// <summary>髪の濃さ1とみなす輝度（sRGB）。描かれた短髪は0.26〜0.31。</summary>
        internal const float HairLumaFull = 0.32f;

        /// <summary>髪の濃さ0とみなす輝度（sRGB）。肌は0.50〜0.60、生え際のぼかしは0.37〜0.45。</summary>
        internal const float HairLumaNone = 0.48f;

        /// <summary>赤/緑がこれを超える画素は唇・眼窩の影（髪ではない）。顔の前半分（<see cref="LipFrontShare"/>）でだけ見る。</summary>
        internal const float LipRedOverGreen = 1.3f;

        /// <summary>
        /// 唇・眼窩の除外を効かせる前方の範囲（境界箱の前後比）。髪自体も赤茶で、後頭部の正中には赤/緑1.31〜1.35の
        /// 髪がある＝頭全体で除外すると襟足の真ん中に肌の筋が1本通る（2026-11-14 実測）。唇・眼窩は顔の前にしか無い。
        /// </summary>
        internal const float LipFrontShare = 0.5f;

        /// <summary>眉を除く: 前方（境界箱の前後幅に対する比）。</summary>
        internal const float BrowFrontShare = 0.25f;

        /// <summary>眉を除く: 高さ（境界箱の高さに対する比）がこれ未満の前方は髪にしない（額の生え際は0.65より上）。</summary>
        internal const float BrowHeightShare = 0.68f;

        /// <summary>
        /// 1頂点の髪の濃さ（0〜1）。<paramref name="frontRatio"/> は頭部の境界箱で前端0〜後端1、
        /// <paramref name="heightRatio"/> は下端0〜上端1。色は頂点のUVで顔テクスチャを引いた sRGB。
        /// </summary>
        internal static float HairWeight(Color c, float uvY, float frontRatio, float heightRatio)
        {
            if (uvY >= MouthIslandMinV) return 0f;
            if (frontRatio < LipFrontShare && c.r > c.g * LipRedOverGreen) return 0f;
            if (frontRatio < BrowFrontShare && heightRatio < BrowHeightShare) return 0f;
            float luma = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
            float t = Mathf.Clamp01((luma - HairLumaFull) / (HairLumaNone - HairLumaFull));
            return 1f - t * t * (3f - 2f * t);
        }

        /// <summary>頂点の色を引くときの箱の半径（UV）。頭皮の面は粗い（平均辺長2.8cm）ので1画素だと毛の筋を拾う。</summary>
        private const float HairSampleRadiusUv = 0.004f;

        /// <summary>
        /// 頭メッシュを振り分ける。<paramref name="headSubmesh"/> の頂点は <see cref="Region.Hair"/>（髪の濃さを
        /// <paramref name="hairWeight"/> へ）、それ以外（同居している両手）は <see cref="Region.Skin"/>。
        /// 頭部と手の両方の三角形に使われる頂点は手の側（Skin）に倒す＝手に髪の色が乗らない（件数を報告する）。
        /// </summary>
        internal static int[] ClassifyHead(Mesh mesh, int headSubmesh, Texture2D faceTex,
            out float[] hairWeight, out string note)
        {
            int vcount = mesh.vertexCount;
            var region = new int[vcount];
            hairWeight = new float[vcount];
            for (int i = 0; i < vcount; i++) region[i] = (int)Region.Skin;
            if (headSubmesh < 0 || headSubmesh >= mesh.subMeshCount)
            {
                note = "頭部のサブメッシュが見つからない＝全体=Skin（スキンヘッドのまま）";
                return region;
            }

            var inHead = new bool[vcount];
            var inOther = new bool[vcount];
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
                foreach (var i in mesh.GetTriangles(sm))
                    if (sm == headSubmesh) inHead[i] = true; else inOther[i] = true;

            var v = mesh.vertices;
            var uv = mesh.uv;
            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            for (int i = 0; i < vcount; i++)
                if (inHead[i]) { min = Vector3.Min(min, v[i]); max = Vector3.Max(max, v[i]); }
            var size = Vector3.Max(max - min, Vector3.one * 1e-6f);

            int head = 0, shared = 0, full = 0, partial = 0;
            for (int i = 0; i < vcount; i++)
            {
                if (!inHead[i]) continue;
                if (inOther[i]) { shared++; continue; }
                head++;
                region[i] = (int)Region.Hair;
                // メッシュ空間は Z-up・顔が -y 側（帽子と同じ。ClassifyCap の実測）
                float front = (v[i].y - min.y) / size.y;
                float height = (v[i].z - min.z) / size.z;
                var c = SampleBox(faceTex, uv[i], HairSampleRadiusUv);
                float w = HairWeight(c, uv[i].y, front, height);
                hairWeight[i] = w;
                if (w >= 0.99f) full++;
                else if (w > 0.01f) partial++;
            }
            note = "頭部の頂点=" + head + "（髪=" + full + " 生え際=" + partial + " 肌=" + (head - full - partial)
                 + "）/ 手と共有で肌に倒した頂点=" + shared + "（0なら頭部と手は完全に分離）"
                 + " / 頭部の境界箱 " + min.ToString("F3") + "〜" + max.ToString("F3");
            return region;
        }

        /// <summary>顔テクスチャのマテリアルを持つサブメッシュ（無ければ0）。</summary>
        private static int HeadSubmesh(Renderer r)
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null) continue;
                var tex = m.mainTexture;
                if ((tex != null && tex.name.Contains("Face")) || m.name.Contains("Face")) return i;
            }
            return 0;
        }

        /// <summary>uv を中心に 5×5 点の平均色（sRGB のまま）。</summary>
        private static Color SampleBox(Texture2D tex, Vector2 uv, float radius)
        {
            var sum = Color.clear;
            for (int y = -2; y <= 2; y++)
                for (int x = -2; x <= 2; x++)
                    sum += tex.GetPixelBilinear(uv.x + x * radius * 0.5f, uv.y + y * radius * 0.5f);
            return sum / 25f;
        }

        // ---- のっぺらぼう（顔の起伏を均す） -----------------------------------------------------
        //
        // 眼球を消しても顔に目鼻口の「跡」が残っていた（2026-11-15 監督指摘「不気味」）。原因は**形そのもの**:
        // 領域シェーダはテクスチャも法線マップも読まず、頂点法線の Lambert だけで陰影を付ける。顔テクスチャの
        // 塗り潰し（領域色）は効いていても、まぶた・鼻・唇・眼窩は**頭メッシュの起伏**として作り込まれていて
        // （鼻先は頬より約2.5cm前、まぶたは眼窩の縁に沿って盛り上がる）、法線が光を拾って目鼻口が浮かぶ。
        // 実測で髪の濃さ（UV1.y）は顔の前面で全て0＝色の漏れではない。
        //
        // 均し方: 顔の前面を**なめらかな面（左右対称の多項式 y=P(x,z)）で近似**し、窓の中の頂点をその面へ寄せ、
        // 法線も面の法線へ置き換える。面は頬・額・あごの頂点に当てはめ、鼻（面より前）と眼窩（面より奥）は
        // 外れ値として刈り込みながら当て直す＝目鼻口だけが消えて輪郭・あごの丸みは残る。
        // 窓の縁は smoothstep で元の形へ戻す（境目に段を作らない）。
        // 法線は RecalculateNormals を使わない（非溶接メッシュで UV の境目がハードエッジになる。design-18 §3.5.1b）。
        // 口の中（歯・舌の島と口腔）も同じ面へ潰れる＝前面から覗かない。表情のブレンドシェイプは落とす
        // （重みを入れた瞬間に目鼻口が戻るため。対決ビューは表情を使っていない）。

        /// <summary>均す窓の横幅（鼻筋からの |x|[m]）: ここまでは完全に均す。目尻は約0.045（0.045 だと目尻の外の窪みが斜めの光で薄く残った）。</summary>
        internal const float FaceFlatHalfWidth = 0.052f;
        /// <summary>同・ここで元の形へ戻り切る（頬が横を向き始める手前）。</summary>
        internal const float FaceFadeHalfWidth = 0.068f;
        /// <summary>均す窓の上端（鼻先からの高さ[m]）: 眉の上まで。生え際（約+0.10）は髪の濃さが乗るので残す。</summary>
        internal const float FaceFlatTop = 0.080f;
        internal const float FaceFadeTop = 0.100f;
        /// <summary>均す窓の下端（鼻先からの高さ[m]、負）: 下唇の下まで。あご先（約-0.06）の丸みは残す。</summary>
        internal const float FaceFlatBottom = -0.045f;
        internal const float FaceFadeBottom = -0.062f;
        /// <summary>前面とみなす前後比（境界箱の前端0〜後端1）。後頭部の同じ (x,z) の頂点を動かさない。</summary>
        internal const float FaceFrontShare = 0.42f;
        /// <summary>当てはめの外れ値（目鼻口）とみなす残差[m]。</summary>
        private const float FaceFitTrim = 0.0025f;

        /// <summary>多項式の基底（左右対称＝x は偶数次だけ）。座標は鼻先中心・おおむね ±1 に正規化して渡す。</summary>
        internal static void FaceBasis(float x, float z, float[] b)
        {
            float x2 = x * x;
            b[0] = 1f; b[1] = z; b[2] = z * z; b[3] = z * z * z;
            b[4] = x2; b[5] = x2 * z; b[6] = x2 * z * z; b[7] = x2 * x2;
        }

        internal const int FaceBasisCount = 8;

        /// <summary>
        /// 前面の点群 (x,z)→y に左右対称の多項式を最小二乗で当て、残差が <paramref name="trim"/> を超える点
        /// （鼻・眼窩）を外して当て直す。座標は <paramref name="sx"/>/<paramref name="sz"/> で割って正規化済みとして扱う。
        /// 解けなければ null。
        /// </summary>
        internal static float[] FitFaceSurface(List<Vector3> pts, float sx, float sz, float trim, int rounds, out int kept)
        {
            var use = new bool[pts.Count];
            for (int i = 0; i < use.Length; i++) use[i] = true;
            float[] coef = null;
            kept = pts.Count;
            var b = new float[FaceBasisCount];
            for (int round = 0; round <= rounds; round++)
            {
                var ata = new double[FaceBasisCount, FaceBasisCount];
                var aty = new double[FaceBasisCount];
                int n = 0;
                for (int i = 0; i < pts.Count; i++)
                {
                    if (!use[i]) continue;
                    FaceBasis(pts[i].x / sx, pts[i].z / sz, b);
                    for (int r = 0; r < FaceBasisCount; r++)
                    {
                        aty[r] += b[r] * pts[i].y;
                        for (int c = 0; c < FaceBasisCount; c++) ata[r, c] += b[r] * b[c];
                    }
                    n++;
                }
                if (n < FaceBasisCount * 2) return coef;
                var sol = SolveSymmetric(ata, aty);
                if (sol == null) return coef;
                coef = sol;
                kept = n;
                if (round == rounds) break;
                for (int i = 0; i < pts.Count; i++)
                    use[i] = Mathf.Abs(pts[i].y - EvalFace(coef, pts[i].x / sx, pts[i].z / sz)) <= trim;
            }
            return coef;
        }

        internal static float EvalFace(float[] coef, float x, float z)
        {
            var b = new float[FaceBasisCount];
            FaceBasis(x, z, b);
            float y = 0f;
            for (int i = 0; i < FaceBasisCount; i++) y += coef[i] * b[i];
            return y;
        }

        /// <summary>ガウス消去（部分ピボット）。特異なら null。</summary>
        private static float[] SolveSymmetric(double[,] a, double[] y)
        {
            int n = y.Length;
            var m = new double[n, n + 1];
            for (int r = 0; r < n; r++) { for (int c = 0; c < n; c++) m[r, c] = a[r, c]; m[r, n] = y[r]; }
            for (int p = 0; p < n; p++)
            {
                int best = p;
                for (int r = p + 1; r < n; r++) if (System.Math.Abs(m[r, p]) > System.Math.Abs(m[best, p])) best = r;
                if (System.Math.Abs(m[best, p]) < 1e-12) return null;
                if (best != p) for (int c = 0; c <= n; c++) { var t = m[p, c]; m[p, c] = m[best, c]; m[best, c] = t; }
                for (int r = p + 1; r < n; r++)
                {
                    double f = m[r, p] / m[p, p];
                    for (int c = p; c <= n; c++) m[r, c] -= f * m[p, c];
                }
            }
            var x = new float[n];
            for (int r = n - 1; r >= 0; r--)
            {
                double s = m[r, n];
                for (int c = r + 1; c < n; c++) s -= m[r, c] * x[c];
                x[r] = (float)(s / m[r, r]);
            }
            return x;
        }

        /// <summary>窓の重み（1=完全に均す〜0=元の形）。dx=|x|、dz=鼻先からの高さ。</summary>
        internal static float FaceMask(float dx, float dz)
        {
            float wx = 1f - Smooth01((dx - FaceFlatHalfWidth) / (FaceFadeHalfWidth - FaceFlatHalfWidth));
            float wTop = 1f - Smooth01((dz - FaceFlatTop) / (FaceFadeTop - FaceFlatTop));
            float wBot = 1f - Smooth01((FaceFlatBottom - dz) / (FaceFlatBottom - FaceFadeBottom));
            return wx * wTop * wBot;
        }

        private static float Smooth01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// 頭部（<paramref name="headSubmesh"/>）の顔の前面を均す。メッシュ空間は Z-up・顔が -y 側（ClassifyCap の実測）。
        /// 鼻先＝頭部で最も前（y 最小）の頂点を窓の基準にする（歯・舌の島は除く）。
        /// </summary>
        internal static string FlattenFace(Mesh mesh, int headSubmesh)
        {
            if (headSubmesh < 0 || headSubmesh >= mesh.subMeshCount) return "顔の均し=SKIP（頭部サブメッシュなし）";
            var v = mesh.vertices;
            var n = mesh.normals;
            var uv = mesh.uv;
            if (n == null || n.Length != v.Length) return "顔の均し=SKIP（法線なし）";
            var inHead = new HashSet<int>(mesh.GetTriangles(headSubmesh));

            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            int tip = -1;
            foreach (var i in inHead)
            {
                min = Vector3.Min(min, v[i]); max = Vector3.Max(max, v[i]);
                if (uv[i].y >= MouthIslandMinV) continue;
                if (tip < 0 || v[i].y < v[tip].y) tip = i;
            }
            if (tip < 0) return "顔の均し=SKIP（鼻先が見つからない）";
            float frontY = min.y + (max.y - min.y) * FaceFrontShare;
            var nose = v[tip];

            // 当てはめ: 窓より一回り広く取る（縁の外も面が実物に沿っていないと縁で段になる）
            var pts = new List<Vector3>();
            foreach (var i in inHead)
            {
                if (uv[i].y >= MouthIslandMinV || v[i].y > frontY) continue;
                float dx = v[i].x - nose.x, dz = v[i].z - nose.z;
                if (Mathf.Abs(dx) > FaceFadeHalfWidth + 0.01f || dz > FaceFadeTop + 0.01f || dz < FaceFadeBottom - 0.01f) continue;
                pts.Add(new Vector3(dx, v[i].y, dz));
            }
            const float sx = 0.06f, sz = 0.08f;
            int kept;
            var coef = FitFaceSurface(pts, sx, sz, FaceFitTrim, 4, out kept);
            if (coef == null) return "顔の均し=SKIP（当てはめが解けない 点=" + pts.Count + "）";

            int moved = 0;
            float maxShift = 0f;
            foreach (var i in inHead)
            {
                if (v[i].y > frontY) continue;
                float dx = v[i].x - nose.x, dz = v[i].z - nose.z;
                float w = FaceMask(Mathf.Abs(dx), dz);
                if (w <= 0f) continue;
                float y = EvalFace(coef, dx / sx, dz / sz);
                // 面の法線（前＝-y）。F = y - P(x,z) の勾配の逆向き
                const float h = 1e-3f;
                float py = (EvalFace(coef, (dx + h) / sx, dz / sz) - EvalFace(coef, (dx - h) / sx, dz / sz)) / (2f * h);
                float pz = (EvalFace(coef, dx / sx, (dz + h) / sz) - EvalFace(coef, dx / sx, (dz - h) / sz)) / (2f * h);
                var nf = new Vector3(py, -1f, pz).normalized;
                float shift = Mathf.Abs(y - v[i].y) * w;
                maxShift = Mathf.Max(maxShift, shift);
                v[i] = new Vector3(v[i].x, Mathf.Lerp(v[i].y, y, w), v[i].z);
                n[i] = Vector3.Slerp(n[i].normalized, nf, w).normalized;
                moved++;
            }
            mesh.vertices = v;
            mesh.normals = n;
            mesh.ClearBlendShapes();
            mesh.RecalculateBounds();
            return "顔の均し: 当てはめ点=" + kept + "/" + pts.Count + " 動かした頂点=" + moved
                 + " 最大移動=" + (maxShift * 1000f).ToString("F1") + "mm / 鼻先 " + nose.ToString("F3")
                 + " / ブレンドシェイプを落とした";
        }

        /// <summary>つばと判定する前方の割合（境界箱の y 幅に対する比）。</summary>
        private const float VisorFrontShare = 0.25f;

        /// <summary>同・高さの割合（境界箱の z 高さに対する比）。</summary>
        private const float VisorHeightShare = 0.40f;

        /// <summary>
        /// Suit を三角形単位で Shirt / Undershirt に振り分ける。頂点ではなく三角形の UV 重心で
        /// 元テクスチャを引く＝UV島の縁でシームの外側を拾う事故を避ける。
        /// 白ユニと紺アンダーは UV島が分かれている＝縫い目で頂点も割れているはずなので、
        /// 1頂点が両領域の三角形に共有されることは原則ない。起きた分は多数決にして件数を報告する。
        /// </summary>
        private static int[] ClassifySuit(Mesh mesh, Texture2D tex, out string note)
        {
            var uv = mesh.uv;
            var tris = mesh.triangles;
            int vcount = mesh.vertexCount;

            var voteShirt = new int[vcount];
            var voteUnder = new int[vcount];
            int triShirt = 0, triUnder = 0;

            for (int t = 0; t < tris.Length; t += 3)
            {
                int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                var mid = (uv[a] + uv[b] + uv[c]) / 3f;
                var col = tex.GetPixelBilinear(mid.x, mid.y);
                float luma = 0.2126f * col.r + 0.7152f * col.g + 0.0722f * col.b;
                bool navy = luma < NavyLuma && col.b > col.r * NavyBlueOverRed;
                if (navy) { triUnder++; voteUnder[a]++; voteUnder[b]++; voteUnder[c]++; }
                else { triShirt++; voteShirt[a]++; voteShirt[b]++; voteShirt[c]++; }
            }

            int conflicts = 0;
            var outRegion = new int[vcount];
            for (int i = 0; i < vcount; i++)
            {
                if (voteShirt[i] > 0 && voteUnder[i] > 0) conflicts++;
                outRegion[i] = (voteUnder[i] > voteShirt[i]) ? (int)Region.Undershirt : (int)Region.Shirt;
            }

            note = "三角形 Shirt=" + triShirt + " Undershirt=" + triUnder
                 + " / 頂点の領域またぎ=" + conflicts + "（0なら島が完全に分離）";
            return outRegion;
        }

        /// <summary>
        /// Pants を三角形単位で Pants / Belt に振り分ける。ベルトは**別メッシュではなく Pants の中の帯**で、
        /// テクスチャ上は専用のUV島（濃茶の革）として描かれている。ここを塗り分けないと白ズボンの上に
        /// 白いベルトが乗るだけになり、腰に何も無いように見える（2026-07-29 監督指摘）。
        /// 判定・多数決は <see cref="ClassifySuit"/> と同じ流儀。
        /// </summary>
        private static int[] ClassifyPants(Mesh mesh, Texture2D tex, out string note)
        {
            var uv = mesh.uv;
            var tris = mesh.triangles;
            int vcount = mesh.vertexCount;

            var votePants = new int[vcount];
            var voteBelt = new int[vcount];
            int triPants = 0, triBelt = 0;

            for (int t = 0; t < tris.Length; t += 3)
            {
                int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                var mid = (uv[a] + uv[b] + uv[c]) / 3f;
                var col = tex.GetPixelBilinear(mid.x, mid.y);
                float luma = 0.2126f * col.r + 0.7152f * col.g + 0.0722f * col.b;
                if (luma < BeltLuma) { triBelt++; voteBelt[a]++; voteBelt[b]++; voteBelt[c]++; }
                else { triPants++; votePants[a]++; votePants[b]++; votePants[c]++; }
            }

            int conflicts = 0;
            var outRegion = new int[vcount];
            for (int i = 0; i < vcount; i++)
            {
                if (votePants[i] > 0 && voteBelt[i] > 0) conflicts++;
                outRegion[i] = (voteBelt[i] > votePants[i]) ? (int)Region.Belt : (int)Region.Pants;
            }

            note = "三角形 Pants=" + triPants + " Belt=" + triBelt
                 + " / 頂点の領域またぎ=" + conflicts + "（0なら島が完全に分離）";
            return outRegion;
        }

        /// <summary>袖口での半径倍率。実物のユニフォームの袖はアンダーシャツの腕より明らかに太い。</summary>
        private const float SleeveFlare = 1.25f;

        /// <summary>
        /// 広げ始める所（肩の関節＝0・袖口＝1）。ここまでは腕に沿わせる。肩から広げると、太い筒の中を細い腕が動いているように見える
        /// （オーナー指摘 2027-01-01。それまでは肩から 1.45 倍へ広げていた）。
        /// </summary>
        private const float SleeveFlareFrom = 0.35f;

        /// <summary>この回のベイクで使う倍率（既定は <see cref="SleeveFlare"/>）。切り分け用に差し替える。</summary>
        private static float _flare = SleeveFlare;

        /// <summary>
        /// ユニフォームの袖を張り出させる。購入素体の袖は**アンダーシャツの腕とほぼ同じ太さの筒**で、
        /// 色を塗り分けただけでは「腕に色の境目が描いてある」ようにしか見えない
        /// （2026-07-29 監督指摘「袖口は大きく、それが再現されていない」）。
        ///
        /// 袖はアンダーシャツの腕とは**別のシェル**（袖口は塞がっていて、腕の筒がその中を通っている）
        /// なので、外へ広げても穴は開かない。<see cref="SleeveFlareFrom"/> から袖口へ向けて半径を <see cref="SleeveFlare"/> 倍まで
        /// なめらかに太らせる。
        ///
        /// 腕の軸は**上腕ボーンのバインドポーズ**から取る。素体はAポーズで腕がX軸に平行でないため、
        /// メッシュ座標から軸を推測すると胴の頂点まで巻き込む（2026-07-29 実測で確認）。
        /// 法線は触らない: 非溶接メッシュを RecalculateNormals すると UV島の境目が全部ハードエッジになり
        /// 体が面取りされて見える。半径方向の緩い拡大では法線の狂いはポスタライズ後に判別できない。
        /// </summary>
        private static string FlareSleeves(Mesh mesh, int[] region, SkinnedMeshRenderer smr, Animator anim)
        {
            if (smr == null || anim == null || !anim.isHuman) return "袖の張り出し=SKIP（Humanoidでない）";
            var bw = mesh.boneWeights;
            var bind = mesh.bindposes;
            if (bw == null || bw.Length != mesh.vertexCount || bind == null || bind.Length == 0)
                return "袖の張り出し=SKIP（スキン情報なし）";

            var verts = mesh.vertices;
            int moved = 0;
            var arms = new[]
            {
                new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm },
                new[] { HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm },
            };
            foreach (var arm in arms)
            {
                int bi = BoneIndex(smr, anim, arm[0]);
                int bj = BoneIndex(smr, anim, arm[1]);
                if (bi < 0 || bj < 0) continue;
                // bindpose は「メッシュ→ボーン」なので、逆行列でボーン原点をメッシュ空間へ戻す
                var p0 = bind[bi].inverse.MultiplyPoint3x4(Vector3.zero);
                var p1 = bind[bj].inverse.MultiplyPoint3x4(Vector3.zero);
                float len = (p1 - p0).magnitude;
                if (len < 1e-4f) continue;
                var u = (p1 - p0) / len;

                // 袖＝ユニ上の領域かつ支配ボーンが上腕。袖口＝その中で一番肘寄りの位置
                float tMax = 0f;
                for (int i = 0; i < verts.Length; i++)
                    if (region[i] == (int)Region.Shirt && Dominant(bw[i]) == bi)
                        tMax = Mathf.Max(tMax, Vector3.Dot(verts[i] - p0, u) / len);
                if (tMax <= 0.05f) continue;

                for (int i = 0; i < verts.Length; i++)
                {
                    if (region[i] != (int)Region.Shirt || Dominant(bw[i]) != bi) continue;
                    float t = Mathf.Clamp01(Vector3.Dot(verts[i] - p0, u) / len / tMax);
                    float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(SleeveFlareFrom, 1f, t));   // 袖口の近くだけ
                    var d = verts[i] - p0;
                    var along = u * Vector3.Dot(d, u);
                    verts[i] = p0 + along + (d - along) * Mathf.Lerp(1f, _flare, w);
                    moved++;
                }
            }

            mesh.vertices = verts;
            mesh.RecalculateBounds();
            return "袖を張り出した頂点=" + moved + "（袖口 " + _flare.ToString("F2") + "倍）";
        }

        /// <summary>
        /// 袖付けの位置＝上腕ボーンの付け根（肩の関節）から腕の向きへこの長さ[m]の所。購入素体の展開図は身頃が肩の先を越えて
        /// 腕の付け根の上まで続いている（袖との切れ目が実物より腕寄り）ので、ここで割って腕側を袖として扱う（issue #2242）。
        /// </summary>
        private const float ArmholeOffsetM = 0f;

        /// <summary>
        /// 上衣（白ユニ本体）の縞の刻み座標を型紙の座標で作る（issue #2242・<see cref="DuelPatternStripes"/>）。
        /// ① 肩の関節で身頃を割り、腕側（支配ボーンが肩・上腕より先で、関節より腕寄り）を袖として扱う
        /// ② 縞の向き＝胴は展開図の縦、袖は上腕ボーンのバインドポーズの軸。値は立体の上で縞に直角な向きへ 1m で 1 増える
        /// ③ 袖山の身頃側の切れ端は、袖の本体と同じ位置の頂点で値を合わせる（展開図の切れ目で縞がつながる）
        /// </summary>
        private static string ShirtPatternStripes(Mesh mesh, ref int[] region, SkinnedMeshRenderer smr, Animator anim, ref Vector2[] uv1)
        {
            if (smr == null || anim == null || !anim.isHuman) return "上衣の縞=SKIP（Humanoidでない）";
            var bind = mesh.bindposes;
            if (mesh.boneWeights == null || mesh.boneWeights.Length != mesh.vertexCount || bind == null || bind.Length == 0)
                return "上衣の縞=SKIP（スキン情報なし）";
            if (mesh.blendShapeCount > 0) return "上衣の縞=SKIP（ブレンドシェイプあり）";

            var m = DuelPatternStripes.MeshArrays.From(mesh, region, uv1);
            var bones = smr.bones;
            var armP0 = new List<Vector3>();
            var armAlong = new List<Vector3>();
            var armOf = new List<int>();
            for (int i = 0; i < m.Pos.Count; i++) armOf.Add(-1);
            int split = 0;
            var chains = new[]
            {
                new[] { HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm },
                new[] { HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm },
            };
            foreach (var chain in chains)
            {
                int bi = BoneIndex(smr, anim, chain[1]);
                int bj = BoneIndex(smr, anim, chain[2]);
                if (bi < 0 || bj < 0) continue;
                var p0 = bind[bi].inverse.MultiplyPoint3x4(Vector3.zero);
                var p1 = bind[bj].inverse.MultiplyPoint3x4(Vector3.zero);
                if ((p1 - p0).sqrMagnitude < 1e-8f) continue;
                var along = (p1 - p0).normalized;
                var shoulderT = anim.GetBoneTransform(chain[0]);
                var upperT = anim.GetBoneTransform(chain[1]);
                var armBones = new HashSet<int>();
                for (int k = 0; k < bones.Length; k++)
                    if (bones[k] != null && (bones[k] == shoulderT || bones[k].IsChildOf(upperT))) armBones.Add(k);

                int a = armP0.Count;
                armP0.Add(p0); armAlong.Add(along);
                var h = new float[m.Pos.Count];
                for (int i = 0; i < h.Length; i++)
                {
                    bool cand = m.Region[i] == (int)Region.Shirt && armOf[i] < 0 && armBones.Contains(Dominant(m.Bw[i]));
                    h[i] = cand ? Vector3.Dot(m.Pos[i] - p0, along) - ArmholeOffsetM : -0.02f;
                }
                var side = DuelPatternStripes.SplitAtZero(m, h, i => m.Region[i] == (int)Region.Shirt, out int n);
                split += n;
                while (armOf.Count < side.Length) armOf.Add(-1);
                for (int i = 0; i < side.Length; i++) if (side[i]) armOf[i] = a;
            }

            // 縞の向きと目標の勾配（三角形ごと）
            var sel = new List<int>();
            var across = new List<Vector3>();
            var weight = new List<float>();
            var triClass = new List<int>();
            int degenerate = 0;
            foreach (var tl in m.Tris)
                for (int t = 0; t < tl.Count; t += 3)
                {
                    int i0 = tl[t], i1 = tl[t + 1], i2 = tl[t + 2];
                    if (m.Region[i0] != (int)Region.Shirt || m.Region[i1] != (int)Region.Shirt || m.Region[i2] != (int)Region.Shirt) continue;
                    int cls = armOf[i0];
                    if (armOf[i1] != cls || armOf[i2] != cls) continue;   // 割れなかった（対象外の頂点を含む）三角形は解かない
                    Vector3 p0 = m.Pos[i0], p1 = m.Pos[i1], p2 = m.Pos[i2];
                    Vector3 acr; float w;
                    if (cls < 0)
                    {
                        if (!DuelPatternStripes.UvFrame(p0, p1, p2, m.Uv0[i0], m.Uv0[i1], m.Uv0[i2], out var du, out var dv)) { degenerate++; continue; }
                        acr = DuelPatternStripes.Across(p0, p1, p2, dv, du, out w);
                    }
                    else
                    {
                        // 袖：腕の軸に沿う。値の増える向きは腕を回る向き（軸×軸からの外向き）で揃える＝展開図の向きに頼らない
                        var c = (p0 + p1 + p2) / 3f;
                        var rel = c - armP0[cls];
                        var radial = rel - armAlong[cls] * Vector3.Dot(rel, armAlong[cls]);
                        acr = DuelPatternStripes.Across(p0, p1, p2, armAlong[cls], Vector3.Cross(armAlong[cls], radial), out w);
                    }
                    if (w <= 0f) { degenerate++; continue; }
                    sel.Add(i0); sel.Add(i1); sel.Add(i2);
                    across.Add(acr); weight.Add(w); triClass.Add(cls);
                }
            var s = DuelPatternStripes.Solve(m.Pos, sel, across, weight, out var comp);

            // 同じ分類（胴・左袖・右袖）の中で一番大きい型紙に、切れ端を合わせる
            int aligned = 0;
            for (int cls = -1; cls < armP0.Count; cls++)
            {
                var size = new Dictionary<int, int>();
                for (int i = 0; i < comp.Length; i++)
                    if (comp[i] >= 0 && armOf[i] == cls) { size.TryGetValue(comp[i], out int c0); size[comp[i]] = c0 + 1; }
                int main = -1, best = -1;
                foreach (var kv in size) if (kv.Value > best) { best = kv.Value; main = kv.Key; }
                foreach (var kv in size)
                    if (kv.Key != main && DuelPatternStripes.AlignTo(m.Pos, s, comp, kv.Key, main)) aligned++;
            }

            int moved = 0;
            for (int i = 0; i < m.Uv1.Count; i++)
                if (comp[i] >= 0 && !float.IsNaN(s[i])) { m.Uv1[i] = new Vector2(m.Uv1[i].x, s[i]); moved++; }
            m.WriteTo(mesh, out region, out uv1);
            return "上衣の縞を型紙で解いた頂点=" + moved + "（袖付けで割った三角形=" + split + "・向きが採れない三角形=" + degenerate
                 + "・切れ端を合わせた型紙=" + aligned + "）";
        }

        /// <summary>
        /// ズボンの縞の刻み座標を型紙の座標で作る（issue #2242）。向き＝展開図の縦、値は立体の上で縞に直角な向きへ 1m で 1 増える。
        /// 対象＝Pants 領域だけでできた三角形（ベルトの帯・バックルは無地なので解かない）。
        /// </summary>
        private static string PantsPatternStripes(Mesh mesh, int[] region, Vector2[] uv1)
        {
            var pos = new List<Vector3>(); mesh.GetVertices(pos);
            var uv0 = new List<Vector2>(); mesh.GetUVs(0, uv0);
            if (uv0.Count != pos.Count) return "ズボンの縞=SKIP（展開図なし）";
            var tris = mesh.triangles;
            var sel = new List<int>();
            var across = new List<Vector3>();
            var weight = new List<float>();
            int degenerate = 0;
            for (int t = 0; t < tris.Length; t += 3)
            {
                int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                if (region[i0] != (int)Region.Pants || region[i1] != (int)Region.Pants || region[i2] != (int)Region.Pants) continue;
                if (!DuelPatternStripes.UvFrame(pos[i0], pos[i1], pos[i2], uv0[i0], uv0[i1], uv0[i2], out var du, out var dv)) { degenerate++; continue; }
                var acr = DuelPatternStripes.Across(pos[i0], pos[i1], pos[i2], dv, du, out float w);
                if (w <= 0f) { degenerate++; continue; }
                sel.Add(i0); sel.Add(i1); sel.Add(i2);
                across.Add(acr); weight.Add(w);
            }
            var s = DuelPatternStripes.Solve(pos, sel, across, weight, out var comp);
            int moved = 0;
            for (int i = 0; i < uv1.Length; i++)
                if (comp[i] >= 0 && !float.IsNaN(s[i])) { uv1[i].y = s[i]; moved++; }
            return "ズボンの縞を型紙で解いた頂点=" + moved + "（向きが採れない三角形=" + degenerate + "）";
        }

        private static int BoneIndex(SkinnedMeshRenderer smr, Animator anim, HumanBodyBones human)
        {
            var t = anim.GetBoneTransform(human);
            if (t == null) return -1;
            var bones = smr.bones;
            for (int i = 0; i < bones.Length; i++) if (bones[i] == t) return i;
            return -1;
        }

        private static int Dominant(BoneWeight w)
        {
            int b = w.boneIndex0; float m = w.weight0;
            if (w.weight1 > m) { b = w.boneIndex1; m = w.weight1; }
            if (w.weight2 > m) { b = w.boneIndex2; m = w.weight2; }
            if (w.weight3 > m) { b = w.boneIndex3; }
            return b;
        }

        private static Mesh MeshOf(Renderer r)
        {
            var smr = r as SkinnedMeshRenderer;
            if (smr != null) return smr.sharedMesh;
            var mf = r.GetComponent<MeshFilter>();
            return mf == null ? null : mf.sharedMesh;
        }

        /// <summary>
        /// テクスチャを importer 設定に触らず読めるようにする（isReadable を書き換えると
        /// 購入アセット側の .meta を汚すため、ファイルを直接デコードする）。
        /// </summary>
        private static Texture2D LoadReadable(string assetPath)
        {
            var full = Path.Combine(Application.dataPath, "..", assetPath);
            if (!File.Exists(full)) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(full), false))
            {
                Object.DestroyImmediate(tex);
                return null;
            }
            return tex;
        }
    }
}
