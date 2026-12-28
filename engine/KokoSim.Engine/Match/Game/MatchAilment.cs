using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>試合中の体の異変の種類（設計書03 §3.5・issue #3305）。</summary>
public enum MatchAilmentKind
{
    /// <summary>怪我（傷病名・部位・程度がある。試合後に残る）。</summary>
    Injury,
    /// <summary>足つり（試合中だけの状態。全治の週数は付かない）。</summary>
    Cramp,
}

/// <summary>体の異変が起きた選手がどうなったか。</summary>
public enum MatchAilmentOutcome
{
    /// <summary>試合に残る（軽い怪我・1回目の足つり）。能力は少し落ちる。</summary>
    PlaysOn,
    /// <summary>
    /// 続けられない。プレイヤーのチームは、交代を選ぶまで試合が進まない（<c>MatchProgression.PendingForcedSub</c>）。
    /// 自動で選ぶチームは、次の打席の前に代わって <see cref="Replaced"/> へ書き換わる。
    /// </summary>
    MustLeave,
    /// <summary>続けられず、采配AI／エンジンが代わりの選手を出した（<see cref="MatchAilmentEvent.ReplacedBy"/>）。</summary>
    Replaced,
    /// <summary>続けられないが、出せる控えがいないので痛みを押して残る。能力が大きく落ち、怪我なら試合後の全治が延びる。</summary>
    PlaysThrough,
}

/// <summary>強制交代になった選手の、その時点の役割。</summary>
public enum ForcedSubRole
{
    /// <summary>いまの打席で塁に出た打者（代走を出す）。</summary>
    BatterRunner,
    /// <summary>塁上の走者（代走を出す）。</summary>
    Runner,
    /// <summary>守備に就く選手（守備の交代。攻撃中なら、次に守る位置へ入る選手を選ぶ）。</summary>
    Fielder,
    /// <summary>塁にいない指名打者（代わりの選手が DH の打順に入る）。</summary>
    DesignatedHitter,
    /// <summary>投手（継投。非DHで投手の打順に入っている選手も含む）。</summary>
    Pitcher,
}

/// <summary>
/// 試合中の体の異変1件（画面の知らせ・記録用の観測データ。起きた順に <see cref="GameProgress.Ailments"/> へ積む）。
/// 控えが途中で尽きて「残る」に変わったときは、同じ選手の <see cref="MatchAilmentOutcome.PlaysThrough"/> をもう1件積む。
/// </summary>
public sealed record MatchAilmentEvent
{
    /// <summary>直前に確定した打席の <see cref="GameProgress.Log"/> 上の添字（最初の打席の前なら −1）。</summary>
    public required int PlateAppearance { get; init; }
    public required int Inning { get; init; }
    public required bool IsTop { get; init; }
    /// <summary>その選手が先攻(away)側か。</summary>
    public required bool IsAway { get; init; }
    public required MatchAilmentKind Kind { get; init; }
    public required MatchAilmentOutcome Outcome { get; init; }
    public required SubstitutionPlayer Player { get; init; }
    /// <summary>怪我の中身（種類・部位・程度）。足つりは null。</summary>
    public InjuryDraw? Injury { get; init; }
    /// <summary>足つりが、この試合で何回目か（怪我は 0）。</summary>
    public int CrampCount { get; init; }
    /// <summary>強制交代のときの役割（<see cref="MatchAilmentOutcome.PlaysOn"/> は null）。</summary>
    public ForcedSubRole? Role { get; init; }
    /// <summary>自動で出た代わりの選手（<see cref="MatchAilmentOutcome.Replaced"/> だけ）。</summary>
    public SubstitutionPlayer? ReplacedBy { get; init; }
}

/// <summary>
/// 足つりの係数（設計書03 §3.5・issue #3305）。data/coefficients.yaml の cramp: と同じ値（不変条件#4）。
/// どれかの確率を 0 にすると、その役割の抽選へ入らない。
/// </summary>
public sealed record MatchCrampCoefficients
{
    /// <summary>これより暑い試合でだけ起きる[℃]。</summary>
    public double HeatFromC { get; init; } = 30.0;
    /// <summary>暑さの効きが 1.0 になる気温[℃]。</summary>
    public double HeatReferenceC { get; init; } = 33.0;
    /// <summary>暑さの効きの曲がり（1＝比例。小さいほど、効き始めてからの差が小さい）。</summary>
    public double HeatExponent { get; init; } = 0.5;
    /// <summary>この回から起きる（試合の後半）。</summary>
    public int FromInning { get; init; } = 5;
    /// <summary>回の効きが 1.0 になるまでの回数（5回から5＝9回で 1.0）。延長は <see cref="MaxLateFactor"/> まで伸びる。</summary>
    public double LateSpanInnings { get; init; } = 5.0;
    public double MaxLateFactor { get; init; } = 1.5;
    /// <summary>投手の打席ごとの確率（33℃・9回・スタミナ目安ちょうどの球数・平均的な選手）。</summary>
    public double PitcherProb { get; init; } = 0.012;
    /// <summary>打って走った打者の打席ごとの確率（33℃・9回・先発出場・平均的な選手）。</summary>
    public double BatterProb { get; init; } = 0.0074;
    /// <summary>打球を処理した野手の打席ごとの確率（同上）。</summary>
    public double FielderProb { get; init; } = 0.0074;
    /// <summary>投手の疲れの効きの上限（疲労球数 ÷ スタミナ目安球数）。</summary>
    public double MaxPitchLoad { get; init; } = 1.6;
    /// <summary>スタミナ（目安投球数）が平均より1球多いごとの下がり幅。</summary>
    public double StaminaSlopePerPitch { get; init; } = 0.010;
    /// <summary>スタミナの効きの基準[球]と、効きの下限・上限。</summary>
    public double StaminaReferencePitches { get; init; } = 100.0;
    public double MinStaminaFactor { get; init; } = 0.5;
    public double MaxStaminaFactor { get; init; } = 1.5;
    /// <summary>この回数つったら続けられない。</summary>
    public int ForcedOutCount { get; init; } = 2;
    /// <summary>つった後の走力・球速の倍率（今の物差しの能力に掛ける。つるたびに掛かる）。</summary>
    public double PerformanceFactor { get; init; } = 0.95;
}

/// <summary>
/// 足つりの抽選（設計書03 §3.5・issue #3305）。怪我（<see cref="MatchInjuryModel"/>）と同じく Fork した専用ストリームだけで引く
/// ＝1回も起きない試合は、足つりが無かった場合と結果が一致する（不変条件#2）。
/// </summary>
public static class MatchCrampModel
{
    private const ulong Salt = 0xC2A3_9F00_0000_0000UL;

    /// <param name="who">同じ打席の中の役割（0=投手・1=打者・2=野手）。</param>
    public static ulong StreamId(int inning, bool isTop, int paIndex, int who)
        => Salt ^ ((ulong)(uint)inning << 40) ^ ((isTop ? 1UL : 0UL) << 39) ^ ((ulong)(uint)paIndex << 8) ^ (ulong)(uint)who;

    /// <summary>暑さの効き（<see cref="MatchCrampCoefficients.HeatFromC"/> 以下は 0）。</summary>
    public static double Heat(double temperatureC, MatchCrampCoefficients c)
    {
        var over = temperatureC - c.HeatFromC;
        return over <= 0.0 ? 0.0 : Math.Pow(over / Math.Max(0.1, c.HeatReferenceC - c.HeatFromC), c.HeatExponent);
    }

    /// <summary>回の効き（<see cref="MatchCrampCoefficients.FromInning"/> より前は 0）。</summary>
    public static double Late(int inning, MatchCrampCoefficients c)
        => inning < c.FromInning ? 0.0 : Math.Min(c.MaxLateFactor, (inning - c.FromInning + 1) / c.LateSpanInnings);

    /// <summary>その選手の起きやすさ（スタミナ×怪我耐性・体質スキル）。平均的な選手で 1.0。</summary>
    public static double Proneness(Player p, MatchCrampCoefficients c, double resistanceSlope, SkillCoefficients? skills)
        => MathUtil.Clamp(1.0 - (p.Pitching.StaminaPitches - c.StaminaReferencePitches) * c.StaminaSlopePerPitch,
               c.MinStaminaFactor, c.MaxStaminaFactor)
           * InjuryOccurrence.Multiplier(p.InjuryResistance, p.Skills, resistanceSlope, skills);

    /// <summary>1人ぶんの抽選。確率が 0 以下なら Fork もしない。</summary>
    public static bool Roll(double prob, IRandomSource rng, ulong streamId)
        => prob > 0.0 && MathUtil.Chance(MathUtil.Clamp(prob, 0.0, 1.0), rng.Fork(streamId));
}

/// <summary>
/// 試合中の怪我・足つりで能力を落とした写しを作る（設計書03 §3.5）。当て方は「怪我を押して出場」の投影
/// （<c>Season.RosterTeamBuilder.ToPlayer</c>）と同じ＝今の物差し（物理Lv）で掛けて丸める。精神・捕手リード・投手センス・
/// スキル・弾道は動かさない。落とした写しも表示層の能力なので、物理層への変換は従来の入口を通る（不変条件#1）。
/// </summary>
internal static class MatchFitness
{
    // 物差しのずれ delta は試合の係数束（AbilityEffectCoefficients.DeltaInt）から受け取る＝試合の中のほかの読み手と同じ（issue #1080）。
    private static int L(int display, double f, int delta)
        => Math.Max(AbilityScale.DisplayMin, (int)MathUtil.Clamp(Math.Round((display + delta) * f), 1, AbilityScale.PhysMax100) - delta);

    private static double Kmh(double kmh, double f)
        => PitcherAttributes.VelocityKmhFromPhysicalLevel(Math.Max(1.0, PitcherAttributes.PhysicalLevelFromVelocityKmhExact(kmh) * f));

    /// <summary>怪我: 全能力へ一律に掛ける。1.0 以上なら同じ実体を返す。</summary>
    public static Player Weaken(Player p, double f, int delta)
    {
        if (f >= 1.0) return p;
        IReadOnlyList<int>? byPos = p.FieldingByPosition;
        if (byPos is { Count: > 0 } src)
        {
            var copy = new int[src.Count];
            for (var i = 0; i < copy.Length; i++) copy[i] = L(src[i], f, delta);
            byPos = copy;
        }
        return p with
        {
            Contact = L(p.Contact, f, delta), Power = L(p.Power, f, delta), Discipline = L(p.Discipline, f, delta), Speed = L(p.Speed, f, delta),
            ArmStrength = L(p.ArmStrength, f, delta), ThrowAccuracy = L(p.ThrowAccuracy, f, delta), Catching = L(p.Catching, f, delta),
            Fielding = L(p.Fielding, f, delta), FieldingByPosition = byPos,
            Bunt = L(p.Bunt, f, delta), Steal = L(p.Steal, f, delta), Baserunning = L(p.Baserunning, f, delta),
            Pitching = Weaken(p.Pitching, f, delta),
        };
    }

    private static PitcherAttributes Weaken(PitcherAttributes a, double f, int delta)
    {
        IReadOnlyList<PitchSlot>? rep = a.Repertoire;
        if (rep is { Count: > 0 } src)
        {
            var copy = new PitchSlot[src.Count];
            for (var i = 0; i < copy.Length; i++) copy[i] = src[i] with { Power = L(src[i].Power, f, delta), Sharpness = L(src[i].Sharpness, f, delta) };
            rep = copy;
        }
        return a with
        {
            MaxVelocityKmh = Kmh(a.MaxVelocityKmh, f),
            NativeMaxVelocityKmh = a.NativeMaxVelocityKmh is { } v ? Kmh(v, f) : null,
            Control = L(a.Control, f, delta),
            NativeControl = a.NativeControl is { } k ? L(k, f, delta) : null,
            StaminaPitches = PitcherAttributes.StaminaPitchesFromPhysicalLevel(
                (int)Math.Max(1, Math.Round(PitcherAttributes.PhysicalLevelFromStaminaPitches(a.StaminaPitches) * f))),
            PitchRank = L(a.PitchRank, f, delta),
            Repertoire = rep,
        };
    }

    /// <summary>足つり: 走力と球速だけに掛ける。1.0 以上なら同じ実体を返す。</summary>
    public static Player Cramp(Player p, double f, int delta)
        => f >= 1.0 ? p : p with
        {
            Speed = L(p.Speed, f, delta),
            Pitching = p.Pitching with
            {
                MaxVelocityKmh = Kmh(p.Pitching.MaxVelocityKmh, f),
                NativeMaxVelocityKmh = p.Pitching.NativeMaxVelocityKmh is { } v ? Kmh(v, f) : null,
            },
        };
}
