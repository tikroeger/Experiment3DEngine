shader_type spatial;
// What models are made of when plain paint is not enough. See Stuff.cs; the patterns are in patterns.gdshaderinc.
render_mode diffuse_burley, specular_schlick_ggx;
#include "res://patterns.gdshaderinc"

uniform int kind = 0;               // 0 metal or enamel, else as in the patterns
uniform vec4 colour : source_color = vec4(1.0);
uniform vec4 second : source_color = vec4(0.1, 0.1, 0.1, 1.0);
uniform float roughness = 0.5;
uniform float metal = 0.0;
uniform float worn = 0.0;           // grime, mostly low down
uniform float around = 0.0;         // for something round: its radius, so that bricks run around it

varying vec3 at;
varying vec3 up;

void vertex() {
	at = VERTEX;
	up = NORMAL;
}

void fragment() {
	float pixel = 2.0 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
	float low = worn * (1.0 - 0.75 * smoothstep(0.0, 1.4, at.y));
	if (kind == 0) {
		float broad = stuff_noise(at * 3.1) * 0.6 + stuff_noise(at * 9.0) * 0.4, fine = stuff_noise(at * 34.0);
		float dirt = low * broad;
		ALBEDO = colour.rgb * (0.90 + 0.16 * broad) * (1.0 - 0.6 * dirt);
		ROUGHNESS = clamp(roughness * (0.80 + 0.40 * broad) + 0.35 * dirt + 0.06 * (fine - 0.5), 0.05, 1.0);
		METALLIC = metal * (1.0 - 0.6 * dirt);
	} else {
		vec3 p = at, n = up, c, tilt;
		float rough;
		if (around > 0.0 && abs(up.y) < 0.7) {
			float turn = atan(at.z, at.x);
			p = vec3(turn * around, at.y, 0.0);
			n = vec3(0.0, 0.0, 1.0);
			lay(kind, p, n, pixel, colour.rgb, second.rgb, low, c, tilt, rough);
			tilt = tilt.x * vec3(-sin(turn), 0.0, cos(turn)) + vec3(0.0, tilt.y, 0.0);
		} else lay(kind, p, n, pixel, colour.rgb, second.rgb, low, c, tilt, rough);
		ALBEDO = c;
		ROUGHNESS = rough;
		NORMAL = normalize(NORMAL + (VIEW_MATRIX * MODEL_MATRIX * vec4(tilt, 0.0)).xyz);
	}
}
