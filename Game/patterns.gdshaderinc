// How walls, floors and bodies of machines are laid, painted and worn: bricks, tiles, boards, plaster, cast iron.
// Shared by surface.gdshader (the world) and stuff.gdshader (models), so that both look made of the same things.

const int LAID_BRICK = 1, LAID_TILE = 2, LAID_CHEQUER = 3, LAID_BOARDS = 4, LAID_PLASTER = 5, LAID_PLATES = 6;

float stuff_hash(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.x + p.y) * p.z);
}
float stuff_noise(vec3 p) {
	vec3 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	vec4 low = vec4(stuff_hash(i), stuff_hash(i + vec3(1, 0, 0)), stuff_hash(i + vec3(0, 1, 0)), stuff_hash(i + vec3(1, 1, 0)));
	vec4 high = vec4(stuff_hash(i + vec3(0, 0, 1)), stuff_hash(i + vec3(1, 0, 1)), stuff_hash(i + vec3(0, 1, 1)), stuff_hash(i + vec3(1, 1, 1)));
	vec4 m = mix(low, high, f.z);
	return mix(mix(m.x, m.y, f.x), mix(m.z, m.w, f.x), f.y);
}

// Pieces in rows. x: metres to the nearest joint, y: a number for the piece, zw: which way that joint lies.
vec4 pieces(vec2 uv, vec2 size, float shift) {
	vec2 q = uv / size;
	q.x += shift * mod(floor(q.y), 2.0);
	vec2 which = floor(q), f = (fract(q) - 0.5) * size, d = size * 0.5 - abs(f);
	vec2 way = d.x < d.y ? vec2(sign(f.x), 0.0) : vec2(0.0, sign(f.y));
	return vec4(min(d.x, d.y), stuff_hash(vec3(which, 3.0)), way);
}

// p and n: place and way up of the surface, in metres. pixel: how large a point of the picture is there.
// base is the colour of the material, second that of its joints (or of every other tile). tilt is to be added to the normal, in the same space as n.
void lay(int kind, vec3 p, vec3 n, float pixel, vec3 base, vec3 second, float worn, out vec3 colour, out vec3 tilt, out float rough) {
	vec3 size = abs(n), u = vec3(1, 0, 0), v = vec3(0, 1, 0);
	if (size.y > 0.7) v = vec3(0, 0, 1);
	else if (size.x > size.z) u = vec3(0, 0, 1);
	vec2 uv = vec2(dot(p, u), dot(p, v));
	float near = 1.0 - smoothstep(0.025, 0.09, pixel); // joints go before they glitter
	float broad = stuff_noise(p * 0.9 + 7.0) * 0.6 + stuff_noise(p * 2.7) * 0.4;
	float fine = stuff_noise(p * 23.0);
	colour = base; tilt = vec3(0.0); rough = 0.85;
	vec4 piece = vec4(1.0, 0.5, 0.0, 0.0);
	float joint = 0.0, edge = 0.0;
	if (kind == LAID_BRICK) {
		piece = pieces(uv, vec2(1.0 / 3.0, 0.125), 0.5);
		joint = 0.009; edge = 0.030;
		colour *= 0.72 + 0.50 * piece.y;
		colour = mix(colour, colour * vec3(0.55, 0.50, 0.55), step(0.86, fract(piece.y * 13.0))); // a burnt one here and there
		colour *= 0.88 + 0.24 * fine;
		rough = 0.9;
	} else if (kind == LAID_TILE) {
		piece = pieces(uv, vec2(0.25, 0.125), 0.5);
		joint = 0.005; edge = 0.022;
		colour *= 0.82 + 0.30 * piece.y;
		rough = 0.16 + 0.12 * piece.y;
		tilt += 0.035 * (fract(piece.y * 7.0) - 0.5) * u + 0.035 * (fract(piece.y * 31.0) - 0.5) * v; // no two hang quite alike
	} else if (kind == LAID_CHEQUER) {
		piece = pieces(uv, vec2(0.5), 0.0);
		joint = 0.006; edge = 0.016;
		vec2 c = floor(uv * 2.0);
		bool odd = mod(c.x + c.y, 2.0) > 0.5;
		colour = (odd ? second : base) * (0.86 + 0.26 * piece.y);
		colour *= 0.90 + 0.18 * stuff_noise(p * vec3(5.0, 5.0, 9.0));
		second = base * 0.30;
		rough = 0.28 + 0.30 * broad;
	} else if (kind == LAID_BOARDS) {
		piece = pieces(uv.yx, vec2(2.0, 0.25), 0.37);
		piece.zw = piece.wz;
		joint = 0.006; edge = 0.014;
		float grain = stuff_noise(vec3(uv.x * 26.0 + piece.y * 40.0, uv.y * 1.6, piece.y * 9.0));
		colour *= (0.74 + 0.40 * piece.y) * (0.82 + 0.30 * grain);
		rough = 0.62;
	} else if (kind == LAID_PLASTER) {
		colour *= 0.86 + 0.24 * broad;
		rough = 0.95;
	} else if (kind == LAID_PLATES) {
		piece = pieces(uv, vec2(1.0), 0.0);
		joint = 0.007; edge = 0.012;
		// Raised lozenges, so that nobody slips.
		vec2 g = fract(vec2(uv.x + uv.y, uv.x - uv.y) * 5.0) - 0.5;
		float lozenge = 1.0 - smoothstep(0.10, 0.16, abs(g.x) + 0.35 * abs(g.y));
		colour *= 0.82 + 0.25 * broad + 0.35 * lozenge * near;
		rough = 0.45 + 0.2 * broad;
	}
	if (joint > 0.0) {
		float gap = 1.0 - smoothstep(joint - pixel * 0.5, joint + pixel * 0.7, piece.x);
		float round_off = (1.0 - smoothstep(joint, edge, piece.x)) * (1.0 - gap);
		colour = mix(colour, kind == LAID_BRICK || kind == LAID_TILE ? second : second, gap * near);
		rough = mix(rough, 0.95, gap * near);
		tilt += (piece.z * u + piece.w * v) * 0.55 * round_off * near;
	}
	// Dirt settles low and in broad patches.
	float dirt = worn * (0.35 + 0.65 * broad);
	colour *= 1.0 - 0.55 * dirt;
	rough = mix(rough, 0.9, 0.5 * dirt);
}
