// ガスの炎の「円すいの膜」（2026-12-07）。
// 本物のガスの炎は、燃えている所がうすい円すい形の膜になっていて、横から見て膜が重なるふちほど明るく、真ん中は透けて見える。
// それを、立体の円すい（GasBurnerView が作る）に、ふちほど明るい（フレネル）足し算の色で描いて出す。
//   - 内炎：小さくくっきりした、明るい青（_EdgePower を小さく、_Fill を大きく）
//   - 外炎：大きく、ほとんど透明な、うすい青紫（_Intensity を小さく）
// ゆらぎは、ごく小さくゆっくり（ガスの炎は落ち着いて燃える）。強火（_GasFlameStrength）で少し大きくなる。
// フライパンの底・五徳に当たる所は、深さを見てふわっと消す。
// フライパンにめりこむ所は、フライパンの外側の形に沿って曲げる（12-07）：底に当たった炎は底に沿って外へ広がり、
// 横の炎はフライパンの側面をなめるように上がる。本物の炎も、なべ底に当たると横へ広がる。前は炎がフライパンを通りぬけて見えた。
Shader "Omamagoto/GasFlameCone"
{
    Properties
    {
        _Color ("色", Color) = (0.2, 0.45, 1.0, 1)
        _TipColor ("先の色", Color) = (0.25, 0.1, 0.7, 1)
        _Intensity ("明るさ", Float) = 1.0
        _EdgePower ("ふちの明るさの集まり方（大きいほどふちだけ光る）", Float) = 2.0
        _Fill ("真ん中の明るさ（0〜1）", Float) = 0.15
        _BaseFade ("根もとを暗くする長さ（0〜1）", Float) = 0.08
        _TipFade ("先を消していく長さ（0〜1）", Float) = 0.35
        _Wobble ("ゆらぎの強さ", Float) = 0.04
        _Speed ("ゆらぎの速さ", Float) = 1.5
        _SoftDistance ("当たった所をぼかす長さ（m）", Float) = 0.003
        _Buoyancy ("先が上へ曲がる強さ（炎の長さに対する割合）", Float) = 0.3
        _Turbulence ("中のゆらぎのムラ（0〜1。先ほど強い）", Float) = 0.5
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            Name "GasFlameCone"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _TipColor;
                float _Intensity;
                float _EdgePower;
                float _Fill;
                float _BaseFade;
                float _TipFade;
                float _Wobble;
                float _Speed;
                float _SoftDistance;
                float _Buoyancy;
                float _Turbulence;
            CBUFFER_END

            float _GasFlameStrength; // 火の強さ 0〜1（GasBurnerView が入れる）
            float4 _GasPanCenter;    // フライパンの底の真ん中（外側の下の面。m）。GasBurnerView が入れる
            float4 _GasPanUp;        // フライパンの上の向き
            float _GasPanOn;         // フライパンがあれば 1

            // フライパンの外側の形（底の真ん中から、半径 r・高さ y。mm）。frying_pan.glb を直径 180 mm に縮めた形を測り、
            // 炎が当たって消えないように、1.5 mm 外側にずらしてある。最後の点から先は、ふちの外を真上へ
            static const int PanPoints = 9;
            static const float2 PanProfile[PanPoints] =
            {
                float2(0.0, -1.5), float2(65.0, -1.5), float2(71.0, 0.8), float2(76.4, 4.2), float2(80.3, 9.3),
                float2(83.4, 14.6), float2(86.0, 20.6), float2(88.5, 27.8), float2(91.5, 34.5)
            };

            // 半径 r（mm）の所の、フライパンの外側の高さ（mm）と、底の真ん中からそこまで形に沿った長さ（mm）
            void PanSurfaceAt(float r, out float height, out float along)
            {
                height = PanProfile[PanPoints - 1].y;
                along = 0;
                [unroll] for (int i = 0; i < PanPoints - 1; i++)
                {
                    float2 a = PanProfile[i], b = PanProfile[i + 1];
                    float len = distance(a, b);
                    if (r <= b.x)
                    {
                        float t = saturate((r - a.x) / max(b.x - a.x, 1e-4));
                        height = lerp(a.y, b.y, t);
                        along += len * t;
                        return;
                    }
                    along += len;
                }
            }

            // 形に沿った長さ along（mm）の所の、半径と高さ（mm）。形の終わりより先は、ふちの外を真上へ
            float2 PanPointAlong(float along)
            {
                [unroll] for (int i = 0; i < PanPoints - 1; i++)
                {
                    float2 a = PanProfile[i], b = PanProfile[i + 1];
                    float len = distance(a, b);
                    if (along <= len) return lerp(a, b, along / max(len, 1e-4));
                    along -= len;
                }
                return PanProfile[PanPoints - 1] + float2(0, along);
            }

            // フライパンの中にめりこんだ点を、フライパンの外側の形に沿って押し出す（めりこんだ深さの分だけ、形に沿って先へ進める）
            float3 BendAroundPan(float3 positionWS)
            {
                if (_GasPanOn < 0.5) return positionWS;
                float3 up = normalize(_GasPanUp.xyz);
                float3 d = (positionWS - _GasPanCenter.xyz) * 1000.0; // mm
                float y = dot(d, up);
                float3 flat = d - up * y;
                float r = length(flat);
                if (r > PanProfile[PanPoints - 1].x) return positionWS; // フライパンの外
                float height, along;
                PanSurfaceAt(r, height, along);
                float inside = y - height;
                if (inside <= 0) return positionWS;                      // フライパンより下
                float3 outward = r > 1e-3 ? flat / r : float3(1, 0, 0);
                float2 moved = PanPointAlong(along + inside);
                return _GasPanCenter.xyz + (outward * moved.x + up * moved.y) / 1000.0;
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0; // uv.y：根もと 0 → 先 1
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 viewDirWS : TEXCOORD1;
                float height : TEXCOORD2;
                float4 screenPos : TEXCOORD3;
                float eyeDepth : TEXCOORD4;
                float flicker : TEXCOORD5;
                float3 positionWS : TEXCOORD6;
            };

            // 3D のなめらかなノイズ（0〜1）。炎の中の、上へ流れるムラに使う
            float Hash3(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float Noise3(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash3(i + float3(0, 0, 0)), Hash3(i + float3(1, 0, 0)), f.x),
                                 lerp(Hash3(i + float3(0, 1, 0)), Hash3(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(Hash3(i + float3(0, 0, 1)), Hash3(i + float3(1, 0, 1)), f.x),
                                 lerp(Hash3(i + float3(0, 1, 1)), Hash3(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            float Hash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                float3 origin = TransformObjectToWorld(float3(0, 0, 0));
                float seed = Hash(origin.xz * 211.0);
                float strength = saturate(_GasFlameStrength);
                float t = _Time.y * _Speed * (0.7 + 1.6 * strength) + seed * 31.0; // 強火ほど速くゆれる

                // ゆらぎ：先ほど少し横にゆれて、長さもわずかに伸び縮みする（落ち着いた炎）
                float3 p = input.positionOS.xyz;
                float h = input.uv.y;
                float amount = _Wobble * (0.4 + 3.0 * strength * strength) * h * h; // 強火ほど大きくゆれる
                p.x += sin(t * 2.3 + seed * 6.0) * amount + sin(t * 5.1 + seed * 2.0) * amount * 0.4;
                p.z += cos(t * 1.9 + seed * 4.0) * amount;
                p.y *= 1.0 + sin(t * 3.7 + seed * 9.0) * 0.04 * (0.5 + strength);

                // 先ほど上へ曲げる（熱い気体は上へ行くので、ななめに出た炎も、先は上を向く）
                float flameLength = length(mul((float3x3)GetObjectToWorldMatrix(), float3(0, 1, 0)));
                float3 positionWS = TransformObjectToWorld(p) + float3(0, 1, 0) * (_Buoyancy * flameLength * h * h);
                positionWS = BendAroundPan(positionWS);
                float4 positionCS = TransformWorldToHClip(positionWS);
                output.positionCS = positionCS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceViewDir(positionWS);
                output.height = h;
                output.screenPos = ComputeScreenPos(positionCS);
                output.eyeDepth = -TransformWorldToView(positionWS).z;
                output.positionWS = positionWS;
                output.flicker = 0.92 + 0.08 * sin(t * 7.0 + seed * 13.0);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 n = normalize(input.normalWS);
                float3 v = normalize(input.viewDirWS);
                // ふちほど明るい（膜を斜めに見る所ほど、厚く重なって見える）
                float facing = abs(dot(n, v));
                float edge = pow(saturate(1.0 - facing), _EdgePower);
                float shell = saturate(edge + _Fill);

                float h = input.height;
                float baseFade = smoothstep(0.0, max(_BaseFade, 1e-3), h);           // 炎口のすぐ上は少し暗い
                float tipFade = 1.0 - smoothstep(1.0 - max(_TipFade, 1e-3), 1.0, h); // 先は消えていく
                half3 color = lerp(_Color.rgb, _TipColor.rgb, smoothstep(0.4, 1.0, h));
                color *= shell * baseFade * tipFade * _Intensity * input.flicker;

                // 炎の中のムラ：上へ流れるノイズで、明るい所・うすい所を作る（先ほど強い。先はちぎれて消える）。
                // 全部の炎が同じ形・同じ明るさに見えないように（12-07 ユーザー「均等で作り物っぽい」）
                float3 q = input.positionWS * 260.0 - float3(0, _Time.y * (60.0 + 90.0 * _GasFlameStrength), 0);
                float turb = Noise3(q) * 0.65 + Noise3(q * 2.3 + 17.0) * 0.35;
                float amount = saturate(_Turbulence * (0.3 + 0.9 * h));
                color *= lerp(1.0, smoothstep(0.25, 0.75, turb) * 1.7, amount);

                // フライパンの底・五徳などに当たる所を、ふわっと消す
                float2 screenUV = input.screenPos.xy / input.screenPos.w;
                float sceneDepth = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                color *= saturate((sceneDepth - input.eyeDepth) / max(_SoftDistance, 1e-5));
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
