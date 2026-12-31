Shader "World/TerrainBlend"
{
    Properties
    {
        [Header(Shape)]
        _CurveStrength ("Curve strength (cells)", Range(0, 0.6)) = 0.35
        _CurveSize ("Curve size (cells)", Range(0.5, 6)) = 1.8

        [Header(Blend)]
        _Softness ("Softness", Range(0.02, 0.8)) = 0.3
        _Dust ("Dust amount", Range(0, 1)) = 0.35
        _DustScale ("Dust specks per cell", Range(1, 24)) = 7

        [Header(Variation)]
        _Patch ("Variant patch size (cells)", Range(1, 16)) = 5
        _Shade ("Light and dark patches", Range(0, 0.4)) = 0.12
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Opaque" }
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            sampler2D _CellMap;          // R = terrain type, one texel per cell
            UNITY_DECLARE_TEX2DARRAY(_Layers); // 4 variants per type
            float4 _MapSize;
            float _CurveStrength, _CurveSize, _Softness, _Dust, _DustScale, _Patch, _Shade;

            struct Varyings { float4 position : SV_POSITION; float2 cell : TEXCOORD0; };

            Varyings Vert(float4 position : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(position);
                output.cell = uv * _MapSize.xy;
                return output;
            }

            float TerrainHash(float2 p)
            {
                float3 q = frac(float3(p.xyx) * 0.1031);
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float TerrainNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(TerrainHash(i), TerrainHash(i + float2(1, 0)), f.x),
                            lerp(TerrainHash(i + float2(0, 1)), TerrainHash(i + float2(1, 1)), f.x), f.y);
            }

            // Must stay the same as in Water2D, so coast and water line up.
            float2 Curve(float2 cell)
            {
                float2 q = cell / _CurveSize;
                float2 wide = float2(TerrainNoise(q), TerrainNoise(q + 37.2)) - 0.5;
                float2 fine = float2(TerrainNoise(q * 2.7 + 11.5), TerrainNoise(q * 2.7 + 71.9)) - 0.5;
                return (wide * 1.6 + fine * 0.6) * _CurveStrength;
            }

            fixed4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.cell + Curve(input.cell);
                float2 centre = floor(p), f = p - centre - 0.5;

                // Smooth weights over 3x3 cells: borders become round instead of stepped.
                float3 wx = float3(0.5 * (0.5 - f.x) * (0.5 - f.x), 0.75 - f.x * f.x, 0.5 * (0.5 + f.x) * (0.5 + f.x));
                float3 wy = float3(0.5 * (0.5 - f.y) * (0.5 - f.y), 0.75 - f.y * f.y, 0.5 * (0.5 + f.y) * (0.5 + f.y));

                float weight[8] = { 0, 0, 0, 0, 0, 0, 0, 0 };
                [unroll] for (int y = 0; y < 3; y++)
                    [unroll] for (int x = 0; x < 3; x++)
                    {
                        float2 uv = (centre + float2(x - 1, y - 1) + 0.5) / _MapSize.xy;
                        int type = (int)(tex2Dlod(_CellMap, float4(uv, 0, 0)).r * 255 + 0.5);
                        float w = wx[x] * wy[y];
                        [unroll] for (int t = 0; t < 8; t++) weight[t] += type == t ? w : 0;
                    }

                // Specks of one ground scattered into its neighbour.
                float best = 0;
                [unroll] for (int t = 0; t < 8; t++)
                {
                    float speck = TerrainNoise(input.cell * _DustScale + t * 17.3) * 0.65
                                + TerrainNoise(input.cell * _DustScale * 2.6 + t * 5.1) * 0.35;
                    weight[t] = weight[t] > 0.001
                        ? max(weight[t] + (speck - 0.5) * _Dust * saturate(weight[t] * 4), 0) : 0;
                    best = max(best, weight[t]);
                }

                float variant = saturate(TerrainNoise(input.cell / _Patch) * 1.4 - 0.2) * 3;
                float first = floor(variant), mixing = smoothstep(0.3, 0.7, variant - first);
                float2 dx = ddx(input.cell), dy = ddy(input.cell);

                float3 colour = 0;
                float total = 0;
                [unroll] for (int t = 0; t < 8; t++)
                {
                    float share = max(weight[t] - best + _Softness, 0) * step(0.001, weight[t]);
                    float3 a = _Layers.SampleGrad(sampler_Layers, float3(input.cell, t * 4 + first), dx, dy).rgb;
                    float3 b = _Layers.SampleGrad(sampler_Layers, float3(input.cell, t * 4 + min(first + 1, 3)), dx, dy).rgb;
                    colour += lerp(a, b, mixing) * share;
                    total += share;
                }
                colour /= max(total, 0.0001);
                colour *= 1 + (TerrainNoise(input.cell / 9 + 4.2) - 0.5) * 2 * _Shade;
                return fixed4(colour, 1);
            }
            ENDCG
        }
    }
}
