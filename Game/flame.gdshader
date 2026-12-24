shader_type spatial;
// Flames, the scraps that tear off them, and sparks: all one soft low-poly drop, moved here. See FireView.cs.
//
// What makes many drops one fire is the colour: it streams upwards in a pattern laid over the picture, not over the single
// drop, so where two of them overlap there is no line between them. Only where the fire ends does it cool to its tips.
render_mode unshaded, skip_vertex_transform, shadows_disabled, fog_disabled;
stencil_mode write, compare_always, 77; // keeps ground markers, ice and char off, see GroundMarker.KeepOff

uniform float blend = 1.0; // from the size before to the size now
uniform vec3 core : source_color;
uniform vec3 tip : source_color;
uniform float brightness = 1.6;
uniform float speed = 1.0;
uniform float sway = 0.22;

varying float heat;
varying vec2 on_screen; // in metres

float wave(float t) { return 0.6 * sin(t) + 0.4 * sin(t * 2.3 + 1.7); }

float hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973));
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}
float noise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0)), f.x), f.y);
}

// INSTANCE_CUSTOM: a number of its own, kind (0 tongue, 1 scrap, 2 spark), size before, size now.
// COLOR: colour of the middle of the flame; a: how far the fire goes on above it, 0 to 1.
void vertex() {
	vec3 base = MODEL_MATRIX[3].xyz;
	float width = length(MODEL_MATRIX[0].xyz), height = length(MODEL_MATRIX[1].xyz);
	float seed = INSTANCE_CUSTOM.x, kind = INSTANCE_CUSTOM.y, size = mix(INSTANCE_CUSTOM.z, INSTANCE_CUSTOM.w, blend);
	float t = TIME * speed, y = VERTEX.y;
	// The air moves whole parts of the fire together, and each tongue a little by itself.
	vec2 draught = vec2(wave(t * 1.9 + base.x * 0.8 + base.z * 0.5), wave(t * 1.7 + base.z * 0.9 - base.x * 0.4 + 2.0));
	vec2 own = vec2(wave(t * 4.3 + seed * 50.0), wave(t * 3.9 + seed * 70.0));
	vec3 at, n = NORMAL;
	if (kind < 0.5) {
		float h = height * size * (0.84 + 0.30 * wave(t * 3.4 + seed * 60.0));
		float w = width * (0.35 + 0.65 * size) * smoothstep(0.0, 0.3, size) * (1.0 + 0.10 * wave(t * 5.1 + seed * 31.0));
		float waist = 1.0 + 0.24 * y * sin(y * 7.0 - t * 9.0 + seed * 40.0);
		vec2 bend = (draught * 0.65 + own * 0.45) * sway * y * y * h;
		at = base + vec3(VERTEX.x * w * waist + bend.x, y * h, VERTEX.z * w * waist + bend.y);
		n.y *= w / max(h, 0.05);
		heat = 1.0 - y * mix(1.0, 0.45, COLOR.a);
	} else if (kind < 1.5) {
		float life = fract(t * (0.75 + 0.5 * seed) + seed * 17.0);
		float grown = sin(PI * pow(life, 0.6)) * smoothstep(0.0, 0.3, size);
		vec2 drift = (draught * 0.8 + own * 0.5) * sway * life * height;
		at = base + vec3(drift.x, (0.35 + life * 1.05) * height * size, drift.y)
			+ vec3(VERTEX.x, (y - 0.4) * 1.5, VERTEX.z) * width * grown;
		heat = 0.75 - 0.75 * life;
	} else {
		float life = fract(t * (0.30 + 0.25 * seed) + seed * 23.0);
		vec2 drift = (draught * 0.5 + own * 0.5) * (0.15 + life) * 0.6;
		at = base + vec3(drift.x, life * height, drift.y) + (VERTEX - vec3(0.0, 0.4, 0.0)) * width * size * (1.0 - life);
		heat = 1.25 - 0.8 * life;
	}
	on_screen = vec2(dot(at, INV_VIEW_MATRIX[0].xyz), dot(at, INV_VIEW_MATRIX[1].xyz));
	VERTEX = (VIEW_MATRIX * vec4(at, 1.0)).xyz;
	NORMAL = normalize(mat3(VIEW_MATRIX) * n);
}

void fragment() {
	float facing = clamp(dot(normalize(NORMAL), VIEW), 0.0, 1.0);
	float t = TIME * speed;
	vec2 p = on_screen;
	p.x += 0.10 * sin(p.y * 4.0 - t * 5.0);
	float stream = 0.65 * noise(p * vec2(3.1, 1.25) - vec2(0.0, t * 2.3)) + 0.35 * noise(p * vec2(6.5, 2.8) - vec2(9.0, t * 4.1));
	float k = heat * 0.82 + 1.7 * (stream - 0.5) + 0.16 * (facing - 0.75);
	vec3 c = mix(tip, COLOR.rgb, smoothstep(0.05, 0.55, k));
	c = mix(c, core, smoothstep(0.60, 1.15, k));
	ALBEDO = c * brightness;
}
