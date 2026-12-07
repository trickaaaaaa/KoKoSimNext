using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Replay;
using Xunit;

namespace KokoSim.Engine.Tests.Replay;

/// <summary>
/// 再生データの版が「試合結果に効く項目」だけで決まること（issue #1907）。全公開プロパティを1つずつ変えてみて、
/// 列挙した項目なら版が変わり、それ以外（観測用の項目。これから足すものも含む）なら版が変わらないことを確かめる。
/// </summary>
public sealed class MatchReplayVersionTests
{
    private static readonly GameResult Probe = MatchReplayVersion.PlayProbe(MatchReplayVersion.ProbeContext());

    private static readonly string[] ResultItems =
    {
        "AwayRuns", "HomeRuns", "InningsPlayed", "TotalPitches", "PitcherChanges", "AwayLineScore", "HomeLineScore",
        "AwayHits", "HomeHits", "AwayErrors", "HomeErrors", "DoublePlayCount", "FieldersChoiceCount", "WildPitchCount",
        "Log", "AwayBatting", "HomeBatting", "AwayPitching", "HomePitching",
    };

    private static readonly string[] PlayItems =
    {
        "Inning", "IsTop", "BatterName", "Result", "RunsScored", "Pitches", "OutsBefore", "OutsThisPa",
        "BaseFirstBefore", "BaseSecondBefore", "BaseThirdBefore", "BaseFirstAfter", "BaseSecondAfter", "BaseThirdAfter",
        "BatterOrder", "PitcherName", "FieldedBy", "BattedClass", "PitchLog",
    };

    private static readonly string[] PitchItems =
    {
        "Kind", "BallsAfter", "StrikesAfter", "PitchType", "VelocityKmh", "LocationX", "LocationY", "BattedBall",
    };

    private static readonly string[] BattedBallItems = { "ExitVelocityMps", "LaunchAngleDeg", "BearingDeg" };

    private static readonly string[] BattingItems =
    {
        "Order", "Position", "Name", "PlateAppearances", "AtBats", "Hits", "Doubles", "Triples", "HomeRuns", "Rbi",
        "Walks", "StrikeOuts", "SourceId", "HitByPitches", "StolenBases", "CaughtStealing", "Runs",
        "SacrificeFlies", "SacrificeHits",
    };

    private static readonly string[] PitchingItems =
    {
        "Name", "Outs", "BattersFaced", "Hits", "Runs", "StrikeOuts", "Walks", "Pitches", "SourceId", "HitBatters",
        "HomeRunsAllowed",
    };

    [Fact]
    public void GameResult_OnlyResultItemsChangeTheVersion()
        => AssertOnlyListed(Probe, ResultItems, r => r);

    [Fact]
    public void PlayLogEntry_OnlyResultItemsChangeTheVersion()
        => AssertOnlyListed(Probe.Log[PlayIndex], PlayItems, WithPlay);

    [Fact]
    public void PitchRecord_OnlyResultItemsChangeTheVersion()
        => AssertOnlyListed(Pitch, PitchItems, WithPitch);

    [Fact]
    public void BattedBall_OnlyResultItemsChangeTheVersion()
        => AssertOnlyListed(Pitch.BattedBall!, BattedBallItems, b => WithPitch(Pitch with { BattedBall = b }));

    [Fact]
    public void BattingLine_OnlyResultItemsChangeTheVersion()
    {
        AssertOnlyListed(Probe.AwayBatting[0], BattingItems, b => Probe with { AwayBatting = ReplaceAt(Probe.AwayBatting, 0, b) });
        AssertOnlyListed(Probe.HomeBatting[0], BattingItems, b => Probe with { HomeBatting = ReplaceAt(Probe.HomeBatting, 0, b) });
    }

    [Fact]
    public void PitchingLine_OnlyResultItemsChangeTheVersion()
    {
        AssertOnlyListed(Probe.AwayPitching[0], PitchingItems, p => Probe with { AwayPitching = ReplaceAt(Probe.AwayPitching, 0, p) });
        AssertOnlyListed(Probe.HomePitching[0], PitchingItems, p => Probe with { HomePitching = ReplaceAt(Probe.HomePitching, 0, p) });
    }

    /// <summary>中身のある観測値（サイン・弾道・タイムライン）が付いても版は同じ＝記録を増やしても再生データは生き残る。</summary>
    [Fact]
    public void AttachingObservations_DoesNotChangeTheVersion()
    {
        var ctx = MatchReplayVersion.ProbeContext();
        var observed = MatchReplayVersion.PlayProbe(ctx with { CaptureTimelines = true });

        Assert.Contains(observed.Log, e => e.Timeline is not null);
        Assert.DoesNotContain(Probe.Log, e => e.Timeline is not null);
        Assert.Equal(MatchReplayVersion.Of(Probe), MatchReplayVersion.Of(observed));
    }

    /// <summary>
    /// 係数の2%の変更を見逃さない。どれも、打球の値・塁の動きを指紋から外すとこの固定の試合では見逃す
    /// （得点や安打に出ない）係数＝列挙を狭めすぎたら赤くなる。
    /// </summary>
    [Fact]
    public void SmallCoefficientChanges_ChangeTheVersion()
    {
        var ctx = MatchReplayVersion.ProbeContext();
        var b = ctx.Batting;
        var f = ctx.Fielding;
        var changed = new Dictionary<string, GameContext>
        {
            ["ExitVeloPerPower"] = ctx with { Batting = b with { ExitVeloPerPower = b.ExitVeloPerPower * 1.02 } },
            ["LaunchAngleSigma"] = ctx with { Batting = b with { LaunchAngleSigma = b.LaunchAngleSigma * 1.02 } },
            ["BearingPullPerTiming"] = ctx with { Batting = b with { BearingPullPerTiming = b.BearingPullPerTiming * 1.02 } },
            // issue #1988: 固定シード1件の判定境界に乗っていた1件だけが1.02倍では境界を越えなくなった
            // （係数を変えるたびに起こり得る・この探索窓の固有のもろさ）。0.95倍へ変えて境界の反対側から確実に越える。
            // issue #2029: 空振りの式の変更で 0.95倍でも越えなくなった。0.90倍へ（1.05・1.10倍でも越える＝境界から離した）。
            // issue #2091: 投球の高さの項で 0.90〜1.02倍は越えなくなった。1.10倍へ（0.85倍以下・1.05〜1.20倍で越える＝境界から離した）。
            // issue #2142（満初速の折れ線・内野手の加速 6.0＋#2122 の守備位置）: 1.02〜1.10倍は越えなくなった。0.85倍へ（0.70〜0.95倍・1.15倍以上で越える）。
            // issue #2046（積極性＝初球・0〜1ストライクのスイング）: 0.85〜0.95倍は越えなくなった。1.15倍へ（0.80倍以下・1.05〜1.40倍で越える）。
            ["LinerApexRangeRatio"] = ctx with { Fielding = f with { LinerApexRangeRatio = f.LinerApexRangeRatio * 1.15 } },
        };

        var missed = changed
            .Where(c => MatchReplayVersion.Of(MatchReplayVersion.PlayProbe(c.Value)) == MatchReplayVersion.Current)
            .Select(c => c.Key).ToArray();

        Assert.True(missed.Length == 0, "missed: " + string.Join(",", missed));
        Assert.Equal(MatchReplayVersion.Current, MatchReplayVersion.Of(MatchReplayVersion.PlayProbe(ctx)));
    }

    // ===== 道具 =====

    /// <summary>打球のある1球と、それを含む打席。</summary>
    private static readonly int PlayIndex =
        Enumerable.Range(0, Probe.Log.Count).First(i => Probe.Log[i].PitchLog?.Any(p => p.BattedBall is not null) == true);

    private static readonly int PitchIndex =
        Probe.Log[PlayIndex].PitchLog!.ToList().FindIndex(p => p.BattedBall is not null);

    private static PitchRecord Pitch => Probe.Log[PlayIndex].PitchLog![PitchIndex];

    private static GameResult WithPlay(PlayLogEntry e) => Probe with { Log = ReplaceAt(Probe.Log, PlayIndex, e) };

    private static GameResult WithPitch(PitchRecord p)
    {
        var play = Probe.Log[PlayIndex];
        return WithPlay(play with { PitchLog = ReplaceAt(play.PitchLog!, PitchIndex, p) });
    }

    private static IReadOnlyList<T> ReplaceAt<T>(IReadOnlyList<T> list, int index, T value)
    {
        var copy = list.ToList();
        copy[index] = value;
        return copy;
    }

    /// <summary>書ける公開プロパティを1つずつ別の値にし、版が変わったものの集合が列挙と一致することを確かめる。</summary>
    private static void AssertOnlyListed<T>(T original, string[] listed, Func<T, GameResult> embed) where T : notnull
    {
        var baseline = MatchReplayVersion.Of(Probe);
        Assert.Equal(baseline, MatchReplayVersion.Of(embed(original)));

        var effective = new List<string>();
        foreach (var p in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite))
        {
            var boxed = Clone(original);
            var before = p.GetValue(boxed);
            p.SetValue(boxed, Different(p.PropertyType, before));
            Assert.False(Equals(before, p.GetValue(boxed)), $"{typeof(T).Name}.{p.Name} の値を変えられていない");
            if (MatchReplayVersion.Of(embed((T)boxed)) != baseline) effective.Add(p.Name);
        }

        Assert.Equal(listed.OrderBy(x => x, StringComparer.Ordinal), effective.OrderBy(x => x, StringComparer.Ordinal));
    }

    private static object Clone(object o)
        => o.GetType().IsValueType
            ? o   // 箱詰めの時点で別の写し
            : o.GetType().GetMethod("<Clone>$")!.Invoke(o, null)!;

    private static object? Different(Type type, object? current)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        if (t == typeof(string)) return current + "x";
        if (t == typeof(bool)) return !(bool)(current ?? false);
        if (t == typeof(int)) return (int)(current ?? 0) + 1;
        if (t == typeof(double)) return (double)(current ?? 0.0) + 1.0;
        if (t.IsEnum) return Enum.GetValues(t).Cast<object>().First(v => !v.Equals(current));
        if (t == typeof(BattedBall)) return null;   // 打球の中身は BattedBall 側で1項目ずつ見る
        // 一覧は要素数を変え、辞書・レコードは null と空のインスタンスを入れ替える（中身は組まない）。
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            var isEmpty = current is System.Collections.IEnumerable seq && !seq.Cast<object>().Any();
            return Array.CreateInstance(t.GetGenericArguments()[0], isEmpty ? 1 : 0);
        }
        if (current is not null) return null;
        return t.IsInterface ? throw new InvalidOperationException($"{t} の差し替え方が未定義") : RuntimeHelpers.GetUninitializedObject(t);
    }
}
