Shader "Menuiserie/NatureFoliageWind"
{
    Properties
    {
        _BaseMap ("Albedo", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0, 2)) = 0.75
        _WindStrength ("Wind Sway Strength", Range(0, 0.35)) = 0.08
        _WindSpeed ("Wind Speed", Range(0, 5)) = 1.75
        _WindStartY ("Wind Start Local Y", Float) = 0.05
        _WindHeightScale ("Wind Height Scale", Float) = 1.6
        _FadeStart ("Distance Fade Start (0=Off)", Float) = 0.0
        _FadeEnd ("Distance Fade End (0=Off)", Float) = 0.0
        _UseVertexColor ("Use Vertex Color", Range(0, 1)) = 1.0
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode ("Cull Mode", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Cull [_CullMode]

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _BaseColor;
                half   _BumpScale;
                float  _WindStrength;
                float  _WindSpeed;
                float  _WindStartY;
                float  _WindHeightScale;
                float  _FadeStart;
                float  _FadeEnd;
                half   _UseVertexColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                half3  vColor     : TEXCOORD3;
                float  fogFactor  : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                float3 posOS = IN.positionOS.xyz;

                // Distance culling progressif (herbe / fleurs / cailloux disparaissent en douceur a 36..45m sans pop-in!)
                float3 pivotWS = TransformObjectToWorld(float3(0, 0, 0));
                if (_FadeEnd > 0.1)
                {
                    float dist = length(_WorldSpaceCameraPos - pivotWS);
                    float fadeScale = saturate((_FadeEnd - dist) / max(0.01, _FadeEnd - _FadeStart));
                    posOS *= fadeScale;
                }

                // Brise / vent naturel doux sur les feuilles, brins d'herbe et fleurs (racines fixes!)
                float windMask = saturate((IN.positionOS.y - _WindStartY) * _WindHeightScale);
                float phase = pivotWS.x * 0.32 + pivotWS.z * 0.27 + _Time.y * _WindSpeed;
                float gust  = sin(phase) + 0.35 * sin(phase * 2.13 + pivotWS.x * 0.18);
                posOS.x += gust * _WindStrength * windMask;
                posOS.z += cos(phase * 0.85) * (_WindStrength * 0.55) * windMask;

                VertexPositionInputs posIn = GetVertexPositionInputs(posOS);
                OUT.positionCS = posIn.positionCS;
                OUT.positionWS = posIn.positionWS;
                OUT.normalWS   = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv         = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.vColor     = lerp(half3(1, 1, 1), IN.color.rgb, _UseVertexColor);
                OUT.fogFactor  = ComputeFogFactor(posIn.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                half3 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb;
                half3 albedo = texCol * _BaseColor.rgb * IN.vColor;

                float3 nWS = normalize(IN.normalWS);
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);

                // Demi-Lambert doux + translucidite legere pour un feuillage lumineux facon Fortnite
                half ndl = saturate(dot(nWS, mainLight.direction) * 0.65 + 0.35);
                half3 diffuse = mainLight.color * (ndl * lerp(0.55, 1.0, mainLight.shadowAttenuation));
                half3 ambient = SampleSH(nWS) * 0.90;

                half3 col = albedo * (ambient + diffuse);
                col = MixFog(col, IN.fogFactor);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
