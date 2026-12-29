// ViewModel層（設計書06 §3.2 選手一覧）。UnityEngine 非依存に保つ。
// 1人1行の名簿。列の見出しで並べ替える（issue #3454）。調子は試合系画面限定のため出さない（issue #214）。
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Players
{
    /// <summary>名簿の列（並べ替えのキー）。並びは画面の列の順。</summary>
    public enum PlayerSort { Number, Name, Grade, Batting, Mobility, Defense, Pitching, Injury }

    /// <summary>カテゴリの力1つ（ランクと数字）。ランクは<b>出している数字から</b>引く（39.6 は「E 40」・issue #3454）。</summary>
    public readonly struct PlayerPower
    {
        public readonly string Grade;
        public readonly int Value;

        public PlayerPower(double strength)
        {
            Value = Tiers.DisplayPoints(strength);
            Grade = Tiers.FromDisplayed(strength).ToString();
        }
    }

    public sealed class PlayerRow
    {
        public int Index;                 // roster 生成順の安定 index（詳細画面へ受け渡す）
        public string Name = "";
        /// <summary>背番号（メンバー設定で割当。0＝ベンチ外）。</summary>
        public int UniformNumber;
        public int GradeYear;
        /// <summary>打撃力・走力・守備力・投手力（この順）。野手／投手を問わず全員に4つ出す（Issue #30・#93）。</summary>
        public PlayerPower[] Powers = new PlayerPower[0];
        /// <summary>故障が治るまでの週数（0＝健常）。傷病名と程度は右の1人の見出しに出す。</summary>
        public int InjuryWeeks;
    }

    public sealed class PlayerListView
    {
        public int Total;
        public PlayerSort Sort;
        public bool Descending;
        public List<PlayerRow> Rows = new List<PlayerRow>();
    }

    /// <summary>
    /// 名簿の選び方: 行に乗せると見る選手が替わり、押すと固定する（もう一度押すと外れる）。固定の間は乗せても替わらない。
    /// いま見ている選手の添字は <see cref="PlayerSelection.Index"/>（詳細・選手分析と共有）。
    /// </summary>
    public sealed class PlayerListPick
    {
        /// <summary>押して固定した選手（-1＝固定していない）。</summary>
        public int Locked { get; private set; } = -1;

        /// <summary>一度でも自分で選んだか。選ぶまでは、並べ替えるたびに先頭の行を見せる。</summary>
        public bool Chosen { get; private set; }

        // 最後に選んだ選手。部からいなくなっていたら、選択と固定を最初からにする（選手IDは進行ごとに振り直すので選手そのもので見る）
        private DevelopingPlayer _last;

        /// <summary>行に乗せた。見る選手が替わったら true。</summary>
        public bool Hover(int index, PlayerListState state) => Locked < 0 && Choose(index, state);

        /// <summary>行を押した（固定／固定を外す／別の行へ固定し直す）。見る選手が替わったら true。</summary>
        public bool Press(int index, PlayerListState state)
        {
            Locked = Locked == index ? -1 : index;
            return Choose(index, state);
        }

        private bool Choose(int index, PlayerListState state)
        {
            var changed = PlayerSelection.Index != index;
            PlayerSelection.Index = index;
            Chosen = true;
            _last = state.At(index);
            return changed;
        }

        /// <summary>
        /// 画面を開いた。選んだ選手がもう部にいなければ（新しいゲーム・ロード・卒業）最初から。
        /// 通知などから選手を指名して開いたときは、その選手を選んだことにする。よそで別の選手に替わっていたら固定を外す。
        /// </summary>
        public void Open(PlayerListState state)
        {
            if (_last != null && !state.Has(_last)) Reset();
            if (PlayerSelection.Pinned) { Chosen = true; PlayerSelection.Pinned = false; }
            if (Locked != PlayerSelection.Index) Locked = -1;
        }

        /// <summary>選択と固定を最初からにする（年度替わりで部員が入れ替わった）。</summary>
        public void Reset()
        {
            Locked = -1;
            Chosen = false;
            _last = null;
        }
    }

    /// <summary>
    /// 選手一覧の状態。純エンジンで生成した部員をソートして表に整形する。
    /// 共有ロスター（RosterService）の部員を使い、全画面で同一チームとして見せる。
    /// </summary>
    public sealed class PlayerListState
    {
        // カテゴリ別ランクの重み（単一静的ソースを参照, Issue #30・2026-07-22 owner決定 候補A・#140 集約）。
        private static readonly TeamStrengthCoefficients Coeff = TeamStrengthCoeff.Default;

        private IReadOnlyList<DevelopingPlayer> _roster;

        public PlayerSort Sort { get; private set; } = PlayerSort.Grade;
        public bool Descending { get; private set; } = true;

        public PlayerListState()
        {
            // 全画面で共有する単一ソースのロスター（背番号など可変状態を画面間で一致させる, RosterService）。
            _roster = RosterService.Active;
        }

        /// <summary>在籍一覧が変わっていたら引き直す（週送りの年度替わり・issue #1250）。変わったら true。</summary>
        public bool SyncRoster() => RosterService.RefreshActive(ref _roster);

        /// <summary>名簿の添字の選手（範囲の外は null）。</summary>
        public DevelopingPlayer At(int index) => index >= 0 && index < _roster.Count ? _roster[index] : null;

        /// <summary>
        /// その選手がまだ部にいるか。選手IDは進行ごとに1から振り直すので、番号でなく選手そのものを見る。
        /// </summary>
        public bool Has(DevelopingPlayer player) => player != null && _roster.Contains(player);

        /// <summary>
        /// 列の見出しを押す。並べている列なら逆順に、別の列ならその列の「先に見たい側」から
        /// （背番号と名前は小さい順、学年・力・故障は大きい順）。
        /// </summary>
        public void Press(PlayerSort column)
        {
            Descending = column == Sort ? !Descending : !(column is PlayerSort.Number or PlayerSort.Name);
            Sort = column;
        }

        public PlayerListView BuildView()
        {
            var rows = new List<(PlayerRow Row, PlayerStrength Strength)>();
            for (var i = 0; i < _roster.Count; i++)
            {
                var strength = PlayerStrengthProfile.Compute(_roster[i], Coeff);
                rows.Add((BuildRow(_roster[i], i, strength), strength));
            }

            var view = new PlayerListView { Total = _roster.Count, Sort = Sort, Descending = Descending };
            view.Rows.AddRange(Ordered(rows).Select(r => r.Row));
            return view;
        }

        /// <summary>
        /// 並べ替え。背番号の無い選手・故障していない選手は、逆順にしても末尾のまま（空の欄が上に来ない）。
        /// 同じ値どうしは学年の高い順→名前順で決める＝どの列でも並びが揺れない。
        /// </summary>
        private IEnumerable<(PlayerRow Row, PlayerStrength Strength)> Ordered(List<(PlayerRow Row, PlayerStrength Strength)> rows)
        {
            var q = rows.OrderBy(r => IsBlank(r.Row));
            q = Sort switch
            {
                PlayerSort.Name => Descending
                    ? q.ThenByDescending(r => r.Row.Name, System.StringComparer.Ordinal)
                    : q.ThenBy(r => r.Row.Name, System.StringComparer.Ordinal),
                _ => Descending ? q.ThenByDescending(Key) : q.ThenBy(Key),
            };
            return q.ThenByDescending(r => r.Row.GradeYear).ThenBy(r => r.Row.Name, System.StringComparer.Ordinal).ThenBy(r => r.Row.Index);
        }

        private bool IsBlank(PlayerRow r)
            => (Sort == PlayerSort.Number && r.UniformNumber == 0) || (Sort == PlayerSort.Injury && r.InjuryWeeks == 0);

        private double Key((PlayerRow Row, PlayerStrength Strength) r) => Sort switch
        {
            PlayerSort.Number => r.Row.UniformNumber,
            PlayerSort.Grade => r.Row.GradeYear,
            PlayerSort.Batting => r.Strength.Batting,
            PlayerSort.Mobility => r.Strength.Mobility,
            PlayerSort.Defense => r.Strength.Defense,
            PlayerSort.Pitching => r.Strength.Pitching,
            PlayerSort.Injury => r.Row.InjuryWeeks,
            _ => 0,
        };

        private static PlayerRow BuildRow(DevelopingPlayer p, int index, PlayerStrength s) => new PlayerRow
        {
            Index = index,
            Name = p.Name,
            UniformNumber = p.UniformNumber,
            GradeYear = p.Grade,
            Powers = new[]
            {
                new PlayerPower(s.Batting), new PlayerPower(s.Mobility), new PlayerPower(s.Defense), new PlayerPower(s.Pitching),
            },
            // 故障（設計書03 §3.5・UI原則⑥）: 一覧をスキャンするだけで離脱者が拾えるようにする。
            InjuryWeeks = p.Injury == InjurySeverity.None ? 0 : InjuryLabel.WeeksToFullRecovery(p),
        };
    }
}
