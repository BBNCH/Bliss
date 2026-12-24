Shader "Bliss/LandingRing"
{
    Properties
    {
        _Color ("Color", Color) = (0.6, 0.8, 1, 1)
        _Center ("Center", Vector) = (0, 0, 0, 0)
        _Normal ("Ground normal", Vector) = (0, 1, 0, 0)
        _Radius ("Open radius", Float) = 1
        _Age ("Age from 0 to 1", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        Blend One OneMinusSrcAlpha
        ZWrite Off
        ZTest Always
        Cull Front

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float4 _Color, _Center, _Normal;
            float _Radius, _Age;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            struct v2f { float4 pos : SV_POSITION; float4 screen : TEXCOORD0; float3 ray : TEXCOORD1; };

            v2f vert (float4 vertex : POSITION)
            {
                v2f o;
                float3 world = mul(unity_ObjectToWorld, vertex).xyz;
                o.pos = UnityWorldToClipPos(world);
                o.screen = ComputeScreenPos(o.pos);
                o.ray = world - _WorldSpaceCameraPos;
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float eye = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.screen.xy / i.screen.w));
                float3 at = _WorldSpaceCameraPos + i.ray * (eye / dot(i.ray, -UNITY_MATRIX_V[2].xyz));
                float3 off = at - _Center.xyz;
                float away = abs(dot(off, _Normal.xyz));
                float r = length(off.xz);

                float open = 1.0 - pow(1.0 - saturate(_Age * 1.5), 3.0);
                float edge = _Radius * open;
                float soft = clamp(fwidth(r), 0.002, 0.02);
                float thick = 0.045 * _Radius * (1.0 - 0.6 * _Age) + 0.004;

                float inside = step(r, edge);
                float ring = 1.0 - smoothstep(thick, thick + soft * 1.5, abs(r - edge));
                float halo = exp(-abs(r - edge) / (0.09 * _Radius)) * 0.35;
                float fill = inside * pow(saturate(r / max(edge, 1e-3)), 4.0) * 0.3;

                float a = max(ring, halo + fill);

                float room = 0.1 + 0.35 * saturate(r / _Radius);
                a *= 1.0 - smoothstep(room * 0.5, room, away);
                a *= saturate(edge / (0.12 * _Radius));
                a *= 1.0 - smoothstep(0.45, 1.0, _Age);
                a = saturate(a) * _Color.a;
                clip(a - 0.002);

                float3 rgb = pow(_Color.rgb, 1.5) * 0.7;
                return float4(rgb * a, a * 0.6);
            }
            ENDCG
        }
    }
    Fallback Off
}
