shader_type canvas_item;
render_mode unshaded;

const int MAX_SAMPLES = 16;
uniform vec4 trail[MAX_SAMPLES];
uniform int trail_count = 0;
uniform vec2 head_center;
uniform vec2 head_axis = vec2(1.0, 0.0);
uniform float head_radius = 1.0;
uniform float head_stretch = 1.0;
uniform vec4 accent_color : source_color = vec4(1.0, 0.0, 0.0, 1.0);
uniform float trail_opacity = 1.0;
uniform float orb_alpha = 1.0;
varying vec2 point;

void vertex() {
    point = VERTEX;
}

void fragment() {
    vec2 delta = point - head_center;
    vec2 along = vec2(dot(delta, head_axis) / head_stretch, dot(delta, vec2(-head_axis.y, head_axis.x)));
    float head = length(along) - head_radius;
    float ribbon = 1e6;
    float ribbon_inside = 1e6;
    float ribbon_depth = 1e6;
    for (int i = 1; i < MAX_SAMPLES; i++) {
        if (i >= trail_count) break;
        vec4 from = trail[i - 1];
        vec4 to = trail[i];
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
    float aa = max(length(fwidth(point)) * 0.55, 0.35);
    float head_coverage = 1.0 - smoothstep(-aa, aa, head);
    float tail_coverage = (1.0 - smoothstep(-aa, aa, ribbon)) * trail_opacity;
    float join_width = max(1.0, head_radius * 0.45);
    float join = max(join_width - abs(head - ribbon), 0.0) / join_width;
    float boundary = min(head, ribbon) - join * join * join_width * 0.25 * trail_opacity;
    float union_coverage = 1.0 - smoothstep(-aa, aa, boundary);
    float alpha = max(head_coverage, max(tail_coverage, union_coverage * trail_opacity));
    if (trail_opacity == 0.0) boundary = head;
    float outline_width = clamp(head_radius * 0.09, 1.0, 4.0);
    float outline = smoothstep(-outline_width - aa, -outline_width + aa, boundary);
    float head_accent = 1.0 - smoothstep(-aa, aa, head + head_radius * 0.5);
    float tail_accent = (1.0 - smoothstep(-aa, aa, ribbon_inside)) * trail_opacity;
    // Positive depth is farther away. A near ribbon can pass across its own head without a second outline.
    float accent = ribbon_depth < 0.0 ? mix(head_accent, tail_accent, tail_coverage)
                                      : mix(tail_accent, head_accent, head_coverage);
    vec3 body = mix(vec3(0.0, 1.0, 0.7765), accent_color.rgb, accent);
    COLOR = vec4(mix(body, vec3(0.1608, 0.0, 0.1608), outline), alpha * orb_alpha);
}
