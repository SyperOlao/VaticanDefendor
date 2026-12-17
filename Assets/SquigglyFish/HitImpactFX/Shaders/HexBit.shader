// Small hexagon fragment that stays hidden until "Appear At" (fraction of its life), then shows
// and shrinks away (Mesh render mode; faces the layer's local Z axis). Scatter the particles over a
// surface at frame 0 and they read as pieces of it breaking off later.
Shader "SquigglyFish/FX/HexBit"
{
    Properties
    {
        _Color ("Color", Color) = (0.2, 0.6, 1, 1)
        _Edge ("Edge", Color) = (0.85, 0.97, 1, 1)
        _AppearAt ("Appear At (hidden for this fraction of the lifetime)", Float) = 0.45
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
            float4 _Color, _Edge;
            float _AppearAt;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            FxVaryings vert(FxAttributes v)
            {
                FX_VERT_BEGIN(v, o)
                float life = saturate((v.uvAgeSize.z - _AppearAt) / (1.0 - _AppearAt));
                // Shrink the quad around the particle's centre (Godot scales VERTEX.xy; the quad is flat, so it is the same).
                float3 position = lerp(v.centerSpeed.xyz, v.positionOS.xyz, step(0.001, life) * (1.0 - life * life));
                FxFinish(v, TransformWorldToView(TransformObjectToWorld(position)), o);
                return o;
            }

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float2 g = abs(i.uvDepth.xy * 2.0 - 1.0);
                float hd = max(dot(g, float2(0.5, 0.8660254)), g.x);
                float edge = smoothstep(0.62, 0.7, hd);
                return float4(lerp(_Color.rgb, _Edge.rgb, edge), (1.0 - smoothstep(0.84, 0.88, hd)) * lerp(0.55, 1.0, edge) * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
