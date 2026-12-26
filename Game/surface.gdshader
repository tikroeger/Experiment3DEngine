shader_type spatial;
// What blocks, walls, floors and fill are drawn with: the colour of the vertices, and a grain for materials that
// have one. The meshes hold no material, only its colour, so a grain is found by the colour. See SurfaceLook.cs.
render_mode diffuse_burley, specular_schlick_ggx;

#include "res://patterns.gdshaderinc"

const int MOST = 8;
uniform int grains = 0;
uniform vec3 grain_colour[MOST];   // as in the vertices, scaled to a highest part of 1
uniform vec3 grain_dark[MOST] : source_color;
uniform vec3 grain_light[MOST] : source_color;
uniform vec4 grain_shape[MOST];    // lumps per metre, strength, pebbles, unevenness; for laid pieces only the last, their dirt
uniform int grain_laid[MOST];      // bricks, tiles and so on; 0 for a grain

// The storey that matters now: where it begins and ends, and how far the others step back, 0 to 1.
uniform vec3 storey = vec3(0.0);
uniform vec4 storey_cut = vec4(0.0); // the upright plane it is cut open by: the way across it and where it stands
uniform vec4 storey_in = vec4(-1e6, -1e6, 1e6, 1e6); // the building it is in: low x and z, high x and z

uniform float spread = 0.55; // how far a large face varies in tone, darkest to palest
uniform float filth = 0.85;  // how dirty the foot of a wall is, 0 to 1

// How far a lift or a vehicle has gone since it set out: its grain and its clouds go with it.
instance uniform vec3 gone = vec3(0.0);

varying vec3 at;
varying vec3 up;

vec3 linear(vec3 c) { return mix(pow((c + 0.055) / 1.055, vec3(2.4)), c / 12.92, lessThan(c, vec3(0.04045))); }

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

// Rounded lumps: x the distance to the edge of the lump, y a number for it.
vec2 lumps(vec3 p) {
	vec3 i = floor(p), f = fract(p);
	float first = 8.0, second = 8.0, which = 0.0;
	for (int z = -1; z <= 1; z++)
	for (int y = -1; y <= 1; y++)
	for (int x = -1; x <= 1; x++) {
		vec3 g = vec3(float(x), float(y), float(z)), h = i + g;
		vec3 r = g + vec3(hash(h), hash(h + 17.0), hash(h + 43.0)) - f;
		float d = dot(r, r);
		if (d < first) { second = first; first = d; which = hash(h + 71.0); }
		else if (d < second) second = d;
	}
	return vec2(sqrt(second) - sqrt(first), which);
}

void vertex() {
	at = VERTEX - gone;
	up = NORMAL;
}

// Where the world is cut open upright: dark and flat, hatched aslant as in a drawing, in the tone of what is cut. Light falls on it only a little, for it
// is no surface of anything. The lines keep their distance on the screen, not in the world.
vec3 section(vec3 tone, float pixel) {
	float apart = 0.34 * exp2(ceil(log2(max(pixel * 13.0 / 0.34, 1.0))));
	float off = abs(fract(dot(at, vec3(1.0)) / apart) - 0.5) * apart * 0.7071, wide = max(0.011, 0.75 * pixel);
	float line = 1.0 - smoothstep(wide, wide + pixel, off);
	return mix(tone * 0.035 + vec3(0.020, 0.013, 0.009), tone * 0.095 + vec3(0.050, 0.036, 0.026), line * 0.75);
}

// Broad clouds of tone, squeezed upwards by so much.
float clouds(float coarse, float fine) {
	return noise(at * vec3(0.23, coarse, 0.23) + 11.0) * 0.6 + noise(at * vec3(0.9, fine, 0.9) + 3.0) * 0.4;
}

void fragment() {
	ALBEDO = linear(COLOR.rgb);
	ROUGHNESS = 0.9;
	float most = max(COLOR.r, max(COLOR.g, COLOR.b));
	vec3 tone = COLOR.rgb / max(most, 0.001);
	bool cut = COLOR.a < 0.5;
	bool loose = COLOR.a > 0.95; // snow, sand, water: neither worn nor dirty
	float foot = clamp((0.9 - COLOR.a) / 0.3, 0.0, 1.0); // 1 where an upright face meets the ground, 0 a metre above
	float upright = 1.0 - smoothstep(0.3, 0.7, abs(up.y));
	for (int i = 0; i < (cut ? 0 : grains); i++) {
		// The mesh keeps colours in 256 steps and rounds down: the darker a tone, the further off its hue may be.
		// On what is loose the tones of neighbouring cells are blended as well, and each of the three parts may be a whole step off.
		if (distance(tone, grain_colour[i]) > max(0.012, (loose ? 0.0125 : 0.0068) / max(most, 0.1))) continue;
		vec4 shape = grain_shape[i];
		float pixel = 2.0 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
		if (grain_laid[i] != 0) {
			vec3 c, tilt;
			float rough;
			lay(grain_laid[i], at, up, pixel, ALBEDO, grain_dark[i], shape.w, c, tilt, rough);
			ALBEDO = c;
			ROUGHNESS = rough;
			NORMAL = normalize(NORMAL + mat3(VIEW_MATRIX) * tilt);
			// Laid pieces are rubbed pale along the rounded edges of blocks.
			float edge = smoothstep(0.15, 0.45, abs(up.y)) * (1.0 - smoothstep(0.85, 0.98, abs(up.y)));
			ALBEDO = mix(ALBEDO, ALBEDO * 1.45 + 0.012, edge * (0.4 + 0.6 * noise(at * 4.0)));
			break;
		}
		float fine = shape.y * (1.0 - smoothstep(0.02, 0.09, pixel)); // no glitter when zoomed out
		// Broad patches, as damp and dry ground, then crumbs, then a few pale pebbles.
		float broad = noise(at * vec3(0.55, 0.8, 0.55)) * 0.65 + noise(at * 1.7 + 5.0) * 0.35;
		vec2 crumb = lumps(at * shape.x + 0.6 * noise(at * 3.0));
		vec3 c = mix(grain_dark[i], grain_light[i], smoothstep(0.25, 0.75, broad));
		vec3 own = mix(ALBEDO, c, shape.w);
		own *= mix(1.0, 0.91 + 0.16 * crumb.y, fine);
		own *= mix(1.0, smoothstep(-0.15, 0.30, crumb.x), 0.16 * fine);
		vec2 stone = lumps(at * 2.3 + 40.0);
		float pebble = step(1.0 - shape.z, stone.y) * smoothstep(0.34, 0.42, stone.x);
		own = mix(own, grain_light[i] * 1.25, pebble * fine * 0.7);
		// Side faces are cut earth: darker, in soft layers.
		float side = 1.0 - smoothstep(0.3, 0.7, abs(up.y));
		own *= 1.0 - side * fine * 0.16 * noise(vec3(at.x * 0.4, at.y * 5.0, at.z * 0.4));
		ALBEDO = own;
		NORMAL = normalize(NORMAL + mat3(VIEW_MATRIX) * (vec3(crumb.y - 0.5, 0.0, fract(crumb.y * 7.0) - 0.5) * 0.16 * fine));
		break;
	}
	if (!cut && !loose) {
		// No large face is of one tone: broad clouds, on upright faces drawn out downwards as rain and soot run.
		// On a rounded edge the two are blended, not their widths: that would draw stripes there, the finer the higher up.
		float cloud = upright < 1.0 ? clouds(0.23, 0.9) : 0.0;
		if (upright > 0.0) cloud = mix(cloud, clouds(0.09, 0.22), upright);
		ALBEDO *= 1.0 + spread * (cloud - 0.5);
		// Walls are a little deeper in tone, floors trodden and dusty, so that one is told from the other where both are of one material.
		float grey = dot(ALBEDO, vec3(0.30, 0.55, 0.15));
		ALBEDO = mix(mix(ALBEDO, vec3(grey) * vec3(1.10, 1.02, 0.92), 0.08 * step(0.98, up.y)), ALBEDO * 0.86, upright);
		// Splashes and dust at the foot, higher here and lower there.
		if (foot > 0.0) {
			float pixel = 2.0 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
			float crumbs = pixel < 0.06 ? (noise(at * 7.0) - 0.5) * (1.0 - smoothstep(0.02, 0.06, pixel)) : 0.0;
			float high = foot * (0.75 + 0.5 * noise(at * vec3(1.3, 0.0, 1.3))) + 0.12 * crumbs;
			float grime = smoothstep(0.30, 1.0, high) * filth;
			ALBEDO = mix(ALBEDO, ALBEDO * vec3(0.34, 0.32, 0.31), grime);
			ROUGHNESS = mix(ROUGHNESS, 0.95, grime);
		}
	}
	if (cut) {
		vec3 drawn = section(linear(tone), 2.0 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y));
		ALBEDO = drawn * 0.5;
		EMISSION = drawn * 0.6;
		ROUGHNESS = 1.0;
		SPECULAR = 0.0;
	}
	vec3 here = at + gone; // where it is in the world now
	bool upright_face = abs(up.y) < 0.5 && dot(storey_cut.xyz, storey_cut.xyz) > 0.0;
	if (storey.z > 0.0 && here.x > storey_in.x && here.z > storey_in.y && here.x < storey_in.z && here.z < storey_in.w) {
		// A floor hangs just below its storey and belongs to it.
		float own = step(storey.x - 0.14, here.y) * step(here.y, storey.y - 0.14), back = storey.z * (1.0 - own);
		ALBEDO = mix(ALBEDO, vec3(dot(ALBEDO, vec3(0.30, 0.55, 0.15))) * vec3(0.22, 0.24, 0.30), 0.88 * back);
		if (cut) {
			EMISSION *= 1.0 - 0.75 * back;
		}
		// The edge of a floor that ends at the plane carries the line as well, or it would break off over every opening.
		if (cut || upright_face && abs(dot(here, storey_cut.xyz) - storey_cut.w) < 0.2) {
			// Along its floor a line of brass, over all that is cut, as the line in a drawing from which heights are measured.
			float pixel = 2.0 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y), wide = max(0.05, 1.6 * pixel);
			float line = storey.z * (1.0 - smoothstep(wide, wide + pixel, abs(here.y - storey.x + 0.06)));
			ALBEDO = mix(ALBEDO, vec3(0.45, 0.28, 0.09), line);
			EMISSION = mix(EMISSION, vec3(0.62, 0.37, 0.11), line);
		}
	}
}
