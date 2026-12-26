using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Stats;
using R = KokoSim.Engine.Match.AtBat.PlateAppearanceResult;
using static KokoSim.Engine.Tests.Analytics.MetricTestData;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>
/// 10年分の記録を手で組む（issue #2537）。毎年10人入学し3年在籍＝常に30人。1年に50試合。
/// 各試合は在籍者全員の打席と登板を持つ（実ゲームの RecordAnalytics と同じく、学年表は在籍者を全部載せる）。
/// </summary>
internal static class TenYearLedger
{
    public const int Years = 10, GamesPerYear = 50, ClassSize = 10;

    public static int IdOf(int entryYear, int n) => entryYear * 100 + n;

    public static IEnumerable<int> Enrolled(int year)
        => Enumerable.Range(year - 2, 3).Where(e => e >= 1).SelectMany(e => Enumerable.Range(0, ClassSize).Select(n => IdOf(e, n)));

    /// <param name="legacy">true＝学年表を空にする（旧セーブ。絞り込みなし＝直す前と同じ全試合の走査になる）</param>
    public static AnalyticsEventStore Build(bool legacy)
    {
        var s = new AnalyticsEventStore();
        for (var year = 1; year <= Years; year++)
            for (var g = 1; g <= GamesPerYear; g++)
            {
                var grades = Enumerable.Range(year - 2, 3).Where(e => e >= 1)
                    .SelectMany(e => Enumerable.Range(0, ClassSize).Select(n => (Id: IdOf(e, n), Grade: year - e + 1)))
                    .ToDictionary(x => x.Id, x => x.Grade);
                var header = Header(seq: g, week: 10 + g % 30, year: year) with { OwnGrades = legacy ? new Dictionary<int, int>() : grades };
                var pas = new List<PlateAppearanceEvent>();
                foreach (var id in grades.Keys)
                {
                    var r = ((id + g + year) % 5) switch { 0 => R.Single, 1 => R.Strikeout, 2 => R.Walk, 3 => R.InPlayOut, _ => R.HomeRun };
                    // 打席の選手IDと、中の1球ごとの選手IDを揃える（球から数える指標が部員の分母を持つように・issue #3068）
                    var bat = WithIds(Pa(r, P(PitchKind.InPlay, true)), id, 50);
                    var pit = WithIds(Pa(r, P(PitchKind.Ball, false), P(PitchKind.InPlay, true)) with { IsTop = false }, 9, id);
                    pas.Add(id % 3 == 0 ? bat.Left() : bat);
                    if (id % 4 == 0) pas.Add(pit);
                }
                s.Add(Game(header, pas.ToArray()));
            }
        return s;
    }

    private static PlateAppearanceEvent WithIds(PlateAppearanceEvent pa, int batterId, int pitcherId) => pa with
    {
        BatterId = batterId, PitcherId = pitcherId,
        Pitches = pa.Pitches.Select(p => p with { BatterId = batterId, PitcherId = pitcherId }).ToArray(),
    };

    public static PlayerKey Key(int id) => new(MatchRecordBook.ManagerKey, id);
}
