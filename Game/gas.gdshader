shader_type spatial;
// Gas of one chunk, drawn by marching through its density volume from front to back.
// See GasView.cs, which fills the volumes and sets the uniforms.
//
// The box around the gas is drawn by its back faces without a depth test, and the march
// stops at whatever is in front according to the depth buffer. So gas needs no sorting
// against the scene, fades where it touches a surface, and can be looked at from anywhere.
render_mode unshaded, cull_front, depth_test_disabled, depth_draw_never, shadows_disabled;

// One texel per cell of the chunk plus one cell of its neighbours on every side.
const float PADDED = 18.0;

uniform sampler2D depth_texture : hint_depth_texture, filter_nearest, repeat_disable;
// a: density 0..1, rgb: linear colour times density. The picture moves from the first
// volume to the second while blend goes from 0 to 1.
uniform sampler3D gas_from : filter_linear, repeat_disable;
uniform sampler3D gas_to : filter_linear, repeat_disable;
// What gas in a cell cannot reach directly. Red: closed sides, bits 0-2 low x, y, z and bits
// 3-5 high x, y, z. Green and blue: diagonal neighbours with no way around the corner, four
// bits each for the xy, xz and yz diagonals (low-low, high-low, low-high, high-high).
// Alpha: the same for the eight corner neighbours.
uniform sampler3D closed_sides : filter_nearest, repeat_disable;
// Tiling noise: xyz a slow displacement, w puffs.
uniform sampler3D noise_texture : filter_linear, repeat_enable;

uniform float blend = 1.0;
uniform vec3 chunk_origin;
uniform vec3 box_min;
uniform vec3 box_max;
uniform float cut_y = 1e6;

uniform vec3 sun_direction = vec3(0.0, 1.0, 0.0); // towards the light
uniform vec3 sun_color = vec3(1.0);
uniform vec3 ambient_color = vec3(0.5);

uniform float thickness = 2.0;     // optical depth per metre at full concentration
uniform float drift_speed = 1.0;
uniform float step_length = 0.35; // metres

const float WARP = 0.48; // cells; below half a cell, so that a lookup never crosses a second wall

// With a diagonal neighbour closed off, a lookup may lean towards one side or the other, not both.
void avoid_corner(inout float a, inout float b, int bits) {
	if (a == 0.0 || b == 0.0) return;
	int which = (a > 0.0 ? 1 : 0) + (b > 0.0 ? 2 : 0);
	if (((bits >> which) & 1) == 0) return;
	if (abs(a) < abs(b)) a = 0.0; else b = 0.0;
}

vec4 gas_at(vec3 world, vec3 displacement) {
	vec3 l = world - chunk_origin + 1.0;
	vec3 cell = floor(l);
	vec3 f = l - cell;
	ivec4 closed = ivec4(texelFetch(closed_sides, ivec3(cell), 0) * 255.0 + 0.5);
	int bits = closed.r;
	vec3 low = vec3(float(bits & 1), float((bits >> 1) & 1), float((bits >> 2) & 1));
	vec3 high = vec3(float((bits >> 3) & 1), float((bits >> 4) & 1), float((bits >> 5) & 1));

	// Next to a closed side the lookup stays on this side of it: gas does not shine through walls.
	vec3 lean = f - 0.5 + displacement;
	lean = mix(lean, max(lean, vec3(0.0)), low);
	lean = mix(lean, min(lean, vec3(0.0)), high);
	if (closed.g + closed.b + closed.a > 0) {
		avoid_corner(lean.x, lean.y, closed.g);
		avoid_corner(lean.x, lean.z, closed.g >> 4);
		avoid_corner(lean.y, lean.z, closed.b);
		if (lean.x != 0.0 && lean.y != 0.0 && lean.z != 0.0) {
			int corner = (lean.x > 0.0 ? 1 : 0) + (lean.y > 0.0 ? 2 : 0) + (lean.z > 0.0 ? 4 : 0);
			vec3 size = abs(lean);
			if (((closed.a >> corner) & 1) != 0) lean *= step(vec3(min(size.x, min(size.y, size.z)) + 1e-6), size);
		}
	}
	vec3 q = cell + 0.5 + lean;
	vec4 g = mix(textureLod(gas_from, q / PADDED, 0.0), textureLod(gas_to, q / PADDED, 0.0), blend);

	// Thin out towards upright walls. Where the wall is hidden by the cutaway the gas
	// would otherwise end in a flat pane.
	vec2 near = max(low.xz * (1.0 - smoothstep(0.05, 0.6, f.xz)), high.xz * smoothstep(0.4, 0.95, f.xz));
	return g * (1.0 - near.x) * (1.0 - near.y);
}

void fragment() {
	vec2 ndc = SCREEN_UV * 2.0 - 1.0;
	float depth = texture(depth_texture, SCREEN_UV).r;
	vec4 a = INV_PROJECTION_MATRIX * vec4(ndc, 1.0, 1.0); // near plane (depth is reversed)
	vec4 b = INV_PROJECTION_MATRIX * vec4(ndc, max(depth, 1e-6), 1.0);
	vec3 start = (INV_VIEW_MATRIX * vec4(a.xyz / a.w, 1.0)).xyz;
	vec3 surface = (INV_VIEW_MATRIX * vec4(b.xyz / b.w, 1.0)).xyz;
	float surface_t = distance(start, surface);
	vec3 dir = (surface - start) / max(surface_t, 1e-4);

	vec3 top = vec3(box_max.x, min(box_max.y, cut_y), box_max.z);
	vec3 safe = mix(dir, vec3(1e-5), lessThan(abs(dir), vec3(1e-5)));
	vec3 t1 = (box_min - start) / safe, t2 = (top - start) / safe;
	vec3 lo = min(t1, t2), hi = max(t1, t2);
	float t_in = max(max(lo.x, lo.y), max(lo.z, 0.0));
	float t_out = min(min(hi.x, hi.y), min(hi.z, surface_t));
	if (t_out <= t_in) discard;

	// Slices sit at fixed distances along the ray, the same for every chunk, so that
	// neighbouring boxes join without a seam. A little noise per pixel hides the slices.
	float jitter = fract(52.9829189 * fract(dot(FRAGCOORD.xy, vec2(0.06711056, 0.00583715))));
	float slice = floor(t_in / step_length - jitter) + jitter;

	float time = TIME * drift_speed;
	float through = 1.0;
	vec3 sum = vec3(0.0);
	for (int i = 0; i < 84; i++) {
		float from = max(slice * step_length, t_in);
		float to = min((slice + 1.0) * step_length, t_out);
		slice += 1.0;
		if (from >= t_out || through < 0.01) break;
		if (to <= from) continue;
		vec3 p = start + dir * (from + to) * 0.5;

		vec3 slow = textureLod(noise_texture, p * 0.14 + vec3(0.021, -0.035, 0.016) * time, 0.0).xyz - 0.5;
		vec3 displacement = clamp(slow * 1.7, vec3(-WARP), vec3(WARP));
		vec4 g = gas_at(p, displacement);
		if (g.a < 0.0005) continue;

		float n = textureLod(noise_texture, (p + displacement) * 0.21 + vec3(-0.018, -0.075, 0.024) * time, 0.0).w;
		float puff = mix(0.25, 1.75, smoothstep(0.25, 0.75, n));
		float here = thickness * g.a * puff;

		// How much gas lies between this point and the sun, judged by a single look.
		float towards = thickness * gas_at(clamp(p + sun_direction * 0.9, chunk_origin - 0.99, chunk_origin + 16.99), displacement).a;
		// The sun counts for less than on a surface, so that steam stands out against sunlit snow.
		vec3 light = ambient_color + sun_color * 0.42 * exp(-1.1 * towards - 0.35 * here);

		float kept = exp(-here * (to - from));
		sum += through * (1.0 - kept) * (g.rgb / g.a) * light;
		through *= kept;
	}

	float cover = 1.0 - through;
	if (cover < 0.002) discard;
	ALBEDO = sum / cover;
	ALPHA = cover;
}
