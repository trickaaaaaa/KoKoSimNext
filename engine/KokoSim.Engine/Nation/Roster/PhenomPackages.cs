using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Nation.Roster;

/// <summary>
/// 怪物（Phenom, Q20）のパッケージ適用。尖り型は「主軸能力S帯＋同系統の支持能力を70〜80帯へ底上げ」を
/// パッケージで載せる（単発1能力S化では怪物感が出ないため, Q20 §3）。総合型は主要能力を高帯へ＝S級。
/// 主軸／支持の「どの能力か」は enum 構造なのでここ（コード）に置き、帯・確率はYAML係数（不変条件#4）。
/// 決定論: 引き上げ値は渡された（Fork済み）rng の純関数。既に高い値は下げない（max を取る）。
/// </summary>
public static class PhenomPackages
{
    /// <summary>
    /// 新入生コホート1つに怪物が現れるか・その種別をロールする（学校×年ごと・全4000校一様, Q20 §2）。
    /// 総合型を先に判定（稀）→ 尖り型 → None。渡す rng は (校ID,入学年度) から Fork した専用ストリーム。
    /// </summary>
    public static PhenomType Roll(PhenomCoefficients c, IRandomSource rng)
    {
        if (rng.NextDouble() < c.AllRoundRatePerSchoolYear) return PhenomType.AllRound;
        if (rng.NextDouble() >= c.SpikeRatePerSchoolYear) return PhenomType.None;

        // 尖り型5種を重みで抽選。
        var w = new[] { c.AceWeight, c.FinesseWeight, c.SluggerWeight, c.SpeedsterWeight, c.StrongArmWeight };
        var total = w[0] + w[1] + w[2] + w[3] + w[4];
        var pick = rng.NextDouble() * (total <= 0 ? 1.0 : total);
        var acc = 0.0;
        for (var i = 0; i < w.Length; i++)
        {
            acc += w[i];
            if (pick < acc) return i switch
            {
                0 => PhenomType.Ace,
                1 => PhenomType.Finesse,
                2 => PhenomType.Slugger,
                3 => PhenomType.Speedster,
                _ => PhenomType.StrongArm,
            };
        }
        return PhenomType.StrongArm;
    }

    /// <summary>この種別が投手に付くか（Ace/Finesse＝投手・総合型は投手にも野手にも付き得る）。</summary>
    public static bool IsPitcherType(PhenomType t) => t is PhenomType.Ace or PhenomType.Finesse;

    /// <summary>
    /// 型がこの選手に合うか（自校の <c>ProspectPhenom.Fits</c> と AI校の <c>AiRosterFactory.PickPhenomMember</c> の共通の判定）。
    /// 投手系＝投手寄り・鉄砲肩＝投手寄りでなく最良適性が捕手/外野・打撃系＝投手寄りでない・総合型＝誰でも。
    /// </summary>
    public static bool Fits(PhenomType type, bool leansPitcher, FieldPosition bestField) => type switch
    {
        PhenomType.Ace or PhenomType.Finesse => leansPitcher,
        PhenomType.StrongArm => !leansPitcher && bestField
            is FieldPosition.Catcher or FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField,
        PhenomType.Slugger or PhenomType.Speedster => !leansPitcher,
        PhenomType.AllRound => true,
        _ => false,
    };

    /// <summary>
    /// パッケージを適用して怪物選手を返す（<see cref="Player.Phenom"/> を立て、主軸S帯＋支持底上げ）。
    /// 投手系は <see cref="PitcherAttributes"/>（球速km/h・スタミナ球数）も帯へ引き上げる。
    /// </summary>
    public static Player Apply(Player p, PhenomType type, PhenomCoefficients c, IRandomSource rng)
    {
        if (type == PhenomType.None) return p;
        var result = p with { Phenom = type };
        return type switch
        {
            PhenomType.Ace => WithPitcher(result, c, rng, mainVelocity: true, mainControl: false,
                supportPitchRank: true, supportStamina: true),
            PhenomType.Finesse => WithPitcher(result, c, rng, mainVelocity: false, mainControl: true,
                supportPitchRank: true, supportStamina: false),
            PhenomType.Slugger => result with
            {
                Power = Main(result.Power, c, rng),
                Contact = Support(result.Contact, c, rng),
                LaunchTendency = Support(result.LaunchTendency, c, rng),   // 弾道高め
            },
            PhenomType.Speedster => result with
            {
                Speed = Main(result.Speed, c, rng),
                Contact = Support(result.Contact, c, rng),
                Steal = Support(result.Steal, c, rng),
                Baserunning = Support(result.Baserunning, c, rng),
            },
            PhenomType.StrongArm => result with
            {
                ArmStrength = Main(result.ArmStrength, c, rng),
                ThrowAccuracy = Support(result.ThrowAccuracy, c, rng),
                Fielding = Support(result.Fielding, c, rng),
                Catching = Support(result.Catching, c, rng),
            },
            PhenomType.AllRound => ApplyAllRound(result, c, rng),
            _ => result,
        };
    }

    /// <summary>
    /// 総合型（S級）: 打撃＋守備の主要能力を高帯へ引き上げ、投手能力を持つならそれも同時に引き上げる。
    ///
    /// #377: 旧実装は「投手なら投手能力群だけ／野手なら打撃だけ」の役割分岐で、投手の総合型怪物は
    /// 打力がまったく上がらなかった＝**二刀流怪物が構造的に存在できなかった**。総合型は能力軸への
    /// 上乗せであって役割の選択ではないので、持っている軸すべてに乗せる。
    /// </summary>
    private static Player ApplyAllRound(Player p, PhenomCoefficients c, IRandomSource rng)
    {
        int Hi(int cur) => System.Math.Max(cur, rng.NextInt(c.AllRoundMin, c.AllRoundMax + 1));
        var result = p with
        {
            Contact = Hi(p.Contact),
            Power = Hi(p.Power),
            Speed = Hi(p.Speed),
            ArmStrength = Hi(p.ArmStrength),
            Fielding = Hi(p.Fielding),
            Discipline = Hi(p.Discipline),
        };
        // 全選手が投手能力を持つ（#381）＝総合型は投手能力にも必ず乗る。旧実装は「投手能力を持つなら」の
        // 条件付きで、実質「マウンドに置かれた選手だけ」だった＝総合型の野手怪物は投げる能力が伸びなかった。
        var a = p.Pitching;
        var velLevel = System.Math.Max(PitcherAttributes.PhysicalLevelFromVelocityKmh(a.MaxVelocityKmh),
            rng.NextInt(c.AllRoundMin, c.AllRoundMax + 1));
        var staLevel = System.Math.Max(PitcherAttributes.PhysicalLevelFromStaminaPitches(a.StaminaPitches),
            rng.NextInt(c.AllRoundMin, c.AllRoundMax + 1));
        // 乱数の引く順は従来どおり（球速→スタミナ→制球→キレ）
        var newControl = Hi(a.Control);
        var newRank = Hi(a.PitchRank);
        return result with
        {
            Pitching = a with
            {
                MaxVelocityKmh = PitcherAttributes.VelocityKmhFromPhysicalLevel(velLevel),
                Control = newControl,
                PitchRank = newRank,
                Repertoire = AiRosterCycle.LiftRepertoire(a.Repertoire, newRank - a.PitchRank, AbilityScale.PhysMax99, breakingOnly: true),
                StaminaPitches = PitcherAttributes.StaminaPitchesFromPhysicalLevel(staLevel),
            },
        };
    }

    private static Player WithPitcher(Player p, PhenomCoefficients c, IRandomSource rng,
        bool mainVelocity, bool mainControl, bool supportPitchRank, bool supportStamina)
    {
        var a = p.Pitching;
        var velLevel = PitcherAttributes.PhysicalLevelFromVelocityKmh(a.MaxVelocityKmh);
        var staLevel = PitcherAttributes.PhysicalLevelFromStaminaPitches(a.StaminaPitches);
        if (mainVelocity) velLevel = System.Math.Max(velLevel, rng.NextInt(c.MainMin, c.MainMax + 1));
        if (supportStamina) staLevel = System.Math.Max(staLevel, rng.NextInt(c.SupportMin, c.SupportMax + 1));
        var newControl = mainControl ? Main(a.Control, c, rng) : a.Control;   // 制球は学校準拠（剛腕はノーコン味）
        var newRank = supportPitchRank ? Support(a.PitchRank, c, rng) : a.PitchRank;
        return p with
        {
            Pitching = a with
            {
                MaxVelocityKmh = PitcherAttributes.VelocityKmhFromPhysicalLevel(velLevel),
                Control = newControl,
                PitchRank = newRank,
                // 試合の回転は球種表の球威・キレから出る＝PitchRank だけ上げても試合の変化球は変わらない（issue #3000）。
                // ストレートの球威は自校の怪物に合わせて上げない。
                Repertoire = AiRosterCycle.LiftRepertoire(a.Repertoire, newRank - a.PitchRank, AbilityScale.PhysMax99, breakingOnly: true),
                StaminaPitches = PitcherAttributes.StaminaPitchesFromPhysicalLevel(staLevel),
            },
        };
    }

    private static int Main(int cur, PhenomCoefficients c, IRandomSource rng)
        => System.Math.Max(cur, rng.NextInt(c.MainMin, c.MainMax + 1));

    private static int Support(int cur, PhenomCoefficients c, IRandomSource rng)
        => System.Math.Max(cur, rng.NextInt(c.SupportMin, c.SupportMax + 1));
}
