using System.Collections.Generic;
using KokoSim.Unity.Match;
using KokoSim.UnityEditorTools;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 対決ビューの「絵でしか気づけない」実害の見張り（.claude/rules/3d-character.md の掟を検査にしたもの）。
    /// どれも壊れても例外もログも出ず、絵が少し変になるだけだった。素体・装備が無い環境（購入資産の無い端末）では
    /// リグが組めないので Ignore する＝失敗ではなく「この端末では測れない」。
    /// 回し方: Unity の Test Runner（EditMode）か MCP の run_tests。
    ///
    /// ここに置くのは「実装を壊したら赤くなる」ことを確かめた検査だけ（2026-11-17 に1本ずつ壊して確認）。
    /// 捕手の接地（issue #607）は入れていない: 接地補正が毎コマ最後に掛かるので、測った時点の浮きは
    /// 基準が汚れていても常に 0 になり、不具合を戻しても赤くならなかった。#607 は CatcherFloatProbe の実測で見る。
    /// </summary>
    public class DuelStageGuardTests
    {
        private DuelStageRig _rig;

        /// <summary>
        /// テストごとに組み直す。1つのリグを使い回すと、別のテストがリグを組んで片付けたときに
        /// こちらの役者まで消えた（2026-11-17 実測）＝テスト同士を独立にする。
        /// </summary>
        [SetUp]
        public void BuildRig()
        {
            _rig = new DuelStageRig();
            if (!_rig.Available)
            {
                _rig.Dispose();
                _rig = null;
                return;
            }
            _rig.EnsureSize(320, 180);
            // 構えまで流す（素立ちのTポーズのままだと「顔の向き」が意味を持たない）
            float step = 1f / DuelStageRig.PoseFps;
            for (int i = 0; i < 24; i++) _rig.Tick(step);
        }

        [TearDown]
        public void DisposeRig()
        {
            _rig?.Dispose();
            _rig = null;
        }

        private DuelStageRig Rig
        {
            get
            {
                if (_rig == null) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
                return _rig;
            }
        }

        // ---- issue #3095（対決ビューの軽いバグ） ----

        [Test]
        public void CutbackToNextWindup_HoldsBallInHand()
        {
            var rig = Rig;
            rig.HideBall();   // 前の球が終わって球が手に無い状態
            Assert.That(rig.PitcherBallHeldForTest, Is.False);
            rig.SetCutCountdownForTest(0.01f);
            rig.Tick(0.05f);
            Assert.That(rig.HasCutToNextWindup, Is.True);
            Assert.That(rig.PitcherBallHeldForTest, Is.True, "2球目以降の振りかぶりで手の中に球が無い");
        }

        [Test]
        public void CutbackToNextWindup_FoldsBattedBallAndRestoresBallScale()
        {
            var rig = Rig;
            rig.SetBattedTForTest(0.3f);   // ファウルの直後＝前の打球の表示が続いている
            rig.SetCutCountdownForTest(0.01f);
            rig.Tick(0.05f);
            Assert.That(rig.BattedActiveForTest, Is.False, "打球の表示が畳まれず、手の球へ打球の位置が書かれる");
            Assert.That(rig.PitcherBallHeldForTest, Is.True);
            Assert.That(rig.BallLocalScaleForTest, Is.EqualTo(rig.BallRealDiameterForTest).Within(1e-5f), "手の中の球が実寸でない");
        }

        [Test]
        public void ResetForNewPlateAppearance_ResetsUmpireSpeed()
        {
            var rig = Rig;
            rig.UmpireSpeedForTest = 2.1f;
            rig.ResetForNewPlateAppearance();
            Assert.That(rig.UmpireSpeedForTest, Is.EqualTo(1f), "球審のコールの倍率が待機へ残る");
        }

        [Test]
        public void MultiFrameTick_KeepsPoseAdvancedFromEarlierFrame()
        {
            var rig = Rig;
            float step = 1f / DuelStageRig.PoseFps;
            // 1コマ目は書き直し・2コマ目は間引きで書き直さない。印が最後のコマで消えると補正が抜ける
            rig.SetBatterThinningForTest(2f * step, step);
            rig.Tick(2f * step + 0.002f);
            Assert.That(rig.BatterPoseAdvancedForTest, Is.True, "2コマ進んだ Tick で前のコマの書き直しの印が消えた");
        }

        /// <summary>
        /// 1回の Tick で2コマ進んで据え置き（振り切り）へ入っても、1コマずつ進めたときと骨の位置が同じ。
        /// 1コマ目で据え置きへ入り2コマ目で書き直しの印が消えると、補正の無い姿勢で固まる。どちらのコマで入るかは
        /// 位相しだいなので、頭を1コマずらした2通りを回す。
        /// </summary>
        [TestCase(0)]
        [TestCase(1)]
        public void MultiFrameTick_EnteringSwingHold_BonesMatchSingleFrameTicks(int leadFrames)
        {
            var rig = Rig;
            var single = BonesAtSwingHold(rig, 1, 0);
            var multi = BonesAtSwingHold(rig, 2, leadFrames);
            Assert.That(multi.Length, Is.EqualTo(single.Length));
            // 先頭は腰。腰からの位置で比べる（足の運びが1コマずれるぶんの平行移動は見ない）。末尾のバットは両手から組むので外す
            for (int i = 1; i < multi.Length - 1; i++)
                Assert.That(Vector3.Distance(multi[i] - multi[0], single[i] - single[0]), Is.LessThan(0.01f), $"骨{i}の位置が1コマずつと違う");
        }

        /// <summary>空振りさせ、振り切りの据え置きへ入った瞬間の打者の骨の位置（ステージ座標）。</summary>
        private static Vector3[] BonesAtSwingHold(DuelStageRig rig, int framesPerTick, int leadFrames)
        {
            float step = 1f / DuelStageRig.PoseFps;
            rig.ResetForNewPlateAppearance();
            for (int i = 0; i < 24; i++) rig.Tick(step);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.SwingMiss, new DuelPitchFlight(0f, 0.7f, 0f, 0.7f, 0.5f, 0.3f, 0f));
            for (int i = 0; i < leadFrames; i++) rig.Tick(step);
            for (int i = 0; i < 60 && !rig.BatterHolding; i++) rig.Tick(framesPerTick * step);
            Assert.That(rig.BatterHolding, Is.True, "前提: 振り切りの据え置きに入った");
            return rig.HbBatterPoseForTest();
        }

        /// <summary>
        /// 横へ外れた遅い球のあと、捕手は次のリリースまでに構えの位置へ戻り切る。カットバックで球を投手の手へ戻すときに
        /// 体寄せの戻りまで打ち切ると、外れた側へ最大20cmずれたまま固まる。
        /// </summary>
        [TestCase(0.35f)]
        [TestCase(-0.35f)]
        public void CutbackToNextWindup_LetsCatcherFinishReturning(float missX)
        {
            var rig = Rig;
            const float dt = 1f / 60f;
            rig.OnPitchReleased(DuelStageRig.DefaultPitchInterval, DuelPitchOutcome.CalledStrike,
                new DuelPitchFlight(missX, 0.7f, 0f, 0.7f, 0.66f, 0.3f, 0f));
            float widest = 0f;
            for (float t = 0f; t < DuelStageRig.DefaultPitchInterval - 2f * dt; t += dt)
            {
                rig.Tick(dt);
                widest = Mathf.Max(widest, Mathf.Abs(rig.CatcherXFromBaseForTest));
            }
            Assert.That(widest, Is.GreaterThan(0.2f), "前提: 捕手が外れた球へ体を寄せた");
            Assert.That(rig.HasCutToNextWindup, Is.True, "前提: 次の振りかぶりへ入った");
            Assert.That(rig.PitcherBallHeldForTest, Is.True);
            Assert.That(Mathf.Abs(rig.CatcherXFromBaseForTest), Is.LessThan(0.01f), "捕手が構えの位置へ戻り切っていない");
        }

        /// <summary>攻撃伝令の場面の間も、奥の捕手の素手は場面の前と同じ所（腰の後ろ）にある（#2244 の補正が抜けない）。</summary>
        [TestCase(false, TestName = "OffenseTimeout_CatcherBareHandStaysBehind_RightBatter")]
        [TestCase(true, TestName = "OffenseTimeout_CatcherBareHandStaysBehind_LeftBatter")]
        public void OffenseTimeout_CatcherBareHandStaysBehind(bool batterLeft)
        {
            var rig = Rig;
            rig.SetHandedness(batterLeft, false);
            float step = 1f / DuelStageRig.PoseFps;
            for (int i = 0; i < 24; i++) rig.Tick(step);
            var before = rig.CatcherBareHandFromHipsForTest;
            if (!rig.BeginOffenseTimeoutScene()) Assert.Ignore("攻撃伝令の場面が組めない（収録未導入の端末）");
            float worst = 0f;
            for (float t = 0f; t < 40f && !rig.TimeoutSceneDone; t += step)
            {
                rig.Tick(step);
                worst = Mathf.Max(worst, Vector3.Distance(rig.CatcherBareHandFromHipsForTest, before));
            }
            Assert.That(rig.TimeoutSceneDone, "場面が終わらない");
            Assert.That(worst, Is.LessThan(0.05f), $"場面の間に捕手の素手が {worst * 100f:F0}cm 動いた");
        }

        // ---- issue #3096（守備ビューの名札と重さ） ----

        /// <summary>
        /// フェンス高だけ違う球場（甲子園・神宮など）では、fence_outfield 以外の部品を複製しない（#3096）。
        /// 水平が違えば従来どおり全部複製する。
        /// </summary>
        [Test]
        public void PartNeedsWarp_FenceHeightOnly_OnlyOutfieldFence()
        {
            var rig = Rig;
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            void Set(string n, object v) => typeof(DuelStageRig).GetField(n, flags).SetValue(rig, v);
            var baseField = new KokoSim.Engine.Match.Field.FieldGeometry();
            Set("BakedLeftM", (float)baseField.LeftFenceM);
            Set("BakedRightM", (float)baseField.RightFenceM);
            Set("BakedCenterM", (float)baseField.CenterFenceM);
            Set("BakedFenceHeightM", (float)baseField.FenceHeightM);

            Set("_field", new KokoSim.Engine.Match.Field.FieldGeometry { FenceHeightM = baseField.FenceHeightM + 0.8 });
            Assert.IsFalse(rig.PartNeedsWarp("stand_outfield"), "高さだけ違うなら外野スタンド（ボールを止める面を含む）は複製しない");
            Assert.IsTrue(rig.PartNeedsWarp("fence_outfield"), "フェンス本体は高さを伸ばす");

            Set("_field", new KokoSim.Engine.Match.Field.FieldGeometry { CenterFenceM = baseField.CenterFenceM + 3 });
            Assert.IsTrue(rig.PartNeedsWarp("stand_outfield"), "水平が違えば従来どおり複製する");

            Set("_field", baseField);
            Assert.IsFalse(rig.PartNeedsWarp("fence_outfield"), "焼いたままなら何も複製しない");
        }

        /// <summary>画面の外の役者は名札の枠を使わせない（#3096）。</summary>
        [Test]
        public void FieldLabel_OffScreenActorsAreDropped()
        {
            Assert.IsTrue(DuelStageRig.IsLabelOnScreen(0.5f, 0.5f));
            Assert.IsTrue(DuelStageRig.IsLabelOnScreen(-0.02f, 1.05f), "端の余白内は出す");
            Assert.IsFalse(DuelStageRig.IsLabelOnScreen(-0.2f, 0.5f));
            Assert.IsFalse(DuelStageRig.IsLabelOnScreen(1.2f, 0.5f));
            Assert.IsFalse(DuelStageRig.IsLabelOnScreen(0.5f, -0.1f));
            Assert.IsFalse(DuelStageRig.IsLabelOnScreen(0.5f, 1.3f));
        }

        // ---- 本塁まわりの地面の絵（【試作】DuelStageRig.GroundDecal.cs） ----

        /// <summary>
        /// 白線・本塁・打席の枠・塁が、本塁まわりの地面の絵より後に描かれること。絵は深度を書かず
        /// Offset で地面に勝たせているので、白線より後に描くと地面をなめる角度（守備カメラの三塁線）で
        /// 白線の上に塗られ、線が消えて絵の中のぼけた線だけが見えていた（2026-12-05 撮影で発見）。
        /// </summary>
        [Test]
        public void GroundMarkings_DrawAfterGroundDecal()
        {
            if (!Rig.GroundDecalDrawOrderForCapture(out int decal, out int marking, out int count))
                Assert.Ignore("本塁まわりの地面の絵が無い（Resources/DuelGround_standard が未導入の端末）");
            Assert.That(count, Is.GreaterThan(0), "白線・本塁の部品が見つからない（部品名が変わった？）");
            Assert.That(marking, Is.GreaterThan(decal),
                "白線・本塁が地面の絵より先に描かれている＝浅い角度で白線が絵に塗りつぶされる");
        }

        // ---- 顔の向き（素体ごとにバインドポーズの顔向きの符号が違う。design-18 §3.2.1） ----

        /// <summary>
        /// 構えの役者の顔が、相手のほうを向いていること。顔の前（HeadFwdLocal）の符号を
        /// 取り違えると、被り物は顔の前に合わせて付くので**帽子ごと後ろを向く**（後ろ被り）。
        /// 被り物と顔の前を比べても両方一緒に裏返るので検出できない＝相手の位置と比べる。
        /// 符号は素体ごとに違う: 捕手・投手は購入素体（+Z）、球審は U2 素体（-Z）＝両方の分岐を1人ずつ見る。
        /// 打者は入れない: 「投手を見る」首の補正が顔の前を投手へ向け直すので、符号を取り違えても
        /// この測り方では投手を向いたままになる（顔の実物だけが後ろを向く。2026-11-17 に壊して確かめた）。
        /// </summary>
        [TestCase(2, 1, 0.5f, TestName = "Catcher_FacesPitcher")]
        [TestCase(1, 2, 0.5f, TestName = "Pitcher_FacesCatcher")]
        [TestCase(4, 1, 0.5f, TestName = "Umpire_FacesPitcher")]
        public void Actor_FacesItsOpponent(int who, int toward, float minDot)
        {
            Assert.That(Rig.HeadFrameForCapture(who, out var center, out var fwd, out _), "頭の枠が取れない");
            Assert.That(Rig.HeadFrameForCapture(toward, out var target, out _, out _), "相手の頭の枠が取れない");
            var to = target - center;
            to.y = 0f;
            fwd.y = 0f;
            float dot = Vector3.Dot(fwd.normalized, to.normalized);
            Assert.That(dot, Is.GreaterThan(minDot),
                $"顔が相手を向いていない（水平の内積 {dot:F2}。負なら後ろ向き＝素体の顔向きの符号の取り違え）");
        }

        // ---- グラブをはめた手を描かない（HideGloveHand。issue #913） ----

        /// <summary>
        /// グラブ・ミットをはめた手（左手とその子孫の骨）に重み0.5以上の頂点が、どの三角形にも使われていないこと。
        /// 体メッシュが読めないと**エラーも出ずに手が残る**（2026-11-14 実害）。
        /// </summary>
        [TestCase(2, TestName = "Catcher_MittHandIsHidden")]
        [TestCase(1, TestName = "Pitcher_GloveHandIsHidden")]
        public void GloveHand_IsNotDrawn(int who)
        {
            var animator = Rig.ActorAnimatorForCapture(who);
            Assert.That(animator, Is.Not.Null, "役者が組めていない");
            var hand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Assert.That(hand, Is.Not.Null, "左手の骨が無い");

            int handVerts = 0, drawnHandTris = 0;
            foreach (var smr in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                var isHand = HandVertices(mesh, smr.bones, hand, out int count);
                if (count == 0) continue;
                handVerts += count;
                var tris = mesh.triangles;
                for (int i = 0; i < tris.Length; i += 3)
                    if (isHand[tris[i]] || isHand[tris[i + 1]] || isHand[tris[i + 2]]) drawnHandTris++;
            }
            Assert.That(handVerts, Is.GreaterThan(0), "手の頂点が1つも見つからない（検査が空振りしている）");
            Assert.That(drawnHandTris, Is.Zero, $"グラブをはめた手の三角形が {drawnHandTris} 枚描かれている");
        }

        private static bool[] HandVertices(Mesh mesh, Transform[] bones, Transform hand, out int count)
        {
            count = 0;
            var result = new bool[mesh.vertexCount];
            if (bones == null || bones.Length == 0) return result;
            var isHandBone = new bool[bones.Length];
            for (int i = 0; i < bones.Length; i++)
                isHandBone[i] = bones[i] != null && (bones[i] == hand || bones[i].IsChildOf(hand));
            var weights = mesh.boneWeights;
            if (weights == null || weights.Length != mesh.vertexCount) return result;
            for (int v = 0; v < weights.Length; v++)
            {
                var w = weights[v];
                float sum = 0f;
                if (w.boneIndex0 < isHandBone.Length && isHandBone[w.boneIndex0]) sum += w.weight0;
                if (w.boneIndex1 < isHandBone.Length && isHandBone[w.boneIndex1]) sum += w.weight1;
                if (w.boneIndex2 < isHandBone.Length && isHandBone[w.boneIndex2]) sum += w.weight2;
                if (w.boneIndex3 < isHandBone.Length && isHandBone[w.boneIndex3]) sum += w.weight3;
                if (sum >= 0.5f) { result[v] = true; count++; }
            }
            return result;
        }

        // ---- 配列で渡す色のガンマ→リニア変換（design-18 §3.5.1） ----

        /// <summary>
        /// 領域色の配列（_RegionColors）がリニアへ変換して渡されていること。SetColorArray は自動変換しないので、
        /// 素通しすると暗い色ほど持ち上がり、黒（ベルトの #23242A）が中間グレーに見える（2026-07-29 実害）。
        /// ベルトは全役割・全校で固定の黒なので、どのマテリアルでも同じ値になるはず。
        /// </summary>
        [Test]
        public void RegionColors_ArePassedInLinearSpace()
        {
            var black = new Color(0x23 / 255f, 0x24 / 255f, 0x2A / 255f);
            var expected = QualitySettings.activeColorSpace == ColorSpace.Linear ? black.linear : black;
            int belt = (int)DuelUniformMeshBuilder.Region.Belt;
            int checkedMaterials = 0;
            for (int who = 0; who <= 2; who++)
            {
                var animator = Rig.ActorAnimatorForCapture(who);
                if (animator == null) continue;
                foreach (var r in animator.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    // 配列は Properties に宣言できないので HasProperty では引けない＝配列そのものの有無で見分ける
                    var colors = m.GetColorArray("_RegionColors");
                    if (colors == null || colors.Length <= belt) continue;
                    checkedMaterials++;
                    var c = colors[belt];
                    Assert.That(c.r, Is.EqualTo(expected.r).Within(0.002f), $"ベルトの赤が変換されていない（{m.name}）");
                    Assert.That(c.g, Is.EqualTo(expected.g).Within(0.002f), $"ベルトの緑が変換されていない（{m.name}）");
                    Assert.That(c.b, Is.EqualTo(expected.b).Within(0.002f), $"ベルトの青が変換されていない（{m.name}）");
                }
            }
            Assert.That(checkedMaterials, Is.GreaterThan(0), "領域塗り分けのマテリアルが1つも見つからない（検査が空振りしている）");
        }

        // ---- ビルド同梱の索引に載せるクリップの一覧（RequiredClipNames）の漏れ ----

        /// <summary>
        /// リグが持つクリップ名の表（<c>…ClipName</c>・<c>…ClipNames</c>・<c>Name</c>/<c>Clip</c> を持つ表や1件物）が
        /// すべて <see cref="DuelStageRig.RequiredClipNames"/> に載っていること。漏れたクリップはビルド同梱の索引に入らず、
        /// <b>ビルドでだけ</b>読めない（エディタは索引を通さず読むので絵では気づけない）。実害: 振り返り・背走・
        /// 横歩き・走り出し・ジャンピングキャッチ・はじく・捕逸の10表が漏れていて、ブラウザ版で外野手が
        /// 待機の姿勢のまま滑っていた（#1323）。新しい表を足したら一覧にも足す。
        /// </summary>
        [Test]
        public void EveryClipTableOfTheRig_IsInTheCatalogList()
        {
            var required = new HashSet<string>(DuelStageRig.RequiredClipNames());
            var missing = new List<string>();
            int seen = 0;
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var f in typeof(DuelStageRig).GetFields(F))
            {
                if (f.Name == "ClipFbxSources") continue;   // クリップ名ではなく供給元 FBX の置き場所
                object v;
                try { v = f.GetValue(null); } catch { continue; }
                if (v == null) continue;
                foreach (var name in ClipNamesIn(f.Name, v))
                {
                    if (string.IsNullOrEmpty(name)) continue;
                    seen++;
                    if (!required.Contains(name)) missing.Add(f.Name + ": " + name);
                }
            }
            Assert.That(seen, Is.GreaterThan(50), "クリップ名の表を拾えていない（検査が空振りしている）");
            Assert.That(missing, Is.Empty, "ビルド同梱の索引から漏れるクリップ（RequiredClipNames に足す）");
        }

        private static IEnumerable<string> ClipNamesIn(string fieldName, object v)
        {
            if (v is string s) { if (fieldName.EndsWith("ClipName")) yield return s; yield break; }
            if (v is string[] arr) { if (fieldName.Contains("Clip")) foreach (var n in arr) yield return n; yield break; }
            if (v is System.Array a)
            {
                var member = ClipMember(a.GetType().GetElementType());
                if (member == null) yield break;
                foreach (var e in a) yield return (string)member.GetValue(e);
                yield break;
            }
            var t = v.GetType();
            if (t.IsPrimitive || t.IsEnum || t.Namespace == null || !t.Namespace.StartsWith("KokoSim")) yield break;
            var one = ClipMember(t);
            if (one != null) yield return (string)one.GetValue(v);
        }

        /// <summary>表の要素のうちクリップ名を持つ欄（Name か Clip の文字列）。</summary>
        private static System.Reflection.FieldInfo ClipMember(System.Type t)
        {
            var m = t.GetField("Name") ?? t.GetField("Clip");
            return m != null && m.FieldType == typeof(string) ? m : null;
        }

        // ---- 装備メッシュは1サブメッシュ（DuelGearMeshes.LoadMeters。design-18 §3.3.2） ----

        /// <summary>
        /// まとめる処理そのもの。今ある装備ファイルは取り込み前のデシメートで1サブメッシュになっていて、
        /// 下の getter の検査だけでは、まとめる処理が消えても気づけない（2026-11-17 に壊して確かめた）。
        /// </summary>
        [Test]
        public void MergeSubmeshes_JoinsAllTrianglesIntoOne()
        {
            var mesh = new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.forward, Vector3.one },
                subMeshCount = 2,
            };
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 1, 3, 4, 2, 3, 4 }, 1);
            try
            {
                DuelGearMeshes.MergeSubmeshes(mesh);
                Assert.That(mesh.subMeshCount, Is.EqualTo(1));
                Assert.That(mesh.GetTriangles(0).Length, Is.EqualTo(9), "2つ目のサブメッシュの三角形が落ちた");
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        /// <summary>
        /// 装備は1マテリアルで描くので、2つ目以降のサブメッシュは**黙って描かれない**
        /// （購入グラブのウェブが丸ごと消えていた。2026-11-14 実害）。読めた装備はすべて1サブメッシュであること。
        /// </summary>
        [Test]
        public void GearMeshes_AreSingleSubmesh()
        {
            var gear = new Dictionary<string, Mesh>
            {
                ["Cap"] = DuelGearMeshes.Cap(),
                ["CatcherMask"] = DuelGearMeshes.CatcherMask(),
                ["CatcherHelmet"] = DuelGearMeshes.CatcherHelmet(),
                ["BatterHelmet"] = DuelGearMeshes.BatterHelmet(),
                ["Chest"] = DuelGearMeshes.Chest(),
                ["Glove"] = DuelGearMeshes.Glove(),
                ["Mitt"] = DuelGearMeshes.Mitt(),
                ["LegGuard"] = DuelGearMeshes.LegGuard(),
            };
            int loaded = 0;
            foreach (var kv in gear)
            {
                if (kv.Value == null) continue;
                loaded++;
                Assert.That(kv.Value.subMeshCount, Is.EqualTo(1), $"{kv.Key} が {kv.Value.subMeshCount} サブメッシュのまま");
            }
            Assert.That(loaded, Is.GreaterThan(0), "装備メッシュが1つも読めない（検査が空振りしている）");
        }

        /// <summary>
        /// ビルドと同じ経路（索引だけ）で、リポジトリにある装備がすべて読めること。装備のロードが
        /// エディタ限定だった間、ビルドではグラブ・ミット・マスク・レガースが全部プリミティブに落ちていた
        /// （ブラウザ版で発覚・#1323。エディタの絵では気づけない）。索引は gitignore（購入資産の参照を含む）なので、
        /// 無い環境では検査しない。
        /// </summary>
        [Test]
        public void GearMeshes_LoadFromCatalogLikeABuild()
        {
            Assume.That(DuelStageRig.Catalog, Is.Not.Null, "ビルド同梱の索引が無い環境（購入資産なし）");
            bool prev = DuelTuning.ForceCatalogOnly;
            DuelTuning.ForceCatalogOnly = true;
            DuelGearMeshes.ClearCache();
            try
            {
                var gear = new Dictionary<string, Mesh>
                {
                    ["Cap"] = DuelGearMeshes.Cap(),
                    ["CatcherMask"] = DuelGearMeshes.CatcherMask(),
                    ["CatcherHelmet"] = DuelGearMeshes.CatcherHelmet(),
                    ["BatterHelmet"] = DuelGearMeshes.BatterHelmet(),
                    ["Chest"] = DuelGearMeshes.Chest(),
                    ["Glove"] = DuelGearMeshes.Glove(),
                    ["Mitt"] = DuelGearMeshes.Mitt(),
                    ["LegGuard"] = DuelGearMeshes.LegGuard(),
                };
                foreach (var kv in gear)
                    Assert.That(kv.Value, Is.Not.Null,
                        $"{kv.Key} が索引から読めない＝ビルドでプリミティブに落ちる（KokoSim/Duel/F8 ビルド同梱の索引を焼く）");
            }
            finally
            {
                DuelTuning.ForceCatalogOnly = prev;
                DuelGearMeshes.ClearCache();
            }
        }

        /// <summary>
        /// リリースの頭出し（<see cref="DuelStageRig.OnPitchReleased(float,DuelPitchOutcome)"/>）は骨を書き直す＝
        /// 首の補正も当て直す。抜けると、リリースのコマから次の12fpsのコマまで収録のままの首が映る（issue #2925）。
        /// <c>Tick</c> の前に、いまの首のひねり（turn）が補正の目標（tgt）と一致していること。
        /// </summary>
        [Test]
        public void PitchRelease_ReappliesNeckFix_BeforeNextTick()
        {
            var rig = Rig;
            for (int i = 0; i < 30; i++) rig.Tick(1f / 60f);
            rig.OnPitchReleased(0f, DuelPitchOutcome.CalledStrike);
            string diag = rig.SetHeadDiagForCapture();
            var m = System.Text.RegularExpressions.Regex.Match(diag, @"tgt=(-?[\d.]+) turn=(-?[\d.]+)");
            Assert.That(m.Success, $"診断が読めない: {diag}");
            float tgt = float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            float turn = float.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(turn, tgt)), Is.LessThan(2f),
                $"リリース直後の首が補正されていない（turn={turn:F1} tgt={tgt:F1}）: {diag}");
        }

        // ---- インプレー打球の据え置き（issue #481 / #1099） ----

        /// <summary>
        /// 打球を仕込んだ球が、接触の直前（まだ打球へ乗り換えていない）にあるとき、
        /// <see cref="DuelStageRig.BattedOutOfFrame"/> は「画面外」を返してはいけない（issue #1099）。
        /// 呼び出し側の時計（<c>MatchLiveController._pitchClock</c>）は rig の球の時計より
        /// 1フレーム未満だけ先に進むので、判定のフレームでは接触前であることがある。
        /// そこで「画面外」と返すと据え置きが始まらず、打球を1コマも描かずに守備ビューへ切り替わる。
        /// </summary>
        [Test]
        public void BattedOutOfFrame_IsFalse_WhileBattedBallAwaitsContact()
        {
            var rig = Rig;
            // センター返しのゴロ（本塁→中堅。打者の正面を転がる＝しばらく画面に残る打球）
            var grounder = new KokoSim.Engine.Match.Timeline.Playback.RollSegment(
                t0: 0, x0: 0, y0: 0, dx: 0, dy: 1, v0: 30, a: -6, dur: 2.0, hop: 0.3);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.InPlayContact, null, grounder);

            // 接触（＝判定の瞬間）のわずか手前まで進める
            float contact = rig.CallMomentSeconds;
            float dt = 1f / 120f;
            float t = 0f;
            while (t + dt < contact - 0.002f) { rig.Tick(dt); t += dt; }

            Assert.That(rig.BattedElapsedSeconds, Is.LessThan(0f), "前提: まだ打球へ乗り換えていない");
            Assert.That(rig.BattedOutOfFrame, Is.False,
                "接触前の打球を「もう画面外」と扱うと、据え置きが始まらず打球が1コマも描かれない");

            // 接触を越えれば打球が始まり、打点は画面の中＝ここでも「画面内」
            rig.Tick(0.02f);
            Assert.That(rig.BattedElapsedSeconds, Is.GreaterThanOrEqualTo(0f), "前提: 接触を越えて打球が始まった");
            Assert.That(rig.BattedOutOfFrame, Is.False, "打った直後の打球は画面の中にある");
        }

        /// <summary>
        /// 対決ビューのファウルの打球は、打点から離れていく一方で、途中で打点の側へ戻ってこない（issue #1074「跳ね返る」）。
        /// engine が作るファウルの再生（BuildFoulFlight）の打球区間をそのまま乗せ、水平距離の推移を測る。
        /// </summary>
        [TestCase(30f, 2f, 60f)]     // 一塁側への低い当たり（転がり）
        [TestCase(30f, 2f, -60f)]    // 三塁側への低い当たり
        [TestCase(25f, -5f, 100f)]   // 後ろへのボテボテ
        [TestCase(30f, 10f, 150f)]   // 真後ろへのライナー
        [TestCase(28f, 35f, 120f)]   // 後ろへの飛球
        [TestCase(20f, 5f, 50f)]     // ライン際の弱い当たり
        public void FoulBall_NeverComesBackTowardTheBat(float exitMps, float launchDeg, float bearingDeg)
        {
            var rig = Rig;
            var ball = new KokoSim.Engine.Match.Batting.BattedBall
                { ExitVelocityMps = exitMps, LaunchAngleDeg = launchDeg, BearingDeg = bearingDeg };
            var tl = KokoSim.Engine.Match.Timeline.TimelineBuilder.BuildFoulFlight(ball,
                new KokoSim.Engine.Match.Pitching.Aerodynamics(), new KokoSim.Engine.Match.Fielding.FieldingCoefficients(),
                new KokoSim.Engine.Match.Field.FieldGeometry(), false, false, false);
            var play = KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.FoulContact, null, play.Ball[1]);
            // 接触まで進める（打点合わせの補正は接触の瞬間に決まる）
            for (int i = 0; i < 400 && rig.BattedElapsedSeconds < 0f; i++) rig.Tick(1f / 240f);
            Assert.That(rig.BattedElapsedSeconds, Is.GreaterThanOrEqualTo(0f), "前提: 打球になった");

            var start = rig.BattedPointForCapture(0f).Value;
            float prev = 0f, worst = 0f, worstAt = 0f;
            for (float t = 0f; t <= 1.5f; t += 1f / 120f)
            {
                var p = rig.BattedPointForCapture(t).Value;
                float d = new Vector2(p.x - start.x, p.z - start.z).magnitude;
                if (prev - d > worst) { worst = prev - d; worstAt = t; }
                prev = Mathf.Max(prev, d);
            }
            Assert.That(worst, Is.LessThan(0.05f),
                $"打球が打点の側へ {worst:F2}m 戻った（t={worstAt:F2}s）");
        }

        /// <summary>
        /// 接触直後の打球は描く位置だけ接触点から追い付く（issue #1766 C案）。最初のコマは軌道（物理）より接触点に近く、
        /// 0.09 秒を過ぎれば軌道に重なる＝打球の時刻・物理はずらさない。
        /// </summary>
        [TestCase(40f, 8f, 150f)]    // 真後ろへの鋭いライナー
        [TestCase(38f, 5f, -30f)]    // 三塁側への鋭いライナー（画面に残る向き。-70°は球が画面外へ消えて検査が空振りした）
        public void BattedBall_EasesAwayFromContact_ThenRejoinsTheTrajectory(float exitMps, float launchDeg, float bearingDeg)
        {
            var rig = Rig;
            var ball = new KokoSim.Engine.Match.Batting.BattedBall
                { ExitVelocityMps = exitMps, LaunchAngleDeg = launchDeg, BearingDeg = bearingDeg };
            var tl = KokoSim.Engine.Match.Timeline.TimelineBuilder.BuildFoulFlight(ball,
                new KokoSim.Engine.Match.Pitching.Aerodynamics(), new KokoSim.Engine.Match.Fielding.FieldingCoefficients(),
                new KokoSim.Engine.Match.Field.FieldGeometry(), false, false, false);
            var play = KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.FoulContact, null, play.Ball[1]);
            for (int i = 0; i < 400 && rig.BattedElapsedSeconds < 0f; i++) rig.Tick(1f / 240f);
            Assert.That(rig.BattedElapsedSeconds, Is.GreaterThanOrEqualTo(0f), "前提: 打球になった");

            var contact = rig.BattedPointForCapture(0f).Value;
            rig.Tick(1f / 60f);
            float t = rig.BattedElapsedSeconds;
            Assert.That(t, Is.LessThan(0.09f), "前提: まだ接触直後");
            var shown = rig.BallLocalForCapture;
            Assert.That(shown.HasValue, "前提: 接触直後のコマに球が描かれている（画面外で消えると検査が空振りする）");
            var truth = rig.BattedPointForCapture(t).Value;
            Assert.That(Vector3.Distance(shown.Value, contact), Is.LessThan(Vector3.Distance(truth, contact) * 0.6f),
                "接触直後の最初のコマは、軌道より接触点の近くに描く");
            for (int i = 0; i < 6; i++) rig.Tick(1f / 60f);
            Assert.That(rig.BattedElapsedSeconds, Is.GreaterThan(0.09f));
            var later = rig.BallLocalForCapture;
            Assert.That(later.HasValue, "前提: 0.09秒後も球が描かれている（画面外で消えると検査が空振りする）");
            Assert.That(Vector3.Distance(later.Value, rig.BattedPointForCapture(rig.BattedElapsedSeconds).Value), Is.LessThan(1e-3f),
                "0.09秒を過ぎたら軌道に重なる");
        }

        /// <summary>
        /// 叩きつけた速いファウルは着地点（セグメントの終わり）で止まる。そのとき球が宙に残ったまま真下へ落ちる
        /// （自由落下のままだと打点 0.7m から落ちきるのに 0.38 秒かかり、水平は 0.1 秒で止まる）と、
        /// 壁にぶつかって落ちたように見えた（issue #1766）。水平が止まった時点で球は地面にいること。
        /// </summary>
        [TestCase(30f, -12f, -60f)]
        [TestCase(35f, -15f, 70f)]
        [TestCase(30f, -8f, 100f)]
        public void FoulBall_ThatStopsAtItsLanding_IsOnTheGroundWhenItStops(float exitMps, float launchDeg, float bearingDeg)
        {
            var rig = Rig;
            var ball = new KokoSim.Engine.Match.Batting.BattedBall
                { ExitVelocityMps = exitMps, LaunchAngleDeg = launchDeg, BearingDeg = bearingDeg };
            var tl = KokoSim.Engine.Match.Timeline.TimelineBuilder.BuildFoulFlight(ball,
                new KokoSim.Engine.Match.Pitching.Aerodynamics(), new KokoSim.Engine.Match.Fielding.FieldingCoefficients(),
                new KokoSim.Engine.Match.Field.FieldGeometry(), false, false, false);
            var play = KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.FoulContact, null, play.Ball[1]);
            for (int i = 0; i < 400 && rig.BattedElapsedSeconds < 0f; i++) rig.Tick(1f / 240f);
            Assert.That(rig.BattedElapsedSeconds, Is.GreaterThanOrEqualTo(0f), "前提: 打球になった");
            float dur = (float)(play.Ball[1].T1 - play.Ball[1].T0);
            Assert.That(dur, Is.LessThan(0.3f), "前提: 自由落下より先に着地する当たり");
            var p = rig.BattedPointForCapture(dur).Value;
            Assert.That(p.y, Is.LessThan(0.05f), $"水平が止まる着地の時刻（{dur:F2}s）に球が高さ {p.y:F2}m の宙に残っている");
        }

        /// <summary>
        /// 同じ見張りを初速・角度・方向の格子で掃く（issue #1074「ファウルが画面内で跳ね返る」）。打球の進む向きに対して
        /// 逆向きに動くコマが無いこと、物理の着地よりずっと早く地面に着いて跳ね上がらないこと
        /// （上がっていく低いライナーを「転がり」で描いていて、打者の目の前で地面に当たり 2m 近く跳ね上がっていた）。
        /// </summary>
        [Test]
        public void FoulBall_Sweep_NeverMovesAgainstItsDirection()
        {
            var rig = Rig;
            var aero = new KokoSim.Engine.Match.Pitching.Aerodynamics();
            var co = new KokoSim.Engine.Match.Fielding.FieldingCoefficients();
            var fg = new KokoSim.Engine.Match.Field.FieldGeometry();
            var bad = new System.Text.StringBuilder();
            var heights = new System.Text.StringBuilder();
            int n = 0;
            foreach (var ev in new[] { 15f, 25f, 35f, 45f })
            foreach (var la in new[] { -15f, -5f, 2f, 8f, 15f, 30f, 50f, 70f })
            foreach (var br in new[] { 46f, 55f, 70f, 90f, 120f, 150f, 175f, -46f, -55f, -70f, -90f, -120f, -150f })
            {
                var ball = new KokoSim.Engine.Match.Batting.BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = la, BearingDeg = br };
                var tl = KokoSim.Engine.Match.Timeline.TimelineBuilder.BuildFoulFlight(ball, aero, co, fg, false, false, false);
                var play = KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
                rig.OnPitchReleased(-1f, DuelPitchOutcome.FoulContact, null, play.Ball[1]);
                for (int i = 0; i < 400 && rig.BattedElapsedSeconds < 0f; i++) rig.Tick(1f / 240f);
                if (rig.BattedElapsedSeconds < 0f) continue;
                var p0 = rig.BattedPointForCapture(0f).Value;
                var pEnd = rig.BattedPointForCapture(1.5f).Value;
                var dir = new Vector2(pEnd.x - p0.x, pEnd.z - p0.z);
                if (dir.magnitude < 0.01f) continue;
                dir.Normalize();
                var prev = p0;
                float worst = 0f, worstT = 0f, minY = p0.y, rebound = 0f, reboundT = 0f, groundAt = float.NaN;
                for (float t = 1f / 120f; t <= 1.5f; t += 1f / 120f)
                {
                    var p = rig.BattedPointForCapture(t).Value;
                    float along = Vector2.Dot(new Vector2(p.x - prev.x, p.z - prev.z), dir);
                    if (-along > worst) { worst = -along; worstT = t; }
                    minY = Mathf.Min(minY, p.y);
                    if (p.y < 0.12f && float.IsNaN(groundAt)) groundAt = t;
                    if (!float.IsNaN(groundAt) && p.y - minY > rebound) { rebound = p.y - minY; reboundT = t; }
                    prev = p;
                }
                n++;
                // 物理の打球が地面に着く時刻より、絵の球がずっと早く地面に着いて跳ね上がる＝打者の目の前で
                // 地面に当たって跳ね返って見える（物理は上がっていくライナーなのに「転がり」で描いていた）
                float hang = (float)(play.Ball[1].T1 - play.Ball[1].T0);
                if (!float.IsNaN(groundAt) && hang > 0.2f && groundAt < hang * 0.8f && rebound > 0.25f)
                    heights.AppendLine($"ev={ev} la={la} br={br}: 物理の着地 {hang:F2}s より早い {groundAt:F2}s に地面へ着き {rebound:F2}m 跳ね上がる");
                if (worst > 0.02f) bad.AppendLine($"ev={ev} la={la} br={br}: 逆向きに {worst:F3}m/コマ（t={worstT:F2}s）");
            }
            Debug.Log($"[1074] ファウル {n} 本を検査\n{bad}\n[1074-h]\n{heights}");
            Assert.That(n, Is.GreaterThan(100), "前提: 検査できた本数（全件スキップでも緑にならないように）");
            Assert.That(bad.Length, Is.EqualTo(0), bad.ToString());
            Assert.That(heights.Length, Is.EqualTo(0), "空中で跳ね返る打球:\n" + heights);
        }

        /// <summary>
        /// 一度画面の外へ出たファウルの打球が、見せている間（最長1.5秒）に画面の中へ戻ってこないこと
        /// （issue #1074「高く上がったファウルが画面端で跳ね返る」の再現探し）。
        /// </summary>
        [Test]
        public void FoulBall_Sweep_DoesNotReenterTheFrame()
        {
            var rig = Rig;
            var aero = new KokoSim.Engine.Match.Pitching.Aerodynamics();
            var co = new KokoSim.Engine.Match.Fielding.FieldingCoefficients();
            var fg = new KokoSim.Engine.Match.Field.FieldGeometry();
            var bad = new System.Text.StringBuilder();
            int checkedCount = 0;
            foreach (var ev in new[] { 15f, 22f, 30f, 38f, 45f })
            foreach (var la in new[] { -15f, -5f, 2f, 8f, 15f, 25f, 35f, 50f, 65f, 80f })
            foreach (var br in new[] { 46f, 55f, 70f, 90f, 120f, 150f, 175f, -46f, -55f, -70f, -90f, -120f, -150f })
            {
                var ball = new KokoSim.Engine.Match.Batting.BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = la, BearingDeg = br };
                var tl = KokoSim.Engine.Match.Timeline.TimelineBuilder.BuildFoulFlight(ball, aero, co, fg, false, false, false);
                var play = KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
                rig.OnPitchReleased(-1f, DuelPitchOutcome.FoulContact, null, play.Ball[1]);
                for (int i = 0; i < 400 && rig.BattedElapsedSeconds < 0f; i++) rig.Tick(1f / 240f);
                if (rig.BattedElapsedSeconds < 0f) continue;
                checkedCount++;
                // 実際に描かれる球（rig を進めた結果）で見る。消えた球（null）は「画面の外」と同じ
                bool wasOut = false;
                for (float t = 0f; t <= 1.5f; t += 1f / 60f)
                {
                    rig.Tick(1f / 60f);
                    var vpn = rig.BallViewportForCapture;
                    bool inFrame = vpn is { } vp && vp.z > 0f && vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f;
                    if (!inFrame) wasOut = true;
                    else if (wasOut)
                    {
                        bad.AppendLine($"ev={ev} la={la} br={br}: t={t:F2}s で画面へ戻る（vp=({vpn.Value.x:F2},{vpn.Value.y:F2})）");
                        break;
                    }
                }
                rig.HideBall();
            }
            Assert.That(checkedCount, Is.GreaterThan(100), "前提: 検査できた本数（全件スキップでも緑にならないように）");
            Assert.That(bad.Length, Is.EqualTo(0), "画面へ戻るファウル:\n" + bad);
        }

        /// <summary>ファウルを実際のリリースと同じ形（本塁面の実着弾位置つき）で流し、打球へ乗り換わるまで進める。</summary>
        private bool LaunchFoul(DuelStageRig rig, float ev, float la, float br, float plateX, float plateY,
            KokoSim.Engine.Match.Fielding.FoulChase chase = null)
        {
            var ball = new KokoSim.Engine.Match.Batting.BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = la, BearingDeg = br };
            var tl = KokoSim.Engine.Match.Timeline.TimelineBuilder.BuildFoulFlight(ball,
                new KokoSim.Engine.Match.Pitching.Aerodynamics(), new KokoSim.Engine.Match.Fielding.FieldingCoefficients(),
                new KokoSim.Engine.Match.Field.FieldGeometry(), false, false, false, chase);
            var play = KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
            var pitch = new DuelPitchFlight(plateX, plateY, plateX, plateY, 0.5f, 0.05f, 0.2f, 140f);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.FoulContact, pitch, play.Ball[1]);
            for (int i = 0; i < 400 && rig.BattedElapsedSeconds < 0f; i++) rig.Tick(1f / 240f);
            return rig.BattedElapsedSeconds >= 0f;
        }

        /// <summary>打球の水平の動きのうち、全体の進む向きと逆へ戻った距離の合計[m]（1.5秒・120fps）。</summary>
        private static float BackwardTravel(DuelStageRig rig, out float worstAt)
        {
            var p0 = rig.BattedPointForCapture(0f).Value;
            var pEnd = rig.BattedPointForCapture(1.5f).Value;
            worstAt = 0f;
            var dir = new Vector2(pEnd.x - p0.x, pEnd.z - p0.z);
            if (dir.magnitude < 0.01f) return 0f;
            dir.Normalize();
            var prev = p0;
            float sum = 0f, worst = 0f;
            for (float t = 1f / 120f; t <= 1.5f; t += 1f / 120f)
            {
                var p = rig.BattedPointForCapture(t).Value;
                float along = Vector2.Dot(new Vector2(p.x - prev.x, p.z - prev.z), dir);
                if (along < 0f) { sum -= along; if (-along > worst) { worst = -along; worstAt = t; } }
                prev = p;
            }
            return sum;
        }

        /// <summary>
        /// 実際の試合に出たファウル（2026-11-23・100試合・1834本の打球つきファウルから、戻りが大きかった当たりと
        /// 守備ビューで見せる2種）を、打点の実位置つきで流して、打球が着地点で止まったあとに引き戻されないこと（issue #1543）。
        /// 叩きつけた速いファウルは engine のセグメントが打点合わせの補正（自由落下時間）より先に終わり、
        /// 静止した球を残りの補正が打球の進む向きと逆へ最大0.4m引き戻していた（画面の中で「跳ね返る」）。
        /// 格子（#1074）は打点が本塁の真上（x=0）固定で、補正が0に近かったので掃けていなかった。
        /// </summary>
        [TestCase(38.5f, -22.1f, 49.7f, 0.46f, 0.70f, TestName = "FoulRebound_GrounderFirstBase")]
        [TestCase(28.0f, -51.7f, -54.4f, -0.39f, 0.76f, TestName = "FoulRebound_PoundedThirdBase")]
        [TestCase(38.5f, -16.0f, -45.9f, -0.36f, 0.61f, TestName = "FoulRebound_LineHugger")]
        [TestCase(40.9f, -7.3f, -61.1f, -0.50f, 0.89f, TestName = "FoulRebound_HardChopLeavesFrame")]
        [TestCase(35.4f, -36.6f, 49.2f, 0.18f, 0.96f, TestName = "FoulRebound_IntoDirt")]
        [TestCase(42f, 25f, 47f, 0.3f, 0.8f, TestName = "FoulRebound_PoleFoulBigFoul")]
        public void FoulBall_RealGameCases_DoNotDragBackAfterStopping(float ev, float la, float br, float px, float py)
        {
            var rig = Rig;
            Assert.That(LaunchFoul(rig, ev, la, br, px, py), "前提: 打球になった");
            float back = BackwardTravel(rig, out float at);
            Assert.That(back, Is.LessThan(0.02f), $"打球が進む向きと逆へ合計 {back:F2}m 戻った（最大のコマ t={at:F2}s）");
        }

        /// <summary>
        /// 同じ見張りを打点の位置（左右）も振った格子で掃く（issue #1543）。#1074 の格子は打点を本塁の真上に固定していて、
        /// 打点合わせの補正が効く条件を掃いていなかった。ゴロ性（叩きつけ）を厚めに取る。
        /// </summary>
        [Test]
        public void FoulBall_Sweep_PlateOffsets_DoNotDragBackAfterStopping()
        {
            var rig = Rig;
            var bad = new System.Text.StringBuilder();
            int n = 0;
            foreach (var ev in new[] { 20f, 30f, 40f })
            foreach (var la in new[] { -50f, -35f, -22f, -10f, -3f, 5f, 20f, 45f })
            foreach (var br in new[] { 46f, 60f, 90f, 150f, -46f, -60f, -90f, -150f })
            foreach (var px in new[] { -0.4f, 0f, 0.4f })
            {
                if (!LaunchFoul(rig, ev, la, br, px, 0.75f)) { rig.HideBall(); continue; }
                n++;
                float back = BackwardTravel(rig, out float at);
                if (back > 0.02f) bad.AppendLine($"ev={ev} la={la} br={br} plateX={px}: 逆向きに合計 {back:F2}m（t={at:F2}s）");
                rig.HideBall();
            }
            Assert.That(n, Is.GreaterThan(400), "前提: 掃けた本数");
            Assert.That(bad.Length, Is.EqualTo(0), "止まったあとに引き戻されるファウル:\n" + bad);
        }

        /// <summary>
        /// 守備ビューで見せるファウル（追ったフライ）の対決ビュー側の打球区間も、戻らないこと（issue #1543 の穴2）。
        /// </summary>
        [TestCase(25f, 60f, 100f, 0.1f)]
        [TestCase(22f, 70f, -120f, -0.3f)]
        [TestCase(30f, 50f, 135f, 0.35f)]
        public void FoulBall_ChasedFly_DoesNotDragBack(float ev, float la, float br, float px)
        {
            var rig = Rig;
            var chase = new KokoSim.Engine.Match.Fielding.FoulChase(
                KokoSim.Engine.Match.Field.FieldPosition.Catcher, 0.0, -1.0, 4.6, 4.2);
            Assert.That(LaunchFoul(rig, ev, la, br, px, 0.75f, chase), "前提: 打球になった");
            float back = BackwardTravel(rig, out float at);
            Assert.That(back, Is.LessThan(0.1f), $"追ったフライの打球が逆へ合計 {back:F2}m 戻った（t={at:F2}s）");
        }

        /// <summary>
        /// 高く上がった追ったファウルフライが、守備ビューの画面の上へ抜けて落ちてきて入り直さないこと（issue #1766）。
        /// 縦枠を「頂点＋余白」で決めていたため、注視点より手前を飛ぶ球は遠近で大きく写って頂点付近で画面の上端を越え、
        /// 抜けて戻る＝画面の端で跳ね返って見えた（実試合100試合の追ったフライ24本中5本）。
        /// </summary>
        [TestCase(24f, 80f, 100f)]
        [TestCase(24f, 80f, -120f)]
        [TestCase(23f, 82f, 135f)]
        [TestCase(25f, 78f, -100f)]
        public void FoulFly_Chased_DoesNotLeaveFieldFrameAndReturn(float ev, float la, float br)
        {
            var rig = Rig;
            var f = FoulReboundProbe.SyntheticChasedFoul(ev, la, br);
            Assert.That(f.Play.FoulView, Is.EqualTo(KokoSim.Engine.Match.Fielding.FoulViewKind.ChasedFly), "前提: 追ったフライ");
            var duel = new List<FoulReboundProbe.Sample>();
            var field = new List<FoulReboundProbe.Sample>();
            FoulReboundProbe.Replay(rig, f, duel, field);
            Assert.That(field.Count, Is.GreaterThan(60), "前提: 守備ビューで見せた");
            var r = FoulReboundProbe.Analyze("field", field);
            Assert.That(r.Reentries, Is.EqualTo(0), $"球が画面（{r.ExitSide}）から出たあと戻ってきた");
            Assert.That(r.BackPx, Is.LessThan(FoulReboundProbe.HorizontalBackPx), $"画面の中で水平に {r.BackPx:F1}px 戻った（t={r.BackAt:F2}s）");
            Assert.That(r.WorldBackM, Is.LessThan(0.05f), $"球そのものが水平に {r.WorldBackM:F2}m 戻った（t={r.WorldBackAt:F2}s）");
        }

        /// <summary>打球の無い球（見送り）は見せるものが無い＝待たせない（従来どおり「画面外」扱い）。</summary>
        [Test]
        public void BattedOutOfFrame_IsTrue_WhenNoBattedBall()
        {
            var rig = Rig;
            rig.OnPitchReleased(-1f, DuelPitchOutcome.Take, null, null);
            rig.Tick(0.1f);
            Assert.That(rig.BattedOutOfFrame, Is.True);
        }

        // ---- 捕り損ねる球を振った打者（振り逃げ・暴投/捕逸の空振り。issue #1857） ----

        /// <summary>
        /// 振り逃げ・暴投/捕逸の空振りは、球が着いた瞬間（＝スイングの面通過）に守備ビューへ切ると振りがほとんど映らず、
        /// 打者が見送ったように見えた。振った捕り損ね球は、空振りと同じ長さだけ対決ビューに留める。
        /// </summary>
        [Test]
        public void NotCaught_SwungAt_LingersAfterArrival_SoTheSwingIsSeen()
        {
            var rig = Rig;
            var pitch = new DuelPitchFlight(0.05f, 0.2f, 0.05f, 0.6f, 0.5f, 0.05f, 0.2f, 140f);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.NotCaught, pitch, null, false, false, batterSwung: true);
            Assert.That(rig.PostArrivalLingerSeconds, Is.GreaterThan(0.3f), "振った捕り損ね球が球の到達で切り替わる（振りが映らない）");
            Assert.That(rig.CallMomentSeconds, Is.GreaterThan(rig.PostArrivalLingerSeconds));
        }

        /// <summary>振っていない捕り損ね球（見送りの暴投・捕逸）は待たせない＝従来どおり球の到達で切り替える。</summary>
        [Test]
        public void NotCaught_NotSwungAt_DoesNotLinger()
        {
            var rig = Rig;
            var pitch = new DuelPitchFlight(0.05f, 0.2f, 0.05f, 0.6f, 0.5f, 0.05f, 0.2f, 140f);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.NotCaught, pitch, null, false, false, batterSwung: false);
            Assert.That(rig.PostArrivalLingerSeconds, Is.EqualTo(0f));
        }

        // ---- 守備ビューから戻った投手のルートモーション（2026-11-24 実害） ----

        /// <summary>
        /// 打球プレー（守備ビュー）を流して対決ビューへ戻したら、投手のルートモーションが入っていること。
        /// 守備ビューは捕球・走りのために役者のルートモーションを切る。戻し忘れると、次の打席から投手の
        /// 踏み込みと体の回転（リリース後に約150°）が抜け、セットの向き（三塁側）のまま横へ倒れ込んで投げる。
        /// </summary>
        [Test]
        public void Pitcher_RootMotionIsBackOn_AfterFieldPlay()
        {
            var rig = Rig;
            var pitcher = rig.ActorAnimatorForCapture(1);
            Assert.That(pitcher, Is.Not.Null, "前提: 投手がいる");
            Assert.That(pitcher.applyRootMotion, Is.True, "前提: 対決ビューの投手はルートモーションで踏み込む");

            var play = PitcherFieldsPlay();
            rig.BeginFieldPlay(play, 0f);
            float step = 1f / DuelStageRig.PoseFps;
            bool cutDuringPlay = false;
            for (float t = 0f; t < 4.5f; t += step)
            {
                rig.SetFieldTime(t);   // 試合と同じく守備ビューの時計を進める（MatchLiveController.RenderReplayFrame）
                rig.Tick(step);
                cutDuringPlay |= !pitcher.applyRootMotion;
            }
            Assert.That(cutDuringPlay, Is.True, "前提: 投手が捕った（捕球の収録がルートモーションを切った）");
            rig.EndFieldPlay();

            Assert.That(pitcher.applyRootMotion, Is.True,
                "守備ビューから戻った投手のルートモーションが切れたまま＝次の打席から横を向いて投げる");
        }

        /// <summary>
        /// サヨナラを予約しただけの状態で EndFieldPlay を1回呼ぶと、予約が消え、守備ビューが畳まれる（#3027 項目4）。
        /// 呼び出し側が順番を守らなくても、この関数の中で完結する。
        /// </summary>
        [Test]
        public void EndFieldPlay_AfterArmWalkoffOnly_ClosesFieldView()
        {
            var rig = Rig;
            rig.BeginFieldPlay(PitcherFieldsPlay(), 0f);
            Assume.That(rig.ArmWalkoff(2f, 6, true), Is.True, "前提: サヨナラを予約できた（素体がある）");
            Assert.That(rig.WalkoffSceneActive, Is.False, "前提: 予約しただけ（場面は流れていない）");

            rig.EndFieldPlay();

            Assert.That(rig.FieldPlayActive, Is.False, "予約だけでも EndFieldPlay 1回で守備ビューの再生が畳まれる");
            Assert.That(rig.WalkoffSceneArmedOrActive, Is.False, "予約が消える");
            Assert.That(rig.FieldCastVisibleCountForCapture, Is.EqualTo(0), "守備陣が伏せられ、対決ビューへ戻る");
        }

        /// <summary>再生の無いサヨナラ（押し出しなど）を畳むと、場面の頭で出した守備7人が伏せられている（#3027 項目7）。</summary>
        [Test]
        public void EndWalkoffScene_WithoutPlay_HidesFieldCast()
        {
            var rig = Rig;
            Assume.That(rig.BeginWalkoffWithoutPlay(6, new[] { false, false, true }, true), Is.True, "前提: 場面を始められた");
            Assert.That(rig.FieldCastVisibleCountForCapture, Is.GreaterThan(0), "前提: 場面の間は守備陣が出ている");

            rig.EndWalkoffScene();

            Assert.That(rig.FieldCastVisibleCountForCapture, Is.EqualTo(0), "場面を畳んだら守備陣は伏せる");
        }

        /// <summary>
        /// 守備の芝居の実測（内訳）はプレーごとに数え直す。送球前の横歩きで同じプレーを2回組んでも、その1プレーぶんだけ（#3027 項目3）。
        /// </summary>
        [Test]
        public void FieldDiveDiag_CountsPerPlay_NotAccumulated()
        {
            FlightCatchClip(82, 3.75, 9.2, 0);
            string first = _rig.FieldDiveDiagForCapture();
            float firstGap = _rig.MissGloveGapForCapture;
            FlightCatchClip(82, 3.75, 9.2, 0);
            FlightCatchClip(82, 3.75, 9.2, 0);
            string second = _rig.FieldDiveDiagForCapture();
            Assert.That(first.Split('\t')[0], Does.Contain("捕球=1"), "前提: 1プレーめは捕球が1つ");
            Assert.That(second, Is.EqualTo(first), "内訳・接地の最悪値とも、直前のプレーだけの値（累計にならない）");
            Assert.That(_rig.MissGloveGapForCapture, Is.EqualTo(firstGap), "届かない距離もプレーごとに戻る");
        }

        /// <summary>
        /// 守備ビューの開始時刻 t0 で、もう捕球の収録に入っている野手（投手正面の打球）の体の向きが、
        /// 捕球の前後で1コマに上限（540°/s）を超えて変わらないこと（issue #3008）。
        /// 向きを書き込んだのに「走りを始めた」印を立てないと、据え置きが明けたコマで目標へ1コマで跳ぶ。
        /// </summary>
        [Test]
        public void Fielder_CatchingAtFieldStart_DoesNotSnapYaw()
        {
            var rig = Rig;
            var pitcher = rig.ActorAnimatorForCapture(1);
            Assert.That(pitcher, Is.Not.Null, "前提: 投手がいる");
            var play = PitcherFieldsPlay();
            const float t0 = 1.3f;   // 捕球（1.6秒）の収録の開始より後から流す
            rig.BeginFieldPlay(play, t0);
            float step = 1f / DuelStageRig.PoseFps;
            float prev = float.NaN, worst = 0f;
            for (float t = t0; t < 4.5f; t += step)
            {
                rig.SetFieldTime(t);
                rig.Tick(step);
                float yaw = pitcher.transform.eulerAngles.y;
                if (!float.IsNaN(prev)) worst = Mathf.Max(worst, Mathf.Abs(Mathf.DeltaAngle(prev, yaw)));
                prev = yaw;
            }
            rig.EndFieldPlay();
            Assert.That(worst, Is.LessThanOrEqualTo(540f * step + 1f),
                $"1コマの向きの変化が上限を超えた（最大 {worst:F1}°）");
        }

        /// <summary>
        /// 捕球の実測の「手首」＝手首の目標（IK に渡した点）と実際の手首の距離。腕が届く所では小さく、
        /// 届かない所では大きくなること（補正の後のミット位置から逆算すると全体の残差と同じ値になり分けられなかった・issue #3008）。
        /// </summary>
        [Test]
        public void CatchDiag_WristError_SeparatesReachableFromUnreachable()
        {
            var animator = Rig.ActorAnimatorForCapture(0);
            Assert.That(animator, Is.Not.Null, "打者が組めていない");
            var all = animator.transform.GetComponentsInChildren<Transform>(true);
            var savedPos = new Vector3[all.Length];
            var savedRot = new Quaternion[all.Length];
            for (int i = 0; i < all.Length; i++) { savedPos[i] = all[i].localPosition; savedRot[i] = all[i].localRotation; }
            void Restore() { for (int i = 0; i < all.Length; i++) { all[i].localPosition = savedPos[i]; all[i].localRotation = savedRot[i]; } }
            try
            {
                var near = DuelCatcherPose.MittCenter(animator) + new Vector3(0.05f, 0.02f, 0.05f);
                var wn = DuelCatcherPose.ReachMittDeepLean(animator, near, 1f);
                Assert.That(wn.HasValue, Is.True);
                float errNear = DuelCatcherPose.WristError(animator, wn.Value);
                Restore();
                var far = animator.GetBoneTransform(HumanBodyBones.Hips).position + new Vector3(0f, 0f, 6f);
                var wf = DuelCatcherPose.ReachMittDeepLean(animator, far, 1f);
                Assert.That(wf.HasValue, Is.True);
                float errFar = DuelCatcherPose.WristError(animator, wf.Value);
                Assert.That(errNear, Is.LessThan(0.05f), "届く所なのに手首が目標から離れている");
                Assert.That(errFar, Is.GreaterThan(1f), "届かない所なのに手首の誤差が小さい（全体の残差と打ち消し合っていないか）");
            }
            finally { Restore(); }
        }

        /// <summary>
        /// 内野ゴロの枠（縦12m固定）は本塁からの距離で決める。ライン際の本塁から60mで拾うゴロは奥行きが42mでも内野ではない
        /// （奥行きだけで見ていた・issue #3008）。ふつうの内野ゴロ（投手前）は内野のまま。
        /// </summary>
        [Test]
        public void IsInfieldGrounder_UsesDistanceFromHome()
        {
            Assert.That(DuelStageRig.IsInfieldGrounder(PitcherFieldsPlay()), Is.True, "前提: 投手前のゴロは内野ゴロ");
            var left = KokoSim.Engine.Match.Field.FieldPosition.LeftField;
            var pt = new KokoSim.Engine.Match.Timeline.TimelinePoint(-42.0, 42.0);   // 本塁から約59m・奥行き42m
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>
                {
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll, T0 = 0.1, T1 = 2.5,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0), To = pt,
                    },
                },
                Moves = new List<KokoSim.Engine.Match.Timeline.FielderMove>
                {
                    new KokoSim.Engine.Match.Timeline.FielderMove
                    {
                        Role = left, T0 = 1.0, T1 = 2.5, To = pt,
                        Task = KokoSim.Engine.Match.Timeline.FielderTask.FieldBall,
                    },
                },
                FielderStarts = new Dictionary<KokoSim.Engine.Match.Field.FieldPosition, KokoSim.Engine.Match.Timeline.TimelinePoint>
                {
                    [left] = new KokoSim.Engine.Match.Timeline.TimelinePoint(-30.0, 35.0),
                },
                Result = "テスト", Duration = 4.0, ResolvedAt = 4.0,
            };
            var play = KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
            Assert.That(DuelStageRig.IsInfieldGrounder(play), Is.False, "ライン際の本塁から約59mのゴロが内野ゴロの枠になっている");
        }

        /// <summary>投手前のゴロを投手が自分で捕る打球（捕球の収録が役者のルートモーションを切る）。</summary>
        private static KokoSim.Engine.Match.Timeline.Playback.PlaybackPlay PitcherFieldsPlay()
        {
            var p = KokoSim.Engine.Match.Field.FieldPosition.Pitcher;
            var pt = new KokoSim.Engine.Match.Timeline.TimelinePoint(1.0, 14.0);
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>
                {
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll, T0 = 0.85, T1 = 1.6,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0), To = pt,
                    },
                },
                Moves = new List<KokoSim.Engine.Match.Timeline.FielderMove>
                {
                    new KokoSim.Engine.Match.Timeline.FielderMove
                    {
                        Role = p, T0 = 1.0, T1 = 1.6, To = pt,
                        Task = KokoSim.Engine.Match.Timeline.FielderTask.FieldBall,
                    },
                },
                FielderStarts = new Dictionary<KokoSim.Engine.Match.Field.FieldPosition, KokoSim.Engine.Match.Timeline.TimelinePoint>
                {
                    [p] = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 17.0),
                },
                Result = "テスト", Duration = 4.0, ResolvedAt = 4.0,
            };
            return KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
        }

        // ---- 送球を捕った瞬間に残像の線が出る（2026-12-05 監督指摘） ----

        /// <summary>
        /// 内野ゴロを捕って一塁へ送球し、一塁手が捕った後に残像の線が出ないこと。残像は打球の間だけ積む。
        /// 送球の間だけ積むのを止める作りだと、刈りで残る最後の1点（送球前に持っていた位置）と捕球後の点が
        /// 結ばれ、捕った瞬間に送球の道筋へ長い線が出ていた（絵でしか気づけない・例外もログも出ない）。
        /// </summary>
        [Test]
        public void FieldTrail_DoesNotReappearAfterThrowIsCaught()
        {
            var rig = Rig;
            var third = new KokoSim.Engine.Match.Timeline.TimelinePoint(-18.0, 24.0);
            var first = new KokoSim.Engine.Match.Timeline.TimelinePoint(
                KokoSim.Engine.Match.Field.FieldDiagramGeometry.First.X,
                KokoSim.Engine.Match.Field.FieldDiagramGeometry.First.Y);
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>
                {
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll, T0 = 0.85, T1 = 1.6,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0), To = third,
                    },
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Throw, T0 = 2.2, T1 = 2.9,
                        From = third, To = first,
                        FromRole = KokoSim.Engine.Match.Field.FieldPosition.ThirdBase,
                        ToRole = KokoSim.Engine.Match.Field.FieldPosition.FirstBase,
                    },
                },
                FielderStarts = new Dictionary<KokoSim.Engine.Match.Field.FieldPosition, KokoSim.Engine.Match.Timeline.TimelinePoint>
                {
                    [KokoSim.Engine.Match.Field.FieldPosition.ThirdBase] = third,
                    [KokoSim.Engine.Match.Field.FieldPosition.FirstBase] = first,
                },
                Result = "テスト", Duration = 4.0, ResolvedAt = 4.0,
            };
            rig.BeginFieldPlay(KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl), 0f);
            float step = 1f / 30f;
            int rollTrail = 0;
            float afterCatchGap = 0f;
            for (float t = 0f; t < 3.6f; t += step)
            {
                rig.SetFieldTime(t);
                rig.Tick(step);
                var tr = rig.TrailForTest();
                if (t > 1.0f && t < 1.5f && tr.Count >= 2) rollTrail++;
                if (t > 2.9f) afterCatchGap = Mathf.Max(afterCatchGap, tr.Count >= 2 ? tr.LongestGapM : 0f);
            }
            rig.EndFieldPlay();

            Assert.That(rollTrail, Is.GreaterThan(5), "前提: ゴロの間に残像が積まれていない（検査が空振りしている）");
            Assert.That(afterCatchGap, Is.EqualTo(0f),
                $"一塁手が捕った後に残像の線が出ている（最長 {afterCatchGap:F1}m）");
        }

        // ---- 球を持って塁へ走る間、球はグラブに収まったまま（issue #2593・3U・6-6-3） ----

        /// <summary>
        /// 一塁手がゴロを捕り、自分でベースへ走る（Carry）間、球が engine の位置（高さ0.6mの空中）へ
        /// 離れず、グラブに付いたまま動くこと。Carry を「次の区間」として保持を区切ると、捕った約0.2秒後に球だけが先へ進んでいた。
        /// </summary>
        [Test]
        public void FieldBall_StaysInGloveWhileFielderCarriesItToTheBase()
        {
            var rig = Rig;
            var fb = KokoSim.Engine.Match.Field.FieldPosition.FirstBase;
            var catchPt = new KokoSim.Engine.Match.Timeline.TimelinePoint(
                KokoSim.Engine.Match.Field.FieldDiagramGeometry.First.X - 6.0,
                KokoSim.Engine.Match.Field.FieldDiagramGeometry.First.Y + 4.0);
            var bag = new KokoSim.Engine.Match.Timeline.TimelinePoint(
                KokoSim.Engine.Match.Field.FieldDiagramGeometry.First.X,
                KokoSim.Engine.Match.Field.FieldDiagramGeometry.First.Y);
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>
                {
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll, T0 = 0.85, T1 = 1.6,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0), To = catchPt,
                    },
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Carry, T0 = 1.8, T1 = 3.0,
                        From = catchPt, To = bag, FromRole = fb,
                    },
                },
                Moves = new List<KokoSim.Engine.Match.Timeline.FielderMove>
                {
                    new KokoSim.Engine.Match.Timeline.FielderMove
                    {
                        Role = fb, T0 = 1.0, T1 = 1.6, To = catchPt,
                        Task = KokoSim.Engine.Match.Timeline.FielderTask.FieldBall,
                        Profile = KokoSim.Engine.Match.Timeline.MoveProfile.RunIn,
                    },
                    new KokoSim.Engine.Match.Timeline.FielderMove
                    {
                        Role = fb, T0 = 1.8, T1 = 3.0, To = bag,
                        Task = KokoSim.Engine.Match.Timeline.FielderTask.CoverBase,
                    },
                },
                FielderStarts = new Dictionary<KokoSim.Engine.Match.Field.FieldPosition, KokoSim.Engine.Match.Timeline.TimelinePoint>
                {
                    [fb] = new KokoSim.Engine.Match.Timeline.TimelinePoint(catchPt.X + 1.0, catchPt.Z + 1.0),
                },
                Result = "テスト", Duration = 4.0, ResolvedAt = 4.0,
            };
            rig.BeginFieldPlay(KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl), 0f);
            float step = 1f / 30f;
            int carryFrames = 0, notHeld = 0;
            for (float t = 0f; t < 3.4f; t += step)
            {
                rig.SetFieldTime(t);
                rig.Tick(step);
                if (t > 2.0f && t < 2.8f)
                {
                    carryFrames++;
                    if (!rig.BallHeldForTest()) notHeld++;
                }
            }
            rig.EndFieldPlay();
            Assert.That(carryFrames, Is.GreaterThan(10), "前提: 運ぶ間のコマを測っていない");
            Assert.That(notHeld, Is.EqualTo(0), $"球を持って塁へ走る間に、球がグラブを離れたコマが {notHeld}/{carryFrames} ある");
        }

        // ---- 守備ビューではストライクゾーンの枠を描かない（issue #2328・見張りは #2368） ----

        [Test]
        public void StrikeZone_IsNotDrawnWhileTheFieldViewPlays_AndComesBackAfterwards()
        {
            var rig = Rig;
            Assert.That(rig.StrikeZoneWanted, Is.True, "前提: 対決ビューでゾーンの枠が出ない（検査が空振りしている）");
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>
                {
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll, T0 = 0.85, T1 = 1.6,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0),
                        To = new KokoSim.Engine.Match.Timeline.TimelinePoint(-18.0, 24.0),
                    },
                },
                Result = "テスト", Duration = 3.0, ResolvedAt = 3.0,
            };
            rig.BeginFieldPlay(KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl), 0f);
            Assert.That(rig.StrikeZoneWanted, Is.False, "守備ビューの間もゾーンの枠が描かれる");
            rig.EndFieldPlay();
            Assert.That(rig.StrikeZoneWanted, Is.True, "守備ビューを抜けてもゾーンの枠が戻らない");
        }

        [Test]
        public void StrikeZone_IsNotDrawnWhileTheCameraIsReframed_AndComesBackAfterwards()
        {
            var rig = Rig;
            Assert.That(rig.StrikeZoneWanted, Is.True, "前提: 対決ビューでゾーンの枠が出ない（検査が空振りしている）");
            // 攻撃伝令・打球の無いサヨナラはどちらも FramePreview（寄り枠）でカメラを組み替える（#2590）
            rig.FramePreview(new Vector3(0f, 3f, -6f), new Vector3(0f, 1f, 0f), 6f);
            Assert.That(rig.StrikeZoneWanted, Is.False, "カメラを組み替えた場面でもゾーンの枠が描かれる");
            rig.ClearPreviewFrame();
            Assert.That(rig.StrikeZoneWanted, Is.True, "寄り枠を解いてもゾーンの枠が戻らない");
        }

        // ---- 外野手が走りながら掬った後の送球（issue #1552） ----

        /// <summary>
        /// 走りながら掬った外野手は、engine の運びが止まってから送球クリップを流す（足を据えた収録の間に位置が動くと
        /// 体が地面を滑る）。流し始め〜リリースの間の engine の位置が動かないこと。
        /// </summary>
        [TestCase(4.98f)]   // 握り替え 1.18s（深い位置の収録のリリース 1.36s より短い＝速回しで収める）
        [TestCase(4.40f)]   // 握り替え 0.60s（守備の上手い野手＝頭を捨てる分も出る）
        [TestCase(5.80f)]   // 握り替え 2.00s（窓が十分ある）
        public void OutfieldRunThroughThrow_StartsOnlyAfterTheCarryStops(float release)
        {
            var rig = Rig;
            var play = RunThroughPlay(3.8, release);
            rig.BeginFieldPlay(play, 0f);
            var plan = rig.ThrowPlanForTest();
            Assert.That(plan.Length, Is.GreaterThan(0), "前提: 送球の予定が組まれた");

            var e = plan[0];
            Assert.That(e.From, Is.EqualTo(KokoSim.Engine.Match.Field.FieldPosition.LeftField));
            var p0 = KokoSim.Engine.Match.Timeline.Playback.PlaybackEvaluator.FielderAt(play, e.From, e.TFire).Pos;
            var p1 = KokoSim.Engine.Match.Timeline.Playback.PlaybackEvaluator.FielderAt(play, e.From, e.TRelease).Pos;
            float moved = new Vector2((float)(p1.X - p0.X), (float)(p1.Y - p0.Y)).magnitude;
            Assert.That(moved, Is.LessThan(0.01f),
                $"送球クリップを流している間（{e.TFire:F2}〜{e.TRelease:F2}s）に engine の位置が {moved:F2}m 動く＝体が滑る");
        }

        // ---- 左投げの野手の走り（issue #2591） ----

        /// <summary>
        /// 同じ移動を右投げ・左投げで流すと、走りの収録の左右が入れ替わる（鏡写しになる）こと。
        /// 左投げは鏡映親ノードの下に居るので、収録を右投げと同じ名前で引くと、球を見る側・足の運びの向きが
        /// 世界で裏返る（進行方向から最大約46°ずれて斜めに滑り、顔が球と反対を向いた）。
        /// </summary>
        [Test]
        public void LeftHandedFielder_RunClips_AreMirrorOfRightHanded()
        {
            var rig = Rig;
            // 左翼手が右へ（+x）走り、球は後ろ（本塁側）を転がる＝球を横に見ながら走る場面
            var lf = KokoSim.Engine.Match.Field.FieldPosition.LeftField;
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>
                {
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll, T0 = 0.85, T1 = 4.0,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0),
                        To = new KokoSim.Engine.Match.Timeline.TimelinePoint(-14, 110),
                    },
                },
                Moves = new List<KokoSim.Engine.Match.Timeline.FielderMove>
                {
                    new KokoSim.Engine.Match.Timeline.FielderMove
                    {
                        Role = lf, T0 = 1.0, T1 = 4.0, To = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 80),
                        Task = KokoSim.Engine.Match.Timeline.FielderTask.FieldBall,
                    },
                },
                FielderStarts = new Dictionary<KokoSim.Engine.Match.Field.FieldPosition, KokoSim.Engine.Match.Timeline.TimelinePoint>
                {
                    [lf] = new KokoSim.Engine.Match.Timeline.TimelinePoint(-28, 80),
                },
                Result = "テスト", Duration = 8.0, ResolvedAt = 8.0,
            };
            var play = KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
            const float step = 1f / 60f;
            System.Func<bool, System.Collections.Generic.List<string>> run = left =>
            {
                rig.SetFielderHandedness(left ? new[] { lf } : null);
                rig.BeginFieldPlay(play, 0f);
                var clips = new System.Collections.Generic.List<string>();
                for (float t = 0f; t < 3.5f; t += step)
                {
                    rig.SetFieldTime(t);
                    rig.Tick(step);
                    clips.Add(rig.FielderClipForTest(lf) ?? "");
                }
                rig.EndFieldPlay();
                return clips;
            };
            // 足の運びの向き（世界）と進行方向の角度差。右投げは設計どおり小さく、左投げも**同じ値**（鏡写し）になる。
            // MoveDirDeg に鏡映の符号を掛け忘れると、左投げだけ MoveDirDeg の約2倍ずれる（issue #2591: 最大46°）
            System.Func<bool, System.Collections.Generic.List<float>> gait = left =>
            {
                rig.SetFielderHandedness(left ? new[] { lf } : null);
                rig.BeginFieldPlay(play, 0f);
                var errs = new System.Collections.Generic.List<float>();
                for (float t = 0f; t < 3.5f; t += step)
                {
                    rig.SetFieldTime(t);
                    rig.Tick(step);
                    errs.Add(rig.FielderGaitErrForTest(lf));
                }
                rig.EndFieldPlay();
                return errs;
            };
            var gr = gait(false);
            var gl = gait(true);
            int settled = 0, bad = 0;
            var badAt = new System.Text.StringBuilder();
            for (int i = 0; i < gr.Count; i++)
            {
                // 曲がり始めは向きが回転の速さ制限で追う途中＋左右の表で段が違う＝比べない。右投げが進行方向に合った（5°未満）
                // コマで、左投げも合っていること（鏡映の符号を掛け忘れると左投げだけ MoveDirDeg の約2倍ずれる＝走っている間ずっと）
                if (gr[i] < 0f || gr[i] >= 5f) continue;
                settled++;
                if (gl[i] >= 0f && gl[i] < 5f) continue;
                bad++;
                if (badAt.Length < 200) badAt.Append($" t={i * step:F2}s:{gl[i]:F0}°");
            }
            Assert.That(settled, Is.GreaterThan(30), "前提: 右投げが進行方向に合って走るコマが十分ある");
            // 段の切り替わりの1〜2コマは外れてよい。符号の掛け忘れなら大半のコマが外れる
            Assert.That(bad, Is.LessThanOrEqualTo(settled / 10),
                $"左投げの足の運びが進行方向からずれている（{bad}/{settled}コマ）:{badAt}");

            var right = run(false);
            var lefty = run(true);
            // 名前の _L / _R（L90・R90・Walk_L・Shuffle_L など）の側。速さで選ぶ段は左右の表で速さが違う
            // （Run_L90 4.36 / Run_R90 3.72 m/s）ので、段まで同じとは限らない＝**側だけ**を比べる
            System.Func<string, string> sideOf = n =>
            {
                var m = System.Text.RegularExpressions.Regex.Match(n, "_([LR])(?=90|_|$)");
                return m.Success ? m.Groups[1].Value : "";
            };
            int sided = 0;
            for (int i = 0; i < right.Count; i++)
            {
                if (right[i].Contains("L90") || right[i].Contains("R90") || right[i].Contains("Shuffle") || right[i].Contains("Walk_")) sided++;
            }
            Assert.That(sided, Is.GreaterThan(0), "前提: 球を見る／横へ動く収録が流れる場面");
            for (int i = 0; i < right.Count; i++)
            {
                string r = sideOf(right[i]);
                if (r == "") continue;
                Assert.That(sideOf(lefty[i]), Is.EqualTo(r == "L" ? "R" : "L"),
                    $"t={i * step:F2}s 左投げの収録の側が右投げの鏡写しでない（右={right[i]}・左={lefty[i]}）");
            }
        }

        // ---- 動いたまま捕るゴロの滑りと、捕った瞬間の球の跳び（issue #2243） ----

        /// <summary>
        /// 走りながら掬う外野ゴロ（7m/s 前後で寄る）では、捕球の収録は捕る直前（0.3秒）だけ流し、それまでは走りの段で寄る（A）。
        /// 捕った後は engine が勢いのまま数歩運ぶので、すぐ走りの段へ返す（D）。捕球の収録を Moment（0.64秒）ぶん流したまま
        /// 体だけ engine の位置で動かすと、体が足の6〜7倍動いて滑り、捕った球が体と一緒に横へ引きずられて見えた。
        /// </summary>
        [Test]
        public void MovingGrounderCatch_RunsInAndOut_AroundTheCatchClip()
        {
            var rig = Rig;
            var play = RunThroughPlay(3.8, 4.98);
            var lf = KokoSim.Engine.Match.Field.FieldPosition.LeftField;
            rig.BeginFieldPlay(play, 0f);
            var plan = rig.CatchPlanForTest();
            Assert.That(plan.Length, Is.GreaterThan(0), "前提: 捕球の予定が組まれた");
            float tc = plan[0].TCatch;
            string before = null, near = null, after = null;
            const float step = 1f / 60f;
            for (float t = 0f; t < tc + 0.3f; t += step)
            {
                rig.SetFieldTime(t);
                rig.Tick(step);
                string clip = rig.FielderClipForTest(lf);
                if (before == null && t >= tc - 0.5f) before = clip;
                if (near == null && t >= tc - 0.08f) near = clip;
                if (after == null && t >= tc + 0.25f) after = clip;
            }
            rig.EndFieldPlay();
            Assert.That(near, Does.Contain("Catching"), "前提: 捕る直前に捕球の収録を流していない");
            Assert.That(before, Does.Not.Contain("Catching"), $"捕る0.5秒前から捕球の収録（{before}）＝体が足より速く滑る");
            Assert.That(after, Does.Not.Contain("Catching"), $"捕った0.25秒後も捕球の収録（{after}）のまま運ばれる＝球と体が引きずられる");
        }

        /// <summary>
        /// 動いたまま捕るゴロで、捕球の収録を流す捕る直前（0.3秒）も足が体に付いていくこと（issue #2243 の続き）。
        /// 体は engine の位置で 7m/s 前後のまま流れるのに、捕球の収録の根は 1〜2m/s しか進まない。旧は
        /// ①走りから捕球へ移るクロスフェードの間、退場する走りを止めていた ②捕球の収録を収録の速さ（1倍）で流していた、
        /// ので、この区間の体の移動は足の運びの約5倍あった（実測 2026-12-11・外野の走りながら掬う3本）。
        /// 走りはフェードの間も回し、捕球の収録は体の速さへ寄せて速く流す（上限 1.45 倍）。
        /// </summary>
        [Test]
        public void MovingGrounderCatch_FeetKeepUpWithTheBodyBeforeTheCatch()
        {
            var rig = Rig;
            var play = RunThroughPlay(3.8, 4.98);
            var lf = KokoSim.Engine.Match.Field.FieldPosition.LeftField;
            rig.BeginFieldPlay(play, 0f);
            var plan = rig.CatchPlanForTest();
            Assert.That(plan.Length, Is.GreaterThan(0), "前提: 捕球の予定が組まれた");
            float tc = plan[0].TCatch;
            const float step = 1f / 60f;
            float body = 0f, feet = 0f, runBody = 0f, runFeet = 0f;
            Vector2 prev = Vector2.zero;
            bool have = false;
            for (float t = 0f; t <= tc + 1e-4f; t += step)
            {
                rig.SetFieldTime(t);
                rig.Tick(step);
                var f = rig.FielderFeetForTest(lf);
                if (have && t > tc - 0.30f + 1e-4f)
                {
                    body += (f.Body - prev).magnitude;
                    feet += f.FeetMps * step;
                }
                else if (have && t > tc - 0.60f)
                {
                    runBody += (f.Body - prev).magnitude;
                    runFeet += f.FeetMps * step;
                }
                prev = f.Body;
                have = true;
            }
            rig.EndFieldPlay();
            Assert.That(runBody / Mathf.Max(1e-3f, runFeet), Is.InRange(0.8f, 1.25f),
                $"前提: 走りの段では体と足が合っている（体 {runBody:F2}m・足 {runFeet:F2}m）");
            Assert.That(body, Is.GreaterThan(1.5f), $"前提: 捕る直前も体が流れている（{body:F2}m）");
            float ratio = body / Mathf.Max(1e-3f, feet);
            TestContext.WriteLine($"走り {runBody:F2}m/{runFeet:F2}m・捕る直前 {body:F2}m/{feet:F2}m（{ratio:F2} 倍）");
            // 実測（2026-12-11）: 直した後 1.64 倍／走りを止めて 1 倍で流す旧 5.47 倍／倍率だけ外す 1.84 倍／フェード 0.12 秒 1.95 倍
            // （足の運びを収録全体の平均の速さで測っていたときの値。いまの局所の根の速さで測ると直した後 1.49 倍）
            Assert.That(ratio, Is.LessThan(2.5f),
                $"捕る0.3秒前→捕球で体が {body:F2}m 動くのに足は {feet:F2}m（{ratio:F2} 倍）＝捕球の収録の上で体が滑る");
        }

        /// <summary>
        /// 球を左に見ながら横へ流れて低く捕るゴロ（issue #2243 の続き）: 前へ走り込む収録でなく、横へ走りながら捕る収録
        /// （Run_L90／R90_To_Catching_Type02）を選び、捕る直前の 0.3 秒の足の運び（収録の根の速さ×倍率）が体の流れに
        /// 近づくこと。選び直しを切る（PR #2266 の版）と前へ走り込む収録のまま足が体の半分ほどしか運ばれない。
        /// </summary>
        [Test]
        public void SidewaysGrounderCatch_PicksTheRunningCatchClipAndTheFeetKeepUp()
        {
            var rig = Rig;
            bool keep = DuelTuning.MovingCatchClipPickOffForCapture;
            try
            {
                DuelTuning.MovingCatchClipPickOffForCapture = false;
                var now = MeasureLateFeet(rig, SidewaysGrounderPlay(), KokoSim.Engine.Match.Field.FieldPosition.Shortstop, 0f);
                DuelTuning.MovingCatchClipPickOffForCapture = true;
                var old = MeasureLateFeet(rig, SidewaysGrounderPlay(), KokoSim.Engine.Match.Field.FieldPosition.Shortstop, 0f);
                TestContext.WriteLine($"直した後 {now.Clip} 体 {now.Body:F2}m・足 {now.Feet:F2}m（{now.Ratio:F2} 倍）／"
                    + $"PR #2266 の版 {old.Clip} 体 {old.Body:F2}m・足 {old.Feet:F2}m（{old.Ratio:F2} 倍）");
                Assert.That(old.Clip, Does.Contain("Run_To_Catching_Type02").Or.Contain("Catching_TypeF"),
                    "前提: 選び直さなければ低く捕る前向きの収録");
                Assert.That(now.Clip, Does.Contain("90_To_Catching_Type02"),
                    "横へ流れて捕るゴロは、横へ走りながら低く捕る収録を選ぶ");
                Assert.That(now.Body, Is.GreaterThan(1.5f), $"前提: 捕る直前も体が流れている（{now.Body:F2}m）");
                // 実測（2026-12-11）は下の TestContext の行。足の運びが体に近づく（比が 1 へ寄る）
                Assert.That(now.Ratio, Is.LessThan(old.Ratio - 0.2f),
                    $"捕る直前の体と足の比が縮んでいない（{old.Ratio:F2}→{now.Ratio:F2}）");
            }
            finally { DuelTuning.MovingCatchClipPickOffForCapture = keep; }
        }

        /// <summary>
        /// 走りながら掬った外野手を走りへ返すつなぎ（issue #2243 D の続き）: 捕った後も engine が勢いのまま運ぶ 0.3 秒、
        /// 退場する捕球の収録を止めずに（倍率も捕る直前のまま）回す＝足の運びが体の流れに近づくこと。
        /// </summary>
        [Test]
        public void RunThroughCatch_KeepsTheFeetMovingIntoTheRun()
        {
            var rig = Rig;
            bool keep = DuelTuning.MovingCatchClipPickOffForCapture;
            try
            {
                DuelTuning.MovingCatchClipPickOffForCapture = false;
                var now = MeasureLateFeet(rig, RunThroughPlay(3.8, 4.98), KokoSim.Engine.Match.Field.FieldPosition.LeftField, 0.3f);
                DuelTuning.MovingCatchClipPickOffForCapture = true;
                var old = MeasureLateFeet(rig, RunThroughPlay(3.8, 4.98), KokoSim.Engine.Match.Field.FieldPosition.LeftField, 0.3f);
                TestContext.WriteLine($"捕った後 0.3 秒: 直した後 体 {now.AfterBody:F2}m・足 {now.AfterFeet:F2}m（{now.AfterRatio:F2} 倍）／"
                    + $"PR #2266 の版 体 {old.AfterBody:F2}m・足 {old.AfterFeet:F2}m（{old.AfterRatio:F2} 倍）");
                Assert.That(now.AfterBody, Is.GreaterThan(0.5f), $"前提: 捕った後も体が運ばれる（{now.AfterBody:F2}m）");
                Assert.That(now.AfterRatio, Is.LessThan(old.AfterRatio - 0.2f),
                    $"捕った後の体と足の比が縮んでいない（{old.AfterRatio:F2}→{now.AfterRatio:F2}）");
            }
            finally { DuelTuning.MovingCatchClipPickOffForCapture = keep; }
        }

        private struct LateFeet
        {
            public string Clip;
            public float Body, Feet, AfterBody, AfterFeet;
            public float Ratio => Body / Mathf.Max(1e-3f, Feet);
            public float AfterRatio => AfterBody / Mathf.Max(1e-3f, AfterFeet);
        }

        /// <summary>捕る 0.3 秒前→捕球と、捕球→<paramref name="after"/> 秒後の、体の移動と足の運び（<c>FielderFeetForTest</c>）。</summary>
        private static LateFeet MeasureLateFeet(DuelStageRig rig, KokoSim.Engine.Match.Timeline.Playback.PlaybackPlay play,
            KokoSim.Engine.Match.Field.FieldPosition who, float after)
        {
            rig.BeginFieldPlay(play, 0f);
            var plan = rig.CatchPlanForTest();
            Assert.That(plan.Length, Is.GreaterThan(0), "前提: 捕球の予定が組まれた");
            var r = new LateFeet { Clip = rig.CatchClipsForTest()[0].Clip };
            float tc = plan[0].TCatch;
            const float step = 1f / 60f;
            Vector2 prev = Vector2.zero;
            bool have = false;
            for (float t = 0f; t <= tc + after + 1e-4f; t += step)
            {
                rig.SetFieldTime(t);
                rig.Tick(step);
                var f = rig.FielderFeetForTest(who);
                if (have && t > tc - 0.30f + 1e-4f && t <= tc + 1e-4f)
                {
                    r.Body += (f.Body - prev).magnitude;
                    r.Feet += f.FeetMps * step;
                }
                else if (have && t > tc + 1e-4f)
                {
                    r.AfterBody += (f.Body - prev).magnitude;
                    r.AfterFeet += f.FeetMps * step;
                }
                prev = f.Body;
                have = true;
            }
            rig.EndFieldPlay();
            return r;
        }

        /// <summary>遊撃手が球を左に見ながら三遊間寄りへ横に流れ、減速せずに低く捕るゴロ（issue #2243 の続き）。</summary>
        private static KokoSim.Engine.Match.Timeline.Playback.PlaybackPlay SidewaysGrounderPlay()
        {
            var fieldPt = new KokoSim.Engine.Match.Timeline.TimelinePoint(-8.0, 30.0);
            var ss = KokoSim.Engine.Match.Field.FieldPosition.Shortstop;
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>
                {
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll, T0 = 0.85, T1 = 2.0,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0), To = fieldPt,
                    },
                },
                Moves = new List<KokoSim.Engine.Match.Timeline.FielderMove>
                {
                    new KokoSim.Engine.Match.Timeline.FielderMove
                    {
                        Role = ss, T0 = 1.0, T1 = 2.0, To = fieldPt,
                        Task = KokoSim.Engine.Match.Timeline.FielderTask.FieldBall,
                        Profile = KokoSim.Engine.Match.Timeline.MoveProfile.RunIn,
                    },
                },
                FielderStarts = new Dictionary<KokoSim.Engine.Match.Field.FieldPosition, KokoSim.Engine.Match.Timeline.TimelinePoint>
                {
                    [ss] = new KokoSim.Engine.Match.Timeline.TimelinePoint(-1.0, 32.0),
                },
                Result = "テスト", Duration = 5.0, ResolvedAt = 5.0,
            };
            return KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
        }

        /// <summary>
        /// 捕球と同時に投げ始める送球（握り替えの窓が短い）で、捕ったコマに球が投げる手へ跳ばないこと（F）。
        /// 送球の収録は捕球のコマから流れ、球は描かれている投げる手に付くので、旧は捕ったコマで球が約1m跳んだ。
        /// </summary>
        [Test]
        public void ThrowStartingAtTheCatch_DoesNotJumpTheBallToTheThrowingHand()
        {
            var rig = Rig;
            var third = new KokoSim.Engine.Match.Timeline.TimelinePoint(-18.0, 24.0);
            var first = new KokoSim.Engine.Match.Timeline.TimelinePoint(
                KokoSim.Engine.Match.Field.FieldDiagramGeometry.First.X,
                KokoSim.Engine.Match.Field.FieldDiagramGeometry.First.Y);
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>
                {
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll, T0 = 0.85, T1 = 1.6,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0), To = third,
                    },
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Throw, T0 = 1.9, T1 = 2.6,
                        From = third, To = first,
                        FromRole = KokoSim.Engine.Match.Field.FieldPosition.ThirdBase,
                        ToRole = KokoSim.Engine.Match.Field.FieldPosition.FirstBase,
                    },
                },
                FielderStarts = new Dictionary<KokoSim.Engine.Match.Field.FieldPosition, KokoSim.Engine.Match.Timeline.TimelinePoint>
                {
                    [KokoSim.Engine.Match.Field.FieldPosition.ThirdBase] = third,
                    [KokoSim.Engine.Match.Field.FieldPosition.FirstBase] = first,
                },
                Result = "テスト", Duration = 4.0, ResolvedAt = 4.0,
            };
            var play = KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
            rig.BeginFieldPlay(play, 0f);
            var throws = rig.ThrowPlanForTest();
            var catches = rig.CatchPlanForTest();
            Assert.That(throws.Length, Is.GreaterThan(0), "前提: 送球の予定が組まれた");
            float tc = -1f;
            foreach (var c in catches) if (c.Pos == KokoSim.Engine.Match.Field.FieldPosition.ThirdBase) tc = c.TCatch;
            Assert.That(Mathf.Abs(throws[0].TFire - tc), Is.LessThan(0.05f), $"前提: 送球が捕球と同時に始まる（捕球 {tc:F2}s・流し始め {throws[0].TFire:F2}s）");
            const float step = 1f / 60f;
            // 捕る前の球は転がっている（この打球は約40m/s＝1コマ0.66m）。捕ったコマは「転がりの1コマ」を超えて跳ばず、
            // 捕った後の 0.1 秒は体と一緒に動くだけ＝1コマで 0.25m を超えて動かないこと（旧は捕った直後に約1m）。
            // それより後は送球の腕の振り（リリース前の手は1コマ0.5m近く動く）なので見ない
            float worst = 0f, at = 0f, rollStep = 0f, catchExcess = 0f;
            Vector3 prev = Vector3.zero;
            bool have = false;
            for (float t = 0f; t < tc + 0.25f; t += step)
            {
                rig.SetFieldTime(t);
                rig.Tick(step);
                var p = rig.BallLocalPointForTest();
                if (have)
                {
                    float d = Vector3.Distance(p, prev);
                    if (t < tc - 1e-4f) rollStep = d;
                    else if (t < tc + step - 1e-4f) catchExcess = d - rollStep;
                    else if (t <= tc + 0.1f && d > worst) { worst = d; at = t - tc; }
                }
                prev = p;
                have = true;
            }
            rig.EndFieldPlay();
            Assert.That(catchExcess, Is.LessThan(0.25f), $"捕ったコマで球が転がりの1コマ（{rollStep:F2}m）より {catchExcess:F2}m 余計に跳んだ");
            Assert.That(worst, Is.LessThan(0.25f), $"捕った後の1コマで球が {worst:F2}m 跳んだ（捕球の {at:+0.00;-0.00}s）");
        }

        // ---- 内野手がライナーをノーバウンドで捕った後の滑り（issue #1724） ----

        /// <summary>
        /// 低く強いライナーを内野手が正面で捕るとき、絵の捕球点は engine の野手の位置から届く範囲に収まること。
        /// 捕球の時刻を「グラブの高さを通る時刻」へ遡らせすぎると、捕球点が打った直後の上がり際まで本塁寄りへ数m
        /// ずれ、体をそこまで寄せて捕ってから保持の後に平行移動で戻す＝足を動かさずに滑る（体の寄せ＝0なら滑らない）。
        /// </summary>
        [TestCase(46f, 1.31f, 0.94)]   // 実測した強いライナー（打ち出し高さ1.0m・頂点1.3m）
        [TestCase(34f, 1.8f, 1.52)]    // 少し高く長い滞空
        public void InfielderLineDriveCatch_DoesNotShiftTheBodyToAFarCatchPoint(float exit, float apex, double hang)
        {
            var rig = Rig;
            var ss = KokoSim.Engine.Match.Field.FieldPosition.Shortstop;
            var pt = new KokoSim.Engine.Match.Timeline.TimelinePoint(-9.2, 37.1);
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>
                {
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Flight, T0 = 0.85, T1 = 0.85 + hang,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0), To = pt,
                        ApexHeightM = apex, LaunchHeightM = 1.0,
                    },
                },
                FielderStarts = new Dictionary<KokoSim.Engine.Match.Field.FieldPosition, KokoSim.Engine.Match.Timeline.TimelinePoint>
                {
                    [ss] = pt,
                },
                Result = "テスト", Duration = 5.0, ResolvedAt = 5.0,
            };
            rig.BeginFieldPlay(KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl), 0f);
            var plan = rig.CatchPlanForTest();
            Assert.That(plan.Length, Is.GreaterThan(0), "前提: 捕球の予定が組まれた");
            Assert.That(plan[0].Pos, Is.EqualTo(ss));
            Assert.That(plan[0].BodyShiftM, Is.LessThan(0.3f),
                $"体を {plan[0].BodyShiftM:F2}m 寄せて捕る＝捕った後に元の位置へ平行移動で戻る（足を据えたまま滑る）");
            var d = new Vector2(plan[0].Point.x - (float)pt.X, plan[0].Point.z - (float)pt.Z).magnitude;
            Assert.That(d, Is.LessThan(1.2f), $"捕球点が engine の野手の位置から {d:F2}m 離れている");
        }

        // ---- 対決ビューの切り替わりの1コマ（issue #3008） ----

        /// <summary>初球のバント: 振りかぶりの頭の仕切り直しで、始めた Idle_To_Bunt を捨てない。</summary>
        [Test]
        public void FirstPitchBunt_KeepsIdleToBuntThroughWindup()
        {
            Rig.PrepareBatterBunt(true, DuelStageRig.WindupSeconds);
            var before = Rig.BatterClipDiagForCapture().Split('\t')[0];
            if (before != DuelStageRig.BatterIdleToBuntClipName) Assert.Ignore("構えへの移行クリップが無い環境（前提: " + before + "）");
            Rig.OnPitchWindup();
            Assert.That(Rig.BatterClipDiagForCapture().Split('\t')[0], Is.EqualTo(DuelStageRig.BatterIdleToBuntClipName),
                "振りかぶりの頭の仕切り直しで、構えに入る動きが捨てられて1コマでバントの構えに替わっている");
        }

        /// <summary>構えへ戻した直後の両手の間隔が、1コマ進めた後と同じ（補正の抜けた姿勢が映らない）。</summary>
        [Test]
        public void ResetBatterToStance_AppliesPoseFixImmediately()
        {
            var rig = Rig;
            const float dt = 1f / 60f;
            for (int i = 0; i < 30; i++) rig.Tick(dt);
            var animator = rig.ActorAnimatorForCapture(0);
            float Gap() => Vector3.Distance(animator.GetBoneTransform(HumanBodyBones.LeftHand).position,
                                            animator.GetBoneTransform(HumanBodyBones.RightHand).position);
            rig.ResetForNewPlateAppearance();
            float gapNow = Gap();
            rig.Tick(1f / DuelStageRig.PoseFps);
            float gapNext = Gap();
            Assert.That(Mathf.Abs(gapNow - gapNext), Is.LessThan(0.01f),
                $"構えへ戻した直後の握りが補正前の姿勢（{gapNow:F3} → 次のコマ {gapNext:F3}）");
        }

        /// <summary>守備ビューから戻った最初のコマの打者の骨とバットが、次に姿勢が進んだコマと同じ（補正の抜けた姿勢が映らない・issue #3633）。右左・構え各種で見る。</summary>
        [TestCase(false, BatterStanceKind.Standard, TestName = "EndFieldPlay_BatterMatchesNextFrame_Right_Standard")]
        [TestCase(true, BatterStanceKind.Standard, TestName = "EndFieldPlay_BatterMatchesNextFrame_Left_Standard")]
        [TestCase(false, BatterStanceKind.KneesOut, TestName = "EndFieldPlay_BatterMatchesNextFrame_Right_KneesOut")]
        [TestCase(true, BatterStanceKind.KneesOut, TestName = "EndFieldPlay_BatterMatchesNextFrame_Left_KneesOut")]
        [TestCase(false, BatterStanceKind.Open, TestName = "EndFieldPlay_BatterMatchesNextFrame_Right_Open")]
        [TestCase(true, BatterStanceKind.Crouch, TestName = "EndFieldPlay_BatterMatchesNextFrame_Left_Crouch")]
        [TestCase(false, BatterStanceKind.OnShoulder, TestName = "EndFieldPlay_BatterMatchesNextFrame_Right_OnShoulder")]
        [TestCase(true, BatterStanceKind.HighHands, TestName = "EndFieldPlay_BatterMatchesNextFrame_Left_HighHands")]
        public void EndFieldPlay_BatterMatchesNextPoseFrame(bool batterLeft, BatterStanceKind kind)
        {
            var rig = Rig;
            rig.SetHandedness(batterLeft, false);
            rig.SetStancePoseForTest(DuelStageRig.StancePoseOf(kind));
            const float dt = 1f / 60f;
            for (int i = 0; i < 30; i++) rig.Tick(dt);
            var animator = rig.ActorAnimatorForCapture(0);
            var bones = new[] { HumanBodyBones.Hips, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
                HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
                HumanBodyBones.LeftHand, HumanBodyBones.RightHand };
            var bat = rig.BatTransformForTest;
            float half = rig.BatHalfLengthForTest;
            Vector3[] Snap()
            {
                var r = new Vector3[bones.Length + 2];
                for (int i = 0; i < bones.Length; i++) r[i] = animator.GetBoneTransform(bones[i]).position;
                r[bones.Length] = bat.position;                                        // バットの中心（握りの位置）
                r[bones.Length + 1] = bat.position + bat.up * half;                    // 先端側
                return r;
            }
            rig.BeginFieldPlay(PitcherFieldsPlay(), 0f);
            float step = 1f / DuelStageRig.PoseFps;
            for (float t = 0f; t < 1f; t += step) { rig.SetFieldTime(t); rig.Tick(step); }
            rig.EndFieldPlay();
            var now = Snap();
            rig.Tick(step);
            var next = Snap();
            float worst = 0f;
            for (int i = 0; i < now.Length; i++) worst = Mathf.Max(worst, Vector3.Distance(now[i], next[i]));
            Assert.That(worst, Is.LessThan(0.03f), $"守備ビューから戻った最初のコマの打者・バットが、次のコマと {worst * 100f:F1}cm ずれている（補正の抜けた姿勢）");
        }

        /// <summary>守備伝令の場面の後始末（セットへ戻す）で、打者の足上げの予約も捨てる（2度上げ）。</summary>
        [Test]
        public void ResetPitcherToSet_DropsBatterPreLoadReservation()
        {
            var rig = Rig;
            rig.OnPitchWindup(0.45f);
            Assert.That(rig.PreLoadArmedForTest, Is.True, "前提: 振りかぶりで足上げが予約される");
            rig.ResetPitcherToSetForTest();
            Assert.That(rig.PreLoadArmedForTest, Is.False, "セットへ戻したのに足上げの予約が残っている（明けた後に発火して2度上げ）");
            for (int i = 0; i < 120; i++) rig.Tick(1f / 60f);
            Assert.That(rig.PreLoadArmedForTest, Is.False);
        }

        /// <summary>捕手の構えは、リリースのフレームで狙いへ跳ばない（振りかぶりの間に寄せ終える）。</summary>
        [Test]
        public void Catcher_DoesNotJumpAtRelease_WhenAimWasKnownAhead()
        {
            var rig = Rig;
            const float dt = 1f / 60f;
            var pitch = new DuelPitchFlight(0.15f, 0.6f, 0.15f, 0.6f, 0.45f, 0.05f, 0.2f, 140f);
            rig.AimCatcherAhead(pitch.AimX, DuelStageRig.CatcherAimSlideSeconds);
            float prev = rig.CatcherBaseXForTest, worst = 0f;
            for (int i = 0; i < 60; i++)   // 振りかぶり（1.3秒）の途中まで
            {
                rig.Tick(dt);
                worst = Mathf.Max(worst, Mathf.Abs(rig.CatcherBaseXForTest - prev));
                prev = rig.CatcherBaseXForTest;
            }
            rig.OnPitchReleased(-1f, DuelPitchOutcome.Take, pitch, null, false, false, batterSwung: false);
            for (int i = 0; i < 20; i++)
            {
                rig.Tick(dt);
                worst = Mathf.Max(worst, Mathf.Abs(rig.CatcherBaseXForTest - prev));
                prev = rig.CatcherBaseXForTest;
            }
            Assert.That(worst, Is.LessThan(0.02f), $"捕手が1フレームで {worst * 100f:F1}cm 動いた");
        }

        /// <summary>先に寄せなかった球でも、リリースのフレームで一度に跳ばず、短い時間で狙いへ着く。</summary>
        [Test]
        public void Catcher_SlidesAfterRelease_WhenAimWasNotKnownAhead()
        {
            var rig = Rig;
            const float dt = 1f / 60f;
            var pitch = new DuelPitchFlight(0.15f, 0.6f, 0.15f, 0.6f, 0.45f, 0.05f, 0.2f, 140f);
            float x0 = rig.CatcherBaseXForTest;
            rig.OnPitchReleased(-1f, DuelPitchOutcome.Take, pitch, null, false, false, batterSwung: false);
            Assert.That(Mathf.Abs(rig.CatcherBaseXForTest - x0), Is.LessThan(0.02f), "リリースのフレームで一度に動いた");
            for (int i = 0; i < 30; i++) rig.Tick(dt);
            Assert.That(rig.CatcherBaseXForTest - x0, Is.EqualTo(0.15f).Within(0.01f), "狙いへ寄り切っていない");
        }

        // ---- 塁審の判定は走者ごとに照合する（issue #3008） ----

        /// <summary>
        /// 飛球の捕球アウト（Label=打・走者のレッグに印なし）の判定が、後の走者の塁でのアウトのレッグを横取りしない。
        /// 塁審は塁でのアウトの時刻（3.0秒）に動く＝捕球の時刻（1.0秒）では動かない。
        /// </summary>
        [Test]
        public void BaseCall_FlyOutJudgement_DoesNotStealRunnerOutLeg()
        {
            var second = KokoSim.Engine.Match.Field.FieldDiagramGeometry.Second;
            var first = KokoSim.Engine.Match.Field.FieldDiagramGeometry.First;
            var play = new KokoSim.Engine.Match.Timeline.Playback.PlaybackPlay
            {
                Name = "t", Dur = 5, Result = "x", ResAt = 1,
                Ball = new KokoSim.Engine.Match.Timeline.Playback.PlaybackBallSegment[0],
                Runners = new[]
                {
                    new KokoSim.Engine.Match.Timeline.Playback.PlaybackRunner
                    {
                        Label = "走1",
                        Segs = new[]
                        {
                            new KokoSim.Engine.Match.Timeline.Playback.PlaybackRun(1.0, 3.0,
                                new KokoSim.Engine.Match.Timeline.Playback.PlaybackVec(first.X, first.Y),
                                new KokoSim.Engine.Match.Timeline.Playback.PlaybackVec(second.X, second.Y)) { OutAtEnd = true },
                        },
                    },
                },
                Judgements = new[]
                {
                    new KokoSim.Engine.Match.Timeline.Playback.PlaybackJudgement(1.0, KokoSim.Engine.Match.Timeline.JudgementKind.Out, false, "打"),
                    new KokoSim.Engine.Match.Timeline.Playback.PlaybackJudgement(3.0, KokoSim.Engine.Match.Timeline.JudgementKind.Out, false, "走1"),
                },
            };
            var calls = Rig.BaseCallPlanForTest(play);
            Assert.That(calls.Count, Is.EqualTo(1), "塁でのアウト1件だけが予定に入るはず");
            Assert.That(calls[0].Ump, Is.EqualTo(1), "二塁の塁審が動くはず");
            Assert.That(calls[0].TStart, Is.GreaterThan(2.0f), "捕球の時刻でなく塁でのアウトの時刻に動くはず");
        }

        // ---- 塁審の判定のあいだ足が地面に着いている（issue #3326） ----

        /// <summary>
        /// アウト・セーフの判定の全コマで塁審の低い方の足が地面から -3cm〜+2cm に収まり、
        /// 足の底が待機時から -3〜+2cm・判定の始まりの1コマが5cm未満・横の位置が動かないこと（塁審は rootMotion なし＝腰を落とすと足が浮いた）。
        /// </summary>
        [TestCase(true, TestName = "BaseUmpire_FeetStayOnGround_Out")]
        [TestCase(false, TestName = "BaseUmpire_FeetStayOnGround_Safe")]
        public void BaseUmpire_FeetStayOnGround_DuringCall(bool isOut)
        {
            var rig = Rig;
            var first = KokoSim.Engine.Match.Field.FieldDiagramGeometry.First;
            var from = KokoSim.Engine.Match.Field.FieldDiagramGeometry.Second;
            var kind = isOut ? KokoSim.Engine.Match.Timeline.JudgementKind.Out : KokoSim.Engine.Match.Timeline.JudgementKind.Safe;
            var play = new KokoSim.Engine.Match.Timeline.Playback.PlaybackPlay
            {
                Name = "t", Dur = 14, Result = "x", ResAt = 1,
                Ball = new KokoSim.Engine.Match.Timeline.Playback.PlaybackBallSegment[0],
                Runners = new[]
                {
                    new KokoSim.Engine.Match.Timeline.Playback.PlaybackRunner
                    {
                        Label = "打",
                        Segs = new[]
                        {
                            new KokoSim.Engine.Match.Timeline.Playback.PlaybackRun(1.0, 3.0,
                                new KokoSim.Engine.Match.Timeline.Playback.PlaybackVec(from.X, from.Y),
                                new KokoSim.Engine.Match.Timeline.Playback.PlaybackVec(first.X, first.Y)) { OutAtEnd = isOut, CloseCall = !isOut },
                        },
                    },
                },
                Judgements = new[]
                {
                    new KokoSim.Engine.Match.Timeline.Playback.PlaybackJudgement(3.0, kind, !isOut, "打"),
                },
            };
            rig.BeginFieldPlay(play, 0f);
            var start = rig.BaseUmpGroundForTest(0);
            Assert.That(start.HasValue, "塁審が組めていない（検査が空振りしている）");
            float idleSole = rig.BaseUmpSoleHeightForTest(0).Value;
            float prevY = start.Value.Pos.y;
            var xz0 = new Vector2(start.Value.Pos.x, start.Value.Pos.z);
            const float callStart = 2.8f;   // 判定 3.0 秒の 0.2 秒前に動き出す
            float worstSole = 0f, worstStartJump = 0f, maxJump = 0f, maxDrift = 0f;
            for (float t = 0.05f; t <= 11f; t += 1f / 60f)
            {
                rig.SetFieldTime(t);
                rig.Tick(1f / 60f);
                var g = rig.BaseUmpGroundForTest(0).Value;
                // 接地の検査は GroundFix が使う足首の式でなく、足首＋つま先の骨の最低点（別の式）で測る。
                // 待機のときの高さとの差＝つま先が下を向いて沈む分も出る
                float soleDelta = rig.BaseUmpSoleHeightForTest(0).Value - idleSole;
                if (soleDelta < -0.03f || soleDelta > 0.02f) worstSole = Mathf.Max(worstSole, Mathf.Abs(soleDelta));
                float jump = Mathf.Abs(g.Pos.y - prevY);
                maxJump = Mathf.Max(maxJump, jump);
                // 判定の始まり（動き出した最初の0.1秒＝ポーズの最初のコマ）
                if (t >= callStart && t < callStart + 0.1f) worstStartJump = Mathf.Max(worstStartJump, jump);
                prevY = g.Pos.y;
                maxDrift = Mathf.Max(maxDrift, (new Vector2(g.Pos.x, g.Pos.z) - xz0).magnitude);
            }
            Assert.That(worstSole, Is.EqualTo(0f).Within(1e-6f), "低い方の足の底が待機時から -3〜+2cm を外れた（最大 " + worstSole + "m）");
            Assert.That(worstStartJump, Is.LessThan(0.05f), "判定の始まりで体の高さが1コマ5cm以上飛んだ");
            // 全コマの上限: セーフのしゃがみ込み・立ち上がりはクリップ自身が12fpsの1コマで最大10cm動く（実測）。
            // 途中は収録の動きどおりでよい（2026-12-28 オーナー決定・issue #3326）＝ここは「クリップの動き以上に飛ばない」見張り
            Assert.That(maxJump, Is.LessThan(0.11f), "1コマで体の高さが11cm以上飛んだ");
            Assert.That(maxDrift, Is.LessThan(0.001f), "塁審の横の位置が動いた");
        }

        // ---- 塁審は帽子だけ（マスク・胸当てが無い。issue #1740） ----

        /// <summary>
        /// 塁審の頭には帽子（ucap-*）だけが付き、球審用のマスク（umask-*）・捕手用の防具（cmask-*）・胸当て（chest-*）が
        /// 付かないこと。塁審は球審と同じ U2素体＋着衣なので、選手向けの帽子メッシュを被せると額が突き抜けて顔を覆い、
        /// マスクを被って見えた（絵でしか気づけない・例外もログも出ない）。
        /// </summary>
        [Test]
        public void BaseUmpire_WearsACapOnly()
        {
            var rig = Rig;
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>
                {
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Flight, T0 = 0.85, T1 = 2.0,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0),
                        To = new KokoSim.Engine.Match.Timeline.TimelinePoint(-9.2, 37.1),
                        ApexHeightM = 1.8, LaunchHeightM = 1.0,
                    },
                },
                FielderStarts = new Dictionary<KokoSim.Engine.Match.Field.FieldPosition, KokoSim.Engine.Match.Timeline.TimelinePoint>
                {
                    [KokoSim.Engine.Match.Field.FieldPosition.Shortstop] = new KokoSim.Engine.Match.Timeline.TimelinePoint(-9.2, 37.1),
                },
                Result = "テスト", Duration = 5.0, ResolvedAt = 5.0,
            };
            rig.BeginFieldPlay(KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl), 0f);
            var gear = rig.BaseUmpireHeadGearForTest();
            Assert.That(gear, Is.Not.Empty, "塁審が組めていない（検査が空振りしている）");
            Assert.That(gear, Has.Some.StartsWith("ucap-"), "塁審に帽子が付いていない");
            Assert.That(gear, Has.None.StartsWith("umask").Or.StartsWith("cmask").Or.StartsWith("chest"),
                "塁審にマスク・胸当てが付いている: " + string.Join(",", gear));
        }

        // ---- 攻撃伝令の場面は本塁の上を通らない（issue #1741） ----

        /// <summary>
        /// 攻撃伝令の場面のあいだ、伝令役も打者も本塁の上を通らず、伝令役は最初のコマから打者の横にいて（入ってくる足取りを映さない）、
        /// 打者が打席へ戻る帰りの全コマで打者と伝令役が重ならないこと（終わりは打者が打席へ戻るので離れてよい）。
        /// 伝令は打者の外側に立つのでベンチ側（先攻/後攻）に依らない＝右打者・左打者の2通り（ベンチ側は引数に無い）。
        /// 以前は伝令がベンチ側に立ち、ベンチが打者と反対側（後攻の右打者・先攻の左打者）だと
        /// ベンチから一直線の道が本塁を横切り、立ったままの伝令を打者が通り抜けた。
        /// </summary>
        [TestCase(false, TestName = "OffenseTimeout_StaysOffHomePlate_RightBatter")]
        [TestCase(true, TestName = "OffenseTimeout_StaysOffHomePlate_LeftBatter")]
        public void OffenseTimeout_StaysOffHomePlate_AndNeverOverlapsTheBatter(bool batterLeft)
        {
            var rig = Rig;
            rig.SetHandedness(batterLeft, false);
            float settle = 1f / DuelStageRig.PoseFps;
            for (int i = 0; i < 12; i++) rig.Tick(settle);
            if (!rig.BeginOffenseTimeoutScene()) Assert.Ignore("攻撃伝令の場面が組めない（収録未導入の端末）");

            const float dt = 1f / 60f;
            float minMsg = float.MaxValue, minBat = float.MaxValue, minApart = float.MaxValue, firstApart = -1f;
            for (float t = 0f; t < 40f && !rig.TimeoutSceneDone; t += dt)
            {
                var (b, m) = rig.TimeoutPositionsForCapture();
                minMsg = Mathf.Min(minMsg, m.magnitude);
                minBat = Mathf.Min(minBat, b.magnitude);
                float apart = Vector2.Distance(b, m);
                minApart = Mathf.Min(minApart, apart);
                if (firstApart < 0f) firstApart = apart;
                rig.Tick(dt);
            }
            Assert.That(rig.TimeoutSceneDone, "場面が終わらない");
            Assert.That(minMsg, Is.GreaterThan(1.0f), $"伝令役が本塁のそば（{minMsg:F2}m）を通った");
            Assert.That(minBat, Is.GreaterThan(0.6f), $"打者が本塁のそば（{minBat:F2}m）を通った");
            Assert.That(firstApart, Is.LessThan(1.0f), $"最初のコマで伝令役が打者から離れている（{firstApart:F2}m）＝ベンチから入ってくる足取りが映っている");
            Assert.That(minApart, Is.GreaterThan(0.4f), $"打者と伝令役が重なった（最小 {minApart:F2}m）");
        }

        // ---- バントのあとの打者走者の足の滑り（issue #1734） ----

        /// <summary>
        /// 本塁→一塁のレッグ1本だけの打者走者（バント・振り逃げ。engine は内野ゴロでしか駆け抜けのレッグを積まない）は、
        /// 一塁に着くまで走りの段で流れ（足の運びと進みが合う）、塁を通ってから駆け抜けの減速クリップへ移ること。
        /// 駆け抜けのレッグを補わないと、本塁→一塁の全編を減速クリップ（全長2.67s）で流す＝走り→歩きの足の運びのまま
        /// 約4秒で27mを進み、足が地面を滑る（診断は走者の毎コマの段: -2＝駆け抜けクリップ）。
        /// </summary>
        [Test]
        public void BuntBatterRunner_RunsOnTheLadderToFirst_ThenOverruns()
        {
            var rig = Rig;
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>
                {
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll, T0 = 0.85, T1 = 1.6,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0),
                        To = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 4),
                    },
                },
                Runners = new List<KokoSim.Engine.Match.Timeline.RunnerLeg>
                {
                    new KokoSim.Engine.Match.Timeline.RunnerLeg
                    {
                        Label = "打", T0 = 0.85, T1 = 5.32,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0),
                        To = new KokoSim.Engine.Match.Timeline.TimelinePoint(
                            KokoSim.Engine.Match.Field.FieldDiagramGeometry.First.X,
                            KokoSim.Engine.Match.Field.FieldDiagramGeometry.First.Y),
                        Force = true,
                    },
                },
                Result = "テスト", Duration = 7.0, ResolvedAt = 7.0,
            };
            rig.BeginFieldPlay(KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl), 0f);
            float step = 1f / DuelStageRig.PoseFps;
            for (float t = 0f; t < 6.4f; t += step)
            {
                rig.SetFieldTime(t);
                rig.Tick(step);
            }

            int onLadder = 0, overrun = 0;
            float slipMin = float.MaxValue, slipMax = 0f;
            foreach (var line in rig.RunnerDiagForCapture().Split('\n'))
            {
                var f = line.Split('\t');
                if (f.Length != 6 || f[0] != "打" || !float.TryParse(f[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ft)) continue;
                int ladder = int.Parse(f[3]);
                if (ladder == -2) { overrun++; Assert.That(ft, Is.GreaterThan(5.3f), $"塁に着く前（t={ft:F2}s）から駆け抜けクリップを流している"); }
                if (ladder < 0) continue;
                onLadder++;
                float slip = float.Parse(f[5], System.Globalization.CultureInfo.InvariantCulture);
                slipMin = Mathf.Min(slipMin, slip);
                slipMax = Mathf.Max(slipMax, slip);
            }
            Assert.That(onLadder, Is.GreaterThan(30), "一塁へ走る間、走りの段で流れていない（全編を駆け抜けクリップで流している）");
            Assert.That(overrun, Is.GreaterThan(5), "塁を通ってから駆け抜けクリップへ移っていない");
            Assert.That(slipMin, Is.GreaterThan(0.87f), $"足が地面に対して空回りしている（滑りの比 {slipMin:F2}）");
            Assert.That(slipMax, Is.LessThan(1.15f), $"足より体が速く進んでいる（滑りの比 {slipMax:F2}）");
        }

        private static KokoSim.Engine.Match.Timeline.Playback.PlaybackPlay RunThroughPlay(double fieldedAt, double release)
        {
            var fieldPt = new KokoSim.Engine.Match.Timeline.TimelinePoint(-18.5, 71.7);
            var lf = KokoSim.Engine.Match.Field.FieldPosition.LeftField;
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>
                {
                    new KokoSim.Engine.Match.Timeline.BallSegment
                    {
                        Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll, T0 = 0.85, T1 = fieldedAt,
                        From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0), To = fieldPt,
                    },
                },
                Moves = new List<KokoSim.Engine.Match.Timeline.FielderMove>
                {
                    new KokoSim.Engine.Match.Timeline.FielderMove
                    {
                        Role = lf, T0 = 1.2, T1 = fieldedAt, To = fieldPt,
                        Task = KokoSim.Engine.Match.Timeline.FielderTask.FieldBall,
                    },
                },
                FielderStarts = new Dictionary<KokoSim.Engine.Match.Field.FieldPosition, KokoSim.Engine.Match.Timeline.TimelinePoint>
                {
                    [lf] = new KokoSim.Engine.Match.Timeline.TimelinePoint(-28, 80),
                },
                Result = "テスト", Duration = 8.0, ResolvedAt = 8.0,
            };
            var rt = KokoSim.Engine.Match.Timeline.TimelineBuilder.ApplyOutfieldRunThrough(tl, lf, fieldPt, fieldedAt, release);
            Assert.That(rt.HasValue, "前提: 走りながら掬う移動が付く");
            var ball = new List<KokoSim.Engine.Match.Timeline.BallSegment>(tl.Ball)
            {
                new KokoSim.Engine.Match.Timeline.BallSegment
                {
                    Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Throw, T0 = release, T1 = release + 2.0,
                    From = rt.Value.ThrowFrom, To = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 38.8),
                    FromRole = lf, ToRole = KokoSim.Engine.Match.Field.FieldPosition.Shortstop,
                },
            };
            tl = rt.Value.Timeline with { Ball = ball };
            return KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
        }

        // ---- 外野手が左右に走りながら捕るときの球の吸い込み（issue #1768） ----

        private struct SweepCase
        {
            public bool Roll;
            public float LateralM;    // 野手が捕球点へ横に走る距離（符号つき・+x＝一塁側）
            public float DepthM;      // 野手の立ち位置から見た捕球点の奥行き（+＝前＝本塁側へ寄る…engineのy減る）
            public float ShortM;      // 野手が捕球点へ届ききらない量（engine の移動の終点が捕球点の手前）
            public float RunSpeed;
            public bool RunThrough;   // 走者ありの外野ゴロを走りながら掬う（RunIn・issue #1079）
            public float DurS;        // 球の滞空・転がりの秒数（0＝従来どおり野手が着く時刻まで。実球の速さに合わせたいときだけ指定。issue #1858）
            public bool Liner;        // 低いライナー（頂点 1.8m・最後までグラブの高さを下回りうる。issue #1858）
            public string Label => $"{(Roll ? (RunThrough ? "runthru" : "roll") : (Liner ? "liner" : "fly"))}{(DurS > 0 ? "*" : "")} lat={LateralM:+0;-0;0} depth={DepthM:+0;-0;0} short={ShortM:0.0} v={RunSpeed:0.0}";
        }

        private struct SweepResult
        {
            public SweepCase C;
            public bool Caught;
            public float TCatch, LineOffM, PulledM, GapM, BodyShiftM, BodyAlongM, BodyPerpM, RunSpeedAtCatch;
            public float BallLateralMaxM;     // 捕球前0.3秒の、描かれた球の engine の線からの横ずれの最大
            public float BallAlongMaxM;       // 同・線に沿った遅れの最大
            public float SpeedRatio;          // 捕球直前（最後の3コマ）の描かれた球の速さ ÷ engine の速さ
            public float PopMaxM;             // 捕球の時刻をまたぐ1コマ（1/60s）で描かれた球が動いた量（球自身の動きを含む参考値。判定には使わない）
            public float PlanLiftM;           // 捕球点の高さ − 捕球の瞬間の engine の球の高さ＝球を持ち上げる計画量（issue #1858）
            public float BallUpMaxM;          // 捕球前0.3秒の、描かれた球が engine の球より上へ持ち上がった量の最大
            public float BallRiseM;           // 捕球前0.3秒に、描かれた球が engine の球より余計に上へ動いた量の積み上げ＝ホップ（落ちる球は 0）
            public float GloveErrM;           // 捕球直前のコマの、ミット中心→捕球点の距離（＝捕った後に球がグラブへ飛び移る量）
            public float EngineHAtCatch, GloveYPlan;
        }

        private static KokoSim.Engine.Match.Timeline.Playback.PlaybackPlay SweepPlay(SweepCase c)
        {
            var cf = KokoSim.Engine.Match.Field.FieldPosition.CenterField;
            var start = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 80);
            var land = new KokoSim.Engine.Match.Timeline.TimelinePoint(c.LateralM, 80 - c.DepthM);
            // 野手は反応 1.0s から c.RunSpeed で捕球点（の手前 ShortM）へ走る。球はその着く時刻に着く
            double dist = System.Math.Sqrt(c.LateralM * c.LateralM + c.DepthM * c.DepthM);
            double t0 = 1.0, tEnd = t0 + (dist - c.ShortM) / c.RunSpeed + (c.ShortM > 0 ? 0.05 : 0.0);
            double moveEnd = tEnd;
            if (c.DurS > 0)
            {
                // 実球の速さ: 球は DurS かけて飛び、野手は着地の 0.3 秒前に着いて待つ
                tEnd = 0.85 + c.DurS;
                moveEnd = tEnd - 0.3;
                t0 = moveEnd - (dist - c.ShortM) / c.RunSpeed;
            }
            var run = new KokoSim.Engine.Match.Timeline.TimelinePoint(
                land.X - (dist > 1e-6 ? c.LateralM / dist * c.ShortM : 0), land.Z + (dist > 1e-6 ? c.DepthM / dist * c.ShortM : 0));
            var seg = new KokoSim.Engine.Match.Timeline.BallSegment
            {
                Kind = c.Roll ? KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll : KokoSim.Engine.Match.Timeline.BallSegmentKind.Flight,
                T0 = 0.85, T1 = tEnd,
                From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0), To = land,
                ApexHeightM = c.Roll ? 0 : (c.Liner ? 1.8 : 22.0), LaunchHeightM = 1.0,
            };
            var tl = new KokoSim.Engine.Match.Timeline.PlayTimeline
            {
                Ball = new List<KokoSim.Engine.Match.Timeline.BallSegment> { seg },
                Moves = new List<KokoSim.Engine.Match.Timeline.FielderMove>
                {
                    new KokoSim.Engine.Match.Timeline.FielderMove
                    {
                        Role = cf, T0 = t0, T1 = moveEnd, To = run,
                        Task = KokoSim.Engine.Match.Timeline.FielderTask.FieldBall,
                    },
                },
                FielderStarts = new Dictionary<KokoSim.Engine.Match.Field.FieldPosition, KokoSim.Engine.Match.Timeline.TimelinePoint> { [cf] = start },
                Result = "テスト", Duration = tEnd + 4.0, ResolvedAt = tEnd + 4.0,
            };
            if (c.RunThrough)
            {
                var rt = KokoSim.Engine.Match.Timeline.TimelineBuilder.ApplyOutfieldRunThrough(tl, cf, run, tEnd, tEnd + 1.2);
                if (rt.HasValue) tl = rt.Value.Timeline;
            }
            return KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
        }

        private SweepResult RunSweepCase(DuelStageRig rig, SweepCase c)
        {
            var res = new SweepResult { C = c };
            var play = SweepPlay(c);
            rig.BeginFieldPlay(play, 0f);
            var m = rig.CatchMeasureForTest();
            if (m.Length == 0) return res;
            var e = m[0];
            res.Caught = true;
            res.TCatch = e.TCatch; res.LineOffM = e.LineOffM; res.PulledM = e.PulledM; res.GapM = e.GapM;
            res.BodyShiftM = e.BodyShift.magnitude;
            var pa = KokoSim.Engine.Match.Timeline.Playback.PlaybackEvaluator.FielderAt(play, e.Pos, e.TCatch - 0.05f).Pos;
            var pb = KokoSim.Engine.Match.Timeline.Playback.PlaybackEvaluator.FielderAt(play, e.Pos, e.TCatch + 0.05f).Pos;
            var v = new Vector2((float)(pb.X - pa.X), (float)(pb.Y - pa.Y)) / 0.1f;
            res.RunSpeedAtCatch = v.magnitude;
            res.EngineHAtCatch = e.EngineAtCatch.y; res.GloveYPlan = e.Point.y;
            res.PlanLiftM = e.Point.y - e.EngineAtCatch.y;
            if (v.magnitude > 0.5f && res.BodyShiftM > 1e-4f)
            {
                var vd = v.normalized;
                res.BodyAlongM = Vector2.Dot(e.BodyShift, vd);
                res.BodyPerpM = Mathf.Abs(e.BodyShift.x * vd.y - e.BodyShift.y * vd.x);
            }

            float dt = 1f / 60f;
            float tPrev = float.NaN; Vector3 dPrev = default, ePrev = default;
            float speedNum = 0f, speedDen = 0f; int nTail = 0;
            float riseSum = 0f;
            Vector3 popPrev = default; bool havePop = false;
            for (float t = 0f; t < e.TCatch + 0.15f; t += dt)
            {
                rig.SetFieldTime(t);
                rig.Tick(dt);
                if (t >= e.TCatch - dt)
                {
                    var dp = rig.BallLocalPointForTest();
                    if (havePop && t >= e.TCatch && t - dt < e.TCatch) res.PopMaxM = (dp - popPrev).magnitude;
                    popPrev = dp; havePop = true;
                }
                if (t >= e.TCatch + 0.05f) continue;
                if (t < e.TCatch - 0.6f) continue;
                var b = KokoSim.Engine.Match.Timeline.Playback.PlaybackEvaluator.BallAt(play, t);
                if (!b.HasValue) continue;
                var eng = new Vector3((float)b.Value.X, (float)b.Value.H, (float)b.Value.Y);
                var disp = rig.BallLocalPointForTest();
                if (!float.IsNaN(tPrev) && t < e.TCatch)
                {
                    var ed = eng - ePrev;
                    var dd = disp - dPrev;
                    if (t >= e.TCatch - 3.5f * dt) { speedNum += dd.magnitude; speedDen += ed.magnitude; nTail++; }
                    if (t >= e.TCatch - 0.3f)
                    {
                        res.BallUpMaxM = Mathf.Max(res.BallUpMaxM, disp.y - eng.y);
                        // 描かれた球が上へ動いた分から、engine の球自身が上へ動いた分を引いたものの積み上げ（落ちる球は 0）
                        riseSum += Mathf.Max(0f, Mathf.Max(0f, disp.y - dPrev.y) - Mathf.Max(0f, eng.y - ePrev.y));
                        res.BallRiseM = riseSum;
                        var dir = new Vector2(ed.x, ed.z);
                        if (dir.sqrMagnitude > 1e-8f)
                        {
                            dir.Normalize();
                            var off = new Vector2(disp.x - eng.x, disp.z - eng.z);
                            res.BallLateralMaxM = Mathf.Max(res.BallLateralMaxM, Mathf.Abs(off.x * dir.y - off.y * dir.x));
                            res.BallAlongMaxM = Mathf.Max(res.BallAlongMaxM, Mathf.Abs(Vector2.Dot(off, dir)));
                        }
                    }
                }
                tPrev = t; dPrev = disp; ePrev = eng;
            }
            res.SpeedRatio = speedDen > 1e-4f ? speedNum / speedDen : 1f;
            var ge = rig.CatchGloveErrForTest();
            res.GloveErrM = ge.Length > 0 ? ge[0] : -1f;
            return res;
        }

        private static IEnumerable<SweepCase> SweepCases()
        {
            foreach (var roll in new[] { false, true })
            foreach (var lat in new[] { 0f, -16f, -10f, 10f, 16f })
            foreach (var depth in new[] { 0f, 8f, -8f })
            foreach (var sh in new[] { 0f, 0.6f })
                yield return new SweepCase { Roll = roll, LateralM = lat, DepthM = depth, ShortM = sh, RunSpeed = 7f };
            foreach (var lat in new[] { -16f, -10f, 10f, 16f })
            foreach (var depth in new[] { 0f, 8f, -8f })
                yield return new SweepCase { Roll = true, RunThrough = true, LateralM = lat, DepthM = depth, ShortM = 0f, RunSpeed = 7f };
            foreach (var lat in new[] { 0f, -16f, -10f, 10f, 16f })
            foreach (var depth in new[] { 0f, 8f, -8f })
            {
                // 実球の速さ（issue #1858）: 中堅フライは約4秒滞空・ライナーは約2秒・ゴロは約5秒で転がる
                yield return new SweepCase { LateralM = lat, DepthM = depth, RunSpeed = 7f, DurS = 4.2f };
                yield return new SweepCase { Liner = true, LateralM = lat, DepthM = depth, RunSpeed = 7f, DurS = 2.0f };
                yield return new SweepCase { Roll = true, LateralM = lat, DepthM = depth, RunSpeed = 7f, DurS = 4.0f };
            }
        }

        private static string SweepTable(List<SweepResult> rs)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("case\tcaught\ttCatch\trunV\tgap\tpulled\tlineOff\tbodyShift\tbodyAlong\tbodyPerp\tballLatMax\tballAlongMax\tspeedRatio\tpopMax\tengineH\tpointY\tplanLift\tballUpMax\tgloveErr\tballRise");
            foreach (var r in rs)
                sb.AppendLine(string.Format(ci, "{0}\t{1}\t{2:F2}\t{3:F1}\t{4:F2}\t{5:F2}\t{6:F3}\t{7:F2}\t{8:F2}\t{9:F2}\t{10:F3}\t{11:F3}\t{12:F2}\t{13:F2}\t{14:F3}\t{15:F3}\t{16:F3}\t{17:F3}\t{18:F3}\t{19:F3}",
                    r.C.Label, r.Caught ? 1 : 0, r.TCatch, r.RunSpeedAtCatch, r.GapM, r.PulledM, r.LineOffM, r.BodyShiftM, r.BodyAlongM, r.BodyPerpM,
                    r.BallLateralMaxM, r.BallAlongMaxM, r.SpeedRatio, r.PopMaxM,
                    r.EngineHAtCatch, r.GloveYPlan, r.PlanLiftM, r.BallUpMaxM, r.GloveErrM, r.BallRiseM));
            return sb.ToString();
        }

        private const int MaxUncaughtSweepCases = 0;     // 2026-12-28 の実測（117本中すべて捕球を組めた）
        private const int MaxUnmeasuredGloveCases = 0;   // 同・グラブ誤差が未計測の当たりも0

        /// <summary>
        /// 外野手が左右・前後へ走って捕るとき、描かれた球が捕球の直前に engine の線（放物線・転がり）を外れて
        /// グラブへ吸い込まれないこと（issue #1768）。捕球前0.3秒の球の横ずれが小さく、ゴロは捕球直前の速さが
        /// engine の転がる速さのまま残る（捕球点へ補間すると終端速度が0になり、減速しながら止まった点へ寄っていた）。
        /// 実測の表は <c>out/issue1768-sweep.tsv</c> に書く。
        /// </summary>
        [Test]
        public void OutfieldCatch_BallStaysOnItsLine_WhileFielderRunsSideways()
        {
            var rig = Rig;
            var rs = new List<SweepResult>();
            foreach (var c in SweepCases())
            {
                rs.Add(RunSweepCase(rig, c));
                rig.EndFieldPlay();
            }
            var dir = System.IO.Path.Combine(Application.dataPath, "..", "out");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "issue1768-sweep.tsv"), SweepTable(rs));

            var bad = new System.Text.StringBuilder();
            int caught = 0, unmeasuredGlove = 0;
            var skipped = new System.Text.StringBuilder();
            foreach (var r in rs)
            {
                if (!r.Caught) { skipped.Append(r.C.Label).Append(' '); continue; }
                caught++;
                if (r.GloveErrM < 0f) unmeasuredGlove++;   // 未計測(-1)は下の「> 0.10」を黙って通ってしまう
                if (r.BallLateralMaxM > 0.03f) bad.AppendLine($"{r.C.Label}: 球が線から横へ {r.BallLateralMaxM:F3}m");
                if (r.C.Roll && r.SpeedRatio < 0.75f) bad.AppendLine($"{r.C.Label}: 捕球直前の球の速さが engine の {r.SpeedRatio:P0}");
                // 捕球前0.3秒に球が下から持ち上がらない（ゴロ・低いライナーは、グラブが球の高さへ下りて迎える・issue #1858）
                if (r.BallRiseM > 0.05f) bad.AppendLine($"{r.C.Label}: 球が捕球の前に {r.BallRiseM:F3}m 持ち上がる（捕球点の高さ {r.GloveYPlan:F2}m・engine の球 {r.EngineHAtCatch:F2}m）");
                // 捕った瞬間に球がグラブへ飛び移らない＝捕球直前のコマのグラブが捕球点に届いている
                if (r.GloveErrM > 0.10f) bad.AppendLine($"{r.C.Label}: 捕球直前のグラブが捕球点から {r.GloveErrM:F3}m（球が捕った瞬間に飛び移る）");
            }
            TestContext.WriteLine($"捕球を組めなかった当たり {rs.Count - caught}/{rs.Count}: {skipped}／グラブ誤差が未計測 {unmeasuredGlove}");
            // 許す件数は今の実測で固定する（増えたら、検査が黙って飛ばしている当たりが増えたということ）。
            Assert.That(rs.Count - caught, Is.LessThanOrEqualTo(MaxUncaughtSweepCases), $"捕球を組めなかった当たりが増えた: {skipped}");
            Assert.That(unmeasuredGlove, Is.LessThanOrEqualTo(MaxUnmeasuredGloveCases), "グラブの誤差を測れなかった当たりが増えた");
            Assert.That(caught, Is.GreaterThan(rs.Count / 2), "前提: 捕球の予定が組めた本数");
            Assert.That(bad.Length, Is.EqualTo(0), "捕球の直前に球が線を外れる／減速して吸い込まれる:\n" + bad);
        }

        /// <summary>外野の滞空1本を捕る予定を組み、捕球の収録名を返す（issue #1972）。</summary>
        private string FlightCatchClip(double endZ, double seconds, double apexM, double launchM)
        {
            var cf = KokoSim.Engine.Match.Field.FieldPosition.CenterField;
            var seg = KokoSim.Engine.Match.Timeline.Playback.EndpointBallSegment.From(new KokoSim.Engine.Match.Timeline.BallSegment
            {
                Kind = KokoSim.Engine.Match.Timeline.BallSegmentKind.Flight, T0 = 0, T1 = seconds,
                From = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, 0), To = new KokoSim.Engine.Match.Timeline.TimelinePoint(0, endZ),
                ApexHeightM = apexM, LaunchHeightM = launchM,
            });
            var play = new KokoSim.Engine.Match.Timeline.Playback.PlaybackPlay
            {
                Name = "fly", Dur = seconds + 1, Result = "fly", ResAt = seconds, Ball = new[] { seg },
                Starts = new Dictionary<KokoSim.Engine.Match.Field.FieldPosition, KokoSim.Engine.Match.Timeline.Playback.PlaybackVec>
                { { cf, new KokoSim.Engine.Match.Timeline.Playback.PlaybackVec(0, endZ) } },
            };
            var rig = Rig;
            rig.BuildFieldCatchPlanForTest(play);
            return rig.FieldCatchDiagForCapture();
        }

        /// <summary>
        /// 浅い角度で落ちてくる外野フライ（落下の0.1秒前で高さ約1m・水平に3m）は、グラブの高さを通る時刻まで遡ると
        /// 野手から遠く離れる＝遡りの上限で付け替えられない。このとき低い帯の収録（Catching_TypeF＝ゴロを掬う形）へ
        /// 選び直さない（issue #1972。センターフライをかがんで捕っていた）。
        /// </summary>
        [Test]
        public void OutfieldFly_IsNotCaughtWithTheGrounderClip()
        {
            // 浅い球は頭の上で待つ収録の対象外（UnderFlyCatchTests）。角度の境目を動かしても、ここは浅い球の選び方を見続ける
            float keep = DuelTuning.UnderFlyMinDescentDeg;
            try
            {
                DuelTuning.UnderFlyMinDescentDeg = 90f;
                var diag = FlightCatchClip(82, 3.75, 9.2, 0);
                Assert.That(diag, Does.Not.Contain("Catching_TypeF"), "飛球をゴロ用の低い収録で捕っている:\n" + diag);
                Assert.That(diag, Does.Contain("Catching_Type"), "捕球の予定が組めていない:\n" + diag);
            }
            finally { DuelTuning.UnderFlyMinDescentDeg = keep; }
        }

        /// <summary>低く強いライナーは従来どおり低い収録で迎える（issue #1858 を壊さない）。</summary>
        [Test]
        public void LowLiner_StillUsesTheLowClip()
        {
            var diag = FlightCatchClip(40, 1.3, 1.5, 1.0);
            Assert.That(diag, Does.Contain("Catching_TypeF"), "低いライナーが胸の収録になっている:\n" + diag);
        }

        // ---- 打者のトップ・踏み出しの補正（DuelBatterTopOpen。design-18 §4.5-㉗） ----

        // ---- 足上げ（PreLoad）の速さ（issue #2246） ----

        /// <summary>
        /// 足上げはリリースの前に始めるので、球の到達を見込みで予約し、リリースで倍率だけ合わせ直す。見込みが実際より
        /// 短いと、トップへ早く着きすぎて残りをゆっくり流す＝毎球「速い→急にゆっくり→速い」になる（旧 0.45 秒固定で、
        /// 実測の中央値 0.536 秒に対し倍率の中央値 0.6）。見込みどおりの球なら、合わせ直しの倍率が基準からほぼ動かないこと。
        /// 振る球は振り出し→接触を SwingSpeed で回すぶん足上げ側が少し遅くなる（空振りで約0.85）。
        /// ポーズは 12fps の格子で進むので、リリースの時点のクリップ時刻は最後の格子の値＝格子の位相で倍率が最大で約2割
        /// 上へ振れる（位相 0〜1コマで 1.01〜1.23 倍。2026-12-10 実測）。範囲はその振れを含めて取る。
        /// </summary>
        [TestCase(0.50f, DuelPitchOutcome.Take, 0f)]
        [TestCase(0.54f, DuelPitchOutcome.Take, 0f)]
        [TestCase(0.54f, DuelPitchOutcome.Take, 0.047f)]
        [TestCase(0.63f, DuelPitchOutcome.Take, 0f)]
        [TestCase(0.54f, DuelPitchOutcome.CalledStrike, 0f)]
        [TestCase(0.54f, DuelPitchOutcome.SwingMiss, 0f)]
        [TestCase(0.54f, DuelPitchOutcome.SwingMiss, 0.047f)]
        public void PreLoad_KeepsTheLoadSpeedThroughTheRelease(float flight, DuelPitchOutcome outcome, float phase)
        {
            var rig = Rig;
            var pitch = new DuelPitchFlight(0f, 0.6f, 0f, 0.6f, flight, 0.05f, 0.2f, 130f);
            if (phase > 0f) rig.Tick(phase);
            rig.OnPitchWindup(flight);
            const float dt = 1f / 60f;
            for (float t = dt; t < DuelStageRig.WindupSeconds + 1e-4f; t += dt) rig.Tick(dt);
            rig.OnPitchReleased(-1f, outcome, pitch, null);
            float ratio = rig.BatterLoadRatioForCapture;
            Assert.That(ratio, Is.InRange(0.8f, 1.3f), $"リリースで足上げの倍率が {ratio:F2} 倍に変わった（到達 {flight:F2}s・{outcome}・位相 {phase:F3}）");
        }

        /// <summary>
        /// 到達の長い球（遅い変化球）でも、リリースまでに足上げが始まっていること。足上げの予約はリリースの
        /// (足上げの実秒 − 到達の見込み) 前なので、到達が長いほどリリース間際になり、0.8秒級では予約がリリースより後になる。
        /// 予約が発火しないままリリースが来ると、構えから打撃クリップの頭を2倍速で振る＝足上げの無いスイングになる
        /// （2026-12-10 の撮影で1球目に出た。issue #2246）。リリースの時点で足上げに入っていて（頭出しへ落ちていない）、倍率が保たれること。
        /// </summary>
        [TestCase(0.70f, DuelPitchOutcome.SwingMiss, 0f)]
        [TestCase(0.70f, DuelPitchOutcome.SwingMiss, 0.047f)]
        [TestCase(0.80f, DuelPitchOutcome.SwingMiss, 0f)]
        [TestCase(0.80f, DuelPitchOutcome.SwingMiss, 0.047f)]
        [TestCase(0.80f, DuelPitchOutcome.Take, 0.021f)]
        public void PreLoad_StartsByTheRelease_ForLongFlights(float flight, DuelPitchOutcome outcome, float phase)
        {
            var rig = Rig;
            var pitch = new DuelPitchFlight(0f, 0.6f, 0f, 0.6f, flight, 0.05f, 0.2f, 130f);
            if (phase > 0f) rig.Tick(phase);
            rig.OnPitchWindup(flight);
            const float dt = 1f / 60f;
            for (float t = dt; t < DuelStageRig.WindupSeconds + 1e-4f; t += dt) rig.Tick(dt);
            rig.OnPitchReleased(-1f, outcome, pitch, null);
            var b = rig.BatterClipForTest;
            Assert.That(b.OnSwingClip, Is.True, "リリースで打撃クリップに入っていない");
            // 足上げの頭は 0.15 秒（到達が長いと予約が詰まって 0.145 秒ほどから）。合わせ直しが効かずに頭出しへ落ちると 0 秒から振る
            Assert.That(b.Time, Is.GreaterThanOrEqualTo(0.10f), $"打撃クリップの頭（{b.Time:F3} 秒）から振った＝足上げなしの振り");
            float ratio = rig.BatterLoadRatioForCapture;
            Assert.That(ratio, Is.InRange(0.6f, 1.5f), $"リリースで足上げの倍率が {ratio:F2} 倍（到達 {flight:F2}s・{outcome}・位相 {phase:F3}）");
        }

        /// <summary>
        /// 足上げへのクロスフェードが明けるクリップ時刻は、ポーズの格子（30fps）の位相に依らず毎球同じであること。
        /// 打者はルートモーションで動き、フェードの間だけ切っている＝明ける時刻がずれると、そこから溜まる体の向きと位置が
        /// 変わり、トップ〜接触の形が毎球ぶれる（頭出しを手前へずらした試作で、右打者の肩・腰の線が約8°閉じた。issue #2246）。
        /// </summary>
        [TestCase(0f)]
        [TestCase(0.021f)]
        [TestCase(0.047f)]
        [TestCase(0.071f)]
        public void PreLoad_FadeEndsAtTheSameClipTime_WhateverThePosePhase(float phase)
        {
            var rig = Rig;
            const float dt = 1f / 60f;
            if (phase > 0f) rig.Tick(phase);
            rig.OnPitchWindup(0.54f);
            float fadeEnd = -1f;
            for (float t = 0f; t < DuelStageRig.WindupSeconds + 0.5f && fadeEnd < 0f; t += dt)
            {
                rig.Tick(dt);
                var b = rig.BatterClipForTest;
                if (b.OnSwingClip && !b.Fading) fadeEnd = b.Time;
            }
            Assert.That(fadeEnd, Is.GreaterThan(0f), "足上げのクロスフェードが明けなかった");
            Assert.That(fadeEnd, Is.EqualTo(0.47f).Within(0.002f), $"フェードの明けがクリップ {fadeEnd:F3} 秒（位相 {phase:F3}）");
        }

        /// <summary>
        /// クロスフェードを始めた直後の骨の位置は、始める前とほぼ同じであること（issue #2589）。
        /// 重みを退場側100%へ倒しても評価し直さないと、Seek で書いた移る先の姿勢が1コマ映ってから元へ戻る。
        /// セット姿勢（クリップ0秒）→振りかぶりの切り口（1.75秒）は手の位置が大きく違う＝跳べば数十cm動く。
        /// </summary>
        [Test]
        public void Crossfade_FirstFrame_KeepsThePoseItLeaves()
        {
            var rig = Rig;
            rig.ResetForNewPlateAppearance();   // OnPitchWindup が先頭でやる仕切り直しを済ませ、セット姿勢を確定させてから測る
            for (int i = 0; i < 60; i++) rig.Tick(1f / 60f);   // 仕切り直しのクロスフェードを明かし、純粋なセット姿勢にする
            var anim = rig.PitcherAnimator;
            Assert.That(anim, Is.Not.Null, "投手が組めていない");
            var before = PoseSnapshot(anim);
            rig.OnPitchWindup(0.5f);
            AssertPoseKept(before, PoseSnapshot(anim), "振りかぶりの1コマ目");
        }

        // 足・手（腰からの位置）と顔の向き。手と顔はポーズのコマごとに補正が乗る所＝補正の掛け直しが抜けるとここだけが跳ぶ（issue #2589）
        private static readonly HumanBodyBones[] FadeStartBones =
            { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftHand, HumanBodyBones.RightHand };

        private static (Vector3[] Pos, Quaternion Head) PoseSnapshot(Animator anim)
        {
            var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            var pos = new Vector3[FadeStartBones.Length];
            for (int k = 0; k < pos.Length; k++) pos[k] = anim.GetBoneTransform(FadeStartBones[k]).position - hips.position;
            return (pos, anim.GetBoneTransform(HumanBodyBones.Head).rotation);
        }

        private static void AssertPoseKept((Vector3[] Pos, Quaternion Head) before, (Vector3[] Pos, Quaternion Head) after, string where)
        {
            for (int k = 0; k < FadeStartBones.Length; k++)
                Assert.That((after.Pos[k] - before.Pos[k]).magnitude, Is.LessThan(0.12f),
                    $"{where}: {FadeStartBones[k]} が腰から {(after.Pos[k] - before.Pos[k]).magnitude:F3}m 跳んだ");
            Assert.That(Quaternion.Angle(before.Head, after.Head), Is.LessThan(12f),
                $"{where}: 顔の向きが {Quaternion.Angle(before.Head, after.Head):F0}° 跳んだ");
        }

        /// <summary>
        /// 打者の足上げへのクロスフェード（CrossfadeActorToClip 経由・Tick の中から始まる）の1コマ目でも、
        /// 構えの姿勢から足が跳ばないこと（issue #2589）。評価し直さないと、スイングクリップ側の姿勢が1コマ映る。
        /// </summary>
        [Test]
        public void Crossfade_ToClip_FirstFrame_KeepsTheBatterPose()
        {
            var rig = Rig;
            const float dt = 1f / 60f;
            for (int i = 0; i < 60; i++) rig.Tick(dt);
            var anim = rig.BatterAnimator;
            Assert.That(anim, Is.Not.Null, "打者が組めていない");
            bool started = false;
            rig.OnPitchWindup(0.54f);
            for (float t = 0f; t < DuelStageRig.WindupSeconds + 0.5f && !started; t += dt)
            {
                var prev = PoseSnapshot(anim);
                rig.Tick(dt);
                var b = rig.BatterClipForTest;
                if (b.OnSwingClip && b.Fading)
                {
                    started = true;
                    AssertPoseKept(prev, PoseSnapshot(anim), "足上げの1コマ目");
                }
            }
            Assert.That(started, Is.True, "足上げのクロスフェードが始まらなかった");
        }

        /// <summary>見込みは投手ごとの直近の到達時間の中央値（たまの変化球で振れない）。数がたまるまでは実測の中央値。</summary>
        [Test]
        public void PreLoadFlight_IsThePitchersRecentMedian()
        {
            var est = new DuelPreLoadFlight();
            Assert.That(est.Estimate(7), Is.EqualTo(DuelPreLoadFlight.DefaultSeconds), "履歴が無いのに既定でない");
            est.Record(7, 0.47f);
            est.Record(7, 0.48f);
            Assert.That(est.Estimate(7), Is.EqualTo(DuelPreLoadFlight.DefaultSeconds), "2球で見込みを決めた");
            est.Record(7, 0.66f);   // 変化球
            est.Record(7, 0.47f);
            est.Record(7, 0.49f);
            Assert.That(est.Estimate(7), Is.EqualTo(0.48f).Within(1e-5f), "中央値でない（変化球で振れた）");
            Assert.That(est.Estimate(8), Is.EqualTo(DuelPreLoadFlight.DefaultSeconds), "別の投手の履歴が混ざった");
            est.Record(8, 0f);   // 弾道の無い球は記録しない
            est.Record(8, 0f);
            est.Record(8, 0f);
            Assert.That(est.Estimate(8), Is.EqualTo(DuelPreLoadFlight.DefaultSeconds), "弾道の無い球を記録した");
            for (int i = 0; i < 20; i++) est.Record(7, 0.60f);
            Assert.That(est.Estimate(7), Is.EqualTo(0.60f).Within(1e-5f), "古い球が窓から抜けない");
        }

        /// <summary>
        /// 開き戻しは足上げ〜トップの間だけで、接触（打撃クリップ 1.17秒）と構え（頭）では 0 であること。
        /// 接触まで残ると、腕が届く時刻と立ち位置で解いた接触の形（§4.5-⑪）が黙って崩れる。
        /// 体ごと回す分は前足の着地（0.86秒）までに抜け切ること＝着地した足が地面の上で回らない。
        /// </summary>
        [Test]
        public void BatterTopOpen_IsOnlyBetweenLegLiftAndTop()
        {
            Assert.That(DuelBatterTopOpen.Weight(0f), Is.EqualTo(0f), "構え（クリップの頭）で開いている");
            Assert.That(DuelBatterTopOpen.Weight(0.7f), Is.EqualTo(1f).Within(1e-4f), "足上げ〜トップで開き切っていない");
            Assert.That(DuelBatterTopOpen.Weight(1.17f), Is.EqualTo(0f), "接触まで開きが残っている");
            Assert.That(DuelBatterTopOpen.Weight(1.433f), Is.EqualTo(0f), "振り抜きで開いている");
            Assert.That(DuelBatterTopOpen.BodyShare(0.3f), Is.EqualTo(1f).Within(1e-4f), "足上げで体ごと回していない");
            Assert.That(DuelBatterTopOpen.BodyShare(0.86f), Is.EqualTo(0f), "前足の着地まで体ごとの回しが残っている");
            Assert.That(DuelBatterTopOpen.StrideWeight(0.86f), Is.EqualTo(1f).Within(1e-4f), "前足が着くまでに踏み出しの位置を直し切っていない");
        }

        /// <summary>
        /// バットを立てる補正は水平の向きを変えず、仰角だけを下限まで上げること。すでに立っているバット・下限0は触らない。
        /// </summary>
        [Test]
        public void BatterTopOpen_RaiseBat_LiftsOnlyTheElevation()
        {
            var flat = new Vector3(0.6f, 0.3f, -0.74f).normalized;   // 仰角 約17°
            var up = DuelBatterTopOpen.RaiseBat(flat, 60f);
            float elev = Mathf.Asin(Mathf.Clamp(up.y, -1f, 1f)) * Mathf.Rad2Deg;
            Assert.That(elev, Is.EqualTo(60f).Within(0.05f), "仰角が下限になっていない");
            var h0 = new Vector2(flat.x, flat.z).normalized;
            var h1 = new Vector2(up.x, up.z).normalized;
            Assert.That(Vector2.Dot(h0, h1), Is.GreaterThan(0.9999f), "水平の向きが変わった");

            var steep = new Vector3(0.2f, 0.95f, -0.1f).normalized;  // 仰角 約77°
            Assert.That(DuelBatterTopOpen.RaiseBat(steep, 60f), Is.EqualTo(steep), "すでに立っているバットを寝かせた");
            Assert.That(DuelBatterTopOpen.RaiseBat(flat, 0f), Is.EqualTo(flat), "下限0で触った");
        }

        /// <summary>
        /// 体ごとの開き戻しは、軸足（後ろ足）を動かさず・回さずに、肩の線を本塁側へ開くこと。左打者（鏡映親）でも同じ向き。
        /// 向きを取り違えると開くはずが余計に閉じ、鏡映の符号を落とすと左打者だけ閉じる（どちらも絵でしか気づけない）。
        /// </summary>
        [TestCase(false, TestName = "BatterTopOpen_OpensTowardThePlate_RearFootPlanted_RightBatter")]
        [TestCase(true, TestName = "BatterTopOpen_OpensTowardThePlate_RearFootPlanted_LeftBatter")]
        public void BatterTopOpen_OpensTowardThePlate_AndKeepsTheRearFootPlanted(bool batterLeft)
        {
            var rig = Rig;
            rig.SetHandedness(batterLeft, false);
            float step = 1f / DuelStageRig.PoseFps;
            for (int i = 0; i < 6; i++) rig.Tick(step);
            var anim = rig.BatterAnimator;
            Assert.That(anim, Is.Not.Null, "打者が組めていない");
            var rear = anim.GetBoneTransform(HumanBodyBones.RightFoot);
            var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            Vector3 toPlate = TowardPlate(rig, hips.position);

            foreach (float bodyShare in new[] { 1f, 0f })
            {
                Vector3 footPos = rear.position, hipsPos = hips.position;
                Quaternion footRot = rear.rotation;
                float before = Vector3.Dot(ShoulderLine(anim), toPlate);
                DuelBatterTopOpen.Apply(anim, 35f, 1f, bodyShare, batterLeft);
                float after = Vector3.Dot(ShoulderLine(anim), toPlate);
                string how = bodyShare > 0.5f ? "体ごと" : "背骨";
                Assert.That(after - before, Is.GreaterThan(0.25f),
                    $"{how}: 肩の線が本塁側へ開いていない（前足の肩→後ろ足の肩の本塁向き成分 {before:F2}→{after:F2}）");
                Assert.That(Vector3.Distance(rear.position, footPos), Is.LessThan(0.002f), $"{how}: 軸足が動いた");
                Assert.That(Quaternion.Angle(rear.rotation, footRot), Is.LessThan(0.2f), $"{how}: 軸足が地面の上で回った");
                if (bodyShare < 0.5f)
                    Assert.That(Vector3.Distance(hips.position, hipsPos), Is.LessThan(0.002f), "背骨: 腰（下半身）が動いた");
                rig.Tick(step);   // ポーズを評価し直す（補正は相対回転なので積み上げない）
            }
        }

        /// <summary>
        /// 腰をずらす補正は、両足を指定の置き場所に残し（前足・軸足は指定ぶんだけ動く）、足の向きを変えないこと。
        /// 脚の IK を落とすと腰と一緒に足が滑り、足の向きの戻しを落とすと踏んでいる足が回る。
        /// </summary>
        [Test]
        public void BatterTopOpen_ShiftHips_KeepsBothFeetWhereTold()
        {
            var rig = Rig;
            var anim = rig.BatterAnimator;
            Assert.That(anim, Is.Not.Null, "打者が組めていない");
            Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips),
                lead = anim.GetBoneTransform(HumanBodyBones.LeftFoot), rear = anim.GetBoneTransform(HumanBodyBones.RightFoot);
            Vector3 away = -TowardPlate(rig, hips.position);
            Vector3 hipShift = away * 0.07f, leadShift = away * 0.06f, rearShift = away * 0.03f;
            Vector3 hips0 = hips.position, lead0 = lead.position, rear0 = rear.position;
            Quaternion leadRot = lead.rotation, rearRot = rear.rotation;

            DuelBatterTopOpen.ShiftHips(anim, hipShift, leadShift, rearShift);

            Vector3 moved = hips.position - hips0;
            Assert.That(Vector3.Dot(moved, away), Is.EqualTo(0.07f).Within(0.002f), "腰が指定ぶん動いていない");
            Assert.That(Vector3.Distance(lead.position, lead0 + leadShift), Is.LessThan(0.01f), "前足が置き場所からずれた");
            Assert.That(Vector3.Distance(rear.position, rear0 + rearShift), Is.LessThan(0.01f), "軸足が置き場所からずれた");
            Assert.That(Quaternion.Angle(lead.rotation, leadRot), Is.LessThan(0.2f), "前足の向きが変わった");
            Assert.That(Quaternion.Angle(rear.rotation, rearRot), Is.LessThan(0.2f), "軸足の向きが変わった");
        }

        /// <summary>前足の肩→後ろ足の肩（収録は右打者＝左肩→右肩）の水平の向き。</summary>
        private static Vector3 ShoulderLine(Animator anim)
        {
            var d = anim.GetBoneTransform(HumanBodyBones.RightUpperArm).position
                    - anim.GetBoneTransform(HumanBodyBones.LeftUpperArm).position;
            d.y = 0f;
            return d.normalized;
        }

        /// <summary>from から本塁（投手と捕手を結ぶ線）へ向かう水平の単位ベクトル。打席の左右に依らない。</summary>
        private static Vector3 TowardPlate(DuelStageRig rig, Vector3 from)
        {
            Vector3 p = rig.ActorAnimatorForCapture(1).transform.position, c = rig.ActorAnimatorForCapture(2).transform.position;
            Vector3 line = p - c; line.y = 0f; line.Normalize();
            Vector3 v = c - from; v.y = 0f;
            v -= line * Vector3.Dot(v, line);
            return v.normalized;
        }

        // ---- バント構えの状態は1つ（issue #2588） ----

        private string BatterIdleName()
        {
            // BatterClipDiagForCapture: クリップ名 \t 時刻 \t 待機クリップ名 \t フェード残り \t バント中か
            return Rig.BatterClipDiagForCapture().Split('\t')[2];
        }

        [Test]
        public void BuntThenDefenseViewThenBunt_IdleStaysBuntLoop()
        {
            Rig.PrepareBatterBunt(true);
            Assert.AreEqual(DuelStageRig.BatterBuntLoopClipName, BatterIdleName(), "前提: バント指示で待機が Bunt_Loop");
            Rig.ApplyCalibration(DuelCalibration.Default);   // 守備ビュー明けの再適用
            Assert.AreEqual(DuelStageRig.BatterBuntLoopClipName, BatterIdleName(), "守備ビュー明けでも Bunt_Loop のまま");
            Rig.PrepareBatterBunt(true);
            Assert.AreEqual(DuelStageRig.BatterBuntLoopClipName, BatterIdleName());
        }

        [Test]
        public void BuntThenPlateAppearanceHead_IdleReturnsToNormalStance()
        {
            Rig.PrepareBatterBunt(true);
            Rig.ResetBatterBuntForPlateAppearanceHead();
            Rig.ResetForNewPlateAppearance();
            Assert.AreNotEqual(DuelStageRig.BatterBuntLoopClipName, BatterIdleName(), "打席の頭で通常の構えへ");
            Assert.IsTrue(Rig.BatterClipDiagForCapture().EndsWith("False"));
        }

        [Test]
        public void BuntKeptThroughPitchWindupReset()
        {
            Rig.PrepareBatterBunt(true);
            Rig.ResetForNewPlateAppearance();   // 投球の頭は同じ入口を通る＝バント構えを下ろさない
            Assert.AreEqual(DuelStageRig.BatterBuntLoopClipName, BatterIdleName());
        }

        /// <summary>
        /// 据え置き明けに構えへ戻るクロスフェードは、止めた姿勢から始まること（issue #2587）。
        /// 退場側をクリップ0秒の姿勢から作ると、据え置き明けに姿勢が1コマで跳ぶ。
        /// 骨の移動量では測れなかった（フェードを始めたコマに移る先の姿勢が映る件＝#2589 と、接地・ルートの補正が
        /// 同じコマに混ざり、実装を壊しても直しても同じ値になる）ので、退場側のクリップ時刻を直接読む。
        /// 実装を壊して（退場時刻に -1 を渡す＝0秒の姿勢）赤になることを確認済み。
        /// </summary>
        [Test]
        public void Catcher_ReturnToStance_FadesOutFromTheHeldPose()
        {
            var rig = Rig;
            var pitch = new DuelPitchFlight(0.05f, 0.2f, 0.05f, 0.6f, 0.5f, 0.05f, 0.2f, 140f);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.Take, pitch, null);
            const float dt = 1f / 60f;
            float exitTime = -1f;
            for (int i = 0; i < 600 && exitTime < 0f; i++)
            {
                rig.Tick(dt);
                exitTime = rig.CatcherFadeFromTimeForTest;
            }
            Assert.That(rig.CatcherFadingForTest, Is.True, "据え置き明けのクロスフェードが起きなかった");
            Assert.That(exitTime, Is.GreaterThan(0.05f), $"退場側がクリップ {exitTime:F3}s（0秒の姿勢）から始まっている");
        }

        /// <summary>見逃し（トップで据え置き）→構えのクロスフェードも、止めた姿勢から始まること（issue #2587）。</summary>
        [Test]
        public void Batter_TakeHold_ReturnToStance_FadesOutFromTheHeldPose()
        {
            var rig = Rig;
            var pitch = new DuelPitchFlight(0.05f, 0.2f, 0.05f, 0.6f, 0.5f, 0.05f, 0.2f, 140f);
            rig.OnPitchWindup(0.5f);
            const float dt = 1f / 60f;
            for (float t = dt; t < DuelStageRig.WindupSeconds + 1e-4f; t += dt) rig.Tick(dt);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.Take, pitch, null);
            // 据え置き（0.45秒）が明けて構えへ戻るクロスフェードに入るまで進め、退場側の時刻を読む。
            // 退場側がクリップ0秒の姿勢だと、トップ用の開き戻しの補正まで0秒の姿勢に掛かって上体が余計に回る
            float exitTime = -1f;
            bool fading = false;
            for (int i = 0; i < 900 && !fading; i++)
            {
                rig.Tick(dt);
                if (i * dt >= 0.6f && rig.BatterClipForTest.Fading) { fading = true; exitTime = rig.BatterFadeFromTimeForTest; }
            }
            Assert.That(fading, Is.True, "見逃しの据え置き明けのクロスフェードが起きなかった");
            Assert.That(exitTime, Is.GreaterThan(0.3f), $"退場側がクリップ {exitTime:F3}s（0秒の姿勢）から始まっている");
        }

        // ---- 左打者は右打者の鏡写し（DuelBatterPose の mirrored。issue #2596） ----

        /// <summary>
        /// 同じ骨の姿勢・同じクリップ時刻で、鏡映親の下で mirrored:true の補正を掛けた骨の位置が、
        /// 鏡映なしで mirrored:false の補正を掛けた骨の位置と（体のローカル座標で）一致すること。
        /// 胴・肘のポール・前腕のひねり・手首のひねりと横振りは固定の角度で回すので、鏡像の空間で符号を
        /// 裏返さないと左打者だけ逆へ回る（構えで肘が約42°・接触で胴が約16°ずれていた）。
        /// 時刻 0.30=構え（肘・手首）／1.17=接触（胴が全開）。
        /// </summary>
        [TestCase(0.30f, 0f, TestName = "LeftBatter_IsMirrorOfRight_Stance")]
        [TestCase(1.17f, 0f, TestName = "LeftBatter_IsMirrorOfRight_Contact")]
        [TestCase(0.30f, 20f, TestName = "LeftBatter_IsMirrorOfRight_HeadYawOffset")]   // 視線の微調整角も鏡写し（issue #3008）
        public void LeftBatter_IsMirrorOfRight(float clipTime, float headYawOffsetDeg)
        {
            var animator = Rig.ActorAnimatorForCapture(0);
            Assert.That(animator, Is.Not.Null, "打者が組めていない");
            var body = animator.transform;
            var all = body.GetComponentsInChildren<Transform>(true);
            var savedPos = new Vector3[all.Length];
            var savedRot = new Quaternion[all.Length];
            for (int i = 0; i < all.Length; i++) { savedPos[i] = all[i].localPosition; savedRot[i] = all[i].localRotation; }
            var oldParent = body.parent;
            var oldLocalPos = body.localPosition;
            var oldLocalRot = body.localRotation;
            var oldScale = body.localScale;
            Vector3 aimLocal = new Vector3(0f, 1.2f, 3f);
            var cal = DuelCalibration.Default;
            cal.HeadYawOffsetDeg = headYawOffsetDeg;
            var bones = new[]
            {
                HumanBodyBones.Hips, HumanBodyBones.Chest, HumanBodyBones.Head,
                HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal,
                HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal,
                HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
            };
            Vector3[] Measure()
            {
                var r = new Vector3[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    var b = animator.GetBoneTransform(bones[i]);
                    r[i] = b == null ? Vector3.zero : body.InverseTransformPoint(b.position);
                }
                return r;
            }
            void Restore()
            {
                for (int i = 0; i < all.Length; i++) { all[i].localPosition = savedPos[i]; all[i].localRotation = savedRot[i]; }
            }

            GameObject mirror = null;
            try
            {
                DuelBatterPose.Apply(animator, cal, clipTime, body.TransformPoint(aimLocal), 1f, 1f, false);
                var right = Measure();
                Restore();

                // 鏡映親（x=0面・無回転・scale.x=-1）の下へ、同じ向きのまま入れる
                mirror = new GameObject("MirrorTest");
                mirror.transform.localScale = new Vector3(-1f, 1f, 1f);
                body.SetParent(mirror.transform, false);
                body.localScale = oldScale;
                // Restore() が体自身の位置と向きも元のローカルの値へ戻す。比べるのは体のローカル座標なので、
                // 鏡映親の下での置き場所（位置・向き）は結果に影響しない。
                Restore();
                DuelBatterPose.Apply(animator, cal, clipTime, body.TransformPoint(aimLocal), 1f, 1f, true);
                var left = Measure();

                for (int i = 0; i < bones.Length; i++)
                    Assert.That(Vector3.Distance(right[i], left[i]), Is.LessThan(0.01f),
                        $"{bones[i]} が右打者の鏡写しでない（体のローカルで {Vector3.Distance(right[i], left[i]) * 100f:F1}cm ずれ・t={clipTime}）");
            }
            finally
            {
                body.SetParent(oldParent, false);
                body.localPosition = oldLocalPos;
                body.localRotation = oldLocalRot;
                body.localScale = oldScale;
                Restore();
                if (mirror != null) Object.DestroyImmediate(mirror);
            }
        }

        // ---- バントの構えで胴の補正を切る（issue #2923） ----

        /// <summary>
        /// 胴の補正の重み0で、バント系クリップの全区間（0〜1.6秒）の時刻に当てても背骨が回らないこと。
        /// 窓がスイング用の時刻表＝Bunt_Loop の末尾で上体が約6°ひねられ、ループの頭で元へ飛んでいた。
        /// 重みを掛けない実装へ壊すと赤になる（呼び側 DuelStageRig.FixBatterPose は 1−BuntBatFlatWeight を渡す）。
        /// </summary>
        [Test]
        public void BuntStance_TorsoFixIsOff_AllClipTimes()
        {
            var animator = Rig.ActorAnimatorForCapture(0);
            Assert.That(animator, Is.Not.Null, "打者が組めていない");
            var body = animator.transform;
            var all = body.GetComponentsInChildren<Transform>(true);
            var savedPos = new Vector3[all.Length];
            var savedRot = new Quaternion[all.Length];
            for (int i = 0; i < all.Length; i++) { savedPos[i] = all[i].localPosition; savedRot[i] = all[i].localRotation; }
            var spine = new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest };
            var cal = DuelCalibration.Default;
            try
            {
                for (float t = 0f; t <= 1.6f; t += 0.05f)
                    foreach (bool mirrored in new[] { false, true })
                    {
                        for (int i = 0; i < all.Length; i++) { all[i].localPosition = savedPos[i]; all[i].localRotation = savedRot[i]; }
                        DuelBatterPose.Apply(animator, cal, t, body.TransformPoint(new Vector3(0f, 1.2f, 3f)),
                            0f, 0f, mirrored, 0f);
                        foreach (var b in spine)
                        {
                            var tr = animator.GetBoneTransform(b);
                            if (tr == null) continue;
                            // 頭の補正は首・頭だけを回す＝背骨は胴の補正が切れていれば動かない
                            Assert.That(Quaternion.Angle(tr.rotation, SavedWorld(all, savedRot, tr)),
                                Is.LessThan(0.01f), $"{b} が胴の補正で回っている（t={t:F2}・mirrored={mirrored}）");
                        }
                    }
            }
            finally
            {
                for (int i = 0; i < all.Length; i++) { all[i].localPosition = savedPos[i]; all[i].localRotation = savedRot[i]; }
            }
        }

        /// <summary>
        /// 実際の再生経路（リグを回す）で、バント構えの間に渡る胴の重みが0であること（issue #2923）。
        /// 呼び側 FixBatterPose が torsoWeight を渡し忘れる変異を見張る。通常の構えでは1のまま。
        /// </summary>
        [Test]
        public void BuntStance_RigPassesZeroTorsoWeight_NormalStanceKeepsOne()
        {
            var rig = Rig;
            const float dt = 1f / 60f;
            for (int i = 0; i < 30; i++) rig.Tick(dt);
            Assert.That(DuelBatterPose.LastTorsoWeightForTest, Is.EqualTo(1f), "通常の構えで胴の補正が切れている");
            rig.PrepareBatterBunt(true);
            float maxW = 0f;
            // 移行（1.1秒）＋ループ1周以上。移行の間は 1→0 へなめらかに下がり、構えに入ったら0
            for (int i = 0; i < 60 * 3; i++)
            {
                rig.Tick(dt);
                if (i > 60 * 2) maxW = Mathf.Max(maxW, DuelBatterPose.LastTorsoWeightForTest);
            }
            Assert.That(maxW, Is.EqualTo(0f).Within(1e-4f), "バント構えの間も胴の補正が掛かっている");
        }

        private static Quaternion SavedWorld(Transform[] all, Quaternion[] savedRot, Transform bone)
        {
            // 保存した localRotation から世界回転を組み直す（親の回転も保存値で）
            var q = Quaternion.identity;
            var chain = new System.Collections.Generic.List<Transform>();
            for (var t = bone; t != null; t = t.parent) chain.Add(t);
            for (int k = chain.Count - 1; k >= 0; k--)
            {
                int idx = System.Array.IndexOf(all, chain[k]);
                q *= idx >= 0 ? savedRot[idx] : chain[k].localRotation;
            }
            return q;
        }
    }
}
