using System.Collections.Generic;
using KokoSim.Engine.Players;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Saves;

/// <summary>
/// 試合投影用 <see cref="Player"/> とその内包型（<see cref="PitcherAttributes"/> / <see cref="PitchSlot"/> /
/// <see cref="SkillSet"/>）の JSON 往復（issue #507）。AI校ロスターの能力スナップショットに使う。
/// フィールド名の単一ソースはここ。<see cref="Player"/> は init-only レコードなので初期化子で再構築する。
/// </summary>
internal static class PlayerSaves
{
    public static JsonObject ToJson(Player p)
    {
        var o = new JsonObject()
            .Add("name", p.Name)
            .Add("pos", EnumJson.Write(p.Position))
            .Add("srcId", p.SourceId is int sid ? JsonValue.Of(sid) : JsonNull.Instance)
            .Add("num", p.UniformNumber)
            .Add("grade", p.Grade)
            .Add("throws", EnumJson.Write(p.Throws))
            .Add("bats", EnumJson.Write(p.Bats))
            .Add("contact", p.Contact)
            .Add("power", p.Power)
            .Add("launch", p.LaunchTendency)
            .Add("disc", p.Discipline)
            .Add("speed", p.Speed)
            .Add("arm", p.ArmStrength)
            .Add("throwAcc", p.ThrowAccuracy)
            .Add("field", p.Fielding)
            .Add("catch", p.Catching)
            .Add("lead", p.Lead)
            .Add("pitcherSense", p.PitcherSense)
            .Add("bunt", p.Bunt)
            .Add("steal", p.Steal)
            .Add("baserun", p.Baserunning)
            .Add("mental", p.Mental)
            .Add("leadership", p.Leadership)
            .Add("receptiveness", p.Receptiveness)
            .Add("diligence", p.Diligence)
            .Add("selflessness", p.Selflessness)
            .Add("growthJitter", p.SelfGrowthJitter)
            .Add("buntBonus", p.BuntSuccessBonus)
            .Add("chanceHit", p.ChanceHitFactor)
            .Add("skills", SkillSetToJson(p.Skills))
            .Add("phenom", EnumJson.Write(p.Phenom))
            // 打者の型（issue #1066）。AI校の永続ロスターだけが持つ（自校/旧セーブは null）。
            .Add("batterArchetype", EnumJson.WriteNullable(p.BatterArchetype))
            .Add("batterArchetypeFocus", EnumJson.WriteNullable(p.BatterArchetypeFocus))
            .Add("batterArchetypeIntensity", p.BatterArchetypeIntensity)
            // 足の上げ方（表示専用）。自校から移った選手だけが持つ（無ければ null）。
            .Add("legLift", EnumJson.WriteNullable(p.LegLift))
            .Add("cond", EnumJson.Write(p.Condition))
            .Add("condVal", p.ConditionValue)
            .Add("injury", EnumJson.Write(p.Injury))
            .Add("injuryRes", p.InjuryResistance)
            .Add("pitching", PitcherToJson(p.Pitching));
        // 隠し能力（親 issue #2043）。持っていない選手は書かない（キーが無い＝持っていない）。
        // 投手能力の写し（PitcherAttributes.Hidden）は同じもの＝ここに1回だけ書き、読むときに両方へ置く。
        if (p.Hidden.Count > 0) o.Add("hiddenTraits", HiddenTraitSaves.ToJson(p.Hidden));
        return o;
    }

    /// <summary>
    /// 選手1人を読む。隠し能力（"hiddenTraits"・親 issue #2043）は <see cref="Player.WithHidden"/> で選手と投手能力の写しの両方へ置く。
    /// キーが無い＝持っていない（全国ロスター・自校の選手は読み込み後に <see cref="HiddenTraitSaveFill"/> が埋める。
    /// 注目試合の再生データは記録した時点で持っていなかった＝そのまま平均の値で読むのが同じ試合の入力）。
    /// </summary>
    public static Player PlayerFromJson(JsonObject o)
    {
        var p = PlayerFromJsonCore(o);
        return o.Has("hiddenTraits") ? p.WithHidden(HiddenTraitSaves.FromJson(o.Obj("hiddenTraits"))) : p;
    }

    private static Player PlayerFromJsonCore(JsonObject o) => new()
    {
        Name = o.Str("name")!,
        Position = EnumJson.Read<FieldPosition>(o.Str("pos")),
        SourceId = o.IsNull("srcId") ? (int?)null : o.Int("srcId"),
        UniformNumber = o.Int("num"),
        Grade = o.Int("grade"),
        Throws = EnumJson.Read<Handedness>(o.Str("throws")),
        Bats = EnumJson.Read<Handedness>(o.Str("bats")),
        Contact = o.Int("contact"),
        Power = o.Int("power"),
        LaunchTendency = o.Int("launch"),
        Discipline = o.Int("disc"),
        Speed = o.Int("speed"),
        ArmStrength = o.Int("arm"),
        ThrowAccuracy = o.Int("throwAcc"),
        Fielding = o.Int("field"),
        Catching = o.Int("catch"),
        Lead = o.Int("lead"),
        // 投手センス（v44・issue #1472）。v43 以前は無い＝仮の平均で読み、SaveCodec が読み込み後に
        // 生成と同じ分布から決定論的に埋める（PitcherSenseSaveMigration）。
        PitcherSense = o.Has("pitcherSense") ? o.Int("pitcherSense") : Players.AbilityScale.AverageDisplay,
        Bunt = o.Int("bunt"),
        Steal = o.Int("steal"),
        Baserunning = o.Int("baserun"),
        Mental = o.Int("mental"),
        Leadership = o.Int("leadership"),
        // 性格の4軸（設計書23 §1.5・v27）。旧セーブは8タイプの列挙だけ＝そのマスの代表値へ（乱数不使用）。
        Receptiveness = PersonalitySaveMigration.Axes(o).Receptiveness,
        Diligence = PersonalitySaveMigration.Axes(o).Diligence,
        Selflessness = PersonalitySaveMigration.Axes(o).Selflessness,
        // 自主成長の隠れた個人差（v30・Q47）。旧セーブの AI校の選手は持っていない＝0（乱数不使用）。
        SelfGrowthJitter = o.Has("growthJitter") ? o.Double("growthJitter") : 0.0,
        BuntSuccessBonus = o.Double("buntBonus"),
        ChanceHitFactor = o.Double("chanceHit"),
        Skills = SkillSetFromJson(o.Obj("skills")),
        Phenom = EnumJson.Read<PhenomType>(o.Str("phenom")),
        // 打者の型（issue #1066・v34以降）。旧セーブは無い＝null（型なし・旧実装と同じ成長）。
        BatterArchetype = o.Has("batterArchetype") ? EnumJson.ReadNullable<BatterArchetype>(o.Str("batterArchetype")) : null,
        BatterArchetypeFocus = o.Has("batterArchetypeFocus") ? EnumJson.ReadNullable<BatterAttribute>(o.Str("batterArchetypeFocus")) : null,
        BatterArchetypeIntensity = o.Has("batterArchetypeIntensity") ? o.Double("batterArchetypeIntensity") : 1.0,
        LegLift = o.Has("legLift") ? EnumJson.ReadNullable<BatterLegLift>(o.Str("legLift")) : null,
        Condition = EnumJson.Read<Condition>(o.Str("cond")),
        ConditionValue = o.Double("condVal"),
        Injury = EnumJson.Read<InjurySeverity>(o.Str("injury")),
        InjuryResistance = o.Double("injuryRes"),
        Pitching = PitcherFromJson(o.Obj("pitching")),
    };

    // ===== PitcherAttributes =====

    public static JsonObject PitcherToJson(PitcherAttributes a)
    {
        var o = new JsonObject()
            .Add("maxKmh", a.MaxVelocityKmh)
            .Add("control", a.Control)
            .Add("stamina", a.StaminaPitches)
            .Add("pitchRank", a.PitchRank)
            .Add("style", EnumJson.Write(a.Style))
            .Add("archetype", EnumJson.WriteNullable(a.Archetype))
            .Add("archetypeWeight", a.ArchetypeWeight)
            // 投げ方の癖（v59・issue #1975）。[回転軸°, リリースの高さm, 横m, エクステンションm]。
            .Add("quirk", QuirkToJson(DeliveryQuirk.Of(a)));
        if (a.Repertoire is { } rep)
        {
            var arr = new JsonArray();
            foreach (var s in rep) arr.Add(PitchSlotToJson(s));
            o.Add("repertoire", arr);
        }
        else
        {
            o.Add("repertoire", JsonNull.Instance);
        }
        return o;
    }

    public static PitcherAttributes PitcherFromJson(JsonObject o)
    {
        IReadOnlyList<PitchSlot>? rep = null;
        if (!o.IsNull("repertoire"))
        {
            var list = new List<PitchSlot>();
            foreach (var v in o.Arr("repertoire").Items) list.Add(PitchSlotFromJson(v.AsObject()));
            rep = list;
        }
        var a = new PitcherAttributes
        {
            MaxVelocityKmh = o.Double("maxKmh"),
            Control = o.Int("control"),
            StaminaPitches = o.Double("stamina"),
            PitchRank = o.Int("pitchRank"),
            Style = EnumJson.Read<ThrowingStyle>(o.Str("style")),
            Archetype = EnumJson.ReadNullable<PitcherArchetype>(o.Str("archetype")),
            ArchetypeWeight = o.Has("archetypeWeight") ? o.Double("archetypeWeight") : 1.0,
            Repertoire = rep,
        };
        // キーが無い＝v58 以前。癖0で読む（全国ロスターは SaveCodec が読み込み後に DeliveryQuirkSaveMigration で埋める。
        // 注目試合の再生データは記録した時点で癖0だった＝0のまま読むのが正しい）。
        return o.Has("quirk") ? QuirkFromJson(o.Arr("quirk")).ApplyTo(a) : a;
    }

    /// <summary>投げ方の癖（issue #1975）を [回転軸°, 高さm, 横m, エクステンションm] の配列で書く。</summary>
    public static JsonArray QuirkToJson(DeliveryQuirk q) => new JsonArray()
        .Add(JsonValue.Of(q.SpinTiltQuirkDeg))
        .Add(JsonValue.Of(q.ReleaseHeightOffsetM))
        .Add(JsonValue.Of(q.ReleaseSideOffsetM))
        .Add(JsonValue.Of(q.ExtensionOffsetM));

    public static DeliveryQuirk QuirkFromJson(JsonArray a)
        => new(a.Double(0), a.Double(1), a.Double(2), a.Double(3));

    // ===== PitchSlot =====

    public static JsonObject PitchSlotToJson(PitchSlot s) => new JsonObject()
        .Add("type", EnumJson.Write(s.Type))
        .Add("power", s.Power)
        .Add("sharp", s.Sharpness);

    public static PitchSlot PitchSlotFromJson(JsonObject o) => new()
    {
        Type = EnumJson.Read<PitchType>(o.Str("type")),
        Power = o.Int("power"),
        Sharpness = o.Int("sharp"),
    };

    // ===== SkillSet =====

    public static JsonObject SkillSetToJson(SkillSet s)
    {
        var visible = new JsonArray();
        foreach (var k in s.Visible) visible.Add(EnumJson.Write(k));
        var hidden = new JsonArray();
        foreach (var k in s.Hidden) hidden.Add(EnumJson.Write(k));
        return new JsonObject().Add("visible", visible).Add("hidden", hidden);
    }

    public static SkillSet SkillSetFromJson(JsonObject o)
    {
        // 削除したスキル（併殺の名手・名捕手など）や知らない名前は読み飛ばし、置き換えた旧名（広角打法→流し打ち）は
        // 読み替える（issue #907）。EnumJson.Read は未知名を既定値へ落とす＝目慣れに化けるので使わない。
        var visible = new List<Skill>();
        foreach (var v in o.Arr("visible").Items)
            if (SkillNames.TryParseSaved(((JsonString)v).Value, out var s)) visible.Add(s);
        var hidden = new List<Skill>();
        foreach (var v in o.Arr("hidden").Items)
            if (SkillNames.TryParseSaved(((JsonString)v).Value, out var s)) hidden.Add(s);
        return new SkillSet(visible, hidden);
    }
}
