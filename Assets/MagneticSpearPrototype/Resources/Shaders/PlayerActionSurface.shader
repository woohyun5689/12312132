Shader "MagneticSpear/Player Action Surface"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Accent ("Action color", Color) = (.4,.75,.82,1)
        _EffectIntensity ("Action visibility", Range(0,2)) = 1
        _RimPixels ("Inner edge width (texture pixels)", Range(1,3)) = 2
        _Pulse ("Strength, style, progress, protection", Vector) = (0,0,0,0)
        _UVRect ("Sprite UV bounds", Vector) = (0,0,1,1)
        _LocalBounds ("Sprite local bounds", Vector) = (0,0,1,1)
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _Flip ("Flip", Vector) = (1,1,1,1)
        [PerRendererData] _AlphaTex ("External Alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha ("External Alpha enabled", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "CanUseSpriteAtlas"="True" }
        Cull Off ZWrite Off Lighting Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"
            float4 _MainTex_TexelSize, _UVRect, _LocalBounds, _Pulse;
            fixed4 _Accent;
            float _EffectIntensity, _RimPixels;
            struct action_v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 local : TEXCOORD1;
                fixed4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            action_v2f vert(appdata_t v)
            {
                action_v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex = UnityObjectToClipPos(UnityFlipSprite(v.vertex, _Flip));
                o.uv = v.texcoord;
                o.local = (v.vertex.xy - _LocalBounds.xy) / max(_LocalBounds.zw, .0001);
                o.color = v.color * _Color * _RendererColor;
                return o;
            }
            float boundedAlpha(float2 uv)
            {
                float inside = step(_UVRect.x, uv.x) * step(uv.x, _UVRect.z) *
                    step(_UVRect.y, uv.y) * step(uv.y, _UVRect.w);
                float2 inset = abs(_MainTex_TexelSize.xy) * .5;
                return SampleSpriteTexture(clamp(uv, _UVRect.xy + inset, _UVRect.zw - inset)).a * inside;
            }
            fixed4 frag(action_v2f i) : SV_Target
            {
                fixed4 c = SampleSpriteTexture(i.uv) * i.color;
                if (_Pulse.x <= 0 && _Pulse.w <= 0)
                {
                    c.rgb *= c.a;
                    return c;
                }
                float2 pixel = abs(_MainTex_TexelSize.xy) * _RimPixels;
                float neighbor = min(min(boundedAlpha(i.uv + float2(pixel.x, 0)),
                    boundedAlpha(i.uv - float2(pixel.x, 0))),
                    min(boundedAlpha(i.uv + float2(0, pixel.y)), boundedAlpha(i.uv - float2(0, pixel.y))));
                float rim = saturate(1.0 - neighbor);
                float mask = max(rim, .14);
                if (_Pulse.y > .5 && _Pulse.y < 1.5)
                {
                    float band = 1.0 - smoothstep(.06, .20, abs(i.local.y - lerp(.35, .7, _Pulse.z)));
                    mask = max(rim * .85, band * .8);
                }
                else if (_Pulse.y >= 1.5 && _Pulse.y < 2.5) mask = .65 + rim * .35;
                else if (_Pulse.y >= 3.5) mask = rim;
                else if (_Pulse.y >= 2.5) mask = rim * (1.0 - smoothstep(.35, .65, i.local.y));
                // Alpha stays unchanged: no outer glow or enlarged silhouette.
                c.rgb = lerp(c.rgb, _Accent.rgb, saturate(mask * _Pulse.x * _EffectIntensity));
                c.rgb = lerp(c.rgb, float3(.65,.76,.80), rim * _Pulse.w);
                c.rgb *= c.a;
                return c;
            }
            ENDCG
        }
    }
}
