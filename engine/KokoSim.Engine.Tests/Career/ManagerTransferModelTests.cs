using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using NationState = KokoSim.Engine.Nation.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Career;

/// <summary>
/// 監督の転任判定（設計書04 §1.3、issue「監督の転任システムが実ゲームに完全未配線」）。
/// フリー化資格・残留ロジスティック・強制転任の各分岐と、実在校からの候補選定を担保する。
/// </summary>
public sealed class ManagerTransferModelTests
{
    private static readonly SchoolNameVocab Vocab = new();
    private static readonly NationCoefficients NationCoeff = new();
    private static readonly CareerCoefficients C = new();

    /// <summary>3年を終えたフリー監督（達成した年の数を渡す・issue #3638）。</summary>
    private static Manager FreeAtContractEnd(int hits, double fame = 10) => new()
    {
        Status = ManagerStatus.Free, Fame = fame,
        Contract = new ManagerContract { YearsDone = ManagerContract.Years, HitMask = (1 << hits) - 1, AnnualFunds = 500 },
    };

    private static NationState BuildNation(ulong seed = 2026)
        => NationGenerator.Generate(Vocab, NationCoeff, new Xoshiro256Random(seed));

    [Fact]
    public void Evaluate_Teacher_BecomesFreeAgent_WhenKoshienThresholdReached()
    {
        var m = new Manager { Status = ManagerStatus.Teacher, KoshienAppearances = 1, Fame = 10 };
        var nation = BuildNation();

        var result = ManagerTransferModel.Evaluate(m, currentPrefectureId: 13, nation, new Xoshiro256Random(1), C);

        Assert.Equal(TransferEventKind.TeacherInvited, result.Kind);
        Assert.True(result.CanStay);
        Assert.Equal(C.FreeAgentOfferCount, result.Candidates.Count);
    }

    /// <summary>甲子園に出ていない教員は、名声が線に届かないうちはフリーにならない（issue #3629）。線の手前なら教員のまま。</summary>
    [Fact]
    public void Evaluate_Teacher_StaysTeacher_JustBelowTheFameLine()
    {
        var m = new Manager { Status = ManagerStatus.Teacher, KoshienAppearances = 0, Fame = C.FreeFameThreshold - 0.1, YearsAtSchool = 1 };
        Assert.Equal(TransferEventKind.None, ManagerTransferModel.Evaluate(m, 0, BuildNation(), new Xoshiro256Random(1), C).Kind);
        Assert.Equal(ManagerStatus.Teacher, m.Status);
    }

    /// <summary>甲子園に1回出ていれば、名声が0でもフリーになる（名声の線を上げても変わらない・issue #3629）。</summary>
    [Fact]
    public void Evaluate_Teacher_WithOneKoshien_BecomesFree_EvenWithoutFame()
    {
        var m = new Manager { Status = ManagerStatus.Teacher, KoshienAppearances = 1, Fame = 0 };
        Assert.Equal(TransferEventKind.TeacherInvited, ManagerTransferModel.Evaluate(m, 0, BuildNation(), new Xoshiro256Random(1), C).Kind);
    }

    /// <summary>もうフリーの監督は、名声が線より低くてもフリーのまま＝教員の転任（拒否できない異動）には戻らない（issue #3629）。</summary>
    [Fact]
    public void Evaluate_FreeManager_BelowTheFameLine_IsNeverSentBackToTeaching()
    {
        var nation = BuildNation();
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var m = new Manager { Status = ManagerStatus.Free, KoshienAppearances = 0, Fame = 0, Trust = 0, YearsAtSchool = 20 };
            var r = ManagerTransferModel.Evaluate(m, 0, nation, new Xoshiro256Random(seed), C);
            Assert.True(r.CanStay);
            Assert.NotEqual(TransferEventKind.ForcedTransfer, r.Kind);
            Assert.Equal(ManagerStatus.Free, m.Status);
        }
    }

    [Fact]
    public void Evaluate_Teacher_BecomesFreeAgent_WhenFameThresholdReached()
    {
        var m = new Manager { Status = ManagerStatus.Teacher, KoshienAppearances = 0, Fame = C.FreeFameThreshold };
        var nation = BuildNation();

        var result = ManagerTransferModel.Evaluate(m, currentPrefectureId: 13, nation, new Xoshiro256Random(1), C);

        Assert.Equal(TransferEventKind.TeacherInvited, result.Kind);
    }

    [Fact]
    public void Evaluate_Teacher_BelowThreshold_HighTrust_RetainsWithoutTransfer()
    {
        // 信頼度が十分高いロジスティック中点+3σ相当なら、残留確率は上限(0.95)近傍に張り付く。
        // 最低在任年数は満たしている前提（下限そのものの検証は別テスト）。
        var m = new Manager
        {
            Status = ManagerStatus.Teacher,
            Trust = C.RetainTrustThreshold + 3 * C.RetainTrustSpread,
            YearsAtSchool = C.MinTenureYears,
        };
        var nation = BuildNation();

        // 上限0.95を下回る一様乱数(0.1)なら必ず残留する。
        var rng = new FixedDoubleRandomSource(0.1);
        var result = ManagerTransferModel.Evaluate(m, currentPrefectureId: 13, nation, rng, C);

        Assert.Equal(TransferResult.Stayed, result);
    }

    [Fact]
    public void Evaluate_Teacher_BelowThreshold_LowTrust_ForcedTransfer_HasExactlyOneCandidate_NoStayOption()
    {
        // 信頼度が中点より十分低ければ残留確率はほぼ0。0.99は必ず残留確率を上回る。
        // 最低在任年数は満たしている前提。
        var m = new Manager
        {
            Status = ManagerStatus.Teacher,
            Trust = C.RetainTrustThreshold - 3 * C.RetainTrustSpread,
            YearsAtSchool = C.MinTenureYears,
        };
        var nation = BuildNation();

        var rng = new FixedDoubleRandomSource(0.99);
        var result = ManagerTransferModel.Evaluate(m, currentPrefectureId: 13, nation, rng, C);

        Assert.Equal(TransferEventKind.ForcedTransfer, result.Kind);
        Assert.False(result.CanStay);
        Assert.Single(result.Candidates);
    }

    [Fact]
    public void Evaluate_ForcedTransfer_AlwaysStaysWithinCurrentPrefecture()
    {
        // 教員は都道府県教育委員会の異動＝強制転任は県境を越えない。最低在任年数は満たしている前提。
        var m = new Manager { Status = ManagerStatus.Teacher, Trust = 0, YearsAtSchool = C.MinTenureYears };
        var nation = BuildNation();

        var sawForcedTransfer = false;
        for (var seed = 0UL; seed < 20; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var result = ManagerTransferModel.Evaluate(m, currentPrefectureId: 13, nation, rng, C);
            if (result.Kind != TransferEventKind.ForcedTransfer) continue;
            sawForcedTransfer = true;
            Assert.All(result.Candidates, cand => Assert.Equal(13, cand.PrefectureId));
        }
        Assert.True(sawForcedTransfer, "20シードのどれかは強制転任に当たる想定（テストの前提確認）");
    }

    [Fact]
    public void Evaluate_BelowMinTenure_NeverForcedTransfer_EvenWithZeroTrust()
    {
        // 赴任したて（在任0年）は信頼度が最低でも強制転任の抽選そのものに入らない＝必ず残留。
        // 「最低在任年数のあいだは追い出されない」という下限（ユーザー指摘で追加・#3238で5年）。
        var m = new Manager { Status = ManagerStatus.Teacher, Trust = 0, YearsAtSchool = 0 };
        var nation = BuildNation();

        for (var seed = 0UL; seed < 20; seed++)
        {
            var result = ManagerTransferModel.Evaluate(m, currentPrefectureId: 13, nation, new Xoshiro256Random(seed), C);
            Assert.Equal(TransferResult.Stayed, result);
        }

        // 在任年数が下限ちょうど手前(MinTenureYears-1)でもまだ対象外。
        var almost = new Manager { Status = ManagerStatus.Teacher, Trust = 0, YearsAtSchool = C.MinTenureYears - 1 };
        var stillStayed = ManagerTransferModel.Evaluate(almost, 13, nation, new FixedDoubleRandomSource(0.99), C);
        Assert.Equal(TransferResult.Stayed, stillStayed);
    }

    [Fact]
    public void Evaluate_NoDrawThroughFourthYear_DrawFromFifthYearEnd_WithZeroTrust()
    {
        // 赴任4年目の年度末（総括後の在任4）までは信頼度0でも抽選なし。5年目の年度末（在任5）から抽選あり。
        var nation = BuildNation();
        for (var years = 0; years <= 4; years++)
        {
            var m = new Manager { Status = ManagerStatus.Teacher, Trust = 0, YearsAtSchool = years };
            Assert.Equal(TransferResult.Stayed,
                ManagerTransferModel.Evaluate(m, 13, nation, new FixedDoubleRandomSource(0.99), C));
        }
        var fifth = new Manager { Status = ManagerStatus.Teacher, Trust = 0, YearsAtSchool = 5 };
        Assert.Equal(TransferEventKind.ForcedTransfer,
            ManagerTransferModel.Evaluate(fifth, 13, nation, new FixedDoubleRandomSource(0.99), C).Kind);
    }

    [Fact]
    public void Evaluate_RetainChanceAtTrust90_IsAbout91Percent()
    {
        // 上限0.95 ÷ (1+exp(-(90-60)/10)) ≒ 0.905。乱数0.89は残留、0.92は転任（境界の両側）。
        var nation = BuildNation();
        var expected = C.RetainProbability / (1.0 + System.Math.Exp(-(90 - C.RetainTrustThreshold) / C.RetainTrustSpread));
        Assert.InRange(expected, 0.90, 0.92);
        var m = () => new Manager { Status = ManagerStatus.Teacher, Trust = 90, YearsAtSchool = C.MinTenureYears };
        Assert.Equal(TransferResult.Stayed,
            ManagerTransferModel.Evaluate(m(), 13, nation, new FixedDoubleRandomSource(expected - 0.01), C));
        Assert.Equal(TransferEventKind.ForcedTransfer,
            ManagerTransferModel.Evaluate(m(), 13, nation, new FixedDoubleRandomSource(expected + 0.01), C).Kind);
    }

    [Fact]
    public void Evaluate_FreeAgentOffers_NeverPickCurrentPrefecture()
    {
        // フリー監督（本拠地選択・以降のオファー）は教員身分を離れた全国区＝県境の制約を受けない。
        var becameFree = new Manager { Status = ManagerStatus.Teacher, KoshienAppearances = 1 };
        var nation = BuildNation();
        var becameFreeResult = ManagerTransferModel.Evaluate(
            becameFree, currentPrefectureId: 13, nation, new Xoshiro256Random(1), C);
        Assert.Equal(TransferEventKind.TeacherInvited, becameFreeResult.Kind);
        Assert.All(becameFreeResult.Candidates, cand => Assert.NotEqual(13, cand.PrefectureId));

        var alreadyFree = FreeAtContractEnd(C.ContractHitsNeeded);
        var offerResult = ManagerTransferModel.Evaluate(
            alreadyFree, 13, nation, new FixedDoubleRandomSource(0.0), C);
        Assert.Equal(TransferEventKind.FreeAgentOffer, offerResult.Kind);
        Assert.All(offerResult.Candidates, cand => Assert.NotEqual(13, cand.PrefectureId));
    }

    /// <summary>フリー監督が動けるのは3年契約の切れ目だけ。途中の年は、どんな乱数でも誘いが来ない（issue #3638）。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Evaluate_FreeAgent_InTheMiddleOfTheContract_NothingHappens(int yearsDone)
    {
        var nation = BuildNation();
        foreach (var hitMask in new[] { 0, (1 << yearsDone) - 1 })
            for (ulong seed = 0; seed < 30; seed++)
            {
                var m = new Manager { Status = ManagerStatus.Free, Fame = 90, Contract = new ManagerContract { YearsDone = yearsDone, HitMask = hitMask } };
                Assert.Equal(TransferResult.Stayed, ManagerTransferModel.Evaluate(m, 13, nation, new Xoshiro256Random(seed), C, 60));
            }
    }

    /// <summary>3年のうち2回達成していれば続けられて、ほかの学校の誘いも必ず来る。1回以下なら契約が切れて、残れない（2027-01-01 オーナー決定）。</summary>
    [Theory]
    [InlineData(0b000, TransferEventKind.ContractEnded)]
    [InlineData(0b001, TransferEventKind.ContractEnded)]
    [InlineData(0b100, TransferEventKind.ContractEnded)]
    [InlineData(0b011, TransferEventKind.FreeAgentOffer)]
    [InlineData(0b101, TransferEventKind.FreeAgentOffer)]
    [InlineData(0b110, TransferEventKind.FreeAgentOffer)]
    [InlineData(0b111, TransferEventKind.FreeAgentOffer)]
    public void Evaluate_FreeAgent_AtTheContractEnd_TwoOfThreeDecides(int hitMask, TransferEventKind expected)
    {
        var nation = BuildNation();
        for (ulong seed = 0; seed < 20; seed++)
        {
            var m = new Manager { Status = ManagerStatus.Free, Fame = 40, Contract = new ManagerContract { YearsDone = 3, HitMask = hitMask } };
            var r = ManagerTransferModel.Evaluate(m, 13, nation, new Xoshiro256Random(seed), C, 60);
            Assert.Equal(expected, r.Kind);
            Assert.Equal(expected == TransferEventKind.FreeAgentOffer, r.CanStay);
            Assert.NotEmpty(r.Candidates);
        }
    }

    /// <summary>契約が切れた後に並ぶのは、今の学校より弱い、ほかの県の学校だけ。いちばん弱い学校にいても、行き先は必ずある。</summary>
    [Theory]
    [InlineData(80.0)]
    [InlineData(55.0)]
    [InlineData(35.0)]
    public void Evaluate_ContractEnded_ListsOnlyWeakerSchools(double strength)
    {
        var nation = BuildNation();
        var byId = nation.Schools.ToDictionary(x => x.Id);
        // 画面に出す総合は、全国の強さとずれる（3月は3年生が引退している）。並べる・並べないは、画面に出る値で決まる
        double Shown(School x) => x.Strength - 9 + x.Id % 13;
        for (ulong seed = 0; seed < 40; seed++)
        {
            var r = ManagerTransferModel.Evaluate(FreeAtContractEnd(0, fame: 75), 13, nation, new Xoshiro256Random(seed), C, strength, Shown);
            Assert.InRange(r.Candidates.Count, 1, ManagerTransferModel.OfferCandidateCount(75 - C.ContractEndedFameLoss, C));
            Assert.Equal(r.Candidates.Count, r.Candidates.Select(x => x.SchoolId).Distinct().Count());
            Assert.All(r.Candidates, x => { Assert.True(Shown(byId[x.SchoolId]) < strength - C.ContractEndedStrengthGap / 2.0); Assert.NotEqual(13, x.PrefectureId); });
        }
        var bottom = ManagerTransferModel.Evaluate(FreeAtContractEnd(0), 13, nation, new Xoshiro256Random(1), C, nation.Schools.Min(Shown) - 1, Shown);
        Assert.NotEmpty(bottom.Candidates);
    }

    /// <summary>
    /// 誘いをくれる学校は、今の学校の強さに付いていき、名声が高いほど強い（issue #3645・オーナー決定 2027-01-02）。
    /// 強さは選ぶ画面に出る総合で比べる。教員への就任の誘いも、3年契約の切れ目の誘いも同じ。
    /// </summary>
    [Theory]
    [InlineData(TransferEventKind.TeacherInvited, 50.0)]
    [InlineData(TransferEventKind.TeacherInvited, 64.0)]
    [InlineData(TransferEventKind.FreeAgentOffer, 50.0)]
    [InlineData(TransferEventKind.FreeAgentOffer, 64.0)]
    public void Evaluate_Offers_FollowTheCurrentSchool_AndGetStrongerWithFame(TransferEventKind kind, double current)
    {
        var low = Offers(kind, current, fame: 60); var high = Offers(kind, current, fame: 80);
        Assert.InRange(low.Mean - (current + C.FreeAgentOfferStrengthOffset), -3.0, 3.0);
        Assert.InRange(high.Mean - (current + C.FreeAgentOfferStrengthOffset + 20 * C.FreeAgentOfferStrengthPerFame), -3.0, 3.0);
        Assert.True(high.WithStronger > low.WithStronger + 0.15, $"名声60で{low.WithStronger:P0}・80で{high.WithStronger:P0}");
    }

    /// <summary>誘いの中に今より強い学校が1校でもあるのは、2回に1回くらい（オーナー決定 2027-01-02）。育った学校を率いる、線を少し超えた監督で見る。</summary>
    [Fact]
    public void Evaluate_Offers_IncludeAStrongerSchool_AboutHalfTheTime()
        => Assert.InRange(Offers(TransferEventKind.FreeAgentOffer, current: 64, fame: 67).WithStronger, 0.35, 0.65);

    /// <summary>同じ種を300通り回して、誘いをくれた学校の総合の平均と、今より強い学校が1校でもあった割合を返す。</summary>
    private static (double Mean, double WithStronger) Offers(TransferEventKind kind, double current, double fame)
    {
        var nation = BuildNation(); var byId = nation.Schools.ToDictionary(x => x.Id);
        double Shown(School x) => x.Strength - 9 + (x.Id % 13 - 6);   // 3月の総合は、夏の強さより平均9ほど低い
        var manager = kind == TransferEventKind.TeacherInvited
            ? new Manager { Status = ManagerStatus.Teacher, KoshienAppearances = 1, Fame = fame }
            : FreeAtContractEnd(C.ContractHitsNeeded, fame);
        var all = new List<double>(); int stronger = 0; const int seeds = 300;
        for (ulong seed = 0; seed < seeds; seed++)
        {
            var r = ManagerTransferModel.Evaluate(manager, 13, nation, new Xoshiro256Random(seed), C, current, Shown);
            Assert.Equal(kind, r.Kind); Assert.Equal(ManagerTransferModel.OfferCandidateCount(fame, C), r.Candidates.Count);
            Assert.All(r.Candidates, x => Assert.NotEqual(13, x.PrefectureId));
            Assert.Equal(r.Candidates.Count, r.Candidates.Select(x => x.SchoolId).Distinct().Count());
            var shown = r.Candidates.Select(x => Shown(byId[x.SchoolId])).ToArray();
            all.AddRange(shown); if (shown.Max() > current) stronger++;
        }
        return (all.Average(), stronger / (double)seeds);
    }

    /// <summary>契約が切れてもフリーのまま。名声が下がり、信頼度と在任年数は新しい学校で数え直し、契約は新しい学校のものになる。</summary>
    [Fact]
    public void ApplyDecision_ContractEnded_StartsOverAsAFreeManager()
    {
        var m = FreeAtContractEnd(1, fame: 60);
        m.YearsAtSchool = 3;
        var next = new ManagerContract { Target = ContractTarget.OneWin, AnnualFunds = 420 };

        ManagerTransferModel.ApplyDecision(m, TransferEventKind.ContractEnded, transferred: true, C, next);

        Assert.Equal(ManagerStatus.Free, m.Status);
        Assert.Equal(60 - C.ContractEndedFameLoss, m.Fame, 9);
        Assert.Equal(C.TrustReset, m.Trust);
        Assert.Equal(0, m.YearsAtSchool);
        Assert.Equal(next, m.Contract);

        var unknown = FreeAtContractEnd(0, fame: 2);
        ManagerTransferModel.ApplyDecision(unknown, TransferEventKind.ContractEnded, transferred: true, C, next);
        Assert.Equal(0, unknown.Fame);   // 0より下がらない
    }

    [Fact]
    public void Evaluate_Candidates_AreDistinctRealSchools()
    {
        var m = FreeAtContractEnd(C.ContractHitsNeeded);
        var nation = BuildNation();

        var result = ManagerTransferModel.Evaluate(
            m, 13, nation, new FixedDoubleRandomSource(0.0), C);

        var ids = result.Candidates.Select(cand => cand.SchoolId).ToList();
        Assert.Equal(ids.Distinct().Count(), ids.Count);
        foreach (var cand in result.Candidates)
            Assert.Contains(nation.Schools, s => s.Id == cand.SchoolId && s.Name == cand.SchoolName);
    }

    [Fact]
    public void Evaluate_IsDeterministic_ForSameSeed()
    {
        TransferResult Run()
        {
            var m = FreeAtContractEnd(C.ContractHitsNeeded);
            var nation = BuildNation();
            return ManagerTransferModel.Evaluate(m, 13, nation, new Xoshiro256Random(2), C);
        }

        // 候補は参照の一覧なので record の等値は使わず、種類と候補校の並びで比べる。
        var a = Run();
        var b = Run();
        Assert.Equal(TransferEventKind.FreeAgentOffer, a.Kind);
        Assert.NotEmpty(a.Candidates);
        Assert.Equal(a.Kind, b.Kind);
        Assert.Equal(a.CanStay, b.CanStay);
        Assert.Equal(a.Candidates.Select(x => x.SchoolId), b.Candidates.Select(x => x.SchoolId));
    }

    [Fact]
    public void ApplyTransfer_ResetsTrustAndTenure_KeepingFameAndCoaching()
    {
        var m = new Manager { Trust = 90, Fame = 55, CoachingBatting = 40, YearsAtSchool = 7 };

        ManagerTransferModel.ApplyTransfer(m, C);

        Assert.Equal(C.TrustReset, m.Trust);
        Assert.Equal(0, m.YearsAtSchool);
        Assert.Equal(55, m.Fame);
        Assert.Equal(40, m.CoachingBatting);
    }

    // 転任したときに持ち越せる部費は3割（残り7割は前の学校に残る・issue #1082）。
    [Fact]
    public void ApplyTransfer_CarriesOverOnlyPartOfTheFunds()
    {
        Assert.Equal(0.3, C.TransferFundsCarryOverRatio, 9);
        var m = new Manager { Funds = 1000 };

        ManagerTransferModel.ApplyTransfer(m, C);

        Assert.Equal(300, m.Funds, 9);
    }

    // 残留（転任しない）なら部費は減らない。
    [Fact]
    public void ApplyDecision_Stay_KeepsAllFunds()
    {
        var m = new Manager { Funds = 1000 };

        ManagerTransferModel.ApplyDecision(m, TransferEventKind.ForcedTransfer, transferred: false, C);

        Assert.Equal(1000, m.Funds, 9);
    }

    /// <summary>就任の誘いを受けると教員を離れてフリー監督になり、辞令の転任も就任の誘い（教員向け）も、もう起きない（issue #777・#3630）。</summary>
    [Fact]
    public void ApplyDecision_AcceptingTheInvitation_MakesTheManagerFree()
    {
        var m = new Manager { Status = ManagerStatus.Teacher, KoshienAppearances = 1, Trust = 80, YearsAtSchool = 4 };
        var nation = BuildNation();
        Assert.Equal(TransferEventKind.TeacherInvited, ManagerTransferModel.Evaluate(m, 13, nation, new Xoshiro256Random(1), C).Kind);

        var contract = new ManagerContract { Target = ContractTarget.Best16, AnnualFunds = 500 };
        ManagerTransferModel.ApplyDecision(m, TransferEventKind.TeacherInvited, transferred: true, C, contract);

        Assert.Equal(ManagerStatus.Free, m.Status);
        Assert.Equal(contract, m.Contract);
        Assert.Equal(C.TrustReset, m.Trust);
        Assert.Equal(0, m.YearsAtSchool);
        for (ulong seed = 0; seed < 50; seed++)
        {
            var next = ManagerTransferModel.Evaluate(m, 13, nation, new Xoshiro256Random(seed), C);
            Assert.NotEqual(TransferEventKind.TeacherInvited, next.Kind);
            Assert.NotEqual(TransferEventKind.ForcedTransfer, next.Kind);
        }
    }

    /// <summary>
    /// 誘いを断ると教員のまま（オーナー決定 2027-01-01・issue #3630）。信頼度も在任年数も変わらない。次の年からは、誘いが時々また来て、
    /// 来ない年は今までどおり辞令の転任がありうる。
    /// </summary>
    [Fact]
    public void ApplyDecision_DecliningTheInvitation_KeepsTheManagerATeacher_AndItComesAgainSometimes()
    {
        var m = new Manager { Status = ManagerStatus.Teacher, KoshienAppearances = 1, Trust = 60, YearsAtSchool = C.MinTenureYears };
        var nation = BuildNation();
        // 初めての誘いは必ず来る
        for (ulong seed = 0; seed < 20; seed++)
            Assert.Equal(TransferEventKind.TeacherInvited, ManagerTransferModel.Evaluate(m, 13, nation, new Xoshiro256Random(seed), C).Kind);

        ManagerTransferModel.ApplyDecision(m, TransferEventKind.TeacherInvited, transferred: false, C, new ManagerContract());

        Assert.Equal(ManagerStatus.Teacher, m.Status);
        Assert.Null(m.Contract);   // 教員は契約を持たない
        Assert.True(m.FreeInviteDeclined);
        Assert.Equal(60, m.Trust);
        Assert.Equal(C.MinTenureYears, m.YearsAtSchool);
        var kinds = Enumerable.Range(0, 400).Select(i => ManagerTransferModel.Evaluate(m, 13, nation, new Xoshiro256Random((ulong)i), C).Kind).ToList();
        Assert.InRange(kinds.Count(k => k == TransferEventKind.TeacherInvited) / 400.0, C.FreeAgentOfferChance - 0.08, C.FreeAgentOfferChance + 0.08);
        Assert.Contains(TransferEventKind.ForcedTransfer, kinds);
        Assert.Contains(TransferEventKind.None, kinds);
        Assert.DoesNotContain(TransferEventKind.FreeAgentOffer, kinds);
    }

    [Fact]
    public void ApplyDecision_ForcedTransfer_KeepsTeacherStatus()
    {
        var m = new Manager { Status = ManagerStatus.Teacher, Trust = 70, YearsAtSchool = 5 };

        ManagerTransferModel.ApplyDecision(m, TransferEventKind.ForcedTransfer, transferred: true, C);

        Assert.Equal(ManagerStatus.Teacher, m.Status);
        Assert.Equal(C.TrustReset, m.Trust);
        Assert.Equal(0, m.YearsAtSchool);
    }

    [Fact]
    public void ApplyDecision_FreeAgentOffer_Staying_OnlyRenewsTheContract()
    {
        var m = FreeAtContractEnd(2, fame: 55);
        m.Trust = 70;
        m.YearsAtSchool = 5;
        var next = new ManagerContract { Target = ContractTarget.Best8, AnnualFunds = 600 };

        ManagerTransferModel.ApplyDecision(m, TransferEventKind.FreeAgentOffer, transferred: false, C, next);

        Assert.Equal(next, m.Contract);
        Assert.Equal(55, m.Fame);
        Assert.Equal(ManagerStatus.Free, m.Status);
        Assert.Equal(70, m.Trust);
        Assert.Equal(5, m.YearsAtSchool);
    }

    /// <summary>常に同じ値を返す <see cref="IRandomSource"/>（NextDouble のしきい値をまたぐテスト専用）。</summary>
    private sealed class FixedDoubleRandomSource : IRandomSource
    {
        private readonly double _value;
        private readonly IRandomSource _inner = new Xoshiro256Random(1);
        public FixedDoubleRandomSource(double value) => _value = value;
        public ulong NextUInt64() => _inner.NextUInt64();
        public double NextDouble() => _value;
        public int NextInt(int minInclusive, int maxExclusive) => _inner.NextInt(minInclusive, maxExclusive);
        public double NextGaussian(double mean = 0.0, double stdDev = 1.0) => _inner.NextGaussian(mean, stdDev);
        public IRandomSource Fork(ulong streamId) => _inner.Fork(streamId);
    }

    [Fact]
    public void OfferCandidateCount_LowFame_StaysAtFloor()
    {
        Assert.Equal(C.FreeAgentOfferCount, ManagerTransferModel.OfferCandidateCount(0, C));
        Assert.Equal(C.FreeAgentOfferCount, ManagerTransferModel.OfferCandidateCount(C.FreeAgentOfferFameBase, C));
        Assert.Equal(C.FreeAgentOfferCount, ManagerTransferModel.OfferCandidateCount(C.FreeAgentOfferFameBase - 20, C));
    }

    [Fact]
    public void OfferCandidateCount_RisesMonotonicallyWithFame_AndClampsAtCeiling()
    {
        var prev = 0;
        for (var fame = 0.0; fame <= 100.0; fame += 0.5)
        {
            var n = ManagerTransferModel.OfferCandidateCount(fame, C);
            Assert.InRange(n, C.FreeAgentOfferCount, C.FreeAgentOfferMaxCount);
            Assert.True(n >= prev, $"fame {fame}: {n} < {prev}");
            prev = n;
        }
        Assert.Equal(C.FreeAgentOfferMaxCount, ManagerTransferModel.OfferCandidateCount(1000, C));
    }

    [Fact]
    public void OfferCandidateCount_FormulaExamples()
    {
        Assert.Equal(2, ManagerTransferModel.OfferCandidateCount(50, C));
        Assert.Equal(7, ManagerTransferModel.OfferCandidateCount(70, C));
        Assert.Equal(9, ManagerTransferModel.OfferCandidateCount(81.9, C));
        Assert.Equal(10, ManagerTransferModel.OfferCandidateCount(82, C));
    }

    [Theory]
    [InlineData(TransferEventKind.TeacherInvited)]
    [InlineData(TransferEventKind.FreeAgentOffer)]
    public void Evaluate_HighFame_ListsMoreDistinctOutOfPrefectureSchools(TransferEventKind kind)
    {
        var nation = BuildNation();
        Manager Make(double fame) => kind == TransferEventKind.TeacherInvited
            ? new Manager { Status = ManagerStatus.Teacher, KoshienAppearances = 1, Fame = fame }
            : FreeAtContractEnd(C.ContractHitsNeeded, fame);
        const ulong seed = 1;
        var low = ManagerTransferModel.Evaluate(Make(10), 13, nation, new Xoshiro256Random(seed), C);
        var high = ManagerTransferModel.Evaluate(Make(95), 13, nation, new Xoshiro256Random(seed), C);

        Assert.Equal(kind, low.Kind);
        Assert.Equal(kind, high.Kind);
        Assert.Equal(C.FreeAgentOfferCount, low.Candidates.Count);
        Assert.Equal(C.FreeAgentOfferMaxCount, high.Candidates.Count);
        Assert.Equal(high.Candidates.Count, high.Candidates.Select(x => x.SchoolId).Distinct().Count());
        Assert.All(high.Candidates, x => Assert.NotEqual(13, x.PrefectureId));
        // 引き順は変わらない＝名声が低いときの候補は、名声が高いときの先頭と同じ学校。
        Assert.Equal(
            low.Candidates.Select(x => x.SchoolId),
            high.Candidates.Take(low.Candidates.Count).Select(x => x.SchoolId));
    }
}
