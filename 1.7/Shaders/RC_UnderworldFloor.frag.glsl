#version 450

layout(location = 1) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Color; // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
    float _TileScale; // @default = 1.0
} uMaterial;

layout(set = 2, binding = 1) uniform sampler2D _MainTex;

void main()
{
    // The native terrain pattern spans 16 cells. XML controls its density.
    vec2 uv = vec2(vUv.x, -vUv.y) * (uMaterial._TileScale / 16.0);
    outColor = texture(_MainTex, uv) * uMaterial._Color;
}
