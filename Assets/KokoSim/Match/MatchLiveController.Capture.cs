// 撮影ハーネス・デバッグ橋渡しが叩く「〜ForCapture」の口を MatchLiveController 本体から分けた置き場（issue #3028）。
// 本番の進行は MatchLiveController.cs。ここは本体の private 状態を読む窓だけで、動きは変えない。
// captures.yaml の window_calls から名前で呼ぶ口はここに残す。
using System.Collections.Generic;
using KokoSim.Engine.Match.AtBat;   // PlateAppearanceResult（打席パネルの色分け）
using KokoSim.Engine.Match.Broadcast;   // IntentionalWalkTelop（申告敬遠のテロップ）
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;   // PitcherGear（とばしていけ）
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation.Tournaments;   // ChampionExtra（優勝の号外）
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;   // BattingStatLine（打者の帯の通算）
using KokoSim.Unity.Components;   // 部品辞書（LineScorePanel / ScoreBug）
using KokoSim.Unity.Shell;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Match
{
    public sealed partial class MatchLiveController
    {
#if UNITY_EDITOR
        /// <summary>
        /// 【開発用・エディタ限定】デモ試合の乱数シードの差し替え口。1試合に出るプレーの取り合わせは
        /// シードで決まるので、録画ハーネスが「1試合で揃わなかった種類」を別の試合で拾い直すために使う。
        /// 既定 null＝<c>gameSeed</c> のまま＝従来と完全一致。
        /// </summary>
        public static ulong? GameSeedOverrideForCapture;

        /// <summary>
        /// 【開発用・エディタ限定】電光掲示板に出す風の差し替え口（issue #1810）。デモ試合には天気が無く風が引かれないので、
        /// 掲示板の風（強いときだけ出る）の絵を撮るときだけ風速[m/s]・向き[度]を与える。既定 null＝試合の風そのまま。
        /// </summary>
        public static double? WindSpeedOverrideForCapture, WindBearingDegOverrideForCapture;

        /// <summary>
        /// 【開発用・エディタ限定】デモ試合で監督が持つ側の差し替え口。バント・盗塁は**監督側の采配**なので、
        /// 監督側が塁に出ない試合では一度も撮れない（実測: 自校が3回で0-18のとき走者が出ずじまい）。
        /// 撮影ハーネスだけが強い側へ回って絵を作る。既定 null＝後攻(home)＝従来と完全一致。
        /// </summary>
        public static bool? ManagerIsAwayOverrideForCapture;

        /// <summary>
        /// 【開発用・エディタ限定】デモ試合で監督側の校IDを自校（<see cref="NationService.ManagerSchoolId"/>）にする口。
        /// デモは校IDを持たない＝両校とも「相手校」扱いになり、調子が全員推定表示になる。実試合と同じ
        /// 「自校＝真値・相手＝推定」の見え方を撮るときだけ真にする。既定 false＝従来と完全一致。
        /// </summary>
        public static bool ManagerSchoolIdForCapture;

        /// <summary>
        /// 【開発用・エディタ限定】デモ試合の自校（home）の組み方の差し替え口。デモは能力順の自動編成
        /// （<c>RosterTeamBuilder.Build</c>）で組むので**必ず非DH**になり、DH制でしか出ない操作
        /// （DH解除・DH下の投野交代）が絵にも一巡確認にも一度も出てこない（issue #452 の残件）。
        /// ハーネスだけが本番と同じ経路（スタメン設定→<c>LineupSpec</c>→<c>BuildFromLineup</c>）で組んだ
        /// チームを差す。既定 null＝従来と完全一致。
        /// </summary>
        public static System.Func<KokoSim.Engine.Match.Game.Team> HomeTeamOverrideForCapture;

        /// <summary>
        /// 【開発用・エディタ限定】デモ試合を <c>data/debug/scenarios.yaml</c> の場面から始める差し替え口（issue #647）。
        /// 場面ジャンプ（設計書17 §3.4）と同じ <c>ScenarioBuilder</c> で組み、シナリオの <c>force</c> を最初の打席へ予約する
        /// ＝撮りたい場面（ゲームセットの瞬間など）を確実に作る。"player" 側はデモの自校で解決する。既定 null＝従来と完全一致。
        /// </summary>
        public static string ScenarioIdForCapture;

        /// <summary>
        /// 【開発用・エディタ限定】<see cref="ScenarioIdForCapture"/> で始めた試合の最初の打席に予約する強制発動を、
        /// シナリオの <c>force</c> の代わりに使う（撮影レシピ <c>data/debug/captures.yaml</c> の <c>force</c>）。
        /// ForcedOutcome の enum 名。既定 null＝シナリオの指定どおり。
        /// </summary>
        public static string ForceOverrideForCapture;

        /// <summary>
        /// 【開発用・エディタ限定】デモ試合の球場の差し替え口（issue #1844）。デモは球場を持たず standard で描くので、
        /// 甲子園・神宮の観客の見え方を撮るときだけ球場ID（data/stadiums.yaml の id）を与える。既定 null＝従来と完全一致。
        /// </summary>
        public static string StadiumIdOverrideForCapture;

#endif
#if UNITY_EDITOR
#if UNITY_EDITOR
        /// <summary>撮影専用: true なら <see cref="StadiumIdOverrideForCapture"/> の球場の寸法（フェンス距離）でも描く（既定は寸法を替えない。issue #2921）。</summary>
        public static bool StadiumFieldForCapture;

#endif
#endif
#if UNITY_EDITOR
        /// <summary>
        /// 【開発用・エディタ限定】場面ジャンプで始めた試合の校名（先攻・後攻）。撮影レシピの <c>teams</c>。
        /// 既定 null＝engine の仮名（「遠征校(C)」など）とデモの校名のまま＝従来と完全一致。
        /// 指定すると掲示板（engine の Team.Name）と左右の打順表の校名が同じ名前になり、デモ用の控え
        /// （「代打 一郎」など）も足さない＝製品と同じ見た目で撮れる（ストアのスクショ用）。
        /// </summary>
        public static string AwayNameForCapture, HomeNameForCapture;

        /// <summary>
        /// 【開発用・エディタ限定】場面ジャンプで始めた試合の配色（<c>TeamColorProvider.Palette.ColorsFor</c> に渡す校ID）。
        /// 撮影レシピの <c>colors</c>。既定 null＝配色なし（デモの既定のユニフォーム）＝従来と完全一致。
        /// </summary>
        public static int? AwayColorIdForCapture, HomeColorIdForCapture;

        /// <summary>
        /// 【開発用・エディタ限定】配色のヘルメットだけ差し替える色（撮影レシピの <c>helmet</c>・issue #1620）。
        /// 校IDからの配色は帽子と同色のヘルメットしか作れないので、別色の見え方はこれで撮る。null＝差し替えない。
        /// </summary>
        public static KokoSim.Engine.Nation.RgbColor? AwayHelmetForCapture, HomeHelmetForCapture;

#endif
        /// <summary>
        /// 【開発用】伝令が効いていなくても「制球↑」「ミート↑」を出す（issue #1177 の見た目の撮影用。
        /// 撮影レシピ <c>calm-badge-1177</c> の overrides で立てる）。既定 false＝従来と完全一致。
        /// </summary>
        public static bool CalmBadgeForceForCapture;

        /// <summary>撮影専用: 観客の入りを試合の設定によらず決める（1=まばら・2=半分・3=満員）。既定 0＝試合の設定どおり。</summary>
        public static int CrowdForCapture;

        /// <summary>撮影専用（issue #1178）: 対決ビューの投手を左投手として立たせる。既定 false＝従来と完全一致。</summary>
        public static bool PitcherLeftForceForCapture;

        /// <summary>撮影用: この試合を決勝として扱う（1＝県大会・2＝全国大会）。0＝大会の側から渡された物のまま。</summary>
        public static int FinalForCapture;

        /// <summary>撮影用: 対決ビューの打者を左打者として立たせる。</summary>
        public static bool BatterLeftForCapture;

        /// <summary>撮影用: この試合を、負けたら3年生が引退する夏の大会として扱う。</summary>
        public static bool LastSummerForCapture;

        /// <summary>撮影用: 号外に載せる、これまでの優勝（0＝初めて・1＝2度目・2＝3連覇・3＝春夏連覇）。</summary>
        public static int PastForCapture;

#if UNITY_EDITOR
        /// <summary>撮影用: 見本の試合（<see cref="ChampionPaperSamples"/>）の号外を出す。<paramref name="layout"/>＝<see cref="ChampionLayout"/> の番号（100を足すと、割り付けがいちばん苦しい中身）。</summary>
        public void OpenPaperSampleForCapture(int layout)
        {
            if (_championPaper.IsOpen) _championPaper.Close();
            var (input, national) = ChampionPaperSamples.For((ChampionLayout)(layout % 100), longest: layout >= 100);
            if (PastForCapture > 0) (input, national) = (input with { Past = PastSample, Kind = KokoSim.Engine.Season.TournamentKind.SummerKoshien }, true);   // 主役の一面の色違い
            var page = ChampionExtra.Compose(input);
            if (page.Layout != (ChampionLayout)(layout % 100)) Debug.LogError("[優勝の号外] 見本 " + layout + " が " + page.Layout + " になった");
            if (_duelRig != null && _duelRig.Available && !_duelRig.WalkoffSceneActive)   // 紙の後ろに敷く輪も、本番と同じに
            {
                _duelRig.SetTeamColors(_managerIsAway ? _awayColors : _homeColors, _managerIsAway ? _homeColors : _awayColors);
                _duelRig.BeginChampionScene(20, true);
                for (int i = 0; i < 600 && !_duelRig.RingIsUp; i++) _duelRig.Tick(1f / 30f);
                _duelRig.RenderNow();
            }
            OpenPaper(page, input.Result, national);
        }
#endif

        /// <summary>撮影用: 号外が出ているか・「つぎへ」を押す。</summary>
        public bool ChampionPaperForCapture => _championPaper != null && _championPaper.IsOpen;
        public void NextFromPaperForCapture() => CloseChampionPaper();

        /// <summary>撮影用: 号外の主役の利き手を逆にして撮る。</summary>
        public static bool HeroMirroredForCapture;

        /// <summary>撮影用: 喜びの場面を待たずに、いますぐ号外を出す（自校が勝っていなければ何もしない）。</summary>
        public void OpenPaperForCapture()
        {
            if (!OwnTitleWon()) return;
            _championPending = _gameSetPending = false;
            OpenChampionPaper();
        }

        private static ChampionPast PastSample => PastForCapture switch
        {
            1 => new ChampionPast(1, 3, 0, false, true),
            2 => new ChampionPast(2, 1, 2, false, true),
            3 => new ChampionPast(0, 0, 0, true, true),
            _ => ChampionPast.None,
        };

        /// <summary>撮影用の決勝（<see cref="FinalForCapture"/>）に添える、大会の側の情報。いちばん長い校名を1つ混ぜる。</summary>
        private ChampionTitle.ExtraSource ExtraForCapture()
        {
            bool national = FinalForCapture == 2;
            return new ChampionTitle.ExtraSource
            {
                Kind = national ? KokoSim.Engine.Season.TournamentKind.SummerKoshien : KokoSim.Engine.Season.TournamentKind.Summer,
                OwnName = _managerIsAway ? awayName : homeName, OpponentName = _managerIsAway ? homeName : awayName,
                Past = PastSample,
                HomeArea = "神奈川", TournamentTitle = national ? "2028年 全国高等学校野球選手権大会" : "2028年 選手権神奈川大会",
#if UNITY_EDITOR
                Members = ChampionPaperSamples.Members,
#endif
                Area = "神奈川", KoshienAppearance = "初出場", Year = 2028, Month = national ? 8 : 7, Day = national ? 22 : 28,
                Road = new[]
                {
                    new ChampionRoadGame("1回戦", "多摩川台", 7, 1), new ChampionRoadGame("2回戦", "湘洋学園", 4, 2),
                    new ChampionRoadGame("3回戦", "いちき串木野中央", 5, 0), new ChampionRoadGame("4回戦", "三浦岬", 3, 2),
                    new ChampionRoadGame("準々決勝", "城山学院大付属", 6, 5), new ChampionRoadGame("準決勝", "秦野台", 2, 1),
                },
            };
        }

        /// <summary>撮影専用（issue #2591）: 守備の9人を全員左投げとして立たせる（左投げの走りの前後比較用）。既定 false＝従来と完全一致。</summary>
        public static bool FieldersLeftForceForCapture;

        /// <summary>撮影専用（issue #1827）: 投手の帯の登板順を上書きする（2桁の「10番手」など継投後の見た目の確認用）。既定 null＝従来と完全一致。</summary>
        public static int? ReliefOrderForCapture;

        /// <summary>撮影専用（issue #1178）: 監督の守備伝令を今送る（動揺が解けて渦巻きが消える絵）。<see cref="SendTimeout"/> と同じ流れ。</summary>
        public void DefenseTimeoutForCapture()
        {
            if (_prog == null) return;
            _prog.CallTimeout(_managerIsAway, null, ShownOffenseIsTop);
            _preStep = null;
            var snap = _prog.Snapshot();
            ApplyPitcherRattled(snap, _atBat?.IsTop ?? snap.OffenseIsTop);
        }

        /// <summary>【撮影ハーネス用】「以降を委任」を押す（issue #3009）。</summary>
        public void SkipToAiForCapture() => OnSkip();

        /// <summary>【撮影ハーネス用】タイムのメニューのボタンを、押したのと同じ通り道で押す（issue #3698）。</summary>
        public void PressPauseButtonForCapture(string name)
        {
            var button = _pauseModal?.Q<Button>(name);
            if (button == null) throw new System.InvalidOperationException($"タイムのメニューに {name} が無い");
            using var e = NavigationSubmitEvent.GetPooled();
            e.target = button;
            button.SendEvent(e);
        }

        /// <summary>【撮影ハーネス用】試合が終わったか。</summary>
        public bool MatchOverForCapture => _gameOver;

        /// <summary>【撮影ハーネス用】スキップの確認が出ているか。</summary>
        public bool SkipConfirmOpenForCapture => _pmSkipConfirm != null && _pmSkipConfirm.style.display == DisplayStyle.Flex;

        /// <summary>【撮影ハーネス用】終局処理が走った回数（1試合で1回のはず・issue #3009）。</summary>
        public int EndGameCallsForCapture { get; private set; }

        /// <summary>【撮影ハーネス用】サヨナラのテロップを出す予約があるか（高速・委任で終わったら出さない・issue #1176）。</summary>
        public bool SayonaraPendingForCapture => _sayonaraPending;

        /// <summary>
        /// 撮影専用（issue #1174/#1175）: 中断→伝令役を選んで送る（守備中なら守備伝令・攻撃中なら攻撃伝令）→再開、を画面の操作と同じ順で行う。
        /// <paramref name="messengerIndex"/>＝控えの添字（負＝記録員）。送れなかった（他の背景処理中・エンジンが先行中など）ら false。
        /// </summary>
        internal bool SendTimeoutViaMenuForCapture(int messengerIndex)
        {
            if (_prog == null || _gameOver || _paused) return false;
            if (BackgroundGameOp.Running || EngineAheadOfScreen) return false;
            OpenPauseMenu();
            SendTimeout(messengerIndex >= 0 ? messengerIndex : (int?)null);
            bool sent = _timeoutSentThisPause;
            OnResume();
            return sent;
        }

        /// <summary>
        /// 撮影専用（issue #1739）: 相手校が伝令を送ったことにする（攻守はいまの局面から）。エンジンの伝令（動揺解除・効果窓・印）を動かし、
        /// 采配AIの伝令を取り込むのと同じ予約・実況履歴の経路へ入れる。送れなかった（他の背景処理中・エンジンが先行中など）ら false。
        /// <paramref name="messengerIndex"/>＝控えの添字（負＝記録員）。
        /// </summary>
        internal bool SendOpponentTimeoutForCapture(int messengerIndex)
        {
            if (_prog == null || _gameOver) return false;
            if (BackgroundGameOp.Running || EngineAheadOfScreen) return false;
            bool oppIsAway = !_managerIsAway;
            var reserves = _prog.TimeoutMessengerCandidates(oppIsAway, ShownOffenseIsTop);
            var messenger = messengerIndex >= 0 && messengerIndex < reserves.Count ? reserves[messengerIndex] : null;
            var kind = _prog.CallTimeout(oppIsAway, messenger != null ? messengerIndex : (int?)null, ShownOffenseIsTop);
            if (kind == MatchProgression.PlayerTimeoutResult.Unavailable) return false;
            bool offense = kind == MatchProgression.PlayerTimeoutResult.Offense;
            var snap = _prog.Snapshot();
            ApplyPitcherRattled(snap, _atBat?.IsTop ?? snap.OffenseIsTop);
            var e = new KokoSim.Engine.Match.Game.TimeoutEvent(
                _atBat?.Inning ?? 1, _atBat?.IsTop ?? snap.OffenseIsTop, oppIsAway, offense, _prog.PlayLog.Count,
                messenger == null ? null : new KokoSim.Engine.Match.Game.SubstitutionPlayer(messenger.SourceId, messenger.UniformNumber, messenger.Name));
            PushFeedNote("☎ " + KokoSim.Engine.Match.Broadcast.TimeoutTelop.HistoryLine(e, oppIsAway ? _awayDisp : _homeDisp), e.PlateAppearance);
            if (!_fastMode) QueueTimeoutScene(e);
            return true;
        }

        private KokoSim.Engine.Match.Game.TimeoutEvent _timeoutBeforeStepForCapture;

        /// <summary>
        /// 撮影専用（issue #2521）: 次の1球を投げる歩で相手校の采配AIが伝令を送ったことにする（AIは打席の頭の歩の中で送る＝
        /// 初球の結果と同時に画面へ届く）。エンジンの伝令は動かさない＝見せ方の順序だけを撮る。
        /// </summary>
        public void OpponentTimeoutBeforeStepForCapture()
        {
            if (_prog == null || _atBat == null) return;
            bool oppIsAway = !_managerIsAway;
            _timeoutBeforeStepForCapture = new KokoSim.Engine.Match.Game.TimeoutEvent(
                _atBat.Inning, _atBat.IsTop, oppIsAway, _atBat.IsTop == oppIsAway, _prog.PlayLog.Count, null);
        }

        /// <summary>撮影専用（issue #1176）: サヨナラで喜ぶはずの人数（勝った側＝後攻のベンチ入り）。</summary>
        internal int WalkoffExpectedCountForCapture => _prog?.BenchEntryCount(teamIsAway: false) ?? -1;

        /// <summary>撮影専用（issue #1174）: 伝令の場面を流しているか。</summary>
        public bool TimeoutSceneOnForCapture => _timeoutSceneOn;

        /// <summary>撮影・検証用: 伝令の場面が流れていない（wait_until で明けるのを待つ）。</summary>
        public bool TimeoutSceneOffForCapture => !_timeoutSceneOn;

        /// <summary>撮影・検証用: 伝令の場面をクリックで飛ばしたのと同じ畳み方。</summary>
        public void SkipTimeoutSceneForCapture() => EndTimeoutScene();

        /// <summary>スクショ用: 試合開始/終了テロップを強制表示する（寿命管理は通常と同じ）。</summary>
        public bool ShowGameTelopForCapture(bool gameSet)
            => ShowTelopForCapture(() => ShowGameTelop(gameSet
                ? KokoSim.Unity.Match.Telops.GameTelopKind.GameSet : KokoSim.Unity.Match.Telops.GameTelopKind.PlayBall));

        /// <summary>デバッグ・スクショ用: タイブレークのテロップを出す（寿命管理は通常と同じ）。</summary>
        public bool ShowTieBreakTelopForCapture()
            => ShowTelopForCapture(() => ShowGameTelop(KokoSim.Unity.Match.Telops.GameTelopKind.TieBreak));

        /// <summary>デバッグ・スクショ用: サヨナラのテロップを出す（約3.2秒で消える）。</summary>
        public bool ShowSayonaraTelopForCapture() => ShowTelopForCapture(() => _sayonaraTelop?.Play());

        /// <summary>デバッグ・スクショ用: 申告敬遠のテロップを出す（約1.9秒で消える）。</summary>
        public bool ShowIbbTelopForCapture() => ShowTelopForCapture(ShowIbbTelop);

        /// <summary>
        /// スクショ用: 交代・負傷のテロップを、見本の中身で出す（本番と同じ列に積む＝動きと寿命は通常と同じ）。
        /// 0=投手交代／1=長い名前の代打／2=3人まとめて／3=9人まとめて／4=負傷。
        /// </summary>
        public bool ShowSubTelopForCapture(int sample)
        {
            KokoSim.Engine.Match.Game.SubstitutionPlayer P(int n, string name) => new(n, n, name);
            KokoSim.Engine.Match.Game.SubstitutionEntry E(KokoSim.Engine.Match.Game.SubstitutionEntryKind k, int order, int n, string name, string old, KokoSim.Engine.Match.Field.FieldPosition pos)
                => new(k, order, P(n, name), old == null ? null : P(n - 9, old), pos);
            var relief = E(KokoSim.Engine.Match.Game.SubstitutionEntryKind.Relief, 9, 10, "庄司 亮太", "遠藤 琉生", KokoSim.Engine.Match.Field.FieldPosition.Pitcher);
            var left = E(KokoSim.Engine.Match.Game.SubstitutionEntryKind.DefensiveSub, 5, 12, "越川 遥斗", "根来 瑛大", KokoSim.Engine.Match.Field.FieldPosition.LeftField);
            var right = E(KokoSim.Engine.Match.Game.SubstitutionEntryKind.PositionChange, 3, 8, "藤木 優希", null, KokoSim.Engine.Match.Field.FieldPosition.RightField);
            if (sample == 4)
            {
                _subTelopQueue.Enqueue(new KokoSim.Engine.Match.Broadcast.TelopCard(false, new[]
                {
                    new KokoSim.Engine.Match.Broadcast.TelopRow(MatchAilmentDisplay.InjuryHead, "", 5, "浅沼 琉惺", "", null) { Detail = "足首 捻挫（中度）" },
                }));
                return true;
            }
            var entries = new List<KokoSim.Engine.Match.Game.SubstitutionEntry>();
            if (sample == 0) entries.Add(relief);
            else if (sample == 1) entries.Add(E(KokoSim.Engine.Match.Game.SubstitutionEntryKind.PinchHit, 1, 14, "長宗我部 慎太郎", "佐々木 龍之介", KokoSim.Engine.Match.Field.FieldPosition.Pitcher));
            else
            {
                entries.Add(relief); entries.Add(left); entries.Add(right);
                if (sample == 3)
                    for (var i = 0; i < 6; i++)
                        entries.Add(E(KokoSim.Engine.Match.Game.SubstitutionEntryKind.DefensiveSub, i < 2 ? i + 1 : i + 2, 13 + i, i == 0 ? "長宗我部 慎太郎" : "沖 大智", "山下 陽",
                            (KokoSim.Engine.Match.Field.FieldPosition)((int)KokoSim.Engine.Match.Field.FieldPosition.Catcher + i)));
            }
            foreach (var card in KokoSim.Engine.Match.Broadcast.SubstitutionTelop.Build(new[] { new KokoSim.Engine.Match.Game.SubstitutionEvent(1, true, sample == 1, entries) }))
                _subTelopQueue.Enqueue(card);
            return true;
        }

        // 高速試合モード中は時計（Update）がテロップを動かさない＝出すと暗幕ごと凍る。本番と同じく高速では出さない。
        private bool ShowTelopForCapture(System.Action show)
        {
            if (_fastMode) return false;
            show();
            return true;
        }

        /// <summary>スクショ用: ホームランテロップ（約3.2秒の専用アニメ）を強制再生する（issue #1179）。</summary>
        public void ShowHomeRunTelopForCapture(double distanceM) => _homeRunTelop?.Play(distanceM);

        /// <summary>スクショ用: ホームランテロップを畳む。</summary>
        public void HideHomeRunTelopForCapture() => _homeRunTelop?.Hide();

        /// <summary>撮影ハーネス用（エディタ限定運用）: 対決ビューのトグルを外から叩く。</summary>
        internal void ToggleDuelViewForCapture() => OnToggleDuelView();

        /// <summary>撮影ハーネス用: 対決ビューが表示中か（打席送りで試合が替わるとリセットされるため確認用）。</summary>
        internal bool DuelViewOnForCapture => _duelOn;

        /// <summary>撮影ハーネス用: 対決ステージ（録画ハーネスがRTと診断値を直接読む）。</summary>
        internal DuelStageRig DuelRigForCapture => _duelRig;

        /// <summary>
        /// 撮影ハーネス用: 対決ビュー中のリリース間隔を差し替える（間合いの比較録画用。issue #353）。
        /// SerializeField の既定を変えずに1回の録画だけ別の間合いで回すための入口。
        /// </summary>
        internal void SetDuelPitchIntervalForCapture(float seconds)
        {
            if (seconds > 0f) duelPitchIntervalSeconds = seconds;
        }

        /// <summary>
        /// 撮影ハーネス用: 対決ステージを作り直す（着衣メッシュの差し替え比較=痩せ3段シート用。
        /// DuelTuning.UniformMeshOverrideForCapture を変えてから呼ぶ）。表示中なら新RTを結線し直す。
        /// </summary>
        internal void RebuildDuelRigForCapture()
        {
            _duelRig?.Dispose();
            _duelRig = NewDuelRig();
            if (_duelOn && _duelRig.Available && _duelImg != null)
            {
                _duelImg.Rig = _duelRig;
                _duelImg.Bind(_duelRig.Target);
            }
        }

        /// <summary>撮影ハーネス用: 現在ロード中の打席の再生を頭からやり直す（対決ビューの狙い撃ち撮影用）。</summary>
        internal void RestartCurrentPaForCapture()
        {
            if (_current == null) return;
            BeginPaFromSequence();
        }

        // ── 打球プレーの3D再生を外から覗く窓（打球処理の3D化 F9 の受け入れ用） ──
        /// <summary>打球再生の時計[秒]。俯瞰・3D・判定オーバーレイを同時に駆動している唯一の値。</summary>
        public double PlayClockForCapture => _t;

        /// <summary>3Dの守備ビューが走っているか。</summary>
        public bool FieldPlayActiveForCapture => FieldPlayActive;

        /// <summary>スクショ用: 守備ビューで再生中のプレー。打席途中のプレー（ファウル・盗塁・暴投/捕逸等）を
        /// 先に見て、無ければ打席の打球（<c>_current.Play</c>）。撮影の節目はこのプレーの時刻で解く。</summary>
        public PlaybackPlay PlayingForCapture =>
            _foulFieldPlay ?? _stealPlay ?? _batteryMissPlay ?? _squeezeRundownPlay ?? _dropThirdStrikePlay
            ?? _current?.Play;

        /// <summary>スクショ用: <see cref="PlayingForCapture"/> の再生を閉じる時計[秒]（この時刻を過ぎたコマで閉じる）。
        /// 打席途中のプレーはプレーの長さより手前で閉じる（<c>MidPaPlayEndTime</c>）ので、撮影の節目「end」は
        /// <c>play.Dur</c> でなくこちらで置く。</summary>
        public double PlayCloseAtForCapture =>
            (_foulFieldPlay != null ? _foulFieldEndAt
            : _stealPlay != null ? _stealEndAt
            : _batteryMissPlay != null ? _batteryMissEndAt
            : _squeezeRundownPlay != null ? _squeezeRundownEndAt
            : _dropThirdStrikePlay != null ? _dropThirdStrikeEndAt
            : _current?.Play != null ? PlayEndTime() : 0) + FinishGraceSeconds;

        /// <summary>
        /// 判定オーバーレイが**画面に出ているか**。
        /// ⚠ 「<c>JudgementAt</c> が値を返すか」ではなく<b>要素の表示状態</b>を見ること。
        /// F9 で壊れ得るのは探索ではなく<b>器の置き場所</b>（盤面の中に置いたままだと3Dでは隠れる）で、
        /// 純関数の側を見ても壊れていることが分からない。
        /// </summary>
        public bool JudgementVisibleForCapture =>
            _root?.Q<VisualElement>("judgement-call")?.resolvedStyle.display == DisplayStyle.Flex;

        /// <summary>判定オーバーレイの画像面（tl-call-xxx。出ていなければ空）。</summary>
        public string JudgementFaceForCapture =>
            JudgementVisibleForCapture ? (_view?.JudgementFaceForCapture ?? "") : "";

        /// <summary>【撮影ハーネス用】走者の小ダイヤ（issue #595）が今出ているか。</summary>
        public bool MiniDiamondVisibleForCapture =>
            _miniDiaHost != null && _miniDiaHost.resolvedStyle.display == DisplayStyle.Flex;

        /// <summary>【撮影ハーネス用】サヨナラの場面が動いているか（小ダイヤが消えることの確認用・issue #3009）。</summary>
        public bool WalkoffSceneActiveForCapture => _duelRig != null && _duelRig.WalkoffSceneActive;

        /// <summary>【撮影ハーネス用】小ダイヤと3Dの走者の突き合わせ（同じ時刻・同じ補間か）。</summary>
        public string MiniDiamondDiagForCapture =>
            _duelRig != null ? _duelRig.MiniDiamondDiagForCapture() : "(rig なし)";

        /// <summary>スクショ用: 1球采配ショートカットをクリックしたのと同じ状態にする（打撃側）。</summary>
        public void SelectPitchBattingForCapture(PitchBattingOverride? v)
        {
            _pitchBattingChoice = v;
            var id = v switch
            {
                PitchBattingOverride.ForceTake => "batting-take",
                PitchBattingOverride.Bunt => "batting-bunt",
                PitchBattingOverride.Squeeze => "batting-squeeze",
                PitchBattingOverride.SafetyBunt => "batting-safety",
                _ => null,
            };
            // 既定カード（任せ）は廃止＝解除は「点いているカードをもう一度押す」。null 指定は消灯だけ行う。
            if (id == null) _signPad?.ClearSelection("batting");
            else _signPad?.Select(id);   // OnSelect 経由で choice も入る（クリックと同経路。直接代入は保険）
        }

        /// <summary>スクショ用: 采配カードをホバー拡大の状態にする（実際のカーソルは要らない）。null で解除。</summary>
        public void SetTacticsHotForCapture(string id) => _signPad?.SetHotForCapture(id);

        /// <summary>スクショ用: 采配カードをIDで押す（クリックと同経路＝OnSelect も通る）。
        /// <see cref="SelectPitchBattingForCapture"/> が扱わない群（走塁・仕掛け）を押すのに使う。</summary>
        public void SelectSignForCapture(string id) => _signPad?.Select(id);

        /// <summary>
        /// 撮影用（issue #1473）: その采配カードがいまの局面で手札に出ていて押せるか。押せない札を黙って押すと
        /// 何も起きないまま撮れてしまうので、撮影レシピはこれで確かめてから押す。
        /// </summary>
        public bool TacticsCardSelectableForCapture(string id) => _signPad?.IsSelectableForCapture(id) ?? false;

        /// <summary>撮影用（issue #1473）: 「プレイボール」「ゲームセット」のテロップを掲げている最中か（撮影はこれが消えてから）。</summary>
        public bool GameTelopOnForCapture => _gameTelopOn;

        /// <summary>撮影・検証用: 申告敬遠のテロップが出ている間 true（issue #1856）。</summary>
        public bool IbbTelopOnForCapture => _ibbTelopOn;

        /// <summary>
        /// 撮影用（issue #1473）: いま止まっている采配窓の局面（回・表裏・アウト・カウント・塁・攻守）を1行で。
        /// 窓に入っていなければ null。撮った絵の局面を残し、「走者が居ない」等を絵と突き合わせる。
        /// </summary>
        public string WindowSituationForCapture => _atBat == null ? null
            : $"{_atBat.Inning}回{(_atBat.IsTop ? "表" : "裏")} {_atBat.Outs}死 {_atBat.Balls}-{_atBat.Strikes} "
              + $"塁[{(_atBat.BaseFirst ? "1" : "-")}{(_atBat.BaseSecond ? "2" : "-")}{(_atBat.BaseThird ? "3" : "-")}] "
              + $"球{_atBat.PitchNumberInPa} 自校={(_atBat.IsTop == _managerIsAway ? "攻撃" : "守備")}";

        /// <summary>スクショ用: 打席途中プレー（issue #485〜#488）を再生中なら種類名、そうでなければ null。
        /// 打球（<see cref="FieldPlayActiveForCapture"/>）とは別経路なので別の口で見る。</summary>
        public string MidPaPlayForCapture =>
            _stealPlay != null ? "steal"
            : _batteryMissPlay != null ? "battery-miss"
            : _foulFieldPlay != null ? "foul"
            : _squeezeRundownPlay != null ? "squeeze-rundown"
            : _dropThirdStrikePlay != null ? "drop-third"
            : null;

        /// <summary>スクショ用: 再生中の打席途中プレーの結果テキスト（盗塁成功/盗塁死/暴投・捕逸/振り逃げ）。
        /// 種類（<see cref="MidPaPlayForCapture"/>）だけでは盗塁の成否＝タッチアウトの有無が分からない。</summary>
        public string MidPaPlayResultForCapture =>
            _stealPlay?.Result
            ?? _batteryMissPlay?.Result ?? _squeezeRundownPlay?.Result ?? _dropThirdStrikePlay?.Result;

        /// <summary>スクショ用: 1球進行のいまの段（Idle/Window/Pitch/Play/Over）。
        /// 録画ハーネスが「打席が確定した瞬間」を段の縁で拾うのに使う。</summary>
        public string StageNameForCapture => _stage.ToString();

        /// <summary>スクショ用: 直前の球にバント・スクイズの指示が出ていたか（issue #490 の絵の検証用）。</summary>
        public bool BuntAttemptForCapture { get; private set; }

        /// <summary>スクショ用: クリック中断ポップアップを強制表示する（クリックと同経路）。</summary>
        public void OpenPauseMenuForCapture() => OpenPauseMenu();

        /// <summary>
        /// スクショ用: 1球進行そのものを凍らせる（中断ポップアップは出さない＝暗幕で絵を潰さない）。
        /// <see cref="CaptureMode"/> は自動進行ごと止めてしまい采配窓を再現できないので、
        /// 「実進行のまま任意のコマで止める」入口を別に用意する。
        /// </summary>
        public void FreezeLiveForCapture(bool on) => _paused = on;

        /// <summary>左右の投手の行を、いちばん長い名前（語彙の最長＝姓3字＋名3字と、姓3字＋名2字）・背番号2桁・球数3桁へ差し替える（issue #2394 の収まりの確認用）。</summary>
        public void LongPitcherRowsForCapture()
        {
            foreach (var host in new[] { _leftPitcher, _rightPitcher })
            {
                if (host == null || host.childCount == 0) continue;
                host.RemoveAt(0);
                host.Insert(0, PitcherRow(new LivePitcherToday(null, 20, host == _leftPitcher ? "長谷川　龍之介" : "佐々木　悠馬",
                    KokoSim.Engine.Players.Handedness.Right, 0, 0, 0, 0), 128, out _));
            }
        }

        /// <summary>撮影用（issue #1563）: 盤面クリックでタイムを開く操作そのもの（エンジンが画面より先にいれば投げ終わるまで待ってから開く）。</summary>
        public void ClickToPauseForCapture()
        {
            _paused = false;
            if (PauseMustWait) _pauseQueued = true;
            else OpenPauseMenu();
        }

        // ── 撮影レシピの expect(...) で確かめる状態（issue #2470 ほか。画面の経路は変えない） ──
        /// <summary>検証用: 中断ポップアップが開いているか。</summary>
        public bool PauseMenuOpenForCapture => _paused && _pauseModal != null && _pauseModal.style.display == DisplayStyle.Flex;

        /// <summary>検証用: タイムを予約して待っているか（<see cref="PauseMustWait"/>）。</summary>
        public bool PauseQueuedForCapture => _pauseQueued;

        /// <summary>検証用: 次の球を振りかぶりで先に解決して預かっているか。</summary>
        public bool EngineAheadForCapture => EngineAheadOfScreen;

        /// <summary>検証用: 打球・打席途中プレーを再生しているか。</summary>
        public bool PlaybackForCapture => _stage == LiveStage.Play;

        /// <summary>検証用: 投げた球を描いていて、まだ判定を出していないか。</summary>
        public bool PitchInFlightForCapture => _inPitchPhase && !_pitchCallDone && _pitchClock >= 0f && !EngineAheadOfScreen;

        /// <summary>検証用（issue #2927）: 振りかぶりから描いている球が、リリース待ちか。</summary>
        public bool WindupAwaitsReleaseForCapture => _pitchFirstPending;

        /// <summary>検証用: 判定を出し終え、次の振りかぶりに入る前の球間か（打席は続いている）。</summary>
        public bool PitchGapForCapture => InTacticsAcceptWindow() && !EngineAheadOfScreen && _atBatNext is { PitchNumberInPa: > 1 };

        /// <summary>検証用: 3ボールになった球を盤面へ映し終え、走者が居るまま次の球を待っているか。</summary>
        public bool ThreeBallGapForCapture => PitchGapForCapture && _pitchBoardShown && _atBatNext.Balls == 3
            && (_atBatNext.BaseFirst || _atBatNext.BaseSecond || _atBatNext.BaseThird);

        /// <summary>検証用: 盗塁・暴投・挟殺・振り逃げ・ファウルを再生しているか。</summary>
        public bool MidPaPlayingForCapture => MidPaPlayForCapture != null;

        /// <summary>検証用: いまの打席の結果が出たか（次の打席の窓で戻る）。</summary>
        public bool PlateAppearanceOverForCapture => _paConfirmed;

        /// <summary>検証用: 打者がバントの構えか。</summary>
        public bool BatterBuntingForCapture => _duelRig?.BatterBuntingForCapture ?? false;

        /// <summary>検証用: 申告敬遠を押せるか。</summary>
        public bool IntentionalWalkAvailableForCapture => IntentionalWalkAvailable;

        /// <summary>検証用: 点灯している速度ボタンの名前。</summary>
        public string SpeedLitForCapture
        {
            get
            {
                var lit = "";
                foreach (var sb in _speedButtons) if (sb.ClassListContains("chip-btn--on")) lit += (lit.Length > 0 ? "+" : "") + sb.name;
                return lit;
            }
        }

        /// <summary>検証用: 絵にし終えた打席数／試合の打席数。</summary>
        public string ShownPlateAppearancesForCapture => _prog == null ? "" : _displayedLogCount + "/" + _prog.PlayLog.Count;

        /// <summary>検証用: 次の1球へ押し込む予定の1手（打撃・サイン・盗塁・守備のサイン）。何も選んでいなければ none。</summary>
        public string PendingTacticsForCapture
        {
            get
            {
                var on = new List<string>();
                if (_pitchBattingChoice != null) on.Add(_pitchBattingChoice.ToString());
                if (_signChoice != null) on.Add(_signChoice.ToString());
                if (_stealChoice != null) on.Add("Steal");
                if (_defSignChoice != null) on.Add(_defSignChoice.ToString());
                return on.Count == 0 ? "none" : string.Join("+", on);
            }
        }

        /// <summary>検証用: いま高速試合モード中か（design-06 §3.4）。</summary>
        public bool FastModeForCapture => _fastMode;

        /// <summary>スクショ用（issue #1494）: 高速試合モードへ入る（速度ボタンの「高速」と同じ経路）。</summary>
        public void EnterFastModeForCapture() => SetFastMode(true);

        /// <summary>【撮影ハーネス用】高速試合モードを解いて通常の速度へ戻す。止めたままだと次の窓を取りに行けないので、先に止めを解く。</summary>
        public void ExitFastModeForCapture() { _paused = false; SetFastMode(false); }

        /// <summary>スクショ用（issue #2968）: 相手校の伝令を記録員で送る（高速中は速報の1行だけになる）。</summary>
        public void FastOpponentTimeoutForCapture() => SendOpponentTimeoutForCapture(-1);

        /// <summary>スクショ用（issue #1494）: 高速試合モードを半イニング <paramref name="halves"/> ぶん進める（采配窓で止めたままでも進む）。</summary>
        public void FastTickForCapture(int halves)
        {
            if (!_fastMode || _prog == null) return;
            for (var i = 0; i < halves && !_prog.IsFinished; i++) _prog.AdvanceUntilInningEnd();
            DrainSubstitutionEvents();   // 本番の TickFastMode と同じく、進めたあとに交代・伝令を速報へ取り込む
            SyncShownHalfToFastMode();
            PostFastModeBoard();
        }

        /// <summary>
        /// スクショ用: いま<b>打席の頭の采配窓</b>で止まっているか（まだ1球も投げていない＝設計書15 §8 の肝）。
        /// この状態で撮った絵が「打者を見てからサインを出せる」ことの証拠になる。
        /// </summary>
        public bool AtPaHeadWindowForCapture => _stage == LiveStage.Window && _atBat is { PitchNumberInPa: 1 };

        /// <summary>撮影用（issue #1563）: いま止まっている采配窓が「その打席の何球目」か（窓でなければ 0）と、その打者の名前。</summary>
        public int WindowPitchNumberForCapture => _atBat?.PitchNumberInPa ?? 0;

        /// <summary>撮影用: 次に投げる球が、その打席の何球目か（窓でも、打席の途中の球間でも）。</summary>
        public int NextPitchNumberForCapture => PitchGapForCapture ? _atBatNext.PitchNumberInPa : WindowPitchNumberForCapture;

        public string WindowBatterForCapture => _atBat?.BatterName;

        /// <summary>撮影用（issue #1563）: 1コマぶんの状態（描いている打席の球数・描画中の球・自校の伝令の残り）を1行で。</summary>
        public string FrameStateForCapture()
        {
            var pa = _current;
            return $"stage={_stage} paConfirmed={_paConfirmed} queue={_paQueue.Count} pitchIdx={_pitchIdx} inPitch={_inPitchPhase} ball={_pitchBallVisible} "
                 + $"result={(pa == null ? "-" : pa.Result.ToString())} seq={(pa?.PitchSeq?.Pitches.Count.ToString() ?? "-")} "
                 + $"timeoutsLeft(off/def)={_prog?.OffenseTimeoutsLeft(_managerIsAway)}/{_prog?.DefenseTimeoutsLeft(_managerIsAway)}";
        }

        /// <summary>スクショ用: いま采配窓で止まっているか（打席の途中＝球間を含む）。</summary>
        public bool AtWindowForCapture => _stage == LiveStage.Window;

        /// <summary>スクショ用: 投球フェーズ（振りかぶり〜判定〜次の窓の手前）か。対決ビューのまま撮るレシピの起点。</summary>
        public bool InPitchPhaseForCapture => _inPitchPhase;

        /// <summary>
        /// 診断用: いま一塁に走者が居るか（盗塁カード <c>run-steal</c> の <c>EnabledIf</c> と同じ条件）。
        /// 撮影ハーネスが「盗塁が撮れなかったのは走者が一度も一塁に居なかったからか、居たのに
        /// 出なかったのか」を切り分けるのに使う。カードは無効時に押しても黙って何も起きないので、
        /// この口が無いと失敗が絵にもログにも残らない（issue #489: 押し続けたのに撮れず原因不明だった）。
        /// </summary>
        public bool RunnerOnFirstForCapture => RunnerOnFirst;

        /// <summary>
        /// 【撮影ハーネス用】次の打席の結果を強制する（設計書17 §6.1・<c>ForcedOutcome</c>）。
        ///
        /// 稀プレーの絵を撮るのに「確率を上げて起きるまで待つ」必要は無い＝該当ゲートの抽選を
        /// 1.0 へ寄せて1打席で出す。強制した試合は <c>GameResult.HasForcedOutcomes</c> が立って
        /// digest・統計から自動的に外れるので、本番の帯には触れない。
        ///
        /// ⚠ 走塁系（盗塁・重盗）は<b>走者一塁・二塁空き・その打席の初球</b>でしか効かない
        /// （<c>GameEngine</c> の <c>ForcesStealAttempt</c> の分岐）。打席の頭で予約すること。
        /// </summary>
        public void ForceNextForCapture(KokoSim.Engine.Debugging.ForcedOutcome outcome)
            => _prog?.ForceNext(outcome);

        /// <summary>診断用: 采配カードが受付中か（issue #493）。false＝投手が次球の振りかぶりへ入り締め切っている。</summary>
        public bool TacticsAcceptingInputForCapture => _signPad?.IsAcceptingInputForCapture ?? true;

        /// <summary>診断用: 対決ビューの投手が次球の振りかぶりへ既に切り替わったか（issue #493）。</summary>
        public bool DuelHasCutToNextWindupForCapture => _duelRig?.HasCutToNextWindup ?? false;

        /// <summary>検査用: 投球フェーズで今の球の判定を出し終えたか。受付の区間（判定→次球の投手モーション開始）の頭の計測に使う（issue #2120）。</summary>
        internal bool PitchCallDoneForCapture => _inPitchPhase && _pitchCallDone;

        /// <summary>スクショ用: 現在のライブ観戦スナップショット（HUD/スタメン列の数値の元, issue #397）。</summary>
        public MatchLiveSnapshot SnapshotForCapture() => _prog?.Snapshot();

        /// <summary>スクショ用: 再生速度（待ち時間を詰める。画面の×N と同じ口）。</summary>
        public void SetSpeedForCapture(float speed) => _speed = speed;

        /// <summary>スクショ用: 次の打席を1つ解決してロードする（Update 非依存）。試合終了なら false。</summary>
        public bool AdvanceForCapture()
        {
            if (_gameOver) return false;
            ResolveAndReplayNext();
            return !_gameOver;
        }

        /// <summary>スクショ用（issue #716）: タイムを開いて「伝令を送る」を押した状態（伝令役の一覧）にする。</summary>
        internal void OpenMessengerPickerForCapture() { OpenPauseMenu(); OnSendTimeout(); }

        /// <summary>タイムのポップアップの今の ViewModel（撮影ハーネスが状態を書き換えて <see cref="RenderTimeoutForCapture"/> へ渡す）。</summary>
        internal TimeoutPopupModel TimeoutModelForCapture() => _prog == null ? null : BuildTimeoutModel();

        /// <summary>表示だけを差し替える（エンジンに触れない）。アウト・走者・伝令0回などの見え方の確認用。</summary>
        internal void RenderTimeoutForCapture(TimeoutPopupModel m) => _timeoutView?.Render(m);

        /// <summary>スクショ用（#3014 項目9）: タイムの対戦欄の打者・投手の名前を、いちばん長い「姓3字＋全角空白＋名3字」に差し替えて描き直す（空白の詰め方も View を通る）。</summary>
        internal void LongNamesForCapture()
        {
            var m = TimeoutModelForCapture();
            if (m == null) return;
            if (m.Batter != null) m.Batter.Name = "長谷川　龍之介";
            if (m.Pitcher != null) m.Pitcher.Name = "長谷川　龍之介";
            RenderTimeoutForCapture(m);
        }

        /// <summary>スクショ用: 能力ビューアを開く／閉じる／タブを切り替える（issue #602 の受け入れ絵）。以下 Scout 系はその一式。</summary>
        public void OpenScoutForCapture() { _paused = true; SetVisible(_pauseModal, true); _scoutPanel?.Open(); }

        public void CloseScoutForCapture() => _scoutPanel?.Close();

        /// <summary>選手能力の校のタブ（0＝自校・1＝相手）を切り替える（issue #3432）。</summary>
        public void SelectScoutTeamForCapture(int team) => _scoutPanel?.SelectTeamForCapture(team == 0);

        public void HoverScoutRowForCapture(int index) => _scoutPanel?.HoverRowForCapture(index);

        /// <summary>スクショ用（issue #1729）: 自校の部員を stride 人おきに故障させる（捻挫・軽度／疲労性炎症・中度を交互に）。交代パネルの怪我タグの確認用。</summary>
        public void InjureRosterForCapture(int stride)
        {
            if (stride <= 0) return;
            var roster = KokoSim.Unity.Shell.RosterService.Roster;
            for (var i = 0; i < roster.Count; i += stride)
            {
                var minor = (i / stride) % 2 == 0;
                roster[i].Injury = minor ? KokoSim.Engine.Players.InjurySeverity.Minor : KokoSim.Engine.Players.InjurySeverity.Moderate;
                roster[i].InjuryType = minor ? KokoSim.Engine.Players.InjuryType.Sprain : KokoSim.Engine.Players.InjuryType.Inflammation;
                roster[i].InjuryWeeksRemaining = minor ? 2 : 3;
            }
        }

        /// <summary>スクショ用（issue #3065）: いまの打者を1年生にして約束「代打を出さない」を持たせ、公式戦の最中にする。交代パネルの警告の確認用。</summary>
        public void PromiseNoPinchHitForCapture()
        {
            if (!KokoSim.Unity.Shell.ScoutPromiseTracker.InOfficialTournament)
                KokoSim.Unity.Shell.TournamentEntry.Enter(KokoSim.Engine.Season.TournamentKind.Summer);
            var opt = _prog.SubstitutionOptions(_managerIsAway, ShownOffenseIsTop);
            var id = opt.Lineup[opt.UpcomingBatterSlot].SourceId;
            foreach (var p in KokoSim.Unity.Shell.RosterService.Roster)
            {
                if (p.Id != id) continue;
                p.Grade = 1;   // この約束は1年目の夏・秋だけ
                p.Promise = KokoSim.Engine.Season.ScoutPromiseKind.NoPinchHitter;
                p.PromiseStatus = KokoSim.Engine.Season.ScoutPromiseStatus.Active;
            }
        }

        /// <summary>スクショ用: 選手交代モーダルを開く（局面に合う種別で開く）。</summary>
        public void OpenSubstitutionForCapture() => _subPanel?.Open();

        /// <summary>スクショ用: 自校が今「攻撃側」か（交代モーダルの出し分け確認用）。</summary>
        public bool ManagerOnOffenseForCapture
            => _prog != null && _prog.SubstitutionOptions(_managerIsAway, ShownOffenseIsTop).IsOffense;

        /// <summary>スクショ用: 予約した交代を確定して閉じる（issue #718 以降、✕／やめる は予約の取り消し）。</summary>
        public void CloseSubstitutionForCapture() => _subPanel?.CommitForCapture();

        /// <summary>スクショ用（issue #718）: 予約をまとめて取り消して閉じる（「全部やめる」）。</summary>
        public void CancelSubstitutionForCapture() => _subPanel?.CancelAllForCapture();

        /// <summary>スクショ用: 守備の割当枠を守備位置で選ぶ（issue #452 プレビュー撮影用）。</summary>
        public void PickSubstitutionSlotForCapture(KokoSim.Engine.Match.Field.FieldPosition pos) => _subPanel?.PickSlotForCapture(pos);

        /// <summary>スクショ用: 控え一覧の n 番目を選ぶ（行内プレビューを出す。issue #452）。</summary>
        public void PickSubstitutionCandidateForCapture(int index) => _subPanel?.PickCandidateForCapture(index);

        /// <summary>スクショ用: 交代パネルの「元の投手」で守備に残す位置を選ぶ（#2330）。</summary>
        public void PickSubstitutionStarterStayForCapture(KokoSim.Engine.Match.Field.FieldPosition pos) => _subPanel?.PickStarterStayForCapture(pos);

        /// <summary>スクショ用（issue #1728）: 控えの行にカーソルを乗せる／行から外す（隙間）／一覧の外へ出す。比較欄の右がホバーで替わるかの確認用。</summary>
        public void HoverSubstitutionCandidateForCapture(int index) => _subPanel?.HoverCandidateForCapture(index);

        public void HoverSubstitutionSlotForCapture(KokoSim.Engine.Match.Field.FieldPosition pos) => _subPanel?.HoverSlotForCapture(pos);

        public void LeaveSubstitutionCandidateRowForCapture(int index) => _subPanel?.LeaveCandidateRowForCapture(index);

        public void LeaveSubstitutionListForCapture() => _subPanel?.LeaveListForCapture();

        /// <summary>スクショ用: 投手が絡む比較の「投球／打撃・守備」トグルを切り替える。</summary>
        public void ToggleSubstitutionCmpViewForCapture() => _subPanel?.ToggleCmpFielderViewForCapture();

        /// <summary>スクショ用: いまDH制が生きているか（DH解除は不可逆＝前後の突き合わせに使う。issue #452）。</summary>
        public bool UsesDhForCapture => _subPanel != null && _subPanel.UsesDhForCapture;

        /// <summary>スクショ用: 指枠に居る選手（非DH＝null）。</summary>
        public KokoSim.Engine.Players.Player DhForCapture => _subPanel?.DhForCapture;

        /// <summary>スクショ用: 投手の打順スロット（DH制は -1＝打順外）。DH解除で打順へ入ったかの証拠。</summary>
        public int PitcherSlotForCapture => _subPanel?.PitcherSlotForCapture ?? -2;

        /// <summary>スクショ用: 現在の打順9人（交代反映済み）。退場した先発は打順から消えることで確かめる。</summary>
        public System.Collections.Generic.IReadOnlyList<KokoSim.Engine.Players.Player> LineupForCapture
            => _subPanel?.LineupForCapture ?? System.Array.Empty<KokoSim.Engine.Players.Player>();

        /// <summary>スクショ用: いまその守備位置に就いている選手（確定後の姿を engine から引き直す）。</summary>
        public KokoSim.Engine.Players.Player FielderForCapture(KokoSim.Engine.Match.Field.FieldPosition pos)
            => _subPanel?.FielderForCapture(pos);

        /// <summary>スクショ用: 残っている控えの人数（交代が成立したかの証拠）。</summary>
        public int BenchCountForCapture => _subPanel?.BenchCountForCapture ?? -1;

        /// <summary>スクショ用: 交代を確定する（ボタンと同じ経路。issue #452 の操作一巡確認用）。</summary>
        public void ApplySubstitutionForCapture() => _subPanel?.ApplyForCapture();

        /// <summary>スクショ用: 「確定済み N件」の札にカーソルを乗せる（issue #2585）。</summary>
        public void HoverSubstitutionQueueForCapture() => _subPanel?.HoverQueueForCapture();

        /// <summary>
        /// スクショ用: イニング間のスコア画面を強制的に出す。
        /// CaptureMode では実進行が半回をまたいでも自動では出さない（撮影を暗幕で潰さないため）ので、
        /// 撮りたいときだけこれで開く。<see cref="HideInningBreakForCapture"/> で閉じる。
        /// </summary>
        public void ShowInningBreakForCapture()
        {
            if (_inningBreak == null) return;
            // 最初の采配窓（まだ打席が1つも確定していない）でも出せる＝掲示板の風などを撮る用（issue #1810）。この場合は1回表を指す。
            var inning = _current == null ? 1 : _current.Inning;
            var isTop = _current == null || _current.IsTop;
            if (_ibCaption != null)
            {
                // 直前に終わった半回＝いまの打席のひとつ前。表裏を反転して見出しにする。
                var ended = _current != null && isTop ? inning - 1 : inning;
                if (ended < 1) ended = 1;
                _ibCaption.text = ended + "回" + (isTop ? "裏" : "表") + " 終了";
            }
            PostLineScore(inning, isTop, finished: false);
            SetVisible(_inningBreak, true);
        }

    }
}
