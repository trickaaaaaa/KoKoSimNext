using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Timeline.Playback;

/// <summary>
/// プレイヤーの人選を待っている強制交代1件（設計書09 §6・issue #3305）。<see cref="MatchProgression.PendingForcedSub"/> が返す観測データ。
/// </summary>
/// <param name="TeamIsAway">その選手のチームが先攻(away)か。</param>
/// <param name="Player">続けられない選手（いまの実体）。</param>
/// <param name="Reason">理由（怪我／足つり）。案内文を分けるのに使う。</param>
/// <param name="Role">いまの役割（打者走者・走者・守備・DH・投手）。</param>
/// <param name="LineupSlot">打順の枠（0始まり。DH制の投手は打順の外＝−1）。</param>
/// <param name="BaseIndex">いる塁（0=一塁・1=二塁・2=三塁。塁にいなければ −1）。</param>
/// <param name="Position">守備位置（代わりの選手が引き継ぐ）。</param>
/// <param name="Injury">怪我の中身（足つりは null）。</param>
/// <param name="Candidates">選べる控え（<see cref="MatchProgression.ResolveForcedSub"/> にはこの中から渡す。必ず1人以上）。</param>
public sealed record ForcedSubRequest(
    bool TeamIsAway, Player Player, MatchAilmentKind Reason, ForcedSubRole Role, int LineupSlot, int BaseIndex,
    FieldPosition Position, InjuryDraw? Injury, IReadOnlyList<Player> Candidates);

public sealed partial class MatchProgression
{
    /// <summary>
    /// 怪我・足つりが試合へどう効いたか（起きた順・両校・issue #3305）。画面は、前に読んだ件数からの増分を知らせる
    /// （<see cref="MatchAilmentEvent.PlateAppearance"/>＝どの打席の後か）。交代の下書きを取り消すと再生し直すので、
    /// 件数が減ることがある。観測専用。
    /// </summary>
    public IReadOnlyList<MatchAilmentEvent> Ailments => _p.Ailments;

    /// <summary>
    /// 怪我・足つりで続けられない自校の選手がいて、プレイヤーが代わりを選ぶまで <see cref="Advance"/>／<see cref="AdvancePitch"/>／
    /// <see cref="AdvanceUntilInningEnd"/> が進めない状態か（いなければ null）。<see cref="GameContext.PlayerControlsPitcherChanges"/> が
    /// 真で、采配AIの付いていないチームだけ。球数制限（<see cref="PendingForcedPitcherChange"/>）と同じく副作用のない述語＝
    /// 代走・守備の交代・継投のどの操作で退かせても、次に読んだ時点で自然に消える（専用のリセットは持たない）。
    /// 控えが尽きたら待たない（次の打席の前に、痛みを押して残る扱いになる）。
    /// 何人もいるときは1人ずつ返す。投手兼DHは、投手と DH の2回に分けて返す。
    /// </summary>
    public ForcedSubRequest? PendingForcedSub
    {
        get
        {
            if (!_ctx.PlayerControlsPitcherChanges || IsFinished) return null;
            return RequestOf(teamIsAway: true) ?? RequestOf(teamIsAway: false);
        }
    }

    private ForcedSubRequest? RequestOf(bool teamIsAway)
    {
        var team = _p.OffenseOf(teamIsAway);
        if (team.Tactics is not null || team.Reserves.Count == 0 || team.NextToLeave() is not { } player) return null;
        if (GameEngine.IsGameOverAfterPlate(_p)) return null;   // 決着した試合の選手は代えさせない（issue #2518 と同じ）
        var role = GameEngine.RoleOf(_p, team, teamIsAway, player);
        var ailment = team.AilmentOf(player);
        return new ForcedSubRequest(teamIsAway, player, ailment.Reason, role, team.SlotOf(player),
            GameEngine.BaseIndexOf(_p, team, teamIsAway, player), player.Position, ailment.Draw,
            GameEngine.ForcedSubCandidates(team, player, role, playerPicks: true));
    }

    /// <summary>どちらかの強制交代（球数制限／怪我・足つり）を待っているか。</summary>
    private bool AwaitingForcedChange => PendingForcedPitcherChange || PendingForcedSub is not null;

    /// <summary>
    /// 待っている強制交代（<see cref="PendingForcedSub"/>）に、控え <paramref name="sub"/> を出す。役割に合わせて代走・守備の交代・
    /// 継投として入る（画面側で役割ごとに操作を分けなくてよい）。決定列へ積む＝中断保存・再生で同じ交代になる。
    /// 待っていない・候補にいない選手なら何もせず false。
    /// </summary>
    public bool ResolveForcedSub(Player sub)
    {
        if (PendingForcedSub is not { } req) return false;
        var reserves = _p.OffenseOf(req.TeamIsAway).Reserves;
        var index = -1;
        for (var i = 0; i < reserves.Count; i++) if (reserves[i].Equals(sub)) { index = i; break; }
        if (index < 0 || !SubstitutionCommands.ReplaceForced(_p, req.TeamIsAway, index)) return false;
        RecordSubstitution(new GameDecision(_confirmed, GameDecisionKind.ForcedSub, req.TeamIsAway, index, PitchIndex: PendingPitchIndex));
        return true;
    }
}
