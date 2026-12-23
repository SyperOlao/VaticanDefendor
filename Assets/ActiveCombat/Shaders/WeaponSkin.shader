Shader "VaticanDefendor/Weapon Skin"
{
    Properties
    {
        [MainTexture] _BaseMap ("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor ("Tint", Color) = (1,1,1,1)
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal strength", Float) = 1
        _MetallicGlossMap ("Metallic / smoothness", 2D) = "white" {}
        _Smoothness ("Smoothness", Range(0,1)) = 1
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        _OcclusionStrength ("Occlusion strength", Range(0,1)) = 1
        _BladeStart ("Blade base above grip (m)", Float) = 0.18
        _BladeWidth ("Inlay half width (m)", Float) = 0.05
        _WeaponSkin ("Skin RGB and rarity", Vector) = (0,0,0,0)
        [HDR] _EmissionColor ("Forge glint", Color) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        HLSLINCLUDE
        #pragma target 4.5
        #pragma multi_compile_instancing
        #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST, _BaseColor, _WeaponSkin, _EmissionColor;
            float _BumpScale, _Smoothness, _OcclusionStrength, _BladeStart, _BladeWidth;
        CBUFFER_END
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
        TEXTURE2D(_MetallicGlossMap); SAMPLER(sampler_MetallicGlossMap);
        TEXTURE2D(_OcclusionMap); SAMPLER(sampler_OcclusionMap);
        #if defined(UNITY_DOTS_INSTANCING_ENABLED)
            UNITY_DOTS_INSTANCING_START(MaterialPropertyMetadata)
                UNITY_DOTS_INSTANCED_PROP(float4, _BaseColor)
                UNITY_DOTS_INSTANCED_PROP(float4, _WeaponSkin)
                UNITY_DOTS_INSTANCED_PROP(float4, _EmissionColor)
            UNITY_DOTS_INSTANCING_END(MaterialPropertyMetadata)
            #define _BaseColor UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _BaseColor)
            #define _WeaponSkin UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _WeaponSkin)
            #define _EmissionColor UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _EmissionColor)
        #endif

        struct Attributes
        {
            float3 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float4 tangentOS : TANGENT;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            half3 normalWS : TEXCOORD1;
            half4 tangentWS : TEXCOORD2;
            float2 uv : TEXCOORD3;
            float2 blade : TEXCOORD4;
            half fog : TEXCOORD5;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings Vertex(Attributes input)
        {
            UNITY_SETUP_INSTANCE_ID(input);
            Varyings output = (Varyings)0;
            UNITY_TRANSFER_INSTANCE_ID(input, output);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS);
            VertexNormalInputs axes = GetVertexNormalInputs(input.normalOS, input.tangentOS);
            output.positionCS = pos.positionCS;
            output.positionWS = pos.positionWS;
            output.normalWS = axes.normalWS;
            output.tangentWS = half4(axes.tangentWS, input.tangentOS.w * GetOddNegativeScale());
            output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
            output.blade = float2(input.positionOS.x / max(0.001, _BladeWidth), input.positionOS.y - _BladeStart);
            output.fog = ComputeFogFactor(pos.positionCS.z);
            return output;
        }

        half4 Fragment(Varyings input) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            half3 normal = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
            half3 bitangent = cross(input.normalWS, input.tangentWS.xyz) * input.tangentWS.w;
            InputData lighting = (InputData)0;
            lighting.positionCS = input.positionCS;
            lighting.positionWS = input.positionWS;
            lighting.normalWS = normalize(mul(normal, half3x3(input.tangentWS.xyz, bitangent, input.normalWS)));
            lighting.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
            lighting.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
            lighting.bakedGI = SampleSH(lighting.normalWS);
            lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
            lighting.shadowMask = half4(1,1,1,1);
            lighting.vertexLighting = VertexLighting(input.positionWS, lighting.normalWS);

            half4 metal = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, input.uv);
            SurfaceData surface = (SurfaceData)0;
            surface.albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb * _BaseColor.rgb;
            surface.metallic = metal.r;
            surface.smoothness = metal.a * _Smoothness;
            surface.occlusion = lerp(1, SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, input.uv).g, _OcclusionStrength);
            surface.alpha = 1;

            half rim = 1 - saturate(abs(dot(lighting.normalWS, lighting.viewDirectionWS)));
            half4 skin = _WeaponSkin;
            if (skin.w > 0)
            {
                // Inlay follows the mesh in grip space, including during a swing.
                float x = abs(input.blade.x);
                float y = input.blade.y;
                half blade = smoothstep(-0.032, 0.015, y);
                half spine = 1 - smoothstep(0.12, 0.30, x);
                half edge = smoothstep(0.65, 0.95, x);
                half jewel = abs(frac(y * 4.0) - 0.5) * 2 + x;
                half facets = 1 - smoothstep(0.06, 0.19, abs(jewel - 0.83));
                half engraving = skin.w < 1.5 ? spine : facets;
                if (skin.w > 2.5)
                {
                    half feathers = abs(frac(y * 7 - x * 0.64) - 0.5);
                    engraving = max(spine, 1 - smoothstep(0.06, 0.18, feathers));
                }
                half brightness = Luminance(surface.albedo);
                half grain = saturate(0.35h + 1.5h * brightness);
                half3 enamel = skin.rgb * grain;
                half3 trim = lerp(skin.rgb, half3(1, 0.94h, 0.84h), 0.52h);
                half band = 1 - smoothstep(0.01, 0.016, abs(y + 0.065));
                half3 grip = skin.w > 2.5 ? half3(0.42h, 0.025h, 0.012h) : skin.rgb;
                surface.albedo = lerp(surface.albedo, grip * (0.055h + brightness), 0.6h);
                surface.albedo = lerp(surface.albedo, enamel, blade * 0.86h);
                surface.albedo = lerp(surface.albedo, trim, band * 0.85h);
                surface.smoothness = max(surface.smoothness, blade * 0.72h);
                surface.emission = skin.rgb * (0.014h + blade * grain * (0.10h * skin.w + 0.32h * rim));
                surface.emission += skin.rgb * blade * engraving * 0.42h;
                surface.emission += trim * (band * 0.35h + blade * edge * (0.13h * skin.w));
            }
            // The smithy upgrade is independent of the permanent skin.
            surface.emission += _EmissionColor.rgb * (0.14h + 0.9h * rim * rim);
            half4 color = UniversalFragmentPBR(lighting, surface);
            return half4(MixFog(color.rgb, input.fog), 1);
        }

        half4 Depth(Varyings input) : SV_Target { return 0; }
        ENDHLSL
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fog
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Depth
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Depth
            ENDHLSL
        }
    }
}
