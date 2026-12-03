shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_lambert, specular_disabled, shadows_disabled;

// Tyre rubber: a soft-edged quad that darkens the road under it. Alpha comes from the instance
// colour so tarmac marks and off-track scuffs share one mesh.
uniform float strength = 0.62;

void fragment() {
	float edge = smoothstep(0.0, 0.30, UV.y) * smoothstep(1.0, 0.70, UV.y)
	           * smoothstep(0.0, 0.12, UV.x) * smoothstep(1.0, 0.88, UV.x);
	ALBEDO = COLOR.rgb;
	ALPHA = edge * strength;
	ROUGHNESS = 0.95;
	METALLIC = 0.0;
}
