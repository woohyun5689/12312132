Shader "MagneticSpear/Foundry Light Shaft"
{
    Properties { _Color ("Light", Color) = (1,0.62,0.28,0.14) }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off Lighting Off
        Blend SrcAlpha One
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Color;
            struct appdata { float4 vertex:POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; };
            struct v2f { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; };
            v2f vert(appdata v)
            {
                v2f o; o.vertex = UnityObjectToClipPos(v.vertex); o.uv=v.uv; o.color=v.color * _Color; return o;
            }
            fixed4 frag(v2f i):SV_Target
            {
                float fromTop = 1 - i.uv.y;
                float width = lerp(0.06, 0.5, fromTop);
                float mask = 1 - smoothstep(width * 0.65, width, abs(i.uv.x - 0.5));
                mask *= pow(saturate(1 - fromTop),1.5) * smoothstep(0,0.08,fromTop);
                return float4(i.color.rgb, i.color.a * mask);
            }
            ENDCG
        }
    }
}
