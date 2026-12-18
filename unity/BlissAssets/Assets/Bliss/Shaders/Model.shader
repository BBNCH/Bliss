Shader "Bliss/Model"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo", 2D) = "white" {}
        _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal scale", Float) = 1
        _MRTex ("Roughness (G) metallic (B)", 2D) = "white" {}
        _Metallic ("Metallic", Range(0, 1)) = 1
        _Roughness ("Roughness", Range(0, 1)) = 1
        _OcclusionMap ("Occlusion (R)", 2D) = "white" {}
        _EmissionMap ("Emission", 2D) = "white" {}
        _EmissionColor ("Emission color", Color) = (0, 0, 0, 1)
        _EmissionMask ("Emission takes base color", Range(0, 1)) = 0
        _Scroll ("UV scroll (XY) glow scroll (ZW)", Vector) = (0, 0, 0, 0)
        _Cutoff ("Cutoff", Float) = -1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Cull [_Cull]

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow alphatest:_Cutoff
        #pragma target 3.0

        sampler2D _MainTex, _BumpMap, _MRTex, _OcclusionMap, _EmissionMap;
        fixed4 _Color;
        half4 _EmissionColor;
        half _BumpScale, _Metallic, _Roughness, _EmissionMask;
        float4 _Scroll;

        struct Input
        {
            float2 uv_MainTex;
            fixed facing : VFACE;
        };

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float2 uv = IN.uv_MainTex + _Scroll.xy * _Time.y;
            fixed4 c = tex2D(_MainTex, uv) * _Color;
            fixed4 mr = tex2D(_MRTex, uv);
            o.Albedo = c.rgb;
            o.Alpha = c.a;
            half3 n = tex2D(_BumpMap, uv).xyz * 2 - 1;
            n.xy *= _BumpScale;
            o.Normal = normalize(n);
            if (IN.facing < 0) o.Normal.z = -o.Normal.z;
            o.Metallic = mr.b * _Metallic;
            o.Smoothness = 1 - mr.g * _Roughness;
            o.Occlusion = tex2D(_OcclusionMap, uv).r;
            half3 glow = tex2D(_EmissionMap, uv + _Scroll.zw * _Time.y).rgb * _EmissionColor.rgb;
            o.Emission = glow * lerp(half3(1, 1, 1), c.rgb, _EmissionMask);
        }
        ENDCG
    }
    FallBack "Diffuse"
}
