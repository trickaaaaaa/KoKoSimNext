using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves.Json;

namespace KokoSim.Engine.Saves;

/// <summary>
/// 全国の永続ロスター（<see cref="NationRosters"/> / <see cref="AiSchoolRoster"/> / <see cref="AiPlayer"/>）の
/// JSON 往復（issue #507）。Nation 本体（学校・県）は決定論再生成なので保存しない（School.cs の設計注記）。
/// 保存するのは<b>ブートストラップ済みの校のロスターだけ</b>＝(校ID, 現在年度) の遅延生成が年度を跨いで
/// 崩れないよう、materialize 済みの状態をそのまま持ち越す（完了条件の「年度をまたいで全国ロスター同一」）。
/// 校の並びは <see cref="AiSchoolRoster.SchoolId"/> 昇順で固定（辞書順の非決定性を除く）。
/// </summary>
internal static class AiRosterSaves
{
    // ===== NationRosters（materialize 済み全校） =====

    public static JsonArray NationRostersToJson(NationRosters rosters)
    {
        var ids = new List<int>(rosters.Schools);
        ids.Sort();
        var arr = new JsonArray();
        foreach (var id in ids)
            if (rosters.TryGet(id, out var r))
                arr.Add(SchoolRosterToJson(r));
        return arr;
    }

    /// <summary>空の <see cref="NationRosters"/> へ復元する（既存エントリは <see cref="NationRosters.ClearRosters"/> で一掃）。</summary>
    public static void RestoreInto(NationRosters target, JsonArray arr)
    {
        target.ClearRosters();
        foreach (var v in arr.Items)
            target.RestoreRoster(SchoolRosterFromJson(v.AsObject()));
    }

    // ===== AiSchoolRoster =====

    public static JsonObject SchoolRosterToJson(AiSchoolRoster r)
    {
        // 隠し能力（親 issue #2043）: 学校ごとに Id の並び（"hk"）を1回だけ書き、選手は値の配列だけを持つ
        // （4万人ぶんのキー文字列を書かない）。誰も持っていなければ "hk" も値の配列も書かない。
        var header = HiddenTraitSaves.Header(r.Players.Select(p => p.Snapshot.Hidden));
        var players = new JsonArray();
        foreach (var p in r.Players) players.Add(AiPlayerToJson(p, header));
        var o = new JsonObject()
            .Add("schoolId", r.SchoolId)
            .Add("nextPlayerId", r.NextPlayerId)
            .Add("players", players);
        if (header.Count > 0) o.Add("hk", HiddenTraitSaves.HeaderToJson(header));
        return o;
    }

    public static AiSchoolRoster SchoolRosterFromJson(JsonObject o)
    {
        var header = o.Has("hk") ? HiddenTraitSaves.HeaderFromJson(o.Arr("hk")) : Array.Empty<string>();
        var players = new List<AiPlayer>();
        foreach (var v in o.Arr("players").Items) players.Add(AiPlayerFromJson(v.AsObject(), header));
        return new AiSchoolRoster(o.Int("schoolId"), players, o.Int("nextPlayerId"));
    }

    // ===== AiPlayer =====

    /// <summary>
    /// 1人を書く。<paramref name="hiddenHeader"/> は学校の隠し能力の Id の並び（<see cref="SchoolRosterToJson"/> が作る）。
    /// null・空なら隠し能力を書かない（読む側も同じ見出しで読む）。
    /// </summary>
    public static JsonObject AiPlayerToJson(AiPlayer p, IReadOnlyList<string>? hiddenHeader = null)
    {
        var apt = new JsonArray();
        foreach (var a in p.Aptitudes) apt.Add(JsonValue.Of(a));
        return new JsonObject()
            .Add("id", p.Id)
            .Add("enrollYear", p.EnrollmentYearIndex)
            .Add("apt", apt)
            .Add("phenom", EnumJson.Write(p.Phenom))
            .Add("grade", p.Grade)
            .Add("pendingBudget", p.PendingBudget)
            .Add("pendingPitchBudget", p.PendingPitchBudget)
            .Add("snapshot", SnapshotToJsonCompact(p.Snapshot, hiddenHeader ?? Array.Empty<string>()));
    }

    public static AiPlayer AiPlayerFromJson(JsonObject o, IReadOnlyList<string>? hiddenHeader = null)
    {
        var aptArr = o.Arr("apt");
        var apt = new int[aptArr.Count];
        for (var i = 0; i < apt.Length; i++) apt[i] = ((JsonNumber)aptArr[i]).AsInt();

        var id = o.Int("id");
        var grade = o.Int("grade");
        var phenom = EnumJson.Read<PhenomType>(o.Str("phenom"));
        // v58（issue #1992）より前は "snapshot" がキー付きオブジェクト（PlayerSaves.ToJson）。
        // 配列なら新形式、オブジェクトなら旧セーブ＝形で分岐する（版番号を読まずに済む・自己記述）。
        var snapshot = o["snapshot"] is JsonArray compact
            ? SnapshotFromJsonCompact(compact, id, grade, phenom, hiddenHeader ?? Array.Empty<string>())
            : PlayerSaves.PlayerFromJson(o.Obj("snapshot"));

        var p = new AiPlayer(id, o.Int("enrollYear"), apt, phenom, grade, snapshot)
        {
            PendingBudget = o.Double("pendingBudget"),
            // issue #1066。旧セーブは打者と同じ予算（従来どおり打者・投手へ同じ量）。
            PendingPitchBudget = o.Has("pendingPitchBudget") ? o.Double("pendingPitchBudget") : o.Double("pendingBudget"),
        };
        return p;
    }

    // ===== 能力スナップショットの圧縮形式（issue #1992・設計書の案1＋案3） =====
    //
    // 全国ロスター（13年目で展開後50MB・全体の73.8%）を縮める。AiPlayer は既に id・grade・phenom を
    // 持っているので、Player 側の同じ値（SourceId=id・Grade=grade・Phenom=phenom。全て生成時に同期され
    // 以後ずれない＝AiRosterFactory/AiRosterCycle で検証済み）は書かない（案1）。Position・UniformNumber は
    // 省く。AiTeamBuilder は先発野手・マウンド組・控え野手の守備位置を選抜のたびに置き直す（控え野手は適性から・#2959）。
    // 残りはキー付きオブジェクトでなく位置固定の配列で書く（案3）＝フィールド名の文字列を46,000人×毎回
    // 書かずに済む。添字の並びはここが単一ソース（下の ToJson/FromJson の対応を崩さないこと）。
    //
    // 旧セーブ（キー付きオブジェクト）は引き続き PlayerSaves.ToJson/PlayerFromJson で読み書きする
    // （MatchReplaySaves 等 AI ロスター以外の用途は変えない）。

    /// <summary>添字34＝隠し能力の値（学校の見出しの順・親 issue #2043）。見出しが空なら書かない（旧来と同じ34要素）。</summary>
    private static JsonArray SnapshotToJsonCompact(Player p, IReadOnlyList<string> hiddenHeader)
    {
        var a = SnapshotToJsonCompactCore(p);
        if (hiddenHeader.Count > 0) a.Add(HiddenTraitSaves.ValuesToJson(p.Hidden, hiddenHeader));
        return a;
    }

    private static JsonArray SnapshotToJsonCompactCore(Player p) => new JsonArray()
        .Add(JsonValue.Of(p.Name))
        .Add(EnumJson.Write(p.Throws))
        .Add(EnumJson.Write(p.Bats))
        .Add(JsonValue.Of(p.Contact))
        .Add(JsonValue.Of(p.Power))
        .Add(JsonValue.Of(p.LaunchTendency))
        .Add(JsonValue.Of(p.Discipline))
        .Add(JsonValue.Of(p.Speed))
        .Add(JsonValue.Of(p.ArmStrength))
        .Add(JsonValue.Of(p.ThrowAccuracy))
        .Add(JsonValue.Of(p.Fielding))
        .Add(JsonValue.Of(p.Catching))
        .Add(JsonValue.Of(p.Lead))
        .Add(JsonValue.Of(p.PitcherSense))
        .Add(JsonValue.Of(p.Bunt))
        .Add(JsonValue.Of(p.Steal))
        .Add(JsonValue.Of(p.Baserunning))
        .Add(JsonValue.Of(p.Mental))
        .Add(JsonValue.Of(p.Leadership))
        .Add(JsonValue.Of(p.Receptiveness))
        .Add(JsonValue.Of(p.Diligence))
        .Add(JsonValue.Of(p.Selflessness))
        .Add(JsonValue.Of(p.SelfGrowthJitter))
        .Add(JsonValue.Of(p.BuntSuccessBonus))
        .Add(JsonValue.Of(p.ChanceHitFactor))
        .Add(PlayerSaves.SkillSetToJson(p.Skills))
        .Add(EnumJson.WriteNullable(p.BatterArchetype))
        .Add(EnumJson.WriteNullable(p.BatterArchetypeFocus))
        .Add(JsonValue.Of(p.BatterArchetypeIntensity))
        .Add(EnumJson.Write(p.Condition))
        .Add(JsonValue.Of(p.ConditionValue))
        .Add(EnumJson.Write(p.Injury))
        .Add(JsonValue.Of(p.InjuryResistance))
        .Add(PitcherToJsonCompact(p.Pitching));

    /// <summary>
    /// <paramref name="id"/>/<paramref name="grade"/>/<paramref name="phenom"/> は呼び出し側
    /// （<see cref="AiPlayerFromJson"/>）が持つ AiPlayer 側の値をそのまま焼き込む（SourceId=id・Grade=grade・Phenom=phenom）。
    /// Position・UniformNumber は記録しない＝既定（CenterField・0）のまま返す（AiTeamBuilder が選抜のたびに置き直す。控え野手は適性から・#2959）。
    /// </summary>
    private static Player SnapshotFromJsonCompact(JsonArray a, int id, int grade, PhenomType phenom, IReadOnlyList<string> hiddenHeader)
    {
        var p = SnapshotFromJsonCompactCore(a, id, grade, phenom);
        // 添字34が無い（見出しが空・隠し能力を足す前のセーブ）＝持っていない。読み込み後に HiddenTraitSaveFill が埋める。
        return a.Count > HiddenIndex && hiddenHeader.Count > 0
            ? p.WithHidden(HiddenTraitSaves.ValuesFromJson(a.Arr(HiddenIndex), hiddenHeader))
            : p;
    }

    /// <summary>隠し能力の値の配列の添字（投手能力＝33の次）。</summary>
    private const int HiddenIndex = 34;

    private static Player SnapshotFromJsonCompactCore(JsonArray a, int id, int grade, PhenomType phenom) => new()
    {
        Name = a.Str(0)!,
        SourceId = id,
        Grade = grade,
        Phenom = phenom,
        Throws = EnumJson.Read<Handedness>(a.Str(1)),
        Bats = EnumJson.Read<Handedness>(a.Str(2)),
        Contact = a.Int(3),
        Power = a.Int(4),
        LaunchTendency = a.Int(5),
        Discipline = a.Int(6),
        Speed = a.Int(7),
        ArmStrength = a.Int(8),
        ThrowAccuracy = a.Int(9),
        Fielding = a.Int(10),
        Catching = a.Int(11),
        Lead = a.Int(12),
        PitcherSense = a.Int(13),
        Bunt = a.Int(14),
        Steal = a.Int(15),
        Baserunning = a.Int(16),
        Mental = a.Int(17),
        Leadership = a.Int(18),
        Receptiveness = a.Int(19),
        Diligence = a.Int(20),
        Selflessness = a.Int(21),
        SelfGrowthJitter = a.Double(22),
        BuntSuccessBonus = a.Double(23),
        ChanceHitFactor = a.Double(24),
        Skills = PlayerSaves.SkillSetFromJson(a.Obj(25)),
        BatterArchetype = EnumJson.ReadNullable<BatterArchetype>(a.Str(26)),
        BatterArchetypeFocus = EnumJson.ReadNullable<BatterAttribute>(a.Str(27)),
        BatterArchetypeIntensity = a.Double(28),
        Condition = EnumJson.Read<Condition>(a.Str(29)),
        ConditionValue = a.Double(30),
        Injury = EnumJson.Read<InjurySeverity>(a.Str(31)),
        InjuryResistance = a.Double(32),
        Pitching = PitcherFromJsonCompact(a.Arr(33)),
    };

    private static JsonArray PitcherToJsonCompact(PitcherAttributes a)
    {
        var arr = new JsonArray()
            .Add(JsonValue.Of(a.MaxVelocityKmh))
            .Add(JsonValue.Of(a.Control))
            .Add(JsonValue.Of(a.StaminaPitches))
            .Add(JsonValue.Of(a.PitchRank))
            .Add(EnumJson.Write(a.Style))
            .Add(EnumJson.WriteNullable(a.Archetype));
        if (a.Repertoire is { } rep)
        {
            var repArr = new JsonArray();
            foreach (var s in rep) repArr.Add(PitchSlotToJsonCompact(s));
            arr.Add(repArr);
        }
        else
        {
            arr.Add(JsonNull.Instance);
        }
        // 投げ方の癖（v59・issue #1975）: 添字7〜10＝回転軸[0.01°]・リリースの高さ・横・エクステンション[mm]の整数。
        // 生成（DeliveryQuirks）が 1mm・0.01° の格子に丸めている＝整数で損失なく往復し、4万人ぶんを短く書ける。
        arr.Add(JsonValue.Of((int)Math.Round(a.SpinTiltQuirkDeg * QuirkDegScale)))
           .Add(JsonValue.Of((int)Math.Round(a.ReleaseHeightOffsetM * QuirkMeterScale)))
           .Add(JsonValue.Of((int)Math.Round(a.ReleaseSideOffsetM * QuirkMeterScale)))
           .Add(JsonValue.Of((int)Math.Round(a.ExtensionOffsetM * QuirkMeterScale)));
        // 型の上乗せを当てた割合（#2535）: 添字11。無い（古い形）は1＝全量。
        arr.Add(JsonValue.Of(a.ArchetypeWeight));
        return arr;
    }

    private const double QuirkDegScale = 100.0;
    private const double QuirkMeterScale = 1000.0;

    private static PitcherAttributes PitcherFromJsonCompact(JsonArray a)
    {
        IReadOnlyList<PitchSlot>? rep = null;
        if (!a.IsNull(6))
        {
            var list = new List<PitchSlot>();
            foreach (var v in a.Arr(6).Items) list.Add(PitchSlotFromJsonCompact(v.AsArray()));
            rep = list;
        }
        return new PitcherAttributes
        {
            MaxVelocityKmh = a.Double(0),
            Control = a.Int(1),
            StaminaPitches = a.Double(2),
            PitchRank = a.Int(3),
            Style = EnumJson.Read<ThrowingStyle>(a.Str(4)),
            Archetype = EnumJson.ReadNullable<PitcherArchetype>(a.Str(5)),
            Repertoire = rep,
            // v58 以前（添字7以降が無い）は0で読み、SaveCodec が読み込み後に DeliveryQuirkSaveMigration で埋める。
            SpinTiltQuirkDeg = a.Count > 7 ? a.Int(7) / QuirkDegScale : 0.0,
            ReleaseHeightOffsetM = a.Count > 8 ? a.Int(8) / QuirkMeterScale : 0.0,
            ReleaseSideOffsetM = a.Count > 9 ? a.Int(9) / QuirkMeterScale : 0.0,
            ExtensionOffsetM = a.Count > 10 ? a.Int(10) / QuirkMeterScale : 0.0,
            ArchetypeWeight = a.Count > 11 ? a.Double(11) : 1.0,
        };
    }

    private static JsonArray PitchSlotToJsonCompact(PitchSlot s) => new JsonArray()
        .Add(EnumJson.Write(s.Type))
        .Add(JsonValue.Of(s.Power))
        .Add(JsonValue.Of(s.Sharpness));

    private static PitchSlot PitchSlotFromJsonCompact(JsonArray a) => new()
    {
        Type = EnumJson.Read<PitchType>(a.Str(0)),
        Power = a.Int(1),
        Sharpness = a.Int(2),
    };
}
