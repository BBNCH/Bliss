Shader "Bliss/ModelFx"
{
    Properties
    {
        _Color ("Color and opacity", Color) = (1, 1, 1, 1)
        _MainTex ("Color", 2D) = "white" {}
        _Mask1 ("Mask 1", 2D) = "white" {}
        _Mask2 ("Mask 2", 2D) = "white" {}
        _Mask3 ("Mask 3", 2D) = "white" {}
        _Pan12 ("Mask 1 pan (XY) mask 2 pan (ZW)", Vector) = (0, 0, 0, 0)
        _Pan3 ("Mask 3 pan (XY) color scroll (ZW)", Vector) = (0, 0, 0, 0)
        _Boost ("Brightness", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Blend", Float) = 10
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend One [_DstBlend]
        ZWrite Off
        Cull [_Cull]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex, _Mask1, _Mask2, _Mask3;
            float4 _MainTex_ST, _Mask1_ST, _Mask2_ST, _Mask3_ST, _Pan12, _Pan3;
            fixed4 _Color;
            half _Boost;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float t = _Time.y;
                half4 c = tex2D(_MainTex, TRANSFORM_TEX(i.uv, _MainTex) + _Pan3.zw * t) * _Color;
                c.a *= tex2D(_Mask1, TRANSFORM_TEX(i.uv, _Mask1) + _Pan12.xy * t).r;
                c.a *= tex2D(_Mask2, TRANSFORM_TEX(i.uv, _Mask2) + _Pan12.zw * t).r;
                c.a *= tex2D(_Mask3, TRANSFORM_TEX(i.uv, _Mask3) + _Pan3.xy * t).r;
                return half4(c.rgb * _Boost * c.a, c.a);
            }
            ENDCG
        }
    }
}
