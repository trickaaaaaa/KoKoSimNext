using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 「スキップ（委任）」の確認（issue #3698）の部品がそろっていること。最初は隠れていることと、押してから終わるまでの流れは、撮影レシピ
    /// skip-confirm-no-3698／skip-confirm-yes-3698 が実際の画面でボタンを押して確かめる。
    /// </summary>
    public class SkipConfirmTests
    {
        [Test]
        public void TheConfirmHasBothAnswers_InTheSameOrderAsTheIntentionalWalk()
        {
            var root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/MatchLive.uxml").CloneTree();
            var modal = root.Q<VisualElement>("pause-modal");
            var confirm = modal.Q<VisualElement>("pm-skip-confirm");
            Assert.That(confirm, Is.Not.Null);
            Assert.That(confirm.Q<Button>("pm-skip-no")?.text, Is.EqualTo("いいえ"));
            Assert.That(confirm.Q<Button>("pm-skip-yes"), Is.Not.Null);
            // 並びは申告敬遠の確認と同じ（いいえが左）
            var ibb = modal.Q<VisualElement>("pm-ibb-confirm");
            Assert.That(confirm.Q<Button>("pm-skip-no").parent.IndexOf(confirm.Q<Button>("pm-skip-no")), Is.EqualTo(ibb.Q<Button>("pm-ibb-no").parent.IndexOf(ibb.Q<Button>("pm-ibb-no"))));
        }
    }
}
