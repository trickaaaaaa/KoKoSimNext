using System.Collections.Generic;
using KokoSim.Engine.Career;
using KokoSim.Engine.Season.Events;
using KokoSim.Unity.Components;
using KokoSim.Unity.Shell;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Home
{
    /// <summary>
    /// イベントのノベル提示（設計書03 §5 / 06 §3.10・issue #609）。案B「トップバー残し・立ち絵中」＝
    /// トップバーは残したまま、本文域（ヒーロー帯＋3カラム）をこの面と入れ替える。
    ///
    /// <para>会話は<b>発火時に確定済み</b>（<see cref="EventService"/>）で、ここは1行ずつ送るだけ。
    /// 面のどこを押しても次の行へ進み、最後の行で閉じる。キューに次のイベントが残っていれば続けて開く。</para>
    ///
    /// <para><b>クリックは <c>PointerDownEvent</c> で採る</b>（UI-BUILD-METHOD の落とし穴＝ClickEvent は
    /// down/up の対に依存する）。閉じたあとの復帰（hero/dash を戻す）は呼び出し側の
    /// <paramref name="onClosed"/> に任せる＝この型は自分の面の外を触らない。</para>
    /// </summary>
    public sealed class EventNovelView
    {
        private readonly VisualElement _root;       // ev-novel
        private readonly VisualElement _speakerRow;
        /// <summary>名前と下線に色を持つ役割（KokoSimTheme.uss の .ev__speaker--*。issue #3573）。</summary>
        internal static readonly string[] WhoColors =
        {
            EventRoles.TeamManager, EventRoles.TeamManagerOutgoing, EventRoles.Captain, EventRoles.Manager, EventRoles.Player, EventRoles.Scout,
            EventRoles.Principal, EventRoles.Ob, EventRoles.Local,
        };
        private readonly VisualElement _portrait;
        private readonly VisualElement _portraitImage;
        private readonly VisualElement _background; // 場面の背景（issue #1516）
        private readonly VisualElement _choices;    // 監督の対応の3択（issue #945・舞台の上に重ねて縦並び＝#2290）
        private readonly Label _eyebrow, _role, _speaker, _say, _progress, _hint, _skip;
        private readonly System.Action _onClosed;
        private readonly EventCallback<PointerDownEvent> _click;
        private readonly EventCallback<PointerDownEvent> _skipClick;

        private PresentedEvent _event;
        private int _line;

        public EventNovelView(VisualElement root, System.Action onClosed)
        {
            _root = root;
            _onClosed = onClosed;
            _portrait = root?.Q<VisualElement>("ev-portrait");
            _portraitImage = root?.Q<VisualElement>("ev-portrait-image");
            _background = root?.Q<VisualElement>("ev-bg");
            _eyebrow = root?.Q<Label>("ev-eyebrow");
            _role = root?.Q<Label>("ev-portrait-role");
            _speaker = root?.Q<Label>("ev-speaker");
            _speakerRow = root?.Q("ev-speaker-row");
            _say = root?.Q<Label>("ev-say");
            _progress = root?.Q<Label>("ev-progress");
            _hint = root?.Q<Label>("ev-hint");
            _choices = root?.Q<VisualElement>("ev-choices");
            _skip = root?.Q<Label>("ev-skip");

            _click = _ => Advance();
            if (_root != null) _root.RegisterCallback(_click);
            // 飛ばす（issue #1496）。押下は面へ伝わると1行送りも走るので、ここで止める。
            _skipClick = evt => { evt.StopPropagation(); Skip(); };
            if (_skip != null) _skip.RegisterCallback(_skipClick);
        }

        /// <summary>画面を離れるときの後始末（多重登録の防止＝OnDisable から呼ぶ）。</summary>
        public void Dispose()
        {
            if (_root != null && _click != null) _root.UnregisterCallback(_click);
            if (_skip != null && _skipClick != null) _skip.UnregisterCallback(_skipClick);
        }

        /// <summary>
        /// キューの先頭を開く。積まれていなければ何もせず false（呼び出し側は通常のホームを描く）。
        /// </summary>
        public bool OpenNext()
        {
            if (_root == null) return false;
            // キューから外すのは見終わってから（<see cref="EventService.Complete"/>）＝
            // 途中で他のタブへ移っても会話が消えず、ホームへ戻れば離れた行の続きから読める（issue #2408）。
            var next = EventService.Peek();
            if (next == null || next.LinesRead) return false;   // 読み終えたお披露目は会話でなく演出が続く

            _event = next;
            _line = next.CurrentLine;
            _root.style.display = DisplayStyle.Flex;
            RenderLine();
            return true;
        }

        /// <summary>1行送る。最後の行を過ぎたら閉じ、次のイベントが残っていれば続けて開く。</summary>
        internal void Advance()
        {
            if (_event == null) return;
            // 3択を出している間は面のクリックで進めない（選ぶまで待つ）。選択肢のボタンの押下も
            // 面へ伝わってくるが、選んだ時点で AwaitingChoice が落ちるのでここでは止まらない＝二重送りはしない
            // （ボタン側は Clickable＝押して離したときに発火するので、面の PointerDown が先に来てここで止まる）。
            if (ShowingChoices) return;
            _line++;
            if (_line < _event.Lines.Count) { RenderLine(); return; }

            // 新入部員のお披露目: 監督のひとことの後に演出が続く。キューから外すのは演出を見終わってから。
            if (EventService.IsFreshmanShowcase(_event.Id)) { _event.LinesRead = true; Close(); return; }

            _event = null;
            EventService.Complete();     // ここで初めてキューから外す（見終わった）
            if (OpenNext()) return;      // 同じ週に2件以上発火したときは続けて見せる
            Close();
        }

        /// <summary>
        /// 会話を飛ばす（赴任イベント・チュートリアル・issue #1496）。最後の行へ進める＝選択肢のある会話は
        /// 「分かった／もう説明はいらない」が開き、無い会話は最後の行の次のクリックで閉じる。
        /// </summary>
        private void Skip()
        {
            if (_event == null || !_event.Skippable || ShowingChoices) return;
            var last = _event.Lines.Count - 1;
            if (_line >= last) return;
            _line = last;
            RenderLine();
        }

        private void Close()
        {
            _event = null;
            if (_root != null) _root.style.display = DisplayStyle.None;
            if (_onClosed != null) _onClosed();
        }

        /// <summary>最後の台詞まで来て、まだ対応を選んでいない（3択を出す段）か。</summary>
        private bool ShowingChoices
            => _event != null && _event.AwaitingChoice && _line >= _event.Lines.Count - 1;

        /// <summary>
        /// 対応を選んだ（issue #945）。結束を動かして結果の会話と結果行を会話の後ろに足し、次の行（結果の会話の頭）へ進む。
        /// </summary>
        internal void Choose(KokoSim.Engine.Season.Events.EventStance stance)
        {
            if (_event == null || !_event.AwaitingChoice) return;
            EventService.Choose(_event, stance);
            _line++;
            if (_line < _event.Lines.Count) { RenderLine(); return; }
            Advance();
        }

        /// <summary>
        /// 値つきの選択肢を選んだ（スカウトの契約・分野。issue #1064）。選んだ内容の結果の会話が足されるので、
        /// 対応の選択（<see cref="Choose"/>）と同じく次の行（足された会話の頭）へ進む。
        /// 続けて聞くことがあれば、足された会話の最後の行で次の選択肢が開く。
        /// </summary>
        private void ChooseMenu(int value)
        {
            if (_event == null || !_event.AwaitingChoice) return;
            if (!EventService.PickMenu(_event, value)) return;
            _line++;
            if (_line < _event.Lines.Count) { RenderLine(); return; }
            Advance();
        }

        private void RenderChoices()
        {
            if (_choices == null) return;
            _choices.Clear();
            var open = ShowingChoices;
            _choices.EnableInClassList("ev__choices--open", open);
            if (!open) return;
            if (_event.Menu != null && _event.Menu.Count > 0)
            {
                foreach (var item in _event.Menu)
                {
                    var value = item.Value;
                    _choices.Add(UiComponents.ChoiceButton(item.Label, () => ChooseMenu(value)));
                }
                return;
            }
            foreach (var c in _event.Choices)
            {
                var stance = c.Stance;
                _choices.Add(UiComponents.ChoiceButton(c.Label, () => Choose(stance)));
            }
        }

        private void RenderLine()
        {
            _event.CurrentLine = _line;
            var line = _event.Lines[_line];
            var narration = EventRoles.IsNarration(line.Who);
            var result = EventRoles.IsResult(line.Who);

            if (_eyebrow != null) _eyebrow.text = "今週の出来事";
            if (_background != null) EventScenes.ApplyBackground(_background, _event.Id);

            // 立ち絵。地の文・結果行は話者が居ないのでスロットごと消す（空の枠を残すと「絵が抜けている」ように見える）。
            if (_portrait != null)
            {
                _portrait.EnableInClassList("ev-por--none", narration || result);
                _portrait.EnableInClassList("ev-por--photo", EventPortraits.HasImage(line.Who));
                if (_role != null) _role.text = EventPortraits.RoleLabel(line.Who);
                if (_portraitImage != null) EventPortraits.ApplyImageClass(_portraitImage, line.Who, line.Portrait);
            }

            if (_speaker != null)
            {
                _speaker.text = line.Name ?? "";
                foreach (var r in WhoColors) _speaker.EnableInClassList("ev__speaker--" + r, r == line.Who);   // 名前と下線の色
                _speakerRow?.EnableInClassList("ev__speaker-row--none", string.IsNullOrEmpty(line.Name));   // 話者のいない行は下線ごと消す
            }
            if (_say != null)
            {
                _say.text = line.Painted ?? line.Say ?? "";
                _say.EnableInClassList("ev__say--narration", narration);
                // 結果行（監督指示 2026-08-19）: 太字＋色で会話の中に「誰の・何が・いくつ」を言い切る。
                // 色は通知フィードの Up/Warn と同じ意味づけ（吉報＝空の青／凶報＝警告色）。
                // 太字は会話の文字すべてに付ける（UXML の .f-body-bd・issue #3573）。結果行は色と大きさで見分ける。
                var bad = result && _event.Effect != null && _event.Effect.Tone == EffectTone.Bad;
                _say.EnableInClassList("ev__say--result", result);
                _say.EnableInClassList("ev__say--result-bad", bad);
            }

            // 何行の会話の何行目か（残りが見えないと読み飛ばしていいのか判断できない）。
            if (_progress != null) _progress.text = (_line + 1) + " / " + _event.Lines.Count;
            // 「閉じる」と言えるのは、この会話の最後の行で、かつ<b>自分の後ろに</b>控えが無いときだけ
            // （先頭は見終わるまでキューに残るので Count は 1 以下＝自分だけ）。
            if (_hint != null)
                _hint.text = _line + 1 < _event.Lines.Count || EventService.Pending.Count > 1
                             || EventService.IsFreshmanShowcase(_event.Id)
                    ? "クリックで次へ"
                    : "クリックで閉じる";
            // 3択を出している間は「クリックで次へ」を消す（面を押しても進まないので嘘になる）。
            if (_hint != null) _hint.EnableInClassList("ev__hint--none", ShowingChoices);
            // 飛ばせるのは赴任イベント・チュートリアルの、最後の行より前だけ。
            if (_skip != null)
                _skip.EnableInClassList("ev__skip--open", _event.Skippable && _line < _event.Lines.Count - 1);
            RenderChoices();
        }
    }

    /// <summary>
    /// イベントの場面→背景の対応（issue #1516）。場面はイベント定義（data/events.yaml の <c>scene:</c>）が正典で、
    /// ここはそれを USS のクラス（<c>ev__bg--場所</c>）へ写すだけ＝<b>背景の差し替え口はこの1か所</b>。
    /// 定義が見つからないイベントは背景を出さない（従来の土色の舞台のまま）。
    /// </summary>
    public static class EventScenes
    {
        private static readonly EventScene[] All = (EventScene[])System.Enum.GetValues(typeof(EventScene));

        public static string ClassFor(EventScene scene) => "ev__bg--" + scene.ToString().ToLowerInvariant();

        /// <summary>背景要素に場面のクラスだけを立てる（前のイベントの残り香を消してから）。</summary>
        public static void ApplyBackground(VisualElement el, string eventId)
        {
            foreach (var s in All) el.RemoveFromClassList(ClassFor(s));
            var def = string.IsNullOrEmpty(eventId) ? null : EventService.Scheduler?.Find(eventId);
            if (def != null) el.AddToClassList(ClassFor(def.Scene));
        }
    }

    /// <summary>
    /// 役割ID→立ち絵の対応（issue #609）。絵のある役割は <c>ImageRoles</c>（監督・マネージャー新旧・部員・主将・スカウト）、
    /// 無い役割（OB・校長・関係者）は単色シルエット＋役割名。ここが唯一の差し替え口になる。
    /// 役割を足すときは、名前の表 <c>Labels</c> に加え、絵を付けるなら <c>ImageRoles</c> と
    /// USS の <c>ev-por__image--役割</c> も要る（マネージャーは10人の絵から番号で選ぶ）。
    /// 既定の話者名は engine の <see cref="EventRoles.DefaultName"/> が正典で、ここでは持たない
    /// （2箇所に置くと data/events.yaml の name 省略時だけ食い違う）。
    /// </summary>
    public static class EventPortraits
    {
        private static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
        {
            { EventRoles.Manager, "監督" },
            { EventRoles.Player, "部員" },
            { EventRoles.TeamManager, "マネージャー" },
            { EventRoles.TeamManagerOutgoing, "マネージャー" },
            { EventRoles.Ob, "OB" },
            { EventRoles.Scout, "スカウト" },
            { EventRoles.Principal, "校長" },
            { EventRoles.Captain, "主将" },
            { EventRoles.Local, "関係者" },
        };

        /// <summary>立ち絵の下に添える役割名（未知の役割は空＝シルエットだけ出す）。</summary>
        public static string RoleLabel(string who)
        {
            string label;
            return Labels.TryGetValue(who ?? "", out label) ? label : "";
        }

        /// <summary>
        /// 実写ポートレートが用意されている役割（Assets/UI/Images/portraits/・issue
        /// manager-npc-replaces-coach-speaker・2026-08-29）。無い役割は単色シルエットのまま。
        /// 部員と主将は同じ絵（player.png）を使う（2026-11-22 ユーザー決定）。
        /// </summary>
        private static readonly string[] ImageRoles =
        {
            EventRoles.Manager, EventRoles.TeamManager, EventRoles.TeamManagerOutgoing,
            EventRoles.Player, EventRoles.Captain, EventRoles.Scout,
        };

        public static bool HasImage(string who) => System.Array.IndexOf(ImageRoles, who) >= 0;

        /// <summary>
        /// ポートレート要素に役割の画像クラスだけを立てる（他役割の残り香を消してから）。
        /// マネージャー（<see cref="EventRoles.TeamManager"/> / <see cref="EventRoles.TeamManagerOutgoing"/>）は
        /// 10人の立ち絵（tm01〜tm10）から今の番号で選ぶ（issue #1430）。新しい側は今のマネージャー
        /// （<see cref="Manager.TeamManagerPortrait"/>）、引退する側は入れ替わりの直前に控えた番号
        /// （<see cref="Manager.OutgoingTeamManagerPortrait"/>）を使う。
        /// <paramref name="portrait"/> は会話を積んだ時点に控えた番号（0＝控え無し＝今の番号）で、
        /// 入れ替えの前に積まれた会話が後で開かれても積んだときの絵で話す（issue #1737）。
        /// </summary>
        public static void ApplyImageClass(VisualElement el, string who, int portrait = 0)
        {
            foreach (var role in ImageRoles) el.RemoveFromClassList("ev-por__image--" + role);
            for (var i = 1; i <= TeamManagerLifecycle.PortraitCount; i++)
                el.RemoveFromClassList("ev-por__image--team_manager-" + i.ToString("00"));
            if (!HasImage(who)) return;
            if (who == EventRoles.TeamManager || who == EventRoles.TeamManagerOutgoing)
            {
                if (portrait < 1)
                    portrait = who == EventRoles.TeamManagerOutgoing
                        ? ManagerService.Manager.OutgoingTeamManagerPortrait
                        : ManagerService.Manager.TeamManagerPortrait;
                if (portrait < 1 || portrait > TeamManagerLifecycle.PortraitCount) portrait = 1;
                el.AddToClassList("ev-por__image--team_manager-" + portrait.ToString("00"));
                return;
            }
            el.AddToClassList("ev-por__image--" + who);
        }
    }
}
