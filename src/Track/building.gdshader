shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

// City blocks. Facade colour rides in the instance colour, window style in its alpha, and the
// rest of the articulation - bays, floors, storefront, cornice, roof - comes from the world
// position, so a box still reads as a building at street level without paying for more geometry.
varying vec3 wpos;
varying vec3 wnorm;
varying vec3 col;
varying float style;

float hash21(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

void vertex() {
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	wnorm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	col = COLOR.rgb;
	style = COLOR.a;
}

void fragment() {
	const float FLOOR_H = 3.5;
	const float BAY_W = 2.8;

	bool roof = wnorm.y > 0.5;
	bool wall = abs(wnorm.y) < 0.5;
	float height = length(MODEL_MATRIX[1].xyz);
	float along = abs(wnorm.x) > 0.5 ? wpos.z : wpos.x;
	float fx = fract(along / BAY_W);
	float fy = fract(wpos.y / FLOOR_H);

	// punched windows / glass curtain wall / horizontal ribbon windows
	float win;
	if (style < 0.34) win = step(0.16, fx) * step(fx, 0.84) * step(0.22, fy) * step(fy, 0.86);
	else if (style < 0.67) win = step(0.04, fx) * step(fx, 0.96) * step(0.06, fy) * step(fy, 0.94);
	else win = step(0.30, fy) * step(fy, 0.80);
	win = wall ? win : 0.0;

	// the ground floor is a shopfront under a solid fascia, so the block meets the street
	float ground = wall ? step(wpos.y, 3.2) : 0.0;
	float shop = ground * step(0.35, wpos.y) * step(wpos.y, 2.7) * step(0.06, fx) * step(fx, 0.94);
	float fascia = ground * step(2.7, wpos.y);

	// a cornice line under the roof and pilasters every third bay give the silhouette some order
	float cornice = wall ? step(height - 0.9, wpos.y) : 0.0;
	float pilaster = wall ? step(fract(along / (BAY_W * 3.0)), 0.10) : 0.0;
	pilaster *= wall ? step(3.2, wpos.y) : 0.0;

	float lit = step(0.72, hash21(floor(vec2(along / BAY_W, wpos.y / FLOOR_H))));
	vec3 glass = mix(vec3(0.035, 0.055, 0.075), vec3(0.10, 0.13, 0.16), lit);

	// grime and weathering, low frequency so it survives minification
	vec3 facade = col * (0.94 + 0.12 * hash21(floor(vec2(along * 0.22, wpos.y * 0.22))));
	facade = mix(facade, facade * 1.10, pilaster);
	facade = mix(facade, facade * 1.16, cornice);

	vec3 albedo = mix(facade, glass, win);
	albedo = mix(albedo, vec3(0.06, 0.08, 0.09) + 0.04 * lit, shop);
	albedo = mix(albedo, col * 0.55, fascia);
	// roofs take the block's own colour, darkened: a city of identical grey lids reads as boxes
	vec3 roofCol = mix(col * 0.42, vec3(0.24, 0.24, 0.25), 0.5);
	albedo = mix(albedo, roofCol, roof ? 1.0 : 0.0);

	float rough = mix(0.86, 0.12, win);
	rough = mix(rough, 0.08, shop);
	rough = mix(rough, 0.72, fascia);
	rough = mix(rough, 0.96, roof ? 1.0 : 0.0);

	// glass has to tint the sky, not mirror it: a full metallic facade turns the city white from above
	float metal = mix(0.0, 0.45, win);
	metal = mix(metal, 0.6, shop);
	metal = mix(metal, 0.0, roof ? 1.0 : 0.0);

	ALBEDO = albedo;
	ROUGHNESS = rough;
	METALLIC = metal;
}
