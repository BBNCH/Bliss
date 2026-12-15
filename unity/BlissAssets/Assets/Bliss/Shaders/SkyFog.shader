Shader "Bliss/SkyFog"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _SkyColor ("Sky color (a = strength)", Color) = (0.5, 0.3, 1, 0)
        _SkyGlow ("Sky glow", Float) = 0
        _FogColor ("Fog color", Color) = (0.6, 0.4, 1, 1)
        _FogParams ("Fog: 1/distance, max opacity, start, min brightness", Vector) = (0, 0, 0, 0)
        _UvRect ("Picture area", Vector) = (1, 1, 0, 0)
    }
    SubShader
    {
        ZTest Always ZWrite Off Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            float4 _SkyColor, _FogColor, _FogParams, _UvRect;
            float _SkyGlow, _Night, _FlipSrc;
            float4 _Flash, _FlashDir;
            float4 _CamRight, _CamUp, _CamFwd, _CamPos;
            float4 _Stars;
            float4 _Aurora, _Aurora2;
            float4 _Meteor, _MeteorEnd;
            float4 _Mist, _MistColor;

            float Luma(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

            float Hash31(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float Hash21(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i), b = Hash21(i + float2(1, 0)), c = Hash21(i + float2(0, 1)), d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float Fbm(float2 p)
            {
                float s = 0.0, a = 0.5;
                for (int k = 0; k < 4; k++) { s += a * Noise(p); p *= 2.03; a *= 0.5; }
                return s;
            }

            float3 StarField(float3 dir)
            {
                float3 sp = dir * _Stars.x;
                float3 cell = floor(sp);
                float h = Hash31(cell);
                if (h < 1.0 - _Stars.y) return 0;
                float3 at = float3(Hash31(cell + 11.1), Hash31(cell + 27.3), Hash31(cell + 41.7)) * 0.6 + 0.2;
                float d = length(frac(sp) - at);
                float twinkle = 0.65 + 0.35 * sin(_Time.y * (1.5 + h * 6.0) + h * 97.0);
                float b = exp(-d * d * 90.0) * twinkle * (0.35 + 0.65 * frac(h * 91.7));
                float3 tint = lerp(float3(0.75, 0.85, 1.0), float3(1.0, 0.88, 0.72), frac(h * 53.1));
                return tint * b;
            }

            float3 AuroraAt(float3 dir)
            {
                if (dir.y < 0.02) return 0;
                float2 p = dir.xz / (dir.y + 0.08);
                float t = _Time.y;
                float acc = 0.0;
                for (int k = 0; k < 3; k++)
                {
                    float off = 0.8 + k * 1.6;
                    float wave = sin(p.x * 0.45 + k * 2.1 + t * 0.05) * 0.9 + Fbm(float2(p.x * 0.3 + k * 5.0, t * 0.03)) * 1.8;
                    float d = p.y - off - wave;
                    float band = exp(-d * d * 2.5);
                    float rays = 0.35 + 0.65 * Fbm(float2(p.x * 3.5 + k * 3.0, t * 0.12 + k));
                    acc += band * rays;
                }
                float elev = smoothstep(0.03, 0.2, dir.y) * (1.0 - smoothstep(0.6, 0.95, dir.y));
                float3 col = lerp(_Aurora.rgb, _Aurora2.rgb, saturate(dir.y * 2.2));
                return col * acc * elev;
            }

            float MeteorAt(float3 dir)
            {
                float3 s = normalize(_Meteor.xyz), e = normalize(_MeteorEnd.xyz);
                float t = _Meteor.w;
                float3 head = normalize(lerp(s, e, t));
                float3 tail = normalize(lerp(s, e, max(t - 0.35, 0.0)));
                float3 ab = head - tail;
                float k = saturate(dot(dir - tail, ab) / max(dot(ab, ab), 1e-8));
                float d = length(dir - (tail + ab * k));
                float w = 0.0011 + 0.0009 * k;
                return exp(-(d * d) / (w * w)) * k * k;
            }

            float4 frag (v2f_img i) : SV_Target
            {
                float2 suv = i.uv * _UvRect.xy;
                float4 src = tex2D(_MainTex, float2(suv.x, _FlipSrc > 0.5 ? 1.0 - suv.y : suv.y));
                float3 c = max(src.rgb, 0.0);
                float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, suv);
                float lin01 = Linear01Depth(raw);
                bool sky = lin01 > 0.9995;

                float2 ndc = i.uv * 2.0 - 1.0;
                float3 dir = normalize(_CamFwd.xyz + _CamRight.xyz * ndc.x * _CamRight.w + _CamUp.xyz * ndc.y * _CamUp.w);
                float horizon = 1.0 - saturate(dir.y);
                horizon *= horizon;
                float dist = sky ? 800.0 : LinearEyeDepth(raw) / max(dot(dir, _CamFwd.xyz), 0.2);

                float l = Luma(c);
                if (sky && _SkyColor.a > 0.0)
                {
                    float3 hue = _SkyColor.rgb / max(Luma(_SkyColor.rgb), 1e-3);
                    float3 tinted = min(hue * l, max(c, l.xxx) * 3.0);
                    c = lerp(c, tinted, _SkyColor.a);
                    c += _SkyColor.rgb * _SkyGlow * lerp(0.35, 1.0, horizon) * _SkyColor.a;
                }

                if (sky && _Night > 0.0)
                {
                    float above = smoothstep(0.0, 0.12, dir.y);
                    if (_Stars.z > 0.0) c += StarField(dir) * _Stars.z * _Night * above;
                    if (_Aurora.a > 0.0) c += AuroraAt(dir) * _Aurora.a * _Night;
                    if (_MeteorEnd.w > 0.0) c += float3(1.0, 0.95, 0.85) * MeteorAt(dir) * _MeteorEnd.w * above;
                }

                if (sky && _Flash.a > 0.0)
                {
                    float toward = saturate(dot(dir, _FlashDir.xyz) * 0.5 + 0.5);
                    c += _Flash.rgb * (0.25 + 0.75 * toward * toward * toward) * lerp(0.6, 1.0, horizon);
                }
                l = Luma(c);

                if (_FogParams.y > 0.0)
                {
                    float f = sky ? _FogParams.y * horizon
                                  : (1.0 - exp(-max(dist - _FogParams.z, 0.0) * _FogParams.x)) * _FogParams.y;
                    float3 fog = _FogColor.rgb / max(Luma(_FogColor.rgb), 1e-3) * max(l, _FogParams.w);
                    c = lerp(c, fog, saturate(f));
                    l = Luma(c);
                }

                if (_Mist.z > 0.0)
                {
                    float y0 = _CamPos.y - _Mist.x;
                    float dy = dir.y;
                    float e0 = exp(-clamp(y0 * _Mist.y, -4.0, 40.0));
                    float e1 = exp(-clamp((y0 + dy * dist) * _Mist.y, -4.0, 40.0));
                    float amount = abs(dy) > 1e-3 ? (e0 - e1) / (dy * _Mist.y) : dist * e0;
                    float m = 1.0 - exp(-max(amount, 0.0) * _Mist.z);
                    float3 mist = _MistColor.rgb / max(Luma(_MistColor.rgb), 1e-3) * max(l, _Mist.w);
                    c = lerp(c, mist, saturate(m) * _MistColor.a);
                }
                return float4(c, src.a);
            }
            ENDCG
        }
    }
}
