Shader "MagneticSpear/Stage16 Hacking Terminal"
{
    Properties
    {
        [PerRendererData] _MainTex ("Terminal sprite", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _ScreenRect ("Screen rectangle (UV x,y,width,height)", Vector) = (0.394,0.521,0.17,0.147)
        _ScreenSkew ("Screen top horizontal offset (UV)", Float) = 0.04
        _MastRect ("Mast light rectangle (UV x,y,width,height)", Vector) = (0.495,0.727,0.065,0.183)
        _ContactColor ("Player contact light", Color) = (1,0.035,0.025,1)
        _Contact ("Player touching terminal", Range(0,1)) = 0
        _GlowColor ("Save confirmation light", Color) = (0.24,1,0.84,1)
        _Saved ("Checkpoint activated", Range(0,1)) = 0
        _SaveAge ("Seconds since confirmation", Float) = 10
        _SaveDuration ("Confirmation duration", Float) = 1.4
        _Clock ("Animation time", Float) = 0
        _IdleGlow ("Idle light strength", Range(0,1)) = 0.12
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _Flip ("Flip", Vector) = (1,1,1,1)
        [PerRendererData] _AlphaTex ("External Alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha ("Enable External Alpha", Float) = 0
    }
    SubShader
    {
        // Screen coordinates refer to the full PNG. Disable atlas packing so
        // packing or rotation cannot move the confirmation mark onto the casing.
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "CanUseSpriteAtlas"="False" "PreviewType"="Plane" }
        Cull Off Lighting Off ZWrite Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex SpriteVert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"

            float4 _ScreenRect, _GlowColor, _MastRect, _ContactColor;
            float _Saved, _SaveAge, _SaveDuration, _Clock, _IdleGlow, _Contact, _ScreenSkew;

            float ThumbsUpMask(float2 cell)
            {
                // A 16x16 pixel hand: raised thumb, stepped fingers and a
                // separate cuff. Integer-valued floats work on shader model 3
                // without a texture lookup or unsupported integer bit shifts.
                float rowBits = 0.0;
                if (cell.y == 15.0) rowBits = 768.0;
                else if (cell.y >= 13.0 && cell.y <= 14.0) rowBits = 1920.0;
                else if (cell.y >= 11.0 && cell.y <= 12.0) rowBits = 960.0;
                else if (cell.y == 10.0) rowBits = 992.0;
                else if (cell.y == 9.0) rowBits = 16368.0;
                else if (cell.y == 8.0 || cell.y == 7.0 || cell.y == 5.0) rowBits = 32759.0;
                else if (cell.y == 6.0 || cell.y == 4.0 || cell.y == 3.0) rowBits = 16375.0;
                else if (cell.y == 2.0) rowBits = 8167.0;
                else if (cell.y == 1.0) rowBits = 4032.0;
                float inside = step(0.0, cell.x) * step(cell.x, 15.0)
                    * step(0.0, cell.y) * step(cell.y, 15.0);
                float bitValue = exp2(clamp(cell.x, 0.0, 15.0));
                return fmod(floor(rowBits / bitValue), 2.0) * inside;
            }

            fixed4 frag(v2f input) : SV_Target
            {
                fixed4 source = SampleSpriteTexture(input.texcoord);
                float2 screenUv = (input.texcoord - _ScreenRect.xy) / max(_ScreenRect.zw, 0.001);
                screenUv.x -= screenUv.y * _ScreenSkew / max(_ScreenRect.z, 0.001);
                float screenMask = step(0.0, screenUv.x) * step(screenUv.x, 1.0)
                    * step(0.0, screenUv.y) * step(screenUv.y, 1.0);
                float2 mastUv = (input.texcoord - _MastRect.xy) / max(_MastRect.zw, 0.001);
                float mastMask = step(0.0, mastUv.x) * step(mastUv.x, 1.0)
                    * step(0.0, mastUv.y) * step(mastUv.y, 1.0);
                float2 screenPixels = (floor(screenUv * float2(32.0, 24.0)) + 0.5) / float2(32.0, 24.0);
                // Select only cyan pixels from the original sprite. The neutral
                // metal, cream trim and lower amber switch retain their color.
                float cyanMask = smoothstep(0.10, 0.32, min(source.g, source.b) - source.r)
                    * smoothstep(0.18, 0.52, max(source.g, source.b));
                float saved = saturate(_Saved);
                float progress = saturate(_SaveAge / max(0.1, _SaveDuration));
                float activePulse = saved * (1.0 - smoothstep(0.55, 1.0, progress));
                float breathe = 0.65 + 0.35 * sin(_Clock * 2.0);
                float scan = 0.94 + 0.06 * sin(floor(screenUv.y * 24.0) * 3.14159 - _Clock * 3.0);
                float sweepCenter = lerp(-0.15, 1.15, saturate(progress * 1.8));
                float sweep = (1.0 - smoothstep(0.015, 0.11, abs(screenPixels.y - sweepCenter))) * activePulse;
                float lampPulse = activePulse * (0.35 + 0.65 * pow(0.5 + 0.5 * cos(progress * 12.56637), 2.0));

                float drawProgress = saturate((progress - 0.12) / 0.33);
                float2 iconCell = floor(screenPixels * float2(32.0, 24.0)) - float2(8.0, 4.0);
                float reveal = step(iconCell.y + 1.0, drawProgress * 16.0);
                float thumbsUp = ThumbsUpMask(iconCell) * reveal * saved * screenMask;
                // Persistent thumbs-up and status lights distinguish a used terminal
                // after the brief sweep ends; no repeated flash once saved.
                float lampStrength = _IdleGlow * breathe + saved * 0.16 + lampPulse * 0.6;
                float contact = saturate(_Contact);
                float lightRegion = saturate(screenMask + mastMask);
                float3 lightColor = lerp(_GlowColor.rgb, _ContactColor.rgb, contact);
                float3 rgb = source.rgb * lerp(1.0, scan, screenMask);
                // Replace cyan instead of adding red (which would turn it white).
                // The screen's dark background also changes hue; the mast mask
                // selects only its colored light, preserving its steel housing.
                float brightness = max(source.r, max(source.g, source.b));
                float chroma = (min(source.g, source.b) - source.r) / max(brightness, 0.001);
                float coloredLight = smoothstep(0.08, 0.3, chroma);
                rgb = lerp(rgb, _ContactColor.rgb * brightness,
                    contact * lightRegion * coloredLight);
                rgb += lightColor * cyanMask * lightRegion * lampStrength;
                rgb += lightColor * screenMask * (sweep * 0.32 + thumbsUp * (0.85 + activePulse * 0.25));
                float alpha = source.a * input.color.a;
                return fixed4(rgb * input.color.rgb * alpha, alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}
