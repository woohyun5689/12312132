Shader "MagneticSpear/Foundry Sprite Tone"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _ShadowTint ("Shadow color", Color) = (0.085,0.095,0.10,1)
        _ShadowStrength ("Shadow tint strength", Range(0,1)) = 0.25
        _FogColor ("Atmospheric color", Color) = (0.20,0.25,0.27,1)
        _Fog ("Atmospheric depth", Range(0,1)) = 0
        _Lift ("Optional shadow lift", Range(0,0.3)) = 0
        _Exposure ("Exposure", Range(0,3)) = 1
        _Brightness ("Brightness offset", Range(-0.3,0.3)) = 0
        _Saturation ("Saturation", Range(0,2)) = 0.7
        _LuminanceCeiling ("Maximum luminance", Range(0,1)) = 1
        _Emission ("Selective bright-color emission", Range(0,2)) = 0
        _EmissionThreshold ("Emission threshold", Range(0,1)) = 0.75
        _SurfaceDetail ("Fixed facade surface detail", Range(0,0.5)) = 0
        _SurfacePixelsPerUnit ("Facade detail pixels per world unit", Float) = 16
        _BackgroundContrast ("Background-only local detail contrast", Range(0.55,1)) = 1
        [Toggle] _FoundryInteriorPixelMatch ("중앙 타일 · 2px 블록과 균일한 철판색", Float) = 0
        [Toggle] _FoundryContinuousPanels ("철판과 외곽 연결", Float) = 0
        [Toggle] _FoundryContinuousNoStickPanels ("비부착 철판 · 노란 외곽 테두리", Float) = 0
        _FoundryPanelTex ("연속 철판 아틀라스", 2D) = "white" {}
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
            #pragma vertex toneVert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ PIXELSNAP_ON
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"
            float4 _ShadowTint, _FogColor;
            float _Fog, _Lift, _Exposure, _Brightness, _Saturation, _Emission;
            float _ShadowStrength, _LuminanceCeiling, _EmissionThreshold;
            float _SurfaceDetail, _SurfacePixelsPerUnit;
            float _BackgroundContrast;
            float _FoundryInteriorPixelMatch;
            float4 _MainTex_TexelSize;
            float _FoundryContinuousPanels;
            float _FoundryContinuousNoStickPanels;
            sampler2D _FoundryPanelTex;
            float4 _FoundryPanelTex_TexelSize;

            struct tone_v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                float2 world : TEXCOORD1;
                float2 panel : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            tone_v2f toneVert(appdata_t IN)
            {
                tone_v2f OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                float4 vertex = UnityFlipSprite(IN.vertex, _Flip);
                OUT.world = mul(unity_ObjectToWorld, vertex).xy;
                OUT.vertex = UnityObjectToClipPos(vertex);
                OUT.texcoord = IN.texcoord;
                OUT.color = IN.color * _Color * _RendererColor;
                // Only explicitly marked non-stick tiles carry neighbor data.
                OUT.panel = float2((abs(IN.color.r - .25) < .01 && abs(IN.color.b - .75) < .01) ? 1.0 : 0.0,
                    floor(IN.color.g * 255.0 + .5));
                #ifdef PIXELSNAP_ON
                OUT.vertex = UnityPixelSnap(OUT.vertex);
                #endif
                return OUT;
            }

            float facadeHash(float2 cell)
            {
                // Periodic coordinate reduction maintains precision at the far
                // end of the long campaign. No frame/time or screen coordinate.
                cell = cell - floor(cell / 2048.0) * 2048.0;
                float3 p = frac(float3(cell.x,cell.y,cell.x) * 0.1031);
                p += dot(p,p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float facadeWeathering(float2 world)
            {
                float2 pixel = floor(world * max(1.0,_SurfacePixelsPerUnit));
                float grain = (facadeHash(pixel) - 0.5) * 0.65;
                float column = floor(pixel.x / 2.0);
                float stain = smoothstep(0.72,0.98,facadeHash(float2(column,31.0))) *
                    (0.30 + 0.70 * facadeHash(float2(column,floor(pixel.y / 96.0))));
                float row = floor(pixel.y / 48.0);
                float offset = floor(facadeHash(float2(row,7.0)) * 32.0);
                float panelColumn = floor((pixel.x + offset) / 64.0);
                float x = pixel.x + offset - panelColumn * 64.0;
                float y = pixel.y - row * 48.0;
                // Stagger and omit some seams rather than drawing a screen-wide
                // regular grid across every architectural element.
                float selected = step(0.36,facadeHash(float2(panelColumn,row)));
                float joint = max(1.0 - step(1.0,x),1.0 - step(1.0,y)) * selected;
                float lip = max(step(1.0,x) * (1.0 - step(2.0,x)),
                    step(1.0,y) * (1.0 - step(2.0,y))) * selected;
                float chip = step(0.983,facadeHash(pixel + float2(63.0,17.0)));
                return grain - stain * 0.50 - joint * 0.85 + lip * 0.25 + chip * 0.30;
            }

            float3 foundryInteriorSurface(sampler2D atlas, float2 uv, float2 texelSize)
            {
                // Absolute-color quantization turned the source's broad lighting
                // into dark rectangular patches. Give every plate the same base
                // and retain only local seam/bolt contrast at the 2px art scale.
                float3 luminance = float3(0.2126,0.7152,0.0722);
                float center = dot(tex2D(atlas, uv).rgb, luminance);
                float2 dx = float2(texelSize.x * 2.0, 0.0);
                float2 dy = float2(0.0, texelSize.y * 2.0);
                float3 neighbors = tex2D(atlas, uv - dx).rgb + tex2D(atlas, uv + dx).rgb +
                    tex2D(atlas, uv - dy).rgb + tex2D(atlas, uv + dy).rgb;
                float localContrast = center - dot(neighbors * 0.25, luminance);
                // Broad gradients cancel against their neighbors; the dead band
                // also removes low-contrast texture noise from otherwise flat plates.
                float seam = smoothstep(0.012, 0.040, -localContrast);
                float bolt = smoothstep(0.018, 0.060, localContrast);
                float3 plate = float3(15,35,50) / 255.0;
                plate = lerp(plate, float3(5,16,24) / 255.0, seam);
                return lerp(plate, float3(43,51,60) / 255.0, bolt);
            }

            float3 continuousNoStickRim(float2 world, float mask, float3 steel)
            {
                float4 connected = fmod(floor(mask / float4(1,2,4,8)), 2.0);
                float4 samePanel = fmod(floor(mask / float4(16,32,64,128)), 2.0);
                // 16 pixels per authored half-metre cell, anchored to the same
                // world grid as the surrounding steel. No per-tile box border.
                float2 pixel = floor(world * 32.0 + .001);
                float2 p = pixel - floor(pixel / 16.0) * 16.0;
                float4 distance = float4(p.x, 15.0-p.x, p.y, 15.0-p.y);
                float4 outside = lerp(distance, 1000.0, connected);
                float edge = min(min(outside.x,outside.y),min(outside.z,outside.w));
                bool vertical = min(outside.x,outside.y) <= min(outside.z,outside.w);
                float along = vertical ? pixel.y : pixel.x;
                float phase = along - floor(along / 64.0) * 64.0;
                float3 rgb = steel;
                // Narrow connected lip, bevel and recessed seam, all inside
                // the solid face. Joined neighbors suppress their common edge.
                if (edge < 1.0) rgb = float3(145,126,84) / 255.0;
                else if (edge < 2.0) rgb = float3(94,79,49) / 255.0;
                else if (edge < 4.0) rgb = float3(57,49,33) / 255.0;
                else if (edge < 5.0) rgb = float3(13,17,18) / 255.0;
                float joint = (1.0-step(1.0,phase)) * (1.0-step(4.0,edge));
                float bolt = (1.0-step(1.0,abs(phase-5.0))) * (1.0-step(1.0,abs(edge-2.0)));
                rgb *= 1.0 - joint * .35;
                rgb += bolt * float3(.11,.09,.05);
                // Recess the material ends into adjoining black steel instead
                // of adding a bright rectangular cap at each material change.
                float4 transition = connected * (1.0-samePanel);
                float4 joinDistance = lerp(1000.0,distance,transition);
                float join = min(min(joinDistance.x,joinDistance.y),min(joinDistance.z,joinDistance.w));
                return lerp(steel, rgb, saturate((join+1.0)/5.0));
            }

            fixed4 frag(tone_v2f IN) : SV_Target
            {
                // The foundry terrain material alone enables this option. Its
                // center atlas is 256px; the original edge atlas is 128px.
                // All 16px sprite slices align to this original 2px logical grid.
                bool matchInterior = _FoundryInteriorPixelMatch > 0.5 && _FoundryContinuousPanels < 0.5 &&
                    abs(_MainTex_TexelSize.z-256.0) < 0.5 && abs(_MainTex_TexelSize.w-256.0) < 0.5;
                float2 uv = IN.texcoord;
                if (matchInterior)
                    uv = (floor(uv * _MainTex_TexelSize.zw / 2.0) * 2.0 + 1.5) * _MainTex_TexelSize.xy;
                float4 c = SampleSpriteTexture(uv);
                // Use the same flat steel base and local detail for both the
                // sliced-interior and continuous-panel presentation paths.
                if (matchInterior) c.rgb = foundryInteriorSurface(_MainTex, uv, _MainTex_TexelSize.xy);
                // Only the authored foundry cap/interior atlases use world-space
                // steel infill. Other RuleTiles (warning wall panels) keep their art.
                bool foundryAtlas = (abs(_MainTex_TexelSize.z-128.0) < 0.5 && abs(_MainTex_TexelSize.w-128.0) < 0.5) ||
                    (abs(_MainTex_TexelSize.z-256.0) < 0.5 && abs(_MainTex_TexelSize.w-256.0) < 0.5);
                if (_FoundryContinuousPanels > 0.5 && foundryAtlas)
                {
                    // The foundry grid is anchored at world zero with 0.5m
                    // cells, 16 texture pixels per cell. Sampling the same
                    // world-space plate underneath EVERY cell continues panel
                    // joints through border cells without a one-cell art swap.
                    float2 panelPixel = floor(IN.world * 16.0) * 2.0 + 1.5;
                    float2 panelUV = (panelPixel - floor(panelPixel / 256.0) * 256.0) / 256.0;
                    float3 panel = foundryInteriorSurface(_FoundryPanelTex, panelUV, _FoundryPanelTex_TexelSize.xy);
                    // The 128px atlas now contains only caps for actual exposed
                    // edges. FullRect sprites retain the plate underneath their
                    // transparent area; 256px interior slices have no cap.
                    bool capAtlas = abs(_MainTex_TexelSize.z-128.0) < 0.5 &&
                        abs(_MainTex_TexelSize.w-128.0) < 0.5;
                    c = float4(capAtlas ? lerp(panel, c.rgb, c.a) : panel, 1.0);
                }
                if (_FoundryContinuousNoStickPanels > .5 && IN.panel.x > .5)
                {
                    // Overlay only the exposed yellow rim on the actual steel
                    // artwork sampled above. Interior pixels stay intact.
                    c = float4(continuousNoStickRim(IN.world, IN.panel.y, c.rgb), c.a * IN.color.a);
                }
                else c *= IN.color;
                float lum = dot(c.rgb, float3(0.2126,0.7152,0.0722));
                float3 rgb = lerp(lum.xxx, c.rgb, _Saturation);
                float shadow = 1.0 - smoothstep(0.02,0.45,lum);
                // Tint existing shadow detail without introducing a coloured
                // floor into genuinely black terrain or transparent sprite edges.
                float tintLum = max(0.001,dot(_ShadowTint.rgb,float3(0.2126,0.7152,0.0722)));
                rgb = lerp(rgb,lum * _ShadowTint.rgb / tintLum,shadow * _ShadowStrength);
                rgb = max(0,rgb * _Exposure + _Brightness);
                rgb += _ShadowTint.rgb * _Lift * shadow;
                rgb = lerp(rgb, _FogColor.rgb, _Fog);
                // Default 1 is exactly the original shader. Only spatial city
                // MPBs lower this: keep hue/alpha/pixel edges, compress fine
                // bright/dark detail around the existing atmospheric midpoint.
                if (_BackgroundContrast < .999)
                    rgb = lerp(_FogColor.rgb * .62, rgb, _BackgroundContrast);
                if (_SurfaceDetail > 0.0)
                    rgb *= max(0.5,1.0 + _SurfaceDetail * facadeWeathering(IN.world));
                float peak = max(c.r,max(c.g,c.b));
                float chroma = peak - min(c.r,min(c.g,c.b));
                float luminousColor = smoothstep(0.10,0.32,chroma) *
                    saturate((peak - _EmissionThreshold) / max(0.01,1.0 - _EmissionThreshold));
                rgb += c.rgb * luminousColor * _Emission;
                // Apply the cap last so independently authored terrain materials
                // stay dark even when their source artwork has bright windows.
                float finalLum = dot(rgb,float3(0.2126,0.7152,0.0722));
                rgb *= min(1.0,_LuminanceCeiling / max(0.0001,finalLum));
                c.rgb = saturate(rgb) * c.a;
                return c;
            }
            ENDCG
        }
    }
}
