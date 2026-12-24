Shader "Bliss/GhostDust"
{
    Properties
    {
        _MainTex ("Finished dust", 2D) = "black" {}
        _Color ("Color", Color) = (0.6, 0.8, 1, 1)
        _Age ("Age in seconds", Float) = 0
        _Life ("Life in seconds", Float) = 4
        _Foot ("Lowest point", Float) = 0
        _Tall ("Height", Float) = 1.8
        _Middle ("Middle of the body", Vector) = (0, 0, 0, 0)
        _Amount ("Amount", Float) = 1
        _Size ("Size", Float) = 1
        _Edge ("Only what breaks off the outline", Float) = 0
        _Puff ("Puff size", Float) = 0.16
        _Spread ("How far puffs stand out", Float) = 0.18
        _Mist ("Mist", Float) = 1.1
        _MistAlpha ("Mist strength", Float) = 0.2
        _Haze ("Least mist in the gaps", Float) = 0.15
        _Grains ("Grains", Float) = 0.03
        _GrainAlpha ("Grain strength", Float) = 0.7
        _Cover ("Strongest cover", Float) = 0.8
        _Curve ("How soon thin dust shows", Float) = 3.5
        _Seed ("Seed", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" }

        Pass
        {
            Name "DUST"
            // Skipped by the game
            Tags { "LightMode" = "BlissGhost" }
            Blend One OneMinusSrcAlpha
            ZWrite Off ZTest Always Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma geometry geom
            #pragma fragment frag
            #pragma target 4.0
            #include "Ghost.cginc"

            #define MOST 8

            float4 _Middle;
            float _Amount, _Size, _Edge, _Puff, _Spread, _Mist, _MistAlpha, _Haze, _Grains, _GrainAlpha, _Seed;

            struct v2g { float3 world : TEXCOORD0; };
            struct g2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; float4 color : COLOR; };

            v2g vert (float4 vertex : POSITION)
            {
                v2g o;
                o.world = mul(unity_ObjectToWorld, vertex).xyz;
                return o;
            }

            float4 Random (uint a, uint b)
            {
                uint4 v = uint4(a, b, (uint)_Seed, a ^ (b << 16)) * 1664525u + 1013904223u;
                v.x += v.y * v.w; v.y += v.z * v.x; v.z += v.x * v.y; v.w += v.y * v.z;
                v ^= v >> 16;
                v.x += v.y * v.w; v.y += v.z * v.x; v.z += v.x * v.y; v.w += v.y * v.z;
                return (v >> 8) / 16777216.0;
            }

            [maxvertexcount(MOST * 4)]
            void geom (triangle v2g t[3], uint id : SV_PrimitiveID, inout TriangleStream<g2f> stream)
            {
                float3 a = t[0].world, ab = t[1].world - a, ac = t[2].world - a;
                float3 n = cross(ab, ac);
                float area = length(n) * 0.5;
                n /= max(area * 2.0, 1e-9);

                float3 look = _Middle.xyz - _WorldSpaceCameraPos;
                float away = max(length(look), 0.1);
                look /= away;
                float pixel = PixelSize(away);

                float grain = max(0.0065 * _Size, pixel * 1.2), puff = max(_Puff * _Size, pixel * 3.0);
                float4 r = Random(id, 0);
                int puffs = (int)(area * _Amount * _Mist / (puff * puff) + r.x);
                int grains = (int)(area * _Amount * _Grains / (grain * grain) + r.y);
                if (_Edge > 0.5)
                {
                    puffs = 0;
                    if (abs(dot(n, look)) > 0.3) return;
                    grains = (int)(area * _Amount * _Grains * 2.0 / (grain * grain) + r.y);
                }
                int count = min(MOST, puffs + grains);

                float age = _Age / _Life;
                float3 right = _BlissView[0].xyz, up = _BlissView[1].xyz;

                for (int k = 0; k < count; k++)
                {
                    bool soft = k < puffs;
                    float4 p = Random(id, k * 2 + 1), q = Random(id, k * 2 + 2);
                    float s = sqrt(p.x);
                    float3 at = a + ab * (s * (1.0 - p.y)) + ac * (s * p.y) + n * (soft ? q.y * _Spread - 0.02 : q.y * q.y * 0.08 - 0.01);

                    float top = saturate((at.y - _Foot) / _Tall);
                    float leave = 0.3 + 0.44 * (0.55 * p.z + 0.45 * (1.0 - top));
                    float gone = saturate((age - leave) / 0.26);
                    if (gone >= 1.0) continue;
                    float fade = saturate(_Age * 8.0) * (1.0 - gone * gone);
                    if (_Edge > 0.5) fade *= saturate(gone * 8.0);

                    float3 flat = at - _Middle.xyz;
                    flat -= look * dot(flat, look);
                    float wisp = Noise(flat / max(0.16, pixel * 9.0) + float3(17.0, 31.0 - _Age * 0.5, 53.0 + _Age * 0.3));
                    fade *= soft ? lerp(_Haze, 1.0, smoothstep(0.25, 0.7, wisp)) : 0.3 + 0.7 * smoothstep(0.25, 0.6, wisp);

                    float3 swirl = sin(at.yzx * 4.0 + _Age * float3(0.9, 0.7, 1.1) + q.xyz * 3.0);
                    at += swirl * (0.01 + 0.03 * age + 0.16 * gone * (0.4 + q.x));
                    at.y += gone * (0.1 + 0.45 * gone) * (0.5 + p.w);

                    float eye = EyeDepth(at);
                    float wide = soft ? puff * (0.65 + 0.7 * q.z + 0.6 * gone) : max(lerp(0.0045, 0.0085, q.z) * _Size, pixel * 1.2);
                    fade *= saturate((eye - 0.15) * 3.0) * (soft ? _MistAlpha : _GrainAlpha * (0.5 + 0.5 * q.w));
                    if (fade < 0.004) continue;

                    g2f o;
                    o.color.rgb = soft ? lerp(_Color.rgb, 1.0, 0.2) * 0.9 : lerp(_Color.rgb, 1.0, 0.7 * p.w * p.w) * 1.3;
                    o.color.a = fade;
                    for (int c = 0; c < 4; c++)
                    {
                        float2 uv = float2(c & 1, c >> 1) * 2.0 - 1.0;
                        o.uv = float4(uv, eye, soft ? 0.12 : 0.03);
                        o.pos = mul(_BlissVP, float4(at + (right * uv.x + up * uv.y) * wide, 1.0));
                        stream.Append(o);
                    }
                    stream.RestartStrip();
                }
            }

            float4 frag (g2f i) : SV_Target
            {
                float r = saturate(1.0 - dot(i.uv.xy, i.uv.xy));
                float a = r * r * i.color.a * saturate(Room(i.pos.xy, i.uv.z) / i.uv.w + 0.5);
                return float4(i.color.rgb * a, a);
            }
            ENDCG
        }

        Pass
        {
            Name "OVER"
            Tags { "LightMode" = "BlissGhost" }
            Blend One OneMinusSrcAlpha
            ZWrite Off ZTest Always Cull Off

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _Cover, _Curve, _BlissGhostCover;

            float4 frag (v2f_img i) : SV_Target
            {
                float4 c = tex2D(_MainTex, i.uv);
                return c * (_BlissGhostCover * _Cover * (1.0 - exp(-_Curve * c.a)) / max(c.a, 0.001));
            }
            ENDCG
        }
    }
    Fallback Off
}
