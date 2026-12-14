#version 450

layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;
layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Color; // @color @default = vec4(1.0,1.0,1.0,1.0)
    vec4 _ChargeFx; // @default = vec4(0.0,1.0,0.0,0.0)
} m;

void main()
{
    // X starts at the guardian. Measure the moving tip in cells so long and short dashes have the same edge softness.
    float age = clamp(m._ChargeFx.x, 0.0, 1.0);
    if (age <= 0.0) discard;
    float lengthCells = max(0.1, m._ChargeFx.y);
    float reach = smoothstep(0.0, 0.65, age);
    float behindTip = (reach - vUv.x) * lengthCells;
    float tipAA = max(fwidth(vUv.x) * lengthCells, 0.04);
    float reveal = smoothstep(-tipAA, 0.20 + tipAA, behindTip);

    float across = abs(2.0 * vUv.y - 1.0);
    float sideAA = max(fwidth(vUv.y), 0.015);
    float filament = 1.0 - smoothstep(0.16 - sideAA, 0.34 + sideAA, across);
    float halo = 1.0 - smoothstep(0.10, 0.96, across);
    float head = (1.0 - smoothstep(0.16, 1.12, abs(behindTip))) * (1.0 - smoothstep(0.63, 0.74, age));
    float alpha = m._Color.a * reveal * (0.71 * filament + 0.27 * halo);
    if (alpha < 0.003) discard;

    vec3 tint = mix(m._Color.rgb, vec3(1.0), filament * (0.18 + 0.50 * head));
    outColor = vec4(tint, alpha);
}
