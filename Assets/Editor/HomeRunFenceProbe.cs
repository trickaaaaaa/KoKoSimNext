#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Match;
using UnityEngine;

namespace KokoSim.UnityEditorTools
{
    /// <summary>
    /// 【開発用・エディタ限定】本塁打を見送る外野手の体がフェンスの面へ入るかの実測（issue #2451）。
    ///
    /// <para>実試合（engine をヘッドレスで回す）の本塁打を拾い、MatchLiveController と同じ順序
    /// （<see cref="DuelStageRig.BeginFieldPlay"/> → <see cref="DuelStageRig.SetFieldTime"/> → <see cref="DuelStageRig.Tick"/>）で流し、
    /// 毎コマ外野手3人の全ての骨から、描いたフェンスの面までの余白を測る（<see cref="DuelStageRig.OutfielderFenceClearance"/>）。
    /// 余白が負＝骨が面の外へ入っている。球場は stadiums.yaml の id で選ぶ（寸法・3Dモデルとも）。</para>
    ///
    /// <para>呼び方: MCP execute_code で <c>KokoSim.UnityEditorTools.HomeRunFenceProbe.Run("standard_01", 30, 1, 12)</c>
    /// （球場id・試合数・シード・最大本数）。結果は <c>out/hr-fence-2451/&lt;id&gt;.txt</c>。</para>
    /// </summary>
    public static class HomeRunFenceProbe
    {
        private const string Dir = "out/hr-fence-2451";
        private const float Dt = 1f / 60f;

        public sealed class Row
        {
            public int Seed, Pa;
            public string Pos = "-", Bone = "-", Stage = "-", Clips = "";
            public float MinClear = float.PositiveInfinity, At, DeadAt;
            public int FramesIn;      // 余白が負（面の外）だったコマ数
            public float WorstDepth;  // 一番入った深さ[m]（正の値）
        }

        public static Stadium FindStadium(string id)
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../data/stadiums.yaml"));
            var list = StadiumCatalogParser.Parse(File.ReadAllText(path));
            if (list != null) foreach (var s in list) if (s.Id == id) return s;
            return null;
        }

        /// <summary>打球の守備ビュー再生を始める時刻（MatchLiveController.ContactMomentOf と同じ定義＝接触直後の実況の時刻）。</summary>
        public static float StartOf(PlaybackPlay play)
        {
            var head = play.Ball[0];
            double t = head.T1;
            double? next = null;
            foreach (var cap in play.Caps) if (cap.T > t && (!next.HasValue || cap.T < next.Value)) next = cap.T;
            return (float)(next ?? t);
        }

        public static List<(int Seed, int Pa, PlaybackPlay Play)> CollectHomeRuns(Stadium st, int games, ulong seed0, int max)
        {
            var list = new List<(int, int, PlaybackPlay)>();
            for (int g = 0; g < games && list.Count < max; g++)
            {
                ulong seed = seed0 + (ulong)g;
                var rng = new Xoshiro256Random(seed);
                var away = StrengthTeamFactory.Create(65.0, "遠征校", rng.Fork(1));
                var home = StrengthTeamFactory.Create(65.0, "地元校", rng.Fork(2));
                var ctx = new GameContext
                {
                    CaptureTimelines = true, CapturePitches = true,
                    Field = st.ToFieldGeometry(), StadiumName = st.Name, StadiumId = st.Id,
                };
                var prog = new MatchProgression(away, home, ctx, seed);
                int pa = 0;
                while (!prog.IsFinished && list.Count < max)
                {
                    if (!prog.Advance()) break;
                    var cur = prog.Current;
                    if (cur == null) break;
                    pa++;
                    if (cur.Result == PlateAppearanceResult.HomeRun && cur.Play != null)
                        list.Add(((int)seed, pa, cur.Play));
                }
            }
            return list;
        }

        public static DuelStageRig NewRigFor(Stadium st)
        {
            DuelStageRig.InitialField = st.ToFieldGeometry();
            DuelStageRig.InitialStadiumId = st.Id;
            try { return FoulReboundProbe.NewRig(); }
            finally { DuelStageRig.InitialField = null; DuelStageRig.InitialStadiumId = null; }
        }

        /// <summary>1本の本塁打を守備ビューで流し、外野手の骨の最小余白を採る。</summary>
        public static Row Measure(DuelStageRig rig, PlaybackPlay play, int seed, int pa, StringBuilder trace = null)
        {
            var row = new Row { Seed = seed, Pa = pa };
            float t0 = StartOf(play);
            rig.BeginFieldPlay(play, t0);
            float end = (float)play.Dur;
            for (float ft = t0; ft < end; ft += Dt)
            {
                rig.SetFieldTime(ft);
                rig.Tick(Dt);
                float c = rig.OutfielderFenceClearance(out var pos, out var bone);
                if (float.IsPositiveInfinity(c)) continue;
                if (trace != null)
                    trace.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:F2}\t{1:F2}\t{2}\t{3}", ft, c, pos, bone));
                if (c < 0f) row.FramesIn++;
                if (c < row.MinClear)
                {
                    row.MinClear = c; row.At = ft; row.Pos = pos.ToString(); row.Bone = bone;
                    row.DeadAt = rig.HomeRunDeadTimeForCapture;
                    row.Stage = float.IsPositiveInfinity(row.DeadAt) ? "?" : (ft < row.DeadAt ? "飛行中" : (ft < row.DeadAt + 1.2f ? "死球直後" : "一周の間"));
                    row.Clips = rig.FielderIdleDiagForCapture().Replace("\n", " | ").Replace("\r", "");
                }
            }
            row.WorstDepth = Mathf.Max(0f, -row.MinClear);
            rig.EndFieldPlay();
            rig.HideBall();
            return row;
        }

        public static string Run(string stadiumId = "standard_01", int games = 30, ulong seed0 = 1, int max = 12)
        {
            var st = FindStadium(stadiumId);
            if (st == null) return "球場が無い: " + stadiumId;
            Directory.CreateDirectory(Dir);
            var plays = CollectHomeRuns(st, games, seed0, max);
            var rig = NewRigFor(st);
            if (rig == null) return "rig が作れない";
            var sb = new StringBuilder();
            sb.AppendLine($"# {stadiumId}（{st.Name}）左{st.LeftM}/中{st.CenterM}/右{st.RightM} 本塁打{plays.Count}本");
            sb.AppendLine("seed\tpa\t最小余白[m]\t入ったコマ\t位置\t骨\t段\ttの時刻\t死球時刻\t収録");
            int bad = 0;
            var trace = new StringBuilder();
            try
            {
                foreach (var (seed, pa, play) in plays)
                {
                    var row = Measure(rig, play, seed, pa, trace);
                    if (row.FramesIn > 0) bad++;
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0}\t{1}\t{2:F2}\t{3}\t{4}\t{5}\t{6}\t{7:F2}\t{8:F2}\t{9}",
                        row.Seed, row.Pa, row.MinClear, row.FramesIn, row.Pos, row.Bone, row.Stage, row.At, row.DeadAt, row.Clips));
                }
            }
            finally { rig.Dispose(); }
            sb.AppendLine($"# 面の外へ入った本塁打: {bad}/{plays.Count}");
            File.WriteAllText(Path.Combine(Dir, stadiumId + ".txt"), sb.ToString());
            File.WriteAllText(Path.Combine(Dir, stadiumId + ".trace.txt"), trace.ToString());
            return sb.ToString();
        }

        /// <summary>描いたフェンスの面（球場メッシュ）と判定の FenceR の差[m]を、方位ごと・高さごとに採る（issue #2451 の原因4）。</summary>
        public static string Surface(string stadiumId)
        {
            var st = FindStadium(stadiumId);
            if (st == null) return "球場が無い: " + stadiumId;
            var rig = NewRigFor(st);
            if (rig == null) return "rig が作れない";
            var sb = new StringBuilder("# " + stadiumId + " 描いた面 − FenceR [m]（-1=当たらず）\n方位[度]\tFenceR\th=0.4\th=1.0\th=1.6\n");
            try
            {
                foreach (var deg in new[] { -40f, -25f, -10f, 0f, 10f, 25f, 40f })
                {
                    float th = deg * Mathf.Deg2Rad;
                    float fr = rig.FenceRadiusForCapture(th);
                    sb.Append(deg.ToString("F0")).Append('\t').Append(fr.ToString("F2", CultureInfo.InvariantCulture));
                    foreach (var h in new[] { 0.4f, 1.0f, 1.6f })
                    {
                        float r = rig.StadiumSurfaceRadius(th, h);
                        sb.Append('\t').Append(r < 0f ? "-1" : (r - fr).ToString("+0.00;-0.00", CultureInfo.InvariantCulture));
                    }
                    sb.AppendLine();
                }
            }
            finally { rig.Dispose(); }
            Directory.CreateDirectory(Dir);
            File.AppendAllText(Path.Combine(Dir, "surface.txt"), sb.ToString());
            return sb.ToString();
        }
    }
}
#endif
