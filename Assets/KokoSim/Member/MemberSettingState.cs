using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Components;   // PitchChartDatum（持ち球ミニチャート, issue #94）
using KokoSim.Unity.Players;      // PlayerDetailState.BuildPitchData / PitchData（球種データ単一ソース）
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Member
{
    // ── View DTO（コントローラは描画するだけ・エンジン非依存） ──

    /// <summary>背番号枠1つ分の表示データ。PlayerIndex<0 は未割当。</summary>
    public sealed class SlotView
    {
        public int Number;
        public string PosKanji = "";     // 1〜9のみ守備位置慣例（10〜20は空）
        public bool IsStarter;           // 背番号1〜9
        public bool IsPicked;            // 選択中の選手（この枠に居る）
        public int PlayerIndex = -1;     // 共有ロスターの安定index（-1=未割当）
        public string Name = "";
        public int GradeYear;   // 学年（1〜3）
        public string HandLabel = "";    // 投打（例「右投左打」）
        // 枠のランクチップ：1〜9は「その守備位置の適性」（投=投手ランク）のみ。10〜20は非表示（issue #220）。
        public string RankGrade = "";
        public bool IsCaptain;
    }

    /// <summary>割当元プールの1選手。</summary>
    public sealed class PoolView
    {
        public int Index;
        public string Name = "";
        public int GradeYear;
        public string HandLabel = "";    // 投打（例「右投左打」）
        public bool IsCaptain;
        public bool IsPicked;            // 選択中の選手
    }

    /// <summary>比較カード（A/B）。Present=false は空きスロット。</summary>
    public sealed class CompareCard
    {
        public bool Present;
        public string Name = "";
        public int GradeYear;
        public string HandLabel = "";    // 投打（例「右投左打」）
        /// <summary>この画面での立場（「背番号4」「ベンチ外」）。プレイヤーが決めた割当だけを出す。</summary>
        public string RoleText = "";
        public PlayerStrength Strength = new PlayerStrength(0, 0, 0, 0);   // カテゴリ別ランク（打撃/走力/守備/投手）
        public bool IsCaptain;
        public KokoSim.Engine.Players.SkillSet Skills;   // 特殊能力（見えている分だけ表示・issue #738）
        // 持ち球のミニ球種変化チャート用データ（issue #94 案C）。未習得選手はストレート1球のみ。
        public System.Collections.Generic.List<PitchChartDatum> Pitches = new System.Collections.Generic.List<PitchChartDatum>();
    }

    public sealed class MemberSettingView
    {
        public int AssignedCount;
        public int BenchOutCount;
        public bool Locked;              // 大会中（自校が残っている間）は背番号・ベンチ入りを変えられない
        public string TeamRankGrade = "C";
        public List<SlotView> Slots = new List<SlotView>();
        public List<PoolView> Pool = new List<PoolView>();
        public CompareCard CardA = new CompareCard();
        public CompareCard CardB = new CompareCard();
        public int Tab;                  // 0=野手能力（＋守備適性ダイヤ） / 1=投手能力
        public string[] TabLabels = PlayerCompareTabs.TabLabels;
        // 持ち球のミニ球種チャートを出すタブか（issue #293）。投手能力タブのみ。単一ソースは PlayerCompareTabs。
        public bool ShowPitchChart;
        public List<PlayerCompareRow> Rows = new List<PlayerCompareRow>();
        // 守備適性ダイヤ（野手能力タブ内に併載・選手ごとに1枚）。ShowApt=false のタブでは描かない。
        // AptA/AptB は9守備位置（投捕一二三遊左中右順）のランク（G〜S）。未選択の側は Has*=false。
        public bool ShowApt;
        public bool HasAptA;
        public bool HasAptB;
        public List<string> AptA = new List<string>();
        public List<string> AptB = new List<string>();
    }

    /// <summary>
    /// メンバー設定（背番号1〜20割当＋2選手比較）の状態。全画面共有の RosterService.Active を
    /// 単一ソースに、背番号割当は UniformNumberAssigner（エンジン）へ委譲する。ここはUnityEngine非依存。
    /// </summary>
    public sealed class MemberSettingState
    {
        private const int Slots = UniformNumberAssigner.BenchSize; // 20

        // 背番号1〜9の守備位置慣例（設計書06 §3.3b）。ダイヤモンド配置のヒント。
        private static readonly string[] StarterPos = { "投", "捕", "一", "二", "三", "遊", "左", "中", "右" };
        // 背番号1〜9 → 守備ポジション（適性の参照先）。
        private static readonly FieldPosition[] SlotPosition =
        {
            FieldPosition.Pitcher, FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
            FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField,
            FieldPosition.RightField,
        };

        // 比較タブ①野手能力（＋守備適性ダイヤ） ②投手能力。タブ定義・行組み立ては単一ソース
        // KokoSim.Unity.Shell.PlayerCompareTabs（スタメン決定画面と共有, issue #192）。

        // カテゴリ別ランク算出係数（チーム総合力パネル等と同一・単一ソース、Issue #140）。
        private static readonly TeamStrengthCoefficients Coeff = TeamStrengthCoeff.Default;
        // 実効守備力（Fielding×適性補正）の係数（単一ソース、issue #371）。
        private static readonly Engine.Match.Fielding.FieldingCoefficients FieldingCoeffDefault = FieldingCoeff.Default;

        private IReadOnlyList<DevelopingPlayer> _roster;
        // 統合モデル：_picked＝クリックで選択中の選手（比較の左）。_hovered＝カーソルを合わせた選手（比較の右）。
        // もう一度クリックすると _picked と対象の背番号を交換する（＝「入れ替わる」）。
        private int _picked = -1;
        private int _hovered = -1;
        private int _tab;

        private readonly Func<bool> _isLocked;

        public MemberSettingState() : this(() => GameSession.Current.UniformNumbersLocked) { }

        public MemberSettingState(Func<bool> isLocked)
        {
            _isLocked = isLocked;
            _roster = RosterService.Active;
        }

        /// <summary>背番号・ベンチ入りを固めている間か。true の間は割当の4操作が何もしない。</summary>
        public bool Locked => _isLocked();

        /// <summary>
        /// 在籍一覧が変わっていたら引き直す（週送りの年度替わり・issue #1250）。選択・ホバーは同じ選手を
        /// 引き継ぎ、いなくなっていれば解除する。変わったら true。
        /// </summary>
        public bool SyncRoster()
        {
            var old = _roster;
            var picked = _picked >= 0 && _picked < old.Count ? old[_picked] : null;
            var hovered = _hovered >= 0 && _hovered < old.Count ? old[_hovered] : null;
            if (!RosterService.RefreshActive(ref _roster)) return false;
            _picked = picked == null ? -1 : IndexOfPlayer(picked);
            _hovered = hovered == null ? -1 : IndexOfPlayer(hovered);
            return true;
        }

        private int IndexOfPlayer(DevelopingPlayer p)
        {
            for (var i = 0; i < _roster.Count; i++) if (ReferenceEquals(_roster[i], p)) return i;
            return -1;
        }

        // ── 操作（コントローラから呼ぶ。呼び出し後に再描画する） ──

        /// <summary>
        /// 枠クリック。選手を選択中なら、その枠へ配置（占有していれば背番号を交換／空きなら移動）。
        /// 未選択で占有枠なら、その選手を選択する（枠から掴む）。
        /// </summary>
        public void ClickSlot(int number)
        {
            if (Locked) return;
            if (_picked >= 0)
            {
                UniformNumberAssigner.Place(_roster, _roster[_picked], number);
                _picked = -1;
                return;
            }
            var holder = IndexOfNumber(number);
            if (holder >= 0) _picked = holder;   // 占有枠から選択
        }

        /// <summary>
        /// プール（ベンチ外）選手クリック。未選択なら選択。枠から選択中の選手がいれば背番号を交換
        /// （＝そのベンチ入り選手は控え落ち）。同じ選手を再クリックで選択解除。
        /// </summary>
        public void ClickPool(int index)
        {
            if (Locked) return;
            if (index < 0 || index >= _roster.Count) return;
            if (_picked < 0) { _picked = index; return; }
            if (_picked == index) { _picked = -1; return; }
            UniformNumberAssigner.SwapPlayers(_roster[_picked], _roster[index]);
            _picked = -1;
        }

        /// <summary>枠の割当を解除（ベンチ外へ）。</summary>
        public void ClearSlot(int number)
        {
            if (Locked) return;
            var holder = IndexOfNumber(number);
            if (holder >= 0) UniformNumberAssigner.Clear(_roster[holder]);
        }

        /// <summary>カーソルを合わせた選手。未選択なら比較の左、選択中(_picked)があれば右に出る。-1＝ホバーなし。</summary>
        public void SetHovered(int index) => _hovered = index;

        /// <summary>カーソルが一覧の外へ出た。ホバーを解除する（枠と枠の隙間では呼ばない＝比較が既定の選手へ戻ってチラつかない）。変わったら true。</summary>
        public bool ClearHovered()
        {
            if (_hovered < 0) return false;
            _hovered = -1;
            return true;
        }

        public void SetTab(int tab) => _tab = Math.Clamp(tab, 0, 1);

        /// <summary>能力順で背番号を仮割当し直す（自動割当ボタン）。</summary>
        public void AutoAssign()
        {
            if (Locked) return;
            UniformNumberAssigner.AutoAssign(_roster);
            _picked = -1;
        }

        // ── View 構築 ──

        public MemberSettingView BuildView()
        {
            var v = new MemberSettingView { Tab = _tab, Locked = Locked };

            for (var n = 1; n <= Slots; n++)
            {
                var idx = IndexOfNumber(n);
                var slot = new SlotView
                {
                    Number = n,
                    IsStarter = n <= 9,
                    PosKanji = n <= 9 ? StarterPos[n - 1] : "",
                    IsPicked = idx >= 0 && idx == _picked,
                    PlayerIndex = idx,
                };
                if (idx >= 0)
                {
                    var p = _roster[idx];
                    slot.Name = p.Name;
                    slot.GradeYear = p.Grade;
                    slot.HandLabel = HandednessLabels.Combined(p.Throws, p.Bats, p.ThrowingStyle);
                    slot.RankGrade = n <= 9 ? SlotRank(p, n) : "";
                    slot.IsCaptain = p.IsCaptain;
                    v.AssignedCount++;
                }
                v.Slots.Add(slot);
            }
            v.BenchOutCount = _roster.Count - v.AssignedCount;

            // プール：ベンチ外（背番号未割当）だけを打撃力降順で並べる。
            // 「選手個人の総合ランク」は #30 で廃止＝並べ替えキーも用途に合うカテゴリ別指標へ寄せた（issue #270）。
            var ordered = Enumerable.Range(0, _roster.Count)
                .Where(i => _roster[i].UniformNumber == 0)
                .OrderByDescending(i => PlayerStrengthProfile.Compute(_roster[i], Coeff).Batting);
            foreach (var i in ordered)
            {
                var p = _roster[i];
                v.Pool.Add(new PoolView
                {
                    Index = i,
                    Name = p.Name,
                    GradeYear = p.Grade,
                    HandLabel = HandednessLabels.Combined(p.Throws, p.Bats, p.ThrowingStyle),
                    IsCaptain = p.IsCaptain,
                    IsPicked = _picked == i,
                });
            }

            if (_roster.Count > 0)
                v.TeamRankGrade = Tiers.FromStrength(_roster.Average(p => p.AverageLevel())).ToString();

            // 左＝選択中(_picked)、右＝ホバー中(_hovered)。右は選択中があるときだけ／別人のときだけ。
            // 未選択のときはホバーだけで能力値を見せる（左＝ホバー選手）。クリック不要で一覧を舐められる。
            // どちらも無いときは背番号1の選手を左に出す（オーダー画面の「初期は1番打者」と同じ扱い＝表を空にしない）。
            var leftIdx = _picked >= 0 ? _picked : _hovered >= 0 ? _hovered : DefaultLeft();
            var rightIdx = (_picked >= 0 && _hovered != _picked) ? _hovered : -1;
            v.CardA = MakeCard(leftIdx);
            v.CardB = MakeCard(rightIdx);
            v.ShowPitchChart = PlayerCompareTabs.ShowPitchChart(_tab);
            BuildRows(v, leftIdx, rightIdx);
            BuildAptNodes(v, leftIdx, rightIdx);
            return v;
        }

        private void BuildRows(MemberSettingView v, int leftIdx, int rightIdx)
        {
            var a = leftIdx >= 0 ? _roster[leftIdx] : null;
            var b = rightIdx >= 0 ? _roster[rightIdx] : null;
            v.Rows = PlayerCompareTabs.BuildRows(_tab, a, b);
        }

        // 守備適性ダイヤ（野手能力タブでのみ表示）。選手ごとに1枚ぶん、9守備位置のランクを作る。
        private void BuildAptNodes(MemberSettingView v, int leftIdx, int rightIdx)
        {
            var a = leftIdx >= 0 ? _roster[leftIdx] : null;
            var b = rightIdx >= 0 ? _roster[rightIdx] : null;
            v.ShowApt = _tab == 0 && (a != null || b != null);
            if (!v.ShowApt) return;

            v.HasAptA = a != null;
            v.HasAptB = b != null;
            for (var i = 0; i < SlotPosition.Length; i++)
            {
                // 判断画面は実効守備力ランク一本（issue #371）＝ Fielding×適性補正。生の適性ランクは出さない。
                if (a != null) v.AptA.Add(Tiers.FromStrength(EffectiveFielding.Rank(a, SlotPosition[i], FieldingCoeffDefault)).ToString());
                if (b != null) v.AptB.Add(Tiers.FromStrength(EffectiveFielding.Rank(b, SlotPosition[i], FieldingCoeffDefault)).ToString());
            }
        }

        private CompareCard MakeCard(int index)
        {
            if (index < 0 || index >= _roster.Count) return new CompareCard { Present = false };
            var p = _roster[index];
            var topKmh = (int)System.Math.Round(PitcherAttributes.VelocityKmhFromLevel(p.Level(AbilityKind.Velocity)));
            return new CompareCard
            {
                Present = true,
                Name = p.Name,
                GradeYear = p.Grade,
                HandLabel = HandednessLabels.Combined(p.Throws, p.Bats, p.ThrowingStyle),
                RoleText = p.UniformNumber > 0 ? "背番号" + p.UniformNumber : "ベンチ外",
                Strength = PlayerStrengthProfile.Compute(p, Coeff),
                IsCaptain = p.IsCaptain,
                Skills = p.Skills,
                // 持ち球（ミニ球種チャート）は詳細画面と同じ生成ロジック（単一ソース, issue #94 案C）。
                Pitches = PitchData.ToPitchChartData(PlayerDetailState.BuildPitchData(p), topKmh),
            };
        }

        // 何も選んでいないときの比較の左：背番号の若い順に最初の選手（割当が無ければ部員の先頭）。
        private int DefaultLeft()
        {
            for (var n = 1; n <= Slots; n++)
            {
                var idx = IndexOfNumber(n);
                if (idx >= 0) return idx;
            }
            return _roster.Count > 0 ? 0 : -1;
        }

        private int IndexOfNumber(int number)
        {
            for (var i = 0; i < _roster.Count; i++)
                if (_roster[i].UniformNumber == number) return i;
            return -1;
        }

        // 背番号1〜9のランク：投=投手ランク（投手能力平均）、他=その守備位置の実効守備力ランク（issue #371）。
        private static string SlotRank(DevelopingPlayer p, int number)
        {
            if (number == 1)
            {
                var sum = 0.0;
                foreach (var k in AbilityKinds.Pitching) sum += p.Level(k);
                return Tiers.FromStrength(sum / AbilityKinds.Pitching.Length).ToString();
            }
            return Tiers.FromStrength(EffectiveFielding.Rank(p, SlotPosition[number - 1], FieldingCoeffDefault)).ToString();
        }
    }
}
