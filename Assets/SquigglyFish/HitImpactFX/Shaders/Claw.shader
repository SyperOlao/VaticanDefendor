// Parallel curved claw streaks drawn on one quad (1-particle layer, Mesh render mode, NOT camera
// facing: the quad lies in the layer's local XY plane, so rotate the effect to aim the swipe).
// Each streak whips across left to right, a moment after the previous one, then thins out from
// its tail. The particle angle (Custom1.x) tilts the swipe inside the quad.
Shader "SquigglyFish/FX/Claw"
{
    Properties
    {
        _Core ("Core", Color) = (1, 1, 1, 1)
        _Body ("Body", Color) = (1, 0.25, 0.4, 1)
        _Rim ("Rim", Color) = (0.5, 0.05, 0.3, 1)
        [IntRange] _Streaks ("Streaks", Range(1, 5)) = 3
        _Spacing ("Spacing (gap between streaks, in quad half-widths)", Float) = 0.4
        _Thickness ("Thickness", Float) = 0.16
        _Stagger ("Stagger (delay between streaks, as a fraction of the lifetime)", Float) = 0.12
        _Curve ("Curve (arc radius; bigger = straighter)", Float) = 1.7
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
            #pragma vertex FxVertMesh
            #pragma fragment frag
            #pragma shader_feature_local_fragment _SOFT_FADE_OFF
            #include "FxCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _Core, _Body, _Rim;
            float _Streaks, _Spacing, _Thickness, _Stagger, _Curve;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x, angle = i.ageAngle.y;
                float2 p = float2(i.uvDepth.x * 2.0 - 1.0, 1.0 - i.uvDepth.y * 2.0);
                p = float2(cos(angle) * p.x - sin(angle) * p.y, sin(angle) * p.x + cos(angle) * p.y);
                float2 q = p + float2(0.0, _Curve);
                float rho = length(q);
                float u = 0.5 + atan2(q.x, q.y) / (2.0 * asin(0.9 / _Curve)); // 0..1 along the swipe
                float mid = (_Streaks - 1.0) * 0.5;
                float alpha = 0.0;
                float3 col = _Core.rgb;
                [unroll] for (int k = 0; k < 5; k++) // 5 = the most streaks; the ones past Streaks are switched off below
                {
                    float off = (k - mid) * _Spacing;
                    float t = saturate((age - k * _Stagger) / (1.0 - (_Streaks - 1.0) * _Stagger));
                    float head = clamp(0.3 + t / 0.1, 0.0, 1.3);
                    float tail = smoothstep(0.25, 1.0, t);
                    float uu = (u - 0.5) / (1.0 - 0.14 * abs(k - mid)) + 0.5; // outer streaks are shorter
                    float profile = pow(max(sin(PI * pow(saturate(uu), 0.65)), 0.0), 0.8); // pointed ends, fattest early on
                    float wd = _Thickness * profile * (1.0 - 0.75 * tail) * smoothstep(0.0, 0.3, head - uu) * smoothstep(0.0, 0.25, uu - tail);
                    float d = abs(rho - (_Curve + off)) / max(wd, 0.0001);
                    float aa = fwidth(d) * 1.5;
                    float a = (1.0 - smoothstep(1.0 - aa, 1.0, d)) * step(0.001, t) * step(k + 0.5, _Streaks);
                    float3 c = lerp(_Core.rgb, _Body.rgb, smoothstep(0.42 - aa, 0.42, d));
                    c = lerp(c, _Rim.rgb, smoothstep(0.78 - aa, 0.78, d));
                    c = lerp(_Core.rgb, c, smoothstep(0.05, 0.2, t)); // each streak starts as a white-hot flash
                    if (a > alpha)
                    {
                        alpha = a;
                        col = c;
                    }
                }
                return float4(col, alpha * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
