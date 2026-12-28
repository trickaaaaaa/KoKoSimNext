#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Unity.Match;
using UnityEngine;

namespace KokoSim.UnityEditorTools
{
    /// <summary>
    /// 【開発用・エディタ限定】盗塁の送球で捕手が的（二塁）を向いて
    /// 投げ始めているかの確認撮影（issue #511）。<see cref="DuelThrowFacingShot"/> と同じ物差し
    /// （<c>DuelStageRig.FieldThrowDiagForCapture</c> の実測）だが、盗塁は
    /// <see cref="Playback.PlaybackSamples"/> に収録が無い（打球が出ないプレー）ので、
    /// <see cref="TimelineBuilder.BuildSteal"/> で直接組む。
    /// </summary>
    public static class DuelStealThrowFacingShot
    {
        private const string Dir = "out/duel-stage/throwfacing";

        private const int W = 560;
        private const int H = 560;
        private const int Cols = 4;

        // リリースの何秒後まで撮るか（流し始めは TryBeginDuelThrow の fireAt）。
        private const float TailSeconds = 0.25f;
        private const float FrameHeightM = 3.2f;

        [UnityEditor.MenuItem("KokoSim/Duel/#511 盗塁送球の体の向きを撮る")]
        public static void Run()
        {
            Directory.CreateDirectory(Dir);
            var log = new StringBuilder();

            foreach (var (label, play) in BuildScenarios())
            {
                var plan = ThrowsOf(play);
                if (plan.Count == 0)
                {
                    log.AppendLine("# " + label + "\t(送球区間なし＝スキップ)");
                    continue;
                }

                var rig = new DuelStageRig();
                try
                {
                    if (!rig.Available)
                    {
                        Debug.LogError("[#511Shot] DuelStageRig が組めない（素体/クリップ未導入）");
                        return;
                    }
                    rig.EnsureSize(W, H);
                    float step = 1f / DuelStageRig.PoseFps;
                    for (int i = 0; i < 24; i++) rig.Tick(step);   // 盗塁前の構え

                    // 実ゲーム（MatchLiveController.EnterStealPlay → RenderStealFrame → HandOffStealToFieldView）と同じ流れ:
                    // 対決ビュー据え置きのまま送球クリップを直乗せ（TryBeginDuelThrow → StepDuelThrow）し、
                    // DuelThrowHandoffAt（捕手はリリースより前）になったら EndDuelThrow して守備ビューへ渡す（#3080）。
                    var cut = plan[0].TRelease;
                    bool handedOff = false;
                    if (!rig.TryBeginDuelThrow(play, out float fireAt))
                    {
                        handedOff = true;
                        log.AppendLine("# " + label + "\t(TryBeginDuelThrow が false＝即座に守備ビューへ渡る経路)");
                        fireAt = cut;
                        rig.BeginFieldPlay(play, cut);
                    }
                    float handoffRaw = rig.DuelThrowHandoffAt;
                    float handoff = float.IsFinite(handoffRaw) ? Mathf.Min(cut, handoffRaw) : cut;
                    log.AppendLine("# " + label + "\tfireAt=" + fireAt.ToString("F3") + "\thandoffAt="
                        + handoff.ToString("F3") + "\trelease=" + cut.ToString("F3"));

                    // 流し始めからリリースの 0.25 秒後までを、ポーズの刻みで重複なく並べる
                    var frames = new List<Texture2D>();
                    float tEnd = cut + TailSeconds;
                    for (float t = fireAt; t <= tEnd + 1e-4f; t += step)
                    {
                        rig.Tick(step);
                        if (!handedOff && t >= handoff)
                        {
                            rig.EndDuelThrow();
                            rig.BeginFieldPlay(play, Mathf.Min(t, cut));
                            handedOff = true;
                        }
                        if (handedOff) rig.SetFieldTime(t); else rig.StepDuelThrow(t);
                        AimAtThrower(rig, play, plan[0], t);
                        rig.RenderNow();
                        frames.Add(Grab(rig.Target));
                        log.AppendLine(t.ToString("F3") + "\t" + (handedOff ? "field" : "duel"));
                    }
                    rig.ClearPreviewFrame();
                    var sheets = new Dictionary<int, List<Texture2D>> { { 0, frames } };

                    foreach (var kv in sheets)
                    {
                        WriteSheet(kv.Value, label + "-" + kv.Key + "-"
                            + plan[kv.Key].From + "to" + plan[kv.Key].To);
                        foreach (var f in kv.Value) Object.DestroyImmediate(f);
                    }

                    log.AppendLine("# " + label);
                    log.Append(rig.FieldThrowDiagForCapture());
                }
                finally
                {
                    rig.Dispose();
                }
            }

            File.WriteAllText(Path.Combine(Dir, "steal-throws.tsv"), log.ToString());
            Debug.Log("[#511Shot] DONE -> " + Dir + "\n" + log);
        }

        private static IEnumerable<(string, PlaybackPlay)> BuildScenarios()
        {
            var c = new BaserunningCoefficients();
            var field = new FieldGeometry();
            var runner = new Player { Speed = 80, Steal = 75 };
            var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 60 };

            yield return ("steal2nd-safe", PlayTimelineAdapter.ToPlaybackPlay(
                TimelineBuilder.BuildSteal(runner, catcher, StealResult.Safe, c, field)));
            yield return ("steal2nd-out", PlayTimelineAdapter.ToPlaybackPlay(
                TimelineBuilder.BuildSteal(runner, catcher, StealResult.CaughtStealing, c, field)));
        }

        private static void AimAtThrower(DuelStageRig rig, PlaybackPlay play, ThrowPlan p, float t)
        {
            var fp = PlaybackEvaluator.FielderAt(play, p.From, Mathf.Min(t, p.TRelease)).Pos;
            var here = new Vector3((float)fp.X, 0f, (float)fp.Y);
            var dir = new Vector3(p.Target.x - here.x, 0f, p.Target.z - here.z);
            if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
            dir.Normalize();
            rig.FramePreview(here - dir * 4.2f + Vector3.up * 2.4f,
                here + Vector3.up * 1.0f, FrameHeightM);
        }

        private struct ThrowPlan
        {
            public FieldPosition From, To;
            public float TRelease;
            public Vector3 Target;
        }

        private static List<ThrowPlan> ThrowsOf(PlaybackPlay play)
        {
            var list = new List<ThrowPlan>();
            if (play?.Ball == null) return list;
            foreach (var seg in play.Ball)
            {
                var eb = seg as EndpointBallSegment;
                bool isThrow = eb != null ? eb.Kind == BallSegmentKind.Throw : seg is ThrowSegment;
                if (!isThrow) continue;
                var from = seg.At(0.0);
                var to = seg.At(seg.T1 - seg.T0);
                list.Add(new ThrowPlan
                {
                    From = seg.FromRole ?? Nearest(play, (float)seg.T0, from.X, from.Y),
                    To = seg.ToRole ?? Nearest(play, (float)seg.T1, to.X, to.Y),
                    TRelease = (float)seg.T0,
                    Target = new Vector3((float)to.X, (float)to.H, (float)to.Y),
                });
            }
            return list;
        }

        private static FieldPosition Nearest(PlaybackPlay play, float t, double x, double y)
        {
            var all = new[]
            {
                FieldPosition.Pitcher, FieldPosition.Catcher, FieldPosition.FirstBase,
                FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop,
                FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
            };
            var best = FieldPosition.Pitcher;
            float bestD = float.MaxValue;
            foreach (var pos in all)
            {
                var p = PlaybackEvaluator.FielderAt(play, pos, t).Pos;
                float d = new Vector2((float)(p.X - x), (float)(p.Y - y)).magnitude;
                if (d < bestD) { bestD = d; best = pos; }
            }
            return best;
        }

        private static Texture2D Grab(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            return tex;
        }

        private static void WriteSheet(List<Texture2D> frames, string name)
        {
            if (frames.Count == 0) return;
            int cols = Mathf.Min(Cols, frames.Count);
            int rows = Mathf.CeilToInt(frames.Count / (float)cols);
            int fw = frames[0].width, fh = frames[0].height;
            var sheet = new Texture2D(cols * fw, rows * fh, TextureFormat.RGBA32, false);
            try
            {
                for (int i = 0; i < frames.Count; i++)
                    sheet.SetPixels32((i % cols) * fw, (rows - 1 - i / cols) * fh, fw, fh,
                        frames[i].GetPixels32());
                sheet.Apply();
                File.WriteAllBytes(Path.Combine(Dir, name + ".png"), sheet.EncodeToPNG());
                Debug.Log("[#511Shot] wrote " + name + " (" + frames.Count + " コマ)");
            }
            finally
            {
                Object.DestroyImmediate(sheet);
            }
        }
    }
}
#endif
