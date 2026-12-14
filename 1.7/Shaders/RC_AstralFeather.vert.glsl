#version 450
layout(location=0) in vec3 inPosition; // @vertex Position required
layout(location=2) in vec4 inColor; // @vertex Color required
layout(push_constant) uniform Push { mat4 modelMatrix; } push;
layout(set=0,binding=0) uniform VertexUniforms { mat4 ViewProj; } uVertex;
layout(set=2,binding=0) uniform MaterialUniforms {
 vec4 _Color; // @color @default = vec4(1.0,1.0,1.0,1.0)
} m;
layout(location=0) out vec4 vColor;
void main(){gl_Position=uVertex.ViewProj*push.modelMatrix*vec4(inPosition,1.0);vColor=inColor*m._Color;}
