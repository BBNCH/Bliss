#include "UnityCG.cginc"

float4x4 _BlissVP, _BlissView;
float4 _BlissScreen;
float _BlissHasDepth, _BlissDepthFlip;
UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

float4 _Color;
float _Age, _Life, _Foot, _Tall;

float EyeDepth (float3 world) { return -mul(_BlissView, float4(world, 1.0)).z; }

float PixelSize (float eye) { return 2.0 * eye * _BlissScreen.w / length(_BlissVP[1].xyz); }

float Room (float2 pixel, float eye)
{
    if (_BlissHasDepth < 0.5) return 100.0;
    float2 uv = pixel * _BlissScreen.zw;
    if (_BlissDepthFlip > 0.5) uv.y = 1.0 - uv.y;
    return LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv, 0.0, 0.0))) - eye;
}

float Hash (float3 p)
{
    p = frac(p * 0.3183 + 0.1);
    p *= 17.0;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float Noise (float3 p)
{
    float3 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(lerp(Hash(i), Hash(i + float3(1, 0, 0)), f.x), lerp(Hash(i + float3(0, 1, 0)), Hash(i + float3(1, 1, 0)), f.x), f.y),
                lerp(lerp(Hash(i + float3(0, 0, 1)), Hash(i + float3(1, 0, 1)), f.x), lerp(Hash(i + float3(0, 1, 1)), Hash(i + 1.0), f.x), f.y), f.z);
}
