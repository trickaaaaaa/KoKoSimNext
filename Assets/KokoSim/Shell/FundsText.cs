using System;
using System.Globalization;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 部費の残高の表示（万円）。<b>切り捨て</b>で出す＝四捨五入だと 69.6 が「70万」と出て、費用 70万のものが
    /// 買えないのに額は足りて見える（#3094）。買えるかの判定は engine の <c>Funds &lt; cost</c> のままなので、
    /// 見える額が費用以上なら買える（浮動小数の誤差 1e-9 だけは「見える額」側に寄せて丸める）。トップバー・経営・契約更新の残高はこれを使う。
    /// </summary>
    public static class FundsText
    {
        /// <summary>残高を万円の整数文字列にする（69.6→"69"、70.0→"70"）。</summary>
        public static string Floor(double fundsMan)
            => Math.Floor(fundsMan + 1e-9).ToString("0", CultureInfo.InvariantCulture);
    }
}
