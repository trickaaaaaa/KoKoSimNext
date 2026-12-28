namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// コールドゲーム（マーシールール）を使う試合かの判定（設計書05 §1.3・Q18）。自校の試合・裏試合・先読み・成績の打ち直しが
/// 全部ここを通る（issue #3433。以前は自校の試合だけがコールドありで、同じ大会の他校は大差でも9回まで戦っていた）。
/// 成立する点差と回は <see cref="Match.Game.MercyRuleCoefficients"/>。
/// </summary>
public static class TournamentMercyRule
{
    /// <summary>
    /// 甲子園・センバツの本大会と、地方大会の決勝は使わない。それ以外の地方大会（3位決定戦を含む）は使う。
    /// 出場校決定戦（<paramref name="qualifierPlayoff"/>）は残り1でも決勝ではないので使う。
    /// </summary>
    /// <param name="roundsRemaining">この試合を含む残りラウンド数（決勝＝1）。</param>
    public static bool AppliesTo(int roundsRemaining, bool nationalTournament = false, bool qualifierPlayoff = false)
        => !nationalTournament && (roundsRemaining != 1 || qualifierPlayoff);
}
