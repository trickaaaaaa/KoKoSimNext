namespace KokoSim.Unity.Shell
{
    /// <summary>練習試合に出すチーム（issue #3662・2027-01-02 オーナー決定）。公式戦はいつもAチーム。</summary>
    public enum PracticeTeam
    {
        /// <summary>ベンチ入り（背番号1〜20）の部員だけで組む。前回のスタメンは公式戦と共通。</summary>
        A,
        /// <summary>部員全員から組む。前回のスタメンは別に覚える。</summary>
        B,
    }
}
