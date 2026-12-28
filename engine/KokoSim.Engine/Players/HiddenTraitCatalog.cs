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

/// <summary>
/// 隠し能力が効く役（能力の台帳の掃引で誰に当てるか）。値は投手能力にも同じものが写る（<see cref="Player.WithHidden"/>）。
/// 捕手（issue #2072）は守備で捕手に就いている選手の値だけが効く（掃引も捕手だけに当てる＝<see cref="AbilityScope.Catcher"/>）。
/// </summary>
public enum HiddenTraitRole { Batter, Pitcher, Catcher }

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

    /// <summary>球種ごとの能力（issue #2058）なら、その球種。その球種を投げる球にだけ効き、掃引はその球種を持つ投手で測る。</summary>
    public PitchType? Pitch { get; init; }

    /// <summary>
    /// 決まった球種だけに効く能力（緩急の幅 #2063＝カーブ・チェンジアップ）なら、その球種。鍛える球種だけで伸びる行
    /// （<see cref="HiddenTraitGrowth.FocusedPitchOnly"/>）はこのどれかを選んだ週に伸び、掃引は最初の球種を持つ投手で測る。
    /// null＝<see cref="Pitch"/> の1球種（または球種によらない）。
    /// </summary>
    public IReadOnlyList<PitchType>? Pitches { get; init; }

    /// <summary>効く球種の一覧（<see cref="Pitches"/>、無ければ <see cref="Pitch"/> の1つ）。球種によらない能力は空。</summary>
    public IReadOnlyList<PitchType> TargetPitches
        => Pitches ?? (Pitch is { } p ? new[] { p } : Array.Empty<PitchType>());

    /// <summary>練習で伸びるなら、その伸び方（issue #2058 で土台）。null＝生まれつき（伸びない）。</summary>
    public HiddenTraitGrowth? Growth { get; init; }

    /// <summary>打席に立った実戦経験（公式戦・練習試合・シート打撃）で伸びるなら、その伸び方（issue #2046 で土台）。null＝実戦では伸びない。</summary>
    public HiddenTraitExperienceGrowth? Experience { get; init; }

    /// <summary>
    /// 平均0にそろえる組（守備の内訳 #2071）。同じ組の行はまとめて引き、組の平均を引いてそろえる（<see cref="Season.HiddenTraitSampler"/>）
    /// ＝見える能力が内訳の平均のまま。null＝1行ずつ独立に引く。
    /// </summary>
    public string? ZeroSumGroup { get; init; }
}

/// <summary>
/// 打席に立った実戦経験で伸びる隠し能力の伸び方（issue #2046 で土台・#2047・#2048 も使う予定）。出場1回ぶん（シート打撃は換算した量・
/// <see cref="Season.MatchGrowthModel.ApplyBattingExperience"/>）に <see cref="ExpPerAppearance"/>×成長段階係数の exp を注ぎ、
/// 必要expぶん貯まるごとに値を段（<see cref="HiddenTraitDefinition.Step"/>）ずつ上げる。必要expの物差しはその値（Lv の能力だけ）。
/// <see cref="Max"/> で止まる。乱数は使わない。
/// </summary>
/// <param name="ExpPerAppearance">出場1回ぶんの exp（係数は <c>data/coefficients.yaml</c> の <c>training:</c>）。</param>
/// <param name="Max">値の上限（値そのもの）。</param>
public sealed record HiddenTraitExperienceGrowth(
    Func<TrainingCoefficients, double> ExpPerAppearance, Func<TrainingCoefficients, double> Max);

/// <summary>
/// 練習で伸びる隠し能力の伸び方（issue #2058 で土台・#2044・#2063・#2047 が使う）。<see cref="Menu"/> の練習の主効果の exp
/// （個体差の倍率は <see cref="ExpAs"/> のものを掛ける）× <see cref="Factor"/> を注ぎ、必要expぶん貯まるごとに値を
/// <see cref="HiddenTraitDefinition.Step"/> だけ上げる（<see cref="Season.DevelopmentModel"/>）。必要expの物差しは、
/// Lv の能力ならその値・Lv の差分（物理量）なら <see cref="ExpAs"/> の Lv＋差分。<see cref="Max"/> で止まる。乱数は使わない。
/// </summary>
/// <param name="Menu">exp が入る練習。</param>
/// <param name="ExpAs">個体差の倍率（伸びしろ・伸びやすさ・投手センス）と必要expの物差しを借りる能力。</param>
/// <param name="Factor">主効果の exp に掛ける割合（係数は <c>data/coefficients.yaml</c> の <c>training:</c>）。</param>
/// <param name="Max">値の上限（平均の値からの差ではなく値そのもの）。</param>
/// <param name="FocusedPitchOnly">変化球練習で鍛える球種（<see cref="Season.DevelopingPlayer.BreakingBallFocus"/>）に
/// <see cref="HiddenTraitDefinition.TargetPitches"/> のどれかを選んだ週だけ伸びる。</param>
public sealed record HiddenTraitGrowth(
    TrainingMenu Menu, AbilityKind ExpAs,
    Func<TrainingCoefficients, double> Factor, Func<TrainingCoefficients, double> Max,
    bool FocusedPitchOnly = false);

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

    /// <summary>
    /// 球種ごとの制球（投手・issue #2058・2026-12-07 オーナー決定）: 変化球10種（#3256 で8→10）それぞれが持つ、制球への差分[表示Lv]（平均0・
    /// ＋＝その球種だけ制球がよい）。ストレートは基準0＝行を持たない。その球種の球だけ、σ を出す前の制球（実効・本来の両方）に足す
    /// （<see cref="Match.Pitching.ControlScatter.PitchControl"/>・制球の形 #2057 の比はその後に掛ける）。狙い（配球AI）は変えない。
    /// 変化球練習で鍛える球種に選ぶと副効果で伸びる（キレとは別の係数）。
    /// </summary>
    public static readonly IReadOnlyList<HiddenTraitDefinition> PitchControls = new[]
    {
        PitchType.TwoSeam, PitchType.Cutter, PitchType.Slider, PitchType.Curve,
        PitchType.Fork, PitchType.Changeup, PitchType.Shuuto, PitchType.Sinker,
        PitchType.SlowCurve, PitchType.Sweeper,   // issue #3256（末尾に足す＝ほかの行の乱数の塩は変わらない）
    }.Select((t, i) => new HiddenTraitDefinition(
        "pitcher_pitch_control_" + t.ToString().ToLowerInvariant(), $"投手:球種の制球（{PitchTypeJp(t)}）",
        HiddenTraitRole.Pitcher, HiddenTraitKind.Physical, AbilityEntry.None, "Lv差",
        0x20580UL + (ulong)i, 1.0, c => c.PitcherPitchControlSigmaLv, c => c.PitcherPitchControlClipLv)
    {
        Pitch = t,
        Growth = new HiddenTraitGrowth(TrainingMenu.BreakingBall, AbilityKind.Control,
            c => c.HiddenPitchControlExpFactor, c => c.HiddenPitchControlMaxLv, FocusedPitchOnly: true),
    }).ToArray();

    /// <summary>
    /// スイングスピード（打者・Lv・issue #2044・2026-12-07 オーナー決定）。高い＝バットが速い。効きは2つ（<see cref="Match.Batting.SwingSpeed"/>・
    /// 効きの入口は打撃）: A＝満初速のパワーの項に倍率（強打者ほど効く）・B＝速い球だけコンタクトの質を上げる（差し込まれない・遅い球は変えない）。
    /// 素振りの主効果で伸びる（上限は生成の打ち切りの上側）。特殊能力「速球打ち」を置き換えた。
    /// </summary>
    public static readonly HiddenTraitDefinition SwingSpeed = new(
        "swing_speed", "打者:スイングスピード", HiddenTraitRole.Batter, HiddenTraitKind.Level, AbilityEntry.Batting,
        AbilityCatalog.LvUnit, 0x2044UL, 1.0,
        c => c.BatterSwingSpeedSigmaLv, c => c.BatterSwingSpeedClipLv)
    {
        Growth = new HiddenTraitGrowth(TrainingMenu.SwingPractice, AbilityKind.Power,
            c => c.HiddenSwingSpeedExpFactor, c => c.HiddenSwingSpeedMaxLv),
    };

    /// <summary>
    /// 積極性（打者・Lv・issue #2046・2026-12-07 オーナー決定）。高い＝ストライクを早く振る。効きは2つ（<see cref="Match.Batting.Aggressiveness"/>・
    /// 効きの入口は打撃）: A＝0〜1ストライクのゾーン内のスイング確率に足す・B＝初球のゾーン内の様子見を弱める。ボール球を振る率（選球眼）と
    /// 2ストライク後には効かせない。生まれつき大きめ（σ20）で、打席に立った実戦経験で少しだけ伸びる。特殊能力「初球から振る」を置き換えた。
    /// </summary>
    public static readonly HiddenTraitDefinition Aggressiveness = new(
        "batter_aggressiveness", "打者:積極性", HiddenTraitRole.Batter, HiddenTraitKind.Level, AbilityEntry.Batting,
        AbilityCatalog.LvUnit, 0x2046UL, 1.0,
        c => c.BatterAggressivenessSigmaLv, c => c.BatterAggressivenessClipLv)
    {
        Experience = new HiddenTraitExperienceGrowth(c => c.HiddenAggressivenessExpPerAppearance, c => c.HiddenAggressivenessMaxLv),
    };

    /// <summary>
    /// 緩急への強さ（打者・Lv・issue #2047・2026-12-07 オーナー決定）。高い＝前の球との球速差で崩れにくい。前の球との反応球速の差が生む
    /// 空振り・弱い打球・方向のずれ（<see cref="Match.Batting.SpeedChange"/>・平均の打者にも効く）を縮める。効きの入口は打撃。
    /// 生まれつき大きめ（σ20）で、打席に立った実戦経験で少しだけ伸びる（積極性と同じ形）。
    /// </summary>
    public static readonly HiddenTraitDefinition SpeedChangeResilience = new(
        "batter_speed_change", "打者:緩急への強さ", HiddenTraitRole.Batter, HiddenTraitKind.Level, AbilityEntry.Batting,
        AbilityCatalog.LvUnit, 0x2047UL, 1.0,
        c => c.BatterSpeedChangeSigmaLv, c => c.BatterSpeedChangeClipLv)
    {
        Experience = new HiddenTraitExperienceGrowth(c => c.HiddenSpeedChangeExpPerAppearance, c => c.HiddenSpeedChangeMaxLv),
    };

    /// <summary>
    /// 緩急の幅（投手・Lv・issue #2063・2026-12-07 オーナー決定）。高い＝カーブとチェンジアップをストレートよりもっと遅く投げられる
    /// （<see cref="Match.Pitching.SpeedSpread"/>・球速比を動かす・下限で止める・フォークは入れない）。効きの入口は投球。
    /// 変化球練習でカーブかチェンジアップを鍛える球種に選んだ週の副効果で少し伸びる（キレとは別の係数）。
    /// </summary>
    public static readonly HiddenTraitDefinition SpeedSpread = new(
        "pitcher_speed_spread", "投手:緩急の幅", HiddenTraitRole.Pitcher, HiddenTraitKind.Level, AbilityEntry.Pitching,
        AbilityCatalog.LvUnit, 0x2063UL, 1.0,
        c => c.PitcherSpeedSpreadSigmaLv, c => c.PitcherSpeedSpreadClipLv)
    {
        Pitches = new[] { PitchType.Curve, PitchType.Changeup },
        Growth = new HiddenTraitGrowth(TrainingMenu.BreakingBall, AbilityKind.Control,
            c => c.HiddenSpeedSpreadExpFactor, c => c.HiddenSpeedSpreadMaxLv, FocusedPitchOnly: true),
    };

    /// <summary>
    /// 連投耐性（投手・issue #2060・2026-12-08 オーナー決定）[日]（＋＝戻りやすい）。登板間の回復
    /// （<see cref="Nation.Tournaments.PitchRecoveryLookup.BuildFor"/>）で、前の登板からの休養日数にこの日数を足して数える
    /// （中1日でも＋1.5なら中2.5日ぶん戻っている）。戻りきっていない投手は、試合開始時（初登板）から疲れを溜めた状態で始める
    /// （<see cref="Match.Game.TeamState.RecoveryDeficitPitches"/>）＝スタミナバーと実際の球の落ち方が同じ量だけ欠ける。
    /// 大会の外の試合（台帳が無い）・十分に休んだ投手には効かない。生まれつき（伸びない）。
    /// </summary>
    public static readonly HiddenTraitDefinition PitcherRecovery = new(
        "pitcher_recovery", "投手:連投耐性", HiddenTraitRole.Pitcher, HiddenTraitKind.Physical, AbilityEntry.None, "日",
        0x2060UL, 0.1, c => c.PitcherRecoverySigmaDays, c => c.PitcherRecoveryClipDays);

    /// <summary>
    /// 変化球対応（打者・Lv・issue #2048・2026-12-09 オーナー決定「案A」）。高い＝変化球の変化量に付いていける＝
    /// 変化球のときだけ、ボール球スイングと空振りを下げる（<see cref="Match.Batting.BatterCurveballAdjustment"/>・
    /// 効きの入口 AbilityEffect.Batting を通す・平均で0）。腕の振り（#2062・投手）と対（符号だけ逆）。
    /// 特殊能力「変化球打ち」を置き換えた。実戦の出場とシート打撃で少しだけ伸びる（2026-12-04 決定・#2067）。
    /// </summary>
    public static readonly HiddenTraitDefinition BatterCurveballAdjustment = new(
        "batter_curveball_adjustment", "打者:変化球対応", HiddenTraitRole.Batter, HiddenTraitKind.Level, AbilityEntry.Batting,
        AbilityCatalog.LvUnit, 0x2048UL, 1.0,
        c => c.BatterCurveballAdjustmentSigmaLv, c => c.BatterCurveballAdjustmentClipLv)
    {
        Experience = new HiddenTraitExperienceGrowth(c => c.HiddenCurveballAdjustmentExpPerAppearance, c => c.HiddenCurveballAdjustmentMaxLv),
    };

    /// <summary>
    /// 縦横の得手（打者・issue #2051・2026-12-10 オーナー決定「符号つき1行」）。＋＝縦に落ちる球（カーブ・フォーク・チェンジアップ・シンカー）に強く
    /// 横に曲がる球（ツーシーム・カット・スライダー・シュート）に弱い／−＝逆。縦の球にはその値、横の球には符号を逆にした値を、
    /// 変化球対応（<see cref="BatterCurveballAdjustment"/>）の Lv に足してから効きの入口を通す＝同じ2経路（ボール球スイング・空振り）に効く。
    /// ストレートには効かない。生まれつき（伸びない）。
    /// </summary>
    public static readonly HiddenTraitDefinition BatterVerticalBreaking = new(
        "batter_vertical_breaking", "打者:縦横の得手", HiddenTraitRole.Batter, HiddenTraitKind.Physical, AbilityEntry.None, "Lv差",
        0x2051UL, 1.0, c => c.BatterVerticalBreakingSigmaLv, c => c.BatterVerticalBreakingClipLv);

    /// <summary>
    /// 左右対応（打者・issue #2050・2026-12-10 オーナー決定）。コンタクトの質（品質）の加算の大きさ。＋＝同じ側の投手（右打者に右投手・
    /// 左打者に左投手）でも打球が弱くならない／−＝同じ側の投手に弱い。投手の投げ手が打者の打席側（スイッチは解決済みの側＝常に反対側）と
    /// 同じ球だけ、値をそのまま品質に足す（<see cref="Match.Batting.SameSidePitcher"/>）＝反対側の投手と平均（0）の打者は今と同じ。
    /// 空振り・スイング判断には効かせない。生まれつき（伸びない）。
    /// </summary>
    public static readonly HiddenTraitDefinition BatterSameSidePitcher = new(
        "batter_same_side_pitcher", "打者:左右対応（同じ側の投手）", HiddenTraitRole.Batter, HiddenTraitKind.Physical, AbilityEntry.None, "品質",
        0x2050UL, 0.001, c => c.BatterSameSidePitcherSigma, c => c.BatterSameSidePitcherClip);

    /// <summary>
    /// 左右の得意・苦手（投手・Lv・issue #2073・2026-12-09 オーナー決定）。高い＝同じ側の打者（右投手に右打者・左投手に左打者）から
    /// 空振りを多く取る／低い＝同じ側の打者に当てられやすい。打者の打席側（スイッチは解決済みの側＝常に反対側）が投げ手と同じ球だけ、
    /// 空振りの対数オッズに足す（<see cref="Match.Pitching.PitcherPlatoon"/>・効きの入口 AbilityEffect.Pitching を通す・平均で0）。
    /// 反対側の打者と平均の投手は今と同じ。横手の見慣れなさ（投法で決まる平均の上乗せ）とは別物で足し算。生まれつき（伸びない）。
    /// </summary>
    public static readonly HiddenTraitDefinition PitcherPlatoon = new(
        "pitcher_platoon", "投手:左右の得意・苦手（同じ側の打者）", HiddenTraitRole.Pitcher, HiddenTraitKind.Level, AbilityEntry.Pitching,
        AbilityCatalog.LvUnit, 0x2073UL, 1.0,
        c => c.PitcherPlatoonSigmaLv, c => c.PitcherPlatoonClipLv);

    /// <summary>
    /// フレーミング（捕手・issue #2072・2026-12-10 オーナー決定）[logit]（＋＝際どい球をストライクにしてもらえる）。見送った球のうち
    /// ゾーンの縁から ±帯（5cm）の球だけ、ストライクと判定される対数オッズに値をそのまま足す（<see cref="Match.AtBat.UmpireCall"/>）。
    /// 帯の外の球・振った球には効かない。守備で捕手に就いている選手の値だけを読む（ほかの守備位置では効かない）。平均（0）の捕手は、
    /// 帯の中でも平均の判定が旧コード（機械判定）とそろう（カウントごとの補正で合わせた）。生まれつき（伸びない）。
    /// </summary>
    public static readonly HiddenTraitDefinition CatcherFraming = new(
        "catcher_framing", "捕手:フレーミング", HiddenTraitRole.Catcher, HiddenTraitKind.Physical, AbilityEntry.None, "logit",
        0x2072UL, 0.01, c => c.CatcherFramingSigmaLogit, c => c.CatcherFramingClipLogit);

    /// <summary>守備の内訳（issue #2071）の組の名前（<see cref="HiddenTraitDefinition.ZeroSumGroup"/>）。</summary>
    public const string FieldingBreakdownGroup = "fielding_breakdown";

    /// <summary>
    /// コースの得意・内外（打者・issue #2049・2026-12-09 オーナー決定）。コンタクトの質（品質）の加算の大きさ。＋＝内角が得意
    /// （内角の球を強く打ち返し、外角の球は弱い）。到達位置の横の比（打者の内角側の縁で＋1・外角側の縁で−1・外は±1で打ち切り）を
    /// 掛けて品質に足す（<see cref="Match.Batting.ZonePreference"/>）＝真ん中の球と平均（0）の打者は今と同じ。空振り・スイング判断には効かせない。
    /// 生まれつき（伸びない）。
    /// </summary>
    public static readonly HiddenTraitDefinition BatterZoneSide = new(
        "batter_zone_side", "打者:コースの得意（内外）", HiddenTraitRole.Batter, HiddenTraitKind.Physical, AbilityEntry.None, "品質",
        0x20490UL, 0.001, c => c.BatterZoneSideSigma, c => c.BatterZoneSideClip);

    /// <summary>
    /// コースの得意・高低（打者・issue #2049・2026-12-09 オーナー決定）。＋＝高めが得意。到達位置の縦の比（ゾーンの上端で＋1・下端で−1・
    /// 外は±1で打ち切り）を掛けて品質に足す。内外（<see cref="BatterZoneSide"/>）と同じ形。生まれつき（伸びない）。
    /// </summary>
    public static readonly HiddenTraitDefinition BatterZoneHeight = new(
        "batter_zone_height", "打者:コースの得意（高低）", HiddenTraitRole.Batter, HiddenTraitKind.Physical, AbilityEntry.None, "品質",
        0x20491UL, 0.001, c => c.BatterZoneHeightSigma, c => c.BatterZoneHeightClip);

    private static HiddenTraitDefinition FieldingPart(string id, string label, ulong salt) => new(
        id, label, HiddenTraitRole.Batter, HiddenTraitKind.Physical, AbilityEntry.None, "Lv差",
        salt, 1.0, c => c.FieldingBreakdownSigmaLv, c => c.FieldingBreakdownClipLv)
    {
        ZeroSumGroup = FieldingBreakdownGroup,
    };

    /// <summary>
    /// 守備の内訳・一歩目（issue #2071・2026-12-08 オーナー決定）: 見える守備からの差[表示Lv]。反応の遅れ
    /// （<see cref="FielderAttributes.ReactionDelaySeconds"/>＝ゴロ・フライ・バントの到達・ファウルの追い・絵の出足）にだけ効く。
    /// 3つの内訳は平均0にそろえる（見える守備＝内訳の平均）。生まれつき（伸びない）。
    /// </summary>
    public static readonly HiddenTraitDefinition FieldingFirstStep = FieldingPart("fielding_first_step", "野手:一歩目", 0x20710UL);

    /// <summary>
    /// 守備の内訳・打球判断（issue #2071）: 見える守備からの差[表示Lv]。フライの走路取り（<see cref="Match.Fielding.FieldingResolver"/> の
    /// 走れる時間・守備50未満でも削る＝#740 の見直し）と、内野の横の守備範囲（<see cref="FielderAttributes.InfielderFieldingRadiusM"/>）に効く。
    /// </summary>
    public static readonly HiddenTraitDefinition FieldingRoute = FieldingPart("fielding_route", "野手:打球判断", 0x20711UL);

    /// <summary>
    /// 守備の内訳・握り替え（issue #2071）: 見える守備からの差[表示Lv]。捕ってから投げるまで（<see cref="FielderAttributes.TransferFactor"/>＝
    /// 内野の送球・外野の返球・併殺・飛び出しの帰塁送球・捕手の盗塁と本塁の送球）に効く。もたつき・お手玉は見える守備のまま。
    /// </summary>
    public static readonly HiddenTraitDefinition FieldingTransfer = FieldingPart("fielding_transfer", "野手:握り替え", 0x20712UL);

    /// <summary>その球種の制球の差分の行。ストレート（基準）は null。</summary>
    public static HiddenTraitDefinition? PitchControlOf(PitchType type)
    {
        foreach (var d in PitchControls) if (d.Pitch == type) return d;
        return null;
    }

    private static string PitchTypeJp(PitchType t) => t switch
    {
        PitchType.TwoSeam => "ツーシーム", PitchType.Cutter => "カットボール", PitchType.Slider => "スライダー",
        PitchType.Curve => "カーブ", PitchType.Fork => "フォーク", PitchType.Changeup => "チェンジアップ",
        PitchType.Shuuto => "シュート", PitchType.Sinker => "シンカー",
        PitchType.SlowCurve => "スローカーブ", PitchType.Sweeper => "スイーパー", _ => t.ToString(),
    };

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
    }.Concat(PitchControls.Take(OriginalPitchControlCount)).Append(SwingSpeed).Append(Aggressiveness).Append(SpeedChangeResilience).Append(SpeedSpread).Append(PitcherRecovery)
      .Append(FieldingFirstStep).Append(FieldingRoute).Append(FieldingTransfer).Append(BatterCurveballAdjustment)
      .Append(BatterZoneSide).Append(BatterZoneHeight).Append(BatterVerticalBreaking).Append(BatterSameSidePitcher).Append(PitcherPlatoon)
      .Append(CatcherFraming)
      // スローカーブ・スイーパーの球種の制球（issue #3256）は末尾に置く（途中に入れると台帳の並びがずれ、決定論の varied カードが変わる）。
      .Concat(PitchControls.Skip(OriginalPitchControlCount)).ToArray();

    /// <summary>#3256 の前からあった球種の制球の行数（8・<see cref="All"/> の途中に並ぶ分）。</summary>
    private const int OriginalPitchControlCount = 8;

    /// <summary>Id で引く。無ければ null。</summary>
    public static HiddenTraitDefinition? Find(string id) => All.FirstOrDefault(d => d.Id == id);

    /// <summary>
    /// 能力の台帳の1行に直す（掃引・読み取りやすさの表に載せる）。物理量は生成のσを単位に ±2σ を振る
    /// （エクステンションと同じ流儀）。Lv は今の物差しの 20／80（表示へ −Δ）。
    /// 極端な値の高い側は表示99。ただし練習で伸びる Lv の能力は、練習で届く上限（<see cref="HiddenTraitGrowth.Max"/>）が99より低ければそこで止める
    /// （実際には届かない値で検査しない。スイングスピードは上限90＝issue #2044 で、99 だと全能力同時の得点が健全範囲を外れた）。
    /// 生まれつき（練習でも実戦でも伸びない）の Lv の能力は、同じ考え方で生成の打ち切り（平均±<see cref="HiddenTraitDefinition.Clip"/>）を
    /// 極端な値にする（<see cref="ExtremeLowLevel"/>・<see cref="ExtremeHighLevel"/>・2026-12-11 オーナー決定・issue #2073）。
    /// 物理量の能力は ±2σ のまま（打ち切りは ±2σ か、それより内側＝掃引の ±2σ より外には生成で届かない。制球の形だけ ±1.8σ で、掃引の外に出せないので ±2σ に置く）。
    /// </summary>
    public static AbilityDefinition ToAbility(HiddenTraitDefinition d)
    {
        var scope = d.Role switch
        {
            HiddenTraitRole.Pitcher => AbilityScope.Pitchers,
            HiddenTraitRole.Catcher => AbilityScope.Catcher,
            _ => AbilityScope.AllPlayers,
        };
        var covers = new[] { CoverName(d) };
        if (d.Kind == HiddenTraitKind.Level)
            return new AbilityDefinition(d.Id, d.Label, AbilityVisibility.Hidden, scope, d.Entry,
                AbilityCatalog.LowLevel, AbilityCatalog.HighLevel, AbilityCatalog.LvUnit,
                (p, v) => { var q = Throwing(p, FirstPitch(d)); return q.WithHidden(q.Hidden.With(d.Id, AbilityCatalog.Disp(v))); }, covers,
                ExtremeLowLevel(d), ExtremeHighLevel(d));
        var sigma = d.Sigma(RosterCoefficients.Default);
        return new AbilityDefinition(d.Id, d.Label, AbilityVisibility.Hidden, scope, AbilityEntry.None,
            -2, 2, AbilityCatalog.SigmaUnit,
            (p, v) => { var q = Throwing(p, FirstPitch(d)); return q.WithHidden(q.Hidden.With(d.Id, v * sigma)); }, covers, -2, 2);
    }

    /// <summary>
    /// Lv の能力の極端な値の高い側[今の物差し]。練習・実戦で伸びる能力は表示99か届く上限（既定の係数）の低い方。
    /// 生まれつきの能力は、生成で届く上限（平均＋打ち切り）と表示99の低い方（2026-12-11 オーナー決定・issue #2073）。
    /// どちらも掃引の高い側（80）より内側にはしない（極端な値は掃引の外＝<c>AbilityExtremeTests</c> が見張る）。
    /// </summary>
    internal static double ExtremeHighLevel(HiddenTraitDefinition d)
    {
        var c = new TrainingCoefficients();
        var max = d.Growth?.Max(c) ?? d.Experience?.Max(c);
        if (max is { } m) return Math.Min(AbilityCatalog.ExtremeHighLevel, AbilityScale.Phys(m));
        var reach = AbilityScale.Phys(d.Neutral + d.Clip(RosterCoefficients.Default));
        return Math.Max(AbilityCatalog.HighLevel, Math.Min(AbilityCatalog.ExtremeHighLevel, reach));
    }

    /// <summary>
    /// Lv の能力の極端な値の低い側[今の物差し]。練習・実戦で伸びる能力は表示1（伸びる能力は生成より下がらないが、低い側は今までどおり）。
    /// 生まれつきの能力は、生成で届く下限（平均−打ち切り）と表示1の高い方（高い側と対称・issue #2073）。掃引の低い側（20）より内側にはしない。
    /// </summary>
    internal static double ExtremeLowLevel(HiddenTraitDefinition d)
    {
        if (d.Growth is not null || d.Experience is not null) return AbilityCatalog.ExtremeLowLevel;
        var reach = AbilityScale.Phys(d.Neutral - d.Clip(RosterCoefficients.Default));
        return Math.Min(AbilityCatalog.LowLevel, Math.Max(AbilityCatalog.ExtremeLowLevel, reach));
    }

    /// <summary>掃引で使う球種（対象球種の先頭。無ければ null）。</summary>
    private static PitchType? FirstPitch(HiddenTraitDefinition d) => d.TargetPitches.Count > 0 ? d.TargetPitches[0] : null;

    /// <summary>
    /// 球種ごとの能力（issue #2058）を掃引で測るために、投手がその球種を投げるようにする（持っていなければ最後の変化球を
    /// その球種に替える＝球の強さはそのまま）。低い側・高い側の両方に同じように掛かるので差は能力の効きだけ。
    /// </summary>
    private static Player Throwing(Player p, PitchType? pitch)
    {
        if (pitch is not { } t || p.Pitching is not { } a) return p;
        var rep = a.EffectiveRepertoire;
        if (rep.Any(s => s.Type == t)) return p;
        var last = -1;
        for (var i = 0; i < rep.Count; i++) if (rep[i].Type != PitchType.Fastball) last = i;
        if (last < 0) return p;
        var swapped = rep.Select((s, i) => i == last ? s with { Type = t } : s).ToArray();
        return AbilityCatalog.WithPitching(p, x => x with { Repertoire = swapped });
    }

    /// <summary>能力の台帳の <see cref="AbilityDefinition.Covers"/> に書く名前（<c>HiddenTraits.Id</c>）。</summary>
    public static string CoverName(HiddenTraitDefinition d) => $"{nameof(HiddenTraits)}.{d.Id}";
}
