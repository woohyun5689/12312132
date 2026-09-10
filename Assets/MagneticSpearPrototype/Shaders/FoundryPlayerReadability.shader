Shader "MagneticSpear/Player Lower Limb Readability"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _Color ("Original colour", Color) = (1,1,1,1)
        _Strength ("Lower limb separation", Range(0,1)) = 0
        _Rear ("Rear limb", Float) = 0
        _Boot ("Boot", Float) = 0
        _Bounds ("Local centre and size", Vector) = (0,0,1,1)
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
            float _Strength, _Rear, _Boot;
            float4 _Bounds;
            struct read_v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 local : TEXCOORD1;
                fixed4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            read_v2f vert(appdata_t v)
            {
                read_v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex = UnityObjectToClipPos(UnityFlipSprite(v.vertex, _Flip));
                o.uv = v.texcoord;
                o.local = (v.vertex.xy - _Bounds.xy) / max(_Bounds.zw, .0001) + .5;
                o.color = v.color * _Color * _RendererColor;
                return o;
            }
            fixed4 frag(read_v2f i) : SV_Target
            {
                fixed4 c = SampleSpriteTexture(i.uv) * i.color;
                // Confined inside the six existing leg/boot silhouettes. No
                // outer glow, new geometry, silhouette enlargement or bloom.
                float3 fill = lerp(float3(.21,.255,.30), float3(.255,.30,.345), _Rear);
                float rim = step(.73, i.local.x) * (1 - _Boot);
                float sole = (1 - step(.26, i.local.y)) * _Boot;
                float3 separated = max(c.rgb, fill);
                separated = lerp(separated, float3(.40,.45,.49), max(rim, sole) * .72);
                c.rgb = lerp(c.rgb, separated, saturate(_Strength)) * c.a;
                return c;
            }
            ENDCG
        }
    }
}
