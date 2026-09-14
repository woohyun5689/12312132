Shader "Ipols/Title Menu"
{
    Properties
    {
        _MainTex ("Approved menu", 2D) = "white" {}
        _Accent ("Player attack red", Color) = (1,0.15294118,0.15294118,1)
        _State ("Normal / Selected / Disabled", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" }
        ZWrite Off ZTest Always Cull Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_TexelSize, _Accent, _UvBounds;
            float _State;
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct v2f { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata v)
            {
                v2f o; o.vertex = UnityObjectToClipPos(v.vertex); o.uv = v.uv; return o;
            }
            float4 sampleMenu(float2 uv)
            {
                if (any(uv < _UvBounds.xy) || any(uv > _UvBounds.zw)) return 0;
                return tex2D(_MainTex, uv);
            }
            fixed4 frag(v2f i) : SV_Target
            {
                float4 c = sampleMenu(i.uv);
                bool red = c.r > c.g * 1.45 + .025 && c.r > c.b * 1.45 + .025;
                if (_State < .5 || _State > 1.5)
                {
                    // The atlas has a baked selected first row. Suppress its red glow for idle.
                    if (red) c.a = 0;
                    if (_State > 1.5) c.rgb *= .32;
                    return c;
                }
                float brightness = max(c.r, max(c.g, c.b));
                if (!red && brightness < .45) c.rgb = lerp(_Accent.rgb * .4, _Accent.rgb, brightness);
                float2 step = _MainTex_TexelSize.xy * 4;
                float halo = max(max(sampleMenu(i.uv + float2(step.x,0)).a,
                                    sampleMenu(i.uv - float2(step.x,0)).a),
                                 max(sampleMenu(i.uv + float2(0,step.y)).a,
                                     sampleMenu(i.uv - float2(0,step.y)).a));
                if (c.a < .02 && halo > .1) return float4(_Accent.rgb, halo * .22);
                return c;
            }
            ENDCG
        }
    }
}
