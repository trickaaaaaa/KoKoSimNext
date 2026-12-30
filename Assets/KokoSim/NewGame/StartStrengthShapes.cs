using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.NewGame
{
    /// <summary>
    /// 強さ選択のカードに描く6角形（設計書06 §3.0a）。この画面では県も学校もまだ決まっていないので、その強さで
    /// 実際に始めた部員10人の6つの力の平均（小・中・大の県）を控えて使う。ずれたら StartStrengthScreenTests が知らせる。
    /// </summary>
    public static class StartStrengthShapes
    {
        public static TeamStrength Of(StartStrength strength) => strength switch
        {
            StartStrength.Weak => new TeamStrength(26, 35, 28, 40, 8, 43, 24),
            StartStrength.Middle => new TeamStrength(62, 67, 65, 70, 19, 43, 54),
            _ => new TeamStrength(71, 75, 74, 79, 24, 43, 62),
        };
    }
}
