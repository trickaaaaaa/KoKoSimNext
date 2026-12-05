using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Tests.Monkey;

/// <summary>
/// 背番号と名前が1人ずつ違うチーム（控え12人・投手2人）。<see cref="Player"/> は値等価の record で、試合の集計は選手の値で引くので、
/// 全員が同じ名前・同じ能力・背番号0だと別人が同一人物に潰れてボックススコアが狂う（DeterminismCards のチームはその形）。
/// 実ゲームの校内は背番号が一意なので衝突しない＝モンキーのチームも同じ前提で作る。
/// </summary>
internal static class MonkeyTestTeams
{
    private static readonly FieldPosition[] Fielders =
    {
        FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
        FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
    };

    private static Player Make(FieldPosition pos, string name, int number, int level) => new()
    {
        Name = name, UniformNumber = number, Position = pos,
        Contact = level, Power = level, Discipline = level, Speed = level - number % 5, ArmStrength = level,
        Fielding = level, Catching = level,
        Pitching = pos == FieldPosition.Pitcher ? PitcherAttributes.LeagueAverage : new PitcherAttributes(),
    };

    public static Team Make(string name, int level = 40, int reserves = 12)
    {
        var order = new List<Player>();
        for (var i = 0; i < 8; i++) order.Add(Make(Fielders[i], $"{name}{i + 1:D2}", i + 1, level + i % 3));
        order.Add(Make(FieldPosition.Pitcher, $"{name}09", 9, level));
        var bench = new List<Player>();
        for (var i = 0; i < reserves; i++)
            bench.Add(Make(i < 2 ? FieldPosition.Pitcher : Fielders[(i - 2) % 8], $"{name}{20 + i}", 20 + i, level + i % 4));
        return new Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8,
            Reserves = TeamReserves.Merge(bench.Where(p => p.Position == FieldPosition.Pitcher).ToList(),
                bench.Where(p => p.Position != FieldPosition.Pitcher).ToList()),
        };
    }
}
