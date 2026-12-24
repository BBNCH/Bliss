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

        CGINCLUDE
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
        float4 _MoonAt, _MoonTint;
        float4 _GameFog;
        float4 _Density;
        float4 _Mist, _MistColor;
        Texture2DArray<float4> _Floors;
        Texture2DArray<float> _FloorsFlat;
        SamplerState sampler_linear_repeat;
        Texture2D<float2> _MistTex;
        sampler2D _BlissFlakes;
        float _BlissFlakesOn;

        float Luma(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

        float Peak(float3 c) { return max(c.r, max(c.g, c.b)); }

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

        #define MIST_STEPS 16
        #define MIST_FAR 480.0
        static const float3 CellsPerMeter = float3(2.0, 0.5, 0.125);
        static const float3 FloorSoft = float3(0.15, 0.5, 2.0);

        float OverFloor(float4 floors, float y, float soft)
        {
            float4 up = y - (floors * 1023.984375 - 512.0);
            float4 d = exp(-max(up, 0.0) * _Mist.y) * saturate(up / soft + 1.0);
            return max(max(d.x, d.y), max(d.z, d.w));
        }

        float MistAt(float3 p, float dither)
        {
            float2 o = abs(p.xz - _CamPos.xz);
            float r = max(o.x, o.y) * dither;
            int s = r < 28.0 ? 0 : r < 112.0 ? 1 : 2;
            float2 g = p.xz * CellsPerMeter[s] - 0.5;
            float2 b = floor(g);
            float2 f = g - b;
            int2 a = int2(b) & 127;
            float soft = FloorSoft[s];
            float d;
            [branch] if (_FloorsFlat.Load(int4(a, s, 0)) > 0.5)
                d = OverFloor(_Floors.SampleLevel(sampler_linear_repeat, float3((g + 0.5) / 128.0, s), 0), p.y, soft);
            else
            {
                int2 c = (a + 1) & 127;
                float4 e = float4(
                    OverFloor(_Floors.Load(int4(a.x, a.y, s, 0)), p.y, soft), OverFloor(_Floors.Load(int4(c.x, a.y, s, 0)), p.y, soft),
                    OverFloor(_Floors.Load(int4(a.x, c.y, s, 0)), p.y, soft), OverFloor(_Floors.Load(int4(c.x, c.y, s, 0)), p.y, soft));
                d = lerp(lerp(e.x, e.y, f.x), lerp(e.z, e.w, f.x), f.y);
            }
            return d * saturate((MIST_FAR - 32.0 - r) / 64.0);
        }

        float MistAlong(float3 dir, float dist, float2 pixel)
        {
            float t0 = 0.0, t1 = min(dist, MIST_FAR);
            float over = _Mist.x - _CamPos.y;
            if (over < 0.0) { if (dir.y > -1e-4) return 0.0; t0 = over / dir.y; }
            else if (dir.y > 1e-4) t1 = min(t1, over / dir.y);
            if (t1 <= t0) return 0.0;

            float n = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
            float dither = 0.92 + 0.16 * n;
            float len = t1 - t0, curve = saturate(len / 40.0);
            float steps = min(ceil(4.0 + len * 0.4), MIST_STEPS);
            float sum = 0.0, ta = t0, da = MistAt(_CamPos.xyz + dir * t0, dither) + 1e-4;
            [loop] for (float k = 1.0; k <= steps; k++)
            {
                float u = (k < steps ? k + n - 0.5 : k) / steps;
                float tb = t0 + len * lerp(u, u * u, curve);
                float db = MistAt(_CamPos.xyz + dir * tb, dither) + 1e-4;
                float ratio = log(da / db);
                sum += (tb - ta) * (abs(ratio) > 0.01 ? (da - db) / ratio : da);
                ta = tb;
                da = db;
            }
            return sum;
        }

        float MistHere(float2 uv, float3 dir, float dist, float2 pixel)
        {
            uint w, h;
            _MistTex.GetDimensions(w, h);
            float2 g = uv * float2(w, h) - 0.5, f = frac(g);
            int2 a = int2(floor(g)), top = int2(w, h) - 1;
            float2 p = _MistTex.Load(int3(clamp(a, 0, top), 0)), q = _MistTex.Load(int3(clamp(a + int2(1, 0), 0, top), 0));
            float2 r = _MistTex.Load(int3(clamp(a + int2(0, 1), 0, top), 0)), s = _MistTex.Load(int3(clamp(a + 1, 0, top), 0));
            float4 m = float4(p.x, q.x, r.x, s.x);
            float d = min(dist, MIST_FAR);
            float4 off = abs(float4(p.y, q.y, r.y, s.y) - d) / d;
            float4 k = float4((1.0 - f.x) * (1.0 - f.y), f.x * (1.0 - f.y), (1.0 - f.x) * f.y, f.x * f.y) + 0.01;
            k /= 0.02 + off;
            float mist = dot(k, m) / dot(k, 1.0);
            [branch] if (min(min(off.x, off.y), min(off.z, off.w)) > 0.2 && max(max(m.x, m.y), max(m.z, m.w)) * _Mist.z > 0.02)
                mist = MistAlong(dir, dist, pixel);
            return mist;
        }

        float3 Ray(float2 uv)
        {
            float2 ndc = uv * 2.0 - 1.0;
            return normalize(_CamFwd.xyz + _CamRight.xyz * ndc.x * _CamRight.w + _CamUp.xyz * ndc.y * _CamUp.w);
        }

        bool IsSky(float raw) { return Linear01Depth(raw) > 0.9995; }

        float Distance(float raw, float3 dir) { return IsSky(raw) ? 800.0 : LinearEyeDepth(raw) / max(dot(dir, _CamFwd.xyz), 0.2); }

        float GameFog(float raw, float3 dir)
        {
            float dist = LinearEyeDepth(raw) / max(dot(dir, _CamFwd.xyz), 0.2);
            return 1.0 - exp(-_Density.z * dist / (1.0 + max(_Density.x * (_Density.y + dist * dir.y), 0.0)));
        }

        float2 fragMist (v2f_img i) : SV_Target
        {
            float2 uv = i.uv * _UvRect.xy, q = 0.25 * float2(ddx(i.uv.x), ddy(i.uv.y)) * _UvRect.xy;
            float4 raw = float4(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv - q, 0, 0)), SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv + q, 0, 0)),
                SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv.x - q.x, uv.y + q.y, 0, 0)), SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv.x + q.x, uv.y - q.y, 0, 0)));
            bool odd = (int(i.pos.x) + int(i.pos.y)) & 1;
            float d = odd ? max(max(raw.x, raw.y), max(raw.z, raw.w)) : min(min(raw.x, raw.y), min(raw.z, raw.w));
            float3 dir = Ray(i.uv);
            float dist = Distance(d, dir);
            return float2(MistAlong(dir, dist, i.pos.xy), min(dist, MIST_FAR));
        }

        float4 frag (v2f_img i) : SV_Target
        {
            float2 suv = i.uv * _UvRect.xy;
            float4 src = tex2D(_MainTex, float2(suv.x, _FlipSrc > 0.5 ? 1.0 - suv.y : suv.y));
            float3 c = max(src.rgb, 0.0);
            float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, suv);
            bool sky = IsSky(raw);
            float3 dir = Ray(i.uv);
            float horizon = 1.0 - saturate(dir.y);
            horizon *= horizon;
            float dist = Distance(raw, dir);

            float l = Luma(c);
            if (sky && _SkyColor.a > 0.0)
            {
                float3 hue = _SkyColor.rgb / max(Luma(_SkyColor.rgb), 1e-3);
                float3 tinted = min(hue * l, max(c, l.xxx) * 3.0);
                c = lerp(c, tinted, _SkyColor.a);
                c += _SkyColor.rgb * _SkyGlow * lerp(0.35, 1.0, horizon) * _SkyColor.a;
            }

            if (sky && _MoonTint.a > 0.0)
            {
                float disc = 1.0 - smoothstep(0.95, 1.2, length(dir - _MoonAt.xyz) * _MoonAt.w);
                c = lerp(c, _MoonTint.rgb * Peak(c), disc * _MoonTint.a);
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
            if (_GameFog.a > 0.0) c = lerp(c, _GameFog.rgb * Peak(c), GameFog(raw, dir) * _GameFog.a);
            l = Luma(c);

            if (_FogParams.y > 0.0)
            {
                float f = sky ? _FogParams.y * horizon
                              : (1.0 - exp(-max(dist - _FogParams.z, 0.0) * _FogParams.x)) * _FogParams.y;
                float3 fog = _FogColor.rgb / max(Luma(_FogColor.rgb), 1e-3) * max(l, _FogParams.w);
                c = lerp(c, fog, saturate(f));
                l = Luma(c);
            }

            [branch] if (sky && _BlissFlakesOn > 0.5)
            {
                float3 f = tex2Dlod(_BlissFlakes, float4(i.uv, 0, 0)).rgb;
                c = lerp(c, max(src.rgb, 0.0), saturate(1.0 - f.g + f.r));
                l = Luma(c);
            }

            [branch] if (_Mist.z > 0.0)
            {
                float m = 1.0 - exp(-MistHere(i.uv, dir, dist, i.pos.xy) * _Mist.z);
                float3 mist = _MistColor.rgb / max(Luma(_MistColor.rgb), 1e-3) * max(l, _Mist.w);
                c = lerp(c, mist, saturate(m) * _MistColor.a);
            }
            return float4(c, src.a);
        }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 4.0
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragMist
            #pragma target 4.0
            ENDCG
        }
    }
}
