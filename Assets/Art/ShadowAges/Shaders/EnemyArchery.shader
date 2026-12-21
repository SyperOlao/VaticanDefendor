Shader "VaticanDefendor/Enemy Archery"
{
    Properties
    {
        _BaseColor ("Tint and draw length", Color) = (1,1,1,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        HLSLINCLUDE
        #pragma target 3.5
        #pragma target 4.5 DOTS_INSTANCING_ON
        #pragma multi_compile_instancing
        #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
        CBUFFER_END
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
            half4 Pigment : COLOR;
            float2 Flex : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 Position : SV_POSITION;
            float3 WorldPosition : TEXCOORD0;
            half3 Normal : TEXCOORD1;
            half4 Pigment : COLOR;
            UNITY_VERTEX_OUTPUT_STEREO
        };
        Varyings Vertex(Attributes Input)
        {
            UNITY_SETUP_INSTANCE_ID(Input);
            Varyings Output = (Varyings)0;
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(Output);
            float Draw = max(0, _BaseColor.a - 0.17);
            float3 Position = Input.Position;
            Position.z -= Draw * Input.Flex.x;
            Position.y -= Draw * Input.Flex.y;
            if (Input.Flex.x > 1.5)
            {
                Position.z += Draw;
                Position *= step(0.1, _BaseColor.a);
            }
            Output.WorldPosition = TransformObjectToWorld(Position);
            Output.Position = TransformWorldToHClip(Output.WorldPosition);
            Output.Normal = TransformObjectToWorldNormal(Input.Normal);
            Output.Pigment = half4(Input.Pigment.rgb * _BaseColor.rgb, Input.Pigment.a);
            return Output;
        }
        ENDHLSL
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fog
            half4 Fragment(Varyings Input) : SV_Target
            {
                half3 Normal = normalize(Input.Normal);
                Light Sun = GetMainLight(TransformWorldToShadowCoord(Input.WorldPosition));
                half3 View = GetWorldSpaceNormalizeViewDir(Input.WorldPosition);
                half3 LightColor = Sun.color * Sun.shadowAttenuation;
                half Diffuse = saturate(dot(Normal, Sun.direction));
                half Specular = pow(saturate(dot(Normal, SafeNormalize(View + Sun.direction))), 24);
                half3 Color = Input.Pigment.rgb * (max(SampleSH(Normal), 0.21h) + Diffuse * LightColor);
                Color += LightColor * Specular * 0.35h + Input.Pigment.rgb * Input.Pigment.a * 2.4h;
                return half4(MixFog(Color, ComputeFogFactor(TransformWorldToHClip(Input.WorldPosition).z)), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Depth
            half Depth(Varyings Input) : SV_Target
            {
                return Input.Position.z;
            }
            ENDHLSL
        }
    }
}
