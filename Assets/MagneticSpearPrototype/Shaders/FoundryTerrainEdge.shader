Shader "MagneticSpear/Foundry Inset Metal Edge"
{
    Properties
    {
        _LipColor ("표면 모서리", Color) = (0.27,0.34,0.33,1)
        _PlateColor ("안쪽 금속 마감", Color) = (0.095,0.135,0.14,1)
        _DetailStrength ("볼트와 이음새", Range(0,1)) = 0.75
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
            float4 _LipColor, _PlateColor;
            float _DetailStrength;
            struct appdata { float4 vertex:POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; };
            struct v2f { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; };
            v2f vert(appdata v)
            {
                v2f o; o.vertex=UnityObjectToClipPos(v.vertex); o.uv=v.uv; o.color=v.color; return o;
            }
            fixed4 frag(v2f i):SV_Target
            {
                // Mesh UV is distance along the actual surface and inward, in
                // metres. All detail is world-fixed; no texture or time noise.
                float2 p=floor(i.uv*16.0+0.001);
                float x=p.x-floor(p.x/32.0)*32.0;
                float plate=floor(p.x/32.0);
                float variation=frac(sin(fmod(plate,2048.0)*12.9898)*43758.5453);
                float3 rgb=_PlateColor.rgb*(0.82+0.30*variation);
                float lip=1.0-step(1.0,p.y);
                float bevel=step(1.0,p.y)*(1.0-step(2.0,p.y));
                rgb=lerp(rgb,_LipColor.rgb,lip);
                rgb+=_LipColor.rgb*bevel*0.15;
                float seam=(1.0-step(1.0,x))*step(1.0,p.y);
                float bolt=(1.0-step(1.0,abs(x-3.0)))*(1.0-step(1.0,abs(p.y-3.0)));
                float chipped=step(0.74,variation)*step(15.0,x)*(1.0-step(18.0,x))*lip;
                rgb*=1.0-_DetailStrength*(seam*0.60+chipped*0.45);
                rgb+=bolt*_DetailStrength*float3(0.10,0.115,0.105);
                // Last rows become a dark recessed groove, not a bright full
                // building outline. The strip never extends into the corridor.
                rgb*=1.0-0.58*step(4.0,p.y);
                return float4(rgb*i.color.rgb,1.0);
            }
            ENDCG
        }
    }
}
