using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves.Binary;
using KokoSim.Engine.Saves.Json;

namespace KokoSim.Engine.Saves;

/// <summary>
/// 全国の永続ロスターを詰めたバイト列で往復する（v61・issue #2192・2026-12-08 オーナー決定＝案D）。
/// 名簿はセーブの9割（13年目で 26MB・JSON の値で約325万個）で、JSON の部品を1つずつ作ると Unity で読むのに数秒かかる。
/// 学校ごとに1本のバイト列（base64 の文字列）にし、JSON の部品は学校あたり数個にする。
///
/// <para>形: <c>{"format":1,"fields":[項目名…],"schools":[{"schoolId","nextPlayerId","blob"}…]}</c>。
/// 塊の中は「文字の表」「隠し能力の見出し（Id の並び）」「人数」「1人ぶんの値を <c>fields</c> の順に」。
/// 値はどれも型の印つき（<see cref="BlobTag"/>）なので、<b>知らない項目は読み飛ばし、無い項目は既定値で読む</b>
/// ＝項目を足しても版を上げずに済む（隠し能力は今までどおり見出しの Id で足す・設計書25 §2.7）。
/// 項目の並びはここが単一ソース（<see cref="Fields"/>）。小数は 8 バイトをそのまま持つ＝往復で1ビットも変えない。</para>
///
/// <para>中身を目で見るときは <c>KokoSim.Balance save-json</c> で今の形（キー付き）に書き出す。
/// 古い形（v60 以前の配列）は <see cref="AiRosterSaves"/> が読む（<see cref="SaveCodec"/> が形で分ける）。</para>
/// </summary>
internal static class RosterBlobSaves
{
    public const int Format = 1;

    /// <summary>1人ぶんの項目（書く順）。名前はセーブに書く＝読み手は名前で引く。並べ替え・足すのは自由、名前の変更は読み替えが要る。</summary>
    internal static readonly string[] Fields =
    {
        "id", "enrollYear", "apt", "phenom", "grade", "pendingBudget", "pendingPitchBudget",
        "name", "throws", "bats",
        "contact", "power", "launch", "disc", "speed", "arm", "throwAcc", "fielding", "catching",
        "lead", "pitcherSense", "bunt", "steal", "baserunning", "mental",
        "leadership", "receptiveness", "diligence", "selflessness",
        "selfGrowthJitter", "buntSuccessBonus", "chanceHitFactor",
        "skillsVisible", "skillsHidden",
        "batterArchetype", "batterArchetypeFocus", "batterArchetypeIntensity",
        "cond", "condVal", "injury", "injuryRes",
        "maxKmh", "control", "stamina", "pitchRank", "style", "pitcherArchetype", "repertoire",
        "quirkTilt", "quirkHeight", "quirkSide", "quirkExtension",
        "hidden",
    };

    private static readonly Dictionary<string, int> FieldIndex =
        Fields.Select((f, i) => (f, i)).ToDictionary(x => x.f, x => x.i, StringComparer.Ordinal);

    private const double QuirkDegScale = 100.0;
    private const double QuirkMeterScale = 1000.0;
    private static readonly Player Defaults = new();

    // ===== 書く =====

    public static JsonObject ToJson(IEnumerable<AiSchoolRoster> rosters)
    {
        var sorted = new List<AiSchoolRoster>(rosters);
        sorted.Sort((a, b) => a.SchoolId.CompareTo(b.SchoolId));   // 往復の再直列化を安定させる
        var fields = new JsonArray(Fields.Length);
        foreach (var f in Fields) fields.Add(JsonValue.Of(f));
        var schools = new JsonArray(sorted.Count);
        foreach (var r in sorted)
            schools.Add(new JsonObject()
                .Add("schoolId", r.SchoolId)
                .Add("nextPlayerId", r.NextPlayerId)
                .Add("blob", Convert.ToBase64String(SchoolToBytes(r))));
        return new JsonObject().Add("format", Format).Add("fields", fields).Add("schools", schools);
    }

    internal static byte[] SchoolToBytes(AiSchoolRoster r)
    {
        var w = new BlobWriter();
        var header = HiddenTraitSaves.Header(r.Players.Select(p => p.Snapshot.Hidden));
        w.List(header.Count);
        foreach (var id in header) w.String(id);
        w.Count(r.Players.Count);
        foreach (var p in r.Players) WritePlayer(w, p, header);
        return w.ToArray();
    }

    private static void WritePlayer(BlobWriter w, AiPlayer ai, IReadOnlyList<string> header)
    {
        var p = ai.Snapshot;
        var pi = p.Pitching;
        // Fields の順に書く（下の並びと Fields を必ず揃える＝テストが名前の数と書いた値の数を突き合わせる）。
        w.Int(ai.Id);
        w.Int(ai.EnrollmentYearIndex);
        var apt = ai.Aptitudes.ToList();
        w.List(apt.Count);
        foreach (var a in apt) w.Int(a);
        w.String(ai.Phenom.ToString());
        w.Int(ai.Grade);
        w.Double(ai.PendingBudget);
        w.Double(ai.PendingPitchBudget);
        w.String(p.Name);
        w.String(p.Throws.ToString());
        w.String(p.Bats.ToString());
        w.Int(p.Contact); w.Int(p.Power); w.Int(p.LaunchTendency); w.Int(p.Discipline); w.Int(p.Speed);
        w.Int(p.ArmStrength); w.Int(p.ThrowAccuracy); w.Int(p.Fielding); w.Int(p.Catching);
        w.Int(p.Lead); w.Int(p.PitcherSense); w.Int(p.Bunt); w.Int(p.Steal); w.Int(p.Baserunning); w.Int(p.Mental);
        w.Int(p.Leadership); w.Int(p.Receptiveness); w.Int(p.Diligence); w.Int(p.Selflessness);
        w.Double(p.SelfGrowthJitter); w.Double(p.BuntSuccessBonus); w.Double(p.ChanceHitFactor);
        w.List(p.Skills.Visible.Count);
        foreach (var s in p.Skills.Visible) w.String(s.ToString());
        w.List(p.Skills.Hidden.Count);
        foreach (var s in p.Skills.Hidden) w.String(s.ToString());
        w.String(p.BatterArchetype?.ToString());
        w.String(p.BatterArchetypeFocus?.ToString());
        w.Double(p.BatterArchetypeIntensity);
        w.String(p.Condition.ToString());
        w.Double(p.ConditionValue);
        w.String(p.Injury.ToString());
        w.Double(p.InjuryResistance);
        w.Double(pi.MaxVelocityKmh);
        w.Int(pi.Control);
        w.Double(pi.StaminaPitches);
        w.Int(pi.PitchRank);
        w.String(pi.Style.ToString());
        w.String(pi.Archetype?.ToString());
        if (pi.Repertoire is { } rep)
        {
            w.List(rep.Count);
            foreach (var s in rep)
            {
                w.List(3);
                w.String(s.Type.ToString());
                w.Int(s.Power);
                w.Int(s.Sharpness);
            }
        }
        else w.Null();
        // 投げ方の癖（v59・issue #1975）は生成が 0.01°・1mm の格子に丸めている＝整数で損失なく往復する（JSON の形と同じ）。
        w.Int((long)Math.Round(pi.SpinTiltQuirkDeg * QuirkDegScale));
        w.Int((long)Math.Round(pi.ReleaseHeightOffsetM * QuirkMeterScale));
        w.Int((long)Math.Round(pi.ReleaseSideOffsetM * QuirkMeterScale));
        w.Int((long)Math.Round(pi.ExtensionOffsetM * QuirkMeterScale));
        // 隠し能力（親 issue #2043）: 学校の見出しの順に値（持っていない能力は null）。
        w.List(header.Count);
        foreach (var id in header)
        {
            if (p.Hidden.TryGet(id, out var v)) w.Double(v);
            else w.Null();
        }
    }

    // ===== 読む =====

    public static List<AiSchoolRoster> FromJson(JsonObject o)
    {
        var format = o.Int("format");
        if (format != Format) throw new FormatException($"名簿の形（{format}）を読めない");
        var names = o.Arr("fields");
        // セーブの項目の位置 → この版の項目の位置（知らない項目は -1＝読み飛ばす）。
        var map = new int[names.Count];
        for (var i = 0; i < names.Count; i++)
            map[i] = FieldIndex.TryGetValue(names.Str(i) ?? "", out var k) ? k : -1;
        var schools = o.Arr("schools");
        var list = new List<AiSchoolRoster>(schools.Count);
        for (var i = 0; i < schools.Count; i++)
        {
            var s = schools.Obj(i);
            var players = SchoolFromBytes(Convert.FromBase64String(s.Str("blob") ?? ""), map);
            list.Add(new AiSchoolRoster(s.Int("schoolId"), players, s.Int("nextPlayerId")));
        }
        return list;
    }

    internal static List<AiPlayer> SchoolFromBytes(byte[] bytes, int[] map)
    {
        var r = new BlobReader(bytes);
        var headerValue = r.Value();
        var header = new string[headerValue.List?.Length ?? 0];
        for (var i = 0; i < header.Length; i++)
            header[i] = headerValue.List![i].AsString() ?? throw new FormatException("隠し能力の見出しに文字でない要素");
        var count = r.Count();
        var players = new List<AiPlayer>(count);
        var v = new BlobValue[Fields.Length];
        for (var n = 0; n < count; n++)
        {
            Array.Clear(v, 0, v.Length);
            for (var i = 0; i < map.Length; i++)
            {
                var value = r.Value();
                if (map[i] >= 0) v[map[i]] = value;
            }
            players.Add(ReadPlayer(v, header));
        }
        if (!r.AtEnd) throw new FormatException("名簿の塊の後ろに余りがある");
        return players;
    }

    private static BlobValue F(BlobValue[] v, string name) => v[FieldIndex[name]];

    private static AiPlayer ReadPlayer(BlobValue[] v, string[] header)
    {
        var id = F(v, "id").AsInt(0);
        var grade = F(v, "grade").AsInt(1);
        var phenom = EnumNames<PhenomType>.Read(F(v, "phenom").AsString());
        var aptList = F(v, "apt").List ?? Array.Empty<BlobValue>();
        var apt = new int[aptList.Length];
        for (var i = 0; i < apt.Length; i++) apt[i] = aptList[i].AsInt(0);

        var d = Defaults;
        var dp = d.Pitching;
        var p = new Player
        {
            Name = F(v, "name").AsString() ?? d.Name,
            SourceId = id,
            Grade = grade,
            Phenom = phenom,
            Throws = EnumNames<Handedness>.Read(F(v, "throws").AsString()),
            Bats = EnumNames<Handedness>.Read(F(v, "bats").AsString()),
            Contact = F(v, "contact").AsInt(d.Contact),
            Power = F(v, "power").AsInt(d.Power),
            LaunchTendency = F(v, "launch").AsInt(d.LaunchTendency),
            Discipline = F(v, "disc").AsInt(d.Discipline),
            Speed = F(v, "speed").AsInt(d.Speed),
            ArmStrength = F(v, "arm").AsInt(d.ArmStrength),
            ThrowAccuracy = F(v, "throwAcc").AsInt(d.ThrowAccuracy),
            Fielding = F(v, "fielding").AsInt(d.Fielding),
            Catching = F(v, "catching").AsInt(d.Catching),
            Lead = F(v, "lead").AsInt(d.Lead),
            PitcherSense = F(v, "pitcherSense").AsInt(d.PitcherSense),
            Bunt = F(v, "bunt").AsInt(d.Bunt),
            Steal = F(v, "steal").AsInt(d.Steal),
            Baserunning = F(v, "baserunning").AsInt(d.Baserunning),
            Mental = F(v, "mental").AsInt(d.Mental),
            Leadership = F(v, "leadership").AsInt(d.Leadership),
            Receptiveness = F(v, "receptiveness").AsInt(d.Receptiveness),
            Diligence = F(v, "diligence").AsInt(d.Diligence),
            Selflessness = F(v, "selflessness").AsInt(d.Selflessness),
            SelfGrowthJitter = F(v, "selfGrowthJitter").AsDouble(d.SelfGrowthJitter),
            BuntSuccessBonus = F(v, "buntSuccessBonus").AsDouble(d.BuntSuccessBonus),
            ChanceHitFactor = F(v, "chanceHitFactor").AsDouble(d.ChanceHitFactor),
            Skills = new SkillSet(Skills(F(v, "skillsVisible")), Skills(F(v, "skillsHidden"))),
            BatterArchetype = EnumNames<BatterArchetype>.ReadNullable(F(v, "batterArchetype").AsString()),
            BatterArchetypeFocus = EnumNames<BatterAttribute>.ReadNullable(F(v, "batterArchetypeFocus").AsString()),
            BatterArchetypeIntensity = F(v, "batterArchetypeIntensity").AsDouble(d.BatterArchetypeIntensity),
            Condition = EnumNames<Condition>.Read(F(v, "cond").AsString()),
            ConditionValue = F(v, "condVal").AsDouble(d.ConditionValue),
            Injury = EnumNames<InjurySeverity>.Read(F(v, "injury").AsString()),
            InjuryResistance = F(v, "injuryRes").AsDouble(d.InjuryResistance),
            Pitching = new PitcherAttributes
            {
                MaxVelocityKmh = F(v, "maxKmh").AsDouble(dp.MaxVelocityKmh),
                Control = F(v, "control").AsInt(dp.Control),
                StaminaPitches = F(v, "stamina").AsDouble(dp.StaminaPitches),
                PitchRank = F(v, "pitchRank").AsInt(dp.PitchRank),
                Style = EnumNames<ThrowingStyle>.Read(F(v, "style").AsString()),
                Archetype = EnumNames<PitcherArchetype>.ReadNullable(F(v, "pitcherArchetype").AsString()),
                Repertoire = Repertoire(F(v, "repertoire")),
                // 無い（古い形）は0で読み、SaveCodec が読み込み後に DeliveryQuirkSaveMigration で埋める（JSON の形と同じ）。
                SpinTiltQuirkDeg = F(v, "quirkTilt").AsInt(0) / QuirkDegScale,
                ReleaseHeightOffsetM = F(v, "quirkHeight").AsInt(0) / QuirkMeterScale,
                ReleaseSideOffsetM = F(v, "quirkSide").AsInt(0) / QuirkMeterScale,
                ExtensionOffsetM = F(v, "quirkExtension").AsInt(0) / QuirkMeterScale,
            },
        };
        // 隠し能力: 見出しの順の値。無い（見出しが空・項目が無い）＝持っていない。読み込み後に HiddenTraitSaveFill が埋める。
        var hidden = F(v, "hidden");
        if (hidden.List is { Length: > 0 } hv)
        {
            if (hv.Length != header.Length)
                throw new FormatException($"隠し能力の値の数（{hv.Length}）が見出し（{header.Length}）と合わない");
            var t = HiddenTraits.Empty;
            for (var i = 0; i < header.Length; i++)
                if (!hv[i].IsNullOrAbsent) t = t.With(header[i], hv[i].AsDouble(0));
            p = p.WithHidden(t);
        }

        var budget = F(v, "pendingBudget").AsDouble(0);
        return new AiPlayer(id, F(v, "enrollYear").AsInt(0), apt, phenom, grade, p)
        {
            PendingBudget = budget,
            // issue #1066。無い（古い形）は打者と同じ予算（JSON の形と同じ）。
            PendingPitchBudget = F(v, "pendingPitchBudget").AsDouble(budget),
        };
    }

    private static List<Skill> Skills(BlobValue v)
    {
        var list = new List<Skill>();
        if (v.List is null) return list;
        // 削除したスキル・知らない名前は読み飛ばし、置き換えた旧名は読み替える（JSON の形と同じ・issue #907）。
        foreach (var s in v.List)
            if (SkillNames.TryParseSaved(s.AsString() ?? "", out var skill)) list.Add(skill);
        return list;
    }

    private static IReadOnlyList<PitchSlot>? Repertoire(BlobValue v)
    {
        if (v.IsNullOrAbsent || v.List is null) return null;
        var list = new List<PitchSlot>(v.List.Length);
        foreach (var slot in v.List)
        {
            var a = slot.List ?? throw new FormatException("球種が並びでない");
            list.Add(new PitchSlot
            {
                Type = EnumNames<PitchType>.Read(a[0].AsString()),
                Power = a[1].AsInt(0),
                Sharpness = a[2].AsInt(0),
            });
        }
        return list;
    }
}
