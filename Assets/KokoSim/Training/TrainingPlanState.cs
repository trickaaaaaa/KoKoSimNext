// ViewModel層（設計書06 §3.3 練習計画）。UnityEngine 非依存に保つ。
// 部員一人ひとりに練習計画(TrainingPlan: 複数メニュー×練習時間[分])を割当する名簿型。
// 練習時間の総量は budget（施設で増える, 現状は TrainingCoefficients.DefaultBudgetMinutes）。
// プリセット（お任せ6種）・他選手からのコピー・Custom分編集・守備ポジション別割当に対応。
// 効果プレビューは実選手のクローン（DevelopingPlayer.Clone, Issue #223）で1週ドライラン（非破壊・決定論）。
//
// 【エンジン実データ駆動】背番号ランク・総合力グレード(Tiers.FromStrength)・使用率・伸び見込み・
//   守備適性(Aptitude/守備練習メニュー)・合宿倍率＆週送り(SeasonCalendar)・
//   個別指導3枠（DevelopingPlayer.IndividualCoaching, Issue #126）: 指名は共有ロスター本体へ書き込み、
//   分野別指導力（監督メタ, #115）由来の追加倍率が主効果expへ実際に乗る（DevelopmentModel）。
// 【UIセッション状態（エンジン未実装機能の視覚シェル）】委任トグル・週テンプレ保存/呼出・
//   学年フィルタ/ソート。これらは成長ロジックに未接続（design-03/04で今後実装予定の枠）。
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Training
{
    public sealed class MenuSlot
    {
        public TrainingMenu Menu;
        public string MenuJp = "";
        public string ShortJp = "";      // 一覧の横棒に書く略称（打撃・フライ・左守 など）
        public string Icon = "";         // ポップアップの記号（漢字1文字）
        public string MainEffectJp = "";
        public int Minutes;
        public bool Pitcher;             // 投手練習のまとまり（false＝野手練習）
        public bool AltShade;            // 守備練習の区切りを1つおきに暗くする（隣り合う区切りの区別）
    }

    /// <summary>
    /// 「この配分で伸びる能力」の1行。今の能力値とランク＋この配分で1週に伸びる量（レベル単位の実数）。
    /// 伸びの棒の長さ＝<see cref="Fraction"/>（その選手の取りうる最大の伸びを1とした割合）。
    /// </summary>
    public sealed class GainBar
    {
        public AbilityKind Kind;
        public string AbilityJp = "";
        public bool Pitcher;       // 投手能力のまとまり（false＝野手能力）
        public int Value;          // 今の能力値
        public string Grade = "";  // 今の能力値のランク S〜G（文字の行は空）
        // 数値を出さない能力（球速＝km/h）は文字で出す。非空ならランク〜棒の列をこの文字にまとめる。
        public string Text = "";
        public double Amount;      // この配分での1週の伸び（レベル単位・0＝伸びない）
        public double Fraction;    // 0..1（取りうる最大の伸びで満タン）
        public bool Grows;         // 伸びる（false の行は淡色・棒なし）
    }

    /// <summary>能力の面の1行（issue #1839）。現在能力の値とランク。作りは選手詳細と同じ＝ランクは Tiers.FromStrength、
    /// 球速の表示値だけ km/h（issue #736）。</summary>
    public sealed class AbilityRowInfo
    {
        public string Jp = "";
        public int Value;              // 内部値 0..100（バー割合・ランクの元）
        public string Grade = "";      // ランク S〜G（空＝チップ無し）
        public string TypeLabel = "";  // 弾道のタイプ軸ラベル（非空ならランクの代わりに表示）
        public string ValueText = "";  // 表示値の上書き（球速の km/h）。空なら Value をそのまま表示
        public bool HideBar;           // true: バーもランクチップも出さない
        public string Unit = "";       // 非空かつ HideBar のとき ValueText をこの単位付きで表示
    }

    /// <summary>プリセット選択肢（メニューの型のボタン1つ。説明はツールチップで持つ）。</summary>
    public sealed class PresetOption
    {
        public TrainingPreset Preset;
        public string Jp = "";
        public string Desc = "";
        public bool Selected;
    }

    /// <summary>
    /// 変化球練習で鍛える球種の選択肢1つ（設計書03 §3.1・issue #2067 案A）。Type＝null は「均等」（未指定）。
    /// Grade は球種チャートと同じキレのランク（均等は空）。
    /// </summary>
    public sealed class FocusOption
    {
        public PitchType? Type;
        public string Jp = "";
        public string Grade = "";
        public bool Selected;
    }

    /// <summary>守備練習（内野/外野/捕手）の行の割当（issue #1636）。</summary>
    public sealed class DefenseSlot
    {
        public TrainingMenu Menu;      // 内野/外野/捕手の守備練習（issue #1636）
        public string Label = "";      // 内/外/捕（記号）
        public string FullJp = "";     // 内野守備/外野守備/捕手守備（項目名）
        public int Minutes;            // 割当分
    }

    /// <summary>個別指導の枠1つ（issue #707）。空き枠は Index=-1。</summary>
    public sealed class NominationSlot
    {
        public int Index = -1;
        public string NumText = "";
        public string Name = "";
        public int GradeYear;
        public string HandLabel = "";
        public bool Empty => Index < 0;
    }

    public sealed class PlayerTrainRow
    {
        public int Index;
        public string Name = "";
        public string NumText = "—";       // 背番号（ベンチ外は「—」）
        public bool BenchOut;
        public int GradeYear;
        public string HandLabel = "右投右打";
        public PlayerStrength Strength;    // カテゴリ別ランク4種（打撃/走力/守備/投手, Issue #133。総合ランクは廃止）
        public string PresetJp = "お任せ";
        public List<MenuSlot> Chips = new List<MenuSlot>();  // 横棒の元データ（メニュー別 分・固定順, Issue #133-③）
        public bool Selected;
        public bool Delegated;   // 委任中（複製・元に戻すは押せない, issue #2638）
        public bool Nominated;   // 個別指導に指名中（部員表の★列, issue #707）
    }

    public sealed class TrainingPlanView
    {
        public int Budget;
        public int RosterCount;      // 在籍の全員
        public int ShownCount;       // 絞り込み後に一覧へ出ている人数
        public string TeamRankGrade = "F";   // 共通トップバーのチーム総合力ランク

        // 個別指導3枠（Index＝ロスター添字・空き枠は -1。枠の×で外すのに使う, issue #707）
        public List<NominationSlot> Nominations = new List<NominationSlot>();
        public int NominatedCount;

        // 選択選手（ポップアップ）
        public int SelectedIndex;
        public string SelectedName = "";
        public string SelNumText = "—";
        public int SelGradeYear = 1;
        public string SelHand = "右投右打";
        public PlayerStrength SelStrength;   // カテゴリ別ランク（総合ランクは廃止, Issue #133-①）
        public bool SelNominated;
        public int SelectedTotal;
        public int SelectedRemaining;
        public int SelFielderMinutes;   // 野手練習の合計
        public int SelPitcherMinutes;   // 投手練習の合計
        public int SelDefenseMinutes;   // 守備練習の合計
        public bool DelegateOn;
        public string DelegateStateLabel = "手動";
        public bool SelHasPrev;
        public bool SelHasNext;
        public bool AtBudgetLimit;   // 残り0分（＋を押せない）

        public List<PlayerTrainRow> Rows = new List<PlayerTrainRow>();
        public List<MenuSlot> SelectedSlots = new List<MenuSlot>();   // 選択選手のメニュー別 分（野手→投手の順）
        public List<DefenseSlot> DefenseSlots = new List<DefenseSlot>(); // 守備練習（内野/外野/捕手・issue #1636）
        public List<PresetOption> PresetOptions = new List<PresetOption>(); // メニューの型
        // 変化球練習で鍛える球種（issue #2067 案A）。変化球が2つ未満なら空＝選ぶ所を出さない（1つなら均等と同じ量）。
        public List<FocusOption> FocusOptions = new List<FocusOption>();
        public List<MenuSlot> SelectedChips = new List<MenuSlot>();   // 1日の配分の横棒（一覧と同じ順）
        public List<GainBar> SelectedGrowth = new List<GainBar>();    // この配分で伸びる能力（野手11→投手5）
        // 能力の面（issue #1839）: 野手能力｜投手能力＋持ち球｜守備適性の3つ
        public List<AbilityRowInfo> SelFielderAbilities = new List<AbilityRowInfo>();
        public List<AbilityRowInfo> SelPitcherAbilities = new List<AbilityRowInfo>();
        public List<KokoSim.Unity.Components.PitchChartDatum> SelPitches = new List<KokoSim.Unity.Components.PitchChartDatum>();
        public List<AbilityRowInfo> SelDefenseAptitudes = new List<AbilityRowInfo>();
        public List<string> Templates = new List<string>();          // 保存済み週テンプレ名
        public string ActiveTemplate = "";   // 今の配分と同じ中身の週テンプレ（無ければ空＝「保存なし」/未選択）
        public List<PlayerTrainRow> CopyRows = new List<PlayerTrainRow>(); // 複製ピッカー用の全部員（フィルタ非適用・学年順, Issue #133-⑤）

        // フィルタの選択状態
        public int YearFilter;   // 0=全, 1..3=学年
        public int BenchFilter;  // 0=全員, 1=ベンチ入り, 2=ベンチ外（Issue #133-④）
    }

    /// <summary>
    /// 練習計画の状態。部員ごとの TrainingPlan（複数メニュー×分）と練習時間 budget を保持し、
    /// 純エンジンで選手ごとに1週ドライランして伸び見込みを予測する（非破壊・決定論）。
    /// </summary>
    public sealed class TrainingPlanState
    {
        private const int MinuteStep = TrainingPresets.StepMinutes;   // Custom編集の増減単位（10分・engineと共有）

        // カテゴリ別ランクの重み（単一静的ソースを参照, Issue #30/#140/#133。PlayerListState と同型）。
        private static readonly TeamStrengthCoefficients Coeff = TeamStrengthCoeff.Default;

        // Custom編集で提示する能力系メニュー（守備練習は別枠 DefenseSlots）。休養は列挙しない
        // （配分しなかった分＝残りが自動的に休養に相当する）。
        private static readonly TrainingMenu[] EditableMenus =
        {
            TrainingMenu.Batting, TrainingMenu.PowerHitting, TrainingMenu.FlyBallHitting, TrainingMenu.GroundBallHitting,
            TrainingMenu.SwingPractice,
            TrainingMenu.PlateDiscipline, TrainingMenu.ScrimmageBatting, TrainingMenu.Strength,
            TrainingMenu.Throwing, TrainingMenu.BaseRunning, TrainingMenu.Bunt,
            TrainingMenu.Pitching, TrainingMenu.BreakingBall, TrainingMenu.VelocityTraining, TrainingMenu.Running,
        };

        // 積み上げ配分バーの表示順（Issue #133-③）: 野手系→投手系（EditableMenus と同順）→守備練習。
        // 行ごとに同じ順で並べることで、縦スキャンで選手間の配分差を比較できる（UI原則①⑥）。休養は除外＝余白。
        private static readonly TrainingMenu[] BarMenuOrder =
        {
            TrainingMenu.Batting, TrainingMenu.PowerHitting, TrainingMenu.FlyBallHitting, TrainingMenu.GroundBallHitting,
            TrainingMenu.SwingPractice,
            TrainingMenu.PlateDiscipline, TrainingMenu.ScrimmageBatting, TrainingMenu.Strength,
            TrainingMenu.Throwing, TrainingMenu.BaseRunning, TrainingMenu.Bunt,
            TrainingMenu.Pitching, TrainingMenu.BreakingBall, TrainingMenu.VelocityTraining, TrainingMenu.Running,
            TrainingMenu.InfieldDefense, TrainingMenu.OutfieldDefense, TrainingMenu.CatcherDefense,
        };

        // 守備練習（issue #1636）: 守備列に並べる3行。伸びる適性はグループの位置（就いている位置がいちばん伸びる）。
        private static readonly TrainingMenu[] DefenseMenus =
        {
            TrainingMenu.InfieldDefense, TrainingMenu.OutfieldDefense, TrainingMenu.CatcherDefense,
        };

        /// <summary>統合モーダルの1段目に並べる選択肢の数（残りは2段目・issue #2385 案A）。</summary>
        internal const int PresetFirstRowCount = 7;

        // 統合モーダルに並べるプリセット選択肢。1段目＝従来の6つ＋手動（Custom）、2段目＝issue #2385 で足した7つ。
        private static readonly TrainingPreset[] SelectablePresets =
        {
            TrainingPreset.PitcherAuto, TrainingPreset.BatterAuto, TrainingPreset.Balanced,
            TrainingPreset.DefenseFocus, TrainingPreset.AceDevelopment, TrainingPreset.SluggerDevelopment,
            TrainingPreset.Custom,
            TrainingPreset.CatcherUtility, TrainingPreset.InfieldUtility, TrainingPreset.OutfieldUtility,
            TrainingPreset.SpeedDevelopment, TrainingPreset.FinessePitcher, TrainingPreset.PowerPitcher,
            TrainingPreset.WorkhorsePitcher,
        };

        private readonly TrainingCoefficients _training = new TrainingCoefficients();

        // 練習計画の単一ソースは engine の DevelopingPlayer.Plan（共有ロスター本体）へ移した（issue #484）。
        // 以前は画面ローカルの _plans[] を並行して持っており、①週送りの実適用が固定7周期メニューだけを見て
        // この配分を無視していた ②画面を離れて戻ると _plans が既定に戻る、の2重の乖離があった。
        // Plan は共有ロスターに載るので画面往復で保持され、週送り（TrainingWeek.Apply）と同じソースを読む。
        private IReadOnlyList<DevelopingPlayer> _roster; // 表示用＋計画の単一ソース（RosterService.Active）
        // 委任は選手本体（DevelopingPlayer.PlanDelegated）、週テンプレートは TrainingTemplateService が持つ＝
        // どちらも画面を離れても残り、セーブに載る（issue #2583。以前は両方ここに持っていて、タブを移ると消えていた）。
        private int _selected;
        // モーダルを開いた（＝選手を選択した）時点の配分スナップショット。「元に戻す」の復元先（issue #222⑥）。
        // null＝お任せ（DevelopingPlayer.Plan の未設定）も復元できるよう nullable で持つ。
        private TrainingPlan _revertPlan;
        private int _revertIndex = -1;
        // 現在週は全画面共有の GameClock を単一ソースとする（週送りで変化。合宿バナー・成長段階に反映）。
        private static int _week => KokoSim.Unity.Shell.GameClock.Week;
        private int _yearFilter;
        private int _benchFilter;   // 0=全員, 1=ベンチ入り, 2=ベンチ外（Issue #133-④）

        // 練習時間 budget は施設連動（Issue #128）。週送りの実適用と同じ単一ソースを読む（issue #484）。
        public int Budget => KokoSim.Unity.Shell.TrainingWeek.Budget;
        public int SelectedIndex => _selected;

        public TrainingPlanState()
        {
            // 全画面で共有する単一ソースのロスター（背番号はメンバー設定画面と一致, RosterService）。
            // 練習計画は DevelopingPlayer.Plan（null=お任せ）が単一ソース＝ここで別配列に初期化しない。
            _roster = RosterService.Active;
            // 背番号は DevelopingPlayer.UniformNumber（メンバー設定画面で編集）を単一ソースとして読む。
            // 現在週は GameClock（全画面共有）。既定はシーズン頭（週0＝4月）。冬合宿を見るには週送りする。
        }

        /// <summary>
        /// 在籍一覧が変わっていたら引き直す（週送りの年度替わり・issue #1250）。選択は同じ選手を
        /// 引き継ぎ、いなくなっていれば先頭へ戻す。変わったら true。
        /// </summary>
        public bool SyncRoster()
        {
            var old = _roster;
            var selected = _selected < old.Count ? old[_selected] : null;
            if (!RosterService.RefreshActive(ref _roster)) return false;

            var at = selected == null ? -1 : IndexOfPlayer(selected);
            _selected = at >= 0 ? at : 0;
            _revertIndex = at >= 0 && _revertIndex >= 0 ? at : -1;
            _editSnapshot = null;   // 部員が入れ替わった＝控えは別人を指す（モーダルは呼び出し側が閉じる）
            return true;
        }

        // モーダルを開いた時点の控え（issue #1534）。モーダルの操作は共有ロスターへ即時に書くので、
        // 「決定」以外（×・暗幕・Esc）で閉じたらこの控えへ戻す。選手ごとの計画・委任・個別指導の指名を持つ。
        private sealed class EditSnapshot
        {
            public DevelopingPlayer[] Players;
            public TrainingPlan[] Plans;   // null＝お任せ（未設定）もそのまま戻す
            public bool[] Delegated;
            public TrainingPlan[] PlansBefore;   // 委任する前の配分
            public bool[] Nominated;
            public PitchType?[] Focus;   // 変化球練習で鍛える球種（issue #2067）
        }

        private EditSnapshot _editSnapshot;

        /// <summary>練習設定のモーダルを開いた時点の状態を控える（issue #1534）。</summary>
        public void BeginEdit()
        {
            var n = _roster.Count;
            var snap = new EditSnapshot
            {
                Players = new DevelopingPlayer[n],
                Plans = new TrainingPlan[n],
                Delegated = new bool[n],
                PlansBefore = new TrainingPlan[n],
                Nominated = new bool[n],
                Focus = new PitchType?[n],
            };
            for (var i = 0; i < n; i++)
            {
                snap.Players[i] = _roster[i];
                snap.Plans[i] = _roster[i].Plan;
                snap.Delegated[i] = _roster[i].PlanDelegated;
                snap.PlansBefore[i] = _roster[i].PlanBeforeDelegation;
                snap.Nominated[i] = _roster[i].IndividualCoaching;
                snap.Focus[i] = _roster[i].BreakingBallFocus;
            }
            _editSnapshot = snap;
        }

        /// <summary>「決定」: モーダルでの変更をそのまま残す（控えを捨てる）。</summary>
        public void CommitEdit() => _editSnapshot = null;

        /// <summary>「決定」以外で閉じた: モーダルを開いた時点の状態へ戻す（issue #1534）。</summary>
        public void CancelEdit()
        {
            var snap = _editSnapshot;
            _editSnapshot = null;
            if (snap == null) return;
            for (var i = 0; i < snap.Players.Length; i++)
            {
                var p = snap.Players[i];
                p.Plan = snap.Plans[i];
                p.IndividualCoaching = snap.Nominated[i];
                p.BreakingBallFocus = snap.Focus[i];
                p.PlanDelegated = snap.Delegated[i];
                p.PlanBeforeDelegation = snap.PlansBefore[i];
            }
        }

        private int IndexOfPlayer(DevelopingPlayer p)
        {
            for (var i = 0; i < _roster.Count; i++) if (ReferenceEquals(_roster[i], p)) return i;
            return -1;
        }

        /// <summary>選手の練習計画（単一ソースは <see cref="DevelopingPlayer.Plan"/>）。
        /// null=未設定は全員バランス型＝週送りの <see cref="KokoSim.Unity.Shell.TrainingWeek"/> と同じ既定（issue #680）。</summary>
        private TrainingPlan PlanOf(int index)
            => _roster[index].Plan ?? TrainingPlan.Default;

        /// <summary>選手の練習計画を書き込む（単一ソース <see cref="DevelopingPlayer.Plan"/>。共有ロスターなので画面往復で保持される）。</summary>
        private void SetPlan(int index, TrainingPlan plan) => _roster[index].Plan = plan;

        public void SelectPlayer(int index)
        {
            if (index < 0 || index >= _roster.Count) return;
            _selected = index;
            _revertPlan = _roster[index].Plan;   // 生の Plan（null=お任せ）を復元先に取る
            _revertIndex = index;
        }

        /// <summary>ヘッダーの◀前／次▶（issue #222⑥）。一覧の現在フィルタ/ソート順で前後の選手へ切替。</summary>
        public void StepSelected(int delta)
        {
            var idx = SortedFilteredIndices();
            var pos = idx.IndexOf(_selected);
            if (pos < 0) return;
            var next = pos + delta;
            if (next < 0 || next >= idx.Count) return;
            SelectPlayer(idx[next]);
        }

        private bool CanStepSelected(int delta)
        {
            var idx = SortedFilteredIndices();
            var pos = idx.IndexOf(_selected);
            if (pos < 0) return false;
            var next = pos + delta;
            return next >= 0 && next < idx.Count;
        }

        /// <summary>「元に戻す」：このモーダルを開いた（＝選手を選択した）時点の配分へ復元（issue #222⑥）。</summary>
        public bool RevertSelected()
        {
            if (_revertIndex != _selected || IsDelegated(_selected)) return false;
            _roster[_selected].Plan = _revertPlan;   // null=お任せへも戻せる
            return true;
        }

        public void SetYearFilter(int grade) => _yearFilter = grade;
        public void SetBenchFilter(int mode) => _benchFilter = mode;

        /// <summary>選手のプリセットを設定（統合モーダルから選択）。委任中は無効。
        /// Custom は現在の解決済み配分を引き継いで手動編集の起点にする。</summary>
        /// <summary>変化球練習で鍛える球種を選ぶ（issue #2067 案A）。null＝均等（未指定）。委任中は変えない。</summary>
        public void SetBreakingBallFocus(int index, PitchType? type)
        {
            if (index < 0 || index >= _roster.Count || IsDelegated(index)) return;
            _roster[index].BreakingBallFocus = type;
        }

        public void SetPreset(int index, TrainingPreset preset)
        {
            if (index < 0 || index >= _roster.Count || IsDelegated(index)) return;
            SetPlan(index, preset == TrainingPreset.Custom
                ? new TrainingPlan { Preset = TrainingPreset.Custom, Allocations = CustomSnapshot(index) }
                : new TrainingPlan { Preset = preset });
        }

        /// <summary>現在の解決済み配分を Custom 編集の起点として写す。休養は budget を占有させず「残り」として扱う
        /// ため除外する（含めると休養分だけ編集可能上限が Budget 未満に張り付くバグになる）。</summary>
        private List<MenuAllocation> CustomSnapshot(int index)
        {
            var list = new List<MenuAllocation>();
            foreach (var a in ResolvedAllocations(index))
                if (a.Menu != TrainingMenu.Rest && a.Minutes > 0) list.Add(a);
            return list;
        }

        /// <summary>他選手から練習計画をコピー。immutable なのでコピー元は無傷。</summary>
        public bool CopyPlanFrom(int target, int source)
        {
            if (target < 0 || target >= _roster.Count || source < 0 || source >= _roster.Count) return false;
            if (IsDelegated(target)) return false;
            SetPlan(target, PlanOf(source));   // お任せのコピーは既定プリセットを実体化して写す（従来と同挙動）
            return true;
        }

        /// <summary>Custom編集: 指定メニューの分を増減（±ボタン・長押しリピート用）。プリセットは Custom へ切替。
        /// budget 超過は加算をクランプ（issue #222③・無音クランプ自体は据え置きだが、UI側で上限0を可視化する）。</summary>
        public void AdjustMinutes(int index, TrainingMenu menu, int deltaSteps)
        {
            if (index < 0 || index >= _roster.Count || IsDelegated(index)) return;
            var slots = new Dictionary<TrainingMenu, int>();
            foreach (var a in CustomSnapshot(index)) slots[a.Menu] = a.Minutes;
            slots.TryGetValue(menu, out var cur);
            ApplyMenuMinutes(index, slots, menu, cur + deltaSteps * MinuteStep);
        }

        /// <summary>Custom編集: 指定メニューの分を絶対値で設定（ドラッグバー用, issue #222②）。
        /// 10分単位へスナップし、他メニュー合計＋budget でクランプする。</summary>
        public void SetMinutes(int index, TrainingMenu menu, int minutesAbs)
        {
            if (index < 0 || index >= _roster.Count || IsDelegated(index)) return;
            var slots = new Dictionary<TrainingMenu, int>();
            foreach (var a in CustomSnapshot(index)) slots[a.Menu] = a.Minutes;
            var snapped = (System.Math.Max(0, minutesAbs) / MinuteStep) * MinuteStep;
            ApplyMenuMinutes(index, slots, menu, snapped);
        }

        private void ApplyMenuMinutes(int index, Dictionary<TrainingMenu, int> slots, TrainingMenu menu, int rawNext)
        {
            var next = System.Math.Max(0, rawNext);
            // budget 超過は加算分を抑える。
            var others = 0;
            foreach (var kv in slots) if (kv.Key != menu) others += kv.Value;
            next = System.Math.Min(next, System.Math.Max(0, Budget - others));
            slots[menu] = next;

            var alloc = new List<MenuAllocation>();
            foreach (var kv in slots) if (kv.Value > 0) alloc.Add(new MenuAllocation(kv.Key, kv.Value));
            SetPlan(index, PlanOf(index) with { Preset = TrainingPreset.Custom, Allocations = alloc });
        }

        /// <summary>委任トグル。委任中は編成ロック＋バランス型に委ね、外したら委任する前の配分へ戻す。</summary>
        public void ToggleDelegate(int index)
        {
            if (index < 0 || index >= _roster.Count) return;
            if (_roster[index].PlanDelegated)
            {
                _roster[index].TakeBackPlan();
                // 開いた時点の控えは委任用のバランス型。外して戻った手動の配分を「元に戻す」の戻し先に取り直す（#3016）
                if (index == _selected) { _revertPlan = _roster[index].Plan; _revertIndex = index; }
            }
            else _roster[index].DelegatePlan();
        }

        public bool IsDelegated(int index) => index >= 0 && index < _roster.Count && _roster[index].PlanDelegated;

        /// <summary>個別指導3枠の指名トグル（設計書06 §3.3・Issue #126/#707）。上限は係数
        /// TrainingCoefficients.IndividualCoachingSlots（既定3）。共有ロスター本体（DevelopingPlayer.
        /// IndividualCoaching）へ直接書き込むため、指名は育成式（DevelopmentModel）へ実効果を持つ。
        /// 判定は engine の IndividualCoachingNomination に集約（部員表の★・枠の×・モーダルの3入口が共有）。</summary>
        public NominationResult ToggleNominate(int index)
            => IndividualCoachingNomination.Toggle(_roster, index, _training.IndividualCoachingSlots);

        public bool IsNominated(int index) => index >= 0 && index < _roster.Count && _roster[index].IndividualCoaching;

        /// <summary>選択選手の現在配分を週テンプレートとして保存する。</summary>
        public void SaveTemplate()
        {
            var plan = new TrainingPlan { Preset = TrainingPreset.Custom, Allocations = CustomSnapshot(_selected) };
            TrainingTemplateService.Add(plan);
        }

        /// <summary>週テンプレの呼出（issue #222⑤）: 保存済み配分を選手へ適用する。委任中は無効。</summary>
        public void ApplyTemplate(int index, string name)
        {
            if (index < 0 || index >= _roster.Count || IsDelegated(index)) return;
            if (TrainingTemplateService.Find(name) is { } t) SetPlan(index, t.Plan);
        }

        public void RemoveTemplate(string name) => TrainingTemplateService.Remove(name);

        public TrainingPlanView BuildView()
        {
            var view = new TrainingPlanView
            {
                Budget = Budget,
                RosterCount = _roster.Count,
                SelectedIndex = _selected,
                SelectedName = _roster[_selected].Name,
                YearFilter = _yearFilter,
                BenchFilter = _benchFilter,
                Templates = TemplateNames(),
            };

            // チーム総合力（共通トップバー表示）＝6指標のリーグ標準化総合を Tier 変換（③, 全画面統一）。
            view.TeamRankGrade = KokoSim.Unity.Shell.TeamOverall.GradeOf(_roster);

            BuildNominations(view);

            // 行は「誰・カテゴリ別ランク・投打・現在のプリセット＋配分の横棒」を持つ（詳細編集はポップアップ）。
            foreach (var i in SortedFilteredIndices()) view.Rows.Add(MakeRow(i));
            view.ShownCount = view.Rows.Count;

            // 複製ピッカー（コピー元を選ぶ, Issue #133-⑤）は一覧のフィルタに関わらず全部員から選べる（学年順・安定）。
            var all = new List<int>();
            for (var i = 0; i < _roster.Count; i++) all.Add(i);
            all.Sort(GradeSort);
            foreach (var i in all) view.CopyRows.Add(MakeRow(i));

            BuildSelected(view);
            return view;
        }

        /// <summary>一覧・複製ピッカーで共用する行データ（Issue #133）。</summary>
        private PlayerTrainRow MakeRow(int i)
        {
            var src = _roster[i];
            return new PlayerTrainRow
            {
                Index = i,
                Name = src.Name,
                NumText = NumTextAt(i),
                BenchOut = src.UniformNumber == 0,
                GradeYear = src.Grade,
                HandLabel = HandednessLabels.Combined(src.Throws, src.Bats),
                Strength = PlayerStrengthProfile.Compute(src, Coeff),
                Delegated = IsDelegated(i),
                PresetJp = IsDelegated(i) ? "委任" : PresetJp(PlanOf(i).Preset),
                Chips = AllocationChips(i),
                Selected = i == _selected,
                Nominated = src.IndividualCoaching,
            };
        }

        /// <summary>配分の横棒の元データ（Issue #133-③）。解決済み配分を BarMenuOrder の固定順で列挙。
        /// 休養は除外＝棒の右側の余白として残り時間が読める。守備練習は1つおきに暗い色（AltShade）。</summary>
        private List<MenuSlot> AllocationChips(int index)
        {
            var alloc = new Dictionary<TrainingMenu, int>();
            foreach (var a in ResolvedAllocations(index))
                if (a.Menu != TrainingMenu.Rest && a.Minutes > 0)
                {
                    alloc.TryGetValue(a.Menu, out var cur);
                    alloc[a.Menu] = cur + a.Minutes;
                }

            var list = new List<MenuSlot>();
            var defPos = 0;
            foreach (var m in BarMenuOrder)
            {
                if (!alloc.TryGetValue(m, out var min)) continue;
                var isPos = UiColorIsDefensePosition(m);
                list.Add(new MenuSlot
                {
                    Menu = m, MenuJp = MenuJp(m), ShortJp = MenuShortJp(m), Icon = MenuIcon(m), Minutes = min,
                    Pitcher = IsPitcherMenu(m),
                    AltShade = isPos && (defPos++ % 2 == 1),
                });
            }
            return list;
        }

        private void BuildNominations(TrainingPlanView view)
        {
            var nominatedIdx = new List<int>();
            for (var i = 0; i < _roster.Count; i++) if (_roster[i].IndividualCoaching) nominatedIdx.Add(i);
            view.NominatedCount = nominatedIdx.Count;

            view.Nominations.Clear();
            for (var s = 0; s < _training.IndividualCoachingSlots; s++)
            {
                if (s < nominatedIdx.Count)
                {
                    var idx = nominatedIdx[s];
                    var p = _roster[idx];
                    view.Nominations.Add(new NominationSlot
                    {
                        Index = idx, NumText = NumTextAt(idx), Name = p.Name,
                        GradeYear = p.Grade, HandLabel = HandednessLabels.Combined(p.Throws, p.Bats),
                    });
                }
                else view.Nominations.Add(new NominationSlot());
            }
        }

        private void BuildSelected(TrainingPlanView view)
        {
            var sel = _roster[_selected];
            view.SelNumText = NumTextAt(_selected);
            view.SelGradeYear = sel.Grade;
            view.SelHand = HandednessLabels.Combined(sel.Throws, sel.Bats);
            view.SelStrength = PlayerStrengthProfile.Compute(sel, Coeff);
            view.SelNominated = sel.IndividualCoaching;
            view.DelegateOn = IsDelegated(_selected);
            view.DelegateStateLabel = IsDelegated(_selected) ? "委任中" : "手動";
            view.SelHasPrev = CanStepSelected(-1);
            view.SelHasNext = CanStepSelected(+1);

            // 野手練習・投手練習の編集スロット。
            var selAlloc = new Dictionary<TrainingMenu, int>();
            foreach (var a in ResolvedAllocations(_selected)) selAlloc[a.Menu] = a.Minutes;
            var total = 0;
            foreach (var m in EditableMenus)
            {
                selAlloc.TryGetValue(m, out var min);
                total += min;
                var pitcher = IsPitcherMenu(m);
                if (pitcher) view.SelPitcherMinutes += min; else view.SelFielderMinutes += min;
                view.SelectedSlots.Add(new MenuSlot
                {
                    Menu = m, MenuJp = MenuJp(m), ShortJp = MenuShortJp(m), Icon = MenuIcon(m),
                    MainEffectJp = MainEffectJp(m), Minutes = min, Pitcher = pitcher,
                });
            }

            // 守備練習（内野/外野/捕手・issue #1636）。
            foreach (var menu in DefenseMenus)
            {
                selAlloc.TryGetValue(menu, out var dmin);
                total += dmin;
                view.SelDefenseMinutes += dmin;
                view.DefenseSlots.Add(new DefenseSlot
                {
                    Menu = menu, Label = MenuIcon(menu), FullJp = MenuJp(menu), Minutes = dmin,
                });
            }

            view.SelectedTotal = total;
            view.SelectedRemaining = Budget - total;
            view.AtBudgetLimit = view.SelectedRemaining <= 0;
            view.SelectedChips = AllocationChips(_selected);

            // プリセット選択肢（ボタン＋ツールチップの説明）。
            var cur = PlanOf(_selected).Preset;
            foreach (var p in SelectablePresets)
                view.PresetOptions.Add(new PresetOption
                {
                    Preset = p,
                    Jp = PresetJp(p),
                    Desc = PresetDesc(p),
                    Selected = !IsDelegated(_selected) && p == cur,
                });

            // この配分で伸びる能力（今の能力値＋1週の伸び）。
            view.SelectedGrowth.AddRange(BuildGrowthBars(_selected));
            view.ActiveTemplate = ActiveTemplateName(_selected);

            // 能力の面（issue #1839）。持ち球は選手詳細と同じ生成（単一ソース・#735）。
            foreach (var k in FielderGrowthOrder) view.SelFielderAbilities.Add(AbilityInfoOf(sel, k));
            foreach (var k in PitcherAbilityOrder) view.SelPitcherAbilities.Add(AbilityInfoOf(sel, k));
            view.SelPitches = KokoSim.Unity.Players.PitchData.ToPitchChartData(
                KokoSim.Unity.Players.PlayerDetailState.BuildPitchData(sel),
                (int)System.Math.Round(PitcherAttributes.VelocityKmhFromLevel(sel.Level(AbilityKind.Velocity))));
            BuildFocusOptions(view, sel);
            foreach (var pos in AptitudePositions)
                view.SelDefenseAptitudes.Add(new AbilityRowInfo
                {
                    Jp = FieldPositionNames.Kanji2(pos),
                    Value = sel.Aptitude(pos),
                    Grade = Tiers.FromStrength(sel.Aptitude(pos)).ToString(),
                });
        }

        /// <summary>
        /// 鍛える球種の選択肢（issue #2067 案A）。並びとランクは球種チャート（SelPitches）と同じ＝単一ソース。
        /// 変化球が2つ未満なら出さない（1つなら選んでも均等と同じ量・設計書03 §3.1）。
        /// 選んだ球種が持ち球に無い（未習得）ときはエンジンと同じく均等として扱う。
        /// </summary>
        private static void BuildFocusOptions(TrainingPlanView view, DevelopingPlayer sel)
        {
            var breaking = new List<KokoSim.Unity.Components.PitchChartDatum>();
            foreach (var d in view.SelPitches) if (!d.IsFastball) breaking.Add(d);
            if (breaking.Count < 2) return;
            PitchType? focus = null;
            foreach (var d in breaking) if (sel.BreakingBallFocus == d.Type) focus = d.Type;
            view.FocusOptions.Add(new FocusOption { Type = null, Jp = "均等", Selected = focus == null });
            foreach (var d in breaking)
                view.FocusOptions.Add(new FocusOption { Type = d.Type, Jp = d.Name, Grade = d.Kire, Selected = focus == d.Type });
        }

        // 能力の面の表示順。野手は「この配分で伸びる能力」と同じ個数・同じ順（FielderGrowthOrder）。
        // 投手は球威を外す（見えない能力＝回転数は分析画面にだけ出る・issue #1976）。
        private static readonly AbilityKind[] PitcherAbilityOrder =
        {
            AbilityKind.Velocity, AbilityKind.Control, AbilityKind.Stamina, AbilityKind.PitchRank,
        };
        private static readonly FieldPosition[] AptitudePositions =
        {
            FieldPosition.Pitcher, FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
            FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField,
            FieldPosition.RightField,
        };

        private static AbilityRowInfo AbilityInfoOf(DevelopingPlayer p, AbilityKind k)
        {
            var v = p.ShownLevel(k);
            var info = new AbilityRowInfo { Jp = AbilityJp(k), Value = v };
            info.Grade = Tiers.FromStrength(v).ToString();
            if (k == AbilityKind.Velocity)
            {
                // 球速は km/h という実寸で読む量＝ランク分けしない（issue #736）。
                info.Grade = "";
                info.HideBar = true;
                info.Unit = "km/h";
                info.ValueText = ((int)System.Math.Round(PitcherAttributes.VelocityKmhFromLevel(v))).ToString();
            }
            return info;
        }

        // 「この配分で伸びる能力」に並べる能力。野手→投手（球威は見えない能力なので並べない・issue #1976）。変化球（球種）は出さない（キレに含まれる）。
        // 弾道・選球眼・盗塁は見えない能力なので並べない（伸びは言葉で知らせる・issue #1914・#2068・#2052）。
        private static readonly AbilityKind[] FielderGrowthOrder =
        {
            AbilityKind.Contact, AbilityKind.Power, AbilityKind.Bunt,
            AbilityKind.Speed, AbilityKind.ArmStrength, AbilityKind.ThrowAccuracy, AbilityKind.Fielding, AbilityKind.Catching,
        };
        private static readonly AbilityKind[] PitcherGrowthOrder =
        {
            AbilityKind.Velocity, AbilityKind.Control, AbilityKind.Stamina, AbilityKind.PitchRank,
        };

        // 伸びとみなす下限（浮動小数の誤差を伸びに数えない）。
        private const double GrowthEpsilon = 1e-6;

        /// <summary>
        /// 今の配分での各能力の1週の伸びを、非破壊ドライランで求める（設計書02 §5.1）。
        /// 棒の長さは「この選手が1つの練習に1日の全部を注いだときの、全能力の中で最大の伸び」を満タンにした割合。
        /// 伸びない能力も行は出す（淡色・棒なし）。
        /// </summary>
        private List<GainBar> BuildGrowthBars(int index)
        {
            var src = _roster[index];
            var gains = DryRunGains(src, null);
            var max = MaxPossibleGain(index);

            var bars = new List<GainBar>();
            foreach (var k in FielderGrowthOrder) bars.Add(MakeGainBar(src, k, false, gains[k], max));
            foreach (var k in PitcherGrowthOrder) bars.Add(MakeGainBar(src, k, true, gains[k], max));
            return bars;
        }

        private static GainBar MakeGainBar(DevelopingPlayer p, AbilityKind k, bool pitcher, double amount, double max)
        {
            var v = p.ShownLevel(k);
            var grows = amount > GrowthEpsilon;
            var bar = new GainBar
            {
                Kind = k, AbilityJp = AbilityJp(k), Pitcher = pitcher, Value = v,
                Amount = grows ? amount : 0.0,
                Grows = grows,
                Fraction = grows && max > GrowthEpsilon ? System.Math.Clamp(amount / max, 0.0, 1.0) : 0.0,
            };
            // 球速は km/h という実寸（issue #736）＝文字で出す。
            if (k == AbilityKind.Velocity)
                bar.Text = (int)System.Math.Round(PitcherAttributes.VelocityKmhFromLevel(v)) + " km/h";
            else
                bar.Grade = Tiers.FromStrength(v).ToString();
            return bar;
        }

        /// <summary>
        /// 選手の複製に1週の練習をかけ、能力ごとの伸び（レベル＋次までの割合の差分）を返す。
        /// <paramref name="planOverride"/> が null なら選手の今の計画。週送りの実適用（TrainingWeek.Apply）と
        /// 同じ入口を通す＝見込みと実際の伸びが一致する（issue #484）。
        /// </summary>
        private Dictionary<AbilityKind, double> DryRunGains(DevelopingPlayer src, TrainingPlan planOverride)
        {
            var p = src.Clone();
            if (planOverride != null) p.Plan = planOverride;
            var before = new Dictionary<AbilityKind, double>();
            foreach (var k in FielderGrowthOrder) before[k] = LevelProgress(p, k);
            foreach (var k in PitcherGrowthOrder) before[k] = LevelProgress(p, k);

            // チーム状態（結束）の効き先④（issue #1601）も実適用と同じ単一ソースから渡す。
            // 期間つきの練習効率補正（外部コーチ等・issue #2533）も実適用（HomeState.RunPracticeWeek）と同じ関数から掛ける。
            KokoSim.Unity.Shell.TrainingWeek.Apply(p, _week,
                extraMult: KokoSim.Unity.Shell.TrainingBoostService.MultiplierFor(src.Id), roster: _roster,
                cohesionMultiplier: KokoSim.Unity.Shell.ChemistryDisplay.CurrentTrainingMultiplier());   // 練習不可週は何もしない（全て0）

            var gains = new Dictionary<AbilityKind, double>();
            foreach (var kv in before)
            {
                var d = LevelProgress(p, kv.Key) - kv.Value;
                gains[kv.Key] = System.Math.Max(0.0, d);
            }
            return gains;
        }

        // 取りうる最大の伸びのキャッシュ（±のたびに14回のドライランを回さない）。配分では変わらない入力だけをキーにする。
        private DevelopingPlayer _maxGainPlayer;
        private string _maxGainKey;
        private double _maxGain;

        /// <summary>
        /// この選手が、1日の全部を1つの練習（野手・投手練習の各メニュー）に注いだときの伸びの最大（全能力の中で）。
        /// 伸びの棒の満タン。個別指導・週・予算・チーム状態で変わるのでキーに含める。
        /// </summary>
        private double MaxPossibleGain(int index)
        {
            var src = _roster[index];
            var key = _week + "|" + Budget + "|" + src.IndividualCoaching + "|"
                + KokoSim.Unity.Shell.ChemistryDisplay.CurrentTrainingMultiplier().ToString("R") + "|"
                + KokoSim.Unity.Shell.TrainingBoostService.MultiplierFor(src.Id).ToString("R");
            if (ReferenceEquals(src, _maxGainPlayer) && key == _maxGainKey) return _maxGain;

            var max = 0.0;
            // 守備練習（DefenseMenus）も満タンの計算に入れる＝入れないと守備の棒が途中で頭打ちになる（#3016）
            foreach (var m in EditableMenus.Concat(DefenseMenus))
            {
                var plan = new TrainingPlan
                {
                    Preset = TrainingPreset.Custom,
                    Allocations = new List<MenuAllocation> { new MenuAllocation(m, Budget) },
                };
                foreach (var g in DryRunGains(src, plan).Values) if (g > max) max = g;
            }
            _maxGainPlayer = src;
            _maxGainKey = key;
            _maxGain = max;
            return max;
        }

        /// <summary>連続レベル進捗＝レベル＋（次までのexp割合）。週差分を取ると「今週の成長量」になる。</summary>
        private double LevelProgress(DevelopingPlayer p, AbilityKind k)
        {
            // 必要expはエンジン（DevelopmentModel.ApplyExp）と同じく「表示Lv＋7」（AbilityScale.Phys）で引く（issue #2935）。
            var req = _training.RequiredExp(AbilityScale.Phys(p.Level(k)));
            var progress = p.Level(k) + (req > 0 ? p.Exp(k) / req : 0.0);
            if (k != AbilityKind.PitchRank || p.LearnedPitches.Count == 0) return progress;
            // 表示のキレ＝土台＋球種ごとの鍛えた分の平均（issue #2067）。鍛える球種を選ぶと経験値は共有の PitchRank でなく
            // その球種の鍛えた分へ入るので、鍛えた分の進み具合も平均して足す（足さないと選んだ週の伸びが0に見える）。
            // 必要expはエンジン（DevelopmentModel.ApplyLearnedPitchExp）と同じくその球種のいまのランクで引く。
            var focus = 0.0;
            foreach (var lp in p.LearnedPitches)
            {
                var reqP = _training.RequiredExp(AbilityScale.Phys(p.Level(k) + lp.SharpnessOffset + lp.FocusGain));
                focus += lp.FocusGain + (reqP > 0 ? lp.FocusExp / reqP : 0.0);
            }
            return progress + focus / p.LearnedPitches.Count;
        }

        /// <summary>今の配分と中身が同じ週テンプレの名前（無ければ空）。選択欄の表示に使う。</summary>
        private string ActiveTemplateName(int index)
        {
            var cur = AllocationKey(CustomSnapshot(index));
            foreach (var t in TrainingTemplateService.All)
                if (AllocationKey(t.Plan.Allocations) == cur) return t.Name;
            return "";
        }

        private static string AllocationKey(IEnumerable<MenuAllocation> alloc)
        {
            var sum = new SortedDictionary<int, int>();
            if (alloc != null)
                foreach (var a in alloc)
                {
                    if (a.Menu == TrainingMenu.Rest || a.Minutes <= 0) continue;
                    sum.TryGetValue((int)a.Menu, out var cur);
                    sum[(int)a.Menu] = cur + a.Minutes;
                }
            var sb = new System.Text.StringBuilder();
            foreach (var kv in sum) sb.Append(kv.Key).Append(':').Append(kv.Value).Append(';');
            return sb.ToString();
        }

        private static bool IsPitcherMenu(TrainingMenu m)
            => m == TrainingMenu.Pitching || m == TrainingMenu.BreakingBall
               || m == TrainingMenu.VelocityTraining || m == TrainingMenu.Running;

        private static bool UiColorIsDefensePosition(TrainingMenu m)
            => m == TrainingMenu.InfieldDefense || m == TrainingMenu.OutfieldDefense || m == TrainingMenu.CatcherDefense;

        private static string PresetDesc(TrainingPreset preset) => preset switch
        {
            TrainingPreset.PitcherAuto => "投手向け。投げ込み・変化球・球速・走り込みを自動で配分します。",
            TrainingPreset.BatterAuto => "野手向け。打撃・長打・選球・守備・走塁を幅広く自動で配分します。",
            TrainingPreset.Balanced => "打撃・投球・守備をまんべんなく。迷ったらこれ。",
            TrainingPreset.DefenseFocus => "守備と送球を重点強化。堅い守りのチーム作りに。",
            TrainingPreset.AceDevelopment => "投げ込み・球速・変化球に集中。エースを一気に育てます。",
            TrainingPreset.SluggerDevelopment => "長打・打撃・筋力に集中。主砲の一発を伸ばします。",
            TrainingPreset.CatcherUtility => "捕手として育てる。捕手守備・送球・打撃を鍛えます。守備は捕手守備に固定。",
            TrainingPreset.InfieldUtility => "内野手として育てる。内野守備・送球・打撃・走塁・バントを鍛えます。守備は内野守備に固定。",
            TrainingPreset.OutfieldUtility => "外野手として育てる。外野守備・肩・走力・打撃を鍛えます。守備は外野守備に固定。",
            TrainingPreset.SpeedDevelopment => "走塁・バント・ミートに集中。1・2番向けの俊足巧打を育てます。",
            TrainingPreset.FinessePitcher => "制球とキレを磨く。投げ込みと変化球を厚く、球速は薄く。",
            TrainingPreset.PowerPitcher => "最速と球威を伸ばす。球速強化・筋力・走り込み。",
            TrainingPreset.WorkhorsePitcher => "スタミナと制球を鍛え、長いイニングを投げ切る投手に。",
            _ => "各メニューの時間を自分で配分します（10分単位）。プリセットなし＝カスタム。",
        };

        /// <summary>フィルタ＋ソート後の選手索引列（Row.Index は素の名簿索引を保持）。</summary>
        private List<int> SortedFilteredIndices()
        {
            var idx = new List<int>();
            for (var i = 0; i < _roster.Count; i++)
            {
                if (_yearFilter != 0 && _roster[i].Grade != _yearFilter) continue;
                // ベンチ入り＝背番号1–20、ベンチ外＝0（DevelopingPlayer.UniformNumber の確立済み判定, Issue #133-④）。
                var benchOut = _roster[i].UniformNumber == 0;
                if (_benchFilter == 1 && benchOut) continue;
                if (_benchFilter == 2 && !benchOut) continue;
                idx.Add(i);
            }

            idx.Sort(GradeSort);
            return idx;
        }

        /// <summary>学年昇順→名簿索引（＝生成時の固定ID）昇順。レギュラー変動で並びが動かない安定順。</summary>
        private int GradeSort(int a, int b)
        {
            var g = _roster[a].Grade.CompareTo(_roster[b].Grade);
            return g != 0 ? g : a.CompareTo(b);
        }

        private List<string> TemplateNames()
        {
            var names = new List<string>();
            foreach (var t in TrainingTemplateService.All) names.Add(t.Name);
            return names;
        }

        // プリセットの守備練習はその選手のふだんのグループ（週送りの TrainingWeek.Apply と同じ解決・issue #1636）。
        private IReadOnlyList<MenuAllocation> ResolvedAllocations(int index)
            => TrainingPresets.Resolve(PlanOf(index), Budget, _roster[index],
                KokoSim.Unity.Shell.TrainingWeek.AssignedPosition(_roster[index]));

        /// <summary>背番号の表示テキスト（ベンチ外は「—」）。単一ソースは DevelopingPlayer.UniformNumber。</summary>
        private string NumTextAt(int index)
            => _roster[index].UniformNumber == 0 ? "—" : _roster[index].UniformNumber.ToString();

        private static string PresetJp(TrainingPreset preset) => preset switch
        {
            TrainingPreset.PitcherAuto => "投手お任せ",
            TrainingPreset.BatterAuto => "野手お任せ",
            TrainingPreset.Balanced => "バランス型",
            TrainingPreset.DefenseFocus => "守備重視型",
            TrainingPreset.AceDevelopment => "エース育成型",
            TrainingPreset.SluggerDevelopment => "主砲育成型",
            TrainingPreset.CatcherUtility => "捕手汎用",
            TrainingPreset.InfieldUtility => "内野汎用",
            TrainingPreset.OutfieldUtility => "外野汎用",
            TrainingPreset.SpeedDevelopment => "俊足・機動力型",
            TrainingPreset.FinessePitcher => "技巧派投手型",
            TrainingPreset.PowerPitcher => "速球派投手型",
            TrainingPreset.WorkhorsePitcher => "先発完投型",
            _ => "カスタム",
        };

        private static string MenuJp(TrainingMenu m) => m switch
        {
            TrainingMenu.Batting => "打撃",
            TrainingMenu.PowerHitting => "長打",
            TrainingMenu.FlyBallHitting => "フライ打撃",
            TrainingMenu.GroundBallHitting => "ゴロ打撃",
            TrainingMenu.SwingPractice => "素振り",
            TrainingMenu.PlateDiscipline => "選球",
            TrainingMenu.ScrimmageBatting => "シート打撃",
            TrainingMenu.Strength => "筋力",
            TrainingMenu.BaseRunning => "走塁",
            TrainingMenu.InfieldDefense => "内野守備",
            TrainingMenu.OutfieldDefense => "外野守備",
            TrainingMenu.CatcherDefense => "捕手守備",
            TrainingMenu.Throwing => "遠投",
            TrainingMenu.Pitching => "投込",
            TrainingMenu.BreakingBall => "変化球",
            TrainingMenu.Running => "走込",
            TrainingMenu.VelocityTraining => "球速",
            TrainingMenu.Bunt => "バント",
            TrainingMenu.Rest => "休養",
            _ => m.ToString(),
        };

        /// <summary>一覧の横棒に書く略称（2〜3字）。守備練習は「内守」の形。</summary>
        private static string MenuShortJp(TrainingMenu m) => m switch
        {
            TrainingMenu.FlyBallHitting => "フライ",
            TrainingMenu.GroundBallHitting => "ゴロ",
            TrainingMenu.ScrimmageBatting => "シート",
            TrainingMenu.InfieldDefense => "内守",
            TrainingMenu.OutfieldDefense => "外守",
            TrainingMenu.CatcherDefense => "捕守",
            _ => MenuJp(m),
        };

        // SDF丸ゴフォントで確実に描画される漢字1文字アイコン（絵文字はグリフ欠落の恐れ）。
        private static string MenuIcon(TrainingMenu m) => m switch
        {
            TrainingMenu.Batting => "打",
            TrainingMenu.PowerHitting => "長",
            TrainingMenu.FlyBallHitting => "飛",
            TrainingMenu.GroundBallHitting => "地",
            TrainingMenu.SwingPractice => "振",
            TrainingMenu.PlateDiscipline => "選",
            TrainingMenu.ScrimmageBatting => "実",
            TrainingMenu.Strength => "筋",
            TrainingMenu.BaseRunning => "走",
            TrainingMenu.InfieldDefense => "内",
            TrainingMenu.OutfieldDefense => "外",
            TrainingMenu.CatcherDefense => "捕",
            TrainingMenu.Throwing => "遠",
            TrainingMenu.Pitching => "投",
            TrainingMenu.BreakingBall => "変",
            TrainingMenu.Running => "ス",
            TrainingMenu.VelocityTraining => "速",
            TrainingMenu.Bunt => "犠",
            TrainingMenu.Rest => "休",
            _ => "守",
        };

        private static string MainEffectJp(TrainingMenu m)
        {
            var eff = TrainingMenus.Effects(m);
            if (eff.Main is AbilityKind k) return AbilityJp(k);
            return m == TrainingMenu.Rest ? "休養" : "";
        }

        // 能力表示名は単一ソース（KokoSim.Unity.Shell.AbilityLabels）に集約（issue #94）。
        private static string AbilityJp(AbilityKind k) => KokoSim.Unity.Shell.AbilityLabels.Jp(k);
    }
}
