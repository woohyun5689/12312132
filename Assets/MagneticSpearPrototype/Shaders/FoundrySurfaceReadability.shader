Shader "MagneticSpear/Foundry Surface Readability"
{
    Properties
    {
        _NormalLipBrightness ("중성 모서리 밝기", Range(0.15,0.5)) = 0.36
        _PlateBrightness ("안쪽 금속 밝기", Range(0.04,0.2)) = 0.105
        _MagneticTint ("실제 부착면만 청록색", Color) = (0.16,0.59,0.55,1)
        _MagneticStrength ("부착 표시 강도", Range(0,1)) = 0.82
        _DetailStrength ("재질 결과 이음새", Range(0,1)) = 0.55
        [Toggle] _RuleTileOverlayOnly ("룰타일 위 부착 표시만", Float) = 0
        [Toggle] _YellowBlackSurfaceMode ("노랑=부착 불가 / 검정=부착 가능", Float) = 0
        _NonMagneticTint ("부착 불가 · 노란 금속", Color) = (0.64,0.46,0.14,1)
        _MagneticBlackTint ("부착 가능 · 검은 철판", Color) = (0.025,0.03,0.035,1)
        _ClassificationBandWidth ("판정 띠 두께 · 미터", Range(0.125,0.3125)) = 0.25
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off ZWrite Off Lighting Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            float _NormalLipBrightness, _PlateBrightness, _MagneticStrength, _DetailStrength;
            float _RuleTileOverlayOnly;
            float4 _MagneticTint;
            float _YellowBlackSurfaceMode, _ClassificationBandWidth;
            float4 _NonMagneticTint, _MagneticBlackTint;
            struct appdata { float4 vertex:POSITION; float2 uv:TEXCOORD0; float2 surface:TEXCOORD1; };
            struct v2f { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; float2 surface:TEXCOORD1; };
            v2f vert(appdata v)
            {
                v2f o; o.vertex=UnityObjectToClipPos(v.vertex); o.uv=v.uv; o.surface=v.surface; return o;
            }
            fixed4 frag(v2f i):SV_Target
            {
                // Metres along the real exposed face and INWARD from it.
                // Flags come from actual collision Tilemap occupancy, never
                // from a cyan texture pixel, object name or background image.
                float2 p=floor(i.uv*16.0+0.001);
                float magnetic=step(0.5,i.surface.x);
                float upward=step(0.5,i.surface.y);
                if (_YellowBlackSurfaceMode > 0.5)
                {
                    // The mesh's UV2 is the actual exposed collision material.
                    // Keep this branch independent of the old cyan strength and
                    // RuleTile mode: even a newly repainted wall must read correctly.
                    float bandPixels=clamp(floor(_ClassificationBandWidth*16.0+0.5),2.0,5.0);
                    float band=1.0-step(bandPixels,p.y);
                    float first=1.0-step(1.0,p.y);
                    float last=step(bandPixels-1.0,p.y);
                    float joint=1.0-step(1.0,p.x-floor(p.x/24.0)*24.0);
                    float yellowShade=0.86+0.22*first-0.20*last-0.16*joint;
                    float3 yellow=_NonMagneticTint.rgb*yellowShade;
                    // A continuous matte-black rail, not cyan dashes. The faint
                    // neutral bevel separates it from distant blue scenery.
                    float3 black=_MagneticBlackTint.rgb*(1.0-0.25*last)
                        +float3(0.045,0.045,0.045)*first;
                    return float4(saturate(lerp(yellow,black,magnetic)),band);
                }
                float module=p.x-floor(p.x/24.0)*24.0;
                float panel=p.x-floor(p.x/48.0)*48.0;
                float3 neutral=float3(0.96,1.0,1.025);
                float3 plate=_PlateBrightness*float3(0.85,0.93,1.0);
                float3 lip=_NormalLipBrightness*neutral*lerp(0.68,1.0,upward);
                float top=1.0-step(1.0,p.y);
                float bevel=step(1.0,p.y)*(1.0-step(2.0,p.y));
                float recess=step(4.0,p.y);
                float seam=(1.0-step(1.0,panel))*step(2.0,p.y);
                float grain=(1.0-step(1.0,fmod(abs(p.x)+p.y*3.0,13.0)))*step(2.0,p.y);
                float bolt=(1.0-step(1.0,abs(panel-4.0)))*(1.0-step(1.0,abs(p.y-3.0)));
                float3 rgb=lerp(plate,lip,top);
                rgb+=bevel*lip*0.18;
                rgb*=1.0-_DetailStrength*(seam*0.42+grain*0.12);
                rgb+=bolt*_DetailStrength*float3(0.06,0.065,0.07);
                rgb*=1.0-recess*0.58;

                // A faint contact lip plus short, regular inlays. Only the
                // actual magnetic skin receives these marks; normal floors
                // remain neutral. No emissive full-building cyan outline.
                float mark=step(8.0,module)*(1.0-step(14.0,module))*step(1.0,p.y)*(1.0-step(3.0,p.y));
                float eligibility=magnetic*_MagneticStrength;
                // RuleTile art owns the contour and interior. Keep only the
                // gameplay-derived inlay; transparent everywhere else.
                if (_RuleTileOverlayOnly > 0.5)
                    return float4(_MagneticTint.rgb, eligibility * mark);
                rgb=lerp(rgb,_MagneticTint.rgb*0.55,eligibility*top*0.72);
                rgb=lerp(rgb,_MagneticTint.rgb,eligibility*mark);
                return float4(saturate(rgb),1.0);
            }
            ENDCG
        }
    }
}
