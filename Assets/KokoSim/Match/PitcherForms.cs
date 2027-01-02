using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>投手の投げ方（対決ビューの表示専用）。形そのものは <c>Resources/PitchingForms</c> のファイル。</summary>
    public enum PitcherFormKind
    {
        /// <summary>いつもの投げ方（収録のまま。球を離した後の腕だけ、太ももとグラブを避けて通す）。</summary>
        Usual,
        /// <summary>二段モーションのスリークォーター。足と両手を一度下げて、もう一度上げる。</summary>
        TwoStage,
        /// <summary>すり足の長いテイクバック。足を上げず、地面すれすれで前へ滑らせる。</summary>
        SlideStep,
        /// <summary>沈み込む左腕。足を高く上げて止まり、腕を真下まで下げてから低く沈む。</summary>
        LowSink,
        /// <summary>ひじから上がる本格派。腕を小さくたたみ、ひじを先に肩の高さへ上げる。</summary>
        ElbowFirst,
        /// <summary>上から投げ下ろす左腕。伸ばした腕を大きく回し、後ろ足を高く跳ね上げて終わる。</summary>
        OverTheTop,
        /// <summary>深く沈む速球派。背中が見えるまで体をひねり、前の足から深く踏み出す。</summary>
        DeepStride,
        /// <summary>片足で止まって腕を隠す左腕。足を上げたまま両手を割り、グラブの腕を打者へ伸ばして片足で止まる。腕は小さくたたんだまま上げる。</summary>
        StillBalance,
        /// <summary>後ろ足が高く跳ね上がる右腕。ひざを胸まで上げ、足先を二塁側へ伸ばしてためる。背中が水平になるまで投げ出し、腕を本塁へ伸ばしたまま構える。</summary>
        HighKick,
        /// <summary>横手投げ。横手の投手だけが、必ずこれになる。</summary>
        Sidearm,
    }

    /// <summary>
    /// どの投手がどの投げ方か（オーナー決定 2027-01-01）。投手のタイプとは関係なく、名前から決まる＝入部から卒業まで変わらず、転任で相手校になっても同じ。
    /// 左投手は同じ形を鏡写しで使う。表示だけの個性なので、セーブにも試合の計算にも入れない。割合は見た目だけの値なのでここに置く（YAML の係数にしない）。
    /// </summary>
    public static class PitcherForms
    {
        /// <summary>いつもの投げ方の割合。残りを、ほかの8種類で等しく分ける。</summary>
        public const float UsualShare = 0.20f;

        /// <summary>塁に走者がいるときの、投げ始めてから球を離すまでの長さ[秒]（いつもの投げ方と同じ）。これより長いフォームは、止まる所を縮める。</summary>
        public const float QuickSeconds = DuelStageRig.WindupSeconds;

        private const string Folder = "PitchingForms";
        private const int First = (int)PitcherFormKind.DeepStride;     // はじめに作った6種類。足した投げ方は、この後ろに並べる
        private const int Common = (int)PitcherFormKind.Sidearm - 1;   // いつもの投げ方と横手を除いた数

        /// <summary>投げ方ごとのファイルの名前（＝投球フォームエディターでの名前）。</summary>
        public static string NameOf(PitcherFormKind kind) => kind switch
        {
            PitcherFormKind.TwoStage => "二段モーションのスリークォーター",
            PitcherFormKind.SlideStep => "すり足の長いテイクバック",
            PitcherFormKind.LowSink => "沈み込む左腕",
            PitcherFormKind.ElbowFirst => "ひじから上がる本格派",
            PitcherFormKind.OverTheTop => "上から投げ下ろす左腕",
            PitcherFormKind.DeepStride => "深く沈む速球派",
            PitcherFormKind.StillBalance => "片足で止まって腕を隠す左腕",
            PitcherFormKind.HighKick => "後ろ足が高く跳ね上がる右腕",
            PitcherFormKind.Sidearm => "横手投げ",
            _ => "いつもの投げ方",
        };

        public static PitcherFormKind For(string pitcherName, bool sidearm)
        {
            if (sidearm) return PitcherFormKind.Sidearm;
            if (string.IsNullOrEmpty(pitcherName)) return PitcherFormKind.Usual;
            float roll = (ViewDice.Mix(ViewDice.Hash(pitcherName) ^ 0x3C6EF372u) >> 8) / 16777216f;   // 投げる前の癖・打者の構えと同じ名前から引くので、混ぜて独立にする
            if (roll < UsualShare) return PitcherFormKind.Usual;
            int kind = 1 + Mathf.Min(First - 1, (int)((roll - UsualShare) / ((1f - UsualShare) / First)));
            // 後から足した投げ方は、前からある投げ方のそれぞれから同じだけ分けてもらう＝残りの投手の投げ方は変わらない（分け直すと、育てた投手のほとんどが別の投げ方になる）
            for (int k = First + 1; k <= Common; k++)
                if ((ViewDice.Mix(ViewDice.Hash(pitcherName) ^ (0x9E3779B9u * (uint)k)) >> 8) / 16777216f < 1f / k) kind = k;
            return (PitcherFormKind)kind;
        }

        private static readonly Dictionary<(PitcherFormKind, bool), PitchingForm> Loaded = new();

        /// <summary>投げ方の形。<paramref name="runnersOn"/>＝塁に走者がいる（止まる時間を縮めた形）。ファイルが無ければ null＝収録のまま投げる。</summary>
        public static PitchingForm Load(PitcherFormKind kind, bool runnersOn)
        {
            if (Loaded.TryGetValue((kind, runnersOn), out var form)) return form;
            if (runnersOn) return Loaded[(kind, true)] = Load(kind, false)?.Quickened(QuickSeconds);
            // 名前で直接は引かない: 濁点の入ったファイル名は、OS によって字の組み立てが変わることがある。中の名前で選ぶ
            var files = Resources.LoadAll<TextAsset>(Folder).Select(t => PitchingForm.FromJson(t.text)).Where(f => f != null).ToList();
            foreach (PitcherFormKind k in System.Enum.GetValues(typeof(PitcherFormKind)))
            {
                Loaded[(k, false)] = files.FirstOrDefault(f => f.Name == NameOf(k));
                if (Loaded[(k, false)] == null) Debug.LogWarning("[投球フォーム] 読めない: " + NameOf(k));
            }
            return Loaded[(kind, false)];
        }

        /// <summary>ファイルを書き直したとき（投球フォームエディター）に、読み直させる。</summary>
        public static void Forget() => Loaded.Clear();
    }
}
