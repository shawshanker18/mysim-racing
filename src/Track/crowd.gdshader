shader_type spatial;
render_mode cull_disabled;

// Spectator cards: R = shirt, G = skin, B = hair/trousers, A = cut-out. Instance colour = shirt,
// instance alpha picks one of four figures in the atlas and varies skin tone.
uniform sampler2D atlas : filter_linear_mipmap, repeat_disable;
varying vec4 inst;

void vertex() {
	inst = COLOR;
}

void fragment() {
	float fig = floor(inst.a * 3.999);
	vec4 m = texture(atlas, vec2((fig + UV.x) / 4.0, UV.y));
	if (m.a < 0.5) discard;
	vec3 skin = mix(vec3(0.95, 0.76, 0.6), vec3(0.42, 0.28, 0.18), fract(inst.a * 7.31));
	vec3 dark = mix(vec3(0.08, 0.07, 0.06), vec3(0.2, 0.22, 0.3), fract(inst.a * 3.7));
	ALBEDO = inst.rgb * m.r + skin * m.g + dark * m.b;
	ROUGHNESS = 0.9;
}
