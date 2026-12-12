Shader "Bliss/Particle"
{
    Properties
    {
        _DstBlend ("Dst blend", Float) = 10
        _Soft ("Edge softness", Float) = 1.5
        _Boost ("Brightness boost", Float) = 1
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
            #include "UnityCG.cginc"

            float _Soft, _Boost;

            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv * 2.0 - 1.0;
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float a = saturate(1.0 - dot(i.uv, i.uv));
                a = pow(a, _Soft) * i.color.a;
                return float4(i.color.rgb * _Boost * a, a);
            }
            ENDCG
        }
    }
}
