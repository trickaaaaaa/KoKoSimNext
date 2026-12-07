using KokoSim.Balance;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 能力感度・段の逆転の Heavy を、能力の組で分けて回すための割り方（issue #2165）。
/// 環境変数 <c>KOKOSIM_ABILITY_SHARD=k/n</c>（k は 1 始まり）で、掃引条件の並び（<see cref="AbilitySweep.Conditions"/>）の
/// k 番目、k+n 番目、… の能力だけを測る。未設定は全部（従来どおり）。
///
/// <para>能力ごとの測定は他の能力に依存しない（同じシード・同じ相手チーム）ので、分けても1能力あたりの結果は同じ。
/// 全能力を見る検査（外し忘れ）は <see cref="Judges"/> で「その能力を測ったシャードだけ」が判定する＝全シャードで1回ずつ効く。
/// 能力に属さない系列（最速の梯子・球種構成）と、対象の外にある能力の外し忘れは 1 番目のシャードが持つ。</para>
/// </summary>
internal sealed class AbilityShard
{
    public const string EnvName = "KOKOSIM_ABILITY_SHARD";

    public int Index { get; }
    public int Count { get; }
    public IReadOnlySet<string> Universe { get; }
    public IReadOnlySet<string> Owned { get; }

    private AbilityShard(int index, int count, IReadOnlySet<string> universe)
    {
        Index = index;
        Count = count;
        Universe = universe;
        Owned = AbilitySweep.Conditions
            .Select(c => c.Id)
            .Where(universe.Contains)
            .Select((id, i) => (id, i))
            .Where(x => x.i % count == index - 1)
            .Select(x => x.id)
            .ToHashSet(StringComparer.Ordinal);
    }

    public bool IsWhole => Count == 1;

    /// <summary>最速の梯子・球種構成を測る／判定するか。</summary>
    public bool OwnsSeries => Index == 1;

    /// <summary>掃引を走らせずに、環境変数だけで「系列を持つシャードか」を知る。</summary>
    public static bool EnvironmentOwnsSeries()
        => Parse(Environment.GetEnvironmentVariable(EnvName)).Index == 1;

    public static AbilityShard FromEnvironment(IReadOnlySet<string> universe)
        => Create(Environment.GetEnvironmentVariable(EnvName), universe);

    public static AbilityShard Create(string? text, IReadOnlySet<string> universe)
    {
        var (index, count) = Parse(text);
        return new AbilityShard(index, count, universe);
    }

    public static (int Index, int Count) Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (1, 1);
        var parts = text.Split('/');
        if (parts.Length != 2
            || !int.TryParse(parts[0], out var index) || !int.TryParse(parts[1], out var count)
            || count < 1 || index < 1 || index > count)
            throw new ArgumentException($"{EnvName} は k/n（1 ≤ k ≤ n）の形で書く: '{text}'");
        return (index, count);
    }

    /// <summary>この能力の判定（外し忘れの検査）を、このシャードが受け持つか。</summary>
    public bool Judges(string abilityId)
        => Owned.Contains(abilityId) || (Index == 1 && !Universe.Contains(abilityId));
}
