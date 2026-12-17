// Spark streak: a tall thin quad that faces the camera with its long side along the flight
// direction (Billboard render mode; the shader does the stretch from the Velocity stream).
Shader "SquigglyFish/FX/Spark"
{
    Properties
    {
        _Hot ("Hot", Color) = (1, 0.95, 0.8, 1)
        _Cool ("Cool", Color) = (1, 0.45, 0.1, 1)
        _AppearAt ("Appear At (hidden until this fraction of its life)", Float) = 0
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
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local_fragment _SOFT_FADE_OFF
            #include "FxCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _Hot, _Cool;
            float _AppearAt;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            FxVaryings vert(FxAttributes v)
            {
                FX_VERT_BEGIN(v, o)
                // The streak shortens as it slows.
                FxFinish(v, FxAlignVelocity(v, float2(1.0, lerp(1.0, 0.35, v.uvAgeSize.z))), o);
                return o;
            }

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x;
                float2 p = i.uvDepth.xy * 2.0 - 1.0;
                float m = (1.0 - smoothstep(0.0, 1.0, abs(p.x))) * (1.0 - smoothstep(0.2, 1.0, abs(p.y)));
                float3 col = lerp(_Hot.rgb, _Cool.rgb, smoothstep(0.0, 0.6, age));
                return float4(col, saturate(m * (1.0 - age) * 1.5) * step(_AppearAt, age) * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
