Shader "Hidden/MagneticSpear/Foundry Video Light"
{
    Properties
    {
        _MainTex ("Source", 2D) = "black" {}
        _BloomTex ("Near local light", 2D) = "black" {}
        _WideBloomTex ("Wide local light", 2D) = "black" {}
        _Threshold ("Luminous source threshold", Range(0,1)) = 0.52
        _SoftKnee ("Threshold softness", Range(0.001,0.5)) = 0.12
        _WhiteContribution ("Neutral white contribution", Range(0,1)) = 0.08
        _BloomStrength ("Near light strength", Range(0,2)) = 0.55
        _WideBloomStrength ("Wide light strength", Range(0,2)) = 0.24
        _BloomLimit ("Maximum combined light", Range(0,0.5)) = 0.20
        _BlurDirection ("Blur direction in input texels", Vector) = (1,0,0,0)
        _SourceSize ("Full source width, height, inverse width, inverse height", Vector) = (320,180,0.003125,0.005555556)
        _Impact ("Impact viewport x/y, normalized age, intensity", Vector) = (0.5,0.5,1,0)
        _ImpactRadius ("Impact radius in source pixels", Float) = 14
        _ImpactColor ("Impact light color", Color) = (0.28,1,0.88,1)
        _Motion ("Motion viewport x/y, direction x/y", Vector) = (0.5,0.5,1,0)
        _MotionStrength ("Local motion accent strength", Range(0,1)) = 0
        _MotionRadius ("Motion radius in source pixels", Float) = 24
        _MotionTime ("Scaled motion time", Float) = 0
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        CGINCLUDE
        #include "UnityCG.cginc"

        sampler2D _MainTex, _BloomTex, _WideBloomTex;
        float4 _MainTex_TexelSize, _BloomTex_TexelSize, _WideBloomTex_TexelSize;
        float4 _BlurDirection, _SourceSize, _Impact, _ImpactColor, _Motion;
        float _Threshold, _SoftKnee, _WhiteContribution;
        float _BloomStrength, _WideBloomStrength, _BloomLimit;
        float _ImpactRadius, _MotionStrength, _MotionRadius, _MotionTime;

        float2 clampedUV(float2 uv, float4 texelSize)
        {
            float2 inset = abs(texelSize.xy) * 0.5;
            return clamp(uv,inset,1.0 - inset);
        }

        // Preserve the ordinary Graphics.Blit source orientation. Additional
        // textures are aligned relative to that source, including flipped RTs.
        float2 alignedUV(float2 uv, float4 texelSize)
        {
            #if UNITY_UV_STARTS_AT_TOP
            if (_MainTex_TexelSize.y * texelSize.y < 0.0) uv.y = 1.0 - uv.y;
            #endif
            return clampedUV(uv,texelSize);
        }

        float2 viewportUV(float2 uv)
        {
            #if UNITY_UV_STARTS_AT_TOP
            if (_MainTex_TexelSize.y < 0.0) uv.y = 1.0 - uv.y;
            #endif
            return uv;
        }

        float3 luminousSource(float2 uv)
        {
            float3 color = tex2D(_MainTex,clampedUV(uv,_MainTex_TexelSize)).rgb;
            float peak = max(color.r,max(color.g,color.b));
            float chroma = peak - min(color.r,min(color.g,color.b));
            float cyan = smoothstep(0.02,0.18,min(color.g,color.b) - color.r);
            float warm = smoothstep(0.03,0.22,color.r - color.b);
            float red = smoothstep(0.03,0.20,color.r - max(color.g,color.b));
            float hue = max(cyan,max(warm,red));
            float chromatic = smoothstep(0.06,0.25,chroma) * hue;
            float selectivity = lerp(saturate(_WhiteContribution),1.0,chromatic);

            // A soft threshold retains tiny sign pixels without treating the
            // whole pale city background as an emissive light source.
            float knee = max(0.001,_SoftKnee);
            float soft = clamp(peak - _Threshold + knee,0.0,2.0 * knee);
            soft = soft * soft / (4.0 * knee);
            float energy = max(peak - _Threshold,soft) / max(0.0001,peak);
            return color * max(0.0,energy) * selectivity;
        }

        float3 impactPixels(float2 pixel)
        {
            float strength = saturate(_Impact.w);
            float age = saturate(_Impact.z);
            if (strength <= 0.0 || age >= 1.0) return 0;
            float2 center = floor(_Impact.xy * _SourceSize.xy) + 0.5;
            float2 offset = pixel - center;
            float radius = max(2.0,_ImpactRadius);
            if (dot(offset,offset) > radius * radius) return 0;

            float coreFade = 1.0 - smoothstep(0.10,0.65,age);
            float core = (1.0 - step(1.25,length(offset))) * coreFade * coreFade;
            float sparks = 0;
            [unroll] for (int index = 0; index < 6; index++)
            {
                float angle = index * 2.39996323 + 0.37;
                float2 direction = float2(cos(angle),sin(angle));
                float reach = radius * (0.66 + 0.055 * index);
                float head = lerp(2.0,reach,sqrt(age));
                float trailLength = lerp(3.6,1.1,age);
                float along = dot(offset,direction);
                float across = abs(offset.x * direction.y - offset.y * direction.x);
                float segment = step(head - trailLength,along) * step(along,head);
                sparks = max(sparks,segment * (1.0 - step(0.62,across)));
            }
            // Short separate rays, not an expanding ring or screen flash.
            float fade = (1.0 - age) * (1.0 - age);
            float localHalo = exp(-dot(offset,offset) / 7.0) * coreFade * 0.10;
            return strength * (core * float3(0.95,1.0,1.0) + localHalo * _ImpactColor.rgb
                + sparks * _ImpactColor.rgb * fade * 0.70);
        }

        float3 motionPixels(float2 pixel)
        {
            float directionLength = length(_Motion.zw);
            if (_MotionStrength <= 0.0 || directionLength < 0.001) return 0;
            float2 direction = _Motion.zw / directionLength;
            float2 perpendicular = float2(-direction.y,direction.x);
            float2 center = floor(_Motion.xy * _SourceSize.xy) + 0.5;
            float2 offset = pixel - center;
            float radius = max(4.0,_MotionRadius);
            if (dot(offset,offset) > radius * radius) return 0;

            float streaks = 0;
            [unroll] for (int index = 0; index < 4; index++)
            {
                float phase = frac(_MotionTime * 4.0 + index * 0.271);
                float side = (index == 0 || index == 2) ? -1.0 : 1.0;
                float distanceBehind = radius * (0.20 + index * 0.12 + phase * 0.16);
                float sideDistance = side * (3.0 + index * 1.05);
                float2 streakCenter = -direction * distanceBehind + perpendicular * sideDistance;
                float2 local = offset - streakCenter;
                float along = abs(dot(local,direction));
                float across = abs(dot(local,perpendicular));
                float halfLength = 1.0 + 1.4 * sin(phase * UNITY_PI);
                float lineMask = (1.0 - step(halfLength,along)) * (1.0 - step(0.58,across));
                float fade = sin(phase * UNITY_PI);
                streaks = max(streaks,lineMask * fade * fade);
            }
            return float3(0.55,0.78,0.77) * streaks * saturate(_MotionStrength) * 0.65;
        }

        float4 fragPrefilter(v2f_img input) : SV_Target
        {
            // Four source taps keep one-pixel emitters represented at half size.
            float2 halfTexel = abs(_MainTex_TexelSize.xy) * 0.5;
            float3 light = luminousSource(input.uv + halfTexel)
                + luminousSource(input.uv - halfTexel)
                + luminousSource(input.uv + float2(halfTexel.x,-halfTexel.y))
                + luminousSource(input.uv + float2(-halfTexel.x,halfTexel.y));
            return float4(light * 0.25,1.0);
        }

        float4 fragBlur(v2f_img input) : SV_Target
        {
            float2 stepUV = _BlurDirection.xy * abs(_MainTex_TexelSize.xy);
            float3 light = tex2D(_MainTex,clampedUV(input.uv,_MainTex_TexelSize)).rgb * 0.22702703;
            light += (tex2D(_MainTex,clampedUV(input.uv + stepUV,_MainTex_TexelSize)).rgb
                + tex2D(_MainTex,clampedUV(input.uv - stepUV,_MainTex_TexelSize)).rgb) * 0.19459459;
            light += (tex2D(_MainTex,clampedUV(input.uv + stepUV * 2.0,_MainTex_TexelSize)).rgb
                + tex2D(_MainTex,clampedUV(input.uv - stepUV * 2.0,_MainTex_TexelSize)).rgb) * 0.12162162;
            light += (tex2D(_MainTex,clampedUV(input.uv + stepUV * 3.0,_MainTex_TexelSize)).rgb
                + tex2D(_MainTex,clampedUV(input.uv - stepUV * 3.0,_MainTex_TexelSize)).rgb) * 0.05405405;
            light += (tex2D(_MainTex,clampedUV(input.uv + stepUV * 4.0,_MainTex_TexelSize)).rgb
                + tex2D(_MainTex,clampedUV(input.uv - stepUV * 4.0,_MainTex_TexelSize)).rgb) * 0.01621622;
            return float4(light,1.0);
        }

        float4 fragComposite(v2f_img input) : SV_Target
        {
            // The scene itself is neither blurred, resampled onto a different
            // grid, tinted nor contrast-graded here. Only light is spread.
            float4 source = tex2D(_MainTex,input.uv);
            float3 nearLight = tex2D(_BloomTex,alignedUV(input.uv,_BloomTex_TexelSize)).rgb;
            float3 wideLight = tex2D(_WideBloomTex,alignedUV(input.uv,_WideBloomTex_TexelSize)).rgb;
            float3 bloom = nearLight * max(0.0,_BloomStrength)
                + wideLight * max(0.0,_WideBloomStrength);
            float peak = max(bloom.r,max(bloom.g,bloom.b));
            bloom *= min(1.0,max(0.0,_BloomLimit) / max(0.0001,peak));
            float2 pixel = floor(viewportUV(input.uv) * _SourceSize.xy) + 0.5;
            float3 accents = impactPixels(pixel) + motionPixels(pixel);
            return float4(saturate(source.rgb + bloom + accents),source.a);
        }
        ENDCG

        Pass
        {
            Name "PREFILTER"
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment fragPrefilter
            ENDCG
        }
        Pass
        {
            Name "BLUR"
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment fragBlur
            ENDCG
        }
        Pass
        {
            Name "COMPOSITE"
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment fragComposite
            ENDCG
        }
    }
    Fallback Off
}
