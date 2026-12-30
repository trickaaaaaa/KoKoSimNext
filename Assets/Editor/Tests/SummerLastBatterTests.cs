using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Match;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 夏の最後の打者が三振で倒れたとき、対決ビューのまま膝から崩れ落ちる（2026-12-30 オーナー決定）。
    /// 回し方: python3 tools/run-editmode-tests.py SummerLastBatterTests
    /// </summary>
    public class SummerLastBatterTests
    {
        private const float Dt = 1f / 60f;

        private static float Height(DuelStageRig rig, HumanBodyBones bone)
            => rig.BatterAnimator.GetBoneTransform(bone).position.y - rig.StageRoot.position.y;

        /// <summary>一拍おいて膝が着き、うなだれる。左打者でも、見逃しでも同じ。カメラは動かない。次の打席では元の構えに戻る。</summary>
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void TheBatterDropsToHisKnees_WithoutMovingTheCamera(bool left, bool called)
        {
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            rig.EnsureSize(960, 540);
            rig.SetHandedness(left, false);
            rig.ResetForNewPlateAppearance();
            for (int i = 0; i < 10; i++) rig.Tick(Dt);
            float standing = Height(rig, HumanBodyBones.Head);
            var camera = rig.StageRoot.GetComponentInChildren<Camera>().transform;
            var view = (camera.position, camera.rotation);

            rig.OnPitchReleased(-1f, called ? DuelPitchOutcome.CalledStrike : DuelPitchOutcome.SwingMiss, new DuelPitchFlight(0f, 0.85f, 0f, 0.85f, 0.45f, 0.4f, 0.1f, 138f),
                null, false, called);
            rig.ArmBatterCollapse();
            Assert.That(rig.BatterCollapsing, Is.False, "球が届くまでは打席に立っている");
            float t = 0f;
            while (!rig.BatterCollapsing && t < 4f) { rig.Tick(Dt); t += Dt; }
            Assert.That(rig.BatterCollapsing, Is.True);
            Assert.That(t, Is.EqualTo(0.45f + 0.5f).Within(0.06f), "空振りでも見逃しでも、球が届いて0.5秒で崩れ始める");
            var toe = rig.BatterAnimator.GetBoneTransform(HumanBodyBones.RightToes);
            for (float u = 0f; u < 0.6f; u += Dt) rig.Tick(Dt);
            var planted = toe.position;
            foreach (var knee in new[] { HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg })
                Assert.That(Height(rig, knee), Is.InRange(0.02f, 0.16f), "膝が地面に着く（めり込まない）: " + knee);
            for (float u = 0f; u < 1.2f; u += Dt) rig.Tick(Dt);
            Assert.That(Height(rig, HumanBodyBones.Head), Is.LessThan(standing * 0.6f), "うなだれる");
            foreach (var hand in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
                Assert.That(Height(rig, hand), Is.InRange(0.02f, 0.2f), "両手が地面に着く: " + hand);
            Assert.That(Vector3.Distance(planted, toe.position), Is.LessThan(0.03f), "膝をついた後、足が滑らない");
            Assert.That((camera.position, camera.rotation), Is.EqualTo(view), "対決ビューのまま");

            rig.FreezeForGameEnd();
            for (int i = 0; i < 40; i++) rig.Tick(Dt);
            Assert.That(Height(rig, HumanBodyBones.Head), Is.LessThan(standing * 0.6f), "ゲームセットの間も崩れたまま");

            rig.ResetForNewPlateAppearance();
            for (int i = 0; i < 40; i++) rig.Tick(Dt);
            Assert.That(rig.BatterCollapsing, Is.False);
            Assert.That(Height(rig, HumanBodyBones.Head), Is.EqualTo(standing).Within(0.12f), "次の打席では構えに戻る");
        }

        /// <summary>崩れ落ちるのは、負けたら3年生が引退する夏の大会だけ。</summary>
        [TestCase(TournamentKind.Summer, true)]
        [TestCase(TournamentKind.SummerKoshien, true)]
        [TestCase(TournamentKind.Autumn, false)]
        [TestCase(TournamentKind.SenbatsuKoshien, false)]
        public void OnlySummerGames_AreTheLastOnes(TournamentKind kind, bool last)
        {
            SaveGameIO.ResetForNewGame();
            try
            {
                var field = new List<School> { NationService.ManagerSchool() };
                foreach (var s in NationService.Nation.Schools)
                    if (s.Id != NationService.ManagerSchoolId && field.Count < 4) field.Add(s);
                var session = GameSession.Current;
                session.EnterTournament(kind, "検証の大会", new TournamentRunner(field, field[0], new NationCoefficients(),
                    new Xoshiro256Random(1), new TournamentSchedule(), "検証の大会", new PlayerMatchResolver()), field);
                Assert.That(MatchStartFlow.TournamentRequest(session, session.BeginMatch()).LastSummerGame, Is.EqualTo(last));
            }
            finally { SaveGameIO.ResetForNewGame(); }
        }
    }
}
