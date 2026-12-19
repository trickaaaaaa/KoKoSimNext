using System.Collections.Generic;
using System.IO;

namespace KokoSim.Engine.Match.Pitching;

/// <summary>
/// 作成済みの表をまとめて書き出す・読み込む口（issue #2409）。スレッドの無いブラウザ版は表1枚に約1.6秒かかるので、
/// ビルドのときに作って同梱し、起動時に読む。
///
/// <para>表ごとに、作ったときの条件（<see cref="Aerodynamics"/>・<see cref="MoundGeometry"/>・回転軸）を一緒に書き、読むときは
/// その条件を鍵にして入れる＝<b>いまの係数と条件が違う表は引かれない</b>（足りない分は従来どおりその場で作る）。
/// 値は倍精度のまま入れるので、作った表と1ビットも変わらない。</para>
/// </summary>
public sealed partial class TrajectoryFeatureTable
{
    private const int PackMagic = 0x4B535454;   // "KSTT"
    private const int PackVersion = 1;

    /// <summary><see cref="Prewarm"/> と同じ範囲の表を作って書き出す。戻り値は書いた枚数。</summary>
    public static int WritePack(Stream stream, Aerodynamics aero, MoundGeometry mound, double minDensity, double maxDensity)
    {
        var keys = new List<(Aerodynamics Aero, double Tilt)>();
        foreach (var node in NodesCovering(aero, minDensity, maxDensity))
            for (var n = 0; n * TiltNodeStepDeg <= 180.0 + OnNodeEpsilon; n++) keys.Add((node, n * TiltNodeStepDeg));

        var w = new BinaryWriter(stream);
        w.Write(PackMagic);
        w.Write(PackVersion);
        w.Write(keys.Count);
        foreach (var (node, tilt) in keys)
        {
            WriteConditions(w, node, mound);
            w.Write(tilt);
            GetOrBuild(node, mound, tilt).WriteTo(w);
        }
        w.Flush();
        return keys.Count;
    }

    /// <summary>
    /// <see cref="WritePack"/> で書いた表を読み込んで使えるようにする。戻り値は読んだ枚数。作成済みの表は置き換えない。
    /// 中身が壊れている・版が違うときは <see cref="InvalidDataException"/>（または <see cref="EndOfStreamException"/>）＝1枚も入れない。
    /// </summary>
    public static int LoadPack(Stream stream)
    {
        var tables = ReadPack(stream);
        foreach (var (aero, mound, tilt, table) in tables)
            Cache.TryAdd((aero, mound, tilt), new System.Lazy<TrajectoryFeatureTable>(table));
        return tables.Count;
    }

    internal static List<(Aerodynamics Aero, MoundGeometry Mound, double Tilt, TrajectoryFeatureTable Table)> ReadPack(Stream stream)
    {
        var r = new BinaryReader(stream);
        if (r.ReadInt32() != PackMagic) throw new InvalidDataException("弾道の表ではない");
        var version = r.ReadInt32();
        if (version != PackVersion) throw new InvalidDataException("弾道の表の版が違う: " + version);
        var count = r.ReadInt32();
        var tables = new List<(Aerodynamics, MoundGeometry, double, TrajectoryFeatureTable)>();
        for (var i = 0; i < count; i++)
        {
            var (aero, mound) = ReadConditions(r);
            var tilt = r.ReadDouble();
            tables.Add((aero, mound, tilt, ReadFrom(r)));
        }
        return tables;
    }

    // Aerodynamics / MoundGeometry に項目を足したら、ここにも足して PackVersion を上げる（テストが全項目の往復を見張る）。
    private static void WriteConditions(BinaryWriter w, Aerodynamics a, MoundGeometry m)
    {
        w.Write(a.BallMassKg);
        w.Write(a.BallRadiusM);
        w.Write(a.AirDensity);
        w.Write(a.Gravity);
        w.Write(a.DragCoefficient);
        w.Write(a.BattedBallDragScale);
        w.Write(a.LiftCoefficientPerSpinFactor);
        w.Write(a.MaxLiftCoefficient);
        w.Write(m.ReleaseToPlateDistanceM);
    }

    private static (Aerodynamics, MoundGeometry) ReadConditions(BinaryReader r)
    {
        // 初期化子は書いた順に評価される＝WriteConditions と同じ並び。
        var aero = new Aerodynamics
        {
            BallMassKg = r.ReadDouble(),
            BallRadiusM = r.ReadDouble(),
            AirDensity = r.ReadDouble(),
            Gravity = r.ReadDouble(),
            DragCoefficient = r.ReadDouble(),
            BattedBallDragScale = r.ReadDouble(),
            LiftCoefficientPerSpinFactor = r.ReadDouble(),
            MaxLiftCoefficient = r.ReadDouble(),
        };
        return (aero, new MoundGeometry { ReleaseToPlateDistanceM = r.ReadDouble() });
    }

    private void WriteTo(BinaryWriter w)
    {
        w.Write(_speeds.Length);
        foreach (var v in _speeds) w.Write(v);
        w.Write(_rpms.Length);
        foreach (var v in _rpms) w.Write(v);
        foreach (var grid in new[] { _verticalBreakM, _horizontalBreakM, _flightTimeSeconds })
            foreach (var v in grid) w.Write(v);
    }

    private static TrajectoryFeatureTable ReadFrom(BinaryReader r)
    {
        var speeds = ReadAxis(r);
        var rpms = ReadAxis(r);
        var vertical = ReadGrid(r, speeds.Length, rpms.Length);
        var horizontal = ReadGrid(r, speeds.Length, rpms.Length);
        var flight = ReadGrid(r, speeds.Length, rpms.Length);
        return new TrajectoryFeatureTable(speeds, rpms, vertical, horizontal, flight);
    }

    private static double[] ReadAxis(BinaryReader r)
    {
        var n = r.ReadInt32();
        if (n < 2 || n > 10_000) throw new InvalidDataException("弾道の表の目盛りの数が不正: " + n);
        var axis = new double[n];
        for (var i = 0; i < n; i++) axis[i] = r.ReadDouble();
        return axis;
    }

    private static double[,] ReadGrid(BinaryReader r, int rows, int cols)
    {
        var grid = new double[rows, cols];
        for (var i = 0; i < rows; i++)
            for (var j = 0; j < cols; j++) grid[i, j] = r.ReadDouble();
        return grid;
    }
}
