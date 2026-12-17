// Stylized dust / smoke puff: camera-facing blob with a lumpy edge, three flat tones (lit from
// above) that erodes away with age. Many-particle layer, Billboard render mode; give the particles
// a random angle (Custom1.x), it is used as a per-puff seed (the quad stays upright).
Shader "SquigglyFish/FX/Puff"
{
    Properties
    {
        _Light ("Light", Color) = (0.78, 0.7, 0.58, 1)
        _Dark ("Dark", Color) = (0.36, 0.3, 0.25, 1)
        _Opacity ("Opacity", Float) = 0.9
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
            float _Opacity;
            float _SoftFade, _SoftDistance;
            CBUFFER_END

            FxVaryings vert(FxAttributes v)
            {
                FX_VERT_BEGIN(v, o)
                float left = 1.0 - v.uvAgeSize.z;
                FxFinish(v, FxBillboard(v, 0.0, lerp(0.45, 1.0, 1.0 - left * left * left)), o); // grows, stays upright
                return o;
            }

            float4 frag(FxVaryings i) : SV_Target
            {
                FX_FRAG_BEGIN(i)
                float age = i.ageAngle.x, seed = i.ageAngle.y * 13.0;
                float2 p = float2(i.uvDepth.x * 2.0 - 1.0, 1.0 - i.uvDepth.y * 2.0);
                float n = fx_fbm(p * 1.8 + seed);
                float body = 1.0 - length(p) + (n - 0.5) * 0.7;
                float cut = lerp(0.12, 0.8, age * age); // erosion threshold climbs until nothing is left
                float lit = p.y * 0.5 + (n - 0.5) * 1.2 + 0.25;
                float3 col = lerp(_Dark.rgb, lerp(_Dark.rgb, _Light.rgb, 0.55), step(-0.1, lit));
                col = lerp(col, _Light.rgb, step(0.35, lit));
                return float4(col, smoothstep(cut, cut + 0.05, body) * _Opacity * (1.0 - smoothstep(0.75, 1.0, age)) * FxSoft(i, _SoftDistance));
            }
            ENDHLSL
        }
    }
}
