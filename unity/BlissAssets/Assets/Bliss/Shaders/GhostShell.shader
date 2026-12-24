Shader "Bliss/GhostShell"
{
    Properties
    {
        _MainTex ("Shape", 2D) = "black" {}
        _Color ("Color", Color) = (0.6, 0.8, 1, 1)
        _Age ("Age in seconds", Float) = 0
        _Life ("Life in seconds", Float) = 4
        _Foot ("Lowest point", Float) = 0
        _Tall ("Height", Float) = 1.8
        _Glow ("Glow around the line", Float) = 0.45
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" }

        Pass
        {
            Name "SHAPE"
            // Skipped by the game
            Tags { "LightMode" = "BlissGhost" }
            Blend Off
            ZWrite On ZTest LEqual Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Ghost.cginc"

            struct v2f { float4 pos : SV_POSITION; float4 world : TEXCOORD0; };

            v2f vert (float4 vertex : POSITION)
            {
                v2f o;
                o.world.xyz = mul(unity_ObjectToWorld, vertex).xyz;
                o.world.w = EyeDepth(o.world.xyz);
                o.pos = mul(_BlissVP, float4(o.world.xyz, 1.0));
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float top = saturate((i.world.y - _Foot) / _Tall);
                float age = saturate(_Age / _Life + (top - 0.5) * 0.25);
                float hole = Noise(i.world.xyz * 8.0 - float3(0, _Age * 0.5, 0)) - smoothstep(0.35, 1.1, age) * 1.2 + 0.1;
                float left = smoothstep(0.0, 0.12, hole) * saturate(_Age * 8.0) * (1.0 + 0.5 * exp(-_Age * 6.0));
                float eye = i.world.w;
                return float4(1.0, eye, left * saturate(Room(i.pos.xy, eye) * 30.0 + 1.5), 1.0);
            }
            ENDCG
        }

        Pass
        {
            Name "LINE"
            Tags { "LightMode" = "BlissGhost" }
            Blend One OneMinusSrcAlpha
            ZWrite Off ZTest Always Cull Off

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize, _Color;
            float _BlissGhostLine, _Glow;

            float4 Shape (float2 uv) { return tex2Dlod(_MainTex, float4(uv, 0.0, 0.0)); }

            float4 frag (v2f_img i) : SV_Target
            {
                float4 own = Shape(i.uv);
                float2 px = _MainTex_TexelSize.xy * _BlissGhostLine;
                float all = 0.0, within = 0.0, lit = 0.0, jump = 0.0, near = 0.0;

                [unroll] for (int y = -2; y <= 2; y++)
                    [unroll] for (int x = -2; x <= 2; x++)
                    {
                        float w = exp(-0.42 * (x * x + y * y));
                        float4 t = Shape(i.uv + float2(x, y) * px);
                        all += w;
                        within += w * t.r;
                        lit += w * t.b;
                        jump += w * t.r * saturate(abs(t.g / max(t.r, 0.01) - own.g) / (0.09 + own.g * 0.01) - 1.0);
                    }
                [unroll] for (int k = 0; k < 16; k++)
                {
                    float2 way;
                    sincos((k + 0.5) * 6.2831853 / 16.0, way.y, way.x);
                    near += Shape(i.uv + way * px * ((k & 1) == 1 ? 6.0 : 3.0)).b;
                }

                bool inside = own.r > 0.5;
                float full = within / all, left = lit / max(within, 0.001);
                float rim = smoothstep(0.3, 0.8, 4.0 * full * (1.0 - full)) * left * 0.9;
                float arms = inside ? smoothstep(0.05, 0.4, jump / all) * 0.4 * left : 0.0;
                float glow = inside ? 0.0 : near / 16.0 * _Glow;
                float a = saturate(max(rim, arms) + glow);
                return float4(lerp(_Color.rgb, 1.0, 0.15 * saturate(rim)) * a, a);
            }
            ENDCG
        }
    }
    Fallback Off
}
