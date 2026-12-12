namespace KokoSim.Engine.Season;

/// <summary>
/// その年度の合宿費として会話で見せて決まった額[万円]（issue #2294）。合宿の費用は収入に比例するので、聞いたとき
/// （夏・冬の合宿週）の信頼度・名声で決まった額を年度末の総括でそのまま引く＝会話の額と引く額が必ず一致する。
/// null＝まだ聞いていない（キャリアシム・旧セーブ）＝総括の時点の式で引く。
/// </summary>
public readonly record struct CampCosts(double? Summer, double? Winter)
{
    /// <summary>どちらもまだ決まっていない。</summary>
    public static CampCosts None => default;

    /// <summary>夏（false）／冬（true）の決まった額。</summary>
    public double? For(bool winter) => winter ? Winter : Summer;

    /// <summary>夏／冬の額を決めたものを返す。</summary>
    public CampCosts With(bool winter, double cost)
        => winter ? this with { Winter = cost } : this with { Summer = cost };
}
