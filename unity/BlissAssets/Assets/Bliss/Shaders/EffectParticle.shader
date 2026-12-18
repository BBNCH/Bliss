Shader "Bliss/EffectParticle"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Boost ("Brightness", Float) = 1
        _AddSelf ("Additive amount", Range(0, 1)) = 1
        _AlphaFromRgb ("Alpha from brightness", Range(0, 1)) = 0
        _RgbFromAlpha ("Color from particle only", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Blend One OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            half _Boost, _AddSelf, _AlphaFromRgb, _RgbFromAlpha;

            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                half4 t = tex2D(_MainTex, i.uv);
                t.a = lerp(t.a, max(t.r, max(t.g, t.b)) * t.a, _AlphaFromRgb);
                t.rgb = lerp(t.rgb, half3(1, 1, 1), _RgbFromAlpha);
                half4 c = t * i.color;
                return half4(c.rgb * _Boost * c.a, c.a * (1 - _AddSelf));
            }
            ENDCG
        }
    }
}
