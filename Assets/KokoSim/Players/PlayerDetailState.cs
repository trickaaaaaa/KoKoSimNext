// ViewModel層（設計書06 §3.3 選手詳細、mock: 野球部監督GM standalone-src 「選手詳細」画面）。
// UnityEngine 非依存。一覧(PlayerListState)と同じ共有ロスター(RosterService)を参照し、安定 index で1名を開く。
// 成長推移は AbilityHistory、成績は PlayerStatStore の実データ。球種の物理計測値は未接続のため空状態を正直に表示する。
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KokoSim.Engine.Match.Timeline.Playback;   // 守備力の図のカード（MatchScoutView）
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Unity.Components;   // PitchChartDatum（球種チャート部品への詰め替え, issue #94）
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Players
{
    /// <summary>能力1行（ラベル・内部値・等級・バー割合0〜1）。バー色は等級から部品側で決まる（RankPalette）。</summary>
    public sealed class AbilityBar
    {
        public string Label = "";
        public int Value;
        public string Grade = "D";
        public float Pct;
        // スタミナ＝目安投球数（issue #356）: 上限がないので 0〜100 バーを出さず「数値＋和文単位」で見せる。
        public bool HideBar;      // true: バーもランクチップも出さない
        public string Unit = "";  // 非空かつ HideBar のとき Value をこの単位付きで表示（例「135球」）
    }

    /// <summary>隠しパラメータ1項（未判明なら Known=false で「？」）。</summary>
    public sealed class HiddenParam
    {
        public string Key = "";
        public string Value = "";
        public bool Known;
        /// <summary>性格の行だけ: 4軸の見立て（設計書23 §4・issue #935）。他の行は null。</summary>
        public List<LeanAxis> Axes;
        /// <summary>成長タイプの行だけ: 分野ごとの見立て（投手・打撃・守備。issue #3455）。他の行は null。</summary>
        public List<HiddenParam> Fields;

        public HiddenParam() { }
        /// <param name="value">分かっている内容。null＝まだ分からない（「？」）。</param>
        public HiddenParam(string key, string value) { Key = key; Value = value ?? "？"; Known = value != null; }
    }

    /// <summary>性格の軸1本の見立て（見極めで分かった側。未判明は SeenHigh=null）。値は持たない＝画面に出さない。</summary>
    public sealed class LeanAxis
    {
        public string AxisName = "";
        public string HighWord = "";
        public string LowWord = "";
        public bool? SeenHigh;
    }

    /// <summary>球種1つ（球種チャート用。中心=ボール、向き=変化の向き、丸の数=ランク、チップ=キレ）。</summary>
    public sealed class PitchData
    {
        public PitchType Type;
        public string Name = "";
        public string ShortName = "";  // 略記（狭い器＝比較カードの小型チャート用, issue #560）
        public string Kire = "C";     // 有効軸ランク（ストレート=球威・変化球=キレ）→S〜G。画面に出るのは変化球のキレだけ（球威は見えない能力・issue #1976）
        public float AngleDeg;        // 変化の向き（右=0°・上=90°）。投げ手の反転済み（PitchTypeStyle.AngleFor）
        public bool IsFastball;
        // 旧 Velo/Move/Rpm（Statcast風の参考値）は廃止＝どの画面にも出しておらず、engine を通らない飾りの式
        // （"18+(オフセット%30)cm" 等）を作るだけだった（2026-08-17）。

        /// <summary>球種チャート部品（部品辞書 PitchChartView）への詰め替え。ストレートには最速 km/h を添える
        /// （投手能力欄の球速と同じ値を渡して一致させる, issue #94/#130/#215）。他球種は VeloText を出さない。</summary>
        public static List<PitchChartDatum> ToPitchChartData(List<PitchData> pitches, int topVelocityKmh)
        {
            var list = new List<PitchChartDatum>();
            if (pitches == null) return list;
            foreach (var pt in pitches)
                list.Add(new PitchChartDatum
                {
                    Type = pt.Type,
                    Name = pt.Name,
                    ShortName = pt.ShortName,
                    Kire = pt.Kire,
                    AngleDeg = pt.AngleDeg,
                    IsFastball = pt.IsFastball,
                    VeloText = pt.IsFastball ? topVelocityKmh.ToString(CultureInfo.InvariantCulture) : null,
                    TopKmh = pt.IsFastball ? topVelocityKmh : 0,
                });
            return list;
        }
    }

    public sealed class SkillInfo
    {
        public string Name = "";
        public string Desc = "";
    }

    public sealed class RadarAxis
    {
        public string Label = "";
        public float Value01;

        /// <summary>軸ラベル脇に出す数値（空＝数値を出さない）。隣に並ぶ指標バーと桁を一致させるため
        /// 呼び出し側が整形済みの文字列を渡す（RadarChartView が Value01 から導かない＝丸め差を作らない）。</summary>
        public string ValueText = "";
    }

    /// <summary>［成績］の「通算」の1項目（決め手の数字）。</summary>
    public sealed class CareerTotal
    {
        public string Label = "";
        public string Value = "";
        public string Unit = "";
        /// <summary>チーム内の順位（1か2。載っていなければ0）。公式戦だけ（ホームのチーム内ランキングと同じ判定）。</summary>
        public int TeamRank;
    }

    /// <summary>［成績］の「通算」。記録のある側だけが入る（役割で出し分けない・Issue #93）。</summary>
    public sealed class CareerTotals
    {
        public List<CareerTotal> Batting = new List<CareerTotal>();
        public List<CareerTotal> Pitching = new List<CareerTotal>();
        public bool IsEmpty => Batting.Count == 0 && Pitching.Count == 0;
    }

    /// <summary>選手詳細に表示する一式（スナップショット）。</summary>
    public sealed class PlayerDetailView
    {
        public string Number = "—";   // 背番号（未付与・選手なしは「—」。1 の既定はロスター先頭を騙るので使わない）
        public string Name = "";
        /// <summary>故障表示（設計書03 §3.5: 傷病名・部位・段階）。治るまでの週は名簿の行に出る。健常なら空文字。</summary>
        public string Injury = "";
        public int GradeYear;
        public string ThrowsBats = "右投右打";
        public bool IsCaptain;
        /// <summary>入部の条件（約束）の1語（設計書04 §2.4。例「4番確約・1年秋の大会まで」）。約束が無ければ空。</summary>
        public string Promise = "";
        public int TopVelocityKmh;
        public string OverallGrade = "D";

        public List<AbilityBar> PitcherAbilities = new List<AbilityBar>();
        public List<AbilityBar> FielderAbilities = new List<AbilityBar>();
        /// <summary>守備位置ごとの守備力（投捕一二三遊左中右。メンバー設定の守備適性と同じ実効守備力・issue #3454）。</summary>
        public IReadOnlyList<ScoutFieldCard> Field = new List<ScoutFieldCard>();
        public List<RadarAxis> Radar = new List<RadarAxis>();
        /// <summary>成長推移（issue #1027）。分野タブ（0=打撃/1=投手/2=守備・走塁）ごとの折れ線。</summary>
        public List<List<GrowthSeries>> GrowthTabs = new List<List<GrowthSeries>>();
        public List<HiddenParam> Hidden = new List<HiddenParam>();
        public List<PitchData> Pitches = new List<PitchData>();
        public List<SkillInfo> Skills = new List<SkillInfo>();
        public bool HasPitchData;
        public bool HasSkills;

        // 成績（issue #77）: エンジン接続（PlayerStatStore を SourceId で引く）。選手分析もここを読む。
        public ScopeStats CareerStatsFull = new ScopeStats();    // 通算（練習試合含む）
        public ScopeStats OfficialStatsFull = new ScopeStats();  // 公式戦通算
    }

    /// <summary>成績1指標（ラベル＋値。値は整形済み文字列）。</summary>
    public sealed class StatCell
    {
        public string Label = "";
        public string Value = "";
        /// <summary>単位（km/h・°・m）。値の右に小さく組む（空なら無し）。</summary>
        public string Unit = "";
        public StatCell() { }
        public StatCell(string label, string value, string unit = "") { Label = label; Value = value; Unit = unit; }
    }

    /// <summary>1スコープ分の打撃・投手フルライン（issue #77）。</summary>
    public sealed class ScopeStats
    {
        public bool HasBatting;
        public bool HasPitching;
        public List<StatCell> Batting = new List<StatCell>();
        public List<StatCell> Pitching = new List<StatCell>();
    }

    /// <summary>
    /// 選手詳細の状態。純エンジンで生成した部員を再現し、安定 index で1名を詳細ビューに整形する。
    /// </summary>
    public sealed class PlayerDetailState
    {
        // 全画面で共有する単一ソースのロスター（主将フラグを含む可変状態を画面間で一致させる, RosterService）。
        private IReadOnlyList<DevelopingPlayer> _roster;

        // カテゴリ別ランクの重み（単一静的ソースを参照, Issue #30・#93 レーダー統一・#140 集約）。
        private static readonly TeamStrengthCoefficients Coeff = TeamStrengthCoeff.Default;

        public PlayerDetailState()
        {
            _roster = RosterService.Active;   // 主将は生成時に EnsureCaptain 済み（必ず1名）
        }

        public int Count => _roster.Count;

        /// <summary>在籍一覧が変わっていたら引き直す（週送りの年度替わり・issue #1250）。</summary>
        public void SyncRoster() => RosterService.RefreshActive(ref _roster);

        public PlayerDetailView BuildView(int index)
        {
            SyncRoster();
            if (_roster.Count == 0) return new PlayerDetailView();
            index = System.Math.Max(0, System.Math.Min(index, _roster.Count - 1));
            var p = _roster[index];
            var v = new PlayerDetailView
            {
                // 背番号の単一ソースは DevelopingPlayer.UniformNumber（engine UniformNumberAssigner が採番・
                // メンバー設定で編集）。ロスターの並び順（index）は背番号と無関係なので使わない。
                // 0＝ベンチ外（未付与）は左一覧と同じく「—」（issue #249）。
                Number = p.UniformNumber > 0 ? p.UniformNumber.ToString(Ci) : "—",
                Name = p.Name,
                GradeYear = p.Grade,
                ThrowsBats = HandednessLabels.Combined(p.Throws, p.Bats, p.ThrowingStyle),
                IsCaptain = p.IsCaptain,
            };
            // 故障（設計書03 §3.5: 常に可視）。文言は engine のカタログ由来（InjuryLabel が単一ソース）。
            v.Injury = KokoSim.Unity.Shell.InjuryLabel.Short(p);
            // 入部の条件（約束・設計書04 §2.4）。生きている約束は期限つき、決着した約束は結果つき。
            // 故障と並ぶときだけ、1行に入るよう期限を省く（見出しの幅・issue #3454）。
            v.Promise = v.Injury.Length > 0 && p.PromiseStatus == ScoutPromiseStatus.Active
                ? ScoutPromises.Label(p.Promise) : ScoutPromises.DetailText(p.Promise, p.PromiseStatus);

            var overall = (int)System.Math.Round(p.AverageLevel());
            v.OverallGrade = Tiers.FromStrength(overall).ToString();

            // 最速（球種チャートのストレートに添える, issue #130）。ヘッダーの投法・最速メタ表記は廃止（issue #215）。
            v.TopVelocityKmh = Kmh(p.Level(AbilityKind.Velocity));

            // 投手能力・野手能力（両方表示：モック準拠）。
            // 球速はこの表に出さない＝すぐ下の持ち球チャートのストレートが km/h で出しているので、
            // 同じ値が同じカードに二度並んでいた（監督決定 2026-08-09, issue #560）。
            // 球威は見えない能力なので出さない（回転数は分析画面にだけ出る・issue #1976）。キレは変化球ごとにオフセットが乗り
            // チャートの値と一致しないので残す。比較3画面（メンバー設定・スタメン設定・試合中の選手交代）も同じ扱い。
            v.PitcherAbilities.Add(Bar(p, AbilityKind.Control, AbilityLabels.Jp(AbilityKind.Control)));
            // 項目と並びはエンジンの単一ソース AbilityKinds.Pitching（球速/制球/スタミナ/キレ/球威）に合わせる
            // （球速はチャートに出る・球威は見えない能力なので例外）。
            // スタミナは目安投球数でなく Level で出す＝比較パネル3画面と同じもの（監督決定 2026-08-09, issue #561）。
            v.PitcherAbilities.Add(Bar(p, AbilityKind.Stamina, AbilityLabels.Jp(AbilityKind.Stamina)));
            v.PitcherAbilities.Add(Bar(p, AbilityKind.PitchRank, AbilityLabels.Jp(AbilityKind.PitchRank)));

            v.FielderAbilities.Add(Bar(p, AbilityKind.Contact, "ミート"));
            v.FielderAbilities.Add(Bar(p, AbilityKind.Power, "パワー"));
            v.FielderAbilities.Add(Bar(p, AbilityKind.Speed, "走力"));
            v.FielderAbilities.Add(Bar(p, AbilityKind.Steal, AbilityLabels.Jp(AbilityKind.Steal)));   // オーナー決定 2027-01-02（issue #3669）
            v.FielderAbilities.Add(Bar(p, AbilityKind.ArmStrength, "肩"));
            v.FielderAbilities.Add(Bar(p, AbilityKind.ThrowAccuracy, AbilityLabels.Jp(AbilityKind.ThrowAccuracy)));
            v.FielderAbilities.Add(Bar(p, AbilityKind.Fielding, "守備"));
            v.FielderAbilities.Add(Bar(p, AbilityKind.Catching, "捕球"));

            // 守備力の図。値はメンバー設定の守備適性と同じ実効守備力（守備×位置の適性）。「向いている」と勧める印は付けない。
            v.Field = MatchScoutView.FieldCards(null,
                MatchScoutView.FieldOrder.Select(pos => EffectiveFielding.Rank(p, pos, FieldingCoeff.Default)).ToList(), 0);

            // 能力バランス（レーダー）: 全選手で #30 の4カテゴリ軸（打撃力/走力/守備力/投手力）＋精神に統一する。
            // 役割（投/野）でUIの軸を切り替えない（誰を投手にするかはプレイヤーが決める, Issue #93）。
            var strength = PlayerStrengthProfile.Compute(p, Coeff);
            v.Radar.Add(CategoryAxis("打撃力", strength.Batting));
            v.Radar.Add(CategoryAxis("走力", strength.Mobility));
            v.Radar.Add(CategoryAxis("守備力", strength.Defense));
            v.Radar.Add(CategoryAxis("投手力", strength.Pitching));
            v.Radar.Add(new RadarAxis { Label = "精神", Value01 = p.Mental / 100f });

            BuildGrowth(v, p);

            BuildHidden(v, p);

            // 球種データ（全選手・表示近似）。誰を投手に据えるかはプレイヤーが決めるため、球種チャートは
            // 役割でゲートせず全員に出す。習得球種が無ければストレートだけを表示する（Issue #93）。
            // 生成ロジックは比較UI（メンバー/スタメン設定のミニチャート）と共用するため静的ヘルパへ集約（issue #94）。
            v.HasPitchData = true;
            v.Pitches.AddRange(BuildPitchData(p));

            // 特殊能力（実データ。生成選手は未保有が多い＝空状態を正直に表示）。
            foreach (var sk in p.Skills.Visible)
            {
                v.Skills.Add(new SkillInfo { Name = SkillCatalogProvider.Name(sk), Desc = SkillCatalogProvider.Description(sk) });
            }
            v.HasSkills = v.Skills.Count > 0;

            // 成績（issue #77）: PlayerStatStore を SourceId(=DevelopingPlayer.Id) で引いて接続。
            // 役割でUIを切り替えず打撃・投手の両方を全選手で出す（Issue #93）。記録が無ければ空状態を正直に表示。
            BuildStats(v, p.Id);
            return v;
        }

        // ===== 成長推移（設計書06 §3.2・issue #1027） =====

        /// <summary>
        /// 分野タブの中身。並びと顔ぶれは左の能力表と同じ（弾道・選球眼・走塁は見えない能力なので線にしない・issue #1914・#3669）。
        /// どの分野を見るかはプレイヤーが選ぶ＝投手/野手の判定でタブや線を出し分けない（Issue #93）。
        /// 色は練習メニュー色（その能力を伸ばす練習と同じ色）。盗塁は走力と同じ走塁練習で伸びるので、線を見分けられる橙にする。
        /// </summary>
        private static readonly (AbilityKind Kind, string Color)[][] GrowthFields =
        {
            new[] { (AbilityKind.Contact, "batting"), (AbilityKind.Power, "power") },
            new[] { (AbilityKind.Velocity, "velocity"), (AbilityKind.Control, "pitching"), (AbilityKind.Stamina, "running"),
                    (AbilityKind.PitchRank, "breaking") },
            new[] { (AbilityKind.Speed, "baserun"), (AbilityKind.Steal, "discipline"), (AbilityKind.ArmStrength, "throwing"), (AbilityKind.ThrowAccuracy, "bunt"),
                    (AbilityKind.Fielding, "defense"), (AbilityKind.Catching, "defpos") },
        };

        private static readonly SeasonCalendar Calendar = new SeasonCalendar();

        private static void BuildGrowth(PlayerDetailView v, DevelopingPlayer p)
        {
            var samples = AbilityHistory.SeriesWithCurrent(p, GameClock.Week);
            foreach (var field in GrowthFields)
            {
                var tab = new List<GrowthSeries>();
                foreach (var (kind, color) in field)
                {
                    var s = new GrowthSeries
                    {
                        Label = AbilityLabels.Jp(kind),
                        // 球速だけは画面のどこでも km/h で出している。線は他と同じ能力値の目盛りに乗せる。
                        ValueText = kind == AbilityKind.Velocity
                            ? Kmh(p.Level(kind)).ToString(Ci) + "km/h"
                            : p.ShownLevel(kind).ToString(Ci),
                        ColorKey = color,
                    };
                    foreach (var smp in samples)
                        s.Points.Add(new UnityEngine.Vector2(
                            (float)AbilityHistory.CareerFraction(smp.Grade, smp.Week, Calendar), smp.Level(kind)));
                    tab.Add(s);
                }
                v.GrowthTabs.Add(tab);
            }
        }

        // ===== 隠しパラメータ（推定） =====

        /// <summary>
        /// 分かっている項目だけ中身を出し、残りは「？」（issue #3455・#3465）。スカウトの下見で分かった項目（才能上限・基本の
        /// 成長タイプ・故障耐性・性格）は正しい内容、それ以外は気づきの見立て（<see cref="InsightModel"/>。才能上限・故障耐性・
        /// 投手センス・分野ごとの成長タイプ・性格の軸。読み違えも含む・当たり外れは見せない）。言葉はスカウト画面と同じ所から引く。
        /// </summary>
        private static void BuildHidden(PlayerDetailView v, DevelopingPlayer p)
        {
            var potential = p.PotentialKnown ? HiddenParameters.Potential(p) : p.PotentialReading;
            v.Hidden.Add(new HiddenParam(HiddenParameters.PotentialLabel,
                potential is { } rank ? HiddenParameters.PotentialName(rank) : null));
            v.Hidden.Add(new HiddenParam("成長タイプ", p.GrowthTypeKnown ? GrowthTypeNames.DisplayName(p.GrowthType) : null)
            {
                Fields = new List<HiddenParam>
                {
                    GrowthField(p, "投手", "pitching"), GrowthField(p, "打撃", "batting"), GrowthField(p, "守備", "defense"),
                },
            });
            v.Hidden.Add(new HiddenParam("投手センス", p.PitcherSenseReading is { } sense ? HiddenParameters.PitcherSenseName(sense) : null));
            // 性格（設計書23 §4・issue #935）: タイプ名は4軸そろったときだけ。軸は高い側か低い側かだけで値は出さない。
            // 下見で分かっている子は本人のタイプ名＝スカウト画面で見えていた名前（全部の軸が中立の「普通」も同じになる）。
            var reading = p.PersonalityReading;
            var type = p.PersonalityKnown ? p.Personality : reading.KnownType;
            v.Hidden.Add(new HiddenParam("性格", type is { } t ? Personalities.DisplayName(t) : null)
            {
                Axes = new List<LeanAxis>
                {
                    Lean(reading, PersonalityAxis.Receptiveness, "素直さ"),
                    Lean(reading, PersonalityAxis.Diligence, "勤勉さ"),
                    Lean(reading, PersonalityAxis.Selflessness, "姿勢"),
                    Lean(reading, PersonalityAxis.Leadership, "統率"),
                },
            });
            v.Hidden.Add(new HiddenParam("精神力", p.Mental.ToString()));
            v.Hidden.Add(new HiddenParam("統率傾向", p.IsCaptain ? p.Leadership.ToString() : null));
            var toughness = p.InjuryResistanceKnown ? HiddenParameters.InjuryResistanceOf(p.InjuryResistance) : p.InjuryResistanceReading;
            v.Hidden.Add(new HiddenParam("故障耐性", toughness is { } level ? HiddenParameters.InjuryResistanceName(level) : null));
        }

        private static HiddenParam GrowthField(DevelopingPlayer p, string label, string field)
            => new HiddenParam(label, p.GrowthTypeReading(field) is { } type ? GrowthTypeNames.DisplayName(type) : null);

        // ===== 補助 =====

        private static LeanAxis Lean(PersonalityReading reading, PersonalityAxis axis, string name) => new LeanAxis
        {
            AxisName = name,
            HighWord = Personalities.AxisSideName(axis, true),
            LowWord = Personalities.AxisSideName(axis, false),
            SeenHigh = reading.SeenHigh(axis),
        };

        private static AbilityBar Bar(DevelopingPlayer p, AbilityKind k, string label)
        {
            var v = p.ShownLevel(k);   // 球種ランクは土台＋鍛えた分の平均（issue #2067。鍛えていなければ Level と同じ）
            return new AbilityBar
            {
                Label = label,
                Value = v,
                Grade = Tiers.FromStrength(v).ToString(),
                Pct = System.Math.Max(0f, System.Math.Min(1f, v / 100f)),
            };
        }

        // カテゴリ別ランク（0〜100 スケール）を 0〜1 のレーダー軸へ正規化する（Issue #93）。
        private static RadarAxis CategoryAxis(string label, double value)
            => new RadarAxis { Label = label, Value01 = System.Math.Max(0f, System.Math.Min(1f, (float)value / 100f)) };

        // ===== 成績（issue #77） =====

        private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;
        // 打率・出塁率などの率（先頭0を落として .341 表記, 3桁）。
        private static string Rate3(double v) => v.ToString(".000", Ci);
        // 防御率・WHIP・K9（2桁小数）。
        private static string Dec2(double v) => v.ToString("0.00", Ci);
        private static string N(int v) => v.ToString(Ci);
        // 物理データ（設計書06 §3.2b）: 記録が無い（0）ときは「—」。単位は km/h・°・m。
        private static StatCell Phys(string label, double v, string unit)
            => v > 0 ? new StatCell(label, v.ToString("0", Ci), unit) : new StatCell(label, "—");

        private void BuildStats(PlayerDetailView v, int sourceId)
        {
            var store = GameSession.Current.Stats;
            BuildScope(v.CareerStatsFull, sourceId > 0 ? store.Career.Get(sourceId) : null);
            BuildScope(v.OfficialStatsFull, sourceId > 0 ? store.Official.Get(sourceId) : null);
        }

        private static void BuildScope(ScopeStats dst, PlayerStats stats)
        {
            if (stats == null) return;
            if (stats.Batting.Games > 0 || stats.Batting.PlateAppearances > 0)
            {
                dst.HasBatting = true;
                FillBatting(dst.Batting, stats.Batting);
            }
            if (stats.Pitching.Games > 0 || stats.Pitching.BattersFaced > 0)
            {
                dst.HasPitching = true;
                FillPitching(dst.Pitching, stats.Pitching);
            }
        }

        // ===== ［成績］タブ（issue #3454） =====

        private static readonly string[] BattingKeys = { "打率", "本塁打", "打点", "OPS" };
        private static readonly string[] BattingMore = { "出塁率", "安打", "四球", "盗塁" };
        private static readonly string[] PitchingKeys = { "防御率", "投球回", "奪三振", "WHIP" };
        private static readonly string[] PitchingMore = { "登板", "被安打", "与四球", "最速" };

        /// <summary>
        /// ［成績］の「通算」＝決め手の数字。打撃と投手の両方に記録があれば4つずつ、片方だけならその側を8つに増やす。
        /// 細かい指標は「選手分析」が見せる（設計書06 §3.2b・設計書24 §14）。
        /// </summary>
        /// <param name="withPractice">true＝練習試合も含む。順位は公式戦だけなので付けない。</param>
        public CareerTotals BuildTotals(int index, bool withPractice)
        {
            var totals = new CareerTotals();
            var p = PlayerAt(index);
            if (p == null || p.Id <= 0) return totals;
            var store = GameSession.Current.Stats;
            var stats = new ScopeStats();
            BuildScope(stats, (withPractice ? store.Career : store.Official).Get(p.Id));

            var ranks = new Dictionary<string, int>();
            if (!withPractice)
                foreach (var row in TeamStatsService.Rankings(RankingScope.Official))
                    for (var i = 0; i < row.Top.Count; i++)
                        if (!row.Top[i].Empty && row.Top[i].SourceId == p.Id) ranks[row.Label] = i + 1;

            if (stats.HasBatting)
                totals.Batting.AddRange(Pick(stats.Batting, stats.HasPitching ? BattingKeys : BattingKeys.Concat(BattingMore), ranks));
            if (stats.HasPitching)
                totals.Pitching.AddRange(Pick(stats.Pitching, stats.HasBatting ? PitchingKeys : PitchingKeys.Concat(PitchingMore), ranks));
            return totals;
        }

        private static IEnumerable<CareerTotal> Pick(List<StatCell> cells, IEnumerable<string> labels, Dictionary<string, int> ranks)
            => labels.Select(l => cells.First(c => c.Label == l)).Select(c => new CareerTotal
            {
                Label = c.Label, Value = c.Value, Unit = c.Unit, TeamRank = ranks.TryGetValue(c.Label, out var r) ? r : 0,
            });

        /// <summary>［成績］の「公式戦の歩み」（大会ごと・新しい順）。</summary>
        public List<CareerCup> BuildCups(int index)
        {
            var p = PlayerAt(index);
            if (p == null) return new List<CareerCup>();
            var session = GameSession.Current;
            var records = session.MatchHistory.ForSchool(MatchRecordBook.ManagerKey).ToList();
            var games = OfficialCareer.GamesOf(records, p.Name, p.Grade, GameClock.YearIndex);

            // 自責点は戦績の記録に無いので、1球の記録（選手分析の台帳）から引く。名簿に乗せるたびに描き直すので、
            // 打席は数えず、登板した試合の投手の行だけを見る（長く遊んだセーブは台帳が数百試合になる）
            int? EarnedRuns(MatchRecord r)
            {
                foreach (var g in session.Analytics.Games)
                {
                    var h = g.Header;
                    if (h.Year != r.Year || h.Kind != r.Kind || h.Month != r.Month || h.Day != r.Day || h.RoundName != r.RoundName
                        || h.SchoolId != MatchRecordBook.ManagerKey) continue;
                    return g.Runs.Where(l => l.IsAway == h.ManagerIsAway && l.PlayerId == p.Id).Sum(l => l.EarnedAllowed);
                }
                return null;
            }

            // 背番号は大会が終わると当時の番号が残る。行われている大会だけは今の番号
            int Number(int grade, int year, OfficialCareer.CupSeason season)
            {
                var kept = OfficialCareer.SlotOf(season) is { } slot
                    ? session.Stats.Archive.Get(new TournamentArchiveKey(grade, slot), p.Id)?.UniformNumber ?? 0 : 0;
                if (kept > 0) return kept;
                return session.InTournament && session.Year == year && OfficialCareer.SeasonOf(session.Kind) == season ? p.UniformNumber : 0;
            }

            return OfficialCareer.Cups(records, games, session.History.Entries, Number, EarnedRuns);
        }

        private DevelopingPlayer PlayerAt(int index)
        {
            SyncRoster();
            return _roster.Count == 0 ? null : _roster[System.Math.Max(0, System.Math.Min(index, _roster.Count - 1))];
        }

        // 打撃フルライン（issue #77 の載せたい指標）。数値セルは右揃え表示（部品側で整える）。
        private static void FillBatting(List<StatCell> cells, BattingStatLine b)
        {
            cells.Add(new StatCell("試合", N(b.Games)));
            cells.Add(new StatCell("打率", Rate3(b.Average)));
            cells.Add(new StatCell("打数", N(b.AtBats)));
            cells.Add(new StatCell("安打", N(b.Hits)));
            cells.Add(new StatCell("二塁打", N(b.Doubles)));
            cells.Add(new StatCell("三塁打", N(b.Triples)));
            cells.Add(new StatCell("本塁打", N(b.HomeRuns)));
            cells.Add(new StatCell("打点", N(b.Rbi)));
            cells.Add(new StatCell("得点", N(b.Runs)));
            cells.Add(new StatCell("犠打", N(b.SacrificeHits)));   // 犠打＝打数に入らない送りバント（issue #638）
            cells.Add(new StatCell("犠飛", N(b.SacrificeFlies)));
            cells.Add(new StatCell("四球", N(b.Walks)));
            cells.Add(new StatCell("死球", N(b.HitByPitches)));
            cells.Add(new StatCell("三振", N(b.StrikeOuts)));
            cells.Add(new StatCell("盗塁", N(b.StolenBases)));
            cells.Add(new StatCell("盗塁率", (b.StolenBases + b.CaughtStealing) > 0 ? Rate3(b.StolenBaseRate) : "—"));
            cells.Add(new StatCell("出塁率", Rate3(b.Obp)));
            cells.Add(new StatCell("長打率", Rate3(b.Slg)));
            cells.Add(new StatCell("OPS", Rate3(b.Ops)));
            // 打球データ（設計書06 §3.2b）。角度はゴロで負になりうるので「記録なし」は打球数で判定する。
            cells.Add(Phys("平均打球初速", b.AverageExitVelocityKmh, "km/h"));
            cells.Add(b.BattedBalls > 0 ? new StatCell("平均打球角度", b.AverageLaunchAngleDeg.ToString("0", Ci), "°") : new StatCell("平均打球角度", "—"));
            cells.Add(Phys("最長本塁打", b.LongestHomeRunM, "m"));
            // キャリアハイ
            cells.Add(Phys("最高初速", b.MaxExitVelocityKmh, "km/h"));
            cells.Add(new StatCell("1試合安打", b.MaxHitsInGame > 0 ? N(b.MaxHitsInGame) : "—"));
            cells.Add(new StatCell("1試合打点", b.MaxRbiInGame > 0 ? N(b.MaxRbiInGame) : "—"));
            cells.Add(new StatCell("1試合本塁打", b.MaxHomeRunsInGame > 0 ? N(b.MaxHomeRunsInGame) : "—"));
        }

        // 投手フルライン（高校野球のため勝敗・セーブは載せない, issue #77）。
        private static void FillPitching(List<StatCell> cells, PitchingStatLine p)
        {
            cells.Add(new StatCell("登板", N(p.Games)));
            cells.Add(new StatCell("先発", N(p.GamesStarted)));
            cells.Add(new StatCell("防御率", p.EraText));
            cells.Add(new StatCell("投球回", p.InningsText));
            cells.Add(new StatCell("被安打", N(p.Hits)));
            cells.Add(new StatCell("失点", N(p.Runs)));
            cells.Add(new StatCell("被本塁打", N(p.HomeRunsAllowed)));
            cells.Add(new StatCell("奪三振", N(p.StrikeOuts)));
            cells.Add(new StatCell("K/9", p.KPer9Text));
            cells.Add(new StatCell("与四球", N(p.Walks)));
            cells.Add(new StatCell("与死球", N(p.HitBatters)));
            cells.Add(new StatCell("球数", N(p.Pitches)));
            cells.Add(new StatCell("WHIP", p.WhipText));
            cells.Add(Phys("平均球速", p.AverageVelocityKmh, "km/h"));
            // キャリアハイ
            cells.Add(Phys("最速", p.MaxVelocityKmh, "km/h"));
            cells.Add(new StatCell("1試合奪三振", p.MaxStrikeOutsInGame > 0 ? N(p.MaxStrikeOutsInGame) : "—"));
            cells.Add(new StatCell("1試合投球回", p.MaxOutsInGame > 0 ? p.MaxInningsText : "—"));
        }

        // 球速内部値(1〜100)→km/h。変換はエンジンの公開API（表示層→物理層の唯一の集約点, 不変条件#1）に一本化する。
        // UI側で式を再実装しない（旧独自式 118+Lv*0.42 は廃止, issue #94）。
        private static int Kmh(int velLevel)
            => (int)System.Math.Round(PitcherAttributes.VelocityKmhFromLevel(velLevel));

        /// <summary>選手の持ち球（LearnedPitches）→球種チャート用 PitchData 一覧。
        /// 詳細画面と比較UI（メンバー/スタメン設定のミニチャート）で同じ絵を出すための単一ソース（issue #94/#93）。
        /// ストレートは基準球として必ず含める（未習得選手はこの1球だけ）。
        /// <para>球種ごとの値は engine の試合用レパートリー <see cref="RosterTeamBuilder.BuildRepertoire"/> をそのまま
        /// 読む＝ストレートは球威(Stuff)、変化球は「キレ(PitchRank)＋個体オフセット」（design-02 §2.2, Issue #274）。
        /// 旧実装は変化球チップを「50＋オフセット×2」で出しており、能力表のキレがEでもチェンジアップにSが付いた
        /// （育成でキレを上げてもチャートが動かない）。UI 側で式を再実装しない（不変条件#1, 2026-08-17）。</para></summary>
        public static List<PitchData> BuildPitchData(DevelopingPlayer p)
        {
            // 能力表（Bar(p, PitchRank/Stuff)）と同じ素のレベルを渡す（キレの能力表は土台＋鍛えた分の平均＝ShownLevel なので、球種ごとのチップとは一致しない）。
            // 試合用（RosterTeamBuilder 内部）は怪我補正込みだが、表示は能力表に合わせる。
            return BuildPitchData(RosterTeamBuilder.BuildRepertoire(
                p, p.Level(AbilityKind.PitchRank), p.Level(AbilityKind.Stuff)), p.Throws);
        }

        /// <summary>
        /// 試合用の選手（engine <see cref="Player"/>）の持ち球→球種チャート用 PitchData 一覧（issue #923）。
        /// 相手校の選手は育成選手（DevelopingPlayer）を持たないので、試合用のレパートリー
        /// （<see cref="PitcherAttributes.EffectiveRepertoire"/>）から同じ絵を作る。
        /// </summary>
        public static List<PitchData> BuildPitchData(Player p)
            => p?.Pitching == null ? new List<PitchData>() : BuildPitchData(p.Pitching.EffectiveRepertoire, p.Throws);

        /// <summary>レパートリー（球種の枠の並び）→球種チャート用 PitchData 一覧。上の2つの入口の共通部。
        /// 向きは <see cref="PitchTypeStyle"/> が単一ソース（左投手は左右反転）。</summary>
        public static List<PitchData> BuildPitchData(IEnumerable<PitchSlot> repertoire, Handedness throws = Handedness.Right)
        {
            var list = new List<PitchData>();
            foreach (var slot in repertoire)
            {
                // 有効軸（PitchSlot.Rank）: ストレート=球威(Power)、変化球=キレ(Sharpness)。
                list.Add(new PitchData
                {
                    Type = slot.Type,
                    Name = PitchTypeLabels.Jp(slot.Type),
                    ShortName = PitchTypeLabels.Abbr(slot.Type),
                    Kire = Tiers.FromStrength(slot.Rank).ToString(),
                    AngleDeg = PitchTypeStyle.AngleFor(slot.Type, throws),
                    IsFastball = slot.Type == PitchType.Fastball,
                });
            }
            return list;
        }
    }

    /// <summary>一覧→詳細の選手選択を受け渡す（安定 index）。</summary>
    public static class PlayerSelection
    {
        public static int Index;

        /// <summary>
        /// 名簿が減った後でも使える添字にそろえる（0〜count-1。空は0）。<see cref="Index"/> も書き換える。
        /// 選手分析の一覧が「どの行も選択色にならない」状態になるのを防ぐ（#3094）。
        /// </summary>
        public static int ClampTo(int count)
        {
            Index = count <= 0 ? 0 : System.Math.Max(0, System.Math.Min(Index, count - 1));
            return Index;
        }
        /// <summary>外から選手を指名して一覧を開いた（通知フィード等・issue #1474）。一覧の初回描画で先頭行に戻さない。</summary>
        public static bool Pinned;
    }
}
