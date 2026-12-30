using KokoSim.Engine.Core;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Tactics;

/// <summary>
/// 監督采配の入口（設計書09）。プレイヤーの手動采配・委任・敵AI（設計書11）の全てがこの1つの
/// インターフェースを実装する＝AI専用の裏ロジックを作らない（不変条件）。
/// 試合エンジンは打席ごとに呼び、null（無指示）なら従来どおりの挙動＝統計帯を変えない。
/// </summary>
public interface ITacticsBrain
{
    /// <summary>
    /// 攻撃サイン（自軍攻撃時、打席開始前に1回）。盗塁（<see cref="OffensiveSign.Steal"/>）は
    /// 設計書15 Phase D-2d で <see cref="IPitchTacticsBrain.CallPitchAction"/> の毎球判断へ移した
    /// ためここでは返さない（試みるか＋始動種別は毎球独立に判定する）。
    /// </summary>
    OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng);

    /// <summary>
    /// ゴロゴーを出すか（自軍攻撃時、サインの直後に1回・issue #3521）。三塁に走者がいて1アウト以下のときだけ問い合わせる。
    /// スクイズ・バントのサインを出した打席では問い合わせない。乱数は専用の枝から引く＝ほかの判断はずれない。
    /// </summary>
    bool CallContactPlay(in TacticsSituation s, IRandomSource rng) => false;

    /// <summary>守備指示（自軍守備時、打席開始前に1回。方針＝常時設定の反映）。</summary>
    DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng);

    /// <summary>攻撃伝令を使うか（残回数がある時のみ問い合わせ, 設計書09 §3）。</summary>
    bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng);

    /// <summary>守備伝令（マウンドへ）を使うか。</summary>
    bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng);

    /// <summary>
    /// 次打者への代打（設計書09 §6, 攻撃側）。起用する控えを返す。null=代打しない。
    /// 試合エンジンは控えが非空のときだけ問い合わせる（既定＝控え空で従来と完全一致）。
    /// </summary>
    Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng);

    /// <summary>塁上走者への代走（攻撃側）。差し替える (走者, 控え) を返す。null=代走しない。</summary>
    (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng);

    /// <summary>守備固め（守備側, イニング頭）。差し替える (退場, 控え) を返す。null=交代しない。</summary>
    (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng);

    /// <summary>
    /// 守備位置の入替＝コンバート（守備側, イニング頭。設計書09 §2.3, issue #255）。入れ替える打順スロット対を返す。
    /// null=動かさない。選手の出入りが無いので<b>交代回数を消費しない</b>（＝控えが居なくても打てる手）。
    /// 既定実装は常に null＝この入口を知らない実装（テスト用の簡易Brain等）も従来どおり動く＝恒等。
    /// </summary>
    (int SlotA, int SlotB)? CallDefenseSwap(in DefenseSwapSituation s, IRandomSource rng) => null;

    /// <summary>
    /// DH解除（守備側, イニング頭。設計書09 §6, issue #1492）。DHの選手を就かせる守備位置を返す＝その位置の野手が退場し、
    /// 投手が退いた野手の打順スロットで打席に立つ（以降DH消滅）。null=解除しない。
    /// 既定実装は常に null＝この入口を知らない実装（テスト用の簡易Brain等）も従来どおり動く＝恒等。
    /// </summary>
    Match.Field.FieldPosition? CallReleaseDh(in DhReleaseSituation s, IRandomSource rng) => null;

    /// <summary>
    /// 継投判断（守備側, 打席境界ごと。設計書11 §4, issue #209）。替えるなら理由付きで返す。null=続投。
    /// 試合エンジンは疲労・球数上限を事前計算して <see cref="PitchingChangeSituation"/> に載せて渡し、
    /// <see cref="StandardTacticsBrain"/> はそれをそのまま尊重＝従来挙動と完全一致（恒等）。高度な継投
    /// トリガー（崩れ・僅差終盤・動揺）と三層は <see cref="AiTacticsBrain"/> が被せる（相手校では既定で有効・issue #1046）。
    /// 人選は AiTacticsBrain が控え全員を横断ランキングで選ぶ（PickReliever）。
    /// </summary>
    PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng);

    /// <summary>
    /// 強制交代（設計書09 §6・issue #3305）: 怪我・足つりで続けられない選手の代わりを1人選ぶ。候補から必ず1人返すのが約束。
    /// null・候補にいない選手を返したら、エンジンが <see cref="ForcedSubPicker"/> で選ぶ（＝既定の実装）。
    /// 判断RNGは専用の Fork ストリーム（試合の乱数を進めない）。
    /// </summary>
    Player? CallForcedSub(in ForcedSubSituation s, IRandomSource rng) => null;
}
