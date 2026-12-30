using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Match;
using KokoSim.Unity.Match.Telops;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 優勝の場面（決勝に勝ったとき）の見張り。どの試合で出すか・いつ出すかの判定と、三振で決まったときの3Dの動き。
    /// 素体・収録が無い端末ではリグが組めないので、3Dの分だけ Ignore する。
    /// 回し方: python3 tools/run-editmode-tests.py ChampionSceneTests
    /// </summary>
    public class ChampionSceneTests
    {
        // ── どの試合で「優勝」になるか ──

        [TestCase(TournamentKind.Summer, false, true)]
        [TestCase(TournamentKind.Spring, false, false)]
        [TestCase(TournamentKind.Autumn, false, false)]
        [TestCase(TournamentKind.Regional, false, false)]
        [TestCase(TournamentKind.SpringRegional, false, false)]
        [TestCase(TournamentKind.Jingu, false, false)]
        [TestCase(TournamentKind.SummerKoshien, true, false)]
        [TestCase(TournamentKind.SenbatsuKoshien, true, false)]
        public void Final_IsForATitle(TournamentKind kind, bool national, bool sendsToKoshien)
        {
            var t = ChampionTitle.For(kind, "大会", 1, isPlayoff: false);
            Assert.That(t, Is.Not.Null);
            Assert.That(t.Tournament, Is.EqualTo("大会"));
            Assert.That(t.IsNational, Is.EqualTo(national));
            Assert.That(t.Reward, sendsToKoshien ? Does.EndWith("出場決定") : Is.Empty);
        }

        [Test]
        public void OtherGames_AreNotForATitle()
        {
            Assert.That(ChampionTitle.For(TournamentKind.Summer, "大会", 2, false), Is.Null, "準決勝・3位決定戦（どちらも残り2の扱い）");
            Assert.That(ChampionTitle.For(TournamentKind.Summer, "大会", null, false), Is.Null, "回戦が分からない");
            Assert.That(ChampionTitle.For(TournamentKind.Regional, "大会", 1, isPlayoff: true), Is.Null, "出場校決定戦");
            Assert.That(ChampionTitle.For(TournamentKind.AutumnDistrict, "大会", 1, false), Is.Null, "秋の地区予選");
            Assert.That(ChampionTitle.For(TournamentKind.SpringDistrict, "大会", 1, false), Is.Null, "春の地区予選");
        }

        /// <summary>
        /// 本物の大会の進行から試合を始めると、決勝のときだけ「優勝がかかった試合」として観戦画面へ渡る（県大会も甲子園もセンバツも）。
        /// </summary>
        [TestCase(TournamentKind.Summer, 2, true)]
        [TestCase(TournamentKind.SummerKoshien, 2, true)]
        [TestCase(TournamentKind.SenbatsuKoshien, 2, true)]
        [TestCase(TournamentKind.SummerKoshien, 4, false)]
        [TestCase(TournamentKind.Regional, 2, false, TestName = "出場校決定戦（2校だけの地区大会）は渡さない")]
        public void StartingATournamentMatch_PassesTheTitle_OnlyInTheFinal(TournamentKind kind, int schools, bool isFinal)
        {
            SaveGameIO.ResetForNewGame();
            try
            {
                var field = new List<School> { NationService.ManagerSchool() };
                foreach (var s in NationService.Nation.Schools)
                    if (s.Id != NationService.ManagerSchoolId && field.Count < schools) field.Add(s);
                var session = GameSession.Current;
                session.EnterTournament(kind, "検証の大会", new TournamentRunner(field, field[0], new NationCoefficients(), new Xoshiro256Random(42),
                    new TournamentSchedule(), "検証の大会", new PlayerMatchResolver()), field);
                var request = MatchStartFlow.TournamentRequest(session, session.BeginMatch());
                Assert.That(request.Title != null, Is.EqualTo(isFinal));
                if (!isFinal) return;
                Assert.That(request.Title.Tournament, Is.EqualTo("検証の大会"));
                Assert.That(request.Title.IsNational, Is.EqualTo(kind != TournamentKind.Summer), "全国大会だけ紙吹雪が降る");
            }
            finally { SaveGameIO.ResetForNewGame(); }
        }

        /// <summary>準決勝を勝って決勝へ進むと、号外の材料に、そこまでの勝ち上がり・日付・学年がそろっている。</summary>
        [Test]
        public void TheFinal_CarriesTheRoadSoFar_ForTheExtraPage()
        {
            for (ulong seed = 1; seed <= 20; seed++)
            {
                SaveGameIO.ResetForNewGame();
                try
                {
                    var field = new List<School> { NationService.ManagerSchool() };
                    foreach (var s in NationService.Nation.Schools)
                        if (s.Id != NationService.ManagerSchoolId && field.Count < 4) field.Add(s);
                    var session = GameSession.Current;
                    session.EnterTournament(TournamentKind.Summer, "検証の大会", new TournamentRunner(field, field[0], new NationCoefficients(),
                        new Xoshiro256Random(seed), new TournamentSchedule(), "検証の大会", new PlayerMatchResolver()), field);
                    session.PlayMatch();
                    if (!session.LastOutcome.ManagerWon) continue;   // 負けた種は飛ばす
                    var semifinal = session.LastOutcome;
                    var extra = MatchStartFlow.TournamentRequest(session, session.BeginMatch()).Title.Extra;
                    Assert.That(extra, Is.Not.Null);
                    Assert.That(extra.Road.Count, Is.EqualTo(1));
                    Assert.That((extra.Road[0].OwnScore, extra.Road[0].OpponentScore), Is.EqualTo((semifinal.ManagerScore, semifinal.OpponentScore)));
                    Assert.That(semifinal.OpponentName, Does.StartWith(extra.Road[0].Opponent));
                    Assert.That(extra.KoshienAppearance, Is.EqualTo("初出場"));
                    Assert.That(extra.Area, Is.Not.Empty);
                    Assert.That((extra.Month, extra.Day > 0), Is.EqualTo((7, true)), "夏の県大会の決勝は7月");
                    Assert.That(extra.Grades.Values, Is.All.InRange(1, 3));
                    var bench = RosterService.Active.Where(p => p.UniformNumber > 0).ToList();
                    Assert.That(extra.Members.Select(m => m.Number), Is.EquivalentTo(bench.Select(p => p.UniformNumber)), "優勝メンバーの紙面は、背番号のある全員");
                    Assert.That(extra.Members.Count, Is.InRange(ChampionExtra.MinMembers, 20));
                    Assert.That(extra.Members.Select(m => m.Name), Is.All.Not.Empty);
                    Assert.That((extra.HomeArea, extra.TournamentTitle, extra.Year > 2000), Is.EqualTo((extra.Area, "検証の大会", true)));
                    return;
                }
                finally { SaveGameIO.ResetForNewGame(); }
            }
            Assert.Fail("前提: 準決勝を勝つ種が見つからない");
        }

        [Test]
        public void OwnTitle_OnlyWhenTheManagersTeamWinsTheFinal()
        {
            Assert.That(MatchTelopRules.OwnTitleWon(true, managerIsAway: true, awayRuns: 3, homeRuns: 2), Is.True);
            Assert.That(MatchTelopRules.OwnTitleWon(true, managerIsAway: false, awayRuns: 2, homeRuns: 3), Is.True);
            Assert.That(MatchTelopRules.OwnTitleWon(true, managerIsAway: false, awayRuns: 3, homeRuns: 2), Is.False, "決勝で負けた");
            Assert.That(MatchTelopRules.OwnTitleWon(false, managerIsAway: true, awayRuns: 3, homeRuns: 2), Is.False, "決勝でない試合");
        }

        // ── 三振で終わるか（最後の球を投げた時点で決める） ──

        [TestCase(true, 9, 2, 2, 3, true, TestName = "9回表2死・後攻が勝っている＝終わる")]
        [TestCase(false, 9, 2, 3, 2, true, TestName = "9回裏2死・先攻が勝っている＝終わる")]
        [TestCase(true, 10, 2, 2, 3, true, TestName = "延長の表＝終わる")]
        [TestCase(true, 9, 1, 2, 3, false, TestName = "まだ1死")]
        [TestCase(true, 8, 2, 2, 3, false, TestName = "まだ8回")]
        [TestCase(true, 9, 2, 3, 3, false, TestName = "同点＝裏へ続く")]
        [TestCase(true, 9, 2, 4, 3, false, TestName = "後攻が負けている＝裏へ続く")]
        [TestCase(false, 9, 2, 3, 3, false, TestName = "裏の同点＝延長へ続く")]
        public void StrikeoutEndsGame(bool top, int inning, int outs, int away, int home, bool ends)
            => Assert.That(MatchTelopRules.StrikeoutEndsGame(top, inning, 9, outs, away, home), Is.EqualTo(ends));

        // ── テロップの順番と動き ──

        [Test]
        public void ChampionTelop_ReplacesGameSet_AndWaitsForTheOthers()
        {
            Assert.That(MatchTelopRules.CanPlayChampion(true, true, false, false, false, false, true), Is.True);
            Assert.That(MatchTelopRules.CanPlayChampion(true, true, true, false, false, false, true), Is.False, "得点の表示中");
            Assert.That(MatchTelopRules.CanPlayChampion(true, true, false, true, false, false, true), Is.False, "ホームランの表示中");
            Assert.That(MatchTelopRules.CanPlayChampion(true, true, false, false, true, false, true), Is.False, "サヨナラがまだ");
            Assert.That(MatchTelopRules.CanPlayChampion(true, true, false, false, false, true, true), Is.False, "サヨナラの表示中");
            Assert.That(MatchTelopRules.CanPlayChampion(true, true, false, false, false, false, false), Is.False, "輪ができていない");
            Assert.That(MatchTelopRules.CanPlayChampion(true, false, false, false, false, false, true), Is.False, "優勝でない");
            Assert.That(MatchTelopRules.CanShowGameSet(true, false, false, true, false, false, ownTitleWon: true), Is.False, "優勝なら「ゲームセット」は出さない");
        }

        [Test]
        public void ChampionTelop_LandsInTheMiddle_ThenMovesOffThePlayers()
        {
            ChampionTelopView.Pose(0.0, out var scale, out var opacity, out _, out _, out var flash);
            Assert.That(scale, Is.GreaterThan(3f)); Assert.That(opacity, Is.EqualTo(0f)); Assert.That(flash, Is.GreaterThan(0.5f));
            ChampionTelopView.Pose(0.8, out scale, out opacity, out var right, out var down, out flash);
            Assert.That(scale, Is.EqualTo(1f).Within(1e-3f)); Assert.That(opacity, Is.EqualTo(1f)); Assert.That(right, Is.EqualTo(0f)); Assert.That(down, Is.GreaterThan(0f)); Assert.That(flash, Is.EqualTo(0f));
            ChampionTelopView.Pose(ChampionTelopView.TotalSeconds, out scale, out opacity, out right, out down, out _);
            Assert.That(scale, Is.LessThan(0.6f)); Assert.That(opacity, Is.EqualTo(1f), "最後まで残す"); Assert.That(right, Is.GreaterThan(0.1f)); Assert.That(down, Is.LessThan(-0.2f));
        }

        /// <summary>紙吹雪は盤面の横いっぱいに、入り乱れて落ちる。同じ時刻なら同じ絵になる。</summary>
        [Test]
        public void Confetti_FallsAcrossTheWholeBoard_AndIsRepeatable()
        {
            int falling = 0, left = 0, right = 0;
            for (int i = 0; i < 110; i++)
            {
                if (!KokoSim.Unity.Components.ChampionConfetti.Piece(i, 3f, out var at, out var angle, out var face)) continue;
                falling++;
                if (at.x < 0.3f) left++;
                if (at.x > 0.7f) right++;
                Assert.That(at.y, Is.InRange(-0.1f, 1.1f)); Assert.That(face, Is.InRange(0f, 1f));
                KokoSim.Unity.Components.ChampionConfetti.Piece(i, 3f, out var again, out var angle2, out _);
                Assert.That(again, Is.EqualTo(at)); Assert.That(angle2, Is.EqualTo(angle));
                Assert.That(KokoSim.Unity.Components.ChampionConfetti.Piece(i, 3.1f, out var next, out _, out _), Is.True);
                Assert.That(next.y > at.y || at.y > 1f, Is.True, "落ちていく");
            }
            Assert.That(falling, Is.EqualTo(110), "3秒で全部降り始めている"); Assert.That(left, Is.GreaterThan(15)); Assert.That(right, Is.GreaterThan(15));
        }

        // ── 三振で決まったとき（3D） ──

        private const float Pose = 1f / DuelStageRig.PoseFps, Flight = 0.45f;
        private const int Members = 20, Pitcher = 1, Catcher = 2;
        private readonly List<DuelStageRig> _rigs = new();

        [TearDown]
        public void DisposeRigs() { foreach (var r in _rigs) r.Dispose(); _rigs.Clear(); }

        /// <summary>高めの球で三振を取り、球が捕手に届いたところまで進める。</summary>
        private DuelStageRig StrikeoutCaught(bool leftPitcher, bool looking = false)
        {
            var rig = new DuelStageRig(); _rigs.Add(rig);
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            rig.EnsureSize(320, 180); rig.SetHandedness(false, leftPitcher);
            for (int i = 0; i < 12; i++) rig.Tick(Pose);
            rig.ResetForNewPlateAppearance();
            rig.OnPitchWindup(Flight);
            for (float t = 0f; t < DuelStageRig.WindupSeconds; t += 1f / 60f) rig.Tick(1f / 60f);
            rig.OnPitchReleased(-1f, looking ? DuelPitchOutcome.CalledStrike : DuelPitchOutcome.SwingMiss,
                new DuelPitchFlight(-0.15f, 1.05f, -0.15f, 1.05f, Flight, 0.4f, 0.1f, 138f), null, false, looking);
            rig.ArmChampionStrikeout(Members, true, looking);
            for (float t = 0f; t < Flight + 0.12f; t += 1f / 60f) rig.Tick(1f / 60f);
            return rig;
        }

        private static Vector3 Bone(DuelStageRig rig, int actor, HumanBodyBones b) => rig.ActorAnimatorForCapture(actor).GetBoneTransform(b).position;

        private static void Until(DuelStageRig rig, float sceneSeconds)
        {
            for (int i = 0; i < 600 && (!rig.ChampionSceneActive || rig.ChampionSceneSecondsForCapture < sceneSeconds); i++) rig.Tick(Pose);
            Assume.That(rig.ChampionSceneActive, Is.True, "前提: 場面が始まる");
        }

        /// <summary>三振の直後、対決ビューのまま投手の投げる手が頭の上まで突き上がる（左投げは左手＝鏡映した同じ骨）。</summary>
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void Strikeout_PitcherPumpsHisFist_WhileStillInTheDuelView(bool left, bool looking)
        {
            var rig = StrikeoutCaught(left, looking);
            Until(rig, 0.30f);
            float low = Bone(rig, Pitcher, HumanBodyBones.RightHand).y - Bone(rig, Pitcher, HumanBodyBones.Head).y;
            Until(rig, 0.65f);
            Assert.That(rig.ChampionInDuelView, Is.True, "まだ対決ビュー");
            float high = Bone(rig, Pitcher, HumanBodyBones.RightHand).y - Bone(rig, Pitcher, HumanBodyBones.Head).y;
            Assert.That(low, Is.LessThan(-0.25f), "先に腰の横へ引きつける");
            Assert.That(high, Is.GreaterThan(0.20f), "頭の上まで突き上げる");
        }

        /// <summary>
        /// 両手を上げた投手の手は、手のひらが前＝人差し指の側が頭の側を向く（腕を最短で真上へ回すと裏返り、グラブが逆を向いた）。左投げも同じ。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void Strikeout_RaisedHandsAreNotTurnedInsideOut(bool left)
        {
            var rig = StrikeoutCaught(left);
            Until(rig, 1.55f);
            for (int i = 0; i < 24; i++)
            {
                rig.Tick(Pose);
                var head = Bone(rig, Pitcher, HumanBodyBones.Head);
                foreach (var glove in new[] { false, true })
                {
                    var hand = Bone(rig, Pitcher, glove ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                    var thumbSide = Bone(rig, Pitcher, glove ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal)
                        - Bone(rig, Pitcher, glove ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
                    var inward = head - hand; inward.y = 0f;
                    thumbSide.y = 0f;
                    Assert.That(hand.y, Is.GreaterThan(head.y), "前提: 手を上げている");
                    Assert.That(Vector3.Angle(thumbSide, inward), Is.LessThan(75f), $"{(glove ? "グラブ" : "投げる手")}の人差し指の側が頭の側を向く");
                }
            }
        }

        /// <summary>捕手のミットは、立ち上がるまで捕った場所から動かない（場面の始まりで構えの位置へ跳んでいた）。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void Strikeout_TheMittStaysWhereItCaughtTheBall_UntilTheCatcherRises(bool looking)
        {
            var rig = StrikeoutCaught(false, looking);
            var caught = Bone(rig, Catcher, HumanBodyBones.LeftHand);
            float worst = 0f;
            for (int i = 0; i < 60 && (!rig.ChampionSceneActive || rig.ChampionSceneSecondsForCapture < 0.28f); i++)
            {
                rig.Tick(Pose);
                worst = Mathf.Max(worst, Vector3.Distance(caught, Bone(rig, Catcher, HumanBodyBones.LeftHand)));
            }
            Assume.That(rig.ChampionSceneActive, Is.True, "前提: 場面が始まる");
            Assert.That(worst, Is.LessThan(0.03f), "捕った後のミットのずれ[m]");
            Until(rig, 0.75f);
            Assert.That(Bone(rig, Catcher, HumanBodyBones.LeftHand).y, Is.GreaterThan(Bone(rig, Catcher, HumanBodyBones.Head).y), "立ち上がって両手を上げる");
        }

        /// <summary>
        /// 両手を上げて走る捕手は、肩と腰が進む方向を向いたまま（腕を振る収録のひねりが残ると体がくねる）、着いた足が体の中心をまたがない。
        /// </summary>
        [Test]
        public void Strikeout_TheCatcherRunsStraight_WithBothArmsRaised()
        {
            var rig = StrikeoutCaught(false);
            Until(rig, 1.2f);
            Vector3 from = Bone(rig, Catcher, HumanBodyBones.Hips);
            var feet = new List<(Vector3 L, Vector3 R, float Yaw)>();
            while (rig.ChampionSceneSecondsForCapture < 2.2f)
            {
                rig.Tick(Pose);
                Vector3 l = Bone(rig, Catcher, HumanBodyBones.LeftUpperArm), r = Bone(rig, Catcher, HumanBodyBones.RightUpperArm);
                feet.Add((Bone(rig, Catcher, HumanBodyBones.LeftFoot), Bone(rig, Catcher, HumanBodyBones.RightFoot),
                    Mathf.Atan2((r - l).x, (r - l).z) * Mathf.Rad2Deg));
            }
            var run = Bone(rig, Catcher, HumanBodyBones.Hips) - from; run.y = 0f;
            Assume.That(run.magnitude, Is.GreaterThan(3f), "前提: 走っている");
            var right = Vector3.Cross(Vector3.up, run.normalized);
            float rightYaw = Mathf.Atan2(right.x, right.z) * Mathf.Rad2Deg, ground = float.MaxValue;
            foreach (var f in feet) ground = Mathf.Min(ground, Mathf.Min(f.L.y, f.R.y));
            foreach (var f in feet)
            {
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(f.Yaw, rightYaw)), Is.LessThan(8f), "肩のひねり[度]");
                if (f.L.y < ground + 0.04f) Assert.That(Vector3.Dot(f.L - from, right), Is.LessThan(0.02f), "着いた左足は中心より左");
                if (f.R.y < ground + 0.04f) Assert.That(Vector3.Dot(f.R - from, right), Is.GreaterThan(-0.02f), "着いた右足は中心より右");
            }
        }

        /// <summary>マウンドへ切り替えた後、ベンチ入りの全員が集まって喜び、畳むと対決ビューへ戻る。</summary>
        [Test]
        public void Strikeout_EveryoneGathersAtTheMound_AndTheSceneFoldsAway()
        {
            var rig = StrikeoutCaught(false);
            Until(rig, 2.4f);
            rig.CutChampionToMound();
            Assert.That(rig.ChampionInDuelView, Is.False);
            Assert.That(rig.WalkoffCelebrantsForCapture, Is.EqualTo(Members));
            for (int i = 0; i < 600 && rig.WalkoffCelebrateSeconds < 0f; i++) rig.Tick(Pose);
            Assert.That(rig.WalkoffCelebrateSeconds, Is.GreaterThanOrEqualTo(0f), "輪ができる");
            rig.EndWalkoffScene();
            Assert.That(rig.ChampionSceneActive, Is.False);
            Assert.That(rig.FieldCastVisibleCountForCapture, Is.EqualTo(0), "守備陣は伏せる");
        }
    }
}
