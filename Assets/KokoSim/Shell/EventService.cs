using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season.Events;

namespace KokoSim.Unity.Shell
{
    /// <summary>会話1行の提示用（差し込み語を展開し終えた形）。</summary>
    public sealed class PresentedLine
    {
        /// <summary>役割ID（立ち絵スロット）。</summary>
        public string Who;
        /// <summary>話者名（空＝地の文）。</summary>
        public string Name;
        /// <summary>本文。</summary>
        public string Say;
        /// <summary>本文に色の印を入れたもの（人の名前・数字・学校と大会。issue #3573）。null＝色を付けない（結果の行など）。</summary>
        public string Painted;
        /// <summary>
        /// 話者がマネージャー（<see cref="EventRoles.TeamManager"/> / <see cref="EventRoles.TeamManagerOutgoing"/>）のとき、
        /// <b>会話を積んだ時点</b>の立ち絵番号（0＝控え無し＝表示時の今の番号を使う）。入れ替え（3年の夏）の前に積んだ会話が
        /// 入れ替えの後に開かれても、積んだときのマネージャーの絵で話す（issue #1737）。
        /// </summary>
        public int Portrait;
    }

    /// <summary>
    /// 動いた項目1つ（「全治 2 週」「采配 ＋2」）。通知フィードの文と結果行を<b>同じ材料</b>から組む
    /// ための小片で、画面に直接は出ない（旧・効果帯の項目。帯は 2026-08-19 に廃止）。
    /// </summary>
    public sealed class EffectItem
    {
        public string Label;
        public string Value;
        public string Unit;

        public EffectItem(string label, string value, string unit = "")
        {
            Label = label; Value = value; Unit = unit;
        }

        /// <summary>「采配 ＋2」「全治 2 週」の形。</summary>
        public override string ToString()
            => string.IsNullOrEmpty(Label) ? Value + Unit : Label + " " + Value + Unit;
    }

    /// <summary>結果行の色分け（吉報＝空の青／凶報＝警告色。通知フィードの Up/Warn と同じ意味づけ）。</summary>
    public enum EffectTone { Good, Bad }

    /// <summary>
    /// イベントの結果＝会話の<b>最終行に出す1文</b>（issue event-result-line-in-dialogue・監督指示 2026-08-19）。
    /// 「{player} のミートが ＋5 上がった！」のように、誰の・何が・いくつ動いたかを会話の中で言い切る。
    ///
    /// <para>旧・案A2（会話で語り、数字は右下の帯へ）は撤回。帯は小さすぎて読まれなかった。
    /// 文は効果を知っている呼び出し元（<see cref="GrowthEventText"/> 等の単一ソース）が、
    /// 通知フィードの文と<b>同じ場所・同じ材料</b>で組む＝2箇所の数字が食い違わない。</para>
    /// </summary>
    public sealed class PresentedEffect
    {
        /// <summary>結果の1文（空なら結果行を出さない）。</summary>
        public string Sentence;
        /// <summary>色分け（既定＝吉報）。</summary>
        public EffectTone Tone = EffectTone.Good;

        public static PresentedEffect Good(string sentence)
            => new PresentedEffect { Sentence = sentence, Tone = EffectTone.Good };

        public static PresentedEffect Bad(string sentence)
            => new PresentedEffect { Sentence = sentence, Tone = EffectTone.Bad };

        /// <summary>出すものがあるか。</summary>
        public bool HasSentence => !string.IsNullOrEmpty(Sentence);
    }

    /// <summary>
    /// 発火して「まだ見せていない」イベント1件（issue #609）。会話は<b>発火時に確定</b>しており、
    /// 提示層は選び直さない＝同じ週のイベントを何度開いても同じ文になる。
    /// </summary>
    public sealed class PresentedEvent
    {
        public string Id;
        /// <summary>通知フィードに残す1行（差し込み語を展開済み）。</summary>
        public string FeedText;
        /// <summary>会話（結果行 <see cref="EventRoles.Result"/> を含む＝提示層は足し直さない）。</summary>
        public IReadOnlyList<PresentedLine> Lines;
        /// <summary>結果（null＝結果行なし）。色分けの参照用で、文そのものは <see cref="Lines"/> の末尾に入っている。</summary>
        public PresentedEffect Effect;

        /// <summary>
        /// 監督の対応の選択肢（issue #945。差し込み語を展開済み）。null＝選択肢なし（読むだけ）。
        /// 会話の最後の行まで送ったらこれを出し、選ばれたら <see cref="EventService.Choose"/> を呼ぶ。
        /// 選んだ後は null に戻り、結果の会話と結果行が <see cref="Lines"/> の後ろに足される。
        /// </summary>
        public IReadOnlyList<PresentedChoice> Choices;

        /// <summary>
        /// 値つきの選択肢（スカウトの契約・分野など、監督の対応（<see cref="Choices"/>）でないもの。issue #1064）。
        /// 選ばれたら <see cref="OnMenuPick"/> が呼ばれ、結果の会話を <see cref="Lines"/> の後ろへ足して、
        /// 続けて聞くことがあれば <see cref="Menu"/> を差し替える（無ければ null）。
        /// </summary>
        public IReadOnlyList<PresentedMenuItem> Menu;

        /// <summary><see cref="Menu"/> の選択を受ける処理（引数＝選んだ項目の <see cref="PresentedMenuItem.Value"/>）。</summary>
        internal System.Action<PresentedEvent, int> OnMenuPick;

        /// <summary>選択肢を出す段か（まだ選んでいない）。</summary>
        public bool AwaitingChoice => (Choices != null && Choices.Count > 0) || (Menu != null && Menu.Count > 0);

        /// <summary>発火時に確定させた抽選の材料（選ぶまで画面には出さない）。</summary>
        internal PendingChoice Pending;

        /// <summary>
        /// 会話を飛ばせるか（赴任イベント・チュートリアル・issue #1496）。飛ばすと最後の行（選択肢があればそれ）まで進む。
        /// </summary>
        public bool Skippable;

        /// <summary>いま見せている行（0基点）。会話の途中で画面を離れても、戻ったときに続きから読める（issue #2408）。</summary>
        public int CurrentLine;

        /// <summary>
        /// 会話は読み終えたが、まだキューから外さない（新入部員のお披露目＝この後に演出が続く）。
        /// </summary>
        public bool LinesRead;
    }

    /// <summary>値つきの選択肢1つ（<see cref="PresentedEvent.Menu"/>）。</summary>
    public sealed class PresentedMenuItem
    {
        public int Value;
        public string Label;
    }

    /// <summary>選択肢1つ（画面に出す言い回しと、engine の対応）。</summary>
    public sealed class PresentedChoice
    {
        public EventStance Stance;
        public string Label;
    }

    /// <summary>
    /// 選択肢つきイベントの抽選の材料（issue #945）。<b>発火時に全部確定させる</b>＝提示がキューで次の週へ
    /// 持ち越されても、暦から作る乱数が変わって結果が動くことが無い。
    /// </summary>
    internal sealed class PendingChoice
    {
        public int SubjectId;
        public double Roll;
        public Dictionary<string, string> Values;
        public Dictionary<(EventStance, bool), EventOutcome> Outcomes;
        /// <summary>対応ごとの選択肢の定義（好転の確率の固定値 improve_prob を読む・issue #1270）。</summary>
        public Dictionary<EventStance, EventChoice> Choices;
        public string SubjectName;
        /// <summary>発火時のマネージャーの立ち絵番号（選んだあとに足す結果の会話にも同じ絵を使う・issue #1737）。</summary>
        public int TeamManagerPortrait;
    }

    /// <summary>
    /// 週次イベントの Unity 側の入口（設計書03 §5・issue #609）。engine の
    /// <see cref="EventScheduler"/> は Phase 1 からあったが<b>Unity から一度も呼ばれておらず</b>、
    /// data/events.yaml は実ゲームでは死んだデータだった。ここで週送りへ接続する。
    ///
    /// <para><b>発生と提示を分ける。</b>週送りが <see cref="RunWeek"/> で発火だけ済ませてキューへ積み、
    /// 画面側が <see cref="Dequeue"/> で1件ずつ見せる。大会開幕週・新チーム発足週は先にそちらの
    /// モーダルが出るので、イベントはキューに残ったまま次の機会に持ち越される（＝取りこぼさない）。</para>
    ///
    /// <para><b>帯不変</b>: 乱数は母種から導く独立ストリームで、本編（打席・試合）の乱数列は1ビットも進まない。
    /// 会話バリエーションの抽選はさらにその中の <see cref="IRandomSource.Fork"/> なので、
    /// 文言を足しても発火の抽選結果は変わらない。</para>
    /// </summary>
    public static class EventService
    {
        /// <summary>週次イベント抽選の独立ストリーム識別子（<see cref="GameSeed.Master"/> と混合）。</summary>
        private const ulong EventStream = 0x6090_0000UL;

        // Rng(purpose) の用途別識別子（0＝週次抽選）。
        private const ulong NovelPurpose = 0x0001_0000_0000_0000UL;
        private const ulong PushedChoicePurpose = 0x0002_0000_0000_0000UL;
        internal const ulong ScoutOfferPurpose = 0x0003_0000_0000_0000UL;
        internal const ulong ScoutFollowPurpose = 0x0004_0000_0000_0000UL;

        /// <summary>創部した年の春季大会の見送りの知らせ（data/events.yaml）。</summary>
        public const string SpringFirstYearSkipEventId = "spring_first_year_skip";

        /// <summary>入学式の会話（data/events.yaml・4月1週の固定イベント）。続けてお披露目を積む。</summary>
        public const string EntranceCeremonyEventId = "entrance_ceremony";

        /// <summary>新入部員のお披露目（監督のひとこと → 演出）。</summary>
        public const string FreshmanShowcaseEventId = "freshman_showcase";

        private static EventScheduler _scheduler;
        private static readonly List<PresentedEvent> _pending = new List<PresentedEvent>();

        /// <summary>係数（C#既定＝data/coefficients.yaml events: と同値）。</summary>
        public static EventCoefficients Coefficients { get; private set; } = new EventCoefficients();

        /// <summary>常駐スケジューラ（イベント表は Resources（DataFiles）から一度だけ読む）。</summary>
        public static EventScheduler Scheduler
        {
            get
            {
                if (_scheduler == null)
                    _scheduler = new EventScheduler(EventTableProvider.Events, Coefficients)
                    {
                        // 当事者の条件（目立ちたがり・1年生など）に合う部員が居ない週は抽選に載せない（issue #945）。
                        CastFilter = e => e.Cast.TryPick(RosterService.Active, CastIndex(), CaptainId(), out _, out _),
                        // 卒業式は、この年度末に卒業する3年生（夏に引退して名簿に残る者を含む）が居る年だけ（issue #1609）。
                        GraduatingClassFilter = () => RosterService.Roster.Any(p => p.Grade >= 3),
                        // 創部した年（新規ゲームの1年目）は春季大会の出場確認を出さず、見送りの知らせを出す。
                        FirstYearFilter = () => GameClock.YearIndex == 1,
                        // OB（卒業生）の居ない新設校では、OB会の寄付などOBが出てくる話を出さない（issue #1615）。
                        ObFilter = () => RosterService.HasOb,
                        // 主役が主将のとき、主将が主役を他人のように話す会話は選ばない（issue #3061）。
                        SubjectIsCaptainFilter = () => Subject() is { IsCaptain: true },
                        // 指導者講習会の誘いは、費用を払える資金があるときだけ（issue #1483）。
                        SeminarFundsFilter = () => ManagerService.CanAttendSeminar,
                        // 転任判定の前の校長の会話は、教員監督でこの年度末に残留の抽選がある年だけ（issue #1606）。
                        TransferHintFilter = () => TransferHint.TierFor(ManagerService.Manager, ManagerService.Coefficients),
                    };
                // 自校の地方（issue #616）。転校（新規ゲーム・転任）で変わるので毎回据える＝
                // 一度きりの初期化にすると、県を変えて始めた進行に前の県のイベントが出る。
                _scheduler.Region = KokoSim.Engine.Nation.PrefectureRegions.RegionOf(NationService.PrefectureId);
                return _scheduler;
            }
        }

        /// <summary>未提示のイベント（週送りが積み、ノベル画面が消化する）。</summary>
        public static IReadOnlyList<PresentedEvent> Pending => _pending;

        /// <summary>見せ残しがあるか。</summary>
        public static bool HasPending => _pending.Count > 0;

        /// <summary>
        /// 今週のイベントを発火させ、提示キューへ積む（提示はしない）。
        /// 戻り値は通知フィード用の要約行＝<b>キューを消化しなくてもフィードには必ず残る</b>
        /// （見逃しても後から何が起きたか追える。設計書06 §3.1 の通知フィードは従来どおり）。
        /// </summary>
        public static IReadOnlyList<string> RunWeek()
        {
            var rng = Rng();
            // チーム状態（結束）の効き先⑤（issue #1601）: 週1回だけ求め、選択肢つき選手間イベントの
            // 抽選重みへ掛ける（自校だけ）。既定1.0と同じ経路なので、呼び忘れても恒等に戻るだけ。
            Scheduler.ChoiceWeightMultiplier = ChemistryDisplay.CurrentEventWeightMultiplier();
            return Enqueue(Scheduler.Week(GameClock.Week, rng), rng);
        }

        /// <summary>
        /// 大会の後始末で通過・到着した週の固定イベントだけを積む（issue #2495）。抽選はしない。
        /// <paramref name="skipSummerCamp"/> が true なら夏合宿は出さない（甲子園に出た年は合宿なし・オーナー決定）。
        /// </summary>
        public static IReadOnlyList<string> RunFixedWeek(bool skipSummerCamp)
        {
            var rng = Rng();
            return Enqueue(Scheduler.FixedWeek(GameClock.Week, rng, skipSummerCamp ? e => e.Id == SummerCampEventId : null), rng);
        }

        private static IReadOnlyList<string> Enqueue(IReadOnlyList<KokoSim.Engine.Season.Events.FiredEvent> fired, KokoSim.Engine.Core.IRandomSource rng)
        {
            var feed = new List<string>(fired.Count);
            PresentedEvent seminar = null;
            foreach (var f in fired)
            {
                if (f.Event.HasChoices)
                {
                    // 合宿費は聞いた時点の額をその年度の額として固定する（issue #2294）。会話の組み立ては固定しない。
                    if (IsCampEvent(f.Event.Id)) FixCampCost(f.Event.Id == WinterCampEventId);
                    var c = BuildChoiceEvent(f, rng);
                    if (c == null) continue;           // 当事者を立てられない（抽選の後で部員が変わった等）＝出さない
                    _pending.Add(c);
                    _queuedThisWeek++;
                    feed.Add(c.FeedText);
                    if (f.Event.Id == SeminarEventId) seminar = c;
                    continue;
                }
                // 創部した年の春季大会の見送り。辞退は新規ゲームの初期化で決めてあるが、それより前のセーブを
                // 読んだ進行でも出場確認なしに春季大会へ入らないよう、知らせを出すときにも辞退にしておく。
                if (f.Event.Id == SpringFirstYearSkipEventId) GameSession.Current.DecideSpring(false);
                var values = BuildValues();
                var effect = ApplyEffect(f.Event.EffectGiven(ManagerService.Facilities.LevelOf), f.Event.Id, SubjectId(), SubjectName());
                var e = new PresentedEvent
                {
                    Id = f.Event.Id,
                    FeedText = EventTextFormat.Apply(f.Event.Text, values),
                    Lines = WithResult(ResolveLines(f.Script, values), effect),
                    Effect = effect,
                };
                _pending.Add(e);
                _queuedThisWeek++;
                feed.Add(e.FeedText);
                if (e.Id == EntranceCeremonyEventId) PushFreshmanShowcase();
            }
            // 同じ週のほかのイベントの出費（練習道具が壊れた等）で払えなくなった講習会の誘いは出さない（issue #3011・#1483）。
            // 誘いを出すかは発火の時点の部費で決まり、出費はその後に引かれる＝ここで改めて確かめる。
            if (seminar != null && !ManagerService.CanAttendSeminar)
            {
                _pending.Remove(seminar);
                _queuedThisWeek--;
                feed.Remove(seminar.FeedText);
            }
            return feed;
        }

        /// <summary>
        /// 1回の週送りでノベルにできる件数の上限（issue #610）。故障・成長・気づきが重なった週に
        /// クリックを何度も要求しないための歯止め。<b>あふれた分もフィードには残る</b>ので情報は落ちない。
        /// </summary>
        private const int MaxNovelPerWeek = 3;

        private static int _queuedThisWeek;

        /// <summary>週送りの先頭で呼ぶ（この週にノベルへ載せた件数を数え直す）。</summary>
        public static void BeginWeek() => _queuedThisWeek = 0;

        /// <summary>この週に、まだ会話が1つも無いか。急がない話（成績から見える特徴・issue #3672）は、ほかの会話が無い週にだけ出す。</summary>
        public static bool IsQuiet => _queuedThisWeek == 0 && _pending.Count == 0;

        /// <summary>その会話の、通知欄に残す1行（主役の名前入り）。表に無ければ空。</summary>
        public static string FeedTextOf(string eventId, string subjectName)
        {
            var e = Scheduler.Find(eventId); if (e == null) return "";
            var values = BuildValues(); if (!string.IsNullOrEmpty(subjectName)) values["player"] = subjectName;
            return EventTextFormat.Apply(e.Text, values);
        }

        /// <summary>
        /// 実際に起きた出来事を<b>主役つき</b>でノベルのキューへ積む（issue #610〜）。
        /// 週次抽選（<see cref="RunWeek"/>）とは別経路で、クールダウンも年次フラグも通さない
        /// ＝起きたことは必ず語られる。
        ///
        /// <para><b>通知フィードはここでは触らない</b>。呼び出し元（怪我・成長など）が診断名つきの
        /// 詳しい行をすでに流しているので、二重に出さない。</para>
        ///
        /// <para><paramref name="salt"/> には主役の選手IDを渡す＝同じ週に2人同時に故障しても
        /// 別の会話になる（同じ人・同じ週なら常に同じ会話）。</para>
        /// </summary>
        public static void Push(string eventId, string subjectName, PresentedEffect effect, int salt = 0)
            => Push(eventId, subjectName, effect, salt, null);

        /// <summary>
        /// <see cref="Push(string, string, PresentedEffect, int)"/> に、その出来事だけが知っている差し込み語
        /// （故障名 {injury}・全治週 {weeks} など。issue #695）を足す版。<paramref name="extra"/> の語は
        /// <see cref="KokoSim.Engine.Season.Events.EventTextFormat.KnownKeys"/> に登録済みのものだけを渡す。
        /// 会話の1行で結果を言い切るイベントは <paramref name="effect"/> を null にする＝結果行を足さない。
        /// </summary>
        public static void Push(string eventId, string subjectName, PresentedEffect effect, int salt,
            IReadOnlyDictionary<string, string> extra)
            => Push(eventId, subjectName, effect, salt, extra, capped: true);

        /// <summary>
        /// 節目の出来事（夏の3年引退など・issue #954）を<b>週の件数上限を通さずに</b>積む。上限で落ちると、
        /// その後に続く導線（引退 → 主将指名 → 背番号決定）の入口の場面ごと消えるため。結果行は付けない。
        /// </summary>
        public static void PushMilestone(string eventId)
            => Push(eventId, null, null, 0, null, capped: false);

        /// <summary>
        /// 週の件数上限を通さずに主役つきで積む（結果行つき）。落ちると困る結果の提示用（ドラフト指名など・issue #1029）。
        /// </summary>
        public static void PushUncapped(string eventId, string subjectName, PresentedEffect effect, int salt = 0)
            => Push(eventId, subjectName, effect, salt, null, capped: false);

        /// <summary>
        /// <see cref="PushUncapped(string, string, PresentedEffect, int)"/> に、その出来事だけが知っている差し込み語
        /// （ドラフトの {drafted}・{missed} など・issue #1731）を足す版。語は <see cref="KokoSim.Engine.Season.Events.EventTextFormat.KnownKeys"/> に登録済みのものだけを渡す。
        /// </summary>
        public static void PushUncapped(string eventId, string subjectName, PresentedEffect effect, int salt,
            IReadOnlyDictionary<string, string> extra)
            => Push(eventId, subjectName, effect, salt, extra, capped: false);

        /// <summary>
        /// 新入部員のお披露目を積む（2026-12-30 オーナー決定）。監督のひとことを読み終えると、ホームが
        /// 演出（<see cref="KokoSim.Unity.Home.FreshmanShowcaseView"/>）を開く。<b>会話と同じキューに載せる</b>＝
        /// 見終わるまでセーブと週送りが待つ・ほかの画面からホームへ戻る、の決まりがそのまま効く。
        /// 1年生が居なければ積まない。「はじめから」で学校を作った日には出さない（同・オーナー決定）。
        /// </summary>
        public static void PushFreshmanShowcase()
        {
            if (FirstYearCount() == 0) return;
            PushMilestone(FreshmanShowcaseEventId);
        }

        public static bool IsFreshmanShowcase(string eventId) => eventId == FreshmanShowcaseEventId;

        /// <summary>監督のひとことを読み終えて、お披露目の演出を待っているか。</summary>
        public static bool ShowcaseWaiting => Peek() is { LinesRead: true } e && IsFreshmanShowcase(e.Id);

        /// <summary>いまのキューの長さ。<see cref="MoveToFront"/> の起点に控える。</summary>
        public static int Mark() => _pending.Count;

        /// <summary>
        /// <paramref name="from"/> 以降に積んだ会話を、並びを保ったままキューの先頭へ動かす。
        /// 試合後のひとことを、同じ週に先に溜まっていた別の会話より先に開くために使う（issue #1787）。
        /// </summary>
        public static void MoveToFront(int from)
        {
            if (from < 1 || from >= _pending.Count) return;
            var moved = _pending.GetRange(from, _pending.Count - from);
            _pending.RemoveRange(from, _pending.Count - from);
            _pending.InsertRange(0, moved);
        }

        /// <summary>組み立て済みの会話を、週の件数上限を通さずにキューへ積む（スカウトの入口など・issue #1064）。</summary>
        internal static void PushPresented(PresentedEvent e) => _pending.Add(e);

        /// <summary>値つきの選択肢を選んだ（<see cref="PresentedEvent.Menu"/>）。選択肢が無い・二重の呼び出しは何もしない。</summary>
        public static bool PickMenu(PresentedEvent e, int value)
        {
            if (e == null || e.Menu == null || e.Menu.Count == 0 || e.OnMenuPick == null) return false;
            e.OnMenuPick(e, value);
            return true;
        }

        /// <summary>未提示のキューに指定条件のイベントが残っているか（導線の順序判定用・issue #954）。</summary>
        public static bool HasPendingWhere(System.Func<string, bool> idMatches)
        {
            foreach (var e in _pending) if (idMatches(e.Id)) return true;
            return false;
        }

        private static void Push(string eventId, string subjectName, PresentedEffect effect, int salt,
            IReadOnlyDictionary<string, string> extra, bool capped)
        {
            var e = Scheduler.Find(eventId);
            if (e == null)
            {
                // 表から消えても進行は止めない（会話が出ないだけ）。黙って消えると気づけないので警告は出す。
                UnityEngine.Debug.LogWarning("[イベント] " + eventId + " が events.yaml に無い（提示を飛ばす）");
                return;
            }
            if (capped)
            {
                if (_queuedThisWeek >= MaxNovelPerWeek) return;
                _queuedThisWeek++;
            }

            var values = BuildValues();
            if (!string.IsNullOrEmpty(subjectName)) values["player"] = subjectName;
            if (extra != null) foreach (var kv in extra) values[kv.Key] = kv.Value;
            var hasOb = RosterService.HasOb;
            // 主役が主将本人なら、主将が主役を他人のように話す会話を外す（issue #3061）。
            var cap = Captain();
            // 名前で引くので、同名の部員が他に居るときは主将と断定しない（候補を絞らない側へ倒す）。
            var subjectIsCaptain = cap != null && !string.IsNullOrEmpty(subjectName) && cap.Name == subjectName
                && !HasOtherNamed(cap, subjectName);
            var script = EventScheduler.PickScript(e, Scheduler.AbsoluteWeek, salt, Rng(NovelPurpose), hasOb,
                subjectIsCaptain: subjectIsCaptain);

            _pending.Add(new PresentedEvent
            {
                Id = e.Id,
                FeedText = EventTextFormat.Apply(e.TextFor(hasOb), values),
                Lines = WithResult(ResolveLines(script, values), effect),
                Effect = effect,
            });
        }

        /// <summary>
        /// イベントの効果を適用し、結果行の1文にして返す（issue #613）。何も起こさないイベントは null。
        ///
        /// <para><b>適用はここ1箇所</b>。財布（部費）を持っているのは Shell なので、
        /// engine はデータ定義まで、実際に足し引きするのはここ、と分ける。部費が足りなくても
        /// <b>マイナスにはしない</b>（払えないのに買えた、という状態を作らない）。文は<b>実際に動いた量</b>で
        /// 書く（下限で止まった分は出さない＝「−18万」と言って −5万しか引けていない嘘を作らない）。</para>
        /// </summary>
        private static PresentedEffect ApplyEffect(EventEffect effect, string sourceId, int subjectId, string subjectName)
        {
            if (effect == null || effect.IsEmpty) return null;

            var m = ManagerService.Manager;
            var parts = new List<string>();
            var bad = false;

            if (effect.Funds != 0.0)
            {
                var before = m.Funds;
                m.Funds = System.Math.Max(0.0, m.Funds + effect.Funds);
                var d = m.Funds - before;
                // 表示で0に丸まる動き（動かなかった・0.5万未満）は結果行に並べない（名声と同じ・issue #3011）。
                if (System.Math.Abs(d) >= 0.5)
                {
                    parts.Add("部費 " + Signed(d) + " 万");
                    if (d < 0) bad = true;
                }
            }
            if (effect.HasTrainingBoost)
            {
                // 対象が「主役の1人」なら選手Id、そうでなければ 0＝部全体（issue #615）。
                var target = effect.TrainingTargetIsPlayer ? subjectId : 0;
                TrainingBoostService.Add(sourceId, effect.TrainingMult, effect.TrainingWeeks, target);
                var whose = effect.TrainingTargetIsPlayer && !string.IsNullOrEmpty(subjectName)
                    ? subjectName + " の練習効率"
                    : "部全体の練習効率";
                parts.Add(whose + " " + Signed((effect.TrainingMult - 1.0) * 100.0) + "%（" + effect.TrainingWeeks + " 週）");
                if (effect.TrainingMult < 1.0) bad = true;
            }
            if (effect.Trust != 0.0)
            {
                // 信頼度（issue #1270 E1）。0〜100で止める。画面には出さない（issue #1603）＝結果行にも並べない。
                m.Trust = MathUtil.Clamp(m.Trust + effect.Trust, 0.0, 100.0);
            }
            if (effect.Fame != 0.0)
            {
                // 名声（issue #1270 E1・#1467）。その場で動く（年度末の総括の保持率は通常どおり掛かる）。
                var before = m.Fame;
                m.Fame = MathUtil.Clamp(m.Fame + effect.Fame, 0.0, 100.0);
                var d = m.Fame - before;
                if (d != 0.0)
                {
                    parts.Add("名声 " + Signed(d));
                    if (d < 0) bad = true;
                }
            }
            if (effect.Cohesion != 0.0)
            {
                // 結束の上下（issue #1482）。合宿の夜の語らい・不和の解消など。
                GameSession.Current.AddCohesion(effect.Cohesion);
                parts.Add(effect.Cohesion > 0 ? "チーム状態が良くなった" : "チーム状態が悪くなった");
                if (effect.Cohesion < 0) bad = true;
            }
            if (effect.PressureNextMatch != 0)
            {
                // 次の公式戦1試合だけ自校側のプレッシャー指数に足す（issue #1467 P2）。重ねても積み増さない（大きい方）。
                GameSession.Current.AddPendingMatchPressure(effect.PressureNextMatch);
                parts.Add("次の公式戦のプレッシャー " + Signed(effect.PressureNextMatch));
            }
            if (parts.Count == 0) return null;

            var sentence = string.Join("、", parts.ToArray()) + (bad ? "" : "！");
            return bad ? PresentedEffect.Bad(sentence) : PresentedEffect.Good(sentence);
        }

        /// <summary>
        /// 選択肢つきイベントを週次抽選を通さずにキューへ積む（撮影ハーネス・デバッグ用。issue #945）。
        /// <paramref name="rollOverride"/> を渡すと好転/悪化の乱数をその値に差し替える
        /// （0＝どの対応でも好転・0.999＝どの対応でも悪化。確率は下限0.10・上限0.90に丸めてあるため）。
        /// 当事者を立てられない・選択肢を持たないイベントなら false。
        /// </summary>
        public static bool PushChoiceEvent(string eventId, double? rollOverride = null)
        {
            var e = Scheduler.Find(eventId);
            if (e == null || !e.HasChoices) return false;
            var rng = Rng(PushedChoicePurpose);
            var script = EventScheduler.PickScript(e, Scheduler.AbsoluteWeek, rng);
            var c = BuildChoiceEvent(new FiredEvent(e, GameClock.Week, script), rng);
            if (c == null) return false;
            if (rollOverride.HasValue) c.Pending.Roll = rollOverride.Value;
            _pending.Add(c);
            return true;
        }

        /// <summary>
        /// 選択肢つきイベント（issue #945）を組む。当事者 {player}・相手 {other} を <see cref="EventCast"/> で選び、
        /// 好転/悪化の乱数と6通りの結果の会話を<b>ここで確定させる</b>（選ぶまでは出さない）。
        /// </summary>
        private static PresentedEvent BuildChoiceEvent(FiredEvent f, IRandomSource rng)
        {
            KokoSim.Engine.Season.DevelopingPlayer subject, other;
            if (!f.Event.Cast.TryPick(RosterService.Active, CastIndex(), CaptainId(), out subject, out other))
                return null;

            var values = BuildValues();
            values["player"] = subject.Name;
            if (other != null) values["other"] = other.Name;
            AddCampValues(f.Event.Id, values);
            AddSeminarValues(f.Event.Id, values);

            var week = Scheduler.AbsoluteWeek;
            var salt = subject.Id;

            // 性格の匂わせ（issue #1599・オーナー決定2026-11-25の見せ方(b)）: 当事者の性格から「いちばん合う対応」を
            // 求め、それを匂わせる会話（hint: タグつき）を優先して選ぶ。f.Script（Fire 時点で当事者を知らずに
            // 引いた会話）は使わず、ここで当事者の性格が分かってから改めて引き直す。
            var personalityAxes = PersonalityAxes.Of(subject);
            var hint = EventChoiceResolver.BestMatchingStance(personalityAxes, GameSession.CohesionCoefficientsInUse);
            var script = EventScheduler.PickScript(f.Event, week, salt, rng, RosterService.HasOb,
                transferHint: null, personalityHint: hint);

            var outcomes = new Dictionary<(EventStance, bool), EventOutcome>();
            foreach (EventStance stance in System.Enum.GetValues(typeof(EventStance)))
                foreach (var improved in new[] { true, false })
                {
                    var o = EventChoiceResolver.PickOutcomeEntry(f.Event, stance, improved, week, salt, rng);
                    if (o != null) outcomes[(stance, improved)] = o;
                }

            var choices = new List<PresentedChoice>(f.Event.Choices.Count);
            var choiceDefs = new Dictionary<EventStance, EventChoice>();
            foreach (var c in f.Event.Choices)
            {
                choices.Add(new PresentedChoice { Stance = c.Stance, Label = EventTextFormat.Apply(c.Label, values) });
                choiceDefs[c.Stance] = c;
            }

            return new PresentedEvent
            {
                Id = f.Event.Id,
                FeedText = EventTextFormat.Apply(f.Event.Text, values),
                Lines = ResolveLines(script, values),
                Effect = null,
                Choices = choices,
                Pending = new PendingChoice
                {
                    SubjectId = subject.Id,
                    Roll = EventChoiceResolver.Roll(f.Event, week, salt, rng),
                    Values = values,
                    Outcomes = outcomes,
                    Choices = choiceDefs,
                    SubjectName = subject.Name,
                    TeamManagerPortrait = ManagerService.Manager.TeamManagerPortrait,
                },
            };
        }

        /// <summary>
        /// 監督が対応を選んだ（issue #945）。好転の確率を<b>いまの</b>当事者の性格と主将の統率力で出し、発火時に引いた
        /// 乱数と比べて好転/悪化を決め、結束を動かし（振れ幅は対応ごとに違う。叱る＝大きく振れる／話を聞く＝小さく安全／
        /// 主将に任せる＝主将の統率力次第。issue #1599）、結果の会話と結果行を会話の後ろに足す。
        /// 2回目以降の呼び出し・選択肢の無いイベントは何もしない（二重に結束を動かさない）。戻り値＝好転したか。
        /// </summary>
        public static bool Choose(PresentedEvent e, EventStance stance)
        {
            if (e == null || !e.AwaitingChoice || e.Pending == null) return false;
            var pending = e.Pending;
            SaveGameIO.MarkProgress();   // 日も週も進まない進行（issue #2934）

            var subject = FindActive(pending.SubjectId);
            var axes = subject != null ? PersonalityAxes.Of(subject) : PersonalityAxes.Neutral;
            var captainPower = EventChoiceResolver.CaptainPower(Captain());
            EventChoice def;
            var p = pending.Choices != null && pending.Choices.TryGetValue(stance, out def)
                ? EventChoiceResolver.ImproveProbability(def, axes, captainPower, GameSession.CohesionCoefficientsInUse)
                : EventChoiceResolver.ImproveProbability(stance, axes, captainPower, GameSession.CohesionCoefficientsInUse);
            var improved = EventChoiceResolver.Improved(pending.Roll, p);

            // 結束が動くのは選手間のもめ事への対応だけ（学業配慮は信頼度だけ・issue #1270）。
            var parts = new List<string>();
            var bad = false;
            if (EventStances.MovesCohesion(stance))
            {
                GameSession.Current.ApplyCohesionEvent(stance, improved, captainPower);
                parts.Add(improved ? "チーム状態が良くなった" : "チーム状態が悪くなった");
                bad = !improved;
            }

            EventOutcome outcome;
            pending.Outcomes.TryGetValue((stance, improved), out outcome);
            var outcomeHasCohesion = outcome != null && outcome.EffectOrNone.Cohesion != 0.0;
            // 合宿の決断（issue #1482）: 「する」は倍率が効き（練習適用側）・費用は年度末に引かれ・結束が上がる。
            // 「しない」は三つともなくなる。週の頭の結束の上乗せはここで取り戻す（GameSession.DecideCamp）。
            if (EventStances.IsCampDecision(stance))
            {
                var winter = e.Id == WinterCampEventId;
                var attend = stance == EventStance.CampJoin;
                GameSession.Current.DecideCamp(winter, attend);
                if (attend)
                {
                    var cal = new KokoSim.Engine.Season.SeasonCalendar();
                    var mult = cal.CampMultiplier(winter ? cal.WinterCampWeek : cal.SummerCampWeek, TrainingWeek.Coefficients);
                    parts.Add("今週の経験値 ×" + mult.ToString("0.0"));
                    if (!outcomeHasCohesion) parts.Add("チーム状態が良くなった");
                }
            }
            // 春季大会の参加確認（issue #1813）: 「辞退する」を選ぶとその年度の春季県大会には入らず、夏はノーシード。
            // 辞退した週はふつうの練習週で、ほかの罰は無い。結果行は決めた中身をそのまま言う。
            if (EventStances.IsSpringDecision(stance))
            {
                var enter = stance == EventStance.SpringEnter;
                GameSession.Current.DecideSpring(enter);
                parts.Add(enter ? "来週から春季大会" : "夏はノーシード");
                bad = !enter;
            }
            // 指導者講習会の決断（issue #1483）: 「参加する」は費用を払ってその場でテーマの指導力が上がる（確定・抽選なし）。
            // 「見送る」は何も起きない。結果行は実際に動いた量で書く。
            if (stance == EventStance.SeminarJoin)
            {
                var m = ManagerService.Manager;
                var area = ManagerService.SeminarThemeThisYear();
                var before = ManagerGrowthText.CoachingOf(m, area);
                var funds = m.Funds;
                if (ManagerService.AttendSeminar())
                {
                    parts.Add(ManagerGrowthText.AreaLabel(area) + "指導 " + Signed(ManagerGrowthText.CoachingOf(m, area) - before));
                    parts.Add("部費 " + Signed(m.Funds - funds) + " 万");
                }
                else outcome = null;   // 払えず参加できなかったなら、参加した前提の会話は足さない（issue #3011）
            }
            // 結果ごとの効果（信頼度・練習効率など）。文は実際に動いた量で書く。
            var applied = outcome != null
                ? ApplyEffect(outcome.EffectOrNone, e.Id, pending.SubjectId, pending.SubjectName)
                : null;
            if (applied != null && applied.HasSentence)
            {
                parts.Add(applied.Sentence.TrimEnd('！'));
                if (applied.Tone == EffectTone.Bad) bad = true;
            }
            PresentedEffect effect = null;
            if (parts.Count > 0)
            {
                var sentence = string.Join("、", parts.ToArray()) + (bad ? "" : "！");
                effect = bad ? PresentedEffect.Bad(sentence) : PresentedEffect.Good(sentence);
            }
            var lines = new List<PresentedLine>(e.Lines);
            if (outcome != null)
                lines.AddRange(ResolveLines(outcome.Script, pending.Values, pending.TeamManagerPortrait));
            e.Lines = WithResult(lines, effect);
            e.Effect = effect;
            e.Choices = null;
            e.Pending = null;
            return improved;
        }

        /// <summary>当事者選びの番号（暦で決まる＝同じ週なら同じ人。<see cref="Subject"/> と同じ作法）。</summary>
        private static int CastIndex() => GameClock.YearIndex * 100 + GameClock.Week;

        private static KokoSim.Engine.Season.DevelopingPlayer Captain()
        {
            var roster = RosterService.Active;
            if (roster == null) return null;
            foreach (var p in roster) if (p.IsCaptain) return p;
            return null;
        }

        private static bool HasOtherNamed(KokoSim.Engine.Season.DevelopingPlayer self, string name)
        {
            var roster = RosterService.Active;
            if (roster == null) return false;
            foreach (var p in roster) if (!ReferenceEquals(p, self) && p.Name == name) return true;
            return false;
        }

        private static int CaptainId()
        {
            var c = Captain();
            return c == null ? int.MinValue : c.Id;
        }

        private static KokoSim.Engine.Season.DevelopingPlayer FindActive(int id)
        {
            var roster = RosterService.Active;
            if (roster == null) return null;
            foreach (var p in roster) if (p.Id == id) return p;
            return null;
        }

        /// <summary>会話の末尾に結果行を1本足す（結果が無ければそのまま）。</summary>
        internal static IReadOnlyList<PresentedLine> WithResult(IReadOnlyList<PresentedLine> lines, PresentedEffect effect)
        {
            if (effect == null || !effect.HasSentence) return lines;
            var list = new List<PresentedLine>(lines.Count + 1);
            list.AddRange(lines);
            list.Add(new PresentedLine { Who = EventRoles.Result, Name = "", Say = effect.Sentence });
            return list;
        }

        // 全角の符号（Oswald 時代に半角だと混植で高さが揃わなかった名残）。
        private static string Signed(double value)
            => (value >= 0 ? "＋" : "−") + System.Math.Round(System.Math.Abs(value)).ToString("0");

        /// <summary>
        /// 先頭の未提示イベントを<b>取り出さずに</b>見る（無ければ null）。
        /// 提示中に画面を離れても消えないよう、キューから外すのは見終わってから（<see cref="Complete"/>）。
        /// </summary>
        public static PresentedEvent Peek() => _pending.Count == 0 ? null : _pending[0];

        /// <summary>先頭のイベントを見終わった＝キューから外す。</summary>
        public static void Complete()
        {
            if (_pending.Count > 0) _pending.RemoveAt(0);
        }

        /// <summary>テスト・新規ゲーム用（スケジューラの状態とキューを捨てる）。</summary>
        public static void Clear()
        {
            _scheduler = null;
            _pending.Clear();
            _queuedThisWeek = 0;
        }

        /// <summary>セーブ保存: クールダウンと年次フラグ（issue #609・v9）。</summary>
        public static void Capture(SaveState s) => s.Events = EventSchedulerSaveState.From(Scheduler);

        /// <summary>
        /// セーブ復元: クールダウンと年次フラグを押し戻す。<b>キューは載せない</b>＝
        /// 未提示の場面が残っている間は <see cref="SaveGameIO.CanSave"/> が false（issue #1115）で、
        /// セーブ時のキューは必ず空。だから復元時も空に戻すだけでよい。
        /// </summary>
        public static void Restore(SaveState s)
        {
            _scheduler = null;                    // イベント表を読み直してから状態を据える
            _pending.Clear();
            _queuedThisWeek = 0;                  // 直前の進行で積んだ件数を持ち越さない（issue #3011）
            if (s.Events != null) s.Events.RestoreInto(Scheduler);
        }

        /// <summary>年度替わりで年次フラグを落とす（「今年はもう出た」の解除）。</summary>
        public static void OnYearChanged() => Scheduler.ResetAnnualFlags();

        /// <summary>
        /// 週次抽選の乱数（不変条件#2）。<see cref="KokoSim.Unity.Home.HomeState"/> の週次抽選と同じ作法で、
        /// 経過状態でなく<b>暦</b>から作る＝その週ならいつ引いても同じ結果。
        /// <b>大会日を混ぜる</b>のは、大会中は <see cref="GameClock.Week"/> が進まず
        /// <see cref="GameSession.TournamentDay"/> だけが進むため（混ぜないと大会をまたぐ週が同じ抽選を引く）。
        ///
        /// <para><paramref name="purpose"/>（issue #1228）: 同じ週に別の用途が同じ列の頭を引くと選択が相関するので、
        /// 週次抽選（0）以外の用途は固有の識別子を渡して別の列にする。</para>
        /// </summary>
        internal static IRandomSource Rng(ulong purpose = 0)
        {
            var day = GameSession.Current.SeedDay;
            var key = EventStream ^ purpose ^ ((ulong)day << 40) ^ (ulong)(GameClock.YearIndex * 100 + GameClock.Week);
            return new Xoshiro256Random(GameSeed.Master ^ key);
        }

        /// <summary>夏冬の合宿のイベント ID（issue #1482）。「合宿をしますか？」を出す2本。</summary>
        internal const string SummerCampEventId = "summer_camp";
        internal const string WinterCampEventId = "winter_camp";

        private static bool IsCampEvent(string id) => id == SummerCampEventId || id == WinterCampEventId;

        /// <summary>いまの収入から求めた合宿1回の費用（合宿費は収入に比例する・issue #2294）。固定はしない。</summary>
        private static double CampCostNow(bool winter)
        {
            var career = ManagerService.Coefficients;
            var m = ManagerService.Manager;
            return KokoSim.Engine.Career.CareerEngine.CampCost(winter,
                KokoSim.Engine.Career.CareerEngine.RegularIncome(m.Trust, m.Fame, career), career);
        }

        /// <summary>合宿の発火時に、その年度の合宿費を固定する（年度末の総括でこの額を引く。すでに決まっていれば何もしない）。</summary>
        private static void FixCampCost(bool winter) => GameSession.Current.FixCampCost(winter, CampCostNow(winter));

        /// <summary>
        /// 合宿のイベントの説明に差し込む費用・期間・倍率（issue #1482）。値は係数の正典（費用＝<see cref="ManagerService.Coefficients"/>・
        /// 倍率＝<see cref="TrainingWeek.CampMultiplier"/> と同じ元）から引く＝文に数字を直書きしない。
        /// </summary>
        private static void AddCampValues(string eventId, Dictionary<string, string> values)
        {
            if (!IsCampEvent(eventId)) return;
            var winter = eventId == WinterCampEventId;
            var cal = new KokoSim.Engine.Season.SeasonCalendar();
            var week = winter ? cal.WinterCampWeek : cal.SummerCampWeek;
            values["camp_cost"] = (GameSession.Current.CampCosts.For(winter) ?? CampCostNow(winter)).ToString("0");
            values["camp_weeks"] = KokoSim.Engine.Season.SeasonCalendar.CampWeeks.ToString();
            values["camp_mult"] = cal.CampMultiplier(week, TrainingWeek.Coefficients).ToString("0.0");
        }

        /// <summary>指導者講習会のイベント ID（issue #1483）。冬のオフに「参加しますか？」を出す。</summary>
        internal const string SeminarEventId = "coaching_seminar";

        /// <summary>
        /// 講習会の誘いに差し込む費用・上がる量・今年のテーマとその学び（issue #1483）。値は係数の正典
        /// （<see cref="ManagerService.GrowthCoefficients"/>）から引く＝文に数字を直書きしない。
        /// </summary>
        private static void AddSeminarValues(string eventId, Dictionary<string, string> values)
        {
            if (eventId != SeminarEventId) return;
            var c = ManagerService.GrowthCoefficients;
            var area = ManagerService.SeminarThemeThisYear();
            values["seminar_cost"] = c.SeminarCost.ToString("0");
            values["seminar_boost"] = c.SeminarBoost.ToString("0");
            values["area"] = ManagerGrowthText.AreaLabel(area);
            values["lesson"] = ManagerGrowthText.Lesson(area);
        }

        /// <summary>
        /// 差し込み語の値。<b>未知の語はここに入れない</b>＝<c>{key}</c> のまま画面に残り、
        /// data/events.yaml の書き間違いが絵で分かる（<see cref="EventTextFormat"/>）。
        /// </summary>
        internal static Dictionary<string, string> BuildValues()
        {
            return new Dictionary<string, string>
            {
                { "school", NationService.ManagerSchoolName },
                { "school_full", NationService.ManagerSchoolDisplayName },
                { "manager", ManagerService.Manager.Name },
                { "player", SubjectName() },
                { "count", FirstYearCount().ToString() },
            };
        }

        /// <summary>
        /// 会話の主役になる部員名。<b>いまは在籍部員から暦で決まる1人</b>で、
        /// イベントの効果（誰が故障したか等）は #610 以降で実体と結び付ける＝
        /// そのとき主役はイベント側から渡されるようになる。部員が居なければ空。
        /// </summary>
        private static string SubjectName()
        {
            var p = Subject();
            return p == null ? "" : p.Name;
        }

        /// <summary>会話の主役の選手Id（0＝居ない）。個人向けの効果（issue #615）が誰に付くかを決める。</summary>
        private static int SubjectId()
        {
            var p = Subject();
            return p == null ? 0 : p.Id;
        }

        private static KokoSim.Engine.Season.DevelopingPlayer Subject()
        {
            var roster = RosterService.Active;
            if (roster == null || roster.Count == 0) return null;
            var index = (GameClock.YearIndex * 100 + GameClock.Week) % roster.Count;
            return roster[index];
        }

        /// <summary>{count}＝1年生の人数（入学式の「新入部員 N名」）。</summary>
        private static int FirstYearCount()
        {
            var n = 0;
            var roster = RosterService.Active;
            if (roster != null)
                foreach (var p in roster) if (p.Grade == 1) n++;
            return n;
        }

        /// <param name="teamManagerPortrait">新しい側のマネージャーの立ち絵番号（0＝いまの番号）。</param>
        internal static IReadOnlyList<PresentedLine> ResolveLines(
            EventScript script, Dictionary<string, string> values, int teamManagerPortrait = 0)
        {
            var m = ManagerService.Manager;
            if (teamManagerPortrait <= 0) teamManagerPortrait = m.TeamManagerPortrait;
            var lines = new List<PresentedLine>(script.Lines.Count);
            foreach (var l in script.Lines)
            {
                var name = string.IsNullOrEmpty(l.Name) ? EventRoles.DefaultName(l.Who) : l.Name;
                var say = EventTextFormat.Apply(l.Say, values);
                if (say.Length == 0 && l.Say.Length > 0) continue;   // 言えることが無い差し込み語だけの行は出さない（大敗の報告・issue #3571）
                lines.Add(new PresentedLine
                {
                    Who = l.Who,
                    Name = EventTextFormat.Apply(name, values),
                    Say = say,
                    Painted = TalkColors.Paint(EventTalkWords.Split(l.Say, values)),
                    Portrait = l.Who == EventRoles.TeamManager ? teamManagerPortrait
                        : l.Who == EventRoles.TeamManagerOutgoing ? m.OutgoingTeamManagerPortrait
                        : 0,
                });
            }
            return lines;
        }
    }
}
