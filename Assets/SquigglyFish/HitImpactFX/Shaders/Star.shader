// Hard-edged, camera-facing star burst (1-particle layer, Billboard render mode). Pops to full
// size in the first frames, then its points thin to needles and vanish. Opaque banded colours.
Shader "SquigglyFish/FX/Star"
{
    Properties
    {
        _Core ("Core", Color) = (1, 1, 0.93, 1)
        _Body ("Body", Color) = (1, 0.82, 0.2, 1)
        _Rim ("Rim", Color) = (1, 0.45, 0.05, 1)
        _Points ("Points (a short point sits between each pair)", Float) = 5
        _ShortPoints ("Short Points (length, 0 = none)", Float) = 0.62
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
            float4 _Core, _Body, _Rim;
            float _Points, _ShortPoints;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x;
                float2 p = i.uvDepth.xy * 2.0 - 1.0;
                float r = length(p);
                float a = atan2(p.y, p.x);
                float pop = 1.0 - pow(abs(1.0 - saturate(age * 9.0)), 3.0);
                float thin = smoothstep(0.1, 1.0, age);
                float n = a / FX_TAU * _Points * 2.0;
                float t = abs(frac(n + 0.5) - 0.5) * 2.0; // 0 on a tip, 1 in the valley between tips
                float tip = lerp(1.0, _ShortPoints, fx_mod(floor(n + 0.5), 2.0));
                float valley = lerp(0.5, 0.02, thin * thin);
                float radius = lerp(0.65, 1.0, pop) * 0.98 / (1.0 / tip + (1.0 / valley - 1.0 / tip) * t); // straight-ish spikes
                float d = r / max(radius, 0.0001);
                float aa = fwidth(d) * 1.5;
                float3 col = lerp(_Core.rgb, _Body.rgb, smoothstep(0.5 - aa, 0.5, d));
                col = lerp(col, _Rim.rgb, smoothstep(0.8 - aa, 0.8, d));
                col = lerp(_Core.rgb, col, smoothstep(0.04, 0.12, age)); // first frames: solid hot flash
                return float4(col, (1.0 - smoothstep(1.0 - aa, 1.0, d)) * (1.0 - smoothstep(0.8, 1.0, age)) * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
