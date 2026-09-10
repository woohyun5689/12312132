Shader "MagneticSpear/Foundry Hazard Grid"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite mask", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _FillColor ("Transparent danger fill", Color) = (0.38,0.045,0.04,0.14)
        _GridColor ("Thin red grid", Color) = (0.85,0.13,0.11,0.27)
        _BorderColor ("Thin luminous boundary", Color) = (1,0.31,0.25,0.8)
        _GridSpacing ("Grid spacing in world units", Float) = 0.5
        _GridWidth ("Grid width in source pixels", Range(0.25,2)) = 0.65
        _MajorEvery ("Stronger line every N cells", Range(2,12)) = 4
        _MajorStrength ("Major line strength", Range(0,1)) = 0.22
        _BorderPixels ("Boundary width in source pixels", Range(0.5,4)) = 1
        _UVRect ("Sprite UV rectangle: min x/y, max x/y", Vector) = (0,0,1,1)
        [MaterialToggle] PixelSnap ("Pixel snap", Float) = 0
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _Flip ("Flip", Vector) = (1,1,1,1)
        [PerRendererData] _AlphaTex ("External Alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha ("Enable External Alpha", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "CanUseSpriteAtlas"="True" "PreviewType"="Plane" }
        Cull Off ZWrite Off Lighting Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ PIXELSNAP_ON
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"
            float4 _FillColor, _GridColor, _BorderColor, _UVRect;
            float _GridSpacing, _GridWidth, _MajorEvery, _MajorStrength, _BorderPixels;

            struct hazard_v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                float2 world : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            hazard_v2f vert(appdata_t IN)
            {
                hazard_v2f OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                float4 vertex = UnityFlipSprite(IN.vertex, _Flip);
                OUT.world = mul(unity_ObjectToWorld,vertex).xy;
                OUT.vertex = UnityObjectToClipPos(vertex);
                OUT.texcoord = IN.texcoord;
                OUT.color = IN.color * _Color * _RendererColor;
                #ifdef PIXELSNAP_ON
                OUT.vertex = UnityPixelSnap(OUT.vertex);
                #endif
                return OUT;
            }

            float gridMask(float2 world, float spacing, float width)
            {
                float2 cell = world / max(0.01,spacing);
                float2 distanceToLine = abs(frac(cell + 0.5) - 0.5);
                float2 pixel = max(fwidth(cell),float2(0.0001,0.0001));
                float2 lines = 1.0 - smoothstep(pixel * max(0.0,width * 0.5 - 0.35),
                    pixel * (width * 0.5 + 0.35), distanceToLine);
                return max(lines.x,lines.y);
            }

            fixed4 frag(hazard_v2f IN) : SV_Target
            {
                float alphaMask = SampleSpriteTexture(IN.texcoord).a * IN.color.a;
                float2 uv = (IN.texcoord - _UVRect.xy) / max(_UVRect.zw - _UVRect.xy,float2(0.0001,0.0001));
                float minor = gridMask(IN.world,_GridSpacing,_GridWidth);
                float major = gridMask(IN.world,_GridSpacing * max(2.0,round(_MajorEvery)),_GridWidth);
                float grid = saturate(minor + major * _MajorStrength);
                float2 pixelsToEdge = min(uv,1.0 - uv) / max(fwidth(uv),float2(0.0001,0.0001));
                float border = 1.0 - smoothstep(_BorderPixels - 0.35,_BorderPixels + 0.35,
                    min(pixelsToEdge.x,pixelsToEdge.y));
                // Composite a faint fill, a restrained world-aligned grid and a
                // sharp boundary. The scene behind the whole field stays visible.
                float alpha = _FillColor.a;
                float3 rgb = _FillColor.rgb * alpha;
                float gridAlpha = grid * _GridColor.a;
                rgb = rgb * (1.0 - gridAlpha) + _GridColor.rgb * gridAlpha;
                alpha = alpha + gridAlpha * (1.0 - alpha);
                float borderAlpha = border * _BorderColor.a;
                rgb = rgb * (1.0 - borderAlpha) + _BorderColor.rgb * borderAlpha;
                alpha = alpha + borderAlpha * (1.0 - alpha);
                return float4(rgb * IN.color.rgb * alphaMask, alpha * alphaMask);
            }
            ENDCG
        }
    }
}
