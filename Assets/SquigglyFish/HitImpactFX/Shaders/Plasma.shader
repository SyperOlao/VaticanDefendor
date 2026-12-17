// Plasma burst: camera-facing lumpy blob in three flat colour bands that pops, boils and is eaten
// away by holes (1-particle layer, Billboard render mode). Opaque bands, no glow needed. The
// particle angle (Custom1.x) is the random seed; the quad stays upright.
Shader "SquigglyFish/FX/Plasma"
{
    Properties
    {
        _Core ("Core", Color) = (0.95, 1, 1, 1)
        _Body ("Body", Color) = (0.2, 0.9, 1, 1)
        _Rim ("Rim", Color) = (0.1, 0.4, 1, 1)
        _Lumpiness ("Lumpiness", Float) = 0.45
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
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local_fragment _SOFT_FADE_OFF
            #include "FxCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _Core, _Body, _Rim;
            float _Lumpiness;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            FxVaryings vert(FxAttributes v)
            {
                FX_VERT_BEGIN(v, o)
                FxFinish(v, FxBillboard(v, 0.0, 1.0), o); // stays upright
                return o;
            }

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x, seed = i.ageAngle.y * 5.0;
                float2 p = i.uvDepth.xy * 2.0 - 1.0;
                float r = length(p);
                float2 dir = p / max(r, 0.001);
                float pop = 1.0 - pow(abs(1.0 - saturate(age * 8.0)), 3.0);
                float size = lerp(0.55, 1.0, pop) * (1.0 - 0.3 * smoothstep(0.3, 1.0, age));
                float lobes = fx_noise(dir * 2.3 + seed + age * 1.5) + 0.5 * fx_noise(dir * 5.0 - seed - age * 3.0);
                float radius = size * (0.92 - _Lumpiness + _Lumpiness * lobes / 1.5);
                float d = r / max(radius, 0.001);
                float holes = fx_fbm(p * 3.5 + seed * 3.0 + float2(0.0, age));
                float alive = step(age * 1.25 - 0.2, holes * 0.7 + (1.0 - d) * 0.55);
                float aa = fwidth(d) * 1.5;
                float3 col = lerp(_Core.rgb, _Body.rgb, smoothstep(0.48 - aa, 0.48, d + (holes - 0.5) * 0.25));
                col = lerp(col, _Rim.rgb, smoothstep(0.8 - aa, 0.8, d + (holes - 0.5) * 0.15));
                col = lerp(_Core.rgb, col, smoothstep(0.03, 0.1, age));
                return float4(col, (1.0 - smoothstep(1.0 - aa, 1.0, d)) * alive * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
