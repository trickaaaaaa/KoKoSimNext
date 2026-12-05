// 【試作】観客の板人形。人形の絵（Resources/DuelCrowdAtlas・tools/duel-crowd-atlas-render.py）を板に貼り、
// 透明な所は捨てる（アルファテスト）。光は DuelStageProxyLambert と同じ式（_LightDir・_Ambient）を板の法線で掛ける
// ＝箱の観客・スタンドと同じ明るさの段に乗る。絵にも柔らかい陰影が付いているので、光は弱めに混ぜる（_LightMix）。
Shader "KokoSim/DuelCrowdSprite"
{
    Properties
    {
        _MainTex ("Atlas", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.5
        _LightDir ("Light Direction (world, toward surface)", Vector) = (-0.35, -0.85, -0.4, 0)
        _Ambient ("Ambient Floor", Range(0, 1)) = 0.45
        _LightMix ("How much of the scene light to apply", Range(0, 1)) = 0.5
        _Gain ("Brightness gain", Float) = 1.0
    }
    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _Cutoff;
            float4 _LightDir;
            float _Ambient;
            float _LightMix;
            float _Gain;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float3 normal : TEXCOORD0; float2 uv : TEXCOORD1; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv);
                clip(c.a - _Cutoff);
                float l = saturate(dot(normalize(i.normal), -normalize(_LightDir.xyz)));
                float shade = _Ambient + (1.0 - _Ambient) * l;
                return fixed4(c.rgb * lerp(1.0, shade, _LightMix) * _Gain, 1.0);
            }
            ENDCG
        }
    }
}
