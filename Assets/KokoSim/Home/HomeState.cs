// ViewModel層（設計書06 §1: エンジン→ViewModel→UXML）。UnityEngine 非依存に保つ。
using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career.Draft;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Home
{
    public sealed class FeedItem
    {
        public string When = "今週";
        public string Text = "";
        public string Tag = "情報";   // 成長 / 警告 / 発見 / 情報
        /// <summary>毎週大量に出る定常の行（練習の能力+1）。フィードの枠が足りないときは先に押し出される。</summary>
        public bool Routine;
        /// <summary>押したときの飛び先（ScreenRouter の画面名。null＝押せない・issue #1474）。飛び先が一意に決まる通知だけに付ける。</summary>
        public string Screen;
        /// <summary>選手ひとりの通知なら、その選手（<see cref="KokoSim.Engine.Season.DevelopingPlayer.Id"/>）。選手の詳細で開く。-1＝無し。</summary>
        public int PlayerId = -1;
        /// <summary>記録の画面を、最後の試合が見えるところで開く（試合結果の通知用）。</summary>
        public bool LastMatch;
        /// <summary>積んだときの世代（<see cref="HomeState"/> の週送り・日送りごとに進む）。今の世代と違う行は「その週を過ぎた」ので欄から落とす（issue #2508）。</summary>
        public int Epoch;
    }

    public sealed class GradeChip
    {
        public string Grade = "D";   // S〜G
        public string Label = "";
    }

    /// <summary>故障者1名ぶんの表示行（設計書03 §3.5: 症状は常に可視）。</summary>
    public sealed class InjuredRow
    {
        public string Number = "—";
        public string Name = "";
        public string Site = "";       // 肩 / 肘 / 腰 / 膝 / 足首 / 手
        public string Type = "";       // 捻挫 / 肉離れ / 骨折 / 打撲 / 靭帯損傷 / 疲労性炎症（種類なしは空）
        public string Severity = "";   // 軽度 / 中度 / 重度
        public string Back = "";       // 復帰まで（例「あと 4 週」）
        public bool Severe;            // 重度＝警告色（UI原則②: 本当の警告だけ）
    }

    public sealed class GuidanceSlot
    {
        public string Name = "";
        public bool Empty;
    }

    /// <summary>週の目盛りの1マス（ホームの主役のカード・大会のない時期）。</summary>
    public sealed class CountdownTick
    {
        public bool Now;       // 今週（今月）＝白で塗る
        public bool Opening;   // 開幕の週（月）＝白の2px枠
        public string Label = "";
        public bool LabelStrong;   // 「今週」「開幕」は白の太字
    }

    public sealed class HomeView
    {
        public string HomeTeam = "桜丘";
        public string AwayTeam = "北都大付属";
        public string GameTag = "練習試合";
        /// <summary>天気の状態（マークの元）。試合の無い週・次戦未確定は null＝天気欄を出さない（issue #803/#1200）。</summary>
        public WeatherState? Weather;
        /// <summary>気温の数値部分（単位抜き）。<see cref="Weather"/> と同時にしか立たない。</summary>
        public string WeatherTempValue = "";
        /// <summary>気温の単位（"℃"・サンセリフ）。数字とは別 Label に割る（書体3役ルール）。</summary>
        public string WeatherTempUnit = "";

        public bool TournamentMode;   // 大会モード中は次戦カード/カウントダウンを大会仕様に切替える

        // 主役ヒーロー帯・通常週のカウントダウン（数字は f-num にするため単位と分割して持つ）。
        public string HeroBigValue = "";   // "15"（週数）／数字が無い状態は "開催中"
        public string HeroBigUnit = "";    // "週"／数字が無い状態は空

        // 主役のカード（大会期間）：試合までの日数・大会名・相手のランク・試合日。
        public string HeroDays = "";            // "2"／当日は "0"
        public string TournamentName = "";      // "2037年 秋季神奈川県地区予選（横浜北地区）"
        public string AwayRankGrade = "";       // 相手のランク（S〜G）。次戦が無いときは空
        public string AwayRankLabel = "ランク"; // ランクチップの前の見出し。他県と当たる大会は「茨城県・ランク」（issue #1848）
        public string MatchDay = "";            // "9月15日"／当日は "本日"
        // 主役のカード（大会のない時期）：見出し・大会名・開幕の週・週の目盛り。
        public string HeroCountdownLabel = "";  // "夏の大会まで"
        public string NextTournamentName = "";  // "夏予選（秋田大会）"
        public string OpeningLabel = "";        // "7月2週 開幕"
        public List<CountdownTick> Ticks = new List<CountdownTick>();

        public int GuidanceUsed;
        public int GuidanceTotal = 3;

        public List<InjuredRow> Injured = new List<InjuredRow>();
        public List<FeedItem> Feed = new List<FeedItem>();
        public List<GuidanceSlot> Guidance = new List<GuidanceSlot>();
    }

    /// <summary>
    /// ホーム画面の状態機械。純エンジンを駆動して「今週を進める」を実体化する。
    /// 週送りで練習→育成・怪我・イベントを回し、結果をフィードに流す（設計書06 §2: 通知フィード駆動）。
    ///
    /// 部員は全画面共有の <see cref="RosterService"/> を単一ソースにする（2026-07-21）。
    /// 以前はここだけ seed=42 で私物のロスターを再生成しており、週送りの成長が共有ロスターへ届かず
    /// 画面往復で消えていた（引退は GameClock 経由で共有側に起きるため、育てた選手と引退する選手が別物だった）。
    /// あわせて状態自体もセッション常駐（<see cref="Current"/>）にし、通知フィードが画面往復で消えないようにする。
    /// </summary>
    public sealed class HomeState
    {
        private readonly IRandomSource _rng;
        private readonly TrainingCoefficients _training = new TrainingCoefficients();
        private readonly InjuryCoefficients _injury = new InjuryCoefficients();
        private readonly SkillCoefficients _skills = new SkillCoefficients();
        private readonly InsightCoefficients _insight = new InsightCoefficients();
        private readonly GrowthEventCoefficients _growth = new GrowthEventCoefficients();
        private readonly SkillAcquisitionCoefficients _skillAcquisition = new SkillAcquisitionCoefficients();
        private readonly FormCoefficients _form = new FormCoefficients();
        private readonly List<FeedItem> _feed = new List<FeedItem>();
        /// <summary>通知フィードの世代。週送り・大会の日送りの頭で進める＝積んだ行は次に進めるまで「今週／本日」。</summary>
        private int _feedEpoch;

        /// <summary>今の世代で積まれた行だけ（その週を過ぎた行は欄から消える・issue #2508）。</summary>
        public static List<FeedItem> CurrentOnly(IEnumerable<FeedItem> items, int epoch)
            => items.Where(f => f.Epoch == epoch).ToList();

        /// <summary>テスト用: いまの世代。</summary>
        public int FeedEpoch => _feedEpoch;


        // 現在週/年度は全画面共有の GameClock、大会モードの進行は GameSession を単一ソースとする（画面ごとに持たない）。
        // 大会モードの構築（進行体・裏試合フルシム）は TournamentEntry（Shell）へ移した（issue #134）。

        private static HomeState _current;

        /// <summary>セッション常駐の実体（通知フィードが画面往復で消えないようにする）。</summary>
        public static HomeState Current => _current ?? (_current = new HomeState());

        /// <summary>「タイトルへ戻る」用の完全リセット（issue #509）。通知フィードはセーブ対象外の一時状態
        /// だが、次に始める新規ゲームへ前セッションの出来事を混ぜないためここで捨てる。次回 <see cref="Current"/>
        /// アクセスで新品を作り直す（通知欄は空。新規ゲームの確定だけが <see cref="PushNewTeamStartedFeed"/> で積む）。</summary>
        public static void Reset() => _current = null;

        /// <summary>週送りの対象＝全画面共有の在籍部員（引退者は含まない）。</summary>
        private static IReadOnlyList<DevelopingPlayer> Roster => RosterService.Active;

        // 週次抽選のストリームID（互いに独立＝どちらかの抽選回数が変わっても他方がずれない）。
        private const ulong InjuryStream = 0x1213_0000UL;
        private const ulong InsightStream = 0x1E51_0000UL;
        private const ulong PitcherTalentStream = 0x7A1E_0000UL;   // 投手の素質の見出し（issue #1523）
        private const ulong GrowthStream = 0x6110_0000UL;   // 選手成長イベント（issue #611）
        private const ulong FormStream = 0xF0F0_0000UL;     // 調子の週次の波（設計書02 §3.3）
        private const ulong SkillStream = 0x5C11_0000UL;    // 覚醒で有益スキル（issue #1471）

        /// <summary>
        /// 週次抽選の乱数ストリーム種（不変条件#2）。「その週ならいつ引いても同じ結果」になるよう、
        /// 経過状態でなく<b>暦</b>から作る。
        ///
        /// <para><b>大会日を混ぜるのが要点。</b>大会中は <see cref="KokoSim.Unity.Shell.GameClock.Week"/> が
        /// 進まず、進むのは <see cref="GameSession.TournamentDay"/> だけなので、年度・週だけを種にすると
        /// 大会をまたぐ練習週（夏の県予選で4〜6週ぶん）が毎回まったく同じ抽選を引く。
        /// 大会外は TournamentDay=0 で <c>day &lt;&lt; 40</c> が消えるため、
        /// 従来の <c>year*100 + week</c> と<b>1ビット一致</b>する＝挙動が変わるのは大会中だけ。</para>
        ///
        /// <para><b>母種を混ぜる</b>（issue #1228）: <c>_rng</c> は seed 42 固定で Fork しても状態が進まないので、
        /// 暦だけだと全プレイが同じ列になる。<see cref="KokoSim.Unity.Shell.GameSeed.SeedMix"/> を混ぜて
        /// プレイごとに変える（母種導入前のセーブは 0＝従来の列）。</para>
        ///
        /// <para>週は0..51、年度は現実的な上限（200年プレイでも200程度）なので
        /// <c>year*100 + week</c> は (年度,週) に対して単射で、40ビット上の大会日とも重ならない。</para>
        /// </summary>
        private static ulong WeeklyStream(ulong streamId)
        {
            var week = KokoSim.Unity.Shell.GameClock.Week;
            var year = KokoSim.Unity.Shell.GameClock.YearIndex;
            var day = GameSession.Current.SeedDay;
            return streamId ^ ((ulong)day << 40) ^ (ulong)(year * 100 + week) ^ KokoSim.Unity.Shell.GameSeed.SeedMix;
        }

        public HomeState(ulong seed = 42)
        {
            _rng = new Xoshiro256Random(seed);
        }

        /// <summary>
        /// 新規ゲームの確定で1回だけ、通知欄へ「新チームが始動した。」を積む（#3007）。コンストラクタでは積まない＝
        /// セーブの読み込み後に作られる新品へ、起きていない出来事が混ざっていた。
        /// </summary>
        public void PushNewTeamStartedFeed()
            => _feed.Add(new FeedItem { When = "先週", Text = "新チームが始動した。", Tag = "情報" });

        /// <summary>今週を進める: 全部員を1週練習させ→怪我の週次処理→共有週を進める。
        /// 大会開幕週の大会モード遷移は共通クロック <see cref="GameClock"/> の週入りフックへ集約した
        /// （issue #134: どのタブから進めても同じ地点で判定する）。開幕バナーは <see cref="BannerPending"/> を
        /// 見てホームが出す。</summary>
        public void AdvanceWeek() => KokoSim.Unity.Shell.GameClock.RunToEnd(AdvanceWeekSteps());

        /// <summary><see cref="AdvanceWeek"/> の手順版。重い節目の週は、これを <see cref="KokoSim.Unity.Shell.LoadingJob"/> に載せる
        /// ＝AI校の全校処理を待つ間もコマが回る（issue #3151・<see cref="KokoSim.Unity.Shell.GameClock.AdvanceSteps"/>）。</summary>
        public System.Collections.IEnumerator AdvanceWeekSteps()
        {
            _feedEpoch++;                               // 前の週の行は欄から落ちる（issue #2508）
            PruneFeed();
            KokoSim.Unity.Shell.EventService.BeginWeek();   // この週のノベル件数を数え直す（issue #610）
            KokoSim.Unity.Shell.ManagerService.EnsureYearStart();   // 年度の始めの監督の値（年度のまとめ・issue #3571）
            RunPracticeWeek(1.0);                       // 通常週の練習（効果1.0）
            // 練習効率の補正を1週ぶん減らす（issue #615・#2494）。**練習の直後・イベントの発火より前**＝
            // 「N週」と言われた週にちゃんとN回効く。発火のあとに減らすと、発火で足した補正が
            // まだ一度も使われないまま1週ぶん短くなる。
            KokoSim.Unity.Shell.TrainingBoostService.Tick();
            RunInjuryWeek();                            // 怪我の発生判定と回復（設計書03 §3.5）
            RunGrowthWeek();                            // 選手成長イベント（設計書03 §5.5）
            RunHiddenGrowthWordWeek();                  // 見えない能力の伸びの言葉（issue #2068）
            RunInsightWeek();                           // 気づき（設計書03 §5.6）
            RunPitcherTalentWeek();                     // 投手の素質の見出し（見立て→外部コーチ・issue #1523）
            // 共有週を進める（大会入り判定は EnterWeek に集約）
            for (var s = KokoSim.Unity.Shell.GameClock.AdvanceSteps(); s.MoveNext();) yield return s.Current;
            RunFormWeek();                              // 調子の週次の波（設計書02 §3.3）
            RunProspectFeed();                          // 入部予定者の確定/入部（設計書04 §2.1）
            RunSkillYearFeed();                         // 年度替わりの負スキル克服（issue #1471）
            RunPromiseFeed();                           // 入部の条件（約束）の決着（設計書04 §2.4）
            RunScoutContractHintFeed();                 // 一度も契約していない間の、契約の入口の案内（issue #1594）
            RunBigLossFeed();                           // 大敗からの学び（大敗した次の週・issue #3571）
            RunManagerGrowthFeed();                     // 監督成長の節目（設計書04 §1.1b）
            RunDraftFeed();                             // ドラフト候補入り・評価変化（設計書20 §5）
            RunKoshienFeed();                           // 観るだけの甲子園の決着（設計書05 §1.1a）
            RunTraitTalkWeek();                         // 成績から見える特徴の会話（ほかの会話が無い週だけ・issue #3672）
            PushFeed(NewspaperFeedItems());             // 敗退後に消化された県大会の決勝などの取りこぼし（設計書05 §1.4）
            RunEventWeek();                             // 週次イベントの発火（設計書03 §5）
            RunDraftResultFeed();                       // 指名結果の通知フィード（ドラフトの会話は確定時に1場面で積み済み・issue #1731）
        }

        /// <summary>
        /// 1週ぶんの練習が当たったあとの共通の締め（成長イベント・調子の波・練習効率補正の減算）。
        /// 大会中の日送りは共有週が進まないので、週送りとは別の入口になるが、練習が1週回るたびに
        /// 同じだけ回す（issue #1266）。週送りは Form を時計送りの後に引く都合で自前の並びを持つ。
        /// </summary>
        private void RunTournamentWeekTail(bool includeForm = true)
        {
            RunGrowthWeek();
            RunHiddenGrowthWordWeek();
            RunInsightWeek();
            RunPitcherTalentWeek();
            if (includeForm) RunFormWeek();
            KokoSim.Unity.Shell.TrainingBoostService.Tick();
        }

        /// <summary>
        /// 調子の週次の波（設計書02 §3.3）。平均回帰つきランダムウォーク（AR(1)・持ち越し0.75）で
        /// 数週間続く波を作る。
        ///
        /// <para>⚠ engine の <see cref="FormModel.NextWeeklyCondition"/> は Phase 1 からあったが
        /// <b>ヘッドレスシム（SeasonEngine）からしか呼ばれておらず</b>、実プレイでは
        /// <see cref="ProspectGenerator"/> が生成時に引いた初期値のまま<b>3年間まったく動かなかった</b>
        /// （動くのは試合後フィードバックの ±0.02〜0.05 だけ＝出た試合が少ないエースほど固まる）。
        /// #609/#611 と同じ「engine にモデルはあるが週送りへ繋がっていない」型の穴。</para>
        ///
        /// <para>乱数は専用ストリーム（<see cref="FormStream"/>）＝怪我・成長と同じ作法で、
        /// 他の抽選回数が変わってもここがずれない。AI校は (校ID, 年度) で毎季引き直す
        /// （<c>AiTeamBuilder</c>）ので従来どおり＝この修正は自校の部員だけに効く。</para>
        /// </summary>
        private void RunFormWeek()
        {
            var rng = _rng.Fork(WeeklyStream(FormStream));
            foreach (var p in Roster)
            {
                var before = p.ConditionValue;
                p.ConditionValue = FormModel.NextWeeklyCondition(before, rng, _form);
                WeeklyConditionReroll.Record(p, before);   // 読み直しで今週の波だけを引き直す材料（issue #1855）
            }
        }

        /// <summary>
        /// 観るだけの甲子園／センバツ（自校が出場していない年）が決着したら優勝校を通知フィードへ1行流す
        /// （設計書05 §1.1a）。自校が出場した年の結果は大会モードの後始末が出すので、ここは通らない。
        /// </summary>
        private void RunKoshienFeed()
        {
            var items = new List<FeedItem>();
            var champion = GameSession.Current.ConsumeKoshienResult();
            if (!string.IsNullOrEmpty(champion))
                items.Add(new FeedItem { When = "大会", Text = champion + " が全国制覇。", Tag = "情報", Screen = FeedLinks.Tournament });
            var senbatsuChampion = GameSession.Current.ConsumeSenbatsuResult();
            if (!string.IsNullOrEmpty(senbatsuChampion))
                items.Add(new FeedItem
                {
                    When = "大会",
                    Text = senbatsuChampion + " が" + KokoSim.Engine.Season.DisplayNames.Current.Senbatsu + "優勝。",
                    Tag = "情報",
                    Screen = FeedLinks.Tournament,
                });
            if (items.Count == 0) return;
            PushFeed(items);
        }

        /// <summary>
        /// 監督成長の節目（設計書04 §1.1b・issue #612）。engine は年度更新で発火一覧を返していたが
        /// <b>`LastGrowthNotices` を誰も読んでおらず</b>、甲子園に行っても名将に負けても画面には何も出なかった。
        ///
        /// <para>発火が複数あっても<b>ノベルは年に1本</b>にする（節目ごとに会話を積むとクリックだけ増える）。
        /// 会話は一番語る価値のある1件から選び、結果行には<b>そのイベントで動いた分だけ</b>を出す（issue #3571）。選ばれなかった節目と
        /// 1年分の伸び・部費の決算は、続けて出る年度のまとめの画面に並ぶ。</para>
        /// </summary>
        private void RunManagerGrowthFeed()
        {
            // 年度末に払えず切られた年契約を知らせる（issue #2482）。
            var cuts = KokoSim.Unity.Shell.ManagerService.DrainContractCuts();
            if (cuts.Count > 0)
            {
                var items = new List<FeedItem>();
                foreach (var cut in cuts)
                    items.Add(new FeedItem
                    {
                        When = "今週",
                        Text = cut.ToLevel <= 0
                            ? cut.Name + "は部費が足りず解約になりました"
                            : cut.Name + "は部費が足りず Lv" + cut.ToLevel + " に下がりました",
                        Tag = "警告",
                        Screen = FeedLinks.Management,
                    });
                PushFeed(items);
            }

            var drained = KokoSim.Unity.Shell.ManagerService.DrainGrowthNotices();
            if (drained.Count == 0) return;

            // 名伯楽の別れは「年に語るのは1件」の枠に入れず、必ず別の会話で語る（issue #1679）。
            var notices = new List<KokoSim.Engine.Career.ManagerGrowthNotice>();
            KokoSim.Engine.Career.ManagerGrowthNotice last = null;
            foreach (var n in drained)
            {
                if (n.Type == KokoSim.Engine.Career.ManagerGrowthEventType.MentorFarewell) last = n;
                else notices.Add(n);
            }
            if (notices.Count == 0)
            {
                PushMentorFarewell(last);
                return;
            }

            var lead = ManagerGrowthText.Lead(notices);
            var told = notices.Find(n => n.Type == lead);

            PushFeed(new List<FeedItem>
            {
                new FeedItem
                {
                    When = "今週",
                    Text = ManagerGrowthText.Feed(told),
                    Tag = "成長",
                    Screen = FeedLinks.Records,
                },
            });

            // 教え子の訪問（issue #1615）は、名鑑から選んだ訪ねてきた教え子を {player} に据える（名鑑が空なら engine が発火させない）。
            var subjectName = KokoSim.Unity.Shell.ManagerService.Manager.Name;
            if (lead == KokoSim.Engine.Career.ManagerGrowthEventType.ProObVisit)
            {
                var visitor = DraftService.History.PickVisitor(
                    new Xoshiro256Random(GameSeed.Master ^ (0xA6A8_0000UL ^ (ulong)GameClock.YearIndex)));
                if (visitor != null) subjectName = visitor.Name;
            }

            // 会話に出す中身（issue #1483）: 名将＝戦った名将の学校名・名伯楽＝付く年数。
            var extra = new Dictionary<string, string>();
            if (lead == KokoSim.Engine.Career.ManagerGrowthEventType.FamousRivalLesson)
                extra["rival"] = string.IsNullOrEmpty(KokoSim.Unity.Shell.ManagerService.LastPowerhouseName)
                    ? "名門校" : KokoSim.Unity.Shell.ManagerService.LastPowerhouseName;

            if (lead == KokoSim.Engine.Career.ManagerGrowthEventType.MentorCoach)
                extra["mentor_years"] = KokoSim.Unity.Shell.ManagerService.GrowthCoefficients.MentorYears.ToString();

            KokoSim.Unity.Shell.EventService.Push(
                ManagerGrowthText.EventId(lead),
                subjectName,
                ManagerGrowthText.Effect(told),
                0,
                extra);

            if (last != null) PushMentorFarewell(last);
        }

        /// <summary>
        /// 大敗からの学び（設計書04 §1.1b・issue #3571・オーナー決定 2026-12-31）。大敗した次の週に、その試合の記録から作った話をする。
        /// 会話は、いちばん悪かった分野ごとに分かれる。結果の行は、上がった指導力だけ。
        /// </summary>
        private void RunBigLossFeed()
        {
            if (KokoSim.Unity.Shell.ManagerService.TakeBigLoss() is not { } taken) return;
            var (story, notice) = taken;
            PushFeed(new List<FeedItem>
            {
                new FeedItem { When = "今週", Text = ManagerGrowthText.Feed(notice), Tag = "成長", Screen = FeedLinks.Records },
            });
            KokoSim.Unity.Shell.EventService.PushUncapped(
                ManagerGrowthText.BigLossEventId(story.Area), null, ManagerGrowthText.Effect(notice), 0,
                new Dictionary<string, string>
                {
                    ["loss_game"] = story.Game, ["loss_fact1"] = story.Fact1, ["loss_fact2"] = story.Fact2, ["loss_voice"] = story.Voice,
                    ["lesson"] = ManagerGrowthText.Lesson(story.Area),
                });
        }

        /// <summary>名伯楽が去る会話。結果行は、最後の年に付いていた分の伸び。</summary>
        private void PushMentorFarewell(KokoSim.Engine.Career.ManagerGrowthNotice n)
        {
            PushFeed(new List<FeedItem>
            {
                new FeedItem { When = "今週", Text = ManagerGrowthText.Feed(n), Tag = "成長", Screen = FeedLinks.Records },
            });
            KokoSim.Unity.Shell.EventService.PushUncapped(
                ManagerGrowthText.EventId(n.Type), KokoSim.Unity.Shell.ManagerService.Manager.Name, ManagerGrowthText.Effect(n));
        }

        /// <summary>今週の練習で伸ばせる項目の控え（<see cref="RunGrowthWeek"/> が成長の対象項目を絞るのに読む）。</summary>
        private HashSet<DevelopingPlayer> _trainableAtPractice = new HashSet<DevelopingPlayer>();

        /// <summary>
        /// 選手成長イベント（設計書03 §5.5・issue #611）。engine の <see cref="GrowthEventModel"/> は
        /// Phase 1 からあったが<b>ヘッドレスシム（SeasonEngine）からしか呼ばれておらず</b>、
        /// 実プレイでは覚醒もスランプも一度も起きていなかった。ここで週送りへ接続する。
        ///
        /// <para>乱数は専用ストリーム（<see cref="GrowthStream"/>）。怪我・気づきと同じ作法で
        /// <see cref="IRandomSource.Fork"/> するので、既に走っている抽選の乱数列はずれない。</para>
        ///
        /// <para>効果の適用は engine が済ませる。ここは提示だけ＝<b>数値は係数と実測から作る</b>
        /// （スランプ週数は適用後の <see cref="DevelopingPlayer.SlumpWeeks"/> をそのまま読む）。</para>
        /// </summary>
        private void RunGrowthWeek()
        {
            var rng = _rng.Fork(WeeklyStream(GrowthStream));
            var week = KokoSim.Unity.Shell.GameClock.Week;
            var notices = GrowthEventModel.Week(
                Roster, rng, _growth, p => KokoSim.Unity.Shell.TrainingWeek.TrainedFields(p, week, _trainableAtPractice.Contains(p)));
            if (notices.Count == 0) return;

            var items = new List<FeedItem>();
            foreach (var n in notices)
            {
                items.Add(new FeedItem
                {
                    When = "今週",
                    Text = GrowthEventText.Feed(n, _growth),
                    Tag = GrowthEventText.IsGood(n.Type) ? "成長" : "警告",
                    Screen = FeedLinks.Players, PlayerId = n.Player.Id,
                });
                PushGrowthEvent(n, _growth);
            }

            // 覚醒で有益スキル（issue #1471・設計書10 §3）。専用ストリーム＝成長イベントの乱数列は動かない。
            var skillRng = _rng.Fork(WeeklyStream(SkillStream));
            items.AddRange(SkillFeedItems(SkillAcquisitionModel.OnGrowthEvents(notices, skillRng, _skillAcquisition), "今週"));
            PushFeed(items);
        }

        /// <summary>
        /// 特殊能力の変化（issue #1471）を通知フィードの行にし、ノベルへも積む。効果は engine が適用済み＝ここは提示だけ。
        /// 行には選手の飛び先を付ける（#1474 の作法）。
        /// </summary>
        private static List<FeedItem> SkillFeedItems(IEnumerable<SkillChangeNotice> notices, string when)
        {
            var items = new List<FeedItem>();
            foreach (var n in notices)
            {
                var tag = KokoSim.Unity.Shell.SkillChangeText.Tag(n);
                items.Add(new FeedItem
                {
                    When = when,
                    Text = KokoSim.Unity.Shell.SkillChangeText.Feed(n),
                    Tag = tag,
                    Screen = FeedLinks.Players, PlayerId = n.Player.Id,
                });
                KokoSim.Unity.Shell.EventService.Push(
                    KokoSim.Unity.Shell.SkillChangeText.EventId(n), n.Player.Name,
                    KokoSim.Unity.Shell.SkillChangeText.Effect(n), n.Player.Id);
            }
            return items;
        }

        /// <summary>
        /// 撮影用（data/debug/screens.yaml の skill-change-1471）。部員の先頭3人に、気づきの開示・覚醒での習得・
        /// 克服を1件ずつ起こし、本番と同じ提示経路（<see cref="SkillFeedItems"/>）で通知フィードとノベルへ流す。
        /// 新設校は1年生だけ＝学年の克服も実戦の活躍も週送りでは待てないので、変化そのものはここで直接起こす。
        /// </summary>
        public void PresentSkillChangesForCapture()
        {
            var r = Roster;
            if (r.Count < 3) return;
            var notices = new List<SkillChangeNotice>();

            var revealed = r[0];
            if (revealed.Skills.Hidden.Count == 0)
                revealed.Skills = new SkillSet(revealed.Skills.Visible, new[] { Skill.SlowStarterBat });
            var hidden = revealed.Skills.Hidden.OrderBy(s => s).First();
            revealed.Skills = revealed.Skills.Reveal(hidden);
            notices.Add(new SkillChangeNotice(revealed, hidden, SkillChangeKind.Revealed, SkillChangeCause.Insight));

            var awakened = new GrowthNotice(r[1], GrowthEventType.Awakening, null) { Domain = GrowthDomain.Batting };
            notices.AddRange(SkillAcquisitionModel.OnGrowthEvents(new[] { awakened }, new Xoshiro256Random(1),
                new SkillAcquisitionCoefficients { AwakeningSkillProb = 1.0 }));

            var lazy = r[2];
            lazy.Skills = lazy.Skills.Remove(Skill.Lazy);
            notices.Add(new SkillChangeNotice(lazy, Skill.Lazy, SkillChangeKind.Overcome, SkillChangeCause.Grade));

            PushFeed(SkillFeedItems(notices, "今週"));
        }

        /// <summary>撮影用（screens.yaml の hover-skill-chips-2585）。全員に見える特殊能力を6つ付ける＝札が「他N」に畳まれる場面を作る。</summary>
        public void GiveManySkillsForCapture()
        {
            var many = new[] { Skill.SlowStarterBat, Skill.Streaky, Skill.Grinder, Skill.ClutchHitter, Skill.OppositeFieldHitter, Skill.TeamBatting };
            foreach (var p in Roster) p.Skills = new SkillSet(many, System.Array.Empty<Skill>());
        }

        /// <summary>
        /// 入部の条件（約束）の決着を通知フィードへ流す（設計書04 §2.4）。決着そのものは
        /// <see cref="KokoSim.Unity.Shell.ScoutPromiseTracker"/> が済ませており、ここは提示だけ。
        /// </summary>
        private void RunPromiseFeed()
        {
            FlushPromiseFeed();
        }

        /// <summary>
        /// 溜まった約束の決着の知らせをいまホームの通知欄へ移す。主将の指名・背番号の確定で決着した分は
        /// 次の週送りまで待たず、確定した直後に呼ぶ（知らせは静的な溜めでセーブに載らず、週を進めずに保存→読込すると
        /// 一度も出なかった・issue #3012）。取り出して空にするので週送りで二重には出ない。
        /// </summary>
        public void FlushPromiseFeed()
        {
            var items = PromiseFeedItems("今週");
            if (items.Count > 0) PushFeed(items);
        }

        /// <summary>
        /// スカウト網を一度も契約していない学校には夏の入口の強制イベントを出さない代わりに、
        /// 契約の入口（スカウト画面）があることを通知フィードに1行出す（issue #1594）。
        /// </summary>
        private void RunScoutContractHintFeed()
        {
            if (!KokoSim.Unity.Shell.ScoutService.ContractHintVisible) return;
            PushFeed(new List<FeedItem>
            {
                new FeedItem
                {
                    When = "今週",
                    Text = "スカウトと契約すると秋に候補が届く",
                    Tag = "発見",
                    Screen = FeedLinks.Scout,
                },
            });
        }

        private static List<FeedItem> PromiseFeedItems(string when)
        {
            var items = new List<FeedItem>();
            foreach (var o in KokoSim.Unity.Shell.ScoutPromiseTracker.DrainNotices())
                items.Add(PromiseFeedItem(o, when));
            return items;
        }

        /// <summary>約束の決着の1行。選手1人の通知＝その選手の詳細へ飛ぶ（#3067）。</summary>
        internal static FeedItem PromiseFeedItem(KokoSim.Engine.Season.ScoutPromiseOutcome o, string when) => new FeedItem
        {
            When = when,
            Text = KokoSim.Unity.Shell.ScoutPromiseTracker.FeedText(o),
            Tag = o.Kept ? "情報" : "警告",
            Screen = FeedLinks.Players, PlayerId = o.Player.Id,
        };

        /// <summary>大舞台で化けた・練習試合で掴んだ、の1行（本日）。選手1人の通知＝その選手の詳細へ飛ぶ（#3067）。</summary>
        internal static FeedItem GrowthFeedItem(GrowthNotice n, GrowthEventCoefficients c) => new FeedItem
        {
            When = "本日", Text = GrowthEventText.Feed(n, c), Tag = "成長", Screen = FeedLinks.Players, PlayerId = n.Player.Id,
        };

        /// <summary>
        /// 年度替わりの克服（issue #1471）を通知フィードへ流す。克服そのものは <see cref="KokoSim.Unity.Shell.RosterService.AdvanceYear"/>
        /// が済ませており、ここは提示だけ（入部の通知と同じ「遷移とUI提示の分離」）。
        /// </summary>
        private void RunSkillYearFeed()
        {
            var items = SkillFeedItems(KokoSim.Unity.Shell.RosterService.DrainSkillNotices(), "今週");
            if (items.Count > 0) PushFeed(items);
        }

        /// <summary>
        /// 大会の後始末で1週に入る（issue #2495）。時計を進め、入った週の固定イベント（卒業式・夏合宿など）だけを積む。
        /// 夏合宿を出さない年は、入った合宿週の結束の上乗せも取り戻し、見送り扱いにして費用・倍率を無くす。
        /// </summary>
        private void EnterWrapUpWeek(bool skipSummerCamp)
        {
            KokoSim.Unity.Shell.GameClock.Advance();
            if (skipSummerCamp && KokoSim.Unity.Shell.GameClock.Week == new KokoSim.Engine.Season.SeasonCalendar().SummerCampWeek)
                GameSession.Current.DecideCamp(winter: false, attend: false);
            var items = new List<FeedItem>();
            foreach (var text in KokoSim.Unity.Shell.EventService.RunFixedWeek(skipSummerCamp))
                items.Add(new FeedItem { When = "今週", Text = text, Tag = "情報" });
            if (items.Count > 0) PushFeed(items);
        }

        /// <summary>
        /// 週次イベント（設計書03 §5・issue #609）。<b>発火だけ</b>行い、ノベル画面での提示は
        /// <see cref="KokoSim.Unity.Shell.EventService"/> のキューに積んで画面側へ委ねる
        /// （大会開幕週・新チーム発足週は先にそちらのモーダルが出るので、取りこぼさないよう分離する）。
        ///
        /// <para><see cref="KokoSim.Unity.Shell.GameClock.Advance"/> の<b>後</b>に呼ぶ＝入った週のイベントを
        /// 出す。入学式（週0）の会話が「新入部員 N名」を語れるのは、合流が Advance の中で済んでいるため。</para>
        ///
        /// <para>提示を見逃してもフィードには必ず残す（後から何が起きたか追える）。</para>
        /// </summary>
        private void RunEventWeek()
        {
            var items = new List<FeedItem>();
            foreach (var text in KokoSim.Unity.Shell.EventService.RunWeek())
                items.Add(new FeedItem { When = "今週", Text = text, Tag = "情報" });
            if (items.Count > 0) PushFeed(items);
        }

        /// <summary>
        /// 入部予定者の開示演出（設計書04 §2.1・issue #587）。3月の確定と4月の入部を通知フィードへ流す。
        /// 遷移そのものは <see cref="KokoSim.Unity.Shell.GameClock"/> と
        /// <see cref="KokoSim.Unity.Shell.RosterService"/> が済ませており、ここは提示だけ
        /// （大会開幕バナーと同じ「遷移とUI提示の分離」）。フラグは流したら下ろす。
        /// </summary>
        private void RunProspectFeed()
        {
            var items = new List<FeedItem>();
            if (KokoSim.Unity.Shell.GameClock.ProspectConfirmed)
            {
                KokoSim.Unity.Shell.GameClock.ProspectConfirmed = false;
                var n = KokoSim.Unity.Shell.ProspectService.Current?.Count ?? 0;
                items.Add(new FeedItem
                {
                    When = "今週",
                    Text = "来春の入部予定者 " + n + "名 が決まった。スカウトの見立てが届いている。",
                    Tag = "発見",
                    Screen = FeedLinks.Scout,
                });
            }
            if (KokoSim.Unity.Shell.GameClock.RecruitListOpened)
            {
                KokoSim.Unity.Shell.GameClock.RecruitListOpened = false;
                var n = KokoSim.Unity.Shell.ScoutService.Current?.Candidates.Count ?? 0;
                items.Add(new FeedItem
                {
                    When = "今週",
                    Text = "スカウト候補 " + n + "名 のリストが届いた。枠は "
                           + KokoSim.Unity.Shell.ScoutService.Slots + "名。",
                    Tag = "発見",
                    Screen = FeedLinks.Scout,
                });
            }
            if (KokoSim.Unity.Shell.GameClock.RecruitsWon > 0)
            {
                var won = KokoSim.Unity.Shell.GameClock.RecruitsWon;
                KokoSim.Unity.Shell.GameClock.RecruitsWon = 0;
                items.Add(new FeedItem
                {
                    When = "今週",
                    Text = "口説いた候補 " + won + "名 が入部を決めた。",
                    Tag = "成長",
                    Screen = FeedLinks.Scout,
                });
            }
            if (KokoSim.Unity.Shell.GameClock.ProspectJoined)
            {
                KokoSim.Unity.Shell.GameClock.ProspectJoined = false;
                var n = KokoSim.Unity.Shell.ProspectService.Current?.Count ?? 0;
                items.Add(new FeedItem
                {
                    When = "今週",
                    Text = "新入生 " + n + "名 が入部した。能力が見えるようになった。",
                    Tag = "発見",
                    Screen = FeedLinks.Players,
                });
            }
            if (items.Count > 0) PushFeed(items);
        }

        /// <summary>
        /// ドラフトの通知フィード（設計書20 §5・issue #586）。候補入り／評価の増減は週次のバンド差分、
        /// 指名確定は10月最終週の結果から出す。判定そのものは
        /// <see cref="KokoSim.Unity.Shell.DraftService"/> が済ませており、ここは提示だけ。
        /// </summary>
        private void RunDraftFeed()
        {
            var items = new List<FeedItem>();

            foreach (var c in KokoSim.Unity.Shell.DraftService.DrainChanges())
            {
                if (c.Entered)
                {
                    items.Add(new FeedItem
                    {
                        When = "今週",
                        Text = c.Name + " がドラフト候補に挙がった（" + DraftRankBands.Label(c.To) + "）",
                        Tag = "発見",
                        Screen = FeedLinks.Players, PlayerId = c.PlayerId,
                    });
                    // 候補入りはノベルで見せる（issue #617）。名前が世に出た瞬間はキャリアの節目。
                    KokoSim.Unity.Shell.EventService.Push("draft_candidate", c.Name,
                        KokoSim.Unity.Shell.PresentedEffect.Good(
                            c.Name + " がドラフト候補に入った（" + DraftRankBands.Label(c.To) + "）！"),
                        c.PlayerId);
                    continue;
                }

                // 評価が上がった週は「スカウトが見に来た」として出す（issue #617）。
                // 評価が下がった週は出さない＝下降のたびにノベルを挟むと、通わせるほど話が重くなる。
                if (c.Improved)
                {
                    KokoSim.Unity.Shell.EventService.Push("draft_scout_visit", c.Name,
                        KokoSim.Unity.Shell.PresentedEffect.Good(
                            c.Name + " のドラフト評価が " + DraftRankBands.Label(c.From) + " → "
                            + DraftRankBands.Label(c.To) + " に上がった！"),
                        c.PlayerId);
                }
                // 圏外へ落ちたときは「圏外」ではなく、候補から外れたことを言い切る。
                var to = c.To == DraftRankBand.None ? "候補から外れた" : DraftRankBands.Label(c.To);
                items.Add(new FeedItem
                {
                    When = "今週",
                    Text = c.Name + " の評価が" + (c.Improved ? "上がった" : "下がった")
                           + "（" + DraftRankBands.Label(c.From) + "→" + to + "）",
                    Tag = c.Improved ? "成長" : "警告",
                    Screen = FeedLinks.Players, PlayerId = c.PlayerId,
                });
            }

            if (items.Count > 0) PushFeed(items);
        }

        /// <summary>
        /// 指名確定（10月4週目）の結果を通知フィードへ流す（1人1行・祝い金の行つき）。ドラフトの会話は指名の確定時に
        /// <see cref="KokoSim.Unity.Shell.DraftService"/> が1場面で積み済み（issue #1731）＝ここはフィードだけ。
        /// 週送り・大会の日送り・大会の後始末のどこで確定しても流せるよう、確定した結果が残っていれば流す。
        /// </summary>
        private void RunDraftResultFeed()
        {
            var items = new List<FeedItem>();

            var result = KokoSim.Unity.Shell.DraftService.LastNomination;
            if (result != null)
            {
                KokoSim.Unity.Shell.DraftService.LastNomination = null;
                foreach (var pick in result.Picks)
                {
                    items.Add(pick.Nominated
                        ? new FeedItem
                        {
                            When = "今週",
                            Text = pick.Name + " がドラフト" + pick.Round + "位指名！",
                            Tag = "発見",
                            Screen = FeedLinks.Players, PlayerId = pick.PlayerId,
                        }
                        : new FeedItem
                        {
                            When = "今週",
                            Text = pick.Name + " は指名されなかった。",
                            Tag = "情報",
                            Screen = FeedLinks.Players, PlayerId = pick.PlayerId,
                        });
                }

                // プロ入りOBの祝い金（設計書03 §5.1・issue #1469 O2）。部費は指名の確定時に入っている
                // （ManagerService.ApplyDraftNominations）。額は入れた値をそのまま書く。会話は指名の場面の結果の行に入っている。
                foreach (var d in KokoSim.Unity.Shell.DraftService.LastOBDonations)
                {
                    var amount = System.Math.Round(d.Amount).ToString("0");
                    items.Add(new FeedItem
                    {
                        When = "今週",
                        Text = d.Pick.Name + " のプロ入りでOB会から祝い金（部費 ＋" + amount + " 万）",
                        Tag = "情報",
                        Screen = FeedLinks.Players, PlayerId = d.Pick.PlayerId,
                    });
                }
                KokoSim.Unity.Shell.DraftService.LastOBDonations =
                    System.Array.Empty<(KokoSim.Engine.Career.Draft.DraftPick, double)>();
            }

            if (items.Count > 0) PushFeed(items);
        }

        /// <summary>開幕演出（バナー）を出す直前に「大会が開幕した」を通知フィードへ流す（設計書06 §2）。
        /// 大会モード遷移自体は <see cref="TournamentEntry"/> が行うため、フィード投入だけをここに残す。</summary>
        public void PushTournamentOpenFeed()
        {
            var items = new List<FeedItem>
            {
                new FeedItem { When = "本日", Text = GameSession.Current.Title + "が開幕した。", Tag = "情報", Screen = FeedLinks.Tournament },
            };
            // 展望で自校に印（◎○▲）が付いていれば、部員の反応を添えて1行足す（設計書06 §3.5b・issue #1476）。
            // 印は大会画面の展望と同じ組み立てから読む＝画面とずれない。
            var own = new KokoSim.Unity.Tournament.TournamentPreviewState().Build()?.Contenders.Find(c => c.IsManager);
            if (own != null)
                items.Add(new FeedItem { When = "本日", Text = MarkedFeedText(own), Tag = "発見", Screen = FeedLinks.Tournament });
            PushFeed(items);
        }

        /// <summary>自校に印が付いたときの1行（2026-11-23 オーナー選択: 事実＋部員の小さな反応。監督には語らせない）。</summary>
        internal static string MarkedFeedText(KokoSim.Unity.Tournament.TournamentPreviewState.ContenderRow own)
        {
            var mark = "「" + own.MarkSym + own.MarkLabel + "」";
            switch (own.MarkClass)
            {
                case "fav": return "新聞の展望で、" + own.Name + "が" + mark + "に挙がった。部員の顔が少し引きつっている。";
                case "cont": return "新聞の展望で、" + own.Name + "が" + mark + "に挙がった。マネージャーが切り抜きを作っている。";
                default: return "新聞の展望で、" + own.Name + "が" + mark + "扱いだ。「ダーク」の響きに部員が妙に喜んでいる。";
            }
        }

        /// <summary>1週ぶんの練習を適用する。extraMult は大会モード時の効果低下（&lt;1.0）に使う。
        /// 選手ごとの練習計画（<see cref="DevelopingPlayer.Plan"/>・null=お任せ）＋監督の分野別指導力・
        /// 性格・体質スキル・施設連動 budget を通す単一ソース <see cref="TrainingWeek.Apply"/> へ委譲する
        /// （issue #484: 固定7周期メニューの一律適用を廃止し、練習計画画面のプレビューと同じ入力・同じAPIへ束ねる）。</summary>
        private void RunPracticeWeek(double extraMult)
        {
            var week = KokoSim.Unity.Shell.GameClock.Week;
            // 練習の時点で練習できた選手を控える（成長イベントはこれを見る＝怪我の週次処理より前・issue #2530）。
            _trainableAtPractice = KokoSim.Unity.Shell.TrainingWeek.SnapshotTrainable(Roster, week);
            var newItems = new List<FeedItem>();
            // チーム状態（結束）の効き先④（issue #1601）: 週1回だけ求め、全部員へ同じ倍率を掛ける（自校だけ）。
            var cohesionMult = KokoSim.Unity.Shell.ChemistryDisplay.CurrentTrainingMultiplier();

            foreach (var p in Roster)
            {
                if (!KokoSim.Unity.Shell.TrainingWeek.CanTrain(p.Grade, week)) continue;
                var before = Snapshot(p);
                var mentalBefore = p.Mental;
                // 期間つきの練習効率補正（issue #615）。補正が無ければ 1.0＝従来と1ビット一致。
                var boost = KokoSim.Unity.Shell.TrainingBoostService.MultiplierFor(p.Id);
                KokoSim.Unity.Shell.TrainingWeek.Apply(p, week, extraMult * boost, Roster, cohesionMult);
                // 個別指導の効果3「信頼関係」（issue #702）: 練習で精神力が伸びるのは指名中だけ。
                // 1行で効いていることを見せる（新しい画面部品は作らない＝2026-10-31 監督決定）。
                var mentalGained = p.Mental - mentalBefore;
                if (mentalGained > 0)
                {
                    newItems.Add(new FeedItem
                    {
                        When = "今週",
                        Text = p.Name + " との信頼が深まった（精神力 +" + mentalGained + "）",
                        Tag = "成長",
                        Screen = FeedLinks.Players, PlayerId = p.Id,
                        Routine = true,
                    });
                }
                foreach (var k in AbilityKinds.All)
                {
                    // 弾道・選球眼は見えない能力＝数字の知らせは出さない（伸びは気づきで知らせる・issue #1914）。
                    if (AbilityKinds.IsHidden(k)) continue;
                    var gained = p.ShownLevel(k) - before[k];   // 球種ランクは土台＋鍛えた分の平均（issue #2067）
                    if (gained > 0)
                    {
                        newItems.Add(new FeedItem
                        {
                            When = "今週",
                            Text = p.Name + " の " + AbilityJp(k) + " が +" + gained,
                            Tag = "成長",
                            Screen = FeedLinks.Players, PlayerId = p.Id,
                            Routine = true,
                        });
                    }
                }
            }

            PushFeed(newItems);
        }

        /// <summary>
        /// 怪我の週次処理（設計書03 §3.5: 発生判定→回復進行）。SeasonEngine と同じ順序・同じ独立ストリームで回す。
        /// 発生・復帰はフィードへ流す（通知フィード駆動）。怪我中の選手は DevelopmentModel 側で練習が止まる。
        ///
        /// <para>乱数の種には<b>大会日も混ぜる</b>（<see cref="InsightStream"/> と同じ作法）。大会中は
        /// <see cref="KokoSim.Unity.Shell.GameClock.Week"/> が進まない（進むのは
        /// <see cref="GameSession.TournamentDay"/> だけ）ので、年度・週だけを種にすると大会をまたぐ
        /// 練習週で毎回まったく同じ抽選を引いてしまう（夏の県予選で4〜6週ぶん）。
        /// 大会外は TournamentDay=0 なので<b>従来と1ビット一致</b>＝直るのは大会中だけ。</para>
        /// </summary>
        private void RunInjuryWeek()
        {
            var rng = _rng.Fork(WeeklyStream(InjuryStream));
            var newItems = new List<FeedItem>();

            // 医務室（施設）の効果。発生率は WeeklyCheck へ倍率で、全治週は InjuryCoefficients の
            // MedicalRecoveryFactor（設計書04の備品用に空いていた口）へ載せる。医務室Lv0で 1.0＝従来一致。
            var facility = KokoSim.Unity.Shell.TrainingWeek.Effects;
            var injury = InjuryLabel.WithFacility(_injury, facility);

            foreach (var p in Roster)
            {
                if (p.Injury == InjurySeverity.None)
                {
                    if (!InjuryModel.WeeklyCheck(p, rng, injury, _skills, InjuryCatalog.Default,
                            facility.InjuryProbFactor)) continue;
                    newItems.Add(new FeedItem
                    {
                        When = "今週",
                        Text = p.Name + " が " + InjuryLabel.Diagnosis(p.InjuryType, p.InjurySite) + "（"
                               + InjuryLabel.Severity(p.Injury) + "・全治 "
                               + InjuryLabel.WeeksToFullRecovery(p) + " 週）",
                        Tag = "警告",
                        Screen = FeedLinks.Players, PlayerId = p.Id,
                    });
                    // ノベルで見せる（issue #610）。マネージャーの一言で故障名と全治週を言い切る
                    // （issue #695・2026-10-28）＝結果行は足さない。数字はフィードと同じ材料から作る。
                    KokoSim.Unity.Shell.EventService.Push("injury_occurred", p.Name, null, p.Id,
                        InjuryEventValues(p));
                }
                else
                {
                    InjuryModel.WeeklyRecover(p, injury, InjuryCatalog.Default);
                    if (p.Injury != InjurySeverity.None) continue;
                    newItems.Add(new FeedItem
                    {
                        When = "今週",
                        Text = p.Name + " が怪我から復帰した。",
                        Tag = "情報",
                        Screen = FeedLinks.Players, PlayerId = p.Id,
                    });
                    KokoSim.Unity.Shell.EventService.Push("injury_returned", p.Name,
                        KokoSim.Unity.Shell.PresentedEffect.Good(p.Name + " が全快、練習に合流した！"),
                        p.Id);
                }
            }

            PushFeed(newItems);
        }

        /// <summary>
        /// 覚醒・大舞台の会話を積む。見えない能力の言葉を含むときは週の件数上限を通さない（#3007）＝上限で落ちると
        /// 言葉がどこにも出ないのに、言葉にした印だけが今の値へ動いていた（練習試合の「掴んだ」と同じ・#2366）。
        /// </summary>
        private static void PushGrowthEvent(GrowthNotice n, GrowthEventCoefficients c)
        {
            var words = HiddenWordsOnEvent(n);
            var effect = GrowthEventText.Effect(n, c, words);
            if (words.Count > 0)
                KokoSim.Unity.Shell.EventService.PushUncapped(GrowthEventText.EventId(n), n.Player.Name, effect, n.Player.Id);
            else
                KokoSim.Unity.Shell.EventService.Push(GrowthEventText.EventId(n), n.Player.Name, effect, n.Player.Id);
        }

        /// <summary>覚醒・大舞台で見えない能力が上がったぶんの言葉（結果行に並べる）。言葉にした能力は印を今に置き直す（issue #2068）。</summary>
        private static IReadOnlyList<(HiddenGrowthKind Kind, HiddenGrowthSize Size)> HiddenWordsOnEvent(GrowthNotice n)
            => HiddenGrowthWordModel.OnEvent(n.Player, n.Gains, KokoSim.Unity.Shell.HiddenGrowthWordText.AbsoluteWeek, new InsightCoefficients());

        /// <summary>
        /// 見えない能力（選球眼・弾道・球威）の伸びの言葉（issue #2068）。「少し」は通知フィードの1行、「はっきり」はノベル＋結果行（フィードにも残す）。
        /// 判定は engine（<see cref="HiddenGrowthWordModel"/>）が持ち、乱数は引かない＝決定論・帯不変。育成眼で変わるのは気づく伸び幅だけで、言葉は常に正しい。
        /// </summary>
        private void RunHiddenGrowthWordWeek()
        {
            var notices = HiddenGrowthWordModel.Week(
                Roster, KokoSim.Unity.Shell.ManagerService.Manager.TalentEye,
                KokoSim.Unity.Shell.HiddenGrowthWordText.AbsoluteWeek, _insight);
            if (notices.Count == 0) return;

            var items = new List<FeedItem>();
            foreach (var n in notices)
            {
                var text = KokoSim.Unity.Shell.HiddenGrowthWordText.Feed(n);
                if (text.Length == 0) continue;   // 語彙を読めなかったときは何も出さない（進行は止めない）
                items.Add(new FeedItem
                {
                    When = "今週",
                    Text = text,
                    Tag = "成長",
                    Screen = FeedLinks.Players, PlayerId = n.Player.Id,
                });
                if (n.Novel)
                    KokoSim.Unity.Shell.EventService.Push(
                        KokoSim.Unity.Shell.HiddenGrowthWordText.EventId(n.Kind), n.Player.Name,
                        KokoSim.Unity.Shell.HiddenGrowthWordText.Effect(n), n.Player.Id);
            }
            PushFeed(items);
        }

        /// <summary>
        /// 成績から見える選手の特徴を、マネージャーや主将が話しかけて気づかせる（issue #3672・設計書03 §5.6b）。月に1回くらいまで。
        /// 選び方は engine（<see cref="TraitTalkModel"/>）が持ち、根拠は選手分析に出ている指標だけ。乱数は引かない。
        /// 大会中と、ほかの会話がある週には出さない（次の週に回る）。
        /// </summary>
        private void RunTraitTalkWeek()
        {
            var session = KokoSim.Unity.Shell.GameSession.Current; var games = session.Analytics.Games;
            if (games.Count == 0 || session.InTournament || !KokoSim.Unity.Shell.EventService.IsQuiet) return;
            var last = games[games.Count - 1].Header; var now = KokoSim.Unity.Shell.HiddenGrowthWordText.AbsoluteWeek;
            var n = TraitTalkModel.Pick(
                Roster, new KokoSim.Engine.Analytics.Metrics.MetricCalculator(session.Analytics, session.Stats), session.TraitTalks,
                KokoSim.Unity.Shell.GameClock.YearIndex, now, KokoSim.Unity.Shell.GameClock.AbsoluteWeekOf(last.Year, last.Week), new TraitTalkCoefficients());
            if (n == null) return;
            session.TraitTalks.Add(new TraitTalkRecord(n.Player.Id, n.Topic, KokoSim.Unity.Shell.GameClock.YearIndex, now));
            var id = TraitTalkModel.EventId(n.Topic); KokoSim.Unity.Shell.EventService.Push(id, n.Player.Name, null, n.Player.Id);
            var text = KokoSim.Unity.Shell.EventService.FeedTextOf(id, n.Player.Name);
            if (text.Length > 0) PushFeed(new List<FeedItem> { new FeedItem { When = "今週", Text = text, Tag = "発見", Screen = FeedLinks.Players, PlayerId = n.Player.Id } });
        }

        /// <summary>
        /// 気づきの週次処理（設計書03 §5.6）。監督の育成眼を通じて隠しパラメータの兆しを受動的に開示する。
        /// 変える状態は見立ての記録（性格・投手センス・成長タイプ・才能上限・故障耐性。選手画面に残る・issue #3455・#3465）と、
        /// 気づいた隠しスキルの開示（issue #1471・即開示）だけ。
        ///
        /// <para>備品「ビデオ・分析機材」（設計書04 §1.4a）が頻度と精度を上げる。未購入なら 1.0 / 0.0＝
        /// エンジンの既定と1ビット一致。</para>
        ///
        /// <para><b><see cref="InsightNotice.IsAccurate"/> はプレイヤーに見せない</b>（内部検証用）。
        /// 読み違えも同じ「〜かもしれない」の温度で出す＝当たっているか分からないことが気づきの価値。</para>
        ///
        /// <para>乱数は怪我と同じ作法（<see cref="WeeklyStream"/>）で独立ストリームを Fork して引く
        /// （不変条件#2）。怪我とは別のストリームIDにする＝どちらかの抽選回数が変わっても他方がずれない。</para>
        /// </summary>
        private void RunInsightWeek()
        {
            var rng = _rng.Fork(WeeklyStream(InsightStream));

            var gear = KokoSim.Unity.Shell.TrainingWeek.Effects;
            var notices = InsightModel.Week(
                Roster, KokoSim.Unity.Shell.ManagerService.Manager.TalentEye, rng, _insight,
                gear.InsightProbFactor, gear.InsightAccuracyAdd);
            if (notices.Count == 0) return;

            var newItems = new List<FeedItem>();
            foreach (var n in notices)
            {
                // タグ語彙は 成長 / 警告 / 発見 / 情報 の4つだけ（FeedItem の定義）。
                // 今の HomeDashboardController.BuildFeed は「警告」かどうかだけを見る（警告＝警告色・それ以外は同じ見た目）。
                // 新語を足しても色は変わらず札の文字が増えるだけなので、気づきは「発見」に載せる。
                newItems.Add(new FeedItem
                {
                    When = "今週",
                    Text = InsightText(n),
                    Tag = "発見",
                    Screen = FeedLinks.Players, PlayerId = n.Player.Id,
                });

                // 隠しスキルの開示（issue #1471・即開示）はノベルへも出す＝表に出た特殊能力は選手詳細のスキル欄に載る。
                if (n.Topic == InsightTopic.HiddenSkill && n.HiddenSkill is { } revealed)
                {
                    var change = new SkillChangeNotice(n.Player, revealed, SkillChangeKind.Revealed, SkillChangeCause.Insight);
                    KokoSim.Unity.Shell.EventService.Push(
                        KokoSim.Unity.Shell.SkillChangeText.EventId(change), n.Player.Name,
                        KokoSim.Unity.Shell.SkillChangeText.Effect(change), n.Player.Id);
                    continue;
                }

                // 成長タイプの見立てだけノベルへ昇格する（issue #614）。起用と我慢の判断に直結する
                // 一番重い気づきで、1行のフィードでは流れて消える。ほかの話題はフィードのまま
                // （全部ノベルにすると毎週クリックさせることになる）。
                if (n.Topic != InsightTopic.GrowthType) continue;
                KokoSim.Unity.Shell.EventService.Push("insight_growth_type", n.Player.Name,
                    // ★ 断定しない（設計書03 §5.6）。育成眼が低いと読み違える＝当たっているとは限らない。
                    // 成長タイプの分野別化（issue #866）: 「投手としては」「打撃は」のように分野を名指しする。
                    KokoSim.Unity.Shell.PresentedEffect.Good(
                        n.Player.Name + "は、" + GrowthFieldPhrase(n.GrowthField) + n.Domain + "型かもしれない"
                        + (n.ViaCoaching ? "（個別指導で見えてきた見立て）" : "（見立て）")),
                    n.Player.Id);
            }
            PushFeed(newItems);
        }

        /// <summary>
        /// 投手の素質の見出し（issue #1523）。隠しの投手センスと見える投手能力の差が大きい選手に、見立て→外部コーチの2段で起きる。
        /// 効果（見出しの段・才能上限）は engine が適用済み＝ここは提示だけ。出口はノベルの結果行と通知フィードだけで、
        /// 選手詳細には常時は出さない。乱数は専用ストリーム（気づき・怪我の抽選列はずれない）。
        /// </summary>
        private void RunPitcherTalentWeek()
        {
            var rng = _rng.Fork(WeeklyStream(PitcherTalentStream));
            var notices = PitcherTalentModel.Week(Roster, rng, _insight);
            if (notices.Count == 0) return;

            var items = new List<FeedItem>();
            foreach (var n in notices)
            {
                items.Add(new FeedItem
                {
                    When = "今週",
                    Text = KokoSim.Unity.Shell.PitcherTalentText.Feed(n),
                    Tag = KokoSim.Unity.Shell.PitcherTalentText.Tag(n),
                    Screen = FeedLinks.Players, PlayerId = n.Player.Id,
                });
                KokoSim.Unity.Shell.EventService.Push(
                    KokoSim.Unity.Shell.PitcherTalentText.EventId(n), n.Player.Name,
                    KokoSim.Unity.Shell.PitcherTalentText.Effect(n), n.Player.Id);
            }
            PushFeed(items);
        }

        /// <summary>
        /// 気づき1件の文言。断定しない温度で出す（設計書03 §5.6）。当たり外れは文面に出さない。
        /// </summary>
        public static string InsightText(InsightNotice n)
        {
            var text = InsightBody(n);
            // 個別指導の効果2「見極め」（issue #702）: 指名中の選手の気づきだと分かるように一言添える。
            return n.ViaCoaching ? text + "（個別指導で見えてきた）" : text;
        }

        private static string InsightBody(InsightNotice n)
        {
            var name = n.Player.Name;
            switch (n.Topic)
            {
                case InsightTopic.RecentGrowth:
                    return name + " は最近伸びてきているようだ。";
                case InsightTopic.Personality:
                    return name + " は " + n.Domain + " な性格かもしれない。";
                case InsightTopic.HiddenSkill:
                    // 即開示（issue #1471）＝断定してよい（正しく気づいたときだけ開示する）。
                    return n.HiddenSkill is { } hs
                        ? name + " の「" + KokoSim.Unity.Shell.SkillCatalogProvider.Name(hs) + "」に気づいた。"
                        : name + " について何か気づいた。";
                case InsightTopic.PitcherSense:
                    // 投手センスの見立て（issue #1472）。断定しない（読み違えもある）。選手画面の欄と同じ5段の言葉で言う。
                    return n.PitcherSenseReading is { } sense
                        ? name + "の投手センスは" + HiddenParameters.PitcherSenseName(sense) + "かもしれない。"
                        : name + " について何か気づいた。";
                case InsightTopic.Potential:
                    // 才能上限の見立て（issue #3465）。どのくらいの選手になれそうかを、選手画面の欄と同じ言葉で言う。
                    return n.PotentialReading is { } potential
                        ? name + "は、" + HiddenParameters.PotentialSentence(potential)
                        : name + " について何か気づいた。";
                case InsightTopic.InjuryResistance:
                    // 故障耐性の見立て（issue #3465）。選手画面の「強い・普通・弱い」と同じ段を言う。
                    return name + n.InjuryResistanceReading switch
                    {
                        InjuryResistanceLevel.Strong => " は体が強いかもしれない。",
                        InjuryResistanceLevel.Weak => " は体が弱く、けがをしやすいかもしれない。",
                        InjuryResistanceLevel.Normal => " の体の強さは普通くらいかもしれない。",
                        _ => " について何か気づいた。",
                    };
                case InsightTopic.AbilityGrowthAptitude:
                    // 能力ごとの伸びやすさ（issue #2066）。n.Domain に能力名。断定しない（読み違えもある）。
                    return name + "は" + n.Domain + "が伸びやすいかもしれない。";
                case InsightTopic.HighGrowthDomain:
                    return name + " は " + DomainJp(n.Domain) + " にまだ伸びる余地がありそうだ。";
                case InsightTopic.LowGrowthDomain:
                    return name + " の " + DomainJp(n.Domain) + " は伸びしろがないかもしれない。";
                case InsightTopic.GrowthType:
                    // 示唆されたタイプは n.Domain に入る（晩成とは限らない・issue #614）。
                    // 分野別化（issue #866）: n.GrowthField（pitching/batting/defense）で分野を名指しする。
                    return name + "は、" + GrowthFieldPhrase(n.GrowthField) + n.Domain + "型かもしれない。";
                default:
                    return name + " について何か気づいた。";
            }
        }

        /// <summary>
        /// 成長タイプの話題（issue #866・分野別化）で分野を名指しする言い回し。
        /// 「○○は、投手としては晩成型かもしれない」「○○は、打撃は早熟型かもしれない」の「、」以降の頭。
        /// </summary>
        private static string GrowthFieldPhrase(string field)
        {
            switch (field)
            {
                case "pitching": return "投手としては";
                case "batting": return "打撃は";
                case "defense": return "守備は";
                default: return "";
            }
        }

        /// <summary>成長分野の内部名（InsightModel.GrowthExtremes が返す3種）を日本語にする。</summary>
        private static string DomainJp(string domain)
        {
            switch (domain)
            {
                case "pitching": return "投球";
                case "batting": return "打撃";
                case "defense": return "守備";
                default: return domain;
            }
        }

        // ===== 大会モード（要件1〜7） =====

        public bool InTournament => GameSession.Current.InTournament;
        public bool BannerPending => GameSession.Current.BannerPending;
        public bool ReachedMatchDay => GameSession.Current.ReachedMatchDay;
        public bool TournamentFinished => GameSession.Current.Runner?.Finished ?? false;

        /// <summary>開幕の幕の上段（例「2028年　夏」）。</summary>
        public string BannerTop
        {
            get
            {
                var year = KokoSim.Unity.Shell.SeasonClock.TournamentCalendarYear(GameSession.Current.Kind, KokoSim.Unity.Shell.GameClock.YearIndex);
                // 地区予選は、名前のほうに「地区予選」とあるので季節だけにする。
                var season = GameSession.Current.Kind switch
                {
                    TournamentKind.AutumnDistrict => TournamentKindNames.Of(TournamentKind.Autumn),
                    TournamentKind.SpringDistrict => TournamentKindNames.Of(TournamentKind.Spring),
                    var kind => TournamentKindNames.Of(kind),
                };
                return year + "年　" + season;
            }
        }

        /// <summary>次戦ダイアログ用ラウンド名（例「２回戦」）。</summary>
        public string NextRoundLabel => GameSession.Current.Runner?.RoundName ?? "";

        /// <summary>次戦ダイアログ用の対戦表記（例「vs 享栄 [B]」）。</summary>
        public string NextVsLabel
        {
            get
            {
                var r = GameSession.Current.Runner;
                if (r == null || r.NextOpponent == null) return "";
                // ランクは試合前画面と同じ実ロスターの総合（issue #737。School.Tier は使わない）。
                return "vs " + r.NextOpponent.Name + " [" + OpponentRank.Of(r.NextOpponent) + "]";
            }
        }

        /// <summary>大会モードで1日進める。7日跨ぎで効果低下の練習1週を適用する（要件3・6）。</summary>
        public void AdvanceDay()
        {
            _feedEpoch++;                                   // 前の日の行は欄から落ちる（issue #2508）
            PruneFeed();
            var practiceDue = GameSession.Current.AdvanceDay();
            RunDraftResultFeed();   // この日にドラフトの指名が確定していれば通知フィードへ（issue #1731）
            if (!practiceDue) return;
            KokoSim.Unity.Shell.EventService.BeginWeek();   // 大会中も練習1週ごとにノベル件数を数え直す（issue #2505）
            RunPracticeWeek(_training.TournamentPracticeMult);
            RunInjuryWeek();
            RunTournamentWeekTail();
        }

        /// <summary>自校の次戦を自動消化する（要件7「はい」）。結果をフィード化する。</summary>
        public PlayerMatchOutcome PlayMatch()
        {
            var strength = PreMatchStrength();
            var o = GameSession.Current.PlayMatch();
            PushMatchFeed(o, strength);
            return o;
        }

        /// <summary>自校の次戦をライブ観戦で始める（試合開始フロー・観戦画面へ渡す進行体を得る）。</summary>
        public LivePlayerMatch BeginMatch() => GameSession.Current.BeginMatch();

        /// <summary>ライブ観戦した自校戦の終局結果を大会へ反映し、結果をフィード化する（PlayMatch と同じ通知）。</summary>
        public PlayerMatchOutcome CompleteMatch(KokoSim.Engine.Match.Game.GameResult result)
        {
            var strength = PreMatchStrength();
            var o = GameSession.Current.CompleteMatch(result);
            PushMatchFeed(o, strength);
            return o;
        }

        /// <summary>
        /// 試合前の両校の総合力（画面に出す点数）。勝ちの会話の格上/格下の振り分け（issue #1688）に使う。
        /// 試合の後は成長・調子で自校のロスターが動くので、結果を反映する前に控える。相手が引けなければ null（あっさり側へ倒す）。
        /// </summary>
        private static (int Own, int Opponent)? PreMatchStrength()
        {
            var opponent = GameSession.Current.Runner?.NextOpponent;
            if (opponent == null) return null;
            return (Tiers.DisplayPoints(TeamOverall.Of(RosterService.Active)),
                    Tiers.DisplayPoints(OpponentRank.ProfileOf(opponent).Overall));
        }

        /// <summary>大会名の頭の「2028年 」を外す（会話の中では今年の話とわかる）。</summary>
        internal static string TitleWithoutYear(string title)
        {
            var i = title.IndexOf("年 ", System.StringComparison.Ordinal);
            return i < 0 ? title : title.Substring(i + 2);
        }

        private void PushMatchFeed(PlayerMatchOutcome o, (int Own, int Opponent)? strength)
        {
            var verb = o.ManagerWon ? "○ 勝利" : "● 敗戦";
            var items = new List<FeedItem>
            {
                new FeedItem
                {
                    When = "本日",
                    Text = o.RoundName + " vs " + o.OpponentName + "　" + o.ManagerScore + "-" + o.OpponentScore + "　" + verb,
                    // 負けは終わった試合＝手を打つ警告ではない。大会の締めの敗退と同じく情報扱い（UI原則②・issue #1607）
                    Screen = FeedLinks.Records, LastMatch = true,
                    Tag = "情報",
                },
            };
            items.AddRange(NewspaperFeedItems());   // 地方大会新聞: このラウンドの他校の結果（設計書05 §1.4）
            items.AddRange(InjuryFeedItems());
            items.AddRange(BigStageFeedItems(_growth));
            var mvp = o.ManagerWon ? GameSession.Current.DrainMvpNotice() : null;   // 今日のMVP（issue #1745）
            if (mvp != null) items.Add(MvpFeedItem(mvp));
            items.AddRange(SkillFeedItems(GameSession.Current.DrainSkillNotices(), "本日"));   // 実戦経験（issue #1471）
            items.AddRange(MomentumFeedItems());
            items.AddRange(PromiseFeedItems("本日"));   // 入部の条件（約束）の決着（設計書04 §2.4）
            PushFeed(items);
            // 公式戦のあとはマネージャーがひとこと話す（issue #1633）。結果モーダルを閉じたあとに出る＝
            // 大会の締めの会話（DismissResult で積む）より前に並ぶ。保存できない局面で1回だけ積むのでロードで二重にならない。
            // 同じ週に複数試合ある大会でも会話が揃わないよう、日と得点を salt にする。
            // 勝ちは相手との力関係・大会の段階で大喜び/あっさりを分ける（issue #1688）。
            var eventId = !o.ManagerWon
                ? PostgameTalk.LossEventId
                : PostgameTalk.WinEventFor(
                    strength?.Own ?? 0, strength?.Opponent ?? int.MinValue, o.IsChampion, GameSession.Current.Kind);
            var salt = GameSession.Current.TournamentDay * 31 + o.ManagerScore * 7 + o.OpponentScore;
            var talkStart = KokoSim.Unity.Shell.EventService.Mark();
            // この試合で大会が終わり、順位で名声が上がったら、最後の行に出す（issue #3524）。
            var wrapUp = GameSession.Current.PendingTournamentWrapUp;
            KokoSim.Unity.Shell.EventService.PushUncapped(eventId, null,
                wrapUp?.PlacingFameLine == null ? null : KokoSim.Unity.Shell.PresentedEffect.Good(TitleWithoutYear(wrapUp.Title) + wrapUp.PlacingFameLine), salt);
            // 勝ちの会話の直後にMVPの会話を続ける（大会の締めの会話より前・issue #1745）。最終行にご褒美の中身。
            if (mvp != null)
            {
                var reward = MatchMvp.ResultLine(mvp);
                KokoSim.Unity.Shell.EventService.PushUncapped(
                    PostgameTalk.MvpEventId, mvp.Pick.Name,
                    reward == null ? null : KokoSim.Unity.Shell.PresentedEffect.Good(reward), salt,
                    new Dictionary<string, string> { { "mvp_deed", MatchMvp.Describe(mvp.Pick) } });
            }
            // 同じ週に先に溜まっていた会話（部員の会話など）より、試合後のひとことを先に開く（issue #1787）。
            KokoSim.Unity.Shell.EventService.MoveToFront(talkStart);
        }

        /// <summary>今日のMVPの通知フィード1行（ご褒美の中身つき）。</summary>
        private static FeedItem MvpFeedItem(MatchMvpResult mvp)
        {
            return new FeedItem
            {
                When = "本日",
                Text = MatchMvp.FeedLine(mvp),
                Screen = FeedLinks.Players, PlayerId = mvp.Pick.PlayerId,
            };
        }

        /// <summary>
        /// チームの勢い（issue #863）が上がった試合だけ通知する（維持・減衰は無音＝変化が起きたときだけ伝える）。
        /// 段階の見せ方は大会画面ヘッダのチップ（数値は出さない）と同じ方針＝ここも段階の数は出さない。
        /// </summary>
        private static List<FeedItem> MomentumFeedItems()
        {
            var items = new List<FeedItem>();
            foreach (var _ in GameSession.Current.DrainMomentumNotices())
                items.Add(new FeedItem { When = "本日", Text = "チームに勢いがついた。", Tag = "情報" });
            return items;
        }

        /// <summary>
        /// 練習試合の後の通知（掴んだ・怪我）をフィードとノベルへ流す。練習試合からホームへ戻ったときに呼ぶ。
        /// 掴んだ（issue #2354）の効果と怪我は engine が適用済み＝ここは提示だけ。無ければ何もしない。
        /// 公式戦の怪我は PushMatchFeed がその場で引き取る＝ここに残っているのは練習試合の分だけ（issue #2499）。
        /// </summary>
        public void PushPracticeMatchFeed()
        {
            var items = new List<FeedItem>();
            foreach (var n in GameSession.Current.DrainPracticeGraspNotices())
            {
                items.Add(GrowthFeedItem(n, _growth));
                // 週の上限で落とさない（能力だけ上がって会話が出ない、を避ける・issue #2366）。
                KokoSim.Unity.Shell.EventService.PushUncapped(
                    GrowthEventText.EventId(n), n.Player.Name, GrowthEventText.Effect(n, _growth, HiddenWordsOnEvent(n)), n.Player.Id);
            }
            items.AddRange(InjuryFeedItems());
            if (items.Count > 0) PushFeed(items);
        }

        /// <summary>
        /// 大舞台での化け（issue #694）を通知フィードとノベルへ流す。効果は engine が適用済み＝ここは提示だけ。
        /// </summary>
        private static List<FeedItem> BigStageFeedItems(GrowthEventCoefficients c)
        {
            var items = new List<FeedItem>();
            foreach (var n in GameSession.Current.DrainBigStageNotices())
            {
                items.Add(GrowthFeedItem(n, c));
                PushGrowthEvent(n, c);
            }
            return items;
        }

        /// <summary>
        /// 地方大会新聞（設計書05 §1.4・issue #1485）。自県の準決勝以降の結果・番狂わせ・怪物のうわさを1行ずつ流す。
        /// 材料は <see cref="KokoSim.Unity.Shell.NewspaperService"/> が貯めた裏試合＝読み取り専用で、試合結果・乱数には触れない。
        /// </summary>
        private static List<FeedItem> NewspaperFeedItems()
        {
            var items = new List<FeedItem>();
            foreach (var line in KokoSim.Unity.Shell.NewspaperService.Drain())
            {
                var news = line.Kind != KokoSim.Engine.Nation.Tournaments.NewspaperKind.Result;
                items.Add(new FeedItem
                {
                    When = "本日",
                    Text = line.Text,
                    Tag = news ? "発見" : "情報",
                    Screen = FeedLinks.Tournament,
                });
            }
            return items;
        }

        /// <summary>
        /// 試合中の受傷・押して出場の結果を通知フィードへ流す（設計書03 §3.5・設計書06 §3.1）。
        /// 文言はエンジンの結果（傷病名・部位・段階・全治週）をそのまま整形するだけ。
        /// </summary>
        private static List<FeedItem> InjuryFeedItems()
        {
            var items = new List<FeedItem>();
            foreach (var n in GameSession.Current.DrainInjuryNotices())
            {
                string text;
                switch (n.Kind)
                {
                    case MatchInjuryOutcomeKind.Occurred:
                        text = n.PlayerName + " が試合中に " + InjuryLabel.Diagnosis(n.Type, n.Site) + "（"
                               + InjuryLabel.Severity(n.Severity) + "・全治 " + n.WeeksRemaining + " 週）"
                               + (n.PlayedThrough ? "。無理をして出場を続けた" : "");
                        break;
                    case MatchInjuryOutcomeKind.Worsened:
                        text = n.PlayerName + " が押して出場し悪化（" + InjuryLabel.Severity(n.Severity)
                               + "・あと " + n.WeeksRemaining + " 週）";
                        break;
                    default:
                        text = n.PlayerName + " は怪我を押して出場した（復帰が " + n.WeeksRemaining + " 週先へ）";
                        break;
                }
                items.Add(new FeedItem { When = "本日", Text = text, Tag = "警告", Screen = FeedLinks.Players, PlayerId = n.PlayerId });
            }
            return items;
        }

        /// <summary>大会が終わったときの通知の1行（大会名＋結果）と、良い知らせか。地区予選は優勝でなく「県大会進出／敗退」で語る（issue #772・#2362）。</summary>
        public static (string Summary, bool Good) WrapUpSummary(TournamentWrapUp w, bool? districtQualified)
        {
            var good = districtQualified ?? w.IsChampion;
            var summary = districtQualified is { } q
                ? w.Title + (q ? " 県大会進出" : " 敗退")
                : w.IsRegionalPlayoff ? w.Title + (w.IsChampion ? " 勝利！地区大会へ進出" : " 敗退")
                : w.IsChampion ? w.Title + " 優勝！" : w.Title + " 敗退";
            return (summary, good);
        }

        /// <summary>
        /// 結果表示を閉じる。大会モード自体は敗退/優勝を検知した時点で <see cref="GameSession"/> が
        /// 既に抜けている（issue #139）。ここでは後始末（週送り・通知フィード）だけを行う。
        /// </summary>
        public void DismissResult()
        {
            GameSession.Current.ConsumeResult();
            var wrapUp = GameSession.Current.ConsumeTournamentWrapUp();
            if (wrapUp is { } w)
            {
                // 残りブラケットの畳み込みは3年の引退（OnTournamentEnded）より前に確定する（issue #2562）。
                // 番狂わせの名声は試合の時点の強さで計算する（設計書04 §1.2・#170）。製品の操作では消化は
                // とうに終わっているので待ちは増えない。
                KokoSim.Unity.Shell.BracketFinishSim.EnsureCompleted();
                GameSession.Current.FlushPendingBracketFold();
                var news = NewspaperFeedItems();   // 敗退と同時に消化された準決勝・決勝など（設計書05 §1.4）
                if (news.Count > 0) PushFeed(news);
                // 地区予選は優勝でなく「県大会進出／敗退」で語る。ブロックリーグ戦（issue #772）は進出校が決まっているが、
                // 勝ち抜き戦（issue #2362）は敗退後の残りのブラケットが解けて順位が出るまで進出校が決まらない。
                var districtQualified = w.LeagueQualified;
                if (districtQualified == null && w.Kind is KokoSim.Engine.Season.TournamentKind.AutumnDistrict
                        or KokoSim.Engine.Season.TournamentKind.SpringDistrict)
                {
                    var qualifierIds = GameSession.Current.LastDistrictQualifierIds;
                    districtQualified = qualifierIds is { Count: > 0 }
                        ? qualifierIds.Contains(KokoSim.Unity.Shell.NationService.ManagerSchoolId)
                        : w.IsChampion;
                }
                var (summary, _) = WrapUpSummary(w, districtQualified);
                PushFeed(new List<FeedItem>
                {
                    new FeedItem { When = "大会", Text = summary, Tag = "情報", Screen = FeedLinks.Tournament },
                });
                // 地区予選リーグ戦を通過したらマネージャーが会話で知らせる（issue #1133）。結果行にブロック順位を出す。
                // 保存できない局面（WrapUp待ち）でしか通らず、ここで1回だけ積むのでロードで二重にならない。
                // 勝ち抜き戦の地区予選も県大会進出を同じく会話で知らせる（issue #2362）。春秋で文言を切り替える。
                if (districtQualified == true)
                {
                    var season = w.Kind == KokoSim.Engine.Season.TournamentKind.SpringDistrict ? "春季" : "秋季";
                    var placing = w.LeagueBlockNumber > 0 && w.LeagueRank > 0
                        ? "第" + w.LeagueBlockNumber + "ブロック" + w.LeagueRank + "位で"
                        : "";
                    KokoSim.Unity.Shell.EventService.PushUncapped(
                        w.LeagueQualified == true ? "district_league_qualified" : "district_qualified", null,
                        KokoSim.Unity.Shell.PresentedEffect.Good(placing + season + "県大会へ進出！"), 0,
                        new Dictionary<string, string> { ["season"] = season });
                }
                // 自校の夏がここで終わった（県予選で敗退／甲子園で敗退／甲子園で優勝）なら、負けた翌日に3年が
                // 引退して新チームが発足する（issue #954）。時計送りの**前**に済ませる＝引退した3年は
                // 消費週ぶんの練習をしない。県大会で優勝した年は甲子園へ進むので何もしない（甲子園の後で来る）。
                KokoSim.Unity.Shell.SummerRetirementService.OnTournamentEnded(w.Kind, w.IsChampion);

                // 大会が消費した週ぶん共有週を進める（大会モードは既に抜けているのでここでは時計だけ）。
                // 大会は日で進み週暦は開幕時点で止まっているので、最終日の実月日が入る週まで進める
                // （切り捨てだけだと7月16日に負けて7月2週へ戻って見える・issue #1548）。最低でも1週は進む。
                // 大会中に練習が当たった週（7日ごと・1〜6日で負けたら0）は時計だけ進め、残りは通常の練習週として回す
                // ＝暦が進んだ週ごとに練習・怪我の回復・調子が1回ずつ回る（issue #2504）。
                // 出場校決定戦は1日きり＝続く地区大会が週を進めるので、ここでは進めない。
                var weeks = w.IsRegionalPlayoff ? 0 : KokoSim.Unity.Shell.GameClock.WeeksAfterTournament(w.Kind, w.TournamentDay, w.StartOffsetDays);
                var practiced = w.IsRegionalPlayoff ? 0 : KokoSim.Engine.Season.TournamentDate.PracticedWeeksDuringTournament(w.TournamentDay);
                using (KokoSim.Unity.Shell.WrapUpTimings.Measure("0 後始末の週送り（練習・怪我・GameClock.Advance）"))
                {
                    // 甲子園に出た年（県大会優勝で向かう年を含む）は夏合宿なし（issue #2495・オーナー決定）。
                    var skipSummerCamp = w.Kind == KokoSim.Engine.Season.TournamentKind.SummerKoshien
                        || (w.Kind == KokoSim.Engine.Season.TournamentKind.Summer && w.IsChampion);
                    for (var i = 0; i < practiced; i++) EnterWrapUpWeek(skipSummerCamp);
                    for (var i = practiced; i < weeks; i++)
                    {
                        KokoSim.Unity.Shell.EventService.BeginWeek();   // 1週ごとに数え直す（issue #2505）
                        RunPracticeWeek(1.0);
                        RunInjuryWeek();
                        // 調子の波は時計を進めた後に引く（通常の週送りと同じ。前に引くと大会を抜けて日=0に戻った種が
                        // 開幕週と同じになっていた・#3007）。
                        RunTournamentWeekTail(includeForm: false);
                        EnterWrapUpWeek(skipSummerCamp);
                        RunFormWeek();
                    }
                }
                RunDraftResultFeed();   // 後始末の週送りで指名が確定した年は通知フィードへ（issue #1731）

                // 夏の県大会の直後は甲子園へ直接つなぐ（設計書05 §1.1a）。暦の開幕週を作ると
                // 3年引退（第18週）と正面衝突して出場校の3年が甲子園の前に引退するため、ここでつなぐ。
                // 自校が出場する年は対話モードに入り（開幕バナー＋激励金・抽選会のノベル）、
                // 出場しない年は観るだけの甲子園が始まる（展望とトーナメント表は閲覧できる）。
                KokoSim.Unity.Shell.KoshienEntry.EnterAfterPrefectureTournament(w.Kind);

                // 秋季地区予選（神奈川・兵庫・愛知・北海道等）の直後は秋季県大会へ即座連鎖する
                // （issue autumn-district-tournament-not-wired。夏の甲子園と同じ理由）。
                KokoSim.Unity.Shell.DistrictEntry.EnterAfterDistrictTournament(w.Kind, w.LastDay);

                // 秋季県大会の直後は地区大会へ、地区大会の直後は明治神宮大会へ、それぞれ即座連鎖する
                // （設計書05 §1.5b。夏の甲子園と同じ理由＝暦の開幕週を作らない）。神宮大会の直後は
                // センバツ32校を確定して控えるだけ（実際の遷移は選考発表週＝GameClock 側のフック）。
                KokoSim.Unity.Shell.RegionalEntry.EnterAfterPrefectureTournament(w.Kind);
                // 出場校決定戦（近畿の2026年〜）の直後は、勝てば地区大会へ・負ければ地区大会を観ずに神宮の判定へ。
                if (!KokoSim.Unity.Shell.RegionalEntry.EnterRegionalAfterPlayoff(w.Kind, w.IsRegionalPlayoff, w.IsChampion))
                    KokoSim.Unity.Shell.RegionalEntry.EnterJinguAfterRegionalTournament(w.Kind);
                KokoSim.Unity.Shell.JinguEntry.EnterSenbatsuAfterJinguTournament(w.Kind);

                // 春季県大会の直後は、出場枠に入っていれば春季地区大会の出場校を確定する（春季大会③・issue #1814）。
                // 開幕日まで間が空くときは通常モードへ戻して開幕週まで控える（秋の地区大会と同じ・issue #2300）。
                // 全国大会は無い＝地区大会が春の最後。
                KokoSim.Unity.Shell.SpringRegionalEntry.EnterAfterPrefectureTournament(w.Kind);
            }
        }

        public void ConsumeBanner() => GameSession.Current.ConsumeBanner();

        private const int FeedBatchRoutineMax = 6;
        private const int FeedCapacity = 12;

        /// <summary>古い世代（<c>_feedEpoch</c> 違い）の行を捨てる。</summary>
        private void PruneFeed() => _feed.RemoveAll(f => f.Epoch != _feedEpoch);

        /// <summary>
        /// 新しい行を先頭へ積む（バッチ内の並びは保つ）。定常の行（練習の能力+1）は1回につき6件まで・
        /// 枠が溢れたら先に押し出す＝怪我・イベント・気づきなど重要な行が毎週の能力+1に埋もれない。
        /// </summary>
        private void PushFeed(List<FeedItem> newItems)
        {
            var batch = new List<FeedItem>();
            var routine = 0;
            foreach (var it in newItems)
            {
                if (it.Routine && ++routine > FeedBatchRoutineMax) continue;
                batch.Add(it);
            }
            foreach (var b in batch) b.Epoch = _feedEpoch;
            _feed.InsertRange(0, batch);
            while (_feed.Count > FeedCapacity)
            {
                var i = _feed.FindLastIndex(f => f.Routine);
                _feed.RemoveAt(i >= 0 ? i : _feed.Count - 1);
            }
        }

        /// <summary>次の試合カード＋カウントダウンを大会仕様で埋める（要件4・5）。</summary>
        private void FillTournamentView(HomeView view)
        {
            var s = GameSession.Current;
            var r = s.Runner;
            view.TournamentMode = true;

            // 大会中は実月日で出す（issue #583）。週暦は50週×7日で実暦と一致しないため、
            // 大会期間だけ実カレンダーで数える（書式は GameSession.DateSuffix が単一ソース）。

            view.HomeTeam = NationService.ManagerSchoolDisplayName;
            view.TournamentName = s.Title;

            if (r.Finished)
            {
                // 地区予選は優勝でなく「県大会進出／敗退」で語る。勝ち抜き戦は残りのブラケットが解けていないと順位が出ない（null＝従来どおり）。
                var leagueQualified = r is KokoSim.Engine.Nation.Tournaments.BlockLeagueRunner lg
                    ? lg.ManagerQualified
                    : s.DistrictKnockoutQualified(s.Kind, r.BracketResolutionPending, r.BuildBracketView().Matches);
                // 出場校決定戦（2校の一発勝負）は勝っても「優勝」ではない（issue #3000）
                var isPlayoff = KokoSim.Unity.Shell.RegionalEntry.IsPlayoff(s.Kind, s.Field);
                view.GameTag = leagueQualified is { } q ? (q ? "県大会進出" : "敗退") : r.IsChampion ? (isPlayoff ? "勝利" : "優勝") : "敗退";
                view.AwayTeam = "―";
                view.HeroDays = "―";
                view.MatchDay = "―";
                // 次戦が無い＝天気欄は出さない（issue #803, 固定文字の廃止）。
            }
            else
            {
                var days = s.DaysUntilNextMatch;
                var reached = s.ReachedMatchDay;
                view.GameTag = r.RoundName;
                view.AwayTeam = r.NextOpponent?.Name ?? "―";
                view.AwayRankGrade = r.NextOpponent != null ? OpponentRank.Of(r.NextOpponent).ToString() : "";
                view.AwayRankLabel = OpponentPrefecture.RankLabel(s.Kind, r.NextOpponent);
                view.HeroDays = reached ? "0" : days.ToString();
                view.MatchDay = reached ? "本日" : s.NextMatchDateLabel;

                // 次戦に実際に効く天気を、試合を解決せずに覗く（issue #803・オーナー決定2026-11-09）。
                // Resolve/BeginLive が後で辿るのと同一のFork鎖を辿るだけ＝ここで抽選し直さない。
                // 試合前の日は出さない＝何日も前から外れない予報が見えてしまう（issue #1199・試合当日になって初めて出す）。
                // 屋内の球場（札幌ドーム等）は天候・気温が効かない＝天気欄を出さない（issue #1020・試合中の電光掲示板と同じ）。
                if (reached
                    && !MatchStadium.IsIndoor(s.Kind, r.NextMatchRoundsRemaining, NationService.PrefectureId)
                    && r.PeekNextMatchWeather(PlayerMatchResolver.CurrentWeatherCoefficients()) is { } weather)
                {
                    view.Weather = weather.State;
                    view.WeatherTempValue = Math.Round(weather.TemperatureC).ToString();
                    view.WeatherTempUnit = "℃";
                }
            }
        }

        public HomeView BuildView()
        {
            var week = KokoSim.Unity.Shell.GameClock.Week;        // 共有現在週
            var view = new HomeView();
            // 資金・名声・信頼度のトップバー表示は TopBarMeters（ManagerService 単一ソース）へ集約済み。

            var roster = Roster;

            // 故障者（設計書03 §3.5: 部位・程度は常に可視）。重い順→学年順で並べる。
            foreach (var p in roster.Where(x => x.Injury != InjurySeverity.None)
                         .OrderByDescending(x => (int)x.Injury).ThenBy(x => x.Id))
            {
                view.Injured.Add(new InjuredRow
                {
                    Number = p.UniformNumber == 0 ? "—" : p.UniformNumber.ToString(),
                    Name = p.Name,
                    Site = InjuryLabel.Site(p.InjurySite),
                    Type = InjuryLabel.Type(p.InjuryType),
                    Severity = InjuryLabel.Severity(p.Injury),
                    Back = "あと " + InjuryLabel.WeeksToFullRecovery(p) + " 週",
                    Severe = p.Injury == InjurySeverity.Severe,
                });
            }

            if (GameSession.Current.InTournament)
            {
                FillTournamentView(view);
            }
            else
            {
                // 通常モード: **次の公式戦**までの残り週（issue #582）。夏の後は秋、秋の後は翌年の夏。
                // 引き算はここに置かず GameClock.NextTournament を通す（トップバー・セーブ一覧と同じ単一ソース）。
                // 地区大会・神宮大会・春季地区大会の開幕待ち（#1847・#2300）はそこでしか見ていない＝SeasonCalendar を直接呼ぶと
                // 出場が決まった地区大会を飛ばして翌春を数えてしまう（issue #2331）。
                // 「次の試合」カードは大会モード中だけ出す（通常週はダミーの対戦カードを出さない）。
                view.TournamentMode = false;
                var next = KokoSim.Unity.Shell.GameClock.NextTournament;
                var left = next.WeeksLeft;
                // 主役ヒーロー帯（通常週）: 数字＝f-num にするため単位と分けて持つ。
                view.HeroBigValue = left > 0 ? left.ToString() : "開催中";
                view.HeroBigUnit = left > 0 ? "週" : "";
                view.HeroCountdownLabel = SeasonClock.SeasonCountdownLabel(next.Kind, KokoSim.Unity.Shell.GameClock.SenbatsuOpeningPending);
                view.NextTournamentName = SeasonClock.UpcomingTournamentName(next.Kind, NationService.PrefectureId, KokoSim.Unity.Shell.GameClock.SenbatsuOpeningPending);
                var open = SeasonClock.MonthWeekOf(week + left);
                // センバツの候補の年は、数えているのは開幕でなく選考発表（当落を表示から読ませない・issue #1863）。
                var announce = next.Kind == TournamentKind.SenbatsuKoshien && !KokoSim.Unity.Shell.GameClock.SenbatsuOpeningPending;
                view.OpeningLabel = open.Month + "月" + open.WeekOfMonth + (announce ? "週 選考発表" : "週 開幕");
                view.Ticks = BuildTicks(week, left, announce ? "発表" : "開幕");
            }

            // 個別指導（設計書03 §3.3・issue #693）。練習計画画面で指名した選手（共有ロスターの
            // IndividualCoaching）をそのまま出す＝仮表示はしない。枠数は係数（既定3）。
            var nominated = roster.Where(x => x.IndividualCoaching).ToList();
            view.GuidanceTotal = _training.IndividualCoachingSlots;
            for (var s = 0; s < view.GuidanceTotal; s++)
                view.Guidance.Add(s < nominated.Count
                    ? new GuidanceSlot { Name = nominated[s].Name }
                    : new GuidanceSlot { Empty = true });
            view.GuidanceUsed = view.Guidance.Count(g => !g.Empty);

            view.Feed = CurrentOnly(_feed, _feedEpoch);
            return view;
        }

        /// <summary>週の目盛りを1週1マスで並べるときの上限。超えたら1マス＝1か月にする。</summary>
        public const int MaxWeeklyTicks = 20;

        /// <summary>
        /// 今週から開幕の週までの目盛り。1週1マス（今週＝塗り・開幕＝枠、ラベルは「今週」・各月の最初の週に月名・「開幕」）。
        /// マスが <see cref="MaxWeeklyTicks"/> を超える（冬をまたぐ等）ときは1マス＝1か月にする（最初は「今月」）。
        /// </summary>
        public static List<CountdownTick> BuildTicks(int week, int weeksLeft, string endLabel = "開幕")
        {
            var ticks = new List<CountdownTick>();
            if (weeksLeft < 0) weeksLeft = 0;
            if (weeksLeft + 1 <= MaxWeeklyTicks)
            {
                for (var i = 0; i <= weeksLeft; i++)
                {
                    var d = SeasonClock.MonthWeekOf(week + i);
                    var t = new CountdownTick { Now = i == 0, Opening = i == weeksLeft };
                    if (t.Opening) { t.Label = endLabel; t.LabelStrong = true; }
                    else if (t.Now) { t.Label = "今週"; t.LabelStrong = true; }
                    else if (d.WeekOfMonth == 1) t.Label = d.Month + "月";
                    ticks.Add(t);
                }
                return ticks;
            }

            // 1マス＝1か月。今週の月から開幕の週の月まで、月が変わるたびに1マス。
            var lastMonth = -1;
            for (var i = 0; i <= weeksLeft; i++)
            {
                var m = SeasonClock.MonthWeekOf(week + i).Month;
                if (m == lastMonth) continue;
                lastMonth = m;
                ticks.Add(new CountdownTick { Label = m + "月" });
            }
            ticks[0].Now = true; ticks[0].Label = "今月"; ticks[0].LabelStrong = true;
            var last = ticks[ticks.Count - 1];
            last.Opening = true; last.Label = endLabel; last.LabelStrong = true;
            if (ticks.Count == 1) last.Now = true;
            return ticks;
        }

        /// <summary>故障の一言（injury_occurred）へ差し込む語。フィードの行と同じ材料（issue #695）。</summary>
        internal static Dictionary<string, string> InjuryEventValues(DevelopingPlayer p)
            => new Dictionary<string, string>
            {
                { "injury", InjuryLabel.Spoken(p.InjuryType, p.InjurySite) },
                { "weeks", InjuryLabel.WeeksToFullRecovery(p).ToString() },
            };

        // ===== 表示用の変換 =====

        private static Dictionary<AbilityKind, int> Snapshot(DevelopingPlayer p)
        {
            var d = new Dictionary<AbilityKind, int>();
            foreach (var k in AbilityKinds.All) d[k] = p.ShownLevel(k);
            return d;
        }

        // 能力表示名は単一ソース（KokoSim.Unity.Shell.AbilityLabels）に集約（issue #94）。
        private static string AbilityJp(AbilityKind k) => KokoSim.Unity.Shell.AbilityLabels.Jp(k);
    }
}
