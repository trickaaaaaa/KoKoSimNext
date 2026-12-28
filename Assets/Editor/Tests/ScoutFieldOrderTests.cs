using System.Linq;
using System.Reflection;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Components;
using KokoSim.Unity.Match;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 試合中の選手能力の球場の図（issue #3432）。自校9値の並びは3か所が同じ順で並ぶことに頼る:
    /// 選手交代の守備適性（<c>MatchLiveStatsProvider.AptOrder</c>）・図のカードの並び（<c>MatchScoutView.FieldOrder</c>）・
    /// カードの中心（<c>MemberFieldArtElement.CardCenter</c>）。どれか1つの順を変えると値が別の位置のカードに載るので、ここで固定する。
    /// </summary>
    public class ScoutFieldOrderTests
    {
        [Test]
        public void AptOrder_MatchesFieldOrder()
        {
            var f = typeof(MatchLiveStatsProvider).GetField("AptOrder", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(f, "AptOrder が見つからない（名前を変えたらここも直す）");
            var apt = (FieldPosition[])f.GetValue(null);
            CollectionAssert.AreEqual(MatchScoutView.FieldOrder.ToArray(), apt);
        }

        [Test]
        public void CardCenter_FollowsFieldOrder_ByGeometry()
        {
            var c = MemberFieldArtElement.CardCenter;
            Assert.AreEqual(MatchScoutView.FieldOrder.Count, c.Length);
            int I(FieldPosition p) => MatchScoutView.FieldOrder.ToList().IndexOf(p);
            // 図は下が本塁。y が大きいほど本塁に近い。
            Assert.Greater(c[I(FieldPosition.Catcher)].y, c[I(FieldPosition.Pitcher)].y, "捕手は投手より本塁側");
            Assert.Less(c[I(FieldPosition.CenterField)].y, c[I(FieldPosition.Pitcher)].y, "中堅は投手より奥");
            Assert.Less(c[I(FieldPosition.CenterField)].y, c[I(FieldPosition.Shortstop)].y, "中堅は遊撃より奥");
            // 一塁は右・三塁は左、左翼は左・右翼は右。
            Assert.Greater(c[I(FieldPosition.FirstBase)].x, c[I(FieldPosition.ThirdBase)].x, "一塁は三塁の右");
            Assert.Less(c[I(FieldPosition.LeftField)].x, c[I(FieldPosition.RightField)].x, "左翼は右翼の左");
            // 二塁手は右寄り・遊撃手は左寄り（二塁ベースを挟む）。
            Assert.Greater(c[I(FieldPosition.SecondBase)].x, c[I(FieldPosition.Shortstop)].x, "二塁手は遊撃手の右");
            // 外野は内野より奥。
            Assert.Less(c[I(FieldPosition.LeftField)].y, c[I(FieldPosition.ThirdBase)].y, "左翼は三塁より奥");
            Assert.Less(c[I(FieldPosition.RightField)].y, c[I(FieldPosition.FirstBase)].y, "右翼は一塁より奥");
        }
    }
}
