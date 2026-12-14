#version 450

layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Color; // @color @default = vec4(1.0,1.0,1.0,1.0)
    vec4 _UnderworldFx; // @default = vec4(0.0,0.0,0.5,0.0)
} m;

void main()
{
    vec2 p = vUv * 2.0 - 1.0;
    float time = m._UnderworldFx.x;
    float mode = m._UnderworldFx.y;
    float intensity = clamp(m._UnderworldFx.z, 0.0, 1.5);
    float spin = m._UnderworldFx.w;

    if (mode < 0.5)
    {
        // Mode 0: Demon Scythe — procedural spinning purple-magenta crescent blade + energy motion arc
        float c = cos(spin);
        float s = sin(spin);
        vec2 rp = vec2(c * p.x - s * p.y, s * p.x + c * p.y);

        float dOut = length(rp - vec2(-0.08, 0.0)) - 0.72;
        float dCut = 0.61 - length(rp - vec2(0.24, -0.02));
        float sdf = max(dOut, dCut);

        float aa = max(fwidth(sdf), 0.015);
        float outlineMask = 1.0 - smoothstep(0.042 - aa, 0.042 + aa, sdf);
        float bodyMask = 1.0 - smoothstep(-aa, aa, sdf);
        float edgeBand = bodyMask * smoothstep(-0.18, -0.02, dCut);
        float glintBand = bodyMask * smoothstep(-0.065, -0.008, dCut) * smoothstep(0.68, 0.15, abs(rp.y));

        // Swirling violet-magenta motion trail arc around the spinning blade
        float len = length(rp);
        float ang = atan(rp.y, rp.x);
        float arcWave = 0.5 + 0.5 * sin(ang * 2.0 - time * 9.0);
        float ring = (1.0 - smoothstep(0.62, 0.90, len)) * smoothstep(0.32, 0.64, len);
        float trailAlpha = ring * (0.20 + 0.30 * intensity) * (0.45 + 0.55 * arcWave);
        float bladeGlow = (1.0 - smoothstep(0.0, 0.24, max(sdf, 0.0))) * (0.28 + 0.22 * intensity);

        vec3 outlineCol = vec3(0.11, 0.03, 0.18);
        vec3 spineCol = vec3(0.40, 0.12, 0.72);
        vec3 edgeCol = vec3(0.86, 0.26, 0.98);
        vec3 glintCol = vec3(0.98, 0.86, 1.0);
        vec3 haloCol = mix(vec3(0.48, 0.14, 0.84), vec3(0.92, 0.36, 1.0), intensity * 0.7);

        vec3 bladeCol = mix(outlineCol, spineCol, bodyMask);
        bladeCol = mix(bladeCol, edgeCol, edgeBand);
        bladeCol = mix(bladeCol, glintCol, glintBand * (0.75 + 0.25 * intensity));

        float glowAlpha = max(trailAlpha, bladeGlow);
        float alpha = clamp(max(outlineMask, glowAlpha) * m._Color.a, 0.0, 1.0);
        if (alpha < 0.004) discard;
        vec3 finalCol = mix(haloCol, bladeCol, outlineMask);
        outColor = vec4(finalCol * m._Color.rgb, alpha);
    }
    else
    {
        // Mode 1: Fire Imp Burning Sphere — procedural churning magma fireball
        float r = length(p);
        float ang = atan(p.y, p.x);

        float t1 = 6.0 * ang - time * 7.8;
        float t2 = 5.0 * ang + time * 5.2;
        float wave = 0.13 * sin(t1) + 0.055 * sin(2.0 * t1 + 0.9) + 0.035 * cos(t2);
        float flameR = 0.56 + wave;
        float aa = max(fwidth(r), 0.018);

        float rimMask = 1.0 - smoothstep(flameR + 0.045 - aa, flameR + 0.045 + aa, r);
        float bodyMask = 1.0 - smoothstep(flameR - aa, flameR + aa, r);
        float midR = flameR * 0.76 + 0.03 * sin(t2 - 0.6);
        float midMask = 1.0 - smoothstep(midR - aa, midR + aa, r);
        float coreR = 0.33 + 0.035 * sin(time * 12.0 + ang * 2.0);
        float coreMask = 1.0 - smoothstep(coreR - aa, coreR + aa, r);
        float hotMask = 1.0 - smoothstep(0.16 - aa, 0.21 + aa, length(p - vec2(-0.07, 0.07)));

        float pulse = 0.86 + 0.14 * sin(time * 10.0);
        float halo = (1.0 - smoothstep(0.45, 0.96, r)) * 0.42 * pulse;

        vec3 rimCol = vec3(0.22, 0.05, 0.06);
        vec3 outerCol = vec3(0.84, 0.15, 0.09);
        vec3 midCol = vec3(0.98, 0.44, 0.10);
        vec3 coreCol = vec3(1.0, 0.85, 0.22);
        vec3 hotCol = vec3(1.0, 0.97, 0.78);
        vec3 haloCol = vec3(0.96, 0.34, 0.08);

        vec3 fireCol = mix(rimCol, outerCol, bodyMask);
        fireCol = mix(fireCol, midCol, midMask);
        fireCol = mix(fireCol, coreCol, coreMask);
        fireCol = mix(fireCol, hotCol, hotMask * coreMask);

        float alpha = clamp(max(rimMask, halo) * m._Color.a, 0.0, 1.0);
        if (alpha < 0.004) discard;
        vec3 finalCol = mix(haloCol, fireCol, rimMask);
        outColor = vec4(finalCol * m._Color.rgb, alpha);
    }
}
