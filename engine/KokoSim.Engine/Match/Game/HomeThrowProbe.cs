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
    HomePlayResolver.HomeThrowOutcome? Outcome)
{
    // ── 送る判断と時計の内訳（issue #2333）。0 / null＝測っていない（古い呼び出し）。
    /// <summary>その時点のアウト数（打った後・この走者より前の憤死を含む）。</summary>
    public int Outs { get; init; }
    /// <summary>走者の走塁（Baserunning）と走力（Speed）の表示値。</summary>
    public int RunnerBaserunning { get; init; }
    public int RunnerSpeed { get; init; }
    /// <summary>送る判断に使った生還の見込み（0〜1）。</summary>
    public double Probability { get; init; }
    /// <summary>判定の margin[s]（守備−走者＋校正項。正＝セーフ寄り）。</summary>
    public double MarginSeconds { get; init; }
    /// <summary>margin に入っている校正項[s]（外野の本塁送球なら outfield_home_success_bias）。</summary>
    public double BiasSeconds { get; init; }
    /// <summary>走者が本塁に着く秒（打った瞬間＝0）。</summary>
    public double RunnerSeconds { get; init; }
    /// <summary>守備が捕った秒・投げた秒・本塁に届いた秒・タッチを終える秒（打った瞬間＝0）。</summary>
    public double FieldedAtSeconds { get; init; }
    public double ReleaseAtSeconds { get; init; }
    public double ArriveAtSeconds { get; init; }
    public double TagDoneAtSeconds { get; init; }
    /// <summary>走り出しの追加の遅れ[s]（捕球ミスの読み・フライの読み）。</summary>
    public double ExtraStartDelaySeconds { get; init; }
    /// <summary>処理点の座標[m]（本塁が原点・+Z が中堅方向）。</summary>
    public double FieldedX { get; init; }
    public double FieldedZ { get; init; }
}

/// <summary>
/// 本塁送球の観測口（issue #1862・Balance CLI の <c>home-throws</c> 専用）。既定は null＝何もしない。
/// 呼ばれるのは本塁突入の裁定の中だけで、乱数を引かず結果も変えない（純関数で距離と中継の有無を出すだけ）。
/// 並列に回す試合から呼ばれるので、受け側（<see cref="Sink"/>）はスレッド安全にすること。
/// </summary>
internal static class HomeThrowProbe
{
    // AsyncLocal＝設定した呼び出しの流れ（GameSimulation の Parallel.For の各試合を含む）にだけ届く。
    // 同じ時間に別のテストが試合を回しても、その試合の観測は混ざらない（issue #2333 の帯の検査）。
    private static readonly System.Threading.AsyncLocal<Action<HomeThrowSample>?> _sink = new();

    internal static Action<HomeThrowSample>? Sink
    {
        get => _sink.Value;
        set => _sink.Value = value;
    }

    internal static void Observe(HomeThrowScene scene, int fromBase, bool sent, HomePlaySituation s,
        BaserunningCoefficients c, HomePlayResolver.HomeThrowOutcome? outcome)
        => Observe(scene, fromBase, sent, s, c, outcome, runner: null, field: null, outs: 0, probability: 0.0, startDelay: 0.0);

    /// <summary>
    /// 送る判断と時計の内訳つき（issue #2333）。runner/field が null なら内訳は測らない。
    /// 純計算だけ（乱数を引かない・状態を変えない）。
    /// </summary>
    internal static void Observe(HomeThrowScene scene, int fromBase, bool sent, HomePlaySituation s,
        BaserunningCoefficients c, HomePlayResolver.HomeThrowOutcome? outcome,
        Players.Player? runner, Field.FieldGeometry? field, int outs, double probability, double startDelay)
    {
        if (Sink is not { } sink) return;
        var home = new Vector3D(0, 0, 0);
        var dx = s.BallFieldedPoint.X - home.X;
        var dz = s.BallFieldedPoint.Z - home.Z;
        var path = HomePlayResolver.ResolveThrowPath(s, home, c);
        var sample = new HomeThrowSample(scene, fromBase, sent, path.HasRelay, Math.Sqrt(dx * dx + dz * dz),
            s.OutfielderThrowSpeedMps, outcome);
        if (runner is not null && field is not null)
        {
            var tagUp = scene == HomeThrowScene.TagUp;
            var p = tagUp ? HomePlayResolver.TagUpHomeParams(c) : HomePlayResolver.HomeParams(c);
            var hold = HomePlayResolver.OutfieldHomeHoldSeconds(s, c);
            var judged = HomePlayResolver.ResolveThrowPath(s, home, c, hold);
            var runnerT = tagUp
                ? HomePlayResolver.TagUpRunnerTimeSeconds(runner, fromBase, 4, s, field, c)
                : HomePlayResolver.RunnerTimeSeconds(runner, fromBase, 4, field, c, startDelay);
            var margin = tagUp
                ? HomePlayResolver.TagUpMargin(runner, fromBase, s, field, c, p)
                : HomePlayResolver.Margin(runner, fromBase, s, field, c, p, startDelay);
            var tagDone = judged.ArriveAtSeconds + p.TagSeconds;
            sample = sample with
            {
                Outs = outs, RunnerBaserunning = runner.Baserunning, RunnerSpeed = runner.Speed,
                Probability = probability, MarginSeconds = margin, BiasSeconds = margin - (tagDone - runnerT),
                RunnerSeconds = runnerT, FieldedAtSeconds = s.BallFieldedAtSeconds, ReleaseAtSeconds = judged.ReleaseAtSeconds,
                ArriveAtSeconds = judged.ArriveAtSeconds, TagDoneAtSeconds = tagDone, ExtraStartDelaySeconds = startDelay,
                FieldedX = s.BallFieldedPoint.X, FieldedZ = s.BallFieldedPoint.Z,
            };
        }
        sink(sample);
    }
}
