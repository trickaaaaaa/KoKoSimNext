using KokoSim.Engine.Core;

namespace KokoSim.Engine.Match.Game;

/// <summary>本塁への突入の場面（計測の分類用, issue #1862）。</summary>
internal enum HomeThrowScene
{
    /// <summary>単打で二塁（・三塁）走者が本塁を狙う。</summary>
    Single,
    /// <summary>長打で一塁（・二塁・三塁）走者が本塁を狙う。</summary>
    Double,
    /// <summary>犠飛（三塁走者のタッチアップ）。</summary>
    TagUp,
}

/// <summary>
/// 本塁突入1件の観測（計測専用, issue #1862）。送った／自重した、直接返球か中継か、送球の距離と肩、結果。
/// </summary>
internal readonly record struct HomeThrowSample(
    HomeThrowScene Scene,
    int FromBase,
    bool Sent,
    bool HasRelay,
    double DistanceM,
    double ThrowSpeedMps,
    HomePlayResolver.HomeThrowOutcome? Outcome);

/// <summary>
/// 本塁送球の観測口（issue #1862・Balance CLI の <c>home-throws</c> 専用）。既定は null＝何もしない。
/// 呼ばれるのは本塁突入の裁定の中だけで、乱数を引かず結果も変えない（純関数で距離と中継の有無を出すだけ）。
/// 並列に回す試合から呼ばれるので、受け側（<see cref="Sink"/>）はスレッド安全にすること。
/// </summary>
internal static class HomeThrowProbe
{
    internal static Action<HomeThrowSample>? Sink;

    internal static void Observe(HomeThrowScene scene, int fromBase, bool sent, HomePlaySituation s,
        BaserunningCoefficients c, HomePlayResolver.HomeThrowOutcome? outcome)
    {
        if (Sink is not { } sink) return;
        var home = new Vector3D(0, 0, 0);
        var dx = s.BallFieldedPoint.X - home.X;
        var dz = s.BallFieldedPoint.Z - home.Z;
        var path = HomePlayResolver.ResolveThrowPath(s, home, c);
        sink(new HomeThrowSample(scene, fromBase, sent, path.HasRelay, Math.Sqrt(dx * dx + dz * dz),
            s.OutfielderThrowSpeedMps, outcome));
    }
}
