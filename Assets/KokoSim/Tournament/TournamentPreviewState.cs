using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using TK = KokoSim.Engine.Season.TournamentKind;

namespace KokoSim.Unity.Tournament
{
    /// <summary>
    /// 大会プレビュー画面の ViewModel（設計書06 §3.5b, mock-tournament-preview.html）。UnityEngine 非依存。
    /// 出場校は「今まさに開催中の大会」（GameSession.Field＝自校＋県内校）を使う。
    /// 注目選手・登録メンバーは実際の対戦相手ラインナップと同一ソース（永続ロスター NationRosters.TeamFor。
    /// StrengthTeamFactory.ForSchool は既定のみ）から組まれるため、展望で見た選手が実戦でそのまま出てくる。
    /// UI（Controller）はこの View を描画するだけ。
    /// </summary>
    public sealed class TournamentPreviewState
    {
        public sealed class ContenderRow
        {
            public string MarkSym;      // ◎ ○ ▲
            public string MarkClass;    // fav / cont / dark（USS 色分け）
            public string MarkLabel;    // 優勝候補 / 対抗 / ダークホース
            public bool IsFavorite;
            /// <summary>自校の行か（開幕の通知で「自校に印が付いた」を煽る・issue #1476）。</summary>
            public bool IsManager;
            /// <summary>センバツの21世紀枠で選ばれた校か（校名の右に「21世紀枠」の印・issue #1937）。</summary>
            public bool IsCentury;
            /// <summary>学校ID（校名は同名・改名で一意でないので、行から学校を引くときはこちら・issue #2366）。</summary>
            public int SchoolId = -1;
            public string Name;
            /// <summary>他県の学校と当たる大会での県名（「兵庫県」）。県内の大会は空（issue #2302・判定は OpponentPrefecture）。</summary>
            public string PrefectureName = "";
            public string TierLetter;   // S..G（gradeチップ）
            public string SeedLabel;    // 第1シード / ノーシード
            public string Blurb;
            /// <summary>戦力の6角形（実際に出る選手から・練習試合の相手画面と同じ物差し・issue #3428）。</summary>
            public List<KokoSim.Unity.Players.RadarAxis> Radar = new List<KokoSim.Unity.Players.RadarAxis>();
        }

        public sealed class NotableRow
        {
            public string Number;       // 背番号（丸バッジ・中立色。投打で塗り分けない, issue #379）
            public string Name;
            public string Sub;          // 校名・学年・投打（パンフレットHTML用の1行）
            public string School;
            public int SchoolId = -1;
            /// <summary>他県の学校と当たる大会での所属校の県名。県内の大会は空（issue #2302）。</summary>
            public string PrefectureName = "";
            public int Grade;           // 学年（1〜3）。画面では学年チップで出す
            public string Hand;
            public string StatLine;     // 最速/防御率 or 打率/本塁打（今大会の実測値, issue #634）
            public string Blurb;
        }

        public sealed class MemberRow
        {
            public string Number;
            public string Name;         // 氏名
            public int Grade;            // 学年（1〜3）。表示は学年チップ
            public string Hand;         // 「右投左打」
            // 成績の6列（issue #1849）。打撃3つ（打率・本塁打・打点）と投手3つ（防御率・投球回・奪三振）を
            // 別々に持つ＝登板した選手の打撃成績も見える。打席が無ければ打撃3つ、登板が無ければ投手3つが「—」。
            public string Avg;
            public string HomeRuns;
            public string Rbi;
            public string Era;
            public string Innings;
            public string StrikeOuts;
        }

        public sealed class RosterBlock
        {
            /// <summary>学校ID（全国の大会には同じ校名の学校が並びうるので、見分けるのはこちら・issue #2489）。</summary>
            public int SchoolId = -1;
            public string SchoolName;
            public string Tag;          // 「総合 A ／ 第1シード」
            public string TierLetter;
            public string Sub;          // チーム寸評
/// <summary>
            /// 直前の大会の結果（「九州大会優勝」・issue #3428）。結果を出さない大会は試合数（「今大会 2試合」）、
            /// 夏の甲子園（全校が県大会の優勝校）と控えの無い古いセーブは空。
            /// </summary>
            public string StatsCaption = "";
            /// <summary>校名の下の1行（「総合 A ／ 九州大会優勝」）。</summary>
            public string TagLine => string.IsNullOrEmpty(StatsCaption) ? Tag : Tag + " ／ " + StatsCaption;
            /// <summary>センバツの21世紀枠で選ばれた校か（見出しの校名の右に「21世紀枠」の印・issue #1937）。</summary>
            public bool IsCentury;
            /// <summary>戦力の6角形（展望カードと同じ物差し・issue #3428）。</summary>
            public List<KokoSim.Unity.Players.RadarAxis> Radar = new List<KokoSim.Unity.Players.RadarAxis>();
            public List<MemberRow> Members;
            /// <summary>「第1シード」など。シードの無い大会・学校は空。</summary>
            public string SeedLabel = "";
            /// <summary>実際に出る選手から出した6つの力。</summary>
            public TeamStrength Strength;
        }

        /// <summary>
        /// 甲子園の出場校一覧の1行（設計書05 §1.1a・要望「N年ぶりN回目が見れる」）。
        /// 左ペインの名簿がこれを並べ、押すと右ペインにその校の詳細（県予選成績まで）が出る。
        /// </summary>
        public sealed class EntrantRow
        {
            /// <summary>学校ID（選択中の行・押した学校はこれで見分ける。校名は同名がありうる・issue #2489）。</summary>
            public int SchoolId = -1;
            public string RegionName;      // 代表（"北北海道" / "神奈川県"）
            public string SchoolName;
            public string TierLetter;      // S..G（ランクチップ）
            public string AppearanceLabel; // 「3年ぶり4回目」「初出場」
            public bool IsManager;         // 自校の行（面で強調）
            public bool IsCentury;         // センバツの21世紀枠で選ばれた校（校名の右に印・issue #1937）
            /// <summary>並び順（49区画の並び＝北から南へ）。表示しない。</summary>
            public int RegionOrder;
        }

        public sealed class View
        {
            public string Title;
            public string Meta;
            public string Lead;
            /// <summary>格付け表の見出し（勝ち抜き戦「優勝争いの構図」／リーグ戦「有力校」。issue #783）。</summary>
            public string ContendersHeading = "優勝争いの構図";
            /// <summary>リーグ戦（地区予選のブロック総当たり・issue #772）の大会か。</summary>
            public bool IsLeague;
            public List<ContenderRow> Contenders = new List<ContenderRow>();
            public List<NotableRow> Notables = new List<NotableRow>();
            /// <summary>出場校の名簿（甲子園のときだけ埋まる。県大会は空＝セクションごと出さない）。</summary>
            public List<EntrantRow> Entrants = new List<EntrantRow>();
        }

        /// <summary>
        /// 校別詳細の成績スコープ（issue 甲子園）。甲子園の展望は<b>県予選</b>、センバツの展望は
        /// <b>地区大会</b>を既定にする（「選手一人一人の[県予選/地区大会]成績が見れる」＝要望）。
        /// 大会が進めば今大会側も見られる。秋の大会（地区予選〜神宮）は<b>この秋</b>の通算（issue #1849）。
        /// </summary>
        public enum StatScope { CurrentTournament, PrefQualifier, RegionalQualifier, Autumn }

        /// <summary>
        /// その大会の展望が既定で見せる成績スコープ。甲子園＝県予選／センバツ＝地区大会／秋の大会＝この秋／
        /// それ以外（夏の県大会・春の大会）＝今大会。
        /// </summary>
        public static StatScope DefaultScopeOf(TK kind)
            => kind == TK.SummerKoshien ? StatScope.PrefQualifier
                : kind == TK.SenbatsuKoshien ? StatScope.RegionalQualifier
                : KokoSim.Engine.Stats.AutumnStatsScope.IsAutumn(kind) ? StatScope.Autumn
                : StatScope.CurrentTournament;

        /// <summary>
        /// 描画時の成績スコープ。大会が替わった（種類か年が違う）ら既定へ戻し、同じ大会の間は選んだ切替を保つ（issue #3013）。
        /// </summary>
        public static StatScope ScopeForTournament(StatScope current, (TK Kind, int Year)? last, (TK Kind, int Year) now)
            => last != now ? DefaultScopeOf(now.Kind) : current;

        /// <summary>大会が開催中でなければ null（呼び出し側は空状態を出す）。</summary>
        public View Build()
        {
            var d = KokoSim.Unity.Shell.GameSession.Current.Display;
            if (d == null || d.Field.Count == 0) return null;

            var kind = d.Kind;
            var (stage, berths, nextStageName) = StageOf(d);
            // 県予選の実測を出せるのは夏の甲子園（KoshienQualifierStatsSim）、地区大会の実測を出せるのは
            // センバツ（SenbatsuQualifierStatsSim）。どちらも開幕前の「直前の大会でどう戦ったか」を見せる。
            var koshien = kind == TK.SummerKoshien;
            var senbatsu = kind == TK.SenbatsuKoshien;
            var statScope = DefaultScopeOf(kind);
            var openEntrants = d.Kind is TK.Regional or TK.SpringRegional or TK.Jingu;
            var showEntrants = koshien || senbatsu || openEntrants;
            // 注目選手・登録メンバーは実戦と同一の永続ロスター（#80）から引く＝展望で見た選手が実戦で出る。
            var preview = TournamentPreviewBuilder.Build(
                d.Title, d.Field, berths: berths, nextStageName: nextStageName,
                yearIndex: KokoSim.Unity.Shell.GameSession.Current.Year,
                teamProvider: TeamFor,
                statsForSchool: id => BlurbBookFor(id, statScope),
                stage: stage,
                phrases: KokoSim.Unity.Shell.PreviewPhrasesProvider.Default,
                strengthCoefficients: KokoSim.Unity.Shell.TeamStrengthCoeff.Default,
                statPeriodLabel: ScopeLabel(statScope),
                springRanks: SpringRanksOf(d.Kind),
                periodForSchool: SenbatsuPeriodOf(d));

            var regionalSeeds = RegionalSeedLabelsOf(d);   // 地区大会は1位校のシード校だけ（issue #2549）
            var v = new View
            {
                Title = preview.Title, Meta = preview.Meta, Lead = preview.Lead,
                ContendersHeading = TournamentPreviewBuilder.ContendersHeading(stage),
                IsLeague = stage.IsLeague(),
            };
            if (showEntrants)
                v.Entrants = koshien ? BuildEntrants(d.Field)
                    : senbatsu ? BuildSenbatsuEntrants(d.Field) : BuildPrefectureEntrants(d.Kind, d.Field);
            var session = KokoSim.Unity.Shell.GameSession.Current;

            // 通算戦績（issue #84）はGameSession側の記録簿にある。展望の行は学校IDを持つ（issue #2366）ので、
            // 校名で引かない＝自校が「高校」付きになって他県のAI校と同じ名前でも別の学校を引かない。
            // 他県の学校と当たる大会（地区大会・神宮・甲子園・センバツ）は、優勝争いの構図と注目選手の校名にも県名を添える
            // （issue #2302。以前は一番下の出場校の名簿にしか無く、1画面目に県名が1つも出なかった）。
            var schoolById = new Dictionary<int, School>();
            foreach (var s in d.Field) schoolById[s.Id] = s;
            string PrefOf(int schoolId) => schoolById.TryGetValue(schoolId, out var sc)
                ? KokoSim.Unity.Shell.OpponentPrefecture.NameFor(d.Kind, sc) : "";
            var records = session.Records;

            foreach (var c in preview.Contenders)
            {
                var history = schoolById.ContainsKey(c.SchoolId)
                    ? KoshienHistoryText(records.For(c.SchoolId), stage)
                    : "";
                v.Contenders.Add(new ContenderRow
                {
                    MarkSym = Sym(c.Mark),
                    MarkClass = MarkClass(c.Mark),
                    MarkLabel = TournamentPreviewBuilder.MarkLabel(c.Mark, stage),
                    IsFavorite = c.Mark == ContenderMark.Favorite,
                    IsManager = c.SchoolId == KokoSim.Unity.Shell.NationService.ManagerSchoolId,
                    IsCentury = schoolById.ContainsKey(c.SchoolId) && IsCentury(d.Kind, c.SchoolId),
                    SchoolId = c.SchoolId,
                    Name = c.Name,
                    PrefectureName = PrefOf(c.SchoolId),
                    TierLetter = c.Tier.ToString(),
                    SeedLabel = regionalSeeds != null
                        ? (regionalSeeds.TryGetValue(c.SchoolId, out var rs) ? rs : "")
                        : TournamentPreviewBuilder.SeedLabel(c.Seed, d.Field.Count, stage),
                    Blurb = history + c.Blurb,
                    Radar = KokoSim.Unity.Shell.TeamRadarAxes.WithoutNumbers(c.Strength),
                });
            }

            foreach (var n in preview.NotablePlayers)
            {
                v.Notables.Add(new NotableRow
                {
                    Number = n.UniformNumber.ToString(),
                    Name = n.Name,
                    Sub = SchoolWithPrefecture(n.SchoolName, PrefOf(n.SchoolId)) + "・" + n.Grade + "年・" + n.HandednessLabel,
                    School = n.SchoolName,
                    SchoolId = n.SchoolId,
                    PrefectureName = PrefOf(n.SchoolId),
                    Grade = n.Grade,
                    Hand = n.HandednessLabel,
                    StatLine = n.StatLine,
                    Blurb = n.Blurb,
                });
            }

            return v;
        }

        /// <summary>注目選手の所属の書き方。県名があれば「明石翔商高校（兵庫県）」、無ければ校名だけ（issue #2302）。</summary>
        internal static string SchoolWithPrefecture(string school, string prefecture)
            => string.IsNullOrEmpty(prefecture) ? school : school + "（" + prefecture + "）";

        /// <summary>
        /// 地区大会（秋・春）のシード欄（校ID→「第Nシード」。載らない校は欄なし）。地区大会以外は null（従来の <see cref="TournamentPreviewBuilder.SeedLabel"/>）。
        /// 抽選と同じ決まり（県大会の順位・地区の draw:）から、1位校のシードがある地区の1位校だけに付ける（issue #2549）。
        /// </summary>
        private static IReadOnlyDictionary<int, string> RegionalSeedLabelsOf(KokoSim.Unity.Shell.TournamentDisplay d)
        {
            if (d.Kind is not (TK.Regional or TK.SpringRegional)) return null;
            var prefId = KokoSim.Unity.Shell.NationService.PrefectureId;
            var fmt = d.Kind == TK.Regional
                ? KokoSim.Unity.Shell.RegionalFormatProvider.ForRegion(PrefectureNames.RegionOf(prefId))
                : KokoSim.Unity.Shell.RegionalFormatProvider.SpringFormatFor(prefId);   // 春の東京は関東大会（issue #1819）
            if (fmt == null) return new Dictionary<int, string>();
            var calendarYear = KokoSim.Unity.Shell.SeasonClock.SeasonBaseYear + (KokoSim.Unity.Shell.GameClock.YearIndex - 1);
            var plan = RegionalDrawPlan.FromFieldOrder(fmt.Draw, d.Field, fmt.HostFor(calendarYear));
            return TournamentPreviewBuilder.RegionalSeedLabels(plan, d.Field);
        }

        /// <summary>
        /// センバツだけ、校ID→秋の成績の大会名（「秋の九州大会」・21世紀枠は「秋の県大会」）。一律に「地区大会」と書くと、
        /// 出ていない学校にも書いてしまう（issue #3427）。
        /// </summary>
        private static System.Func<int, string> SenbatsuPeriodOf(KokoSim.Unity.Shell.TournamentDisplay d)
        {
            if (d.Kind != TK.SenbatsuKoshien) return null;
            var prefOf = new Dictionary<int, int>();
            foreach (var s in d.Field) prefOf[s.Id] = s.PrefectureId;
            return id => prefOf.TryGetValue(id, out var pref) ? SenbatsuQualifierName.For(pref, IsCentury(d.Kind, id)) : null;
        }

        /// <summary>夏の県大会だけ、シードの根拠になる春の順位を渡す（抽選と同じ序列にする・issue #1816）。</summary>
        private static IReadOnlyDictionary<int, int> SpringRanksOf(TK kind)
            => kind == TK.Summer ? KokoSim.Unity.Shell.SpringSeeding.RanksForSummer() : null;

        /// <summary>
        /// 樹形図でクリックされた1校の校別詳細（ベンチ入りメンバー表＋チーム寸評）を組む（issue #189）。
        /// 展望の Contenders（格付け校のみ）とは独立に、出場校なら誰でもオンデマンドで生成できる。
        /// 大会が開催中でない・該当校が見つからない場合は null（呼び出し側は既存ビューのままにする）。
        /// </summary>
        /// <param name="scope">
        /// 成績6列のスコープ。省略したらその大会の既定（<see cref="DefaultScopeOf"/>）。甲子園では<b>県予選</b>を選べる
        /// （設計書05 §1.4b・要望「選手一人一人の県予選成績が見れる」）。
        /// </param>
        public static RosterBlock BuildSchoolDetail(int schoolId, StatScope? requestedScope = null)
        {
            var d = KokoSim.Unity.Shell.GameSession.Current.Display;
            if (d == null || d.Field.Count == 0) return null;
            var scope = requestedScope ?? DefaultScopeOf(d.Kind);

            var school = d.Field.FirstOrDefault(s => s.Id == schoolId);
            if (school == null) return null;

            var session = KokoSim.Unity.Shell.GameSession.Current;
            var (stage, berths, _) = StageOf(d);
            // 寸評の材料（注目選手・予選成績・issue #2099）は展望の一覧（Build）と同じ既定スコープの帳簿から引く
            // ＝表の成績スコープを切り替えても寸評は変わらず、一覧と1校詳細で同じ文になる。
            var blurbScope = DefaultScopeOf(d.Kind);
            var excerpt = TournamentPreviewBuilder.BuildRosterFor(
                school, d.Field, berths: berths, yearIndex: session.Year,
                teamProvider: TeamFor, stage: stage,
                phrases: KokoSim.Unity.Shell.PreviewPhrasesProvider.Default,
                strengthCoefficients: KokoSim.Unity.Shell.TeamStrengthCoeff.Default,
                statsForSchool: id => BlurbBookFor(id, blurbScope),
                springRanks: SpringRanksOf(d.Kind),
                periodForSchool: SenbatsuPeriodOf(d));

            var regionalSeeds = RegionalSeedLabelsOf(d);
            var seedLabel = regionalSeeds != null
                ? (regionalSeeds.TryGetValue(school.Id, out var rs) ? rs : "")
                : excerpt.SeedLabel;

            // 通算戦績（issue #84）は寸評の頭に付け足す（展望の Contenders 行と同じ扱い）。
            var history = KoshienHistoryText(session.Records.For(school.Id), stage);

            // 成績（issue #634 / 設計書05 §1.4b）。裏試合フルシム（#43）と代表校の打ち直しが積んだ実測値を
            // (校ID, 選手ID) で引く。帳簿は校ごとに1回だけ引き、行ごとに引き直さない。
            var book = BookFor(school.Id, scope);

            var block = new RosterBlock
            {
                SchoolId = school.Id,
                SchoolName = excerpt.SchoolName,
                TierLetter = excerpt.Tier.ToString(),
                Tag = "総合 " + excerpt.Tier + (string.IsNullOrEmpty(seedLabel) ? "" : " ／ " + seedLabel),
                Sub = history + excerpt.TeamBlurb,
                StatsCaption = ResultCaption(d.Kind, school) ?? GamesCaption(book, scope),
                IsCentury = IsCentury(d.Kind, school.Id),
                Radar = KokoSim.Unity.Shell.TeamRadarAxes.WithoutNumbers(excerpt.Strength),
                SeedLabel = seedLabel ?? "",
                Strength = excerpt.Strength,
                Members = MembersOf(excerpt, id => book?.Get(id)),
            };
            return block;
        }

        /// <summary>
        /// 大会の無い時期の1校（大会・全国の画面で学校を押したとき）。登録メンバーと通算の成績だけ＝シード・寸評・大会の成績は、
        /// 出場する大会が決まってからの話なので出さない。
        /// </summary>
        public static RosterBlock BuildSchoolProfile(School school)
        {
            var excerpt = TournamentPreviewBuilder.BuildRosterFor(
                school, new[] { school }, berths: 1, yearIndex: KokoSim.Unity.Shell.GameSession.Current.Year,
                teamProvider: TeamFor, strengthCoefficients: KokoSim.Unity.Shell.TeamStrengthCoeff.Default);
            var lookup = KokoSim.Unity.Shell.NationService.StatsLookup;
            return new RosterBlock
            {
                SchoolId = school.Id,
                SchoolName = school.Id == KokoSim.Unity.Shell.NationService.ManagerSchoolId
                    ? KokoSim.Unity.Shell.NationService.ManagerSchoolDisplayName : excerpt.SchoolName,
                TierLetter = excerpt.Tier.ToString(),
                StatsCaption = "通算",
                Strength = excerpt.Strength,
                Members = MembersOf(excerpt, id => lookup.Career(school.Id, id)),
            };
        }

        private static List<MemberRow> MembersOf(RosterExcerpt excerpt, System.Func<int, KokoSim.Engine.Stats.PlayerStats> statsOf)
        {
            var rows = new List<MemberRow>(excerpt.Members.Count);
            foreach (var m in excerpt.Members)
            {
                var row = new MemberRow
                {
                    Number = m.UniformNumber.ToString(),
                    Name = m.Name,
                    Grade = m.Grade,
                    Hand = m.HandednessLabel,
                };
                FillStats(row, statsOf(m.SourceId));
                rows.Add(row);
            }
            return rows;
        }

        /// <summary>
        /// 大会ごとの差分は「見出し文言（stage）」「上位何校が次へ行くか」「次の舞台」の3点だけ。
        /// 3軸・格付け・寸評のロジックは TournamentPreviewBuilder 1本で共通（engine 側で分岐）。
        /// リーグ戦（地区予選のブロック総当たり・issue #772）は各ブロックの上位校が県大会へ進む（issue #783）。
        /// 春も同じリーグ戦をするので、春か秋かは大会の種類で分ける（issue #2600）。
        /// </summary>
        private static (PreviewStage Stage, int Berths, string Next) StageOf(KokoSim.Unity.Shell.TournamentDisplay d)
        {
            if (d.Runner is BlockLeagueRunner league)
                return (PreviewStages.LeagueOf(d.Kind), league.AdvancePerBlock, "県大会");
            // 近畿の出場校決定戦（2校の一発勝負）は本番の地区大会と別の文にする（issue #3013）。
            if (KokoSim.Unity.Shell.RegionalEntry.IsPlayoff(d.Kind, d.Field))
                return (PreviewStage.RegionalPlayoff, 1, "秋季" + PrefectureNames.RegionDisplayName(
                    PrefectureNames.RegionOf(KokoSim.Unity.Shell.NationService.PrefectureId)) + "大会");
            return d.Kind switch
            {
                TK.Summer => (PreviewStage.SummerPrefecture, 1, KokoSim.Engine.Season.DisplayNames.Current.Koshien),
                TK.SummerKoshien => (PreviewStage.SummerKoshien, 1, ""),
                TK.Regional => (PreviewStage.Regional, 1, KokoSim.Engine.Season.DisplayNames.Current.Jingu),
                TK.Jingu => (PreviewStage.Jingu, 1, ""),
                TK.Spring => SpringPrefectureStage(),
                // 勝ち抜き戦の地区予選（ブロックリーグ戦の県は上の BlockLeagueRunner）は上位の進出校が県大会へ（issue #2362）。
                TK.AutumnDistrict => (PreviewStage.Autumn,
                    System.Math.Max(1, KokoSim.Unity.Shell.DistrictPlanProvider.AdvanceForDistrict(
                        KokoSim.Unity.Shell.NationService.PrefectureId, KokoSim.Unity.Shell.NationService.DistrictId ?? 0)),
                    "県大会"),
                TK.SpringDistrict => (PreviewStage.SpringDistrict,
                    System.Math.Max(1, KokoSim.Unity.Shell.DistrictPlanProvider.SpringAdvanceForDistrict(
                        KokoSim.Unity.Shell.NationService.PrefectureId, KokoSim.Unity.Shell.NationService.DistrictId ?? 0,
                        KokoSim.Unity.Shell.GameSession.Current.SpringExemptIdsThisYear.ToHashSet())),
                    "県大会"),
                // 春の地区大会は後に続く大会が無い（issue #1814）＝終着点の文言（issue #2302。以前は秋の県大会に寄せていた）
                TK.SpringRegional => (PreviewStage.SpringRegional, 1, ""),
                TK.SenbatsuKoshien => (PreviewStage.SenbatsuKoshien, 1, ""),
                _ => AutumnPrefectureStage(),
            };
        }

        /// <summary>
        /// 春季県大会の段階・自県の春季地区大会の出場枠・次の大会名（「春季近畿大会」）。県大会が地区大会を兼ねる
        /// 東京・北海道は次の大会が無い＝大会名を空にする（文言側が「〜へ」を書かない・issue #2302）。
        /// </summary>
        private static (PreviewStage Stage, int Berths, string Next) SpringPrefectureStage()
        {
            var prefId = KokoSim.Unity.Shell.NationService.PrefectureId;
            var fmt = KokoSim.Unity.Shell.RegionalFormatProvider.SpringFormatFor(prefId);   // 春の東京は関東大会（issue #1819）
            if (fmt == null || fmt.SinglePrefecture) return (PreviewStage.Spring, 1, "");
            var region = fmt.Region;
            var calendarYear = KokoSim.Unity.Shell.SeasonClock.SeasonBaseYear + (KokoSim.Unity.Shell.GameClock.YearIndex - 1);
            var berths = System.Math.Max(1, fmt.BerthsFor(PrefectureNames.JisOrder[prefId], calendarYear));
            return (PreviewStage.Spring, berths, "春季" + PrefectureNames.RegionDisplayName(region) + "大会");
        }

        /// <summary>
        /// 秋季県大会の段階・自県の地区大会の出場枠・次の大会名（「秋季東北大会」）。県大会が地区大会を兼ねる
        /// 東京・北海道は優勝校がそのまま明治神宮大会へ（枠1・issue #2507）。近畿の3位決定戦には触れず直接枠だけ書く（オーナー決定）。
        /// </summary>
        private static (PreviewStage Stage, int Berths, string Next) AutumnPrefectureStage()
            => AutumnPrefectureStageFor(KokoSim.Unity.Shell.NationService.PrefectureId,
                KokoSim.Unity.Shell.SeasonClock.SeasonBaseYear + (KokoSim.Unity.Shell.GameClock.YearIndex - 1));

        public static (PreviewStage Stage, int Berths, string Next) AutumnPrefectureStageFor(int prefId, int calendarYear)
        {
            var fmt = KokoSim.Unity.Shell.RegionalFormatProvider.ForRegion(PrefectureNames.RegionOf(prefId));
            if (fmt == null) return (PreviewStage.Autumn, 2, "地区大会");
            if (fmt.SinglePrefecture) return (PreviewStage.Autumn, 1, KokoSim.Engine.Season.DisplayNames.Current.Jingu);
            var berths = System.Math.Max(1, fmt.BerthsFor(PrefectureNames.JisOrder[prefId], calendarYear));
            return (PreviewStage.Autumn, berths, "秋季" + PrefectureNames.RegionDisplayName(fmt.Region) + "大会");
        }

        /// <summary>
        /// リーグ戦の大会パンフレット（issue #783）に載せる登録メンバー。**自校ブロックの学校だけ**
        /// （地区予選は校数が多く、全校載せると紙面が長くなりすぎる）。並びは自校ブロックの順位表の順。
        /// </summary>
        public static List<TournamentPamphletHtml.School> BuildLeaguePamphletSchools(
            IReadOnlyList<LeagueBlockView> blocks)
        {
            var list = new List<TournamentPamphletHtml.School>();
            var own = blocks.FirstOrDefault(b => b.IsManagerBlock);
            if (own == null) return list;
            foreach (var st in own.Standings)
            {
                var block = BuildSchoolDetail(st.SchoolId);
                if (block == null) continue;
                list.Add(new TournamentPamphletHtml.School { Block = block, IsManager = st.IsManager });
            }
            return ManagerFirst(list);
        }

        /// <summary>自校（IsManager）を先頭へ移す。残りの並びは保つ。自校が居なければそのまま。</summary>
        public static List<TournamentPamphletHtml.School> ManagerFirst(List<TournamentPamphletHtml.School> list)
        {
            var idx = list.FindIndex(s => s.IsManager);
            if (idx <= 0) return list;
            var own = list[idx];
            list.RemoveAt(idx);
            list.Insert(0, own);
            return list;
        }

        /// <summary>
        /// 大会パンフレット（HTML・issue #645）に載せる出場全校の登録メンバー。並びは自校が出場していれば自校が先頭、
        /// 残りは甲子園・センバツが出場校名簿（北から南）、県大会はトーナメント表の端の上から。
        /// 成績スコープは画面の既定と同じ＝甲子園は県予選、センバツは地区大会、秋の大会はこの秋、それ以外は今大会。
        /// </summary>
        public static List<TournamentPamphletHtml.School> BuildPamphletSchools(
            View view, KokoSim.Engine.Nation.Tournaments.NewspaperBracket bracket)
        {
            var d = KokoSim.Unity.Shell.GameSession.Current.Display;
            var list = new List<TournamentPamphletHtml.School>();
            if (d == null) return list;
            var scope = DefaultScopeOf(d.Kind);
            var managerId = KokoSim.Unity.Shell.NationService.ManagerSchoolId;

            // 学校は学校IDで数える。校名で数えると、同名の2校目が冊子から抜ける（issue #2489）。
            var order = new List<(int Id, string Region)>();
            if (view.Entrants.Count > 0) foreach (var e in view.Entrants) order.Add((e.SchoolId, e.RegionName));
            else foreach (var l in bracket.Leaves) if (l.SchoolId is int id) order.Add((id, ""));
            // 表に載らなかった出場校（端が組まれる前など）も落とさない。
            var seen = new HashSet<int>(order.Select(o => o.Id));
            foreach (var s in d.Field) if (seen.Add(s.Id)) order.Add((s.Id, ""));

            var done = new HashSet<int>();
            foreach (var (id, region) in order)
            {
                if (!done.Add(id)) continue;
                var block = BuildSchoolDetail(id, scope);
                if (block == null) continue;
                list.Add(new TournamentPamphletHtml.School { Block = block, Region = region, IsManager = id == managerId });
            }
            return ManagerFirst(list);
        }

        /// <summary>
        /// 甲子園の出場校名簿（要望「N年ぶりN回目が見れる」）。並びは<b>代表の区画Id順</b>
        /// ＝北から南へ（実際の出場校一覧と同じ読み順）。同じ区画の中は校名の順（同名の2校の順は決めていない）。
        ///
        /// <para>「N年ぶりN回目」は engine の <see cref="AppearanceLabel"/> が
        /// 出場を記録した時点で焼いた文言（<see cref="SchoolRecord.SummerAppearanceLabel"/>）。
        /// <b>UI で数え直さない</b>＝出場回数の数え方が2箇所に散らない。</para>
        /// </summary>
        private static List<EntrantRow> BuildEntrants(IReadOnlyList<School> field)
        {
            var prefectures = KokoSim.Unity.Shell.NationService.Nation.Prefectures;
            var records = KokoSim.Unity.Shell.GameSession.Current.Records;
            var managerId = KokoSim.Unity.Shell.NationService.ManagerSchoolId;
            // 49区画は JIS順（北海道→沖縄）に並んでいる＝この並びの添字がそのまま「北から南へ」。
            // 校名や区画名の文字列で並べると読み順が崩れる（"三重県" < "京都府" < "佐賀県" になる）。
            var regions = SummerRegions.Build(prefectures);

            var rows = new List<EntrantRow>(field.Count);
            foreach (var s in field)
            {
                var order = int.MaxValue;
                var name = "";
                for (var i = 0; i < regions.Count; i++)
                    if (regions[i].Contains(s)) { order = i; name = regions[i].Name; break; }
                if (name.Length == 0 && s.Id == managerId)
                {
                    // 自校は専用IDで Contains がどの区画にも一致しない。DistrictId から実際に戦った区画
                    // （分割県なら北北海道/南北海道等）を決め直す＝TournamentEntry.BuildField と同じ区画。
                    var region = SummerRegions.RegionFor(prefectures, s.PrefectureId, s.DistrictId);
                    name = region.Name;
                    for (var i = 0; i < regions.Count; i++)
                        if (regions[i] == region) { order = i; break; }
                }
                else if (name.Length == 0)
                {
                    // どの区画にも属さない（想定外の学校）。県名へ落として県の位置へ並べる。
                    name = SummerRegions.NameOf(prefectures, s);
                    for (var i = 0; i < regions.Count; i++)
                        if (regions[i].PrefectureId == s.PrefectureId) { order = i; break; }
                }

                var label = records.For(s.Id).SummerAppearanceLabel;
                rows.Add(new EntrantRow
                {
                    SchoolId = s.Id,
                    RegionName = name,
                    SchoolName = s.Name,
                    TierLetter = ScoutedTier(s).ToString(),
                    // 未記録（旧セーブから来た年など）は空にせず「出場」と出す＝空欄で列が抜けたように見せない。
                    AppearanceLabel = string.IsNullOrEmpty(label) ? "出場" : label,
                    IsManager = s.Id == managerId,
                    RegionOrder = order,
                });
            }
            rows.Sort((a, b) =>
            {
                var c = a.RegionOrder.CompareTo(b.RegionOrder);
                return c != 0 ? c : string.CompareOrdinal(a.SchoolName, b.SchoolName);
            });
            return rows;
        }

        /// <summary>
        /// センバツの21世紀枠で選ばれた校か（issue #1937）。印を出すのはセンバツの展望だけ＝夏の甲子園や
        /// 秋の大会では同じ校でも出さない。選ばれた校は選考の時点で控えた <c>GameSession.SenbatsuCenturyIds</c> から引く。
        /// </summary>
        public static bool IsCentury(TK kind, int schoolId)
            => kind == TK.SenbatsuKoshien
               && KokoSim.Unity.Shell.GameSession.Current.SenbatsuCenturyIds.Contains(schoolId);

        /// <summary>
        /// センバツ本戦の出場校名簿（<see cref="BuildEntrants"/> のセンバツ版）。夏と違い分割区画
        /// （北北海道/南北海道等）の概念が無く1校=1都道府県なので県IDがそのまま JIS 順（北→南）になる
        /// （<see cref="PrefectureNames.JisOrder"/> は県IDを添字とする配列＝県ID自体が既に北から南への通し番号）。
        /// 「N年ぶりN回目」は <see cref="SchoolRecord.SpringAppearanceLabel"/>（春の出場歴）を使う。
        /// </summary>
        private static List<EntrantRow> BuildSenbatsuEntrants(IReadOnlyList<School> field)
        {
            var records = KokoSim.Unity.Shell.GameSession.Current.Records;
            var managerId = KokoSim.Unity.Shell.NationService.ManagerSchoolId;

            var rows = new List<EntrantRow>(field.Count);
            foreach (var s in field)
            {
                var label = records.For(s.Id).SpringAppearanceLabel;
                rows.Add(new EntrantRow
                {
                    SchoolId = s.Id,
                    RegionName = PrefectureNames.JapaneseOf(s.PrefectureId),
                    SchoolName = s.Name,
                    TierLetter = ScoutedTier(s).ToString(),
                    AppearanceLabel = string.IsNullOrEmpty(label) ? "出場" : label,
                    IsManager = s.Id == managerId,
                    IsCentury = IsCentury(TK.SenbatsuKoshien, s.Id),
                    RegionOrder = s.PrefectureId,
                });
            }
            rows.Sort((a, b) =>
            {
                var c = a.RegionOrder.CompareTo(b.RegionOrder);
                return c != 0 ? c : string.CompareOrdinal(a.SchoolName, b.SchoolName);
            });
            return rows;
        }

        /// <summary>
        /// 地区大会・神宮大会の出場校名簿（issue #1848）。他県の学校と当たる大会なので、県名を「代表」の列に出す。
        /// 出場歴の文言（N年ぶりN回目）は無い大会＝<see cref="EntrantRow.AppearanceLabel"/> は空で、画面は出場の列を出さない。
        /// 並びはセンバツと同じ県ID順（北→南）。
        /// </summary>
        private static List<EntrantRow> BuildPrefectureEntrants(TK kind, IReadOnlyList<School> field)
        {
            var managerId = KokoSim.Unity.Shell.NationService.ManagerSchoolId;
            var rows = new List<EntrantRow>(field.Count);
            foreach (var s in field)
            {
                rows.Add(new EntrantRow
                {
                    SchoolId = s.Id,
                    RegionName = KokoSim.Unity.Shell.OpponentPrefecture.NameFor(kind, s),
                    SchoolName = s.Name,
                    TierLetter = ScoutedTier(s).ToString(),
                    AppearanceLabel = "",
                    IsManager = s.Id == managerId,
                    RegionOrder = s.PrefectureId,
                });
            }
            rows.Sort((a, b) =>
            {
                var c = a.RegionOrder.CompareTo(b.RegionOrder);
                return c != 0 ? c : string.CompareOrdinal(a.SchoolName, b.SchoolName);
            });
            return rows;
        }

        /// <summary>成績スコープ→校の帳簿（振り分けは engine の <see cref="SchoolStatsLookup"/> 1箇所）。</summary>
        private static KokoSim.Engine.Stats.StatBook BookFor(int schoolId, StatScope scope)
        {
            var lookup = KokoSim.Unity.Shell.NationService.StatsLookup;
            return scope switch
            {
                StatScope.PrefQualifier => lookup.PrefQualifierBook(schoolId),
                StatScope.RegionalQualifier => lookup.RegionalQualifierBook(schoolId),
                StatScope.Autumn => lookup.AutumnSeasonBook(schoolId),
                _ => lookup.CurrentTournamentBook(schoolId),
            };
        }

        /// <summary>
        /// 紹介文の材料にする成績。裏で打ち直している途中の学校は null（成績に触れない文になる）＝途中の数字を大会の成績として
        /// 書かない（issue #3427）。
        /// </summary>
        internal static KokoSim.Engine.Stats.StatBook BlurbBookFor(int schoolId, StatScope scope)
            => KokoSim.Unity.Shell.BackgroundSims.IsReplayingQualifier(schoolId) ? null : BookFor(schoolId, scope);

        /// <summary>
        /// 出場校1校のチーム（登録メンバー・注目選手の材料）。相手校は永続ロスター（#80）＝実戦と同一ソース。
        /// <b>自校だけは実戦と同じ入口（<see cref="KokoSim.Unity.Shell.PlayerMatchResolver.BuildManagerTeam"/>）
        /// から組む</b>——自校ID（-1）を全国ロスターへ渡すと架空の部員が生成され、実在しない選手名の表で
        /// メンバー表が出る（issue #634 の実装中に発見。成績列を足すと、その架空の名前に自校選手の
        /// 成績が並ぶ＝「出ていない選手が出たことになる」）。
        /// </summary>
        private static KokoSim.Engine.Match.Game.Team TeamFor(School school, int year)
            => school.Id == KokoSim.Unity.Shell.NationService.ManagerSchoolId
                ? KokoSim.Unity.Shell.PlayerMatchResolver.BuildManagerTeam(school.Name)
                : KokoSim.Unity.Shell.NationService.Rosters.TeamFor(school, year);

        /// <summary>
        /// トーナメント表の校名の横に出すランク（issue #2302）。出場校の名簿と同じく偵察結果の総合（<see cref="ScoutedTier"/>）。
        /// 学校ID→文字の表を描くたびに1回だけ組む（大会が開催中でなければ空の表＝チップを出さない）。
        /// </summary>
        internal static System.Func<int?, string> BracketTierLookup()
        {
            var d = KokoSim.Unity.Shell.GameSession.Current.Display;
            var byId = new Dictionary<int, string>();
            if (d != null)
                foreach (var s in d.Field) byId[s.Id] = ScoutedTier(s).ToString();
            return id => id is int key && byId.TryGetValue(key, out var t) ? t : "";
        }

        /// <summary>出場校名簿の等級。展望・校別詳細と同じく偵察結果（実際に出るチームの総合）から引く（#1303）。</summary>
        private static Tier ScoutedTier(School school)
            => ScoutedTeamProfile.OverallTier(
                TeamFor(school, KokoSim.Unity.Shell.GameSession.Current.Year),
                KokoSim.Unity.Shell.TeamStrengthCoeff.Default);

        /// <summary>
        /// 成績の6セル（issue #1849）。打撃（打率・本塁打・打点）と投手（防御率・投球回・奪三振）を<b>別々に</b>埋める＝
        /// 登板した選手にも打撃成績が出る。打席が無ければ打撃3つ、登板が無ければ投手3つが「—」。
        /// 表は背番号順の1本のまま（ライブ観戦の控え行と同じ作法, #381）。
        /// </summary>
        internal static void FillStats(MemberRow row, KokoSim.Engine.Stats.PlayerStats stats)
        {
            row.Avg = row.HomeRuns = row.Rbi = row.Era = row.Innings = row.StrikeOuts = "—";
            if (stats == null) return;

            if (stats.Batting.PlateAppearances > 0)
            {
                // 打数0（犠飛・四球だけ）は打率だけ「—」のまま。本塁打・打点は打席があれば数字で出す（issue #3013）。
                if (stats.Batting.AtBats > 0) row.Avg = KokoSim.Unity.Match.MatchLiveStatsProvider.Avg(stats.Batting.Average);
                row.HomeRuns = stats.Batting.HomeRuns.ToString();
                row.Rbi = stats.Batting.Rbi.ToString();
            }
            if (stats.Pitching.Games > 0)
            {
                row.Era = stats.Pitching.EraText;
                row.Innings = stats.Pitching.InningsText;
                row.StrikeOuts = stats.Pitching.StrikeOuts.ToString();
            }
        }

        /// <summary>
        /// 直前の大会の結果（「九州大会優勝」・issue #3428）。文は engine の <see cref="QualifierResultText"/> が組む。
        /// null＝結果を出す大会ではない（試合数を出す）。空＝出すものが無い（夏の甲子園は全校が県大会の優勝校・控えの無い古いセーブ）。
        /// </summary>
        internal static string ResultCaption(TK kind, School school) => kind switch
        {
            TK.SenbatsuKoshien => QualifierResultText.Senbatsu(school.PrefectureId, IsCentury(kind, school.Id),
                KokoSim.Unity.Shell.GameSession.Current.SenbatsuPlacings.Find(p => p.SchoolId == school.Id)),
            TK.Jingu => QualifierResultText.Jingu(school.PrefectureId),
            TK.Regional => QualifierResultText.Prefecture(school.PrefectureId, KokoSim.Unity.Shell.SenbatsuEntry.AutumnPlacingOf(school)),
            TK.SummerKoshien => "",
            _ => null,
        };

        /// <summary>その校がそのスコープで消化した試合数（選手ごとの出場試合数の最大＝先発で全試合出た選手の数）。</summary>
        private static string GamesCaption(KokoSim.Engine.Stats.StatBook book, StatScope scope)
        {
            var games = 0;
            if (book != null)
                foreach (var kv in book.Players)
                {
                    var p = kv.Value;
                    if (p.Batting.Games > games) games = p.Batting.Games;
                    if (p.Pitching.Games > games) games = p.Pitching.Games;
                }
            var label = ScopeLabel(scope);
            return games > 0 ? label + " " + games + "試合" : label + " まだ試合なし";
        }

        /// <summary>成績スコープの呼び名（表の見出し・キャプション・タブが同じ語を使う）。</summary>
        public static string ScopeLabel(StatScope scope) => scope switch
        {
            StatScope.PrefQualifier => "県予選",
            StatScope.RegionalQualifier => "地区大会",
            StatScope.Autumn => "この秋",
            _ => "今大会",
        };

        /// <summary>
        /// 優勝候補行の寸評に添える甲子園出場歴（issue #84「甲子園 夏5回・春2回」等）。未出場は空文字。
        /// 最高成績が準優勝以上なら添える。
        /// </summary>
        private static string KoshienHistoryText(SchoolRecord r, KokoSim.Engine.Nation.Tournaments.PreviewStage stage)
            => KokoSim.Engine.Nation.Tournaments.KoshienHistoryWriter.Text(
                r, stage, KokoSim.Engine.Season.DisplayNames.Current.Koshien);

        private static string Sym(ContenderMark m) => m switch
        {
            ContenderMark.Favorite => "◎",
            ContenderMark.Contender => "○",
            ContenderMark.DarkHorse => "▲",
            _ => "",
        };

        private static string MarkClass(ContenderMark m) => m switch
        {
            ContenderMark.Favorite => "fav",
            ContenderMark.Contender => "cont",
            ContenderMark.DarkHorse => "dark",
            _ => "cont",
        };

    }
}
