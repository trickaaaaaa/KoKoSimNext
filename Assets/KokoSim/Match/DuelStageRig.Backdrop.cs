using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 【試作】対決の構図の背景を一枚絵にする。
    ///
    /// <para>対決のカメラは動かない（<see cref="ApplyCalibration"/> で一度決まるだけ）ので、本塁の後ろ
    /// （壁・網・ネット裏の客席）は立体でも一枚絵でも画面上は同じに見える。絵は同じカメラ位置から別に描き
    /// （Blender）、カメラの前に板として立てる。地面の所は透明＝3Dの地面と選手はそのまま。</para>
    ///
    /// <para>出すのは対決の構図のときだけ。守備カメラ・伝令・サヨナラ・プレビュー枠
    /// （<see cref="FramePreview"/>）の間は隠す＝3Dの球場がそのまま映る。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>
        /// 一枚絵の名前（<c>Resources/DuelBackdrop_&lt;名前&gt;</c>）。空＝使わない（従来どおり3Dの球場）。
        /// 撮影レシピの <c>overrides</c> から切り替える。
        /// </summary>
        public static string BackdropName = "";

        /// <summary>板を立てる距離[m]（カメラの正面方向）。球審（約80m）より奥・本塁後方の壁（約98m）より手前。</summary>
        private const float BackdropDistM = 97.0f;

        private GameObject _backdrop;
        private string _backdropBuilt;

        /// <summary>カメラの画角を引き直すたびに呼ぶ（対決の構図か、それ以外かがここで分かる）。</summary>
        private void UpdateBackdrop()
        {
            if (_camera == null) return;
            if (_backdropBuilt != BackdropName)
            {
                if (_backdrop != null) Object.DestroyImmediate(_backdrop);
                _backdrop = null;
                _backdropBuilt = BackdropName;
                if (!string.IsNullOrEmpty(BackdropName)) BuildBackdrop();
            }
            if (_backdrop == null) return;

            bool duel = _previewFrameH <= 0f;
            _backdrop.SetActive(duel);
            if (!duel) return;
            // 絵は正方形（横の画角ぶんの幅。上下は 4:3 の絵に透明の余白を足してある）。
            // 横の画角は欄の縦横比によらず一定なので、板の大きさも一定でよい
            float halfW = BackdropDistM * Mathf.Tan(_cal.FovDeg * 0.5f * Mathf.Deg2Rad) * (16f / 9f);
            _backdrop.transform.localPosition = new Vector3(0f, 0f, BackdropDistM);
            _backdrop.transform.localRotation = Quaternion.identity;
            _backdrop.transform.localScale = new Vector3(2f * halfW, 2f * halfW, 1f);
        }

        private void BuildBackdrop()
        {
            var tex = Resources.Load<Texture2D>("DuelBackdrop_" + BackdropName);
            var shader = Shader.Find("KokoSim/DuelBackdrop");
            if (tex == null || shader == null)
            {
                Debug.LogWarning("一枚絵の背景が見つからない: DuelBackdrop_" + BackdropName
                                 + (shader == null ? "（シェーダ KokoSim/DuelBackdrop も無い）" : ""));
                return;
            }
            _backdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _backdrop.name = "duel-backdrop";
            Object.DestroyImmediate(_backdrop.GetComponent<Collider>());
            _backdrop.transform.SetParent(_camera.transform, false);
            _backdrop.layer = LayerMask.NameToLayer(LayerName);
            var mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            mat.mainTexture = tex;
            var mr = _backdrop.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }
    }
}
