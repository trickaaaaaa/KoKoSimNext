using KokoSim.Balance;
using KokoSim.Config;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 能力感度（<see cref="AbilitySensitivityTests"/>・両端×1000試合）と段の逆転（<see cref="AbilityLadderTests"/>・5段×500試合）が
/// 使う1回の掃引（issue #2174 案2）。段の両端は能力感度の両端の先頭500試合をそのまま使う（<see cref="AbilitySweep.RunShared"/>・
/// 別々に回したときとビット単位で同じ＝<see cref="AbilitySweepSharedTests"/>）。CI は2つのテストを同じシャード（ability-1〜n）で回し、
/// <c>KOKOSIM_ABILITY_SHARD=k/n</c> で能力を割る（両方とも能力感度の能力の並びで割る＝段の逆転の能力は同じシャードに入る）。
/// 能力感度の試合数は能力ごと（yaml の <c>games:</c>・無ければ <see cref="SensitivityGames"/>・issue #2216）。段の逆転のある能力は
/// <see cref="LadderGames"/> 以上（先頭を使い回すため）。
/// </summary>
internal static class AbilitySweepHeavy
{
    public const int SensitivityGames = 1000;
    public const int LadderGames = AbilityMargins.LadderFloor;
    public const ulong Seed = 42UL;

    public sealed record Sweep(
        AbilitySensitivityTargets Targets, AbilityShard Shard,
        AbilitySweep.Result Sensitivity, AbilitySweep.Result Ladder);

    public static readonly Lazy<Sweep> Shared = new(() =>
    {
        var targets = BalanceTargetsLoader.LoadAbilitySensitivityFromFile(
            BalanceRegressionTests.FindDataFile("balance-targets.yaml"));
        // 実ゲームと同じ C#既定の係数で測る。期待のある能力と、台帳の能力（場面でだけ効くものを除く）を測る。
        // 揺れは期待を書いた指標だけ見積もる（全指標だと評価が約90×10組・#1994）。
        var only = new HashSet<string>(targets.Abilities.Keys);
        only.UnionWith(AbilityCatalog.All.Select(a => a.Id).Where(id => !targets.InertExempt.ContainsKey(id)));
        // 段の逆転は指標の期待がある能力だけ。
        var ladderOnly = targets.Abilities.Where(a => a.Value.Metrics.Count > 0).Select(a => a.Key).ToHashSet();
        // CI は KOKOSIM_ABILITY_SHARD=k/n で能力を分けて回す（issue #2165）。未設定は全部。
        var shard = AbilityShard.FromEnvironment(only);
        var owned = shard.Owned;
        var ownedLadder = ladderOnly.Where(owned.Contains).ToHashSet();
        var (sens, ladder) = AbilitySweep.RunShared(SensitivityGames, LadderGames, Seed, owned, ownedLadder,
            AbilitySweep.LadderSteps, AbilitySweep.ExpectedMetricIds(targets), includeSeries: shard.OwnsSeries,
            gamesByAbility: AbilitySweep.GamesByAbility(targets));
        return new Sweep(targets, shard, sens, ladder);
    });
}
