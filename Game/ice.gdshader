shader_type spatial;
// Ice, painted by CellPaint onto the water, ground or ice that is drawn. See IceView.cs, which says what is in the texels.
//
// It is lit like any surface: the light is worked out at the place found in the depth buffer.
render_mode cull_front, depth_test_disabled, depth_draw_never, shadows_disabled, fog_disabled, specular_schlick_ggx;
stencil_mode read, compare_not_equal, 77; // GroundMarker.KeepOff

const int PAD = 2, SIDE = 20;

uniform sampler2D depth : hint_depth_texture, filter_nearest;
uniform sampler2D normals : hint_normal_roughness_texture, filter_nearest;
// A texel per cell, for the surface that lies in it. r: thickness in 1/255 m; g: height of the surface in the cell;
// b: how much of it is free of snow; a: 1/4 lid, 2/4 sheet, 3/4 a fill of ice, 1 the bank beside a lid,
// a little less if that is a block: the ice runs on inside it, but never over its top.
// Under a floor that is drawn a lid and a fill of ice have 6/255 less, and a cell without ice has 8/255: the top of that
// floor lies in the very plane where the cell ends, and is not frozen.
uniform sampler2D ice : filter_nearest, repeat_disable;
uniform ivec3 chunk;

uniform vec3 clear_colour : source_color;
uniform vec3 thick_colour : source_color;
uniform vec3 line_colour : source_color;
uniform float clear_cover;
uniform float thick_cover;
uniform float sheet_cover;
uniform float thick_at; // metres
uniform float lines;
uniform float gloss;
// Places where it is giving way: xyz, and how far the cracks have run (0 to 1); then how clearly they show.
uniform vec4 crack_at[8];
uniform float crack_show[8];
uniform int crack_count;

vec4 texel(ivec3 c) {
	c += PAD - chunk;
	if (any(lessThan(c, ivec3(0))) || any(greaterThanEqual(c, ivec3(SIDE)))) return vec4(0.0);
	return texelFetch(ice, ivec2(c.x, c.z + SIDE * c.y), 0);
}

float hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973));
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}
vec2 hash2(vec2 p) { return vec2(hash(p), hash(p + 71.7)); }

float noise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0)), f.x), f.y);
}

// Distance to the nearest border between the cells of an irregular pattern, and a number for that border.
vec2 seams(vec2 p) {
	vec2 i = floor(p), f = fract(p), nearest = vec2(0.0), to = vec2(0.0);
	float best = 8.0;
	for (int z = -1; z <= 1; z++)
	for (int x = -1; x <= 1; x++) {
		vec2 g = vec2(float(x), float(z)), r = g + hash2(i + g) - f;
		float d = dot(r, r);
		if (d < best) { best = d; to = r; nearest = g; }
	}
	best = 8.0;
	float which = 0.0;
	for (int z = -2; z <= 2; z++)
	for (int x = -2; x <= 2; x++) {
		vec2 g = nearest + vec2(float(x), float(z)), r = g + hash2(i + g) - f;
		if (dot(to - r, to - r) < 0.0001) continue;
		float d = dot(0.5 * (to + r), normalize(r - to));
		if (d < best) { best = d; which = hash(i + nearest) + hash(i + g); }
	}
	return vec2(best, fract(which * 7.31));
}

// Cracks running out from a point, forking and joined by a few arcs.
float star(vec2 d, float grown, float seed, float pixel) {
	float r = length(d), reach = 1.15 * grown;
	if (r > reach) return 0.0;
	float turn = atan(d.y, d.x) / TAU + 0.5, spokes = 7.0, line = 1.0;
	turn += 0.035 * sin(r * 9.0 + seed * 40.0) * smoothstep(0.1, 0.6, r);
	for (int fork = 0; fork < 2; fork++) {
		if (fork == 1 && r < 0.38) break;
		float s = turn * spokes + (fork == 1 ? 0.5 : 0.0), i = floor(s);
		float at = 0.5 + 0.7 * (hash(vec2(i + float(fork) * 31.0, seed * 97.0)) - 0.5);
		line = min(line, abs(s - i - at) / spokes * TAU * r);
	}
	for (int ring = 1; ring <= 2; ring++) {
		float at = 0.3 * float(ring) * (1.0 + 0.25 * sin(turn * TAU * 3.0 + float(ring) * 2.0 + seed * 9.0));
		if (hash(vec2(floor(turn * spokes), float(ring) + seed * 13.0)) > 0.45) line = min(line, abs(r - at));
	}
	float width = max(0.016 * (1.0 - 0.6 * r / max(reach, 0.01)), 0.6 * pixel);
	return (1.0 - smoothstep(width, width + pixel, line)) * smoothstep(reach, reach * 0.75, r);
}

void fragment() {
	float z = texture(depth, SCREEN_UV).r;
	if (z <= 0.0) discard;
	vec4 view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, z, 1.0);
	view.xyz /= view.w;
	vec3 at = (INV_VIEW_MATRIX * vec4(view.xyz, 1.0)).xyz;
	vec3 seen = texture(normals, SCREEN_UV).xyz * 2.0 - 1.0;
	seen /= max(length(seen), 0.001);
	vec3 up = mat3(INV_VIEW_MATRIX) * seen;

	ivec3 c = ivec3(floor(at - up * 0.02));
	if (any(lessThan(c, chunk)) || any(greaterThanEqual(c, chunk + 16))) discard;
	vec4 own = texel(c);
	int kind = int(own.a * 4.0 + 0.5);
	bool solid = kind == 3;
	if (!solid && up.y < 0.6 || kind == 4 && own.a < 0.97) discard;
	int code = int(own.a * 255.0 + 0.5);
	if ((code == 8 || code == 58 || code == 185) && at.y - float(c.y) > 0.97) discard;

	// The edge wanders a little, so that it does not run along the cells.
	vec2 warp = vec2(noise(at.xz * 2.3), noise(at.xz * 2.3 + 19.0)) - 0.5;
	warp += 0.4 * (vec2(noise(at.xz * 7.0), noise(at.xz * 7.0 + 31.0)) - 0.5);
	vec2 p = at.xz + 0.42 * warp;
	ivec2 i = ivec2(floor(p));
	vec2 u = p - vec2(i) - 0.5;
	vec3 wx = vec3(0.5 * (0.5 - u.x) * (0.5 - u.x), 0.75 - u.x * u.x, 0.5 * (0.5 + u.x) * (0.5 + u.x));
	vec3 wz = vec3(0.5 * (0.5 - u.y) * (0.5 - u.y), 0.75 - u.y * u.y, 0.5 * (0.5 + u.y) * (0.5 + u.y));
	float share = 0.0, thick = 0.0, height = 0.0, free = 0.0, sheet = 0.0, apart = 1.0;
	for (int dz = -1; dz <= 1; dz++)
	for (int dx = -1; dx <= 1; dx++) {
		vec4 t = texel(ivec3(i.x + dx, c.y, i.y + dz));
		if (t.a < 0.1) continue;
		float w = wx[dx + 1] * wz[dz + 1];
		share += w;
		thick += w * t.r;
		height += w * t.g;
		free += w * t.b;
		if (int(t.a * 4.0 + 0.5) == 2) sheet += w;
		else apart = min(apart, abs(at.y - float(c.y) - t.g));
		if (int(t.a * 4.0 + 0.5) == 2) apart = min(apart, abs(at.y - float(c.y) - t.g));
	}
	if (solid) {
		// All the way through: the surface may slope, and its neighbours lie on other levels.
		share = max(share, 1.0);
		if (thick == 0.0) { thick = own.r; free = own.b; }
	}
	if (share < 0.3) discard;
	float total = max(share, 0.001);
	if (!solid && min(apart, abs(at.y - float(c.y) - height / total)) > 0.05) discard;
	thick /= solid ? max(share, 1.0) : total;
	free = clamp(free / total, 0.0, 1.0);
	sheet = clamp(sheet / total, 0.0, 1.0);

	float pixel = 2.0 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
	float soft = clamp(1.5 * pixel, 0.03, 0.25);
	float body = smoothstep(0.5 - soft, 0.5 + soft, share);
	if (body * free < 0.004) discard;

	vec2 q = solid && up.y < 0.6 ? vec2(at.x + at.z, at.y * 1.7) : at.xz;
	float cloud = noise(q * 0.55) * 0.6 + noise(q * 1.7 + 7.0) * 0.4;
	float far_off = clamp((pixel - 0.02) / 0.06, 0.0, 1.0); // fine detail fades out as the view zooms out
	float depth_in = clamp(thick / thick_at, 0.0, 1.0);
	float milky = clamp(depth_in * (0.72 + 0.56 * cloud), 0.0, 1.0);
	if (solid) milky = max(milky, 0.75 + 0.25 * cloud);

	float cover = mix(mix(clear_cover, thick_cover, smoothstep(0.0, 0.85, milky)), sheet_cover * (0.7 + 0.6 * cloud), sheet * (1.0 - step(0.5, float(solid))));
	vec3 colour = mix(clear_colour, thick_colour, smoothstep(0.05, 0.9, milky));

	// Old cracks deep in the ice: more of them the thicker it is.
	vec2 seam = seams(q * 0.62 + 0.25 * warp);
	float width = max(0.012, 0.6 * pixel * 0.62);
	float old = (1.0 - smoothstep(width, width + 0.02 + pixel * 0.62, seam.x)) * step(1.0 - 0.75 * smoothstep(0.03, 0.5, depth_in), seam.y);
	// A broad pale side, as if one looked into the depth of the crack.
	old = max(old, 0.30 * (1.0 - smoothstep(0.0, 0.16, seam.x)) * step(1.0 - 0.75 * smoothstep(0.03, 0.5, depth_in), seam.y));
	float marks = old * lines * (1.0 - sheet) * (1.0 - 0.6 * far_off);
	// White where it ends in open water.
	float rim = (1.0 - smoothstep(0.5, 0.60 + soft, share)) * (1.0 - 0.7 * sheet);

	float fresh = 0.0;
	for (int k = 0; k < crack_count; k++) {
		vec3 d = at - crack_at[k].xyz;
		if (abs(d.y) < 0.6 && dot(d.xz, d.xz) < 1.6)
			fresh = max(fresh, crack_show[k] * star(d.xz, crack_at[k].w, fract(crack_at[k].x * 0.37 + crack_at[k].z * 0.71), pixel));
	}

	float white = clamp(max(max(marks * 0.55, rim * 0.6), fresh), 0.0, 1.0);
	ALBEDO = mix(colour, line_colour, white);
	ALPHA = clamp(mix(cover, 1.0, white * 0.85), 0.0, 1.0) * body * free;
	ROUGHNESS = mix(0.10, 0.38, milky) / max(gloss, 0.01);
	SPECULAR = clamp(0.62 * gloss, 0.0, 1.0);
	vec3 tilt = vec3(noise(q * 1.3 + 3.0) - 0.5, 0.0, noise(q * 1.3 + 53.0) - 0.5) * 0.10;
	NORMAL = normalize(mat3(VIEW_MATRIX) * (up + tilt));
	LIGHT_VERTEX = view.xyz;
}
