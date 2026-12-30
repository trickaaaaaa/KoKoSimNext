namespace KokoSim.Unity.Match
{
    /// <summary>打者の構えの形（対決ビューの表示専用）。</summary>
    public enum BatterStanceKind
    {
        /// <summary>ふつうの構え（収録のまま）。</summary>
        Standard,
        /// <summary>手を額の高さへ上げ、頭の上を越えてバットの先を投手へ倒す。</summary>
        PointOverHead,
        /// <summary>胸の高さの手から、体の前でバットの先を投手へ倒す。</summary>
        PointInFront,
        /// <summary>オープンスタンス。前の足を外へ引いて、胸を投手へ開く。</summary>
        Open,
        /// <summary>バットを後ろの肩にかつぐ。</summary>
        OnShoulder,
        /// <summary>神主打法。体の前にバットをまっすぐ立てる。</summary>
        Kannushi,
        /// <summary>手を頭の横まで上げ、バットを高く立てる。</summary>
        HighHands,
        /// <summary>腰を落として前にかがみ、バットを後ろへ寝かせる。</summary>
        Crouch,
        /// <summary>クローズドスタンス。前の足を本塁側へ出し、背中を投手へ見せる。</summary>
        Closed,
        /// <summary>足をそろえ気味にして、前の足はつま先だけを着く。</summary>
        TipToe,
        /// <summary>がに股。両ひざを割って手を前へ出す。ごくまれ。</summary>
        KneesOut,
    }

    /// <summary>足を上げながらトップへ入るときの、手とバットの動かし方（対決ビューの表示専用）。</summary>
    public enum BatterLoadKind
    {
        /// <summary>ふつう。手を引きながら、バットを頭の上へ寝かせる。</summary>
        Standard,
        /// <summary>手を一度下げてから引き上げる（ヒッチ）。</summary>
        Hitch,
        /// <summary>ほとんど動かさない。バットを立てたまま、少しだけ引く。</summary>
        Quiet,
        /// <summary>手を高く振りかぶる。</summary>
        HighLift,
        /// <summary>バットの先をぐるっと回しながら入る。</summary>
        Loop,
        /// <summary>バットを頭の後ろへ深く入れる。</summary>
        Wrap,
    }

    /// <summary>
    /// どの打者がどの構えか（オーナー決定 2026-12-30）。打者のタイプとは関係なく、名前から決まる＝入部から卒業まで変わらず、転任で相手校になっても同じ。
    /// 表示だけの個性なので、セーブにも試合の計算にも入れない。割合は見た目だけの値なのでここに置く（YAML の係数にしない）。
    /// </summary>
    public static class BatterStances
    {
        /// <summary>ふつうの構えの割合と、がに股の割合。残りを、ほかの9種類で等しく分ける。</summary>
        public const float StandardShare = 0.20f, KneesOutShare = 0.015f;
        private const int Common = (int)BatterStanceKind.KneesOut - 1;   // ふつうとがに股を除いた数

        /// <summary>構えごとの、足を上げるときの手とバットの動き（オーナー決定「構えとセットにする」2026-12-30）。組み合わせを変えるときはここだけ直す。</summary>
        public static BatterLoadKind LoadOf(BatterStanceKind stance) => stance switch
        {
            BatterStanceKind.Open or BatterStanceKind.KneesOut => BatterLoadKind.Hitch,
            BatterStanceKind.HighHands or BatterStanceKind.Crouch => BatterLoadKind.Quiet,
            BatterStanceKind.OnShoulder or BatterStanceKind.TipToe => BatterLoadKind.HighLift,
            BatterStanceKind.Kannushi or BatterStanceKind.PointInFront => BatterLoadKind.Loop,
            BatterStanceKind.PointOverHead or BatterStanceKind.Closed => BatterLoadKind.Wrap,
            _ => BatterLoadKind.Standard,
        };

        public static BatterStanceKind For(string batterName)
        {
            if (string.IsNullOrEmpty(batterName)) return BatterStanceKind.Standard;
            float roll = (ViewDice.Mix(ViewDice.Hash(batterName) ^ 0x5B7A11E3u) >> 8) / 16777216f;   // 構え直す癖と同じ名前から引くので、混ぜて独立にする
            if (roll < StandardShare) return BatterStanceKind.Standard;
            roll -= StandardShare; if (roll < KneesOutShare) return BatterStanceKind.KneesOut;
            float each = (1f - StandardShare - KneesOutShare) / Common;
            return (BatterStanceKind)(1 + System.Math.Min(Common - 1, (int)((roll - KneesOutShare) / each)));
        }
    }
}
