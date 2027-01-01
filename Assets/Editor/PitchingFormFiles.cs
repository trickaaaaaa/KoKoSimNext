using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.Unity.Match;
using UnityEditor;
using UnityEngine;

namespace KokoSim.EditorTools
{
    /// <summary>投球フォームの保存先と、「試合で試す」の受け渡し（どちらもエディター専用）。</summary>
    [InitializeOnLoad]
    public static class PitchingFormFiles
    {
        /// <summary>
        /// 作ったフォームの置き場（ゲームもここから読む＝<see cref="PitcherForms"/>）。土台からのずれだけなので、購入した収録は含まれない＝コミットしてよい。
        /// 置いただけでは誰も使わない。投手に使わせるには <see cref="PitcherFormKind"/> に足す。
        /// </summary>
        public const string Folder = "Assets/Resources/PitchingForms";

        private const string TrialKey = "KokoSim.PitchingForm.Trial";

        // Play に入ると静的な値は消える（ドメインの作り直し）ので、試すフォームはファイル名で覚えて読み直す
        static PitchingFormFiles() => LoadTrial();

        public static List<string> Names() => Directory.Exists(Folder)
            ? Directory.GetFiles(Folder, "*.json").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n).ToList()
            : new List<string>();

        public static string PathOf(string name) => Folder + "/" + name + ".json";

        /// <summary>ファイル名に使えない字を落とす。空なら空のまま返す。</summary>
        public static string CleanName(string name)
        {
            var bad = Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|', '.' }).ToArray();
            return new string((name ?? "").Where(c => !bad.Contains(c)).ToArray()).Trim();
        }

        /// <summary>まだ使っていない名前にする（「サイド」「サイド 2」「サイド 3」…）。</summary>
        public static string FreeName(string name)
        {
            var used = Names();
            if (!used.Contains(name)) return name;
            for (int i = 2; ; i++) if (!used.Contains(name + " " + i)) return name + " " + i;
        }

        public static PitchingForm Load(string name)
        {
            var form = File.Exists(PathOf(name)) ? PitchingForm.FromJson(File.ReadAllText(PathOf(name))) : null;
            if (form != null) form.Name = name;
            return form;
        }

        public static void Save(PitchingForm form)
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(PathOf(form.Name), form.ToJson() + "\n");
            AssetDatabase.ImportAsset(PathOf(form.Name));
            PitcherForms.Forget();
            if (Trial == form.Name) LoadTrial();
        }

        public static void Delete(string name)
        {
            if (Trial == name) Trial = "";
            AssetDatabase.DeleteAsset(PathOf(name));
        }

        /// <summary>試合で試すフォームの名前（空＝試さない）。Unity を閉じるまで覚えている。</summary>
        public static string Trial
        {
            get => SessionState.GetString(TrialKey, "");
            set { SessionState.SetString(TrialKey, value ?? ""); LoadTrial(); }
        }

        private static void LoadTrial()
        {
            DuelStageRig.FormOnTrial = Trial.Length > 0 ? Load(Trial) : null;
            if (Trial.Length > 0 && DuelStageRig.FormOnTrial == null) Debug.LogWarning("[投球フォーム] 試すフォームが読めない: " + Trial);
        }
    }
}
