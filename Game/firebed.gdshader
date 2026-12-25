shader_type spatial;
// A fire seen through its door or between the bars: glowing coals with flames over them. SteamModel.Burn sets it.
render_mode unshaded, shadows_disabled;
#include "res://patterns.gdshaderinc"

uniform vec3 colour : source_color = vec3(0.0);
uniform float strength = 0.0;
uniform float heat = 0.0;
uniform float clock = 0.0;      // seconds; stands still with the game
uniform float foot = -0.1;      // from where to where it reaches, in metres of the model
uniform float head = 0.1;

varying vec3 at;

void vertex() { at = VERTEX; }

void fragment() {
	vec2 p = at.xy;
	float up = clamp((p.y - foot) / (head - foot), 0.0, 1.0);
	// Coals: dark lumps with light between them.
	vec2 c = p * 17.0, i = floor(c), f = fract(c);
	float first = 8.0, second = 8.0, own = 0.0;
	for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
		vec2 g = vec2(float(x), float(y));
		vec2 r = g + vec2(stuff_hash(vec3(i + g, 1.0)), stuff_hash(vec3(i + g, 5.0))) - f;
		float d = dot(r, r);
		if (d < first) { second = first; first = d; own = stuff_hash(vec3(i + g, 9.0)); }
		else second = min(second, d);
	}
	float crack = 1.0 - smoothstep(0.02, 0.30, sqrt(second) - sqrt(first));
	float breath = 0.75 + 0.25 * sin(clock * (1.0 + own * 2.0) + own * 40.0);
	float coals = mix(crack * 1.3, 1.0, clamp(heat * 1.1 - 0.35 + 0.35 * own, 0.0, 1.0)) * breath;
	// Flames lick up from them, taller and quicker the hotter it is.
	float lick = stuff_noise(vec3(p.x * 16.0, p.y * 6.0 - clock * (1.0 + 4.0 * heat), clock * 0.8)) * 0.65 + stuff_noise(vec3(p.x * 34.0, p.y * 14.0 - clock * (2.0 + 7.0 * heat), 3.0)) * 0.35;
	float flame = smoothstep(0.30, 0.75, lick + 0.55 * heat - 0.55 * up);
	float bed = 1.0 - smoothstep(0.34, 0.46, up + 0.10 * (own - 0.5));
	float shine = mix(flame * (0.55 + 0.6 * heat), coals, bed);
	vec3 hot = mix(colour, vec3(1.0, 0.88, 0.62) * max(colour.r, 0.2), 0.45 * smoothstep(0.75, 1.15, shine) * heat);
	ALBEDO = hot * strength * (0.06 + shine);
}
