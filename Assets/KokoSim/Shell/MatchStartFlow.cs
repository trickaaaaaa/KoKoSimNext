using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Practice;
using KokoSim.Unity.Home;
using KokoSim.Unity.Match;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 自校の次戦（大会戦／練習試合）のライブ観戦開始（issue #325）。呼び出し元の画面（対戦カード＝
    /// MatchPreview）に留めたまま、重い準備（大会戦の <see cref="HomeState.BeginMatch"/>＝プレフェッチ未完了時に
    /// 約25秒かかる）を <see cref="BackgroundGameOp"/> でバックグラウンドへ逃がし、完了後に MatchLive へ遷移する。
    /// もとは HomeDashboardController.StartLiveMatch/StartLivePracticeMatch（ホーム画面が中継役だった実装）を
    /// 切り出したもの。ホームは中継しない（対戦カード画面の「試合開始」から直接ここを呼ぶ）。
    /// </summary>
    public static class MatchStartFlow
    {
        /// <summary>
        /// <see cref="GameSession.AwaitingMatchStart"/> を消費し、自校の次戦（大会戦 or 練習試合）の準備を始める。
        /// 大会戦は <see cref="BackgroundGameOp"/> 経由で非同期に走り、完了後に MatchLive へ自動遷移する
        /// （呼び出し元は結果を待つ必要が無い）。既に他のバックグラウンド処理が走っていて開始できなかった場合
        /// （二重起動）は AwaitingMatchStart を戻して false を返す＝呼び出し元は詰まらず入力を再開してよい。
        ///
        /// <para><paramref name="onFailed"/> は<b>非同期に</b>失敗したときにメインスレッドで呼ぶ
        /// （＝false を返す同期の失敗とは別経路）。大会戦の準備は別スレッドなので、そこで例外が出ると
        /// 戻り値では伝えられない。呼び出し元は「準備中」の入力ロックをここで必ず解くこと。</para>
        /// </summary>
        public static bool Begin(System.Action onFailed = null)
        {
            var session = GameSession.Current;
            session.AwaitingMatchStart = false;
            var started = BeginWithTables(session, onFailed);
            if (!started) session.AwaitingMatchStart = true;   // 開始できなかった＝取りこぼし対策で元に戻す
            return started;
        }

        /// <summary>
        /// ブラウザ版は起動時に弾道表を作らない（issue #2040）ので、この試合が引く表のうち未作成の分を、割合つきの
        /// 待ち表示（<see cref="LoadingJob"/>）で1枚ずつ作ってから試合の準備へ進む。作る分が無ければ（スレッドで回す版・
        /// 同じ気温帯の2試合目以降）そのまま始める。
        /// </summary>
        private static bool BeginWithTables(GameSession session, System.Action onFailed)
        {
            var steps = TrajectoryTableWarmup.StepsForPendingMatch(session);
            if (steps.Count == 0) return BeginCore(session, onFailed);
            return LoadingJob.Run("準備中", "試合の準備をしています", TablesRoutine(steps, session, onFailed), immediate: true);
        }

        private static System.Collections.IEnumerator TablesRoutine(
            System.Collections.Generic.IReadOnlyList<System.Action> steps, GameSession session, System.Action onFailed)
        {
            var build = TrajectoryTableWarmup.Routine(steps);
            while (build.MoveNext()) yield return null;
            // 待ち表示を畳んだ次のコマで試合の準備を始める（準備が出す自前のポップアップと重ねない）。
            LoadingJob.AfterFrames(1, () =>
            {
                if (BeginCore(session, onFailed)) return;
                session.AwaitingMatchStart = true;   // 開始できなかった＝押し直せる
                onFailed?.Invoke();
            });
        }

        private static bool BeginCore(GameSession session, System.Action onFailed)
            => session.PendingMatchIsPractice ? BeginPractice(session, onFailed) : BeginTournament(session, onFailed);

        private static bool BeginTournament(GameSession session, System.Action onFailed)
        {
            var homeState = HomeState.Current;

            // issue #290: BeginMatch は自県裏カードのプレフェッチ未完了時に JoinPrefetch の Task.Wait で
            // メインスレッドを最大約25秒固める。Task.Run で別スレッドへ載せ替える（engine は単一スレッド逐次の
            // まま＝決定論は不変）。二重起動は BackgroundGameOp.Running が弾く（Begin が false を返す）。
            LivePlayerMatch live = null;
            return BackgroundGameOp.Run(
                () => live = homeState.BeginMatch(),
                () =>
                {
                    // ⚠ work が例外を投げると live は null のまま来る（例外自体は BackgroundGameOp が
                    //    ログに出して握り潰す）。null チェックが無いとここで NRE になり、遷移もせず
                    //    呼び出し元の「準備中」ロックも解けない＝**試合開始ボタンが二度と押せなくなる**
                    //    （実害: スタメンの守備網羅が崩れて BuildFromLineup が ArgumentException を投げ、
                    //    対戦カード画面から一歩も進めなくなった 2026-08-14）。練習試合側（BeginPractice）も
                    //    準備の例外を try/catch で受けて同じ後始末をする（issue #3012）。
                    if (live == null)
                    {
                        UnityEngine.Debug.LogError("[試合開始] 準備に失敗した（ログの例外を参照）。入力を戻す。");
                        session.AwaitingMatchStart = true;   // 消費した導線を戻す＝押し直せる
                        onFailed?.Invoke();
                        return;
                    }
                    var request = TournamentRequest(session, live);
                    request.OnComplete = result =>
                    {
                        // issue #138: CompleteMatch は残りブラケットのフルシム＋全国背景シムへの join を含み重い。
                        // 同じくバックグラウンドへ載せ替え、完了後にホームへ遷移する
                        // （OnEnable が ResultPending を見て大会結果モーダルを出す）。
                        BackgroundGameOp.Run(
                            () => homeState.CompleteMatch(result),
                            () => ScreenRouter.Instance?.ShowDeferred("HomeDashboard"),
                            "集計中", "試合結果を記録しています");
                    };
                    MatchLiveController.Pending = request;
                    // 呼び出し元（MatchPreview の Show の内側）から同期 Show するとネストして
                    // 全画面が非アクティブに落ちるため、次フレームへ遅延して配信外で切り替える。
                    ScreenRouter.Instance?.ShowDeferred("MatchLive");
                },
                "試合準備中", null);
        }

        /// <summary>決勝なら、勝ったときに見せる物と号外の材料。決勝でなければ null。</summary>
        private static ChampionTitle TitleOf(GameSession session, LivePlayerMatch live)
        {
            var kind = session.Kind;
            var title = ChampionTitle.For(kind, session.Title, live.RoundsRemaining, RegionalEntry.IsPlayoff(kind, session.Field));
            if (title == null) return null;
            int own = NationService.ManagerSchoolId, pref = NationService.PrefectureId;
            var record = session.Records.For(own);
            var (month, day) = session.DateOf(kind, session.Runner.NextMatchDay);
            int yearIndex = GameClock.YearIndex, year = SeasonClock.TournamentCalendarYear(kind, yearIndex);
            var road = new System.Collections.Generic.List<ChampionRoadGame>();
            foreach (var m in session.Runner.BuildBracketView().Matches)
            {
                if (!m.ManagerInvolved || m.IsThirdPlace) continue;
                bool won = m.WinnerId == own;
                string name = won ? NationService.DisplayName(m.LoserId, m.LoserName) : NationService.DisplayName(m.WinnerId, m.WinnerName);
                road.Add(new ChampionRoadGame(m.RoundName, KokoSim.Engine.Nation.SchoolNames.Stem(name), won ? m.WinnerScore : m.LoserScore, won ? m.LoserScore : m.WinnerScore));
            }
            var grades = new System.Collections.Generic.Dictionary<int, int>();
            var members = new System.Collections.Generic.List<ChampionMember>();
            foreach (var p in RosterService.Active)
            {
                grades[p.Id] = p.Grade;
                if (p.UniformNumber > 0) members.Add(new ChampionMember(p.UniformNumber, p.Name, p.Grade));
            }
            bool regional = kind is KokoSim.Engine.Season.TournamentKind.Regional or KokoSim.Engine.Season.TournamentKind.SpringRegional;
            title.Extra = new ChampionTitle.ExtraSource
            {
                Kind = kind, OwnName = NationService.ManagerSchoolDisplayName, OpponentName = live.OpponentName,
                Area = regional ? PrefectureNames.RegionDisplayName(PrefectureNames.RegionOf(pref)) : PrefectureNames.ShortOf(pref),
                KoshienAppearance = kind == KokoSim.Engine.Season.TournamentKind.Summer
                    ? AppearanceLabel.For(record.SummerAppearances, record.LastSummerYear, year, record.SummerStreak) : "",
                WonBefore = (kind == KokoSim.Engine.Season.TournamentKind.SummerKoshien ? record.SummerBestResult : record.SpringBestResult) == BestResult.Champion,
                SpringAppearance = kind == KokoSim.Engine.Season.TournamentKind.Summer && record.LastSpringYear == year,
                Past = ChampionPast.From(session.History.Entries, kind, yearIndex, session.PostingHistory.CurrentStartYearIndex),
                Year = year, Month = month, Day = day, Road = road, Grades = grades,
                HomeArea = PrefectureNames.ShortOf(pref), TournamentTitle = session.Title, Members = members,
            };
            return title;
        }

        /// <summary>大会の1試合を観戦画面へ渡す情報（終わったときの後始末 <c>OnComplete</c> は呼び出し元が足す）。</summary>
        internal static MatchLiveController.LiveMatchRequest TournamentRequest(GameSession session, LivePlayerMatch live)
            => new MatchLiveController.LiveMatchRequest
            {
                Progression = live.Progression,
                ManagerIsAway = live.ManagerIsAway,
                AwayName = live.ManagerIsAway ? NationService.ManagerSchoolDisplayName : live.OpponentName,
                HomeName = live.ManagerIsAway ? live.OpponentName : NationService.ManagerSchoolDisplayName,
                AwayColors = live.ManagerIsAway
                    ? ManagerColors() : OpponentColorsOf(live.OpponentId),
                HomeColors = live.ManagerIsAway
                    ? OpponentColorsOf(live.OpponentId) : ManagerColors(),
                // 成績の帰属キーの校側（issue #634）。配色と同じ静的経路で渡す。
                AwaySchoolId = live.ManagerIsAway ? NationService.ManagerSchoolId : live.OpponentId,
                HomeSchoolId = live.ManagerIsAway ? live.OpponentId : NationService.ManagerSchoolId,
                ManagerTacticalSense = ManagerService.TacticalSenseForAi,
                Crowd = CrowdTurnouts.For(session.Kind, live.RoundsRemaining),   // issue #705
                Title = TitleOf(session, live),
                LastSummerGame = session.Kind is KokoSim.Engine.Season.TournamentKind.Summer or KokoSim.Engine.Season.TournamentKind.SummerKoshien,
                // アルプスの応援は甲子園だけ（2026-11-08 監督決定）
                BrassBand = session.Kind is KokoSim.Engine.Season.TournamentKind.SummerKoshien
                    or KokoSim.Engine.Season.TournamentKind.SenbatsuKoshien,
            };

        /// <summary>
        /// 練習試合をライブ観戦で開始する（issue #269）。<see cref="GameSession.BeginPracticeMatch"/> は
        /// プレフェッチのような重い待ちを持たないため、大会戦と違い同期のままでよい。
        /// 準備が例外で落ちたら、大会戦と同じく <see cref="GameSession.AwaitingMatchStart"/> を戻して
        /// <paramref name="onFailed"/> を呼ぶ（押し直せる状態へ。費用と週枠は進行体ができてから確定するので戻さない・issue #3012）。
        /// </summary>
        private static bool BeginPractice(GameSession session, System.Action onFailed)
            => BeginPractice(session, onFailed, s => s.BeginPracticeMatch());

        /// <summary>テストから準備の中身（例外）を差し替えるための入口。</summary>
        internal static bool BeginPractice(GameSession session, System.Action onFailed,
            System.Func<GameSession, PracticeMatchLiveOutcome> begin)
        {
            var opponentName = session.PracticeOpponent?.Name ?? "相手校";
            PracticeMatchLiveOutcome outcome;
            try
            {
                outcome = begin(session);
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogError("[試合開始] 練習試合の準備に失敗した。入力を戻す。\n" + e);
                session.AwaitingMatchStart = true;   // 消費した導線を戻す＝押し直せる
                onFailed?.Invoke();
                return true;   // 後始末は済ませた（呼び出し元で二重に戻さない）
            }
            if (outcome == null || !outcome.Started || outcome.Live == null)
            {
                // 受諾済みのはずなので通常は来ない（週送り等で状況が変わった場合の保険）。導線を閉じてホームへ戻す。
                session.ClearPracticeMatchFlow();
                ScreenRouter.Instance?.ShowDeferred("HomeDashboard");
                return true;
            }

            var live = outcome.Live;
            var ownName = NationService.ManagerSchoolDisplayName;
            var opponentId = session.PracticeOpponent?.Id ?? -1;
            MatchLiveController.Pending = new MatchLiveController.LiveMatchRequest
            {
                Progression = live.Progression,
                ManagerIsAway = live.ManagerIsAway,
                AwayName = live.ManagerIsAway ? ownName : opponentName,
                HomeName = live.ManagerIsAway ? opponentName : ownName,
                AwayColors = live.ManagerIsAway
                    ? ManagerColors() : OpponentColorsOf(opponentId),
                HomeColors = live.ManagerIsAway
                    ? OpponentColorsOf(opponentId) : ManagerColors(),
                // 成績の帰属キーの校側（issue #634）。練習試合の相手校も全国ストア側で引く。
                AwaySchoolId = live.ManagerIsAway ? NationService.ManagerSchoolId : opponentId,
                HomeSchoolId = live.ManagerIsAway ? opponentId : NationService.ManagerSchoolId,
                ManagerTacticalSense = ManagerService.TacticalSenseForAi,
                Crowd = CrowdTurnouts.For(null, null),   // 練習試合はまばら（issue #705）
                OnComplete = result =>
                {
                    // 大会戦（CompleteMatch）と違いブラケットのフルシムを伴わないが、実戦成長・怪我・成績畳み込みは
                    // 同じ重さなので同じ退避経路に載せる（メインスレッドを止めない, issue #138 と同型）。
                    BackgroundGameOp.Run(
                        () => GameSession.Current.CompletePracticeMatch(result),
                        () => ScreenRouter.Instance?.ShowDeferred("HomeDashboard"),
                        "集計中", null);
                },
            };
            ScreenRouter.Instance?.ShowDeferred("MatchLive");
            return true;
        }

        // issue #618: 旧 TeamColorsOf(int) は `schoolId < 0 ? null : ...` で弾いていたが、自校ID
        // （NationService.ManagerSchoolId）は -1 ＝「生成校と衝突しない専用ID」であって「ID不明」ではない。
        // 番兵 -1 が2つの意味に多重定義されていたため、自校の配色は常に null で返り、
        // 消費側が「両方揃わないと塗らない」設計だったので相手校の配色まで巻き添えで捨てられていた
        // （＝対決ビューが常に既定色）。呼び出し側で自校/相手校を明示的に分けて番兵の多重定義を解く。

        /// <summary>自校のユニフォーム配色（設計書18 §3.5.1）。プレイヤーの上書きがあればそれ、
        /// 無ければ校IDからの決定論割り当て。<b>必ず非nullを返す</b>。</summary>
        private static TeamColors ManagerColors() => TeamColorProvider.ManagerColors;

        /// <summary>相手校のユニフォーム配色。ID不明のときだけ null＝対決ビューがその側を既定色で描く
        /// （練習試合で相手が未確定の保険経路。大会戦の OpponentId は必ず実在する）。</summary>
        private static TeamColors OpponentColorsOf(int schoolId)
            => schoolId < 0 ? null : TeamColorProvider.For(schoolId);
    }
}
