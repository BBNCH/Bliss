sampler2D _LifeTex;
float _LifeOn;

float4 Life(float2 at)
{
    float4 c = tex2Dlod(_LifeTex, float4((at.x * 63.0 + 0.5) / 64.0, 0.25 + 0.5 * at.y, 0.0, 0.0));
    return lerp(float4(1.0, 1.0, 1.0, 1.0), c, _LifeOn);
}
