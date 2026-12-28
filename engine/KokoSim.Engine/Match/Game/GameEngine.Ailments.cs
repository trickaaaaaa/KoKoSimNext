using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

// 試合中の怪我・足つりをその試合へ効かせる（設計書03 §3.5・設計書09 §6・issue #3305）。
// 打席が確定した所（継投の判断の直前）でまとめて反映する。抽選も人選も専用の Fork ストリームで引く
// ＝怪我も足つりも起きない試合は、この仕組みが無い場合と1ビットも変わらない（不変条件#2）。
public static partial class GameEngine
{
    private const ulong ForcedSubSalt = 0x3305_5AFE_0000_0000UL;

    private static ulong ForcedSubStreamId(int inning, bool isTop, int paIndex, bool isAway, int n)
        => ForcedSubSalt ^ ((ulong)(uint)inning << 24) ^ ((isTop ? 1UL : 0UL) << 23) ^ ((isAway ? 1UL : 0UL) << 22)
           ^ ((ulong)(uint)paIndex << 4) ^ (ulong)(uint)n;

    /// <summary>プレイヤーが交代を選ぶチームか（強制交代でも engine は選ばず、<c>MatchProgression</c> が人選を待つ）。</summary>
    internal static bool PlayerPicksForcedSub(GameContext ctx, TeamState team)
        => ctx.PlayerControlsPitcherChanges && team.Tactics is null;

    /// <summary>
    /// この打席（と、打席を確定せずに終わった半回）で起きた怪我を選手へ反映し、足つりを抽選する。
    /// 試合が決着していれば何もしない（終わった試合で交代させない）。
    /// </summary>
    /// <param name="batter">いま確定した打席の打者。半回の頭で前の半回の分だけを片づけるときは null（足つりは引かない）。</param>
    private static void SettleAilments(
        GameProgress p, TeamState offense, TeamState defense, GameContext ctx, IRandomSource rng,
        int inning, bool isTop, int outs, BaseState bases,
        Player? batter = null, Player? pitcher = null, AtBat.AtBatResult? result = null,
        Debugging.ForcedOutcome force = Debugging.ForcedOutcome.None)
    {
        // 局面（塁・アウト・表裏）を先に合わせる＝直後の Pa() が書くのと同じ値。決着の判定と、塁上の走者の代走が読む。
        p.CurrentBases = bases;
        p.CurrentOuts = outs;
        p.CurrentIsTop = isTop;
        if (IsGameOverAfterPlate(p)) { p.UnsettledInjuries.Clear(); return; }

        foreach (var (victim, index) in p.UnsettledInjuries)
        {
            var e = p.Injuries[index];
            var team = p.OffenseOf(e.IsAway);
            // 打席の途中で代わっていた／同じ打席の前の怪我で、もう続けられないと決まっている
            if (!team.IsPlayingNow(victim) || team.MustLeave(victim)) continue;
            var wasBatter = batter is not null && ReferenceEquals(team, offense) && team.IsSamePerson(victim, batter);
            if (e.Severity >= InjurySeverity.Moderate)
            {
                team.MarkMustLeave(victim, MatchAilmentKind.Injury, e.Draw, index, wasBatter);
                ForceOut(p, team, e.IsAway, victim, ctx, rng, inning, isTop);
            }
            else
            {
                SwapOnBase(p, team, victim, team.Hobble(victim, ctx.MatchInjury.MinorPerformanceFactor));
                p.Ailments.Add(AilmentEventOf(p, team, e.IsAway, victim, MatchAilmentKind.Injury, e.Draw, MatchAilmentOutcome.PlaysOn));
            }
        }
        p.UnsettledInjuries.Clear();

        if (batter is null || pitcher is null || result is null) return;
        if (Debugging.ForcedOutcomes.CrampCountOf(force) is > 0 and var nth)
        {
            while (offense.CrampCountOf(batter) < nth - 1) offense.AddCramp(batter, ctx.Cramp.PerformanceFactor);
            Cramp(p, offense, isTop, batter, wasBatter: true, ctx, rng, inning, isTop);
            return;
        }
        RollCramps(p, offense, defense, ctx, rng, inning, isTop, batter, pitcher, result);
    }

    /// <summary>足つりの抽選（投手・打って走った打者・打球を処理した野手）。暑い試合の後半だけ。</summary>
    private static void RollCramps(
        GameProgress p, TeamState offense, TeamState defense, GameContext ctx, IRandomSource rng,
        int inning, bool isTop, Player batter, Player pitcher, AtBat.AtBatResult result)
    {
        var c = ctx.Cramp;
        if (ctx.ResolvedWeather is not { } weather) return;   // 天候なし・屋内の試合では起きない
        var heat = MatchCrampModel.Heat(weather.TemperatureC, c) * MatchCrampModel.Late(inning, c);
        if (heat <= 0.0) return;

        // 投手: 投げた疲れ ÷ スタミナの目安。
        if (defense.IsPlayingNow(pitcher))
        {
            var load = Math.Min(c.MaxPitchLoad, defense.FatiguePitches / Math.Max(1.0, defense.EffectiveBaseStamina(pitcher)));
            Roll(defense, !isTop, pitcher, c.PitcherProb * load, who: 0);
        }
        // 打者: 打って走ったときだけ（三振・四死球は走らない）。
        if (result.Result is not (AtBat.PlateAppearanceResult.Strikeout or AtBat.PlateAppearanceResult.Walk or AtBat.PlateAppearanceResult.HitByPitch))
            Roll(offense, isTop, batter, c.BatterProb * offense.InningsPlayed(batter, inning) / 9.0, who: 1);
        // 野手: 打球を処理した選手（投手は上で引いている）。
        if (result.Play?.FielderRole is { } role && role != FieldPosition.Pitcher && defense.PlayerAtPosition(role) is { } fielder
            && !defense.IsSamePerson(fielder, pitcher))
            Roll(defense, !isTop, fielder, c.FielderProb * defense.InningsPlayed(fielder, inning) / 9.0, who: 2);

        void Roll(TeamState team, bool isAway, Player who_, double prob, int who)
        {
            if (!team.IsPlayingNow(who_) || team.MustLeave(who_)) return;
            var x = prob * heat * MatchCrampModel.Proneness(who_, c, ctx.MatchInjury.ResistanceSlope, ctx.Skills);
            if (!MatchCrampModel.Roll(x, rng, MatchCrampModel.StreamId(inning, isTop, p.Log.Count, who))) return;
            Cramp(p, team, isAway, who_, wasBatter: who == 1, ctx, rng, inning, isTop);
        }
    }

    /// <summary>足が1回つる: 能力を落とし、この試合での回数で「残る／続けられない」を分ける。</summary>
    private static void Cramp(
        GameProgress p, TeamState team, bool isAway, Player player, bool wasBatter, GameContext ctx, IRandomSource rng, int inning, bool isTop)
    {
        var (made, count) = team.AddCramp(player, ctx.Cramp.PerformanceFactor);
        SwapOnBase(p, team, player, made);
        if (count < ctx.Cramp.ForcedOutCount)
        {
            p.Ailments.Add(AilmentEventOf(p, team, isAway, made, MatchAilmentKind.Cramp, null, MatchAilmentOutcome.PlaysOn));
            return;
        }
        team.MarkMustLeave(made, MatchAilmentKind.Cramp, null, injuryIndex: -1, wasBatter: wasBatter);
        ForceOut(p, team, isAway, made, ctx, rng, inning, isTop);
    }

    /// <summary>続けられない選手を片づける: 控えがいなければ残る／プレイヤーのチームなら人選待ち／それ以外は自動で1人選ぶ。</summary>
    private static void ForceOut(
        GameProgress p, TeamState team, bool isAway, Player player, GameContext ctx, IRandomSource rng, int inning, bool isTop)
    {
        // 自動の人選は、代打・代走と同じく次の打席の前に行う（ReplaceForcedOut）。打席の確定と同時に替えると、画面がその打席を
        // 描き始める前から、打順表に代わりの選手が出てしまう。控えがいないことだけは、ここで決める。
        if (ForcedSubCandidates(team, player, RoleOf(p, team, isAway, player), PlayerPicksForcedSub(ctx, team)).Count == 0)
        {
            KeepPlaying(p, team, isAway, player, ctx);
            return;
        }
        p.Ailments.Add(AilmentEventOf(p, team, isAway, player, team.AilmentOf(player).Reason, team.AilmentOf(player).Draw,
            MatchAilmentOutcome.MustLeave, RoleOf(p, team, isAway, player)));
    }

    /// <summary>
    /// 打席の頭の窓を閉じた後の見直し。プレイヤーが選ばないまま進んだ試合（残りの一括消化・AIへの委任）と、
    /// 人選待ちの間に控えが尽きたチームを片づける。該当がなければ何もしない。
    /// </summary>
    private static void EnforceForcedSubs(GameProgress p, GameContext ctx, IRandomSource rng, int inning, bool isTop)
        => ReplaceForcedOut(p, ctx, rng, inning, isTop, alsoPlayersTeam: true);

    /// <summary>
    /// 続けられない選手を自動で代える。打席の頭と半回の頭（ほかの采配より先）に呼ぶときは、プレイヤーが選ぶチームは待たせておく。
    /// </summary>
    private static void ReplaceForcedOut(
        GameProgress p, GameContext ctx, IRandomSource rng, int inning, bool isTop, bool alsoPlayersTeam = false)
    {
        foreach (var isAway in SidesAwayFirst)
        {
            var team = p.OffenseOf(isAway);
            if (!alsoPlayersTeam && PlayerPicksForcedSub(ctx, team)) continue;
            while (team.NextToLeave() is { } player) AutoReplace(p, team, isAway, player, ctx, rng, inning, isTop);
        }
    }

    private static readonly bool[] SidesAwayFirst = { true, false };

    /// <summary>
    /// 自動の強制交代。投手兼DHのように2つの役を持つ選手は、両方から退くまで続ける。
    /// 出せる控え（約束を破る子は除く）がいなくなったら、その時点で痛みを押して残る。
    /// </summary>
    private static void AutoReplace(
        GameProgress p, TeamState team, bool isAway, Player player, GameContext ctx, IRandomSource rng, int inning, bool isTop)
    {
        var opponent = p.OffenseOf(!isAway);
        var (reason, draw, _, _, _) = team.AilmentOf(player);
        for (var n = 0; n < 2 && team.IsPlayingNow(player); n++)
        {
            var role = RoleOf(p, team, isAway, player);
            var bench = ForcedSubCandidates(team, player, role, playerPicks: false);
            if (bench.Count == 0) { KeepPlaying(p, team, isAway, player, ctx); return; }

            var slot = team.SlotOf(player);
            var sit = new ForcedSubSituation(inning, team.Runs - opponent.Runs, player, role, player.Position,
                IsDh: role != ForcedSubRole.Pitcher && team.UsesDh && slot == team.DhSlot, reason, bench);
            var pick = team.Tactics?.CallForcedSub(sit, rng.Fork(ForcedSubStreamId(inning, isTop, p.Log.Count, isAway, n)));
            if (pick is null || !Contains(bench, pick)) pick = ForcedSubPicker.Pick(sit);

            if (pick is null || !ApplyForcedSub(p, team, isAway, player, pick, out var inserted))
            {
                KeepPlaying(p, team, isAway, player, ctx);   // 受け付けられる控えがいない（試合を止めない）
                return;
            }
            // 知らせは1人1件＝「続けられない」の記録を「代わった」に書き換える（投手兼DHの2回目は最初の交代のまま）
            if (n > 0) continue;
            var by = new SubstitutionPlayer(inserted!.SourceId, inserted.UniformNumber, inserted.Name);
            var at = p.Ailments.FindLastIndex(e => e.IsAway == isAway && e.Outcome == MatchAilmentOutcome.MustLeave
                && e.Player.SourceId == player.SourceId && e.Player.Number == player.UniformNumber && e.Player.Name == player.Name);
            if (at >= 0) p.Ailments[at] = p.Ailments[at] with { Outcome = MatchAilmentOutcome.Replaced, ReplacedBy = by };
            else p.Ailments.Add(AilmentEventOf(p, team, isAway, player, reason, draw, MatchAilmentOutcome.Replaced, role) with { ReplacedBy = by });
        }
    }

    private static bool Contains(IReadOnlyList<Player> list, Player p)
    {
        foreach (var x in list) if (x.Equals(p)) return true;
        return false;
    }

    /// <summary>
    /// 強制交代で出せる控え。自動の人選では、途中から出すと約束を破る子（登板なら登板させない約束の子も）を除き、
    /// 投手は週の球数上限に余裕のある選手を先に見る（全員が達していれば従来どおり誰でも・issue #2476）。
    /// プレイヤーが選ぶときは控え全員（約束は画面の警告で守る）。
    /// </summary>
    internal static IReadOnlyList<Player> ForcedSubCandidates(TeamState team, Player player, ForcedSubRole role, bool playerPicks)
    {
        // 非DHで投手の打順の選手に代走を出すと、その代走が次の守備でマウンドへ上がる＝投手の人選として見る。
        var pitches = role == ForcedSubRole.Pitcher || (!team.UsesDh && team.SlotOf(player) == team.PitcherSlot);
        if (playerPicks && role != ForcedSubRole.Pitcher) return team.Reserves;
        var list = new List<Player>(team.Reserves.Count);
        foreach (var s in team.Reserves)
        {
            if (!playerPicks && team.PromiseGuard is { } g && (pitches ? g.BlocksPitching(s) : g.BlocksEntry(s))) continue;
            list.Add(s);
        }
        if (!pitches) return list;
        var withRoom = list.FindAll(team.HasWeeklyPitchRoom);
        return withRoom.Count > 0 ? withRoom : list;
    }

    /// <summary>
    /// 強制交代を1つ行う（自動・プレイヤーの人選・保存した決定列の再生が同じ関数を通る）。塁の参照と責任投手も引き継ぐ。
    /// </summary>
    internal static bool ApplyForcedSub(GameProgress p, TeamState team, bool isAway, Player player, Player sub, out Player? inserted)
    {
        var onBase = BaseIndexOf(p, team, isAway, player) >= 0;
        if (!team.ReplaceForced(player, sub, onBase, out inserted, out var relieved)) return false;
        if (onBase) SwapOnBase(p, team, player, inserted!);
        if (relieved) p.RecordPitchingChange(team, isTop: !isAway);
        return true;
    }

    /// <summary>出せる控えがいないので残る。能力を大きく落とし、怪我なら試合後に全治が延びる印を付ける。</summary>
    private static void KeepPlaying(GameProgress p, TeamState team, bool isAway, Player player, GameContext ctx)
    {
        var (reason, draw, index, _, _) = team.AilmentOf(player);
        var role = RoleOf(p, team, isAway, player);
        var factor = draw?.Severity == InjurySeverity.Severe
            ? ctx.MatchInjury.SeverePerformanceFactor : ctx.MatchInjury.ModeratePerformanceFactor;
        var made = team.PlayThrough(player, factor);
        SwapOnBase(p, team, player, made);
        if (index >= 0) p.Injuries[index] = p.Injuries[index] with { PlayedThrough = true };
        p.Ailments.Add(AilmentEventOf(p, team, isAway, made, reason, draw, MatchAilmentOutcome.PlaysThrough, role));
    }

    /// <summary>その選手のいまの役割（塁にいる→マウンド→DH→守備の順に見る）。</summary>
    internal static ForcedSubRole RoleOf(GameProgress p, TeamState team, bool isAway, Player player)
    {
        if (BaseIndexOf(p, team, isAway, player) >= 0)
            return team.AilmentOf(player).WasBatter ? ForcedSubRole.BatterRunner : ForcedSubRole.Runner;
        if (team.IsSamePerson(player, team.CurrentPitcher) && !team.IsRetired(team.CurrentPitcher)) return ForcedSubRole.Pitcher;
        var slot = team.SlotOf(player);
        if (team.UsesDh) return slot == team.DhSlot ? ForcedSubRole.DesignatedHitter : ForcedSubRole.Fielder;
        return slot == team.PitcherSlot ? ForcedSubRole.Pitcher : ForcedSubRole.Fielder;
    }

    /// <summary>その選手がいまいる塁（0=一塁・1=二塁・2=三塁。塁にいない・半回が終わっていれば −1）。</summary>
    internal static int BaseIndexOf(GameProgress p, TeamState team, bool isAway, Player player)
    {
        if (p.CurrentOuts >= 3 || p.CurrentIsTop != isAway || p.CurrentBases is not { } b) return -1;
        if (b.First is { } r1 && team.IsSamePerson(r1, player)) return 0;
        if (b.Second is { } r2 && team.IsSamePerson(r2, player)) return 1;
        return b.Third is { } r3 && team.IsSamePerson(r3, player) ? 2 : -1;
    }

    /// <summary>塁上の参照を新しい実体へ差し替え、責任投手も引き継ぐ（代走と同じ流儀。塁にいなければ何もしない）。</summary>
    private static void SwapOnBase(GameProgress p, TeamState team, Player from, Player to)
    {
        if (ReferenceEquals(from, to) || p.CurrentBases is not { } b) return;
        // 半回が終わっていても残塁の参照は差し替えない（次の半回の頭で塁は空になる）。
        if (p.CurrentOuts >= 3 || !ReferenceEquals(p.OffenseOf(p.CurrentIsTop), team)) return;
        // from は交代済みのことがある＝同じ本人かは帰属キーで見る。
        if (b.First is { } r1 && team.IsSamePerson(r1, from)) { b.First = to; p.TransferRunnerResponsibility(r1, to); }
        else if (b.Second is { } r2 && team.IsSamePerson(r2, from)) { b.Second = to; p.TransferRunnerResponsibility(r2, to); }
        else if (b.Third is { } r3 && team.IsSamePerson(r3, from)) { b.Third = to; p.TransferRunnerResponsibility(r3, to); }
    }

    private static MatchAilmentEvent AilmentEventOf(
        GameProgress p, TeamState team, bool isAway, Player player, MatchAilmentKind kind, InjuryDraw? draw,
        MatchAilmentOutcome outcome, ForcedSubRole? role = null) => new()
    {
        PlateAppearance = p.Log.Count - 1,
        Inning = p.Inning,
        IsTop = p.CurrentIsTop,
        IsAway = isAway,
        Kind = kind,
        Outcome = outcome,
        Player = new SubstitutionPlayer(player.SourceId, player.UniformNumber, player.Name),
        Injury = draw,
        CrampCount = kind == MatchAilmentKind.Cramp ? team.AilmentOf(player).Cramps : 0,
        Role = role,
    };
}
