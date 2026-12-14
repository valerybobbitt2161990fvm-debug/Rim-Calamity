#version 450

layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Color; // @color @default = vec4(1.0,1.0,1.0,1.0)
    vec4 _MissileFx; // @default = vec4(0.0,0.0,0.0,0.0)
} m;

float sdSegment(vec2 p, vec2 a, vec2 b)
{
    vec2 pa = p - a;
    vec2 ba = b - a;
    float h = clamp(dot(pa, ba) / max(dot(ba, ba), 0.0001), 0.0, 1.0);
    return length(pa - ba * h);
}

void main()
{
    vec2 p = vUv * 2.0 - 1.0;
    float time = m._MissileFx.x;
    float mode = m._MissileFx.y;
    float progress = clamp(m._MissileFx.z, 0.0, 1.0);
    float barrage = clamp(m._MissileFx.w, 0.0, 1.0);

    if (mode < 0.5)
    {
        // Mode 0: Procedural green homing plasma missile pointing toward +Y, exhaust plume toward -Y
        float taper = mix(0.16, 0.055, smoothstep(0.15, 0.72, p.y));
        float bodySdf = sdSegment(p, vec2(0.0, -0.10), vec2(0.0, 0.68)) - taper;

        // Twin swept tail fins
        vec2 fp = vec2(abs(p.x), p.y);
        float finSdf = sdSegment(fp, vec2(0.11, 0.06), vec2(0.34, -0.22)) - 0.058;
        float missileSdf = min(bodySdf, finSdf);

        float aa = max(fwidth(missileSdf), 0.014);
        float outlineMask = 1.0 - smoothstep(0.05 - aa, 0.05 + aa, missileSdf);
        float bodyMask = 1.0 - smoothstep(-aa, aa, missileSdf);
        float noseGlow = bodyMask * smoothstep(0.05, 0.65, p.y);
        float centerStripe = bodyMask * (1.0 - smoothstep(0.03, 0.11, abs(p.x))) * smoothstep(-0.12, 0.58, p.y);

        // Animated emerald plasma thruster exhaust plume trailing behind (-Y)
        float tailT = clamp((-0.08 - p.y) / 0.88, 0.0, 1.0);
        float flicker = 0.82 + 0.18 * sin(time * 36.0 + p.y * 18.0) + 0.08 * cos(time * 23.0 - p.y * 29.0);
        float plumeHalfW = mix(0.24, 0.02, pow(tailT, 0.75)) * flicker;
        float plumeW = 1.0 - smoothstep(plumeHalfW * 0.35, plumeHalfW, abs(p.x));
        float plumeLen = smoothstep(-0.98, -0.14, p.y) * (1.0 - smoothstep(-0.08, 0.06, p.y));
        float plumeMask = plumeW * plumeLen;
        float jetCore = (1.0 - smoothstep(plumeHalfW * 0.10, plumeHalfW * 0.48, abs(p.x))) * plumeLen * (1.0 - tailT * 0.75);

        // Soft outer plasma bloom around warhead & jet
        float warheadHalo = (1.0 - smoothstep(0.0, 0.42, max(missileSdf, 0.0))) * (0.42 + 0.14 * sin(time * 18.0));
        float tailHalo = exp(-dot(vec2(p.x * 2.5, (p.y + 0.34) * 1.25), vec2(p.x * 2.5, (p.y + 0.34) * 1.25)) * 3.8) * 0.55;
        float glowAlpha = max(max(warheadHalo, tailHalo), plumeMask * 0.92);

        vec3 outlineCol = vec3(0.04, 0.15, 0.06);
        vec3 hullCol = mix(vec3(0.14, 0.52, 0.22), vec3(0.10, 0.56, 0.42), barrage);
        vec3 limeCol = mix(vec3(0.32, 0.96, 0.28), vec3(0.26, 1.00, 0.64), barrage);
        vec3 hotCol = vec3(0.92, 1.00, 0.80);

        vec3 missileCol = mix(outlineCol, hullCol, bodyMask);
        missileCol = mix(missileCol, limeCol, noseGlow * 0.85);
        missileCol = mix(missileCol, hotCol, centerStripe * 0.78);

        vec3 plumeCol = mix(limeCol * 0.85, hotCol, clamp(jetCore * 1.25, 0.0, 1.0));
        float alpha = clamp(max(outlineMask, glowAlpha) * m._Color.a, 0.0, 1.0);
        if (alpha < 0.005) discard;
        vec3 finalCol = mix(plumeCol, missileCol, outlineMask);
        outColor = vec4(finalCol * m._Color.rgb, alpha);
    }
    else
    {
        // Mode 1: Procedural expanding green plasma explosion shockwave + turbulent energy core
        float r = length(p);
        float ang = atan(p.y, p.x);
        float fade = pow(1.0 - progress, 1.35);

        float ringR = mix(0.14, 0.90, pow(progress, 0.62));
        float ringW = mix(0.18, 0.055, progress);
        float wobble = 0.04 * sin(ang * 7.0 + time * 14.0) + 0.025 * cos(ang * 11.0 - time * 19.0);
        float dRing = abs(r - (ringR + wobble));
        float ringMask = (1.0 - smoothstep(ringW * 0.25, ringW, dRing)) * fade;

        // Inner boiling plasma flash (strong early, dissolves outward)
        float coreR = mix(0.56, 0.18, progress) + 0.06 * sin(ang * 5.0 - time * 16.0);
        float coreMask = (1.0 - smoothstep(0.0, max(coreR, 0.05), r)) * pow(1.0 - progress, 1.9);

        // Radial plasma streaks
        float rays = pow(max(0.0, 0.5 + 0.5 * sin(ang * 8.0 + progress * 4.0)), 4.0);
        float rayMask = rays * (1.0 - smoothstep(0.08, ringR * 1.05, r)) * (1.0 - progress) * 0.45;

        float alpha = clamp(max(max(ringMask, coreMask * 0.95), rayMask) * m._Color.a, 0.0, 1.0);
        if (alpha < 0.005) discard;

        vec3 outerCol = mix(vec3(0.14, 0.88, 0.24), vec3(0.14, 0.94, 0.58), barrage);
        vec3 midCol = mix(vec3(0.54, 1.00, 0.36), vec3(0.48, 1.00, 0.74), barrage);
        vec3 hotCol = vec3(0.94, 1.00, 0.86);

        vec3 col = mix(outerCol, midCol, clamp(ringMask * 0.9 + rayMask, 0.0, 1.0));
        col = mix(col, hotCol, clamp(coreMask * 1.15, 0.0, 1.0));
        outColor = vec4(col * m._Color.rgb, alpha);
    }
}
