using System.Globalization;

namespace KokoSim.Balance.Calibration;

/// <summary>
/// 動かしてよい係数1つ（issue #2069）。<see cref="Path"/> は data/coefficients.yaml のドット区切りのパス。
/// 探索はこの範囲の外へ出ない。値は <see cref="Step"/> の刻みに丸める（YAML・C# 既定に書く値を整える）。
/// </summary>
public sealed record CalibrationKnob(string Path, double Min, double Max, double Step)
{
    /// <summary>刻みの小数桁数（0.001→3）。書き出しの書式にも使う。</summary>
    public int Decimals
    {
        get
        {
            var s = Step.ToString("0.##########", CultureInfo.InvariantCulture);
            var dot = s.IndexOf('.');
            return dot < 0 ? 0 : s.Length - dot - 1;
        }
    }

    /// <summary>刻みに丸め、範囲に収める。</summary>
    public double Round(double x)
    {
        var r = Math.Round(Math.Round(x / Step) * Step, Decimals);
        return Math.Clamp(r, Min, Max);
    }

    public string Format(double x) => x.ToString("F" + Decimals, CultureInfo.InvariantCulture);
}

/// <summary>
/// 帯1つと、それを動かす係数1つの対応（data/calibration-map.yaml の1行）。
/// <see cref="Direction"/> は係数を上げたとき帯の値が上がるなら +1、下がるなら −1。
/// </summary>
public sealed record CalibrationBand
{
    /// <summary>balance-targets.yaml のパス（例: atbat_10k.batting_average）。</summary>
    public required string Id { get; init; }
    /// <summary>測り方（"atbat"＝打席単位の速いシム／"games"＝フルゲーム）。</summary>
    public required string Measure { get; init; }
    /// <summary>測り方が返す指標の名前（例: batting_average）。</summary>
    public required string Metric { get; init; }
    public required double BandMin { get; init; }
    public required double BandMax { get; init; }
    public required CalibrationKnob Knob { get; init; }
    public required int Direction { get; init; }
    /// <summary>中心からのずれの許容＝帯の半幅×これ。中心を狙うのは、シードを替えても帯に残る余裕を取るため。</summary>
    public double ToleranceOfHalfWidth { get; init; } = 0.25;

    public double Center => (BandMin + BandMax) / 2;
    public double Tolerance => (BandMax - BandMin) / 2 * ToleranceOfHalfWidth;
    public bool InBand(double v) => v >= BandMin && v <= BandMax;
    public bool Centered(double v) => Math.Abs(v - Center) <= Tolerance;
}

public sealed record CalibrationOptions
{
    /// <summary>座標ごとの反復を何周まで回すか。</summary>
    public int MaxSweeps { get; init; } = 4;
    /// <summary>係数1つの1回の探索で測る回数の上限（いまの値・端・割線法の分を合わせて）。</summary>
    public int MaxEvalsPerSearch { get; init; } = 10;
    /// <summary>true なら帯の中にあっても中心へ寄せる。既定 false＝帯の外へずれた帯だけ探す。</summary>
    public bool Recenter { get; init; }
    /// <summary>持ち時間[秒]。null＝無制限。記録から読み直した試行は時間を食わない。</summary>
    public double? BudgetSec { get; init; }
}

public enum BandStatus
{
    /// <summary>はじめから帯の中にあり、動かしていない。</summary>
    AlreadyInBand,
    /// <summary>中心の許容内に入った。</summary>
    Centered,
    /// <summary>中心までは寄らないが帯の中。</summary>
    InBand,
    /// <summary>範囲の端まで動かしても入らない（この係数では届かない）。係数は元のまま。</summary>
    Unreachable,
    /// <summary>探す回数の上限に当たり、帯の外のまま。</summary>
    NotConverged,
    /// <summary>時間切れ。その時点の最良の値を残す。</summary>
    TimedOut,
}

public sealed record BandOutcome
{
    public required CalibrationBand Band { get; init; }
    public required double KnobBefore { get; init; }
    public required double KnobAfter { get; init; }
    public double? MetricBefore { get; init; }
    public double? MetricAfter { get; init; }
    public required BandStatus Status { get; init; }
    public string? Note { get; init; }
    /// <summary>この帯の探索で測った回数（記録から読み直した分も含む）。</summary>
    public int Evaluations { get; init; }
}

public sealed record CalibrationResult
{
    public required IReadOnlyDictionary<string, double> Initial { get; init; }
    public required IReadOnlyDictionary<string, double> Final { get; init; }
    public required IReadOnlyList<BandOutcome> Bands { get; init; }
    public required bool TimedOut { get; init; }
    /// <summary>新しくシムを回した回数。</summary>
    public required int NewTrials { get; init; }
    /// <summary>前の実行の記録（--resume）から読み直した回数（同じ組を何度引いても1回ずつ数える）。</summary>
    public required int ReplayedTrials { get; init; }
    public required int Sweeps { get; init; }

    /// <summary>届かない帯がある＝人に戻す（needs-human）。</summary>
    public bool HasUnreachable => Bands.Any(b => b.Status == BandStatus.Unreachable);
    /// <summary>すべての帯が、最後の値で帯の中にあると測れた。</summary>
    public bool AllInBand => Bands.All(b => b.MetricAfter is { } m && b.Band.InBand(m));
}

/// <summary>
/// 試した値と結果の記録（issue #2069 の --resume）。同じ測り方・同じ係数の組なら同じ結果になる（同じシード）ので、
/// 記録にある組はシムを回さずに返す＝探索を最初からなぞり直すと、記録の終わりまで一瞬で進み、その先から続く。
/// 探索は決定的なので、途中で切って続けても、通しで回した場合と同じ結果になる。
/// </summary>
public sealed class TrialLog
{
    public sealed record Trial(string Measure, IReadOnlyDictionary<string, double> Knobs, IReadOnlyDictionary<string, double> Metrics);

    private readonly List<Trial> _trials = new();
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    public IReadOnlyList<Trial> Trials => _trials;

    public static string Key(string measure, IReadOnlyDictionary<string, double> knobs)
        => measure + "|" + string.Join(";", knobs.OrderBy(k => k.Key, StringComparer.Ordinal)
            .Select(k => k.Key + "=" + k.Value.ToString("R", CultureInfo.InvariantCulture)));

    public bool TryGet(string measure, IReadOnlyDictionary<string, double> knobs, out Trial trial)
        => TryGet(measure, knobs, out trial, out _);

    /// <param name="index">記録の中の位置（0始まり）。実行の前から記録にあった試行かどうかの判定に使う。</param>
    public bool TryGet(string measure, IReadOnlyDictionary<string, double> knobs, out Trial trial, out int index)
    {
        if (_index.TryGetValue(Key(measure, knobs), out index))
        {
            trial = _trials[index];
            return true;
        }
        trial = null!;
        return false;
    }

    public void Add(Trial trial)
    {
        var key = Key(trial.Measure, trial.Knobs);
        if (_index.ContainsKey(key)) return;
        _index[key] = _trials.Count;
        _trials.Add(trial);
    }
}

/// <summary>
/// 帯と係数の対応表に従って、帯の中心に入るまで係数を探す（issue #2069）。シムから切り離した純粋な探索。
///
/// <para>係数1つは割線法（はさみ撃ちの Illinois 変形）。まず今の値を測り、ずれの向きから動かす側の範囲の端を測る。
/// 端でも同じ側にずれたままなら「この係数では届かない」として探すのをやめ、係数は元に戻す（ほかの係数へ広げない）。
/// 端で符号が変われば、両端ではさんだまま割線で詰める。複数の帯は表の順に1つずつ回し（座標ごとの反復）、
/// 動いた帯が無くなるまで、または <see cref="CalibrationOptions.MaxSweeps"/> 周まで繰り返す。</para>
/// </summary>
public sealed class AutoCalibrator
{
    /// <summary>測り方と係数の組を受け、その測り方で取れる指標をまとめて返す。</summary>
    public delegate IReadOnlyDictionary<string, double> Evaluator(string measure, IReadOnlyDictionary<string, double> knobs);

    private sealed class TimeUp : Exception { }

    private readonly IReadOnlyList<CalibrationBand> _bands;
    private readonly IReadOnlyDictionary<string, double> _initial;
    private readonly Evaluator _evaluate;
    private readonly TrialLog _log;
    private readonly Func<double> _elapsedSec;
    private readonly CalibrationOptions _options;
    private readonly Action<TrialLog.Trial>? _onNewTrial;
    private int _newTrials;
    private int _replayed;
    private readonly int _preloaded;

    /// <param name="initial">各係数の今の値（パス→値）。表にある係数はすべて含むこと。</param>
    /// <param name="elapsedSec">この実行の経過秒（持ち時間の判定に使う。テストでは仮の時計を渡す）。</param>
    /// <param name="onNewTrial">新しくシムを回すたびに呼ぶ（記録ファイルへ書く＝途中で殺されても続きから探せる）。</param>
    public AutoCalibrator(IReadOnlyList<CalibrationBand> bands, IReadOnlyDictionary<string, double> initial,
        Evaluator evaluate, TrialLog log, Func<double> elapsedSec, CalibrationOptions options,
        Action<TrialLog.Trial>? onNewTrial = null)
    {
        var dup = bands.GroupBy(b => b.Knob.Path).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null)
            throw new ArgumentException($"係数 {dup.Key} が複数の帯に割り当てられている（1つの係数は1つの帯だけが動かす）");
        foreach (var b in bands)
        {
            if (!initial.ContainsKey(b.Knob.Path))
                throw new ArgumentException($"係数 {b.Knob.Path} の今の値が無い");
            if (b.Direction is not (1 or -1))
                throw new ArgumentException($"帯 {b.Id} の向きは +1/−1");
            if (!(b.Knob.Min < b.Knob.Max) || b.Knob.Step <= 0)
                throw new ArgumentException($"係数 {b.Knob.Path} の範囲・刻みが不正");
        }
        _bands = bands;
        _initial = initial;
        _evaluate = evaluate;
        _log = log;
        _elapsedSec = elapsedSec;
        _options = options;
        _onNewTrial = onNewTrial;
        _preloaded = log.Trials.Count;
    }

    private sealed class SearchTrack
    {
        public int Evaluations;
        public double BestX = double.NaN;
        public double BestAbs = double.PositiveInfinity;
        public bool Unreachable;
        public string? Note;
        public bool Touched;

        public void Consider(double x, double d)
        {
            Evaluations++;
            if (Math.Abs(d) < BestAbs) { BestAbs = Math.Abs(d); BestX = x; }
        }
    }

    public CalibrationResult Run()
    {
        var v = new Dictionary<string, double>(_initial, StringComparer.Ordinal);
        var tracks = _bands.ToDictionary(b => b.Id, _ => new SearchTrack());
        var before = new Dictionary<string, double?>();
        var timedOut = false;
        var sweeps = 0;

        try
        {
            foreach (var b in _bands) before[b.Id] = MetricAt(b, v);

            for (var sweep = 0; sweep < _options.MaxSweeps; sweep++)
            {
                sweeps = sweep + 1;
                var moved = false;
                foreach (var b in _bands)
                {
                    var t = tracks[b.Id];
                    if (t.Unreachable) continue;
                    var m = MetricAt(b, v);
                    var needs = !b.InBand(m) || (_options.Recenter && !b.Centered(m));
                    if (!needs) continue;
                    t.Touched = true;
                    var x0 = v[b.Knob.Path];
                    try
                    {
                        var x = Search1D(b, v, t);
                        if (x != x0) { v[b.Knob.Path] = x; moved = true; }
                    }
                    catch (TimeUp)
                    {
                        // 時間切れ: この帯で測った中で一番中心に近い値を残す（今の値より近いときだけ）
                        if (!double.IsNaN(t.BestX) && t.BestX != x0) v[b.Knob.Path] = t.BestX;
                        throw;
                    }
                }
                if (!moved) break;
            }
        }
        catch (TimeUp)
        {
            timedOut = true;
        }

        var outcomes = new List<BandOutcome>();
        foreach (var b in _bands)
        {
            var t = tracks[b.Id];
            double? after = null;
            if (!timedOut)
            {
                try { after = MetricAt(b, v); }
                catch (TimeUp) { timedOut = true; }
            }
            if (after is null && _log.TryGet(b.Measure, v, out var cached)) after = cached.Metrics[b.Metric];

            BandStatus status;
            // 一度「届かない」になっても、最後の値が帯の中ならそのままにしない（ほかの係数が動いて入ることがある）
            if (t.Unreachable && !(after is { } inBandAfter && b.InBand(inBandAfter))) status = BandStatus.Unreachable;
            else if (after is null) status = BandStatus.TimedOut;
            else if (b.Centered(after.Value) && t.Touched) status = BandStatus.Centered;
            else if (b.InBand(after.Value)) status = t.Touched ? BandStatus.InBand : BandStatus.AlreadyInBand;
            else status = timedOut ? BandStatus.TimedOut : BandStatus.NotConverged;

            before.TryGetValue(b.Id, out var mb);
            outcomes.Add(new BandOutcome
            {
                Band = b,
                KnobBefore = _initial[b.Knob.Path],
                KnobAfter = v[b.Knob.Path],
                MetricBefore = mb,
                MetricAfter = after,
                Status = status,
                Note = t.Note,
                Evaluations = t.Evaluations,
            });
        }

        return new CalibrationResult
        {
            Initial = _initial,
            Final = v,
            Bands = outcomes,
            TimedOut = timedOut,
            NewTrials = _newTrials,
            ReplayedTrials = _replayed,
            Sweeps = sweeps,
        };
    }

    private double MetricAt(CalibrationBand b, IReadOnlyDictionary<string, double> knobs)
    {
        var metrics = Measure(b.Measure, knobs);
        if (!metrics.TryGetValue(b.Metric, out var m))
            throw new InvalidOperationException($"測り方 {b.Measure} が指標 {b.Metric} を返さない");
        return m;
    }

    private IReadOnlyDictionary<string, double> Measure(string measure, IReadOnlyDictionary<string, double> knobs)
    {
        if (_log.TryGet(measure, knobs, out var hit, out var index))
        {
            if (index < _preloaded) _replayed++;   // 前の実行の記録から読み直した（同じ実行の中の再利用は数えない）
            return hit.Metrics;
        }
        if (_options.BudgetSec is { } budget && _elapsedSec() >= budget) throw new TimeUp();
        var snapshot = new Dictionary<string, double>(knobs, StringComparer.Ordinal);
        var metrics = _evaluate(measure, snapshot);
        var trial = new TrialLog.Trial(measure, snapshot, new Dictionary<string, double>(metrics, StringComparer.Ordinal));
        _log.Add(trial);
        _newTrials++;
        _onNewTrial?.Invoke(trial);
        return trial.Metrics;
    }

    /// <summary>係数1つの探索。他の係数は <paramref name="v"/> のまま。返り値はこの係数の新しい値（届かないときは元の値）。</summary>
    private double Search1D(CalibrationBand b, Dictionary<string, double> v, SearchTrack t)
    {
        var k = b.Knob;
        var x0 = v[k.Path];
        var evals = 0;
        t.BestX = double.NaN;               // 最良はこの探索の中だけで取る（周が変われば他の係数も違う）
        t.BestAbs = double.PositiveInfinity;
        double F(double x)
        {
            var probe = new Dictionary<string, double>(v, StringComparer.Ordinal) { [k.Path] = x };
            var d = MetricAt(b, probe) - b.Center;
            t.Consider(x, d);
            evals++;
            return d;
        }
        bool Within(double d) => Math.Abs(d) <= b.Tolerance;
        var c = CultureInfo.InvariantCulture;

        var d0 = F(x0);
        if (Within(d0)) return x0;

        // 帯の値を上げたい（d0<0）かつ係数を上げると上がる（+1）なら上の端へ
        var goUp = (d0 < 0) == (b.Direction > 0);
        var end = goUp ? k.Max : k.Min;
        if (x0 == end)
        {
            if (b.InBand(d0 + b.Center)) return x0;   // 端でも帯の中なら「届かない」ではない
            t.Unreachable = true;
            t.Note = string.Format(c, "係数がすでに範囲の端 {0}（中心まで {1:+0.####;-0.####}）", k.Format(end), -d0);
            return x0;
        }
        var dEnd = F(end);
        if (Within(dEnd)) return end;
        if (Math.Sign(dEnd) == Math.Sign(d0))
        {
            // 中心の許容には届かないが、測った中で中心に近い方が帯の中なら、それを残す（帯の外のときだけ届かない・issue #2996）
            var (bestX, bestD) = Math.Abs(dEnd) < Math.Abs(d0) ? (end, dEnd) : (x0, d0);
            if (b.InBand(bestD + b.Center)) return bestX;
            t.Unreachable = true;
            t.Note = string.Format(c, "範囲の端 {0} でも {1:0.####}（中心 {2:0.####}）", k.Format(end), dEnd + b.Center, b.Center)
                + (Math.Abs(dEnd) > Math.Abs(d0) ? "。端でかえって遠ざかった＝表の向き（direction）が逆の疑い" : "");
            return x0;
        }

        // はさみ撃ち（Illinois）: a と bb で符号が逆のまま詰める
        double a = x0, fa = d0, bb = end, fb = dEnd;
        var side = 0;
        while (evals < _options.MaxEvalsPerSearch)
        {
            if (Math.Abs(bb - a) <= k.Step * (1 + 1e-9)) break;   // 刻みより細かくは探せない
            var x = k.Round(bb - fb * (bb - a) / (fb - fa));
            if (x == a || x == bb) x = k.Round((a + bb) / 2);
            if (x == a || x == bb) break;
            var fx = F(x);
            if (Within(fx)) return x;
            if (Math.Sign(fx) == Math.Sign(fb))
            {
                bb = x; fb = fx;
                if (side == -1) fa /= 2;
                side = -1;
            }
            else
            {
                a = x; fa = fx;
                if (side == +1) fb /= 2;
                side = +1;
            }
        }
        return t.BestX;
    }
}
