using System;
using System.Collections.Generic;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Players;   // RadarAxis

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// チームの6指標（<see cref="TeamStrength"/>）→ 6角形レーダーの軸。軸の順・ラベル・丸めの単一ソース
    /// （練習試合の相手・大会展望。チーム総合力パネルと同じ並び）。
    /// </summary>
    public static class TeamRadarAxes
    {
        public static List<RadarAxis> Of(TeamStrength s) => Build(s, numbers: true);

        /// <summary>数字を出さない軸（大会展望。強さは形の大きさだけで見せる・オーナー決定 2026-12-28・issue #3428）。</summary>
        public static List<RadarAxis> WithoutNumbers(TeamStrength s) => Build(s, numbers: false);

        private static List<RadarAxis> Build(TeamStrength s, bool numbers)
        {
            RadarAxis Axis(string label, double value) => new RadarAxis
            {
                Label = label,
                Value01 = (float)Math.Max(0.0, Math.Min(1.0, value / 100.0)),
                ValueText = numbers ? Tiers.DisplayPoints(value).ToString() : "",
            };
            return new List<RadarAxis>
            {
                Axis("打撃力", s.Batting), Axis("投手力", s.Pitching), Axis("守備力", s.Defense),
                Axis("機動力", s.Mobility), Axis("選手層", s.Depth), Axis("精神力", s.Mental),
            };
        }
    }
}
