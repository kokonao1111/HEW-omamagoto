// 入れ物の中の粒（塩・こしょう）の中身（2026-12-07）。
// 入れ物の中いっぱいの形（円柱）を、「中身の上の面」（_FillPoint を通り、_FillNormal を向く平面）で切りとって、下の側だけ描く。
// 上の面の向きと高さは ShakerContents が、重力と入れ物の動き（振る・かたむける）から決める。
// 切りとった所には面がないので、うしろ側（裏の面）を、上の面の向き（平ら）で明るさを計算して描く → 平らな上の面に見える。
// 粒のつぶつぶは、小さな格子ごとに明るさを少しずつかえて出す。
Shader "Omamagoto/GranularFill"
{
    Properties
    {
        _BaseColor ("色", Color) = (0.96, 0.96, 0.94, 1)
        _Grain ("粒のムラ（0〜1）", Float) = 0.25
        _GrainSize ("粒の大きさ（m）", Float) = 0.0006
        _FillPoint ("上の面が通る点（世界の座標）", Vector) = (0, 0, 0, 0)
        _FillNormal ("上の面の向き（世界の座標）", Vector) = (0, 1, 0, 0)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _Grain;
                float _GrainSize;
                float4 _FillPoint;
                float4 _FillNormal;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            float Hash3(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 frag(Varyings input, bool isFront : SV_IsFrontFace) : SV_Target
            {
                float3 surfaceNormal = normalize(_FillNormal.xyz);
                // 上の面より上は描かない（中身がない所）
                clip(-dot(input.positionWS - _FillPoint.xyz, surfaceNormal));

                // 表の面＝入れ物のかべ・底にふれている所。裏の面＝切りとった上の面（平らに見せる）
                float3 normal = isFront ? normalize(input.normalWS) : surfaceNormal;

                // 粒のつぶつぶ
                float grain = Hash3(floor(input.positionWS / max(_GrainSize, 1e-5)));
                half3 albedo = _BaseColor.rgb * (1.0 - _Grain + _Grain * 2.0 * grain);

                Light light = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half diffuse = saturate(dot(normal, light.direction));
                half3 color = albedo * (light.color * diffuse * light.shadowAttenuation + SampleSH(normal));
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
