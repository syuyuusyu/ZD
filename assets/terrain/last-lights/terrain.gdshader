shader_type canvas_item;
render_mode unshaded;

#include "res://assets/terrain/map_grid.gdshaderinc"

uniform sampler2D ground : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D river : source_color, filter_linear_mipmap, repeat_disable;
uniform vec4 road;
uniform vec4 fronts;

vec2 mirror_uv(vec2 p) {
    return 1.0 - abs(mod(p, 2.0) - 1.0);
}

// Each swatch is a rectified diamond. Leave a small inset for the mip filter.
vec3 surface(vec2 slot, vec2 uv) {
    return texture(ground, (slot + 0.035 + 0.93 * mirror_uv(uv)) / vec2(4.0, 2.0)).rgb;
}

float driveway(vec2 p, vec2 site, float half_width) {
    float reach = abs(site.y) * 0.5;
    vec2 d = abs(p - vec2(site.x, site.y * 0.5)) - vec2(half_width, reach);
    return 1.0 - smoothstep(-0.26, 0.34, max(d.x, d.y));
}

void fragment() {
    vec2 p = logical(world);
    vec2 extent = vec2(textureSize(cells, 0));
    vec4 mask = textureLod(cells, p / extent, 0.0);
    vec4 cell = texelFetch(cells, ivec2(floor(p)), 0);
    vec3 gravel = surface(vec2(2, 0), p / 2.7);
    vec2 offset = 0.22 * sin(p.yx * 0.63) + 0.16 * cos(p * 0.92);
    vec3 grass = surface(vec2(0, 0), (p + offset) / 3.2);
    vec3 asphalt = surface(vec2(2, 1), p / 4.0);
    float wear = 0.5 + 0.18 * sin(p.x * 0.57 + sin(p.y * 0.34))
        + 0.23 * cos(p.y * 0.45 + p.x * 0.18) + 0.45 * (gravel.b - 0.4);
    vec3 color = mix(asphalt, gravel * 0.76, smoothstep(0.21, 0.67, wear));
    color = mix(color, surface(vec2(1, 0), p / 4.2), smoothstep(0.66, 0.98, wear));
    color = mix(color, surface(vec2(0, 1), p / 3.4), 1.0 - smoothstep(0.05, 0.29, wear));
    color = mix(vec3(0.14, 0.245, 0.30), color, 0.36) + (grass - 0.25) * 0.12;
    if (has_grass) {
        float sod = 1.0 - smoothstep(0.08, 0.44, abs(mix(mask.a, cell.a, 0.32) - 0.502));
        vec3 lawn = mix(vec3(0.14, 0.335, 0.285), grass, 0.35);
        color = mix(color, lawn + (gravel - 0.33) * 0.13, sod);
    }
    color = mix(color, grass * 0.72, smoothstep(0.0, 0.85, mask.b));
    if (cell.a > 0.75) color = mix(color, gravel * 0.65, 0.55);

    if (road.x >= 0.0 && distance(p, (road.xy + road.zw) * 0.5) < 15.0) {
        vec2 q = p - road.xy;
        vec2 market = fronts.xy - road.xy;
        vec2 depot = fronts.zw - road.xy;
        if (road.x == road.z) {
            q = q.yx;
            market = market.yx;
            depot = depot.yx;
        }
        float edge = max(abs(q.y) - 1.5, abs(q.x - 11.0) - 11.5);
        float dash = step(0.46, fract(q.x * 1.38)) * (1.0 - smoothstep(0.015, 0.042, abs(q.y)));
        vec3 lane = mix(mix(vec3(0.23, 0.31, 0.42), asphalt, 0.28), vec3(0.87, 0.61, 0.23), 0.80 * dash);
        vec3 path = surface(vec2(3, 0), p / 2.1);
        float entrance = max(driveway(q, market, 1.4), driveway(q, depot, 2.1));
        color = mix(color, path, entrance * 0.73);
        lane = mix(lane, path, smoothstep(1.10, 1.16, abs(q.y)));
        color = mix(color, lane, 1.0 - smoothstep(-0.08, 0.08, edge));
        // Warm pools along the lamps on both shoulders.
        vec2 light = vec2(mod(q.x + 1.5, 5.0) - 2.5, abs(q.y) - 1.65);
        color += vec3(0.59, 0.32, 0.05) * exp(-dot(light, light) * 1.35) * step(abs(q.x - 11.0), 11.5);
    }
    if (abs(cell.a - 0.251) < 0.01) color = surface(vec2(1, 1), p / 4.0) * 0.74;
    if (mask.r > 0.0) {
        vec3 debris = surface(vec2(3, 1), p / 2.8);
        color = mix(color, mix(vec3(0.053, 0.092, 0.112), debris, 0.32), smoothstep(0.26, 0.55, mask.r));
    }
    if (mask.g > 0.01) {
        vec2 uv = world / vec2(143.0, 66.0);
        float phase = sin(world.y * 0.32 + motion_time * 1.5 + sin(world.x * 0.05));
        uv.x += 0.028 * phase + 0.14 * sin(uv.y * 3.6);
        uv.y += 0.012 * sin(world.x * 0.08 - motion_time);
        vec3 water = texture(river, mirror_uv(uv)).rgb;
        float shimmer = 0.55 + 0.27 * sin(uv.x * 4.18 + sin(uv.y)) + 0.18 * phase;
        water = mix(vec3(0.018, 0.20, 0.29), water, 0.61 * shimmer);
        vec3 edge = mix(vec3(0.30, 0.39, 0.46), vec3(0.045, 0.10, 0.15), smoothstep(0.31, 0.38, mask.g));
        edge *= 1.0 - 0.35 * step(0.93, fract(p.x + p.y));
        color = mix(color, edge, smoothstep(0.17, 0.23, mask.g));
        color = mix(color, water, smoothstep(0.48, 0.54, mask.g));
    }
    COLOR = vec4(map_grid(color, world), 1.0);
}
