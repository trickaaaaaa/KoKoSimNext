using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>フリー監督の3年契約（issue #3638）が、実ゲームの年度の流れで進むか: 夏の記録 → 年度末の部費と判定 → 選ぶ画面 → 次の契約。</summary>
    public class ManagerContractFlowTests
    {
        private static CareerCoefficients C => ManagerService.Coefficients;
        private static Manager M => ManagerService.Manager;

        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            EventService.Clear();
        }

        [TearDown]
        public void CleanUp()
        {
            ManagerTransferService.Clear();
            YearSummaryService.Clear();
            EventService.Clear();
        }

        private static IReadOnlyList<BracketMatch> Summer(bool wins)
        {
            var me = NationService.ManagerSchoolId;
            return wins
                ? new[] { new BracketMatch("2回戦", 6, "", "", me, 1, 3, 1, true), new BracketMatch("3回戦", 5, "", "", 2, me, 3, 1, true) }
                : new[] { new BracketMatch("1回戦", 7, "", "", 1, me, 3, 1, true) };
        }

        private static void Sign(int yearsDone = 0, int hitMask = 0, double funds = 500)
        {
            M.Status = ManagerStatus.Free;
            M.Contract = new ManagerContract { Target = ContractTarget.OneWin, AnnualFunds = funds, YearsDone = yearsDone, HitMask = hitMask };
        }

        /// <summary>3年ぶん通す: 途中の年は何も開かず、3年目の3月に、2回達成していれば続けられ、足りなければ残れない。</summary>
        [TestCase(true, false, true, TransferEventKind.FreeAgentOffer)]
        [TestCase(false, true, false, TransferEventKind.ContractEnded)]
        public void ThreeYears_ThenTheDecision(bool first, bool second, bool third, TransferEventKind expected)
        {
            Sign();
            M.Fame = 60;
            var hits = new[] { first, second, third };
            for (var y = 0; y < 3; y++)
            {
                Assert.That(ManagerTransferService.Pending, Is.False, (y + 1) + "年目に入る前に選ぶ画面が開いた");
                ManagerService.CountContractSummer(Summer(hits[y]));
                ManagerService.CountContractSummer(Summer(!hits[y]));   // 同じ夏を2回数えない
                Assert.That(M.Contract.YearsDone, Is.EqualTo(y + 1), "夏が終わったその場で記録される（上の帯に出る）");
                Assert.That(M.Contract.Hit(y), Is.EqualTo(hits[y]));
                ManagerService.ApplyYearlyGrowth(y + 1);
                // 途中の年は、校長との会話だけが出る。3年目は選ぶ画面の前の会話に任せる
                var talk = TransferTalk.ContractYearEventIdOf(M.Contract, C);
                Assert.That(talk == null, Is.EqualTo(y == 2));
                Assert.That(EventService.HasPending, Is.EqualTo(y < 2));
                if (y < 2) Assert.That(EventService.Peek().Id, Is.EqualTo(talk));
                EventService.Clear();
            }
            Assert.That(ManagerTransferService.RaiseTalk(), Is.True);
            Assert.That(EventService.Peek().Id, Is.EqualTo(expected == TransferEventKind.FreeAgentOffer ? TransferTalk.Offer : TransferTalk.ContractEnded));
            var s = new SaveState();
            ManagerTransferService.Capture(s);
            Assert.That(ManagerTransferService.Pending, Is.True);
            Assert.That((TransferEventKind)s.ManagerTransferKind, Is.EqualTo(expected));
            var view = ManagerTransferService.BuildView();
            Assert.That(view.Offers, Is.Not.Empty);
            Assert.That(view.Offers.All(o => o.SummerTarget != null), Is.True);

            var school = NationService.ManagerSchoolDisplayName;
            var fame = M.Fame;
            if (expected == TransferEventKind.FreeAgentOffer)
            {
                var shown = (view.Current.SummerTarget, view.Current.AnnualFunds);
                Assert.That(ManagerTransferService.Confirm(null), Is.True);
                Assert.That(NationService.ManagerSchoolDisplayName, Is.EqualTo(school));
                Assert.That(M.Contract.AnnualFunds, Is.GreaterThan(500));
                Assert.That(ManagerContractText.Target(M.Contract.Target), Is.EqualTo(shown.SummerTarget));
                Assert.That(M.Fame, Is.EqualTo(fame));
            }
            else
            {
                Assert.That(view.CanStay, Is.False);
                Assert.That(ManagerTransferService.Confirm(null), Is.False, "契約が切れたら今の学校には残れない");
                Assert.That(ManagerTransferService.Confirm(view.Offers[0].SchoolId), Is.True);
                Assert.That(M.Fame, Is.EqualTo(fame - C.ContractEndedFameLoss).Within(1e-9));
                Assert.That(NationService.ManagerSchoolDisplayName, Is.Not.EqualTo(school));
            }
            Assert.That(M.Status, Is.EqualTo(ManagerStatus.Free));
            Assert.That(M.Contract.YearsDone, Is.EqualTo(0));
            Assert.That(ManagerTransferService.Pending, Is.False);
        }

        /// <summary>2年続けて未達成でも、3年目に優勝して甲子園に出れば続く。会話も甲子園の方が出る。</summary>
        [Test]
        public void KoshienInTheLastYear_SavesTheContract()
        {
            Sign(yearsDone: 2, hitMask: 0);
            M.Contract = M.Contract with { Target = ContractTarget.Best16 };
            var me = NationService.ManagerSchoolId;
            ManagerService.CountContractSummer(new[] { new BracketMatch("準決勝", 2, "", "", me, 1, 3, 1, true), new BracketMatch("決勝", 1, "", "", me, 2, 3, 1, true) });
            ManagerService.ApplyYearlyGrowth(1);
            Assert.That(ManagerTransferService.BuildView().CanStay, Is.True);
            Assert.That(ManagerTransferService.RaiseTalk(), Is.True);
            Assert.That(EventService.Peek().Id, Is.EqualTo(TransferTalk.OfferByKoshien));
        }

        /// <summary>選ぶ画面に出した夏の目標と毎年の部費が、そのまま契約になる。</summary>
        [Test]
        public void TheContractSigned_IsTheOneShown()
        {
            Sign(yearsDone: 3, hitMask: 0b011);
            M.Fame = 70;
            ManagerService.ApplyYearlyGrowth(1);
            var view = ManagerTransferService.BuildView();
            var pick = view.Offers.OrderByDescending(o => o.Overall).First();
            var trustAfter = C.TrustReset;
            Assert.That(ManagerTransferService.Confirm(pick.SchoolId), Is.True);
            Assert.That(ManagerContractText.Target(M.Contract.Target), Is.EqualTo(pick.SummerTarget));
            Assert.That((int)System.Math.Round(CareerEngine.RegularIncome(trustAfter, M.Fame, C)) + (int)M.Contract.AnnualFunds, Is.EqualTo(pick.AnnualFunds));
        }

        /// <summary>契約制より前のセーブのフリー監督（契約なし）: 次の3月に今の学校で最初の3年を結ぶ。選ぶ画面は開かず、名声も部費も変わらない。</summary>
        [Test]
        public void AFreeManagerWithoutAContract_SignsWithTheCurrentSchoolInMarch()
        {
            M.Status = ManagerStatus.Free;
            M.Contract = null;
            ManagerService.CountContractSummer(Summer(true));
            Assert.That(M.Contract, Is.Null);

            ManagerService.ApplyYearlyGrowth(1);

            Assert.That(ManagerTransferService.Pending, Is.False);
            Assert.That(M.Contract, Is.Not.Null);
            Assert.That(M.Contract.YearsDone, Is.EqualTo(0));
            Assert.That(M.Contract.AnnualFunds, Is.InRange(C.ContractFundsMin, C.ContractFundsMax));
            Assert.That(EventService.Peek().Id, Is.EqualTo(TransferTalk.Start), "いきなり契約が始まるので、校長が説明する");
        }

        /// <summary>教員には契約が無い: 夏を戦っても、年度末を越えても、契約も上乗せも生まれない。</summary>
        [Test]
        public void ATeacher_NeverHasAContract()
        {
            Assume.That(M.Status, Is.EqualTo(ManagerStatus.Teacher));
            ManagerService.CountContractSummer(Summer(true));
            ManagerService.ApplyYearlyGrowth(1);
            Assert.That(M.Contract, Is.Null);
            Assert.That(ManagerService.ManagerContractFunds, Is.EqualTo(0));
            Assert.That(YearSummaryService.View == null || YearSummaryService.View.Money.All(r => r.Name != "監督契約"), Is.True);
        }

        /// <summary>経営の画面の「入る」は、契約の上乗せのぶんだけ増え、内訳に出る。合宿の費用は変わらない。</summary>
        [Test]
        public void Management_ShowsTheContractMoney()
        {
            var before = new KokoSim.Unity.Management.ManagementState().BuildView();
            Assert.That(before.IncomeNote, Does.Not.Contain("監督契約"));
            Sign(funds: 640);
            var after = new KokoSim.Unity.Management.ManagementState().BuildView();
            Assert.That(after.Income - before.Income, Is.EqualTo(640));
            Assert.That(after.Expense, Is.EqualTo(before.Expense));
            Assert.That(after.IncomeNote, Does.Contain("監督契約 640万"));
        }
    }
}
