shader_type canvas_item;
render_mode unshaded;

uniform float motion_time = 0.0;
varying float sway;
varying vec4 tint;

void vertex() {
    tint = COLOR;
    float phase = VERTEX.x * 0.018 + VERTEX.y * 0.006;
    sway = 0.0013 * sin(1.6 * motion_time + phase) + 0.0006 * sin(3.1 * motion_time - phase);
}

void fragment() {
    vec2 uv = UV;
    // The first two sprites of the third row are the leafy canopies.
    if (uv.x < 0.25 && uv.y > 2.0 / 6.0 && uv.y < 0.5) {
        uv.x += sway * (1.0 - smoothstep(0.05, 0.72, uv.y * 6.0 - 2.0));
    }
    vec4 ink = texture(TEXTURE, uv);
    // Let the street show through the halo baked against the sheet's dark backdrop.
    if (uv.y > 5.0 / 6.0 && uv.x < 0.125) {
        float glow = smoothstep(0.0, 0.26, ink.r - ink.b);
        ink.a *= smoothstep(0.08, 0.23, ink.r + abs(ink.r - ink.b));
        ink.rgb += vec3(0.34, 0.19, 0.02) * glow;
    }
    COLOR = ink * tint;
}
