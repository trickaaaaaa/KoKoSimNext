using KokoSim.Engine.Core;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Saves;

/// <summary>
/// 投げ方の癖（issue #1975・v59）のセーブ移行。v58 以前のセーブの選手は癖を持っていない（読み込みで0）ので、
/// 生成（<see cref="DeliveryQuirks.Sample"/>）と同じ分布から決定論的に与える。
///
/// <para>乱数は「セーブのマスターシード×0x1975 のソルト」を根に、選手の識別子（自校＝区分と選手ID、
/// AI校＝校IDと選手ID）で Fork した独立ストリーム＝同じセーブは何度読んでも同じ値（不変条件#2。
/// Guid・System.Random は使わない）。生成の乱数列には触れない。</para>
///
/// <para>対象は自校の部員・入部予定・スカウト候補・全国ロスター。<b>注目試合の再生データは対象外</b>
/// （記録した時点の選手は癖0で試合をした＝0のまま読むのが同じ試合の入力）。</para>
/// </summary>
public static class DeliveryQuirkSaveMigration
{
    /// <summary>投げ方の癖が入った版。</summary>
    public const int IntroducedVersion = 59;

    private const ulong OwnSalt = (DeliveryQuirks.StreamSalt << 48) | 0x5A7E_0000_0001UL;
    private const ulong AiSalt = (DeliveryQuirks.StreamSalt << 48) | 0x5A7E_0000_0002UL;

    public static void Apply(SaveState s) => Apply(s, RosterCoefficients.Default);

    public static void Apply(SaveState s, RosterCoefficients rc)
    {
        var root = new Xoshiro256Random(s.MasterSeed ^ OwnSalt);
        foreach (var p in s.Roster) Fill(p, root, 0UL, rc);
        if (s.Incoming is { } inc)
            foreach (var p in inc.Players) Fill(p, root, 1UL, rc);
        if (s.Scouting is { } sc)
            foreach (var c in sc.Candidates) Fill(c.Player, root, 2UL, rc);

        var aiRoot = new Xoshiro256Random(s.MasterSeed ^ AiSalt);
        foreach (var roster in s.NationRosters)
            foreach (var ai in roster.Players)
            {
                var rng = aiRoot.Fork(((ulong)(uint)roster.SchoolId << 32) ^ (uint)ai.Id);
                var snap = ai.Snapshot;
                ai.Snapshot = snap with { Pitching = DeliveryQuirks.Sample(rng, rc).ApplyTo(snap.Pitching) };
            }
    }

    /// <summary>育成選手1人に癖を与える。<paramref name="group"/> は自校・入部予定・スカウト候補の区別（ID が重なりうる）。</summary>
    private static void Fill(DevelopingPlayer p, IRandomSource root, ulong group, RosterCoefficients rc)
        => DeliveryQuirks.Sample(root.Fork((group << 40) ^ (uint)p.Id), rc).ApplyTo(p);
}
