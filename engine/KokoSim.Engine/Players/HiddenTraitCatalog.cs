using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Players;

/// <summary>隠し能力の持ち方（親 issue #2043・2026-12-05 オーナー決定）。</summary>
public enum HiddenTraitKind
{
    /// <summary>型・癖（打球方向・ゴロフライ・球の重さ・回転効率など）。°・m・% の物理量で持ち、効きの入口を通さない。平均の値は0。</summary>
    Physical,

    /// <summary>技術（攻め・かわし・腕の振りなど）。表示Lv（1〜99）で持ち、解決式は効きの入口（不変条件#1）を通す。平均の値は <see cref="AbilityScale.AverageDisplay"/>。</summary>
    Level,
}

/// <summary>隠し能力が効く役（能力の台帳の掃引で誰に当てるか）。値は投手能力にも同じものが写る（<see cref="Player.WithHidden"/>）。</summary>
public enum HiddenTraitRole { Batter, Pitcher }

/// <summary>
/// 隠し能力1つの定義（設計書25 §2.7）。<b>1能力＝1行</b>で、生成・セーブ・読み込み後の埋め・試合の選手への写し・
/// 再現トークンの指紋・能力の台帳（掃引・読み取りやすさの表）がこの行から回る。
/// </summary>
/// <param name="Id">能力の Id。セーブのキー・能力の台帳の Id・balance-targets.yaml の鍵を兼ねる＝<b>一度出したら変えない</b>。</param>
/// <param name="Label">表の見出し（例 "打者:打球方向のくせ"）。</param>
/// <param name="Role">効く役（掃引で当てる選手）。</param>
/// <param name="Kind">物理量か Lv か。</param>
/// <param name="Entry">解決式が通す効きの入口（物理量は <see cref="AbilityEntry.None"/>）。</param>
/// <param name="Unit">物理量の単位（°・m・%）。Lv は <see cref="AbilityCatalog.LvUnit"/>。</param>
/// <param name="StreamSalt">生成・埋めの乱数の Fork の目印（issue 番号を16進で。例 0x2045）。行ごとに違うこと＝能力を足してもほかの能力の値は動かない。</param>
/// <param name="Step">値を丸める格子（物理量は 0.01 など・Lv は 1）。セーブを短く保つ。</param>
/// <param name="Sigma">生成のばらつき（物理量は単位どおり・Lv は表示Lvの幅）。係数は <c>data/coefficients.yaml</c> の <c>roster:</c> に置き C#既定と揃える（不変条件#4）。</param>
/// <param name="Clip">打ち切り（平均の値から ±）。外は引き直す。</param>
public sealed record HiddenTraitDefinition(
    string Id, string Label, HiddenTraitRole Role, HiddenTraitKind Kind, AbilityEntry Entry, string Unit,
    ulong StreamSalt, double Step,
    Func<RosterCoefficients, double> Sigma, Func<RosterCoefficients, double> Clip)
{
    /// <summary>平均の値（物理量0・Lv は表示の平均）。持っていない選手はこの値で読む。</summary>
    public double Neutral => Kind == HiddenTraitKind.Level ? AbilityScale.AverageDisplay : 0.0;
}

/// <summary>
/// 隠し能力の定義表（親 issue #2043・設計書25 §2.7）。<b>新しい隠し能力はここに1行足す</b>（手順は §2.6・
/// <c>.claude/rules/ability-verification.md</c>）。行を足すだけで、生成（自校 <see cref="ProspectGenerator"/>・相手校
/// <see cref="Nation.StrengthTeamFactory"/>）・セーブ（版数を上げない＝読み込みで欠けた能力だけ決定論的に埋める）・
/// 試合の選手への写し・指紋・能力の台帳（<see cref="AbilityCatalog.All"/>）に載る。解決式の項（平均で0になる形）と
/// 係数（σ・打ち切り）と期待は、その能力の PR が足す。
///
/// <para>投げ方の癖4つ（#1975・<c>DeliveryQuirk</c>）はこの表より前に入った個別の値で、ここには載せない（v59 の移行が動いている）。</para>
/// </summary>
public static class HiddenTraitCatalog
{
    /// <summary>生成の乱数の根の目印（親 issue #2043）。各生成器はこれを自分の streamId に混ぜ、行ごとにさらに <see cref="HiddenTraitDefinition.StreamSalt"/> で Fork する。</summary>
    public const ulong StreamSalt = 0x2043UL;

    /// <summary>
    /// 打球方向のくせ（issue #2045・設計書25 §4.7）: 打球方向の中心のずれ[deg]。＋＝その打者の引っ張り方向
    /// （右打者は三塁側・左打者は一塁側）。<see cref="Match.Batting.ContactModel.BearingDeg"/> の引っ張りの項に足すだけ
    /// （初速・角度は変えない）。生まれつき（伸びない）。
    /// </summary>
    public static readonly HiddenTraitDefinition PullTendency = new(
        "pull_tendency", "打者:打球方向のくせ", HiddenTraitRole.Batter, HiddenTraitKind.Physical, AbilityEntry.None, "°",
        0x2045UL, 0.01, c => c.PullTendencySigmaDeg, c => c.PullTendencyClipDeg);

    /// <summary>
    /// 球の重さ（issue #2055・投手）。%（＋＝重い）。当てられた打球の初速を (1−値/100) 倍する（<see cref="Match.Batting.ContactModel.HeavyBallExitFactor"/>）。
    /// 満初速（Hard／Med／Soft の物差し）・打球角度・方向は変えない＝重い球は Hard% も下がる。今の「球威」（Stuff＝直球の回転数）とは別物。
    /// </summary>
    public static readonly HiddenTraitDefinition HeavyBall = new(
        "pitcher_heavy_ball", "投手:球の重さ", HiddenTraitRole.Pitcher, HiddenTraitKind.Physical, AbilityEntry.None, "%",
        0x2055UL, 0.01, c => c.PitcherHeavyBallSigmaPct, c => c.PitcherHeavyBallClipPct);

    /// <summary>
    /// ゴロ・フライを打たせる（投手・issue #2056）。打たれた打球の角度の中心を、打者の弾道の項の隣で<b>引く</b>
    /// （<see cref="Match.Batting.ContactModel.Resolve"/>）。＋＝ゴロを打たせる（角度が下がる）。単位は°・平均0。
    /// </summary>
    public static readonly HiddenTraitDefinition PitcherGroundball = new(
        "pitcher_groundball", "投手:ゴロを打たせる", HiddenTraitRole.Pitcher, HiddenTraitKind.Physical, AbilityEntry.None, "°",
        0x2056UL, 0.01, c => c.PitcherGroundballSigmaDeg, c => c.PitcherGroundballClipDeg);

    /// <summary>
    /// 攻め・かわし（issue #2061・投手・Lv）。高い＝攻め＝狙いの中心をゾーンの真ん中へ寄せる／低い＝かわし＝四隅へ寄せる
    /// （<see cref="Match.Pitching.PitchSelection.AttackAimShiftSigma"/>）。散らばりの広さは制球のまま。生まれつき（伸びない）。
    /// </summary>
    public static readonly HiddenTraitDefinition PitcherAttack = new(
        "pitcher_attack", "投手:攻め・かわし", HiddenTraitRole.Pitcher, HiddenTraitKind.Level, AbilityEntry.Pitching,
        AbilityCatalog.LvUnit, 0x2061UL, 1.0,
        c => c.PitcherAttackSigmaLv, c => c.PitcherAttackClipLv);

    /// <summary>
    /// 腕の振り（issue #2062・投手・Lv）。高い＝打者が変化球に気づくのが遅い＝変化球のときだけ、ボール球スイングと空振りを上げる
    /// （<see cref="Match.Pitching.ArmDeception"/>・効きの入口 AbilityEffect.Pitching を通す・平均で0）。変化量は変えない。生まれつき（伸びない）。
    /// </summary>
    public static readonly HiddenTraitDefinition PitcherArmDeception = new(
        "pitcher_arm_deception", "投手:腕の振り", HiddenTraitRole.Pitcher, HiddenTraitKind.Level, AbilityEntry.Pitching,
        AbilityCatalog.LvUnit, 0x2062UL, 1.0,
        c => c.PitcherArmDeceptionSigmaLv, c => c.PitcherArmDeceptionClipLv);

    /// <summary>
    /// 回転効率（投手・issue #2054）[%]（＋＝よく曲がる）。変化に使う回転数＝回転数×(1＋値/100)
    /// （<see cref="Match.Pitching.PitchSpinModel.MovementSpin"/>）。<b>記録する回転数（E2・F5）は変えない</b>＝回転数のわりに曲がる・
    /// 曲がらない投手を作る。ストレート（ホップ）と変化球の両方に効く。判定の特徴量の表と観測の弾道（3D）は同じ回転を引く。
    /// </summary>
    public static readonly HiddenTraitDefinition SpinEfficiency = new(
        "pitcher_spin_efficiency", "投手:回転効率", HiddenTraitRole.Pitcher, HiddenTraitKind.Physical, AbilityEntry.None, "%",
        0x2054UL, 0.1, c => c.PitcherSpinEfficiencySigmaPct, c => c.PitcherSpinEfficiencyClipPct);

    /// <summary>
    /// 制球の形（投手・issue #2057・2026-12-06 オーナー承認）: 縦÷横の散らばりの比 r を <b>ln r</b> で持つ（平均0＝r 1.0・
    /// ＋＝縦に散る＝高め・低めに外れやすい／−＝横に散る＝内外に外れやすい）。生成は ln r ~ N(0, ln1.25)、±ln1.5（r 0.67〜1.5）で打ち切り。
    /// 効きは <see cref="Match.Pitching.ControlScatter.Sample(double, double, int, int, Match.Pitching.PitchingCoefficients, Core.IRandomSource, double)"/>
    /// の1か所（σ の広さの平均は制球のまま・四球率が揃うよう補正）。生まれつき（伸びない）。
    /// </summary>
    public static readonly HiddenTraitDefinition ControlShape = new(
        "pitcher_control_shape", "投手:制球の形（縦÷横）", HiddenTraitRole.Pitcher, HiddenTraitKind.Physical, AbilityEntry.None, "ln(縦÷横)",
        0x2057UL, 0.001, c => Math.Log(c.PitcherControlShapeSigmaRatio), c => Math.Log(c.PitcherControlShapeClipRatio));

    /// <summary>定義表（第1陣 #2045 から行が入る）。<b>新しい行は末尾に足す</b>。</summary>
    public static readonly IReadOnlyList<HiddenTraitDefinition> All = new[]
    {
        PullTendency,
        HeavyBall,
        PitcherGroundball,
        PitcherAttack,
        PitcherArmDeception,
        SpinEfficiency,
        ControlShape,
    };

    /// <summary>Id で引く。無ければ null。</summary>
    public static HiddenTraitDefinition? Find(string id) => All.FirstOrDefault(d => d.Id == id);

    /// <summary>
    /// 能力の台帳の1行に直す（掃引・読み取りやすさの表に載せる）。物理量は生成のσを単位に ±2σ を振る
    /// （エクステンションと同じ流儀）。Lv は今の物差しの 20／80（表示へ −Δ）。
    /// </summary>
    public static AbilityDefinition ToAbility(HiddenTraitDefinition d)
    {
        var scope = d.Role == HiddenTraitRole.Pitcher ? AbilityScope.Pitchers : AbilityScope.AllPlayers;
        var covers = new[] { CoverName(d) };
        if (d.Kind == HiddenTraitKind.Level)
            return new AbilityDefinition(d.Id, d.Label, AbilityVisibility.Hidden, scope, d.Entry,
                AbilityCatalog.LowLevel, AbilityCatalog.HighLevel, AbilityCatalog.LvUnit,
                (p, v) => p.WithHidden(p.Hidden.With(d.Id, AbilityCatalog.Disp(v))), covers,
                AbilityCatalog.ExtremeLowLevel, AbilityCatalog.ExtremeHighLevel);
        var sigma = d.Sigma(RosterCoefficients.Default);
        return new AbilityDefinition(d.Id, d.Label, AbilityVisibility.Hidden, scope, AbilityEntry.None,
            -2, 2, AbilityCatalog.SigmaUnit,
            (p, v) => p.WithHidden(p.Hidden.With(d.Id, v * sigma)), covers, -2, 2);
    }

    /// <summary>能力の台帳の <see cref="AbilityDefinition.Covers"/> に書く名前（<c>HiddenTraits.Id</c>）。</summary>
    public static string CoverName(HiddenTraitDefinition d) => $"{nameof(HiddenTraits)}.{d.Id}";
}
