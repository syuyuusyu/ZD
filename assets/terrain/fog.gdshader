shader_type canvas_item;
render_mode unshaded;

// Quadratic filter weights for the previous, current and next cell.
vec3 weights(float t) {
    float a = 0.5 * (1.0 - t) * (1.0 - t);
    float b = 0.5 * t * t;
    return vec3(a, 1.0 - a - b, b);
}

void fragment() {
    COLOR = vec4(0.0, 0.0, 0.0, 1.0);
    if (all(greaterThanEqual(UV, vec2(0.0))) && all(lessThan(UV, vec2(1.0)))) {
        ivec2 size = textureSize(TEXTURE, 0);
        vec2 grid = UV * vec2(size);
        ivec2 cell = ivec2(grid);
        // Feather inward only. No terrain can show through an unexplored cell.
        if (texelFetch(TEXTURE, cell, 0).r > 0.0) {
            vec3 wx = weights(fract(grid.x));
            vec3 wy = weights(fract(grid.y));
            vec2 coverage = vec2(0.0);
            for (int y = 0; y < 3; y++) {
                for (int x = 0; x < 3; x++) {
                    ivec2 at = clamp(cell + ivec2(x, y) - 1, ivec2(0), size - 1);
                    float value = texelFetch(TEXTURE, at, 0).r;
                    coverage += step(vec2(0.25, 0.75), vec2(value)) * wx[x] * wy[y];
                }
            }
            float explored = smoothstep(0.39, 0.95, coverage.x);
            float sight = smoothstep(0.25, 0.94, coverage.y);
            float light = explored * mix(0.36, 1.0, sight);
            COLOR = vec4(vec3(0.015, 0.028, 0.046) * explored, 1.0 - light);
        }
    }
}
