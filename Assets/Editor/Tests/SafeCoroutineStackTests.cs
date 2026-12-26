using System;
using System.Collections;
using KokoSim.Unity.Debugging;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>入れ子のコルーチンの中の例外が error として返り、待ちだけが外へ出る（#3016）。</summary>
    public class SafeCoroutineStackTests
    {
        private static IEnumerator Inner(bool boom)
        {
            yield return "inner-wait";
            if (boom) throw new InvalidOperationException("撮影中の例外");
            yield return "inner-wait2";
        }

        private static IEnumerator Outer(bool boom)
        {
            yield return "outer-wait";
            yield return Inner(boom);   // 入れ子。Unity なら内側で回して例外が親へ届かない形
            yield return "after";
        }

        [Test]
        public void NestedEnumerators_AreFlattened_AndOnlyWaitsComeOut()
        {
            var st = new SafeCoroutineStack(Outer(false));
            var seen = new System.Collections.Generic.List<object>();
            while (st.Next(out var y, out var err)) { Assert.IsNull(err); seen.Add(y); }
            CollectionAssert.AreEqual(new object[] { "outer-wait", "inner-wait", "inner-wait2", "after" }, seen);
        }

        [Test]
        public void ExceptionInNested_IsReturnedAsError_AndStopsTheStack()
        {
            var st = new SafeCoroutineStack(Outer(true));
            var steps = 0;
            Exception error;
            while (st.Next(out _, out error)) steps++;
            Assert.AreEqual(2, steps);
            Assert.IsNotNull(error);
            Assert.AreEqual("撮影中の例外", error.Message);
            Assert.IsFalse(st.Next(out _, out var again), "例外のあとは進まない");
            Assert.IsNull(again);
        }

        private static IEnumerator WithCleanup(IEnumerator inner, System.Collections.Generic.List<string> log, string name)
        {
            try { yield return inner; }
            finally { log.Add(name); }
        }

        [Test]
        public void ExceptionInNested_RunsTheFinallyOfEveryOuterLevel_InnermostFirst()
        {
            var log = new System.Collections.Generic.List<string>();
            var st = new SafeCoroutineStack(WithCleanup(WithCleanup(Inner(true), log, "内"), log, "外"));
            Exception error;
            while (st.Next(out _, out error)) { }
            Assert.IsNotNull(error);
            CollectionAssert.AreEqual(new[] { "内", "外" }, log);
        }
    }
}
