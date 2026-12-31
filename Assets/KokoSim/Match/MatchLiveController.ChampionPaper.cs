using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Nation.Tournaments;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>優勝の号外を開くところ（紙面を選んで写真を撮り、結果画面へ渡す）。</summary>
    public sealed partial class MatchLiveController
    {
        /// <summary>
        /// 優勝の号外を見せる（「優勝」のテロップのあと）。写真はここで撮る＝3D を使えない端末では写真なしの紙面になる。
        /// 材料が無い・紙面を組めなかったときは false＝呼び元がそのまま結果画面へ進む（優勝の記録を止めない）。
        /// </summary>
        private bool OpenChampionPaper()
        {
            if (_championPaper == null || _title?.Extra is not { } source || _finalResult == null) return false;
            ChampionExtraPage page;
            try { page = ChampionExtra.Compose(source.With(_finalResult, _managerIsAway)); }
            catch (System.Exception e)
            {
                Debug.LogError("[優勝の号外] 紙面を組めなかった。結果画面へ進む。\n" + e);
                return false;
            }
            OpenPaper(page, _finalResult, _title.IsNational);
            return true;
        }

        private void OpenPaper(ChampionExtraPage page, GameResult result, bool national)
        {
            RenderTexture ring = null;
            RenderTexture[] shots = null;
            if (_duelRig != null && _duelRig.Available)
            {
                if (_duelRig.WalkoffSceneActive) ring = _duelRig.CopyStage(ChampionPaperView.RingWidth, ChampionPaperView.RingHeight, new Vector2(0.5f, 0.46f), 0.54f);
                shots = ShootPaper(page, result);
                _duelColorsOffenseIsTop = null;   // 写真のために塗り替えた＝次に描くときは塗り直す
                _duelRig.FreezeForGameEnd();
            }
            _championTelop?.Hide();
            _championPaper.Open(page, national, shots, ring);
            KokoSim.Unity.Audio.MatchSfx.PlayChampionPaper();
        }

        /// <summary>紙面の形に合う写真を撮る。利き腕・打席・投法は、写す選手の打席の記録から取る。</summary>
        private RenderTexture[] ShootPaper(ChampionExtraPage page, GameResult result)
        {
            var own = _managerIsAway ? _awayColors : _homeColors;
            var opponent = _managerIsAway ? _homeColors : _awayColors;
            int bench = _prog.BenchEntryCount(_managerIsAway);
            var hero = page.Feature.Subject ?? page.Hero;
            var (left, sidearm, batsLeft, pitcherLeft) = HandsOf(hero, page, result);
            switch (page.Layout)
            {
                case ChampionLayout.Team: return One(_duelRig.ShootRingPhoto(2048, 1000, own, opponent, bench, DuelStageRig.RingView.Team));
                case ChampionLayout.Streak: return One(_duelRig.ShootRingPhoto(2048, 700, own, opponent, bench, DuelStageRig.RingView.Streak));
                case ChampionLayout.Members: return One(_duelRig.ShootRingPhoto(1140, 1140, own, opponent, bench, DuelStageRig.RingView.Sky));
                case ChampionLayout.Stadium: return One(_duelRig.ShootStadiumPhoto(2048, 670, own, opponent, left && hero.Pitching, sidearm && hero.Pitching));
                case ChampionLayout.Shutout: return One(_duelRig.ShootPitcherSidePhoto(976, 976, own, opponent, left, sidearm, release: false));
                case ChampionLayout.Vintage: return One(_duelRig.ShootPitcherSidePhoto(960, 840, own, opponent, left, sidearm, release: true));
                case ChampionLayout.Walkoff: return _duelRig.ShootSwingPhotos(675, 996, own, opponent, batsLeft, pitcherLeft, DuelStageRig.SwingSequence);
                case ChampionLayout.Comeback: return _duelRig.ShootSwingPhotos(375, 996, own, opponent, batsLeft, pitcherLeft, DuelStageRig.SwingFollow);
                case ChampionLayout.Rout: return _duelRig.ShootSwingPhotos(600, 1308, own, opponent, batsLeft, pitcherLeft, DuelStageRig.SwingThrough);
            }
            const int w = ChampionPaperView.PhotoWidth, h = ChampionPaperView.PhotoHeight;   // 主役の一面・地元紙
            return One(hero.Pitching ? _duelRig.ShootPitcherPhoto(w, h, own, opponent, left, sidearm, bench)
                : _duelRig.ShootBatterPhoto(w, h, own, opponent, batsLeft, pitcherLeft));

            static RenderTexture[] One(RenderTexture photo) => new[] { photo };
        }

        /// <summary>写す選手の利き腕と投法・打席と相手投手の利き腕。打者なら、足の上げ方と振り終わりの癖も役者へ移す。</summary>
        private (bool ThrowsLeft, bool Sidearm, bool BatsLeft, bool PitcherLeft) HandsOf(ChampionHero hero, ChampionExtraPage page, GameResult result)
        {
            bool flip = HeroMirroredForCapture;
            foreach (var e in result.Log)
            {
                if (hero.Pitching && e.IsTop != page.OwnIsAway && e.PitcherSourceId == hero.PlayerId)
                    return ((e.PitcherThrows == Handedness.Left) != flip, e.PitcherStyle != ThrowingStyle.Overhand, false, false);
                if (!hero.Pitching && e.IsTop == page.OwnIsAway && e.BatterSourceId == hero.PlayerId)
                {
                    bool pitcherLeft = e.PitcherThrows == Handedness.Left;
                    _duelRig.LegLift = e.BatterLegLift;
                    _duelRig.SetBatFinish(KokoSim.Engine.Nation.BatFinishes.For(e.BatterSourceId, e.BatterName));
                    return (false, false, (e.BatterBats == Handedness.Switch ? !pitcherLeft : e.BatterBats == Handedness.Left) != flip, pitcherLeft);
                }
            }
            return (flip, false, flip, false);
        }

        /// <summary>号外の「つぎへ」: 結果画面へ進む。</summary>
        private void CloseChampionPaper()
        {
            _championPaper.Close();
            FinishGameEndHandOff();
        }
    }
}
