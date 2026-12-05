using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Saves;

/// <summary>
/// 隠し能力（親 issue #2043）の読み込み後の埋め。<b>セーブの版数を上げずに行を足せるようにする</b>
/// （並列の PR が版数でぶつからない）。
///
/// <para>セーブはルートに「書いた時点の定義表の Id」（<see cref="KnownKey"/>）を持つ。読み込んだら、
/// いまの定義表にあってその一覧に無い行（＝書いた後に足された能力）だけを、全員に生成と同じ分布から決定論的に与え、
/// 一覧にあっていまの表に無い行（＝消した能力）を全員から捨てる。一覧にある行は触らない＝手で作った選手を保存して
/// 読み直しても値は増えない（往復で同じ）。一覧が無い＝隠し能力の表より前のセーブ＝いまの表の全行を埋める。</para>
///
/// <para>乱数は「セーブのマスターシード×0x2043 のソルト」を根に、選手の識別子（自校＝区分と選手ID、AI校＝校IDと選手ID）で
/// Fork し、行ごとにさらに <see cref="HiddenTraitDefinition.StreamSalt"/> で Fork する＝同じセーブは何度読んでも同じ値
/// （不変条件#2）。生成の乱数列には触れない。</para>
///
/// <para>対象は自校の部員・入部予定・スカウト候補・全国ロスター。<b>注目試合の再生データは対象外</b>
/// （記録した時点の選手はその能力を持たずに試合をした＝平均の値のまま読むのが同じ試合の入力）。</para>
/// </summary>
public static class HiddenTraitSaveFill
{
    /// <summary>セーブのルートのキー（書いた時点の定義表の Id の配列）。</summary>
    public const string KnownKey = "hiddenTraits";

    private const ulong OwnSalt = (HiddenTraitCatalog.StreamSalt << 48) | 0x5A7E_0000_0001UL;
    private const ulong AiSalt = (HiddenTraitCatalog.StreamSalt << 48) | 0x5A7E_0000_0002UL;

    /// <param name="known">セーブを書いた時点の定義表の Id（キーが無い旧セーブは空）。</param>
    /// <param name="catalog">いまの定義表（既定 <see cref="HiddenTraitCatalog.All"/>）。</param>
    public static void Apply(SaveState s, IReadOnlyCollection<string> known,
        IReadOnlyList<HiddenTraitDefinition>? catalog = null, RosterCoefficients? rc = null)
    {
        var defs = catalog ?? HiddenTraitCatalog.All;
        var c = rc ?? RosterCoefficients.Default;
        var toFill = defs.Where(d => !known.Contains(d.Id)).ToArray();
        var toDrop = known.Where(id => defs.All(d => d.Id != id)).ToArray();
        if (toFill.Length == 0 && toDrop.Length == 0) return;

        HiddenTraits Fix(HiddenTraits t, IRandomSource rng)
        {
            foreach (var id in toDrop) t = t.Without(id);
            return HiddenTraitSampler.FillMissing(t, rng, c, toFill);
        }

        var root = new Xoshiro256Random(s.MasterSeed ^ OwnSalt);
        void Own(DevelopingPlayer p, ulong group) => p.Hidden = Fix(p.Hidden, root.Fork((group << 40) ^ (uint)p.Id));
        foreach (var p in s.Roster) Own(p, 0UL);
        if (s.Incoming is { } inc)
            foreach (var p in inc.Players) Own(p, 1UL);
        if (s.Scouting is { } sc)
            foreach (var cand in sc.Candidates) Own(cand.Player, 2UL);

        var aiRoot = new Xoshiro256Random(s.MasterSeed ^ AiSalt);
        foreach (var roster in s.NationRosters)
            foreach (var ai in roster.Players)
            {
                var rng = aiRoot.Fork(((ulong)(uint)roster.SchoolId << 32) ^ (uint)ai.Id);
                ai.Snapshot = ai.Snapshot.WithHidden(Fix(ai.Snapshot.Hidden, rng));
            }
    }
}
