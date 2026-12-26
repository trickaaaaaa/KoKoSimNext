using System;
using System.Collections;
using System.Collections.Generic;

namespace KokoSim.Unity.Debugging
{
    /// <summary>
    /// 入れ子のコルーチンを自分で回す（#3016）。Unity は <c>yield return 入れ子の IEnumerator</c> を内側で回すので、
    /// 中の例外が親の try/catch に届かず、親が再開されないまま止まる。IEnumerator が返ってきたら積んで
    /// 同じ呼び出し元の MoveNext で回し、例外は外側の段の finally を通してから <c>error</c> として返す。Unity へ渡すのは待ち（null・WaitForEndOfFrame 等）だけ。
    /// </summary>
    public sealed class SafeCoroutineStack
    {
        private readonly Stack<IEnumerator> _stack = new Stack<IEnumerator>();

        public SafeCoroutineStack(IEnumerator root) { _stack.Push(root); }

        /// <summary>1歩進める。false＝終わり（error があれば例外で終わった）。true のとき <paramref name="yielded"/> を Unity へ返す。</summary>
        public bool Next(out object yielded, out Exception error)
        {
            yielded = null; error = null;
            while (_stack.Count > 0)
            {
                var top = _stack.Peek();
                try
                {
                    if (!top.MoveNext()) { _stack.Pop(); continue; }
                    var cur = top.Current;
                    if (cur is IEnumerator inner) { _stack.Push(inner); continue; }
                    yielded = cur;
                    return true;
                }
                catch (Exception e)
                {
                    // 投げた1段は自分の finally を通り終えている。外側の段は途中で止まっているので、内側から順に閉じて finally を通す
                    _stack.Pop();
                    while (_stack.Count > 0)
                    {
                        try { (_stack.Pop() as IDisposable)?.Dispose(); }
                        catch (Exception) { /* 後始末の例外で、最初の原因を隠さない */ }
                    }
                    error = e;
                    return false;
                }
            }
            return false;
        }
    }
}
