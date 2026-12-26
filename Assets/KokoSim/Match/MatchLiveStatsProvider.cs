using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;     // Tiers（ランク段の単一ソース）
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;     // DevelopingPlayer / EffectiveFielding（守備適性の join, issue #452）
using KokoSim.Engine.Stats;
using KokoSim.Unity.Components;  // PitchChartDatum（持ち球ミニチャート, issue #452）
using KokoSim.Unity.Players;     // PlayerDetailState.BuildPitchData（球種チャートの生成は単一ソース, issue #94）
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// ライブ観戦の表示合成（設計書06・不変条件「数値はエンジン集計から引く」）。エンジンのスナップショット
    /// （今日の成績・左右・守備位置・調子の真値）に、Shell 側の単一ソースから通算成績を
    /// <b>(校ID, <see cref="Player.SourceId"/>)</b> をキーに join する（issue #634）。校IDで自校ストアと
    /// 全国ストアを振り分けるのは engine の <see cref="SchoolStatsLookup"/> ＝ここでは集計しない。
    /// <b>選手IDは校ごとに1から振るので、校IDを見ずに引くと相手校の選手に同じ番号の自校選手の成績が出る</b>。
    /// 調子は自校=常に真値、相手校=監督の育成眼に応じた誤認モデル（<see cref="FormModel.Observe"/>）を通す
    /// （設計書02 §3.3, issue #47）。観測ノイズは年度・週で固定した RNG を (校ID, 選手ID) で Fork するため、
    /// 同一試合中は同じ見え方になる（決定論・不変条件#2）。UI 側で数値を再計算しない（表示専用）。
    /// </summary>
    public sealed class MatchLiveStatsProvider
    {
        private readonly SchoolStatsLookup _lookup;
        private readonly IRandomSource _observeRng;
        private readonly FormCoefficients _formCoeff = new();

        public MatchLiveStatsProvider()
        {
            _lookup = NationService.StatsLookup;
            // 試合ごとに固定した決定論ストリーム（年度・週から導出）。生成連番は混ぜない＝画面を開き直す・
            // 再開・ロードしても同じ試合は同じ見え方になる（不変条件#2）。選手ごとの分け方は ConditionOf。
            _observeRng = new Xoshiro256Random(
                0x0BF0_0000UL ^ (ulong)(GameClock.YearIndex * 10000 + GameClock.Week * 100));
        }

        /// <summary>
        /// 調子（自校=常に真値。相手校=育成眼に応じた誤認あり）。相手校の観測ノイズは選手ごとに Fork で固定する
        /// （Fork は親ストリームを進めないため、同一選手は毎回同じ結果になる）。キーは (校ID, <paramref name="sourceId"/>) で、
        /// 選手IDが無い選手だけ <paramref name="name"/> を足して区別する（同姓同名でも誤認が同じにならない）。
        /// <para>自校判定は<b>校ID</b>で行う（issue #634）。永続ロスター（#80）以降は相手校の生成選手も
        /// SourceId を持つので、「SourceId 非 null＝自校」で判定すると相手校の調子まで真値で見えてしまう
        /// ＝育成眼の誤認モデル（#47）が効かない。</para>
        /// </summary>
        public Condition ConditionOf(int schoolId, int? sourceId, double conditionValue, string name) =>
            _lookup.IsManagerSchool(schoolId)
                ? FormModel.Quantize(conditionValue)
                : FormModel.Observe(conditionValue, ManagerService.Manager.TalentEye,
                    _observeRng.Fork(PlayerStreamId(schoolId, sourceId, name)), _formCoeff);

        /// <summary>
        /// その校の選手の調子が推定（監督の目で見た値）か。自校は常に真値＝false、相手校は誤認モデルを通す＝true
        /// （<see cref="ConditionOf"/> と同じ校IDの判定）。表示では顔を透かし縁を点線にする。
        /// </summary>
        public bool IsConditionEstimated(int schoolId) => !_lookup.IsManagerSchool(schoolId);

        // (校ID, 選手ID) → Fork streamId（FNV-1a 64bit）。選手IDは校ごとに1から振られるので校IDと組にする。
        // 選手IDを持たない選手（SourceId=null）は名前で代える（同一試合の同一選手なら常に同じ streamId）。
        private static ulong PlayerStreamId(int schoolId, int? sourceId, string name)
        {
            var hash = 0xcbf29ce484222325UL;
            hash = (hash ^ (ulong)(uint)schoolId) * 0x100000001b3UL;
            if (sourceId is int id)
            {
                hash = (hash ^ (ulong)(uint)id) * 0x100000001b3UL;
                return hash;
            }
            hash = (hash ^ 0xFFFFFFFFUL) * 0x100000001b3UL;
            foreach (var ch in name)
            {
                hash ^= ch;
                hash *= 0x100000001b3UL;
            }
            return hash;
        }

        /// <summary>
        /// 通算の打撃成績（試合数0＝未出場は null）。<paramref name="schoolId"/> が自校なら自校ストア、
        /// それ以外は全国ストアの通算スコープから引く（issue #634）。
        /// </summary>
        public BattingStatLine? CareerBatting(int schoolId, int? sourceId)
        {
            var s = _lookup.Career(schoolId, sourceId);
            return s != null && s.Batting.Games > 0 ? s.Batting : null;
        }

        /// <summary>通算の投手成績（登板0は null）。校IDで自校／全国のストアを振り分ける（issue #634）。</summary>
        public PitchingStatLine? CareerPitching(int schoolId, int? sourceId)
        {
            var s = _lookup.Career(schoolId, sourceId);
            return s != null && s.Pitching.Games > 0 ? s.Pitching : null;
        }

        /// <summary>
        /// 守備適性の9ポジション（投捕一二三遊左中右）の実効守備力の値（<see cref="AptitudeGradesOf"/> と同じ定義・同じ並び）。
        /// 選手交代の比較（9列の表）でランクと数値を並べるのに使う。自校の名簿に居ない選手は null。
        /// </summary>
        public IReadOnlyList<int> AptitudeValuesOf(int schoolId, int? sourceId)
        {
            if (!_lookup.IsManagerSchool(schoolId)) return null;
            var found = FindDeveloping(sourceId);
            if (found == null) return null;
            var values = new List<int>(AptOrder.Length);
            foreach (var pos in AptOrder) values.Add(EffectiveFielding.Rank(found, pos, FieldingCoeff.Default));
            return values;
        }

        /// <summary>
        /// 守備適性の9ポジション（投捕一二三遊左中右）のランク（issue #452）。名簿（RosterService）へ
        /// <see cref="Player.SourceId"/> で join して引く。試合中の <see cref="Player.FieldingByPosition"/> は
        /// 怪我・スランプの補正込みの値なので使わず、通算成績と同じ seam を通す。
        /// <para><b>自校の選手だけ</b>（<paramref name="schoolId"/> で判定・issue #923）。名簿は自校のものしか無く、
        /// 選手IDは校ごとに1から振るので、校IDを見ずに引くと相手校の選手に<b>同じ番号の自校選手</b>の適性が出る。
        /// 相手校・名簿に居ない選手は <b>null</b>。呼び出し側は「—」を出す。</para>
        /// <para>値は<b>実効守備力ランク</b>＝ Fielding × 適性補正（issue #371 でメンバー設定・スタメン設定が
        /// 採った定義と同じ）。生の適性ランクは出さない＝3画面で同じものを見せる。</para>
        /// </summary>
        public IReadOnlyList<string> AptitudeGradesOf(int schoolId, int? sourceId)
        {
            if (!_lookup.IsManagerSchool(schoolId)) return null;
            var found = FindDeveloping(sourceId);
            if (found == null) return null;

            var grades = new List<string>(AptOrder.Length);
            foreach (var pos in AptOrder)
                grades.Add(Tiers.FromStrength(EffectiveFielding.Rank(found, pos, FieldingCoeff.Default)).ToString());
            return grades;
        }

        /// <summary>
        /// 持ち球のミニ球種チャート用データ（issue #452）。
        /// <para><b>自校</b>の選手は名簿へ <see cref="Player.SourceId"/> で join し、選手詳細・メンバー設定・
        /// スタメン設定と同一の生成（<see cref="PlayerDetailState.BuildPitchData(DevelopingPlayer)"/>）で描く
        /// ＝4画面で同じ絵になる（単一ソース, issue #94 案C）。この絵<b>だけ</b>は育成レイヤの値で描く
        /// （怪我補正の乗った試合用の値ではない）。見るのは球種の構成と変化の形であって能力の大小ではない。</para>
        /// <para><b>相手校</b>の選手は育成選手を持たないので、試合用のレパートリーから同じ部品の絵を作る（issue #923）。
        /// 自校か否かは<b>校ID</b>で決める（選手IDは校ごとに1から振る＝校IDを見ずに引くと、相手校の選手に
        /// 同じ番号の自校選手のチャートが出る）。</para>
        /// </summary>
        public List<PitchChartDatum> PitchChartOf(int schoolId, Player player)
        {
            if (player == null) return null;
            // 添える km/h は試合用の実値（怪我補正込み）を使う。比較表から球速の行を落として
            // ここが唯一の球速表示になったので（issue #560）、育成レイヤの Level から出すと
            // 同じ画面の他の行（すべて実値）と食い違う。
            if (!_lookup.IsManagerSchool(schoolId))
            {
                if (player.Pitching == null) return null;
                return PitchData.ToPitchChartData(PlayerDetailState.BuildPitchData(player),
                    (int)System.Math.Round(player.Pitching.MaxVelocityKmh));
            }

            var found = FindDeveloping(player.SourceId);
            if (found == null) return null;
            var topKmh = (int)System.Math.Round(player.Pitching != null
                ? player.Pitching.MaxVelocityKmh
                : PitcherAttributes.VelocityKmhFromLevel(found.Level(AbilityKind.Velocity)));
            return PitchData.ToPitchChartData(PlayerDetailState.BuildPitchData(found), topKmh);
        }

        /// <summary>
        /// 自校の選手の特殊能力（issue #738）。相手校の選手は試合中に開示しない（監督決定 2026-11-02）＝null。
        /// 試合中に変わらない静的情報なので観測データ（MatchLiveSnapshot）には載せず、ここで選手IDから引く。
        /// </summary>
        public KokoSim.Engine.Players.SkillSet OwnSkills(int schoolId, int? sourceId)
            => _lookup.IsManagerSchool(schoolId) ? FindDeveloping(sourceId)?.Skills : null;

        /// <summary>名簿（RosterService）の育成レイヤ選手を <see cref="Player.SourceId"/> で引く（相手校は null）。</summary>
        private static DevelopingPlayer FindDeveloping(int? sourceId)
        {
            if (sourceId is not int id) return null;
            foreach (var p in RosterService.Roster)
                if (p.Id == id) return p;
            return null;
        }

        /// <summary>守備適性の並び。UiComponents.AptitudeStrip の表示順と必ず一致させる。</summary>
        private static readonly FieldPosition[] AptOrder =
        {
            FieldPosition.Pitcher, FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
            FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField,
            FieldPosition.RightField,
        };

        // ── 表示用の短縮ラベル（部品側でなく共通の書式を1箇所に集約） ──

        /// <summary>守備位置の1文字略記（投捕一二三遊左中右・DHは指）。</summary>
        public static string PosAbbr(FieldPosition pos) => FieldPositionNames.Abbr(pos);

        /// <summary>守備位置の2文字表記（HUDは横に余裕があるので1文字略記より読みやすい方を使う）。</summary>
        public static string PosJp(FieldPosition pos) => FieldPositionNames.Kanji2(pos);

        /// <summary>
        /// 登板順の表記（1=先発、2以降は「N番手」）。
        /// <b>マッチアップHUDはこれを使わない</b>——「N番手」は数字＋和文の混植で、当時は Oswald（.f-num）が
        /// 欧文専用だったため Label を分ける作法（設計書16 §2）で HUD 側は <see cref="LivePitcherToday.ReliefOrder"/>
        /// から直接組んでいる（設計書22 で数字も Noto Sans JP になり分けは必須でなくなったが、その組み方を残している）。1ラベルで足りる他の表示用に残してある。
        /// </summary>
        public static string ReliefLabel(int reliefOrder) => reliefOrder <= 1 ? "先発" : reliefOrder + "番手";

        public static string ThrowsLabel(Handedness h) => HandednessLabels.Throws(h);
        public static string BatsLabel(Handedness h) => HandednessLabels.Bats(h);

        // ── 本日の打撃成績（スコアブック略記） ────────────────────────────────
        // 「遊ゴ」「中飛」「右安」「左２」のように守備位置1文字＋結果1文字で書く。
        // 打球の種類・処理野手・方向はエンジンの観測データ（PlayLogEntry の追加フィールド）から引く。
        // 打席単位で持っていない情報（野選・振り逃げ）は結果種別どおりに丸める。

        /// <summary>1打席の結果をスコアブック略記へ。</summary>
        public static string ScorebookAbbr(PlayLogEntry e)
        {
            if (e.IntentionalWalk) return KokoSim.Unity.MatchResult.MatchResultState.IntentionalWalkText;
            switch (e.Result)
            {
                case PlateAppearanceResult.Strikeout: return "三振";
                case PlateAppearanceResult.Walk: return "四球";
                case PlateAppearanceResult.HitByPitch: return "死球";
                case PlateAppearanceResult.HomeRun:
                    // 本塁打は柵越え＝処理野手が居ないので、方向は打球の角度から出す。
                    return e.BattedBearingDeg is double deg ? DirectionAbbr(deg) + "本" : "本塁打";
            }

            var pos = e.FieldedBy is FieldPosition p ? PosAbbr(p) : null;

            switch (e.Result)
            {
                case PlateAppearanceResult.Single: return pos is null ? "安打" : pos + "安";
                case PlateAppearanceResult.Double: return pos is null ? "二塁打" : pos + "２";
                case PlateAppearanceResult.Triple: return pos is null ? "三塁打" : pos + "３";
                case PlateAppearanceResult.ReachedOnError: return pos is null ? "失策" : pos + "失";
            }

            // 以降はインプレーのアウト。犠打・犠飛は打球の種類より先に見る（記録の優先順）。
            if (e.IsSacFly) return "犠飛";
            if (e.IsSacBunt) return "犠打";
            if (pos is null) return "凡退";
            if (e.OutsThisPa >= 2) return pos + "併";
            if (e.BattedClass == BattedBallClass.Liner) return pos + "直";
            // ファウルフライ（issue #830）は記録上「邪飛」（落下点がファウル地域＝方位角±45°超）
            if (e.BattedIsFly && e.BattedBearingDeg is double fb && System.Math.Abs(fb) > 45.0) return pos + "邪飛";
            if (e.BattedIsFly) return pos + "飛";
            return pos + "ゴ";
        }

        /// <summary>打球方向の1文字（左 / 中 / 右）。0=センター、正=一塁側。</summary>
        public static string DirectionAbbr(double bearingDeg) =>
            bearingDeg < -15.0 ? "左" : bearingDeg > 15.0 ? "右" : "中";

        /// <summary>その打席で打者が出塁したか（略記チップの点灯判定）。</summary>
        public static bool Reached(PlateAppearanceResult r) =>
            r is PlateAppearanceResult.Single or PlateAppearanceResult.Double
                or PlateAppearanceResult.Triple or PlateAppearanceResult.HomeRun
                or PlateAppearanceResult.Walk or PlateAppearanceResult.HitByPitch
                or PlateAppearanceResult.ReachedOnError;

        /// <summary>打率表記（.342／通算なしは「—」）。</summary>
        public static string Avg(BattingStatLine? b) => b is null ? "—" : FormatAvg(b.Average);
        /// <summary>打率表記（.342 形式）。1試合ぶんの打率（試合結果画面）もこの書式に揃える。</summary>
        public static string Avg(double average) => FormatAvg(average);
        /// <summary>防御率表記（2.14／登板なしは「—」）。</summary>
        public static string Era(PitchingStatLine? p) => p is null ? "—" : p.EraText;

        /// <summary>
        /// 対決ビューHUD用のライブ打率（通算＋本日の合算, issue #449）。
        /// 表示値＝(通算安打＋本日安打)÷(通算打数＋本日打数)。通算が無い選手（未出場・相手校）は本日分のみで
        /// 計算する（第1打席凡退→.000／安打→1.000）。通算なし かつ 本日打数0 のみ「—」。
        /// </summary>
        public static string LiveAvg(BattingStatLine? career, int todayAtBats, int todayHits)
        {
            var atBats = (career?.AtBats ?? 0) + todayAtBats;
            var hits = (career?.Hits ?? 0) + todayHits;
            return atBats > 0 ? FormatAvg((double)hits / atBats) : "—";
        }

        /// <summary>
        /// 対決ビューHUDの打者の本塁打・打点・盗塁（通算＋本日の合算, issue #1743）。通算は試合前までの値のまま
        /// （試合後に通算へ畳んでも二重に数えない）。通算も本日も無い選手（打数0で数も0）だけ「—」。
        /// </summary>
        public static string LiveCount(BattingStatLine? career, int careerCount, int todayCount, int todayAtBats)
            => career == null && todayCount == 0 && todayAtBats == 0
                ? "—" : (careerCount + todayCount).ToString();

        /// <summary>
        /// 対決ビューHUD用のライブ防御率（通算＋本日の合算, issue #449）。
        /// 表示値＝(通算自責＋本日自責)×27÷(通算アウト＋本日アウト)。通算が無い投手は本日分のみ。
        /// 登板なし かつ 本日アウト0 は「—」。
        /// </summary>
        public static string LiveEra(PitchingStatLine? career, int todayEarnedRuns, int todayOuts)
        {
            var outs = (career?.Outs ?? 0) + todayOuts;
            var earnedRuns = (career?.EarnedRuns ?? 0) + todayEarnedRuns;
            return outs > 0 ? (earnedRuns * 27.0 / outs).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "—";
        }

        /// <summary>今日の成績（例 2-1、打点があれば 2-1 ①）。</summary>
        public static string TodayLine(int atBats, int hits, int rbi)
        {
            var s = atBats + "-" + hits;
            if (rbi > 0) s += " " + CircledRbi(rbi);
            return s;
        }

        private static string FormatAvg(double avg)
        {
            // .342 形式（先頭0を省く）。
            var t = avg.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            return t.StartsWith("0") ? t.Substring(1) : t;
        }

        // （背番号は Player.UniformNumber をエンジン集計から引くため、UI 側の位置フォールバックは廃止）

        // 打点のマル数字（①〜⑳、超過は (n)）。
        private static string CircledRbi(int n)
        {
            const string circled = "①②③④⑤⑥⑦⑧⑨⑩⑪⑫⑬⑭⑮⑯⑰⑱⑲⑳";
            return n >= 1 && n <= circled.Length ? circled[n - 1].ToString() : "(" + n + ")";
        }
    }
}
