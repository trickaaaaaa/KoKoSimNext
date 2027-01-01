using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Season;
using KokoSim.Unity.Management;

namespace KokoSim.Unity.Shell
{
    /// <summary>更新の画面での、その契約の扱い。</summary>
    public enum RenewalCardState
    {
        /// <summary>契約中＝続けるか、やめるかを選ぶ。</summary>
        Choose,
        /// <summary>契約していない（新しく契約するのは経営タブ。年度末に始めると、残り1か月分のために1年分を払うことになる）。</summary>
        Unsigned,
        /// <summary>スカウト網。変えられるのは夏の大会後だけ（issue #1064）。</summary>
        Locked,
    }

    /// <summary>選べる段1つ（0＝やめる）。</summary>
    public sealed class ContractRenewalOption
    {
        public int Level;
        public string Label;
        /// <summary>年額[万円]。</summary>
        public double Cost;
        public bool Selected;
    }

    /// <summary>更新の画面のカード1枚（契約1系統）。</summary>
    public sealed class ContractRenewalCard
    {
        public string Id;
        public string Name;
        public RenewalCardState State;
        /// <summary>いまの段（絵の選び分けに使う）。</summary>
        public int Level;
        /// <summary>見出しの右の言葉（「続ける」「やめる」「契約なし」「夏の大会後に決める」）。</summary>
        public string Status;
        /// <summary>効果の1行。契約していないものは、最初の段の効果。</summary>
        public string Effect;
        /// <summary>来年度の年額[万円]。</summary>
        public double NextYearCost;
        public List<ContractRenewalOption> Options = new List<ContractRenewalOption>();
    }

    /// <summary>更新の画面の描画材料。</summary>
    public sealed class ContractRenewalView
    {
        public List<ContractRenewalCard> Cards = new List<ContractRenewalCard>();
        /// <summary>来年度の年額の合計[万円]。選ぶたびに動く。</summary>
        public double NextYearTotal;
        /// <summary>来年度の収支の予測[万円]（いまの信頼度と名声のまま、選んだ契約で1年過ごしたとき）。選ぶたびに動く。</summary>
        public double NextYearNet;
        /// <summary>今年度の総括のあとの部費の見込み[万円]。やめても今年の年額は引かれるので、選んでも動かない（issue #1298）。</summary>
        public double YearEndFunds;
    }

    /// <summary>
    /// 年契約の更新（issue #1034）。総括（第46週）の前週に会話（events.yaml の contract_renewal）を出し、
    /// 読み終えたら全部の年契約を1画面に並べ、契約中のものを続けるかどうか選ばせて確定する。
    /// 判定は engine の <see cref="ContractRenewal"/>、選択の下書きは <see cref="ContractRenewalDraft"/> に1箇所。
    /// 確定するまで契約は変わらず、何も触らず確定すれば従来の自動更新と同じ。
    /// </summary>
    public static class ContractRenewalService
    {
        private static readonly SeasonCalendar Calendar = new SeasonCalendar();
        private static readonly CareerCoefficients Career = new CareerCoefficients();

        private static ContractRenewalDraft _draft;

        /// <summary>更新の待ち（会話を出してから確定するまで立つ）。ホームが会話の消化後に見て、画面を開く。</summary>
        public static bool Pending { get; private set; }

        /// <summary>週に入った直後に呼ぶ。更新の週で契約中の年契約があれば、会話を積んで待ちを立てる。</summary>
        public static void RaiseForWeek()
        {
            if (!ContractRenewal.ShouldRaise(Calendar, GameClock.Week, ManagerService.ContractList, ManagerService.Contracts))
                return;
            // 表に無いイベントで待ちだけ立てると回送が居座るので、先に存在を確かめる（会話が無くても更新の画面は出す）。
            if (EventService.Scheduler.Find(ContractRenewal.EventId) != null)
                EventService.PushMilestone(ContractRenewal.EventId);
            Begin();
        }

        /// <summary>撮影・デバッグ用: 判定を通さずに待ちを立てる（契約中の系統が無ければ false）。</summary>
        public static bool Begin()
        {
            var draft = new ContractRenewalDraft(ManagerService.ContractList, ManagerService.Contracts);
            if (draft.Defs.Count == 0) return false;
            _draft = draft;
            Pending = true;
            return true;
        }

        /// <summary>契約中の系統の段を選ぶ（0＝やめる）。</summary>
        public static void Select(string id, int level) => _draft?.SetLevel(id, level);

        /// <summary>選んだ段を契約へ書き戻して待ちを下ろす。上げた段はすぐ効き、やめる・下げるは年度末の予約。第46週の総括はいまの段の年額を引く。</summary>
        public static void Confirm()
        {
            if (_draft != null) _draft.ApplyTo(ManagerService.Contracts);
            SaveGameIO.MarkProgress();   // 日も週も進まない進行（issue #2934）
            Clear();
        }

        /// <summary>待ちを捨てる（新規ゲーム・ロード・週を巻き戻したとき）。契約は触らない。</summary>
        public static void Clear()
        {
            _draft = null;
            Pending = false;
        }

        public static ContractRenewalView BuildView()
        {
            var v = new ContractRenewalView();
            if (_draft == null) return v;

            var set = ManagerService.Contracts;
            foreach (var def in ManagerService.ContractList.Contracts)
                if (def.MaxLevel > 0) v.Cards.Add(CardOf(def, set));
            // 選べるもの → 契約していないもの → スカウト網
            v.Cards = v.Cards.OrderBy(c => (int)c.State).ToList();
            v.NextYearTotal = v.Cards.Sum(c => c.NextYearCost);

            var m = ManagerService.Manager;
            v.NextYearNet = CareerEngine.AnnualFundsNet(m.Trust, m.Fame, v.NextYearTotal, Career, managerContractFunds: ManagerService.ManagerContractFunds);
            v.YearEndFunds = CareerEngine.ProjectedFunds(m.Funds, m.Trust, m.Fame, _draft.AnnualCost(set), Career,
                GameSession.Current.CampSkips, GameSession.Current.CampCosts, ManagerService.ManagerContractFunds);
            return v;
        }

        private static ContractRenewalCard CardOf(ContractDef def, ContractSet set)
        {
            var now = System.Math.Clamp(set.LevelOf(def.Id), 0, def.MaxLevel);
            var card = new ContractRenewalCard
            {
                Id = def.Id,
                Name = def.Name,
                Level = now,
                Effect = ManagementState.ContractEffectText(def.Tiers[System.Math.Max(1, now)]),
            };
            if (def.Id == ScoutPitch.ContractId)
            {
                card.State = RenewalCardState.Locked;
                card.Status = "夏の大会後に決める";
                card.NextYearCost = def.Tiers[now].AnnualCost;
                return card;
            }
            if (!_draft.Defs.Contains(def))
            {
                card.State = RenewalCardState.Unsigned;
                card.Status = "契約なし";
                return card;
            }

            var picked = _draft.LevelOf(def.Id);
            card.State = RenewalCardState.Choose;
            card.Status = LabelOf(picked, now);
            card.NextYearCost = def.Tiers[picked].AnnualCost;
            for (var lv = def.MaxLevel; lv >= 0; lv--)
                card.Options.Add(new ContractRenewalOption
                {
                    Level = lv, Label = LabelOf(lv, now), Cost = def.Tiers[lv].AnnualCost, Selected = lv == picked,
                });
            return card;
        }

        private static string LabelOf(int level, int now)
            => level == 0 ? "やめる" : level == now ? "続ける" : level > now ? "上げる" : "下げる";
    }
}
