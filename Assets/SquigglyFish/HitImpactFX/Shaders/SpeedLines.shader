// Radial speed lines shooting outward (1-particle layer, Billboard render mode). The particle
// angle (Custom1.x) turns it and seeds which slots hold a line.
Shader "SquigglyFish/FX/SpeedLines"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.85, 0.4, 1)
        _Count ("Count (angular slots; about 60 % hold a line)", Float) = 40
        _Width ("Width", Float) = 0.022
        _StartRadius ("Start Radius", Float) = 0.3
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
            float _Count, _Width, _StartRadius;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x, seed = floor(i.ageAngle.y * 10.0);
                float2 p = i.uvDepth.xy * 2.0 - 1.0;
                float r = length(p);
                float n = (atan2(p.y, p.x) / FX_TAU + 0.5) * _Count;
                float id = floor(n);
                float h1 = fx_hash(float2(id, 1.0 + seed));
                float h2 = fx_hash(float2(id, 7.0 + seed));
                float lateral = abs(frac(n) - 0.5) * FX_TAU / _Count * r;
                float left = 1.0 - age;
                float grow = 1.0 - left * left * left;
                float head = lerp(_StartRadius, 1.0, grow) * lerp(0.6, 1.0, h1);
                float len = lerp(0.2, 0.5, h2) * (1.0 - age * 0.7);
                float t = (r - (head - len)) / len; // 0 at the tail, 1 at the head
                float w = _Width * saturate(t); // needle: thin tail, wide head
                float needle = (1.0 - smoothstep(w * 0.5, w, lateral)) * step(0.0, t) * step(t, 1.0) * step(0.4, h2 + h1 * 0.5);
                float3 col = lerp(_Color.rgb, 1.0, 0.3 * saturate(t));
                return float4(col, saturate(needle * (1.0 - age * age) * _Color.a) * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
