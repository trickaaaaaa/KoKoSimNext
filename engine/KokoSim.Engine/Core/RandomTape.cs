using System.Collections.Generic;

namespace KokoSim.Engine.Core;

/// <summary>
/// 引いた乱数を控えながら素通しする乱数源。「もし〜だったら」を同じ乱数で解き直して比べるときに使う（issue #3527）。
/// 元の乱数源の進み方は、直接引いたときと1つも変わらない（不変条件#2）。
/// </summary>
internal sealed class RandomTape : IRandomSource
{
    private readonly IRandomSource _source;
    private readonly Queue<double> _doubles = new();
    private readonly Queue<ulong> _bits = new();
    private readonly Queue<int> _ints = new();
    private readonly Queue<double> _gaussians = new();

    public RandomTape(IRandomSource source) => _source = source;

    public ulong NextUInt64() => Keep(_bits, _source.NextUInt64());
    public double NextDouble() => Keep(_doubles, _source.NextDouble());
    public int NextInt(int minInclusive, int maxExclusive) => Keep(_ints, _source.NextInt(minInclusive, maxExclusive));

    /// <summary>平均・標準偏差を掛ける前の値を控える（解き直しで別の標準偏差を渡されても、同じ運になる）。</summary>
    public double NextGaussian(double mean = 0.0, double stdDev = 1.0)
    {
        var value = _source.NextGaussian(mean, stdDev);
        _gaussians.Enqueue(stdDev != 0.0 ? (value - mean) / stdDev : 0.0);
        return value;
    }

    public IRandomSource Fork(ulong streamId) => _source.Fork(streamId);

    /// <summary>控えた値を頭から返す乱数源。控えより多く引かれたら、元の乱数源から分けた別の列で続ける（元は進めない）。</summary>
    public IRandomSource Replay(ulong streamId) => new Player(this, _source.Fork(streamId));

    private static T Keep<T>(Queue<T> tape, T value)
    {
        tape.Enqueue(value);
        return value;
    }

    private sealed class Player : IRandomSource
    {
        private readonly RandomTape _tape;
        private readonly IRandomSource _rest;
        private readonly Queue<double> _doubles, _gaussians;
        private readonly Queue<ulong> _bits;
        private readonly Queue<int> _ints;

        public Player(RandomTape tape, IRandomSource rest)
        {
            _tape = tape;
            _rest = rest;
            _doubles = new Queue<double>(tape._doubles);
            _gaussians = new Queue<double>(tape._gaussians);
            _bits = new Queue<ulong>(tape._bits);
            _ints = new Queue<int>(tape._ints);
        }

        public ulong NextUInt64() => _bits.Count > 0 ? _bits.Dequeue() : _rest.NextUInt64();
        public double NextDouble() => _doubles.Count > 0 ? _doubles.Dequeue() : _rest.NextDouble();

        public int NextInt(int minInclusive, int maxExclusive)
            => _ints.Count > 0 && _ints.Dequeue() is var v && v >= minInclusive && v < maxExclusive ? v : _rest.NextInt(minInclusive, maxExclusive);

        public double NextGaussian(double mean = 0.0, double stdDev = 1.0)
            => _gaussians.Count > 0 ? mean + stdDev * _gaussians.Dequeue() : _rest.NextGaussian(mean, stdDev);

        public IRandomSource Fork(ulong streamId) => _tape.Fork(streamId);
    }
}
