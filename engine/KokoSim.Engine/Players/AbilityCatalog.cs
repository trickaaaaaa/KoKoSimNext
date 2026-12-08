using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Players;

/// <summary>能力を当てる選手の範囲（設計書25 §2.1）。</summary>
public enum AbilityScope { AllPlayers, Catcher, Pitchers, Battery }

/// <summary>画面に数字を出す能力か、成績から読む能力か（設計書24 §13・設計書25 §2.1）。</summary>
public enum AbilityVisibility { Shown, Hidden }

/// <summary>
/// 解決式が読むときに通る効きの入口（不変条件1・設計書21）。
/// <see cref="Phys"/> は物差しの Δ だけ戻して効きの縮小を通さない（精神力）、<see cref="None"/> は物差しの外の量（弾道・性格・km/h・目安球数・調子）。
/// </summary>
public enum AbilityEntry { Batting, Fielding, Arm, Running, Pitching, Phys, None }

/// <summary>
/// 能力1つの定義（設計書25 §2.1）。<paramref name="Low"/>／<paramref name="High"/> は今の物差しの値（Lv なら物理Lv・
/// 掃引の 20/80）で、<paramref name="Apply"/> が表示の物差しへ直して選手に載せる。<paramref name="Covers"/> はこの能力が
/// 書き換えるプロパティ（<c>型名.プロパティ名</c>）＝載せ忘れの検査（AbilityCatalogCoverageTests）が読む。
/// <paramref name="ExtremeLow"/>／<paramref name="ExtremeHigh"/> は極端な値の検査（設計書25 段階5）で当てる値
/// （単位は <paramref name="Low"/>／<paramref name="High"/> と同じ。Lv の能力は表示1／99＝物理 8／106）。
/// </summary>
public sealed record AbilityDefinition(
    string Id, string Label, AbilityVisibility Visibility, AbilityScope Scope, AbilityEntry Entry,
    double Low, double High, string Unit, Func<Player, double, Player> Apply, IReadOnlyList<string> Covers,
    double ExtremeLow, double ExtremeHigh);

/// <summary>
/// 能力の台帳（設計書25 §2.1）。<b>能力1つ＝1行の単一ソース</b>で、能力の掃引（KokoSim.Balance の AbilitySweep）・
/// 期待（balance-targets.yaml の ability_sensitivity）・設計書25 §4 がここの Id で繋がる。
///
/// <para>新しい能力を足したら、ここに1行足す（.claude/rules/ability-verification.md）。
/// <c>Player</c>・<c>PitcherAttributes</c>・<c>PitchSlot</c> の数値のプロパティは、ここの <see cref="AbilityDefinition.Covers"/>
/// か、テスト側の理由つき除外リストのどちらかに載っていないと日常ループが赤くなる。</para>
///
/// <para>台帳に載せるのは「能力」だけ。場面（走力80の走者での盗塁・捕手だけの肩・変化球の本数）と特殊能力の有無は
/// 掃引の側に置く。</para>
/// </summary>
public static class AbilityCatalog
{
    /// <summary>掃引の低い側・高い側・基準（今の物差しの Lv）。</summary>
    public const int LowLevel = 20;
    public const int HighLevel = 80;
    public const int BaseLevel = 50;

    /// <summary>極端な値（設計書25 段階5）。表示1／99 を今の物差しの Lv で書いたもの（8／106）。</summary>
    public const int ExtremeLowLevel = 1 + AbilityScale.Delta;
    public const int ExtremeHighLevel = AbilityScale.PhysMax99;

    /// <summary>物差しの外（弾道・性格）の値域＝1〜99 をそのまま載せる。</summary>
    private const int RawMin = 1;
    private const int RawMax = 99;

    /// <summary>Lv の単位名。</summary>
    public const string LvUnit = "Lv";

    /// <summary>
    /// 今の物差しの Lv（issue #1080）→表示Lv。選手には表示Lv（−Δ）で載せ、試合の入口が +Δ して戻す。
    /// 弾道・性格・km/h は物差しの外なので使わない。
    /// </summary>
    public static int Disp(double v) => (int)v - AbilityScale.Delta;

    /// <summary>投手能力を書き換える。</summary>
    public static Player WithPitching(Player p, Func<PitcherAttributes, PitcherAttributes> f)
        => p with { Pitching = f(p.Pitching) };

    /// <summary>持ち球を1つずつ書き換える。</summary>
    public static IReadOnlyList<PitchSlot> MapRepertoire(PitcherAttributes a, Func<PitchSlot, PitchSlot> f)
        => a.EffectiveRepertoire.Select(f).ToArray();

    /// <summary>性格の効き（C#既定＝実ゲームと同じ）。姿勢の犠打・チャンスの焼き込み値を作る。</summary>
    private static readonly PersonalityCoefficients PersonalityEffect = new();

    private static AbilityDefinition A(string id, string label, AbilityScope scope, AbilityEntry entry,
        Func<Player, double, Player> apply, string[] covers,
        AbilityVisibility visibility = AbilityVisibility.Shown,
        double low = LowLevel, double high = HighLevel, string unit = LvUnit,
        double extremeLow = ExtremeLowLevel, double extremeHigh = ExtremeHighLevel)
        => new(id, label, visibility, scope, entry, low, high, unit, apply, covers, extremeLow, extremeHigh);

    /// <summary>台帳（Id は balance-targets.yaml の ability_sensitivity.abilities の鍵・設計書25 §4 の節と一致）。</summary>
    public static readonly IReadOnlyList<AbilityDefinition> All = Listed()
        // 隠し能力の定義表（親 issue #2043）の行は自動で並ぶ（表に1行足せば掃引・読み取りやすさの表に載る）。
        .Concat(HiddenTraitCatalog.All.Select(HiddenTraitCatalog.ToAbility))
        .ToArray();

    private static AbilityDefinition[] Listed() => new[]
    {
        // ── 打撃（設計書25 §4.1） ──
        A("contact", "ミート", AbilityScope.AllPlayers, AbilityEntry.Batting,
            (p, v) => p with { Contact = Disp(v) }, new[] { "Player.Contact" }),
        A("power", "パワー", AbilityScope.AllPlayers, AbilityEntry.Batting,
            (p, v) => p with { Power = Disp(v) }, new[] { "Player.Power" }),
        A("launch", "弾道", AbilityScope.AllPlayers, AbilityEntry.None,
            (p, v) => p with { LaunchTendency = (int)v }, new[] { "Player.LaunchTendency" }, AbilityVisibility.Hidden,
            extremeLow: RawMin, extremeHigh: RawMax),
        A("discipline", "選球眼", AbilityScope.AllPlayers, AbilityEntry.Batting,
            (p, v) => p with { Discipline = Disp(v) }, new[] { "Player.Discipline" }, AbilityVisibility.Hidden),
        A("bunt", "バント", AbilityScope.AllPlayers, AbilityEntry.Batting,
            (p, v) => p with { Bunt = Disp(v) }, new[] { "Player.Bunt" }),

        // ── 走塁（§4.2） ──
        A("speed", "走力", AbilityScope.AllPlayers, AbilityEntry.Running,
            (p, v) => p with { Speed = Disp(v) }, new[] { "Player.Speed" }),
        A("steal", "盗塁", AbilityScope.AllPlayers, AbilityEntry.Running,
            (p, v) => p with { Steal = Disp(v) }, new[] { "Player.Steal" }, AbilityVisibility.Hidden),   // #2052
        A("baserunning", "走塁", AbilityScope.AllPlayers, AbilityEntry.Running,
            (p, v) => p with { Baserunning = Disp(v) }, new[] { "Player.Baserunning" }),

        // ── 守備（§4.3） ──
        A("arm", "肩", AbilityScope.AllPlayers, AbilityEntry.Arm,
            (p, v) => p with { ArmStrength = Disp(v) }, new[] { "Player.ArmStrength" }),
        A("throw_accuracy", "送球精度", AbilityScope.AllPlayers, AbilityEntry.Fielding,
            (p, v) => p with { ThrowAccuracy = Disp(v) }, new[] { "Player.ThrowAccuracy" }),
        A("fielding", "守備", AbilityScope.AllPlayers, AbilityEntry.Fielding,
            (p, v) => p with { Fielding = Disp(v) }, new[] { "Player.Fielding" }),
        A("catching", "捕球", AbilityScope.AllPlayers, AbilityEntry.Fielding,
            (p, v) => p with { Catching = Disp(v) }, new[] { "Player.Catching" }),

        // ── 精神・調子（§4.6） ──
        A("mental", "精神力", AbilityScope.AllPlayers, AbilityEntry.Phys,
            (p, v) => p with { Mental = Disp(v) }, new[] { "Player.Mental" }),
        A("condition", "調子", AbilityScope.AllPlayers, AbilityEntry.None, (p, v) =>
        {
            var cv = (v - BaseLevel) / 30.0;   // 20→-1（絶不調）／80→+1（絶好調）
            return p with { Condition = FormModel.Quantize(cv), ConditionValue = cv };
        }, new[] { "Player.Condition", "Player.ConditionValue" }, extremeLow: LowLevel, extremeHigh: HighLevel),

        // ── 性格（設計書23 §1・issue #932）。画面には見極めで傾きだけが出る＝数字は見せない ──
        // 統率は主将・伝令でだけ効く値なので単独では振らない（バッテリーの相性の場面で振る）。
        // 素直さ＝伝令の落ち着き、姿勢＝犠打・チャンスの長打（投影時に焼き込む値も一緒に置く）、勤勉さ＝自主成長だけ（試合では効かない）。
        A("receptiveness", "性格:素直さ", AbilityScope.AllPlayers, AbilityEntry.None,
            (p, v) => p with { Receptiveness = (int)v }, new[] { "Player.Receptiveness" }, AbilityVisibility.Hidden,
            extremeLow: RawMin, extremeHigh: RawMax),
        A("diligence", "性格:勤勉さ", AbilityScope.AllPlayers, AbilityEntry.None,
            (p, v) => p with { Diligence = (int)v }, new[] { "Player.Diligence" }, AbilityVisibility.Hidden,
            extremeLow: RawMin, extremeHigh: RawMax),
        A("selflessness", "性格:試合での姿勢（献身）", AbilityScope.AllPlayers, AbilityEntry.None, (p, v) => p with
        {
            Selflessness = (int)v,
            BuntSuccessBonus = PersonalityEffect.BuntSuccessBonus((int)v),
            ChanceHitFactor = PersonalityEffect.ChanceHitFactor((int)v),
        }, new[] { "Player.Selflessness", "Player.BuntSuccessBonus", "Player.ChanceHitFactor" }, AbilityVisibility.Hidden,
            extremeLow: RawMin, extremeHigh: RawMax),

        // ── 捕手（§4.4） ──
        A("catcher_lead", "捕手:リード", AbilityScope.Catcher, AbilityEntry.Pitching,
            (p, v) => p with { Lead = Disp(v) }, new[] { "Player.Lead" }),

        // ── 投手（§4.5） ──
        A("pitcher_velocity", "投手:最速", AbilityScope.Pitchers, AbilityEntry.Pitching,
            (p, v) => WithPitching(p, a => a with { MaxVelocityKmh = v }), new[] { "PitcherAttributes.MaxVelocityKmh" },
            low: 110, high: 150, unit: "km/h",
            // 低い側は表示1（約112km/h）より外の 100km/h（最速の梯子の下端）、高い側は表示99（約165km/h）
            extremeLow: 100, extremeHigh: PitcherAttributes.VelocityKmhFromPhysicalLevel(ExtremeHighLevel)),
        A("pitcher_control", "投手:制球", AbilityScope.Pitchers, AbilityEntry.Pitching,
            (p, v) => WithPitching(p, a => a with { Control = Disp(v) }), new[] { "PitcherAttributes.Control" }),
        A("pitcher_stamina", "投手:スタミナ", AbilityScope.Pitchers, AbilityEntry.None,
            (p, v) => WithPitching(p, a => a with { StaminaPitches = PitcherAttributes.StaminaPitchesFromPhysicalLevel((int)v) }),
            new[] { "PitcherAttributes.StaminaPitches" }),
        A("pitcher_stuff", "投手:球威", AbilityScope.Pitchers, AbilityEntry.Pitching, (p, v) => WithPitching(p, a => a with
        {
            Repertoire = MapRepertoire(a, s => s.Type == PitchType.Fastball ? s with { Power = Disp(v) } : s),
        }), new[] { "PitchSlot.Power" }, AbilityVisibility.Hidden),
        A("pitcher_sharpness", "投手:キレ", AbilityScope.Pitchers, AbilityEntry.Pitching, (p, v) => WithPitching(p, a => a with
        {
            Repertoire = MapRepertoire(a, s => s.Type != PitchType.Fastball ? s with { Sharpness = Disp(v) } : s),
        }), new[] { "PitchSlot.Sharpness" }),

        // ── 隠し能力（§4.7） ──
        // 投手センス（issue #1472）: 配球の選び方・盗塁の読み・牽制。全選手が持つが、効くのはマウンドにいる投手だけ。
        A("pitcher_sense", "投手:投手センス", AbilityScope.Pitchers, AbilityEntry.Pitching,
            (p, v) => p with { PitcherSense = Disp(v) }, new[] { "Player.PitcherSense" }, AbilityVisibility.Hidden),
        // エクステンション（issue #1975）: 投法の中心からのリリースの前後のずれ。物差しの外の物理量＝値は生成のσ単位
        // （±2σ＝生成の打ち切り ±0.30m）。反応球速を d0/(d0−e) 倍する（PitchReaction）。横・回転軸の癖は
        // 結果への経路を作らない（#2078 で見送り・記録のみ）ので台帳に載せない（AbilityCatalogCoverageTests の除外）。
        A("pitcher_extension", "投手:エクステンション", AbilityScope.Pitchers, AbilityEntry.None,
            (p, v) => WithPitching(p, a => a with { ExtensionOffsetM = v * ExtensionSigmaM }),
            new[] { "PitcherAttributes.ExtensionOffsetM" }, AbilityVisibility.Hidden,
            low: -2, high: 2, unit: SigmaUnit, extremeLow: -2, extremeHigh: 2),
        // リリースの高さ（issue #1975 の癖・#2078 で結果への経路）: 投法の中心からの高さのずれ。物差しの外の物理量＝値は生成のσ単位
        // （±2σ＝±0.24m）。空振りの対数オッズに 係数×(−Δ入射角)×着弾の高さ を足す（ReleaseHeight.WhiffLogit）。
        A("pitcher_release_height", "投手:リリースの高さ", AbilityScope.Pitchers, AbilityEntry.None,
            (p, v) => WithPitching(p, a => a with { ReleaseHeightOffsetM = v * ReleaseHeightSigmaM }),
            new[] { "PitcherAttributes.ReleaseHeightOffsetM" }, AbilityVisibility.Hidden,
            low: -2, high: 2, unit: SigmaUnit, extremeLow: -2, extremeHigh: 2),
    };

    /// <summary>生成のσを単位にする能力（物差しの外の物理量の個人差）の単位名。</summary>
    public const string SigmaUnit = "σ";

    /// <summary>エクステンションの1σ[m]（生成の係数・C#既定＝実ゲームと同じ）。</summary>
    public static readonly double ExtensionSigmaM = new Season.RosterCoefficients().QuirkExtensionSigmaM;

    /// <summary>リリースの高さのずれの1σ[m]（生成の係数・C#既定＝実ゲームと同じ）。</summary>
    public static readonly double ReleaseHeightSigmaM = new Season.RosterCoefficients().QuirkReleaseHeightSigmaM;

    /// <summary>Id で引く。無ければ例外（打ち間違いを黙って通さない）。</summary>
    public static AbilityDefinition Get(string id)
        => All.FirstOrDefault(a => a.Id == id)
           ?? throw new ArgumentException($"能力の台帳に無い Id: {id}（使える Id: {string.Join(", ", All.Select(a => a.Id))}）");
}
