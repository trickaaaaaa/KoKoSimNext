using System.Collections.Generic;
using KokoSim.Engine.Career;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Saves;

/// <summary>
/// 監督メタ <see cref="Manager"/> と施設保有状態 <see cref="FacilitySet"/>、および自校チームカラー上書き
/// <see cref="TeamColors"/> の JSON 往復（issue #507）。施設カタログ（効果・費用）は data 駆動の静的設定なので
/// 保存しない＝保存するのは「施設ID→現在レベル」の辞書だけ。
/// </summary>
internal static class CareerSaves
{
    // ===== Manager =====

    public static JsonObject ManagerToJson(Manager m) => new JsonObject()
        .Add("name", m.Name)
        .Add("status", EnumJson.Write(m.Status))
        .Add("coachBat", m.CoachingBatting)
        .Add("coachPit", m.CoachingPitching)
        .Add("coachDef", m.CoachingDefense)
        .Add("talentEye", m.TalentEye)
        .Add("tactical", m.TacticalSense)
        .Add("fame", m.Fame)
        .Add("trust", m.Trust)
        .Add("funds", m.Funds)
        .Add("careerYears", m.CareerYears)
        .Add("yearsAtSchool", m.YearsAtSchool)
        .Add("freeInviteDeclined", m.FreeInviteDeclined)
        .Add("contract", ContractToJson(m.Contract))
        .Add("koshienApp", m.KoshienAppearances)
        .Add("teamManagerPortrait", m.TeamManagerPortrait)
        .Add("teamManagerGrade", m.TeamManagerGrade)
        .Add("teamManagerOutgoingPortrait", m.OutgoingTeamManagerPortrait)
        .Add("mentorYearsLeft", m.MentorYearsLeft);

    public static Manager ManagerFromJson(JsonObject o) => new()
    {
        Name = o.Str("name")!,
        Status = EnumJson.Read<ManagerStatus>(o.Str("status")),
        CoachingBatting = o.Double("coachBat"),
        CoachingPitching = o.Double("coachPit"),
        CoachingDefense = o.Double("coachDef"),
        TalentEye = o.Double("talentEye"),
        TacticalSense = o.Double("tactical"),
        Fame = o.Double("fame"),
        Trust = o.Double("trust"),
        Funds = o.Double("funds"),
        CareerYears = o.Int("careerYears"),
        // 在任年数（最低在任年数ガード）は今回追加。旧セーブには無いので0で読む＝赴任したてとして
        // 猶予から数え直す（安全側＝いきなり転任対象になることはない）。
        YearsAtSchool = o.Has("yearsAtSchool") ? o.Int("yearsAtSchool") : 0,
        FreeInviteDeclined = o.Has("freeInviteDeclined") && o.Bool("freeInviteDeclined"),
        // 3年契約（issue #3638）。キーが無い前の版のフリー監督は null＝次の3月に今の学校で最初の契約を結ぶ。
        Contract = o.Has("contract") ? ContractFromJson(o["contract"]) : null,
        KoshienAppearances = o.Int("koshienApp"),
        // マネージャー（NPC）の入れ替わりは v39（issue #1430）。旧セーブは SaveCodec.Migrate が
        // 乱数で「2年か3年のマネージャーを1人付ける」補完をしてから読むので、ここは素直に読む。
        TeamManagerPortrait = o.Int("teamManagerPortrait"),
        TeamManagerGrade = o.Int("teamManagerGrade"),
        OutgoingTeamManagerPortrait = o.Int("teamManagerOutgoingPortrait"),
        // 名伯楽の残り年数は v52（issue #1679）。キーが無い旧セーブは0年（付いていない）で読む。
        MentorYearsLeft = o.Has("mentorYearsLeft") ? o.Int("mentorYearsLeft") : 0,
    };

    private static JsonValue ContractToJson(ManagerContract? c) => c is null ? JsonNull.Instance : new JsonObject()
        .Add("yearsDone", c.YearsDone)
        .Add("hits", c.HitMask)
        .Add("target", EnumJson.Write(c.Target))
        .Add("funds", c.AnnualFunds)
        .Add("summerCounted", c.SummerCounted)
        .Add("lastYearKoshien", c.LastYearKoshien);

    private static ManagerContract? ContractFromJson(JsonValue v)
    {
        if (v is JsonNull) return null;
        var o = v.AsObject();
        return new ManagerContract
        {
            YearsDone = o.Int("yearsDone"),
            HitMask = o.Int("hits"),
            Target = EnumJson.Read<ContractTarget>(o.Str("target")),
            AnnualFunds = o.Double("funds"),
            SummerCounted = o.Bool("summerCounted"),
            LastYearKoshien = o.Bool("lastYearKoshien"),
        };
    }

    // ===== FacilitySet =====

    public static JsonObject FacilitiesToJson(FacilitySet f)
    {
        var levels = new JsonObject();
        var ids = new List<string>(f.Levels.Keys);
        ids.Sort(System.StringComparer.Ordinal);
        foreach (var id in ids) levels.Add(id, f.LevelOf(id));
        return new JsonObject().Add("levels", levels);
    }

    public static FacilitySet FacilitiesFromJson(JsonObject o)
    {
        var set = new FacilitySet();
        var levels = o.Obj("levels");
        foreach (var id in levels.Keys) set.SetLevel(id, levels.Int(id));
        return set;
    }

    // ===== ContractSet（年契約・設計書04 §1.4a） =====
    // 施設と同じく、保存するのは「契約ID→現在の段」の辞書と、年度末に下がる解約の予約だけ（年額・効果はカタログ側の静的設定）。

    public static JsonObject ContractsToJson(ContractSet c)
    {
        var levels = new JsonObject();
        var ids = new List<string>(c.Levels.Keys);
        ids.Sort(System.StringComparer.Ordinal);
        foreach (var id in ids) levels.Add(id, c.LevelOf(id));
        var obj = new JsonObject().Add("levels", levels);
        // 年度末に下がる解約の予約（issue #1298）。無ければキーごと書かない＝予約の無い旧セーブと同形。
        if (c.Scheduled.Count > 0)
        {
            var scheduled = new JsonObject();
            var sids = new List<string>(c.Scheduled.Keys);
            sids.Sort(System.StringComparer.Ordinal);
            foreach (var id in sids) scheduled.Add(id, c.Scheduled[id]);
            obj.Add("scheduled", scheduled);
        }
        // 契約したことがある印（issue #1594）。段が0へ戻った契約だけ載せる＝段>0は段から導けるので旧セーブと同形。
        var marks = new List<string>();
        foreach (var id in c.EverContractedMarks)
            if (c.LevelOf(id) <= 0) marks.Add(id);
        if (marks.Count > 0)
        {
            marks.Sort(System.StringComparer.Ordinal);
            var arr = new JsonArray();
            foreach (var id in marks) arr.Add(JsonValue.Of(id));
            obj.Add("everContracted", arr);
        }
        return obj;
    }

    public static ContractSet ContractsFromJson(JsonObject o)
    {
        var set = new ContractSet();
        var levels = o.Obj("levels");
        foreach (var id in levels.Keys) set.SetLevel(id, levels.Int(id));
        if (o.Has("scheduled"))
        {
            var scheduled = o.Obj("scheduled");
            foreach (var id in scheduled.Keys) set.ScheduleLevel(id, scheduled.Int(id));
        }
        // 契約したことがある印は v46（issue #1594）で追加。無い旧セーブは段>0なら「ある」（SetLevel が立てる）。
        if (o.Has("everContracted"))
            foreach (var v in o.Arr("everContracted").Items) set.MarkEverContracted(((JsonString)v).Value);
        return set;
    }

    // ===== TeamColors（自校上書き。null＝校IDからの自動割り当てを使う） =====

    public static JsonValue TeamColorsToJson(TeamColors? c)
    {
        if (c is null) return JsonNull.Instance;
        return new JsonObject()
            .Add("shirt", c.Shirt.ToHex())
            .Add("pants", c.Pants.ToHex())
            .Add("undershirt", c.Undershirt.ToHex())
            .Add("socks", c.Socks.ToHex())
            .Add("capCrown", c.CapCrown.ToHex())
            .Add("capVisor", c.CapVisor.ToHex())
            .Add("helmet", c.Helmet.ToHex())
            .Add("shoes", c.Shoes.ToHex())
            .Add("stripe", StripeToJson(c.Stripe));
    }

    public static TeamColors? TeamColorsFromJson(JsonValue v)
    {
        if (v is JsonNull) return null;
        var o = v.AsObject();
        var capCrown = Hex(o.Str("capCrown"));
        // ヘルメットは v48（issue #1620）で増えた。キーが無い旧セーブは帽子クラウンと同色＝見た目が変わらない。
        var helmet = o.Has("helmet") ? Hex(o.Str("helmet")) : capCrown;
        return new TeamColors(
            Hex(o.Str("shirt")), Hex(o.Str("pants")), Hex(o.Str("undershirt")), Hex(o.Str("socks")),
            capCrown, Hex(o.Str("capVisor")), helmet, Hex(o.Str("shoes")), StripeFromJson(o.Obj("stripe")));
    }

    private static JsonObject StripeToJson(TeamStripe s) => new JsonObject()
        .Add("on", s.On)
        .Add("color", s.Color.ToHex())
        .Add("freq", s.FreqPerMeter);

    private static TeamStripe StripeFromJson(JsonObject o) =>
        new(o.Bool("on"), Hex(o.Str("color")), o.Double("freq"));

    private static RgbColor Hex(string? hex) => RgbColor.TryParseHex(hex, out var c) ? c : default;
}
