Shader "VaticanDefendor/Sanctuary"
{
    Properties
    {
        [MainTexture] _BaseMap ("Paint", 2D) = "white" {}
        [MainColor] _BaseColor ("Tint", Color) = (1,1,1,1)
        _Cutoff ("Cutout", Range(0,1)) = 0
        [HideInInspector] _SrcBlend ("Source", Float) = 1
        [HideInInspector] _DstBlend ("Destination", Float) = 0
        [HideInInspector] _ZWrite ("Depth", Float) = 1
        [HideInInspector] _Cull ("Faces", Float) = 0
        _Ornament ("Enamel and glass", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Cull [_Cull]
        HLSLINCLUDE
        #pragma target 3.5
        #pragma target 4.5 DOTS_INSTANCING_ON
        #pragma multi_compile_instancing
        #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float _Cutoff;
            float _Ornament;
        CBUFFER_END
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        #if defined(UNITY_DOTS_INSTANCING_ENABLED)
            UNITY_DOTS_INSTANCING_START(MaterialPropertyMetadata)
                UNITY_DOTS_INSTANCED_PROP(float4, _BaseColor)
            UNITY_DOTS_INSTANCING_END(MaterialPropertyMetadata)
            #define _BaseColor UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _BaseColor)
        #endif

        struct Attributes
        {
            float3 Position : POSITION;
            float3 Normal : NORMAL;
            float2 Coordinates : TEXCOORD0;
            half4 Pigment : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 Position : SV_POSITION;
            float3 WorldPosition : TEXCOORD0;
            half3 Normal : TEXCOORD1;
            float2 Coordinates : TEXCOORD2;
            half Fog : TEXCOORD3;
            half4 Pigment : TEXCOORD4;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings Vertex(Attributes Input)
        {
            UNITY_SETUP_INSTANCE_ID(Input);
            Varyings Output = (Varyings)0;
            UNITY_TRANSFER_INSTANCE_ID(Input, Output);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(Output);
            Output.WorldPosition = TransformObjectToWorld(Input.Position);
            Output.Position = TransformWorldToHClip(Output.WorldPosition);
            Output.Coordinates = TRANSFORM_TEX(Input.Coordinates, _BaseMap);
            Output.Normal = TransformObjectToWorldNormal(Input.Normal);
            Output.Pigment = Input.Pigment;
            Output.Fog = ComputeFogFactor(Output.Position.z);
            return Output;
        }

        half4 Fragment(Varyings Input) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(Input);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(Input);
            half4 Paint = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, Input.Coordinates);
            clip(Paint.a - _Cutoff);
            half3 Pigment = Paint.rgb;
            half3 Glow = 0;
            if (_Ornament > 1.5)
            {
                Pigment = Input.Pigment.rgb;
                Glow = Pigment * Input.Pigment.a * 2.4h;
            }
            else if (_Ornament > 0.5)
            {
                half Band = floor(Input.Coordinates.y * 10);
                half Glass = step(7.5h, Band) * step(Band, 8.5h);
                half Brass = 1 - step(0.5h, abs(Band - 4));
                half Cloth = 1 - step(0.5h, abs(Band - 5));
                Pigment = lerp(Pigment, half3(0.32h, 0.039h, 0.021h) * (Paint.r * 4 + 0.34h), Cloth);
                Pigment = lerp(Pigment, half3(0.82h, 0.42h, 0.083h) * (Paint.r * 1.8h + 0.45h), Brass);
                Glow = half3(1.5h, 0.51h, 0.042h) * Glass;
            }
            InputData Lighting = (InputData)0;
            Lighting.positionCS = Input.Position;
            Lighting.positionWS = Input.WorldPosition;
            Lighting.normalWS = normalize(Input.Normal);
            Lighting.viewDirectionWS = GetWorldSpaceNormalizeViewDir(Input.WorldPosition);
            Lighting.shadowCoord = TransformWorldToShadowCoord(Input.WorldPosition);
            Lighting.bakedGI = SampleSH(Lighting.normalWS);
            Lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(Input.Position);
            Lighting.shadowMask = half4(1, 1, 1, 1);
            Lighting.vertexLighting = VertexLighting(Input.WorldPosition, Lighting.normalWS);
            SurfaceData Surface = (SurfaceData)0;
            Surface.albedo = Pigment * _BaseColor.rgb;
            Surface.alpha = Paint.a * _BaseColor.a;
            Surface.smoothness = 0.22h;
            Surface.occlusion = 1;
            Surface.emission = Glow * _BaseColor.rgb * _BaseColor.a;
            half4 Color = UniversalFragmentPBR(Lighting, Surface);
            Color.rgb = MixFog(Color.rgb, Input.Fog);
            return Color;
        }

        half4 Depth(Varyings Input) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(Input);
            clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, Input.Coordinates).a - _Cutoff);
            return 0;
        }
        ENDHLSL
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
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
            #pragma fragment Shadow
            half4 Shadow(Varyings Input) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, Input.Coordinates).a - _Cutoff);
                return 0;
            }
            ENDHLSL
        }
    }
}
