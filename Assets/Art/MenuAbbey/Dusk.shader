Shader "VaticanDefendor/Menu/Dusk"
{
    Properties
    {
        _Noise ("Cloud and stone grain", 2D) = "gray" {}
        [Toggle(_SKY)] _Sky ("Sky", Float) = 0
        [Toggle(_FOREST)] _Forest ("Forest", Float) = 0
        [HideInInspector] _Breeze ("Breeze", Float) = 0
        [HideInInspector] _Clock ("Clock", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma shader_feature_local _ _SKY _FOREST
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            TEXTURE2D(_Noise);
            SAMPLER(sampler_Noise);
            CBUFFER_START(UnityPerMaterial)
                float _Clock, _Breeze;
            CBUFFER_END

            struct Vertex
            {
                float3 position : POSITION;
                half4 color : COLOR;
                float2 data : TEXCOORD0;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                half4 color : COLOR;
                float2 data : TEXCOORD1;
                float4 screen : TEXCOORD2;
            };

            Varyings Vert(Vertex input)
            {
                Varyings o;
                float3 p = TransformObjectToWorld(input.position);
                #if defined(_FOREST)
                    float phase = p.z * 0.41 + p.x * 0.62;
                    float sway = sin(_Clock * 1.65 + phase) + 0.43 * sin(_Clock * 2.67 - phase * 0.47);
                    p.x += input.data.x * (0.12 * sway + _Breeze * (0.42 + 0.12 * sway));
                    p.y += input.data.y * 0.045 * sin(phase * 2.3 + _Clock * 3);
                #endif
                o.world = p;
                o.position = TransformWorldToHClip(p);
                o.screen = ComputeScreenPos(o.position);
                o.color = input.color;
                o.data = input.data;
                return o;
            }

            half Noise(float2 uv)
            {
                return SAMPLE_TEXTURE2D(_Noise, sampler_Noise, uv).r;
            }

            half3 Sunset(float3 ray)
            {
                float2 uv = ray.xy / max(0.25, ray.z);
                float2 clouds = uv * float2(0.43, 0.94) + float2(_Clock * 0.003, 0.2);
                half folds = Noise(clouds) * 0.54 + Noise(clouds * 2.3 - _Clock * 0.001) * 0.29
                    + Noise(clouds * 5.3) * 0.12 + Noise(clouds * 14) * 0.05;
                float d = length((uv - float2(-0.19, 0.145)) * float2(1, 1.38));
                half light = exp(-d * 4.1);
                half density = smoothstep(0.29, 0.71, folds + 0.45 * uv.y);
                half3 sky = lerp(half3(0.78, 0.46, 0.27), half3(0.20, 0.145, 0.15), saturate(uv.y * 2.1));
                sky += half3(0.55, 0.36, 0.15) * light;
                half3 cloud = half3(0.18, 0.125, 0.125) + light * half3(0.41, 0.21, 0.105);
                return lerp(sky, cloud, density) + half3(0.47, 0.23, 0.085) * light * (1 - density);
            }

            float Torch(float3 p, float3 source)
            {
                float3 delta = p - source;
                return rcp(1 + 3.7 * dot(delta, delta));
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 screen = i.screen.xy / i.screen.w;
                float3 p = i.world;
                float3 ray = p - _WorldSpaceCameraPos;
                half3 color;
                #if defined(_SKY)
                    color = Sunset(ray);
                #else
                    float depth = length(ray);
                    half grain = Noise((p.xy + p.zy * float2(0.73, 0.34)) * 0.24);
                    color = i.color.rgb;
                    #if defined(_FOREST)
                        color *= 0.65 + 0.46 * grain;
                        color += half3(0.055, 0.021, 0.004) * smoothstep(0.52, 0.85, grain);
                    #else
                        float3 normal = normalize(cross(ddy(p), ddx(p)));
                        normal *= dot(normal, ray) > 0 ? -1 : 1;
                        float2 uv = float2(p.x + p.z * 0.63, p.y + p.z * 0.43);
                        half grit = Noise(uv * 1.6);
                        half sun = saturate(dot(normal, normalize(float3(-0.65, 0.65, -0.32))));
                        half weather = Noise(uv * 0.039);
                        half ambient = 0.54 + 0.46 * smoothstep(-1.6, 2.8, p.y);
                        color *= ambient * (0.54 + 0.55 * sun + 0.09 * normal.y) *
                            (0.40 + 0.48 * grain + 0.34 * grit + 0.40 * weather);
                        half fire = 0.92 + 0.065 * sin(_Clock * 5.4) + 0.047 * sin(_Clock * 10.1);
                        float glow = Torch(p, float3(1.69, 2.03, -0.54)) + Torch(p, float3(-1.69, 2.03, -0.54))
                            + 0.4 * Torch(p, float3(0, 0.3, -0.65));
                        color += half3(1, 0.52, 0.12) * glow * fire * (0.95 + _Breeze * 0.7);
                        color = lerp(color, i.color.rgb * fire, i.data.x);
                    #endif
                    half fog = 1 - exp(-max(0, depth - 37) * 0.017);
                    float2 valley = p.xz * 0.009 + float2(_Clock * 0.002, 0);
                    half mist = smoothstep(0.24, 0.75, Noise(valley)) * saturate((6 - p.y) * 0.105);
                    half3 haze = lerp(half3(0.56, 0.405, 0.295), half3(0.89, 0.565, 0.335), saturate(1.6 + ray.x / depth * 4));
                    color = lerp(color, haze, saturate(fog * 0.84 + mist * 0.62 * smoothstep(40, 65, depth)));
                    half veil = Noise(p.xz * 0.017 + float2(_Clock * 0.006, 0));
                    color = lerp(color, half3(0.56, 0.39, 0.26), 0.26 * veil * saturate(-p.y * 0.27));
                #endif
                float2 edge = screen - 0.5;
                color *= 1 - 0.94 * dot(edge, edge);
                color = lerp(half3(0.072, 0.045, 0.042), color, smoothstep(0.25, 0.57, screen.y));
                return half4(SRGBToLinear(saturate(color)), 1);
            }
            ENDHLSL
        }
    }
}
