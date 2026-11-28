sampler2D artwork : register(s0);
sampler2D atlas : register(s1);
float progress : register(c0);
float4 main(float2 uv : TEXCOORD) : COLOR {
    float4 art = tex2D(artwork, uv);
    float3 map = tex2D(atlas, uv).rgb;
    float fill = smoothstep(map.r - .019, map.r + .019, progress);
    float stroke = map.b * smoothstep(.235 * map.g, .235 * map.g + .018, progress)
                       * (1 - smoothstep(.29, .51, progress));
    float3 ink = lerp(art.rgb, float3(1, .98, .95), .83);
    return float4(lerp(art.rgb * fill, ink, stroke), fill + stroke * (1 - fill));
}