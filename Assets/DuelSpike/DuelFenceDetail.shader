// 【試作】外野フェンスの面（緑のラバー）に質感を乗せる。光は DuelStageProxyLambert と同じ式（_LightDir・_Ambient）。
// 座標は球場の座標（本塁=原点・m）＝メッシュの頂点位置。横はフェンスに沿った長さ（方位角×本塁からの距離）、縦は高さ。
//   ・ラバーの板の継ぎ目（_PanelM ごとの細い暗い線）と、板の中ほどがわずかに膨らんだ陰影
//   ・足元の汚れ（土の色へ寄せる・上へ薄れる）と、全体のむら（DuelGroundTex_macro を借りる）
//   ・距離の数字（_Marks の方位に、_Digits の絵の数字を白で描く）
Shader "KokoSim/DuelFenceDetail"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _LightDir ("Light Direction (world, toward surface)", Vector) = (-0.35, -0.85, -0.4, 0)
        _Ambient ("Ambient Floor", Range(0, 1)) = 0.45
        _PanelM ("Panel width [m]", Float) = 1.8
        _SeamM ("Seam width [m]", Float) = 0.035
        _SeamDark ("Seam darkness", Range(0, 1)) = 0.45
        _Bulge ("Panel bulge shading", Range(0, 1)) = 0.10
        _DirtColor ("Dirt color", Color) = (0.55, 0.42, 0.30, 1)
        _DirtH ("Dirt height [m]", Float) = 0.6
        _DirtStrength ("Dirt strength", Range(0, 1)) = 0.35
        _MacroTex ("Macro (0.5 = neutral)", 2D) = "gray" {}
        _MacroStrength ("Macro strength", Range(0, 2)) = 0.5
        _Digits ("Digits atlas (0-9 left to right)", 2D) = "black" {}
        _DigitColor ("Digit color", Color) = (0.96, 0.96, 0.92, 1)
        _DigitH ("Digit height [m]", Float) = 1.1
        _DigitY ("Digit bottom [m]", Float) = 1.1
        _DigitAspect ("Digit width / height", Float) = 0.5
        _MarkCount ("Marker count", Float) = 0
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
            float _PanelM, _SeamM, _SeamDark, _Bulge;
            fixed4 _DirtColor;
            float _DirtH, _DirtStrength;
            sampler2D _MacroTex;
            float _MacroStrength;
            sampler2D _Digits;
            fixed4 _DigitColor;
            float _DigitH, _DigitY, _DigitAspect;
            float _MarkCount;
            // 方位角[rad]・数字（整数）・桁数・未使用。最大8つ（スクリプトから SetVectorArray）
            float4 _Marks[8];

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; };
            struct v2f { float4 pos : SV_POSITION; float3 normal : TEXCOORD0; float3 p : TEXCOORD1; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.p = v.vertex.xyz;
                return o;
            }

            // 数字の絵から1桁ぶん（d=0..9）。q は桁の枠の中の 0..1。
            // 縮小段（ミップ）は桁をまたいで連続な座標の微分で選ぶ（tex2D のままだと桁の境目で微分が飛び、枠線が出る）
            float digitMask(float d, float2 q, float2 gx, float2 gy)
            {
                if (q.x < 0 || q.x > 1 || q.y < 0 || q.y > 1) return 0;
                return tex2Dgrad(_Digits, float2((d + q.x) / 10.0, q.y), gx, gy).a;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float l = saturate(dot(normalize(i.normal), -normalize(_LightDir.xyz)));
                float shade = _Ambient + (1.0 - _Ambient) * l;

                float th = atan2(i.p.x, i.p.z);
                float r = length(i.p.xz);
                float s = th * r;          // フェンスに沿った長さ[m]
                float y = i.p.y;

                // 板の継ぎ目と膨らみ
                float ps = s / _PanelM;
                float f = frac(ps);
                float dEdge = min(f, 1.0 - f) * _PanelM;              // 継ぎ目までの距離[m]
                float aa = max(fwidth(s), 1e-4);
                float seam = 1.0 - smoothstep(_SeamM * 0.5 - aa, _SeamM * 0.5 + aa, dEdge);
                float bulge = 1.0 + _Bulge * (sin(f * 3.14159) - 0.64);
                float3 col = _BaseColor.rgb * bulge * (1.0 - _SeamDark * seam);

                // 全体のむら（球場の絵を、フェンスに沿った長さと高さで引く）
                float3 m = (tex2D(_MacroTex, float2(s / 60.0, y / 6.0 + 0.3)).rgb - 0.5) * 2.0 * _MacroStrength;
                col *= max(0.0, 1.0 + m);

                // 足元の汚れ（上へ薄れる・むらで縁を崩す）
                float dirt = saturate(1.0 - y / _DirtH);
                dirt = dirt * dirt * _DirtStrength * saturate(0.7 + m.r * 2.0);
                col = lerp(col, _DirtColor.rgb, dirt);

                // 距離の数字
                float aDigit = 0;
                float wd = _DigitH * _DigitAspect;
                float2 cuv = float2(s / (wd * 10.0), y / _DigitH);   // 絵の座標と同じ縮尺の連続な座標
                float2 gx = ddx(cuv), gy = ddy(cuv);
                for (int k = 0; k < 8; k++)
                {
                    if (k >= (int)_MarkCount) break;
                    float4 mk = _Marks[k];
                    float n = mk.z;
                    float w = _DigitH * _DigitAspect;
                    float x0 = mk.x * r - n * w * 0.5;   // 中央揃え
                    float2 q = float2((s - x0) / w, (y - _DigitY) / _DigitH);
                    if (q.x < 0 || q.x >= n || q.y < 0 || q.y > 1) continue;
                    float idx = floor(q.x);
                    // 左から idx 桁目の数字
                    // 小数の丸め誤差（122*0.1=12.1999998 等）で1小さくならないよう、整数にしてから一の位を取る（#2921）。
                    // 同じ式を DuelFenceDigitsTests が float で回して固定している
                    float t = floor(mk.y / pow(10.0, n - 1.0 - idx) + 0.001);
                    float d = t - 10.0 * floor(t / 10.0 + 0.001);
                    // 本塁側から見ると s は右（一塁側）へ増える＝左から順に並べればそのまま読める
                    aDigit = max(aDigit, digitMask(d, float2(q.x - idx, q.y), gx, gy));
                }
                col = lerp(col, _DigitColor.rgb, aDigit);

                return fixed4(col * shade, 1.0);
            }
            ENDCG
        }
    }
}
