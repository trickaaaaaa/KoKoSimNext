using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Broadcast;
using KokoSim.Unity.Components;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 交代・伝令のテロップ（球場の掲示板）の組み立てと、名前の札が返る順番。見た目の収まりは撮影レシピ sub-telop-board で見る。
    /// </summary>
    public class SubTelopViewTests
    {
        private static TelopRow Row(string kind, int order, string mark, int number, string name, string old, int oldNumber = 1)
            => new TelopRow(kind, order > 0 ? order + "番" : "", number, name, "", old) { OrderNumber = order, PositionMark = mark, OutNumber = old != null ? oldNumber : 0 };

        private static (SubTelopView View, VisualElement Host) Show(bool corner, params TelopRow[] rows)
        {
            var host = new VisualElement();
            var parent = new VisualElement();
            parent.Add(host);
            var view = new SubTelopView(host);
            view.Show(new TelopCard(false, rows), "桜丘", corner);
            return (view, host);
        }

        private static List<string> Texts(VisualElement host, string cls)
            => host.Query<VisualElement>(className: cls).ToList().Select(c => c.Q<Label>(className: "sub-telop__text").text).ToList();

        private static VisualElement Name(VisualElement host, string text)
            => host.Query<VisualElement>(className: "sub-telop__flap").ToList().Single(f => f.Q<Label>().text == text);

        private static bool Shown(VisualElement flap) => flap.style.visibility.value == Visibility.Visible;

        [Test]
        public void OneSubstitution_ShowsTheOldNameFirst_ThenFlipsToTheNewOne()
        {
            var (view, host) = Show(false, Row("投手交代", 9, "投", 10, "庄司 亮太", "遠藤 琉生"));
            Assert.That(host.Q<Label>(className: "sub-telop__team").text, Is.EqualTo("桜丘"));
            Assert.That(host.Q<Label>(className: "sub-telop__kind").text, Is.EqualTo("投手交代"));
            Assert.That(Texts(host, "sub-telop__cell--order"), Is.EqualTo(new[] { "9" }));
            Assert.That(Texts(host, "sub-telop__cell--pos"), Is.EqualTo(new[] { "投" }));
            Assert.That(host.Q(className: "sub-telop__cell--kind"), Is.Null, "1人のときは種類の列を出さない（見出しにある）");

            Assert.That(host.Q(className: "sub-telop__cell--order").Q<Label>(className: "sub-telop__unit").text, Is.EqualTo("番"), "打順には番を付ける");
            Assert.That(host.Q(className: "sub-telop__cell--num").Query<Label>(className: "sub-telop__no").ToList().Count, Is.EqualTo(2), "背番号は、前の札も新しい札も枠付き");

            var old = Name(host, "遠藤 琉生");
            var now = Name(host, "庄司 亮太");
            view.Tick(SubTelopView.FlipAtSeconds - 0.05f);
            Assert.That((Shown(old), Shown(now)), Is.EqualTo((true, false)), "返る前は、退く選手の名前");
            Assert.That((Shown(Name(host, "1")), Shown(Name(host, "10"))), Is.EqualTo((true, false)), "背番号も、退く選手のもの");
            view.Tick(SubTelopView.FlipAtSeconds + SubTelopView.FlipCloseSeconds + SubTelopView.FlipOpenSeconds + 0.01f);
            Assert.That((Shown(old), Shown(now)), Is.EqualTo((false, true)), "返ったあとは、入る選手の名前だけ");
            Assert.That((Shown(Name(host, "1")), Shown(Name(host, "10"))), Is.EqualTo((false, true)), "背番号も名前と一緒に返る");
            Assert.That(now.style.scale.value.value.y, Is.EqualTo(1f).Within(1e-3f));
        }

        [Test]
        public void SeveralPlayers_FlipOneAfterAnother_AndTheColumnsKeepTheirRows()
        {
            var (view, host) = Show(false,
                Row("投手交代", 0, "投", 10, "庄司 亮太", "遠藤 琉生"),       // DH制の投手＝打順の外
                Row("守備交代", 5, "左", 12, "越川 遥斗", "根来 瑛大"),
                Row("守備位置変更", 3, "右", 8, "藤木 優希", null));           // だれも退かない
            Assert.That(host.Q<Label>(className: "sub-telop__kind").text, Is.EqualTo("選手交代"));
            Assert.That(Texts(host, "sub-telop__cell--kind"), Is.EqualTo(new[] { "投手交代", "守備交代", "守備位置変更" }));
            Assert.That(Texts(host, "sub-telop__cell--order"), Is.EqualTo(new[] { "", "5", "3" }), "打順の無い人も升目は残す＝行がずれない");

            view.Tick(SubTelopView.FlipAtSeconds + SubTelopView.FlipCloseSeconds + 0.1f);
            Assert.That(Shown(Name(host, "庄司 亮太")), Is.True);
            Assert.That(Shown(Name(host, "越川 遥斗")), Is.False, "2人目は少し遅れて返る");
            view.Tick(view.MinSeconds);
            Assert.That(Shown(Name(host, "越川 遥斗")), Is.True);
            Assert.That(Name(host, "藤木 優希").style.visibility.keyword, Is.EqualTo(StyleKeyword.Null), "退く選手がいない人の札は動かない");
        }

        /// <summary>札の合わせ目の線は文字の後ろ。前に出すと、守備位置の「一」「三」や名前の「一」が線に隠れて読めない。</summary>
        [Test]
        public void TheHinge_IsDrawnBehindEveryCharacter()
        {
            var (_, host) = Show(false, Row("守備交代", 3, "一", 11, "山田　健一", "三浦　一"), Row("守備交代", 5, "三", 12, "一ノ瀬 三郎", null));
            Assert.That(Name(host, "山田 健一"), Is.Not.Null, "姓と名の間は半角に詰める");
            var hinges = host.Query<VisualElement>(className: "sub-telop__hinge").ToList();
            Assert.That(hinges.Count, Is.EqualTo(2 * 3 + 3 + 3), "種類・打順・位置の升目と、名前の札3枚・背番号の札3枚");
            foreach (var h in hinges)
            {
                Assert.That(h.parent.IndexOf(h), Is.EqualTo(0), h.parent.Q<Label>().text);
            }
        }

        [Test]
        public void ManyPlayers_StayUntilTheLastNameCanBeRead()
        {
            var rows = Enumerable.Range(1, 9).Select(i => Row("守備交代", i, "左", 10 + i, "選手 " + i, "前 " + i)).ToArray();
            var (view, host) = Show(false, rows);
            Assert.That(host.Q(className: "sub-telop--dense"), Is.Not.Null, "6人以上は行を低くして盤面に収める");
            Assert.That(view.MinSeconds, Is.GreaterThan(SubTelopView.FlipAtSeconds + 8 * SubTelopView.FlipStaggerSeconds + 1f));
        }

        [Test]
        public void Messenger_GoesToTheCorner_WithNoFlip()
        {
            var (view, host) = Show(true, Row("伝令", 0, "", 11, "檜山 陸", null));
            Assert.That(host.ClassListContains("sub-telop--corner"), Is.True);
            Assert.That(host.Q(className: "sub-telop__cell--order"), Is.Null);
            Assert.That(host.Q(className: "sub-telop__cell--pos"), Is.Null, "伝令に守備位置は出さない");
            Assert.That(view.MinSeconds, Is.EqualTo(0f));

            view.Show(new TelopCard(false, new[] { Row("伝令", 0, "", 0, "記録員", null) }), "桜丘");
            Assert.That(host.ClassListContains("sub-telop--corner"), Is.False, "前の1枚の置き場所を持ち越さない");
            Assert.That(host.Q(className: "sub-telop__cell--num"), Is.Null, "記録員に背番号の升目は出さない");
        }
    }
}
