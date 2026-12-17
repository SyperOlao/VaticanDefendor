// Jagged radial cracks plus a broken inner ring, for a horizontal plane on the floor (1-particle
// layer, Mesh render mode). They snap outward, glow hot, cool to dark, then fade.
// The particle angle (Custom1.x) is the random seed.
Shader "SquigglyFish/FX/GroundCracks"
{
    Properties
    {
        _Hot ("Hot", Color) = (1, 0.75, 0.3, 1)
        _Cold ("Cold", Color) = (0.04, 0.035, 0.03, 1)
        _Count ("Count", Float) = 11
        _Width ("Width", Float) = 0.04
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
            #include "FxCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _Hot, _Cold;
            float _Count, _Width;
            CBUFFER_END

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x, seed = floor(i.ageAngle.y * 10.0);
                float2 p = i.uvDepth.xy * 2.0 - 1.0;
                float r = length(p);
                float left = 1.0 - saturate(age * 7.0);
                float reach = 1.0 - left * left; // cracks shoot out in the first frames
                float n = (atan2(p.y, p.x) / FX_TAU + 0.5) * _Count;
                float id = floor(n);
                float h1 = fx_hash(float2(id, 3.0 + seed));
                float h2 = fx_hash(float2(id, 11.0 + seed));
                float wobble = (fx_noise(float2(r * 9.0, id * 5.0 + seed)) - 0.5) * 0.7 * smoothstep(0.0, 0.3, r);
                float lateral = abs(frac(n) - 0.5 + wobble) * FX_TAU / _Count * r;
                float len = lerp(0.45, 0.95, h1) * reach;
                float w = _Width * (1.0 - r / max(len, 0.001)) * lerp(0.6, 1.2, h2);
                float crack = (1.0 - smoothstep(w * 0.6, w, lateral)) * step(r, len) * step(0.15, h2);
                float rr = 0.3 + (fx_noise(p * 4.0 + seed) - 0.5) * 0.14;
                float ring = (1.0 - smoothstep(_Width * 0.25, _Width * 0.45, abs(r - rr))) * step(0.42, fx_noise(p * 3.0 + seed + 20.0)) * step(0.3, reach);
                float core = 1.0 - smoothstep(0.02, 0.05, r);
                float3 col = lerp(_Hot.rgb, _Cold.rgb, smoothstep(0.05, 0.45, age));
                return float4(col, saturate(max(max(crack, ring), core)) * (1.0 - smoothstep(0.6, 1.0, age)));
            }
            ENDHLSL
        }
    }
}
