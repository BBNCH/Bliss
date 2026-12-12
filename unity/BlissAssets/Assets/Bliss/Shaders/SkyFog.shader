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
            float _SkyGlow;
            float4 _Flash, _FlashDir;
            float4 _CamRight, _CamUp, _CamFwd;

            float Luma(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

            float4 frag (v2f_img i) : SV_Target
            {
                float2 suv = i.uv * _UvRect.xy;
                float4 src = tex2D(_MainTex, suv);
                float3 c = max(src.rgb, 0.0);
                float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, suv);
                float lin01 = Linear01Depth(raw);
                bool sky = lin01 > 0.9995;

                float2 ndc = i.uv * 2.0 - 1.0;
                float3 dir = normalize(_CamFwd.xyz + _CamRight.xyz * ndc.x * _CamRight.w + _CamUp.xyz * ndc.y * _CamUp.w);
                float horizon = 1.0 - saturate(dir.y);
                horizon *= horizon;

                float l = Luma(c);
                if (sky && _SkyColor.a > 0.0)
                {
                    float3 hue = _SkyColor.rgb / max(Luma(_SkyColor.rgb), 1e-3);
                    float3 tinted = min(hue * l, max(c, l.xxx) * 3.0);
                    c = lerp(c, tinted, _SkyColor.a);
                    c += _SkyColor.rgb * _SkyGlow * lerp(0.35, 1.0, horizon) * _SkyColor.a;
                    l = Luma(c);
                }

                if (sky && _Flash.a > 0.0)
                {
                    float toward = saturate(dot(dir, _FlashDir.xyz) * 0.5 + 0.5);
                    c += _Flash.rgb * (0.25 + 0.75 * toward * toward * toward) * lerp(0.6, 1.0, horizon);
                    l = Luma(c);
                }

                if (_FogParams.y > 0.0)
                {
                    float f;
                    if (sky) f = _FogParams.y * horizon;
                    else
                    {
                        float dist = LinearEyeDepth(raw) / max(dot(dir, _CamFwd.xyz), 0.2);
                        f = (1.0 - exp(-max(dist - _FogParams.z, 0.0) * _FogParams.x)) * _FogParams.y;
                    }
                    float3 fog = _FogColor.rgb / max(Luma(_FogColor.rgb), 1e-3) * max(l, _FogParams.w);
                    c = lerp(c, fog, saturate(f));
                }
                return float4(c, src.a);
            }
            ENDCG
        }
    }
}
