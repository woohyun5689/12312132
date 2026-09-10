Shader "MagneticSpear/Dash Afterimage"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _GhostColor ("Afterimage attack red", Color) = (1,0.15294118,0.15294118,0.48)
        _Age ("Normalized age", Range(0,1)) = 0
        _TrailDirection ("World movement direction", Vector) = (1,0,0,0)
        _Drag ("Dissolving pixel drag", Float) = 0.18
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _Flip ("Flip", Vector) = (1,1,1,1)
        [PerRendererData] _AlphaTex ("External Alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha ("Enable External Alpha", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "CanUseSpriteAtlas"="True" "PreviewType"="Plane" }
        Cull Off Lighting Off ZWrite Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"

            float4 _MainTex_TexelSize;
            float4 _GhostColor, _TrailDirection;
            float _Age, _Drag;

            float PixelNoise(float2 cell)
            {
                return frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
            }

            v2f vert(appdata_t IN)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                float4 local = UnityFlipSprite(IN.vertex, _Flip);
                float4 world = mul(unity_ObjectToWorld, local);
                // Snap deformation to strips instead of introducing a soft blur.
                float strip = floor(IN.texcoord.y * _MainTex_TexelSize.w / 3.0);
                float drift = (0.3 + 0.7 * PixelNoise(float2(strip, 5.0))) * _Age * _Age * _Drag;
                world.xy -= _TrailDirection.xy * drift;
                OUT.vertex = mul(UNITY_MATRIX_VP, world);
                OUT.texcoord = IN.texcoord;
                OUT.color = IN.color * _Color * _RendererColor;
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                fixed4 sprite = SampleSpriteTexture(IN.texcoord);
                float age = saturate(_Age);
                float2 cell = floor(IN.texcoord * _MainTex_TexelSize.zw / 2.0);
                float noise = PixelNoise(cell);
                // Stable pixel groups disappear as each world-space copy ages.
                float dissolve = smoothstep(age * 1.12 - 0.16, age * 1.12 - 0.06, noise);
                float fade = (1.0 - age) * (1.0 - age);
                float detail = dot(sprite.rgb, float3(0.299, 0.587, 0.114));
                float3 ghostColor = _GhostColor.rgb * lerp(0.65, 1.3, detail);
                float alpha = sprite.a * IN.color.a * _GhostColor.a * fade * dissolve;
                return fixed4(ghostColor * alpha, alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}
