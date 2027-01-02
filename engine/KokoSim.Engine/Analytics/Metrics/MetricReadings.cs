using System;
using System.Collections.Generic;

namespace KokoSim.Engine.Analytics.Metrics;

/// <summary>
/// 指標の「読み方」（設計書24 §14・issue #3671）: 高い・低いと何が起きるかと、監督が打てる手。カーソルを合わせたときだけ、説明の下に出す。
/// <para>
/// 載せるのは、練習メニュー・試合の指示・起用で動かせる指標だけ（2027-01-02 オーナー「どうしようもないことを言われても困る」）。
/// 書いた手で本当に動くことを測ってから載せる（結果の表は設計書24 §14.2）。見えない能力の名前と値は書かない（§13）。
/// 練習と指示の名前は、画面に出ている名前のまま書く。
/// 吹き出しは1文ごとに改行するので、1文は24字まで（それより長いと、言葉の途中や「。」だけで折り返す）。
/// </para>
/// </summary>
public static class MetricReadings
{
    private static readonly Dictionary<string, string> ById = new(StringComparer.Ordinal)
    {
        // 打者
        ["B15"] = "低いとゴロやライナーが多い。打球が速い選手なら、フライ打撃の練習が合う。",
        ["B4"] = "低いと長打が出にくい。長打か筋力の練習で上がる。",
        ["C3"] = "高いほどボール球に手を出している。選球の練習で下がる。",
        ["C4"] = "低いほど空振りが多い。打撃の練習で上がる。",
        ["A25"] = "低いなら、走らせるのを控える。走塁の練習で上がる。",
        // 投手
        ["PC7"] = "高いほど空振りを取れ、三振がほしい場面で頼れる。球速か変化球の練習で上がる。",
        ["PC9"] = "低いほどストライクが入っていない。投込の練習か、コントロール重視の指示で上がる。",
        ["D15"] = "高いと、打たれなくても走者がたまり失点する。投込の練習か、コントロール重視の指示で減る。",
        ["D16"] = "変化球中心の指示か、球速の練習で減らせる。",
        ["PB6"] = "高い投手の日は、内野の守りの差が失点に出やすい。守れる選手を内野に置く。",
        ["E2"] = "高いほど、ストレートをとらえられにくい。球速の練習で上がる。",
    };

    /// <summary>読み方のある指標の番号。</summary>
    public static IReadOnlyCollection<string> Ids => ById.Keys;

    /// <summary>指標 <paramref name="id"/> の読み方。無い指標は null。</summary>
    public static string? For(string id) => ById.TryGetValue(id, out var text) ? text : null;
}
