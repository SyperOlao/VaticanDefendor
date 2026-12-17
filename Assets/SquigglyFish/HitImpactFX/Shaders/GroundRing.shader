// Flat shockwave ring for the ground: ragged hot leading edge, soft trail and a brief hot disc
// inside. For a horizontal plane a few cm above the floor (1-particle layer, Mesh render mode).
// No depth fade: it is meant to lie on geometry. The particle angle (Custom1.x) is the random seed.
Shader "SquigglyFish/FX/GroundRing"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.42, 0.08, 1)
        _Hot ("Hot", Color) = (1, 0.95, 0.75, 1)
        _Thickness ("Thickness", Float) = 0.3
        _Ragged ("Ragged", Float) = 0.12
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
            #pragma vertex FxVertMesh
            #pragma fragment frag
            #include "FxCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _Color, _Hot;
            float _Thickness, _Ragged;
            CBUFFER_END

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x, seed = i.ageAngle.y * 7.0;
                float2 p = i.uvDepth.xy * 2.0 - 1.0;
                float r = length(p);
                float left = (1.0 - age) * (1.0 - age);
                left *= left; // (1 - age)^4
                float grow = 1.0 - left;
                float n = fx_fbm(p / max(r, 0.001) * 3.5 + seed);
                float edge = lerp(0.1, 0.9, grow) * (1.0 + (n - 0.5) * _Ragged * 2.0);
                float w = _Thickness * (1.0 - age * 0.6);
                float trail = smoothstep(edge - w, edge, r);
                float ring = (1.0 - smoothstep(0.0, 0.02, r - edge)) * trail * trail;
                float disc = (1.0 - smoothstep(0.0, edge, r)) * left * 0.7;
                float3 col = lerp(_Color.rgb, _Hot.rgb, saturate(ring * ring + disc));
                return float4(col, saturate((ring + disc) * (1.0 - age * age) * _Color.a));
            }
            ENDHLSL
        }
    }
}
