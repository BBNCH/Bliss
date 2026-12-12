Shader "Bliss/Line3D"
{
    Properties
    {
        _DepthBias ("Depth bias (m)", Float) = 0.05
    }
    SubShader
    {
        Tags { "Queue" = "Overlay" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        ZWrite Off ZTest Always Cull Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            float4x4 _BlissVP;
            float4x4 _BlissView;
            float4 _BlissScreen;
            float _BlissHasDepth;
            float _BlissDepthFlip;
            float _BlissNear;
            float _DepthBias;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            struct appdata
            {
                float3 pos   : POSITION;
                float3 other : NORMAL;
                float2 side  : TEXCOORD0;
                float2 style : TEXCOORD1;
                float4 color : COLOR;
            };

            struct v2f
            {
                float4 pos      : SV_POSITION;
                float4 color    : COLOR;
                float  across   : TEXCOORD0;
                float  halfW    : TEXCOORD1;
                float  eyeDepth : TEXCOORD2;
                float  hidden   : TEXCOORD3;
            };

            v2f vert (appdata v)
            {
                v2f o;
                float4 a = mul(_BlissVP, float4(v.pos, 1));
                float4 b = mul(_BlissVP, float4(v.other, 1));
                float3 wa = v.pos;

                float nearW = max(_BlissNear, 1e-3);
                if (a.w < nearW && b.w < nearW)
                {
                    v2f culled = (v2f)0;
                    culled.pos = float4(0, 0, -2, 1);
                    return culled;
                }
                if (a.w < nearW)
                {
                    float t = (nearW - a.w) / (b.w - a.w);
                    a = lerp(a, b, t);
                    wa = lerp(v.pos, v.other, t);
                }
                if (b.w < nearW) b = lerp(b, a, (nearW - b.w) / (a.w - b.w));

                float2 sa = a.xy / a.w * _BlissScreen.xy * 0.5;
                float2 sb = b.xy / b.w * _BlissScreen.xy * 0.5;
                float2 dir = sb - sa;
                float len = length(dir);
                dir = len > 1e-5 ? dir / len : float2(1, 0);
                float2 normal = float2(-dir.y, dir.x);

                float halfW = v.style.x * 0.5 + 1.0;
                float2 offsetPx = normal * v.side.x * halfW;
                a.xy += offsetPx * _BlissScreen.zw * 2.0 * a.w;

                o.pos = a;
                o.color = v.color;
                o.across = v.side.y;
                o.halfW = halfW;
                o.eyeDepth = -mul(_BlissView, float4(wa, 1)).z;
                o.hidden = v.style.y;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float distPx = abs(i.across) * i.halfW;
                float coverage = saturate(i.halfW - distPx);

                float alpha = i.color.a * coverage;

                if (_BlissHasDepth > 0.5 && i.hidden < 0.999)
                {
                float2 uv = i.pos.xy * _BlissScreen.zw;
                if (_BlissDepthFlip > 0.5) uv.y = 1.0 - uv.y;
                    float scene = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv));
                    if (i.eyeDepth > scene + _DepthBias) alpha *= i.hidden;
                }

                clip(alpha - 0.002);
                return fixed4(i.color.rgb, alpha);
            }
            ENDCG
        }
    }
}
