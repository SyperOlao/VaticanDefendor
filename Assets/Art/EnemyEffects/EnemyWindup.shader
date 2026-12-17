Shader "VaticanDefendor/Enemy Windup"
{
    Properties
    {
        _BaseColor ("Tint and progress", Color) = (1,0.22,0.08,0)
        [Toggle] _Radial ("Radial", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _Radial;
            CBUFFER_END
            #if defined(UNITY_DOTS_INSTANCING_ENABLED)
                UNITY_DOTS_INSTANCING_START(MaterialPropertyMetadata)
                    UNITY_DOTS_INSTANCED_PROP(float4, _BaseColor)
                UNITY_DOTS_INSTANCING_END(MaterialPropertyMetadata)
                #define _BaseColor UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _BaseColor)
            #endif
            struct Attributes
            {
                float4 Position : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 Position : SV_POSITION;
                float2 Point : TEXCOORD0;
                half4 Tint : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vertex(Attributes Input)
            {
                UNITY_SETUP_INSTANCE_ID(Input);
                Varyings Output = (Varyings)0;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(Output);
                Output.Position = TransformObjectToHClip(Input.Position.xyz);
                Output.Point = Input.Position.xz;
                Output.Tint = _BaseColor;
                return Output;
            }

            half4 Fragment(Varyings Input) : SV_Target
            {
                float2 Point = Input.Point;
                float Progress = Input.Tint.a;
                float Travel = lerp(Point.y, length(Point), _Radial);
                float Margin = min(1 - abs(Point.x), min(Point.y, 1 - Point.y) * 2);
                Margin = lerp(Margin, 1 - Travel, _Radial);
                float Border = 1 - smoothstep(0, max(0.026, fwidth(Margin) * 2.2), Margin);
                float Wave = 1 - smoothstep(0, 0.018 + fwidth(Travel), abs(Travel - Progress));
                float Filled = 1 - smoothstep(Progress - 0.085, Progress, Travel);
                float Warning = smoothstep(0.7, 1, Progress);
                half3 Color = lerp(Input.Tint.rgb * 0.82, half3(1,0.24,0.042), Border + (1 - Border) * Wave * 0.75);
                half Alpha = saturate(0.12 + Filled * 0.18 + Warning * 0.13 + Border * 0.62 + Wave * 0.35);
                return half4(Color, Alpha);
            }
            ENDHLSL
        }
    }
}
