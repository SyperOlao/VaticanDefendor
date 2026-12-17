// Flat-shaded two-tone diamond shard: a tall thin quad that faces the camera with its long side
// along the flight direction (Billboard render mode; the shader does the stretch from the Velocity
// stream). Shrinks to nothing over its life.
Shader "SquigglyFish/FX/Shard"
{
    Properties
    {
        _Light ("Light", Color) = (1, 0.95, 0.6, 1)
        _Dark ("Dark", Color) = (1, 0.6, 0.1, 1)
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
            float4 _Light, _Dark;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            FxVaryings vert(FxAttributes v)
            {
                FX_VERT_BEGIN(v, o)
                float age = v.uvAgeSize.z;
                FxFinish(v, FxAlignVelocity(v, 1.0 - age * age), o);
                return o;
            }

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float2 p = i.uvDepth.xy * 2.0 - 1.0;
                float d = abs(p.x) + abs(p.y);
                float3 col = lerp(_Light.rgb, _Dark.rgb, step(0.0, p.x));
                return float4(col, (1.0 - smoothstep(1.0 - fwidth(d) * 1.5, 1.0, d)) * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
