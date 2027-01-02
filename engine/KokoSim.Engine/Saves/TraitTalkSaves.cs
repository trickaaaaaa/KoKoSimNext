using System.Collections.Generic;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Saves;

/// <summary>成績から見える特徴の会話の記録（<see cref="TraitTalkRecord"/>）の JSON 往復（issue #3672）。1件＝[選手ID, 話題, 年度, 通算週]。</summary>
internal static class TraitTalkSaves
{
    public static JsonArray ToJson(IReadOnlyList<TraitTalkRecord> talks)
    {
        var rows = new JsonArray();
        foreach (var t in talks)
            rows.Add(new JsonArray().Add(JsonValue.Of(t.PlayerId)).Add(EnumJson.Write(t.Topic)).Add(JsonValue.Of(t.SchoolYear)).Add(JsonValue.Of(t.AbsoluteWeek)));
        return rows;
    }

    /// <summary>知らない話題（新しい版のセーブ）は読み飛ばす。</summary>
    public static List<TraitTalkRecord> FromJson(JsonArray rows)
    {
        var talks = new List<TraitTalkRecord>();
        foreach (var r in rows.Items)
        {
            var row = (JsonArray)r;
            if (EnumJson.ReadNullable<TraitTalkTopic>(row.Str(1)) is { } topic)
                talks.Add(new TraitTalkRecord(((JsonNumber)row[0]).AsInt(), topic, ((JsonNumber)row[2]).AsInt(), ((JsonNumber)row[3]).AsInt()));
        }
        return talks;
    }
}
