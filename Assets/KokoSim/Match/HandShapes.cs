// 指の形の出典: Handcraft (https://github.com/kevintngo/handcraft) Copyright (c) 2026 Kevin Ngo, MIT License
// ライセンス全文は Assets/Resources/Licenses/MIT-handcraft.txt（ゲーム内のクレジットにも出す）
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 手の形の表。各指3節の向き（指先の向き・人差し指側・握る側）で、順は親指〜小指（5本×3節＝15行）。
    /// 向きは**手のひらから見た成分**なので、体格・左右・鏡映に依らない（適用は <c>DuelStageRig.HbHand</c>）。
    /// </summary>
    internal static class HandShapes
    {
        /// <summary>バットを握る。</summary>
        internal static readonly Vector3[] Grip = { new(0.563f, 0.058f, 0.825f), new(0.806f, -0.194f, 0.559f), new(0.890f, -0.443f, 0.106f), new(0.880f, -0.031f, 0.475f), new(-0.141f, -0.070f, 0.988f), new(-0.785f, -0.046f, 0.618f), new(0.791f, -0.093f, 0.605f), new(-0.341f, -0.037f, 0.939f), new(-0.912f, 0.037f, 0.410f), new(0.847f, -0.157f, 0.508f), new(-0.177f, -0.009f, 0.984f), new(-0.818f, 0.111f, 0.565f), new(0.950f, -0.288f, 0.123f), new(0.363f, -0.151f, 0.919f), new(-0.405f, 0.078f, 0.911f) };
        /// <summary>開く（バットを離す）。</summary>
        internal static readonly Vector3[] Open = { new(0.315f, 0.388f, 0.866f), new(0.395f, 0.063f, 0.916f), new(0.426f, -0.180f, 0.887f), new(0.982f, 0.024f, 0.186f), new(0.796f, -0.009f, 0.606f), new(0.596f, -0.029f, 0.803f), new(0.958f, -0.084f, 0.276f), new(0.672f, -0.092f, 0.735f), new(0.378f, -0.083f, 0.922f), new(0.943f, -0.183f, 0.280f), new(0.589f, -0.144f, 0.795f), new(0.213f, -0.085f, 0.973f), new(0.947f, -0.311f, 0.084f), new(0.760f, -0.276f, 0.589f), new(0.451f, -0.190f, 0.872f) };
        /// <summary>つまむ（帽子のつば）。</summary>
        internal static readonly Vector3[] Pinch = { new(0.688f, 0.225f, 0.690f), new(0.850f, -0.075f, 0.522f), new(0.889f, -0.254f, 0.382f), new(0.993f, 0.027f, 0.112f), new(0.585f, -0.029f, 0.810f), new(0.277f, -0.049f, 0.960f), new(0.977f, -0.081f, 0.196f), new(0.567f, -0.089f, 0.819f), new(0.214f, -0.074f, 0.974f), new(0.909f, -0.178f, 0.377f), new(0.596f, -0.140f, 0.791f), new(0.390f, -0.109f, 0.914f), new(0.811f, -0.253f, 0.527f), new(0.322f, -0.107f, 0.941f), new(0.005f, -0.011f, 1.000f) };
        /// <summary>止まれ（球審のタイム）。</summary>
        internal static readonly Vector3[] Halt = { new(0.737f, 0.650f, 0.186f), new(0.787f, 0.541f, 0.296f), new(0.804f, 0.485f, 0.344f), new(0.994f, -0.001f, -0.109f), new(0.990f, 0.001f, -0.143f), new(0.985f, 0.003f, -0.174f), new(0.995f, -0.067f, -0.079f), new(0.993f, -0.066f, -0.096f), new(0.992f, -0.065f, -0.110f), new(0.990f, -0.134f, -0.050f), new(0.990f, -0.134f, -0.050f), new(0.989f, -0.132f, -0.073f), new(0.976f, -0.218f, -0.005f), new(0.974f, -0.221f, 0.047f), new(0.973f, -0.222f, 0.069f) };
        /// <summary>驚いて指が反る。</summary>
        internal static readonly Vector3[] Startle = { new(0.580f, 0.805f, 0.126f), new(0.616f, 0.765f, 0.189f), new(0.649f, 0.717f, 0.254f), new(0.946f, 0.273f, -0.177f), new(0.956f, 0.272f, -0.115f), new(0.960f, 0.271f, -0.075f), new(0.987f, 0.006f, -0.158f), new(0.993f, 0.003f, -0.114f), new(0.997f, 0.001f, -0.075f), new(0.963f, -0.243f, -0.114f), new(0.968f, -0.248f, -0.038f), new(0.968f, -0.250f, -0.009f), new(0.874f, -0.483f, -0.055f), new(0.869f, -0.489f, 0.083f), new(0.861f, -0.488f, 0.143f) };
        internal static readonly Vector3[] Recoil = { new(0.714f, 0.599f, 0.362f), new(0.811f, 0.290f, 0.508f), new(0.815f, 0.015f, 0.579f), new(0.952f, 0.011f, 0.307f), new(0.681f, -0.026f, 0.732f), new(0.473f, -0.043f, 0.880f), new(0.728f, -0.093f, 0.679f), new(-0.228f, -0.048f, 0.972f), new(-0.721f, 0.004f, 0.693f), new(0.563f, -0.112f, 0.819f), new(-0.608f, 0.082f, 0.790f), new(-0.973f, 0.156f, 0.172f), new(0.486f, -0.119f, 0.866f), new(-0.644f, 0.222f, 0.732f), new(-0.951f, 0.294f, 0.093f) };
        /// <summary>痛いところをかばって縮こまる。</summary>
        internal static readonly Vector3[] Protect = { new(0.611f, 0.475f, 0.634f), new(0.800f, -0.101f, 0.591f), new(0.738f, -0.547f, 0.395f), new(0.547f, -0.070f, 0.834f), new(-0.691f, -0.060f, 0.720f), new(-0.993f, -0.009f, 0.121f), new(0.484f, -0.093f, 0.870f), new(-0.804f, 0.017f, 0.594f), new(-0.984f, 0.081f, -0.161f), new(0.453f, -0.088f, 0.887f), new(-0.806f, 0.118f, 0.580f), new(-0.964f, 0.157f, -0.216f), new(0.384f, -0.076f, 0.920f), new(-0.804f, 0.269f, 0.530f), new(-0.927f, 0.271f, -0.257f) };
        /// <summary>力を抜いた手。</summary>
        internal static readonly Vector3[] Rest = { new(0.763f, 0.560f, 0.321f), new(0.808f, 0.323f, 0.492f), new(0.800f, 0.153f, 0.580f), new(0.987f, -0.011f, 0.161f), new(0.904f, -0.027f, 0.427f), new(0.843f, -0.034f, 0.537f), new(0.963f, -0.094f, 0.254f), new(0.798f, -0.101f, 0.594f), new(0.673f, -0.099f, 0.733f), new(0.936f, -0.164f, 0.312f), new(0.709f, -0.145f, 0.690f), new(0.557f, -0.127f, 0.821f), new(0.885f, -0.247f, 0.394f), new(0.576f, -0.173f, 0.799f), new(0.382f, -0.123f, 0.916f) };
        internal static readonly Vector3[] Cup = { new(0.744f, 0.287f, 0.603f), new(0.933f, 0.017f, 0.360f), new(0.962f, -0.269f, 0.042f), new(0.870f, 0.072f, 0.487f), new(-0.027f, -0.074f, 0.997f), new(-0.719f, -0.136f, 0.682f), new(0.960f, -0.067f, 0.274f), new(0.175f, -0.069f, 0.982f), new(-0.641f, -0.013f, 0.768f), new(0.925f, -0.210f, 0.317f), new(0.290f, -0.105f, 0.951f), new(-0.405f, 0.043f, 0.913f), new(0.853f, -0.370f, 0.367f), new(0.164f, -0.092f, 0.982f), new(-0.571f, 0.224f, 0.790f) };
    }
}
