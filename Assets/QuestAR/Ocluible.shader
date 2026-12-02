// Material para objetos virtuales que se ESCONDEN detrás de objetos reales.
// Usa el mapa de profundidad del Quest (AROcclusionManager + ARShaderOcclusion en la cámara):
// si en ese píxel hay algo real más cerca que el objeto virtual, el píxel no se dibuja
// y se ve el passthrough (la mesa, tu mano, la silla...).
// Usa las mismas propiedades que URP Lit/SimpleLit (_BaseMap, _BaseColor), así que basta cambiar el shader.
Shader "QuestAR/Ocluible"
{
    Properties
    {
        _BaseMap("Textura", 2D) = "white" {}
        _BaseColor("Color", Color) = (1, 1, 1, 1)
        _Margen("Margen de oclusión (m)", Range(0, 0.1)) = 0.03
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ XR_HARD_OCCLUSION XR_SOFT_OCCLUSION
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _Margen;
            CBUFFER_END

            #if defined(XR_HARD_OCCLUSION) || defined(XR_SOFT_OCCLUSION)
                // Propiedades globales que pone ARShaderOcclusion cada frame
                TEXTURE2D_ARRAY(_EnvironmentDepthTexture);
                SAMPLER(sampler_EnvironmentDepthTexture);
                float4x4 _EnvironmentDepthProjectionMatrices[2];
                float4 _NdcLinearConversionParameters;
                int _IsOcclusionOn;
            #endif

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes i)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

            #if defined(XR_HARD_OCCLUSION) || defined(XR_SOFT_OCCLUSION)
                if (_IsOcclusionOn != 0)
                {
                #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED)
                    uint ojo = unity_StereoEyeIndex;
                #else
                    uint ojo = 0;
                #endif
                    // Posición del píxel vista desde la cámara de profundidad de ese ojo
                    float4 d = mul(_EnvironmentDepthProjectionMatrices[ojo], float4(i.positionWS, 1.0));
                    float2 uv = (d.xy / d.w) * 0.5 + 0.5;
                    if (all(uv > 0.0) && all(uv < 1.0))
                    {
                        float ndc = SAMPLE_TEXTURE2D_ARRAY(_EnvironmentDepthTexture, sampler_EnvironmentDepthTexture, uv, ojo).r * 2.0 - 1.0;
                        float distanciaReal = _NdcLinearConversionParameters.x / (ndc + _NdcLinearConversionParameters.y);
                        float distanciaVirtual = d.w;
                        clip(distanciaReal + _Margen - distanciaVirtual); // lo real está delante: no dibujar
                    }
                }
            #endif

                half4 base = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                float3 n = normalize(i.normalWS);
                Light luz = GetMainLight();
                half3 color = base.rgb * (luz.color * saturate(dot(n, luz.direction)) + SampleSH(n));
                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Unlit"
}
