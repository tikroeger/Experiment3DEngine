shader_type spatial;
// Char and embers, painted by CellPaint onto blocks, thin walls, floors and fill. See FireView.cs.
render_mode unshaded, cull_front, depth_test_disabled, depth_draw_never, shadows_disabled, fog_disabled;
stencil_mode read, compare_not_equal, 77; // GroundMarker.KeepOff

const int PAD = 2, SIDE = 20;
const float WALL = 0.135, FLOOR = 0.135; // a little more than ChunkMesher.WallHalf and FloorThickness

uniform sampler2D depth : hint_depth_texture, filter_nearest;
uniform sampler2D normals : hint_normal_roughness_texture, filter_nearest;
// A texel per cell. r: its block or fill; g, b, a: the thin walls and the floor on its low x, y and z side.
uniform sampler2D burnt : filter_nearest, repeat_disable; // how much has burnt away
uniform sampler2D glow : filter_nearest, repeat_disable;  // how strongly it glows now
uniform sampler2D side : filter_nearest, repeat_disable;  // 1: a wall or floor burns on its low side only, 2: on its high side only
uniform ivec3 chunk;

uniform vec3 char_colour : source_color;
uniform vec3 ember_colour : source_color;
uniform float char_cover;
uniform float ember_strength;

// facing: how much the place looked at faces the high side of the wall or floor.
vec2 value(ivec3 c, int channel, float facing) {
	c += PAD - chunk;
	if (any(lessThan(c, ivec3(0))) || any(greaterThanEqual(c, ivec3(SIDE)))) return vec2(0.0);
	ivec2 at = ivec2(c.x, c.z + SIDE * c.y);
	vec2 v = vec2(texelFetch(burnt, at, 0)[channel], texelFetch(glow, at, 0)[channel]);
	// The side that does not burn yet glows nowhere, but turns brown as the fire comes closer.
	int burns = int(texelFetch(side, at, 0)[channel] * 255.0 + 0.5);
	bool behind = burns == 1 && facing > 0.5 || burns == 2 && facing < -0.5;
	return behind ? vec2(v.x * 0.3, 0.0) : v;
}

// A quadratic spline over the nine cells around a place on a plane across the given axis.
vec2 smooth_value(ivec3 c, vec3 at, int across, int channel, float facing) {
	int a = across == 0 ? 1 : 0, b = across == 2 ? 1 : 2;
	vec2 u = vec2(at[a] - float(c[a]), at[b] - float(c[b])) - 0.5;
	vec3 wa = vec3(0.5 * (0.5 - u.x) * (0.5 - u.x), 0.75 - u.x * u.x, 0.5 * (0.5 + u.x) * (0.5 + u.x));
	vec3 wb = vec3(0.5 * (0.5 - u.y) * (0.5 - u.y), 0.75 - u.y * u.y, 0.5 * (0.5 + u.y) * (0.5 + u.y));
	vec2 sum = vec2(0.0);
	for (int j = -1; j <= 1; j++)
	for (int i = -1; i <= 1; i++) {
		ivec3 n = c;
		n[a] += i;
		n[b] += j;
		sum += wa[i + 1] * wb[j + 1] * value(n, channel, facing);
	}
	return sum;
}

float hash(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.x + p.y) * p.z);
}
float noise(vec3 p) {
	vec3 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	vec4 low = vec4(hash(i), hash(i + vec3(1, 0, 0)), hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)));
	vec4 high = vec4(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)));
	vec4 m = mix(low, high, f.z);
	return mix(mix(m.x, m.y, f.x), mix(m.z, m.w, f.x), f.y);
}
// Narrow where two of the irregular lumps meet.
float gaps(vec3 p) {
	vec3 i = floor(p), f = fract(p);
	float first = 8.0, second = 8.0;
	for (int z = -1; z <= 1; z++)
	for (int y = -1; y <= 1; y++)
	for (int x = -1; x <= 1; x++) {
		vec3 g = vec3(float(x), float(y), float(z)), h = i + g;
		vec3 r = g + vec3(hash(h), hash(h + 17.0), hash(h + 43.0)) - f;
		float d = dot(r, r);
		if (d < first) { second = first; first = d; }
		else if (d < second) second = d;
	}
	return sqrt(second) - sqrt(first);
}

void fragment() {
	float z = texture(depth, SCREEN_UV).r;
	if (z <= 0.0) discard;
	vec4 view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, z, 1.0);
	vec3 at = (INV_VIEW_MATRIX * vec4(view.xyz / view.w, 1.0)).xyz;
	vec3 normal = mat3(INV_VIEW_MATRIX) * (texture(normals, SCREEN_UV).xyz * 2.0 - 1.0);
	normal /= max(length(normal), 0.001);

	vec3 inside = at - normal * 0.03;
	ivec3 c = ivec3(floor(inside));
	if (any(lessThan(c, chunk)) || any(greaterThanEqual(c, chunk + 16))) discard;

	vec3 flat_on = abs(normal);
	int across = flat_on.y >= flat_on.x && flat_on.y >= flat_on.z ? 1 : flat_on.x > flat_on.z ? 0 : 2;
	vec2 v = smooth_value(c, inside, across, 0, 0.0);
	// Thin walls stand on the borders between cells, floors lie on them.
	vec3 plane = round(inside), off = inside - plane;
	if (abs(off.x) < WALL) v = max(v, smooth_value(ivec3(int(plane.x), c.y, c.z), inside, 0, 1, normal.x));
	if (abs(off.z) < WALL) v = max(v, smooth_value(ivec3(c.x, c.y, int(plane.z)), inside, 2, 3, normal.z));
	if (off.y > -0.04 && off.y < FLOOR) v = max(v, smooth_value(ivec3(c.x, int(plane.y), c.z), inside, 1, 2, normal.y));
	if (v.x + v.y < 0.004) discard;

	float broad = noise(at * 1.9), fine = noise(at * 6.5 + 11.0);
	// It starts in patches that grow together.
	float dark = smoothstep(0.0, 0.42, v.x * 1.7 - 0.45 * broad * (1.0 - v.x) - 0.12 * fine);
	float gap = gaps(at * vec3(4.2, 3.2, 4.2) + 0.5 * broad);
	float seam = 1.0 - smoothstep(0.02, 0.16, gap);
	float beat = 0.72 + 0.28 * sin(TIME * (1.6 + broad) + broad * 30.0) * sin(TIME * 2.7 + fine * 20.0);
	float hot = clamp(v.y * 1.25 - 0.5 * broad, 0.0, 1.0);
	float ember = hot * beat * max(seam, 0.38 * smoothstep(0.45, 0.8, fine)) * ember_strength;

	vec3 tone = char_colour * (0.75 + 0.5 * fine) * (1.0 - 0.45 * seam);
	float cover = dark * char_cover;
	ALPHA = clamp(max(cover, min(ember * 1.4, 1.0)), 0.0, 1.0);
	ALBEDO = mix(tone, ember_colour * (1.0 + 1.2 * ember), clamp(ember, 0.0, 1.0));
}
