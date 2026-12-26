using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.AtBat;

/// <summary>
/// 設計書15 Phase D-2d の合否テスト。盗塁/重盗を GameEngine の毎球ループへ統一したことで、
/// (1) 盗塁の「試みるか」判定が打席頭一度きり（旧 CallOffense/CallStartType）ではなく毎球の
///     独立試行（IPitchTacticsBrain.CallPitchAction）になり、最初の1球で試みない場合でも後続の球で
///     発動しうる（＝旧アーキテクチャでは不可能だったタイミング）、
/// (2) 解決式（StealReadModel/StealResolver/重盗ロール）は変更なしのまま機能し、
///     試合が例外なく最後まで進む（企図が記録され最後まで進むことだけを見る。盗塁死のあとの塁の後始末は
///     TwoOutCaughtStealingTests と SacrificeBuntRunnerGoneTests が見ている）。
/// </summary>
public sealed class StealUnificationTests
{
    private static Player Pos(FieldPosition pos, int speed = 50, int steal = 50) => new()
        { Position = pos, Contact = 50, Power = 50, Speed = speed, Steal = steal };

    private static Team TeamOf(string name, ITacticsBrain? tactics = null)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase, speed: 85, steal: 85),
            Pos(FieldPosition.SecondBase, speed: 85, steal: 85), Pos(FieldPosition.ThirdBase),
            Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField, speed: 85, steal: 85), Pos(FieldPosition.RightField),
            new() { Name = name + "P", Position = FieldPosition.Pitcher, Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8, Tactics = tactics };
    }

    /// <summary>
    /// 一塁走者・二塁空きの間、常に盗塁を試みるブレイン（打席頭以外の球でも毎回問い合わせられる）。
    /// </summary>
    private sealed class AlwaysStealBrain : ITacticsBrain, IPitchTacticsBrain
    {
        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) => OffensiveSign.Swing;
        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng) => DefensiveTactics.Default;
        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;
        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng)
            => s.FatigueTriggered || s.AtWeeklyLimit ? new PitchingChangeDecision(PitchingChangeReason.Fatigue) : null;

        public PitchTacticsDirective? CallPitchAction(in PitchTacticsSituation s, IRandomSource rng)
            => s.Base.OnFirst is not null && s.Base.OnSecond is null
                ? new PitchTacticsDirective(StealAttempt: StartType.Normal)
                : null;
    }

    /// <summary>
    /// 一塁走者・二塁空きの間、打席3球目以降（PitchNumber&gt;=2）でしか盗塁を試みないブレイン。
    /// 旧アーキテクチャ（打席頭一度きりの判定）では絶対に発動しなかったタイミングでの発動を固定する。
    /// </summary>
    private sealed class DelayedStealBrain : ITacticsBrain, IPitchTacticsBrain
    {
        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) => OffensiveSign.Swing;
        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng) => DefensiveTactics.Default;
        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;
        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng)
            => s.FatigueTriggered || s.AtWeeklyLimit ? new PitchingChangeDecision(PitchingChangeReason.Fatigue) : null;

        public PitchTacticsDirective? CallPitchAction(in PitchTacticsSituation s, IRandomSource rng)
            => s.PitchNumber >= 2 && s.Base.OnFirst is not null && s.Base.OnSecond is null
                ? new PitchTacticsDirective(StealAttempt: StartType.Normal)
                : null;
    }

    /// <summary>
    /// 常時盗塁指示のチームで複数試合流すと、企図が実際に記録され（配線が生きている）、かつ試合が
    /// 例外なく最後まで進む。見ているのは企図の数が1以上であることだけで、走者の消し忘れは検出しない
    /// （塁の後始末は TwoOutCaughtStealingTests・SacrificeBuntRunnerGoneTests が見ている）。
    /// </summary>
    [Fact]
    public void AlwaysSteal_RecordsStealsAndCompletesGamesAcrossSeeds()
    {
        var totalSteals = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var home = TeamOf("H", new AlwaysStealBrain());
            var away = TeamOf("A");
            var r = GameEngine.Play(away, home, new GameContext(), rng);
            totalSteals += r.HomeTactics.StealAttempts;
        }
        Assert.True(totalSteals > 0, "常時盗塁指示なのに一度も企図が記録されなかった（配線切れの疑い）");
    }

    /// <summary>
    /// 打席3球目以降でしか試みないブレインでも盗塁企図が記録される＝設計書15 Phase D-2d の狙いどおり
    /// 「任意の球の前」で発動しうる（旧: 打席頭一度きりの判定では到達不能だったタイミング）。
    /// </summary>
    [Fact]
    public void DelayedSteal_StillFiresOnLaterPitches_AndGamesComplete()
    {
        var totalSteals = 0;
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var home = TeamOf("H", new DelayedStealBrain());
            var away = TeamOf("A");
            var r = GameEngine.Play(away, home, new GameContext(), rng);
            totalSteals += r.HomeTactics.StealAttempts;
        }
        Assert.True(totalSteals > 0, "3球目以降限定の盗塁指示が一度も発動しなかった（毎球再判定が機能していない疑い）");
    }

    /// <summary>
    /// issue #485: 盗塁が「走塁勝負」で解決した球の <see cref="LivePitch.StealPlay"/> に再生データが載る
    /// （CaptureTimelines+CapturePitches のとき）。打席途中の盗塁を絵にする唯一の運び口。
    /// </summary>
    [Fact]
    public void StealPlay_IsAttachedToTheLivePitchOfTheStealingPitch()
    {
        var captured = 0;
        for (ulong seed = 1; seed <= 30 && captured == 0; seed++)
        {
            var prog = new MatchProgression(TeamOf("A"), TeamOf("H", new AlwaysStealBrain()),
                new GameContext { CaptureTimelines = true, CapturePitches = true }, seed);
            LivePitch? prev = null;
            while (true)
            {
                var r = prog.AdvancePitch();
                if (r == AdvancePitchResult.Finished) break;
                var last = prog.LastPitch;
                if (last == null || ReferenceEquals(last, prev)) continue;
                prev = last;
                if (last.StealPlay is not { } play) continue;
                captured++;
                // 盗塁の再生データとして最小限の構造が揃っている（純関数の写し＝乱数消費ゼロ）。
                Assert.Contains(play.Result, new[] { "盗塁成功", "盗塁死" });
                Assert.NotEmpty(play.Ball);
                Assert.NotEmpty(play.Runners);
            }
        }
        Assert.True(captured > 0, "常時盗塁指示なのに StealPlay が一度も載らなかった（配線切れの疑い）");
    }

    /// <summary>観測ゲート（CaptureTimelines）を閉じれば StealPlay は決して載らない＝統計シム・裏試合はゼロコスト。</summary>
    [Fact]
    public void StealPlay_NeverAttachedWhenCaptureTimelinesOff()
    {
        var prog = new MatchProgression(TeamOf("A"), TeamOf("H", new AlwaysStealBrain()),
            new GameContext { CapturePitches = true }, 1UL);  // CaptureTimelines は既定オフ
        LivePitch? prev = null;
        while (true)
        {
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            var last = prog.LastPitch;
            if (last == null || ReferenceEquals(last, prev)) continue;
            prev = last;
            Assert.Null(last.StealPlay);
        }
    }
}
