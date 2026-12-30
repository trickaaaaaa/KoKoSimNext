using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// 安打を外野手が弾いたとき、失策を付けるか（公認野球規則 9.12・issue #3527）。失策は、そのミスのせいで打者か走者が
/// 1つでも余分に進んだ（またはアウトを免れた）ときだけ。弾いてもだれも得をしていなければ、ただの安打。
/// </summary>
internal static class OutfieldFumbleRule
{
    /// <summary>
    /// 弾いたプレーの結果と、弾かなかった場合に同じ乱数で解き直した結果を比べる。1人でも、弾いたほうが先の塁にいれば真。
    /// </summary>
    public static bool CostABase(
        IReadOnlyList<Player?> players,
        BaseState fumbled, IReadOnlyList<RunnerMove> fumbledMoves,
        BaseState clean, IReadOnlyList<RunnerMove> cleanMoves)
    {
        foreach (var player in players)
            if (player is not null && Reached(player, fumbled, fumbledMoves) > Reached(player, clean, cleanMoves))
                return true;
        return false;
    }

    /// <summary>どこまで進んだか。0＝アウト・1〜3＝塁・4＝生還。</summary>
    private static int Reached(Player player, BaseState bases, IReadOnlyList<RunnerMove> moves)
    {
        foreach (var m in moves)
            if (m.ToBase >= 4 && !m.Out && ReferenceEquals(m.Runner, player))
                return 4;
        return ReferenceEquals(bases.Third, player) ? 3 : ReferenceEquals(bases.Second, player) ? 2 : ReferenceEquals(bases.First, player) ? 1 : 0;
    }

    /// <summary>弾かなかった場合の打席結果。</summary>
    public static PlateAppearanceResult CleanResult(BattedBallResult result) => result switch
    {
        BattedBallResult.Triple => PlateAppearanceResult.Triple,
        BattedBallResult.Double => PlateAppearanceResult.Double,
        _ => PlateAppearanceResult.Single,
    };

    /// <summary>
    /// 失策にしないファンブル＝失策の印を外す。絵は走塁を解く前に組んであるので、そこに載った「エラー」（「！」も同じ印）も外す。
    /// 弾いた時刻（<see cref="FieldingPlay.OutfieldFumbleAtSeconds"/>）は残すので、弾いて拾い直す絵は出る。
    /// </summary>
    public static AtBatResult WithoutError(AtBatResult result) => result with
    {
        Play = result.Play! with { ErrorKind = null, ErrorFielderRole = null, ErrorAtSeconds = null },
        Timeline = result.Timeline is { } t
            ? t with { Judgements = t.Judgements.Where(j => j.Kind != JudgementKind.Error).ToList() }
            : null,
    };
}
