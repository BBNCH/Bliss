Shader "Bliss/ColorFilter"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _BloomTex ("Bloom", 2D) = "black" {}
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

        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex, _BloomTex;
        float4 _MainTex_TexelSize;
        float _Brightness, _Saturation, _Contrast, _TintStrength, _Bloom, _Vignette, _Grain, _FlipSrc;
        float4 _Tint, _UvRect, _BlurDir;

        float2 SrcUv(float2 uv) { uv *= _UvRect.xy; if (_FlipSrc > 0.5) uv.y = 1.0 - uv.y; return uv; }

        float Luma(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag

            float4 frag (v2f_img i) : SV_Target
            {
                float4 src = tex2D(_MainTex, SrcUv(i.uv));
                float3 c = max(src.rgb, 0.0);
                c += tex2D(_BloomTex, i.uv).rgb * _Bloom;
                c *= _Brightness;
                float l = Luma(c);
                c = lerp(l.xxx, c, _Saturation);
                c = max((c - 0.18) * _Contrast + 0.18, 0.0);
                c = lerp(c, c * _Tint.rgb, _TintStrength);

                float2 v = (i.uv - 0.5) * float2(_MainTex_TexelSize.y * _MainTex_TexelSize.z, 1.0);
                c *= 1.0 - _Vignette * smoothstep(0.25, 0.95, length(v) * 1.15);

                float2 px = i.uv * _MainTex_TexelSize.zw;
                float n = frac(sin(dot(floor(px) + frac(_Time.y * 7.13) * 61.0, float2(12.9898, 78.233))) * 43758.5453) - 0.5;
                c *= 1.0 + n * _Grain;
                return float4(max(c, 0.0), src.a);
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag

            float4 frag (v2f_img i) : SV_Target
            {
                float2 o = _MainTex_TexelSize.xy;
                float2 uv = SrcUv(i.uv);
                float3 c = tex2D(_MainTex, uv + o * float2(-1, -1)).rgb + tex2D(_MainTex, uv + o * float2(1, -1)).rgb
                         + tex2D(_MainTex, uv + o * float2(-1, 1)).rgb + tex2D(_MainTex, uv + o * float2(1, 1)).rgb;
                c *= 0.25;
                float l = Luma(c);
                float k = saturate((l - 0.55) / 0.45);
                return float4(c * k * k, 1.0);
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag

            float4 frag (v2f_img i) : SV_Target
            {
                float3 c = tex2D(_MainTex, i.uv).rgb * 0.227;
                c += (tex2D(_MainTex, i.uv + _BlurDir.xy * 1.385).rgb + tex2D(_MainTex, i.uv - _BlurDir.xy * 1.385).rgb) * 0.316;
                c += (tex2D(_MainTex, i.uv + _BlurDir.xy * 3.231).rgb + tex2D(_MainTex, i.uv - _BlurDir.xy * 3.231).rgb) * 0.070;
                return float4(c, 1.0);
            }
            ENDCG
        }
    }
}
