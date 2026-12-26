using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 大会種別 → その大会を戦う球場の判定寸法（設計書13 §1）。
    ///
    /// <para>甲子園（夏本戦・センバツ）は固有の球場。夏・秋の県大会は汎用ティア方式
    /// （序盤＝市営級／準決勝・決勝＝県営級。<see cref="RegionalStadiumTier"/>）で寸法差を実際の判定へ反映する。
    /// 神宮大会は明治神宮野球場（issue #904）。地区大会は<b>その年の開催県</b>の球場（序盤＝市営級／準決勝・決勝＝開催県の秋の決勝球場・issue #1860）。</para>
    ///
    /// <para>判定に使う寸法をここ1箇所に集約する＝自校戦（<see cref="PlayerMatchResolver"/>）と
    /// 裏試合（<see cref="KoshienEntry"/>）が別々の球場で試合をしないため。</para>
    /// </summary>
    public static class MatchStadium
    {
        /// <summary>
        /// その大会の球場寸法。甲子園・神宮大会は固有の球場、割当の無い大会は既定。
        /// 戻り値が null のときは <c>GameContext</c> の初期値をそのまま使う（＝呼び出し側で分岐しない）。
        /// </summary>
        public static FieldGeometry For(TournamentKind kind)
            => ForStadium(kind)?.ToFieldGeometry() ?? Default;

        /// <summary>
        /// 県大会（夏・秋）向けのラウンド対応版。<paramref name="roundsRemaining"/> と
        /// <paramref name="rng"/> は <see cref="RegionalStadiumTier.For"/> へそのまま渡す
        /// （null可＝ラウンド不明・rng不要な呼び出しは序盤の固定球場へ落ちる）。
        /// 地区大会は開催県を渡したときだけ県大会と同じ形。それ以外の種別は<see cref="For(TournamentKind)"/>と同じ結果。
        /// </summary>
        /// <param name="regionalHostPrefectureId">地区大会（<see cref="TournamentKind.Regional"/>）を開く県（<see cref="RegionalHostPrefectureId"/>）。
        /// null の地区大会は球場割当なし（null）。地区大会以外では使わない。</param>
        /// <param name="prefectureId">自校の県。県大会の準決勝・決勝の球場を決める（東京は神宮・issue #904、神奈川の夏は横浜スタジアム・issue #956、
        /// 秋は夏と会場が違う県の実在の会場・issue #1020）。秋季地区予選は県の決勝球場へ流さず汎用に戻す（#956・決定27）。</param>
        public static FieldGeometry For(TournamentKind kind, int? roundsRemaining, IRandomSource? rng, int? prefectureId = null, int? regionalHostPrefectureId = null)
            => ForStadium(kind, roundsRemaining, rng, prefectureId, regionalHostPrefectureId)?.ToFieldGeometry() ?? Default;

        /// <summary>
        /// <see cref="For(TournamentKind)"/> と同じ判定で、寸法だけでなく球場そのもの（名称を含む）を返す
        /// （issue #803・電光掲示板の球場名表示）。甲子園・神宮は固有球場、それ以外は球場割当が
        /// 無い＝実体が無いので null（表示側で推測しない）。
        /// </summary>
        public static Stadium? ForStadium(TournamentKind kind) => kind switch
        {
            TournamentKind.SummerKoshien or TournamentKind.SenbatsuKoshien => Stadium.Koshien,
            TournamentKind.Jingu => Stadium.Jingu,   // 明治神宮大会（issue #904）
            _ => null,
        };

        /// <summary>
        /// <see cref="For(TournamentKind, int?, IRandomSource?)"/> と同じ判定・同じ乱数消費で、球場そのもの
        /// （名称を含む）を返す。<b>rng の引き方を変えない</b>＝<see cref="For(TournamentKind, int?, IRandomSource?)"/>
        /// と同時に同じ呼び出し元で両方呼ぶと二重に乱数を消費するので、名前も寸法も必要なときはこちらだけを呼び
        /// <c>.ToFieldGeometry()</c> で寸法を取る（<see cref="PlayerMatchResolver"/> 参照）。
        /// </summary>
        public static Stadium? ForStadium(TournamentKind kind, int? roundsRemaining, IRandomSource? rng, int? prefectureId = null, int? regionalHostPrefectureId = null)
            => kind switch
            {
                TournamentKind.Regional when regionalHostPrefectureId is { } host
                    => RegionalStadiumTier.ForStadium(roundsRemaining, rng, host, summer: false),
                TournamentKind.Summer or TournamentKind.Autumn or TournamentKind.Spring
                    => RegionalStadiumTier.ForStadium(roundsRemaining, rng, prefectureId, summer: kind == TournamentKind.Summer),
                // 春季地区大会は汎用の球場（issue #1814）。枠の表に開催県（host_by_year・issue #1819）はあるが、
                // 春の会場を開催県の決勝球場へ流すかは未決＝秋（Regional）だけが開催県の球場を使う。
                // 春季地区予選（issue #1819）も秋の地区予選と同じく県の決勝球場を使わない。
                TournamentKind.AutumnDistrict or TournamentKind.SpringRegional or TournamentKind.SpringDistrict
                    => RegionalStadiumTier.ForStadium(roundsRemaining, rng, prefectureId: null),
                _ => ForStadium(kind),
            };

        /// <summary>
        /// いま戦っている大会の球場（自校戦・試合前の画面・ホームの天気が同じ入口を通る）。地区大会だけ、その年の開催県と
        /// 決定戦の扱い（出場校決定戦は2校の一発勝負だが決勝ではない＝序盤の球場・issue #1860）を足す。
        /// </summary>
        public static Stadium? ForCurrentTournament(int? roundsRemaining, IRandomSource? rng, int? prefectureId)
        {
            var s = GameSession.Current;
            if (s.Kind != TournamentKind.Regional) return ForStadium(s.Kind, roundsRemaining, rng, prefectureId);
            var rounds = RegionalEntry.IsPlayoff(s.Kind, s.Field) ? null : roundsRemaining;
            return ForStadium(s.Kind, rounds, rng, prefectureId, RegionalHostPrefectureId(s.Year));
        }

        /// <summary>
        /// 練習試合の球場（issue #2933）。<see cref="GameSession.Kind"/> は大会を抜けても前の大会のまま残るので見ない。
        /// 大会外は序盤扱い＝市営級（設計書13 §1）。
        /// </summary>
        public static Stadium ForPractice(IRandomSource? rng)
            => RegionalStadiumTier.ForStadium(null, rng, prefectureId: null, summer: false);

        /// <summary>
        /// 自校の地区のその年の開催県の県ID（地区→開催県の唯一の引き口・issue #1860）。年は通し番号（YearIndex）で受け、
        /// 表（<c>host_by_year</c>）の西暦へ直して引く。地区の定義が無い・開催県が決まらないときは null。
        /// </summary>
        public static int? RegionalHostPrefectureId(int yearIndex)
        {
            var region = PrefectureNames.RegionOf(NationService.PrefectureId);
            var calendarYear = SeasonClock.SeasonBaseYear + (yearIndex - 1);
            return RegionalFormatProvider.ForRegion(region)?.HostPrefectureId(calendarYear);
        }

        /// <summary>
        /// 次戦の球場が屋内（ドーム）か（issue #1020）。屋内は天候・気温が効かない＝ホーム画面の天気欄を出さない。
        /// 屋内の会場は準決勝・決勝の球場（乱数を引かない）にしか無いので rng 無しで引いてよい（序盤の市営級は屋外）。
        /// </summary>
        public static bool IsIndoor(TournamentKind kind, int? roundsRemaining, int? prefectureId)
            => (kind == GameSession.Current.Kind
                ? ForCurrentTournament(roundsRemaining, rng: null, prefectureId)
                : ForStadium(kind, roundsRemaining, rng: null, prefectureId))?.Indoor == true;

        /// <summary>既定（球場割当が無い大会）。</summary>
        private static readonly FieldGeometry Default = new FieldGeometry();
    }
}
