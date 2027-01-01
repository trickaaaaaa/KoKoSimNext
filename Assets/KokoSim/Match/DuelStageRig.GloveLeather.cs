using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 選手ごとのグラブ・ミットの色（issue #3622・設計書18 §3.3.2b）。色は <see cref="GloveLeathers"/> が選手から決める。
    /// 選手が分からない画面（ユニフォームの見本など）は、作ったときの色（投手・野手＝明るい茶、捕手＝焦げ茶）のまま。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>革の色。規定の3系統（ブラウン・オレンジ・ブラック）だけ。見本を並べてオーナーが選んだ（2027-01-01）。</summary>
        internal static Color GloveLeatherColorOf(GloveLeather leather) => leather switch
        {
            GloveLeather.Cream => new Color(0.89f, 0.78f, 0.58f),
            GloveLeather.Brown => new Color(0.56f, 0.34f, 0.18f),
            GloveLeather.DarkBrown => new Color(0.36f, 0.21f, 0.13f),
            GloveLeather.Orange => new Color(0.88f, 0.50f, 0.17f),
            GloveLeather.DeepOrange => new Color(0.74f, 0.34f, 0.11f),
            GloveLeather.Black => UniformPalette.PaletteBlack,
            _ => GloveLeatherColor,
        };

        /// <summary>
        /// その役者のグラブを塗る。捕手のミットのふちのひもは頂点色の明るい茶のまま（野手・捕手のひもは、ブラックとブラウン系なら
        /// 本体の色に関係なく使える。くぼみの形も読みやすい）。
        /// </summary>
        private static void SetGloveLeather(Actor actor, GloveLeather leather)
        {
            if (actor?.GloveProp == null) return;
            var r = actor.GloveProp.GetComponent<MeshRenderer>();
            if (r != null && r.sharedMaterial != null) r.sharedMaterial.SetColor("_BaseColor", GloveLeatherColorOf(leather));
        }

        /// <summary>検査・撮影用: その守備位置のグラブの色。</summary>
        internal Color? GloveColorForTest(FieldPosition pos)
        {
            var actor = pos == FieldPosition.Pitcher ? _pitcher : pos == FieldPosition.Catcher ? _catcher : _fieldCast.TryGetValue(pos, out var a) ? a : null;
            var r = actor?.GloveProp != null ? actor.GloveProp.GetComponent<MeshRenderer>() : null;
            return r == null ? null : r.sharedMaterial.GetColor("_BaseColor");
        }
    }
}
