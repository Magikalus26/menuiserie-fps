Shader "Menuiserie/TerrainWaterAnimated"
{
    Properties
    {
        _WaterNormal ("Water Ripple Normal", 2D) = "bump" {}
        _ShallowColor ("Shallow Turquoise", Color) = (0.16, 0.64, 0.74, 0.72)
        _DeepColor ("Deep River Blue", Color) = (0.06, 0.34, 0.52, 0.88)
        _SkyReflectColor ("Sky Reflection Tint", Color) = (0.72, 0.88, 0.98, 1)
        _FlowSpeed ("Flow Speed", Float) = 0.045
        _RippleScale ("Ripple Tiling", Float) = 2.4
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off

        Pass
        {
            Name "ForwardWater"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_WaterNormal); SAMPLER(sampler_WaterNormal);

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _SkyReflectColor;
                float _FlowSpeed;
                float _RippleScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv         : TEXCOORD1;
                float  fogFactor  : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                VertexPositionInputs posIn = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = posIn.positionCS;
                OUT.positionWS = posIn.positionWS;
                OUT.uv = IN.uv;
                OUT.fogFactor = ComputeFogFactor(posIn.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                float t = _Time.y * _FlowSpeed;
                float2 uv1 = IN.positionWS.xz * (0.09 * _RippleScale) + float2(t, t * 0.45);
                float2 uv2 = IN.positionWS.xz * (0.14 * _RippleScale) - float2(t * 0.65, -t * 0.8);

                half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D(_WaterNormal, sampler_WaterNormal, uv1), 0.35);
                half3 n2 = UnpackNormalScale(SAMPLE_TEXTURE2D(_WaterNormal, sampler_WaterNormal, uv2), 0.30);
                float3 normalWS = normalize(float3(n1.x + n2.x, 1.0, n1.y + n2.y));

                float3 viewDir = normalize(_WorldSpaceCameraPos - IN.positionWS);
                half fresnel = pow(1.0 - saturate(dot(normalWS, viewDir)), 3.2);

                Light mainLight = GetMainLight();
                float3 halfVec = normalize(mainLight.direction + viewDir);
                half spec = pow(saturate(dot(normalWS, halfVec)), 96.0) * 1.25;

                half waveTint = saturate(0.5 + 0.5 * (n1.x - n2.y) * 2.2);
                half3 baseCol = lerp(_DeepColor.rgb, _ShallowColor.rgb, waveTint);
                half3 col = lerp(baseCol, _SkyReflectColor.rgb, fresnel * 0.65) + mainLight.color * spec;
                col = MixFog(col, IN.fogFactor);

                half alpha = lerp(_ShallowColor.a, _DeepColor.a, 1.0 - waveTint * 0.4) + fresnel * 0.15;
                return half4(col, saturate(alpha));
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
