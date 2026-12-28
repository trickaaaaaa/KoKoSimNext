using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Saves;

/// <summary>
/// 自校の試合の記録（<see cref="AnalyticsEventStore"/>）の JSON 往復（issue #1912・セーブ v57）。
///
/// <para>1試合を1かたまりにし、見出し以外の数値は<b>コンマ区切りの整数の並び1本（文字列）</b>で焼く。
/// 1球ずつ JSON の値にすると、読み込みで数値1つごとに節が作られて重い。桁は <see cref="GameEventRounding"/>、空欄は null。</para>
/// <para>列挙型は番号で並べ、番号→名前の表を先頭に1度だけ置く＝メンバの並べ替えに強い（名前で往復するのと同じ）。</para>
/// </summary>
internal static class AnalyticsSaves
{
    public static JsonObject ToJson(AnalyticsEventStore store)
    {
        var enums = new JsonObject();
        EnumCodes.WriteAll(enums);
        var games = new JsonArray();
        foreach (var g in store.Games) games.Add(GameToJson(g));
        return new JsonObject().Add("enums", enums).Add("games", games);
    }

    public static void RestoreInto(AnalyticsEventStore target, JsonObject o)
    {
        target.Clear();
        var codes = new EnumCodes(o.Obj("enums"));
        foreach (var v in o.Arr("games").Items) target.Add(GameFromJson(v.AsObject(), codes));
    }

    private static JsonObject GameToJson(GameEventLog g)
    {
        var h = g.Header;
        var w = new Writer();
        // 選手IDの順に並べる＝同じ中身なら同じ文字列。
        var ids = new List<int>(h.OwnGrades.Keys);
        ids.Sort();
        w.Int(ids.Count);
        foreach (var id in ids) { w.Int(id); w.Int(h.OwnGrades[id]); }
        w.Int(h.Spins.Count);
        foreach (var s in h.Spins) { w.Bool(s.IsAway); w.Int(s.PlayerId); w.Enum(s.Type); w.Num(s.Rpm, 1.0); }

        w.Int(g.PlateAppearances.Count);
        foreach (var pa in g.PlateAppearances) WritePa(w, pa);

        w.Int(g.BaseRunning.Count);
        foreach (var s in g.BaseRunning)
        {
            w.Int(s.PaIndex); w.Int(s.PitchNumber); w.Int(s.RunnerId); w.Int(s.PitcherId); w.Int(s.CatcherId);
            w.Enum(s.Target);
            w.Flags(s.IsTop, s.Success, s.Pitchout);
        }
        w.Int(g.RunnerOuts.Count);
        foreach (var r in g.RunnerOuts)
        {
            w.Int(r.PaIndex); w.Int(r.PitchNumber); w.Bool(r.IsTop); w.Int(r.RunnerId); w.Int(r.PitcherId); w.Enum(r.Kind);
        }
        w.Int(g.Fielding.Count);
        foreach (var f in g.Fielding)
        {
            w.Int(f.PaIndex); w.Bool(f.IsTop); w.Int(f.FielderId); w.Enum(f.Position); w.Enum(f.Kind);
        }
        w.Int(g.Runs.Count);
        foreach (var r in g.Runs)
        {
            w.Bool(r.IsAway); w.Int(r.PlayerId); w.Int(r.Scored); w.Int(r.Allowed); w.Int(r.EarnedAllowed);
        }

        // 投手ごとの投げ方（E3・E6〜E8・v60）は別の並び1本＝キーが無い旧セーブは空で読む。
        var rw = new Writer();
        rw.Int(h.Releases.Count);
        foreach (var l in h.Releases)
        {
            rw.Bool(l.IsAway); rw.Int(l.PlayerId); rw.Num(l.FastballClockDeg, 100.0);
            rw.Num(l.ExtensionM, 1000.0); rw.Num(l.HeightM, 1000.0); rw.Num(l.SideM, 1000.0);
        }

        // 平均的な野手での余裕と担当（守備の指標・v62・issue #2071）は別の並び1本＝打球のある打席の順に3つずつ。
        // キーが無い旧セーブは null で読む。
        var aw = new Writer();
        foreach (var pa in g.PlateAppearances)
            if (pa.BattedBall is { } b) { aw.Num(b.AverageMarginSeconds, GameEventRounding.Fine); aw.Enum(b.ResponsibleBy); aw.Int(b.ResponsibleId); }

        // 球を受けた捕手と際どい球の判定の確率（H8・v64・issue #2072）は別の並び1本。打席ごとに「最初の球の捕手・捕手の替わった球の数と
        // （何球目, 捕手）」、続けて球ごとに確率（帯の外の球は空）。キーが無い旧セーブは null で読む。
        var fw = new Writer();
        foreach (var pa in g.PlateAppearances)
        {
            if (pa.Pitches.Count == 0) continue;
            fw.Int(pa.Pitches[0].CatcherId);
            var changes = new List<int>();
            for (var i = 1; i < pa.Pitches.Count; i++)
                if (pa.Pitches[i].CatcherId != pa.Pitches[i - 1].CatcherId) changes.Add(i);
            fw.Int(changes.Count);
            foreach (var i in changes) { fw.Int(i); fw.Int(pa.Pitches[i].CatcherId); }
            foreach (var p in pa.Pitches) fw.Num(p.EdgeStrikeProbability, GameEventRounding.Fine);
        }

        return new JsonObject()
            .Add("sid", h.SchoolId).Add("y", h.Year).Add("w", h.Week).Add("m", h.Month).Add("d", h.Day).Add("q", h.Sequence)
            .Add("k", EnumJson.WriteNullable(h.Kind)).Add("rd", h.RoundName).Add("of", h.IsOfficial)
            .Add("oid", h.OpponentId).Add("opp", h.OpponentName).Add("ot", EnumJson.Write(h.OpponentTier))
            .Add("ol", h.OpponentLinked).Add("st", h.StadiumId).Add("away", h.ManagerIsAway)
            .Add("n", w.ToString()).Add("rl", rw.ToString()).Add("am", aw.ToString()).Add("fr", fw.ToString());
    }

    private static GameEventLog GameFromJson(JsonObject o, EnumCodes codes)
    {
        var r = new Reader(o.Str("n") ?? "", codes);
        var grades = new Dictionary<int, int>();
        for (var n = r.Int(); n > 0; n--) { var id = r.Int(); grades[id] = r.Int(); }
        var spins = new List<PitchSpinLine>();
        for (var n = r.Int(); n > 0; n--) spins.Add(new PitchSpinLine(r.Bool(), r.Int(), r.Enum<PitchType>(), r.Num(1.0)));

        var pas = new List<PlateAppearanceEvent>();
        for (var n = r.Int(); n > 0; n--) pas.Add(ReadPa(r));

        var running = new List<BaseRunningEvent>();
        for (var n = r.Int(); n > 0; n--)
        {
            int pa = r.Int(), pitch = r.Int();
            int? runner = r.IntN(), pitcher = r.IntN(), catcher = r.IntN();
            var target = r.Enum<StealTarget>();
            var f = r.Int();
            running.Add(new BaseRunningEvent(pa, pitch, Bit(f, 0), runner, pitcher, catcher, target, Bit(f, 1), Bit(f, 2)));
        }
        var outs = new List<RunnerOutRecord>();
        for (var n = r.Int(); n > 0; n--)
            outs.Add(new RunnerOutRecord(r.Int(), r.Int(), r.Bool(), r.IntN(), r.IntN(), r.Enum<RunnerOutKind>()));
        var fielding = new List<FieldingEvent>();
        for (var n = r.Int(); n > 0; n--)
            fielding.Add(new FieldingEvent(r.Int(), r.Bool(), r.IntN(), r.EnumN<FieldPosition>(), r.EnumN<FieldingErrorKind>()));
        var runs = new List<RunsLine>();
        for (var n = r.Int(); n > 0; n--) runs.Add(new RunsLine(r.Bool(), r.Int(), r.Int(), r.Int(), r.Int()));
        r.ExpectEnd();
        var releases = new List<PitcherReleaseLine>();
        if (o.Has("rl") && o.Str("rl") is { } rl)
        {
            var rr = new Reader(rl, codes);
            for (var n = rr.Int(); n > 0; n--)
                releases.Add(new PitcherReleaseLine(rr.Bool(), rr.Int(), rr.Num(100.0), rr.Num(1000.0), rr.Num(1000.0), rr.Num(1000.0)));
            rr.ExpectEnd();
        }
        if (o.Has("am") && o.Str("am") is { Length: > 0 } am)
        {
            var ar = new Reader(am, codes);
            for (var i = 0; i < pas.Count; i++)
                if (pas[i].BattedBall is { } b)
                    pas[i] = pas[i] with { BattedBall = b with { AverageMarginSeconds = ar.NumN(GameEventRounding.Fine), ResponsibleBy = ar.EnumN<FieldPosition>(), ResponsibleId = ar.IntN() } };
            ar.ExpectEnd();
        }
        if (o.Has("fr") && o.Str("fr") is { Length: > 0 } fr)
        {
            var fr2 = new Reader(fr, codes);
            for (var i = 0; i < pas.Count; i++)
            {
                var ps = pas[i].Pitches;
                if (ps.Count == 0) continue;
                var catcher = fr2.IntN();
                var changeAt = new Dictionary<int, int?>();
                for (var n = fr2.Int(); n > 0; n--) { var at = fr2.Int(); changeAt[at] = fr2.IntN(); }
                var list = new List<PitchEvent>(ps.Count);
                for (var k = 0; k < ps.Count; k++)
                {
                    if (changeAt.TryGetValue(k, out var c)) catcher = c;
                    list.Add(ps[k] with { CatcherId = catcher, EdgeStrikeProbability = fr2.NumN(GameEventRounding.Fine) });
                }
                pas[i] = pas[i] with { Pitches = list };
            }
            fr2.ExpectEnd();
        }

        // 練習試合（Kind 無し）は昔、通算の週（(年度-1)×50＋週）を入れていた＝年内の週（0〜49）へ直す。
        // 公式戦は最初から年内の週なので触らない。1年目の値は変わらない（#3067）。
        var kind = EnumJson.ReadNullable<TournamentKind>(o.Str("k"));
        var week = o.Int("w");
        if (kind is null && week >= new SeasonCalendar().WeeksPerYear) week %= new SeasonCalendar().WeeksPerYear;
        return new GameEventLog(new GameEventHeader
        {
            SchoolId = o.Int("sid"), Year = o.Int("y"), Week = week, Month = o.Int("m"), Day = o.Int("d"), Sequence = o.Int("q"),
            Kind = kind, RoundName = o.Str("rd") ?? "", IsOfficial = o.Bool("of"),
            OpponentId = o.Int("oid"), OpponentName = o.Str("opp") ?? "", OpponentTier = EnumJson.Read<Tier>(o.Str("ot")),
            OpponentLinked = o.Bool("ol"), StadiumId = o.Str("st"), ManagerIsAway = o.Bool("away"), OwnGrades = grades, Spins = spins, Releases = releases,
        })
        {
            PlateAppearances = pas, BaseRunning = running, RunnerOuts = outs, Fielding = fielding, Runs = runs,
        };
    }

    // ===== 打席 =====

    private static void WritePa(Writer w, PlateAppearanceEvent pa)
    {
        w.Flags(pa.IsTop, pa.BaseFirstBefore, pa.BaseSecondBefore, pa.BaseThirdBefore,
            pa.BaseFirstAfter, pa.BaseSecondAfter, pa.BaseThirdAfter, pa.SacBunt, pa.SacFly, pa.IntentionalWalk, pa.BattedBall is not null);
        w.Int(pa.Inning); w.Int(pa.BatterOrder); w.Int(pa.BatterId); w.Int(pa.PitcherId);
        w.Enum(pa.BatterSide); w.Enum(pa.PitcherThrows);
        w.Int(pa.OutsBefore); w.Int(pa.OffenseRunsBefore); w.Int(pa.DefenseRunsBefore);
        w.Enum(pa.Result); w.Int(pa.RunsScored); w.Int(pa.Rbi); w.Int(pa.Outs);
        w.Int(pa.Changes.Count);
        foreach (var c in pa.Changes) { w.Int(c.PitchNumber); w.Bool(c.IsPitcher); w.Int(c.OutId); w.Int(c.InId); }
        w.Int(pa.Pitches.Count);
        foreach (var p in pa.Pitches)
        {
            // ほとんどの球は打席の打者・投手・左右と同じ＝違う球だけ4つ足す。
            var own = p.BatterId != pa.BatterId || p.PitcherId != pa.PitcherId
                || p.BatterSide != pa.BatterSide || p.PitcherThrows != pa.PitcherThrows;
            w.Flags(p.Pitchout, p.ForcedTake, p.ForcedSwing, own);
            if (own) { w.Int(p.BatterId); w.Int(p.PitcherId); w.Enum(p.BatterSide); w.Enum(p.PitcherThrows); }
            w.Enum(p.Kind); w.Int(p.BallsAfter); w.Int(p.StrikesAfter); w.Enum(p.Type); w.Enum(p.Sign);
            w.Num(p.LocationX, GameEventRounding.Fine); w.Num(p.LocationY, GameEventRounding.Fine);
            w.Num(p.AimX, GameEventRounding.Fine); w.Num(p.AimY, GameEventRounding.Fine);
            w.Num(p.VelocityKmh, GameEventRounding.Tenth);
            w.Num(p.VerticalBreakM, GameEventRounding.Fine); w.Num(p.HorizontalBreakM, GameEventRounding.Fine);
        }
        if (pa.BattedBall is not { } b) return;
        w.Num(b.ExitVelocityKmh, GameEventRounding.Tenth); w.Num(b.LaunchAngleDeg, GameEventRounding.Tenth);
        w.Num(b.BearingDeg, GameEventRounding.Tenth); w.Enum(b.Class);
        w.Num(b.MaxExitVelocityKmh, GameEventRounding.Tenth); w.Num(b.ContactQuality, GameEventRounding.Fine);
        w.Num(b.PitchX, GameEventRounding.Fine); w.Num(b.PitchY, GameEventRounding.Fine);
        w.Enum(b.FieldedBy); w.Int(b.FielderId);
        w.Num(b.LandingX, GameEventRounding.Cm); w.Num(b.LandingZ, GameEventRounding.Cm); w.Num(b.RangeM, GameEventRounding.Cm);
        w.Num(b.HangTimeSeconds, GameEventRounding.Cm); w.Bool(b.FoulFly); w.Enum(b.Result);
    }

    private static PlateAppearanceEvent ReadPa(Reader r)
    {
        var f = r.Int();
        int inning = r.Int(), order = r.Int();
        int? batter = r.IntN(), pitcher = r.IntN();
        var side = r.Enum<Handedness>();
        var throws = r.Enum<Handedness>();
        int outsBefore = r.Int(), off = r.Int(), def = r.Int();
        var result = r.EnumN<PlateAppearanceResult>();
        int scored = r.Int(), rbi = r.Int(), outs = r.Int();
        var changes = new List<AtBatChangeEvent>();
        for (var n = r.Int(); n > 0; n--) changes.Add(new AtBatChangeEvent(r.Int(), r.Bool(), r.IntN(), r.IntN()));
        var count = r.Int();
        var pitches = new List<PitchEvent>(count);
        for (var n = count; n > 0; n--)
        {
            var pf = r.Int();
            var (bId, pId, bs, pt) = Bit(pf, 3)
                ? (r.IntN(), r.IntN(), r.Enum<Handedness>(), r.Enum<Handedness>())
                : (batter, pitcher, side, throws);
            pitches.Add(new PitchEvent(bId, pId, bs, pt,
                r.Enum<PitchKind>(), r.Int(), r.Int(), r.Enum<PitchType>(),
                Sign: r.EnumN<PitchBattingOverride>(),
                LocationX: r.Num(GameEventRounding.Fine), LocationY: r.Num(GameEventRounding.Fine),
                AimX: r.Num(GameEventRounding.Fine), AimY: r.Num(GameEventRounding.Fine),
                VelocityKmh: r.Num(GameEventRounding.Tenth),
                VerticalBreakM: r.Num(GameEventRounding.Fine), HorizontalBreakM: r.Num(GameEventRounding.Fine),
                Pitchout: Bit(pf, 0), ForcedTake: Bit(pf, 1), ForcedSwing: Bit(pf, 2)));
        }
        BattedBallEvent? ball = null;
        if (Bit(f, 10))
            ball = new BattedBallEvent(
                r.Num(GameEventRounding.Tenth), r.Num(GameEventRounding.Tenth), r.Num(GameEventRounding.Tenth), r.EnumN<BattedBallClass>(),
                r.NumN(GameEventRounding.Tenth), r.NumN(GameEventRounding.Fine), r.Num(GameEventRounding.Fine), r.Num(GameEventRounding.Fine),
                r.EnumN<FieldPosition>(), r.IntN(),
                r.NumN(GameEventRounding.Cm), r.NumN(GameEventRounding.Cm), r.NumN(GameEventRounding.Cm), r.NumN(GameEventRounding.Cm),
                r.Bool(), r.Enum<PlateAppearanceResult>());
        return new PlateAppearanceEvent
        {
            Inning = inning, IsTop = Bit(f, 0), BatterOrder = order, BatterId = batter, PitcherId = pitcher,
            BatterSide = side, PitcherThrows = throws, OutsBefore = outsBefore,
            BaseFirstBefore = Bit(f, 1), BaseSecondBefore = Bit(f, 2), BaseThirdBefore = Bit(f, 3),
            BaseFirstAfter = Bit(f, 4), BaseSecondAfter = Bit(f, 5), BaseThirdAfter = Bit(f, 6),
            OffenseRunsBefore = off, DefenseRunsBefore = def, Result = result, RunsScored = scored, Rbi = rbi, Outs = outs,
            SacBunt = Bit(f, 7), SacFly = Bit(f, 8), IntentionalWalk = Bit(f, 9),
            Changes = changes, Pitches = pitches, BattedBall = ball,
        };
    }

    private static bool Bit(int flags, int i) => (flags & (1 << i)) != 0;

    // ===== 数値の並び =====

    private sealed class Writer
    {
        private readonly StringBuilder _sb = new();
        private bool _any;

        private void Sep() { if (_any) _sb.Append(','); _any = true; }
        public void Int(int v) { Sep(); _sb.Append(v.ToString(CultureInfo.InvariantCulture)); }
        public void Int(int? v) { if (v is { } x) Int(x); else Sep(); }
        public void Bool(bool v) => Int(v ? 1 : 0);
        public void Num(double v, double scale) => Int(GameEventRounding.ToInt(v, scale));
        public void Num(double? v, double scale) { if (v is { } x) Num(x, scale); else Sep(); }
        public void Enum<T>(T v) where T : struct, Enum => Int(EnumTable<T>.CodeOf(v));
        public void Enum<T>(T? v) where T : struct, Enum { if (v is { } x) Enum(x); else Sep(); }
        public void Flags(params bool[] bits)
        {
            var n = 0;
            for (var i = 0; i < bits.Length; i++) if (bits[i]) n |= 1 << i;
            Int(n);
        }
        public override string ToString() => _sb.ToString();
    }

    private sealed class Reader
    {
        private readonly string _s;
        private readonly EnumCodes _codes;
        private int _i;

        public Reader(string s, EnumCodes codes) { _s = s; _codes = codes; }

        public int? IntN()
        {
            if (_i > _s.Length) throw new FormatException("記録の数値が足りない");
            var start = _i;
            var neg = _i < _s.Length && _s[_i] == '-';
            if (neg) _i++;
            long v = 0;
            var digits = 0;
            for (; _i < _s.Length && _s[_i] != ','; _i++, digits++)
            {
                var d = _s[_i] - '0';
                if (d < 0 || d > 9) throw new FormatException("記録の数値が壊れている");
                v = v * 10 + d;
                if (v > 2147483648L) throw new FormatException("記録の数値が大きすぎる");
            }
            var empty = _i == start;
            if (!empty && digits == 0) throw new FormatException("記録の数値が壊れている");
            _i++;   // 区切りの次へ（末尾なら Length+1）
            if (!neg && v > int.MaxValue) throw new FormatException("記録の数値が大きすぎる");   // 負は int.MinValue まで読める（書けてしまったセーブを救う）
            return empty ? (int?)null : (int)(neg ? -v : v);
        }

        public int Int() => IntN() ?? throw new FormatException("記録の数値が空");
        public bool Bool() => Int() != 0;
        public double Num(double scale) => GameEventRounding.ToDouble(Int(), scale);
        public double? NumN(double scale) => IntN() is { } n ? GameEventRounding.ToDouble(n, scale) : (double?)null;
        public T Enum<T>() where T : struct, Enum => _codes.Of<T>(Int()) ?? default;
        public T? EnumN<T>() where T : struct, Enum => IntN() is { } n ? _codes.Of<T>(n) : null;
        public void ExpectEnd() { if (_i != _s.Length + 1) throw new FormatException("記録の数値が余っている"); }
    }

    private static class EnumTable<T> where T : struct, Enum
    {
        public static readonly T[] Values = (T[])Enum.GetValues(typeof(T));
        public static int CodeOf(T v) => Array.IndexOf(Values, v);
    }

    /// <summary>保存したときの番号 → いまの列挙値。知らない名前は null（<see cref="EnumJson"/> と同じく落とさない）。</summary>
    private sealed class EnumCodes
    {
        private readonly Dictionary<Type, Array> _maps = new();

        public static void WriteAll(JsonObject o)
        {
            Write<PitchKind>(o); Write<PitchType>(o); Write<PitchBattingOverride>(o); Write<Handedness>(o);
            Write<PlateAppearanceResult>(o); Write<BattedBallClass>(o); Write<FieldPosition>(o);
            Write<FieldingErrorKind>(o); Write<StealTarget>(o); Write<RunnerOutKind>(o);
        }

        public EnumCodes(JsonObject o)
        {
            Read<PitchKind>(o); Read<PitchType>(o); Read<PitchBattingOverride>(o); Read<Handedness>(o);
            Read<PlateAppearanceResult>(o); Read<BattedBallClass>(o); Read<FieldPosition>(o);
            Read<FieldingErrorKind>(o); Read<StealTarget>(o); Read<RunnerOutKind>(o);
        }

        public T? Of<T>(int code) where T : struct, Enum => ((T?[])_maps[typeof(T)])[code];

        private static void Write<T>(JsonObject o) where T : struct, Enum
        {
            var names = new JsonArray();
            foreach (var v in EnumTable<T>.Values) names.Add(EnumJson.Write(v));
            o.Add(typeof(T).Name, names);
        }

        private void Read<T>(JsonObject o) where T : struct, Enum
        {
            var items = o.Arr(typeof(T).Name).Items;
            var map = new T?[items.Count];
            for (var i = 0; i < map.Length; i++) map[i] = EnumJson.ReadNullable<T>((items[i] as JsonString)?.Value);
            _maps[typeof(T)] = map;
        }
    }
}
