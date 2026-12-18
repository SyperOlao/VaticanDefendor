Shader "ActiveCombat/MountainBackdrop"
{
    Properties
    {
        [MainTexture] _BaseMap ("Backdrop", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Background" "RenderType"="Background" }

        Pass
        {
            Cull Off
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            float4 _BaseMap_TexelSize;

            struct Varyings
            {
                float4 Position : SV_POSITION;
                float4 ScreenPosition : TEXCOORD0;
            };

            Varyings Vertex(float3 Position : POSITION)
            {
                Varyings Output;
                Output.Position = TransformObjectToHClip(Position);
                Output.Position.z = UNITY_RAW_FAR_CLIP_VALUE * Output.Position.w;
                Output.ScreenPosition = ComputeScreenPos(Output.Position);
                return Output;
            }

            half4 Fragment(Varyings Input) : SV_Target
            {
                float ViewAspect = _ScaledScreenParams.x / _ScaledScreenParams.y;
                float ImageAspect = _BaseMap_TexelSize.z / _BaseMap_TexelSize.w;
                float2 Crop = min(float2(ViewAspect / ImageAspect, ImageAspect / ViewAspect), 1.0);
                float2 Viewport = Input.ScreenPosition.xy / Input.ScreenPosition.w;
                float2 Coordinates = Viewport * Crop + float2(0.5, 0.65) * (1.0 - Crop);
                half3 Valley = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, Coordinates).rgb;
                return half4(Valley * SampleSH(half3(0, 1, 0)), 1);
            }
            ENDHLSL
        }
    }
}
