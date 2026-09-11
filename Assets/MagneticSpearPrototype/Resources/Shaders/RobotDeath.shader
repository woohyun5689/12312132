Shader "MagneticSpear/Robot Destruction"
{
    Properties
    {
        [PerRendererData] _MainTex ("Death sheet", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _Flip ("Flip", Vector) = (1,1,1,1)
        [PerRendererData] _AlphaTex ("External Alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha ("Enable External Alpha", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "CanUseSpriteAtlas"="False" "PreviewType"="Plane" }
        Cull Off Lighting Off ZWrite Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex SpriteVert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"
            fixed4 frag(v2f IN) : SV_Target
            {
                fixed4 sample = SampleSpriteTexture(IN.texcoord);
                float3 key = sample.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                    key = LinearToGammaSpace(key);
                #endif
                // The source artwork stays unchanged. Remove only its dark blue-gray presentation backdrop.
                // Neutral graphite armor, black outlines and red electricity remain opaque.
                float backdrop = step(key.r, .15) * step(key.g, .23) * step(key.b, .28)
                    * step(.026, key.g - key.r) * step(.045, key.b - key.r) * step(.017, key.b - key.g);
                sample *= IN.color;
                sample.a *= 1 - backdrop;
                sample.rgb *= sample.a;
                return sample;
            }
            ENDCG
        }
    }
    Fallback Off
}
