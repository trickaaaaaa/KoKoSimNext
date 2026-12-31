namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// Shell が「定数 ^ 年度」で種を作る乱数列の一覧（不変条件#2：用途ごとに独立した列）。
    /// <b>定数は年度（下位ビット）と重ならない上位の桁で分ける</b>＝定数どうしが下1ビットしか違わないと
    /// <c>0x5587_0001 ^ Y == 0x5587_0000 ^ (Y^1)</c> で隣の年度の別用途と同じ種になる（#3029）。
    /// 足すときは必ずここへ載せる（<c>YearStreamsTests</c> が年度1〜200で種が重ならないことを見張る）。
    /// </summary>
    public static class YearStreams
    {
        /// <summary>見立て（下見）の抽選。受動枠。</summary>
        public const ulong ProspectSurvey = 0x5587_0000UL;
        /// <summary>口説き落とした候補の見立ての引き直し（#2484）。</summary>
        public const ulong RecruitSurvey = 0x558C_0000UL;
        /// <summary>差し替えのあと自動の子の下の名前の引き直し（#3001）。</summary>
        public const ulong RecruitName = 0x558D_0000UL;

        /// <summary>夏のマネージャー交代（NewTeamService）。</summary>
        public const ulong ManagerSummerChange = 0x1432_0000UL;
        /// <summary>転任でのマネージャー交代。</summary>
        public const ulong ManagerTransferChange = 0x1431_0000UL;
        /// <summary>新設校のマネージャー（年度なし＝そのまま使う）。</summary>
        public const ulong ManagerNewSchool = 0x1430_0001UL;

        /// <summary>転任のたびの新規ロスター生成（RosterService）。</summary>
        public const ulong TransferRoster = 0x558B_0000UL;
        /// <summary>年度替わりの新入生生成（RosterService.YearRng・#535）。</summary>
        public const ulong YearRollover = 0x5535_0000UL;

        public const ulong DraftNomination = 0x5586_0000UL;
        public const ulong ScoutList = 0x5588_0000UL;
        public const ulong ScoutResolve = 0x558A_0000UL;

        public const ulong ManagerMilestone = 0xA6A6_0000UL;
        public const ulong ManagerTransferRoll = 0xA6A7_0000UL;
        public const ulong ManagerRoll = 0xA6A9_0000UL;
        /// <summary>大敗からの学びの抽選（その年の最初の大敗で1回・issue #3571）。</summary>
        public const ulong ManagerBigLoss = 0xA6AA_0000UL;

        /// <summary>年度つきで種に使う列（重ならないことを検査する対象）。</summary>
        public static readonly (string Name, ulong Stream)[] WithYear =
        {
            (nameof(ProspectSurvey), ProspectSurvey), (nameof(RecruitSurvey), RecruitSurvey), (nameof(RecruitName), RecruitName),
            (nameof(ManagerSummerChange), ManagerSummerChange), (nameof(ManagerTransferChange), ManagerTransferChange),
            (nameof(TransferRoster), TransferRoster), (nameof(YearRollover), YearRollover),
            (nameof(DraftNomination), DraftNomination), (nameof(ScoutList), ScoutList), (nameof(ScoutResolve), ScoutResolve),
            (nameof(ManagerMilestone), ManagerMilestone), (nameof(ManagerTransferRoll), ManagerTransferRoll), (nameof(ManagerRoll), ManagerRoll),
            (nameof(ManagerBigLoss), ManagerBigLoss),
        };

        /// <summary>年度なしで種に使う列（年度0として一緒に検査する）。</summary>
        public static readonly (string Name, ulong Stream)[] WithoutYear =
        {
            (nameof(ManagerNewSchool), ManagerNewSchool),
        };
    }
}
