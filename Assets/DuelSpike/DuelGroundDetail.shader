// 【試作】地面（土・芝）の質感つきの陰影。光は DuelStageProxyLambert と同じ式（_LightDir・_Ambient）で、
// その色へ「細かい質感（敷き詰め・2通りの大きさ）」と「球場全体のむら」を掛ける。
// 絵はどれも 0.5＝変化なしの係数（sRGB オフで取り込む）。座標は球場の座標（本塁=原点・m）＝メッシュの頂点位置。
Shader "KokoSim/DuelGroundDetail"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _LightDir ("Light Direction (world, toward surface)", Vector) = (-0.35, -0.85, -0.4, 0)
        _Ambient ("Ambient Floor", Range(0, 1)) = 0.45
        _DetailTex ("Detail (tile, 0.5 = neutral)", 2D) = "gray" {}
        _DetailTileM ("Detail tile size [m]", Float) = 4
        _DetailStrength ("Detail strength", Range(0, 2)) = 1
        _CoarseStrength ("Coarse (same tex, bigger) strength", Range(0, 2)) = 0.6
        _MacroTex ("Macro (whole field, 0.5 = neutral)", 2D) = "gray" {}
        _MacroRect ("Macro rect (x0, z0, 1/w, 1/h)", Vector) = (-130, -40, 0.0038461, 0.0038461)
        _MacroStrength ("Macro strength", Range(0, 2)) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _BaseColor;
            float4 _LightDir;
            float _Ambient;
            sampler2D _DetailTex;
            float _DetailTileM;
            float _DetailStrength;
            float _CoarseStrength;
            sampler2D _MacroTex;
            float4 _MacroRect;
            float _MacroStrength;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float2 xz : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.xz = v.vertex.xz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float l = saturate(dot(normalize(i.normal), -normalize(_LightDir.xyz)));
                float shade = _Ambient + (1.0 - _Ambient) * l;

                float2 uv = i.xz / _DetailTileM;
                // 同じ絵を回して大きく敷いたものを重ねる＝敷き詰めの繰り返しを崩す
                float2 r = float2(i.xz.x * 0.799 - i.xz.y * 0.602, i.xz.x * 0.602 + i.xz.y * 0.799);
                float2 uv2 = r / (_DetailTileM * 5.3) + 0.37;
                float3 d = (tex2D(_DetailTex, uv).rgb - 0.5) * 2.0 * _DetailStrength
                         + (tex2D(_DetailTex, uv2).rgb - 0.5) * 2.0 * _CoarseStrength;
                float2 muv = (i.xz - _MacroRect.xy) * _MacroRect.zw;
                float3 m = (tex2D(_MacroTex, muv).rgb - 0.5) * 2.0 * _MacroStrength;
                float3 f = max(0.0, 1.0 + d + m);
                return fixed4(_BaseColor.rgb * shade * f, 1.0);
            }
            ENDCG
        }
    }
}
