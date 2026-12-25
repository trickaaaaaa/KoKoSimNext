// 本塁まわりの地面の絵（試作）。3Dの地面のすぐ上に貼る。光を当てずに絵をそのまま出す
// （絵は対決ビューの表示色で描いてある）。縁はアルファで3Dの単色の地面へつなぐ。
Shader "KokoSim/DuelGroundDecal"
{
    Properties
    {
        _MainTex ("Ground (straight alpha)", 2D) = "black" {}
        _Tint ("Tint (linear, 土の色の比)", Vector) = (1, 1, 1, 1)
    }
    SubShader
    {
        // 不透明な物（選手）の後に描く（白線・本塁・塁は絵の後に描く＝DrawMarkingsAfterGroundDecal）。深度は書かない＝選手の手前には出ない
        Tags { "RenderType" = "Transparent" "Queue" = "Geometry+10" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Blend SrcAlpha OneMinusSrcAlpha
            // 描画先のアルファには書かない。書くと縁の半透明の帯でアルファが a²+(1−a) に下がり、
            // 画面を重ねるときに後ろの暗い背景が透けて、絵の縁が暗い四角い枠に見えた（2026-12-09 オーナー指摘）
            ColorMask RGB
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _Tint;

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv);
                c.rgb *= _Tint.rgb;
                return c;
            }
            ENDCG
        }
    }
}
