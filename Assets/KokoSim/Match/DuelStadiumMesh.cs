using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 球場の形（1球場ぶん）を焼いた資産。<c>data/stadiums/&lt;name&gt;.obj</c> ＋ <c>.mtl</c> を
    /// <c>DuelStadiumBaker</c>（エディタ）が読んで作る。
    ///
    /// <b>なぜ OBJ をそのまま Assets へ置かないか</b>: Assets 内の .obj は Unity のモデルインポータが
    /// 勝手に取り込み、マテリアルまで作る。この球場の面は**自前の平面ランバート**
    /// （<c>KokoSim/DuelStageProxyLambert</c>）1本で塗るので、インポータが作る URP Lit の材質は要らない。
    /// data/ に置いて自前で読めば、形の単一ソースが <c>tools/stadium-gen.py</c> のままになる。
    ///
    /// <b>なぜ Resources に置いてよいか</b>: 中身は全部**生成物**で、購入資産の GUID を1つも参照しない
    /// （<see cref="DuelAssetCatalog"/> を gitignore している理由がここには無い）。1球場ぶんで
    /// 約39,000 三角形＋観客（満員12,898人・約206,000 三角形。issue #705）＝ビルドに丸ごと入っても軽い。
    ///
    /// 部位を <c>o</c> グループ単位で分けてあるのは、後から一部だけ隠す／差し替えるため
    /// （例: 対決ビューでネット裏スタンドだけ落とす）。材質はグループの中のサブメッシュに割る。
    /// </summary>
    public sealed class DuelStadiumMesh : ScriptableObject
    {
        /// <summary>Resources からの読み出し名（＝ファイル名）。汎用の standard はこの名前のまま。</summary>
        public const string ResourceName = "DuelStadiumMesh";

        /// <summary>汎用（伸縮して全球場に使う）モデルの名前。</summary>
        public const string StandardModel = "standard";

        /// <summary>
        /// モデル名 → Resources の読み出し名（issue #904）。standard は従来どおり <see cref="ResourceName"/>、
        /// それ以外は <c>DuelStadiumMesh_&lt;model&gt;</c>（例: 神宮＝DuelStadiumMesh_jingu）。
        /// </summary>
        public static string ResourceNameFor(string model)
            => string.IsNullOrEmpty(model) || model == StandardModel ? ResourceName : ResourceName + "_" + model;

        [System.Serializable]
        public sealed class Part
        {
            [Tooltip("OBJ の o グループ名（turf_fair / fence_outfield / stand_backstop …）")]
            public string Name;

            [Tooltip("サブメッシュはマテリアルごと。Colors と同数・同順")]
            public Mesh Mesh;

            [Tooltip("サブメッシュごとの色。MTL の Kd をそのまま入れる（sRGB）")]
            public Color[] Colors = new Color[0];

            [Tooltip("サブメッシュごとの「フェンスの上端のライン」印（材質名 fencetop__*）。Colors と同数・同順。判定の高さに含めない（issue #2920）。古い資産は空＝何も外さず全面の最大高を測る（上端ラインを含む球場は焼き直すまで本体が高く出る）")]
            public bool[] TopLine = new bool[0];
        }

        [Tooltip("焼き元の相対パス（data/stadiums/<model>.obj）")]
        public string SourceObj;

        [Tooltip("焼いたときの元ファイルの印（DuelStadiumBaker.SourceKey）。空＝印を付ける前に焼いた古いもの")]
        public string SourceKey = "";

        [Tooltip("モデル名（data/stadiums.yaml の model。standard＝汎用）")]
        public string Model = StandardModel;

        // 焼いたメッシュの寸法（issue #904）。試合の球場寸法へ外野を変形するときの基準。
        // 左右の翼・中堅は判定と同じ値で作ってある（「球場メッシュを検証する」が照合する）。
        // 左右非対称の球場（北海道ボールパーク等・issue #959）は右が左と違う値になる。
        // フェンス高はモデルのフェンス本体の高さ（判定の高さとは違ってよい＝変形で合わせる）。
        // 4つとも既定値は持たない。出どころは OBJ 先頭の `# kokosim:` 行だけ（DuelStadiumBaker が書き込む）。
        [Tooltip("焼いたフェンスの左翼[m]（左右同値の球場では両翼）")]
        [UnityEngine.Serialization.FormerlySerializedAs("BakedWingM")]
        public float BakedLeftM;
        [Tooltip("焼いたフェンスの右翼[m]。0＝左翼と同じ（右を持たない古い資産）")]
        public float BakedRightM = 0f;

        /// <summary>焼いた右翼[m]。<see cref="BakedRightM"/> が未設定（0）なら左翼と同じ。</summary>
        public float EffectiveBakedRightM => BakedRightM > 0f ? BakedRightM : BakedLeftM;
        [Tooltip("焼いたフェンスの中堅[m]")]
        public float BakedCenterM;
        [Tooltip("焼いたフェンス本体の高さ[m]")]
        public float BakedFenceHeightM;

        public Part[] Parts = new Part[0];

        [Tooltip("三角形の総数。焼き直したときに増減が分かるように残す")]
        public int Triangles;

        [Tooltip("観客の人数（満員＝全層の合計。issue #705）")]
        public int CrowdPeople;

        [Tooltip("観客の三角形数（Triangles の内数）")]
        public int CrowdTriangles;
    }
}
