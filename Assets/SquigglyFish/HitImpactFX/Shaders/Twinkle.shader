// Small camera-facing four-point sparkle that blinks in and out (many-particle layer, Billboard
// render mode). The particle angle (Custom1.x) turns it and offsets its blink.
Shader "SquigglyFish/FX/Twinkle"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.9, 0.5, 1)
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
            float4 _Color;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            FxVaryings vert(FxAttributes v)
            {
                FX_VERT_BEGIN(v, o)
                float age = v.uvAgeSize.z, angle = v.angleQuad.x;
                float s = sin(age * PI) * (0.65 + 0.35 * sin(age * 25.0 + angle * 9.0));
                FxFinish(v, FxBillboard(v, angle, max(s, 0.0)), o);
                return o;
            }

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float2 p = i.uvDepth.xy * 2.0 - 1.0;
                float glint = (1.0 - smoothstep(0.0, 0.035, abs(p.x * p.y))) * (1.0 - smoothstep(0.5, 1.0, length(p)));
                float core = 1.0 - smoothstep(0.1, 0.3, length(p));
                return float4(lerp(_Color.rgb, 1.0, core), saturate(glint + core) * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
