using System.Security.Cryptography;
using System.Text;

namespace KokoSim.Balance;

/// <summary>
/// 測定結果の記録（--cache・--resume）が今の条件で使えるかを決める指紋（issue #3092）。
/// 係数ファイルの中身・engine／Balance／Config のビルドが変われば別の指紋になる＝式を直した後に古い測定を出さない。
/// </summary>
public static class RunFingerprint
{
    /// <summary>engine・Balance・Config（YAML→係数の写し。中身だけの変更では Balance が再コンパイルされない・#2996）のビルド識別子。</summary>
    public static string Modules() => string.Join('|',
        typeof(KokoSim.Engine.Core.Xoshiro256Random).Assembly.ManifestModule.ModuleVersionId,
        typeof(RunFingerprint).Assembly.ManifestModule.ModuleVersionId,
        typeof(KokoSim.Config.CoefficientsLoader).Assembly.ManifestModule.ModuleVersionId);

    /// <summary>係数ファイルの中身（無ければ C#既定＝"-"）とビルドから作る短い指紋。</summary>
    public static string Of(string? coefficientsPath)
    {
        var content = coefficientsPath is null ? "-" : File.ReadAllText(coefficientsPath);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content + "\n" + Modules())))[..16];
    }
}
