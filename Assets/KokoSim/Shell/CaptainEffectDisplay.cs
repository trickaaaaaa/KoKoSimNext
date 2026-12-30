// ViewModel層（設計書06 §1: エンジン→ViewModel→UXML）。UnityEngine 非依存に保つ。
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>主将の効き目1つ。<see cref="Word"/> は見出しの続きとして読む言葉（改行は2行に組むときの切れ目）。</summary>
    public readonly struct CaptainEffect
    {
        /// <summary>強さ 0〜3（色の濃さ）。</summary>
        public readonly int Level;
        public readonly string Word;

        public CaptainEffect(int level, string word) { Level = level; Word = word; }

        public string OneLine => Word.Replace("\n", "");
    }

    /// <summary>
    /// 主将を決める画面の効き目の言葉（設計書09 §8.2a・2026-12-30 オーナー決定）。
    /// ランクの文字は選手の能力と同じ字なので「何の段階か」が伝わらなかった＝見出しから続けて読める文にする。
    /// 段階の式は engine の <see cref="CaptainEffectTiers"/> が単一ソースで、ここは8段階を4つの言葉へ写すだけ。
    /// </summary>
    public static class CaptainEffectDisplay
    {
        /// <summary>効き目の見出し（出す順）。</summary>
        public static readonly string[] Heads = { "試合に出ると\n全員の力が", "伝令に走ると\n仲間が", "主将にすると\nチーム状態は" };

        private static readonly string[] PlayingWords = { "ほぼ\n変わらない", "少し\n上がる", "上がる", "しっかり\n上がる" };
        private static readonly string[] MessengerWords = { "少し\n落ち着く", "落ち着く", "よく\n落ち着く", "すごく\n落ち着く" };

        /// <summary>この候補の効き目（<see cref="Heads"/> と同じ並び）。</summary>
        public static CaptainEffect[] Of(DevelopingPlayer p)
        {
            var playing = LevelOf(CaptainEffectTiers.Starter(p));
            var messenger = LevelOf(CaptainEffectTiers.Bench(p));
            return new[]
            {
                new CaptainEffect(playing, PlayingWords[playing]),
                new CaptainEffect(messenger, MessengerWords[messenger]),
                TeamState(ChemistryDisplay.TeamStateOf(ChemistryDisplay.CohesionIfCaptain(p))),
            };
        }

        /// <summary>B以上＝3、D・C＝2、F・E＝1、G＝0。</summary>
        public static int LevelOf(Tier tier) => tier >= Tier.B ? 3 : tier >= Tier.D ? 2 : tier >= Tier.F ? 1 : 0;

        /// <summary>チーム状態は言葉がもう決まっている（<see cref="ChemistryDisplay"/>）。悪い2つは色を付けない。</summary>
        public static CaptainEffect TeamState(TeamStateLevel state)
        {
            var level = state == TeamStateLevel.Best ? 3 : state == TeamStateLevel.Good ? 2 : state == TeamStateLevel.Normal ? 1 : 0;
            return new CaptainEffect(level, ChemistryDisplay.TeamStateWord(state).Replace("ちょっと", "ちょっと\n").Replace("めっちゃ", "めっちゃ\n"));
        }
    }
}
