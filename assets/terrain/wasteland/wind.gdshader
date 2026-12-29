shader_type canvas_item;
render_mode unshaded;

uniform float motion_time = 0.0;
varying vec2 wind;
varying float opacity;

void vertex() {
    wind = vec2(0.0);
    opacity = COLOR.a;
    // On tree quads the red channel selects the top or bottom atlas row.
    if (COLOR.g == 0.0 && COLOR.b == 0.0) {
        float phase = VERTEX.x * 0.013 + VERTEX.y * 0.007;
        wind.x = 0.72 - (UV.y * 2.0 - COLOR.r);
        wind.y = 0.017 * sin(1.65 * motion_time - phase)
               + 0.006 * sin(3.1 * motion_time - phase * 1.7);
        COLOR.rgb = vec3(1.0);
    }
}

void fragment() {
    if (wind.x > 0.0) {
        // Bend progressively above the trunk, keeping roots and contact shadows fixed.
        float offset = wind.y * smoothstep(0.0, 0.65, wind.x);
        vec2 uv = UV;
        float left = floor(UV.x * 2.0) * 0.5;
        uv.x += offset;
        COLOR = texture(TEXTURE, uv) * opacity;
        if (uv.x < left || uv.x > left + 0.5) COLOR.a = 0.0;
    }
}
