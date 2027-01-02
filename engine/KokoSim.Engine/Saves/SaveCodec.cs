using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Career.Draft;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Replay;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Saves;

/// <summary>
/// スロット一覧行に出す最小限のヘッダ（<see cref="SaveCodec.PeekHeader"/>）。
///
/// <para><paramref name="SchoolName"/> は v4（issue #585）から本体に入っている自校名。
/// <b>それより前のセーブには無い</b>ので null になる＝呼び出し側で既定（桜丘）へ落とす。
/// ここで既定を埋めない（「読めなかった」と「桜丘という校名だった」を潰さないため）。</para>
/// </summary>
public readonly record struct SaveHeader(int Version, int Week, int YearIndex, string? SchoolName)
{
    /// <summary>本拠県（JIS順0基点）。v3以前のセーブには無いので null。</summary>
    public int? PrefectureId { get; init; }

    /// <summary>
    /// 一覧のカードに出す概要。概要を書くようになる前のセーブ・項目が欠けたセーブは null
    /// （呼び出し側は「—」で出す。読めないことを理由にヘッダ全体を失敗にしない）。
    /// </summary>
    public SaveSummary? Summary { get; init; }
}

/// <summary>
/// セーブの正典コーデック（issue #507）。<see cref="SaveState"/> ⇔ JSON 文字列。<b>形（スキーマ）は engine 側</b>で、
/// gzip 圧縮とファイル書き出しは Shell 側が担う（persistentDataPath）。外部依存なし＝Unity からも同じコードで往復する。
///
/// <para>先頭に <c>version</c> を持ち、<see cref="TryDeserialize"/> は壊れた入力・未知の版でも<b>例外で落ちず</b>
/// false を返す（完了条件）。版が上がったら <see cref="Migrate"/> に移行ブロックを足す。</para>
/// </summary>
public static class SaveCodec
{
    /// <summary>現行スキーマ版。項目を増やす破壊的変更のたびに +1 し、<see cref="Migrate"/> に移行を足す。</summary>
    public const int CurrentVersion = 67;

    /// <summary>
    /// セーブの JSON を、人が読める形に書き直す（デバッグ用・issue #2192）。全国ロスター（v61 から詰めたバイト列）を
    /// 配列（v60 までの並び）に戻し、選手の能力は名前のキー付き（<see cref="PlayerSaves.ToJson"/>）で書く。ほかの項目はそのまま。読めない入力は例外。
    /// </summary>
    public static string ToReadableJson(string json)
    {
        var root = JsonValue.Parse(json).AsObject();
        if (root.Has("nationRosters") && root["nationRosters"] is JsonObject blob)
        {
            var arr = new JsonArray();
            foreach (var r in RosterBlobSaves.FromJson(blob)) arr.Add(AiRosterSaves.SchoolRosterToReadableJson(r));
            root.Add("nationRosters", arr);
        }
        return root.ToString();
    }

    // ===== Serialize =====

    /// <summary>DTO を JSON 文字列へ（gzip・ファイル書き出しは呼び出し側）。</summary>
    public static string Serialize(SaveState s)
    {
        var root = new JsonObject()
            .Add("version", CurrentVersion)
            // 表示能力の物差しの下げ幅（issue #1080）。読み込み時に（保存時の Δ − いまの Δ）だけ表示Lvをずらす。
            .Add("abilityDelta", Players.AbilityScale.Delta)
            .Add("masterSeed", s.MasterSeed)
            .Add("legacyFixedSeeds", s.LegacyFixedSeeds)
            .Add("loadSalt", s.LoadSalt)
            .Add("week", s.Week)
            .Add("yearIndex", s.YearIndex)
            .Add("roster", RosterToJson(s.Roster))
            .Add("nextPlayerId", s.NextPlayerId)
            .Add("graduates", GraduateSaves.ToJson(s.Graduates))
            .Add("schoolFoundedNew", s.SchoolFoundedNew)
            .Add("manager", CareerSaves.ManagerToJson(s.Manager))
            .Add("facilities", CareerSaves.FacilitiesToJson(s.Facilities))
            .Add("contracts", CareerSaves.ContractsToJson(s.Contracts))
            .Add("managerLastGrownYear", s.ManagerLastGrownYear)
            .Add("managerGrownWinsBaseline", s.ManagerGrownWinsBaseline)
            .Add("managerGrownKoshienWinsBaseline", NullableIntToJson(s.ManagerGrownKoshienWinsBaseline))
            .Add("managerPendingDraftFame", s.ManagerPendingDraftFame)
            .Add("managerGrownKoshienBaseline", s.ManagerGrownKoshienBaseline)
            .Add("managerPendingUpsetDeltas", DoublesToJson(s.ManagerPendingUpsetDeltas))
            .Add("managerBlowoutLossThisYear", s.ManagerBlowoutLossThisYear)
            .Add("managerSpringWinsThisYear", s.ManagerSpringWinsThisYear)
            .Add("managerPowerhouseSchoolId", s.ManagerPowerhouseSchoolId)
            .Add("managerYear", ManagerYearLogSaves.ToJson(s.ManagerYear))
            .Add("practiceLastPlayedWeek", s.PracticeLastPlayedWeek.HasValue ? JsonValue.Of(s.PracticeLastPlayedWeek.Value) : JsonNull.Instance)
            .Add("practicePlayedInLastWeek", s.PracticePlayedInLastWeek)
            .Add("nationRosters", RosterBlobSaves.ToJson(s.NationRosters))
            .Add("nationTournamentStats", StatsSaves.NationStatsToJson(s.TournamentStats))
            .Add("nationCareerStats", StatsSaves.NationCareerToJson(s.TournamentStats))
            .Add("nationPrefQualifierStats", StatsSaves.NationPrefQualifierToJson(s.TournamentStats))
            .Add("nationRegionalQualifierStats", StatsSaves.NationRegionalQualifierToJson(s.TournamentStats))
            .Add("nationAutumnQualifierStats", StatsSaves.NationAutumnQualifierToJson(s.TournamentStats))
            .Add("nationAutumnSeasonStats", StatsSaves.NationAutumnSeasonToJson(s.TournamentStats))
            .Add("nationSchools", NationSchoolsToJson(s.NationSchools))
            .Add("nationYearWins", IntMapToJson(s.NationYearWins))
            .Add("nationKoshienChampionId", s.NationKoshienChampionId)
            .Add("sessionYear", s.SessionYear)
            .Add("stats", StatsSaves.StoreToJson(s.Stats))
            .Add("records", RecordBookSaves.ToJson(s.Records))
            .Add("newTeamPending", s.NewTeamPending)
            .Add("newTeamRetired", RetiredToJson(s.NewTeamRetiredNames))
            .Add("uniformNumberPending", s.UniformNumberPending)
            .Add("newTeamStartedYear", s.NewTeamStartedYear)
            .Add("managerTransferPending", s.ManagerTransferPending)
            .Add("managerTransferTalked", s.ManagerTransferTalked)
            .Add("managerTransferKind", s.ManagerTransferKind)
            .Add("managerTransferCandidates", TransferCandidatesToJson(s.ManagerTransferCandidates))
            .Add("teamColorOverride", CareerSaves.TeamColorsToJson(s.TeamColorOverride))
            .Add("schoolColorOverrides", SchoolColorsToJson(s.SchoolColorOverrides))
            .Add("schoolName", s.SchoolName)
            .Add("prefectureId", s.PrefectureId)
            .Add("districtId", s.DistrictId.HasValue ? JsonValue.Of(s.DistrictId.Value) : JsonNull.Instance)
            .Add("nationOverlay", NationOverlayToJson(s.NationOverlay))
            .Add("incoming", IncomingClassSaves.ToJson(s.Incoming))
            .Add("transferSaltYear", s.TransferSaltYear)
            .Add("transferSalt", s.TransferSalt)
            .Add("scouting", ScoutingSaves.ToJson(s.Scouting))
            .Add("scoutFieldSelection", EnumJson.Write(s.ScoutFieldSelection))
            .Add("matchInjurySeq", s.MatchInjurySeq)
            .Add("bigStageSeq", s.BigStageSeq)
            .Add("draft", DraftSaves.ToJson(s.Draft))
            .Add("draftNominatedYearIndex", s.DraftNominatedYearIndex)
            .Add("tournamentHistory", TournamentHistorySaves.ToJson(s.TournamentHistory))
            .Add("matchRecords", MatchRecordSaves.ToJson(s.MatchRecords))
            .Add("matchReplays", MatchReplaySaves.ToJson(s.MatchReplays))
            .Add("analytics", AnalyticsSaves.ToJson(s.Analytics))
            .Add("traitTalks", TraitTalkSaves.ToJson(s.TraitTalks))
            .Add("events", EventSaves.ToJson(s.Events))
            .Add("tutorial", TutorialSaves.ToJson(s.Tutorial))
            .Add("trainingBoosts", EventSaves.BoostsToJson(s.TrainingBoosts))
            .Add("trainingTemplates", DevelopingPlayerSaves.TemplatesToJson(s.TrainingTemplates))
            .Add("tournament", TournamentSaves.ToJson(s.Tournament))
            .Add("koshien", TournamentSaves.ToJson(s.Koshien))
            .Add("senbatsu", TournamentSaves.ToJson(s.Senbatsu))
            .Add("pendingSenbatsuFieldIds", IntsToJson(s.PendingSenbatsuFieldIds))
            .Add("pendingSenbatsuJinguRegion", s.PendingSenbatsuJinguRegion)
            .Add("senbatsuCenturyIds", IntsToJson(s.SenbatsuCenturyIds))
            .Add("senbatsuPlacings", PlacingsToJson(s.SenbatsuPlacings))
            .Add("pendingSenbatsuManagerIsCentury", s.PendingSenbatsuManagerIsCentury)
            .Add("pendingSenbatsuOpeningFieldIds", IntsToJson(s.PendingSenbatsuOpeningFieldIds))
            .Add("pendingSenbatsuOpeningTitle", s.PendingSenbatsuOpeningTitle)
            .Add("pendingSenbatsuOpeningYearIndex", s.PendingSenbatsuOpeningYearIndex)
            .Add("pendingRegionalOpeningFieldIds", IntsToJson(s.PendingRegionalOpeningFieldIds))
            .Add("pendingRegionalOpeningTitle", s.PendingRegionalOpeningTitle)
            .Add("pendingRegionalOpeningYearIndex", s.PendingRegionalOpeningYearIndex)
            .Add("pendingJinguOpeningFieldIds", IntsToJson(s.PendingJinguOpeningFieldIds))
            .Add("pendingJinguOpeningTitle", s.PendingJinguOpeningTitle)
            .Add("pendingJinguOpeningYearIndex", s.PendingJinguOpeningYearIndex)
            .Add("pendingJinguOpeningMyRegionPlacementIds", IntsToJson(s.PendingJinguOpeningMyRegionPlacementIds))
            .Add("pendingSpringRegionalOpeningFieldIds", IntsToJson(s.PendingSpringRegionalOpeningFieldIds))
            .Add("pendingSpringRegionalOpeningTitle", s.PendingSpringRegionalOpeningTitle)
            .Add("pendingSpringRegionalOpeningYearIndex", s.PendingSpringRegionalOpeningYearIndex)
            .Add("lastPrefChampionId", NullableIntToJson(s.LastPrefChampionId))
            .Add("lastAutumnPlacementIds", IntsToJson(s.LastAutumnPlacementIds))
            .Add("lastAutumnLossMargins", IntMapToJson(s.LastAutumnLossMargins))
            .Add("lastRegionalLossMargins", IntMapToJson(s.LastRegionalLossMargins))
            .Add("lastAutumnMatches", TournamentSaves.MatchesToJson(s.LastAutumnMatches))
            .Add("lastRegionalMatches", TournamentSaves.MatchesToJson(s.LastRegionalMatches))
            .Add("lastSummerPlacementIds", IntsToJson(s.LastSummerPlacementIds))
            .Add("lastSpringPlacementIds", IntsToJson(s.LastSpringPlacementIds))
            .Add("springSeedRanks", IntMapToJson(s.SpringSeedRanks))
            .Add("springSeedRanksYear", s.SpringSeedRanksYear)
            .Add("lastDistrictChampionId", NullableIntToJson(s.LastDistrictChampionId))
            .Add("lastDistrictQualifierIds", IntsToJson(s.LastDistrictQualifierIds))
            .Add("lastRegionalChampionId", NullableIntToJson(s.LastRegionalChampionId))
            .Add("lastRegionalPlacementIds", IntsToJson(s.LastRegionalPlacementIds))
            .Add("lastJinguChampionId", NullableIntToJson(s.LastJinguChampionId))
            .Add("lastLineup", LineupSaves.ToJson(s.LastLineup))
            .Add("lastPracticeBLineup", LineupSaves.ToJson(s.LastPracticeBLineup))
            .Add("momentumLevel", s.MomentumLevel)
            .Add("pendingMatchPressure", s.PendingMatchPressure)
            .Add("batteryInnings", BatteryInningsToJson(s.BatteryInnings))
            .Add("cohesionDelta", s.CohesionDelta)
            .Add("summerCampSkipped", s.SummerCampSkipped)
            .Add("winterCampSkipped", s.WinterCampSkipped)
            .Add("summerCampCostFixed", s.SummerCampCostFixed)
            .Add("winterCampCostFixed", s.WinterCampCostFixed)
            .Add("springDeclinedYear", s.SpringDeclinedYear)
            .Add("springExemptIds", IntsToJson(s.SpringExemptIds))
            .Add("springExemptYear", s.SpringExemptYear)
            .Add("managerPostings", ManagerPostingSaves.ClosedToJson(s.ManagerPostings))
            .Add("managerPostingStartYearIndex", s.ManagerPostingStartYearIndex)
            .Add("managerPostingBaselineWins", s.ManagerPostingBaselineWins)
            .Add("managerPostingBaselineLosses", s.ManagerPostingBaselineLosses)
            .Add("managerPostingBaselineSummerApp", s.ManagerPostingBaselineSummerAppearances)
            .Add("managerPostingBaselineSpringApp", s.ManagerPostingBaselineSpringAppearances);
        // 一覧のカード用の概要（表示専用・復元には使わない）。最上位の単純な値で書く＝見出しの流し読みで拾える。
        // 項目を足しただけで既存の項目は変えていないので、版は上げない（無いセーブは一覧で「—」になる）。
        if (s.Summary is { } sum)
        {
            root.Add("summaryPhase", sum.Phase)
                .Add("summaryOverall", sum.Overall)
                .Add("summaryWins", sum.Wins)
                .Add("summaryLosses", sum.Losses)
                .Add("summarySpringApp", sum.SpringAppearances)
                .Add("summarySummerApp", sum.SummerAppearances);
            if (IsHexColor(sum.Color)) root.Add("summaryColor", sum.Color!);
        }
        // 隠し能力（親 issue #2043）: 書いた時点の定義表の Id。読み込み時にこの一覧に無い行だけを埋める（HiddenTraitSaveFill）
        // ＝行を足しても版数を上げない。表が空のうちは書かない（セーブは1バイトも変わらない）。
        if (Players.HiddenTraitCatalog.All.Count > 0)
            root.Add(HiddenTraitSaveFill.KnownKey,
                HiddenTraitSaves.HeaderToJson(Players.HiddenTraitCatalog.All.Select(d => d.Id).ToList()));
        return root.ToString();
    }

    // ===== Deserialize（非例外） =====

    /// <summary>
    /// JSON 文字列から DTO を復元する。壊れた入力・未知の版は例外を投げず false を返し、<paramref name="error"/> に理由を入れる。
    /// </summary>
    public static bool TryDeserialize(string? text, out SaveState state, out string error)
    {
        state = new SaveState();
        error = "";
        if (string.IsNullOrEmpty(text)) { error = "空のセーブ"; return false; }

        JsonObject root;
        try
        {
            root = JsonValue.Parse(text!).AsObject();
        }
        catch (JsonParseException e) { error = $"JSON として不正: {e.Message}"; return false; }
        catch (InvalidCastException) { error = "ルートがオブジェクトでない"; return false; }

        int version;
        try
        {
            if (!root.Has("version")) { error = "version が無い"; return false; }
            version = root.Int("version");
        }
        catch (Exception) { error = "version が数値でない"; return false; }

        if (version < 1 || version > CurrentVersion)
        {
            error = $"未対応の版: {version}（このビルドは v1〜v{CurrentVersion}）";
            return false;
        }

        try
        {
            root = Migrate(root, version);
            state = Read(root);
            if (version < 38) DropStaleTransferStats(state);
            if (version < 41) MoveGraduatesToNameTable(state);
            // v43（issue #1080）: 能力の表示の物差しを Δ 下げた。保存時の Δ（キーが無い＝v42 以前は 0）といまの Δ の差だけずらす。
            AbilityScaleSaveMigration.Apply(state,
                root.Has("abilityDelta") ? root.Int("abilityDelta") : AbilityScaleSaveMigration.LegacyDelta);
            // v44（issue #1472）: 投手センスを選手に持たせた。v43 以前は生成と同じ分布から決定論的に与える（物差しの移行の後＝表示Lv）。
            if (version < PitcherSenseSaveMigration.IntroducedVersion) PitcherSenseSaveMigration.Apply(state);
            // v59（issue #1975）: 投げ方の癖4つを選手に持たせた。v58 以前は生成と同じ分布から決定論的に与える（再生データは除く）。
            if (version < DeliveryQuirkSaveMigration.IntroducedVersion) DeliveryQuirkSaveMigration.Apply(state);
            // 隠し能力（親 issue #2043）: 版数を見ない。書いた時点の定義表に無かった行だけ全員に埋め、消えた行を捨てる。
            HiddenTraitSaveFill.Apply(state, root.Has(HiddenTraitSaveFill.KnownKey)
                ? HiddenTraitSaves.HeaderFromJson(root.Arr(HiddenTraitSaveFill.KnownKey))
                : Array.Empty<string>());
            return true;
        }
        catch (Exception e)
        {
            // 版は合っていても中身が欠ける/型が違う＝壊れたセーブ。ここでも落とさず弾く。
            error = $"復元に失敗: {e.Message}";
            state = new SaveState();
            return false;
        }
    }

    /// <summary>
    /// スロット一覧表示に必要な最小限（version/week/yearIndex/schoolName）だけを覗く（issue #508・#624）。
    /// ロスター等は読まないため <see cref="TryDeserialize"/> より軽い。読めなければ null。
    ///
    /// <para>校名は <b>スキーマ版を上げずに</b>読む＝v4 から本体に既に書かれている項目を覗くだけで、
    /// 書式は何も変わらない。無い（v3以前）／文字列でない場合は <c>SchoolName = null</c> を返し、
    /// 表示側が既定へ落とす（issue #624）。</para>
    /// </summary>
    public static SaveHeader? PeekHeader(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        using var reader = new System.IO.StringReader(text!);
        return PeekHeader(reader);
    }

    private static readonly string[] HeaderKeys =
    {
        "version", "week", "yearIndex", "schoolName", "prefectureId",
        "summaryPhase", "summaryOverall", "summaryWins", "summaryLosses", "summarySpringApp", "summarySummerApp",
        "summaryColor",
    };

    /// <summary>"#RRGGBB" の形か（概要のスクールカラー。それ以外は読まない＝画面は炭色）。</summary>
    public static bool IsHexColor(string? s)
    {
        if (s is null || s.Length != 7 || s[0] != '#') return false;
        for (var i = 1; i < 7; i++)
            if (!Uri.IsHexDigit(s[i])) return false;
        return true;
    }

    private static int? IntOrNull(object? token)
        => token is JsonHeaderScanner.NumberToken n && n.TryInt(out var v) ? v : null;

    /// <summary>概要は6項目そろったときだけ返す（1つでも欠けていれば null＝一覧は「—」）。</summary>
    private static SaveSummary? SummaryOrNull(object?[] v)
        => v[5] is string phase
           && IntOrNull(v[6]) is { } overall && IntOrNull(v[7]) is { } wins && IntOrNull(v[8]) is { } losses
           && IntOrNull(v[9]) is { } spring && IntOrNull(v[10]) is { } summer
            ? new SaveSummary(phase, overall, wins, losses, spring, summer)
            {
                Color = v[11] is string c && IsHexColor(c) ? c : null,
            }
            : null;

    /// <summary>
    /// <see cref="PeekHeader(string?)"/> の流し読み版（issue #660）。値を組み立てずに読み飛ばすので、
    /// 24MB のセーブでも DOM パースより桁違いに軽く、展開後の巨大な文字列も要らない
    /// （呼び出し側は gzip の展開ストリームをそのまま渡せる）。判定は文字列版と同じ:
    /// 文書全体の構文が壊れていれば null、version/week/yearIndex は整数必須、校名は任意。
    /// </summary>
    public static SaveHeader? PeekHeader(System.IO.TextReader reader)
    {
        try
        {
            var v = JsonHeaderScanner.Scan(reader, HeaderKeys);
            if (v[0] is not JsonHeaderScanner.NumberToken ver || !ver.TryInt(out var version)) return null;
            if (v[1] is not JsonHeaderScanner.NumberToken wk || !wk.TryInt(out var week)) return null;
            if (v[2] is not JsonHeaderScanner.NumberToken yi || !yi.TryInt(out var yearIndex)) return null;
            // ⚠ 校名は任意項目（v3以前は無い）。無い・文字列でない＝null で返し、ヘッダ全体は読める扱い
            // （校名が無いだけの旧セーブを「壊れている」表示に落とさない）。
            return new SaveHeader(version, week, yearIndex, v[3] as string)
            {
                PrefectureId = IntOrNull(v[4]),
                Summary = SummaryOrNull(v),
            };
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// 旧版 JSON を現行スキーマへ移行する（issue #507 時点は v1 のみ＝素通し）。版が上がったら
    /// <c>if (version &lt; 2) { ...v1→v2... }</c> のブロックを積み上げる（各版で増えた項目だけ埋める）。
    /// </summary>
    private static JsonObject Migrate(JsonObject root, int version)
    {
        // v1→v2（issue #565）: 大会モードの進行（tournament）が増えた。v1 は「大会中は保存できない」
        // 仕様だったので、v1 のセーブは必ず通常モード＝tournament を null で補うだけでよい。
        if (version < 2 && !root.Has("tournament")) root.Add("tournament", JsonNull.Instance);
        // v2→v3: 施設基金（manager.facilityFund）と年契約（contracts）が増えた。どちらも欠損時の
        // 安全な既定が決まっている（基金0／スカウト網Lv1＝従来のスカウト費と同額）ので、
        // ここで補わず Read 側の Has 分岐で読む＝旧セーブがそのまま開ける。
        // v3→v4（issue #585）: 自校の同定（校名・本拠県・県内地区）が増えた。v3 以前は
        // 神奈川の「桜丘」固定だったので、その値で補う（地区は未設定＝null）。
        if (version < 4)
        {
            if (!root.Has("schoolName")) root.Add("schoolName", "桜丘");
            if (!root.Has("prefectureId")) root.Add("prefectureId", 13);
            if (!root.Has("districtId")) root.Add("districtId", JsonNull.Instance);
        }
        // v4→v5（issue #587）: 入部予定者（3月確定→4月仮入部）が増えた。v4 以前は「年度替わりで
        // その場生成」だったので、予定者を持たない＝null で補う。旧セーブを4月へ進めると
        // RosterLifecycle.AdvanceYear の従来経路（incoming=null＝その場生成）へそのまま落ちる。
        if (version < 5 && !root.Has("incoming")) root.Add("incoming", JsonNull.Instance);
        // v5→v6（issue #588）: 能動勧誘（中学生リストと訪問の状態）が増えた。v5 以前は寮を建てても
        // 勧誘枠が無かったので、リストを持たない＝null で補う（次の秋に初めて作られる）。
        if (version < 6 && !root.Has("recruiting")) root.Add("recruiting", JsonNull.Instance);
        // v6→v7（issue #586）: 教え子名鑑（過年度のドラフト指名確定）が増えた。v6 以前は Unity 側で
        // 指名が一度も走っていなかった＝勲章が存在しえないので、空配列で補う。
        if (version < 7 && !root.Has("draft")) root.Add("draft", new JsonArray());
        // v7→v8（issue #600）: 歴代大会結果（年度別の到達ラウンドと優勝校）が増えた。v7 以前は年度の情報を
        // 累計へ畳んで捨てていた＝過去ぶんは作り直せないので、空配列で補う（通算戦績 records は無傷で残る）。
        // 大会別アーカイブに増えた year は要素ごとの欠損＝Read 側で 0（＝年不明）として読む。
        if (version < 8 && !root.Has("tournamentHistory")) root.Add("tournamentHistory", new JsonArray());
        // ⚠ v9 以降は **別々のブランチが同時に版を上げた**（#634 が v9、#609 が v9、#615 が v10）。
        // ローカル統合時に 11 へ揃え、3つとも「11 未満なら欠けているものを補う」形にした
        // ＝どちらの枝で書いたセーブ（v9/v10）を開いても取りこぼしが出ない。
        // ・nationCareerStats（issue #634）: 全国の学校別成績の通算スコープ。過去ぶんは作り直せないので空配列。
        // ・events（issue #609）: 週次イベントの発火状態（クールダウン・年次フラグ）。未発火＝null。
        // ・trainingBoosts（issue #615）: 期間つきの練習効率補正。効いている補正は存在しえないので空配列。
        if (version < 11 && !root.Has("nationCareerStats")) root.Add("nationCareerStats", new JsonArray());
        if (version < 11 && !root.Has("events")) root.Add("events", JsonNull.Instance);
        if (version < 11 && !root.Has("trainingBoosts")) root.Add("trainingBoosts", new JsonArray());
        // v12（2026-08-15）: 番狂わせ名声デルタの持ち越し。旧セーブは今年度ぶんが無い＝空配列（順当扱い）。
        if (version < 12 && !root.Has("managerPendingUpsetDeltas")) root.Add("managerPendingUpsetDeltas", new JsonArray());
        // v13（issue wire-ai-school-evolve-into-game）: AI校の進化後 Strength/Fame と今年度の校別勝数。
        // 旧セーブは進化が一度も走っていない＝生成値のまま・勝数なし＝どちらも空配列で補う。
        if (version < 13 && !root.Has("nationSchools")) root.Add("nationSchools", new JsonArray());
        if (version < 13 && !root.Has("nationYearWins")) root.Add("nationYearWins", new JsonArray());
        // v14（issue lineup-carry-over-previous-game）: 前回スタメンの記憶。旧セーブは一度も確定していない扱い＝null。
        if (version < 14 && !root.Has("lastLineup")) root.Add("lastLineup", JsonNull.Instance);
        // v15（夏の甲子園）: 全国の県予選スコープ（甲子園の大会展望が引く読み物）と、非対話の甲子園
        // （自校が出場しなかった年の進行体）。旧セーブはどちらも存在しえない＝空配列／null で補う。
        // 自校ぶんの県予選スコープ（stats.prefQualifier）は StatsSaves 側の Has 分岐で読む。
        if (version < 15 && !root.Has("nationPrefQualifierStats")) root.Add("nationPrefQualifierStats", new JsonArray());
        if (version < 15 && !root.Has("koshien")) root.Add("koshien", JsonNull.Instance);
        if (version < 15 && !root.Has("nationKoshienChampionId")) root.Add("nationKoshienChampionId", -1);
        // v16（春のセンバツ）: 観るだけのセンバツ（自校が選ばれていない年の進行体）と、選考発表を待つ32校。
        // 旧セーブはどちらも存在しえない＝null／空配列で補う。
        if (version < 16 && !root.Has("senbatsu")) root.Add("senbatsu", JsonNull.Instance);
        if (version < 16 && !root.Has("pendingSenbatsuFieldIds")) root.Add("pendingSenbatsuFieldIds", new JsonArray());
        if (version < 16 && !root.Has("pendingSenbatsuJinguRegion")) root.Add("pendingSenbatsuJinguRegion", "");
        // v17（センバツの地区大会成績）: 全国の地区大会スコープ（センバツの大会展望が引く読み物）。
        // 旧セーブは存在しえない＝空配列で補う。自校ぶん（stats.regionalQualifier）は StatsSaves 側の
        // Has 分岐で読む。
        if (version < 17 && !root.Has("nationRegionalQualifierStats"))
            root.Add("nationRegionalQualifierStats", new JsonArray());
        // v18（監督の転任システム・設計書04 §1.3）: 監督オファーの保留状態が増えた。
        // 旧セーブは待機が存在しえない＝false/0/空配列で補う。
        if (version < 18)
        {
            if (!root.Has("managerTransferPending")) root.Add("managerTransferPending", false);
            if (!root.Has("managerTransferKind")) root.Add("managerTransferKind", 0);
            if (!root.Has("managerTransferCandidates")) root.Add("managerTransferCandidates", new JsonArray());
        }
        // v19（issue autumn-chain-placements-not-saved）: 大会連鎖の中継値（県大会→甲子園／
        // 県大会→地区大会→明治神宮→センバツ選考）が増えた。旧セーブは一時値として捨てられていて
        // 作り直せないので「未確定」＝null／空配列で補う。ロード直後に連鎖の後段へ入る局面
        // （地区大会・明治神宮の最中のセーブ）だけは旧セーブでは救えず、従来どおり選考が飛ぶ。
        if (version < 19)
        {
            if (!root.Has("lastPrefChampionId")) root.Add("lastPrefChampionId", JsonNull.Instance);
            if (!root.Has("lastAutumnPlacementIds")) root.Add("lastAutumnPlacementIds", new JsonArray());
            if (!root.Has("lastRegionalChampionId")) root.Add("lastRegionalChampionId", JsonNull.Instance);
            if (!root.Has("lastRegionalPlacementIds")) root.Add("lastRegionalPlacementIds", new JsonArray());
            if (!root.Has("lastJinguChampionId")) root.Add("lastJinguChampionId", JsonNull.Instance);
        }
        // v20（issue autumn-district-tournament-not-wired）: 秋季地区予選（AutumnDistrict）→
        // 秋季県大会の中継値が増えた。旧セーブは地区予選という段階が存在しえない＝未確定null で補う
        // （v19 の lastPrefChampionId 等と同じ理由・同じ扱い）。
        if (version < 20 && !root.Has("lastDistrictChampionId"))
            root.Add("lastDistrictChampionId", JsonNull.Instance);
        // v21（issue #641）: 転任で全国に残った学校・監督が率いる生成校。旧セーブは転任で旧校が消えた
        // 状態のまま（差分なし）で読む＝その後の転任から新しい挙動になる。
        if (version < 21 && !root.Has("nationOverlay"))
            root.Add("nationOverlay", NationOverlayToJson(new NationOverlay()));
        // v22（issue #688）: 秋季地区予選から県大会へ進む校が優勝校1校から上位N校に増えた。旧セーブには
        // 進出校の一覧が無い＝空で補い、DistrictEntry は空なら従来どおり優勝校1校だけを使う。
        if (version < 22 && !root.Has("lastDistrictQualifierIds"))
            root.Add("lastDistrictQualifierIds", new JsonArray());
        // v23（issue #772）: 秋季地区予選のブロックリーグ戦。①夏の県大会の順位（ブロックのシード分散の材料）が
        // 増えた＝旧セーブは未確定（空）で補い、その年は全校抽選になる。②大会進行体にリーグ戦の状態
        // （runner.league）が載りうる＝旧セーブには無く、地区予選の途中なら従来どおり勝ち抜き戦として読む。
        if (version < 23 && !root.Has("lastSummerPlacementIds"))
            root.Add("lastSummerPlacementIds", new JsonArray());
        // v24（issue #863）: チームの勢い（自校のみ）が増えた。旧セーブは勢いという概念が存在しえない＝0で補う。
        if (version < 24 && !root.Has("momentumLevel"))
            root.Add("momentumLevel", 0);
        // v25（issue #866）: 成長タイプの分野別化（投球/打撃/守備）。部員1人ぶんの新規キー3つは
        // 安全な既定（null＝基本タイプに従う＝旧セーブと1ビット一致）が決まっているので、ここでは補わず
        // DevelopingPlayerSaves.FromJson の Has 分岐で読む（旧セーブに無いキーは Has で分岐する作法）。
        // 勝敗投手の概念撤去（監督判断2026-08-27）: 投手成績の "w"/"l" キーを書かなくなった。
        // 版は上げない＝項目が減っただけで、旧セーブに残る "w"/"l" は StatsSaves.RestorePitchingInto が
        // 読まずに無視するので支障なく開ける（余分なキーがあるだけ）。
        // v26（issue #867）: 能動勧誘（寮で解禁・recruiting）をスカウト（scouting・年契約「スカウト網」の
        // 段で解禁）へ置き換えた。旧セーブの recruiting キーは読まない（寮の勧誘枠は打ち切り、口説いていた
        // 中学生リストは持ち越せない＝次の秋に新しいスカウト候補で作り直す）。scouting は null で補う。
        if (version < 26 && !root.Has("scouting")) root.Add("scouting", JsonNull.Instance);
        if (version < 26 && !root.Has("scoutFieldSelection")) root.Add("scoutFieldSelection", "Omakase");
        // v27（issue #932・設計書23 §1.5）: 性格を8タイプの列挙から4軸（素直さ・勤勉さ・姿勢＋既存の統率）へ。
        // 部員・AI校の選手1人ぶんのキーなので、ここでは補わず PlayerSaves / DevelopingPlayerSaves が
        // PersonalitySaveMigration で読む（旧タイプのマスの代表値。旧 personalityFactor の残りは隠れた個人差 growthJitter へ（v30）。乱数不使用）。
        // v28（issue #933・設計書23 §2.3）: 自校のバッテリーの積み重ね（組ごとのイニング数）。旧セーブは記録が無い＝空。
        if (version < 28 && !root.Has("batteryInnings")) root.Add("batteryInnings", new JsonArray());
        // v29（issue #934・設計書23 §3.3）: 自校の結束の上下 ΔU。旧セーブは0で補う。
        if (version < 29 && !root.Has("cohesionDelta")) root.Add("cohesionDelta", 0.0);
        // v30（OPEN-QUESTIONS Q47）: 部員・AI校の選手の自主成長の隠れた個人差 growthJitter。選手1人ぶんのキーなので
        // ここでは補わず、PlayerSaves / DevelopingPlayerSaves が読む（v26 以前の部員は旧 personalityFactor の残り、それ以外は0）。
        // v31（issue #946）: 校名の改名表（全国への差分 nationOverlay の renames）。旧セーブは改名なし＝空で補う。
        if (version < 31 && root["nationOverlay"] is JsonObject overlay && !overlay.Has("renames"))
            overlay.Add("renames", new JsonArray());
        // v32（issue #980）: 監督の赴任履歴（歴任校・学校ごとの戦績）。旧セーブは転任の区切りを記録して
        // いない＝退任済みの赴任なし（空配列）・基準値0（＝今の自校通算がそのまま今の赴任ぶん）で補う。
        if (version < 32)
        {
            if (!root.Has("managerPostings")) root.Add("managerPostings", new JsonArray());
            // 今の赴任の就任年度は旧セーブに無い＝在任年数（監督の yearsAtSchool）と暦から推定する。
            if (!root.Has("managerPostingStartYearIndex"))
            {
                var yearsAtSchool = root["manager"] is JsonObject mgr && mgr.Has("yearsAtSchool") ? mgr.Int("yearsAtSchool") : 0;
                var yearIndex = root.Has("yearIndex") ? root.Int("yearIndex") : 1;
                var week = root.Has("week") ? root.Int("week") : 0;
                root.Add("managerPostingStartYearIndex",
                    ManagerPostingYears.EstimateCurrentStartYearIndex(yearIndex, week, yearsAtSchool, new SeasonCalendar()));
            }
            if (!root.Has("managerPostingBaselineWins")) root.Add("managerPostingBaselineWins", 0);
            if (!root.Has("managerPostingBaselineLosses")) root.Add("managerPostingBaselineLosses", 0);
            if (!root.Has("managerPostingBaselineSummerApp")) root.Add("managerPostingBaselineSummerApp", 0);
            if (!root.Has("managerPostingBaselineSpringApp")) root.Add("managerPostingBaselineSpringApp", 0);
        }
        // v33（issue #954）: 夏の敗退直後の引退＝背番号決定待ち（uniformNumberPending）と新チームを発足させた
        // 年度（newTeamStartedYear）。旧セーブは背番号決定待ちなし。発足年度は、第18週の固定フックを
        // もう通過していれば（週が引退週より後）その年度＝発足済み、まだなら 0（未発足）で補う。
        if (version < 33)
        {
            if (!root.Has("uniformNumberPending")) root.Add("uniformNumberPending", false);
            if (!root.Has("newTeamStartedYear"))
            {
                var week = root.Has("week") ? root.Int("week") : 0;
                var yearIndex = root.Has("yearIndex") ? root.Int("yearIndex") : 1;
                root.Add("newTeamStartedYear", week > new SeasonCalendar().SummerRetireWeek ? yearIndex : 0);
            }
        }
        // v33→v34（issue #1027）: 部員ごとの成長推移 "hist" が増えた。キーは記録がある選手にしか書かないので
        // 欠けているのが正常＝ここでは何も埋めない（DevelopingPlayerSaves が欠けたら空として読む）。
        // v35（issue #1082）: 財布を部費1つにまとめた。旧セーブの施設基金（v3〜v34 の "facilityFund"）は部費へ足す
        // （キーは残るが読む側はもう見ない）。
        if (version < 35 && root["manager"] is JsonObject mgr35 && mgr35.Has("facilityFund"))
        {
            mgr35.Add("funds", mgr35.Double("funds") + mgr35.Double("facilityFund"));
        }
        // v36（issue #1114）: 練習試合を最後に消化した絶対週（practiceLastPlayedWeek）。旧セーブは「記録なし」＝null で補う。
        if (version < 36 && !root.Has("practiceLastPlayedWeek")) root.Add("practiceLastPlayedWeek", JsonNull.Instance);
        // v37（issue #1218）: 甲子園の出場年（records[].lastSummer/lastSpring）を実開催の暦年へ揃えた。
        // 旧セーブは夏が年度（YearIndex・1始まり）、春が「年度の暦年」（実開催より1年早い）で積まれていた。
        // 夏は暦年（>=1000）にならないので、1000 未満＝年度とみなして暦へ直す。
        if (version < 37 && root.Has("records")) MigrateKoshienYearsToCalendar(root.Arr("records"));
        // v38（issue #1261）: 他校の配色（schoolColorOverrides）が増えた。旧セーブは配色が学校に付いていない＝空で補う。
        // 成績の古いキーの掃除は JSON では書けない（キー集合の突き合わせ）ので Read の後の DropStaleTransferStats が担う。
        if (version < 38 && !root.Has("schoolColorOverrides")) root.Add("schoolColorOverrides", new JsonArray());
        // v39（issue #1430）: マネージャー（NPC）の入れ替わり（立ち絵番号・学年）が増えた。旧セーブは
        // マネージャーという状態そのものを持たなかった＝「転任で既存の学校に赴任したとき」と同じ扱いで
        // 2年か3年のマネージャーを1人、無作為な見た目で付ける。乱数はこのセーブの母種から Fork した
        // 専用ストリーム（不変条件#2）＝同じセーブを何度読み込んでも同じ人になる。
        if (version < 39 && root["manager"] is JsonObject mgr39 && !mgr39.Has("teamManagerPortrait"))
        {
            var seed = root.Has("masterSeed") ? root.ULong("masterSeed") : 0UL;
            var rng = new Xoshiro256Random(seed ^ 0x1430_0000UL);
            mgr39.Add("teamManagerGrade", rng.NextInt(0, 2) == 0 ? 2 : 3);
            mgr39.Add("teamManagerPortrait", rng.NextInt(1, TeamManagerLifecycle.PortraitCount + 1));
            mgr39.Add("teamManagerOutgoingPortrait", 0);
        }
        // v40（issue #1413）: 自校の公式戦の戦績（matchRecords）が増えた。旧セーブは試合の中身を捨てていた＝空で補う。
        if (version < 40 && !root.Has("matchRecords")) root.Add("matchRecords", new JsonArray());
        // v41（issue #1414）: 卒業生の名前の表（graduates）が増えた。旧セーブは卒業生を roster に本体ごと抱えていた＝
        // 空で補い、roster の卒業生（Grade>3）は読み込み後に MoveGraduatesToNameTable が表へ移す。
        if (version < 41 && !root.Has("graduates")) root.Add("graduates", new JsonArray());
        // v42（issue #1496）: チュートリアルの進み具合（tutorial）が増えた。旧セーブは途中から遊んでいる人＝
        // 「全部見た扱い（もう説明はいらない）」で補う（急に説明を出さない）。乱数不使用。
        if (version < 42 && !root.Has("tutorial")) root.Add("tutorial", TutorialSaves.AllSeenJson());
        // v47（issue #1608）: 戦績の打撃成績の守備位置が「最後に守った位置1つ」から「守った位置の並び」になった。
        // 旧セーブの行は今の位置1つ（途中出場は就いた位置があればそれ、無ければ空）から並びを作る。
        if (version < 47 && root["matchRecords"] is JsonArray mr47) MatchRecordSaves.MigrateToPositionTrail(mr47);
        // v48（issue #1620）: 自校配色にヘルメット（helmet）が増えた。キーが無い旧セーブは読み込み側
        // （CareerSaves.TeamColorsFromJson）が帽子クラウンと同色で補う＝移行ブロックは要らない。
        // v49（issue #1482）: 合宿の見送り（summerCampSkipped/winterCampSkipped）が増えた。キーが無い旧セーブは
        // 読み込み側が false（どちらも行う）で補う＝移行ブロックは要らない。
        // v55（issue #1849）: 「この秋の成績」（stats.autumnSeason/autumnSeasonYear・nationAutumnSeasonStats）が増えた。
        // キーが無い旧セーブは読み込み側が空・年度0（いま秋ではない）で補う＝移行ブロックは要らない。
        // v54（issue #1792）: 部員に投手寄り判定の遊み「前回判定」（pitcherRoleHyst）が増えた。キーが無い旧セーブは
        // 読み込み側（DevelopingPlayerSaves.FromJson）が null で補う＝移行ブロックは要らない
        // （次の LeansPitcher 呼び出しが遊び無しの素の比較で決め、以後はその結果に従う。判定の物差しが
        // 守備位置適性から実際の投手能力へ変わったため、旧セーブの選手も読み込み後は新しい物差しで判定される）。
        // v65（issue #1820）: 今年度の春季大会の勝ち数（managerSpringWinsThisYear）が増えた。キーが無い旧セーブは読み込み側が 0 で補う
        // v66（issue #3571）: 監督の1年の記録（managerYear）が増えた。キーが無ければ空で読むので、移し替えは要らない。
        // ＝移行ブロックは要らない（その年度の春の勝ちだけ、割り引かずに数える）。
        // v53（issue #1580）: 注目試合の再生データ（matchReplays）が増えた。キーが無い旧セーブは読み込み側が空で補う
        // ＝移行ブロックは要らない（過去の試合の入力は残していなかったので復元できない）。
        // v52（issue #1679）: 監督に名伯楽の残り年数（manager.mentorYearsLeft）が増えた。キーが無い旧セーブは
        // 読み込み側（CareerSaves.ManagerFromJson）が0年で補う＝移行ブロックは要らない。
        // v51（issue #1483）: 今年度の大差負け・最初に戦った名将校（managerBlowoutLossThisYear/managerPowerhouseSchoolId）が増えた。
        // キーが無い旧セーブは読み込み側が false／-1 で補う＝移行ブロックは要らない。
        // v50（issue #1493）: 成績に打球データ（平均初速・角度・最長本塁打）・球速・キャリアハイが増えた。キーが無い旧セーブは
        // StatsSaves が未記録（0）で読む＝移行ブロックは要らない（過去の試合は打球・球速を持たない）。
        // v57（issue #1912）: 自校の試合の1球・1打席・1打球の記録（analytics）が増えた。キーが無い旧セーブは
        // 読み込み側が空で補う＝移行ブロックは要らない。
        // v56（issue #1847）: 地区大会・神宮大会の開幕週待ちの控え（出場校・大会名・年度）が増えた。旧仕様は
        // 前段の大会の後始末から即座連鎖し控えが生まれなかったので、旧セーブは「控えなし」（空配列/空文字/0）で補う。
        // 秋の点差・全カード（lastAutumnLossMargins ほか3つ）も増えた。キーが無い旧セーブは読み込み側が空で補う。
        if (version < 56 && !root.Has("pendingRegionalOpeningFieldIds"))
        {
            root.Add("pendingRegionalOpeningFieldIds", new JsonArray());
            root.Add("pendingRegionalOpeningTitle", "");
            root.Add("pendingRegionalOpeningYearIndex", 0);
            root.Add("pendingJinguOpeningFieldIds", new JsonArray());
            root.Add("pendingJinguOpeningTitle", "");
            root.Add("pendingJinguOpeningYearIndex", 0);
            root.Add("pendingJinguOpeningMyRegionPlacementIds", new JsonArray());
        }
        // v58（issue #1992）: 全国ロスター（nationRosters）の選手1人ぶんの能力スナップショットを、
        // キー付きオブジェクトから位置固定の配列へ変える（AiRosterSaves.SnapshotToJsonCompact/FromJsonCompact。
        // 13年目で展開後60MB・読込9.6秒のうち73.8%を占めていた）。読み込み側（AiPlayerFromJson）は
        // "snapshot" の値が配列か旧来のオブジェクトかで分岐する＝版番号を見ずに自己記述で読めるので、
        // ここで木を書き換える移行ブロックは要らない（旧セーブはそのまま PlayerSaves.PlayerFromJson で読む）。
        // v59（issue #1975）: 選手の投手能力に投げ方の癖4つ（"quirk"・圧縮形式は添字7〜10）が増えた。キーが無い旧セーブは
        // 読み込み側が0で読み、読み込み後に DeliveryQuirkSaveMigration が埋める（木は書き換えない）。
        // v60（issue #1975）: 自校の試合の記録の見出しに投手ごとの投げ方（"rl"＝E3・E6〜E8 の元データ）が増えた。
        // キーが無い旧セーブは読み込み側（AnalyticsSaves）が空で読む＝移行ブロックは要らない（過去の試合は「-」）。
        // v61（issue #2192）: 全国ロスター（nationRosters）を学校ごとの詰めたバイト列（RosterBlobSaves）にした。
        // 読み込み側が値の形（配列＝旧・オブジェクト＝新）で分ける＝木を書き換える移行ブロックは要らない。
        // v62（issue #2071）: 自校の試合の記録に打球ごとの平均的な野手での余裕と担当（"am"＝守備の指標 H1〜H4 の元データ）が増えた。
        // キーが無い旧セーブは読み込み側（AnalyticsSaves）が null で読む＝移行ブロックは要らない（過去の試合は数えない）。
        // v63（issue #1818・春季大会⑦）: 春季大会の状態（県大会の順位付き出場校ID"lastSpringPlacementIds"・
        // 夏のシードに使う春の順位"springSeedRanks"とその年度"springSeedRanksYear"）が増えた。これまで
        // 「春季県大会の後始末で即座に使うのでセーブには載せない」としていた一時値を、大会連鎖の中継値
        // （v19と同種）として素直に載せる形へ変えた。キーが無い旧セーブは「春季大会の状態が無い」＝
        // 空リスト/空辞書/0で読む＝移行ブロックは要らない（Read側のHas分岐で吸収）。
        // v64（issue #2072）: 自校の試合の記録に球ごとの「受けた捕手」と「際どい球の判定の確率」（"fr"＝捕手の指標 H8 の元データ）が増えた。
        // キーが無い旧セーブは読み込み側（AnalyticsSaves）が null で読む＝移行ブロックは要らない（過去の試合は数えない）。
        return root;
    }

    /// <summary>
    /// v37 以前のセーブに残る、転任で学校と食い違った成績を捨てる（issue #1261）。
    /// ① 率いている学校の全国側の通算帳簿は、AI校だった頃のIDのまま止まっている（率いている間は自校ストアが持ち、
    /// 手放すときにそちらで置き換える）ので捨てる。② 自校ストアの通算・アーカイブには、#1112 より前の転任で
    /// 区切られなかった前任校の選手の成績が残り得る（記録タブの個人記録で名前が「―」になる）ので、
    /// 今の名簿（卒業生含む）に居ない選手IDを捨てる。名簿が空のセーブは突き合わせられないので触らない。
    /// </summary>
    private static void DropStaleTransferStats(SaveState s)
    {
        if (s.NationOverlay.ManagedSchoolId is { } managed) s.TournamentStats.DropCareerBook(managed);
        if (s.Roster.Count == 0) return;
        var ids = new HashSet<int>();
        foreach (var p in s.Roster) ids.Add(p.Id);
        foreach (var e in s.Graduates.Entries) ids.Add(e.Id);
        s.Stats.RetainOnlyRoster(ids);
    }

    /// <summary>
    /// v40 以前のセーブが roster に抱えていた卒業生（Grade&gt;3）を名前の表へ移し、本体を捨てる（issue #1414）。
    /// 卒業生は年度替わりの昇級に加わらず Grade=4 のまま残るので、学年だけで見分けられる。
    /// 入学・卒業年度は辿れないので 0（不明）。
    /// </summary>
    private static void MoveGraduatesToNameTable(SaveState s)
    {
        var graduated = s.Roster.FindAll(p => p.Grade > 3);
        if (graduated.Count == 0) return;
        s.Graduates.AddLegacy(graduated);
        s.Roster.RemoveAll(p => p.Grade > 3);
    }

    private static JsonArray SchoolColorsToJson(Dictionary<int, TeamColors> colors)
    {
        var ids = new List<int>(colors.Keys);
        ids.Sort();
        var arr = new JsonArray();
        foreach (var id in ids)
            arr.Add(new JsonObject().Add("schoolId", id).Add("colors", CareerSaves.TeamColorsToJson(colors[id])));
        return arr;
    }

    private static Dictionary<int, TeamColors> SchoolColorsFromJson(JsonArray arr)
    {
        var map = new Dictionary<int, TeamColors>();
        foreach (var v in arr.Items)
        {
            var o = v.AsObject();
            if (CareerSaves.TeamColorsFromJson(o["colors"]) is { } c) map[o.Int("schoolId")] = c;
        }
        return map;
    }

    /// <summary>年度1の暦年。v36 以前のセーブの出場年を暦へ直すためだけに使う（Unity の SeasonClock.SeasonBaseYear と同値）。</summary>
    private const int LegacyBaseYear = 2026;

    private static void MigrateKoshienYearsToCalendar(JsonArray records)
    {
        foreach (var v in records.Items)
        {
            var o = v.AsObject();
            if (o.Has("lastSummer") && !o.IsNull("lastSummer") && o.Int("lastSummer") < 1000)
                o.Add("lastSummer", LegacyBaseYear + (o.Int("lastSummer") - 1));
            // 春は暦年で積まれていたが、センバツは年度の翌暦年（1〜3月）に開かれるので1年足す。
            if (o.Has("lastSpring") && !o.IsNull("lastSpring") && o.Int("lastSpring") >= 1000)
                o.Add("lastSpring", o.Int("lastSpring") + 1);
        }
    }

    // ===== 中身の読み書き =====

    private static JsonArray BatteryInningsToJson(IEnumerable<BatteryInningsEntry> entries)
    {
        var a = new JsonArray();
        foreach (var e in entries)
            a.Add(new JsonObject().Add("p", e.PitcherId).Add("c", e.CatcherId).Add("inn", e.Innings));
        return a;
    }

    private static List<BatteryInningsEntry> BatteryInningsFromJson(JsonArray a)
    {
        var list = new List<BatteryInningsEntry>();
        foreach (var v in a.Items)
        {
            var o = v.AsObject();
            list.Add(new BatteryInningsEntry(o.Int("p"), o.Int("c"), o.Double("inn")));
        }
        return list;
    }

    private static SaveState Read(JsonObject root)
    {
        var s = new SaveState
        {
            Version = CurrentVersion,
            MasterSeed = root.ULong("masterSeed"),
            // issue #1228: キーが無い＝母種を混ぜる前のセーブ＝旧い作り方（版は上げない＝欠けても既定値で読める項目）。
            LegacyFixedSeeds = !root.Has("legacyFixedSeeds") || root.Bool("legacyFixedSeeds"),
            // issue #1855: キーが無い＝設定を作る前のセーブ＝「入」で読む（版は上げない＝欠けても既定値で読める項目）。
            LoadSalt = root.Has("loadSalt") ? root.ULong("loadSalt") : 0UL,
            Week = root.Int("week"),
            YearIndex = root.Int("yearIndex"),
            Roster = RosterFromJson(root.Arr("roster")),
            // 採番の続き番号は issue #644 で追加。無い旧セーブは 0＝復元側がロスターと成績から推定する
            // （版は上げない＝欠けても既定値で正しく読める項目の追加）。
            NextPlayerId = root.Has("nextPlayerId") ? root.Int("nextPlayerId") : 0,
            // 卒業生の名前の表は v41 で追加。Migrate が旧セーブへ空配列を補うので素直に読む。
            Graduates = GraduateSaves.FromJson(root.Arr("graduates")),
            // 新設校として始まったか（issue #1615）は版を上げずに足した項目＝キーが無い旧セーブは false。
            SchoolFoundedNew = root.Has("schoolFoundedNew") && root.Bool("schoolFoundedNew"),
            Manager = CareerSaves.ManagerFromJson(root.Obj("manager")),
            Facilities = CareerSaves.FacilitiesFromJson(root.Obj("facilities")),
            // 年契約は v3 で追加。旧セーブ（v1/v2）には無いので、当時と同額・同効果の
            // スカウト網 Lv1 で読む＝その進行の収支を後から変えない（新規ゲームの既定は未契約だが別物）。
            Contracts = root.Has("contracts")
                ? CareerSaves.ContractsFromJson(root.Obj("contracts"))
                : ContractSet.LegacyScoutingLevel1(),
            ManagerLastGrownYear = root.Int("managerLastGrownYear"),
            ManagerGrownWinsBaseline = root.Int("managerGrownWinsBaseline"),
            ManagerGrownKoshienWinsBaseline = root.Has("managerGrownKoshienWinsBaseline") && !root.IsNull("managerGrownKoshienWinsBaseline")
                ? root.Int("managerGrownKoshienWinsBaseline") : (int?)null,
            ManagerPendingDraftFame = root.Has("managerPendingDraftFame") ? root.Double("managerPendingDraftFame") : 0.0,
            ManagerGrownKoshienBaseline = root.Int("managerGrownKoshienBaseline"),
            // 番狂わせデルタは v12 で追加。Migrate が旧セーブへ空配列を補うので素直に読む。
            ManagerPendingUpsetDeltas = DoublesFromJson(root.Arr("managerPendingUpsetDeltas")),
            // 大敗・名将との対戦の年内記録は v51（issue #1483）で追加。キーが無い旧セーブは「なし」で補う。
            ManagerBlowoutLossThisYear = root.Has("managerBlowoutLossThisYear") && root.Bool("managerBlowoutLossThisYear"),
            // 春の勝ち数は v65（issue #1820）で追加。キーが無い旧セーブは 0＝その年だけ割り引かない。
            ManagerSpringWinsThisYear = root.Has("managerSpringWinsThisYear") ? root.Int("managerSpringWinsThisYear") : 0,
            ManagerPowerhouseSchoolId = root.Has("managerPowerhouseSchoolId") ? root.Int("managerPowerhouseSchoolId") : -1,
            // 監督の1年の記録は v66（issue #3571）で追加。無ければ空。
            ManagerYear = ManagerYearLogSaves.FromJson(root.Has("managerYear") ? root["managerYear"] as JsonObject : null),
            // 練習試合の最終消化週は v36 で追加。Migrate が旧セーブへ null を補うので素直に読む。
            PracticeLastPlayedWeek = root.IsNull("practiceLastPlayedWeek") ? null : root.Int("practiceLastPlayedWeek"),
            // その週の試合数は v67（issue #3662）で追加。週に1回だった頃のセーブは、消化していれば1。
            PracticePlayedInLastWeek = root.Has("practicePlayedInLastWeek") ? root.Int("practicePlayedInLastWeek")
                : root.IsNull("practiceLastPlayedWeek") ? 0 : 1,
            // v61（issue #2192）から名簿は詰めたバイト列（オブジェクト）。v60 以前は配列＝形で分けて今までどおり読む。
            NationRosters = root["nationRosters"] is JsonObject blobRosters
                ? RosterBlobSaves.FromJson(blobRosters)
                : NationRostersFromJson(root.Arr("nationRosters")),
            // AI校の進化状態・年間勝数は v13 で追加。Migrate が旧セーブへ空配列を補うので素直に読む。
            NationSchools = NationSchoolsFromJson(root.Arr("nationSchools")),
            NationYearWins = IntMapFromJson(root.Arr("nationYearWins")),
            // 甲子園王者は v15 で追加。Migrate が旧セーブへ -1（未確定）を補うので素直に読む。
            NationKoshienChampionId = root.Int("nationKoshienChampionId"),
            SessionYear = root.Int("sessionYear"),
            NewTeamPending = root.Bool("newTeamPending"),
            NewTeamRetiredNames = RetiredFromJson(root.Arr("newTeamRetired")),
            // 背番号決定待ち・新チーム発足年度は v33 で追加。Migrate が旧セーブへ補うので素直に読む。
            UniformNumberPending = root.Bool("uniformNumberPending"),
            NewTeamStartedYear = root.Int("newTeamStartedYear"),
            // 監督オファー待ちは v18 で追加。Migrate が旧セーブへ false/0/空配列を補うので素直に読む。
            ManagerTransferPending = root.Bool("managerTransferPending"),
            ManagerTransferTalked = root.Has("managerTransferTalked") && root.Bool("managerTransferTalked"),
            ManagerTransferKind = root.Int("managerTransferKind"),
            ManagerTransferCandidates = TransferCandidatesFromJson(root.Arr("managerTransferCandidates")),
            TeamColorOverride = CareerSaves.TeamColorsFromJson(root["teamColorOverride"]),
            // 他校の配色は v38 で追加。Migrate が旧セーブへ空配列を補うので素直に読む。
            SchoolColorOverrides = SchoolColorsFromJson(root.Arr("schoolColorOverrides")),
            // 自校の同定は v4 で追加。Migrate が旧セーブへ既定（桜丘・神奈川・地区なし）を補うので素直に読む。
            // 一覧のカード用の概要（表示専用）。無いセーブは null のまま。
            Summary = root.Has("summaryPhase") && root.Has("summaryOverall")
                ? new SaveSummary(root.Str("summaryPhase") ?? "", root.Int("summaryOverall"),
                    root.Int("summaryWins"), root.Int("summaryLosses"),
                    root.Int("summarySpringApp"), root.Int("summarySummerApp"))
                {
                    Color = root.Has("summaryColor") && root["summaryColor"] is JsonString cs && IsHexColor(cs.Value)
                        ? cs.Value : null,
                }
                : null,
            SchoolName = root.Str("schoolName") ?? "桜丘",
            PrefectureId = root.Int("prefectureId"),
            DistrictId = root["districtId"] is JsonNull ? (int?)null : root.Int("districtId"),
            // 転任で全国に残った学校は v21 で追加。Migrate が旧セーブへ空の差分を補うので素直に読む。
            NationOverlay = NationOverlayFromJson(root.Obj("nationOverlay")),
            // 入部予定者は v5 で追加。Migrate が旧セーブへ null を補うので素直に読む。
            Incoming = IncomingClassSaves.FromJson(root.Has("incoming") ? root["incoming"] : null),
            // 転任した年の乱数の塩（issue #2542）は版を上げずに足した項目＝キーが無い旧セーブは 0/0＝塩なし。
            TransferSaltYear = root.Has("transferSaltYear") ? root.Int("transferSaltYear") : 0,
            TransferSalt = root.Has("transferSalt") ? root.ULong("transferSalt") : 0UL,
            // スカウト（issue #867・v26）は v6〜v25 の能動勧誘（recruiting）を置き換えた。
            // 旧キー recruiting は読まない（寮の勧誘枠はスカウトへ一本化・オーナー決定2026-11-09の8）。
            // Migrate が旧セーブへ scouting=null を補うので素直に読む。
            Scouting = ScoutingSaves.FromJson(root.Has("scouting") ? root["scouting"] : null),
            ScoutFieldSelection = EnumJson.Read<ScoutField>(root.Str("scoutFieldSelection")),
            // 試合ごとの乱数の連番（issue #1249）は版を上げずに足した項目＝キーが無い旧セーブは 0。
            MatchInjurySeq = root.Has("matchInjurySeq") ? root.Int("matchInjurySeq") : 0,
            BigStageSeq = root.Has("bigStageSeq") ? root.Int("bigStageSeq") : 0,
            // 週次イベントの発火状態は v9 で追加。Migrate が旧セーブへ null を補うので素直に読む。
            Events = EventSaves.FromJson(root.Has("events") ? root["events"] : null),
            // チュートリアルの進み具合は v42 で追加。Migrate が旧セーブへ「全部見た扱い」を補うので素直に読む。
            Tutorial = TutorialSaves.FromJson(root.Obj("tutorial")),
            // 練習効率の補正は v10 で追加。Migrate が旧セーブへ空配列を補うので素直に読む。
            TrainingBoosts = EventSaves.BoostsFromJson(root.Arr("trainingBoosts")),
            // 週テンプレート（issue #2583）。キーが無い旧セーブは空（版上げ不要）
            TrainingTemplates = root.Has("trainingTemplates")
                ? DevelopingPlayerSaves.TemplatesFromJson(root.Arr("trainingTemplates")) : new List<TrainingTemplate>(),
            Tournament = TournamentSaves.FromJson(root.Has("tournament") ? root["tournament"] : null),
            // 非対話の甲子園（自校が出場していない年）は v15 で追加。Migrate が旧セーブへ null を補うので素直に読む。
            Koshien = TournamentSaves.FromJson(root.Has("koshien") ? root["koshien"] : null),
            // 非対話のセンバツ・選考発表待ち32校は v16 で追加。Migrate が旧セーブへ null/空配列を補うので素直に読む。
            Senbatsu = TournamentSaves.FromJson(root.Has("senbatsu") ? root["senbatsu"] : null),
            PendingSenbatsuFieldIds = IntsFromJson(root.Arr("pendingSenbatsuFieldIds")),
            LastPrefChampionId = NullableIntFromJson(root, "lastPrefChampionId"),
            LastAutumnPlacementIds = IntsFromJson(root.Arr("lastAutumnPlacementIds")),
            LastAutumnLossMargins = root.Has("lastAutumnLossMargins")
                ? IntMapFromJson(root.Arr("lastAutumnLossMargins")) : new Dictionary<int, int>(),
            LastRegionalLossMargins = root.Has("lastRegionalLossMargins")
                ? IntMapFromJson(root.Arr("lastRegionalLossMargins")) : new Dictionary<int, int>(),
            LastAutumnMatches = root.Has("lastAutumnMatches")
                ? TournamentSaves.MatchesFromJson(root.Arr("lastAutumnMatches")) : new(),
            LastRegionalMatches = root.Has("lastRegionalMatches")
                ? TournamentSaves.MatchesFromJson(root.Arr("lastRegionalMatches")) : new(),
            LastSummerPlacementIds = IntsFromJson(root.Arr("lastSummerPlacementIds")),
            // 春季県大会の順位・夏のシード用の春の順位は春季大会⑦（issue #1818・v63）で追加。キーが無い旧セーブは
            // 「春季大会の状態が無い」＝空/0で読む（Has 分岐・木を書き換える移行ブロックは要らない）。
            LastSpringPlacementIds = root.Has("lastSpringPlacementIds")
                ? IntsFromJson(root.Arr("lastSpringPlacementIds")) : new List<int>(),
            SpringSeedRanks = root.Has("springSeedRanks")
                ? IntMapFromJson(root.Arr("springSeedRanks")) : new Dictionary<int, int>(),
            SpringSeedRanksYear = root.Has("springSeedRanksYear") ? root.Int("springSeedRanksYear") : 0,
            LastDistrictChampionId = NullableIntFromJson(root, "lastDistrictChampionId"),
            LastDistrictQualifierIds = IntsFromJson(root.Arr("lastDistrictQualifierIds")),
            LastRegionalChampionId = NullableIntFromJson(root, "lastRegionalChampionId"),
            LastRegionalPlacementIds = IntsFromJson(root.Arr("lastRegionalPlacementIds")),
            LastJinguChampionId = NullableIntFromJson(root, "lastJinguChampionId"),
            PendingSenbatsuJinguRegion = root.Has("pendingSenbatsuJinguRegion") ? (root.Str("pendingSenbatsuJinguRegion") ?? "") : "",
            // 21世紀枠で選ばれた校（issue #1937）は版を上げず追加。旧セーブに無ければ空＝印なしで読む。
            SenbatsuCenturyIds = root.Has("senbatsuCenturyIds")
                ? IntsFromJson(root.Arr("senbatsuCenturyIds")) : new List<int>(),
            // センバツ出場校の秋の順位（issue #3428）も版を上げず追加。旧セーブに無ければ空＝結果を出さない。
            SenbatsuPlacings = root.Has("senbatsuPlacings")
                ? PlacingsFromJson(root.Arr("senbatsuPlacings")) : new List<Nation.Tournaments.SchoolPlacing>(),
            // 自校が21世紀枠で選ばれたか（issue #2182）。キーの無い旧セーブは false（版は上げない）。
            PendingSenbatsuManagerIsCentury = root.Has("pendingSenbatsuManagerIsCentury") && root.Bool("pendingSenbatsuManagerIsCentury"),
            // 開幕週待ちの控え（issue #1864）は版を上げず追加。旧セーブに無ければ「控えなし」で読む。
            PendingSenbatsuOpeningFieldIds = root.Has("pendingSenbatsuOpeningFieldIds")
                ? IntsFromJson(root.Arr("pendingSenbatsuOpeningFieldIds")) : new List<int>(),
            PendingSenbatsuOpeningTitle = root.Has("pendingSenbatsuOpeningTitle") ? (root.Str("pendingSenbatsuOpeningTitle") ?? "") : "",
            PendingSenbatsuOpeningYearIndex = root.Has("pendingSenbatsuOpeningYearIndex") ? root.Int("pendingSenbatsuOpeningYearIndex") : 0,
            // 地区大会・神宮大会の開幕週待ちの控えは v56 で追加。Migrate が旧セーブへ空配列/空文字/0を補うが、
            // センバツの開幕待ち（上）と同じく Has 分岐でも素直に読めるようにしておく。
            PendingRegionalOpeningFieldIds = root.Has("pendingRegionalOpeningFieldIds")
                ? IntsFromJson(root.Arr("pendingRegionalOpeningFieldIds")) : new List<int>(),
            PendingRegionalOpeningTitle = root.Has("pendingRegionalOpeningTitle") ? (root.Str("pendingRegionalOpeningTitle") ?? "") : "",
            PendingRegionalOpeningYearIndex = root.Has("pendingRegionalOpeningYearIndex") ? root.Int("pendingRegionalOpeningYearIndex") : 0,
            PendingJinguOpeningFieldIds = root.Has("pendingJinguOpeningFieldIds")
                ? IntsFromJson(root.Arr("pendingJinguOpeningFieldIds")) : new List<int>(),
            PendingJinguOpeningTitle = root.Has("pendingJinguOpeningTitle") ? (root.Str("pendingJinguOpeningTitle") ?? "") : "",
            PendingJinguOpeningYearIndex = root.Has("pendingJinguOpeningYearIndex") ? root.Int("pendingJinguOpeningYearIndex") : 0,
            PendingJinguOpeningMyRegionPlacementIds = root.Has("pendingJinguOpeningMyRegionPlacementIds")
                ? IntsFromJson(root.Arr("pendingJinguOpeningMyRegionPlacementIds")) : new List<int>(),
            // 春季地区大会の開幕週待ちの控え（issue #2300）。版数は上げず、項目が無い旧セーブは控えなしで読む。
            PendingSpringRegionalOpeningFieldIds = root.Has("pendingSpringRegionalOpeningFieldIds")
                ? IntsFromJson(root.Arr("pendingSpringRegionalOpeningFieldIds")) : new List<int>(),
            PendingSpringRegionalOpeningTitle = root.Has("pendingSpringRegionalOpeningTitle") ? (root.Str("pendingSpringRegionalOpeningTitle") ?? "") : "",
            PendingSpringRegionalOpeningYearIndex = root.Has("pendingSpringRegionalOpeningYearIndex") ? root.Int("pendingSpringRegionalOpeningYearIndex") : 0,
            // 前回スタメンは v14 で追加。Migrate が旧セーブへ null を補うので素直に読む。
            LastLineup = LineupSaves.FromJson(root["lastLineup"]),
            // 練習試合のBチームの記憶は v67（issue #3662）で追加。無ければ null＝初期案から始まる。
            LastPracticeBLineup = root.Has("lastPracticeBLineup") ? LineupSaves.FromJson(root["lastPracticeBLineup"]) : null,
            // チームの勢いは v24 で追加。Migrate が旧セーブへ0を補うので素直に読む。
            MomentumLevel = root.Int("momentumLevel"),
            PendingMatchPressure = root.Has("pendingMatchPressure") ? root.Int("pendingMatchPressure") : 0,
            // バッテリーの積み重ねは v28 で追加。Migrate が旧セーブへ空配列を補うので素直に読む。
            BatteryInnings = BatteryInningsFromJson(root.Arr("batteryInnings")),
            // 結束の上下は v29 で追加。Migrate が旧セーブへ0を補うので素直に読む。
            CohesionDelta = root.Double("cohesionDelta"),
            // 合宿の見送りは v49（issue #1482）で追加。キーが無い旧セーブは「どちらも行う」＝false。
            SummerCampSkipped = root.Has("summerCampSkipped") && root.Bool("summerCampSkipped"),
            WinterCampSkipped = root.Has("winterCampSkipped") && root.Bool("winterCampSkipped"),
            // 会話で決まった合宿費（issue #2294）。項目が無い旧セーブは 0＝未決定。
            SummerCampCostFixed = root.Has("summerCampCostFixed") ? root.Double("summerCampCostFixed") : 0,
            WinterCampCostFixed = root.Has("winterCampCostFixed") ? root.Double("winterCampCostFixed") : 0,
            // 春季大会の辞退は #1813 で追加（版数は上げない）。キーが無いセーブは「辞退していない」＝0。
            SpringDeclinedYear = root.Has("springDeclinedYear") ? root.Int("springDeclinedYear") : 0,
            // 春季地区予選の免除（issue #1819・版数は上げない）。キーが無いセーブは免除なし。
            SpringExemptIds = root.Has("springExemptIds") ? IntsFromJson(root.Arr("springExemptIds")) : new List<int>(),
            SpringExemptYear = root.Has("springExemptYear") ? root.Int("springExemptYear") : 0,
            // 監督の赴任履歴は v32 で追加。Migrate が旧セーブへ空配列/0を補うので素直に読む。
            ManagerPostings = ManagerPostingSaves.ClosedFromJson(root.Arr("managerPostings")),
            ManagerPostingStartYearIndex = root.Int("managerPostingStartYearIndex"),
            ManagerPostingBaselineWins = root.Int("managerPostingBaselineWins"),
            ManagerPostingBaselineLosses = root.Int("managerPostingBaselineLosses"),
            ManagerPostingBaselineSummerAppearances = root.Int("managerPostingBaselineSummerApp"),
            ManagerPostingBaselineSpringAppearances = root.Int("managerPostingBaselineSpringApp"),
        };

        s.TournamentStats = new NationTournamentStats();
        StatsSaves.RestoreInto(s.TournamentStats, root.Arr("nationTournamentStats"));
        // 通算スコープは v9 で追加。Migrate が旧セーブへ空配列を補うので素直に読む。
        StatsSaves.RestoreCareerInto(s.TournamentStats, root.Arr("nationCareerStats"));
        // 卒業した他校の選手の行は読み込みで落とす（issue #2194・版は上げない＝古いセーブも同じ道で軽くなる）。
        s.TournamentStats.DropCareerOfPlayersNotOn(s.NationRosters);
        // 県予選スコープは v15 で追加。Migrate が旧セーブへ空配列を補うので素直に読む。
        StatsSaves.RestorePrefQualifierInto(s.TournamentStats, root.Arr("nationPrefQualifierStats"));
        // 地区大会スコープは v17 で追加。Migrate が旧セーブへ空配列を補うので素直に読む。
        StatsSaves.RestoreRegionalQualifierInto(s.TournamentStats, root.Arr("nationRegionalQualifierStats"));
        // 秋の道のりスコープ（issue #1850）は版を上げずに足したキー＝無いセーブは「まだ何も打ち直していない」（空・年度0）。
        if (root.Has("nationAutumnQualifierStats"))
            StatsSaves.RestoreAutumnQualifierInto(s.TournamentStats, root.Obj("nationAutumnQualifierStats"));
        else s.TournamentStats.ResetAutumnQualifier(0);
        // この秋の成績（issue #1849）は v55 で追加。無い旧セーブは空・年度0（いま秋ではない）。
        if (root.Has("nationAutumnSeasonStats"))
            StatsSaves.RestoreAutumnSeasonInto(s.TournamentStats, root.Obj("nationAutumnSeasonStats"));
        else s.TournamentStats.ResetAutumnSeason(0);

        s.Stats = new PlayerStatStore();
        StatsSaves.RestoreInto(s.Stats, root.Obj("stats"));

        s.Records = new SchoolRecordBook();
        RecordBookSaves.RestoreInto(s.Records, root.Arr("records"));

        // 教え子名鑑は v7 で追加。Migrate が旧セーブへ空配列を補うので素直に読む。
        s.Draft = new DraftHistory();
        DraftSaves.RestoreInto(s.Draft, root.Arr("draft"));
        // 指名を確定した最後の年度は issue #1731 で追加。キーが無い旧セーブは0（まだ）。
        s.DraftNominatedYearIndex = root.Has("draftNominatedYearIndex") ? root.Int("draftNominatedYearIndex") : 0;

        // 歴代大会結果は v8 で追加。Migrate が旧セーブへ空配列を補うので素直に読む。
        s.TournamentHistory = new TournamentHistory();
        TournamentHistorySaves.RestoreInto(s.TournamentHistory, root.Arr("tournamentHistory"));

        // 戦績は v40 で追加（issue #1413）。Migrate が旧セーブへ空配列を補うので素直に読む。
        s.MatchRecords = new MatchRecordBook();
        MatchRecordSaves.RestoreInto(s.MatchRecords, root.Arr("matchRecords"));

        // 注目試合の再生データは v53 で追加（issue #1580）。キーが無い旧セーブは空（過去の試合の入力は残していなかった）。
        s.MatchReplays = new MatchReplayBook();
        if (root.Has("matchReplays")) MatchReplaySaves.RestoreInto(s.MatchReplays, root.Arr("matchReplays"));

        // 自校の試合の記録は v57 で追加（issue #1912）。キーが無い旧セーブは空（1球の記録は捨てていた）。
        s.Analytics = new AnalyticsEventStore();
        if (root.Has("analytics")) AnalyticsSaves.RestoreInto(s.Analytics, root.Obj("analytics"));

        // 特徴の会話の記録は任意のキー（issue #3672）。無い旧セーブは空＝最初の話からやり直すだけ。
        s.TraitTalks = root.Has("traitTalks") ? TraitTalkSaves.FromJson(root.Arr("traitTalks")) : new List<TraitTalkRecord>();

        // 隠しパラメータの見立て（issue #3455）を本人が持つ前のセーブは、1年生の分を入部予定者の見立てから補う。
        s.Incoming?.CarryOverTo(s.Roster);

        return s;
    }

    private static JsonArray RosterToJson(List<DevelopingPlayer> roster)
    {
        var arr = new JsonArray();
        foreach (var p in roster) arr.Add(DevelopingPlayerSaves.ToJson(p));
        return arr;
    }

    private static List<DevelopingPlayer> RosterFromJson(JsonArray arr)
    {
        var list = new List<DevelopingPlayer>(arr.Count);
        foreach (var v in arr.Items) list.Add(DevelopingPlayerSaves.FromJson(v.AsObject()));
        return list;
    }

    private static List<AiSchoolRoster> NationRostersFromJson(JsonArray arr)
    {
        var list = new List<AiSchoolRoster>(arr.Count);
        foreach (var v in arr.Items) list.Add(AiRosterSaves.SchoolRosterFromJson(v.AsObject()));
        return list;
    }

    // 全国への差分（v21・issue #641）: { managedSchoolId, added: [[id, name, pref, district, strength, fame], ...] }。
    private static JsonObject NationOverlayToJson(NationOverlay o)
    {
        var added = new List<AddedSchool>(o.Added);
        added.Sort((a, b) => a.Id.CompareTo(b.Id));
        var arr = new JsonArray();
        foreach (var a in added)
            arr.Add(new JsonArray()
                .Add(JsonValue.Of(a.Id)).Add(JsonValue.Of(a.Name)).Add(JsonValue.Of(a.PrefectureId))
                .Add(a.DistrictId.HasValue ? JsonValue.Of(a.DistrictId.Value) : JsonNull.Instance)
                .Add(JsonValue.Of(a.Strength)).Add(JsonValue.Of(a.Fame)));
        // 改名（v31・issue #946）: [[id, 幹], ...] を校ID順で。
        var renames = new JsonArray();
        var ids = new List<int>(o.Renames.Keys);
        ids.Sort();
        foreach (var id in ids)
            renames.Add(new JsonArray().Add(JsonValue.Of(id)).Add(JsonValue.Of(o.Renames[id])));
        var json = new JsonObject()
            .Add("managedSchoolId", o.ManagedSchoolId.HasValue ? JsonValue.Of(o.ManagedSchoolId.Value) : JsonNull.Instance)
            .Add("added", arr)
            .Add("renames", renames);
        // 自校の改名前の名前（v31・issue #946）。自校を改名していないときは書かない。
        if (o.ManagerGeneratedName is { } g) json.Add("managerGeneratedName", g);
        return json;
    }

    private static NationOverlay NationOverlayFromJson(JsonObject obj)
    {
        var o = new NationOverlay
        {
            ManagedSchoolId = obj["managedSchoolId"] is JsonNull ? (int?)null : obj.Int("managedSchoolId"),
        };
        foreach (var v in obj.Arr("added").Items)
        {
            var t = v.AsArray();
            o.Added.Add(new AddedSchool(
                ((JsonNumber)t[0]).AsInt(), ((JsonString)t[1]).Value, ((JsonNumber)t[2]).AsInt(),
                t[3] is JsonNull ? (int?)null : ((JsonNumber)t[3]).AsInt(),
                t[4].ToDouble(), t[5].ToDouble()));
        }
        // 改名（v31・issue #946）。旧セーブには無い＝改名なしで読む。
        if (obj.Has("renames"))
            foreach (var v in obj.Arr("renames").Items)
            {
                var t = v.AsArray();
                o.Renames[((JsonNumber)t[0]).AsInt()] = ((JsonString)t[1]).Value;
            }
        if (obj.Has("managerGeneratedName")) o.ManagerGeneratedName = obj.Str("managerGeneratedName");
        return o;
    }

    // AI校の進化状態（v13）: [[id, strength, fame], ...] を校ID順で。4000校×3値なので配列の配列で詰める。
    private static JsonArray NationSchoolsToJson(List<SchoolEvolutionState> states)
    {
        var sorted = new List<SchoolEvolutionState>(states);
        sorted.Sort((a, b) => a.SchoolId.CompareTo(b.SchoolId));
        var arr = new JsonArray();
        foreach (var st in sorted)
            arr.Add(new JsonArray().Add(JsonValue.Of(st.SchoolId)).Add(JsonValue.Of(st.Strength)).Add(JsonValue.Of(st.Fame)));
        return arr;
    }

    private static List<SchoolEvolutionState> NationSchoolsFromJson(JsonArray arr)
    {
        var list = new List<SchoolEvolutionState>(arr.Count);
        foreach (var v in arr.Items)
        {
            var t = v.AsArray();
            list.Add(new SchoolEvolutionState(
                ((JsonNumber)t[0]).AsInt(), t[1].ToDouble(), t[2].ToDouble()));
        }
        return list;
    }

    // 校ID→整数（年間勝数）: [[id, n], ...] を校ID順で。
    private static JsonArray IntMapToJson(Dictionary<int, int> map)
    {
        var ids = new List<int>(map.Keys);
        ids.Sort();
        var arr = new JsonArray();
        foreach (var id in ids) arr.Add(new JsonArray().Add(JsonValue.Of(id)).Add(JsonValue.Of(map[id])));
        return arr;
    }

    private static Dictionary<int, int> IntMapFromJson(JsonArray arr)
    {
        var map = new Dictionary<int, int>(arr.Count);
        foreach (var v in arr.Items)
        {
            var t = v.AsArray();
            map[((JsonNumber)t[0]).AsInt()] = ((JsonNumber)t[1]).AsInt();
        }
        return map;
    }

    private static JsonArray DoublesToJson(List<double> values)
    {
        var arr = new JsonArray();
        foreach (var v in values) arr.Add(JsonValue.Of(v));
        return arr;
    }

    private static List<double> DoublesFromJson(JsonArray arr)
    {
        var list = new List<double>(arr.Count);
        foreach (var v in arr.Items) list.Add(v.ToDouble());
        return list;
    }

    // 校ID列（v16・センバツ選考発表待ちの32校）: [id, id, ...]。
    // 1校＝[校ID, 何番目, 出場校数]
    private static JsonArray PlacingsToJson(List<Nation.Tournaments.SchoolPlacing> values)
    {
        var arr = new JsonArray();
        foreach (var v in values) arr.Add(IntsToJson(new List<int> { v.SchoolId, v.Place, v.Entrants }));
        return arr;
    }

    private static List<Nation.Tournaments.SchoolPlacing> PlacingsFromJson(JsonArray arr)
    {
        var list = new List<Nation.Tournaments.SchoolPlacing>();
        for (var i = 0; i < arr.Count; i++)
        {
            var v = IntsFromJson(arr.Arr(i));
            if (v.Count >= 3) list.Add(new Nation.Tournaments.SchoolPlacing(v[0], v[1], v[2]));
        }
        return list;
    }

    private static JsonArray IntsToJson(List<int> values)
    {
        var arr = new JsonArray();
        foreach (var v in values) arr.Add(JsonValue.Of(v));
        return arr;
    }

    private static List<int> IntsFromJson(JsonArray arr)
    {
        var list = new List<int>(arr.Count);
        foreach (var v in arr.Items) list.Add(((JsonNumber)v).AsInt());
        return list;
    }

    // 校ID1つ（v19・大会連鎖の中継値）。null＝未確定なので JSON null と往復させる。
    private static JsonValue NullableIntToJson(int? value)
        => value.HasValue ? JsonValue.Of(value.Value) : (JsonValue)JsonNull.Instance;

    private static int? NullableIntFromJson(JsonObject root, string key)
        => !root.Has(key) || root[key] is JsonNull ? (int?)null : root.Int(key);

    private static JsonArray RetiredToJson(List<string> names)
    {
        var arr = new JsonArray();
        foreach (var n in names) arr.Add(JsonValue.Of(n));
        return arr;
    }

    private static List<string> RetiredFromJson(JsonArray arr)
    {
        var list = new List<string>(arr.Count);
        foreach (var v in arr.Items) list.Add(((JsonString)v).Value);
        return list;
    }

    // 監督オファーの候補校（v18）: [id, name, prefectureId, districtId|null, strength, fame] の配列。
    private static JsonArray TransferCandidatesToJson(List<TransferCandidate> candidates)
    {
        var arr = new JsonArray();
        foreach (var cand in candidates)
            arr.Add(new JsonArray()
                .Add(JsonValue.Of(cand.SchoolId))
                .Add(JsonValue.Of(cand.SchoolName))
                .Add(JsonValue.Of(cand.PrefectureId))
                .Add(cand.DistrictId.HasValue ? JsonValue.Of(cand.DistrictId.Value) : JsonNull.Instance)
                .Add(JsonValue.Of(cand.Strength))
                .Add(JsonValue.Of(cand.Fame)));
        return arr;
    }

    private static List<TransferCandidate> TransferCandidatesFromJson(JsonArray arr)
    {
        var list = new List<TransferCandidate>(arr.Count);
        foreach (var v in arr.Items)
        {
            var t = v.AsArray();
            list.Add(new TransferCandidate(
                SchoolId: ((JsonNumber)t[0]).AsInt(),
                SchoolName: ((JsonString)t[1]).Value,
                PrefectureId: ((JsonNumber)t[2]).AsInt(),
                DistrictId: t[3] is JsonNull ? (int?)null : ((JsonNumber)t[3]).AsInt(),
                Strength: t[4].ToDouble(),
                Fame: t[5].ToDouble()));
        }
        return list;
    }
}
