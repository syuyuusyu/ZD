shader_type canvas_item;
render_mode unshaded;

uniform float motion_time = 0.0;
varying vec2 wind;
varying float opacity;

void vertex() {
    wind = vec2(0.0);
    opacity = COLOR.a;
    // Red marks park trees and stores their atlas row. Keep the lower canopy near the roots still.
    if (COLOR.g == 0.0 && COLOR.b == 0.0) {
        float row = COLOR.r;
        wind.x = 0.72 - (UV.y * 2.0 - row);
        float phase = VERTEX.x * 0.013 + VERTEX.y * 0.007;
        wind.y = 0.017 * sin(1.65 * motion_time - phase)
               + 0.006 * sin(3.1 * motion_time - phase * 1.7);
        COLOR.rgb = vec3(1.0);
    }
}

void fragment() {
    vec2 uv = UV;
    float left = floor(UV.x * 2.0) * 0.5;
    uv.x += wind.y * smoothstep(0.0, 0.65, wind.x);
    COLOR = texture(TEXTURE, uv) * opacity;
    if (uv.x < left || uv.x > left + 0.5) COLOR.a = 0.0;
}
