// 観客の板ポリ（issue #1978・案E）。1人＝四角1枚（三角形2つ）を、人型の型抜きテクスチャで描く。
// テクスチャ（DuelCrowdBillboardTexture）: A=人型の輪郭（アルファテスト）・R=頭の肌・G=髪／帽子。
// 色は頂点が持つ: 頂点カラー rgb=服の色、UV1(xyz)=髪／帽子の色（どちらもリニア値）。肌は _Skin。
// 陰影は DuelStageProxyLambert と同じ平面ランバート（_LightDir/_Ambient を DuelStageRig が全マテリアルへ入れる）。
// 法線は頂点で持つ＝板の左右の端を外へ傾ければ円筒のように丸く陰影が付く（案Aと同じ）。
Shader "KokoSim/DuelCrowdBillboard"
{
    Properties
    {
        _MainTex ("Mask (A=silhouette, R=skin, G=hair)", 2D) = "white" {}
        _Skin ("Skin", Color) = (0.79, 0.58, 0.43, 1)
        _LightDir ("Light Direction (world, toward surface)", Vector) = (-0.35, -0.85, -0.4, 0)
        _Ambient ("Ambient Floor", Range(0, 1)) = 0.45
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
    }
    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Pass
        {
            Cull Back
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            fixed4 _Skin;
            float4 _LightDir;
            float _Ambient;
            float _Cutoff;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float4 top : TEXCOORD1;   // xyz=髪／帽子の色
                fixed4 color : COLOR;     // rgb=服の色
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float3 top : TEXCOORD2;
                fixed3 shirt : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                o.top = v.top.xyz;
                o.shirt = v.color.rgb;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 m = tex2D(_MainTex, i.uv);
                clip(m.a - _Cutoff);
                float3 col = lerp(i.shirt, _Skin.rgb, m.r);
                col = lerp(col, i.top, m.g);
                float l = saturate(dot(normalize(i.normal), -normalize(_LightDir.xyz)));
                float shade = _Ambient + (1.0 - _Ambient) * l;
                return fixed4(col * shade, 1.0);
            }
            ENDCG
        }
    }
}
