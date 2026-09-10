Shader "Hidden/MagneticSpear/Foundry Pixel Grade"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Glow ("Local neon bloom", Range(0,2)) = 0.22
        _Threshold ("Bloom threshold", Range(0,1)) = 0.76
        _GlowRadius ("Bloom radius in source pixels", Range(0.5,2)) = 1
        _CyanPreference ("Cyan selection", Range(0,1)) = 0.9
        _MaximumBloom ("Maximum bloom contribution", Range(0,0.3)) = 0.1
        _Contrast ("Contrast", Range(0.5,2)) = 1.02
        _Vignette ("Optional edge darkening", Range(0,0.5)) = 0
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Glow, _Threshold, _Contrast, _Vignette;
            float _GlowRadius, _CyanPreference, _MaximumBloom;
            float emissionMask(float3 c)
            {
                float peak = max(c.r,max(c.g,c.b));
                float chroma = peak - min(c.r,min(c.g,c.b));
                float cyan = smoothstep(0.04,0.22,min(c.g,c.b) - c.r);
                float neon = smoothstep(0.12,0.35,chroma) * lerp(1.0,cyan,_CyanPreference);
                return neon * saturate((peak - _Threshold) / max(0.01,1.0 - _Threshold));
            }
            float3 bright(float2 uv)
            {
                float3 c = tex2D(_MainTex, saturate(uv)).rgb;
                return c * emissionMask(c);
            }
            fixed4 frag(v2f_img i) : SV_Target
            {
                // The source is sampled exactly once for the sharp pixel silhouette.
                // Only thresholded luminous pixels spread into their neighbours.
                float3 c = tex2D(_MainTex, i.uv).rgb;
                float2 t = abs(_MainTex_TexelSize.xy);
                float3 glow = 0;
                [unroll] for (int r = 1; r <= 2; r++)
                {
                    float2 d = t * r * _GlowRadius;
                    float weight = r == 1 ? 0.1875 : 0.0625;
                    glow += (bright(i.uv + float2(d.x,0)) + bright(i.uv - float2(d.x,0))
                           + bright(i.uv + float2(0,d.y)) + bright(i.uv - float2(0,d.y))) * weight;
                }
                // Spread only a small halo around emissive pixels; don't brighten
                // whole hook blocks or wash out already-readable device centres.
                float3 halo = glow * _Glow * (1.0 - emissionMask(c));
                c += min(halo,_MaximumBloom.xxx);
                c = (c - 0.18) * _Contrast + 0.18;
                float2 edge = i.uv * 2 - 1;
                c *= 1 - _Vignette * saturate(dot(edge,edge) * 0.65);
                // No full-screen purple lift, checker pattern or weather effect.
                return float4(saturate(c),1);
            }
            ENDCG
        }
    }
}
