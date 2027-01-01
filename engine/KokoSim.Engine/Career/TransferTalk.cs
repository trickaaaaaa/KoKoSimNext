using System.Collections.Generic;

namespace KokoSim.Engine.Career;

/// <summary>
/// 3月の転任の判定の後、学校を選ぶ画面の前に出す校長との会話（設計書04 §1.3・issue #3630）。どの場面にどの会話を出すかだけを決める。
/// 文は data/events.yaml。判定の結果（種別・候補校）も乱数も使わない・変えない。
/// </summary>
public static class TransferTalk
{
    /// <summary>教員への就任の誘い。甲子園に出た監督へ。</summary>
    public const string InvitedByKoshien = "transfer_talk_invite_koshien";
    /// <summary>教員への就任の誘い。評判（名声）で声がかかった監督へ。</summary>
    public const string InvitedByFame = "transfer_talk_invite_fame";
    public const string Forced = "transfer_talk_forced";
    public const string Offer = "transfer_talk_offer";

    public static IReadOnlyList<string> AllEventIds { get; } = new[] { InvitedByKoshien, InvitedByFame, Forced, Offer };

    /// <summary>出す会話の ID。何も起きなかった年は null。誘いが来た理由は、甲子園に出ていればそちらを言う（名声も届いている年でも）。</summary>
    public static string? EventIdOf(TransferEventKind kind, int koshienAppearances, CareerCoefficients c) => kind switch
    {
        TransferEventKind.TeacherInvited => koshienAppearances >= c.FreeKoshienThreshold ? InvitedByKoshien : InvitedByFame,
        TransferEventKind.ForcedTransfer => Forced,
        TransferEventKind.FreeAgentOffer => Offer,
        _ => null,
    };
}
