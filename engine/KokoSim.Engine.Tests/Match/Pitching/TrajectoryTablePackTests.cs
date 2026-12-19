using System.IO;
using System.Linq;
using KokoSim.Engine.Match.Pitching;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>表の同梱（書き出し・読み込み, issue #2409）。読んだ表が作った表と同じで、条件が違えば引かれないことを固定する。</summary>
public sealed class TrajectoryTablePackTests
{
    private static readonly MoundGeometry Mound = new();

    private static byte[] Pack(Aerodynamics aero, MoundGeometry mound, double density)
    {
        using var ms = new MemoryStream();
        Assert.Equal(7, TrajectoryFeatureTable.WritePack(ms, aero, mound, density, density));
        return ms.ToArray();
    }

    [Fact]
    public void ReadPack_ReturnsBitIdenticalTables()
    {
        var aero = new Aerodynamics();
        var tables = TrajectoryFeatureTable.ReadPack(
            new MemoryStream(Pack(aero, Mound, TrajectoryFeatureTable.DensityAnchor)));
        Assert.Equal(new[] { 0.0, 30, 60, 90, 120, 150, 180 }, tables.Select(t => t.Tilt));
        foreach (var (a, m, tilt, table) in tables)
        {
            Assert.Equal(aero, a);
            Assert.Equal(Mound, m);
            var built = TrajectoryFeatureTable.Build(a, m, rpmMin: 0.0, rpmMax: TrajectoryFeatureTable.CachedRpmMax,
                rpmStep: TrajectoryFeatureTable.CachedRpmStep, tiltDeg: tilt);
            for (var speed = 69.0; speed <= 177.0; speed += 3.7)
                for (var rpm = 0.0; rpm <= 4600.0; rpm += 210.0)
                    Assert.Equal(built.Lookup(speed, rpm), table.Lookup(speed, rpm));
        }
    }

    // 条件は全項目を往復させる。Aerodynamics / MoundGeometry に項目を足して書き忘れると、ここが赤になる。
    [Fact]
    public void Conditions_RoundTripEveryProperty()
    {
        var aero = new Aerodynamics();
        var mound = new MoundGeometry();
        foreach (var o in new object[] { aero, mound })
            foreach (var p in o.GetType().GetProperties().Where(p => p.SetMethod is not null))
                p.SetValue(o, (double)p.GetValue(o)! * 1.01);
        var density = aero.AirDensity;   // 節点から外れた密度＝両隣の2節点ぶん
        using var ms = new MemoryStream();
        Assert.Equal(14, TrajectoryFeatureTable.WritePack(ms, aero, mound, density, density));
        ms.Position = 0;
        foreach (var t in TrajectoryFeatureTable.ReadPack(ms))
        {
            Assert.Equal(aero with { AirDensity = t.Aero.AirDensity }, t.Aero);
            Assert.Equal(mound, t.Mound);
        }
    }

    [Fact]
    public void LoadPack_FillsOnlyTheMatchingConditions()
    {
        // 作成済みの表と混ざらないよう、ほかのテストが使わない条件のパックを作る（中の密度の値だけ書き換えて別の鍵にする）。
        var aero = new Aerodynamics { Gravity = 9.8123 };
        var bytes = Pack(aero, Mound, TrajectoryFeatureTable.DensityAnchor);
        var from = System.BitConverter.GetBytes(9.8123);
        var to = System.BitConverter.GetBytes(9.8124);
        for (var i = 0; i + 8 <= bytes.Length; i++)
            if (bytes.AsSpan(i, 8).SequenceEqual(from)) to.CopyTo(bytes, i);

        var loaded = aero with { Gravity = 9.8124 };
        Assert.Equal(7, TrajectoryFeatureTable.PrewarmStepsForMatch(loaded, Mound, skipBuilt: true).Count);
        Assert.Equal(7, TrajectoryFeatureTable.LoadPack(new MemoryStream(bytes)));
        Assert.Empty(TrajectoryFeatureTable.PrewarmStepsForMatch(loaded, Mound, skipBuilt: true));
        // 係数が違えば引かれない＝その場で作る手順が残る。
        Assert.Equal(7, TrajectoryFeatureTable.PrewarmStepsForMatch(aero with { Gravity = 9.8125 }, Mound, skipBuilt: true).Count);
    }

    [Fact]
    public void LoadPack_RejectsBrokenData()
    {
        Assert.Throws<InvalidDataException>(() => TrajectoryFeatureTable.LoadPack(new MemoryStream(new byte[64])));
        var bytes = Pack(new Aerodynamics(), Mound, TrajectoryFeatureTable.DensityAnchor);
        Assert.Throws<EndOfStreamException>(
            () => TrajectoryFeatureTable.LoadPack(new MemoryStream(bytes, 0, bytes.Length / 2)));
    }
}
