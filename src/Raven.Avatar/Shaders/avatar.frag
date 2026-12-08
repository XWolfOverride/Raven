#version 450
layout(set = 0, binding = 0) uniform sampler2D tex;

layout(push_constant) uniform PC {
    mat4 vp;
    vec4 color;
    vec4 prm;
} pc;

layout(location = 0) in vec3 vNor;
layout(location = 1) in vec2 vUv;
layout(location = 0) out vec4 outColor;

void main() {
    vec4 c = pc.color * texture(tex, vUv);
    if (pc.prm.y == 1.0 && c.a < pc.prm.x) discard;
    float a = pc.prm.y == 2.0 ? c.a : 1.0;
    vec3 n = normalize(vNor);
    if (!gl_FrontFacing) n = -n;
    float shade = 0.62 + 0.38 * max(0.0, dot(n, normalize(vec3(0.35, 0.55, 0.75))));
    outColor = vec4(min(c.rgb * shade, vec3(1.0)) * a, a);   // alfa premultiplicado
}
