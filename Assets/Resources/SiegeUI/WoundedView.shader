Shader "VaticanDefendor/WoundedView"
{
    Properties
    {
        [PerRendererData] _MainTex ("Battle", 2D) = "white" {}
        _Severity ("Injury", Range(0,1)) = 0
        _Hit ("Hit", Range(0,1)) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                half _Severity;
                half _Hit;
            CBUFFER_END

            struct Vertex { float3 position : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Data { float4 position : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };

            Data Vert(Vertex v)
            {
                Data o;
                o.position = TransformObjectToHClip(v.position);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            half4 Frag(Data i) : SV_Target
            {
                half4 scene = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv) * i.color;
                half grey = dot(scene.rgb, half3(0.213h, 0.715h, 0.072h));
                half red = saturate((scene.r - max(scene.g, scene.b)) * 5);
                scene.rgb = lerp(scene.rgb, grey.xxx, _Severity * (0.95h - red * 0.6h));
                half2 d = abs(i.uv * 2 - 1);
                half border = smoothstep(0.22h, 1.15h, dot(d * d, d * d));
                half strength = saturate(_Severity * (0.07h + border * 0.70h) + _Hit * border * 0.52h);
                scene.rgb = lerp(scene.rgb, half3(0.30h, 0.008h, 0.011h) * (0.55h + grey), strength);
                return scene;
            }
            ENDHLSL
        }
    }
}
