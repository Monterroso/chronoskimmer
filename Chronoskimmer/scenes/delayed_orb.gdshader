shader_type canvas_item;
render_mode unshaded;

// Playtest 32-1: one node draws every orb of a layer. Each orb is a row of the "motes" texture:
//   texels 0-15: trail samples (x, y, half width, depth); the last used sample is the head
//   texel 16: head center (xy), head axis (zw)
//   texel 17: head radius, head stretch, core fraction, trail sample count
//   texel 18: accent color (rgb), inverted colors (a)
//   texel 19: base color (rgb), head depth (a)
//   texel 20: bounds (min xy, max xy)
// For each pixel the nearest KEEP surfaces are kept and blended from back to front, so a trail can pass behind
// another orb's head and come back in front of it. A larger depth is farther from the camera.
const int MAX_SAMPLES = 16;
const int KEEP = 6;
uniform sampler2D motes : filter_nearest;
uniform int mote_count = 0;
uniform float trail_opacity = 1.0;
varying vec2 point;

void vertex() {
    point = VERTEX;
}

vec4 texel(int x, int row) {
    return texelFetch(motes, ivec2(x, row), 0);
}

void fragment() {
    float aa = max(length(fwidth(point)) * 0.55, 0.35);
    vec4 layers[KEEP];
    float depths[KEEP];
    int kept = 0;
    for (int m = 0; m < mote_count; m++) {
        vec4 bounds = texel(MAX_SAMPLES + 4, m);
        if (point.x < bounds.x || point.y < bounds.y || point.x > bounds.z || point.y > bounds.w) continue;
        vec4 head_a = texel(MAX_SAMPLES, m);
        vec4 head_b = texel(MAX_SAMPLES + 1, m);
        vec4 accent_texel = texel(MAX_SAMPLES + 2, m);
        vec4 base_texel = texel(MAX_SAMPLES + 3, m);
        vec2 head_center = head_a.xy;
        vec2 head_axis = head_a.zw;
        float head_radius = head_b.x;
        float head_stretch = head_b.y;
        float head_core_fraction = head_b.z;
        int trail_count = int(head_b.w + 0.5);
        bool inverted_colors = accent_texel.a > 0.5;

        vec2 delta = point - head_center;
        vec2 along = vec2(dot(delta, head_axis) / head_stretch, dot(delta, vec2(-head_axis.y, head_axis.x)));
        float head = length(along) - head_radius;
        float ribbon = 1e6;
        float ribbon_inside = 1e6;
        float ribbon_depth = base_texel.a;
        for (int i = 1; i < MAX_SAMPLES; i++) {
            if (i >= trail_count) break;
            vec4 from = texel(i - 1, m);
            vec4 to = texel(i, m);
            vec2 line = to.xy - from.xy;
            float t = clamp(dot(point - from.xy, line) / max(dot(line, line), 0.001), 0.0, 1.0);
            float radius = mix(from.z, to.z, t);
            float distance = length(point - mix(from.xy, to.xy, t));
            float edge = distance - radius;
            if (edge < ribbon) {
                ribbon = edge;
                ribbon_depth = mix(from.w, to.w, t);
            }
            ribbon_inside = min(ribbon_inside, distance - radius * 0.5);
        }
        float head_coverage = 1.0 - smoothstep(-aa, aa, head);
        float tail_coverage = (1.0 - smoothstep(-aa, aa, ribbon)) * trail_opacity;
        float join_width = max(1.0, head_radius * 0.45);
        float join = max(join_width - abs(head - ribbon), 0.0) / join_width;
        float boundary = min(head, ribbon) - join * join * join_width * 0.25 * trail_opacity;
        float union_coverage = 1.0 - smoothstep(-aa, aa, boundary);
        float alpha = max(head_coverage, max(tail_coverage, union_coverage * trail_opacity));
        if (alpha <= 0.002) continue;
        if (trail_opacity == 0.0) boundary = head;
        float outline_width = clamp(head_radius * 0.09, 1.0, 4.0);
        float outline = smoothstep(-outline_width - aa, -outline_width + aa, boundary);
        float head_accent = 1.0 - smoothstep(-aa, aa, head + head_radius * (1.0 - head_core_fraction));
        float tail_accent = (1.0 - smoothstep(-aa, aa, ribbon_inside)) * trail_opacity;
        // Merge both accent masks without selecting a foreground surface at the join.
        float accent = max(head_accent, tail_accent);
        outline *= 1.0 - min(head_coverage, tail_coverage);
        vec3 cyan = base_texel.rgb;
        vec3 body = inverted_colors ? mix(accent_texel.rgb, cyan, accent) : mix(cyan, accent_texel.rgb, accent);
        vec4 color = vec4(mix(body, vec3(0.1608, 0.0, 0.1608), outline), alpha);
        // The head is in front of its own trail; elsewhere the nearest trail segment gives the depth.
        float depth = head <= ribbon ? base_texel.a : ribbon_depth;

        if (kept < KEEP || depth < depths[kept - 1]) {
            int slot = kept < KEEP ? kept : KEEP - 1;
            if (kept < KEEP) kept++;
            while (slot > 0 && depths[slot - 1] > depth) {
                depths[slot] = depths[slot - 1];
                layers[slot] = layers[slot - 1];
                slot--;
            }
            depths[slot] = depth;
            layers[slot] = color;
        }
    }
    if (kept == 0) discard;
    vec3 premultiplied = vec3(0.0);
    float coverage = 0.0;
    for (int i = kept - 1; i >= 0; i--) {
        vec4 layer = layers[i];
        premultiplied = layer.rgb * layer.a + premultiplied * (1.0 - layer.a);
        coverage = layer.a + coverage * (1.0 - layer.a);
    }
    COLOR = vec4(premultiplied / max(coverage, 0.0001), coverage);
}
