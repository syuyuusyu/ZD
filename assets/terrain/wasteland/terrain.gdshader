shader_type canvas_item;
render_mode unshaded;

#include "res://assets/terrain/map_grid.gdshaderinc"

uniform sampler2D salt : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D brine : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D mesa : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D cliff : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D asphalt : source_color, filter_linear_mipmap, repeat_disable;
uniform vec4 road;
uniform vec4 buildings;
uniform vec2 hull;
uniform bool along_x;

float hash(vec2 p) {
    vec3 q = fract(p.xyx * vec3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return fract((q.x + q.y) * q.z);
}

float grain(vec2 p) {
    vec2 a = floor(p);
    vec2 t = smoothstep(vec2(0.0), vec2(1.0), fract(p));
    return mix(mix(hash(a), hash(a + vec2(1, 0)), t.x),
               mix(hash(a + vec2(0, 1)), hash(a + vec2(1, 1)), t.x), t.y);
}

// Mirror at the texture perimeter so both sides of a join sample identical texels.
vec2 tile(vec2 uv) {
    return 1.0 - abs(mod(uv, 2.0) - 1.0);
}

vec3 ruins(vec3 sand, vec2 p, float chips) {
    vec2 grid = logical(p);
    vec2 keel = grid - hull;
    if (!along_x) keel = keel.yx;
    if (hull.x >= 0.0 && abs(keel.x) < 7.0 && abs(keel.y) < 3.0) {
        float salt_edge = length(keel / vec2(6.2, 2.05)) + 0.17 * (grain(p / 8.0) - 0.5);
        sand = mix(sand, vec3(0.97, 0.88, 0.76), 0.6 * (1.0 - smoothstep(0.9, 1.18, salt_edge)));
        float shade = length((keel - vec2(0.4, -0.2)) / vec2(6.0, 1.75));
        sand *= 0.55 + 0.45 * smoothstep(0.82, 1.16, shade);
    }
    vec2 delta = road.zw - road.xy;
    vec2 local = grid - road.xy;
    vec2 pump = grid - buildings.xy;
    vec2 mill = grid - buildings.zw;
    if (delta.x == 0.0) {
        local = local.yx;
        pump = pump.yx;
        mill = mill.yx;
    }
    float across = abs(local.y);
    float end = min(local.x, delta.x + delta.y - local.x);
    if (across > 10.0 || end < -0.5 || road.x < 0.0) return sand;
    float base = min(max(abs(pump.x), abs(pump.y)) - 1.85, max(abs(mill.x), abs(mill.y)) - 2.55);
    sand *= 0.61 + 0.39 * smoothstep(-0.4, 0.65, base + 0.23 * chips);
    // Sand drifts cover the outer edges of both disused driveways.
    float entrance = min(max(abs(pump.x) - 1.05, abs(pump.y + local.y) - 5.0),
                         max(abs(mill.x) - 1.4, abs(mill.y + local.y) - 6.0));
    if (across > 1.45 && entrance > 0.6) return sand;
    float dust = grain(local * vec2(0.8, 1.4));
    float wear = 0.42 * (dust - 0.5) + 0.17 * (chips - 0.5);
    float intact = smoothstep(-0.04, 0.06, min(0.94 - across, end * 0.29) + wear);
    float paint = smoothstep(0.1, 0.6, chips) * smoothstep(0.06, 0.52, dust);
    float dash = step(0.42, fract(local.x * 0.6)) * (1.0 - smoothstep(0.026, 0.065, across));
    float edge = 1.0 - smoothstep(0.012, 0.041, abs(across - 0.78));
    vec3 tar = texture(asphalt, tile(local / 5.2)).rgb;
    float apron = (1.0 - smoothstep(-0.42, 0.35, entrance + wear)) * (0.75 - 0.5 * dust);
    sand = mix(sand, tar, apron);
    tar = mix(tar, vec3(0.96, 0.73, 0.33), dash * paint);
    tar = mix(tar, vec3(0.95, 0.88, 0.73), edge * paint * 0.72);
    float drift = smoothstep(0.6, 1.0, dust + 0.15 * chips);
    float shoulder = (1.0 - smoothstep(0.9, 1.35, across)) * smoothstep(-0.45, 0.4, end);
    return mix(sand * (1.0 - shoulder * 0.21), tar, intact * (0.95 - 0.76 * drift));
}

vec3 ground(vec2 p) {
    vec2 weight = coverage(p);
    float chips = grain(p * vec2(0.41, 0.69));
    float ripple = (grain(p / 10.0) - 0.5) * 0.17 + (chips - 0.5) * 0.09;
    float bank = (coverage(p + vec2(15, 0)).y + coverage(p - vec2(15, 0)).y
        + coverage(p + vec2(0, 7)).y + coverage(p - vec2(0, 7)).y) * 0.25;
    // At the foot of a cliff water runs directly into dark rock, without a salt beach.
    float near_rock = smoothstep(0.0, 0.33, weight.x) * smoothstep(0.0, 0.38, weight.y);
    float wet = mix(weight.y, bank, 0.76) + ripple + 0.51 * near_rock;
    vec2 bend = vec2(grain(p / 73.0), grain(p / 52.0)) * 0.05;
    vec3 sand = texture(salt, tile(p / vec2(645, 330) + bend)).rgb;
    sand = sand * vec3(0.91, 0.95, 1.02) + vec3(0.0, 0.035, 0.075);
    // Blue and alpha carry continuous forest floor and mineral gravel coverage.
    vec2 patch = textureLod(cells, logical(p) / vec2(textureSize(cells, 0)), 0.0).ba;
    if (has_grass) {
        // The trial uses half alpha for farmable ground and full alpha for ore.
        float grass = 1.0 - smoothstep(0.10, 0.38, abs(patch.y - 0.502) + ripple);
        float drought = grain(p / vec2(190.0, 100.0));
        vec3 turf = mix(vec3(0.71, 0.87, 0.67), vec3(0.94, 0.88, 0.81), drought);
        vec2 edge = abs(logical(p) - 64.0);
        float outside = smoothstep(24.0, 34.0, max(edge.x, edge.y) + 3.0 * drought);
        sand *= mix(vec3(1.0), turf, grass * (1.0 - outside * 0.76));
        patch.y = max(0.0, (patch.y - 0.502) * 2.0);
    }
    sand *= mix(vec3(1.0), vec3(0.53, 0.63, 0.45), smoothstep(0.02, 0.93, patch.x + ripple));
    sand *= 1.0 - 0.27 * smoothstep(0.05, 0.95, patch.y + ripple);
    // Fine windblown salt and occasional faded wheel marks sit on the ground plane.
    float loose_ground = (1.0 - smoothstep(0.10, 0.42, patch.x))
        * (1.0 - smoothstep(0.42, 0.84, patch.y))
        * (1.0 - smoothstep(0.04, 0.38, weight.x))
        * (1.0 - smoothstep(0.37, 0.54, wet));
    vec2 ground_point = logical(p) * 40.0;
    float crust = smoothstep(0.62, 0.85, grain(ground_point / vec2(130.0, 98.0)))
        * smoothstep(0.42, 0.75, grain(ground_point / vec2(33.0, 24.0) + 17.0) + ripple);
    sand = mix(sand, vec3(0.97, 0.94, 0.86), crust * loose_ground * 0.35);

    vec2 track_cell = floor(ground_point / 430.0);
    float seed = hash(track_cell + vec2(13.7, 5.2));
    vec2 center = (track_cell + 0.29 + 0.42 * vec2(seed, hash(track_cell + 29.4))) * 430.0;
    float angle = hash(track_cell + 47.1) * 3.14159;
    vec2 delta = ground_point - center;
    vec2 along = vec2(cos(angle), sin(angle));
    float forward = dot(delta, along);
    float curve = (seed - 0.5) * 0.003 * forward * forward;
    float across = abs(dot(delta, vec2(-along.y, along.x)) - curve);
    float broken = smoothstep(0.20, 0.68, grain(vec2(forward * 0.06, seed * 43.0)) + ripple);
    float tread = (1.0 - smoothstep(1.3, 3.5, abs(across - 9.0)))
        * (1.0 - smoothstep(58.0, 116.0, abs(forward))) * broken;
    sand *= 1.0 - vec3(0.18, 0.22, 0.26) * tread * loose_ground * (0.45 + 0.55 * seed);
    sand = ruins(sand, p, chips);
    // Move reflections in world space, fading to still water before the salt rim.
    float glint = 0.0;
    vec2 drift = vec2(0.0);
    if (wet > 0.52) {
        float depth = smoothstep(0.52, 0.84, wet);
        vec2 wave = p / vec2(36.0, 8.0);
        float swell = grain(wave + vec2(-0.39, 0.27) * motion_time);
        float cross_wave = grain(wave * vec2(1.7, 1.25) + vec2(0.31, 0.22) * motion_time);
        drift = (vec2(swell, cross_wave) - 0.5) * vec2(9.0, 4.0) * depth;
        float crest = sin(wave.y * 3.8 + 4.3 * swell + motion_time * 1.7);
        glint = depth * smoothstep(0.80, 1.0, crest) * smoothstep(0.50, 0.86, cross_wave);
    }
    vec3 water = texture(brine, tile((p + drift) / vec2(490, 265) + bend)).rgb;
    water += vec3(0.14, 0.20, 0.17) * glint;
    water += vec3(0.025, 0.0, 0.04);
    float shallows = 1.0 - smoothstep(0.42, 1.04, wet);
    water += vec3(0.28, 0.31, 0.24) * shallows;
    vec3 color = mix(sand, water, smoothstep(0.45, 0.51, wet));
    float rim = (1.0 - smoothstep(0.022, 0.092, abs(wet - 0.46))) * (1.0 - near_rock);
    color = mix(color, vec3(1.0, 0.965, 0.88), rim * (0.55 + chips * 0.44));
    float shadow = coverage(p - vec2(15, 7)).x;
    color *= mix(vec3(1.0), vec3(0.61, 0.64, 0.74), smoothstep(0.20, 0.74, shadow));
    return color * (1.0 - 0.44 * smoothstep(0.01, 0.54, weight.x));
}

vec3 cliffs(vec2 p) {
    // Project each visible cliff from its footprint towards the top of the screen.
    // The nearest crossing wins even when the ray spans two separate ridges.
    float height = 42.0 + 7.0 * grain(vec2(p.x / 37.0, 7.0)) + 2.0 * grain(vec2(p.x / 6.0, 8.0));
    float cut = 0.5 + 0.19 * (grain(vec2(p.x / 9.0, 0.0)) - 0.5);
    vec2 top = p + vec2(0, height);
    float rock = coverage(top).x;
    vec3 color;
    if (rock >= cut) {
        // Cross-fade two differently oriented scales to break up symmetry on wide mesas.
        vec2 uv = top / vec2(255, 135) + 0.08 * grain(top / 60.0);
        vec2 detail = mat2(vec2(1.26, 0.65), vec2(-0.65, 1.26)) * uv;
        vec3 stone = mix(texture(mesa, tile(uv)).rgb, texture(mesa, tile(detail)).rgb,
            smoothstep(0.14, 0.86, grain(top / 90.0)));
        color = stone * vec3(0.89, 0.98, 1.06) + vec3(0.065, 0.09, 0.08);
        color += (1.0 - smoothstep(cut, cut + 0.07, rock)) * vec3(0.17, 0.13, 0.085);
    } else {
        float depth = 1.0;
        for (int i = 1; i <= 12; i++) {
            float sample_rock = coverage(top - vec2(0, height * float(i) / 12.0)).x;
            if (sample_rock >= cut) {
                depth = (float(i - 1) + (cut - rock) / (sample_rock - rock)) / 12.0;
                break;
            }
            rock = sample_rock;
        }
        if (depth < 1.0) {
            vec2 foot = top - vec2(0, depth * height);
            float facing = coverage(foot + vec2(8, 0)).x - coverage(foot - vec2(8, 0)).x;
            vec2 uv = vec2(p.x / 338.0 + 0.009 * depth, depth);
            color = texture(cliff, tile(uv)).rgb * (0.90 + 0.42 * facing);
            float damp = coverage(foot + vec2(0, 12)).y * smoothstep(0.6, 1.0, depth);
            color = mix(color, vec3(0.055, 0.15, 0.15), damp * 0.75);
        } else {
            color = ground(p);
        }
    }
    return color;
}

void fragment() {
    vec2 p = world;
    vec3 color = has_rock ? cliffs(p) : ground(p);
    COLOR = vec4(map_grid(color, p), 1.0);
}
