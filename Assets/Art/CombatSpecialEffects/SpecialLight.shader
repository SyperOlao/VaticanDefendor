Shader "VaticanDefendor/Special Light"
{
    Properties
    {
        [Enum(Blades,0,Wave,1,Ward,2,Spark,3)] _Pattern("Pattern", Float) = 0
        [Enum(Sword,0,Spear,1,Axe,2)] _Weapon("Wave style", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+2" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend SrcAlpha One
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Pattern;
                float _Weapon;
            CBUFFER_END

            struct VertexData
            {
                float4 Position : POSITION;
                float2 Coordinates : TEXCOORD0;
                half4 Tint : COLOR;
            };

            struct PixelData
            {
                float4 Position : SV_POSITION;
                float2 Offset : TEXCOORD0;
                half4 Tint : COLOR;
            };

            PixelData Vertex(VertexData Input)
            {
                PixelData Output;
                Output.Position = TransformObjectToHClip(Input.Position.xyz);
                Output.Offset = Input.Coordinates * 2 - 1;
                Output.Tint = Input.Tint;
                return Output;
            }

            float Line(float Distance, float Width)
            {
                return 1 - smoothstep(0, Width + fwidth(Distance), abs(Distance));
            }

            half4 Fragment(PixelData Input) : SV_Target
            {
                float2 Point = Input.Offset;
                float Radius = length(Point);
                float Light = 0;
                float Core = 0;
                if (_Pattern < 0.5)
                {
                    float2 Direction = Point / max(0.001, Radius);
                    float Tail = saturate(0.5 + Direction.x * Direction.y);
                    float Edge = Radius - 0.91 + 0.21 * Tail;
                    Core = Line(Edge, 0.024) + 0.55 * Line(Edge + 0.09 + 0.05 * Tail, 0.012);
                    Light = (Core + Line(Edge + 0.045, 0.14) * 0.58 + Line(Edge, 0.07)) * (1 - Tail);
                }
                else if (_Pattern < 1.5)
                {
                    float Angle = atan2(Point.y, Point.x);
                    if (_Weapon < 0.5)
                    {
                        float Arc = frac(Angle * (3 / PI));
                        float Edge = Radius - 0.96 + Arc * 0.18;
                        Core = Line(Edge, 0.023) + Line(Edge + 0.075, 0.008) * 0.7;
                        Light = (Core + Line(Edge + 0.036, 0.095) * 0.85) * (1 - Arc * Arc)
                            + Line(Radius - 0.96, 0.009) * 0.5;
                    }
                    else if (_Weapon < 1.5)
                    {
                        float Ripple = sin(Angle * 17) * 0.008 + sin(Angle * 31) * 0.005;
                        float Edge = Radius - 0.94 + Ripple;
                        float Spoke = abs(frac(Angle * (8 / PI)) - 0.5);
                        Core = Line(Edge, 0.017) + Line(Spoke, 0.06) * Line(Edge + 0.14, 0.3);
                        Light = Core + Line(Edge + 0.055, 0.12) * 0.52
                            + Line(Edge + 0.14 + Ripple * 2, 0.012) * (0.4 + 0.35 * sin(Angle * 7));
                    }
                    else
                    {
                        float Fracture = sin(Angle * 13) + 0.5 * sin(Angle * 35) + 0.3 * sin(Angle * 61);
                        float Edge = Radius - 0.87 + Fracture * 0.057;
                        float Shard = abs(frac(Angle * (7 / PI) + Fracture * 0.12 + sin(Radius * 31) * 0.06) - 0.5);
                        float Crack = Line(Shard, 0.032) * Line(Edge + 0.22, 0.29);
                        Core = Line(Edge, 0.014) * 0.65 + Crack;
                        Light = Core + Line(Edge + 0.065, 0.13) * 0.5 + Crack * 0.6;
                    }
                }
                else if (_Pattern < 2.5)
                {
                    float Rim = Radius - 0.94;
                    float Angle = atan2(Point.y, Point.x);
                    float Facet = abs(frac(Angle * (8 / PI)) - 0.5);
                    float Diamond = abs(Rim + 0.09) + Facet * 0.21;
                    Core = Line(Rim, 0.015) + Line(Diamond - 0.055, 0.011);
                    Light = Core + Line(Rim + 0.03, 0.105) * 0.56 + Line(Rim + 0.12, 0.3) * 0.12;
                }
                else
                {
                    Core = Line(abs(Point.x) + abs(Point.y), 0.52);
                    Light = Core + Line(Radius, 0.98) * 0.6;
                }
                Light *= 1 - smoothstep(0.98, 1, Radius);
                return half4(lerp(Input.Tint.rgb, 1, saturate(Core) * 0.58), saturate(Light * Input.Tint.a));
            }
            ENDHLSL
        }
    }
}
