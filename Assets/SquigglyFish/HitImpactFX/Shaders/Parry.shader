// Freeze-frame parry flash (1-particle layer, Billboard render mode). For the first "Hold" fraction
// of its life nothing moves: a hard white four-point glint, a thin sharp ring and a dark backing
// disc that makes the white read on any background. Then the glint snaps shut and the ring shoots outward.
Shader "SquigglyFish/FX/Parry"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Tint ("Tint", Color) = (0.6, 0.8, 1, 1)
        _Hold ("Hold (frozen for this fraction of the lifetime)", Float) = 0.24
        _Backing ("Backing (opacity of the dark disc during the hold)", Float) = 0.55
        [ToggleOff(_SOFT_FADE_OFF)] _SoftFade ("Soft Fade (needs the URP Depth Texture)", Float) = 1
        _SoftDistance ("Soft Distance (metres)", Float) = 0.4
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex FxVertBillboard
            #pragma fragment frag
            #pragma shader_feature_local_fragment _SOFT_FADE_OFF
            #include "FxCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _Color, _Tint;
            float _Hold, _Backing;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            float blade(float2 p, float len, float width) // pointed lens along x; < 1 inside
            {
                return abs(p.y) / max(width * pow(max(1.0 - abs(p.x) / len, 0.0), 1.6), 0.00001);
            }

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x;
                float2 p = i.uvDepth.xy * 2.0 - 1.0;
                float r = length(p);
                float rel = saturate((age - _Hold) / (1.0 - _Hold)); // 0 during the freeze, then 0..1
                float shut = pow(1.0 - rel, 3.0);
                float first = 1.0 - smoothstep(0.06, 0.13, age); // first 2-3 frames: fatter and fully white

                float w = (0.075 + 0.05 * first) * shut;
                float2 d45 = float2(p.x + p.y, p.x - p.y) * 0.7071;
                float d = min(min(blade(p, 1.0, w), blade(p.yx, 0.62, w * 0.9)), min(blade(d45, 0.36, w * 0.7), blade(d45.yx, 0.36, w * 0.7)));
                d = min(d, r / max((0.13 + 0.25 * first) * shut, 0.00001));
                float aa = min(fwidth(d) * 1.5, 0.5); // clamped: d jumps at the blade tips
                float glint = 1.0 - smoothstep(1.0 - aa, 1.0, d);

                float ringR = lerp(0.3, 0.64, 1.0 - pow(1.0 - rel, 4.0));
                float ringW = 0.014 * (1.0 - rel);
                float ring = (1.0 - smoothstep(ringW, ringW + fwidth(r) * 1.5, abs(r - ringR))) * step(0.001, ringW);

                float dark = _Backing * (1.0 - smoothstep(0.4, 0.8, r)) * (1.0 - smoothstep(0.0, 0.25, rel));
                float white = max(glint, ring);
                float3 col = lerp(float3(0.0, 0.01, 0.04), lerp(_Color.rgb, _Tint.rgb, smoothstep(0.55, 0.9, d) * glint * (1.0 - first)), white);
                return float4(col, max(white, dark) * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
