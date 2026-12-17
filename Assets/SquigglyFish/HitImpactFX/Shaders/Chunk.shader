// Flat-shaded three-tone debris chunk for a low-poly mesh (Mesh render mode). Unlit, so it looks
// the same under any lighting; shrinks away at the end of its life. Opaque: it sorts correctly against dust.
Shader "SquigglyFish/FX/Chunk"
{
    Properties
    {
        _Light ("Light", Color) = (0.62, 0.55, 0.47, 1)
        _Mid ("Mid", Color) = (0.36, 0.31, 0.27, 1)
        _Dark ("Dark", Color) = (0.17, 0.14, 0.13, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" "RenderType" = "Opaque" }

        HLSLINCLUDE
        #include "FxCommon.hlsl"

        CBUFFER_START(UnityPerMaterial)
        float4 _Light, _Mid, _Dark;
        CBUFFER_END

        struct ChunkVaryings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        ChunkVaryings vert(FxAttributes v)
        {
            ChunkVaryings o = (ChunkVaryings)0;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            float3 center = v.centerSpeed.xyz;
            float3 position = center + (v.positionOS.xyz - center) * (1.0 - smoothstep(0.75, 1.0, v.uvAgeSize.z));
            o.positionWS = TransformObjectToWorld(position);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            return o;
        }
        ENDHLSL

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            float4 frag(ChunkVaryings i) : SV_Target
            {
                float3 n = normalize(cross(ddx(i.positionWS), ddy(i.positionWS))); // facet normal
                n = dot(n, GetViewForwardDir()) > 0.0 ? -n : n; // make it face the camera
                float d = dot(n, normalize(float3(0.35, 1.0, -0.3)));
                return float4(d > 0.4 ? _Light.rgb : (d > -0.15 ? _Mid.rgb : _Dark.rgb), 1.0);
            }
            ENDHLSL
        }

        Pass // so the chunks are in the camera depth texture when URP uses a depth prepass
        {
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            float4 frag(ChunkVaryings i) : SV_Target { return i.positionCS.z; }
            ENDHLSL
        }
    }
}
