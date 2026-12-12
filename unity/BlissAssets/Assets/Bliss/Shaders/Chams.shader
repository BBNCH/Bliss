Shader "Bliss/Chams"
{
    Properties
    {
        _MainTex ("Original albedo", 2D) = "white" {}
        _BumpMap ("Original normal map", 2D) = "bump" {}

        _VisColor ("Visible fill", Color) = (0.2, 0.17, 0.28, 0.92)
        _VisRim ("Visible rim", Color) = (0.73, 0.64, 0.94, 1)
        _HidColor ("Hidden fill", Color) = (0.3, 0.02, 0.05, 0.7)
        _HidRim ("Hidden rim", Color) = (1, 0.25, 0.3, 1)

        _RimPower ("Rim power (higher = thinner)", Range(0.5, 8)) = 2.5
        _RimStrength ("Rim strength", Range(0, 4)) = 1.2
        _Detail ("Texture detail", Range(0, 1)) = 0.3
        _BumpStrength ("Normal map strength (gloss)", Range(0, 2)) = 0.35
        _RimBump ("Normal map in the rim", Range(0, 1)) = 0.2
        _Gloss ("Gloss strength", Range(0, 2)) = 0.6
        _GlossPower ("Gloss sharpness", Range(2, 128)) = 24
        _RimSat ("Glow saturation in its fading part", Range(1, 3)) = 1
        _Shade ("View shading", Range(0, 1)) = 0.5
        _Brightness ("Brightness (pulse)", Range(0, 4)) = 1
        _Scan ("Scanlines", Range(0, 1)) = 0
        _ScanDensity ("Scanline density (per pixel)", Float) = 0.25
        _ScanSpeed ("Scanline speed", Float) = 12
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    float4x4 _BlissVP;
    float4x4 _BlissView;
    float4 _BlissScreen;
    float _BlissHasDepth;
    float _BlissDepthFlip;
    UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

    sampler2D _MainTex; float4 _MainTex_ST;
    sampler2D _BumpMap;
    float4 _VisColor, _VisRim, _HidColor, _HidRim;
    float _RimPower, _RimStrength, _Detail, _BumpStrength, _Shade, _Brightness, _Scan, _ScanDensity, _ScanSpeed;
    float _RimBump, _Gloss, _GlossPower, _RimSat;

    struct appdata
    {
        float4 vertex : POSITION;
        float3 normal : NORMAL;
        float4 tangent : TANGENT;
        float2 uv : TEXCOORD0;
    };

    struct v2f
    {
        float4 pos : SV_POSITION;
        float2 uv : TEXCOORD0;
        float3 worldN : TEXCOORD1;
        float3 worldT : TEXCOORD2;
        float3 worldB : TEXCOORD3;
        float3 viewDir : TEXCOORD4;
        float eyeDepth : TEXCOORD5;
    };

    v2f vert(appdata v)
    {
        v2f o;
        float4 world = mul(unity_ObjectToWorld, v.vertex);
        o.pos = mul(_BlissVP, world);
        o.uv = TRANSFORM_TEX(v.uv, _MainTex);
        o.worldN = UnityObjectToWorldNormal(v.normal);
        o.worldT = UnityObjectToWorldDir(v.tangent.xyz);
        o.worldB = cross(o.worldN, o.worldT) * v.tangent.w * unity_WorldTransformParams.w;
        o.viewDir = _WorldSpaceCameraPos - world.xyz;
        o.eyeDepth = -mul(_BlissView, world).z;
        return o;
    }

    float4 shade(v2f i, float4 fill, float4 rimCol)
    {
        float3 gn = normalize(i.worldN);
        float3 tn = UnpackNormal(tex2D(_BumpMap, i.uv));
        tn.xy *= _BumpStrength;
        float3 n = normalize(tn.x * i.worldT + tn.y * i.worldB + tn.z * i.worldN);
        float3 v = normalize(i.viewDir);

        float3 nr = normalize(lerp(gn, n, _RimBump));
        float ndv = saturate(abs(dot(nr, v)));
        float rim = pow(1.0 - ndv, _RimPower) * _RimStrength;

        float3 camRight = _BlissView[0].xyz, camUp = _BlissView[1].xyz;
        float3 l = normalize(v + camUp * 0.75 - camRight * 0.35);
        float3 h = normalize(l + v);
        float ndh = saturate(dot(n, h));
        float spec = (pow(ndh, _GlossPower) + 0.18 * pow(ndh, _GlossPower * 0.12)) * _Gloss;

        float3 albedo = tex2D(_MainTex, i.uv).rgb;
        float lum = dot(albedo, float3(0.299, 0.587, 0.114));
        float3 body = fill.rgb * lerp(1.0, 0.35 + 0.65 * saturate(abs(dot(n, v))), _Shade);
        body *= lerp(1.0, 0.6 + 0.8 * lum, _Detail);

        float t = saturate(rim);
        float rl = dot(rimCol.rgb, float3(0.299, 0.587, 0.114));
        float3 deep = max(0, rl + (rimCol.rgb - rl) * _RimSat);
        float3 glow = lerp(deep, rimCol.rgb, t * t);
        float3 col = (lerp(body, glow, t) + rimCol.rgb * spec) * _Brightness;
        float a = saturate(fill.a + rim * rimCol.a + spec * 0.5 * rimCol.a);

        if (_Scan > 0.001)
        {
            float band = frac(i.pos.y * _ScanDensity * 0.25 - _Time.y * _ScanSpeed * 0.05);
            float line_ = smoothstep(0.0, 0.15, band) * smoothstep(0.55, 0.4, band);
            a *= 1.0 - _Scan * (1.0 - line_);
            col += rimCol.rgb * line_ * _Scan * 0.25;
        }
        return float4(col, a);
    }
    ENDCG

    SubShader
    {
        Tags { "Queue" = "Overlay" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Name "DEPTH"
            ZWrite On ZTest LEqual Cull Back ColorMask 0
            CGPROGRAM
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            #pragma target 3.0
            float4 vertDepth(float4 vertex : POSITION) : SV_POSITION { return mul(_BlissVP, mul(unity_ObjectToWorld, vertex)); }
            fixed4 fragDepth() : SV_Target { return 0; }
            ENDCG
        }

        Pass
        {
            Name "COLOR"
            ZWrite Off ZTest LEqual Cull Back
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            float4 frag(v2f i) : SV_Target
            {
                bool hidden = false;
                if (_BlissHasDepth > 0.5)
                {
                    float2 uv = i.pos.xy * _BlissScreen.zw;
                    if (_BlissDepthFlip > 0.5) uv.y = 1.0 - uv.y;
                    float scene = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv));
                    hidden = i.eyeDepth > scene + 0.03 + i.eyeDepth * 0.01;
                }
                float4 fill = hidden ? _HidColor : _VisColor;
                float4 rim = hidden ? _HidRim : _VisRim;
                if (fill.a + rim.a <= 0.001) discard;
                return shade(i, fill, rim);
            }
            ENDCG
        }

        Pass
        {
            Name "COMPOSITE"
            ZWrite Off ZTest Always Cull Off
            Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragComp
            #pragma target 3.0
            fixed4 fragComp(v2f_img i) : SV_Target { return tex2D(_MainTex, i.uv); }
            ENDCG
        }
    }
    Fallback Off
}
