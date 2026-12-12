Shader "Bliss/ColorFilter"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Brightness ("Brightness", Float) = 1
        _Saturation ("Saturation", Float) = 1
        _Contrast ("Contrast", Float) = 1
        _Tint ("Tint (luminance 1)", Color) = (1, 1, 1, 1)
        _TintStrength ("Tint strength", Float) = 0
        _UvRect ("Picture area (xy size)", Vector) = (1, 1, 0, 0)
    }
    SubShader
    {
        ZTest Always ZWrite Off Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _Brightness, _Saturation, _Contrast, _TintStrength;
            float4 _Tint, _UvRect;

            float4 frag (v2f_img i) : SV_Target
            {
                float4 src = tex2D(_MainTex, i.uv * _UvRect.xy);
                float3 c = max(src.rgb, 0.0) * _Brightness;
                float l = dot(c, float3(0.2126, 0.7152, 0.0722));
                c = lerp(l.xxx, c, _Saturation);
                c = max((c - 0.18) * _Contrast + 0.18, 0.0);
                c = lerp(c, c * _Tint.rgb, _TintStrength);
                return float4(c, src.a);
            }
            ENDCG
        }
    }
}
