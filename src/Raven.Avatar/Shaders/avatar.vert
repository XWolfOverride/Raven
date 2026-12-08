#version 450
// Avatar: la piel (huesos) se aplica aquí; la CPU solo sube las matrices de las articulaciones.
layout(location = 0) in vec3 inPos;
layout(location = 1) in vec3 inNor;
layout(location = 2) in vec2 inUv;
layout(location = 3) in uvec4 inJoints;
layout(location = 4) in vec4 inWeights;

layout(push_constant) uniform PC {
    mat4 vp;      // System.Numerics (filas): GLSL la ve transpuesta, lo que equivale a v * M
    vec4 color;   // color base del material
    vec4 prm;     // x = corte alfa, y = modo (0 opaco, 1 máscara, 2 mezcla), z = primera matriz de articulación
} pc;

// IBM * mundo de cada articulación (o la matriz del nodo si la malla no tiene piel)
layout(std430, set = 1, binding = 0) readonly buffer Joints { mat4 joint[]; };

layout(location = 0) out vec3 vNor;
layout(location = 1) out vec2 vUv;

void main() {
    int b = int(pc.prm.z);
    mat4 skin = inWeights.x * joint[b + int(inJoints.x)]
              + inWeights.y * joint[b + int(inJoints.y)]
              + inWeights.z * joint[b + int(inJoints.z)]
              + inWeights.w * joint[b + int(inJoints.w)];
    vNor = mat3(skin) * inNor;
    vUv = inUv;
    gl_Position = pc.vp * (skin * vec4(inPos, 1.0));
}
