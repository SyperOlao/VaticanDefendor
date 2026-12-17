Shader "VaticanDefendor/RiverGrass"
{
    Properties
    {
        [MainTexture] _BaseMap ("Foliage", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.4
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        Cull Off

        HLSLINCLUDE
        #pragma target 4.5
        #pragma multi_compile_instancing
        #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float _Cutoff;
        CBUFFER_END
        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        struct Attributes
        {
            float3 Position : POSITION;
            float2 Coordinates : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 Position : SV_POSITION;
            float3 WorldPosition : TEXCOORD0;
            float2 Coordinates : TEXCOORD1;
            half Height : TEXCOORD2;
            half Fog : TEXCOORD3;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings GrassVertex(Attributes Input)
        {
            UNITY_SETUP_INSTANCE_ID(Input);
            Varyings Output = (Varyings)0;
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(Output);
            Output.WorldPosition = TransformObjectToWorld(Input.Position);
            Output.Position = TransformWorldToHClip(Output.WorldPosition);
            Output.Coordinates = Input.Coordinates;
            Output.Height = saturate(Input.Position.y * 3.1);
            Output.Fog = ComputeFogFactor(Output.Position.z);
            return Output;
        }

        half4 SampleFoliage(float2 Coordinates)
        {
            half4 Leaf = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, Coordinates, -0.5);
            clip(Leaf.a - _Cutoff);
            return Leaf;
        }
        ENDHLSL

        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex GrassVertex
            #pragma fragment GrassFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "BattleLighting.hlsl"

            half4 GrassFragment(Varyings Input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(Input);
                half3 Leaf = SampleFoliage(Input.Coordinates).rgb;
                half Warmth;
                half4 Influence = SampleBattleInfluence(Input.WorldPosition.xz, Warmth);
                half Blight = smoothstep(0.08h, 0.77h, Influence.g - Warmth * 0.32h);
                half Sun = MainLightRealtimeShadow(TransformWorldToShadowCoord(Input.WorldPosition));
                half Tips = saturate(Input.Height * 0.72h + Leaf.g * 1.65h);
                half3 Shade = lerp(half3(0.017h, 0.026h, 0.047h), half3(0.065h, 0.122h, 0.094h), Tips * Tips);
                Shade = lerp(Shade, half3(0.027h, 0.012h, 0.039h) + Tips * half3(0.064h, 0.013h, 0.036h), Blight);
                half3 Light = lerp(half3(0.235h, 0.155h, 0.057h), half3(0.605h, 0.477h, 0.127h), Tips * Tips);
                half Flower = saturate((Leaf.b - Leaf.g) * 2.8h);
                Shade = lerp(Shade, half3(0.112h, 0.136h, 0.25h), Flower);
                Light = lerp(Light, half3(0.68h, 0.54h, 0.38h), Flower);
                half3 Color = Shade + Light * Warmth * (0.3h + 0.7h * Warmth);
                Color *= (0.76h + 0.24h * Sun) * (1 - 0.72h * Influence.a);
                return half4(MixFog(Color, Input.Fog), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex GrassVertex
            #pragma fragment GrassDepth
            half4 GrassDepth(Varyings Input) : SV_Target
            {
                SampleFoliage(Input.Coordinates);
                return 0;
            }
            ENDHLSL
        }
    }
}
