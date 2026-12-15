shader_type canvas_item;
render_mode unshaded;

void fragment() {
    bool trail = UV.x > 1.5;
    float from_center = trail ? abs(UV.y * 2.0 - 1.0) : length(UV * 2.0 - 1.0);
    float softness = clamp(fwidth(from_center), 0.008, 0.12);
    float alpha = COLOR.a * (1.0 - smoothstep(1.0 - softness, 1.0, from_center));
    float accent = 1.0 - smoothstep(0.50 - softness, 0.50 + softness, from_center);
    float outline = smoothstep(0.91 - softness, 0.91 + softness, from_center);
    vec3 body = mix(vec3(0.0, 1.0, 0.7765), COLOR.rgb, accent);
    COLOR = vec4(mix(body, vec3(0.1608, 0.0, 0.1608), outline), alpha * mix(1.0, 0.75, outline));
}
