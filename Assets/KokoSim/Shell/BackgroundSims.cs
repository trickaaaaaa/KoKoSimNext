namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 裏で走る全シムの完了を1箇所で待つ（issue #1226）。static 状態（<see cref="NationService"/> の
    /// ロスター・年間台帳・大会成績）に触る節目は必ずここを通す＝経路ごとに待つシムの組み合わせを
    /// 書き分けない（抜け漏れの温床だった）。
    ///
    /// <list type="bullet">
    /// <item><see cref="NationBackgroundSim"/> — 全国47県の裏試合フルシム（#208）</item>
    /// <item><see cref="BracketFinishSim"/> — 自校敗退後の残りブラケット消化（#529）</item>
    /// <item><see cref="AutumnBackgroundSim"/> — 他46県の秋季県大会（設計書05 §1.5b）</item>
    /// <item><see cref="OtherDistrictBackgroundSim"/> — 自校が居ない地区の地区予選（#1106）。長い（県により数十秒）ので、
    /// ロスターが動かないセーブでは待たない（引数 rostersMayChange）。結果はセーブに載らず、ロードすれば解き直す</item>
    /// <item><see cref="KoshienQualifierStatsSim"/> / <see cref="SenbatsuQualifierStatsSim"/> — 甲子園/センバツ
    /// 代表校の県予選・地区大会成績の打ち直し（設計書05 §1.4b/§1.5b）</item>
    /// <item><see cref="AutumnQualifierStatsSim"/> — 秋の地区大会・神宮大会に出る他県校の県大会の道のりの成績の打ち直し（#1850）</item>
    /// <item><see cref="GameSession.JoinPrefetch"/> — 自県裏カード・観るだけの甲子園／センバツの先読み（本解決と同じ <c>NationRosters</c> を読む）</item>
    /// <item><see cref="GameSession.JoinLookahead"/> — 自校の山の外の先読み（issue #2240）。待ち切らずに止める＝<see cref="AnyRunning"/> には入れない
    /// （入れると、セーブの前などに次のラウンド以降の先読みを最後まで待たせてしまう）</item>
    /// </list>
    ///
    /// どれも未開始なら即返るので、呼び先が都度「要るか」を判定する必要はない。
    /// </summary>
    public static class BackgroundSims
    {
        /// <summary>上の全シムのどれかがまだ走っているか（待たずに見るだけ）。</summary>
        public static bool AnyRunning => IsRunning();

        /// <summary>この学校の予選の成績を、まだ打ち直している途中か（帳簿が途中の数字・issue #3427）。</summary>
        public static bool IsReplayingQualifier(int schoolId) =>
            KoshienQualifierStatsSim.IsReplaying(schoolId) || SenbatsuQualifierStatsSim.IsReplaying(schoolId)
            || AutumnQualifierStatsSim.IsReplaying(schoolId);

        /// <summary><see cref="EnsureAllCompleted"/> が待つものがまだ走っているか（引数も同じ意味）。<see cref="LoadingJob.WaitBackgroundIdle"/> が
        /// コマをまたいで待つのに使う＝止まってから <see cref="EnsureAllCompleted"/> を呼べば即返る。</summary>
        public static bool IsRunning(bool rostersMayChange = true) =>
            NationBackgroundSim.Running || AutumnBackgroundSim.Running || BracketFinishSim.Running
            || KoshienQualifierStatsSim.Running || SenbatsuQualifierStatsSim.Running
            || AutumnQualifierStatsSim.Running
            || GameSession.Current.PrefetchRunning
            || (rostersMayChange && OtherDistrictBackgroundSim.Running);

        /// <summary>終わりを待つ間だけ、止まっている・ゆっくり回しているシムを急がせる（コマをまたいで待つ側が毎コマ呼ぶ）。</summary>
        public static void Hurry(bool rostersMayChange = true)
        {
            if (NationBackgroundSim.Running) NationBackgroundSim.SetThrottle(NationBackgroundSim.SimThrottle.Boost);
            if (AutumnBackgroundSim.Running) AutumnBackgroundSim.Hurry();
            if (rostersMayChange && OtherDistrictBackgroundSim.Running) OtherDistrictBackgroundSim.Hurry();
        }

        /// <summary>上の全シムの完了を待つ。ロード・冬の節目・年度替わり・監督の転任など、
        /// static 状態を書き換える直前に必ず呼ぶ。</summary>
        /// <param name="rostersMayChange">この後で全国のロスターを書き換えうるか。true（既定）なら観るだけの甲子園／
        /// センバツで温めた結果も捨てる（書き換え前のロスターで解いた結果が残ると、先読みしなかった場合とずれる・issue #2239）。
        /// 書き換えないと分かっている呼び先（セーブ）だけ false を渡して温めた結果を残す（他地区の地区予選も待たない）。</param>
        public static void EnsureAllCompleted(bool rostersMayChange = true)
        {
            // 1ms 以上待ったものだけ後始末の計測（WrapUpTimings）へ残す
            using (WrapUpTimings.Measure("5 週送り内の完了待ち NationBackgroundSim", 1)) NationBackgroundSim.EnsureCompleted();
            using (WrapUpTimings.Measure("5 週送り内の完了待ち AutumnBackgroundSim", 1)) AutumnBackgroundSim.EnsureCompleted();
            if (rostersMayChange)
                using (WrapUpTimings.Measure("5 週送り内の完了待ち OtherDistrictBackgroundSim", 1)) OtherDistrictBackgroundSim.EnsureCompleted();
            using (WrapUpTimings.Measure("5 週送り内の完了待ち BracketFinishSim", 1)) BracketFinishSim.EnsureCompleted();
            using (WrapUpTimings.Measure("5 週送り内の完了待ち KoshienQualifierStatsSim", 1)) KoshienQualifierStatsSim.EnsureCompleted();
            using (WrapUpTimings.Measure("5 週送り内の完了待ち SenbatsuQualifierStatsSim", 1)) SenbatsuQualifierStatsSim.EnsureCompleted();
            using (WrapUpTimings.Measure("5 週送り内の完了待ち AutumnQualifierStatsSim", 1)) AutumnQualifierStatsSim.EnsureCompleted();
            using (WrapUpTimings.Measure("5 週送り内の完了待ち JoinPrefetch", 1)) GameSession.Current.JoinPrefetch();
            GameSession.Current.JoinLookahead();   // 自校の山の外の先読み（issue #2240）は止めてから待つ（解き終えた分は残る）
            if (rostersMayChange) GameSession.Current.DiscardSpectatedPrefetch();
        }
    }
}
