using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;

namespace KokoSim.Balance;

public static partial class AtBatSimulation
{
    /// <summary>
    /// issue #2249 の測定の前提の確認: 試合の記録には <see cref="FieldingPlay.ThroughInfield"/> が無いので、
    /// <c>grounder-gap-games</c> は「記録の処理野手（失策なら失策の野手）が外野手」を「抜けた」とみなす。
    /// 打席の経路（<see cref="RunGrounderGapProfile"/> と同じ打席）で、ゴロ系の2つの定義が食い違う件数を数える。
    /// 返り値: (ゴロ系, 両方真, フラグだけ真, 処理野手だけ外野)。
    /// </summary>
    public static (long Grounders, long Both, long FlagOnly, long RoleOnly) CheckThroughDefinition(int atBats, ulong seed, string? coefficientsPath = null)
    {
        var ctx = BuildContext(coefficientsPath);
        var root = new Xoshiro256Random(seed);
        long n = 0, both = 0, flagOnly = 0, roleOnly = 0;
        for (var i = 0; i < atBats; i++)
        {
            var rng = root.Fork((ulong)i);
            var batter = SampleBatter(rng);
            var pitcher = SamplePitcher(rng);
            var detailed = AtBatResolver.ResolveDetailed(batter, pitcher, ctx, rng);
            if (detailed.Play is not { Class: BattedBallClass.Grounder or BattedBallClass.Bouncer } play) continue;
            n++;
            var role = play.ErrorFielderRole ?? play.FielderRole;
            var byRole = role is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField;
            if (play.ThroughInfield && byRole) both++;
            else if (play.ThroughInfield) flagOnly++;
            else if (byRole) roleOnly++;
        }
        return (n, both, flagOnly, roleOnly);
    }
}
