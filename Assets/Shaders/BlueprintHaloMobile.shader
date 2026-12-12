Shader "MenuiserieFPS/BlueprintHaloMobile"
{
    Properties
    {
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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                float3 viewDirWS  : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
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
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half ndv = saturate(abs(dot(normalize(IN.normalWS), normalize(IN.viewDirWS))));
                half rim = pow(1.0h - ndv, _RimPower);
                half pulse = 0.72h + 0.28h * sin(_Time.y * _PulseSpeed);
                half alpha = saturate(_BaseColor.a * (0.38h + 0.62h * rim) * pulse);
                half3 col = _BaseColor.rgb * (0.85h + 0.45h * rim);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
