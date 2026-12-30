// TerrainLayer uploads natural rock, water and forest in RGB.
// Alpha bytes are 0 for dirt, 64 for solid sites, 128 for grass and 255 for deposits.
uniform sampler2D cells : filter_linear, repeat_disable;
uniform bool isometric = true;
uniform bool has_grass = false;
uniform bool has_rock = true;
uniform bool show_grid = false;
uniform vec4 town_bounds = vec4(0.0);
uniform sampler2D town_paving : source_color, filter_linear_mipmap, repeat_enable;
uniform float motion_time = 0.0;
varying vec2 world;

void vertex() {
    world = VERTEX;
}

// Inverse of the game's 64 x 32 diamond projection. R is rock and G is water.
vec2 logical(vec2 p) {
    if (!isometric) return p / 40.0;
    return vec2(p.x, -p.x) / 64.0 + p.y / 32.0;
}

vec2 coverage(vec2 p) {
    return textureLod(cells, logical(p) / vec2(textureSize(cells, 0)), 0.0).rg;
}

vec3 map_grid(vec3 color, vec2 p) {
    // Weathered crossing and square, painted only on the town's reserved dirt.
    if (town_bounds.z > 0.0) {
        vec2 q = logical(p) - town_bounds.xy;
        vec2 d = abs(q);
        vec2 edge = town_bounds.zw - d;
        if (min(edge.x, edge.y) > 0.0) {
            vec3 tar = texture(town_paving, q / 6.0).rgb;
            float wear = texture(town_paving, q / 13.0 + 0.17).r;
            float fade = smoothstep(0.0, 2.8, min(edge.x, edge.y) + (wear - 0.5) * 2.0);
            float lane = min(d.x, d.y);
            float curb = 1.0 - smoothstep(0.04, 0.13, abs(lane - 1.65));
            float path = 1.0 - smoothstep(1.55, 2.4, lane + (wear - 0.5) * 0.6);
            float plaza = 1.0 - smoothstep(3.2, 4.0, max(d.x, d.y));
            vec3 paving = tar * vec3(0.84, 0.79, 0.82) + 0.06 + curb * 0.16 * (1.0 - plaza);
            color = mix(color, paving, fade * (0.21 + 0.56 * max(path, plaza)));
        }
    }
    if (show_grid) {
        vec2 grid = logical(p);
        vec4 cell = texelFetch(cells, ivec2(floor(grid)), 0);
        bool ruin = abs(cell.w - 0.251) < 0.01;
        vec3 tint = ruin ? vec3(0.94, 0.09, 0.12)
                : cell.x > 0.5 ? vec3(0.90, 0.25, 0.10)
                : cell.y > 0.5 ? vec3(0.10, 0.70, 0.85)
                : cell.z > 0.5 ? vec3(0.20, 0.64, 0.23)
                : cell.w > 0.75 ? vec3(0.65, 0.35, 0.90) : vec3(1.0, 0.90, 0.60);
        vec2 distance_px = abs(fract(grid + 0.5) - 0.5) / fwidth(grid);
        float line = 1.0 - smoothstep(0.0, 0.9, min(distance_px.x, distance_px.y));
        color = mix(mix(color, tint, ruin ? 0.72 : 0.35), vec3(0.08, 0.06, 0.05), 0.47 * line);
    }
    return color;
}
