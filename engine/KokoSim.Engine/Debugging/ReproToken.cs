using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Debugging;

/// <summary>
/// 再現トークン（設計書17 §3.3, F0）。「この試合のこの場面」を1本の文字列で指す。
///
/// <code>k1:&lt;rngStateHex&gt;:&lt;pa&gt;:&lt;pitch&gt;:&lt;fixtureFp(8桁)&gt;</code>
///
/// <para>トークンだけでは選手データまでは復元できない。よって対戦カード指紋（<see cref="FixtureFingerprint"/>）を
/// 併記し、貼り付け時に照合する。不一致なら「別のロスターです」と<b>警告する</b>のが本設計の要点で、
/// 黙って別の試合を再生してはならない（<see cref="Verify"/>）。</para>
/// </summary>
public readonly record struct ReproToken(
    ulong[] RngState, int PlateAppearance, int Pitch, string FixtureFingerprint)
{
    /// <summary>トークンのバージョン接頭辞。書式を変えたら上げる（旧トークンは解釈を拒否する）。</summary>
    public const string Version = "k1";

    /// <summary>対戦カード指紋の桁数（SHA256 先頭）。</summary>
    public const int FingerprintLength = 8;

    public override string ToString()
    {
        var sb = new StringBuilder(Version).Append(':');
        foreach (var w in RngState) sb.Append(w.ToString("x16", CultureInfo.InvariantCulture));
        sb.Append(':').Append(PlateAppearance.ToString(CultureInfo.InvariantCulture));
        sb.Append(':').Append(Pitch.ToString(CultureInfo.InvariantCulture));
        sb.Append(':').Append(FixtureFingerprint);
        return sb.ToString();
    }

    /// <summary>文字列からトークンを解釈する。書式違反・バージョン違いは false（例外を投げない）。</summary>
    public static bool TryParse(string? text, out ReproToken token)
    {
        token = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text!.Trim().Split(':');
        if (parts.Length != 5) return false;
        if (parts[0] != Version) return false;

        var hex = parts[1];
        if (hex.Length == 0 || hex.Length % 16 != 0) return false;
        var words = new ulong[hex.Length / 16];
        for (var i = 0; i < words.Length; i++)
        {
            if (!ulong.TryParse(hex.Substring(i * 16, 16), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out words[i])) return false;
        }
        if (words.Length != 4 && words.Length != Core.Xoshiro256Random.StateWords) return false;

        if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pa) || pa < 0) return false;
        if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pitch) || pitch < 0) return false;
        if (parts[4].Length != FingerprintLength) return false;

        token = new ReproToken(words, pa, pitch, parts[4]);
        return true;
    }

    /// <summary>このトークンから中断保存状態を組む（<see cref="GameReplay.Restore"/> にそのまま渡せる）。</summary>
    public GameSaveState ToSaveState(IReadOnlyList<GameDecision>? decisions = null) => new(0UL, PlateAppearance)
    {
        RngState = RngState,
        ConfirmedPitchesInCurrentPa = Pitch,
        Decisions = decisions ?? Array.Empty<GameDecision>(),
    };

    /// <summary>
    /// 現在の対戦カードとトークンの指紋が一致するか。false のとき呼び出し側は<b>必ず警告を出す</b>
    /// （設計書17 §3.3「黙って違う試合を再生しない」）。
    /// </summary>
    public bool Verify(Team away, Team home, GameContext ctx, ScenarioStart? scenario = null)
        => FixtureFingerprint == Fingerprint(away, home, ctx, scenario);

    /// <summary>
    /// 対戦カード指紋: 両校名・全選手の同一性・主要ルール・球場寸法の SHA256 先頭
    /// <see cref="FingerprintLength"/> 桁。<b>係数の細部までは含めない</b>（含めると係数調整のたびに
    /// 過去トークンが全滅して再現の役に立たなくなる）。「別のロスター／別の球場を掴んでいないか」の検出が目的。
    ///
    /// <para>場面ジャンプで始めた試合は開始局面（<paramref name="scenario"/>）も含める（issue #1285）。含めないと
    /// 「1回表から始まる試合」のトークンと同じ指紋になり、照合が通ったまま別の場面を再生してしまう。
    /// 通常の試合（null）は従来と1バイトも変わらない＝既存トークンは無効にならない。</para>
    /// </summary>
    public static string Fingerprint(Team away, Team home, GameContext ctx, ScenarioStart? scenario = null)
    {
        var sb = new StringBuilder();
        AppendTeam(sb, away);
        AppendTeam(sb, home);
        var c = CultureInfo.InvariantCulture;
        sb.Append("rules|").Append(ctx.RegulationInnings.ToString(c)).Append('|')
          .Append(ctx.MaxInnings.ToString(c)).Append('|')
          .Append(ctx.MercyRuleEnabled ? '1' : '0').Append('|')
          .Append(ctx.TieBreakEnabled ? '1' : '0').Append('|')
          .Append(ctx.TieBreakStartInning.ToString(c)).Append('|')
          .Append(ctx.WeeklyPitchLimit.ToString(c)).Append('\n');
        sb.Append("field|").Append(ctx.Field.LeftFenceM.ToString("F2", c)).Append('|')
          .Append(ctx.Field.CenterFenceM.ToString("F2", c)).Append('|')
          .Append(ctx.Field.RightFenceM.ToString("F2", c)).Append('|')
          .Append(ctx.Field.FenceHeightM.ToString("F2", c)).Append('\n');
        // 後から足した試合設定（issue #2556）。既定値のときは何も足さない＝既定だけの対戦カードの指紋は1バイトも変わらない。
        // 天候（気温・雨）・プレッシャー段階・引退試合・試合ごとの塩・風の向きの偏り・屋内は、どれも試合結果を動かす。
        var ext = new StringBuilder();
        if (ctx.Weather is { } weather) ext.Append("w:").Append(CoefficientFingerprint.OfValue(weather, 16)).Append(',');
        if (ctx.PressureStageBonus != 0) ext.Append("ps:").Append(ctx.PressureStageBonus.ToString(c)).Append(',');
        if (ctx.RetirementOnLine) ext.Append("rl,");
        if (ctx.MatchSalt != 0UL) ext.Append("ms:").Append(ctx.MatchSalt.ToString(c)).Append(',');
        if (ctx.Field.WindBiasBearingDeg is { } bearing) ext.Append("wb:").Append(bearing.ToString("F2", c)).Append(',');
        if (ctx.Field.Indoor) ext.Append("in,");
        if (ext.Length > 0) sb.Append("rules2|").Append(ext).Append('\n');
        if (scenario is not null) sb.Append("scenario|").Append(scenario).Append('\n');

        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
        var hex = new StringBuilder(FingerprintLength);
        for (var i = 0; i < FingerprintLength / 2; i++) hex.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
        return hex.ToString();
    }

    private static void AppendTeam(StringBuilder sb, Team t)
    {
        sb.Append("team|").Append(t.Name).Append('|').Append(t.PitcherSlot).Append('|').Append(t.DhSlot).Append('\n');
        foreach (var p in t.BattingOrder) AppendPlayer(sb, "o", p);
        if (t.StartingPitcher is { } sp) AppendPlayer(sb, "sp", sp);
        // 控えは1本の名簿（issue #381）。旧 "bp"/"bn" の2タグを "rs" へ統合したので、
        // 本変更をまたぐ再現トークンは指紋不一致になる＝警告して再生しない（設計書17 §3.3 の想定どおり）。
        foreach (var p in t.Reserves) AppendPlayer(sb, "rs", p);
        AppendTeamExtras(sb, t);
    }

    /// <summary>
    /// 後から足したチーム設定（issue #2556）。既定値のときは何も足さない＝既定だけの対戦カードの指紋は変わらない。
    /// <b>入れないと決めたもの</b>: <c>Tactics</c>（采配の頭脳。敵AIは再生側が ReplayBrainSpec から組み直し、
    /// 自校は決定列で再現するので、対戦カードの同一性ではない）・<c>BenchEntry</c>/<c>UsesDh</c>（導出）。
    /// </summary>
    private static void AppendTeamExtras(StringBuilder sb, Team t)
    {
        var c = CultureInfo.InvariantCulture;
        var ext = new StringBuilder();
        if (t.Captain is { } cap) ext.Append("cap:").Append(cap.SourceId?.ToString(c) ?? cap.Name).Append(',');
        if (t.ManagerTacticalSense is { } ts) ext.Append("ts:").Append(ts.ToString(c)).Append(',');
        if (t.RelieveMarginFactor != 1.0) ext.Append("rm:").Append(t.RelieveMarginFactor.ToString("R", c)).Append(',');
        if (t.MomentumLevel != 0) ext.Append("mo:").Append(t.MomentumLevel.ToString(c)).Append(',');
        if (t.SchoolStrength is { } ss) ext.Append("ss:").Append(ss.ToString("R", c)).Append(',');
        if (t.Morale is { } mr) ext.Append("mr:").Append(mr.ToString("R", c)).Append(',');
        if (t.ExtraPressure != 0) ext.Append("xp:").Append(t.ExtraPressure.ToString(c)).Append(',');
        if (t.CohesionDelta != 0.0) ext.Append("cd:").Append(t.CohesionDelta.ToString("R", c)).Append(',');
        if (t.BatteryInnings is { Count: > 0 } bi)
        {
            ext.Append("bi:");
            foreach (var kv in bi.OrderBy(k => k.Key.PitcherId).ThenBy(k => k.Key.CatcherId))
                ext.Append(kv.Key.PitcherId.ToString(c)).Append('-').Append(kv.Key.CatcherId.ToString(c))
                   .Append('=').Append(kv.Value.ToString("R", c)).Append(';');
            ext.Append(',');
        }
        if (t.PromiseGuard is { IsEmpty: false } g)
        {
            ext.Append("pg:");
            foreach (var ids in new[] { g.NoPinchHitForIds, g.NoBuntIds, g.NoEntryIds, g.NoPitchIds })
                ext.Append(string.Join("/", ids.OrderBy(i => i))).Append('~');
            ext.Append(',');
        }
        if (ext.Length > 0) sb.Append("tx|").Append(ext).Append('\n');
    }

    private static void AppendPlayer(StringBuilder sb, string tag, Player p)
    {
        var c = CultureInfo.InvariantCulture;
        sb.Append(tag).Append('|').Append(p.Name).Append('|')
          .Append(p.SourceId?.ToString(c) ?? "-").Append('|').Append(p.UniformNumber.ToString(c)).Append('|')
          .Append(p.Position).Append('|')
          .Append(p.Contact.ToString(c)).Append(',').Append(p.Power.ToString(c)).Append(',')
          .Append(p.LaunchTendency.ToString(c)).Append(',').Append(p.Discipline.ToString(c)).Append(',')
          .Append(p.Speed.ToString(c)).Append(',').Append(p.ArmStrength.ToString(c)).Append(',')
          .Append(p.Fielding.ToString(c)).Append(',').Append(p.Catching.ToString(c)).Append(',')
          .Append(p.Mental.ToString(c)).Append('|');
        // 送球精度・捕手リード・走塁系3能力・利き手・特殊能力も試合結果を動かす＝指紋に入れる。
        // 入れないと、これらだけ育った後のトークンが照合を通って黙って別の試合を再生する（設計書17 §3.3）。
        // 本追加をまたぐ旧トークンは指紋不一致＝警告して再生しない。
        sb.Append(p.ThrowAccuracy.ToString(c)).Append(',').Append(p.Lead.ToString(c)).Append(',')
          .Append(p.Bunt.ToString(c)).Append(',').Append(p.Steal.ToString(c)).Append(',')
          .Append(p.Baserunning.ToString(c)).Append(',')
          .Append(p.Throws).Append(',').Append(p.Bats).Append('|');
        AppendSkills(sb, p.Skills);
        // 投手能力は全選手が持つ（#381）＝有無で分岐しない。旧トークンは野手の欄が空だったので指紋は変わる。
        var pit = p.Pitching;
        sb.Append(pit.MaxVelocityKmh.ToString("F1", c)).Append(',')
          .Append(pit.Control.ToString(c)).Append(',')
          .Append(pit.StaminaPitches.ToString("F0", c)).Append(',')
          .Append(pit.PitchRank.ToString(c)).Append(',').Append(pit.Style).Append('|');
        foreach (var slot in pit.EffectiveRepertoire)
            sb.Append(slot.Type).Append(':').Append(slot.Power.ToString(c)).Append(':').Append(slot.Sharpness.ToString(c)).Append(';');
        // 投げ方の癖（issue #1975）も試合結果を動かす（エクステンション）＝指紋に入れる。癖が全部0の選手は何も足さない
        // ＝癖を持たない対戦カード（手で作ったチーム・癖の生成より前のトークン）の指紋は1バイトも変わらない。
        if (pit.SpinTiltQuirkDeg != 0.0 || pit.ReleaseHeightOffsetM != 0.0
            || pit.ReleaseSideOffsetM != 0.0 || pit.ExtensionOffsetM != 0.0)
            sb.Append("|q:").Append(pit.SpinTiltQuirkDeg.ToString("F2", c)).Append(',')
              .Append(pit.ReleaseHeightOffsetM.ToString("F3", c)).Append(',')
              .Append(pit.ReleaseSideOffsetM.ToString("F3", c)).Append(',')
              .Append(pit.ExtensionOffsetM.ToString("F3", c));
        // 隠し能力（親 issue #2043）も試合結果を動かしうる＝指紋に入れる。持っていない選手は何も足さない
        // ＝隠し能力の無い対戦カード（手で作ったチーム・表より前のトークン）の指紋は1バイトも変わらない。
        if (p.Hidden.Count > 0) sb.Append("|h:").Append(p.Hidden.ToFingerprint());
        // 後から足した項目（issue #2556）: 投手センス・調子・対左経験・バント/チャンスの癖・性格の軸・怪我。
        // 既定値の選手は何も足さない＝既定だけの対戦カード（手で組んだチーム・古いトークン）の指紋は変わらない。
        var ext = new StringBuilder();
        if (p.PitcherSense != AbilityScale.AverageDisplay) ext.Append("ps:").Append(p.PitcherSense.ToString(c)).Append(',');
        if (p.Condition != Condition.Normal) ext.Append("cn:").Append(p.Condition).Append(',');
        if (p.ConditionValue != 0.0) ext.Append("cv:").Append(p.ConditionValue.ToString("R", c)).Append(',');
        if (!double.IsPositiveInfinity(p.LeftExperiencePa)) ext.Append("lx:").Append(p.LeftExperiencePa.ToString("R", c)).Append(',');
        if (p.BuntSuccessBonus != 0.0) ext.Append("bb:").Append(p.BuntSuccessBonus.ToString("R", c)).Append(',');
        if (p.ChanceHitFactor != 1.0) ext.Append("ch:").Append(p.ChanceHitFactor.ToString("R", c)).Append(',');
        if (p.Leadership != 50) ext.Append("ld:").Append(p.Leadership.ToString(c)).Append(',');
        if (p.Receptiveness != 50) ext.Append("rc:").Append(p.Receptiveness.ToString(c)).Append(',');
        if (p.Diligence != 50) ext.Append("dl:").Append(p.Diligence.ToString(c)).Append(',');
        if (p.Selflessness != 50) ext.Append("sf:").Append(p.Selflessness.ToString(c)).Append(',');
        if (p.Injury != InjurySeverity.None) ext.Append("ij:").Append(p.Injury).Append(',');
        if (p.InjuryResistance != 50.0) ext.Append("ir:").Append(p.InjuryResistance.ToString("R", c)).Append(',');
        // 学年（バッテリーの相性・伝令の効き）・位置ごとの守備力と適性（交代の選び・守備位置の入替）も試合の進み方を動かす。
        if (p.Grade != 0) ext.Append("gr:").Append(p.Grade.ToString(c)).Append(',');
        if (p.FieldingByPosition is { } fbp) ext.Append("fp:").Append(string.Join("/", fbp)).Append(',');
        if (p.PositionAptitudes is { } apt) ext.Append("pa:").Append(string.Join("/", apt)).Append(',');
        // 入れないと決めたもの: Phenom・BatterArchetype*・SelfGrowthJitter・StyleOffset・LegLift は育成と表示の出自で、
        // 試合の解決は読まない（読むのは能力値に反映済みの結果）。Personality は4軸からの導出。
        if (ext.Length > 0) sb.Append("|x:").Append(ext);
        sb.Append('\n');
    }

    // 可視/隠しは効果判定で区別されない（SkillSet.Has）ので、和集合を名前順に並べる＝挿入順に依存しない。
    private static void AppendSkills(StringBuilder sb, SkillSet skills)
    {
        var names = new List<string>();
        foreach (var s in skills.Visible) names.Add(s.ToString());
        foreach (var s in skills.Hidden) if (!skills.Visible.Contains(s)) names.Add(s.ToString());
        names.Sort(StringComparer.Ordinal);
        sb.Append(string.Join(",", names)).Append('|');
    }
}
