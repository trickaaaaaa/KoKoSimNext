using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Practice;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 判定用の弾道特徴量テーブル（<see cref="TrajectoryFeatureTable"/>）を先に作っておく。
    /// 表は「空気密度の節点×回転軸の節点7つ（0〜180°・30°刻み。回転軸はキレで連続に動く, issue #911）」で最大21枚。遅延生成のままだと
    /// 最初の試合がこの構築を丸ごと待つ。決定論には関係しない（表は決定論的な純構築・どの順で作っても中身は同じ）。
    ///
    /// <para><b>Windows / Editor</b>: 起動直後に別スレッドで天候（気温）の全月ぶんの密度を覆う21枚を作る（<see cref="Start"/>）。</para>
    ///
    /// <para><b>ブラウザ版</b>はスレッドが無く、1枚約1.8秒×21枚＝約37秒をその場で走らせることになる（issue #2040）。
    /// そこでビルドのときに全部作って同梱し（<c>WebDemoBuild</c>）、起動時に読む（<see cref="LoadPacked"/>・issue #2409）。
    /// 同梱が無い・係数が違うときは、試合の前に<b>その試合の空気密度で引く表だけ</b>を、割合つきの待ち表示（<see cref="LoadingJob"/>）で
    /// 1枚ずつコマを返して作る（<see cref="StepsForPendingMatch"/>・<see cref="MatchStartFlow"/>）。作った表は残るので、
    /// 同じ気温帯の次の試合は待たない。表の中身・引き方は同じ＝結果は変わらない。</para>
    /// </summary>
    public static class TrajectoryTableWarmup
    {
        private static Task _task;

        public static void Start()
        {
            if (_task != null) return;
            // ブラウザ版は起動時に作らず、同梱した表を読む（読めなければ最初の試合の前に要る分だけ作る）。
            if (!BackgroundWork.Threaded) { LoadPacked(); return; }
            _task = BackgroundWork.Run(() =>
            {
                try
                {
                    var ctx = new GameContext();
                    var (min, max) = AllSeasonsDensityRange(ctx);
                    TrajectoryFeatureTable.Prewarm(ctx.Aerodynamics, ctx.Mound, min, max,
                        maxParallelism: BackgroundWork.Parallelism(Math.Min(4, Environment.ProcessorCount - 2)));
                }
                catch (Exception e) { UnityEngine.Debug.LogException(e); }
            });
        }

        /// <summary>同梱した表の Resources 名（<c>WebDemoBuild</c> がビルドの間だけ置く）。</summary>
        internal const string PackResource = "TrajectoryTables";

        /// <summary>同梱する表（全月の気温を覆う全部）を作って書き出す。戻り値は枚数。ビルドのときに呼ぶ。</summary>
        internal static int WritePack(System.IO.Stream stream)
        {
            var ctx = new GameContext();
            var (min, max) = AllSeasonsDensityRange(ctx);
            return TrajectoryFeatureTable.WritePack(stream, ctx.Aerodynamics, ctx.Mound, min, max);
        }

        /// <summary>同梱した表を読む。無い・壊れているときは警告だけ出す（試合の前に作る従来の経路が効く）。</summary>
        private static void LoadPacked()
        {
            try
            {
                var asset = UnityEngine.Resources.Load<UnityEngine.TextAsset>(PackResource);
                if (asset == null) { UnityEngine.Debug.LogWarning("[弾道の表] ビルドに入っていない（試合の前に作る）"); return; }
                using (var stream = new System.IO.MemoryStream(asset.bytes)) TrajectoryFeatureTable.LoadPack(stream);
                UnityEngine.Resources.UnloadAsset(asset);
            }
            catch (Exception e) { UnityEngine.Debug.LogException(e); }
        }

        private static (double Min, double Max) AllSeasonsDensityRange(GameContext ctx)
            => DensityRange(ctx, WeatherModel.CoolestTemperatureC, WeatherModel.HottestTemperatureC);

        /// <summary>気温の範囲（最低〜最高）を密度の範囲（最小＝暑い・最大＝寒い）へ写す。</summary>
        private static (double Min, double Max) DensityRange(GameContext ctx, double coolestC, double hottestC)
        {
            var min = WeatherModel.AirDensityAt(hottestC, ctx.Aerodynamics.AirDensity, WeatherModel.Base);
            var max = WeatherModel.AirDensityAt(coolestC, ctx.Aerodynamics.AirDensity, WeatherModel.Base);
            return (min, max);
        }

        /// <summary>
        /// ブラウザ版で、自校の次戦（大会戦または練習試合）が引く表のうち、まだ作っていない分の手順
        /// （1要素＝1枚）。スレッドで回す版は常に空（起動時に全部作っている）。試合の天気は対戦カード画面
        /// （<c>MatchPreviewState</c>）と同じ Fork 鎖で覗く＝実際の試合の気温と一致する。
        /// </summary>
        public static IReadOnlyList<Action> StepsForPendingMatch(GameSession session)
        {
            if (BackgroundWork.Threaded) return Array.Empty<Action>();
            try
            {
                var ctx = new GameContext();
                var aero = ctx.Aerodynamics;
                if (PendingMatchTemperatureC(session) is { } temperatureC)
                    aero = WeatherModel.ApplyTo(aero, temperatureC, PlayerMatchResolver.CurrentWeatherCoefficients());
                return TrajectoryFeatureTable.PrewarmStepsForMatch(aero, ctx.Mound, skipBuilt: true);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogException(e);   // 覗けなければ待ち表示なしで、試合が引くとき作る（従来どおり）
                return Array.Empty<Action>();
            }
        }

        /// <summary>
        /// ブラウザ版で、その月の気温の範囲（<paramref name="weather"/> の下限〜上限）で引き得る表のうち、まだ作っていない分の手順。
        /// 気温が試合ごとに決まる裏のフルシム（他地区の秋季予選など）の前に使う。スレッドで回す版は常に空。
        /// </summary>
        public static IReadOnlyList<Action> StepsForWeather(WeatherCoefficients weather)
        {
            if (BackgroundWork.Threaded || weather == null || !weather.Enabled) return Array.Empty<Action>();
            var ctx = new GameContext();
            var (min, max) = DensityRange(ctx, weather.MinTemperatureC, weather.MaxTemperatureC);
            return TrajectoryFeatureTable.PrewarmSteps(ctx.Aerodynamics, ctx.Mound, min, max, skipBuilt: true);
        }

        /// <summary>
        /// ブラウザ版で、<paramref name="weather"/> の月の表を、裏の仕事として1枚ずつ先に作る（待たせる操作の裏の仕事に並ぶ）。
        /// 同じ裏の仕事の列で後から足したフルシムより先に回るので、そのフルシムは作成済みの表を引くだけで済む。
        /// </summary>
        public static void QueueForWeather(WeatherCoefficients weather)
        {
            var steps = StepsForWeather(weather);
            if (steps.Count == 0) return;
            var next = 0;
            BackgroundWork.RunSteps(() =>
            {
                try { steps[next](); }
                catch (Exception e) { UnityEngine.Debug.LogException(e); }
                next++;
                return next < steps.Count;
            });
        }

        /// <summary>手順を1枚ずつコマを返しながら回す（<see cref="LoadingJob"/> の手順）。割合つきの待ち表示が進む。</summary>
        public static System.Collections.IEnumerator Routine(IReadOnlyList<Action> steps)
        {
            for (var i = 0; i < steps.Count; i++)
            {
                try { steps[i](); }
                catch (Exception e) { UnityEngine.Debug.LogException(e); }
                LoadingPopup.SetProgress((i + 1) / (float)steps.Count);
                yield return null;   // 1枚ごとにコマを返す＝割合と棒が進む
            }
        }

        // 対戦カード画面（MatchPreviewState.FillTournamentConditions / FillPracticeConditions）と同じ引き方。
        // 屋内の球場・天候が無効なら気温は効かない（null＝基準の空気密度）。
        private static double? PendingMatchTemperatureC(GameSession session)
        {
            var coefficients = PlayerMatchResolver.CurrentWeatherCoefficients();
            if (!coefficients.Enabled) return null;
            if (session.PendingMatchIsPractice)
            {
                var opponent = session.PracticeOpponent;
                if (opponent == null) return null;
                var practiceRng = PracticeMatchScheduler.MatchRngAfterAcceptance(
                    GameSession.PracticeMatchRng(opponent.Id, session.PracticeWeek));
                return WeatherModel.SampleForMatch(practiceRng.Fork(2), coefficients).TemperatureC;
            }
            var runner = session.Runner;
            if (runner == null || runner.Finished) return null;
            var matchRng = runner.PeekNextPlayerMatchRng();
            var stadium = matchRng == null
                ? null
                : PlayerMatchResolver.StadiumFor(runner.NextMatchRoundsRemaining, matchRng, NationService.PrefectureId);
            if (stadium?.Indoor == true) return null;
            return runner.PeekNextMatchWeather(coefficients)?.TemperatureC;
        }
    }
}
