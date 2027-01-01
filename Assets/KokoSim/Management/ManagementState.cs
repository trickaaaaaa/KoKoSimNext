using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;   // ManagerService（監督メタ・施設・カタログの単一ソース）

namespace KokoSim.Unity.Management
{
    /// <summary>棚の1段（施設／道具／年契約）。</summary>
    public sealed class LedgerGroup
    {
        public string Label = "";
        /// <summary>年契約の段か（買い切りでなく毎年払い・解約できる）。</summary>
        public bool IsContract;
        public List<FacilityLedgerRow> Rows = new List<FacilityLedgerRow>();
    }

    /// <summary>効果1つ。いまの値と、次の段まで上げたときの値（どちらも、いまの段までの合計）。</summary>
    public sealed class LedgerEffect
    {
        public string Label = "";
        /// <summary>いまの値（「+30分」）。まだ効果が無ければ空。</summary>
        public string Now = "";
        /// <summary>次の段まで上げたときの値。次の段が無い・その段で変わらないなら空。</summary>
        public string Next = "";
    }

    /// <summary>棚のカード1枚（1系統）。</summary>
    public sealed class FacilityLedgerRow
    {
        public string Id = "";
        public string Name = "";
        public int Level;
        public int MaxLevel;
        /// <summary>
        /// 効果。買い切り（施設・道具）は段を重ねた合計、年契約はその段だけの値（累積しない）。
        /// </summary>
        public List<LedgerEffect> Effects = new List<LedgerEffect>();
        /// <summary>次の1段の費用[万円]。年契約は次の段の年額。null＝最大レベル（これ以上上げられない）。</summary>
        public double? NextCost;
        /// <summary>資金が足りるか（最大レベルなら false）。年契約は、部費＋年度末の収入の見込み−合宿費−契約中の年額の合計（この段を含む）が0以上なら true（今の部費だけとは比べない・#2482）。</summary>
        public bool Affordable;
        /// <summary>買い切りで、あと何万円足りないか（切り上げ。足りていれば0）。</summary>
        public double Short;
        /// <summary>買い切りの費用に対して貯まっている割合（0〜1）。</summary>
        public double Saved01;

        /// <summary>年契約の行か（毎年かかり、解約できる）。</summary>
        public bool IsContract;
        /// <summary>解約ボタンを出すか（年契約で1段以上契約中のときだけ）。</summary>
        public bool CanCancel;
        /// <summary>年度末の総括の後に解約される予約が入っているか。段と効果は年度末まで残る（issue #1298）。</summary>
        public bool CancelScheduled;

        /// <summary>
        /// この画面では変えられない年契約か（スカウト網＝夏の大会後の会話でだけ決める・issue #1064）。
        /// 段と年額を見せるだけで、<see cref="NextCost"/> は null・操作ボタンは出さない。
        /// </summary>
        public bool Locked;
        /// <summary>契約中の年額[万円]（年契約だけ。未契約は0）。</summary>
        public double CurrentCost;
    }

    /// <summary>経営画面に表示する一式（スナップショット）。</summary>
    public sealed class ManagementView
    {
        /// <summary>部費の残高[万円]（切り捨て＝見える額が費用以上なら買える・#3094）。</summary>
        public double Funds;
        /// <summary>年度末の総括で入る収入[万円]（学校予算＋信頼度連動＋学校の設備投資＋後援会寄付）。
        /// 甲子園・全国優勝の一時金は結果しだいなので見込みに入れない（issue #1082）。</summary>
        public double Income;
        public string IncomeNote = "";
        /// <summary>年度末の総括で出る固定支出[万円]（夏合宿・冬合宿・年契約）。</summary>
        public double Expense;
        public string ExpenseNote = "";
        /// <summary>年度末までの増減[万円]。残高・収入・支出と、画面に出す整数どうしでちょうど合う。</summary>
        public double Net;

        /// <summary>棚の段（上から、施設・道具・年契約）。</summary>
        public List<LedgerGroup> Groups = new List<LedgerGroup>();

        /// <summary>施設による練習の伸びの上乗せ[%]と、全部を最大まで上げたときの値。</summary>
        public int GrowthNow;
        public int GrowthMax;
        /// <summary>いまの1日の練習時間[分]（練習画面の「1日」と同じ単位・#3094）と、全部を最大まで上げたときの値。</summary>
        public int MinutesNow;
        public int MinutesMax;
    }

    /// <summary>
    /// 経営画面の状態（設計書06 §3.7・設計書04 §1.4 資金・設計書03 §4 施設）。
    /// 施設の購入判定・資金の減算はエンジン（<see cref="FacilityPurchase"/>）が持ち、ここは表示と入力の中継だけ
    /// （UI-BUILD-METHOD 大原則④）。年間の収入・固定支出は年度替わりに <see cref="CareerEngine.ApplyResults"/> が
    /// 自動処理するので、この画面では内訳を見せるだけで操作しない。
    /// UnityEngine 非依存（設計書06 §1）。
    /// </summary>
    public sealed class ManagementState
    {
        // 係数は全画面で同一の C#既定を共有する（data/coefficients.yaml と同値・不変条件#4）。
        private static readonly CareerCoefficients Career = new CareerCoefficients();
        private static readonly TrainingCoefficients Training = new TrainingCoefficients();

        public ManagementView BuildView()
        {
            var m = ManagerService.Manager;
            var catalog = ManagerService.Catalog;
            var set = ManagerService.Facilities;

            var contracts = ManagerService.ContractEffects;
            var budget = CareerEngine.AnnualBudgetIncome(m.Trust, Career);
            var donation = CareerEngine.AnnualDonationIncome(m.Fame, false, false, Career);
            var managerContract = ManagerService.ManagerContractFunds;   // フリー監督の3年契約の上乗せ（issue #3638）
            var income = budget + donation + managerContract;
            // 固定支出＝合宿（年2回）＋年契約の年額合計。スカウト費は年契約「スカウト網」に含まれる
            // （engine 側 CareerEngine.ApplyResults も同じ数え方＝二重には引かない）。
            // 見送った合宿の費用は引かない（issue #1482）。まだ決めていない合宿は行う見込み。
            // 合宿費は収入に比例し、会話で見せた額はその年度の額として決まっている（issue #2294）。
            var skips = GameSession.Current.CampSkips;
            var campCosts = GameSession.Current.CampCosts;
            var expense = CareerEngine.AnnualFixedExpense(contracts.AnnualCost, Career, budget + donation, skips, campCosts);

            var (coefAdd, minutesAdd) = catalog.Aggregate(set);
            var (coefMaxAdd, minutesMaxAdd) = catalog.Aggregate(MaxedSet(catalog));

            var v = new ManagementView
            {
                Funds = Math.Floor(m.Funds + 1e-9),
                Income = Math.Round(income),
                Expense = Math.Round(expense),
                Net = Math.Round(income) - Math.Round(expense),
                GrowthNow = GrowthPercent(coefAdd),
                GrowthMax = GrowthPercent(coefMaxAdd),
                MinutesNow = Training.DefaultBudgetMinutes + minutesAdd,
                MinutesMax = Training.DefaultBudgetMinutes + minutesMaxAdd,
            };
            // 内訳は、足すと上の合計にちょうどなるように、端数を最後の項目へ寄せる
            var school = Math.Round(Career.AnnualBudgetBase + Career.BudgetPerTrust * m.Trust);
            var investment = Math.Round(Career.SchoolInvestment);
            v.IncomeNote = "学校予算 " + school.ToString("0") + "万\n設備投資 " + investment.ToString("0")
                           + "万\n後援会 " + (v.Income - school - investment - managerContract).ToString("0") + "万"
                           + (managerContract > 0 ? "\n監督契約 " + managerContract.ToString("0") + "万" : "");
            v.ExpenseNote = "合宿 " + (v.Expense - contracts.AnnualCost).ToString("0")
                            + "万\n年契約 " + contracts.AnnualCost.ToString("0") + "万";

            // どれも部費から払う（財布は1つ・issue #1082）。
            v.Groups.Add(PurchaseGroup("施設", catalog, set, m.Funds, PurchaseKind.Facility));
            v.Groups.Add(PurchaseGroup("道具", catalog, set, m.Funds, PurchaseKind.Equipment, PurchaseKind.Gear));
            v.Groups.Add(new LedgerGroup
            {
                Label = "年契約",
                IsContract = true,
                Rows = ManagerService.ContractList.Contracts.Select(c => ContractRow(c, ManagerService.Contracts)).ToList(),
            });
            return v;
        }

        private static LedgerGroup PurchaseGroup(
            string label, FacilityCatalog catalog, FacilitySet set, double funds, params PurchaseKind[] kinds)
            => new LedgerGroup
            {
                Label = label,
                Rows = kinds.SelectMany(k => catalog.Facilities.Where(f => f.Kind == k))
                    .Select(f => PurchaseRow(f, set, funds)).ToList(),
            };

        private static FacilityLedgerRow PurchaseRow(FacilityDef def, FacilitySet set, double funds)
        {
            var lv = def.MaxLevel <= 0 ? 0 : Math.Clamp(set.LevelOf(def.Id), 0, def.MaxLevel);
            var row = new FacilityLedgerRow { Id = def.Id, Name = def.Name, Level = lv, MaxLevel = def.MaxLevel };
            var hasNext = lv < def.MaxLevel;
            row.Effects = Pair(PurchaseEffects(def, lv), hasNext ? PurchaseEffects(def, lv + 1) : null);
            if (!hasNext) return row;

            var cost = def.Tiers[lv + 1].Cost;
            row.NextCost = cost;
            row.Affordable = funds >= cost;
            // 見えている残高（切り捨て・#3094）と足して費用になるように、足りない額は切り上げる
            row.Short = row.Affordable ? 0 : cost - Math.Floor(funds + 1e-9);
            row.Saved01 = cost <= 0 ? 1 : Math.Clamp(funds / cost, 0, 1);
            return row;
        }

        /// <summary>
        /// 年契約（設計書04 §1.4a）。買い切りと違い、年額を毎年部費から払い、解約の操作はいつでもできる（効果は年度末まで残る）。
        /// 契約時の前払いは無いが、部費＋年度末の収入の見込み−合宿費−年額の合計（この段を含む）が0を下回る段は押せない（#2482）。
        /// </summary>
        private static FacilityLedgerRow ContractRow(ContractDef def, ContractSet set)
        {
            var lv = def.MaxLevel <= 0 ? 0 : Math.Clamp(set.LevelOf(def.Id), 0, def.MaxLevel);
            var locked = def.Id == ScoutPitch.ContractId;   // 変えられるのは夏の大会後のスカウトとの会話だけ（issue #1064）
            var hasNext = !locked && lv < def.MaxLevel;
            var row = new FacilityLedgerRow
            {
                Id = def.Id,
                Name = def.Name,
                Level = lv,
                MaxLevel = def.MaxLevel,
                IsContract = true,
                Locked = locked,
                CurrentCost = def.Tiers[lv].AnnualCost,
                CanCancel = !locked && lv > 0,
                CancelScheduled = lv > 0 && set.ScheduledLevelOf(def.Id) == 0,
                Effects = Pair(ContractEffects(def.Tiers[lv]), hasNext ? ContractEffects(def.Tiers[lv + 1]) : null),
            };
            if (!hasNext) return row;
            row.NextCost = def.Tiers[lv + 1].AnnualCost;
            row.Affordable = ManagerService.CanAffordContractLevel(def.Id, lv + 1);
            return row;
        }

        /// <summary>購入・年契約の前に出す確認の問い（issue #1534）。買い切りは「○○を○万で買いますか？」、
        /// 年契約は「○○を年○万で契約しますか？」。次の段が無い行は空文字。</summary>
        public static string ConfirmQuestion(FacilityLedgerRow r)
        {
            if (r == null || !r.NextCost.HasValue) return "";
            var cost = r.NextCost.Value.ToString("0");
            return r.IsContract
                ? r.Name + "を年" + cost + "万で契約しますか？"
                : r.Name + "を" + cost + "万で買いますか？";
        }

        // ── 操作（判定はエンジン。通らなければ何も変えない） ──

        /// <summary>施設・道具を1段買う（エンジンが資金・上限を判定する）。</summary>
        public FacilityPurchaseResult Buy(string facilityId)
        {
            var result = FacilityPurchase.TryUpgrade(
                ManagerService.Manager, ManagerService.Facilities, ManagerService.Catalog, facilityId);
            if (result == FacilityPurchaseResult.Ok) SaveGameIO.MarkProgress();   // 日も週も進まない進行（issue #2934）
            return result;
        }

        /// <summary>年契約の段を1つ上げる（契約する）。前払いは無いが、払えない段・最上段・スカウト網は変えない。</summary>
        public void Sign(string contractId)
        {
            var def = ManagerService.ContractList.Find(contractId);
            if (def == null || contractId == ScoutPitch.ContractId) return;
            var set = ManagerService.Contracts;
            var lv = Math.Clamp(set.LevelOf(contractId), 0, def.MaxLevel);
            if (lv >= def.MaxLevel || !ManagerService.CanAffordContractLevel(contractId, lv + 1)) return;
            set.SetLevel(contractId, lv + 1);
            SaveGameIO.MarkProgress();   // 日も週も進まない進行（issue #2934）
        }

        /// <summary>
        /// 年契約を解約する。操作はいつでもできるが、段が下がるのは年度末の総括（年額の引き落とし）の後。
        /// それまで効果は残り、年額は引かれる（issue #1298）。
        /// </summary>
        public void Cancel(string contractId)
        {
            var def = ManagerService.ContractList.Find(contractId);
            if (def == null || contractId == ScoutPitch.ContractId) return;
            ManagerService.Contracts.ScheduleCancel(contractId);
            SaveGameIO.MarkProgress();   // 日も週も進まない進行（issue #2934）
        }

        /// <summary>解約の予約を取り消す（契約を続ける）。</summary>
        public void CancelCancel(string contractId)
        {
            if (ManagerService.ContractList.Find(contractId) == null) return;
            ManagerService.Contracts.ClearSchedule(contractId);
            SaveGameIO.MarkProgress();   // 日も週も進まない進行（issue #2934）
        }

        // ── 効果の言葉 ──

        /// <summary>いまの効果と次の段の効果を、名前で突き合わせる（並びは、いまの効果→次の段で増える効果）。</summary>
        private static List<LedgerEffect> Pair(
            List<(string Label, string Value)> now, List<(string Label, string Value)> next)
        {
            var list = now.Select(e => new LedgerEffect { Label = e.Label, Now = e.Value }).ToList();
            if (next == null) return list;
            foreach (var (label, value) in next)
            {
                var known = list.FirstOrDefault(e => e.Label == label);
                if (known == null) list.Add(new LedgerEffect { Label = label, Next = value });
                else if (known.Now != value) known.Next = value;
            }
            return list;
        }

        /// <summary>Lv1..level を重ねた合計の効果＝<see cref="FacilityCatalog.AggregateEffects"/> と同じ数え方。</summary>
        internal static List<(string Label, string Value)> PurchaseEffects(FacilityDef def, int level)
        {
            double coef = 0, accuracy = 0;
            double injury = 1, recovery = 1, insight = 1, batting = 1, defense = 1, running = 1, pitching = 1;
            var minutes = 0;
            for (var i = 1; i <= level; i++)
            {
                var t = def.Tiers[i];
                coef += t.CoefAdd;
                minutes += t.BudgetAdd;
                injury *= t.InjuryProbFactor;
                recovery *= t.InjuryRecoveryFactor;
                insight *= t.InsightProbFactor;
                accuracy += t.InsightAccuracyAdd;
                batting *= t.BattingFactor;
                defense *= t.DefenseFactor;
                running *= t.BaseRunningFactor;
                pitching *= t.PitchingFactor;
            }
            var list = new List<(string Label, string Value)>();
            if (coef > 0) list.Add(("練習の伸び", "+" + GrowthPercent(coef) + "%"));
            if (minutes > 0) list.Add(("1日の練習", "+" + minutes + "分"));
            Factor("怪我", injury);
            Factor("治るまで", recovery);
            Factor("気づき", insight);
            if (accuracy > 0) list.Add(("読み違いが減る", ""));
            Factor("打撃の練習", batting);
            Factor("守備の練習", defense);
            Factor("走塁の練習", running);
            Factor("投手の練習", pitching);
            return list;

            void Factor(string label, double f)
            {
                if (Math.Abs(f - 1.0) > 1e-9) list.Add((label, Percent(f)));
            }
        }

        /// <summary>年契約1段の効果（累積しない）。</summary>
        internal static List<(string Label, string Value)> ContractEffects(ContractTier t)
        {
            var list = new List<(string Label, string Value)>();
            if (t.ScoutSlots > 0) list.Add(("口説ける枠", t.ScoutSlots + "人"));
            if (t.ScoutTalentAdd > 0) list.Add(("新入生の質", "+" + t.ScoutTalentAdd.ToString("0")));
            if (t.OutOfPrefectureOpponents) list.Add(("県外と練習試合", ""));
            if (t.CoachingBattingAdd > 0) list.Add(("打撃の指導力", "+" + t.CoachingBattingAdd.ToString("0")));
            if (t.CoachingPitchingAdd > 0) list.Add(("投手の指導力", "+" + t.CoachingPitchingAdd.ToString("0")));
            if (t.CoachingDefenseAdd > 0) list.Add(("守備走塁の指導力", "+" + t.CoachingDefenseAdd.ToString("0")));
            return list;
        }

        /// <summary>年契約1段の効果の1行表記（年度末の更新の画面）。効果ゼロは「—」。</summary>
        public static string ContractEffectText(ContractTier t)
        {
            var parts = ContractEffects(t).Select(e => e.Value == "" ? e.Label : e.Label + " " + e.Value).ToList();
            return parts.Count == 0 ? "—" : string.Join(" ／ ", parts);
        }

        /// <summary>練習効率の係数（基準1.0）への加算を、基準に対する百分率にする（0.05→5）。</summary>
        private static int GrowthPercent(double coefAdd) => (int)Math.Round(coefAdd / Training.FacilityCoef * 100.0);

        /// <summary>倍率を増減の百分率にする（0.85→「-15%」／1.12→「+12%」）。</summary>
        private static string Percent(double factor)
        {
            var delta = (factor - 1.0) * 100.0;
            return (delta >= 0 ? "+" : "") + delta.ToString("0") + "%";
        }

        /// <summary>全系統を最大レベルにした仮の保有状態（「あとどこまで伸ばせるか」の上限表示用）。</summary>
        private static FacilitySet MaxedSet(FacilityCatalog catalog)
        {
            var set = new FacilitySet();
            foreach (var f in catalog.Facilities) set.SetLevel(f.Id, f.MaxLevel);
            return set;
        }
    }
}
