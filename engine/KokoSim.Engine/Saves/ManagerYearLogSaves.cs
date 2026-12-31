using KokoSim.Engine.Career;
using KokoSim.Engine.Saves.Json;

namespace KokoSim.Engine.Saves;

/// <summary>監督の1年の記録（issue #3571・v66）の読み書き。</summary>
internal static class ManagerYearLogSaves
{
    public static JsonObject ToJson(ManagerYearLog log)
    {
        var o = new JsonObject();
        if (log.Start is { } start)
        {
            var a = new JsonArray(); foreach (var v in start) a.Add(JsonValue.Of(v));
            o.Add("start", a);
        }
        var marks = new JsonArray();
        foreach (var m in log.Marks)
        {
            var row = new JsonArray(); row.Add(JsonValue.Of(m.Type.ToString()));
            foreach (var v in new[] { m.Moved.Batting, m.Moved.Pitching, m.Moved.Defense, m.Moved.Tactical, m.Moved.TalentEye }) row.Add(JsonValue.Of(v));
            marks.Add(row);
        }
        o.Add("marks", marks);
        if (log.PendingBigLoss is { } s)
            o.Add("bigLoss", new JsonObject().Add("area", s.Area.ToString()).Add("game", s.Game).Add("fact1", s.Fact1).Add("fact2", s.Fact2).Add("voice", s.Voice));
        return o;
    }

    /// <summary>無い（v65 以前）なら空の記録＝年度の始めの値は次の週送りで控え直す。知らない名前の行は捨てる。</summary>
    public static ManagerYearLog FromJson(JsonObject? o)
    {
        var log = new ManagerYearLog();
        if (o is null) return log;
        if (o.Has("start") && o.Arr("start") is { Count: 6 } start)
        {
            log.Start = new double[6]; for (var i = 0; i < 6; i++) log.Start[i] = start.Items[i].ToDouble();
        }
        if (o.Has("marks"))
            foreach (var v in o.Arr("marks").Items)
                if (v is JsonArray { Count: 6 } r && System.Enum.TryParse<ManagerGrowthEventType>(r.Str(0), out var type))
                    log.Marks.Add(new ManagerYearMark(type, new ManagerSkillChange(r.Items[1].ToDouble(), r.Items[2].ToDouble(), r.Items[3].ToDouble(), r.Items[4].ToDouble(), r.Items[5].ToDouble())));
        if (o.Has("bigLoss") && o["bigLoss"] is JsonObject b && System.Enum.TryParse<CoachingArea>(b.Str("area"), out var area))
            log.PendingBigLoss = new BigLossStory { Area = area, Game = b.Str("game") ?? "", Fact1 = b.Str("fact1") ?? "", Fact2 = b.Str("fact2") ?? "", Voice = b.Str("voice") ?? "" };
        return log;
    }
}
