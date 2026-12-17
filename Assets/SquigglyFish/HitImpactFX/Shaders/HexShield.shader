// Hexagon energy shield that takes a hit: flashes in, a ripple runs outward from the centre, jagged
// cracks grow, then the cells drop out in random order. 1-particle layer, Mesh render mode, NOT
// camera facing: the quad lies in the layer's local XY plane, so rotate the effect to aim the shield.
// The particle angle (Custom1.x) is the random seed.
Shader "SquigglyFish/FX/HexShield"
{
    Properties
    {
        _Color ("Color", Color) = (0.15, 0.5, 1, 1)
        _Hot ("Hot", Color) = (0.85, 0.97, 1, 1)
        _Cells ("Cells (hexagons across the shield)", Float) = 8
        _CrackCount ("Crack Count", Float) = 7
        _Fill ("Fill (opacity of an idle cell)", Float) = 0.3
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
            float4 _Color, _Hot;
            float _Cells, _CrackCount, _Fill;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            float jag(float x, float s)
            {
                return lerp(fx_hash(float2(floor(x), s)), fx_hash(float2(floor(x) + 1.0, s)), frac(x)) - 0.5;
            }

            float2 mod2(float2 x, float2 y) { return x - y * floor(x / y); } // GLSL mod()

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x, seed = floor(i.ageAngle.y * 10.0);
                float2 p = float2(i.uvDepth.x * 2.0 - 1.0, 1.0 - i.uvDepth.y * 2.0);
                float appear = 1.0 - pow(1.0 - saturate(age * 12.0), 2.0);
                float r = length(p) / lerp(0.7, 1.0, appear);
                float dome = sqrt(max(1.0 - r * r, 0.0)); // fake curvature: cells squeeze toward the rim

                const float2 hs = float2(1.0, 1.7320508);
                float2 uv = p * _Cells * 0.5 / (0.5 + 0.5 * dome);
                float2 ga = mod2(uv, hs) - hs * 0.5;
                float2 gb = mod2(uv - hs * 0.5, hs) - hs * 0.5;
                float2 g = dot(ga, ga) < dot(gb, gb) ? ga : gb;
                float cell = fx_hash(floor((uv - g) * 2.0 + 0.5) + seed); // rounded: one stable id per cell
                float hd = max(dot(abs(g), hs * 0.5), abs(g).x); // 0 in a cell centre, 0.5 on its edge
                float edge = smoothstep(0.41, 0.45, hd);

                float ripple = (1.0 - smoothstep(0.0, 0.22, abs(r - age * 3.5))) * step(age, 0.4);
                float flash = pow(1.0 - age, 8.0);
                float rim = smoothstep(0.75, 0.94, r);

                float n = (atan2(p.y, p.x) / FX_TAU + 0.5) * _CrackCount;
                float s = floor(n) * 13.0 + seed;
                float len = lerp(0.5, 1.0, fx_hash(float2(s, 5.0))) * smoothstep(0.08, 0.3, age);
                float bend = (jag(r * 7.0, s) * 0.6 + jag(r * 19.0, s + 3.0) * 0.25) * smoothstep(0.0, 0.2, r);
                float lateral = abs(frac(n) - 0.5 + bend) * FX_TAU / _CrackCount * r;
                float cw = 0.035 * (1.0 - r / max(len, 0.001));
                float crack = (1.0 - smoothstep(cw * 0.5, cw, lateral)) * step(r, len) * step(0.2, fx_hash(float2(s, 9.0)));

                float shatter = smoothstep(0.5, 0.95, age);
                float alive = step(shatter * 1.15, cell + 0.05) * (1.0 - smoothstep(0.93, 0.95, r));
                float body = clamp(_Fill + 0.2 * step(0.75, cell) + 0.5 * rim + 0.6 * ripple + flash, 0.0, 0.92);
                float bright = max(max(edge * (0.55 + 0.45 * ripple), crack), max(ripple * 0.6, flash));
                float3 col = lerp(_Color.rgb, _Hot.rgb, saturate(bright));
                return float4(col, max(body, max(edge, crack)) * alive * (1.0 - smoothstep(0.88, 1.0, age)) * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
