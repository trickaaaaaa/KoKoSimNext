using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 選手の背番号（design-18 §3.6）。高校野球の背番号は白い布の四角に黒の数字で、ユニフォームの上から縫い付ける。
    /// それを縦縞と同じく**生地の上に描く**方式で表し、体の外に板を浮かべない。
    /// <para>
    /// 購入素体の上衣メッシュ（<see cref="SuitMeshName"/>）の複製に、背中の面に沿って測った座標（<see cref="DuelBackUnwrap"/>）を uv3 として足し、
    /// シェーダ <c>KokoSim/DuelStageProxyLambert</c> が布・布の厚みの影・数字（Resources/DuelBackNumberDigits）を重ねる。
    /// バインドポーズの座標で塗るのでポーズで埋まらず、生地と一緒に動く。左右反転した役者は <c>_Mirrored</c> で読み向きを戻す。
    /// </para>
    /// <para>
    /// 旧方式（#434 の板）は、ポーズで板が体に埋まり、数字が鏡文字のまま撤去された（#453）。
    /// 焼いた資産（Vendor/Generated）は触らない＝焼き直しや素材リポジトリへの反映が要らない。上衣は全員で同じ1枚なので、複製もリグに1枚。
    /// 番号は役者ごとのマテリアルに持つ。体つきと同じ所（守備9人・打者・走者）から渡す。
    /// </para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>購入素体の上衣メッシュ名（DuelVendorRegionBaker の SuitMeshName と同じ）。</summary>
        private const string SuitMeshName = "A_Players_0001_Suit_0001";

        /// <summary>布の大きさ [m]（幅・縦）。全員同じ（2027-01-02 オーナー決定。18×19cm より少し大きい方・字のお手本に合わせて少し横長）。</summary>
        internal static readonly Vector2 BackClothSize = new Vector2(0.24f, 0.222f);

        /// <summary>布の上端の高さ（購入素体のバインドポーズ・メッシュ空間 [m]）。襟（1.51）の少し下。</summary>
        internal const float BackClothTop = 1.42f;

        /// <summary>数字の絵の、輪郭までの距離の幅（1マスに対する割合）。tools/duel-back-numbers.py の RANGE と同じ。</summary>
        private const float BackDigitsRange = 0.10f;

        /// <summary>絵にある番号の上限。</summary>
        private const int BackNumberMax = 99;

        /// <summary>【撮影用】全員の背番号をこの番号に差し替える（0＝試合のデータのまま）。鏡文字の確認は左右非対称な番号（17 など）で撮る。</summary>
        public static int BackNumberOverrideForCapture;

        private Mesh _backCoordSuit;
        private Texture2D _backDigits;
        private int _batterNumber;

        /// <summary>いまの打者の背番号（0＝出さない）。代打で打者が替われば番号も替わる。</summary>
        public int BatterNumber { get => _batterNumber; set { _batterNumber = value; SetBackNumber(_batter, value); } }

        /// <summary>役者の背番号を差し替える（1〜99 でなければ出さない）。購入素体でない役者（審判・素材が無い環境）では何もしない。</summary>
        private void SetBackNumber(Actor a, int number)
        {
            var mat = a?.RegionMat;
            if (mat == null || !mat.HasProperty("_BackNumber")) return;
            if (BackNumberOverrideForCapture > 0) number = BackNumberOverrideForCapture;
            if (_backDigits == null) _backDigits = Resources.Load<Texture2D>("DuelBackNumberDigits");
            bool ready = number >= 1 && number <= BackNumberMax && a.HasBackCoords && _backDigits != null;
            mat.SetFloat("_BackNumber", ready ? number : 0f);
            if (!ready) return;
            mat.SetTexture("_BackDigits", _backDigits);
            mat.SetVector("_BackCloth", new Vector4(BackClothSize.x, BackClothSize.y, BackDigitsRange, a.BodyScale));
            mat.SetFloat("_Mirrored", a.Mirrored ? 1f : 0f);
        }

        /// <summary>検査用: 役者の背中に出している番号（0＝出ていない・-1＝背番号を持てない役者）、左右反転、体つき。</summary>
        internal (int Number, bool Mirrored, float Build) BackNumberForTest(string who)
        {
            var a = who == "batter" ? _batter : who == "pitcher" ? _pitcher : who == "catcher" ? _catcher : who == "umpire" ? _umpire
                : System.Enum.TryParse<KokoSim.Engine.Match.Field.FieldPosition>(who, out var p) && _fieldCast.TryGetValue(p, out var f) ? f : null;
            var mat = a?.RegionMat;
            if (mat == null || !a.HasBackCoords) return (-1, false, 0f);
            return (Mathf.RoundToInt(mat.GetFloat("_BackNumber")), mat.GetFloat("_Mirrored") > 0.5f, mat.GetFloat("_BackBuild"));
        }

        /// <summary>役者の上衣を、背番号の座標（uv3）を持つ複製へ差し替える。上衣が無い・読めないなら false＝背番号は出ない（無地のまま）。</summary>
        private bool UseBackCoordSuit(GameObject go)
        {
            foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.name != SuitMeshName || smr.sharedMesh == null) continue;
                if (_backCoordSuit == null)
                {
                    var src = smr.sharedMesh;
                    if (!src.isReadable) return false;
                    _backCoordSuit = Object.Instantiate(src);
                    _backCoordSuit.name = src.name + "_BackNumber";
                    _backCoordSuit.hideFlags = HideFlags.HideAndDontSave;
                    _backCoordSuit.SetUVs(2, DuelBackUnwrap.Coords(smr, go.GetComponentInChildren<Animator>(), BuildShape, BackClothTop));
                    _meshes.Add(_backCoordSuit);
                }
                smr.sharedMesh = _backCoordSuit;
                return true;
            }
            return false;
        }
    }
}
