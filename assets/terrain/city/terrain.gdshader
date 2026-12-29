shader_type canvas_item;
render_mode unshaded;

#include "res://assets/terrain/map_grid.gdshaderinc"

uniform sampler2D paving : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D canal : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D slabs : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D asphalt : source_color, filter_linear_mipmap, repeat_disable;
uniform vec4 road;
uniform vec4 fronts;

vec2 tile(vec2 uv) {
    return 1.0 - abs(mod(uv, 2.0) - 1.0);
}

// Restrict the paved apron to the two actual roadside entrances.
float apron(vec2 p, vec2 lot, float radius) {
    float side = abs(p.x - lot.x);
    float reach = max(-p.y * sign(lot.y), abs(p.y) - abs(lot.y));
    return 1.0 - smoothstep(-0.28, 0.16, max(side - radius, reach));
}

vec3 street(vec3 ground, vec2 g) {
    vec2 delta = road.zw - road.xy;
    vec2 p = g - road.xy;
    vec2 shop = fronts.xy - road.xy, station = fronts.zw - road.xy;
    if (delta.x == 0.0) {
        p = p.yx;
        shop = shop.yx;
        station = station.yx;
    }
    float side = abs(p.y);
    float end = min(p.x, delta.x + delta.y - p.x);
    if (road.x < 0.0 || side > 6.0 || end < -0.5) return ground;
    vec3 tar = texture(asphalt, tile(g / 5.2)).rgb;
    float driveway = max(apron(p, shop, 1.15), apron(p, station, 1.85));
    ground = mix(ground, tar, driveway * 0.58);
    if (side > 1.5) return ground;
    float paint = smoothstep(0.35, 0.66, tar.r);
    float dash = step(0.32, fract(p.x * 0.63)) * (1.0 - smoothstep(0.03, 0.065, side));
    float stripe = 1.0 - smoothstep(0.015, 0.05, abs(side - 1.0));
    float crossing = step(0.43, fract(p.y * 4.0)) * (1.0 - smoothstep(0.23, 0.28, abs(end - 5.0)));
    tar = mix(tar, vec3(0.96, 0.70, 0.23), paint * dash);
    tar = mix(tar, vec3(0.97, 0.93, 0.80), paint * max(stripe, crossing));
    float curb = smoothstep(1.12, 1.16, side);
    float joint = step(0.94, fract(p.x * 1.5)) * 0.19;
    tar = mix(tar, ground * (0.69 + 0.32 * step(1.24, side) - joint), curb);
    return mix(ground, tar, smoothstep(-0.45, 0.87, end + 1.7 * (tar.g - 0.48)));
}

void fragment() {
    vec2 g = logical(world);
    vec4 mask = textureLod(cells, g / vec2(textureSize(cells, 0)), 0.0);
    vec4 cell = texelFetch(cells, ivec2(floor(g)), 0);
    vec3 base = texture(paving, tile(g / 11.0)).rgb;
    vec3 tar = texture(asphalt, tile(g / 9.0 + 0.31)).rgb;
    float wear = texture(paving, tile(g / 28.0)).g + 0.17 * (tar.r - 0.5);
    vec2 slabs_uv = abs(fract(g * 0.8 + 0.27) - 0.5);
    float joint = smoothstep(0.467, 0.5, max(slabs_uv.x, slabs_uv.y));
    float dust = smoothstep(0.645, 0.81, wear);
    vec3 pavement = mix(base * vec3(0.88, 0.95, 1.05), tar, 0.29) * (1.0 - joint * 0.16);
    vec3 color = mix(pavement, base * vec3(0.99, 0.99, 0.98), dust * 0.82);
    color *= mix(vec3(1.0), vec3(0.53, 0.64, 0.45), smoothstep(0.0, 0.9, mask.b));
    if (has_grass && abs(cell.a - 0.502) < 0.01) color *= vec3(0.88, 0.98, 0.86);
    color *= 1.0 - 0.22 * smoothstep(0.52, 1.0, mask.a);
    color = street(color, g);
    if (abs(cell.a - 0.251) < 0.01) {
        float rubble = 1.0 - smoothstep(0.025, 0.135, abs(mask.a - 0.251));
        color = mix(color, texture(slabs, tile(g / 6.0)).rgb * 0.74, 0.25 + 0.56 * rubble);
    }

    // The top of the quay ends at the water cell, the dark return faces the canal.
    if (mask.g > 0.01) {
        float dist = mask.g - 0.5;
        vec2 wave = world / vec2(45.0, 9.0);
        vec2 drift = vec2(sin(wave.y + motion_time), cos(wave.x - 1.27 * motion_time));
        drift *= vec2(4.6, 1.7) * smoothstep(0.09, 0.38, dist);
        vec3 water = texture(canal, tile((world + drift) / vec2(460.0, 245.0))).rgb;
        water += vec3(0.09, 0.16, 0.15) * smoothstep(0.42, 0.62, water.g)
            * (0.5 + 0.5 * sin(wave.y * 2.4 + wave.x + 1.6 * motion_time));
        float seam = step(0.94, fract(g.x + g.y + 0.13));
        vec3 stone = base * vec3(0.83, 0.92, 1.01) * (1.0 - 0.31 * seam);
        stone *= 0.58 + 0.55 * smoothstep(-0.27, -0.21, dist);
        stone *= 1.0 - 0.57 * smoothstep(-0.065, -0.03, dist);
        float quay = smoothstep(-0.31, -0.28, dist) * (1.0 - smoothstep(0.01, 0.28, mask.r));
        color = mix(color, stone, quay);
        water += vec3(0.12, 0.20, 0.14) * (1.0 - smoothstep(0.10, 0.48, dist));
        color = mix(color, water, smoothstep(0.045, 0.085, dist));
    }
    vec2 shade_grid = logical(world - vec2(14.0, 7.0));
    vec2 size = vec2(textureSize(cells, 0));
    vec4 cast = textureLod(cells, shade_grid / size, 0.0);
    float tag = textureLod(cells, (floor(shade_grid) + 0.5) / size, 0.0).a;
    float site = isometric && abs(tag - 0.251) < 0.01
        ? 0.76 * (1.0 - smoothstep(0.03, 0.14, abs(cast.a - 0.251))) : 0.0;
    float shadow = max(smoothstep(0.09, 0.65, cast.r + 0.65 * cast.b), site);
    color *= mix(vec3(1.0), vec3(0.61, 0.59, 0.68), shadow);
    COLOR = vec4(map_grid(color, world), 1.0);
}
