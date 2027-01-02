using System.Collections.Generic;
using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Balance;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// タイムライン出力契約（CHANGELOG 32-33）。
/// 「エンジンが座標＋時刻付きイベント列を出力し、UIは再生するだけ」の検証:
/// 時刻単調性・ボール連続性・9人の役割付与・結果への非干渉（オン/オフ同結果）・決定論。
/// </summary>
public sealed class TimelineTests
{
    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos,
        Contact = 50 - AbilityScale.Delta, Power = 50 - AbilityScale.Delta, LaunchTendency = 50, Discipline = 50 - AbilityScale.Delta,
        Speed = 50 - AbilityScale.Delta, ArmStrength = 50 - AbilityScale.Delta, Fielding = 50 - AbilityScale.Delta, Catching = 50 - AbilityScale.Delta,
    };

    private static Team BuildTeam(string name)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8,
            Reserves = new[] { Pos(FieldPosition.Pitcher) with { Name = name + "R", Pitching = PitcherAttributes.LeagueAverage } },
        };
    }

    // --- 契約の核: タイムライン捕捉は試合結果に一切影響しない（オン/オフ同シード同結果） ---

    [Fact]
    public void Capture_DoesNotAffectGameOutcome()
    {
        var off = new GameContext();
        var on = new GameContext { CaptureTimelines = true };
        for (ulong s = 0; s < 10; s++)
        {
            var a = GameEngine.Play(BuildTeam("A"), BuildTeam("H"), off, new Xoshiro256Random(s));
            var b = GameEngine.Play(BuildTeam("A"), BuildTeam("H"), on, new Xoshiro256Random(s));
            Assert.Equal(a.AwayRuns, b.AwayRuns);
            Assert.Equal(a.HomeRuns, b.HomeRuns);
            Assert.Equal(a.TotalPitches, b.TotalPitches);
        }
    }

    [Fact]
    public void CaptureOff_ProducesNoTimelines()
    {
        var r = GameEngine.Play(BuildTeam("A"), BuildTeam("H"), new GameContext(), new Xoshiro256Random(3));
        Assert.All(r.Log, e => Assert.Null(e.Timeline));
    }

    // --- 捕捉オン: インプレー打席にタイムラインが付き、構造が正しい ---

    private static GameResult CapturedGame(ulong seed)
        => GameEngine.Play(BuildTeam("A"), BuildTeam("H"),
            new GameContext { CaptureTimelines = true }, new Xoshiro256Random(seed));

    [Fact]
    public void CaptureOn_InPlayEntriesHaveTimelines()
    {
        var r = CapturedGame(7);
        var inPlay = r.Log.Where(e => e.Result is not (PlateAppearanceResult.Strikeout or PlateAppearanceResult.Walk
            or PlateAppearanceResult.HitByPitch)).ToList();
        Assert.NotEmpty(inPlay);
        Assert.All(inPlay, e => Assert.NotNull(e.Timeline));
        // 三振・四球・死球は打球プレーが無いのでタイムラインなし。
        Assert.All(r.Log.Where(e => e.Result is PlateAppearanceResult.Strikeout or PlateAppearanceResult.Walk
                or PlateAppearanceResult.HitByPitch),
            e => Assert.Null(e.Timeline));
    }

    [Fact]
    public void Timeline_TimesAreMonotonic_AndWithinDuration()
    {
        var r = CapturedGame(11);
        foreach (var tl in r.Log.Select(e => e.Timeline).Where(t => t is not null)!)
        {
            Assert.True(tl!.Duration > 0);
            Assert.InRange(tl.ResolvedAt, 0, tl.Duration);
            foreach (var b in tl.Ball)
            {
                Assert.True(b.T1 >= b.T0, $"ボール区間が逆行: {b.Kind} {b.T0}→{b.T1}");
                Assert.True(b.T1 <= tl.Duration + 1e-6);
            }
            foreach (var m in tl.Moves) Assert.True(m.T1 >= m.T0);
            foreach (var leg in tl.Runners) Assert.True(leg.T1 >= leg.T0);
            // 先頭は必ず投球セグメント。
            Assert.Equal(BallSegmentKind.Pitch, tl.Ball[0].Kind);
            // 打者走者レッグが必ず存在。
            Assert.Contains(tl.Runners, leg => leg.Label == "打");
        }
    }

    [Fact]
    public void Timeline_FormationAssignsRoles_IncludingFieldBall()
    {
        var r = CapturedGame(13);
        var withMoves = r.Log.Select(e => e.Timeline).Where(t => t is not null && t!.Moves.Count > 0).ToList();
        Assert.NotEmpty(withMoves);
        foreach (var tl in withMoves)
        {
            // 陣形ルール表から複数野手が動く（打球処理＋カバー/中継/バックアップ）。
            Assert.True(tl!.Moves.Count >= 3, $"陣形の役割が少なすぎる: {tl.Moves.Count}");
        }
        // 実捕球者の移動距離が0.5m未満（定位置直撃のコンバッカー等）だと FieldBall の move 自体を出さない
        // （TimelineBuilder.BuildBattedBall の意図的な仕様、CoverBase/Backupだけの陣形になり得る）。
        // このテストが検証したいのは「陣形の複数野手ムーブ機構自体が機能している」ことなので、
        // 1試合の中で少なくとも1回 FieldBall が付与されていれば十分とする（全打球への要求は過剰）。
        Assert.Contains(withMoves, tl => tl!.Moves.Any(m => m.Task == FielderTask.FieldBall));
    }

    [Fact]
    public void Timeline_IsDeterministic()
    {
        var a = CapturedGame(17);
        var b = CapturedGame(17);
        Assert.Equal(a.Log.Count, b.Log.Count);
        for (var i = 0; i < a.Log.Count; i++)
        {
            var ta = a.Log[i].Timeline;
            var tb = b.Log[i].Timeline;
            Assert.Equal(ta is null, tb is null);
            if (ta is null) continue;
            Assert.Equal(ta.Duration, tb!.Duration, 9);
            // 件数だけでなく中身（位置・時刻・担当・向き）まで同じ。record の値比較で見る。
            // 球の区間の弾み列（Hops）だけはリストなので参照比較にならないよう別に比べる。
            Assert.Equal(ta.Ball.Count, tb.Ball.Count);
            for (var k = 0; k < ta.Ball.Count; k++)
            {
                Assert.Equal(ta.Ball[k] with { Hops = null }, tb.Ball[k] with { Hops = null });
                Assert.Equal(ta.Ball[k].Hops is null, tb.Ball[k].Hops is null);
                if (ta.Ball[k].Hops is { } ha) Assert.Equal(ha, tb.Ball[k].Hops!);
            }
            Assert.Equal(ta.Moves, tb.Moves);
            Assert.Equal(ta.Runners, tb.Runners);
        }
    }

    // --- 陣形ルール表 ---

    [Theory]
    [InlineData(-30.0, 80.0, BallZone.OutfieldLeft)]
    [InlineData(0.0, 95.0, BallZone.OutfieldCenter)]
    [InlineData(30.0, 80.0, BallZone.OutfieldRight)]
    [InlineData(-20.0, 30.0, BallZone.InfieldLeft)]
    [InlineData(20.0, 30.0, BallZone.InfieldRight)]
    [InlineData(0.0, 8.0, BallZone.Bunt)]
    public void FormationTable_ClassifiesZones(double bearing, double range, BallZone expected)
    {
        Assert.Equal(expected, FormationTable.Classify(bearing, range));
    }

    [Fact]
    public void FormationTable_DefaultCoversAllZones()
    {
        foreach (BallZone zone in System.Enum.GetValues(typeof(BallZone)))
        {
            var rule = FormationTable.Default.Lookup(zone, runnersOn: false);
            Assert.NotNull(rule);
            Assert.Equal(9, rule!.Assignments.Count); // 9人全員に役割
        }
    }

    [Fact]
    public void FormationsYaml_LoadsAndMatchesDefaultShape()
    {
        var path = TestData.Find("defensive-formations.yaml");
        var table = FormationsLoader.LoadFromFile(path);
        foreach (BallZone zone in System.Enum.GetValues(typeof(BallZone)))
        {
            var rule = table.Lookup(zone, runnersOn: true);
            Assert.NotNull(rule);
            Assert.Equal(9, rule!.Assignments.Count);
        }
    }

    // --- Issue #257: 一塁カバーは実捕球者から動的に決める。静的表のゾーン別担当（bunt=セカンド固定,
    // infield_right=ピッチャー固定）だけでは、ファースト以外が捕っても押し出されたファーストが役割を失い
    // 棒立ちになる／実捕球者自身が唯一のカバー担当だった場合は誰も一塁に入らない、という回帰があった。 ---

    private static FieldingPlay GroundOutAt(FieldPosition fielderRole, double bearingDeg, double rangeM)
    {
        var bearingRad = bearingDeg * System.Math.PI / 180.0;
        return FieldingPlayFixtures.InfieldGrounder(
            fielderRole,
            fieldedX: rangeM * System.Math.Sin(bearingRad),
            fieldedZ: rangeM * System.Math.Cos(bearingRad),
            fieldedAtSeconds: 1.0, throwArriveSeconds: 2.0);
    }

    /// <summary>一塁ベース座標へ向かう移動の担当（複数居たら回帰）。誰も居なければ null。</summary>
    private static FieldPosition? FirstBaseCoverer(PlayTimeline tl, FieldGeometry field)
    {
        var first = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);
        var coverers = tl.Moves.Where(m => Near(m.To, first)).Select(m => m.Role).ToList();
        Assert.True(coverers.Count <= 1, $"一塁への移動が複数（{string.Join(",", coverers)}）");
        return coverers.Count == 1 ? coverers[0] : (FieldPosition?)null;
    }

    [Theory]
    // Bunt: ファースト以外が捕ったら、押し出されずにファーストが一塁カバーへ入る。
    [InlineData(FieldPosition.Pitcher, 0.0, 8.0, FieldPosition.FirstBase)]
    [InlineData(FieldPosition.Catcher, 0.0, 8.0, FieldPosition.FirstBase)]
    [InlineData(FieldPosition.ThirdBase, 0.0, 8.0, FieldPosition.FirstBase)]
    // Bunt: ファーストが捕ったときだけ、静的表どおりセカンドが一塁カバーへ入る（既存の正常系）。
    [InlineData(FieldPosition.FirstBase, 0.0, 8.0, FieldPosition.SecondBase)]
    // InfieldRight: ファースト以外が捕ったらファーストが一塁カバーへ入る（ピッチャーが捕って
    // 一塁カバーが1人も居なくなる回帰＋セカンドが捕ってピッチャー固定担当が残る回帰の両方）。
    [InlineData(FieldPosition.SecondBase, 20.0, 30.0, FieldPosition.FirstBase)]
    [InlineData(FieldPosition.Pitcher, 20.0, 30.0, FieldPosition.FirstBase)]
    // InfieldRight: ファーストが捕ったときだけ、静的表どおりピッチャーが一塁カバーへ入る（既存の正常系）。
    [InlineData(FieldPosition.FirstBase, 20.0, 30.0, FieldPosition.Pitcher)]
    // InfieldLeft: 元々正常だった系の回帰確認（ショート/サードが捕ってもファーストが一塁カバーへ入る）。
    [InlineData(FieldPosition.Shortstop, -20.0, 30.0, FieldPosition.FirstBase)]
    [InlineData(FieldPosition.ThirdBase, -20.0, 30.0, FieldPosition.FirstBase)]
    public void FirstBaseCover_FollowsActualFielder_NotStaticZoneTable(
        FieldPosition fielderRole, double bearingDeg, double rangeM, FieldPosition expectedCoverer)
    {
        var field = new FieldGeometry();
        var play = GroundOutAt(fielderRole, bearingDeg, rangeM);
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var coverer = FirstBaseCoverer(tl, field);
        Assert.Equal(expectedCoverer, coverer); // 一塁カバーが必ず1人、かつ表の通りの担当
        Assert.NotEqual(fielderRole, coverer); // 実捕球者はカバー担当にならない
    }

    // --- 磨き込み①: ゴロは地を這うロール／実況の具体化（表示専用・判定非干渉） ---

    /// <summary>
    /// 三遊間のゴロアウト。着地点(-6,20)と実捕球点(-9,30)を**わざとズラす**（Issue #261 で実際に
    /// そうなった形）。両者が同値だと「着地点を見ている」バグが緑のまま通ってしまう（Issue #315）。
    /// </summary>
    private static FieldingPlay GrounderOut()
        => FieldingPlayFixtures.InfieldGrounder(
            FieldPosition.Shortstop, landingX: -6.0, landingZ: 20.0);

    [Fact]
    public void Grounder_BallIsRoll_NotFly_AndThrowStartsWhereItWasFielded()
    {
        var field = new FieldGeometry();
        var play = GrounderOut();
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        Assert.Equal(BallSegmentKind.Pitch, tl.Ball[0].Kind);
        // ゴロは放物線(Flight)を出さない。地を這うロールで表現する。
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Flight);
        var roll = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Roll);
        // 本塁から**実捕球点**まで転がる（着地点で止めない, Issue #261/#301）。
        Assert.Equal(0.0, roll.From.X, 6);
        Assert.Equal(0.0, roll.From.Z, 6);
        Assert.Equal(play.FieldedX!.Value, roll.To.X, 6);
        Assert.Equal(play.FieldedZ!.Value, roll.To.Z, 6);
        Assert.NotEqual(play.LandingZ, roll.To.Z, 6); // 着地点と取り違えていない
        // 一塁送球はロール終端（＝捕球点）から連続して始まる。
        var throwSeg = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(roll.To.X, throwSeg.From.X, 6);
        Assert.Equal(roll.To.Z, throwSeg.From.Z, 6);
        Assert.True(throwSeg.T0 >= roll.T1 - 1e-6, "送球がロール終端より前に始まっている");
    }

    // --- Issue #334: 一塁送球の画面上の速度が肩どおりになること（距離に依らない下駄が乗らないこと） ---

    [Theory]
    [InlineData(FieldPosition.Shortstop, -9.0, 30.0)]  // 三遊間の通常距離
    [InlineData(FieldPosition.Pitcher, 0.0, 18.0)]     // 投手からのごく短い送球
    [InlineData(FieldPosition.FirstBase, 15.0, 20.0)]  // 一塁手からの最短送球
    public void Throw_DisplaySpeed_MatchesFielderArm_RegardlessOfDistance(
        FieldPosition role, double fieldedX, double fieldedZ)
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.InfieldGrounder(role, fieldedX: fieldedX, fieldedZ: fieldedZ);
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var throwSeg = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        var dist = System.Math.Sqrt(
            System.Math.Pow(throwSeg.To.X - throwSeg.From.X, 2) + System.Math.Pow(throwSeg.To.Z - throwSeg.From.Z, 2));
        var displaySpeed = dist / (throwSeg.T1 - throwSeg.T0);
        // 画面上の速度＝処理野手の肩（従来は捕球オーバーヘッド＋握り替えの1.58秒が下駄として乗り、
        // 距離が短いほど極端に遅く見えていた＝Issue #334）。
        Assert.Equal(play.FielderThrowSpeedMps!.Value, displaySpeed, 3);

        // 到達時刻(T1)は判定を決めたエンジンの値のまま（表示専用の修正で判定・帯には触れない）。
        // ただし一塁手の送球は、受け手の投手が一塁へ着くまで持って待つ（issue #672）＝判定より遅れうる。
        // その場合も判定の値より早くはならず、投げ始め(T0)が同じだけ後ろへずれるので上の速度は変わらない。
        // 投手は、余裕があるときだけ踏み出してから投げる（最大0.35秒遅い・打者より0.75秒は先に着く。設計書18 §4.5-54）。
        if (role == FieldPosition.Pitcher)
        {
            var judged = TimelineBuilder.ContactAt + play.ThrowArriveSeconds!.Value;
            Assert.InRange(throwSeg.T1, judged - 1e-6, Math.Max(judged, Math.Min(judged + 0.35, tl.Runners.First(r => r.Label == "打").T1 - 0.75)) + 1e-6);
        }
        else if (role == FieldPosition.FirstBase)
            Assert.True(throwSeg.T1 >= TimelineBuilder.ContactAt + play.ThrowArriveSeconds!.Value - 1e-6, "受け手を待つ間で送球が判定より早く着いた");
        else
            Assert.Equal(TimelineBuilder.ContactAt + play.ThrowArriveSeconds!.Value, throwSeg.T1, 6);
        // 投げ始め(T0)は捕球より前には遡らない。
        Assert.True(throwSeg.T0 >= TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value - 1e-6, "捕球より前に投げ始めている");
    }

    [Fact]
    public void FlyBall_StillUsesParabolaFlight()
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.CaughtFly(FieldPosition.CenterField);
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        Assert.Contains(tl.Ball, b => b.Kind == BallSegmentKind.Flight);
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Roll);
    }

    // --- Issue #300: 本塁打（捕球者なし=FielderRole null）で外野手がフェンス外まで打球を追わない ---

    /// <summary>本塁打の FieldingPlay（FielderRole=null・IsFly=false のまま）。
    /// 着地点はセンター方向フェンス(118m)の外。</summary>
    private static FieldingPlay HomeRunPlay() => FieldingPlayFixtures.HomeRun();

    [Fact]
    public void HomeRun_BallDrawnAsFlight_NotRoll()
    {
        var field = new FieldGeometry();
        var play = HomeRunPlay();
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        // IsFly は本塁打では false のまま（FieldingResolver 側は変えない）だが、表示は放物線を選ぶ。
        Assert.False(play.IsFly);
        Assert.Contains(tl.Ball, b => b.Kind == BallSegmentKind.Flight);
        Assert.DoesNotContain(tl.Ball, b => b.Kind is BallSegmentKind.Roll or BallSegmentKind.Bounce);
    }

    [Fact]
    public void HomeRun_FieldBallMove_StaysInsideFence_DoesNotChaseBeyondWall()
    {
        var field = new FieldGeometry();
        var play = HomeRunPlay();
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var fenceDist = field.FenceDistance(play.BearingDeg * System.Math.PI / 180.0);
        var fieldBallMoves = tl.Moves.Where(m => m.Task == FielderTask.FieldBall).ToList();
        Assert.NotEmpty(fieldBallMoves); // センターが FieldBall 役として動く（陣形表 OutfieldCenter）
        foreach (var m in fieldBallMoves)
        {
            var range = System.Math.Sqrt(m.To.X * m.To.X + m.To.Z * m.To.Z);
            Assert.True(range <= fenceDist + 1e-6, $"外野手がフェンス({fenceDist}m)の外({range}m)まで打球を追っている");
        }
        // ボールそのものは着地点（柵の外）まで飛ぶ＝本塁打らしい絵は保つ。野手だけが止まる。
        var flight = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Flight);
        Assert.Equal(play.LandingX, flight.To.X, 6);
        Assert.Equal(play.LandingZ, flight.To.Z, 6);
    }

    [Fact]
    public void NullFielderRole_AnyResult_FieldBallMove_StaysInsideFence()
    {
        // #300 の抜け道は Result==HomeRun 限定ではなく「FielderRole が null」全般（ファウル等）で
        // 起きる。将来 FielderRole=null のまま着地点が柵外になる結果が増えても抜けないことを、
        // Result を HomeRun 以外にした構成でも確認する（クランプの条件が Result ではなく
        // FielderRole==null に懸かっていることの回帰）。
        var field = new FieldGeometry();
        var play = HomeRunPlay() with { Result = BattedBallResult.Out };
        Assert.Null(play.FielderRole);
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var fenceDist = field.FenceDistance(play.BearingDeg * System.Math.PI / 180.0);
        var fieldBallMoves = tl.Moves.Where(m => m.Task == FielderTask.FieldBall).ToList();
        Assert.NotEmpty(fieldBallMoves);
        foreach (var m in fieldBallMoves)
        {
            var range = System.Math.Sqrt(m.To.X * m.To.X + m.To.Z * m.To.Z);
            Assert.True(range <= fenceDist + 1e-6, $"外野手がフェンス({fenceDist}m)の外({range}m)まで打球を追っている");
        }
    }

    // --- Issue #771: フェンス際の打球で外野手の体がフェンスにめり込まない（球場ごとの寸法で） ---

    /// <summary>市営級（狭い）・標準・県営級（広い）の3球場（data/stadiums.yaml の寸法）。</summary>
    public static TheoryData<double, double> FenceStadiums => new()
    {
        { 91.0, 115.0 },   // municipal_small_01
        { 95.0, 118.0 },   // standard_01
        { 100.0, 122.0 },  // pref_large_01
    };

    private static void AssertOutfieldersInsideFence(PlayTimeline tl, FieldGeometry field, double marginM)
    {
        foreach (var m in tl.Moves.Where(m => IsOutfieldRole(m.Role)))
        {
            var range = System.Math.Sqrt(m.To.X * m.To.X + m.To.Z * m.To.Z);
            var fence = field.FenceDistance(System.Math.Atan2(m.To.X, m.To.Z));
            Assert.True(range <= fence - marginM + 1e-6,
                $"{m.Role} の移動先({range:F2}m)がフェンス({fence:F2}m)から{marginM}m内側に収まっていない");
        }
    }

    private static bool IsOutfieldRole(FieldPosition p) =>
        p is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField;

    [Theory]
    [MemberData(nameof(FenceStadiums))]
    public void BallRolledToFence_FielderBodyStopsInsideFence(double wingM, double centerM)
    {
        var field = new FieldGeometry { LeftFenceM = wingM, RightFenceM = wingM, CenterFenceM = centerM };
        // 中堅・左中間・右翼線寄りの3方向で、回収点がフェンスちょうど（ExtraBaseResolver の rollDist = toFence）
        foreach (var (bearingDeg, role) in new[]
                 {
                     (0.0, FieldPosition.CenterField), (-25.0, FieldPosition.LeftField), (38.0, FieldPosition.RightField),
                 })
        {
            var rad = bearingDeg * System.Math.PI / 180.0;
            var fence = field.FenceDistance(rad);
            var landR = fence - 20.0;
            var play = FieldingPlayFixtures.OutfieldHit(role,
                landingX: landR * System.Math.Sin(rad), landingZ: landR * System.Math.Cos(rad),
                fieldedAtSeconds: 7.0,
                fieldedX: fence * System.Math.Sin(rad), fieldedZ: fence * System.Math.Cos(rad),
                result: BattedBallResult.Double);
            var tl = TimelineBuilder.BuildBattedBall(
                play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

            var move = Assert.Single(tl.Moves, m => m.Role == role && m.Task == FielderTask.FieldBall);
            var range = System.Math.Sqrt(move.To.X * move.To.X + move.To.Z * move.To.Z);
            Assert.True(range > fence - 5.0, $"{role} がフェンス際の球へ向かっていない({range:F2}m / フェンス{fence:F2}m)");
            AssertOutfieldersInsideFence(tl, field, TimelineBuilder.FenceBodyMarginM);
        }
    }

    [Theory]
    [MemberData(nameof(FenceStadiums))]
    public void HomeRun_FielderBodyStopsInsideFence_PerStadium(double wingM, double centerM)
    {
        var field = new FieldGeometry { LeftFenceM = wingM, RightFenceM = wingM, CenterFenceM = centerM };
        var play = FieldingPlayFixtures.HomeRun(landingZ: centerM + 12.0, fenceCrossRangeM: centerM);
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));
        Assert.Contains(tl.Moves, m => m.Role == FieldPosition.CenterField && m.Task == FielderTask.FieldBall);
        AssertOutfieldersInsideFence(tl, field, TimelineBuilder.FenceBodyMarginM);
    }

    [Fact]
    public void HomeRun_FieldBallMove_DoesNotExceedLandingPoint()
    {
        // クランプが逆方向に壊れて（例: 距離0に潰れる等）野手が動かなくなる回帰も検出する。
        // フェンス手前までは実際に近づく（着地点そのものよりは手前、かつ野手の元位置よりは大きく前進）。
        var field = new FieldGeometry();
        var play = HomeRunPlay();
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var centerMove = Assert.Single(tl.Moves, m => m.Role == FieldPosition.CenterField && m.Task == FielderTask.FieldBall);
        var range = System.Math.Sqrt(centerMove.To.X * centerMove.To.X + centerMove.To.Z * centerMove.To.Z);
        Assert.True(range < play.RangeM, "野手の移動先が着地点まで届いている（クランプが効いていない）");
        Assert.True(range > 70.0, "野手がフェンスへ向かって前進していない（クランプが過剰に効いている）");
    }

    // infieldGrounder は「内野ゴロ経路で解決したか」。内野ゴロは結果がアウトでも失策でも一塁送球の
    // 勝負をするので ThrowArriveSeconds を必ず持つ（＝リゾルバが作れない組み合わせを書かない, Issue #315）。
    [Theory]
    [InlineData(BattedBallResult.Out, true, FieldPosition.Shortstop, "ショートゴロ")]
    [InlineData(BattedBallResult.Single, true, FieldPosition.Shortstop, "内野安打")]
    [InlineData(BattedBallResult.Error, true, FieldPosition.Shortstop, "ショートのエラー")]
    [InlineData(BattedBallResult.Out, false, FieldPosition.CenterField, "センターフライ")]
    [InlineData(BattedBallResult.Single, false, FieldPosition.LeftField, "レフト前ヒット")]
    [InlineData(BattedBallResult.Double, false, FieldPosition.RightField, "ライトへの二塁打")]
    [InlineData(BattedBallResult.HomeRun, false, null, "ホームラン")]
    public void DescribeResult_IsSpecific(
        BattedBallResult result, bool infieldGrounder, FieldPosition? role, string expected)
    {
        // 外野手の担当方向へ実際に飛ばす（役割と方位が食い違ったフィクスチャを書かない）。
        var landingX = role switch
        {
            FieldPosition.LeftField => -30.0,
            FieldPosition.RightField => 30.0,
            _ => 0.0,
        };
        var play =
            role is null ? FieldingPlayFixtures.HomeRun()
            : infieldGrounder ? FieldingPlayFixtures.InfieldGrounder(role.Value) with { Result = result }
            : result == BattedBallResult.Out
                ? FieldingPlayFixtures.CaughtFly(role.Value)
                : FieldingPlayFixtures.OutfieldHit(
                    role.Value, landingX, landingZ: 60.0, fieldedAtSeconds: 2.5) with { Result = result };

        Assert.Equal(expected, TimelineBuilder.DescribeResult(play));
    }

    // --- F1 Slice 2: 併殺(6-4-3)の送球連鎖（野手→二塁→一塁）。表示専用・結果不変・乱数不使用。 ---

    [Fact]
    public void DoublePlayThrows_ReplacesSingleThrowWithTwo_FielderToSecondToFirst()
    {
        var field = new FieldGeometry();
        var play = GrounderOut();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        // 差し替え前は「野手→一塁」1本だけ。
        Assert.Single(baseTl.Ball, b => b.Kind == BallSegmentKind.Throw);
        // 内野ゴロは主到達レッグの後ろにオーバーラン(issue #443)レッグが続くため先頭(=真の到達)を見る。
        // GameEngine の本番コードも同じ形（先頭一致で打ち切り）でこの時刻を拾う。
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, batterArrive);

        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        Assert.Equal(2, throws.Count);
        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);
        var first = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);
        // 1本目: 実捕球点→二塁（着地点ではない, Issue #315）。
        Assert.Equal(play.FieldedX!.Value, throws[0].From.X, 6);
        Assert.Equal(play.FieldedZ!.Value, throws[0].From.Z, 6);
        Assert.Equal(second.X, throws[0].To.X, 6);
        Assert.Equal(second.Z, throws[0].To.Z, 6);
        // 2本目: 二塁→一塁。
        Assert.Equal(second.X, throws[1].From.X, 6);
        Assert.Equal(second.Z, throws[1].From.Z, 6);
        Assert.Equal(first.X, throws[1].To.X, 6);
        Assert.Equal(first.Z, throws[1].To.Z, 6);
    }

    [Fact]
    public void DoublePlayThrows_PivotTransfer_UsesPivotFielderNotProcessor()
    {
        // issue #2616: 二塁→一塁の転送の握り替えは二塁に入った野手の値。処理野手（遊撃手）の値は転送に効かない。
        var field = new FieldGeometry();
        var play = GrounderOut();   // 遊撃手が処理＝二塁カバーは二塁手
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;
        double ReleaseOfSecondThrow(int secondBaseTransfer)
        {
            var tl = TimelineBuilder.AppendDoublePlayThrows(
                baseTl, play, field, batterArrive, batterOut: false, wildPivot: true,   // 物理の秒のまま（打者の到達への寄せを通さない）
                pivotTransferByRole: new Dictionary<FieldPosition, int> { [FieldPosition.SecondBase] = secondBaseTransfer, [FieldPosition.Shortstop] = secondBaseTransfer });   // どちらが二塁に入っても同じ値
            return tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ElementAt(1).T0;
        }
        Assert.True(ReleaseOfSecondThrow(80) < ReleaseOfSecondThrow(20) - 0.05, "ピボットの握り替えが速いほど転送が早く出る");
    }

    [Fact]
    public void DoublePlayThrows_CarryThrowerAndReceiverRoles()
    {
        // Issue E1: 3D守備ビューは「誰が投げるモーションをするか」を決める必要がある。座標だけの
        // 最近傍マッチは、二塁の周りに遊撃手・二塁手・走者が同時に居る併殺で取り違える。
        var field = new FieldGeometry();
        var play = GrounderOut();   // 遊撃手が処理＝6-4-3
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        // 内野ゴロは主到達レッグの後ろにオーバーラン(issue #443)レッグが続くため先頭(=真の到達)を見る。
        // GameEngine の本番コードも同じ形（先頭一致で打ち切り）でこの時刻を拾う。
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, batterArrive);

        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        Assert.Equal(2, throws.Count);
        // 1本目: 遊撃手 → 二塁カバー（陣形が実際に二塁へ動かした野手と同一人物）。
        Assert.Equal(FieldPosition.Shortstop, throws[0].FromRole);
        Assert.Equal("second", throws[0].ToBase);
        var pivot = throws[0].ToRole;
        Assert.NotNull(pivot);
        Assert.Contains(tl.Moves, m => m.Role == pivot && m.Task == FielderTask.CoverBase);
        // 2本目: その中継役 → 一塁。**投げ手が1本目の受け手と同一**であることが要（併殺の肝）。
        Assert.Equal(pivot, throws[1].FromRole);
        Assert.Equal(FieldPosition.FirstBase, throws[1].ToRole);
        Assert.Equal("first", throws[1].ToBase);
    }

    [Fact]
    public void InfieldGrounderThrow_CarriesFielderAndFirstBaseCoverer()
    {
        // 一塁送球（併殺でない通常のゴロ）。受け手は「一塁カバーに実際に入る野手」＝
        // 遊撃ゴロなら一塁手そのもの。ファーストが捕った場合は投手が入る（Issue #257 の動的割当）。
        var field = new FieldGeometry();
        var play = GrounderOut();
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var throw1 = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(FieldPosition.Shortstop, throw1.FromRole);
        Assert.Equal(FieldPosition.FirstBase, throw1.ToRole);
        Assert.Equal("first", throw1.ToBase);

        var byFirst = FieldingPlayFixtures.InfieldGrounder(
            FieldPosition.FirstBase, landingX: 12.0, landingZ: 20.0);
        var tl2 = TimelineBuilder.BuildBattedBall(
            byFirst, field.StandardAlignment(), field, null, runnersOn: false,
            TimelineBuilder.DescribeResult(byFirst));
        var throw2 = tl2.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(FieldPosition.FirstBase, throw2.FromRole);
        Assert.Equal(FieldPosition.Pitcher, throw2.ToRole);
    }

    [Fact]
    public void Roles_ArePresentOnlyOnThrows()
    {
        // 表示専用の付加情報なので、送球以外（投球・滞空・転がり）には付けない＝
        // Unity 側が「役が入っている＝送球」と読めるようにしておく。
        var field = new FieldGeometry();
        var play = GrounderOut();
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        foreach (var seg in tl.Ball.Where(b => b.Kind != BallSegmentKind.Throw))
        {
            Assert.Null(seg.FromRole);
            Assert.Null(seg.ToRole);
            Assert.Null(seg.ToBase);
        }
    }

    // --- issue double-play-throw-pace-and-second-out-call: 秒を判定モデルと同じ式で組む（案B+C+E）。 ---

    [Fact]
    public void DoublePlayThrows_SecondLegSpeedMatchesRelayThrowSpeed()
    {
        // ②: 二塁→一塁は判定モデル（BaserunningModel.ResolveDoublePlay）と同じ
        // BaserunningCoefficients.RelayThrowSpeedMps（既定32.0）で飛ぶ。以前は「打者到達へアンカーし
        // 余りを飛行時間に吸わせる」書き方で 10〜13 m/s まで間延びしていた（実測60試合51件・issue参照）。
        var field = new FieldGeometry();
        var play = GrounderOut();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, batterArrive);

        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        var dist = System.Math.Sqrt(
            System.Math.Pow(throws[1].To.X - throws[1].From.X, 2) + System.Math.Pow(throws[1].To.Z - throws[1].From.Z, 2));
        var speed = dist / (throws[1].T1 - throws[1].T0);
        Assert.InRange(speed, 20.0, 34.0);
    }

    [Fact]
    public void DoublePlayThrows_CoverBaseArrivesBeforeThrow()
    {
        // ①③: 二塁カバーの急ぎ度（issue fielder-leg-speed-by-distance）を、実際に描いた二塁送球の
        // 到達へ引き直す。以前は陣形ループの時点でこの送球がまだ無く、期限が決着（＝ずっと後）へ
        // フォールバックして悠々と歩いていた＝球のほうが先にベースへ着いていた（誰も居ないベースに
        // 球が飛ぶ絵。実測60試合51件・issue参照）。
        var field = new FieldGeometry();
        var play = GrounderOut();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, batterArrive);

        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);
        var secondArrive = tl.Ball.First(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "second").T1;
        var pivotMove = tl.Moves.Single(m => m.Task == FielderTask.CoverBase
            && System.Math.Sqrt(System.Math.Pow(m.To.X - second.X, 2) + System.Math.Pow(m.To.Z - second.Z, 2)) < 1.0);
        Assert.True(pivotMove.T1 <= secondArrive, "二塁カバーが送球の到達より後に着いている（誰も居ないベースに球が飛ぶ絵）");
    }

    [Fact]
    public void DoublePlayThrows_FieldersChoice_UnassistedPutoutFixture_StillCorrectsBatterLeg()
    {
        // 実試合の実測で見つかった残存ケース: 一塁手のアンアシスト（3U, Carry のみ・Throw が無い）で
        // AppendDoublePlayThrows は「既存の送球（Throw）が無い」ため早期returnする（内野ゴロの併殺絵は
        // 組めない）が、それでも「打」の誤アウトだけは訂正されなければならない（さもないと3U併殺のFCが
        // 200試合中 6/111 件で誤ってアウト表示のまま残っていた＝2026-08-27 実測で発見）。
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.InfieldGrounder(FieldPosition.FirstBase, unassistedPutout: true);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        Assert.DoesNotContain(baseTl.Ball, b => b.Kind == BallSegmentKind.Throw);
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, batterArrive, batterOut: false);

        Assert.False(tl.Runners.First(r => r.Label == "打").OutAtEnd);
        Assert.DoesNotContain(tl.Judgements, j => j.Label == "打" && j.Kind == JudgementKind.Out);
        Assert.Equal(batterArrive, tl.ResolvedAt, 9);
    }

    [Fact]
    public void DoublePlayThrows_FieldersChoice_CloseCall_ShowsBatterSafe_NotOut()
    {
        // 野選（FC, batterOut=false）: 二塁は封殺できても一塁への転送が僅かに間に合わない
        // BaserunningModel.ResolveDoublePlay 分岐B。BuildBattedBall は二塁封殺・野選の区別を知らずに
        // 「打」レッグ・判定を一塁アウトとして作ってしまっているので、AppendDoublePlayThrows が
        // batterOut=false のとき実際の結末（打者セーフ）へ差し替えることを確かめる（監督報告の追加バグ）。
        var field = new FieldGeometry();
        var play = GrounderOut();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;
        // 基礎解決（BuildBattedBall）の時点では常にアウト扱い。
        Assert.True(baseTl.Runners.First(r => r.Label == "打").OutAtEnd);
        Assert.Contains(baseTl.Judgements, j => j.Label == "打" && j.Kind == JudgementKind.Out);

        var tl = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, batterArrive, batterOut: false);

        var batterLeg = tl.Runners.First(r => r.Label == "打");
        Assert.False(batterLeg.OutAtEnd, "野選なのに打者がアウト扱いのまま（塁上でタッチアウトの演技が出てしまう）");
        Assert.DoesNotContain(tl.Judgements, j => j.Label == "打" && j.Kind == JudgementKind.Out);
        var safeJudge = Assert.Single(tl.Judgements, j => j.Label == "打" && j.Kind == JudgementKind.Safe);
        Assert.Equal(batterArrive, safeJudge.T, 9);
        // 結果確定時刻（結果テキストの表示起点）も、送球到達でなく打者自身の到達に合わせる。
        Assert.Equal(batterArrive, tl.ResolvedAt, 9);
    }

    [Fact]
    public void DoublePlayThrows_FieldersChoice_NotCloseCall_SuppressesSafeOverlay()
    {
        // 野選でも際どくない（守備の見立てを大きく外れた幸運な生存）ケースでは、通常の内野安打と
        // 同じ出し分け規約（batterCloseCall）に従い「セーフ」の演出を出さない＝アウト判定だけを消す。
        var field = new FieldGeometry();
        var play = GrounderOut();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;
        var farAnchor = batterArrive + 1.0; // 際どさしきい値(既定0.15s)を大きく超える

        var tl = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, farAnchor, batterOut: false);

        Assert.False(tl.Runners.First(r => r.Label == "打").OutAtEnd);
        Assert.DoesNotContain(tl.Judgements, j => j.Label == "打");
        Assert.Equal(farAnchor, tl.ResolvedAt, 9);
    }

    [Fact]
    public void DoublePlayThrows_ForcedRunnerAtSecond_RunsAllTheWayToTheBag()
    {
        // ④: 二塁封殺（Force=true）の一塁走者は、判定確定後もレッグを弄らず塁まで走り切る
        // （2026-08-27 監督判断。フォースはタッチが要らないので一塁フォースの打者走者と同じ扱い）。
        // 判定時刻（アウトの確定）は実際の送球到達へ合わせるが、走者のレッグ自体は途中で止めない。
        var field = new FieldGeometry();
        var play = GrounderOut();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;
        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);

        // 二塁封殺の RunnerMove（BaserunningModel.ResolveDoublePlay が実際に積む形と同じ: Out+Force）を
        // AppendRunnerLegs で走者レッグへ落としてから、本題の AppendDoublePlayThrows へ渡す
        // （GameEngine 本番の呼び出し順と同じ: 走者レッグ→併殺送球の順）。
        var move = new RunnerMove(new Player { Speed = 50 }, 1, 2, Out: true) { Force = true };
        var withRunner = TimelineBuilder.AppendRunnerLegs(
            baseTl, new[] { move }, field, new BaserunningCoefficients(), new FieldingCoefficients());
        var runnerLegBefore = withRunner.Runners.Single(r => r.OutAtEnd && r.Label != "打" && r.Force);

        var tl = TimelineBuilder.AppendDoublePlayThrows(withRunner, play, field, batterArrive);

        var secondArrive = tl.Ball.First(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "second").T1;
        var runnerLegAfter = tl.Runners.Single(r => r.OutAtEnd && r.Label != "打" && r.Force);
        // レッグの終端は塁そのもの・元のレッグと同じ到達時刻（＝途中で止められていない）。
        Assert.Equal(second.X, runnerLegAfter.To.X, 6);
        Assert.Equal(second.Z, runnerLegAfter.To.Z, 6);
        Assert.Equal(runnerLegBefore.T1, runnerLegAfter.T1, 9);
        // それでもアウトの判定（判定オーバーレイの確定時刻）は、走者到達でなく実際の送球到達を指す。
        var runnerOutJudgement = tl.Judgements.Single(j => j.Label == runnerLegAfter.Label && j.Kind == JudgementKind.Out);
        Assert.Equal(secondArrive, runnerOutJudgement.T, 9);
        Assert.True(secondArrive < runnerLegAfter.T1, "この前提（球が走者より先に着く＝DP成立）が崩れている");
    }

    [Fact]
    public void DoublePlayThrows_BatterOutJudgementAndResolvedAt_MatchSecondThrowArrival()
    {
        // ③⑤: 打者のアウト判定・結果確定時刻（ResolvedAt＝結果テキストの表示起点）を、このプレーでは
        // 描かれない「処理点→一塁の直接送球」の到達ではなく、実際に描いた2本目の到達へ合わせる。
        // 以前は判定・テロップが球より p50 0.87s 早く出て、球が着く瞬間には何も表示が無かった
        // （実測60試合51件・issue参照）。
        var field = new FieldGeometry();
        var play = GrounderOut();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, batterArrive);

        var firstArrive = tl.Ball.First(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first").T1;
        var batterOutJudgement = tl.Judgements.Single(j => j.Label == "打" && j.Kind == JudgementKind.Out);
        Assert.Equal(firstArrive, batterOutJudgement.T, 9);
        Assert.Equal(firstArrive, tl.ResolvedAt, 9);
    }

    [Fact]
    public void DoublePlayThrows_PivotSprintSpeedOverride_AffectsCoverBasePace()
    {
        // 二塁カバー野手の実際のスプリント速度を渡すと、脚力の上限としてその値が使われる
        // （渡さないときは既定の走力で代用）。GrounderOut() 固定シナリオでは必要速度が既定の
        // 走力(7.25m/s)を下回る（＝走力でなく期限が効くケース）ため、既定を下回る遅い脚力を渡して
        // 脚力側が効くことを確かめる。
        var field = new FieldGeometry();
        var play = GrounderOut();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;
        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);

        var tlDefault = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, batterArrive);
        var pivotRole = tlDefault.Ball.First(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "second").ToRole!.Value;

        var tlSlow = TimelineBuilder.AppendDoublePlayThrows(
            baseTl, play, field, batterArrive, coefficients: null,
            pivotSprintSpeedByRole: new Dictionary<FieldPosition, double> { [pivotRole] = 3.0 });

        double MoveEnd(PlayTimeline t) => t.Moves.Single(m => m.Task == FielderTask.CoverBase
            && System.Math.Sqrt(System.Math.Pow(m.To.X - second.X, 2) + System.Math.Pow(m.To.Z - second.Z, 2)) < 1.0).T1;

        Assert.True(MoveEnd(tlSlow) > MoveEnd(tlDefault), "遅いスプリント速度を渡しても急ぎ度に反映されていない");
    }

    [Fact]
    public void DoublePlayThrows_PivotThrowSpeedOverride_ChangesSecondLegSpeed()
    {
        // issue⑦: 二塁→一塁（2本目）の中継球速は、渡さなければ従来どおり RelayThrowSpeedMps 定数
        // （既定32.0）。二塁カバー役の実際の肩を pivotThrowSpeedByRole で渡すと、その値に応じて
        // 2本目の実効速度（描いた距離÷所要時間）が動く。所要時間には SecondForceTagSeconds（タッチ分）
        // が加算されるため実効速度は入力の肩そのものとは一致しない＝ここでは強弱の順序性だけを見る。
        var field = new FieldGeometry();
        var play = GrounderOut();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tlDefault = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, batterArrive);
        var pivotRole = tlDefault.Ball.First(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "second").ToRole!.Value;

        double SecondLegSpeed(PlayTimeline t)
        {
            var thr = t.Ball.Last(b => b.Kind == BallSegmentKind.Throw);
            var dist = System.Math.Sqrt(
                System.Math.Pow(thr.To.X - thr.From.X, 2) + System.Math.Pow(thr.To.Z - thr.From.Z, 2));
            return dist / (thr.T1 - thr.T0);
        }

        var tlWeakArm = TimelineBuilder.AppendDoublePlayThrows(
            baseTl, play, field, batterArrive, coefficients: null,
            pivotSprintSpeedByRole: null, batterOut: true,
            pivotThrowSpeedByRole: new Dictionary<FieldPosition, double> { [pivotRole] = 15.0 });
        var tlStrongArm = TimelineBuilder.AppendDoublePlayThrows(
            baseTl, play, field, batterArrive, coefficients: null,
            pivotSprintSpeedByRole: null, batterOut: true,
            pivotThrowSpeedByRole: new Dictionary<FieldPosition, double> { [pivotRole] = 45.0 });

        Assert.True(SecondLegSpeed(tlStrongArm) > SecondLegSpeed(tlDefault),
            $"定数(32.0)より強い上書きは既定より速いはず: strong={SecondLegSpeed(tlStrongArm):F2} > default={SecondLegSpeed(tlDefault):F2}");
        Assert.True(SecondLegSpeed(tlDefault) > SecondLegSpeed(tlWeakArm),
            $"既定は定数(32.0)より弱い上書きより速いはず: default={SecondLegSpeed(tlDefault):F2} > weak={SecondLegSpeed(tlWeakArm):F2}");
    }

    [Fact]
    public void DoublePlayThrows_TimesAreContinuousAndMonotonic()
    {
        var field = new FieldGeometry();
        var play = GrounderOut();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        // 内野ゴロは主到達レッグの後ろにオーバーラン(issue #443)レッグが続くため先頭(=真の到達)を見る。
        // GameEngine の本番コードも同じ形（先頭一致で打ち切り）でこの時刻を拾う。
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, batterArrive);

        var roll = tl.Ball.Single(b => b.Kind == BallSegmentKind.Roll);
        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        // ロール終端(=捕球点)が1本目の始点。時刻もロール終端以降。
        Assert.Equal(roll.To.X, throws[0].From.X, 6);
        Assert.Equal(roll.To.Z, throws[0].From.Z, 6);
        Assert.True(throws[0].T0 >= roll.T1 - 1e-6, "1本目がロール終端より前に始まっている");
        // 1本目終端≈2本目始点（ピボット握り替え分だけ後・連続）。判定モデルと同じ
        // DoublePlayPivotTransferSeconds（既定0.90s）×守備係数で組む（issue
        // double-play-throw-pace-and-second-out-call 案B）ので、上限は係数の可動域（守備1でも約1.1s）を見る。
        Assert.True(throws[1].T0 >= throws[0].T1 - 1e-6, "2本目が1本目到達より前に始まっている");
        Assert.True(throws[1].T0 - throws[0].T1 <= 1.2, "握り替えが長すぎる（連続でない）");
        // 二塁到達 < 一塁到達。
        Assert.True(throws[0].T1 < throws[1].T1, "二塁より先に一塁へ到達している");
        // 全ボール区間が単調かつ Duration 内。
        foreach (var b in tl.Ball)
        {
            Assert.True(b.T1 >= b.T0, $"区間が逆行: {b.Kind}");
            Assert.True(b.T1 <= tl.Duration + 1e-6, $"区間が Duration を超過: {b.Kind}");
        }
    }

    [Fact]
    public void DoublePlayThrows_FlyBall_LeavesTimelineUnchanged()
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.CaughtFly(FieldPosition.CenterField);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        var tl = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, batterArriveAnchor: 5.0);

        // フライは併殺の送球連鎖対象外＝差し替えせず同一タイムラインを返す。
        Assert.Same(baseTl, tl);
    }

    [Fact]
    public void DoublePlayThrows_FirstLeg_HoldsBeforeRelease_AndMatchesArm()
    {
        // Issue #334: 1本目（野手→二塁）が捕球と同時（握り替え0秒）にリリースされていた回帰の防止。
        var field = new FieldGeometry();
        var play = GrounderOut();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        // 内野ゴロは主到達レッグの後ろにオーバーラン(issue #443)レッグが続くため先頭(=真の到達)を見る。
        // GameEngine の本番コードも同じ形（先頭一致で打ち切り）でこの時刻を拾う。
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, field, batterArrive);

        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        var fieldedAt = TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value;
        Assert.True(throws[0].T0 > fieldedAt + 1e-6, "処理と同時に投げてしまっている（握り替えが無い）");

        var dist = System.Math.Sqrt(
            System.Math.Pow(throws[0].To.X - throws[0].From.X, 2) + System.Math.Pow(throws[0].To.Z - throws[0].From.Z, 2));
        var speed = dist / (throws[0].T1 - throws[0].T0);
        Assert.Equal(play.FielderThrowSpeedMps!.Value, speed, 3); // 握り替えを挟んでも速度は肩どおり
    }

    // --- Q31: 併殺の代替ルート（三塁/本塁の自己フォース）の絵。表示専用・結果不変・乱数不使用。 ---

    // issue #1549: 二塁の自己フォース（6-6-3/4-4-3）。遊撃手/二塁手が自打球を二塁ベースそのものの近くで
    // 処理した想定＝捕球点は二塁ベース近傍（third/home の自己フォース fixture と同じ流儀）。
    private static FieldingPlay SecondBaseSelfForceGrounder(FieldPosition fielderRole)
        => FieldingPlayFixtures.InfieldGrounder(fielderRole, fieldedX: -1.5, fieldedZ: 37.0);

    [Fact]
    public void SelfForceDoublePlayThrows_SecondBase_Shortstop_ReplacesSingleThrowWithCarryAndThrow()
    {
        var field = new FieldGeometry();
        var play = SecondBaseSelfForceGrounder(FieldPosition.Shortstop);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        Assert.Single(baseTl.Ball, b => b.Kind == BallSegmentKind.Throw);
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, batterArrive, targetBase: 2);

        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);
        var first = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);
        var carry = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry);
        Assert.Equal(play.FieldedX!.Value, carry.From.X, 6);
        Assert.Equal(play.FieldedZ!.Value, carry.From.Z, 6);
        Assert.Equal(second.X, carry.To.X, 6);
        Assert.Equal(second.Z, carry.To.Z, 6);
        var throwSeg = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(second.X, throwSeg.From.X, 6);
        Assert.Equal(second.Z, throwSeg.From.Z, 6);
        Assert.Equal(first.X, throwSeg.To.X, 6);
        Assert.Equal(first.Z, throwSeg.To.Z, 6);
        Assert.True(carry.T1 <= throwSeg.T0 + 1e-6, "自己送球が二塁を踏む前に始まっている");
        // 中継（ピボット）が無い＝処理した野手自身が二塁を踏み、そのまま一塁へ投げる。二塁カバーは入らない。
        Assert.Equal(FieldPosition.Shortstop, carry.FromRole);
        Assert.Equal(FieldPosition.Shortstop, carry.ToRole);
        Assert.Equal("second", carry.ToBase);
        Assert.Equal(FieldPosition.Shortstop, throwSeg.FromRole); // 投げ手は自己フォースした本人（中継なし）
        Assert.Equal(FieldPosition.FirstBase, throwSeg.ToRole);
        Assert.Equal("first", throwSeg.ToBase);
    }

    [Theory]
    [InlineData(FieldPosition.Shortstop, 0.40)]
    [InlineData(FieldPosition.SecondBase, 0.50)]   // 走ってきた勢いを受け止めるぶん長い
    public void SelfForceDoublePlayThrows_SecondBase_ReleasesAtTheJudgedSeconds(FieldPosition who, double seconds)
    {
        // 踏んでから放すまでの絵の秒は、判定と同じ式（SelfForceRelayTransferSeconds）。片方だけ変えると、絵は投げ終えているのに判定は間に合わない。
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.InfieldGrounder(who, fieldedX: who == FieldPosition.Shortstop ? -3.0 : 3.0, fieldedZ: field.SecondBase.Z);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(
            baseTl, play, field, baseTl.Runners.First(r => r.Label == "打").T1, targetBase: 2);

        var c = new BaserunningCoefficients();
        var carry = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry);
        var thrown = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        var run = BaserunningModel.SelfForceRunSeconds(3.0, c.SelfForceFielderSprintSpeedMps, c);
        var skill = new FielderAttributes { Fielding = play.FielderFielding }.TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);
        Assert.Equal(BaserunningModel.SelfForceRelayTransferSeconds(who, 2, run, c) * skill, thrown.T0 - carry.T1, 6);
        Assert.Equal(seconds * skill, thrown.T0 - carry.T1, 6);
    }

    [Fact]
    public void SelfForceDoublePlayThrows_WithRunningThrowMark_StillStepsOnTheBag()
    {
        // 突っ込んで捕った印（走りながら投げる・#3288）が付いた打球でも、自分で二塁を踏む併殺なら、その絵は当てない
        // （当てると、塁を踏まずに捕った所から一塁へ投げていた。2000試合で22本）。
        var field = new FieldGeometry();
        var play = SecondBaseSelfForceGrounder(FieldPosition.Shortstop);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play)) with { RunningThrowBy = FieldPosition.Shortstop };
        Assert.Equal(FieldPosition.Shortstop, KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(baseTl).RunningThrowBy);   // 一塁へ直接投げるなら当てる

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(
            baseTl, play, field, baseTl.Runners.First(r => r.Label == "打").T1, targetBase: 2);
        Assert.Null(KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl).RunningThrowBy);
    }

    [Fact]
    public void SelfForceDoublePlayThrows_SecondBase_SecondBaseman_CarriesAndThrowsHimself()
    {
        // 4-4-3: 二塁手が処理した場合も同じ流儀（受け手は常に処理野手自身＝二塁カバーは不要）。
        var field = new FieldGeometry();
        var play = SecondBaseSelfForceGrounder(FieldPosition.SecondBase);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, batterArrive, targetBase: 2);

        var carry = tl.Ball.Single(b => b.Kind == BallSegmentKind.Carry);
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(FieldPosition.SecondBase, carry.FromRole);
        Assert.Equal(FieldPosition.SecondBase, carry.ToRole);
        Assert.Equal("second", carry.ToBase);
        Assert.Equal(FieldPosition.SecondBase, throwSeg.FromRole);
        Assert.Equal(FieldPosition.FirstBase, throwSeg.ToRole);
    }

    [Theory]
    [InlineData(-6.0, true)]   // 二塁へ走りながら捕る
    [InlineData(0.0, false)]   // 止まって捕る
    public void SelfForceDoublePlayThrows_RunningCatch_FlowsToTheBagWithoutStopping(double runX, bool flows)
    {
        // 勢いのまま踏むときは、捕る所で止まらない: 捕りに行く動きは減速せず、運びは捕った瞬間から始まり、着く時刻は判定の式と同じ。
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.InfieldGrounder(FieldPosition.SecondBase, fieldedX: 3.0, fieldedZ: field.SecondBase.Z)
            with { CatchRunX = runX };
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, batterArrive, targetBase: 2);

        var c = new BaserunningCoefficients();
        var carry = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry);
        var caught = tl.Ball.Last(b => b.T1 <= carry.T0 + 0.25 && b.Kind != BallSegmentKind.Carry && b.Kind != BallSegmentKind.Throw).T1;
        Assert.Equal(BaserunningModel.SelfForceRunSeconds(3.0, c.SelfForceFielderSprintSpeedMps, c, Math.Abs(runX) * c.SelfForceRunUpRetention),
            carry.T1 - caught, 6);
        var toBag = tl.Moves.Single(m => m.Role == FieldPosition.SecondBase && m.Task == FielderTask.CoverBase && Math.Abs(m.T1 - carry.T1) < 1e-6);
        // 相方の遊撃手は、塁の手前で止まる（同じ塁の上に2人立たない）
        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);
        Assert.DoesNotContain(tl.Moves, m => m.Role == FieldPosition.Shortstop && Math.Sqrt(Math.Pow(m.To.X - second.X, 2) + Math.Pow(m.To.Z - second.Z, 2)) < 2.5);
        var toBall = tl.Moves.Last(m => m.Role == FieldPosition.SecondBase && m.Task == FielderTask.FieldBall);
        Assert.Equal(flows, toBag.T0 - caught < 1e-6);
        Assert.Equal(flows ? MoveProfile.RunIn : MoveProfile.Trapezoid, toBall.Profile);
        Assert.Equal(flows ? MoveProfile.Linear : MoveProfile.Trapezoid, toBag.Profile);
        Assert.Equal(flows, tl.Moves.Any(m => m.Role == FieldPosition.SecondBase && m.Profile == MoveProfile.RunOut && Math.Abs(m.T0 - carry.T1) < 1e-6));   // 踏んで1歩流れる
    }

    [Fact]
    public void SelfForceDoublePlayThrows_SecondBase_FlyBall_LeavesTimelineUnchanged()
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.CaughtFly(FieldPosition.Shortstop);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, batterArriveAnchor: 5.0, targetBase: 2);

        Assert.Same(baseTl, tl);
    }

    private static FieldingPlay ThirdBaseSelfForceGrounder()
        => FieldingPlayFixtures.InfieldGrounder(
            FieldPosition.ThirdBase, fieldedX: -17.0, fieldedZ: 17.0);

    private static FieldingPlay HomeSelfForceGrounder()
        => FieldingPlayFixtures.InfieldGrounder(
            FieldPosition.Catcher, fieldedX: 1.0, fieldedZ: 3.0);

    /// <summary>
    /// 本塁の自己フォース併殺で、投手がマウンド付近（本塁から17m）で捕ったときは自分で運ばない（issue #830）。
    /// 捕手へ投げ、捕手が本塁を踏んで一塁へ投げる。秒は判定と同じ（本塁への送球の秒）。
    /// </summary>
    [Fact]
    public void SelfForceDoublePlayThrows_PitcherFarFromHome_ThrowsToCatcherWhoRelays()
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.InfieldGrounder(FieldPosition.Pitcher, fieldedX: -1.2, fieldedZ: 17.1);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, batterArrive, targetBase: 4);

        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Carry);
        var toHome = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "home");
        Assert.Equal(FieldPosition.Pitcher, toHome.FromRole);
        Assert.Equal(FieldPosition.Catcher, toHome.ToRole);
        var toFirst = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        Assert.Equal(FieldPosition.Catcher, toFirst.FromRole);
        Assert.True(toFirst.T0 >= toHome.T1 - 1e-9, "捕手が受ける前に一塁へ投げている");
    }

    /// <summary>捕手が本塁の近くで捕ったときは従来どおり自分で運んで踏む。</summary>
    [Fact]
    public void SelfForceDoublePlayThrows_CatcherNearHome_StillCarries()
    {
        var field = new FieldGeometry();
        var play = HomeSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, 5.0, targetBase: 4);
        Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry && b.ToBase == "home");
    }

    [Fact]
    public void SelfForceDoublePlayThrows_ThirdBase_ReplacesSingleThrowWithCarryAndThrow()
    {
        var field = new FieldGeometry();
        var play = ThirdBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        Assert.Single(baseTl.Ball, b => b.Kind == BallSegmentKind.Throw);
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, batterArrive, targetBase: 3);

        var third = new TimelinePoint(field.ThirdBase.X, field.ThirdBase.Z);
        var first = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);
        var carry = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry);
        Assert.Equal(play.FieldedX!.Value, carry.From.X, 6);
        Assert.Equal(play.FieldedZ!.Value, carry.From.Z, 6);
        Assert.Equal(third.X, carry.To.X, 6);
        Assert.Equal(third.Z, carry.To.Z, 6);
        var throwSeg = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(third.X, throwSeg.From.X, 6);
        Assert.Equal(third.Z, throwSeg.From.Z, 6);
        Assert.Equal(first.X, throwSeg.To.X, 6);
        Assert.Equal(first.Z, throwSeg.To.Z, 6);
        Assert.True(carry.T1 <= throwSeg.T0 + 1e-6, "自己送球がベースを踏む前に始まっている");
    }

    [Fact]
    public void SelfForceDoublePlayThrows_HomeBase_ReplacesSingleThrowWithCarryAndThrow()
    {
        var field = new FieldGeometry();
        var play = HomeSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, batterArrive, targetBase: 4);

        var first = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);
        var carry = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry);
        Assert.Equal(0.0, carry.To.X, 6);
        Assert.Equal(0.0, carry.To.Z, 6);
        var throwSeg = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(0.0, throwSeg.From.X, 6);
        Assert.Equal(0.0, throwSeg.From.Z, 6);
        Assert.Equal(first.X, throwSeg.To.X, 6);
        Assert.Equal(first.Z, throwSeg.To.Z, 6);
    }

    [Fact]
    public void SelfForceDoublePlayThrows_CarryAndThrowSameFielderRole()
    {
        // 中継（ピボット）が無い＝処理した野手自身が塁を踏み、そのまま一塁へ投げる。受け手は一塁カバー。
        var field = new FieldGeometry();
        var play = ThirdBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, batterArrive, targetBase: 3);

        var carry = tl.Ball.Single(b => b.Kind == BallSegmentKind.Carry);
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(FieldPosition.ThirdBase, carry.FromRole);
        Assert.Equal(FieldPosition.ThirdBase, carry.ToRole);
        Assert.Equal("third", carry.ToBase);
        Assert.Equal(FieldPosition.ThirdBase, throwSeg.FromRole); // 投げ手は自己フォースした本人（中継なし）
        Assert.Equal(FieldPosition.FirstBase, throwSeg.ToRole);
        Assert.Equal("first", throwSeg.ToBase);
    }

    [Fact]
    public void SelfForceDoublePlayThrows_FlyBall_LeavesTimelineUnchanged()
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.CaughtFly(FieldPosition.CenterField);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, batterArriveAnchor: 5.0, targetBase: 3);

        Assert.Same(baseTl, tl);
    }

    [Fact]
    public void SelfForceDoublePlayThrows_ForcedRunnerAtThird_JudgementTimeMatchesCarryArrival_LegRunsToTheBag()
    {
        var field = new FieldGeometry();
        var play = ThirdBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;
        var third = new TimelinePoint(field.ThirdBase.X, field.ThirdBase.Z);

        // BaserunningModel.ResolveDoublePlaySelfForce が実際に積む形（Out+Force+SelfForceDoublePlayLead）。
        var move = new RunnerMove(new Player { Speed = 50 }, 2, 3, Out: true)
            { Force = true, SelfForceDoublePlayLead = true };
        var withRunner = TimelineBuilder.AppendRunnerLegs(
            baseTl, new[] { move }, field, new BaserunningCoefficients(), new FieldingCoefficients());
        var runnerLegBefore = withRunner.Runners.Single(r => r.OutAtEnd && r.Label != "打" && r.Force);

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(withRunner, play, field, batterArrive, targetBase: 3);

        var carryArrive = tl.Ball.Single(b => b.Kind == BallSegmentKind.Carry).T1;
        var runnerLegAfter = tl.Runners.Single(r => r.OutAtEnd && r.Label != "打" && r.Force);
        Assert.Equal(third.X, runnerLegAfter.To.X, 6);
        Assert.Equal(third.Z, runnerLegAfter.To.Z, 6);
        Assert.Equal(runnerLegBefore.T1, runnerLegAfter.T1, 9); // レッグ自体は途中で止められていない
        var runnerOutJudgement = tl.Judgements.Single(j => j.Label == runnerLegAfter.Label && j.Kind == JudgementKind.Out);
        Assert.Equal(carryArrive, runnerOutJudgement.T, 9);
    }

    [Fact]
    public void SelfForceDoublePlayThrows_BatterOutJudgementAndResolvedAt_MatchThrowArrival()
    {
        var field = new FieldGeometry();
        var play = ThirdBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, batterArrive, targetBase: 3);

        var throwArrive = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw).T1;
        var batterOutJudgement = tl.Judgements.Single(j => j.Label == "打" && j.Kind == JudgementKind.Out);
        Assert.Equal(throwArrive, batterOutJudgement.T, 9);
        Assert.Equal(throwArrive, tl.ResolvedAt, 9);
    }

    [Fact]
    public void SelfForceDoublePlayThrows_FieldersChoice_CorrectsBatterLegToSafe()
    {
        // 三塁/本塁は封殺できても一塁への転送が僅かに間に合わない野選（BaserunningModel.
        // ResolveDoublePlaySelfForce 分岐B）。BuildBattedBall は自己フォースを知らずに「打」レッグ・
        // 判定を一塁アウトとして作ってしまっているので、batterOut=false のとき実際の結末（打者セーフ）
        // へ差し替えることを確かめる（AppendDoublePlayThrows と同じ規約）。
        var field = new FieldGeometry();
        var play = ThirdBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;
        Assert.True(baseTl.Runners.First(r => r.Label == "打").OutAtEnd);

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(
            baseTl, play, field, batterArrive, targetBase: 3, batterOut: false);

        Assert.False(tl.Runners.First(r => r.Label == "打").OutAtEnd);
        Assert.DoesNotContain(tl.Judgements, j => j.Label == "打" && j.Kind == JudgementKind.Out);
    }

    [Fact]
    public void SelfForceDoublePlayThrows_TimesAreContinuousAndMonotonic()
    {
        var field = new FieldGeometry();
        var play = ThirdBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, batterArrive, targetBase: 3);

        var roll = tl.Ball.Single(b => b.Kind == BallSegmentKind.Roll);
        var carry = tl.Ball.Single(b => b.Kind == BallSegmentKind.Carry);
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(roll.To.X, carry.From.X, 6);
        Assert.Equal(roll.To.Z, carry.From.Z, 6);
        Assert.True(carry.T0 >= roll.T1 - 1e-6, "自己フォースがロール終端より前に始まっている");
        Assert.True(throwSeg.T0 >= carry.T1 - 1e-6, "自己送球がベース到達より前に始まっている");
        Assert.True(carry.T1 < throwSeg.T1, "対象塁より先に一塁へ到達している");
        foreach (var b in tl.Ball)
        {
            Assert.True(b.T1 >= b.T0, $"区間が逆行: {b.Kind}");
            Assert.True(b.T1 <= tl.Duration + 1e-6, $"区間が Duration を超過: {b.Kind}");
        }
    }

    [Fact]
    public void SelfForceDoublePlayThrows_LongCarry_ThrowNeverStartsBeforeCarryArrives()
    {
        // 実測（3000試合1573件中2件・最大0.061秒）: 対象を守る野手が処理点から対象塁まで遠く運ぶ稀なケースでは、
        // 判定モデルの二段目握り替え起点（一段目と同じ捕球時刻）だけを素直に描くと「まだベースへ向かっている
        // 絵なのに一塁へ投げ始めている」順序矛盾になる。実際に運びが長くなる処理点（三塁から約22m）で固定し、
        // 表示ガードが順序を保証することを確かめる。
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.InfieldGrounder(FieldPosition.ThirdBase, fieldedX: 3.0, fieldedZ: 20.0);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(baseTl, play, field, batterArrive, targetBase: 3);

        var carry = tl.Ball.Single(b => b.Kind == BallSegmentKind.Carry);
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.True(throwSeg.T0 >= carry.T1 - 1e-6, "自己送球が対象塁への到達より前に始まっている");
    }

    // --- 併殺の代替ルート（一塁手の自己フォース→二塁タッチ, issue 3-6-tag-double-play）の絵。
    //     表示専用・結果不変・乱数不使用。 ---

    private static FieldingPlay FirstBaseSelfForceGrounder()
        => FieldingPlayFixtures.InfieldGrounder(FieldPosition.FirstBase, fieldedX: 26.0, fieldedZ: 10.0);

    [Fact]
    public void FirstBaseSelfForceTagThrows_ReplacesSingleThrowWithCarryAndThrowToSecond()
    {
        var field = new FieldGeometry();
        var play = FirstBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        Assert.Single(baseTl.Ball, b => b.Kind == BallSegmentKind.Throw || b.Kind == BallSegmentKind.Carry);
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendFirstBaseSelfForceTagThrows(baseTl, play, field);

        var first = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);
        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);
        var carry = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry);
        Assert.Equal(play.FieldedX!.Value, carry.From.X, 6);
        Assert.Equal(play.FieldedZ!.Value, carry.From.Z, 6);
        Assert.Equal(first.X, carry.To.X, 6);
        Assert.Equal(first.Z, carry.To.Z, 6);
        var throwSeg = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(first.X, throwSeg.From.X, 6);
        Assert.Equal(first.Z, throwSeg.From.Z, 6);
        Assert.Equal(second.X, throwSeg.To.X, 6);
        Assert.Equal(second.Z, throwSeg.To.Z, 6);
        Assert.True(carry.T1 <= throwSeg.T0 + 1e-6, "自己送球が一塁を踏む前に始まっている");
    }

    [Fact]
    public void FirstBaseSelfForceTagThrows_CarryAndThrowSameFielderRole_ReceiverIsSecondBaseCover()
    {
        // 中継（ピボット）が無い＝自己フォースした一塁手自身がそのまま二塁へ投げる。受け手は二塁カバー。
        var field = new FieldGeometry();
        var play = FirstBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendFirstBaseSelfForceTagThrows(baseTl, play, field);

        var carry = tl.Ball.Single(b => b.Kind == BallSegmentKind.Carry);
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(FieldPosition.FirstBase, carry.FromRole);
        Assert.Equal(FieldPosition.FirstBase, carry.ToRole);
        Assert.Equal("first", carry.ToBase);
        Assert.Equal(FieldPosition.FirstBase, throwSeg.FromRole); // 投げ手は自己フォースした本人（中継なし）
        Assert.Equal("second", throwSeg.ToBase);
    }

    [Fact]
    public void FirstBaseSelfForceTagThrows_FlyBall_LeavesTimelineUnchanged()
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.CaughtFly(FieldPosition.FirstBase);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        var tl = TimelineBuilder.AppendFirstBaseSelfForceTagThrows(baseTl, play, field);

        Assert.Same(baseTl, tl);
    }

    [Fact]
    public void FirstBaseSelfForceTagThrows_BatterOutJudgementMatchesCarryArrival()
    {
        var field = new FieldGeometry();
        var play = FirstBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendFirstBaseSelfForceTagThrows(baseTl, play, field);

        var carryArrive = tl.Ball.Single(b => b.Kind == BallSegmentKind.Carry).T1;
        var batterOutJudgement = tl.Judgements.Single(j => j.Label == "打" && j.Kind == JudgementKind.Out);
        Assert.Equal(carryArrive, batterOutJudgement.T, 9);
        Assert.Equal(carryArrive, tl.ResolvedAt, 9);
    }

    [Fact]
    public void FirstBaseSelfForceTagThrows_RunnerSafe_PatchesSecondLegToSafeJudgement()
    {
        // タッチ失敗（BaserunningModel.ResolveDoublePlayFirstBaseTag の走者セーフ分岐）では、二塁への
        // レッグ・判定を実際の結末（セーフ）へ差し替える（AppendDoublePlayThrows の野選パッチと同じ規約）。
        var field = new FieldGeometry();
        var play = FirstBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        // BaserunningModel.ResolveDoublePlayFirstBaseTag が実際に積む形（走者セーフ＝Out:false）。CloseCall=true
        // にすると AppendRunnerLegs が判定オーバーレイ（Safeの JudgementEvent）を事前に積む＝以下の再配置対象になる
        // （際どくない安全な進塁は判定オーバーレイ自体を出さない規約＝本テストの対象外）。
        var move = new RunnerMove(new Player { Speed = 50 }, 1, 2, Out: false) { FirstBaseSelfForceTag = true, CloseCall = true };
        var withRunner = TimelineBuilder.AppendRunnerLegs(
            baseTl, new[] { move }, field, new BaserunningCoefficients(), new FieldingCoefficients());

        var tl = TimelineBuilder.AppendFirstBaseSelfForceTagThrows(withRunner, play, field, runnerOut: false);

        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);
        var throwArrive = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw).T1;
        var runnerLeg = tl.Runners.Last(r => r.Label != "打" && !r.OutAtEnd && Near(r.To, second));
        Assert.False(runnerLeg.OutAtEnd);
        var runnerSafeJudgement = tl.Judgements.Single(j => j.Label == runnerLeg.Label && j.Kind == JudgementKind.Safe);
        // セーフの判定は走者が二塁へ着いた瞬間（issue #2618。以前は球の到達へ書き換えていた）。球は走者より後に着く。
        Assert.Equal(runnerLeg.T1, runnerSafeJudgement.T, 9);
        Assert.True(throwArrive >= runnerLeg.T1, $"セーフなのに球が先に着いている: 球 {throwArrive:F3} < 走者 {runnerLeg.T1:F3}");
    }

    [Fact]
    public void FirstBaseSelfForceTagThrows_RunnerSafe_BallThatWouldBeatRunner_IsDrawnAfterTheRunner()
    {
        // 判定はタッチ失敗（セーフ）なのに物理では球が先に着く場面（際どい勝負で運が動いた）。絵は球を走者の到着の
        // 後ろへ回す＝「着いていてタッチも済んでいるのにセーフ」に見せない（issue #2618・GuardAgainstVerdict）。
        var field = new FieldGeometry();
        var play = FirstBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        // 足の遅い走者に大きな出足の遅れ＝物理では球が先に着く。
        var move = new RunnerMove(new Player { Speed = 1 }, 1, 2, Out: false)
            { FirstBaseSelfForceTag = true, CloseCall = true, ExtraStartDelaySeconds = 4.0 };
        var withRunner = TimelineBuilder.AppendRunnerLegs(
            baseTl, new[] { move }, field, new BaserunningCoefficients(), new FieldingCoefficients());
        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);
        var legBefore = withRunner.Runners.Last(r => r.Label != "打" && Near(r.To, second));

        var tl = TimelineBuilder.AppendFirstBaseSelfForceTagThrows(withRunner, play, field, runnerOut: false);

        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        var runnerLeg = tl.Runners.Last(r => r.Label != "打" && Near(r.To, second));
        Assert.Equal(legBefore.T1, runnerLeg.T1, 9); // 走者の時計（判定の秒）は変えない
        Assert.True(throwSeg.T1 > runnerLeg.T1, $"セーフなのに球が先に着いている: 球 {throwSeg.T1:F3} ≦ 走者 {runnerLeg.T1:F3}");
        Assert.True(throwSeg.T0 >= tl.Ball.Single(b => b.Kind == BallSegmentKind.Carry).T1 - 1e-9, "一塁を踏む前に投げている");
        var safe = tl.Judgements.Single(j => j.Label == runnerLeg.Label && j.Kind == JudgementKind.Safe);
        Assert.Equal(runnerLeg.T1, safe.T, 9);
    }

    [Fact]
    public void FirstBaseSelfForceTagThrows_RunnerOut_RunnerNeverArrivesBeforeTheTag()
    {
        // 判定はタッチアウトなのに物理では走者が先に着く場面。絵の走者は球（タッチ）より先に二塁へ着かない（issue #2618）。
        var field = new FieldGeometry();
        var play = FirstBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var move = new RunnerMove(new Player { Speed = 99 }, 1, 2, Out: true) { FirstBaseSelfForceTag = true, CloseCall = true };
        var withRunner = TimelineBuilder.AppendRunnerLegs(
            baseTl, new[] { move }, field, new BaserunningCoefficients(), new FieldingCoefficients());

        var tl = TimelineBuilder.AppendFirstBaseSelfForceTagThrows(withRunner, play, field, runnerOut: true);

        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        var runnerLeg = tl.Runners.Last(r => r.Label != "打" && r.OutAtEnd && Near(r.To, second));
        Assert.True(throwSeg.T1 <= runnerLeg.T1 + 1e-9, $"アウトなのに走者が先に着いている: 球 {throwSeg.T1:F3} > 走者 {runnerLeg.T1:F3}");
        var outCall = tl.Judgements.Single(j => j.Label == runnerLeg.Label && j.Kind == JudgementKind.Out);
        Assert.Equal(throwSeg.T1, outCall.T, 9);
    }

    [Fact]
    public void FirstBaseSelfForceTagThrows_LateFirstBaseman_BatterNeverArrivesBeforeTheForce()
    {
        // 一塁手の脚が遅く、物理では打者が先に着く場面でも、判定は打者アウト＝絵の打者は一塁を踏まれるより先に着かない（issue #2618）。
        var field = new FieldGeometry();
        var play = FirstBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var move = new RunnerMove(new Player(), 1, 2, Out: false) { FirstBaseSelfForceTag = true };
        var withRunner = TimelineBuilder.AppendRunnerLegs(
            baseTl, new[] { move }, field, new BaserunningCoefficients(), new FieldingCoefficients());
        var batterBefore = withRunner.Runners.First(r => r.Label == "打");

        var tl = TimelineBuilder.AppendFirstBaseSelfForceTagThrows(
            withRunner, play, field, runnerOut: false, selfForceSprintSpeedMps: 0.5);

        var stepped = tl.Ball.Single(b => b.Kind == BallSegmentKind.Carry).T1;
        var batter = tl.Runners.First(r => r.Label == "打");
        Assert.True(stepped > batterBefore.T1, "前提: 物理では打者が先に着く");
        Assert.Equal(stepped, batter.T1, 9);
        Assert.Equal(batterBefore.T1 - batterBefore.T0, batter.T1 - batter.T0, 9); // 脚は変えない
    }

    [Fact]
    public void FirstBaseSelfForceTagThrows_TimesAreContinuousAndMonotonic()
    {
        var field = new FieldGeometry();
        var play = FirstBaseSelfForceGrounder();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendFirstBaseSelfForceTagThrows(baseTl, play, field);

        var carry = tl.Ball.Single(b => b.Kind == BallSegmentKind.Carry);
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.True(throwSeg.T0 >= carry.T1 - 1e-6, "自己送球が一塁到達より前に始まっている");
        foreach (var b in tl.Ball)
        {
            Assert.True(b.T1 >= b.T0, $"区間が逆行: {b.Kind}");
            Assert.True(b.T1 <= tl.Duration + 1e-6, $"区間が Duration を超過: {b.Kind}");
        }
    }

    // --- F1 Slice 3: GameEngine 結線（併殺で二塁→一塁の2連続送球が描かれる） ---

    private static bool Near(TimelinePoint a, TimelinePoint b) =>
        System.Math.Abs(a.X - b.X) < 0.5 && System.Math.Abs(a.Z - b.Z) < 0.5;

    /// <summary>
    /// 一塁走者の封殺レッグ（＝二塁でのフォースアウト。あれば）。走者は投球の間に二次リードを取るので
    /// **レッグの From は一塁ちょうどではない**（リード距離ぶん次塁側）。一塁からリードの範囲内で
    /// 始まっているかで見分ける。
    /// </summary>
    private static RunnerLeg? ForceOutFromFirst(PlayTimeline tl, TimelinePoint first)
    {
        var reach = new BaserunningCoefficients().HomeLeadDistanceM + 0.5;
        foreach (var leg in tl.Runners)
        {
            if (!leg.Label.StartsWith("走") || !leg.OutAtEnd) continue;
            var dx = leg.From.X - first.X;
            var dz = leg.From.Z - first.Z;
            if (System.Math.Sqrt(dx * dx + dz * dz) <= reach) return leg;
        }
        return null;
    }

    [Fact]
    public void DoublePlay_InGame_DrawsSecondThenFirstThrowChain()
    {
        var field = new FieldGeometry();
        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);
        var first = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);

        var found = 0;
        for (ulong s = 0; s < 300 && found == 0; s++)
        {
            var r = CapturedGame(s);
            foreach (var tl in r.Log.Select(e => e.Timeline).Where(t => t is not null)!)
            {
                // ゴロ(Roll)かつ二塁封殺レッグ（走者・二塁到達・アウト）を持つ＝内野ゴロ併殺。
                var hasRoll = tl!.Ball.Any(b => b.Kind == BallSegmentKind.Roll);
                // 判定時刻の差し替え（Issue #328①）でレッグが送球到達点で止まる（Toが二塁ちょうどで
                // なくなりうる）ため、消えない From(=一塁) で検出する。
                var forceLeg = ForceOutFromFirst(tl, first);
                if (!hasRoll || forceLeg is null) continue;

                var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
                // 野選（FC, issue #402 で既定有効化）も一塁始点の封殺レッグを持つが送球は1本。
                // 併殺（6-4-3の2本送球）だけを拾うため、2本でない候補は次を探す。
                if (throws.Count != 2) continue;
                Assert.True(Near(throws[0].To, second), "1本目が二塁到達でない");
                Assert.True(Near(throws[1].From, second) && Near(throws[1].To, first), "2本目が二塁→一塁でない");
                Assert.True(throws[0].T1 < throws[1].T1, "二塁より先に一塁へ到達している");
                Assert.True(throws[1].T0 >= throws[0].T1 - 1e-6, "送球連鎖が不連続");
                foreach (var b in tl.Ball) Assert.True(b.T1 <= tl.Duration + 1e-6);

                // Issue #328①: 二塁封殺の判定時刻は走者到達ではなく1本目送球の到達（throws[0].T1）と一致する。
                var forceJudgement = Assert.Single(tl.Judgements, j => j.Label == forceLeg.Label);
                Assert.Equal(JudgementKind.Out, forceJudgement.Kind);
                Assert.Equal(throws[0].T1, forceJudgement.T, 6);
                found++;
                break;
            }
        }
        Assert.True(found > 0, "300シードで内野ゴロ併殺タイムラインが1件も見つからない");
    }

    [Fact]
    public void SelfForceDoublePlay_InGame_DrawsCarryThenFirstThrowChain()
    {
        // Q31・GameEngine 結線: 三塁手が自打球を処理し二塁走者を三塁で自己フォースする代替ルートが
        // 実試合で実際に選ばれたとき、Carry(処理点→三塁)→Throw(三塁→一塁)の絵に差し替わることを確かめる
        // （実測: 3000試合中 third は約1535件＝約2試合に1件。300シードなら高確率で見つかる）。
        var field = new FieldGeometry();
        var third = new TimelinePoint(field.ThirdBase.X, field.ThirdBase.Z);
        var first = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);

        var found = 0;
        for (ulong s = 0; s < 300 && found == 0; s++)
        {
            var r = CapturedGame(s);
            foreach (var tl in r.Log.Select(e => e.Timeline).Where(t => t is not null)!)
            {
                var carry = tl!.Ball.FirstOrDefault(b => b.Kind == BallSegmentKind.Carry && b.ToBase == "third");
                if (carry is null) continue;

                var throwSeg = tl.Ball.FirstOrDefault(
                    b => b.Kind == BallSegmentKind.Throw && Near(b.From, third) && Near(b.To, first));
                // 封殺だけで一塁へ転送しない残差（issue #797 と同じ A-3。ForceOnly）は一塁への送球自体が
                // 絵に無い＝この打席はこのテストの対象外（Carry→Throw連鎖そのものの検査は次の候補で続ける）。
                // 投げないときも三塁はアウトになっていること（自分で踏んだ封殺）だけは確かめる。
                if (throwSeg is null)
                {
                    Assert.Contains(tl.Judgements, j => j.Kind == JudgementKind.Out && System.Math.Abs(j.T - carry.T1) < 1e-6);
                    continue;
                }
                Assert.Equal(carry.FromRole, carry.ToRole); // 中継なし＝処理した本人がベースを踏む
                Assert.Equal(carry.ToRole, throwSeg!.FromRole); // 投げ手も同一人物
                Assert.True(carry.T1 <= throwSeg.T0 + 1e-6, "自己送球がベース到達より前に始まっている");
                Assert.True(throwSeg.T1 <= tl.Duration + 1e-6);

                var thirdOutLeg = tl.Runners.FirstOrDefault(leg => leg.OutAtEnd && Near(leg.To, third));
                // アウトになった走者のレッグが無いと判定の突き合わせが丸ごと飛ぶ＝必ず見つかること。
                Assert.NotNull(thirdOutLeg);
                {
                    var judgement = Assert.Single(tl.Judgements, j => j.Label == thirdOutLeg!.Label);
                    Assert.Equal(JudgementKind.Out, judgement.Kind);
                    Assert.Equal(carry.T1, judgement.T, 6);
                }
                found++;
                break;
            }
        }
        Assert.True(found > 0, "300シードで三塁自己フォースのタイムラインが1件も見つからない");
    }

    [Fact]
    public void SecondSelfForceDoublePlay_InGame_DrawsCarryThenFirstThrowChain()
    {
        // issue #1549・GameEngine 結線: 遊撃手/二塁手が自打球を二塁ベースのすぐ近くで処理し、標準の
        // 二塁封殺（feed+pivotタッチ）より自己フォースが有利に選ばれたとき、Carry(処理点→二塁)→
        // Throw(二塁→一塁)の絵に差し替わり、二塁カバーの野手が入らない（受け手も投げ手も処理野手自身）
        // ことを確かめる。標準ルート（DoublePlay_InGame_DrawsSecondThenFirstThrowChain）は Throw×2 本で
        // 二塁に Carry が出ないので互いに取り違えない。
        var field = new FieldGeometry();
        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);
        var first = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);

        var found = 0;
        for (ulong s = 0; s < 1500 && found == 0; s++)
        {
            var r = CapturedGame(s);
            // フライを捕って二塁へ歩いて戻る場面も「球を持って二塁へ」になるので、ゴロだけを見る。
            foreach (var tl in r.Log.Where(e => !e.BattedIsFly).Select(e => e.Timeline).Where(t => t is not null)!)
            {
                var carry = tl!.Ball.FirstOrDefault(b => b.Kind == BallSegmentKind.Carry && b.ToBase == "second");
                if (carry is null) continue;

                var throwSeg = tl.Ball.FirstOrDefault(
                    b => b.Kind == BallSegmentKind.Throw && Near(b.From, second) && Near(b.To, first));
                // 二塁を自分で踏んだあと一塁が間に合わないと見て投げない打球もある（issue #2142 の内野手の加速 6.0 で初めて出た）。
                // この検査は「投げるときの絵の繋がり」を見るので、一塁へ投げた打球だけを採る。
                // 投げないときも二塁はアウトになっていること（自分で踏んだ封殺）だけは確かめる。
                if (throwSeg is null)
                {
                    Assert.Contains(tl.Judgements, j => j.Kind == JudgementKind.Out && System.Math.Abs(j.T - carry.T1) < 1e-6);
                    continue;
                }
                Assert.Equal(carry.FromRole, carry.ToRole); // 中継なし＝処理した本人がベースを踏む
                Assert.True(carry.FromRole is FieldPosition.Shortstop or FieldPosition.SecondBase);
                Assert.Equal(carry.ToRole, throwSeg!.FromRole); // 投げ手も同一人物（二塁カバーは入らない）
                Assert.True(carry.T1 <= throwSeg.T0 + 1e-6, "自己送球がベース到達より前に始まっている");
                Assert.True(throwSeg.T1 <= tl.Duration + 1e-6);
                // 標準の二塁封殺（feed+pivot）とは排他＝同じ打席に二塁へのもう1本の送球は無い。
                Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Throw && Near(b.To, second));

                var secondOutLeg = tl.Runners.FirstOrDefault(leg => leg.OutAtEnd && Near(leg.To, second));
                // アウトになった走者のレッグが無いと判定の突き合わせが丸ごと飛ぶ＝必ず見つかること。
                Assert.NotNull(secondOutLeg);
                {
                    var judgement = Assert.Single(tl.Judgements, j => j.Label == secondOutLeg!.Label);
                    Assert.Equal(JudgementKind.Out, judgement.Kind);
                    Assert.Equal(carry.T1, judgement.T, 6);
                }
                found++;
                break;
            }
        }
        Assert.True(found > 0, "1500シードで二塁自己フォースのタイムラインが1件も見つからない");
    }

    [Fact]
    public void NonDoublePlayGrounder_KeepsSingleThrow()
    {
        var field = new FieldGeometry();
        var second = new TimelinePoint(field.SecondBase.X, field.SecondBase.Z);
        var first = new TimelinePoint(field.FirstBase.X, field.FirstBase.Z);

        var checkedAny = 0;
        for (ulong s = 0; s < 60; s++)
        {
            var r = CapturedGame(s);
            foreach (var tl in r.Log.Select(e => e.Timeline).Where(t => t is not null)!)
            {
                // 二塁封殺レッグを持たない＝非DP。内野ゴロの一塁送球は従来通り1本のまま。
                if (ForceOutFromFirst(tl!, first) is not null) continue;
                // 一塁への送球（内野ゴロ）だけを検査対象にする。外野安打の返球（二塁/三塁へ, #6）や
                // バックホーム送球（本塁, Slice D）は別機構なので、一塁到達送球の本数で回帰を見る。
                var throwsToFirst = tl.Ball.Count(b => b.Kind == BallSegmentKind.Throw && Near(b.To, first));
                if (throwsToFirst == 0) continue;
                Assert.Equal(1, throwsToFirst); // 非DPの内野ゴロは一塁送球1本（回帰）
                checkedAny++;
            }
        }
        Assert.True(checkedAny > 0, "非DPの内野ゴロ送球タイムラインが検査対象に無い");
    }

    // --- F2 Slice D: バックホーム憤死の送球連鎖描画（外野→中継→本塁）＋実況 ---

    /// <summary>センター前へ抜けたゴロの安打。着地点＝回収点（転がりが短く止まった形）。</summary>
    private static FieldingPlay OutfieldHit(double landingZ)
        => FieldingPlayFixtures.OutfieldHit(
            FieldPosition.CenterField, landingX: 0, landingZ: landingZ, fieldedAtSeconds: 3.2);

    [Fact]
    public void BackHomeThrows_DeepBall_DrawsRelayChainToHome_WithOutCaption()
    {
        var field = new FieldGeometry();
        var play = OutfieldHit(90); // 深い当たり（issue #1862案B の分岐（約71m、既定の肩）より遠い）＝中継が入る
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        Assert.DoesNotContain(baseTl.Ball, b => b.Kind == BallSegmentKind.Throw); // 外野安打は元々送球なし

        var tl = TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, homeArriveAnchor: 7.5, runnerOut: true);

        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        Assert.Equal(2, throws.Count); // 外野→カット→本塁
        Assert.Equal(play.LandingX, throws[0].From.X, 6);
        Assert.Equal(play.LandingZ, throws[0].From.Z, 6);
        Assert.True(System.Math.Abs(throws[1].To.X) < 1e-6 && System.Math.Abs(throws[1].To.Z) < 1e-6, "最終送球が本塁でない");
        Assert.True(throws[0].T1 <= throws[1].T0 + 1e-6, "中継の時刻が不連続");
        foreach (var b in tl.Ball) Assert.True(b.T1 <= tl.Duration + 1e-6);
        Assert.Contains(tl.Captions, c => c.Text.Contains("タッチアウト"));
    }

    // --- issue #1062: 中継の野手は判定と同じ送球線上（捕球点→送球先）に入る ---

    private static bool OnSegment(TimelinePoint p, TimelinePoint a, TimelinePoint b, double tol = 0.05)
    {
        var abx = b.X - a.X; var abz = b.Z - a.Z;
        var len2 = abx * abx + abz * abz;
        var t = ((p.X - a.X) * abx + (p.Z - a.Z) * abz) / len2;
        var cx = a.X + abx * t; var cz = a.Z + abz * t;
        var off = System.Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Z - cz) * (p.Z - cz));
        return off <= tol && t >= -1e-6 && t <= 1 + 1e-6;
    }

    [Theory]
    [InlineData(FieldPosition.LeftField, -35.0, 78.0)]
    [InlineData(FieldPosition.CenterField, 0.0, 95.0)]
    [InlineData(FieldPosition.RightField, 40.0, 80.0)]
    public void BackHomeThrows_RelayFielderStandsOnTheCatchToHomeLine_SameAsTheJudgement(
        FieldPosition role, double landingX, double landingZ)
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.OutfieldHit(
            role, landingX: landingX, landingZ: landingZ, fieldedAtSeconds: 3.2);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        var tl = TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, homeArriveAnchor: 7.5, runnerOut: true);

        var fieldPt = new TimelinePoint(play.LandingX, play.LandingZ);
        var home = new TimelinePoint(0, 0);
        var c = new KokoSim.Engine.Match.Game.BaserunningCoefficients();
        var cutoffMove = tl.Moves.Where(m => m.Task == FielderTask.Cutoff).OrderBy(m => m.T0).First();
        // 判定の理論位置（本塁から CutoffFractionFromHome・捕球点→本塁の直線上）と一致
        var expected = new TimelinePoint(
            fieldPt.X * c.CutoffFractionFromHome, fieldPt.Z * c.CutoffFractionFromHome);
        Assert.Equal(expected.X, cutoffMove.To.X, 6);
        Assert.Equal(expected.Z, cutoffMove.To.Z, 6);
        Assert.True(OnSegment(cutoffMove.To, fieldPt, home), "中継野手が捕球点→本塁の線上に居ない");

        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        Assert.Equal(2, throws.Count);
        Assert.True(Near(throws[0].To, cutoffMove.To), "ボールの中継点が中継野手の立ち位置と一致しない");
        Assert.True(OnSegment(throws[0].To, fieldPt, home), "ボールの経由点が本塁への線上に無い");
        Assert.True(cutoffMove.T1 > cutoffMove.T0);
        // 中継野手は返球が来る前に着いている
        Assert.True(cutoffMove.T1 <= throws[0].T1 + 1e-6, "中継野手が送球より遅れて着く");
    }

    /// <summary>
    /// issue #1862案C: 直接返球でも、陣形が中継役を割り当てていれば送球線上に立つ（捕らずに通す絵）。
    /// ボールの経路・本数（＝直接返球1本のまま）は変わらない——この内野手は判定には関与しない表示専用の配置。
    /// </summary>
    [Fact]
    public void BackHomeThrows_DirectReturn_CutoffFielderStillStandsOnTheLine_ButDoesNotTouchTheBall()
    {
        var field = new FieldGeometry();
        // 70m: issue #1862案B の分岐（約71m、既定の肩）より近い＝直接返球になる距離。かつ外野ゾーン
        // （FieldGeometry.OutfieldBoundaryM=46m 超）なので陣形が二塁手を中継役に割り当てる。
        var play = FieldingPlayFixtures.OutfieldHit(FieldPosition.CenterField, landingX: 0, landingZ: 70.0, fieldedAtSeconds: 3.2);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        var tl = TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, homeArriveAnchor: 7.5, runnerOut: true);

        var fieldPt = new TimelinePoint(play.LandingX, play.LandingZ);
        var home = new TimelinePoint(0, 0);
        var c = new KokoSim.Engine.Match.Game.BaserunningCoefficients();
        Assert.False(KokoSim.Engine.Match.Game.HomePlayResolver.NeedsRelay(
            System.Math.Sqrt(fieldPt.X * fieldPt.X + fieldPt.Z * fieldPt.Z), play.FielderThrowSpeedMps!.Value, c),
            "前提: この距離・肩では直接返球のはず");

        var cutoffMove = tl.Moves.Where(m => m.Task == FielderTask.Cutoff).OrderBy(m => m.T0).First();
        var expected = new TimelinePoint(fieldPt.X * c.CutoffFractionFromHome, fieldPt.Z * c.CutoffFractionFromHome);
        Assert.Equal(expected.X, cutoffMove.To.X, 6);
        Assert.Equal(expected.Z, cutoffMove.To.Z, 6);
        Assert.True(OnSegment(cutoffMove.To, fieldPt, home), "直接返球でも中継役が捕球点→本塁の線上に立っていない");

        // ボールは直接返球1本のまま＝中継役はボールの経由点になっていない（捕らずに通す）。
        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        Assert.Single(throws);
        Assert.True(System.Math.Abs(throws[0].To.X) < 1e-6 && System.Math.Abs(throws[0].To.Z) < 1e-6, "直接返球は本塁まで届く1本のはず");
    }

    /// <summary>issue #1862: 本塁への直接返球の飛行時間は、判定と同じ失速込みの秒で描く（等速で描かない）。</summary>
    [Fact]
    public void BackHomeThrows_DirectReturn_IsDrawnWithTheSameDragAsTheVerdict()
    {
        var field = new FieldGeometry();
        var c = new KokoSim.Engine.Match.Game.BaserunningCoefficients();
        var play = FieldingPlayFixtures.OutfieldHit(FieldPosition.CenterField, landingX: 0, landingZ: 65.0, fieldedAtSeconds: 3.2);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var arm = play.FielderThrowSpeedMps!.Value;
        var expected = KokoSim.Engine.Match.Game.HomePlayResolver.DirectThrowSeconds(65.0, arm, c);
        Assert.True(expected > 65.0 / arm + 0.2, "前提: 65m は失速がはっきり出る距離");

        var t = Assert.Single(TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, 0.0, runnerOut: false)
            .Ball, b => b.Kind == BallSegmentKind.Throw); // 走者が速いセーフ＝物理どおり（#1944 の散らしが掛からない）
        Assert.Equal(expected, t.T1 - t.T0, 6);

        // アウトは、失速ぶんを削ってでもタッチが走者の到達までに済む時刻に着く（判定と絵が逆にならない・issue #1870 案C）。
        var tight = t.T1 - 0.2;
        var t2 = Assert.Single(TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, tight + c.HomeTagSeconds, runnerOut: true)
            .Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(tight, t2.T1, 6);
        Assert.Equal(t.T0, t2.T0, 6);
    }

    private static double HomeHoldExtension(FieldingPlay play)
    {
        var c = new BaserunningCoefficients();
        return TimelineBuilder.HomeHoldExtensionSeconds(play.FielderFielding, c.HomeThrowHoldSeconds, c);
    }

    /// <summary>
    /// issue #1862: 判定が直接返球でも、セーフの判定に合わせる遅れで外野手が1秒を超えて持つなら中継で描く。
    /// アウトと際どいセーフは直接のまま。
    /// </summary>
    [Theory]
    [InlineData(0.3, false, 1)]  // 際どいセーフ → 直接
    [InlineData(2.5, false, 2)]  // 余裕のセーフ → 中継で描く
    [InlineData(2.5, true, 1)]   // アウト → 待たないので直接
    public void BackHomeThrows_EasySafe_IsDrawnAsRelay_WhenTheOutfielderWouldHoldTooLong(
        double runnerAfterThrowSeconds, bool runnerOut, int expectedThrows)
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.OutfieldHit(FieldPosition.CenterField, landingX: 0, landingZ: 65.0, fieldedAtSeconds: 3.2);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var fieldedAt = TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value;
        double Arrive(double anchor, bool isOut) => TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, anchor, isOut)
            .Ball.Where(b => b.Kind == BallSegmentKind.Throw).Max(b => b.T1);
        var physical = Arrive(0.0, false); // セーフで走者が速い＝物理どおりの到着（#1944 の散らしが掛からない）

        var throws = TimelineBuilder.AppendBackHomeThrows(
                baseTl, play, field, physical + runnerAfterThrowSeconds, runnerOut)
            .Ball.Where(b => b.Kind == BallSegmentKind.Throw).OrderBy(b => b.T0).ToList();

        Assert.Equal(expectedThrows, throws.Count);
        var held = throws[0].T0 - fieldedAt - HomeHoldExtension(play); // 本塁用に延ばした持ち替え（#1870 案A）は数えない
        Assert.True(held <= TimelineBuilder.DirectThrowMaxHoldSeconds + 1e-6, $"外野手が {held:F2} 秒持っている");
        if (!runnerOut)   // タッチ完了（到着＋タッチ秒）が走者より後（issue #1870 案C）
            Assert.True(throws[^1].T1 + new BaserunningCoefficients().HomeTagSeconds > physical + runnerAfterThrowSeconds,
                "セーフなのにタッチが走者より先に済む");
    }

    [Theory]
    [InlineData(1.5)]
    [InlineData(0.9)]
    public void BackHomeThrows_TagOut_CatcherDoesNotWaitLong_TheWaitGoesToTheThrow(double runnerAfterBallSeconds)
    {
        // 本塁で刺すとき、球が走者よりずっと先に着いて捕手が持って待つ絵にしない（issue #1944）
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.OutfieldHit(FieldPosition.CenterField, landingX: 0, landingZ: 65.0, fieldedAtSeconds: 3.2);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var fieldedAt = TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value;
        List<BallSegment> Throws(double anchor, bool isOut) => TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, anchor, isOut)
            .Ball.Where(b => b.Kind == BallSegmentKind.Throw).OrderBy(b => b.T0).ToList();
        var physical = Throws(0.0, false)[^1].T1; // セーフで走者が速い＝物理どおりの到着（散らさない）
        var anchor = physical + runnerAfterBallSeconds;

        var throws = Throws(anchor, true);

        Assert.Single(throws);
        var arrive = throws[0].T1;
        Assert.True(arrive > physical + 0.1, $"待ちが縮んでいない（{anchor - arrive:F2} 秒待つ）");
        Assert.True(arrive <= anchor - TimelineBuilder.TagWaitMinSeconds + 1e-6, "アウトなのに球が走者と同時か後に着く");
        var held = throws[0].T0 - fieldedAt - HomeHoldExtension(play); // 本塁用に延ばした持ち替え（#1870 案A）は数えない
        Assert.True(held <= TimelineBuilder.DirectThrowMaxHoldSeconds + 1e-6, $"外野手が {held:F2} 秒持っている");
        var weakArm = new FielderAttributes { ArmStrength = 20 }.ThrowSpeedMps;
        Assert.True(throws[0].T1 - throws[0].T0 <= HomePlayResolver.DirectThrowSeconds(
                Math.Sqrt(throws[0].From.X * throws[0].From.X + throws[0].From.Z * throws[0].From.Z), weakArm, new BaserunningCoefficients()) + 1e-6,
            "送球が肩の弱い選手より遅い");
    }

    [Fact]
    public void BackHomeThrows_TagOut_ShortWait_IsLeftAsIs()
    {
        // 待ちがもともと下限ちょうどなら動かさない（issue #1944）。本塁の下限はタッチの秒（issue #1870 案C）。
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.OutfieldHit(FieldPosition.CenterField, landingX: 0, landingZ: 65.0, fieldedAtSeconds: 3.2);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        double Arrive(double anchor, bool isOut) => TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, anchor, isOut)
            .Ball.Where(b => b.Kind == BallSegmentKind.Throw).Max(b => b.T1);
        var physical = Arrive(0.0, false);

        var minWait = System.Math.Max(TimelineBuilder.TagWaitMinSeconds, new BaserunningCoefficients().HomeTagSeconds);
        Assert.Equal(physical, Arrive(physical + minWait, true), 9);
    }

    [Fact]
    public void OutfieldReturnThrow_ToThird_RelayFielderStandsOnTheCatchToThirdLine()
    {
        var field = new FieldGeometry();
        var third = new TimelinePoint(field.ThirdBase.X, field.ThirdBase.Z);
        var play = FieldingPlayFixtures.OutfieldHit(
            FieldPosition.RightField, landingX: 40, landingZ: 100, fieldedAtSeconds: 3.2,
            result: BattedBallResult.Triple);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var tl = TimelineBuilder.AppendOutfieldReturnThrow(baseTl, play, field, "third", runnerArriveAnchor: 13.0);

        var fieldPt = new TimelinePoint(play.LandingX, play.LandingZ);
        var cutoffMove = tl.Moves.Where(m => m.Task == FielderTask.Cutoff).OrderBy(m => m.T0).First();
        Assert.True(OnSegment(cutoffMove.To, fieldPt, third), "中継野手が捕球点→三塁の線上に居ない");
        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        Assert.Equal(2, throws.Count);
        Assert.True(OnSegment(throws[0].To, fieldPt, third), "ボールの経由点が三塁への線上に無い");
    }

    [Fact]
    public void OutfieldReturnThrow_ToSecond_KeepsTheFormationRelayPosition()
    {
        // 二塁へ返す連鎖は陣形の中継位置（打球と二塁の中間点）のまま＝絵は変わらない
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.OutfieldHit(
            FieldPosition.CenterField, landingX: 0, landingZ: 100, fieldedAtSeconds: 3.2, result: BattedBallResult.Double);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));
        var before = baseTl.Moves.Where(m => m.Task == FielderTask.Cutoff).OrderBy(m => m.T0).First();

        var tl = TimelineBuilder.AppendOutfieldReturnThrow(baseTl, play, field, "second", runnerArriveAnchor: 9.0);

        var after = tl.Moves.Where(m => m.Task == FielderTask.Cutoff).OrderBy(m => m.T0).First();
        Assert.Equal(before, after);
        Assert.Equal(baseTl.Moves, tl.Moves);
    }

    [Fact]
    public void BackHomeThrows_DoubleTagAtHome_AddsSecondTagCaptionAtTrailingArrival()
    {
        // ダブルタッチアウト（issue #984）: 本塁で刺した後に続く走者も本塁で刺された。送球は1本のまま、
        // 2人目の到達（判定の時刻）に2つ目のタッチの実況が乗る。
        var field = new FieldGeometry();
        var play = OutfieldHit(40);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var home = new TimelinePoint(0, 0);
        baseTl = baseTl with
        {
            Runners = new List<RunnerLeg>(baseTl.Runners)
            {
                new() { Label = "走1", T0 = 0.0, T1 = 6.5, From = new TimelinePoint(-19.4, 19.4), To = home, OutAtEnd = true },
                new() { Label = "走2", T0 = 0.0, T1 = 7.1, From = new TimelinePoint(-19.4, 19.4), To = home, OutAtEnd = true },
            },
        };

        var tl = TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, homeArriveAnchor: 6.5, runnerOut: true);

        Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "home"); // 新しい送球は無い
        var second = Assert.Single(tl.Captions, c => c.Text.Contains("2つ目のアウト"));
        Assert.Equal(7.1, second.T, 9);
    }

    [Fact]
    public void BackHomeThrows_SingleOutAtHome_HasNoSecondTagCaption()
    {
        var field = new FieldGeometry();
        var play = OutfieldHit(40);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var tl = TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, homeArriveAnchor: 6.5, runnerOut: true);
        Assert.DoesNotContain(tl.Captions, c => c.Text.Contains("2つ目のアウト"));
    }

    [Fact]
    public void BackHomeThrows_ShallowBall_DrawsDirectThrowToHome()
    {
        var field = new FieldGeometry();
        var play = OutfieldHit(40); // 浅い当たり（≤60m）＝直接返球
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        var tl = TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, homeArriveAnchor: 6.5, runnerOut: false);

        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        Assert.Single(throws); // 直接返球1本
        Assert.Equal(play.LandingZ, throws[0].From.Z, 6);
        Assert.True(System.Math.Abs(throws[0].To.X) < 1e-6 && System.Math.Abs(throws[0].To.Z) < 1e-6);
        Assert.Contains(tl.Captions, c => c.Text.Contains("セーフ"));
    }

    [Fact]
    public void BackHomeOut_InGame_ProducesRunnerLegAndBallThrowToHome()
    {
        var found = 0;
        for (ulong s = 0; s < 200 && found == 0; s++)
        {
            var r = CapturedGame(s);
            foreach (var tl in r.Log.Select(e => e.Timeline).Where(t => t is not null)!)
            {
                // 本塁の封殺（満塁の内野ゴロ・Force）はタッチが要らない＝「タッチアウト」実況は出ない。対象はタッチプレーだけ。
                var homeOutLeg = tl!.Runners.Any(
                    leg => leg.OutAtEnd && !leg.Force && System.Math.Abs(leg.To.X) < 0.5 && System.Math.Abs(leg.To.Z) < 0.5);
                if (!homeOutLeg) continue;

                // 憤死には本塁で終わる送球と「タッチアウト」実況が伴う（Slice D）。
                // 横へそれた送球は、捕手が動いて捕ってから戻ってタッチする＝送球の終点は本塁から数m離れうる（issue #3550）
                Assert.Contains(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "home"
                    && System.Math.Abs(b.To.X) < 5.0 && System.Math.Abs(b.To.Z) < 3.0);
                Assert.Contains(tl.Captions, c => c.Text.Contains("タッチアウト"));
                foreach (var b in tl.Ball) Assert.True(b.T1 <= tl.Duration + 1e-6);
                found++;
                break;
            }
        }
        Assert.True(found > 0, "200シードで本塁憤死のタイムラインが1件も見つからない");
    }

    // --- 盗塁タイムライン（mock-steal-2d-view.html 相当） ---

    [Fact]
    public void StealTimeline_HasRunnerThrowAndVerdict()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var runner = new Player { Speed = 80, Steal = 75 };
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 60 };

        foreach (var result in new[] { StealResult.Safe, StealResult.CaughtStealing })
        {
            var tl = TimelineBuilder.BuildSteal(runner, catcher, result, c, field);
            Assert.Equal(2, tl.Ball.Count); // 投球（クイック）＋二塁送球
            Assert.Equal(BallSegmentKind.Pitch, tl.Ball[0].Kind);
            Assert.Equal(BallSegmentKind.Throw, tl.Ball[1].Kind);
            Assert.True(tl.Ball[1].T0 >= tl.Ball[0].T1, "送球が捕球前に始まっている");
            var leg = Assert.Single(tl.Runners);
            Assert.Equal(result == StealResult.CaughtStealing, leg.OutAtEnd);
            Assert.True(tl.ResolvedAt <= tl.Duration);
            // 遊撃手の二塁ベースカバー（陣形の最小適用）。
            Assert.Contains(tl.Moves, m => m.Task == FielderTask.CoverBase);
        }
    }

    // --- 盗塁の送球区間バグ修正（issue #485）: 送球の速さは肩（ThrowSpeed）だけで決まる。
    //     旧実装は投げ始めに生の PopTransferSeconds を使い、到達時刻は守備係数込みだったため、
    //     差が全部「球の速さ」に化け、守備90の捕手だと肩と無関係に球が速く飛んでいた。 ---
    [Fact]
    public void StealTimeline_ThrowSpeedReflectsArmNotCatcherFielding()
    {
        // 走力80 vs 守備90/30 の濃淡を額面どおり見る（効き＝恒等）。既定の効きでは差が矛盾ガードの中に埋もれる。
        var c = new BaserunningCoefficients { AbilityEffect = AbilityEffectCoefficients.Identity };
        var field = new FieldGeometry();
        var runner = new Player { Speed = 80, Steal = 75 };
        var quickCatcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 60, Fielding = 90 };
        var slowCatcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 60, Fielding = 30 };

        BallSegment Throw(Player catcher, StealResult result) => TimelineBuilder
            .BuildSteal(runner, catcher, result, c, field)
            .Ball.Single(b => b.Kind == BallSegmentKind.Throw);

        // 送球区間の長さ（＝球の速さ）は肩だけで決まる＝同じ肩なら守備が違っても、
        // セーフ/アウトが違っても不変（矛盾ガードは投げ始めをずらすだけ）。
        var expected = c.CatchThrowDistanceM / quickCatcher.ToFielder(c.AbilityEffect).ThrowSpeedMps;
        foreach (var result in new[] { StealResult.Safe, StealResult.CaughtStealing })
        {
            var q = Throw(quickCatcher, result);
            var s = Throw(slowCatcher, result);
            Assert.Equal(expected, q.T1 - q.T0, 6);
            Assert.Equal(expected, s.T1 - s.T0, 6);
        }

        // 守備の差は「投げ始め（握り替え）」に出る＝守備90の捕手の方が早く投げ始める。
        // ⚠ セーフの回**でも**差が出ること。校正項を物理層へ移す前（案B＝表示側の矛盾ガード）は、
        // セーフの到達が「走者到達＋0.20秒」へ固定され、区間長が同じである以上投げ始めも一致した
        // ＝<b>捕手の守備の差が絵から消えていた</b>。いまは判定が使った秒をそのまま描くので濃淡が戻る
        // （issue verdict-margin-into-physical-layer）。
        foreach (var result in new[] { StealResult.CaughtStealing, StealResult.Safe })
        {
            var q = Throw(quickCatcher, result);
            var s = Throw(slowCatcher, result);
            Assert.True(q.T0 < s.T0,
                $"守備90の捕手が守備30より早く投げ始めていない（{result}: {q.T0:F3} vs {s.T0:F3}）");
        }
    }

    // --- 単独の本盗は採用しない（issue #788）: 絵を組もうとしたら明示的に失敗する（重盗の三塁走者は二盗の絵の中）。 ---
    [Fact]
    public void StealTimeline_SoloHomeSteal_IsRejected()
    {
        var c = new BaserunningCoefficients();
        var runner = new Player { Speed = 85, Steal = 80 };
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 60 };
        Assert.Throws<System.ArgumentException>(() =>
            TimelineBuilder.BuildSteal(runner, catcher, StealResult.Safe, c, new FieldGeometry(), StealTarget.Home));
    }

    // --- 三盗（issue #485）: 送球先＝三塁・受け手＝三塁手・送球距離は三塁までで決まる。 ---
    [Fact]
    public void StealTimeline_ThirdSteal_ThrowsToThirdBaseWithShorterDistance()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var runner = new Player { Speed = 85, Steal = 80 };
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 60 };

        var tl = TimelineBuilder.BuildSteal(runner, catcher, StealResult.Safe, c, field, StealTarget.Third);
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal("third", throwSeg.ToBase);
        Assert.Equal(FieldPosition.ThirdBase, throwSeg.ToRole);
        Assert.True(Near(throwSeg.To, new TimelinePoint(field.ThirdBase.X, field.ThirdBase.Z)), "送球先が三塁でない");
        Assert.Equal(c.CatchThrowToThirdDistanceM / catcher.ToFielder(c.AbilityEffect).ThrowSpeedMps, throwSeg.T1 - throwSeg.T0, 6);
        var leg = Assert.Single(tl.Runners);
        Assert.True(Near(leg.From, new TimelinePoint(field.SecondBase.X, field.SecondBase.Z)), "三盗の走者が二塁発でない");
        Assert.Contains(tl.Moves, m => m.Role == FieldPosition.ThirdBase && m.Task == FielderTask.CoverBase);
    }

    // --- 一・三塁の重盗（issue #485）: 二盗の送球中に三塁走者が本塁へ生還する別レッグを足す。 ---
    [Fact]
    public void StealTimeline_DoubleSteal_AddsScoringRunnerLegToHome()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var runner = new Player { Name = "R2", Speed = 85, Steal = 80 };
        var scorer = new Player { Name = "R3", Speed = 80, Steal = 70 };
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 60 };

        var tl = TimelineBuilder.BuildSteal(
            runner, catcher, StealResult.Safe, c, field, StealTarget.Second, doubleStealScorer: scorer);
        Assert.Equal(2, tl.Runners.Count); // 二盗の走者＋重盗で生還する三塁走者
        var scoringLeg = tl.Runners.Single(r => r.Label == "重盗");
        Assert.False(scoringLeg.OutAtEnd);
        Assert.True(System.Math.Abs(scoringLeg.To.X) < 0.5 && System.Math.Abs(scoringLeg.To.Z) < 0.5, "重盗の走者が本塁へ生還していない");
        Assert.Same(scorer, scoringLeg.Runner);
    }

    // --- ピッチアウト（issue #485）: 読み切りは握り替えを早める＝投げ始めが早い。だが肩は不変＝送球区間長は同じ。 ---
    [Fact]
    public void StealTimeline_Pitchout_ReleasesEarlier_KeepsThrowSpeed()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var runner = new Player { Speed = 80, Steal = 75 };
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 60, Fielding = 50 };

        BallSegment Throw(bool pitchout) => TimelineBuilder
            .BuildSteal(runner, catcher, StealResult.CaughtStealing, c, field, StealTarget.Second, pitchout)
            .Ball.Single(b => b.Kind == BallSegmentKind.Throw);

        var normal = Throw(false);
        var pitchout = Throw(true);
        Assert.True(pitchout.T0 < normal.T0, "ピッチアウトで投げ始めが早まっていない");
        Assert.Equal(normal.T1 - normal.T0, pitchout.T1 - pitchout.T0, 6);
    }

    // --- 暴投・捕逸タイムライン（design-14 P2-8, issue #487） ---

    private static Player Runner(string name, int speed = 70, int baserunning = 70) =>
        new() { Name = name, Speed = speed, Baserunning = baserunning };

    /// <summary>BuildBunt の fielding 引数の代表値（issue #1092）: 投手が三塁側へやや出て処理した想定
    /// （旧 FieldedSituation の固定値 X=-4/Z=8/0.90s と同じ代表点を使う＝このテストクラスの意図は
    /// 「判定が渡した点をそのまま絵にするか」であって、物理レースの乱数分布そのものではない）。</summary>
    private static BuntResolver.BuntFielding TestFielding(BaserunningCoefficients c) => new(
        FieldPosition.Pitcher,
        new HomePlaySituation(new Vector3D(-4, 0, 8), 0.9, c.BuntFielderThrowSpeedMps),
        LaunchSpeedMps: 4.0, LaunchBearingDeg: -8.0);

    [Fact]
    public void BatteryMissTimeline_AllThreeOccupied_AllAdvanceAndThirdScores()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 50 };
        var pitcher = new Player { Position = FieldPosition.Pitcher, Speed = 50 };
        var first = Runner("R1");
        var second = Runner("R2");
        var third = Runner("R3");

        var tl = TimelineBuilder.BuildBatteryMiss(first, second, third, pitcher, catcher, c, field);

        Assert.Equal(3, tl.Runners.Count);
        var legFirst = tl.Runners.Single(r => r.Runner == first);
        var legSecond = tl.Runners.Single(r => r.Runner == second);
        var legThird = tl.Runners.Single(r => r.Runner == third);
        Assert.True(Near(legFirst.To, new TimelinePoint(field.SecondBase.X, field.SecondBase.Z)), "一塁走者が二塁へ進んでいない");
        Assert.True(Near(legSecond.To, new TimelinePoint(field.ThirdBase.X, field.ThirdBase.Z)), "二塁走者が三塁へ進んでいない");
        Assert.True(Near(legThird.To, new TimelinePoint(0, 0)), "三塁走者が生還していない");
        // ApplyBatteryMiss はアウトを作らない無条件の進塁。
        Assert.All(tl.Runners, r => Assert.False(r.OutAtEnd));
        Assert.Empty(tl.Judgements);

        // ボールは後逸（Roll）→（走者の生還を待つ Carry）→捕手の返球（Throw）。Carry は走者の足次第で入る（issue #2620）。
        var ballMoves = tl.Ball.Where(b => b.Kind != BallSegmentKind.Carry).ToList();
        Assert.Equal(2, ballMoves.Count);
        Assert.Equal(BallSegmentKind.Roll, ballMoves[0].Kind);
        Assert.Equal(BallSegmentKind.Throw, ballMoves[1].Kind);
        Assert.Equal(FieldPosition.Catcher, ballMoves[1].FromRole);
        Assert.Equal(FieldPosition.Pitcher, ballMoves[1].ToRole);

        Assert.Contains(tl.Moves, m => m.Role == FieldPosition.Catcher && m.Task == FielderTask.FieldBall);
        Assert.True(tl.ResolvedAt <= tl.Duration);
    }

    [Fact]
    public void BatteryMissTimeline_ThirdOccupied_PitcherCoversHomeAndCatcherThrowsThere()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 50 };
        var pitcher = new Player { Position = FieldPosition.Pitcher, Speed = 50 };

        var tl = TimelineBuilder.BuildBatteryMiss(null, null, Runner("R3"), pitcher, catcher, c, field);

        var cover = Assert.Single(tl.Moves, m => m.Role == FieldPosition.Pitcher);
        Assert.Equal(FielderTask.CoverBase, cover.Task);
        Assert.True(Near(cover.To, new TimelinePoint(0, 0)), "投手が本塁へ向かっていない");
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.True(Near(throwSeg.To, new TimelinePoint(0, 0)), "捕手の送球先が本塁でない");
        Assert.Equal(FieldPosition.Pitcher, throwSeg.ToRole);
        // 投手が着いてから投げる。
        Assert.True(throwSeg.T0 >= cover.T1, "投手が着く前に投げている");
    }

    [Theory]
    [InlineData(20)]
    [InlineData(50)]
    [InlineData(90)]
    public void BatteryMissTimeline_ThirdRunnerScores_BallReachesHomeAfterRunner_ForAnySpeed(int speed)
    {
        // issue #2620: 足の遅い三塁走者でも、球が先に本塁で待っているのに生還、にならない（盗塁でない暴投・捕逸）。
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 50 };
        var pitcher = new Player { Position = FieldPosition.Pitcher, Speed = 50 };

        var tl = TimelineBuilder.BuildBatteryMiss(null, null, Runner("R3", speed, speed), pitcher, catcher, c, field);

        var runnerLeg = tl.Runners.Single(r => r.Label == "走三");
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.True(throwSeg.T1 >= runnerLeg.T1, $"球({throwSeg.T1:F2})が走者({runnerLeg.T1:F2})より先に本塁へ着く");
    }

    private static (BaserunningCoefficients C, FieldGeometry Field, Player Catcher, Player Pitcher) BatteryMissCast(int arm = 50)
        => (new BaserunningCoefficients(), new FieldGeometry(),
            new Player { Position = FieldPosition.Catcher, ArmStrength = arm, Fielding = 50 },
            new Player { Position = FieldPosition.Pitcher, Speed = 50 });

    [Fact]
    public void BatteryMissTimeline_SecondRunner_CatcherThrowsToThirdAfterRunnerArrives_ThenReturnsToPitcher()
    {
        // issue #1769: 走者二塁（三塁は空き）の暴投で、捕手は走者の向かう三塁へ投げる（受け手は三塁手）。
        var (c, field, catcher, pitcher) = BatteryMissCast();
        var second = Runner("R2", speed: 30, baserunning: 30);

        var tl = TimelineBuilder.BuildBatteryMiss(null, second, null, pitcher, catcher, c, field);

        var leg = Assert.Single(tl.Runners);
        var toThird = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw && b.ToRole == FieldPosition.ThirdBase);
        Assert.Equal(FieldPosition.Catcher, toThird.FromRole);
        Assert.Equal("third", toThird.ToBase);
        Assert.True(Near(toThird.To, new TimelinePoint(field.ThirdBase.X, field.ThirdBase.Z)));
        Assert.True(toThird.T1 > leg.T1, "走者はセーフ＝送球は走者の到着より後に着く");
        // 球が飛ぶ時間は物理どおり（距離÷捕手の送球の速さ）。遅れは投げ始めで取る（山なりにしない・#1748）。
        var dist = System.Math.Sqrt(System.Math.Pow(toThird.To.X - toThird.From.X, 2) + System.Math.Pow(toThird.To.Z - toThird.From.Z, 2));
        Assert.Equal(dist / catcher.ToFielder(c.AbilityEffect).ThrowSpeedMps, toThird.T1 - toThird.T0, 3);
        // 三塁手が三塁に入っている。
        var cover = Assert.Single(tl.Moves, m => m.Role == FieldPosition.ThirdBase);
        Assert.Equal(FielderTask.CoverBase, cover.Task);
        Assert.True(Near(cover.To, toThird.To));
        // 三塁手が受けたあと、プレーが止まってから投手へ返す。走者が走っている間は投手へ返さない。
        var back = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw && b.ToRole == FieldPosition.Pitcher);
        Assert.Equal(FieldPosition.ThirdBase, back.FromRole);
        Assert.True(Near(back.To, new TimelinePoint(0, 18.44)));
        Assert.True(back.T0 >= toThird.T1, "三塁手が受ける前に返している");
        Assert.True(back.T0 >= leg.T1, "走者が走っている間に投手へ返している");
        Assert.DoesNotContain(tl.Moves, m => m.Role == FieldPosition.Pitcher);
    }

    [Fact]
    public void BatteryMissTimeline_FirstRunnerOnly_CatcherThrowsToSecondTheShortstopCovers()
    {
        var (c, field, catcher, pitcher) = BatteryMissCast();
        var first = Runner("R1", speed: 30, baserunning: 30);

        var tl = TimelineBuilder.BuildBatteryMiss(first, null, null, pitcher, catcher, c, field);

        var leg = Assert.Single(tl.Runners);
        var toSecond = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "second");
        Assert.Equal(FieldPosition.Shortstop, toSecond.ToRole);
        Assert.True(toSecond.T1 > leg.T1);
        Assert.Contains(tl.Moves, m => m.Role == FieldPosition.Shortstop && m.Task == FielderTask.CoverBase);
        var back = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw && b.ToRole == FieldPosition.Pitcher);
        Assert.Equal(FieldPosition.Shortstop, back.FromRole);
        Assert.True(back.T0 >= leg.T1);
    }

    [Fact]
    public void BatteryMissTimeline_FirstAndSecond_LeadRunnerDecidesTheThrowAndReturnWaitsForEveryRunner()
    {
        var (c, field, catcher, pitcher) = BatteryMissCast();
        var first = Runner("R1", speed: 30, baserunning: 30);
        var second = Runner("R2", speed: 99, baserunning: 99);

        var tl = TimelineBuilder.BuildBatteryMiss(first, second, null, pitcher, catcher, c, field);

        // 先頭は二塁走者（三塁へ向かう）。一塁走者のために二塁へは投げない。
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "second");
        var lastStop = tl.Runners.Max(r => r.T1);
        var back = tl.Ball.Last(b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(FieldPosition.Pitcher, back.ToRole);
        Assert.True(back.T0 >= lastStop, "全走者が止まる前に投手へ返している");
    }

    /// <summary>球を拾うのも投げるのも遅い捕手（足・守備・肩が最低）。走者の足が速いと「確実にセーフ」になる。</summary>
    private static Player SlowCatcher() =>
        new() { Position = FieldPosition.Catcher, ArmStrength = 0, Fielding = 1, Speed = 1 };

    [Fact]
    public void BatteryMissTimeline_SurelySafe_CatcherHoldsTheBallUntilEveryRunnerStops()
    {
        // 確実にセーフ（物理どおりに投げても走者の到着より0.5秒以上あとにしか届かない）＝投げずに持つ。
        var (c, field, _, pitcher) = BatteryMissCast();
        var first = Runner("R1", speed: 99, baserunning: 99);

        var tl = TimelineBuilder.BuildBatteryMiss(first, null, null, pitcher, SlowCatcher(), c, field);

        var leg = Assert.Single(tl.Runners);
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToRole != FieldPosition.Pitcher);
        Assert.DoesNotContain(tl.Moves, m => m.Role == FieldPosition.Shortstop || m.Role == FieldPosition.SecondBase);
        var hold = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry);
        Assert.Equal(FieldPosition.Catcher, hold.FromRole);
        Assert.Equal(FieldPosition.Catcher, hold.ToRole);
        var back = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(FieldPosition.Catcher, back.FromRole);
        Assert.Equal(FieldPosition.Pitcher, back.ToRole);
        Assert.True(back.T0 >= leg.T1, "走者が走っている間に投手へ返している");
        Assert.Equal(back.T0, hold.T1, 6);
    }

    [Fact]
    public void BatteryMissTimeline_ThrowOrHoldSplitsOnTheSureSafeThreshold()
    {
        // 同じ捕手・同じ場面で走者の足だけを変えると「投げる」から「持つ」へ切り替わる。
        var (c, field, _, pitcher) = BatteryMissCast();
        var slow = TimelineBuilder.BuildBatteryMiss(Runner("遅", 20, 20), null, null, pitcher, SlowCatcher(), c, field);
        var fast = TimelineBuilder.BuildBatteryMiss(Runner("速", 99, 99), null, null, pitcher, SlowCatcher(), c, field);

        Assert.Contains(slow.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToRole == FieldPosition.Shortstop);
        Assert.DoesNotContain(fast.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToRole == FieldPosition.Shortstop);
    }

    [Fact]
    public void BatteryMissTimeline_OnlyFirstOccupied_OnlyOneLegNoScoreCaption()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 50 };
        var pitcher = new Player { Position = FieldPosition.Pitcher, Speed = 50 };
        var first = Runner("R1");

        var tl = TimelineBuilder.BuildBatteryMiss(first, null, null, pitcher, catcher, c, field);

        var leg = Assert.Single(tl.Runners);
        Assert.Same(first, leg.Runner);
        Assert.True(Near(leg.To, new TimelinePoint(field.SecondBase.X, field.SecondBase.Z)));
        // 三塁走者が居ないので生還キャプションは無い（開始キャプションのみ）。
        Assert.Single(tl.Captions);
    }

    [Fact]
    public void BatteryMissTimeline_ThirdOccupied_ScoresAndCaptionAtArrival()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 50 };
        var pitcher = new Player { Position = FieldPosition.Pitcher, Speed = 50 };
        var third = Runner("R3");

        var tl = TimelineBuilder.BuildBatteryMiss(null, null, third, pitcher, catcher, c, field);

        var leg = Assert.Single(tl.Runners);
        Assert.True(Near(leg.To, new TimelinePoint(0, 0)), "三塁走者が生還していない");
        Assert.Contains(tl.Captions, cap => cap.T == leg.T1);
    }

    [Fact]
    public void BatteryMissTimeline_ConsumesNoRandomSource()
    {
        // BuildBatteryMiss は IRandomSource を一切受け取らない（シグネチャで乱数不使用を固定する）。
        var method = typeof(TimelineBuilder).GetMethod(nameof(TimelineBuilder.BuildBatteryMiss));
        Assert.NotNull(method);
        Assert.DoesNotContain(method!.GetParameters(), p => typeof(IRandomSource).IsAssignableFrom(p.ParameterType));
    }

    // --- 振り逃げタイムライン（design-14 P1-2, issue #488） ---

    [Fact]
    public void DropThirdStrikeTimeline_BatterReachesFirstSafely()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var batter = new Player { Name = "打者", Speed = 60 };
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 50, Fielding = 50 };

        var tl = TimelineBuilder.BuildDropThirdStrike(batter, catcher, c, field);

        var leg = Assert.Single(tl.Runners);
        Assert.Equal("打", leg.Label);
        Assert.Same(batter, leg.Runner);
        Assert.False(leg.OutAtEnd);
        Assert.True(Near(leg.To, new TimelinePoint(field.FirstBase.X, field.FirstBase.Z)), "打者走者の到達先が一塁でない");
        // セーフは際どさを未評価のため判定オーバーレイは積まない（盗塁と同じ表示条件, Issue #59）。
        Assert.Empty(tl.Judgements);
        Assert.True(tl.ResolvedAt <= tl.Duration);
    }

    [Fact]
    public void DropThirdStrikeTimeline_HasCatcherFieldBallAndThrowToFirst()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var batter = new Player { Name = "打者", Speed = 60 };
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 50, Fielding = 50 };

        var tl = TimelineBuilder.BuildDropThirdStrike(batter, catcher, c, field);

        Assert.Equal(2, tl.Ball.Count);
        Assert.Equal(BallSegmentKind.Roll, tl.Ball[0].Kind);
        var throwSeg = tl.Ball[1];
        Assert.Equal(BallSegmentKind.Throw, throwSeg.Kind);
        Assert.Equal(FieldPosition.Catcher, throwSeg.FromRole);
        Assert.Equal(FieldPosition.FirstBase, throwSeg.ToRole);
        Assert.Equal("first", throwSeg.ToBase);
        Assert.True(Near(throwSeg.To, new TimelinePoint(field.FirstBase.X, field.FirstBase.Z)), "送球先が一塁でない");

        Assert.Contains(tl.Moves, m => m.Role == FieldPosition.Catcher && m.Task == FielderTask.FieldBall);
        Assert.Contains(tl.Moves, m => m.Role == FieldPosition.FirstBase && m.Task == FielderTask.CoverBase);
    }

    [Fact]
    public void DropThirdStrikeTimeline_ThrowNeverArrivesBeforeRunner_EvenWithSlowBatterStrongArmCatcher()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var batter = new Player { Name = "鈍足打者", Speed = 20 }; // 出塁は確定済み＝矛盾ガードで絵を守る
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 95, Fielding = 95 };

        var tl = TimelineBuilder.BuildDropThirdStrike(batter, catcher, c, field);
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        var leg = Assert.Single(tl.Runners);
        Assert.True(leg.T1 <= throwSeg.T1, "セーフなのに走者が送球より後に一塁へ着いている");
    }

    /// <summary>issue #1142: 後逸した振り逃げでは走者も1つ進む（暴投・捕逸と同じ）。三塁走者は本塁へ還る絵になる。</summary>
    [Fact]
    public void DropThirdStrikeTimeline_RunnersAdvanceOneBase_ThirdRunnerScores()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var batter = new Player { Name = "打者", Speed = 60 };
        var r1 = new Player { Name = "一走", Speed = 55 };
        var r2 = new Player { Name = "二走", Speed = 55 };
        var r3 = new Player { Name = "三走", Speed = 55 };
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 50, Fielding = 50 };

        var tl = TimelineBuilder.BuildDropThirdStrike(batter, catcher, c, field, r1, r2, r3);

        Assert.Equal(4, tl.Runners.Count);
        var leg3 = tl.Runners.Single(l => ReferenceEquals(l.Runner, r3));
        Assert.True(Near(leg3.To, new TimelinePoint(0, 0)), "三塁走者が本塁へ向かっていない");
        Assert.False(leg3.OutAtEnd);
        var leg2 = tl.Runners.Single(l => ReferenceEquals(l.Runner, r2));
        Assert.True(Near(leg2.To, new TimelinePoint(field.ThirdBase.X, field.ThirdBase.Z)), "二塁走者が三塁へ向かっていない");
        var leg1 = tl.Runners.Single(l => ReferenceEquals(l.Runner, r1));
        Assert.True(Near(leg1.To, new TimelinePoint(field.SecondBase.X, field.SecondBase.Z)), "一塁走者が二塁へ向かっていない");
        Assert.Contains(tl.Captions, cap => cap.Text == "生還！");
        Assert.True(tl.ResolvedAt >= leg3.T1);
    }

    [Theory]
    [InlineData(40, 50)]
    [InlineData(60, 50)]
    [InlineData(80, 50)]
    [InlineData(60, 95)]
    [InlineData(80, 20)]
    public void DropThirdStrikeTimeline_CatcherThrowsRightAfterPickup_WaitIsInTheChaseNotTheHold(int batterSpeed, int catcherAbility)
    {
        // issue #972: 出塁の絵に合わせる待ちを「拾ってから球を持ったまま止まる」時間にしない。
        // 拾い（捕手の追いかけが終わる時刻）から送球開始までは持ち替え秒（PopTransferSeconds×能力補正）だけ。
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var batter = new Player { Name = "打者", Speed = batterSpeed };
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = catcherAbility, Fielding = catcherAbility };

        var tl = TimelineBuilder.BuildDropThirdStrike(batter, catcher, c, field);

        var chase = tl.Moves.Single(m => m.Role == FieldPosition.Catcher && m.Task == FielderTask.FieldBall);
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        var transfer = c.PopTransferSeconds * catcher.ToFielder(c.AbilityEffect).TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);
        Assert.InRange(throwSeg.T0 - chase.T1, transfer - 1e-6, transfer + 1e-6);
        // 球は遠くへ転がる（拾いに手間取る絵）
        Assert.True(Distance(tl.Ball[0].From, tl.Ball[0].To) >= 6.0, "落球が近すぎる");
    }

    private static double Distance(TimelinePoint a, TimelinePoint b)
        => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    [Fact]
    public void DropThirdStrikeTimeline_ConsumesNoRandomSource()
    {
        // BuildDropThirdStrike は IRandomSource を一切受け取らない（シグネチャで乱数不使用を固定する）。
        var method = typeof(TimelineBuilder).GetMethod(nameof(TimelineBuilder.BuildDropThirdStrike));
        Assert.NotNull(method);
        Assert.DoesNotContain(method!.GetParameters(), p => typeof(IRandomSource).IsAssignableFrom(p.ParameterType));
    }

    // --- バント・スクイズタイムライン（issue #490） ---

    [Fact]
    public void BuntTimeline_PopOut_CatcherCatchesNoThrow_BatterJudgedOut()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment();
        var batter = new Player { Name = "打者", Speed = 50, Bunt = 50 };

        var tl = TimelineBuilder.BuildBunt(
            batter, fielders, BuntResult.PopOut,
            null, null, null, null, null, null, c, field);

        Assert.Contains(tl.Ball, b => b.Kind == BallSegmentKind.Flight);
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Contains(tl.Moves, m => m.Role == FieldPosition.Catcher && m.Task == FielderTask.FieldBall);
        Assert.Contains(tl.Judgements, j => j.Kind == JudgementKind.Out);
        // 打者は一塁方向へ数歩走る（issue #2571）。走者は居ないので打者のレッグだけ。
        Assert.Equal("打", Assert.Single(tl.Runners).Label);
        Assert.True(tl.ResolvedAt <= tl.Duration);
    }

    [Fact]
    public void BuntTimeline_SacrificeSuccess_BatterOutAtFirst_ThrowNeverArrivesAfterBatter()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment();
        var batter = new Player { Name = "打者", Speed = 90, Bunt = 50 }; // 快足でも結果はアウト確定＝矛盾ガード

        var tl = TimelineBuilder.BuildBunt(
            batter, fielders, BuntResult.SacrificeSuccess,
            null, null, null, null, null, null, c, field, fielding: TestFielding(c));

        var leg = Assert.Single(tl.Runners);
        Assert.Equal("打", leg.Label);
        Assert.True(leg.OutAtEnd);
        Assert.True(Near(leg.To, new TimelinePoint(field.FirstBase.X, field.FirstBase.Z)));
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(FieldPosition.Pitcher, throwSeg.FromRole);
        Assert.Equal(FieldPosition.FirstBase, throwSeg.ToRole);
        Assert.True(throwSeg.T1 <= leg.T1, "犠打成功なのに送球が打者より後に一塁へ着いている");
        Assert.Contains(tl.Judgements, j => j.Kind == JudgementKind.Out);
    }

    /// <summary>issue #1659: 一塁はフォース＝送球が一塁に着いた瞬間にアウトの判定とテロップを出す（打者の到達を待たない）。</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(50)]
    [InlineData(90)]
    public void BuntTimeline_SacrificeSuccess_OutJudgementAndCaptionAtThrowArrive(int batterSpeed)
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment();
        var batter = new Player { Name = "打者", Speed = batterSpeed, Bunt = 50 };

        var tl = TimelineBuilder.BuildBunt(
            batter, fielders, BuntResult.SacrificeSuccess,
            null, null, null, null, null, null, c, field, fielding: TestFielding(c));

        var throwArrive = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw).T1;
        var leg = Assert.Single(tl.Runners);
        Assert.True(leg.T1 > throwArrive, "前提: 打者は送球より後に一塁へ着く");
        var judgement = Assert.Single(tl.Judgements, j => j.Kind == JudgementKind.Out);
        Assert.Equal(throwArrive, judgement.T, 9);
        var caption = Assert.Single(tl.Captions, cap => cap.Text.Contains("一塁で刺した"));
        Assert.Equal(throwArrive, caption.T, 9);
        Assert.Equal(throwArrive, tl.ResolvedAt, 9);
    }

    /// <summary>issue #1659: セーフ（内野安打・野選）の判定時刻は従来どおり送球の到達。</summary>
    [Theory]
    [InlineData(BuntResult.InfieldHit)]
    [InlineData(BuntResult.FieldersChoice)]
    public void BuntTimeline_Safe_ResolvedAtStaysAtThrowArrive(BuntResult result)
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment();
        var batter = new Player { Name = "打者", Speed = 50, Bunt = 50 };

        var tl = TimelineBuilder.BuildBunt(
            batter, fielders, result,
            null, null, null, null, null, null, c, field, fielding: TestFielding(c));

        var throwArrive = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw).T1;
        Assert.Equal(throwArrive, tl.ResolvedAt, 9);
        Assert.Equal(throwArrive, Assert.Single(tl.Captions, cap => cap.Text.StartsWith("セーフ")).T, 9);
    }

    /// <summary>issue #1659: セーフティバントの絵は、判定と同じセーフティの走り出し（構えの遅れが小さい）で打者を走らせる。</summary>
    [Fact]
    public void BuntTimeline_SafetyBunt_BatterRunsWithSafetyStart()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment();
        var batter = new Player { Name = "打者", Speed = 50, Bunt = 50 };
        // 内野安打は矛盾ガードで打者側がずれるので、ガードに掛からないアウト側（SacrificeSuccess＝打者は遅い側）で比べる。
        var sac = TimelineBuilder.BuildBunt(
            batter, fielders, BuntResult.SacrificeSuccess,
            null, null, null, null, null, null, c, field, fielding: TestFielding(c), safetyBunt: false);
        var safety = TimelineBuilder.BuildBunt(
            batter, fielders, BuntResult.SacrificeSuccess,
            null, null, null, null, null, null, c, field, fielding: TestFielding(c), safetyBunt: true);

        var expectedDelta = BuntResolver.BatterToFirstSeconds(batter, true, batter.Bats, c, new FieldingCoefficients())
            - BuntResolver.BatterToFirstSeconds(batter, false, batter.Bats, c, new FieldingCoefficients());
        Assert.NotEqual(0.0, expectedDelta);
        var sacArrive = Assert.Single(sac.Runners).T1;
        var safetyArrive = Assert.Single(safety.Runners).T1;
        Assert.Equal(expectedDelta, safetyArrive - sacArrive, 6);
    }

    [Fact]
    public void BuntTimeline_InfieldHit_BatterSafeAtFirst_ThrowNeverArrivesBeforeBatter()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment();
        var batter = new Player { Name = "打者", Speed = 10, Bunt = 90 }; // 鈍足でも結果はセーフ確定＝矛盾ガード

        var tl = TimelineBuilder.BuildBunt(
            batter, fielders, BuntResult.InfieldHit,
            null, null, null, null, null, null, c, field, fielding: TestFielding(c));

        var leg = Assert.Single(tl.Runners);
        Assert.False(leg.OutAtEnd);
        Assert.True(Near(leg.To, new TimelinePoint(field.FirstBase.X, field.FirstBase.Z)));
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        Assert.True(throwSeg.T1 >= leg.T1, "内野安打なのに送球が打者より先に一塁へ着いている");
        // セーフは際どさ未評価のため判定オーバーレイは積まない（他Buildと同じ表示条件, Issue #59）。
        Assert.Empty(tl.Judgements);
    }

    /// <summary>
    /// issue #1089: バント処理の送球は「距離÷バント処理野手の送球速度」で飛ぶ（判定の秒の残りや握り替えの秒を
    /// 飛翔に入れると約1.7秒の山なりになっていた）。送球は処理（転がりの終わり）より後に投げ始める。
    /// </summary>
    [Theory]
    [InlineData(BuntResult.SacrificeSuccess)]
    [InlineData(BuntResult.InfieldHit)]
    [InlineData(BuntResult.ForceOutAtSecond)]
    [InlineData(BuntResult.ForceOutAtThird)]
    [InlineData(BuntResult.ForceOutAtHome)]
    [InlineData(BuntResult.PopOutDoubledOff)]
    public void BuntTimeline_ThrowFlight_IsDistanceOverThrowSpeed(BuntResult result)
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment();
        var batter = new Player { Name = "打者", Speed = 50, Bunt = 50 };

        var tl = TimelineBuilder.BuildBunt(
            batter, fielders, result,
            Runner("R1"), Runner("R2"), Runner("R3"), null, null, null, c, field, fielding: TestFielding(c));

        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        var dist = Math.Sqrt(Math.Pow(throwSeg.To.X - throwSeg.From.X, 2) + Math.Pow(throwSeg.To.Z - throwSeg.From.Z, 2));
        var expected = dist / c.BuntFielderThrowSpeedMps;
        Assert.True(Math.Abs((throwSeg.T1 - throwSeg.T0) - expected) < 1e-9,
            $"{result}: 送球の飛翔 {throwSeg.T1 - throwSeg.T0:F3}s ≠ 距離÷送球速度 {expected:F3}s");
        // 一番遠い二塁送球（約31m）でも約1.04秒。旧実装の一塁送球は約1.67秒だった。
        Assert.True(expected < 1.2, $"{result}: 送球が1.2秒を超えて飛んでいる（{expected:F3}s）");

        // 送球は捕ってから投げる（転がり・小フライの終わり ≤ 投げ始め）。
        var fielded = tl.Ball.Where(b => b.Kind is BallSegmentKind.Roll or BallSegmentKind.Flight).Max(b => b.T1);
        Assert.True(fielded <= throwSeg.T0 + 1e-9, $"{result}: 捕る前（{fielded:F3}s）に投げ始めている（{throwSeg.T0:F3}s）");
    }

    /// <summary>issue #1092: 犠打成功の処理点・処理時刻・送球到達は、判定が渡した fielding（物理レースの結果）
    /// から HomePlayResolver.ResolveThrowPath で一意に決まる＝封殺の各枝（ForceOutAt*）と同じ経路。</summary>
    [Fact]
    public void BuntTimeline_SacrificeSuccess_ThrowArrivalUnchanged_RollAbsorbsSlack()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment();
        var batter = new Player { Name = "打者", Speed = 50, Bunt = 50 };
        var fielding = TestFielding(c);

        var tl = TimelineBuilder.BuildBunt(
            batter, fielders, BuntResult.SacrificeSuccess,
            null, null, null, null, null, null, c, field, fielding: fielding);

        var contactAt = tl.Ball.Single(b => b.Kind == BallSegmentKind.Pitch).T1;
        var throwPath = HomePlayResolver.ResolveThrowPath(fielding.Situation, field.FirstBase, c);
        var throwSeg = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        // 投手が余裕を持ってアウトにするときは、踏み出す分だけ（最大0.35秒）投げるのが遅い。速さは変わらず、打者より0.75秒は先に着く（設計書18 §4.5-54）
        var easy = throwSeg.T1 - (contactAt + throwPath.ArriveAtSeconds);
        Assert.InRange(easy, 0.0, 0.35 + 1e-9);
        Assert.Equal(contactAt + throwPath.ReleaseAtSeconds + easy, throwSeg.T0, 9);
        if (easy > 0) Assert.True(throwSeg.T1 <= tl.Runners.Single(r => r.Label == "打").T1 - 0.75 + 1e-6, "際どいのに投げるのを遅らせている");

        var roll = tl.Ball.Single(b => b.Kind == BallSegmentKind.Roll);
        Assert.Equal(contactAt + fielding.Situation.BallFieldedAtSeconds, roll.T1, 9);
    }

    [Fact]
    public void BuntTimeline_RunnerReferenceChanged_AddsAdvanceLeg()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment();
        var batter = new Player { Name = "打者", Speed = 50, Bunt = 50 };
        var onFirst = Runner("R1");

        // preFirst≠postFirst（一塁が空になった、または打者に置き換わった）＝一塁走者は二塁へ進んだとみなす。
        var tl = TimelineBuilder.BuildBunt(
            batter, fielders, BuntResult.SacrificeSuccess,
            onFirst, null, null, null, null, null, c, field);

        var leg = tl.Runners.Single(r => r.Label == "走1");
        Assert.Same(onFirst, leg.Runner);
        Assert.True(Near(leg.To, new TimelinePoint(field.SecondBase.X, field.SecondBase.Z)));
    }

    [Fact]
    public void BuntTimeline_RunnerReferenceUnchanged_NoAdvanceLeg()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment();
        var batter = new Player { Name = "打者", Speed = 50, Bunt = 50 };
        var onSecond = Runner("R2");

        // preSecond と postSecond が同一参照＝動いていない（PopOutで釘付けの想定）。
        var tl = TimelineBuilder.BuildBunt(
            batter, fielders, BuntResult.PopOut,
            null, onSecond, null, null, onSecond, null, c, field);

        Assert.DoesNotContain(tl.Runners, r => r.Label == "走2");
    }

    [Fact]
    public void BuntTimeline_ThirdRunnerScores_WhenReferenceChanged_SqueezeStyle()
    {
        var c = new BaserunningCoefficients();
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment();
        var batter = new Player { Name = "打者", Speed = 50, Bunt = 50 };
        var onThird = Runner("R3");

        var tl = TimelineBuilder.BuildBunt(
            batter, fielders, BuntResult.InfieldHit,
            null, null, onThird, null, null, null, c, field, isSqueeze: true);

        var leg = tl.Runners.Single(r => r.Label == "走3");
        Assert.Same(onThird, leg.Runner);
        Assert.True(Near(leg.To, new TimelinePoint(0, 0)), "三塁走者が生還していない");
        Assert.Contains(tl.Captions, cap => cap.T == leg.T1);
    }

    [Fact]
    public void BuntTimeline_ConsumesNoRandomSource()
    {
        // BuildBunt は IRandomSource を一切受け取らない（シグネチャで乱数不使用を固定する）。
        var method = typeof(TimelineBuilder).GetMethod(nameof(TimelineBuilder.BuildBunt));
        Assert.NotNull(method);
        Assert.DoesNotContain(method!.GetParameters(), p => typeof(IRandomSource).IsAssignableFrom(p.ParameterType));
    }

    // --- #6 外野安打の返球: 送球が走者を追い越さない（三塁打で送球が先着しない） ---
    [Fact]
    public void OutfieldReturnThrow_ArrivesJustAfterRunner_NotBefore()
    {
        var field = new FieldGeometry();
        var third = new TimelinePoint(field.ThirdBase.X, field.ThirdBase.Z);
        // 深いセンター三塁打（外野へ抜けた低い当たり）。
        var play = OutfieldHit(100) with { Result = BattedBallResult.Triple };
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));
        Assert.DoesNotContain(baseTl.Ball, b => b.Kind == BallSegmentKind.Throw); // 外野安打は元々送球なし

        const double runnerArrive = 13.0; // 打者走者が三塁へ着く時刻
        var tl = TimelineBuilder.AppendOutfieldReturnThrow(baseTl, play, field, "third", runnerArrive);

        double baseArrive = 0;
        foreach (var b in tl.Ball)
            if (b.Kind == BallSegmentKind.Throw && Near(b.To, third)) baseArrive = System.Math.Max(baseArrive, b.T1);

        Assert.True(baseArrive > 0, "三塁への返球が描かれていない（ボールが外野で死ぬ）");
        Assert.True(baseArrive >= runnerArrive, $"返球が走者より先に三塁到達({baseArrive:F2} < {runnerArrive})");
        Assert.True(baseArrive <= runnerArrive + 0.6, $"返球が走者から遅れすぎ({baseArrive:F2})");
        Assert.True(tl.Duration >= baseArrive, "Duration が返球到達より短い");
        foreach (var b in tl.Ball) Assert.True(b.T1 <= tl.Duration + 1e-6);
    }

    // --- #136: 中継のボール経由点と中継野手(カットオフ)の立ち位置が一致すること ---
    // （不一致だと「野手のいない無人のフィールドにボールが落ちる」表示になる回帰バグ）

    [Fact]
    public void OutfieldReturnThrow_CutoffWaypoint_MatchesCutoffFielderPosition()
    {
        var field = new FieldGeometry();
        var play = OutfieldHit(100) with { Result = BattedBallResult.Triple }; // 深い当たり＝中継が入る
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        // カットオフ役は「中継点へ出る」動きと「決着後に定位置へ戻る」動きの2つを持ちうる（#2）。
        // 中継点への往路（T0が早い方）を中継野手の立ち位置として検証する。
        var tl = TimelineBuilder.AppendOutfieldReturnThrow(baseTl, play, field, "third", runnerArriveAnchor: 13.0);
        // 三塁へ返す連鎖は中継野手を送球線上へ引き直すので、立ち位置は連鎖を積んだ後のタイムラインから読む。
        var cutoffMove = tl.Moves.Where(m => m.Task == FielderTask.Cutoff).OrderBy(m => m.T0).First();

        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        Assert.Equal(2, throws.Count); // 外野→カット→三塁
        Assert.True(Near(throws[0].To, cutoffMove.To), "ボールの中継点が中継野手の立ち位置と一致しない");
        Assert.True(Near(throws[1].From, cutoffMove.To), "2本目送球の起点が中継野手の立ち位置と一致しない");
    }

    // --- issue #526: 絵の中継も肩で決まる（判定と同じ純関数 HomePlayResolver.NeedsRelay を通る）---
    // 旧実装はここに 60m 固定の複製（RelayThresholdM）を持っていたため、判定が肩連動になると
    // 「強肩なのに絵だけカットマンが入る」食い違いが必ず起きる。絵は送球セグメントの本数で決まる
    // （1本＝直接返球／2本＝中継）ので、そのまま本数で固定する。

    /// <summary>同じ距離・同じ打球で、強肩の外野手は絵でもカットマンを挟まない（issue #526 完了条件・
    /// issue #1862案B の距離減衰係数0.010で再計測）。</summary>
    [Fact]
    public void OutfieldReturnThrow_StrongArm_DrawsNoCutoff_AtTheSameDistance()
    {
        var field = new FieldGeometry();
        // 距離は**送球先の塁まで**で測る（表示側は処理点→リード塁）。二塁から 75m 奥で処理する
        // ＝Arm50 の分岐（約71m）より遠く、Arm80 の分岐（約78m）より近い距離になる。
        int ThrowCount(double throwSpeedMps)
        {
            var play = FieldingPlayFixtures.OutfieldHit(
                FieldPosition.CenterField, landingX: 0, landingZ: field.SecondBase.Z + 75.0,
                fieldedAtSeconds: 3.2, result: BattedBallResult.Single, throughInfield: true,
                throwSpeedMps: throwSpeedMps);
            var baseTl = TimelineBuilder.BuildBattedBall(
                play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));
            var tl = TimelineBuilder.AppendOutfieldReturnThrow(
                baseTl, play, field, "second", runnerArriveAnchor: 9.0);
            return tl.Ball.Count(b => b.Kind == BallSegmentKind.Throw);
        }

        // Arm50=31.94 / Arm80=36.11（FielderAttributes.ThrowSpeedMps＝(90+Arm×0.5)/3.6）
        Assert.Equal(2, ThrowCount(31.94));   // 平均肩は中継（外野→カット→塁）
        Assert.Equal(1, ThrowCount(36.11));   // 強肩は直接返球＝カットマンが入らない
    }

    /// <summary>絵の中継しきい値が判定の純関数と一致する（複製が復活したら落ちる）。
    /// issue #1862案B の距離減衰係数0.010で再計測。</summary>
    [Theory]
    [InlineData(31.94, 68.0, 1)]    // 平均肩・分岐(約71m)内 → 直接
    [InlineData(31.94, 75.0, 2)]    // 平均肩・分岐外 → 中継
    [InlineData(36.11, 75.0, 1)]    // 強肩・分岐(約78m)内 → 直接
    [InlineData(36.11, 85.0, 2)]   // 強肩でも十分遠ければ中継（中継は消滅していない）
    public void OutfieldReturnThrow_RelayDecision_MatchesTheJudgementFunction(
        double throwSpeedMps, double distanceM, int expectedThrows)
    {
        var field = new FieldGeometry();
        // distanceM は**二塁までの**距離（表示側は処理点→リード塁で測るため）
        var play = FieldingPlayFixtures.OutfieldHit(
            FieldPosition.CenterField, landingX: 0, landingZ: field.SecondBase.Z + distanceM,
            fieldedAtSeconds: 3.2, result: BattedBallResult.Single, throughInfield: true,
            throwSpeedMps: throwSpeedMps);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var tl = TimelineBuilder.AppendOutfieldReturnThrow(
            baseTl, play, field, "second", runnerArriveAnchor: 9.0);

        Assert.Equal(expectedThrows, tl.Ball.Count(b => b.Kind == BallSegmentKind.Throw));
        // 判定側の純関数と同じ答えであること（絵と判定が同じ式で動く＝複製が無い）
        var needsRelay = KokoSim.Engine.Match.Game.HomePlayResolver.NeedsRelay(
            distanceM, throwSpeedMps, new KokoSim.Engine.Match.Game.BaserunningCoefficients());
        Assert.Equal(needsRelay, expectedThrows == 2);
    }

    // ═══ Issue #301: 打球の回収点(FieldedX/Z・FieldedAtSeconds)を表示の単一ソースにする ═══

    /// <summary>外野へ抜けた飛球の安打。着地点(90m)から回収点(102m)まで転がってから回収される。</summary>
    private static FieldingPlay FlyHitWithRoll()
        => FieldingPlayFixtures.OutfieldHit(
            FieldPosition.CenterField, landingX: 0, landingZ: 90.0,
            fieldedAtSeconds: 5.1,               // 着地(3.4s)より後＝転がっている区間がある
            fieldedZ: 102.0,                     // 着地後に12m転がった先で回収
            result: BattedBallResult.Double,
            hangTimeSeconds: 3.4, apexHeightM: 18.0, isFly: true,
            throwSpeedMps: 33.0, fielding: 55);

    /// <summary>#301②: 外野飛球の安打は着地点で静止せず、回収点まで転がる区間を持つ。</summary>
    [Fact]
    public void OutfieldFlyHit_BallRollsFromLandingToFieldedPoint()
    {
        var field = new FieldGeometry();
        var play = FlyHitWithRoll();
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var flight = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Flight);
        var roll = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Roll);

        // 転がりは着地点から始まり、エンジンの回収点で終わる（表示側で独自の転がりを発明しない）。
        Assert.Equal(play.LandingX, roll.From.X, 6);
        Assert.Equal(play.LandingZ, roll.From.Z, 6);
        Assert.Equal(play.FieldedX!.Value, roll.To.X, 6);
        Assert.Equal(play.FieldedZ!.Value, roll.To.Z, 6);
        // 時刻も着地→回収でエンジンの値どおり、かつ放物線と連続。
        Assert.Equal(flight.T1, roll.T0, 6);
        Assert.Equal(TimelineBuilder.ContactAt + play.HangTimeSeconds, roll.T0, 6);
        Assert.Equal(TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value, roll.T1, 6);
    }

    /// <summary>#301②: 空中捕球（回収点＝着地点）では転がり区間を足さない（従来の絵のまま）。</summary>
    [Fact]
    public void CaughtFly_HasNoRollSegment()
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.CaughtFly(FieldPosition.CenterField);
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        Assert.Contains(tl.Ball, b => b.Kind == BallSegmentKind.Flight);
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Roll);
    }

    /// <summary>
    /// #315: 回収点を持たない打球（空中捕球・本塁打＝リゾルバが FieldedX/Z を書かない経路）でも、
    /// 処理点は**着地点**へフォールバックする。
    ///
    /// 回収点が非nullable だった頃は未設定＝(0,0)＝本塁で、この打球は「センターが本塁へ突っ込み、
    /// ボールも本塁で終わる」絵になっていた。既定値がドメイン上ありうる座標だったせいで、
    /// 型でも実行時でも検出されずテストだけが緑で通っていた形（Issue #301 が生き残った原因）。
    /// </summary>
    [Fact]
    public void PlayWithoutFieldPoint_FallsBackToLanding_NotHomePlate()
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.CaughtFly(FieldPosition.CenterField, landingZ: 88.0);
        Assert.Null(play.FieldedX); // 前提: この経路は回収点を書かない（書いてしまうと検査にならない）
        Assert.Null(play.FieldedZ);

        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        // ボールの放物線は着地点で終わる（本塁 Z=0 へ戻らない）。
        var flight = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Flight);
        Assert.Equal(play.LandingX, flight.To.X, 6);
        Assert.Equal(play.LandingZ, flight.To.Z, 6);

        // 捕球者も着地点へ向かう（本塁へ突っ込まない）。
        var leg = Assert.Single(
            tl.Moves, m => m.Role == FieldPosition.CenterField && m.Task == FielderTask.FieldBall);
        Assert.Equal(play.LandingX, leg.To.X, 6);
        Assert.Equal(play.LandingZ, leg.To.Z, 6);
    }

    /// <summary>時刻 t のボール位置（再生器と同じ「セグメント間は最後の位置で保持」規則）。</summary>
    private static TimelinePoint BallAt(PlayTimeline tl, double t)
    {
        TimelinePoint held = new(0, 0);
        foreach (var s in tl.Ball)
        {
            if (t < s.T0) return held;
            var u = System.Math.Min(1.0, (t - s.T0) / System.Math.Max(1e-9, s.T1 - s.T0));
            var at = new TimelinePoint(s.From.X + (s.To.X - s.From.X) * u, s.From.Z + (s.To.Z - s.From.Z) * u);
            if (t <= s.T1) return at;
            held = new TimelinePoint(s.To.X, s.To.Z);
        }
        return held;
    }

    /// <summary>時刻 t の野手位置（再生器 PlaybackEvaluator.FielderAt と同じ線形累積・T1以降は保持）。</summary>
    private static TimelinePoint FielderAt(PlayTimeline tl, FieldPosition role, TimelinePoint start, double t)
    {
        var pos = start;
        foreach (var m in tl.Moves)
        {
            if (m.Role != role) continue;
            if (t <= m.T0) break;
            var u = System.Math.Min(1.0, (t - m.T0) / System.Math.Max(1e-9, m.T1 - m.T0));
            pos = new TimelinePoint(pos.X + (m.To.X - pos.X) * u, pos.Z + (m.To.Z - pos.Z) * u);
        }
        return pos;
    }

    /// <summary>
    /// #301①: 回収した野手は回収時刻までにボールへ到達している（＝ボールを持っているはずの時刻に
    /// 野手とボールの座標が一致する）。修正前は野手の移動が「反応0.35s＋距離÷走力」の別計算で、
    /// 回収時刻に間に合わず「誰も触っていないのにボールが動き出す」絵になっていた。
    /// </summary>
    [Fact]
    public void RetrievingFielder_ReachesBallByFieldedTime_AndSharesCoordinates()
    {
        var field = new FieldGeometry();
        var play = FlyHitWithRoll();
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var fieldedAt = TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value;
        var role = play.FielderRole!.Value;

        // 実捕球者の移動レッグは回収点で終わり、回収時刻までに着く。
        var legs = tl.Moves.Where(m => m.Role == role && m.Task == FielderTask.FieldBall).ToList();
        var leg = Assert.Single(legs);
        Assert.Equal(play.FieldedX!.Value, leg.To.X, 6);
        Assert.Equal(play.FieldedZ!.Value, leg.To.Z, 6);
        Assert.True(leg.T1 <= fieldedAt + 1e-6, $"回収時刻({fieldedAt:F2})に野手が間に合っていない(到達{leg.T1:F2})");

        // 回収時刻のボールと野手が同じ場所にいる。
        var startPos = field.StandardAlignment().Single(f => f.Position == role) is { } f0
            ? new TimelinePoint(f0.Location.X, f0.Location.Z) : new TimelinePoint(0, 0);
        var ball = BallAt(tl, fieldedAt);
        var fielder = FielderAt(tl, role, startPos, fieldedAt);
        Assert.True(System.Math.Abs(ball.X - fielder.X) < 0.5 && System.Math.Abs(ball.Z - fielder.Z) < 0.5,
            $"回収時刻にボール({ball.X:F1},{ball.Z:F1})と野手({fielder.X:F1},{fielder.Z:F1})の座標が一致しない");
    }

    /// <summary>
    /// #301①: 返球の開始時刻 ≧ その野手のボール到達時刻（＝誰も触っていないのに返球が始まらない）。
    /// 全シードの全打球タイムラインで成り立つ不変条件として検証する。
    /// </summary>
    [Fact]
    public void ThrowNeverStartsBeforeRetrievingFielderReachesBall()
    {
        var field = new FieldGeometry();
        var checkedAny = 0;
        for (ulong s = 0; s < 12; s++)   // 1試合に多数の送球があるので少数シードで十分
        {
            var r = CapturedGame(s);
            foreach (var e in r.Log)
            {
                if (e.Timeline is null) continue;
                var tl = RunningCatchThrows.Apply(e.Timeline);   // 下がりながら捕った後の運びは、絵の仕上げで投げ始めまでに止める（issue #3651）
                var firstThrow = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).OrderBy(b => b.T0).FirstOrDefault();
                if (firstThrow is null) continue;

                // 実捕球者の「ボールへ向かう」レッグ（あれば）の到達時刻。無ければ定位置直撃で0距離。
                var ballLeg = tl.Moves.Where(m => m.Task == FielderTask.FieldBall).OrderBy(m => m.T1).LastOrDefault();
                if (ballLeg is null) continue;

                Assert.True(firstThrow.T0 >= ballLeg.T1 - 1e-6,
                    $"seed={s}: 野手到達({ballLeg.T1:F3})より前に返球が開始({firstThrow.T0:F3})");
                checkedAny++;
            }
        }
        Assert.True(checkedAny > 0, "送球を含むタイムラインが検査対象に無い");
    }

    /// <summary>
    /// #298-2/#301③: バックホーム送球が距離に応じた時間をかける（0.30秒固定下限で200〜370m/sにならない）。
    /// 描かれた各送球レッグの速度が、処理野手の肩から見て妥当な上限を超えないことを検証する。
    /// </summary>
    [Theory]
    [InlineData(45.0)]   // 浅い＝直接返球
    [InlineData(75.0)]   // 深い＝中継
    [InlineData(110.0)]  // 最深部＝中継（従来ここが 0.30 秒で本塁到達＝370m/s になっていた）
    public void BackHomeThrow_SpeedStaysPhysical_RegardlessOfRunnerAnchor(double landingZ)
    {
        var field = new FieldGeometry();
        var play = OutfieldHit(landingZ) with { FieldedX = 0, FieldedZ = landingZ };
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        // 走者アンカーを極端に早く（＝処理直後）置いても、送球が光速にならないこと。
        var tl = TimelineBuilder.AppendBackHomeThrows(
            baseTl, play, field, homeArriveAnchor: TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value + 0.05, runnerOut: true);

        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        Assert.NotEmpty(throws);
        // 1本目は処理野手の肩、2本目（中継）は中継送球速度（BaserunningCoefficients.RelayThrowSpeedMps=32）。
        var cap = System.Math.Max(play.FielderThrowSpeedMps!.Value, 32.0);
        foreach (var t in throws)
        {
            var dist = System.Math.Sqrt(
                System.Math.Pow(t.To.X - t.From.X, 2) + System.Math.Pow(t.To.Z - t.From.Z, 2));
            var dur = t.T1 - t.T0;
            Assert.True(dur > 0, "送球区間の所要が0以下");
            var speed = dist / dur;
            Assert.True(speed <= cap + 1e-6,
                $"送球が上限({cap}m/s)を超えている: {speed:F1}m/s（{dist:F1}m を {dur:F2}s）");
        }
    }

    /// <summary>
    /// #298-2 完了条件: 実試合の全打球タイムラインで、どの送球セグメントも
    /// <c>Distance / (T1 - T0)</c> が上限を超えない。修正前はバックホームだけ距離項が無く、
    /// 外野深部（80〜110m）から 0.30 秒で本塁到達＝200〜370 m/s の絵になっていた。
    /// </summary>
    [Fact]
    public void AllThrowSegments_StayUnderPhysicalSpeedCap_AcrossGames()
    {
        const double capMps = 40.0;  // 高校生の肩（〜35m/s）＋中継の余裕。バグ時は 200〜370m/s
        var worst = 0.0;
        var checkedAny = 0;
        for (ulong s = 0; s < 20; s++)
        {
            foreach (var tl in CapturedGame(s).Log.Select(e => e.Timeline).Where(t => t is not null)!)
            {
                foreach (var t in tl!.Ball.Where(b => b.Kind == BallSegmentKind.Throw))
                {
                    var dist = System.Math.Sqrt(
                        System.Math.Pow(t.To.X - t.From.X, 2) + System.Math.Pow(t.To.Z - t.From.Z, 2));
                    var dur = t.T1 - t.T0;
                    Assert.True(dur > 0, $"seed={s}: 送球区間の所要が0以下");
                    var speed = dist / dur;
                    if (speed > worst) worst = speed;
                    Assert.True(speed <= capMps,
                        $"seed={s}: 送球が上限({capMps}m/s)を超えた {speed:F1}m/s（{dist:F1}m を {dur:F2}s）");
                    checkedAny++;
                }
            }
        }
        Assert.True(checkedAny > 0, "送球セグメントが検査対象に無い");
    }

    /// <summary>#301③: 送球速度が処理野手の肩に連動する（肩が強いほど早く着く）。</summary>
    [Fact]
    public void BackHomeThrow_StrongerArmArrivesEarlier()
    {
        var field = new FieldGeometry();
        double ArriveWithArm(double arm)
        {
            var play = OutfieldHit(85.0) with { FieldedX = 0, FieldedZ = 85.0, FielderThrowSpeedMps = arm };
            var baseTl = TimelineBuilder.BuildBattedBall(
                play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
            // アンカーは遅く（＝ガードが効かない）置いて、物理だけを比較する。
            var tl = TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, homeArriveAnchor: 0.0, runnerOut: true);
            return tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).Max(b => b.T1);
        }

        var weak = ArriveWithArm(26.0);
        var strong = ArriveWithArm(40.0);
        Assert.True(strong < weak - 0.1, $"肩が絵に反映されていない（弱肩{weak:F2}s / 強肩{strong:F2}s）");
    }

    /// <summary>この打球のバックホーム送球が物理的に本塁へ着ける最速時刻[s]（「間」ゼロで飛ばしきった値）。</summary>
    private static double EarliestBackHomeArrive(PlayTimeline baseTl, FieldingPlay play, FieldGeometry field)
        => TimelineBuilder
            .AppendBackHomeThrows(baseTl, play, field, homeArriveAnchor: 0.0, runnerOut: true)
            .Ball.Where(b => b.Kind == BallSegmentKind.Throw).Max(b => b.T1);

    /// <summary>
    /// #301③ 絶対条件: 絵が判定と矛盾しない。判定と同じくタッチ完了（送球の到着＋タッチ秒・issue #1870 案C）で見て、
    /// セーフ確定ならタッチは走者より後に済み、アウト確定なら走者より先（同時まで）に済む。物理的に到達可能なアンカー範囲で検証する
    /// （到達不能なケースは <see cref="BackHomeThrow_PhysicallyImpossibleOut_KeepsPhysicalSpeed"/>）。
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BackHomeThrow_NeverContradictsVerdict(bool runnerOut)
    {
        var field = new FieldGeometry();
        var play = OutfieldHit(70.0) with { FieldedX = 0, FieldedZ = 70.0 };
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        // 物理到達がアンカーの前後どちらに来ても矛盾しないことを、広い範囲のアンカーで確認する。
        var tag = new BaserunningCoefficients().HomeTagSeconds;
        var floor = EarliestBackHomeArrive(baseTl, play, field) + tag;   // タッチが最速で済む時刻
        for (var anchor = floor; anchor <= floor + 8.0; anchor += 0.5)
        {
            var tl = TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, anchor, runnerOut);
            var tagDone = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).Max(b => b.T1) + tag;
            if (runnerOut)
                Assert.True(tagDone <= anchor + 1e-6, $"アウト確定なのにタッチが走者({anchor:F2})より遅い({tagDone:F2})");
            else
                Assert.True(tagDone >= anchor - 1e-6, $"セーフ確定なのにタッチが走者({anchor:F2})より先に済む({tagDone:F2})");
        }
    }

    /// <summary>
    /// #301③ の残余ケース: 走者の表示到達が送球の物理最速より早いとき（本塁レースはロジスティック抽選
    /// なので物理と逆に出ることがある）、矛盾は原理的に消せない。そのとき**送球を瞬間移動させない**
    /// ＝物理最速のまま描くことを固定する（ボールを光速で飛ばして絵を合わせる方が悪い）。
    /// </summary>
    [Fact]
    public void BackHomeThrow_PhysicallyImpossibleOut_KeepsPhysicalSpeed()
    {
        var field = new FieldGeometry();
        var play = OutfieldHit(70.0) with { FieldedX = 0, FieldedZ = 70.0 };
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var floor = EarliestBackHomeArrive(baseTl, play, field);

        // 到達不能なアンカー（物理最速より前）でも、送球は物理最速で止まる＝それより前へ詰めない。
        var tl = TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, floor - 2.0, runnerOut: true);
        var arrive = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).Max(b => b.T1);
        Assert.Equal(floor, arrive, 6);

        // 送球速度も肩の範囲に収まっている（ガードのために光速化していない）。
        var arm = play.FielderThrowSpeedMps!.Value;
        foreach (var t in tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw))
        {
            var dist = System.Math.Sqrt(
                System.Math.Pow(t.To.X - t.From.X, 2) + System.Math.Pow(t.To.Z - t.From.Z, 2));
            Assert.True(dist / (t.T1 - t.T0) <= arm * 1.2 + 1e-6, "ガードのために送球が光速化している");
        }
    }

    // ═══ Issue #298-1: 走者なしでは投手が本塁バックアップへ走らない ═══

    [Theory]
    [InlineData(BallZone.InfieldLeft)]
    [InlineData(BallZone.OutfieldLeft)]
    [InlineData(BallZone.OutfieldCenter)]
    [InlineData(BallZone.OutfieldRight)]
    public void FormationTable_PitcherHoldsWhenNoRunners_BacksUpHomeWhenRunnersOn(BallZone zone)
    {
        FormationAssignment Pitcher(bool runnersOn)
            => FormationTable.Default.Lookup(zone, runnersOn)!.Assignments
                .Single(a => a.Position == FieldPosition.Pitcher);

        // 走者なし: その場待機（本塁への送球がありえないので動かない）。
        Assert.Equal(FielderTask.Hold, Pitcher(false).Task);
        // 走者あり: 従来どおり本塁バックアップ。
        Assert.Equal(FielderTask.Backup, Pitcher(true).Task);
        Assert.Equal("home", Pitcher(true).Target);
    }

    [Fact]
    public void FormationTable_NoRunnersVariant_DiffersOnlyInPitcherRow()
    {
        foreach (BallZone zone in System.Enum.GetValues(typeof(BallZone)))
        {
            var on = FormationTable.Default.Lookup(zone, runnersOn: true)!;
            var off = FormationTable.Default.Lookup(zone, runnersOn: false)!;
            Assert.Equal(9, off.Assignments.Count); // 走者なしでも9人全員に役割
            foreach (var a in on.Assignments.Where(a => a.Position != FieldPosition.Pitcher))
            {
                Assert.Contains(a, off.Assignments); // 投手以外は完全一致
            }
        }
    }

    [Fact]
    public void NoRunners_PitcherDoesNotLeaveMoundForHomeBackup()
    {
        var field = new FieldGeometry();
        // 外野への飛球（従来は投手が本塁後方へ走っていたゾーン）。
        var play = FlyHitWithRoll();
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));
        Assert.DoesNotContain(tl.Moves, m => m.Role == FieldPosition.Pitcher);

        // 走者ありなら従来どおりバックアップへ動く（機構を殺していないことの確認）。
        var withRunners = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        Assert.Contains(withRunners.Moves, m => m.Role == FieldPosition.Pitcher && m.Task == FielderTask.Backup);
    }

    /// <summary>
    /// 既定表と YAML の2面同期（Issue #298-1）。Unity 実プレーは YAML を読まず FormationTable.Default で
    /// 動くため、片方だけ直すと実ゲームに反映されない。内容が完全一致していることを機械的に検証する。
    /// </summary>
    [Fact]
    public void FormationsYaml_MatchesDefaultTableExactly()
    {
        var path = TestData.Find("defensive-formations.yaml");
        var yaml = FormationsLoader.LoadFromFile(path);
        foreach (BallZone zone in System.Enum.GetValues(typeof(BallZone)))
        {
            foreach (var runnersOn in new[] { true, false })
            {
                var expected = FormationTable.Default.Lookup(zone, runnersOn);
                var actual = yaml.Lookup(zone, runnersOn);
                Assert.NotNull(actual);
                Assert.Equal(expected!.RunnersOn, actual!.RunnersOn);
                Assert.Equal(expected.Assignments.Count, actual.Assignments.Count);
                foreach (var a in expected.Assignments)
                {
                    Assert.Contains(a, actual.Assignments);
                }
            }
        }
    }

    [Fact]
    public void BackHomeThrows_CutoffWaypoint_MatchesCutoffFielderPosition()
    {
        var field = new FieldGeometry();
        var play = OutfieldHit(90); // 深い当たり（issue #1862案B の分岐（約71m、既定の肩）より遠い）＝中継が入る
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        var tl = TimelineBuilder.AppendBackHomeThrows(baseTl, play, field, homeArriveAnchor: 7.5, runnerOut: true);

        // カットオフ役は「中継点へ出る」動きと「決着後に定位置へ戻る」動きの2つを持ちうる（#2）。
        // 中継点への往路（T0が早い方）を中継野手の立ち位置として検証する。本塁への連鎖は中継野手を
        // 送球線上へ引き直す（issue #1062）ので、連鎖を積んだ後のタイムラインから読む。
        var cutoffMove = tl.Moves.Where(m => m.Task == FielderTask.Cutoff).OrderBy(m => m.T0).First();

        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        Assert.Equal(2, throws.Count); // 外野→カット→本塁
        Assert.True(Near(throws[0].To, cutoffMove.To), "ボールの中継点が中継野手の立ち位置と一致しない");
        Assert.True(Near(throws[1].From, cutoffMove.To), "2本目送球の起点が中継野手の立ち位置と一致しない");
    }

    // ═══ Issue #336: 三遊間/一二塁間を抜けるヒットで SS/3B(2B) が棒立ちにならないこと ═══

    /// <summary>
    /// 三遊間を抜けた単打。着地点(-6,20, RangeM≈21m)は旧ロジックが InfieldLeft と誤分類していた距離
    /// （issue本文の実測と同型）。回収点(-33.6,53.8)は実際にレフトが処理する外野の深さ。
    /// closestRole=null にすると「最も惜しかった内野手」情報なしの構成になる（対照実験用）。
    /// </summary>
    private static FieldingPlay ThroughInfieldLeftHit(FieldPosition? closestRole = FieldPosition.Shortstop)
        => FieldingPlayFixtures.OutfieldHit(
                FieldPosition.LeftField, landingX: -6.0, landingZ: 20.0, fieldedAtSeconds: 2.0,
                fieldedX: -33.6, fieldedZ: 53.8, result: BattedBallResult.Single, throughInfield: true)
            with
            {
                ClosestInfielderRole = closestRole,
                ClosestApproachX = closestRole is null ? null : -18.0,
                ClosestApproachZ = closestRole is null ? null : 38.0,
            };

    /// <summary>一二塁間を抜けた単打（左右対称、issue本文の「対称の症状」）。</summary>
    private static FieldingPlay ThroughInfieldRightHit(FieldPosition? closestRole = FieldPosition.SecondBase)
        => FieldingPlayFixtures.OutfieldHit(
                FieldPosition.RightField, landingX: 6.0, landingZ: 20.0, fieldedAtSeconds: 2.0,
                fieldedX: 33.6, fieldedZ: 53.8, result: BattedBallResult.Single, throughInfield: true)
            with
            {
                ClosestInfielderRole = closestRole,
                ClosestApproachX = closestRole is null ? null : 18.0,
                ClosestApproachZ = closestRole is null ? null : 38.0,
            };

    /// <summary>深い三遊間の二塁打（issue #1862案B の直接/中継の分岐約71mを超える）。カットオフ検証専用。</summary>
    private static FieldingPlay ThroughInfieldLeftHit_Deep()
        => FieldingPlayFixtures.OutfieldHit(
                FieldPosition.LeftField, landingX: -6.0, landingZ: 20.0, fieldedAtSeconds: 3.0,
                fieldedX: -45.0, fieldedZ: 120.0, result: BattedBallResult.Double, throughInfield: true)
            with
            {
                ClosestInfielderRole = FieldPosition.Shortstop,
                ClosestApproachX = -18.0,
                ClosestApproachZ = 38.0,
            };

    [Fact]
    public void ThroughInfieldLeft_OldRangeBasedClassification_WouldHaveBeenInfield()
    {
        // 回帰の前提確認: 着地点距離(RangeM)だけで分類すると内野ゾーンに落ちる
        // （＝これが直したい誤分類そのものであることをテスト自身が保証する）。
        var play = ThroughInfieldLeftHit();
        var oldZone = FormationTable.Classify(play.BearingDeg, play.RangeM);
        Assert.Equal(BallZone.InfieldLeft, oldZone);
    }

    [Fact]
    public void ThroughInfieldLeft_ClassifiesAsOutfieldZone_SsAndThirdBaseMove()
    {
        var field = new FieldGeometry();
        var play = ThroughInfieldLeftHit();
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        // 修正前は着地点距離で InfieldLeft に誤分類され、SS/3B が一歩も動かなかった（Issue #336①）。
        // 回収点(fieldPoint)基準なら OutfieldLeft になり、両者に移動が生成される。
        Assert.Contains(tl.Moves, m => m.Role == FieldPosition.Shortstop);
        Assert.Contains(tl.Moves, m => m.Role == FieldPosition.ThirdBase);
        Assert.Contains(tl.Moves, m => m.Task == FielderTask.Cutoff); // 中継役が実在する（#336③の前提）
    }

    [Fact]
    public void ThroughInfieldRight_ClassifiesAsOutfieldZone_SecondBaseMoves()
    {
        var field = new FieldGeometry();
        var play = ThroughInfieldRightHit();
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        // 一二塁間の対称ケース（issue本文）。2B が棒立ちにならない。
        Assert.Contains(tl.Moves, m => m.Role == FieldPosition.SecondBase);
    }

    [Fact]
    public void ThroughInfieldLeft_CutoffFielder_RelayPointMatchesOutfieldReturnThrow()
    {
        var field = new FieldGeometry();
        var play = ThroughInfieldLeftHit_Deep();
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var cutoffMove = baseTl.Moves.Where(m => m.Task == FielderTask.Cutoff).OrderBy(m => m.T0).First();
        Assert.Equal(FieldPosition.Shortstop, cutoffMove.Role);

        var tl = TimelineBuilder.AppendOutfieldReturnThrow(baseTl, play, field, "second", runnerArriveAnchor: 9.0);
        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        Assert.Equal(2, throws.Count); // 外野→中継(SS)→二塁（#336③、#136の再発防止）
        Assert.True(Near(throws[0].To, cutoffMove.To), "中継点が中継野手(SS)の立ち位置と一致しない");
        Assert.True(Near(throws[1].From, cutoffMove.To), "2本目送球の起点が中継野手の立ち位置と一致しない");
    }

    [Fact]
    public void ThroughInfieldLeft_ClosestInfielder_DivesTowardBall_ThenReturnsToDefaultPosition()
    {
        var field = new FieldGeometry();
        var play = ThroughInfieldLeftHit(); // ClosestInfielderRole = Shortstop
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var ssMoves = tl.Moves.Where(m => m.Role == FieldPosition.Shortstop).OrderBy(m => m.T0).ToList();
        Assert.True(ssMoves.Count >= 2, "SSに「寄る→戻る」の複数レッグが生成されていない");
        Assert.Equal(FielderTask.Chase, ssMoves[0].Task); // 最初のレッグ=打球ラインへ寄る/飛びつく

        // 時系列は単調増加（レッグの逆転はFielderAtの補間バグに直結する, Issue #336②）。
        for (var i = 1; i < ssMoves.Count; i++)
        {
            Assert.True(ssMoves[i].T0 >= ssMoves[i - 1].T0, "SSのレッグが時系列で逆転している");
        }

        // 決着後は必ず**出発した場所**（＝判定が距離を測った FieldGeometry の守備位置）へ戻り切る。
        // 戻り先を表示用の別表にすると、出発と帰着が別座標＝戻りレッグの長さが嘘になる。
        var (hx, hz) = FieldGeometry.StandardPosition(FieldPosition.Shortstop);
        Assert.True(Near(ssMoves[^1].To, new TimelinePoint(hx, hz)), "決着後に定位置へ戻り切っていない");
    }

    [Fact]
    public void ThroughInfieldRight_ClosestInfielder_DivesTowardBall_ThenReturnsToDefaultPosition()
    {
        var field = new FieldGeometry();
        var play = ThroughInfieldRightHit(); // ClosestInfielderRole = SecondBase
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var moves = tl.Moves.Where(m => m.Role == FieldPosition.SecondBase).OrderBy(m => m.T0).ToList();
        Assert.True(moves.Count >= 2, "2Bに「寄る→戻る」の複数レッグが生成されていない");
        Assert.Equal(FielderTask.Chase, moves[0].Task);
        var (hx, hz) = FieldGeometry.StandardPosition(FieldPosition.SecondBase);
        Assert.True(Near(moves[^1].To, new TimelinePoint(hx, hz)), "決着後に定位置へ戻り切っていない");
    }

    [Fact]
    public void ClosestInfielderDive_OnlyAffectsMoves_NotResultOrBallOrRunners()
    {
        var field = new FieldGeometry();
        var withDive = ThroughInfieldLeftHit(closestRole: FieldPosition.Shortstop);
        var withoutDive = ThroughInfieldLeftHit(closestRole: null);

        var tlWith = TimelineBuilder.BuildBattedBall(
            withDive, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(withDive));
        var tlWithout = TimelineBuilder.BuildBattedBall(
            withoutDive, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(withoutDive));

        // 寄る/飛びつく演出の有無は Moves 以外へ波及しない（表示専用・判定/帯不変, Issue #336②）。
        Assert.Equal(tlWith.Result, tlWithout.Result);
        Assert.Equal(tlWith.ResolvedAt, tlWithout.ResolvedAt, 9);
        Assert.Equal(tlWith.Ball.Count, tlWithout.Ball.Count);
        for (var i = 0; i < tlWith.Ball.Count; i++)
        {
            Assert.Equal(tlWith.Ball[i].From, tlWithout.Ball[i].From);
            Assert.Equal(tlWith.Ball[i].To, tlWithout.Ball[i].To);
            Assert.Equal(tlWith.Ball[i].T0, tlWithout.Ball[i].T0, 9);
            Assert.Equal(tlWith.Ball[i].T1, tlWithout.Ball[i].T1, 9);
        }
        Assert.Equal(tlWith.Runners.Count, tlWithout.Runners.Count);
        for (var i = 0; i < tlWith.Runners.Count; i++)
        {
            Assert.Equal(tlWith.Runners[i].OutAtEnd, tlWithout.Runners[i].OutAtEnd);
            Assert.Equal(tlWith.Runners[i].T1, tlWithout.Runners[i].T1, 9);
        }
        Assert.Equal(tlWith.Judgements.Count, tlWithout.Judgements.Count);

        // Moves は実際に変わる（この演出が効いていることの確認）。
        var ssCountWith = tlWith.Moves.Count(m => m.Role == FieldPosition.Shortstop);
        var ssCountWithout = tlWithout.Moves.Count(m => m.Role == FieldPosition.Shortstop);
        Assert.True(ssCountWith > ssCountWithout, "寄る演出を付けても SS の move 数が増えていない");
    }

    [Fact]
    public void ThroughInfieldLeft_SecondInfielder_AlsoChasesBall_FromContact_ThenReturns()
    {
        var field = new FieldGeometry();
        var play = ThroughInfieldLeftHit() with
        {
            SecondInfielderRole = FieldPosition.ThirdBase,
            SecondApproachX = -12.0,
            SecondApproachZ = 36.0,
        };
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        foreach (var role in new[] { FieldPosition.Shortstop, FieldPosition.ThirdBase })
        {
            var moves = tl.Moves.Where(m => m.Role == role).OrderBy(m => m.T0).ToList();
            Assert.True(moves.Count >= 2, $"{role} に「追う→戻る」の複数レッグが無い");
            Assert.Equal(FielderTask.Chase, moves[0].Task);
            Assert.True(moves[0].T0 < TimelineBuilder.ContactAt + 0.6, $"{role} が接触の直後から動き出していない");
            var (hx, hz) = FieldGeometry.StandardPosition(role);
            Assert.True(Near(moves[^1].To, new TimelinePoint(hx, hz)), $"{role} が定位置へ戻り切っていない");
            for (var i = 1; i < moves.Count; i++)
                Assert.True(moves[i].T0 >= moves[i - 1].T0, $"{role} のレッグが時系列で逆転している");
        }
    }

    [Fact]
    public void ThroughInfieldLeft_ChaseLeg_IsNotCappedAndRunsPastApproachPoint()
    {
        var field = new FieldGeometry();
        var play = ThroughInfieldLeftHit(); // 最接近点 (-18, 38)
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var chase = tl.Moves.Where(m => m.Role == FieldPosition.Shortstop).OrderBy(m => m.T0).First();
        var (hx, hz) = FieldGeometry.StandardPosition(FieldPosition.Shortstop);
        var dist = Math.Sqrt((chase.To.X - hx) * (chase.To.X - hx) + (chase.To.Z - hz) * (chase.To.Z - hz));
        Assert.True(dist > 4.2, $"追うレッグが旧頭打ち 4.2m のまま（{dist:F1}m）");
        // 打球の進行方向（本塁→最接近点）の延長線上で、最接近点より先まで流れる。
        Assert.True(Math.Sqrt(chase.To.X * chase.To.X + chase.To.Z * chase.To.Z)
                    > Math.Sqrt(18.0 * 18.0 + 38.0 * 38.0) + 1.0, "最接近点の先まで流れていない");
    }

    [Fact]
    public void ThroughInfieldHit_FromRealPhysics_SecondInfielderIsOppositeSide()
    {
        var aero = new KokoSim.Engine.Match.Pitching.Aerodynamics();
        var field = new FieldGeometry();
        var coeff = new FieldingCoefficients { ErrorBaseProb = 0, IrregularBounceProb = 0 };
        var withSecond = 0;
        var through = 0;
        for (var exit = 30.0; exit <= 48.0; exit += 2.0)
        for (var launch = -8.0; launch <= 8.0; launch += 2.0)
        foreach (var bearing in new[] { -44.0, -32.0, -20.0, -12.0, -4.0, 0.0, 4.0, 12.0, 20.0, 32.0, 44.0 })
        {
            var play = FieldingResolver.ResolveDetailed(
                new KokoSim.Engine.Match.Batting.BattedBall
                {
                    ExitVelocityMps = exit, LaunchAngleDeg = launch, BearingDeg = bearing,
                },
                field, aero, KokoSim.Engine.Players.BatterAttributes.LeagueAverage,
                field.StandardAlignment(), coeff, new Xoshiro256Random(42));
            if (!play.ThroughInfield) { Assert.Null(play.SecondInfielderRole); continue; }
            through++;
            if (play.SecondInfielderRole is not { } second) continue;
            withSecond++;
            Assert.NotEqual(play.ClosestInfielderRole, second);
            Assert.NotEqual(FieldPosition.Pitcher, second);
            Assert.NotNull(play.SecondApproachX);
            Assert.NotNull(play.SecondApproachZ);
            // 打球ライン（本塁→最接近点）を挟んで反対側
            var dx = play.ClosestApproachX!.Value;
            var dz = play.ClosestApproachZ!.Value;
            var (x1, z1) = FieldGeometry.StandardPosition(play.ClosestInfielderRole!.Value);
            var (x2, z2) = FieldGeometry.StandardPosition(second);
            var s1 = dx * z1 - dz * x1;
            var s2 = dx * z2 - dz * x2;
            if (Math.Abs(s1) >= 1.0 * Math.Sqrt(dx * dx + dz * dz))
                Assert.True(s1 * s2 < 0.0, "2人目が打球ラインの同じ側にいる");
        }
        Assert.True(through > 0, "内野を抜ける打球が見つからない");
        Assert.True(withSecond > 0, "2人目が付いた抜けた打球が1つも無い");
    }

    /// <summary>
    /// 実際のエンジン出力（弾道積分→守備解決）で「旧ロジックなら内野ゾーンに誤分類されていたはずの
    /// 抜けた打球」を探し、タイムラインが外野ゾーンの陣形（＝最も惜しかった内野手の移動込み）になる
    /// ことを確認する（issue本文の実測と同じ手法）。
    /// </summary>
    [Fact]
    public void ThroughInfieldHit_FromRealPhysics_GetsOutfieldFormation_AndClosestInfielderMoves()
    {
        var aero = new KokoSim.Engine.Match.Pitching.Aerodynamics();
        var field = new FieldGeometry();
        var coeff = new FieldingCoefficients { ErrorBaseProb = 0, IrregularBounceProb = 0 };
        var found = false;
        for (var exit = 30.0; exit <= 48.0 && !found; exit += 2.0)
        for (var launch = -8.0; launch <= 8.0 && !found; launch += 2.0)
        foreach (var bearing in new[] { -44.0, -32.0, -20.0, -12.0 })
        {
            if (found) break;
            var play = FieldingResolver.ResolveDetailed(
                new KokoSim.Engine.Match.Batting.BattedBall
                {
                    ExitVelocityMps = exit, LaunchAngleDeg = launch, BearingDeg = bearing,
                },
                field, aero, KokoSim.Engine.Players.BatterAttributes.LeagueAverage,
                field.StandardAlignment(), coeff, new Xoshiro256Random(42));
            if (!play.ThroughInfield || play.Result is not (BattedBallResult.Single or BattedBallResult.Double))
                continue;

            // 修正前の分類（着地点距離）が「内野扱い」だったケースだけを検証対象にする
            // （元々外野扱いだったケースを拾って検証にならないことを防ぐ）。
            var oldZone = FormationTable.Classify(play.BearingDeg, play.RangeM);
            if (oldZone is not (BallZone.InfieldLeft or BallZone.InfieldRight or BallZone.Bunt)) continue;

            var tl = TimelineBuilder.BuildBattedBall(
                play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

            Assert.NotNull(play.ClosestInfielderRole);
            Assert.Contains(tl.Moves, m => m.Role == play.ClosestInfielderRole);
            found = true;
        }
        Assert.True(found, "内野ゾーンに誤分類されていた実データが見つからない（探索条件を見直すこと）");
    }
}
