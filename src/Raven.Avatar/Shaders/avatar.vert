#version 450
// Avatar: la piel ya viene aplicada desde la CPU; aquí solo se proyecta.
layout(location = 0) in vec3 inPos;
layout(location = 1) in vec3 inNor;
layout(location = 2) in vec2 inUv;

layout(push_constant) uniform PC {
    mat4 vp;      // System.Numerics (filas): GLSL la ve transpuesta, lo que equivale a v * M
    vec4 color;   // color base del material
    vec4 prm;     // x = corte alfa, y = modo (0 opaco, 1 máscara, 2 mezcla)
} pc;

layout(location = 0) out vec3 vNor;
layout(location = 1) out vec2 vUv;

void main() {
    vNor = inNor;
    vUv = inUv;
    gl_Position = pc.vp * vec4(inPos, 1.0);
}
