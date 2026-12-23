#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 【エディタ限定】撮影・テストの間だけ、セーブの置き場所を遊んでいる本物の枠から離す（issue #2578）。
    /// 会社名・製品名が同じなら、どのチェックアウトの Editor も製品版も同じ場所へ書く＝撮影が手動の枠へ保存・削除すると
    /// 遊んでいるセーブが消える。
    ///
    /// <para><see cref="Enter"/> から <see cref="IDisposable.Dispose"/> までの間、<see cref="SaveGameIO.PathForSlot"/> が
    /// <see cref="Root"/> の下を指す。入るたびに作り直し、手動の枠は<b>写し</b>を置く＝「本物の大きなセーブを読み込む」撮影も
    /// そのまま回る。本物のファイルは読むだけで、書き込み・削除はしない。</para>
    /// </summary>
    public static class SaveSandbox
    {
        /// <summary>置き場所（プロジェクトの直下から。screenshots/ は Git 管理外）。</summary>
        public const string Root = "screenshots/_saves";

        /// <summary>離している間の置き場所。null＝本来の場所。</summary>
        internal static string Directory { get; private set; }

        private static int _entered;

        /// <summary>置き場所を離す。返り値を Dispose すると戻る（二度呼んでも無害）。入れ子にはできない。</summary>
        /// <param name="copyRealSlots">手動の枠の写しを置くか。中身を使わないテストは false。</param>
        public static IDisposable Enter(bool copyRealSlots = true)
        {
            if (Directory != null) throw new InvalidOperationException("セーブの置き場所はもう離してある（先に戻す）");
            var sandbox = Path.GetFullPath(Path.Combine(Application.dataPath, "..", Root));
            if (System.IO.Directory.Exists(sandbox)) System.IO.Directory.Delete(sandbox, recursive: true);
            System.IO.Directory.CreateDirectory(sandbox);
            if (copyRealSlots)
            {
                foreach (var id in SaveSlots.AllSlotIds)
                {
                    var real = SaveSlots.PathFor(id);   // まだ離していない＝本物の場所
                    if (File.Exists(real)) File.Copy(real, Path.Combine(sandbox, Path.GetFileName(real)));
                }
            }
            Directory = sandbox;
            return new Scope(++_entered);
        }

        private sealed class Scope : IDisposable
        {
            private readonly int _id;
            public Scope(int id) => _id = id;

            public void Dispose()
            {
                if (_id == _entered) Directory = null;   // 後から入り直した分は戻さない
            }
        }
    }
}
#endif
