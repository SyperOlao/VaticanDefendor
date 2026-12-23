Shader "VaticanDefendor/Menu/Firelight"
{
    Properties
    {
        [HideInInspector] _Clock ("Clock", Float) = 0
        [HideInInspector] _Breeze ("Breeze", Float) = 0
        [HideInInspector] _Touch ("Touch", Vector) = (0,0,0,-10)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }
        Pass
        {
            Blend One One
            Cull Off
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Clock, _Breeze;
                float4 _Touch;
            CBUFFER_END

            struct Vertex
            {
                float3 position : POSITION;
                half4 color : COLOR;
                float2 corner : TEXCOORD0;
                float2 sizeSeed : TEXCOORD1;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 corner : TEXCOORD0;
                half3 light : COLOR;
            };

            Varyings Vert(Vertex v)
            {
                Varyings o;
                float seed = v.sizeSeed.y;
                // The shared mesh contains both ambient lights and tap sparks.
                // A negative touch age selects the ambient draw only.
                if ((seed < 0) != (_Touch.w >= 0))
                {
                    o.position = float4(0, 0, 0, 1);
                    o.corner = 0;
                    o.light = 0;
                    return o;
                }
                float3 p = TransformObjectToWorld(v.position);
                float intensity = 1;
                if (seed < 0)
                {
                    float age = _Touch.w;
                    float2 spread = float2(sin(seed * 3.8), cos(seed * 3.8)) * (0.3 + frac(seed * 0.37) * 2.2);
                    p = _Touch.xyz + float3(spread * (1 - pow(1 - age, 4)) + float2(age, 2.5 * age * age), 0);
                    intensity = (1 - age) * 2.4;
                }
                else if (seed > 0)
                {
                    float t = frac(seed + _Clock * (0.06 + 0.04 * frac(seed * 7)));
                    p.y += 5.0 * t;
                    p.x += sin(seed * 5 + _Clock * 1.1) * 0.35 + t * 1.2 + _Breeze * 0.45;
                    intensity = sin(PI * t) * (0.64 + 0.36 * sin(_Clock * 3 + seed * 11));
                }
                else
                {
                    intensity = 1 + 0.14 * sin(_Clock * 6 + p.x) + 0.07 * sin(_Clock * 13 + p.z) + 1.3 * _Breeze;
                }
                float3 eye = TransformWorldToView(p);
                eye.xy += v.corner * v.sizeSeed.x;
                o.position = mul(UNITY_MATRIX_P, float4(eye, 1));
                o.corner = v.corner;
                o.light = v.color.rgb * intensity * v.color.a;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half r = dot(i.corner, i.corner);
                half falloff = saturate(1 - r);
                return half4(i.light * falloff * falloff / (1 + 18 * r), 0);
            }
            ENDHLSL
        }
    }
}
