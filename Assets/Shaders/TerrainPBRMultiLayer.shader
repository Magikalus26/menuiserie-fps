Shader "Menuiserie/TerrainPBRMultiLayer"
{
    Properties
    {
        _GrassMap ("Grass Albedo", 2D) = "white" {}
        _GrassNormal ("Grass Normal", 2D) = "bump" {}
        _DetailMap ("Grass Micro Detail Albedo", 2D) = "gray" {}
        _DetailNormal ("Grass Micro Detail Normal", 2D) = "bump" {}
        _DetailScale ("Detail Tiling Multiplier", Float) = 5.5
        _DetailStrength ("Detail Strength", Range(0, 1)) = 0.52

        _DirtMap ("Forest Dirt Albedo", 2D) = "white" {}
        _DirtNormal ("Forest Dirt Normal", 2D) = "bump" {}

        _RockMap ("Cliff Rock Albedo", 2D) = "white" {}
        _RockNormal ("Cliff Rock Normal", 2D) = "bump" {}

        _CobbleMap ("Wet River Cobbles Albedo", 2D) = "white" {}
        _CobbleNormal ("Wet River Cobbles Normal", 2D) = "bump" {}

        _MossColor ("Cliff Top Moss Tint", Color) = (0.20, 0.42, 0.13, 1)
        _WarmMeadowTint ("Warm Sunlit Grass Tint", Color) = (1.10, 1.04, 0.86, 1)
        _CoolMeadowTint ("Deep Moss Grass Tint", Color) = (0.86, 0.96, 0.84, 1)
        _BumpScale ("Normal Strength", Range(0, 2)) = 1.05
        _WetSmoothness ("River Cobble Smoothness", Range(0, 0.95)) = 0.78
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 200

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_GrassMap);    SAMPLER(sampler_GrassMap);
            TEXTURE2D(_GrassNormal); SAMPLER(sampler_GrassNormal);
            TEXTURE2D(_DetailMap);   SAMPLER(sampler_DetailMap);
            TEXTURE2D(_DetailNormal);SAMPLER(sampler_DetailNormal);
            TEXTURE2D(_DirtMap);     SAMPLER(sampler_DirtMap);
            TEXTURE2D(_DirtNormal);  SAMPLER(sampler_DirtNormal);
            TEXTURE2D(_RockMap);     SAMPLER(sampler_RockMap);
            TEXTURE2D(_RockNormal);  SAMPLER(sampler_RockNormal);
            TEXTURE2D(_CobbleMap);   SAMPLER(sampler_CobbleMap);
            TEXTURE2D(_CobbleNormal);SAMPLER(sampler_CobbleNormal);

            CBUFFER_START(UnityPerMaterial)
                float4 _GrassMap_ST;
                half4 _MossColor;
                half4 _WarmMeadowTint;
                half4 _CoolMeadowTint;
                float _DetailScale;
                half _DetailStrength;
                half _BumpScale;
                half _WetSmoothness;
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
                float3 tangentWS  : TEXCOORD2;
                float3 bitangentWS: TEXCOORD3;
                float2 uv         : TEXCOORD4;
                half4  splat      : TEXCOORD5;
                float  fogFactor  : TEXCOORD6;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                VertexPositionInputs posIn = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normIn = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionCS = posIn.positionCS;
                OUT.positionWS = posIn.positionWS;
                OUT.normalWS   = normIn.normalWS;
                OUT.tangentWS  = normIn.tangentWS;
                OUT.bitangentWS= normIn.bitangentWS;
                OUT.uv         = TRANSFORM_TEX(IN.uv, _GrassMap);
                OUT.splat      = IN.color;
                OUT.fogFactor  = ComputeFogFactor(posIn.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                float2 uv = IN.uv;
                float2 uvDet = uv * _DetailScale;

                // Distance fade pour le micro-tuilage Detail Map (net au ras du sol, zero moire au loin!)
                float camDist = length(_WorldSpaceCameraPos - IN.positionWS);
                half detFade = saturate(1.0 - (camDist - 12.0) / 34.0);

                // Poids splat doux par sommet : R=Terre, G=Roche falaise, B=Galets humides, A=Variation prairie
                half wDirt   = saturate(IN.splat.r);
                half wRock   = saturate(IN.splat.g);
                half wCobble = saturate(IN.splat.b);
                half meadowV = saturate(IN.splat.a);

                // 1. Herbe + micro-detail haute frequence
                half3 grassCol = SAMPLE_TEXTURE2D(_GrassMap, sampler_GrassMap, uv).rgb;
                half3 grassNrm = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNormal, sampler_GrassNormal, uv), _BumpScale);

                half3 detCol = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, uvDet).rgb;
                half3 detNrm = UnpackNormalScale(SAMPLE_TEXTURE2D(_DetailNormal, sampler_DetailNormal, uvDet), _BumpScale * 0.85 * detFade);

                // Variation organique vert mousse <-> vert prairie ensoleillee + grain detail
                grassCol *= lerp(_CoolMeadowTint.rgb, _WarmMeadowTint.rgb, meadowV);
                grassCol = lerp(grassCol, grassCol * (detCol * 1.85), _DetailStrength * detFade);
                grassNrm = normalize(half3(grassNrm.xy + detNrm.xy, grassNrm.z));

                // 2. Terre & chemins forestiers
                half3 dirtCol = SAMPLE_TEXTURE2D(_DirtMap, sampler_DirtMap, uv).rgb;
                half3 dirtNrm = UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtNormal, sampler_DirtNormal, uv), _BumpScale);
                dirtCol = lerp(dirtCol, dirtCol * (detCol * 1.75), 0.25 * detFade);

                // 3. Roche de falaise stratifiee + mousse sur le dessus des pentes
                half3 rockCol = SAMPLE_TEXTURE2D(_RockMap, sampler_RockMap, uv * 0.85).rgb;
                half3 rockNrm = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNormal, sampler_RockNormal, uv * 0.85), _BumpScale * 1.15);
                half topMoss = saturate((IN.normalWS.y - 0.72) * 3.6);
                rockCol = lerp(rockCol, _MossColor.rgb * 1.15, topMoss * 0.65);

                // 4. Galets humides brillants de berges & lit de riviere
                half3 cobCol = SAMPLE_TEXTURE2D(_CobbleMap, sampler_CobbleMap, uv * 1.25).rgb;
                half3 cobNrm = UnpackNormalScale(SAMPLE_TEXTURE2D(_CobbleNormal, sampler_CobbleNormal, uv * 1.25), _BumpScale * 1.1);

                // Melange progressif sans aucune bordure carree!
                half3 albedo = grassCol;
                half3 nrmTS  = grassNrm;
                half  smooth = 0.16;

                albedo = lerp(albedo, dirtCol, wDirt);
                nrmTS  = lerp(nrmTS,  dirtNrm, wDirt);
                smooth = lerp(smooth, 0.14,    wDirt);

                albedo = lerp(albedo, rockCol, wRock);
                nrmTS  = lerp(nrmTS,  rockNrm, wRock);
                smooth = lerp(smooth, 0.26,    wRock);

                albedo = lerp(albedo, cobCol,  wCobble);
                nrmTS  = lerp(nrmTS,  cobNrm,  wCobble);
                smooth = lerp(smooth, _WetSmoothness, wCobble);

                float3x3 tbn = float3x3(normalize(IN.tangentWS), normalize(IN.bitangentWS), normalize(IN.normalWS));
                float3 normalWS = normalize(mul(nrmTS, tbn));

                // Eclairage URP + ombre directionnelle + reflet speculaire galets humides
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half ndl = saturate(dot(normalWS, mainLight.direction));
                half3 diffuse = mainLight.color * (ndl * mainLight.shadowAttenuation);

                float3 viewDirWS = normalize(_WorldSpaceCameraPos - IN.positionWS);
                float3 halfVec = normalize(mainLight.direction + viewDirWS);
                half ndh = saturate(dot(normalWS, halfVec));
                half specPow = lerp(8.0, 96.0, smooth);
                half3 specular = mainLight.color * (pow(ndh, specPow) * smooth * 0.55 * mainLight.shadowAttenuation);

                half3 ambient = SampleSH(normalWS) * 0.85;
                half3 finalCol = albedo * (ambient + diffuse) + specular;
                finalCol = MixFog(finalCol, IN.fogFactor);
                return half4(finalCol, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
