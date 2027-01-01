using System.Collections.Generic;

namespace KokoSim.Engine.Career;

/// <summary>
/// 3月の校長との会話（設計書04 §1.3・issue #3630／#3638）。どの場面にどの会話を出すかだけを決める。
/// 学校を選ぶ画面の前に出す会話（<see cref="EventIdOf"/>）と、3年契約の途中の年に出す会話（<see cref="ContractYearEventIdOf"/>）がある。
/// 文は data/events.yaml。判定の結果（種別・候補校）も乱数も使わない・変えない。
/// </summary>
public static class TransferTalk
{
    /// <summary>教員への就任の誘い。甲子園に出た監督へ。</summary>
    public const string InvitedByKoshien = "transfer_talk_invite_koshien";
    /// <summary>教員への就任の誘い。評判（名声）で声がかかった監督へ。</summary>
    public const string InvitedByFame = "transfer_talk_invite_fame";
    public const string Forced = "transfer_talk_forced";
    /// <summary>フリー監督: 3年契約を続けられて、ほかの学校からも誘いが来た。</summary>
    public const string Offer = "transfer_talk_offer";
    /// <summary>同じ。達成の数は足りなかったが、3年目に甲子園に出て続けられた。</summary>
    public const string OfferByKoshien = "transfer_talk_offer_koshien";
    /// <summary>フリー監督: 3年契約が切れた。</summary>
    public const string ContractEnded = "transfer_talk_contract_ended";

    /// <summary>学校を選ぶ画面の前に出す会話。</summary>
    public static IReadOnlyList<string> AllEventIds { get; } = new[] { InvitedByKoshien, InvitedByFame, Forced, Offer, OfferByKoshien, ContractEnded };

    // 3年契約の途中の年（選ぶ画面は開かない）
    public const string FirstHit = "contract_talk_first_hit";
    public const string FirstMiss = "contract_talk_first_miss";
    /// <summary>2年で2回達成＝もう続けられることが決まった。</summary>
    public const string Secured = "contract_talk_secured";
    /// <summary>1回達成して、残りは3年目だけ。</summary>
    public const string LastChance = "contract_talk_last_chance";
    /// <summary>2年続けて未達成＝3年目に甲子園に出るしかない。</summary>
    public const string KoshienOnly = "contract_talk_koshien_only";
    /// <summary>契約制より前からのフリー監督が、今の学校で最初の3年契約を結ぶ。</summary>
    public const string Start = "contract_talk_start";

    /// <summary>3年契約の途中の年に出す会話。</summary>
    public static IReadOnlyList<string> ContractYearEventIds { get; } = new[] { FirstHit, FirstMiss, Secured, LastChance, KoshienOnly, Start };

    /// <summary>出す会話の ID。何も起きなかった年は null。誘いが来た理由は、甲子園に出ていればそちらを言う（名声も届いている年でも）。</summary>
    /// <param name="contract">3年を終えた契約（フリー監督のとき）。</param>
    public static string? EventIdOf(TransferEventKind kind, int koshienAppearances, CareerCoefficients c, ManagerContract? contract = null) => kind switch
    {
        TransferEventKind.TeacherInvited => koshienAppearances >= c.FreeKoshienThreshold ? InvitedByKoshien : InvitedByFame,
        TransferEventKind.ForcedTransfer => Forced,
        TransferEventKind.FreeAgentOffer => contract is { LastYearKoshien: true } && contract.Hits < c.ContractHitsNeeded ? OfferByKoshien : Offer,
        TransferEventKind.ContractEnded => ContractEnded,
        _ => null,
    };

    /// <summary>年を閉じた契約の、途中の年の会話。3年を終えた年は、選ぶ画面の前の会話（<see cref="EventIdOf"/>）に任せて null。</summary>
    public static string? ContractYearEventIdOf(ManagerContract contract, CareerCoefficients c)
    {
        if (contract.Finished || contract.YearsDone == 0) return null;
        if (contract.Hits >= c.ContractHitsNeeded) return Secured;
        var left = ManagerContract.Years - contract.YearsDone;
        if (contract.Hits + left < c.ContractHitsNeeded) return KoshienOnly;
        if (left == 1) return LastChance;
        return contract.Hits > 0 ? FirstHit : FirstMiss;
    }
}
