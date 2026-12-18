using System.Linq;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// ブラウザ版の校名は入力欄の代わりに候補から選ぶ（#1323・2026-11-24 オーナー決定）。
    /// ブラウザ版には日本語入力が無く、入力欄では英数字しか打てない。
    /// </summary>
    public class BrowserNamePickerTests
    {
        private const int Tochigi = 8;

        [TearDown]
        public void ResetPlatform() => BuildPlatform.ForceBrowserInEditor = false;

        private static (VisualElement Line, TextField Field, VisualElement Host) Build()
        {
            var line = new VisualElement();
            var field = new TextField { name = "nm" };
            line.Add(field);
            var host = new VisualElement();
            return (line, field, host);
        }

        [Test]
        public void InBrowser_HidesTheFieldAndShowsItsValue()
        {
            BuildPlatform.ForceBrowserInEditor = true;
            var (line, field, host) = Build();
            var picker = new BrowserNamePicker(field, host, "btn", "shown");

            Assert.IsTrue(picker.Active);
            Assert.AreEqual(DisplayStyle.None, field.style.display.value, "入力欄が見えたまま");
            var shown = line.Q<Label>("nm-shown");
            Assert.IsNotNull(shown, "値を出すラベルが入力欄の隣に無い");
            Assert.AreEqual("―", shown.text);

            picker.Choose("宇都宮");
            Assert.AreEqual("宇都宮", field.value, "選んだ候補が入力欄に入らない（検証・確定は入力欄を読む）");
            Assert.AreEqual("宇都宮", shown.text, "選んだ候補が表示に反映されない");

            field.SetValueWithoutNotify("小山");
            picker.Sync();
            Assert.AreEqual("小山", shown.text);
        }

        private static (BrowserNamePicker Picker, TextField Field, VisualElement Host) BuildOpen()
        {
            BuildPlatform.ForceBrowserInEditor = true;
            var (_, field, host) = Build();
            var picker = new BrowserNamePicker(field, host, "btn");
            picker.SetCandidates(Tochigi);
            picker.OpenPopup();
            return (picker, field, host);
        }

        [Test]
        public void InBrowser_HostHoldsOnlyTheOpenButton_AndThePopupListsEveryPlace()
        {
            var (_, _, host) = BuildOpen();

            Assert.AreEqual(1, host.Query<Button>(className: "name-open").ToList().Count, "開くボタンが1つでない");
            Assert.AreEqual(1, host.Query<Button>().ToList().Count(b => b.ClassListContains("btn")), "候補の置き場にボタンが散らばっている");
            var places = host.Query<Button>(className: "name-cand").ToList().Select(b => b.text).ToList();
            CollectionAssert.AreEqual(BrowserNamePicker.PlacesOf(Tochigi), places, "県の地名が全部並んでいない");
            Assert.Greater(places.Count, BrowserNamePicker.CandidateCount, "地名が先頭6つのまま");
        }

        [Test]
        public void InBrowser_SuffixRowStartsWithNoneThenThePickerSuffixes()
        {
            var (_, _, host) = BuildOpen();

            var chips = host.Query<Button>(className: "name-suffix").ToList().Select(b => b.text).ToList();
            var expected = new[] { "なし" }.Concat(SchoolNameVocabProvider.Default.PickerSuffixes).ToList();
            CollectionAssert.AreEqual(expected, chips);
            Assert.GreaterOrEqual(chips.Count, 12, "語の表が試作の12語に足りない");
        }

        [Test]
        public void PickingAPlaceAndSuffix_SetsTheCombinedNameOnTheField()
        {
            var (picker, field, _) = BuildOpen();
            var place = BrowserNamePicker.PlacesOf(Tochigi)[0];

            picker.PickPlace(place);
            Assert.AreEqual(place, field.value, "語が「なし」のときは地名そのまま");
            picker.PickSuffix("東");
            Assert.AreEqual(place + "東", field.value);
            picker.PickSuffix("");
            Assert.AreEqual(place, field.value, "「なし」で語が外れない");
        }

        [Test]
        public void SuffixThatWouldPassTheStemLimit_IsDisabledAndIgnored()
        {
            var (picker, field, host) = BuildOpen();
            var long7 = "あいうえおかき";   // 7字＝語は1字までしか付かない
            Assert.IsTrue(BrowserNamePicker.Fits(long7, "東"));
            Assert.IsFalse(BrowserNamePicker.Fits(long7, "中央"), "8字を超える組み合わせが通る");

            picker.PickPlace(long7);
            var chips = host.Query<Button>(className: "name-suffix").ToList();
            var byText = chips.ToDictionary(b => b.text);
            Assert.IsTrue(byText["東"].enabledSelf);
            Assert.IsFalse(byText["中央"].enabledSelf, "8字超の語が押せる");
            Assert.IsFalse(byText["学園"].enabledSelf);

            picker.PickSuffix("中央");
            Assert.AreEqual(long7, field.value, "押せない語が値に入った");
        }

        [Test]
        public void ChangingToALongerPlace_DropsASuffixThatNoLongerFits()
        {
            var (picker, field, _) = BuildOpen();
            picker.PickPlace("あい");
            picker.PickSuffix("中央");
            Assert.AreEqual("あい中央", field.value);

            picker.PickPlace("あいうえおか");   // 6字＋中央＝8字は収まる
            Assert.AreEqual("あいうえおか中央", field.value);
            picker.PickPlace("あいうえおかき");   // 7字＋中央＝9字は収まらない
            Assert.AreEqual("あいうえおかき", field.value, "収まらない語が残った");
        }

        [Test]
        public void EveryPlaceOfEveryPrefecture_FitsWithoutASuffix()
        {
            for (var id = 0; id < 47; id++)
                foreach (var place in BrowserNamePicker.PlacesOf(id))
                    Assert.IsTrue(BrowserNamePicker.Fits(place, ""), $"県{id}の地名「{place}」が上限を超えている");
        }

        [Test]
        public void Popup_CloseRemovesIt_AndSetCandidatesResetsThePick()
        {
            var (picker, field, host) = BuildOpen();
            Assert.IsNotNull(host.Q("name-popup"));
            picker.PickPlace(BrowserNamePicker.PlacesOf(Tochigi)[1]);
            picker.ClosePopup();
            Assert.IsNull(host.Q("name-popup"), "決定で小窓が閉じない");

            picker.SetCandidates(Tochigi);
            picker.OpenPopup();
            Assert.IsEmpty(host.Query<Button>(className: "name-cand").Where(b => b.ClassListContains("name-chip--on")).ToList(), "県を切り替えても前の選択が残る");
            Assert.IsNotEmpty(field.value, "選んだ値は入力欄に残る（確定は入力欄を読む）");
        }

        [Test]
        public void OutsideBrowser_LeavesTheFieldAlone()
        {
            var (line, field, host) = Build();
            var picker = new BrowserNamePicker(field, host, "btn");
            picker.SetCandidates(Tochigi);

            Assert.IsFalse(picker.Active);
            Assert.AreNotEqual(DisplayStyle.None, field.style.display.value);
            Assert.IsNull(line.Q<Label>("nm-shown"));
            Assert.AreEqual(0, host.childCount, "Windows 版に候補ボタンを足している");
        }
    }
}
