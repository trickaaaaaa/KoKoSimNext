namespace KokoSim.Engine.Players;

/// <summary>
/// 打者の足の上げ方（対決ビューの表示専用・オーナー決定 2026-12-29）。試合の解決は読まない＝結果に影響しない。
/// セーブに名前で書くので、名前は変えない。
/// </summary>
public enum BatterLegLift
{
    /// <summary>普通。前ひざを体の前へ軽く上げる。</summary>
    Normal,
    /// <summary>高く上げる。前ひざをベルトの高さまで上げる。</summary>
    High,
    /// <summary>すり足。地面すれすれで踏み出す。</summary>
    Slide,
}

/// <summary>
/// 打者の足の上げ方の決め方。<b>打者のタイプに寄せる</b>＝長打が魅力の選手は高く上げやすく、当てるのがうまい選手はすり足になりやすい。
/// 必ずそうなるわけではなく、逆の形の選手も少しいる。形は入部した時に決まり、卒業まで変わらない（能力が伸びても同じ選手に見える）。
///
/// 自校の選手は入部時に抽選して持つ（<see cref="Season.DevelopingPlayer.LegLift"/>）。相手校の選手は、生まれつきの打者の型
/// （<see cref="Player.BatterArchetype"/>）と選手IDから毎回同じ形に決まる＝セーブに足さない。
/// 割合は見た目だけの値なので、バットの仕上げ（<see cref="Nation.BatFinishes"/>）と同じくここに置く（YAML の係数にしない）。
/// </summary>
public static class BatterLegLifts
{
    /// <summary>長打（または巧打）寄りとみなす、パワーとミートの差[Lv]。</summary>
    internal const int LeanGap = 8;

    private enum Lean { Neutral, Slugger, Contact }

    // (高く上げる, 普通) の割合。残りがすり足
    private static (double High, double Normal) Shares(Lean lean) => lean switch
    {
        Lean.Slugger => (0.60, 0.30),
        Lean.Contact => (0.10, 0.40),
        _ => (0.20, 0.60),
    };

    /// <summary>パワーとミートの差から決める。roll は [0,1) の抽選値。</summary>
    public static BatterLegLift Decide(int power, int contact, double roll)
        => Pick(power - contact >= LeanGap ? Lean.Slugger : contact - power >= LeanGap ? Lean.Contact : Lean.Neutral, roll);

    /// <summary>試合に出ている選手の形。持っていればそれ、無ければ生まれつきの型（型も無ければパワーとミートの差）と選手から決める。</summary>
    public static BatterLegLift For(Player p)
    {
        if (p.LegLift is { } own) return own;
        var roll = RollFor(p.SourceId, p.Name);
        return p.BatterArchetype is { } type ? Pick(LeanOf(type, p.BatterArchetypeFocus), roll) : Decide(p.Power, p.Contact, roll);
    }

    private static BatterLegLift Pick(Lean lean, double roll)
    {
        var (high, normal) = Shares(lean);
        return roll < high ? BatterLegLift.High : roll < high + normal ? BatterLegLift.Normal : BatterLegLift.Slide;
    }

    private static Lean LeanOf(BatterArchetype type, BatterAttribute? focus) => type switch
    {
        BatterArchetype.PowerHitter or BatterArchetype.RawSlugger => Lean.Slugger,
        BatterArchetype.SpeedyContact or BatterArchetype.EyeHitter or BatterArchetype.SmallBall or BatterArchetype.StealSpecialist => Lean.Contact,
        BatterArchetype.OneTool when focus == BatterAttribute.Power => Lean.Slugger,
        BatterArchetype.OneTool when focus == BatterAttribute.Contact => Lean.Contact,
        _ => Lean.Neutral,
    };

    /// <summary>選手から決まる [0,1) の値（乱数不使用・<c>string.GetHashCode</c> 禁止）。校内IDは学校をまたいで重なるので名前も混ぜる。</summary>
    internal static double RollFor(int? id, string? name)
    {
        unchecked
        {
            uint x = 2166136261u;
            if (name != null)
                foreach (var ch in name) x = (x ^ ch) * 16777619u;
            x ^= (uint)(id ?? -1) * 0x9E3779B9u;
            x = (x ^ (x >> 16)) * 0x85EBCA6Bu;
            x = (x ^ (x >> 13)) * 0xC2B2AE35u;
            x ^= x >> 16;
            return x / 4294967296.0;
        }
    }
}
