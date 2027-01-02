using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using KokoSim.Engine.Replay;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 自校の一戦だけを詳細試合エンジン（GameEngine）で解決する Shell 実装（設計書05 §1.4）。
    /// 自校ロスター＋スタメン（GameSession.Lineup）を持つのはこの層なのでここに置く。相手校は
    /// 永続ロスター（#80・<see cref="NationService.Rosters"/>）から組む＝展望・実戦・全国成績が同一ソース。
    /// 自校の先攻/後攻は <see cref="HomeAwayAssignment"/> が対戦の組み合わせ（校ID対＋年度＋週）から
    /// 決定論で決める（OPEN-Q 未決I, issue #70）。大会本流の乱数には依存しないので、対戦カード画面
    /// （<see cref="MatchPreview.MatchPreviewState"/>）でも同じ入口で先読みできる。
    /// 渡される rng は TournamentRunner が本流から Fork した隔離ストリーム（本流の乱数列に影響しない）。
    /// スタメン未設定時は自動編成（RosterTeamBuilder.Build）へフォールバックする。
    /// </summary>
    public sealed class PlayerMatchResolver : IPlayerMatchResolver
    {
        /// <summary>
        /// 自校側に載せる取材の加点（保留）。大会の文脈（<paramref name="context"/>）がある公式戦だけ。
        /// 練習試合も同じ resolver を通るので、context が null なら0（保留は公式戦を終えるまで消えない＝掛けると前の練習試合すべてに掛かる）。
        /// </summary>
        internal static int ExtraPressureFor(TournamentMatchContext? context)
            => context == null ? 0 : GameSession.Current.PendingMatchPressure;

        public PlayerMatchDetail Resolve(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled,
            TournamentMatchContext? context = null)
        {
            // 取材の後の最初の公式戦は自校側だけプレッシャー +1（issue #1467 P2）。練習試合（context なし）には掛けない（#3067）。
            // 学校の強さは格下の上振れ（issue #2185）が読む（裏試合と同じ School.Strength）。
            var mgrTeam = BuildManagerTeam(manager.Name)
                with { ExtraPressure = ExtraPressureFor(context), SchoolStrength = manager.Strength };
            var oppTeam = BuildOpponentTeam(opponent, AceRestContext.From(context, manager.Tier)) with { SchoolStrength = opponent.Strength };
            var (field, stadiumName, stadiumId) = Stadium(context, rng, manager.PrefectureId);
            var ctx = Rules.ApplyTo(
                new GameContext
                {
                    MercyRuleEnabled = mercyRuleEnabled, Field = field, StadiumName = stadiumName, StadiumId = stadiumId,
                    MatchSalt = GameSeed.LoadSalt,   // 読み直しごとに自校の試合の展開を変える（issue #1855。天候・風は塩の前に引く。Resolve と BeginLive で同じ値）
                    Weather = CurrentWeatherCoefficients(),   // Issue #803/#971: 試合日の月で引く気温モデルを実ゲームへ配線
                },
                CalendarYear());
            // 大会段階・最後の夏のプレッシャー加点（設計書02 §3.1・issue #1507）。Resolve と BeginLive で同じ値。練習試合（context なし）は加点なし。
            ctx = TournamentPressure.Apply(ctx, GameSession.Current.Kind, context);
            var (mgrRecovery, oppRecovery) = PitchRecoveryFor(context, ctx.PitchRecovery, manager, mgrTeam, opponent, oppTeam);
            var (mgrCarry, oppCarry) = PriorWeekPitchesFor(context, manager, mgrTeam, opponent, oppTeam);
            var managerIsAway = ManagerIsAway(manager, opponent);
            var matchRng = rng.Fork(2);
            // 注目試合の再生データ（issue #1580）: 開始前の乱数状態を控える。Fork は新しい乱数源＝控えても試合は変わらない。
            var replayState = (matchRng as Xoshiro256Random)?.CaptureState();
            var result = managerIsAway
                ? GameEngine.Play(mgrTeam, oppTeam, ctx, matchRng, mgrCarry, oppCarry,
                    awayPitchRecovery: mgrRecovery, homePitchRecovery: oppRecovery)
                : GameEngine.Play(oppTeam, mgrTeam, ctx, matchRng, oppCarry, mgrCarry,
                    awayPitchRecovery: oppRecovery, homePitchRecovery: mgrRecovery);
            if (replayState != null)
            {
                var inputs = managerIsAway
                    ? new MatchReplayInputs(mgrTeam, oppTeam, ctx, replayState, mgrRecovery, oppRecovery, mgrCarry, oppCarry,
                        System.Array.Empty<GameDecision>())
                    : new MatchReplayInputs(oppTeam, mgrTeam, ctx, replayState, oppRecovery, mgrRecovery, oppCarry, mgrCarry,
                        System.Array.Empty<GameDecision>());
                GameSession.Current.PendingReplay = new PendingOwnReplay(managerIsAway, opponent, inputs, null);
            }
            return new PlayerMatchDetail(result, ManagerIsAway: managerIsAway);
        }

        public PlayerMatchLive BeginLive(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled,
            TournamentMatchContext? context = null)
        {
            // Resolve と同一の teams＋同一Fork＋同一 mercyRuleEnabled+context で組む（相手＝校ID固定生成, rng.Fork(2)=試合）。
            // 唯一の差は観測ゲート（CaptureTimelines=観戦用タイムライン／CapturePitches=1球進行の供給口,
            // 設計書15 §8）。いずれも RNG 中立なので、全打席を進めた結果は Resolve のボックススコアと
            // 一致する＝観戦しても大会結果は変わらない。
            // 取材の後の最初の公式戦は自校側だけプレッシャー +1（issue #1467 P2）。練習試合（context なし）には掛けない（#3067）。
            // 学校の強さは格下の上振れ（issue #2185）が読む（裏試合と同じ School.Strength）。
            var mgrTeam = BuildManagerTeam(manager.Name)
                with { ExtraPressure = ExtraPressureFor(context), SchoolStrength = manager.Strength };
            var oppTeam = BuildOpponentTeam(opponent, AceRestContext.From(context, manager.Tier)) with { SchoolStrength = opponent.Strength };
            var (field, stadiumName, stadiumId) = Stadium(context, rng, manager.PrefectureId);
            var ctx = Rules.ApplyTo(
                new GameContext
                {
                    CaptureTimelines = true, CapturePitches = true,
                    // 自校の投手交代はプレイヤーの采配権にする（Resolve側＝観戦しない裏解決には付けない）。
                    PlayerControlsPitcherChanges = true,
                    MercyRuleEnabled = mercyRuleEnabled, Field = field, StadiumName = stadiumName, StadiumId = stadiumId,
                    MatchSalt = GameSeed.LoadSalt,   // 読み直しごとに自校の試合の展開を変える（issue #1855。天候・風は塩の前に引く。Resolve と BeginLive で同じ値）
                    Weather = CurrentWeatherCoefficients(),   // Issue #803/#971: 試合日の月で引く気温モデルを実ゲームへ配線
                },
                CalendarYear());
            // 大会段階・最後の夏のプレッシャー加点（設計書02 §3.1・issue #1507）。Resolve と BeginLive で同じ値。練習試合（context なし）は加点なし。
            ctx = TournamentPressure.Apply(ctx, GameSession.Current.Kind, context);
            var (mgrRecovery, oppRecovery) = PitchRecoveryFor(context, ctx.PitchRecovery, manager, mgrTeam, opponent, oppTeam);
            var (mgrCarry, oppCarry) = PriorWeekPitchesFor(context, manager, mgrTeam, opponent, oppTeam);
#if KOKOSIM_DEBUG || UNITY_EDITOR || DEVELOPMENT_BUILD
            // 大会フローの実試合にもデバッグHUDの観測を差し込む（設計書17 §5/§12.4, #95）。HUDが閉じていれば
            // AttachTo は恒等（Enabled==false→ctxをそのまま返す）＝観戦の有無で大会結果が変わらない契約
            // （このメソッド冒頭のコメント／Resolve との box score 一致）を壊さない。CaptureTrace は RNG 中立。
            // 裏処理（Resolve）には付けない＝コストゼロを維持する。
            ctx = Unity.Debugging.DebugTraceHub.AttachTo(ctx);
#endif
            var managerIsAway = ManagerIsAway(manager, opponent);
            var prog = managerIsAway
                ? new MatchProgression(mgrTeam, oppTeam, ctx, rng.Fork(2),
                    awayPitchRecovery: mgrRecovery, homePitchRecovery: oppRecovery,
                    awayPriorWeekPitches: mgrCarry, homePriorWeekPitches: oppCarry)
                : new MatchProgression(oppTeam, mgrTeam, ctx, rng.Fork(2),
                    awayPitchRecovery: oppRecovery, homePitchRecovery: mgrRecovery,
                    awayPriorWeekPitches: oppCarry, homePriorWeekPitches: mgrCarry);
            // 注目試合の再生データ（issue #1580）: 采配の決定列は終局で進行体から取る（ここでは進行体を覚えるだけ）。
            GameSession.Current.PendingReplay = new PendingOwnReplay(managerIsAway, opponent, null, prog);
            return new PlayerMatchLive(prog, ManagerIsAway: managerIsAway);
        }

        /// <summary>
        /// 試合間の回復モデル（設計書02 §1.1e-2, issue #41 本流配線）で調整済みの実効目安投球数を、
        /// 自校・相手校それぞれ<b>別の辞書</b>で求める（校をまたいだ Player 値等価の衝突を構造的に避ける。
        /// <see cref="PitchRecoveryLookup.ForMatch"/> 参照）。context が null（大会外・練習試合等）なら
        /// 両方とも空辞書＝GameEngine 側は素の目安投球数のまま（従来挙動と完全一致）。
        /// </summary>
        private static (IReadOnlyDictionary<Player, double> Manager, IReadOnlyDictionary<Player, double> Opponent)
            PitchRecoveryFor(
                TournamentMatchContext? context, PitchRecoveryCoefficients coeff,
                School manager, Team mgrTeam, School opponent, Team oppTeam)
            => PitchRecoveryLookup.ForMatch(
                context, coeff,
                PitchRecoveryLookup.AllPlayers(mgrTeam),
                p => PitcherLedgerKey.For(isManagerSchool: true, manager.Id, p.SourceId, p.UniformNumber),
                PitchRecoveryLookup.AllPlayers(oppTeam),
                p => PitcherLedgerKey.For(isManagerSchool: false, opponent.Id, p.SourceId, p.UniformNumber));

        /// <summary>
        /// 週間球数制限（設計書05 §1.3）の持ち越し球数を、自校・相手校それぞれ<b>別の辞書</b>で求める。
        /// キーの取り方は <see cref="PitchRecoveryFor"/> と<b>同じ <see cref="PitcherLedgerKey.For"/></b> を通す
        /// ＝台帳へ記録した側（TournamentRunner.RecordSide）と引き方が必ず一致する（OPEN-QUESTIONS Q26）。
        /// 窓の日数は上限値と同じ場所（<see cref="ModernRules.WeeklyPitchWindowDays"/>）から取る。
        /// context が null（大会外・練習試合等）なら両方とも空辞書＝持ち越しなし（従来挙動と完全一致）。
        /// </summary>
        private static (IReadOnlyDictionary<Player, int> Manager, IReadOnlyDictionary<Player, int> Opponent)
            PriorWeekPitchesFor(
                TournamentMatchContext? context,
                School manager, Team mgrTeam, School opponent, Team oppTeam)
            => PriorWeekPitchLookup.ForMatch(
                context, Rules.WeeklyPitchWindowDays,
                PitchRecoveryLookup.AllPlayers(mgrTeam),
                p => PitcherLedgerKey.For(isManagerSchool: true, manager.Id, p.SourceId, p.UniformNumber),
                PitchRecoveryLookup.AllPlayers(oppTeam),
                p => PitcherLedgerKey.For(isManagerSchool: false, opponent.Id, p.SourceId, p.UniformNumber));

        /// <summary>
        /// この対戦の自校先攻/後攻。対戦カード画面（<see cref="MatchPreview.MatchPreviewState"/>）も
        /// 同じ入口を通すことで、表示した先攻/後攻と実際の試合が必ず一致する契約を守る。
        /// </summary>
        public static bool ManagerIsAway(School manager, School opponent)
            => HomeAwayAssignment.ManagerIsAway(manager.Id, opponent.Id, GameClock.YearIndex, GameClock.Week);

        /// <summary>現代ルール（現状トグルなし・年代連動の既定値, 設計書05 §1.3）。DH判定と
        /// タイブレーク/球数制限の GameContext 反映（issue #252）の両方でこの1インスタンスを使う。</summary>
        private static readonly ModernRules Rules = new();

        /// <summary>専用の球場抽選ストリームid（設計書13。本編・継投等の乱数を汚さない＝Fork は親状態を進めない）。</summary>
        private const ulong StadiumStreamId = 13;

        /// <summary>
        /// いま戦っている大会の球場寸法＋球場名（練習試合は市営級の寸法・ID のみで名前は null。設計書13 §1・issue #803）。甲子園は固有球場、夏・秋の県大会は
        /// 汎用ティア（序盤=市営級／準決勝・決勝=県営級）、地区大会はその年の開催県の球場（issue #1860）、
        /// 割当の無い大会は既定で球場名は null（実体が無いので表示側で推測しない）。<b>Resolve と BeginLive が同じ値を使う</b>
        /// （観戦しても結果が変わらない契約）ので、両者ともこの1メソッドを通す。
        /// <see cref="MatchStadium.ForStadium(TournamentKind, int?, IRandomSource?)"/> を1回だけ呼ぶ
        /// （寸法用・名前用に2回呼ぶと Fork の乱数消費が二重になる）。
        /// </summary>
        private static (KokoSim.Engine.Match.Field.FieldGeometry Field, string? Name, string? Id) Stadium(
            TournamentMatchContext? context, IRandomSource rng, int prefectureId)
        {
            // 練習試合（context なし）は直前の大会に関係なく市営級。球場名だけ出さない（電光掲示板は空欄）。
            // ID は寸法と同じ球場のまま渡す（3D の土の色など絵が判定と食い違わないように・issue #2933）。
            var tournament = context != null;
            var stadium = StadiumFor(context?.RoundsRemaining, rng, prefectureId, tournament);
            return (stadium?.ToFieldGeometry() ?? new KokoSim.Engine.Match.Field.FieldGeometry(),
                tournament ? stadium?.Name : null, stadium?.Id);
        }

        /// <summary>
        /// 試合 rng（Resolve／BeginLive に渡るもの）から、その試合の球場を決める。実試合（<see cref="Stadium"/>）と
        /// 試合開始前の画面（次戦の試合 rng を覗いて渡す）が同じ球場を出すための単一の入口。Fork だけ＝rng を消費しない。
        /// </summary>
        public static KokoSim.Engine.Match.Field.Stadium? StadiumFor(int? roundsRemaining, IRandomSource rng, int prefectureId, bool tournament = true)
            => tournament
                ? MatchStadium.ForCurrentTournament(roundsRemaining, rng.Fork(StadiumStreamId), prefectureId)
                : MatchStadium.ForPractice(rng.Fork(StadiumStreamId));

        /// <summary>現在の暦年（<see cref="GameSession.Current"/> の YearIndex から換算）。</summary>
        private static int CalendarYear() => SeasonClock.SeasonBaseYear + (GameSession.Current.Year - 1);

        private static readonly SeasonCalendar Calendar = new SeasonCalendar();

        /// <summary>
        /// 自校の次の試合の暦月（Issue #971）。大会中は大会の実月日（<see cref="TournamentDate"/>・ホームの「9月18日 試合」と同じ
        /// 単一ソース）の次戦日、大会に紐付かない試合（練習試合等）は今週の暦月（<see cref="SeasonCalendar.DateOf"/>）。
        /// </summary>
        private static int MatchMonth()
        {
            var s = GameSession.Current;
            if (s.InTournament && !s.Runner.Finished)
                return s.DateOf(s.Kind, s.Runner.NextMatchDay).Month;
            return Calendar.DateOf(GameClock.Week).Month;
        }

        /// <summary>
        /// 次の試合の天気係数（Issue #803/#971）。<see cref="Resolve"/>/<see cref="BeginLive"/> が試合へ渡す値と
        /// 同一の入口＝ホーム画面の対戦カードが <c>ITournamentRunner.PeekNextMatchWeather</c> で覗く天気も、
        /// 必ずこの係数で引く（覗いた値と実際に試合へ適用される値が食い違わない）。
        /// </summary>
        public static WeatherCoefficients CurrentWeatherCoefficients() => WeatherModel.ForMonth(MatchMonth());

        /// <summary>
        /// 相手校ラインナップを「校ID＋年度」から決定論生成する。大会展望が同じ入口で同じチームを引くので、
        /// 展望で見た注目選手が実際の対戦相手としてそのまま出てくる（設計書06 §3.5b）。
        /// 渡された試合 rng には依存させない（＝大会の進行状況や観戦の有無で相手が変わらない）。
        /// Resolve / BeginLive の双方がこの1メソッドを使うことで、両者が同一チームになる契約を守る。
        /// 敵AI采配（設計書11）を注入し、代打・代走・守備固め・サイン・伝令を校の三層プロファイルに
        /// 応じて運用させる（Issue #40）。ブレイン自体は rng を消費しない＝チーム生成の決定論は不変。
        /// 打順の能力ベース編成＋DH使用判断（issue #54）は StrengthTeamFactory 側（校ID＋年度の決定論）
        /// で完結済み。ここではその上に調子（Condition）ベースの並べ替え（issue #48）だけを重ねる。
        /// 判断可否の乱数は校ID＋年度から Fork した専用ストリーム（試合 rng とは独立）＝この並べ替えも
        /// 校ID＋年度だけで決定論的に決まる。
        /// </summary>
        public static Team BuildOpponentTeam(School opponent) => BuildOpponentTeam(opponent, aceRest: null);

        /// <summary>
        /// 大会の次戦の文脈（<c>ITournamentRunner.PeekNextMatchContext</c>）付きの公開版（issue #2279）。試合開始前の画面
        /// （オーダー交換）が使う。<see cref="Resolve"/>/<see cref="BeginLive"/> と同じエース温存の判断（issue #42）を通すので、
        /// 画面の相手の先発・打順が実際の試合と必ず一致する。<paramref name="context"/> が null（練習試合）ならエース先発。
        /// </summary>
        public static Team BuildOpponentTeam(School opponent, TournamentMatchContext context, Tier managerTier)
            => BuildOpponentTeam(opponent, AceRestContext.From(context, managerTier));

        /// <summary>
        /// <paramref name="aceRest"/> 付きの内部版。引数なしの公開版（日の先の大会展望など）は常時エース先発のまま＝
        /// 「展望の先発は当日と異なることがある」を許容する仕様（OPEN-QUESTIONS Q16 論点(c), 2026-07-21確定）。
        /// 試合開始前の画面（オーダー交換）は Q16 (c) の対象外で、文脈付きの公開版で実際と一致させる（issue #2279）。
        /// </summary>
        private static Team BuildOpponentTeam(School opponent, AceRestContext? aceRest)
        {
            var yearIndex = GameSession.Current.Year;
            var calendarYear = CalendarYear();
            // 永続ロスター（#80）から相手校チームを組む。使い捨て生成を廃し、秋に対戦した2年生が翌夏に成長して
            // 戻ってくる。展望（TournamentPreview）も同じ Rosters.TeamFor を通り実戦と一致する。
            var team = NationService.Rosters.TeamFor(opponent, yearIndex, Rules, calendarYear, aceRest);
            // 打順の並べ替え（調子）と投手枠・DH枠の引き直し（issue #352）は engine の単一入口で行う。
            // 裏試合（BackgroundMatchResolver）も同じ入口を通る＝同じ学校・同じ年度なら打順が一致する（issue #2988）。
            return EnemyAiFactory.PrepareTeam(
                team, EnemyAiFactory.BrainFor(opponent), opponent.Id, yearIndex, GameSeed.SeedMix);
        }

        /// <summary>
        /// 表示用の相手校チーム（issue #737）。<see cref="BuildOpponentTeam(School)"/> と同じチームを、
        /// 未生成の学校でもロスターを保存せずに組む（画面を開いたかで世界が変わらない）。ランク表示専用。
        /// </summary>
        public static Team PeekOpponentTeam(School opponent)
        {
            var yearIndex = GameSession.Current.Year;
            var team = NationService.Rosters.PeekTeamFor(opponent, yearIndex, Rules, CalendarYear());
            return EnemyAiFactory.PrepareTeam(
                team, EnemyAiFactory.BrainFor(opponent), opponent.Id, yearIndex, GameSeed.SeedMix);
        }

        /// <summary>
        /// 自校ラインナップを組む。試合開始前画面（対戦カード）も同じ入口を通し、
        /// 表示したスタメンと実際に出場するスタメンが必ず一致する契約を守る。
        /// </summary>
        public static Team BuildManagerTeam(string name)
        {
            var lineup = UsableLineup();
            // 週の球数上限に達した投手は先発できない（issue #2476・オーナー決定）。スタメン画面を通らない委任の試合でも、
            // スタメン画面が開いたときと同じ並び（上限の投手を外した初期の並び）で組む。
            if (StarterAtWeeklyLimit(lineup, name))
            {
                var fresh = new KokoSim.Unity.Lineup.LineupSettingState();
                if (fresh.CanConfirm) lineup = fresh.ToLineupSpec();
            }
            // 未設定＝スタメン画面を通らなかった場合は登録メンバー（背番号1〜20）だけの自動編成（issue #2960・確定前後で結束が変わらない）。
            var team = lineup != null
                ? RosterTeamBuilder.BuildFromLineup(lineup)
                : RosterTeamBuilder.BuildRegistered(RosterService.Active, name);
            // 伝令の効き目は監督の采配能力で変わる（設計書09 §3・issue #714）。チームの勢い（issue #863）は
            // 自校だけが持つ（相手校・AI校は Team.MomentumLevel の既定0のまま＝ここでは触らない）。
            team = team with
            {
                // 校名は呼び出し側が渡す表示名（issue #2348）。保存済みのスタメンが幹の校名を持っていても上書きする。
                Name = name,
                ManagerTacticalSense = ManagerService.TacticalSenseForAi,
                MomentumLevel = GameSession.Current.MomentumLevel,
                // バッテリーの積み重ね（設計書23 §2.3・issue #933）も自校だけが持つ（AI校は学年で近似）。
                BatteryInnings = GameSession.Current.BatteryInningsForMatch(),
                // 結束の上下（設計書23 §3.3・issue #934）も自校だけ（AI校は顔ぶれの土台だけ）。
                CohesionDelta = GameSession.Current.CohesionDelta,
                // 入部の条件（約束）の見張り（設計書04 §2.4）。公式戦だけ＝委任・裏解決の采配AIが約束を破らない。
                // 見張る約束が無ければ null（試合は従来と1ビットも変わらない）。練習試合は約束を数えないので付けない。
                PromiseGuard = ScoutPromiseTracker.InOfficialTournament
                    ? KokoSim.Engine.Season.ScoutPromiseJudge.GuardFor(
                        RosterService.Roster, GameSession.Current.Kind, ScoutPromiseTracker.NextMatchStamp())
                    : null,
            };
            // 士気（設計書02 §3・issue #1603）も自校だけ＝チーム状態（結束 U）。画面のチーム状態と同じ値を見る。
            // 結束は士気を読まないので、上の項目を載せたチームから引ける。AI校は null＝恒等。
            return team with { Morale = ChemistryDisplay.CohesionOf(team) };
        }

        /// <summary>
        /// 自校の部員のうち、次の公式戦で週の球数上限に達していて投げられない選手（部員ID。issue #2476）。試合の開始時に
        /// 渡す持ち越し球数（<see cref="PriorWeekPitchesFor"/>）と同じ台帳・同じ数え方で引く。
        /// 練習試合・大会の外・上限の無い年代では空。
        /// </summary>
        public static HashSet<int> PlayersAtWeeklyPitchLimit()
        {
            var gs = GameSession.Current;
            var limit = Rules.EffectiveWeeklyPitchLimit(CalendarYear());
            var next = gs.PendingMatchIsPractice || limit == int.MaxValue ? null : gs.Runner?.PeekNextMatchContext();
            var spent = new HashSet<int>();
            if (next?.Context.Ledger == null) return spent;
            foreach (var p in RosterService.Active)
            {
                var key = PitcherLedgerKey.For(isManagerSchool: true, next.Manager.Id, p.Id, p.UniformNumber);
                if (PriorWeekPitchLookup.PitchesOf(key, next.Context.Ledger, next.Context.MatchDay, Rules.WeeklyPitchWindowDays) >= limit)
                    spent.Add(p.Id);
            }
            return spent;
        }

        /// <summary>週の球数上限（警告の文に出す）。上限の無い年代は int.MaxValue。</summary>
        public static int WeeklyPitchLimit => Rules.EffectiveWeeklyPitchLimit(CalendarYear());

        /// <summary>週の球数上限を数える日数（当日を含む）。</summary>
        public static int WeeklyPitchWindowDays => Rules.WeeklyPitchWindowDays;

        private static bool StarterAtWeeklyLimit(KokoSim.Engine.Season.LineupSpec lineup, string name)
        {
            var spent = PlayersAtWeeklyPitchLimit();
            if (spent.Count == 0) return false;
            var team = lineup != null ? RosterTeamBuilder.BuildFromLineup(lineup) : RosterTeamBuilder.BuildRegistered(RosterService.Active, name);
            var starter = team.StartingPitcher ?? team.BattingOrder[team.PitcherSlot];
            return starter.SourceId is int id && spent.Contains(id);
        }

        /// <summary>
        /// 保存済みのスタメンのうち、今もそのまま使えるもの（issue #724）。確定の後に背番号を外した選手や
        /// 引退・卒業した選手が混ざっていたら null＝未設定と同じ扱いにする（ベンチ外を出場させない・例外で
        /// 画面を止めない）。スタメン画面は開くたびに前回スタメンから組み直すので、次の確定で元へ戻る。
        /// </summary>
        public static KokoSim.Engine.Season.LineupSpec UsableLineup()
        {
            var lineup = GameSession.Current.LineupForPendingMatch;
            return lineup != null && RosterTeamBuilder.IsStillRegistrable(lineup, RosterService.Active) ? lineup : null;
        }
    }
}
