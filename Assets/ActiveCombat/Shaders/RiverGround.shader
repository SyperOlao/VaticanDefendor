Shader "VaticanDefendor/RiverGround"
{
    Properties
    {
        _GrassMap ("Meadow", 2D) = "white" {}
        _GrassNormal ("Meadow Normal", 2D) = "bump" {}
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
            TEXTURE2D(_BankMap); SAMPLER(sampler_BankMap);
            TEXTURE2D(_BankNormal); SAMPLER(sampler_BankNormal);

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
                half MeadowDetail = SAMPLE_TEXTURE2D(_GrassMap, sampler_GrassMap, GrassUV).g;
                half BankDetail = SAMPLE_TEXTURE2D(_BankMap, sampler_BankMap, BankUV).g;
                #if defined(UNITY_COLORSPACE_GAMMA)
                    MeadowDetail *= 3.45;
                    BankDetail *= 2.2;
                #else
                    MeadowDetail *= 14.5;
                    BankDetail *= 5.55;
                #endif
                half Breakup = (MeadowDetail - 1) * 0.25 + Input.Surface.y * 0.55;
                half Bank = 1 - smoothstep(-0.2, 1.15, Input.Surface.x + Breakup);
                half Slope = (1 - smoothstep(0.82, 0.96, Normal.y)) * 0.55;
                half MeadowDirt = smoothstep(0.16, 0.74, Input.Surface.y + Breakup * 0.25) * 0.62;
                half Dry = max(max(Bank, MeadowDirt), max(Slope,
                    smoothstep(0.08, 0.72, Input.EdgeProgress) * 0.54));
                half3 Meadow = _MeadowColor.rgb * lerp(1, MeadowDetail, 0.46) * (1 + Input.Surface.y * 0.11);
                half3 Dirt = _DirtColor.rgb * lerp(1, BankDetail, 0.58);

                half3 MeadowNormal = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNormal, sampler_GrassNormal, GrassUV), _NormalStrength);
                half3 BankNormal = UnpackNormalScale(SAMPLE_TEXTURE2D(_BankNormal, sampler_BankNormal, BankUV), _NormalStrength);
                half3 DetailNormal = lerp(MeadowNormal, BankNormal, Dry);
                half3 Tangent = normalize(cross(Normal, abs(Normal.z) > 0.99 ? half3(1, 0, 0) : half3(0, 0, 1)));
                half3 Bitangent = cross(Tangent, Normal);

                SurfaceData Surface = (SurfaceData)0;
                Surface.albedo = lerp(Meadow, Dirt, Dry);
                Surface.alpha = 1;
                Surface.occlusion = 1;
                Surface.smoothness = 0.1;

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
