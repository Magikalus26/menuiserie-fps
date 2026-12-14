Shader "MenuiserieFPS/BlueprintHaloMobile"
{
    Properties
    {
        _BaseMap ("Texture Veinage", 2D) = "white" {}
        _BaseColor ("Glow Color", Color) = (0.18, 0.78, 1.0, 0.42)
        _PulseSpeed ("Pulse Speed", Float) = 2.6
        _RimPower ("Rim Power", Float) = 2.0
    }
    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
        }

        Pass
        {
            Name "BlueprintHaloPass"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                float3 viewDirWS  : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half  _PulseSpeed;
                half  _RimPower;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(posWS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half4 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                half ndv = saturate(abs(dot(normalize(IN.normalWS), normalize(IN.viewDirWS))));
                half rim = pow(1.0h - ndv, _RimPower);
                half pulse = 0.78h + 0.22h * sin(_Time.y * _PulseSpeed);
                half alpha = saturate(_BaseColor.a * texCol.a * (0.48h + 0.52h * rim) * pulse);
                half3 col = texCol.rgb * _BaseColor.rgb * (0.90h + 0.45h * rim);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
