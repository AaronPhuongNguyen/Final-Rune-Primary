Shader "World/Water2D"
{
    Properties
    {
        [Header(Style)]
        _Toon ("Cartoon (0 = realistic)", Range(0, 1)) = 0.6
        _Bands ("Colour bands", Range(2, 8)) = 4
        _LineStrength ("Ripple lines", Range(0, 1)) = 0.35

        [Header(Colour and depth)]
        _ShallowColor ("Shallow", Color) = (0.25, 0.75, 0.75, 0.6)
        _DeepColor ("Deep", Color) = (0.02, 0.16, 0.36, 0.95)
        _SkyColor ("Sky reflection", Color) = (0.65, 0.82, 0.95, 1)

        [Header(Waves)]
        _WaveScale ("Scale", Range(0.1, 3)) = 0.7
        _WaveSpeed ("Speed", Range(0, 2)) = 0.35
        _WaveStrength ("Strength", Range(0, 3)) = 1.2
        _WindDirection ("Wind direction (XY)", Vector) = (1, 0.4, 0, 0)

        [Header(River)]
        _FlowSpeed ("Flow speed", Range(0, 2)) = 0.6

        [Header(Light)]
        _SunDirection ("Sun direction", Vector) = (-0.4, 0.5, 0.75, 0)
        _SunColor ("Sun", Color) = (1, 0.95, 0.8, 1)
        _Glint ("Glint sharpness", Range(8, 256)) = 90
        _Caustics ("Caustics", Range(0, 1)) = 0.25

        [Header(Foam)]
        _FoamColor ("Foam", Color) = (0.95, 0.98, 1, 1)
        _FoamAmount ("Amount", Range(0, 1)) = 0.6
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            // R = water, G = depth, BA = river flow. One texel per cell.
            sampler2D _WaterMask;
            float4 _MaskSize;
            float4 _ShallowColor, _DeepColor, _SkyColor, _SunColor, _FoamColor;
            float4 _WindDirection, _SunDirection;
            float _Toon, _Bands, _LineStrength;
            float _CurveStrength, _CurveSize; // set by TerrainGenerator
            float _WaveScale, _WaveSpeed, _WaveStrength, _FlowSpeed, _Glint, _Caustics, _FoamAmount;

            struct Attributes { float4 position : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; float2 world : TEXCOORD1; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.position);
                output.world = mul(unity_ObjectToWorld, input.position).xy;
                output.uv = input.uv;
                return output;
            }

            float WaterHash(float2 p)
            {
                float3 q = frac(float3(p.xyx) * 0.1031);
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float WaterNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(WaterHash(i), WaterHash(i + float2(1, 0)), f.x),
                            lerp(WaterHash(i + float2(0, 1)), WaterHash(i + float2(1, 1)), f.x), f.y);
            }

            // Must stay the same as in TerrainBlend, so coast and water line up.
            float2 Curve(float2 cell)
            {
                float2 q = cell / max(_CurveSize, 0.01);
                float2 wide = float2(WaterNoise(q), WaterNoise(q + 37.2)) - 0.5;
                float2 fine = float2(WaterNoise(q * 2.7 + 11.5), WaterNoise(q * 2.7 + 71.9)) - 0.5;
                return (wide * 1.6 + fine * 0.6) * _CurveStrength;
            }

            // Water coverage, rounded the same way as the terrain borders.
            float Cover(float2 p)
            {
                float2 centre = floor(p), f = p - centre - 0.5;
                float3 wx = float3(0.5 * (0.5 - f.x) * (0.5 - f.x), 0.75 - f.x * f.x, 0.5 * (0.5 + f.x) * (0.5 + f.x));
                float3 wy = float3(0.5 * (0.5 - f.y) * (0.5 - f.y), 0.75 - f.y * f.y, 0.5 * (0.5 + f.y) * (0.5 + f.y));
                float sum = 0;
                [unroll] for (int y = 0; y < 3; y++)
                    [unroll] for (int x = 0; x < 3; x++)
                    {
                        float2 uv = (centre + float2(x - 1, y - 1) + 0.5) / max(_MaskSize.xy, 1);
                        sum += tex2Dlod(_WaterMask, float4(uv, 0, 0)).r * wx[x] * wy[y];
                    }
                return sum;
            }

            // Two wave layers crossing each other.
            float Waves(float2 p, float2 drift)
            {
                float a = WaterNoise(p * _WaveScale + drift);
                float b = WaterNoise(p * _WaveScale * 2.3 - drift.yx * 1.3 + 17.0);
                return a * 0.65 + b * 0.35;
            }

            // Rivers use two offset phases, so the flow never visibly restarts.
            float Height(float2 p, float2 flow, float river)
            {
                float2 wind = normalize(_WindDirection.xy + 0.0001) * (_Time.y * _WaveSpeed);
                float still = Waves(p, wind);
                if (river <= 0.001) return still;

                float phase0 = frac(_Time.y * 0.5), phase1 = frac(_Time.y * 0.5 + 0.5);
                float a = Waves(p - flow * (phase0 * 2 * _FlowSpeed), float2(0, 0));
                float b = Waves(p - flow * (phase1 * 2 * _FlowSpeed) + 5.3, float2(0, 0));
                return lerp(still, lerp(a, b, abs(1 - 2 * phase0)), river);
            }

            // Rounds 0..1 into flat steps with a soft border between them.
            float Banded(float value)
            {
                float scaled = value * _Bands;
                return saturate((floor(scaled) + smoothstep(0.35, 0.65, frac(scaled))) / _Bands);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.world;

                // Wobble the lookup so the shoreline moves and is not blocky.
                float2 wobble = float2(WaterNoise(p * 1.7 + _Time.y * 0.4), WaterNoise(p * 1.7 - _Time.y * 0.4 + 9.0)) - 0.5;
                float4 mask = tex2D(_WaterMask, input.uv + wobble * 0.35 / max(_MaskSize.xy, 1));
                float2 cell = input.uv * _MaskSize.xy;
                mask.r = Cover(cell + Curve(cell) + wobble * 0.15);

                float cover = smoothstep(0.46, 0.54, mask.r);
                clip(cover - 0.01);

                float depth = saturate(mask.g);
                float2 flow = (mask.ba * 255.0 - 128.0) / 127.0;
                float river = saturate(length(flow) * 2.0);

                // Surface normal from the wave slope.
                const float e = 0.12;
                float h = Height(p, flow, river);
                float2 slope = float2(Height(p + float2(e, 0), flow, river) - h,
                                      Height(p + float2(0, e), flow, river) - h) / e;
                float3 normal = normalize(float3(-slope * _WaveStrength * 0.5, 1));

                float shade = smoothstep(0, 1, depth);
                shade = lerp(shade, Banded(saturate(shade + (h - 0.5) * 0.2)), _Toon);
                float4 water = lerp(_ShallowColor, _DeepColor, shade);
                float3 colour = water.rgb * lerp(0.85 + h * 0.3, 0.95 + h * 0.1, _Toon);

                // Tilted water reflects more sky (Fresnel).
                float fresnel = saturate(pow(1 - normal.z, 2) * 12);
                colour = lerp(colour, _SkyColor.rgb, fresnel * 0.6);

                // Light patterns on the bed, only where it is shallow.
                float c = 1 - abs(WaterNoise(p * 2.5 + _Time.y * 0.6) - WaterNoise(p * 2.5 - _Time.y * 0.5 + 3.1));
                colour += _SunColor.rgb * (pow(saturate(c), 10) * _Caustics * (1 - depth));

                // Drawn ripple lines along the wave crests, broken into short strokes.
                float ridge = abs(h - 0.56);
                float ripple = 1 - smoothstep(0.012, 0.012 + max(fwidth(h), 0.008), ridge);
                ripple *= smoothstep(0.45, 0.65, WaterNoise(p * 0.9 - _Time.y * 0.15));
                colour = lerp(colour, _SkyColor.rgb, ripple * _LineStrength * _Toon);

                // Sun glints: the view looks straight down.
                float3 halfway = normalize(normalize(_SunDirection.xyz) + float3(0, 0, 1));
                float glint = pow(saturate(dot(normal, halfway)), _Glint);
                glint = lerp(glint, smoothstep(0.45, 0.55, glint), _Toon); // crisp sparkles
                colour += _SunColor.rgb * glint * 0.8;

                // Foam bands rolling onto the coast. Rivers get much less.
                float coast = 1 - smoothstep(0.5, 0.95, mask.r);
                float band = sin(coast * 9 + _Time.y * 2 + WaterNoise(p * 0.8) * 6) * 0.5 + 0.5;
                float foam = smoothstep(0.35, 0.75, coast * (0.55 + band * 0.45) + (WaterNoise(p * 6 + h * 2) - 0.5) * 0.4);

                // Cartoon foam: a solid white rim and one thin ring drifting towards it.
                float edge = mask.r + (WaterNoise(p * 4 + _Time.y * 0.5) - 0.5) * 0.14;
                float rim = 1 - smoothstep(0.62, 0.66, edge);
                float travel = frac(_Time.y * 0.3 + WaterNoise(p * 0.35) * 0.5);
                float at = lerp(0.94, 0.66, travel);
                float ring = (1 - smoothstep(0.02, 0.045, abs(edge - at))) * sin(travel * 3.14159);
                foam = lerp(foam, max(rim, ring * 0.8), _Toon);

                foam = saturate(foam * _FoamAmount * (1 - river * 0.7) * (1 + _Toon * 0.5));
                colour = lerp(colour, _FoamColor.rgb, foam);

                float alpha = max(water.a, max(foam, glint));
                return half4(colour, alpha * cover);
            }
            ENDCG
        }
    }
}