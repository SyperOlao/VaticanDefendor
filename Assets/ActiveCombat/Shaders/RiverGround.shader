Shader "VaticanDefendor/RiverGround"
{
    Properties
    {
        _GrassMap ("Meadow", 2D) = "white" {}
        _GrassNormal ("Meadow Normal", 2D) = "bump" {}
        _SoilMap ("Earth and gravel", 2D) = "white" {}
        _BankMap ("Bank", 2D) = "white" {}
        _BankNormal ("Bank Normal", 2D) = "bump" {}
        _MeadowColor ("Meadow Color", Color) = (0.46, 0.53, 0.31, 1)
        _DirtColor ("Dry Ground Color", Color) = (0.59, 0.49, 0.32, 1)
        _TextureScale ("Tiles Per Metre", Float) = 0.22
        _NormalStrength ("Normal Strength", Range(0, 1)) = 0.3
        [HideInInspector] _GroundDestinationBlend ("Ground Destination Blend", Float) = 0
        [HideInInspector] _GroundDepthWrite ("Ground Depth Write", Float) = 1
        [HideInInspector] _GroundEdge ("Ground Edge", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "UniversalMaterialType"="Lit" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _MeadowColor;
            half4 _DirtColor;
            float _TextureScale;
            half _NormalStrength;
            half _GroundEdge;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "RiverGround"
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend One [_GroundDestinationBlend]
            ZWrite [_GroundDepthWrite]

            HLSLPROGRAM
            #pragma vertex GroundVertex
            #pragma fragment GroundFragment
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_GrassMap); SAMPLER(sampler_GrassMap);
            TEXTURE2D(_GrassNormal); SAMPLER(sampler_GrassNormal);
            TEXTURE2D(_SoilMap); SAMPLER(sampler_SoilMap);
            TEXTURE2D(_BankMap); SAMPLER(sampler_BankMap);
            TEXTURE2D(_BankNormal); SAMPLER(sampler_BankNormal);

            TEXTURE2D(_BattleInfluence);
            SAMPLER(sampler_BattleInfluence);
            float4 _BattleArea;
            float4 _HeroPosition;

            struct Attributes
            {
                float3 Position : POSITION;
                float3 Normal : NORMAL;
                float2 Surface : TEXCOORD0;
                float EdgeProgress : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 Position : SV_POSITION;
                float3 WorldPosition : TEXCOORD0;
                half3 Normal : TEXCOORD1;
                float2 Surface : TEXCOORD2;
                half4 Lighting : TEXCOORD3;
                half EdgeProgress : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings GroundVertex(Attributes Input)
            {
                Varyings Output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(Input);
                UNITY_TRANSFER_INSTANCE_ID(Input, Output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(Output);
                Output.WorldPosition = TransformObjectToWorld(Input.Position);
                Output.Position = TransformWorldToHClip(Output.WorldPosition);
                Output.Normal = TransformObjectToWorldNormal(Input.Normal);
                Output.Surface = Input.Surface;
                Output.EdgeProgress = Input.EdgeProgress;
                Output.Lighting = half4(VertexLighting(Output.WorldPosition, Output.Normal), ComputeFogFactor(Output.Position.z));
                return Output;
            }

            half4 GroundFragment(Varyings Input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(Input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(Input);
                clip(0.5 - _GroundEdge * unity_OrthoParams.w);
                half3 Normal = normalize(Input.Normal);
                float2 GrassUV = Input.WorldPosition.xz * _TextureScale;
                float2 BankUV = Input.WorldPosition.xz * (_TextureScale * 0.74);
                float2 SoilUV = float2(GrassUV.x * 0.8 - GrassUV.y * 0.6, GrassUV.y * 0.8 + GrassUV.x * 0.6);
                half SoilDetail = SAMPLE_TEXTURE2D(_SoilMap, sampler_SoilMap, SoilUV * 1.57).g;
                half Patches = SAMPLE_TEXTURE2D(_SoilMap, sampler_SoilMap, SoilUV * 0.31).g;
                half MeadowDetail = SAMPLE_TEXTURE2D(_GrassMap, sampler_GrassMap, GrassUV).g;
                half BankDetail = SAMPLE_TEXTURE2D(_BankMap, sampler_BankMap, BankUV).g;
                #if defined(UNITY_COLORSPACE_GAMMA)
                    SoilDetail *= 2.45;
                    Patches *= 2.45;
                    MeadowDetail *= 3.45;
                    BankDetail *= 2.2;
                #else
                    SoilDetail *= 7.25;
                    Patches *= 7.25;
                    MeadowDetail *= 14.5;
                    BankDetail *= 5.55;
                #endif
                half Breakup = (MeadowDetail - 1) * 0.32h + (Patches - 1) * 0.46h + (SoilDetail - 1) * 0.17h;
                half Bank = 1 - smoothstep(0.39h, 1.04h, Input.Surface.x + Breakup * 0.6h);
                half Wet = 1 - smoothstep(0.015h, 0.34h, Input.Surface.x + (BankDetail - 1) * 0.17h);
                half Slope = (1 - smoothstep(0.82, 0.96, Normal.y)) * 0.55;
                half MeadowDirt = smoothstep(-0.06h, 0.72h, Input.Surface.y - Breakup * 0.63h) * 0.84h;
                half Dry = max(max(Bank, MeadowDirt), max(Slope,
                    smoothstep(0.08, 0.72, Input.EdgeProgress) * 0.54));
                half3 Meadow = _MeadowColor.rgb * lerp(1, MeadowDetail, 0.64h) * clamp(0.73h + Patches * 0.27h, 0.65h, 1.23h);
                half3 Soil = _DirtColor.rgb * lerp(1, SoilDetail, 0.84h);
                half3 Cobble = half3(0.23h, 0.192h, 0.144h) * lerp(1, BankDetail, 0.81h);
                half3 Dirt = lerp(Soil, Cobble, Bank);

                half3 MeadowNormal = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNormal, sampler_GrassNormal, GrassUV), _NormalStrength);
                half3 BankNormal = UnpackNormalScale(SAMPLE_TEXTURE2D(_BankNormal, sampler_BankNormal, BankUV), _NormalStrength);
                half3 DetailNormal = lerp(MeadowNormal, BankNormal, Bank);
                half3 Tangent = normalize(cross(Normal, abs(Normal.z) > 0.99 ? half3(1, 0, 0) : half3(0, 0, 1)));
                half3 Bitangent = cross(Tangent, Normal);

                SurfaceData Surface = (SurfaceData)0;
                Surface.albedo = lerp(Meadow, Dirt, Dry);
                Surface.alpha = 1;

                InputData Lighting = (InputData)0;
                Lighting.positionCS = Input.Position;
                Lighting.positionWS = Input.WorldPosition;
                Lighting.normalWS = normalize(Tangent * DetailNormal.x + Bitangent * DetailNormal.y + Normal * DetailNormal.z);
                Lighting.viewDirectionWS = GetWorldSpaceNormalizeViewDir(Input.WorldPosition);
                Lighting.shadowCoord = TransformWorldToShadowCoord(Input.WorldPosition);
                Lighting.bakedGI = SampleSH(Lighting.normalWS);
                Lighting.vertexLighting = Input.Lighting.xyz;
                Lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(Input.Position);
                Lighting.shadowMask = half4(1, 1, 1, 1);
                float2 Coordinates = (Input.WorldPosition.xz * _BattleArea.z - _BattleArea.xy) * _BattleArea.w;
                half Border = saturate((0.5 - max(abs(Coordinates.x - 0.5), abs(Coordinates.y - 0.5))) * 12);
                half2 Influence = SAMPLE_TEXTURE2D(_BattleInfluence, sampler_BattleInfluence, Coordinates).rg * Border;
                float2 Paving = Input.WorldPosition.xz * float2(1.55, 2.3) + (SoilDetail - 1) * 0.065;
                Paving.x += frac(floor(Paving.y) * 0.5);
                float2 Joint = abs(frac(Paving) - 0.5);
                half Slab = 1 - smoothstep(0.417h, 0.5h, max(Joint.x, Joint.y) + Joint.x * Joint.y * 0.115h);
                half Ashlar = frac(dot(floor(Paving), float2(0.37, 0.73)));
                half Terrace = smoothstep(0.18h, 0.9h, Influence.r + clamp(Breakup, -0.36h, 0.16h));
                half3 Stone = half3(0.34h, 0.24h, 0.16h) * lerp(1, SoilDetail, 0.55h) * (0.32h + Slab * (0.5h + Ashlar * 0.34h));
                Surface.albedo = lerp(Surface.albedo, Stone, Terrace) * (1 - 0.36h * Wet);
                Surface.smoothness = lerp(0.1h, 0.67h, Wet);
                float2 Footprint = (Input.WorldPosition.xz - _HeroPosition.xz) * float2(1.0, 1.46);
                half Contact = _HeroPosition.w * exp2(-dot(Footprint, Footprint) * 4.65);
                half Occlusion = max(Influence.g, Contact);
                Surface.albedo *= 1 - 0.63h * Occlusion;
                Surface.occlusion = 1 - 0.67h * Occlusion;
                half4 Color = UniversalFragmentPBR(Lighting, Surface);
                Color.rgb = MixFog(Color.rgb, Input.Lighting.w);
                half EdgeNoise = Input.Surface.y * 0.13 + saturate(MeadowDetail - 1) * 0.07;
                half Opacity = 1 - smoothstep(0.60 + EdgeNoise, 0.98, Input.EdgeProgress);
                Color.rgb *= Opacity;
                Color.a = Opacity;
                return Color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode"="DepthNormalsOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthNormalsPass.hlsl"
            ENDHLSL
        }
    }
}
