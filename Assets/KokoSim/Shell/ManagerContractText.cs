// ViewModel層（設計書06 §1）。UnityEngine 非依存に保つ。
using KokoSim.Engine.Career;

namespace KokoSim.Unity.Shell
{
    /// <summary>監督契約（issue #3638）の画面の言葉。</summary>
    public static class ManagerContractText
    {
        public static string Target(ContractTarget t) => t switch
        {
            ContractTarget.OneWin => "1勝",
            ContractTarget.Best16 => "ベスト16",
            ContractTarget.Best8 => "ベスト8",
            ContractTarget.Best4 => "ベスト4",
            _ => "優勝",
        };

        /// <summary>撮影用: 契約の途中の状態を作る（本物の進め方は通らない）。</summary>
        internal static void SetForCapture(int yearsDone, int hitMask, int target, int funds)
            => ManagerService.Manager.Contract = new ManagerContract { YearsDone = yearsDone, HitMask = hitMask, Target = (ContractTarget)target, AnnualFunds = funds };
    }
}
