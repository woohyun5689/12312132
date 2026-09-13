Shader "MagneticSpear/Player Health Hologram"
{
    Properties
    {
        _Health ("Remaining health", Float) = 3
        _MaxHealth ("Maximum health", Float) = 3
        _PreviousHealth ("Health before damage", Float) = 3
        _DamageAge ("Seconds since damage", Float) = 10
        _Expansion ("Expanded state", Range(0,1)) = 0
        _Clock ("Presentation time", Float) = 0
        _PixelGrid ("Camera pixel grid", Vector) = (12,32,0,0)
        _Cyan ("Hologram cyan", Color) = (0.12,0.94,0.9,1)
        _Amber ("Lost health residue", Color) = (1,0.62,0.16,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent+100" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off Lighting Off ZWrite Off ZTest Always
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; };
            float _Health, _MaxHealth, _PreviousHealth, _DamageAge, _Expansion, _Clock;
            float4 _PixelGrid, _Cyan, _Amber;

            v2f vert(appdata input)
            {
                v2f output;
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.uv = input.uv;
                return output;
            }

            float BoxDistance(float2 samplePosition, float2 center, float2 halfSize)
            {
                float2 d = abs(samplePosition - center) - halfSize;
                return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0);
            }

            fixed4 frag(v2f input) : SV_Target
            {
                float2 grid = max(_PixelGrid.xy, float2(4.0, 8.0));
                float2 uv = (floor(input.uv * grid) + 0.5) / grid;
                float maximum = max(1.0, floor(_MaxHealth + 0.5));
                // Three health points yield three cells. With larger configured
                // maxima, use proportional fill in at most eight readable cells.
                float count = min(maximum, 8.0);
                float healthRows = saturate(_Health / maximum) * count;
                float previousRows = saturate(_PreviousHealth / maximum) * count;
                float rowPosition = (uv.y - 0.14) / 0.72 * count;
                float row = clamp(floor(rowPosition), 0.0, count - 1.0);
                float rowHeight = 0.72 / count;
                float2 center = float2(0.59, 0.14 + (row + 0.5) * rowHeight);
                float2 halfSize = float2(0.145, max(0.01, rowHeight * 0.5 - 0.5 / grid.y));
                float distance = BoxDistance(uv, center, halfSize);
                float cell = 1.0 - step(0.0, distance);
                float2 inset = min(halfSize * 0.5, 0.65 / grid);
                float inner = 1.0 - step(0.0, BoxDistance(uv, center, halfSize - inset));
                float edge = saturate(cell - inner);
                float fillY = saturate((uv.y - center.y + halfSize.y) / max(0.001, halfSize.y * 2.0));
                float filled = cell * (1.0 - step(saturate(healthRows - row), fillY));
                float wasFilled = cell * (1.0 - step(saturate(previousRows - row), fillY));
                float lost = saturate(wasFilled - filled);
                float residue = 1.0 - smoothstep(0.15, 0.85, _DamageAge);
                float flash = 1.0 - smoothstep(0.0, 0.22, _DamageAge);

                // A narrow, open bracket bends outward at its top and bottom.
                float bend = saturate((abs(uv.y - 0.5) - 0.32) / 0.09);
                float bracketX = 0.20 + 0.17 * bend;
                float bracketDistance = abs(uv.x - bracketX);
                float bracketRange = step(0.09, uv.y) * step(uv.y, 0.91);
                float bracketWidth = max(0.02, 0.55 / grid.x);
                float bracket = (1.0 - step(bracketWidth, bracketDistance)) * bracketRange;
                float breaks = 1.0 - 0.35 * step(0.75, frac(uv.y * 13.0));
                bracket *= breaks;

                float scan = 0.93 + 0.07 * sin(uv.y * grid.y * 3.14159 - _Clock * 5.0);
                float lowPulse = (_Health > 0.0 && _Health <= 1.0)
                    ? 0.90 + 0.10 * sin(_Clock * 4.0) : 1.0;
                float strength = lerp(0.68, 1.0, _Expansion);
                float core = max(filled * scan, bracket * lowPulse);
                float emptyEdge = edge * (1.0 - filled);
                float glow = exp(-max(distance, 0.0) * grid.x * 1.8)
                    * (1.0 - cell) * saturate(healthRows - row);
                glow += exp(-bracketDistance * grid.x * 1.8) * bracketRange * (1.0 - bracket);
                glow *= lerp(0.035, 0.12, _Expansion);

                // Tiny amber pixels drift beside newly emptied cells, never
                // spreading across the character or creating a large flare.
                float fragmentRow = floor(uv.y * 16.0 - _DamageAge * 4.0);
                float fragmentX = 0.81 + 0.045 * fmod(abs(fragmentRow), 3.0);
                float fragments = (1.0 - step(0.5 / grid.x, abs(uv.x - fragmentX)))
                    * step(0.62, frac(uv.y * 16.0 - _DamageAge * 4.0))
                    * step(healthRows, rowPosition) * step(rowPosition, previousRows)
                    * residue * _Expansion;
                float amber = max(lost * residue * 0.8, fragments);
                float alpha = saturate(core + emptyEdge * 0.42 + cell * 0.06 + glow + amber) * strength;
                float3 color = _Cyan.rgb * (core * (1.0 + flash * 0.35) + glow)
                    + float3(0.22, 0.36, 0.40) * (emptyEdge * 0.42 + cell * 0.06)
                    + _Amber.rgb * amber;
                // Premultiplied transparency preserves crisp emissive-looking
                // cores without requiring a bloom pass or an opaque HUD panel.
                return fixed4(color * strength, alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}
