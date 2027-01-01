using System;

namespace KokoSim.Engine.Nation;

/// <summary>
/// グラブ・ミットの革の色（表示専用・オーナー決定 2027-01-01・issue #3622）。
/// 高校野球の用具の規定（日本高野連 2026年度「高校野球用具の使用制限」10）で本体に使えるのは、ブラウン系・オレンジ系・ブラックだけ。
/// クリーム（「ブロンド」の名で売られている色）はブラウン系に含まれ、投手も使える。
/// </summary>
public enum GloveLeather { Cream, Tan, Brown, DarkBrown, Orange, DeepOrange, Black }

/// <summary>規定で使える3系統。</summary>
public enum GloveColorFamily { Brown, Orange, Black }

/// <summary>
/// 選手からグラブの色を決める純関数（乱数不使用・<see cref="BatFinishes"/> と同じ作法）。試合をまたいでも同じ選手は同じ色になる。
/// </summary>
public static class GloveLeathers
{
    /// <summary>色ごとの割合[%]（合計100・<see cref="GloveLeather"/> の順）。</summary>
    private static readonly int[] Percent = { 15, 20, 15, 10, 12, 8, 20 };

    public static int PercentOf(GloveLeather leather) => Percent[(int)leather];

    /// <summary>規定のどの系統か。色を足すときは、必ずここに系統を書く（書けない色は使えない）。</summary>
    public static GloveColorFamily FamilyOf(GloveLeather leather) => leather switch
    {
        GloveLeather.Cream or GloveLeather.Tan or GloveLeather.Brown or GloveLeather.DarkBrown => GloveColorFamily.Brown,
        GloveLeather.Orange or GloveLeather.DeepOrange => GloveColorFamily.Orange,
        GloveLeather.Black => GloveColorFamily.Black,
        _ => throw new ArgumentOutOfRangeException(nameof(leather), leather, "高校野球の規定のどの系統か決まっていない色"),
    };

    /// <summary>
    /// 選手IDがあればIDで、無ければ名前で決める。バットの色（<see cref="BatFinishes"/>）とは混ぜ方を変える
    /// ＝「黒いバットの選手はみな黒いグラブ」のようにそろわない。
    /// </summary>
    public static GloveLeather For(int? playerId, string? name)
    {
        unchecked
        {
            uint key;
            if (playerId is { } id) key = (uint)id;
            else
            {
                key = 2166136261u;
                if (name != null)
                    foreach (var ch in name) key = (key ^ ch) * 16777619u;
                key ^= 0x5A5A_0000u;
            }
            uint x = key * 0x9E3779B1u + 0x7F4A7C15u;
            x = (x ^ (x >> 15)) * 0x2C1B3C6Du;
            x = (x ^ (x >> 12)) * 0x297A2D39u;
            x ^= x >> 15;
            var roll = (int)(x % 100);
            for (var i = 0; i < Percent.Length; i++)
            {
                if (roll < Percent[i]) return (GloveLeather)i;
                roll -= Percent[i];
            }
            return GloveLeather.Tan;
        }
    }
}
