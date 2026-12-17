Shader "VaticanDefendor/Enemy Impact"
{
    Properties
    {
        [Enum(Dust,0,Claws,1,Shock,2,Streak,3,Glint,4)] _Pattern("Pattern", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent+3" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Pattern;
            CBUFFER_END

            struct Attributes
            {
                float4 Position : POSITION;
                float2 Coordinates : TEXCOORD0;
                half4 Tint : COLOR;
            };
            struct Varyings
            {
                float4 Position : SV_POSITION;
                float2 Offset : TEXCOORD0;
                half4 Tint : COLOR;
            };

            Varyings Vertex(Attributes Input)
            {
                Varyings Output;
                Output.Position = TransformObjectToHClip(Input.Position.xyz);
                Output.Offset = Input.Coordinates * 2 - 1;
                Output.Tint = Input.Tint;
                return Output;
            }

            float Stroke(float Distance, float Width)
            {
                return 1 - smoothstep(0, Width + fwidth(Distance) * 0.8, abs(Distance));
            }

            half4 Fragment(Varyings Input) : SV_Target
            {
                float2 Point = Input.Offset;
                float Radius = length(Point);
                float Falloff = saturate(1 - dot(Point,Point));
                half3 Color = Input.Tint.rgb;
                float Alpha = Input.Tint.a;
                float Edge = 0;
                float Glow = 0;
                if (_Pattern < 0.5)
                {
                    float2 Warp = Point * 7 + sin(Point.yx * 9 + 1.6);
                    float Cloud = sin(Warp.x + Warp.y) * cos(Warp.y - 0.6 * Warp.x);
                    float Body = saturate(Falloff + 0.22 * Cloud + 0.08 * sin(Warp.y * 3.8));
                    Alpha *= Body * smoothstep(0, 0.47, Falloff);
                    return half4(Color * (0.78 + Body * 0.35) * Alpha, Alpha);
                }
                if (_Pattern < 1.5)
                {
                    float Curve = Point.y - 0.45 * Point.x + 0.29 * Point.x * Point.x - 0.06;
                    float Width = 0.06 * Falloff;
                    float Cuts = min(abs(Curve), min(abs(Curve - 0.18 + Point.x * 0.04), abs(Curve + 0.18 - Point.x * 0.04)));
                    Edge = Stroke(Cuts, Width);
                    Glow = Stroke(Cuts, Width * 2.75) + Stroke(Curve, 0.46) * 0.3;
                    Alpha *= smoothstep(0, 0.54, Falloff);
                }
                else if (_Pattern < 2.5)
                {
                    float Angle = atan2(Point.y, Point.x);
                    float Noise = sin(Angle * 17) + sin(Angle * 41) * 0.51 + sin(Angle * 97) * 0.32;
                    float Rim = Radius - 0.89 - Noise * 0.021;
                    float Gap = 0.45 + 0.55 * smoothstep(-1, 0.35, sin(Angle * 12 + Noise));
                    float Shard = frac(Angle * (11 / PI) + 0.11 * Noise) - 0.5;
                    Edge = Stroke(Rim, 0.012) * Gap + Stroke(Shard, 0.047) * Stroke(Rim + 0.2, 0.22) * 0.8;
                    Glow = Stroke(Rim + 0.055, 0.084) * Gap + Stroke(Rim + 0.16, 0.25) * 0.33;
                    Alpha *= smoothstep(0, 0.11, Falloff);
                }
                else if (_Pattern < 3.5)
                {
                    float Trail = Point.x - 0.23 * Point.y * Point.y;
                    Edge = Stroke(Trail, 0.056);
                    Glow = Stroke(Trail, 0.27) * 0.85 + Stroke(Trail - 0.31, 0.02);
                    Alpha *= Falloff * saturate(0.65 + Point.y);
                }
                else
                {
                    float Rays = min(abs(Point.x), abs(Point.y));
                    Edge = Stroke(Rays, 0.035 * Falloff) + Stroke(Radius, 0.16);
                    Glow = Stroke(Rays, 0.116 * Falloff) * 0.68 + Stroke(Radius, 0.55);
                    Alpha *= Falloff;
                }
                half3 Energy = lerp(Color, half3(1,0.87,0.58), saturate(Edge) * 0.85);
                return half4((Energy * Edge + Color * Glow) * Alpha, 0);
            }
            ENDHLSL
        }
    }
}
