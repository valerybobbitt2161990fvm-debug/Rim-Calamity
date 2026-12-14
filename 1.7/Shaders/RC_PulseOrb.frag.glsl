#version 450

layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Color; // @color @default = vec4(1.0,1.0,1.0,1.0)
    vec4 _PulseFx; // @default = vec4(0.0,0.0,1.0,0.0)
} m;

void main()
{
    vec2 p = vUv * 2.0 - 1.0;
    float time = m._PulseFx.x;
    float depthNorm = clamp(m._PulseFx.y, 0.0, 1.0); // 0 = primary orb, >0 = smaller split orbs
    float intensity = clamp(m._PulseFx.z, 0.2, 1.6);

    float r = length(p);
    float ang = atan(p.y, p.x);

    // Swirling violet plasma surface ripple
    float wave = 0.065 * sin(ang * 5.0 - time * 13.0) + 0.035 * cos(ang * 8.0 + time * 9.5);
    float orbR = mix(0.50, 0.44, depthNorm) + wave;
    float aa = max(fwidth(r), 0.018);

    float outlineMask = 1.0 - smoothstep(orbR + 0.055 - aa, orbR + 0.055 + aa, r);
    float bodyMask = 1.0 - smoothstep(orbR - aa, orbR + aa, r);
    float midMask = 1.0 - smoothstep(orbR * 0.66 - aa, orbR * 0.66 + aa, r);
    float coreMask = 1.0 - smoothstep(orbR * 0.36 - aa, orbR * 0.36 + aa, r);

    // Crackling outer purple-cyan pulse ring & halo
    float ringR = 0.66 + 0.06 * sin(time * 16.0 + ang * 4.0);
    float ringArc = (1.0 - smoothstep(0.02, 0.085, abs(r - ringR))) * (0.45 + 0.55 * sin(ang * 3.0 + time * 11.0));
    float halo = (1.0 - smoothstep(0.32, 0.96, r)) * (0.48 + 0.14 * sin(time * 14.0)) * intensity;

    vec3 outlineCol = vec3(0.14, 0.03, 0.24);
    vec3 deepPurple = vec3(0.56, 0.14, 0.94);
    vec3 neonMagenta = mix(vec3(0.88, 0.30, 1.00), vec3(0.76, 0.46, 1.00), depthNorm);
    vec3 hotCore = vec3(1.00, 0.90, 1.00);
    vec3 sparkCol = mix(vec3(0.78, 0.28, 1.00), vec3(0.42, 0.86, 1.00), 0.28);

    vec3 orbCol = mix(outlineCol, deepPurple, bodyMask);
    orbCol = mix(orbCol, neonMagenta, midMask);
    orbCol = mix(orbCol, hotCore, coreMask);

    float glowAlpha = max(halo, ringArc * 0.58);
    float alpha = clamp(max(outlineMask, glowAlpha) * m._Color.a, 0.0, 1.0);
    if (alpha < 0.005) discard;
    vec3 finalCol = mix(sparkCol, orbCol, outlineMask);
    outColor = vec4(finalCol * m._Color.rgb, alpha);
}
