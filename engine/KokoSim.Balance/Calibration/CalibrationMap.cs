using System.Globalization;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace KokoSim.Balance.Calibration;

/// <summary>
/// 帯と係数の対応表（data/calibration-map.yaml・issue #2069）の読み込み。帯の min/max は data/balance-targets.yaml から引く
/// （表に帯の数値を写さない＝帯を動かしたら表も自動で追従する）。
/// </summary>
public static class CalibrationMap
{
    /// <summary>測り方ごとに返せる指標（<see cref="AutoCalibrateCommand"/> の評価器と一致させる）。</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> Metrics = new Dictionary<string, IReadOnlySet<string>>
    {
        ["atbat"] = new HashSet<string>
        {
            "batting_average", "strikeout_rate", "walk_rate", "home_run_rate",
            "slugging", "double_rate", "triple_rate", "doubles_per_homerun",
        },
        ["games"] = new HashSet<string> { "runs_per_team", "pitches_per_game", "innings_per_game" },
    };

    private sealed class MapDto
    {
        public int Version { get; set; }
        public double ToleranceOfHalfWidth { get; set; } = 0.25;
        public List<BandDto> Bands { get; set; } = new();
    }

    private sealed class BandDto
    {
        public string Target { get; set; } = "";
        public string Measure { get; set; } = "";
        public string Coefficient { get; set; } = "";
        public double? Min { get; set; }
        public double? Max { get; set; }
        public double? Step { get; set; }
        public string Direction { get; set; } = "";
        public string? Note { get; set; }
    }

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .Build();

    /// <summary>対応表を読み、帯の min/max を balance-targets.yaml から埋める。不正な行は理由付きで例外。</summary>
    public static IReadOnlyList<CalibrationBand> Parse(string mapYaml, string targetsYaml)
    {
        var dto = Deserializer.Deserialize<MapDto>(mapYaml) ?? throw new InvalidDataException("calibration-map.yaml が空");
        var targets = new YamlStream();
        using (var r = new StringReader(targetsYaml)) targets.Load(r);
        var root = (YamlMappingNode)targets.Documents[0].RootNode;

        var bands = new List<CalibrationBand>();
        foreach (var b in dto.Bands)
        {
            var where = $"calibration-map.yaml の {b.Target}";
            if (!Metrics.TryGetValue(b.Measure, out var supported))
                throw new InvalidDataException($"{where}: measure は atbat / games のどちらか（'{b.Measure}'）");
            var parts = b.Target.Split('.');
            if (parts.Length != 2) throw new InvalidDataException($"{where}: target は「節.指標」の形");
            var metric = parts[1];
            if (!supported.Contains(metric))
                throw new InvalidDataException($"{where}: 測り方 {b.Measure} は {metric} を測れない（測れるもの: {string.Join(", ", supported)}）");
            var (bandMin, bandMax) = ReadBand(root, parts[0], metric, where);
            if (b.Min is not { } kMin || b.Max is not { } kMax || b.Step is not { } step)
                throw new InvalidDataException($"{where}: min / max / step が要る");
            var dir = b.Direction switch
            {
                "up" => 1,
                "down" => -1,
                _ => throw new InvalidDataException($"{where}: direction は up / down（'{b.Direction}'）"),
            };
            if (string.IsNullOrWhiteSpace(b.Coefficient)) throw new InvalidDataException($"{where}: coefficient が要る");
            bands.Add(new CalibrationBand
            {
                Id = b.Target,
                Measure = b.Measure,
                Metric = metric,
                BandMin = bandMin,
                BandMax = bandMax,
                Knob = new CalibrationKnob(b.Coefficient, kMin, kMax, step),
                Direction = dir,
                ToleranceOfHalfWidth = dto.ToleranceOfHalfWidth,
            });
        }
        var dup = bands.GroupBy(x => x.Knob.Path).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new InvalidDataException($"係数 {dup.Key} が複数の帯に割り当てられている");
        return bands;
    }

    private static (double Min, double Max) ReadBand(YamlMappingNode root, string section, string metric, string where)
    {
        if (!root.Children.TryGetValue(new YamlScalarNode(section), out var sec) || sec is not YamlMappingNode secMap)
            throw new InvalidDataException($"{where}: balance-targets.yaml に節 {section} が無い");
        if (!secMap.Children.TryGetValue(new YamlScalarNode(metric), out var band) || band is not YamlMappingNode bandMap)
            throw new InvalidDataException($"{where}: balance-targets.yaml の {section} に {metric} が無い");
        double Get(string k) => bandMap.Children.TryGetValue(new YamlScalarNode(k), out var n) && n is YamlScalarNode s
            ? double.Parse(s.Value!, NumberStyles.Float, CultureInfo.InvariantCulture)
            : throw new InvalidDataException($"{where}: 帯に {k} が無い");
        return (Get("min"), Get("max"));
    }
}
