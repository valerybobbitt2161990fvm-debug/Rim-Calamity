#version 450
layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;
layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Color; // @color @default = vec4(1.0,1.0,1.0,1.0)
    vec4 _WulfrumFx; // @default = vec4(0.0,0.0,11.0,0.07)
} m;
layout(set = 2, binding = 1) uniform sampler2D _MainTex;

float lamp(vec2 uv)
{
    vec4 t = texture(_MainTex, uv);
    // The original lime lenses/indicator lights; olive armor has no such chroma.
    return t.a * smoothstep(0.035, 0.10, t.g-t.r) * smoothstep(0.18, 0.32, t.g-t.b) * smoothstep(0.30, 0.55, t.g);
}
void main()
{
    float time = m._WulfrumFx.x;
    if (m._WulfrumFx.y < 0.5)
    {
        float radius = max(0.1, m._WulfrumFx.z);
        float distance = length(vUv * 2.0 - 1.0) * (radius + 0.3);
        float aa = max(fwidth(distance), 0.012);
        float edge = abs(distance-radius);
        float line = 1.0-smoothstep(m._WulfrumFx.w, m._WulfrumFx.w+aa, edge);
        float halo = 1.0-smoothstep(0.02, 0.27+aa, edge);
        float pulse = 0.88+0.12*sin(time*3.0);
        float alpha = (line*0.83+halo*0.12)*pulse;
        if (alpha < 0.004) discard;
        outColor = vec4(mix(vec3(0.02,0.45,1.0),vec3(0.15,0.80,1.0),line),alpha);
    }
    else
    {
        // Sprite textures use the native cutout shader's vertically flipped UV convention.
        vec2 uv = vec2(vUv.x, 1.0-vUv.y);
        float mask = lamp(uv);
        float glow = 0.0;
        // Small local bloom around each lens, never an outline around the entire robot.
        for (int i=0;i<8;i++)
        {
            float a=float(i)*0.78539816;
            vec2 dir=vec2(cos(a),sin(a));
            glow += lamp(uv+dir*0.012)*0.075+lamp(uv+dir*0.026)*0.0375;
        }
        float pulse=0.82+0.18*sin(time*4.0);
        float alpha=clamp(mask+glow*0.42*m._WulfrumFx.z*pulse,0.0,1.0);
        if(alpha<0.004)discard;
        float brightness=texture(_MainTex,uv).g;
        vec3 blue=mix(vec3(0.015,0.28,0.92),vec3(0.48,0.94,1.0),smoothstep(0.50,1.0,brightness));
        outColor=vec4(mix(vec3(0.03,0.50,1.0),blue,mask)*pulse,alpha);
    }
}
