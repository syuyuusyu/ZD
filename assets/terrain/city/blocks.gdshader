shader_type canvas_item;
render_mode unshaded;

uniform sampler2D slabs : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D facades : source_color, filter_linear_mipmap, repeat_disable;

vec2 mirror_uv(vec2 p) {
    return 1.0 - abs(mod(p, 2.0) - 1.0);
}

void fragment() {
    // Green marks the shared horizontal surface. Red stores directional light on walls.
    vec3 color;
    if (COLOR.g > 0.5) {
        // Break up reflected girders at tile joins without moving the outer wall.
        vec2 a = mirror_uv(UV);
        vec2 b = mirror_uv(vec2(-UV.y, UV.x) * 0.89 + vec2(0.36, 0.57));
        vec2 edge = abs(a - 0.5);
        float blend = smoothstep(0.365, 0.475, max(edge.x, edge.y));
        color = mix(texture(slabs, a).rgb, texture(slabs, b).rgb, blend);
    } else {
        color = texture(facades, UV).rgb * COLOR.r;
    }
    COLOR = vec4(color, COLOR.a);
}
