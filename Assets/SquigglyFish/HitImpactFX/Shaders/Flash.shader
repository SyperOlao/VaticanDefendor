// Camera-facing star flash for a 1-particle layer (Billboard render mode).
// The particle angle (Custom1.x) turns it.
Shader "SquigglyFish/FX/Flash"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.8, 0.45, 1)
        _RayCount ("Ray Count (rays = 2 x this, 0 = round glow)", Float) = 3
        _CoreSize ("Core Size", Float) = 0.35
        [ToggleOff(_SOFT_FADE_OFF)] _SoftFade ("Soft Fade (needs the URP Depth Texture)", Float) = 1
        _SoftDistance ("Soft Distance (metres)", Float) = 0.4
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Pass
        {
            Blend SrcAlpha One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex FxVertBillboard
            #pragma fragment frag
            #pragma shader_feature_local_fragment _SOFT_FADE_OFF
            #include "FxCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _Color;
            float _RayCount, _CoreSize;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x;
                float2 p = i.uvDepth.xy * 2.0 - 1.0;
                float r = length(p);
                float a = atan2(p.y, p.x);
                float size = lerp(0.6, 1.0, sqrt(age));
                float fade = (1.0 - age) * (1.0 - age);
                float k = r / (_CoreSize * size);
                float core = exp(-k * k * 2.0) * (1.0 - smoothstep(0.7, 1.0, r));
                float rays = pow(abs(cos(a * _RayCount)), 40.0) * (1.0 - smoothstep(0.0, size, r)) * step(0.5, _RayCount);
                float3 col = lerp(_Color.rgb, 1.0, core * 0.6);
                return float4(col, saturate((core + rays) * fade * _Color.a) * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
