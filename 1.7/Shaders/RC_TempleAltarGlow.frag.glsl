#version 450

layout(location = 0) in vec4 vColor;
layout(location = 1) in vec2 vUv;
layout(location = 0) out vec4 outColor;

// This layout intentionally matches the vertex stage and is exactly 32 bytes.
// _AltarFx: game-time seconds, clockwise angle in radians, brightness, reserved.
layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Color; // @color @default = vec4(1.0,1.0,1.0,1.0)
    vec4 _AltarFx; // @default = vec4(0.0,0.0,1.0,0.0)
} m;

float boxDistance(vec2 p, vec2 halfSize)
{
    vec2 d = abs(p) - halfSize;
    return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0);
}

float chakanaDistance(vec2 p)
{
    // The unions make broad, stepped shoulders rather than a thin plus sign.
    float vertical = boxDistance(p, vec2(0.105, 0.320));
    float shoulder = boxDistance(p, vec2(0.225, 0.225));
    float horizontal = boxDistance(p, vec2(0.320, 0.105));
    float body = min(min(vertical, shoulder), horizontal);
    return max(body, -boxDistance(p, vec2(0.060)));
}

void main()
{
    vec2 p = vUv - vec2(0.5);
    float angle = m._AltarFx.y;
    float c = cos(angle), s = sin(angle);
    // After the vertex UV flip, +x is screen right and +y is screen down.
    // Inverse sampling rotation below makes a POSITIVE angle turn the visible
    // glyph CLOCKWISE. The quad stays full-width and front-facing throughout.
    vec2 q = vec2(c * p.x + s * p.y, -s * p.x + c * p.y);

    float d = chakanaDistance(q);
    float aa = max(fwidth(d), 0.0008);
    float bodyMask = 1.0 - smoothstep(-aa, aa, d);
    float edgeLine = 1.0 - smoothstep(0.005, 0.005 + aa * 1.5, abs(d));
    float edgeAura = exp(-abs(d) * 75.0);
    float outerGlow = exp(-max(d, 0.0) * 49.0) * (1.0 - bodyMask);

    float t = m._AltarFx.x;
    float edgeAngle = atan(q.y, q.x);
    // One soft highlight travels around the outline; no sparks or extra rings.
    float sweep = pow(0.5 + 0.5 * cos(edgeAngle - t * 0.85), 12.0);
    float warmth = clamp(0.55 - q.y * 0.60 + q.x * 0.18, 0.0, 1.0);
    vec3 amber = vec3(1.00, 0.47, 0.08);
    vec3 gold = vec3(1.00, 0.77, 0.30);
    vec3 whiteGold = vec3(1.00, 0.95, 0.72);

    float fillAlpha = bodyMask * 0.34;
    float rimAlpha = edgeLine * (0.48 + 0.16 * sweep) + edgeAura * 0.13;
    float glowAlpha = outerGlow * 0.11;
    float weight = fillAlpha + rimAlpha + glowAlpha;
    vec3 color = (mix(amber, gold, warmth) * fillAlpha
        + mix(gold, whiteGold, 0.68 + 0.32 * sweep) * rimAlpha
        + amber * glowAlpha) / max(weight, 0.0001);

    float alpha = min(weight, 0.94) * m._Color.a * vColor.a;
    if (alpha < 0.002) discard;
    color *= m._Color.rgb * vColor.rgb * max(m._AltarFx.z, 0.0);
    // Straight-alpha output for SrcAlpha / OneMinusSrcAlpha blending. There is
    // no environment-light multiplier: this is a self-lit, restrained overlay.
    outColor = vec4(clamp(color, 0.0, 1.0), alpha);
}
