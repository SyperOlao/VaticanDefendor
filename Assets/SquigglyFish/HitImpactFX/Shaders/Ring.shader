// Camera-facing expanding shockwave ring for a 1-particle layer (Billboard render mode).
Shader "SquigglyFish/FX/Ring"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.6, 0.25, 1)
        _Thickness ("Thickness", Float) = 0.12
        _StartRadius ("Start Radius", Float) = 0.15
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
            float _Thickness, _StartRadius;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x;
                float r = length(i.uvDepth.xy * 2.0 - 1.0);
                float left = 1.0 - age;
                float grow = 1.0 - left * left * left; // fast start, slow finish
                float radius = lerp(_StartRadius, 0.95, grow);
                float w = _Thickness * left + 0.01;
                float ring = 1.0 - smoothstep(0.0, w, abs(r - radius));
                return float4(_Color.rgb, saturate(ring * left * _Color.a) * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
