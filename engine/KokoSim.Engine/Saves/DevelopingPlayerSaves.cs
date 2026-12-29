using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Saves;

/// <summary>
/// 自校部員 <see cref="DevelopingPlayer"/> の JSON 往復（issue #507）。<see cref="DevelopingPlayer.Clone"/> が
/// 列挙する可変状態を漏れなく写す（能力/経験値/才能上限・守備適性3系・精神/リード系・習得球種・練習計画・
/// スキル・怪我・成長イベント）。能力/適性の配列は<b>列挙の並び順に位置で焼く</b>（<c>_level[(int)k]</c> と
/// 同じ規約。列挙は末尾追加のみ＝不変条件#2）。分数の経験値は既定0からの <c>AddExp</c> で厳密に復元する。
/// </summary>
internal static class DevelopingPlayerSaves
{
    private static readonly FieldPosition[] Positions = (FieldPosition[])Enum.GetValues(typeof(FieldPosition));

    public static JsonObject ToJson(DevelopingPlayer p)
    {
        var level = new JsonArray();
        var exp = new JsonArray();
        var cap = new JsonArray();
        var growthApt = new JsonArray();
        foreach (var k in AbilityKinds.All)
        {
            level.Add(JsonValue.Of(p.Level(k)));
            exp.Add(JsonValue.Of(p.Exp(k)));
            cap.Add(JsonValue.Of(p.Cap(k)));
            // 能力ごとの伸びやすさ（issue #2066）。版数は上げない＝キーが無い旧セーブは既定1.0で読む。
            growthApt.Add(JsonValue.Of(p.AbilityGrowthAptitude(k)));
        }

        var apt = new JsonArray();
        var aptExp = new JsonArray();
        var aptCap = new JsonArray();
        foreach (var pos in Positions)
        {
            apt.Add(JsonValue.Of(p.Aptitude(pos)));
            aptExp.Add(JsonValue.Of(p.AptitudeExp(pos)));
            aptCap.Add(JsonValue.Of(p.AptitudeCap(pos)));
        }

        var learned = new JsonArray();
        foreach (var lp in p.LearnedPitches)
            learned.Add(new JsonObject()
                .Add("type", EnumJson.Write(lp.Type))
                .Add("powerOff", lp.PowerOffset)
                .Add("sharpOff", lp.SharpnessOffset)
                // 鍛える球種（issue #2067）で鍛えた分と次の段までのexp。キーが無い旧セーブは0で読む。
                .Add("focusGain", lp.FocusGain)
                .Add("focusExp", lp.FocusExp));

        var obj = new JsonObject()
            .Add("id", p.Id)
            .Add("name", p.Name)
            .Add("grade", p.Grade)
            .Add("throws", EnumJson.Write(p.Throws))
            .Add("bats", EnumJson.Write(p.Bats))
            // 投法（設計書02 §2.2・issue #1974）。旧セーブ（キー欠損）は Overhand で読む（上手投げのまま＝版上げ不要）。
            .Add("throwingStyle", EnumJson.Write(p.ThrowingStyle))
            // 足の上げ方（表示専用）。旧セーブ（キー欠損）は、いまの打力の傾きと選手から決める（版上げ不要）。
            .Add("legLift", EnumJson.Write(p.LegLift))
            // 投げ方の癖（v59・issue #1975）。キーが無い旧セーブは0で読み、SaveCodec が DeliveryQuirkSaveMigration で埋める。
            .Add("quirk", PlayerSaves.QuirkToJson(DeliveryQuirk.Of(p)))
            // 対左投手経験（設計書02 §2.3「左のプレミア」・issue #1072）。旧セーブ（キー欠損）は0で読む
            // （FromJson側の Has 分岐）＝蓄積なしからのスタート（従来は効果自体が存在しなかったので挙動は近い）。
            .Add("leftExpPa", p.LeftExperiencePa)
            .Add("growthType", EnumJson.Write(p.GrowthType))
            // 成長タイプの分野別化（設計書02 §5.2・issue #866）。null=基本タイプに従う（旧セーブ相当）。
            .Add("pitchingGrowthType", EnumJson.WriteNullable(p.PitchingGrowthType))
            .Add("battingGrowthType", EnumJson.WriteNullable(p.BattingGrowthType))
            .Add("defenseGrowthType", EnumJson.WriteNullable(p.DefenseGrowthType))
            .Add("isProdigy", p.IsProdigy)
            .Add("mental", p.Mental)
            .Add("mentalExp", p.MentalExp)
            .Add("mentalCap", p.MentalCap)
            .Add("lead", p.Lead)
            .Add("leadExp", p.LeadExp)
            .Add("leadCap", p.LeadCap)
            .Add("pitcherSense", p.PitcherSense)
            .Add("pitcherSenseReading", p.PitcherSenseReading is { } psr ? JsonValue.Of(psr) : JsonNull.Instance)
            .Add("pitcherTalent", EnumJson.Write(p.PitcherTalent))
            .Add("promise", EnumJson.Write(p.Promise))
            .Add("promiseStatus", EnumJson.Write(p.PromiseStatus))
            .Add("lastOfficialPitchStamp", p.LastOfficialPitchStamp)
            .Add("leadership", p.Leadership)
            .Add("receptiveness", p.Receptiveness)
            .Add("diligence", p.Diligence)
            .Add("selflessness", p.Selflessness)
            .Add("growthJitter", p.SelfGrowthJitter)
            .Add("persKnown", p.PersonalityReading.KnownMask)
            .Add("persHigh", p.PersonalityReading.HighMask)
            // 隠しパラメータの見立て（issue #3455・版上げ不要）。キーが無い旧セーブは「まだ分からない」で読み、
            // 1年生は入部予定者の見立てから補う（IncomingClass.CarryOverTo）。
            .Add("knownPersonality", p.PersonalityKnown)
            .Add("knownPotential", p.PotentialKnown)
            .Add("knownInjuryRes", p.InjuryResistanceKnown)
            .Add("knownGrowthType", p.GrowthTypeKnown)
            .Add("growthReadPitching", EnumJson.WriteNullable(p.PitchingGrowthReading))
            .Add("growthReadBatting", EnumJson.WriteNullable(p.BattingGrowthReading))
            .Add("growthReadDefense", EnumJson.WriteNullable(p.DefenseGrowthReading))
            // 気づきの見立て（issue #3465・版上げ不要）。キーが無い旧セーブは「まだ分からない」。
            .Add("potentialRead", EnumJson.WriteNullable(p.PotentialReading))
            .Add("injuryResRead", EnumJson.WriteNullable(p.InjuryResistanceReading))
            .Add("isCaptain", p.IsCaptain)
            .Add("isRetired", p.IsRetired)
            .Add("num", p.UniformNumber)
            .Add("skills", PlayerSaves.SkillSetToJson(p.Skills))
            .Add("pitchingGrowth", p.PitchingGrowth)
            .Add("battingGrowth", p.BattingGrowth)
            .Add("defenseGrowth", p.DefenseGrowth)
            .Add("plan", p.Plan is { } plan ? TrainingPlanToJson(plan) : JsonNull.Instance)
            .Add("individualCoaching", p.IndividualCoaching)
            .Add("condVal", p.ConditionValue)
            .Add("condPrev", p.ConditionBeforeWave is { } cb ? JsonValue.Of(cb) : JsonNull.Instance)
            .Add("condWave", p.ConditionAfterWave)
            .Add("injury", EnumJson.Write(p.Injury))
            .Add("injurySite", EnumJson.Write(p.InjurySite))
            .Add("injuryType", EnumJson.Write(p.InjuryType))
            .Add("injuryWeeks", p.InjuryWeeksRemaining)
            .Add("injuryRes", p.InjuryResistance)
            .Add("slumpWeeks", p.SlumpWeeks)
            .Add("hasYips", p.HasYips)
            .Add("yipsAbility", EnumJson.WriteNullable(p.YipsAbility))
            .Add("yipsDrop", p.YipsDrop)
            // 球質タイプと当てた割合（issue #2535・版上げ不要）。キー欠損（旧セーブ）＝型なし＝差し引かない。
            .Add("archetype", EnumJson.WriteNullable(p.Archetype))
            .Add("archetypeWeight", p.ArchetypeWeight)
            // 投手寄り判定の遊び「前回判定」（v54・issue #1792）。null＝まだ一度も判定していない。
            .Add("pitcherRoleHyst", p.PitcherRoleLastLeansPitcher is { } h ? JsonValue.Of(h) : JsonNull.Instance)
            // 鍛える球種（設計書03 §3.1・issue #2067）。null＝未指定（旧セーブ相当）＝全球種に均等。
            .Add("bbFocus", EnumJson.WriteNullable(p.BreakingBallFocus))
            .Add("level", level)
            .Add("exp", exp)
            .Add("cap", cap)
            .Add("growthApt", growthApt)
            .Add("apt", apt)
            .Add("aptExp", aptExp)
            .Add("aptCap", aptCap)
            .Add("learned", learned);
        // 成長推移（v34・issue #1027）。1点＝[学年, 週, 全能力レベル…]。記録があるときだけ書く
        // ＝AI校の選手（空）にキーを足してセーブを膨らませない。
        if (p.History.Count > 0) obj.Add("hist", HistoryToJson(p.History));
        // 見えない能力の伸びを前に言葉にしたときの印（issue #2068）。1行＝[能力名, 値, 通算週]。印があるときだけ書く＝版数は上げず、
        // キーが無い旧セーブは印なしで読む（次の週次判定が今の値を印にする）。
        if (p.HiddenWordMarks.Count > 0) obj.Add("hiddenWordMarks", HiddenWordMarksToJson(p.HiddenWordMarks));
        // 隠し能力（親 issue #2043）。版数を上げない: キーが無い・行が欠けた選手は SaveCodec が HiddenTraitSaveFill で埋める。
        if (p.Hidden.Count > 0) obj.Add("hiddenTraits", HiddenTraitSaves.ToJson(p.Hidden));
        // 練習で伸びる隠し能力の貯めた exp（issue #2058）。版数を上げない: キーが無ければ0。
        if (p.HiddenExp.Count > 0) obj.Add("hiddenTraitExp", HiddenTraitSaves.ToJson(p.HiddenExp));
        // 怪物（issue #1468）。怪物のときだけ書く（大半の選手にキーを足さない）。旧セーブ（キー欠損）は None で読む＝版上げ不要。
        if (p.Phenom != PhenomType.None) obj.Add("phenom", EnumJson.Write(p.Phenom));
        // 練習の委任（issue #2583）。委任している選手だけ書く。旧セーブ（キー欠損）は委任なしで読む＝版上げ不要。
        if (p.PlanDelegated) obj.Add("planDelegated", true);
        if (p.PlanBeforeDelegation is { } before) obj.Add("planBefore", TrainingPlanToJson(before));
        return obj;
    }

    private static JsonArray HiddenWordMarksToJson(Dictionary<AbilityKind, HiddenWordMark> marks)
    {
        var arr = new JsonArray();
        foreach (var kv in marks.OrderBy(kv => (int)kv.Key))
        {
            var row = new JsonArray();
            row.Add(EnumJson.Write(kv.Key));
            row.Add(JsonValue.Of(kv.Value.Level));
            row.Add(JsonValue.Of(kv.Value.Week));
            arr.Add(row);
        }
        return arr;
    }

    private static void HiddenWordMarksFromJson(JsonObject o, DevelopingPlayer p)
    {
        if (!o.Has("hiddenWordMarks")) return;
        foreach (var v in o.Arr("hiddenWordMarks").Items)
        {
            var row = (JsonArray)v;
            var k = EnumJson.Read<AbilityKind>(((JsonString)row[0]).Value);
            p.HiddenWordMarks[k] = new HiddenWordMark(((JsonNumber)row[1]).AsInt(), ((JsonNumber)row[2]).AsInt());
        }
    }

    private static JsonArray HistoryToJson(List<AbilitySample> history)
    {
        var arr = new JsonArray();
        foreach (var s in history)
        {
            var row = new JsonArray();
            row.Add(JsonValue.Of(s.Grade));
            row.Add(JsonValue.Of(s.Week));
            foreach (var v in s.Levels) row.Add(JsonValue.Of(v));
            arr.Add(row);
        }
        return arr;
    }

    private static void HistoryFromJson(JsonObject o, DevelopingPlayer p)
    {
        // v33 以前には無い＝空（次の週送りで記録が始まる）。
        if (!o.Has("hist")) return;
        var n = AbilityKinds.All.Length;
        foreach (var v in o.Arr("hist").Items)
        {
            var row = (JsonArray)v;
            var levels = new int[n];
            // 能力の列挙は末尾追加のみ。保存時より能力が増えていたら、増えた能力は今の値で埋める。
            for (var i = 0; i < n; i++)
                levels[i] = i + 2 < row.Count ? ((JsonNumber)row[i + 2]).AsInt() : p.Level(AbilityKinds.All[i]);
            p.History.Add(new AbilitySample(((JsonNumber)row[0]).AsInt(), ((JsonNumber)row[1]).AsInt(), levels));
        }
    }

    public static DevelopingPlayer FromJson(JsonObject o)
    {
        var p = new DevelopingPlayer
        {
            Name = o.Str("name")!,
            Throws = EnumJson.Read<Handedness>(o.Str("throws")),
            Bats = EnumJson.Read<Handedness>(o.Str("bats")),
            // 旧セーブ（キー欠損）は Overhand で読む（issue #1974・版上げ不要）。
            ThrowingStyle = o.Has("throwingStyle") ? EnumJson.Read<ThrowingStyle>(o.Str("throwingStyle")) : ThrowingStyle.Overhand,
            // 旧セーブ（キー欠損）は0＝蓄積なしから（issue #1072）。
            LeftExperiencePa = o.Has("leftExpPa") ? o.Double("leftExpPa") : 0.0,
            GrowthType = EnumJson.Read<GrowthType>(o.Str("growthType")),
            // 成長タイプの分野別化（issue #866）: 旧セーブ（キー欠損）・null（意図的な「基本タイプに従う」）
            // のどちらも null として読む＝全分野が基本タイプ1つという旧来の挙動のまま（安全な既定・Has分岐）。
            PitchingGrowthType = o.Has("pitchingGrowthType") ? EnumJson.ReadNullable<GrowthType>(o.Str("pitchingGrowthType")) : null,
            BattingGrowthType = o.Has("battingGrowthType") ? EnumJson.ReadNullable<GrowthType>(o.Str("battingGrowthType")) : null,
            DefenseGrowthType = o.Has("defenseGrowthType") ? EnumJson.ReadNullable<GrowthType>(o.Str("defenseGrowthType")) : null,
            IsProdigy = o.Bool("isProdigy"),
            Phenom = o.Has("phenom") ? EnumJson.Read<PhenomType>(o.Str("phenom")) : PhenomType.None,
            Leadership = o.Int("leadership"),
            // 性格の4軸（設計書23 §1.5・v27）。旧セーブは8タイプ＋PersonalityFactor＝代表値＋隠れた個人差へ（Q47）。
            Receptiveness = PersonalitySaveMigration.DevelopingAxes(o).Receptiveness,
            Diligence = PersonalitySaveMigration.DevelopingAxes(o).Diligence,
            Selflessness = PersonalitySaveMigration.DevelopingAxes(o).Selflessness,
            // 自主成長の隠れた個人差（v30・Q47）。v26 以前は旧 personalityFactor の残り（代表値の勤勉さで説明できない分）、
            // v27〜v29 は持っていない＝0。
            SelfGrowthJitter = PersonalitySaveMigration.DevelopingSelfGrowthJitter(o),
            PersonalityReading = o.Has("persKnown")
                ? new PersonalityReading(o.Int("persKnown"), o.Int("persHigh")) : default,
            PersonalityKnown = o.Has("knownPersonality") && o.Bool("knownPersonality"),
            PotentialKnown = o.Has("knownPotential") && o.Bool("knownPotential"),
            InjuryResistanceKnown = o.Has("knownInjuryRes") && o.Bool("knownInjuryRes"),
            GrowthTypeKnown = o.Has("knownGrowthType") && o.Bool("knownGrowthType"),
            PitchingGrowthReading = o.Has("growthReadPitching") ? EnumJson.ReadNullable<GrowthType>(o.Str("growthReadPitching")) : null,
            BattingGrowthReading = o.Has("growthReadBatting") ? EnumJson.ReadNullable<GrowthType>(o.Str("growthReadBatting")) : null,
            DefenseGrowthReading = o.Has("growthReadDefense") ? EnumJson.ReadNullable<GrowthType>(o.Str("growthReadDefense")) : null,
            PotentialReading = o.Has("potentialRead") ? EnumJson.ReadNullable<Nation.Tier>(o.Str("potentialRead")) : null,
            InjuryResistanceReading = o.Has("injuryResRead")
                ? EnumJson.ReadNullable<InjuryResistanceLevel>(o.Str("injuryResRead")) : null,
            InjuryResistance = o.Double("injuryRes"),
            // --- set 可の可変状態 ---
            Id = o.Int("id"),
            Grade = o.Int("grade"),
            Mental = o.Int("mental"),
            MentalExp = o.Double("mentalExp"),
            MentalCap = o.Int("mentalCap"),
            Lead = o.Int("lead"),
            LeadExp = o.Double("leadExp"),
            LeadCap = o.Int("leadCap"),
            // 投手センス（v44・issue #1472）。v43 以前は無い＝仮の平均で読み、SaveCodec が読み込み後に埋める。
            PitcherSense = o.Has("pitcherSense") ? o.Int("pitcherSense") : AbilityScale.AverageDisplay,
            PitcherSenseReading = o.Has("pitcherSenseReading") && !o.IsNull("pitcherSenseReading")
                ? o.Int("pitcherSenseReading") : (int?)null,
            // 投手の素質の見出し（v45・issue #1523）。v44 以前は無い＝まだ何も起きていない。
            PitcherTalent = o.Has("pitcherTalent") ? EnumJson.Read<PitcherTalentStage>(o.Str("pitcherTalent")) : PitcherTalentStage.None,
            // 入部の条件（設計書04 §2.4）。項目の無い旧セーブは約束なしで読む。
            Promise = o.Has("promise") ? EnumJson.Read<ScoutPromiseKind>(o.Str("promise")) : ScoutPromiseKind.None,
            PromiseStatus = o.Has("promiseStatus") ? EnumJson.Read<ScoutPromiseStatus>(o.Str("promiseStatus")) : ScoutPromiseStatus.None,
            LastOfficialPitchStamp = o.Has("lastOfficialPitchStamp") ? o.Int("lastOfficialPitchStamp") : 0,
            IsCaptain = o.Bool("isCaptain"),
            IsRetired = o.Bool("isRetired"),
            UniformNumber = o.Int("num"),
            Skills = PlayerSaves.SkillSetFromJson(o.Obj("skills")),
            PitchingGrowth = o.Double("pitchingGrowth"),
            BattingGrowth = o.Double("battingGrowth"),
            DefenseGrowth = o.Double("defenseGrowth"),
            // 練習計画は適性を復元した後に読む（古い「守備」をその選手のふだんの守備グループへ置き換えるため・issue #1636）。
            IndividualCoaching = o.Bool("individualCoaching"),
            ConditionValue = o.Double("condVal"),
            // 週の波の前後（issue #1855）。キーが無い＝古いセーブ＝記録なし（読み直しで引き直さない）。
            ConditionBeforeWave = o.Has("condPrev") && !o.IsNull("condPrev") ? o.Double("condPrev") : (double?)null,
            ConditionAfterWave = o.Has("condWave") ? o.Double("condWave") : 0.0,
            Injury = EnumJson.Read<InjurySeverity>(o.Str("injury")),
            InjurySite = EnumJson.Read<InjurySite>(o.Str("injurySite")),
            InjuryType = EnumJson.Read<InjuryType>(o.Str("injuryType")),
            InjuryWeeksRemaining = o.Int("injuryWeeks"),
            SlumpWeeks = o.Int("slumpWeeks"),
            HasYips = o.Bool("hasYips"),
            YipsAbility = o.Has("yipsAbility") ? EnumJson.ReadNullable<AbilityKind>(o.Str("yipsAbility")) : null,
            YipsDrop = o.Has("yipsDrop") ? o.Int("yipsDrop") : 0,
            Archetype = o.Has("archetype") && !o.IsNull("archetype") ? EnumJson.ReadNullable<PitcherArchetype>(o.Str("archetype")) : null,
            ArchetypeWeight = o.Has("archetypeWeight") ? o.Double("archetypeWeight") : 1.0,
            // v53以前（キー欠損）は null＝まだ判定していない。次の LeansPitcher 呼び出しが遊び無しの
            // 素の比較で決め、以後はその結果に従う（issue #1792: 旧セーブは「現行の遊び無し判定」で初期化、の実体）。
            PitcherRoleLastLeansPitcher = o.Has("pitcherRoleHyst") && !o.IsNull("pitcherRoleHyst")
                ? o.Bool("pitcherRoleHyst") : (bool?)null,
            // 鍛える球種（v60以前はキー欠損＝未指定。issue #2067・版上げ不要）。
            BreakingBallFocus = o.Has("bbFocus") ? EnumJson.ReadNullable<PitchType>(o.Str("bbFocus")) : null,
        };

        // 能力・守備位置の列挙は末尾追加のみ。保存時より列挙が増えていたら、増えた分の列は旧セーブに無い＝
        // 既定値のまま読む（位置で読んで長さを見ないと旧セーブが全滅する・issue #1225）。
        var level = o.Arr("level");
        var exp = o.Arr("exp");
        var cap = o.Arr("cap");
        // 能力ごとの伸びやすさ（issue #2066）。版数は上げない＝キーが無い旧セーブはフィールド初期値の1.0のまま読む。
        var growthApt = o.Has("growthApt") ? o.Arr("growthApt") : null;
        for (var i = 0; i < AbilityKinds.All.Length; i++)
        {
            var k = AbilityKinds.All[i];
            if (i < level.Count) p.SetLevel(k, ((JsonNumber)level[i]).AsInt());
            if (i < cap.Count) p.SetCap(k, ((JsonNumber)cap[i]).AsInt());
            if (i < exp.Count) p.AddExp(k, exp[i].ToDouble());   // 既定0からの加算で厳密復元
            if (growthApt is not null && i < growthApt.Count) p.SetAbilityGrowthAptitude(k, growthApt[i].ToDouble());
        }

        var apt = o.Arr("apt");
        var aptExp = o.Arr("aptExp");
        var aptCap = o.Arr("aptCap");
        for (var i = 0; i < Positions.Length; i++)
        {
            var pos = Positions[i];
            if (i < apt.Count) p.SetAptitude(pos, ((JsonNumber)apt[i]).AsInt());
            if (i < aptCap.Count) p.SetAptitudeCap(pos, ((JsonNumber)aptCap[i]).AsInt());
            if (i < aptExp.Count) p.AddAptitudeExp(pos, aptExp[i].ToDouble());
        }
        p.Plan = o.IsNull("plan") ? null : TrainingPlanFromJson(o.Obj("plan"), p);
        p.PlanDelegated = o.Has("planDelegated") && o.Bool("planDelegated");
        p.PlanBeforeDelegation = o.Has("planBefore") ? TrainingPlanFromJson(o.Obj("planBefore"), p) : null;

        foreach (var v in o.Arr("learned").Items)
        {
            var lo = v.AsObject();
            p.LearnedPitches.Add(new LearnedPitch(
                EnumJson.Read<PitchType>(lo.Str("type")), lo.Int("powerOff"), lo.Int("sharpOff"))
            {
                // 鍛える球種で鍛えた分とexp（v60以前はキー欠損＝鍛えていない。issue #2067）。
                FocusGain = lo.Has("focusGain") ? lo.Int("focusGain") : 0,
                FocusExp = lo.Has("focusExp") ? lo.Double("focusExp") : 0.0,
            });
        }

        HiddenWordMarksFromJson(o, p);
        HistoryFromJson(o, p);   // 能力を復元した後（欠けた列を今の値で埋めるため）
        p.LegLift = o.Has("legLift") ? EnumJson.Read<BatterLegLift>(o.Str("legLift"))
            : BatterLegLifts.Decide(p.Level(AbilityKind.Power), p.Level(AbilityKind.Contact), BatterLegLifts.RollFor(p.Id, p.Name));
        if (o.Has("quirk")) PlayerSaves.QuirkFromJson(o.Arr("quirk")).ApplyTo(p);   // v59・issue #1975
        if (o.Has("hiddenTraits")) p.Hidden = HiddenTraitSaves.FromJson(o.Obj("hiddenTraits"));   // 親 issue #2043（版数なし）
        if (o.Has("hiddenTraitExp")) p.HiddenExp = HiddenTraitSaves.FromJson(o.Obj("hiddenTraitExp"));   // issue #2058（版数なし）
        return p;
    }

    // ===== 週テンプレート（issue #2583） =====

    public static JsonArray TemplatesToJson(IReadOnlyList<TrainingTemplate> templates)
    {
        var arr = new JsonArray();
        foreach (var t in templates) arr.Add(new JsonObject().Add("name", t.Name).Add("plan", TrainingPlanToJson(t.Plan)));
        return arr;
    }

    public static List<TrainingTemplate> TemplatesFromJson(JsonArray arr)
    {
        var list = new List<TrainingTemplate>();
        foreach (var v in arr.Items)
        {
            var o = v.AsObject();
            list.Add(new TrainingTemplate(o.Str("name")!, TrainingPlanFromJson(o.Obj("plan"))));
        }
        return list;
    }

    // ===== TrainingPlan =====

    public static JsonObject TrainingPlanToJson(TrainingPlan plan)
    {
        var allocs = new JsonArray();
        foreach (var a in plan.Allocations)
            allocs.Add(new JsonObject().Add("menu", EnumJson.Write(a.Menu)).Add("min", a.Minutes));
        return new JsonObject()
            .Add("preset", EnumJson.Write(plan.Preset))
            .Add("allocations", allocs);
    }

    /// <summary>
    /// 練習計画を読む。廃止した守備メニュー（issue #1636）は新しい守備練習へ置き換え、同じメニューに重なった分は足し合わせる
    /// （「守備」は <paramref name="player"/> のふだんの守備グループ。null なら内野）。
    /// </summary>
    public static TrainingPlan TrainingPlanFromJson(JsonObject o, DevelopingPlayer? player = null)
    {
        var allocs = new List<MenuAllocation>();
        foreach (var v in o.Arr("allocations").Items)
        {
            var ao = v.AsObject();
            var name = ao.Str("menu");
            var menu = TrainingMenuMigration.FromLegacyName(name, player) ?? EnumJson.Read<TrainingMenu>(name);
            var min = ao.Int("min");
            var at = allocs.FindIndex(a => a.Menu == menu);
            if (at >= 0) allocs[at] = new MenuAllocation(menu, allocs[at].Minutes + min);
            else allocs.Add(new MenuAllocation(menu, min));
        }
        return new TrainingPlan
        {
            Preset = EnumJson.Read<TrainingPreset>(o.Str("preset")),
            Allocations = allocs,
        };
    }
}
