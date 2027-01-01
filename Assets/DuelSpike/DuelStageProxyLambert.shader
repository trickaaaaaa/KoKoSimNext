// design-18 §4 ピクセル化ポストスパイク用のプロキシ陰影シェーダ。
// シーンのライト・RenderSettings に依存せず、プロパティの光方向だけで Lambert 陰影を付ける
// （スパイクの決定論とシーン非汚染のため）。本実装では URP Lit＋実ライトに置き換える。
//
// 領域塗り分け（design-18 §3.5 U2着衣メッシュ用・2026-07-28）:
// _UseRegions=1 のとき、UV1.x（DuelUniformMeshBuilder が載せた領域ID (id+0.5)/8）で
// _RegionColors[10]（SetColorArray でスクリプトから設定・Properties宣言不可）を引く。
// **刻み幅は /8 のまま**で、領域を足すときは 8番以降＝UV1.x が 1 を超える側へ伸ばす
// （割る数を変えると既に焼いた資産の領域IDが全部ずれる。issue #621）。
// 髪（領域9・issue #916）: 頭部の頂点は全部この領域で、UV1.y に髪の濃さ（0=肌〜1=髪）を持つ。
// 肌色（領域4）と髪色（領域9）を濃さで混ぜる＝生え際がぼける。領域IDは頭部で一定なので補間されない
// （領域IDを髪/肌で分けると、境界の頂点で UV1.x が補間されて別の領域の色の帯が出る）。
// _UseRegions=0（既定）は従来どおり _BaseColor 一色＝地形・小道具の既存呼び出しは無改修で動く。
// 1アクター1マテリアルを維持する（サブメッシュ分割にしない）＝DuelMotionCatalog.BakeRig の
// sharedMaterial（単数）前提を壊さない。
//
// 縦縞（§3.5.3・2026-07-29実装）: テクスチャに焼かず、地色領域（ユニ上・ズボン）の上へ手続き生成する。
//
// 刻み座標は **UV1.y に焼いたバインドポーズの左右座標**（ベイカが書く）。
// スキニング後の頂点位置（v.vertex.x）で刻んではいけない: スキンメッシュの頂点シェーダが受け取るのは
// 変形後の座標なので、縞が空間に固定されて「体が縞の中を通り抜ける」絵になる（2026-07-29 実害・監督指摘）。
// 静止座標で刻めば、腕を上げても体を捻っても縞は生地に付いたまま一緒に伸び縮みする＝実物の印刷と同じ。
//
// _StripeFreq は「刻み座標1単位あたりの縞の本数」＝呼び元がアクターのスケールを掛けて渡す
// （データ側は本/m で持つ。DuelStageRig.ApplyRegionColors 参照）。
//
// 背番号（design-18 §3.6）: 縦縞と同じ考え方で**生地の上に描く**。高校野球の背番号は、白い布の四角に黒の数字を、ユニフォームの上から
// 縫い付けたもの＝布・布の厚みの影・数字を重ねる。座標は TEXCOORD2（mesh.uv3）＝背中の面に沿って測った長さ（DuelBackUnwrap。
// xy=細身の体, zw=がっしりした体）。体の外に板を浮かべる旧方式（#434）は、ポーズで板が体に埋まって撤去された（#453）。
// 数字は小さく写る（1画素が1〜2cm）ので、1画素を16点に分けて面積で塗る。uv3 を持たないメッシュは _BackNumber を立てない。
Shader "KokoSim/DuelStageProxyLambert"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _LightDir ("Light Direction (world, toward surface)", Vector) = (-0.35, -0.85, -0.4, 0)
        _Ambient ("Ambient Floor", Range(0, 1)) = 0.45
        _UseRegions ("Use Region Colors (needs UV1 region ids)", Float) = 0
        _StripeOn ("Stripe On", Float) = 0
        _StripeColor ("Stripe Color", Color) = (0, 0, 0, 1)
        _StripeFreq ("Stripe Frequency (per object unit)", Float) = 0
        _StripeDuty ("Stripe Duty (line width ratio)", Range(0.02, 0.5)) = 0.2
        // 左右ミラー対応（issue #337）: 負スケール祖先の下では剛体メッシュ（帽子・靴・ソックス等の
        // ボーン直付け）の巻き順が裏返り、閉じたメッシュは全面裏向き＝完全不可視になる。
        // ミラー中のアクターだけ 0 (Off) にして両面描画へ切り替える（既定 2 = Back ＝従来どおり）
        _CullMode ("Cull Mode (2=Back, 0=Off)", Float) = 2
        // 頂点色の塗り分け（グラブ・ミットのポケット/縁）。1のとき、メッシュの頂点色 a を重みに
        // 頂点色 rgb（リニア値をそのまま持つ）で _BaseColor を置き換える。a=0 の頂点は従来色のまま
        _UseVertexColor ("Use Vertex Color (rgb=color, a=weight)", Float) = 0
        // 背番号（0＝無し）。数字の絵は 0〜99 を 10×10 に並べた輪郭までの距離をアルファに持つ（tools/duel-back-numbers.py）
        _BackNumber ("Back Number (0=none)", Float) = 0
        _BackDigits ("Back number atlas (signed distance, 10x10)", 2D) = "black" {}
        // 布: x=幅（＝数字の絵の1マスの一辺）, y=縦 [m], z=数字の絵の距離の幅（マスに対する割合）, w=メッシュ1単位のワールドの長さ
        _BackCloth ("Back cloth (width, height, distance range, unit)", Vector) = (0.24, 0.222, 0.1, 1)
        _BackBuild ("Back build (0=slim, 1=big)", Float) = 0
        // 左右反転した役者は1。立てないと左投手の背番号が鏡文字になる
        _Mirrored ("Mirrored (1=flip back number)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Pass
        {
            Cull [_CullMode]
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _BaseColor;
            float4 _LightDir;
            float _Ambient;
            float _UseRegions;
            float4 _RegionColors[10];
            float _StripeOn;
            fixed4 _StripeColor;
            float _StripeFreq;
            float _StripeDuty;
            float _UseVertexColor;
            float _BackNumber;
            sampler2D _BackDigits;
            float4 _BackCloth;
            float _BackBuild;
            float _Mirrored;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv1 : TEXCOORD1;   // 領域ID（mesh.uv2）。非溶接メッシュなので三角形内で定数
                float4 back : TEXCOORD2;  // 背番号の座標（mesh.uv3）＝背骨から右へ・布の上端から上へ測った長さ [m]
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float region : TEXCOORD1;
                float restX : TEXCOORD2;   // 縦縞の刻み座標（バインドポーズの左右座標。UV1.y に焼いてある）／髪の領域では髪の濃さ
                float3 back : TEXCOORD3;   // xy=布の座標（右・下が正）, z=カメラからの距離
                fixed4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.region = v.uv1.x;
                o.restX = v.uv1.y;
                float2 cloth = lerp(v.back.xy, v.back.zw, _BackBuild);
                o.back = float3(_Mirrored > 0.5 ? -cloth.x : cloth.x, -cloth.y, o.pos.w);
                o.color = v.color;
                return o;
            }

            // 周期1のパルス（[0,duty) が1）を、幅 w の箱フィルタで解析的に平均する。
            // 累積関数 F(x) = floor(x)*duty + min(frac(x), duty) の差分＝厳密な被覆率。
            // 閾値比較（phase < duty）だと1画素より細い線がサンプル位置次第で出たり消えたりして
            // **点線に割れる**（2026-07-29 実害）。w が周期を超えると duty（＝平均色）へ収束する
            float pulseCoverage(float x, float duty, float w)
            {
                float hw = max(w, 1e-6) * 0.5;
                float a = x - hw, b = x + hw;
                float Fb = floor(b) * duty + min(frac(b), duty);
                float Fa = floor(a) * duty + min(frac(a), duty);
                return saturate((Fb - Fa) / max(w, 1e-6));
            }

            // 布の四角の外までの距離 [m]（負＝内側）。角は 4mm の丸み
            float clothDistance(float2 p)
            {
                const float corner = 0.004;
                float2 d = abs(p - float2(0, _BackCloth.y * 0.5)) - _BackCloth.xy * 0.5 + corner;
                return length(max(d, 0)) + min(max(d.x, d.y), 0) - corner;
            }

            // 背番号を重ねた色。p=布の座標, px/py=1画素の広がり（どちらも [m]）
            float3 withBackNumber(float3 cloth, float2 p, float2 px, float2 py)
            {
                // 色はリニア値。布はユニフォームの地色の白より一段白い
                const float3 white = float3(0.985, 0.985, 0.975);
                const float3 ink = float3(0.008, 0.008, 0.010);
                float n = floor(_BackNumber + 0.5);
                float2 cell = float2(fmod(n, 10.0), floor(n / 10.0));
                float soft = max(max(length(px), length(py)) * 0.125, 1e-5);   // 点1つぶんの半分。点どうしの間を埋める
                float3 sum = 0;
                float bare = 0;
                for (int a = 0; a < 4; a++)
                    for (int b = 0; b < 4; b++)
                    {
                        float2 q = p + px * (a * 0.25 - 0.375) + py * (b * 0.25 - 0.375);
                        float edge = clothDistance(q);
                        float on = saturate(0.5 - edge / (2.0 * soft));
                        float2 uv = saturate(float2(q.x, q.y - _BackCloth.y * 0.5) / _BackCloth.x + 0.5);
                        float d = (tex2Dlod(_BackDigits, float4((cell.x + uv.x) * 0.1, 1.0 - (cell.y + uv.y) * 0.1, 0, 0)).a - 0.5)
                                  * _BackCloth.z * _BackCloth.x;
                        // 折り返して縫った縁は、布が重なる分だけわずかに沈む
                        float hem = 1.0 - 0.16 * saturate((edge + 0.007) / 0.002);
                        sum += on * lerp(white * hem, ink, saturate(0.5 + d / (2.0 * soft)));
                        // 布の厚みの影。光は上から来るので、布の下と脇に落ちる
                        float shade = 0.42 * saturate(1.0 - clothDistance(q - float2(0, 0.004)) / 0.011);
                        bare += (1.0 - on) * (1.0 - shade);
                    }
                return (sum + cloth * bare) / 16.0;
            }

            // vface: 裏面なら false。ミラー中（Cull Off）は裏返った巻き順の面が表に出るので、
            // 法線も反転して陰影を正しい側から取る（反転しないと裏向き法線で常に暗く沈む）
            fixed4 frag(v2f i, bool vface : SV_IsFrontFace) : SV_Target
            {
                if (!vface) i.normal = -i.normal;
                float3 baseCol = _BaseColor.rgb;
                // 1画素の広がりは分岐の外で取る（分岐の中では、隣の画素の値が決まらない）。縞のために割った細い三角形では
                // 広がりが跳ねて数字の脇に点が出るので、距離から決まる1画素の大きさの6倍で止める
                float2 px = ddx(i.back.xy), py = ddy(i.back.xy);
                float most = 6.0 * i.back.z * 2.0 / (abs(unity_CameraProjection._m11) * _ScreenParams.y * max(_BackCloth.w, 1e-4));
                px *= min(1.0, most / max(length(px), 1e-7));
                py *= min(1.0, most / max(length(py), 1e-7));
                if (_UseRegions > 0.5)
                {
                    int region = (int)(i.region * 8.0);
                    baseCol = _RegionColors[region].rgb;
                    if (region == 9)
                        baseCol = lerp(_RegionColors[4].rgb, baseCol, saturate(i.restX));
                    // 縞が乗るのは地色の領域だけ（0=ユニ上 / 1=ズボン）。アンダー・ソックス・帽子・肌は無地。
                    // 実物のストライプもユニフォーム本体にしか入らない
                    if (_StripeOn > 0.5 && region <= 1)
                    {
                        float x = i.restX * _StripeFreq;
                        float cov = pulseCoverage(x, _StripeDuty, fwidth(x));
                        baseCol = lerp(baseCol, _StripeColor.rgb, cov);
                    }
                    // 背番号は上衣（領域0）の背中。縞の上に縫い付けるので、縞を隠す
                    if (_BackNumber > 0.5 && region == 0
                        && abs(i.back.x) < _BackCloth.x * 0.5 + 0.05 && i.back.y > -0.05 && i.back.y < _BackCloth.y + 0.05)
                        baseCol = withBackNumber(baseCol, i.back.xy, px, py);
                }
                if (_UseVertexColor > 0.5)
                    baseCol = lerp(baseCol, i.color.rgb, i.color.a);
                float l = saturate(dot(normalize(i.normal), -normalize(_LightDir.xyz)));
                float shade = _Ambient + (1.0 - _Ambient) * l;
                return fixed4(baseCol * shade, 1.0);
            }
            ENDCG
        }
    }
}
