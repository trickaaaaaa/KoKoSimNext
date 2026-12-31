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
    /// 【開発用・エディタ限定】フェンス際の外野手の体が、フェンスの面へ入るかの実測（issue #2451）。
    ///
    /// <para>実試合（engine をヘッドレスで回す）の打球を拾い、MatchLiveController と同じ順序
    /// （<see cref="DuelStageRig.BeginFieldPlay"/> → <see cref="DuelStageRig.Tick"/> → <see cref="DuelStageRig.SetFieldTime"/>。最初のコマだけ Tick を飛ばす）で流し、
    /// 毎コマ外野手3人の全ての骨から、フェンスの面までの余白を測る（<see cref="DuelStageRig.OutfielderFenceClearance"/>）。
    /// 余白が負＝骨が面の外へ入っている。刻みは固定（1/60秒）＝Editor の重さで結果は変わらない。</para>
    ///
    /// <para>呼び方: MCP execute_code で <c>KokoSim.UnityEditorTools.HomeRunFenceProbe.Run("standard_01", HomeRunFenceProbe.Kind.HomeRun, 4)</c>
    /// （球場id・打球の種類・1方向あたりの本数）。結果は <c>out/hr-fence-2451/&lt;id&gt;-&lt;種類&gt;.txt</c>。</para>
    /// </summary>
    public static class HomeRunFenceProbe
    {
        private const string Dir = "out/hr-fence-2451";
        private const float Dt = 1f / 60f;

        /// <summary>左・中・右の境目[度]（本塁から見た方位。0＝中堅）。</summary>
        private const double CenterHalfDeg = 15.0;
        public static readonly string[] Directions = { "左", "中", "右" };

        public enum Kind
        {
            /// <summary>本塁打（見送る外野手）。</summary>
            HomeRun,
            /// <summary>フェンス際まで外野手が追う、本塁打でない打球。</summary>
            AtTheWall,
        }

        public sealed class Shot
        {
            public int Seed, Pa;
            public string Dir;
            public PlaybackPlay Play;
        }

        public sealed class Row
        {
            public Shot Shot;
            public string Pos = "-", Bone = "-", Stage = "-", Clips = "";
            /// <summary>一番近づいたときの、描いた面／判定のフェンスまでの余白[m]。</summary>
            public float MinDrawn = float.PositiveInfinity, MinJudged = float.PositiveInfinity;
            public float At;
            /// <summary>外野手3人を測れたコマ数。0＝この打球は何も測っていない。</summary>
            public int Frames;
            public int FramesIn;
        }

        public static Stadium FindStadium(string id)
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../data/stadiums.yaml"));
            var list = StadiumCatalogParser.Parse(File.ReadAllText(path));
            if (list != null) foreach (var s in list) if (s.Id == id) return s;
            return null;
        }

        /// <summary>打球の守備ビュー再生を始める時刻（MatchLiveController.ContactMomentOf と同じ定義＝接触直後の実況の時刻）。</summary>
        private static float StartOf(PlaybackPlay play)
        {
            double t = play.Ball[0].T1;
            double? next = null;
            foreach (var cap in play.Caps) if (cap.T > t && (!next.HasValue || cap.T < next.Value)) next = cap.T;
            return (float)(next ?? t);
        }

        /// <summary>
        /// 左・中・右を <paramref name="perDirection"/> 本ずつ拾う（そろうか <paramref name="maxGames"/> 試合で終わる）。
        /// 試合はシードごとに独立なので並列に回し、シードの順に拾う＝結果は並列の具合で変わらない。
        /// <para>上限の400試合は、中堅122mの球場で中堅への本塁打が約33試合に1本しか出ないため（2027-01-01 に4000試合で実測）。
        /// 60試合では約17%の並びで0本になり、engine の試合の流れが変わるたびに見張りが運で赤くなった。そろえば途中で終わる。</para>
        /// </summary>
        public static List<Shot> Collect(Stadium st, Kind kind, int perDirection, int maxGames = 400, ulong seed0 = 1)
        {
            const int batch = 6;
            var list = new List<Shot>();
            var got = new Dictionary<string, int>();
            foreach (var d in Directions) got[d] = 0;
            for (int g = 0; g < maxGames && list.Count < perDirection * Directions.Length; g += batch)
            {
                var games = new List<Shot>[Math.Min(batch, maxGames - g)];
                System.Threading.Tasks.Parallel.For(0, games.Length, i => games[i] = PlayGame(st, kind, seed0 + (ulong)(g + i)));
                foreach (var game in games)
                    foreach (var shot in game)
                    {
                        if (got[shot.Dir] >= perDirection) continue;
                        got[shot.Dir]++;
                        list.Add(shot);
                    }
            }
            return list;
        }

        /// <summary>1試合を回し、該当の打球を全部返す。</summary>
        private static List<Shot> PlayGame(Stadium st, Kind kind, ulong seed)
        {
            var list = new List<Shot>();
            var field = st.ToFieldGeometry();
            var rng = new Xoshiro256Random(seed);
            var away = StrengthTeamFactory.Create(65.0, "遠征校", rng.Fork(1));
            var home = StrengthTeamFactory.Create(65.0, "地元校", rng.Fork(2));
            var ctx = new GameContext
            {
                CaptureTimelines = true, CapturePitches = true,
                Field = field, StadiumName = st.Name, StadiumId = st.Id,
            };
            var prog = new MatchProgression(away, home, ctx, seed);
            int pa = 0;
            while (!prog.IsFinished && prog.Advance() && prog.Current != null)
            {
                pa++;
                var play = prog.Current.Play;
                if (play == null) continue;
                bool homeRun = prog.Current.Result == PlateAppearanceResult.HomeRun;
                if (homeRun != (kind == Kind.HomeRun)) continue;
                var at = homeRun ? LandingOf(play) : WallTargetOf(play, field);
                if (!at.HasValue) continue;
                double deg = Math.Atan2(at.Value.X, at.Value.Y) * 180.0 / Math.PI;
                var dir = Directions[deg < -CenterHalfDeg ? 0 : deg > CenterHalfDeg ? 2 : 1];
                list.Add(new Shot { Seed = (int)seed, Pa = pa, Dir = dir, Play = play });
            }
            return list;
        }

        private static PlaybackVec? LandingOf(PlaybackPlay play)
        {
            double end = 0;
            foreach (var s in play.Ball) if (s.T1 > end) end = s.T1;
            var b = PlaybackEvaluator.BallAt(play, end);
            return b.HasValue ? new PlaybackVec(b.Value.X, b.Value.Y) : (PlaybackVec?)null;
        }

        /// <summary>外野手がフェンスの 0.75m 以内まで走る打球の、その行き先（engine は体の中心を 0.6m 手前で止める）。</summary>
        private static PlaybackVec? WallTargetOf(PlaybackPlay play, FieldGeometry field)
        {
            foreach (var pos in new[] { FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField })
            {
                if (!play.Moves.TryGetValue(pos, out var moves)) continue;
                foreach (var mv in moves)
                {
                    double r = Math.Sqrt(mv.To.X * mv.To.X + mv.To.Y * mv.To.Y);
                    double th = Math.Atan2(mv.To.X, mv.To.Y);
                    if (Math.Abs(th) <= Math.PI / 4 && field.FenceDistance(th) - r <= 0.75) return mv.To;   // ファウル側は壁の形が違う
                }
            }
            return null;
        }

        public static DuelStageRig NewRigFor(Stadium st)
        {
            DuelStageRig.InitialField = st.ToFieldGeometry();
            DuelStageRig.InitialStadiumId = st.Id;
            try { return FoulReboundProbe.NewRig(); }
            finally { DuelStageRig.InitialField = null; DuelStageRig.InitialStadiumId = null; }
        }

        /// <summary>1本の打球を守備ビューで流し、外野手の骨の最小余白を採る。</summary>
        public static Row Measure(DuelStageRig rig, Shot shot)
        {
            var row = new Row { Shot = shot };
            var play = shot.Play;
            float t0 = StartOf(play), end = (float)play.Dur;
            rig.BeginFieldPlay(play, t0);
            for (float ft = t0; ft < end; ft += Dt)
            {
                // 本番（MatchLiveController.Update）と同じ「ポーズを進める Tick → 時刻を置く SetFieldTime」の順。
                // 逆だと、グラブを球へ寄せる補正が入る前の画面に出ない姿勢を測ってしまう
                if (ft > t0) rig.Tick(Dt);
                rig.SetFieldTime(ft);
                var c = rig.OutfielderFenceClearance();
                if (c.Fielders < 3) continue;
                row.Frames++;
                if (c.Drawn < 0f) row.FramesIn++;
                if (c.Judged < row.MinJudged) row.MinJudged = c.Judged;
                if (c.Drawn >= row.MinDrawn) continue;
                row.MinDrawn = c.Drawn; row.At = ft; row.Pos = c.Pos.ToString(); row.Bone = c.Bone;
                float dead = rig.HomeRunDeadTimeForCapture;
                row.Stage = float.IsPositiveInfinity(dead) ? "-" : ft < dead ? "飛行中" : ft < dead + 1.2f ? "死球直後" : "一周の間";
                row.Clips = rig.FielderIdleDiagForCapture().Replace("\n", " | ").Replace("\r", "");
            }
            rig.EndFieldPlay();
            rig.HideBall();
            return row;
        }

        /// <summary>1試合ぶんの該当の打球1本について、その外野手の毎コマの内訳を書き出す（<c>&lt;id&gt;-trace.txt</c>）。</summary>
        public static string Trace(string stadiumId, Kind kind, int seed, int pa, FieldPosition pos, float from, float to)
        {
            var st = FindStadium(stadiumId);
            if (st == null) return "球場が無い: " + stadiumId;
            var shot = Collect(st, kind, 99, 1, (ulong)seed).Find(s => s.Pa == pa);
            if (shot == null) return "その打球が無い";
            var rig = NewRigFor(st);
            if (rig == null) return "rig が作れない";
            var sb = new StringBuilder();
            try
            {
                float t0 = StartOf(shot.Play), end = (float)shot.Play.Dur;
                rig.BeginFieldPlay(shot.Play, t0);
                int i = 0;
                for (float ft = t0; ft < end; ft += Dt)
                {
                    if (ft > t0) rig.Tick(Dt);   // 本番と同じ順（Tick → SetFieldTime）
                    rig.SetFieldTime(ft);
                    if (ft >= from && ft <= to && i++ % 5 == 0) sb.AppendLine(rig.FenceTraceForCapture(pos));
                }
            }
            finally { rig.Dispose(); }
            Directory.CreateDirectory(Dir);
            File.WriteAllText(Path.Combine(Dir, stadiumId + "-trace.txt"), sb.ToString());
            return sb.ToString();
        }

        public static string Run(string stadiumId = "standard_01", Kind kind = Kind.HomeRun, int perDirection = 4)
        {
            var st = FindStadium(stadiumId);
            if (st == null) return "球場が無い: " + stadiumId;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var shots = Collect(st, kind, perDirection);
            double collectSec = watch.Elapsed.TotalSeconds;
            var rig = NewRigFor(st);
            if (rig == null) return "rig が作れない";
            var sb = new StringBuilder();
            sb.AppendLine($"# {stadiumId}（{st.Name}）{kind} 左{st.LeftM}/中{st.CenterM}/右{st.RightM} {shots.Count}本");
            sb.AppendLine("seed\tpa\t方向\t描いた面まで[m]\t判定のフェンスまで[m]\t測ったコマ\t入ったコマ\t位置\t骨\t段\t時刻\t収録");
            int bad = 0;
            try
            {
                foreach (var shot in shots)
                {
                    var r = Measure(rig, shot);
                    if (r.FramesIn > 0) bad++;
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0}\t{1}\t{2}\t{3:F2}\t{4:F2}\t{5}\t{6}\t{7}\t{8}\t{9}\t{10:F2}\t{11}",
                        shot.Seed, shot.Pa, shot.Dir, r.MinDrawn, r.MinJudged, r.Frames, r.FramesIn, r.Pos, r.Bone, r.Stage, r.At, r.Clips));
                }
            }
            finally { rig.Dispose(); }
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "# 面の外へ入った打球: {0}/{1}（拾う {2:F0}秒・全部 {3:F0}秒）",
                bad, shots.Count, collectSec, watch.Elapsed.TotalSeconds));
            Directory.CreateDirectory(Dir);
            File.WriteAllText(Path.Combine(Dir, stadiumId + "-" + kind + ".txt"), sb.ToString());
            return sb.ToString();
        }
    }
}
#endif
