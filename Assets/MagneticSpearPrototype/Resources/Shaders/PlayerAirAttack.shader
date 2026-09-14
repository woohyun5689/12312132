Shader "MagneticSpear/Player Air Attack"
{
    Properties
    {
        _Progress ("Attack progress", Range(0,1)) = 0
        _Color ("Slash red", Color) = (1,.10,.07,1)
        _Pixels ("Pixel grid", Float) = 72
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off Lighting Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            float _Progress, _Pixels;
            fixed4 _Color;
            struct input { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct output { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; };
            output vert(input v)
            {
                output o; o.vertex = UnityObjectToClipPos(v.vertex); o.uv = v.uv; return o;
            }
            fixed4 frag(output i) : SV_Target
            {
                float2 cell = floor(i.uv * _Pixels);
                float2 p = (cell + .5) / _Pixels * 2 - 1;
                float radius = length(p);
                float angle = atan2(p.y, p.x);
                float head = -1.1 + _Progress * 6.8;
                float behind = frac((head - angle) / 6.2831853) * 6.2831853;
                float tail = 1 - smoothstep(.15, 4.5, behind);
                float ring = .77 + _Progress * .055;
                float thickness = lerp(.015, .12, tail);
                float arc = (1 - smoothstep(thickness, thickness + .026, abs(radius - ring))) * tail;
                // A thin following strand keeps the sense of a rotating stroke.
                float echo = (1 - smoothstep(.015, .038, abs(radius - (ring - .16)))) * tail * .24;
                float tip = (1 - smoothstep(.0, .85, behind)) * (1 - smoothstep(.015, .06, abs(radius-ring)));
                float fade = 1 - smoothstep(.5, 1, _Progress);
                float noise = frac(sin(dot(cell, float2(127.1,311.7))) * 43758.5453);
                float erode = step(smoothstep(.55,1,_Progress) * .85, noise);
                float alpha = saturate(arc + echo) * fade * erode * _Color.a;
                float3 color = lerp(_Color.rgb, float3(1,.91,.72), tip);
                return fixed4(color * alpha, alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}
