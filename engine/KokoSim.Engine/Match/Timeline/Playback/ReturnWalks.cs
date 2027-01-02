using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Timeline.Playback;

/// <summary>
/// 守備ビューから、決着の後に定位置へ歩いて戻るだけの動きを取り除く（issue #406①）。プレーは決まっているのに、戻る絵を待たされるのを避ける。
/// エンジンのタイムラインには残す＝2D俯瞰（デバッグ）では見える。表示専用の純関数。
/// </summary>
public static class ReturnWalks
{
    /// <summary>行き先が定位置からこの距離[m]以内なら「戻る動き」。</summary>
    private const double HomeMeters = 0.5;

    /// <summary>
    /// 戻る動きを除いたプレー。消すのは、決着（<see cref="PlaybackPlay.ResAt"/>）より後に始まり、行き先が自分の定位置のものだけ。
    /// 以前は決着の後に始まる動きを全部消していて、打球を追った二遊間が二塁に入る動きまで消え、センターが誰もいない二塁へ投げていた（issue #3707）。
    /// </summary>
    public static PlaybackPlay Strip(PlaybackPlay play)
    {
        if (play.FoulView is Fielding.FoulViewKind.LineFoul or Fielding.FoulViewKind.Backstop) return play;   // ファウルは、判定のあとの動きも見せる
        if (play.Moves is null || play.Moves.Count == 0) return play;
        // エラー出塁（issue #439）は決着（処理した時刻）の後もプレーが続く＝こぼれ球・逸れた球を追って拾う動きが本編なので剥がさない。
        if (play.Judgements is not null)
            foreach (var j in play.Judgements)
                if (j.Kind == JudgementKind.Error || play.Fumbled && j.Kind == JudgementKind.InfieldFly) return play;   // 落球の宣告も拾い直しが続く（issue #3531）
        // 本塁への送球を横へ動いて捕り、戻ってタッチする捕手（issue #3550）も本編＝剥がさない
        EndpointBallSegment? homeTag = null;
        if (play.Ball is not null)
            foreach (var b in play.Ball)
                if (b is EndpointBallSegment { TagSeconds: not null } h) homeTag = h;

        var filtered = new Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>>();
        var changed = false;
        foreach (var kv in play.Moves)
        {
            var kept = new List<PlaybackMove>(kv.Value.Count);
            foreach (var m in kv.Value)
            {
                // 走りながら掬った後に勢いのまま運ぶ移動（RunOut。issue #1079）は、捕球の瞬間（決着の後）に始まっても戻りではない。
                // 剥がすと野手が捕球点に残り、送球の始点（運んで止まった点）から最大4m離れた所で投げていた
                var tagging = homeTag is not null && kv.Key == homeTag.ToRole && m.T0 >= homeTag.T0 - 1e-6 && m.T0 <= homeTag.T1 + homeTag.TagSeconds;
                if (m.T0 >= play.ResAt && m.Profile != MoveProfile.RunOut && !tagging && GoesHome(play, kv.Key, m)) { changed = true; continue; }
                kept.Add(m);
            }
            if (kept.Count > 0) filtered[kv.Key] = kept;
        }
        return changed ? play with { Moves = filtered } : play;
    }

    /// <summary>行き先が定位置か。定位置を持たない再生データ（モック）は、決着後の動きを全部「戻り」と見る。</summary>
    private static bool GoesHome(PlaybackPlay play, FieldPosition role, PlaybackMove m)
        => play.Starts is null || !play.Starts.TryGetValue(role, out var home)
           || Math.Sqrt((m.To.X - home.X) * (m.To.X - home.X) + (m.To.Y - home.Y) * (m.To.Y - home.Y)) < HomeMeters;
}
