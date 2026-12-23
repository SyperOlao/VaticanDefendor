Shader "VaticanDefendor/Torch Flame"
{
    SubShader
    {
        Tags { "Queue"="Transparent+1" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend One One
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Varyings
            {
                float4 Position : SV_POSITION;
                float2 Offset : TEXCOORD0;
                float Phase : TEXCOORD1;
            };

            Varyings Vertex(float3 Position : POSITION, float2 Coordinates : TEXCOORD0)
            {
                Varyings Output;
                float3 Anchor = TransformObjectToWorld(float3(0, 0, 0));
                float3 View = TransformWorldToView(Anchor);
                View.xy += Position.xy;
                Output.Position = mul(UNITY_MATRIX_P, float4(View, 1));
                Output.Offset = Coordinates * 2 - 1;
                Output.Phase = _Time.y * 7 + dot(Anchor.xz, float2(2, 1));
                return Output;
            }

            half4 Fragment(Varyings Input) : SV_Target
            {
                float2 Point = Input.Offset;
                float Height = saturate((Point.y + 0.26) * (1.13 + 0.1 * sin(Input.Phase)));
                float Bend = sin(Height * 7 - Input.Phase) + 0.45 * sin(Height * 13 - Input.Phase * 1.65);
                float Width = (0.25 + 0.05 * Bend) * (1 - Height * Height);
                float Edge = abs(Point.x - Height * Bend * 0.1) - Width;
                float Flame = (1 - smoothstep(-0.06, 0.04, Edge)) * smoothstep(-0.3, -0.07, Point.y) *
                    (1 - smoothstep(0.76, 1, Height));
                float Core = (1 - smoothstep(-0.17, 0, Edge)) * (1 - smoothstep(0.18, 0.66, Height));
                float Halo = saturate(1 - dot(Point, Point));
                half3 Color = half3(1, 0.24, 0.018) * (Flame + 0.32 * Halo * Halo * Halo);
                Color += half3(1, 0.83, 0.32) * Core * Flame;
                return half4(Color, 0);
            }
            ENDHLSL
        }
    }
}
