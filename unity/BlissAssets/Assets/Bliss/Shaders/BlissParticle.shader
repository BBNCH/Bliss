Shader "Bliss/Particle"
{
    Properties
    {
        _DstBlend ("Dst blend", Float) = 10
        _Soft ("Edge softness", Float) = 1.5
        _Boost ("Brightness boost", Float) = 1
        _Shape ("Shape", Float) = 0
        _LifeTex ("Color over life", 2D) = "white" {}
        _LifeOn ("Use color over life", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Blend One [_DstBlend]
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "Life.cginc"

            float _Soft, _Boost, _Shape;

            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float4 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color * Life(v.uv.zw);
                o.uv = v.uv.xy * 2.0 - 1.0;
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float2 uv = i.uv;
                float3 rgb = i.color.rgb;
                float a;
                if (_Shape < 0.5)
                {
                    a = pow(saturate(1.0 - dot(uv, uv)), _Soft);
                }
                else if (_Shape < 1.5)
                {
                    float w = (1.0 - uv.y * uv.y) * 0.45;
                    a = saturate((1.0 - abs(uv.x) / max(w, 1e-3)) * 3.0) * step(abs(uv.y), 1.0);
                    rgb *= (0.8 + 0.2 * uv.y) * (1.0 - 0.3 * saturate(1.0 - abs(uv.x) * 20.0));
                }
                else
                {
                    float r = length(uv * float2(1.35, 0.95) + float2(0.0, 0.08));
                    a = saturate((1.0 - r) * 5.0);
                    rgb *= 1.0 + 0.2 * saturate(1.0 - r * 1.6);
                }
                a *= i.color.a;
                return float4(rgb * _Boost * a, a);
            }
            ENDCG
        }
    }
}
