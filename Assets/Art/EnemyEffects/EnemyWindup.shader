Shader "VaticanDefendor/Enemy Windup"
{
    Properties
    {
        _BaseColor ("Tint and progress", Color) = (1,0.22,0.08,0)
        [Toggle] _Radial ("Radial", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent+2" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Offset -1, -1
            Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _Radial;
                float _WeaponShape;
                float4x4 _AttackSpace;
            CBUFFER_END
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
                float3 World = TransformObjectToWorld(Input.Position.xyz);
                Output.Position = TransformWorldToHClip(World);
                Output.Point = mul(_AttackSpace, float4(World, 1)).xz;
                Output.Tint = _BaseColor;
                return Output;
            }

            half4 Fragment(Varyings Input) : SV_Target
            {
                float2 Point = Input.Point;
                if (_WeaponShape > 0.5)
                {
                    float Edge = 1 - length(Point);
                    if (_WeaponShape < 1.5)
                    {
                        Edge = min(Edge, Point.y - abs(Point.x));
                    }
                    else if (_WeaponShape < 2.5)
                    {
                        Edge = min(1 + Point.y * 0.8 - abs(Point.x), min(Point.y, 1 - Point.y));
                    }
                    clip(Edge);
                    return Input.Tint;
                }
                float Progress = Input.Tint.a;
                float Travel = lerp(Point.y, length(Point), _Radial);
                float Margin = min(1 - abs(Point.x), min(Point.y, 1 - Point.y) * 2);
                Margin = lerp(Margin, 1 - Travel, _Radial);
                float Border = 1 - smoothstep(0, max(0.026, fwidth(Margin) * 2.2), Margin);
                float Wave = 1 - smoothstep(0, 0.018 + fwidth(Travel), abs(Travel - Progress));
                clip(Margin);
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
