using System.Collections.Generic;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Players; // RadarAxis
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Squad
{
    /// <summary>ホームの「チームランク」のカードに出す一式。</summary>
    public sealed class TeamStrengthView
    {
        public string OverallGrade = "D";
        public int OverallValue;
        public List<RadarAxis> Radar = new List<RadarAxis>();
    }

    /// <summary>
    /// 自校の総合力（6つの力）の状態。共有ロスターをエンジンの <see cref="TeamStrengthProfile"/> に通して整えるだけ
    /// ＝表示専用でゲームバランスには影響しない（設計書06 §3.1a）。
    /// </summary>
    public sealed class TeamStrengthState
    {
        public TeamStrengthView BuildView()
        {
            var s = TeamStrengthProfile.Compute(RosterService.Active, TeamStrengthCoeff.Default);
            return new TeamStrengthView
            {
                OverallValue = Tiers.DisplayPoints(s.Overall),
                OverallGrade = Tiers.FromDisplayed(s.Overall).ToString(),
                Radar = TeamRadarAxes.Of(s),
            };
        }
    }
}
