shader_type spatial;
// Drawn over somebody only where something stands before them, so that they are found behind walls and machines. See AgentView.Found.
render_mode unshaded, depth_test_inverted, depth_draw_never, shadows_disabled, fog_disabled;

uniform vec4 tone : source_color = vec4(1.0, 0.86, 0.32, 0.8);

void vertex() {
	// Tested as if nearer by this much, or their own arm would count as standing before them.
	vec4 seen = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
	seen.z += 0.75;
	POSITION = PROJECTION_MATRIX * seen;
}

void fragment() {
	ALBEDO = tone.rgb;
	// Striped, as what is hidden is drawn broken in a plan: solid it would seem to stand before the wall. As wide on every screen.
	float across = fract((FRAGCOORD.x + FRAGCOORD.y) / VIEWPORT_SIZE.y * 110.0);
	ALPHA = tone.a * mix(0.30, 1.0, smoothstep(0.0, 0.12, across) * (1.0 - smoothstep(0.55, 0.67, across)));
}
