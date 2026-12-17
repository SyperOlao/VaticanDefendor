// Jagged electric arcs crackling out from the centre (1-particle layer, Billboard render mode).
// The arcs re-roll their shape "Flicker" times over the layer's life. The particle angle
// (Custom1.x) turns it and is the random seed.
Shader "SquigglyFish/FX/Arcs"
{
    Properties
    {
        _Color ("Color", Color) = (0.3, 0.85, 1, 1)
        _Count ("Count (angular slots; about 2 in 3 hold an arc)", Float) = 9
        _Width ("Width", Float) = 0.02
        _Flicker ("Flicker (re-rolls over the lifetime)", Float) = 7
        _InnerRadius ("Inner Radius", Float) = 0.25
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
            float _Count, _Width, _Flicker, _InnerRadius;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            float jag(float x, float s) // piecewise-linear noise: sharp corners, not curves
            {
                return lerp(fx_hash(float2(floor(x), s)), fx_hash(float2(floor(x) + 1.0, s)), frac(x)) - 0.5;
            }

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x, seed = floor(i.ageAngle.y * 10.0);
                float2 p = i.uvDepth.xy * 2.0 - 1.0;
                float r = length(p);
                float tick = floor(age * _Flicker);
                float n = (atan2(p.y, p.x) / FX_TAU + 0.5) * _Count;
                float id = floor(n);
                float s = id * 13.0 + tick * 7.0 + seed;
                float h = fx_hash(float2(s, 2.0));
                float len = lerp(0.55, 1.0, fx_hash(float2(s, 5.0))) * lerp(0.75, 1.0, min(age * 6.0, 1.0));
                float along = (r - _InnerRadius) / max(len - _InnerRadius, 0.001); // 0 at the root, 1 at the tip
                float bend = (jag(r * 9.0, s) * 0.5 + jag(r * 23.0, s + 3.0) * 0.2) * smoothstep(0.0, 0.25, along);
                float lateral = abs(frac(n) - 0.5 + bend) * FX_TAU / _Count * r;
                float inside = step(0.0, along) * step(along, 1.0) * step(0.35, h);
                float w = _Width * (1.0 - 0.6 * along);
                float core = 1.0 - smoothstep(w * 0.5, w, lateral);
                float halo = (1.0 - smoothstep(w, w * 5.0, lateral)) * 0.45;
                float3 col = lerp(_Color.rgb, 1.0, core);
                return float4(col, saturate((core + halo) * inside * (1.0 - age * age) * _Color.a) * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
