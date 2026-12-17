Shader "VaticanDefendor/BloodEffects"
{
    Properties
    {
        _IrregularPool ("Irregular blood pool", 2D) = "white" {}
        _SmallPool ("Small blood pool", 2D) = "white" {}
        _BloodHit ("Blood hit sprite sheet", 2D) = "white" {}
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex BloodVertex
            #pragma fragment BloodFragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_IrregularPool); SAMPLER(sampler_IrregularPool);
            TEXTURE2D(_SmallPool); SAMPLER(sampler_SmallPool);
            TEXTURE2D(_BloodHit); SAMPLER(sampler_BloodHit);

            struct Attributes
            {
                float3 Position : POSITION;
                half4 Tint : COLOR;
                float3 Coordinate : TEXCOORD0;
            };

            struct Varyings
            {
                float4 Position : SV_POSITION;
                half4 Tint : COLOR;
                float3 Coordinate : TEXCOORD0;
            };

            Varyings BloodVertex(Attributes Input)
            {
                Varyings Output;
                Output.Position = TransformObjectToHClip(Input.Position);
                Output.Tint = Input.Tint;
                Output.Coordinate = Input.Coordinate;
                return Output;
            }

            half4 BloodFragment(Varyings Input) : SV_Target
            {
                if (Input.Coordinate.z > 2.5)
                {
                    return Input.Tint * SAMPLE_TEXTURE2D(_BloodHit, sampler_BloodHit, Input.Coordinate.xy);
                }
                if (Input.Coordinate.z > 1.5)
                {
                    return Input.Tint * SAMPLE_TEXTURE2D(_SmallPool, sampler_SmallPool, Input.Coordinate.xy);
                }
                if (Input.Coordinate.z > 0.5)
                {
                    return Input.Tint * SAMPLE_TEXTURE2D(_IrregularPool, sampler_IrregularPool, Input.Coordinate.xy);
                }
                return Input.Tint;
            }
            ENDHLSL
        }
    }
}
