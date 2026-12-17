// Shared helpers for every SquigglyFish effect shader (URP, particles only).
//
// Every layer's Particle System Renderer must send these custom vertex streams, in this order:
//   Position, UV, AgePercent, Size.x, Custom1.xyzw, Center, Speed, Velocity
// which Unity packs as:
//   TEXCOORD0 = uv.xy, age (0..1), size (Start Size)
//   TEXCOORD1 = Custom Data 1: x = the particle angle in radians, yz = the quad's width and height
//               as a fraction of Start Size (so a random Start Size keeps the quad's shape)
//   TEXCOORD2 = center.xyz, speed (unused, fills the slot)
//   TEXCOORD3 = velocity.xyz
// Camera-facing layers use the Billboard render mode; the shader rebuilds the quad from
// Center + Size so it controls the rotation itself. Flat layers and debris use the Mesh render mode.
#ifndef SQUIGGLYFISH_FX_COMMON_INCLUDED
#define SQUIGGLYFISH_FX_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

#define FX_TAU 6.28318530718

struct FxAttributes
{
    float4 positionOS : POSITION;
    float4 uvAgeSize   : TEXCOORD0;
    float4 angleQuad   : TEXCOORD1;
    float4 centerSpeed : TEXCOORD2;
    float3 velocity    : TEXCOORD3;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct FxVaryings
{
    float4 positionCS : SV_POSITION;
    float3 uvDepth : TEXCOORD0;                  // uv with (0,0) at the top-left, eye depth
    nointerpolation float2 ageAngle : TEXCOORD1; // age 0..1, angle in radians
    UNITY_VERTEX_OUTPUT_STEREO
};

#define FX_VERT_BEGIN(v, o) FxVaryings o = (FxVaryings)0; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
#define FX_FRAG_BEGIN(i) UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

// GLSL mod(): the result has the sign of y (HLSL fmod does not for negative x).
float fx_mod(float x, float y) { return x - y * floor(x / y); }

float fx_hash(float2 p)
{
    float3 q = frac(float3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

float fx_noise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(fx_hash(i), fx_hash(i + float2(1.0, 0.0)), f.x),
                lerp(fx_hash(i + float2(0.0, 1.0)), fx_hash(i + float2(1.0, 1.0)), f.x), f.y);
}

float fx_fbm(float2 p)
{
    return fx_noise(p) * 0.5 + fx_noise(p * 2.03 + 17.0) * 0.3 + fx_noise(p * 4.1 + 43.0) * 0.2;
}

// The quad corner in metres, x right and y up, before any rotation.
float2 FxCorner(FxAttributes v) { return (v.uvAgeSize.xy - 0.5) * v.uvAgeSize.w * v.angleQuad.yz; }

float3 FxCenterVS(FxAttributes v) { return TransformWorldToView(TransformObjectToWorld(v.centerSpeed.xyz)); }

// Camera-facing quad turned clockwise by `angle`; `scale` resizes it around its centre. Returns view space.
float3 FxBillboard(FxAttributes v, float angle, float2 scale)
{
    float2 q = FxCorner(v) * scale;
    float c = cos(angle), s = sin(angle);
    return FxCenterVS(v) + float3(c * q.x + s * q.y, -s * q.x + c * q.y, 0.0);
}

// Camera-facing quad with its Y axis along the on-screen flight direction. Returns view space.
float3 FxAlignVelocity(FxAttributes v, float2 scale)
{
    float2 dir = TransformWorldToViewDir(TransformObjectToWorldDir(v.velocity, false)).xy;
    float2 ay = length(dir) > 1e-5 ? normalize(dir) : float2(0.0, 1.0);
    float2 q = FxCorner(v) * scale;
    return FxCenterVS(v) + float3(float2(ay.y, -ay.x) * q.x + ay * q.y, 0.0);
}

void FxFinish(FxAttributes v, float3 positionVS, inout FxVaryings o)
{
    o.positionCS = TransformWViewToHClip(positionVS);
    o.uvDepth = float3(v.uvAgeSize.x, 1.0 - v.uvAgeSize.y, -positionVS.z);
    o.ageAngle = float2(v.uvAgeSize.z, v.angleQuad.x);
}

// Billboard render mode: face the camera, rotated by the particle angle.
FxVaryings FxVertBillboard(FxAttributes v)
{
    FX_VERT_BEGIN(v, o)
    FxFinish(v, FxBillboard(v, v.angleQuad.x, 1.0), o);
    return o;
}

// Mesh render mode: the mesh stays where the particle system put it.
FxVaryings FxVertMesh(FxAttributes v)
{
    FX_VERT_BEGIN(v, o)
    FxFinish(v, TransformWorldToView(TransformObjectToWorld(v.positionOS.xyz)), o);
    return o;
}

// 0..1 fade where the effect gets close to scene geometry. Needs the URP camera depth texture
// (Depth Texture on, Depth Texture Mode "After Opaques"). Without it the effect still shows, just with
// hard edges; untick "Soft Fade" on the material (keyword _SOFT_FADE_OFF) to skip the depth read.
float FxSoft(FxVaryings i, float softDistance)
{
#if defined(_SOFT_FADE_OFF)
    return 1.0;
#else
    float raw = SampleSceneDepth(GetNormalizedScreenSpaceUV(i.positionCS));
    float scene = unity_OrthoParams.w == 0.0 ? LinearEyeDepth(raw, _ZBufferParams) : LinearDepthToEyeDepth(raw);
    float gap = scene - i.uvDepth.z;
    // This fragment passed the depth test, so real scene depth is never well in front of it. If it is, the
    // camera has no usable depth texture (it reads as "at the camera" on OpenGL/GLES): skip the fade
    // instead of hiding the whole effect.
    if (gap < -0.1) return 1.0;
    return saturate(gap / max(softDistance, 0.001));
#endif
}

#endif
