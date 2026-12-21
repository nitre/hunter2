// (setting clouds, CLOUDS, the card-drawn 3D view): the high cirrus sheet (cloud_in), in game pixels and the clouds'
// few shades - fixed to world directions (it slides with the Q / E turn, never with walking) and drifting down the
// wind on the game's clock (cloud_clock, frozen while paused); and the low cumulus' shapes and colours (low_*, drawn
// by lowclouds / thickclouds / solidclouds). The cirrus is drawn on the sky backdrop only, so land, sea and things
// (the depth buffer) are always in front of it.
// Needs world_colour.gdshaderinc (world_rgb8, sky_nib, the sky's fade) and sky.gdshaderinc (sky_horizon).

uniform bool cloud_on = false;          // CLOUDS: the setting, and not indoors
uniform float cloud_yaw = 0.0;          // the look turn, radians (Real3DView.Yaw), 0 = north, positive left
uniform float cloud_clock = 0.0;        // the game's seconds, paused with the game

// The cirrus sheet: a flat layer high over the eye, its pattern in units of its own height (1 = straight up to it)
const vec2 CIRRUS_WIND = vec2(0.8, 0.6);        // the way its bands lie and drift, world x (east) and z (north): across the view, not at it
const float CIRRUS_DRIFT = 0.005;               // sheet heights a game second along the wind: too slow to see move (a fifth of a game pixel a second 10 degrees up)
const float CIRRUS_BAND = 0.5;                  // bands across the wind a sheet height: a few broad ribbons, not many thin ones
const float CIRRUS_BAND_LEN = 0.12;             // and how slowly a band changes along it (long ribbons)
const float CIRRUS_PATCH = 0.15;                // open sky between groups of bands: the patches' size, a sheet height (they drift with the bands)
const float CIRRUS_FIBRE = 18.0;                // fibres across the wind a sheet height (the hair-like streaks)
const float CIRRUS_FIBRE_LEN = 0.9;             // and along it
const float CIRRUS_FAR = 12.0;                  // gone this many sheet heights out (about 5 degrees over the horizon)

uint _cloud_hash(uint a) {
	a = (a ^ 61u) ^ (a >> 16u);
	a *= 9u;
	a ^= a >> 4u;
	a *= 0x27d4eb2du;
	a ^= a >> 15u;
	return a;
}

// Smooth value noise, 0..1, on whole-number lattice points hashed (_cloud_hash).
float _cirrus_lattice(vec2 i) {
	return float(_cloud_hash(uint(int(i.x)) * 73856093u ^ uint(int(i.y)) * 19349663u) & 0xFFFFu) / 65535.0;
}
float _cirrus_noise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(_cirrus_lattice(i), _cirrus_lattice(i + vec2(1.0, 0.0)), f.x),
	           mix(_cirrus_lattice(i + vec2(0.0, 1.0)), _cirrus_lattice(i + vec2(1.0, 1.0)), f.x), f.y);
}

// 0 = blue sky, 1 = cloud, 3 = its faint parts. gx: the game pixel column (0..319), gy: the game row. High CIRRUS
// (docs/clouds-reference.md "High layer"): a flat sheet high over the eye. The pixel's ray (focal length 256, the
// view's yaw; fixed to world directions, not to where the eye stands) meets the sheet; there, bands lying along the
// wind, each made of fine fibres stretched along it, drift down the wind on the game's clock, too slowly to see; wide
// patches of open sky lie between groups of bands. The sheet's perspective makes the bands run diagonally across the
// view and fan out from the horizon's two vanishing points (radiatus); far out, near the horizon, it thins away.
int cloud_in(int gx, int gy, float yaw) {
	int e = sky_horizon(height0e) - gy;                                    // rows above the horizon
	if (e < 1) return 0;
	float up = (float(e) - 0.5) / 256.0;                                   // the ray's rise for one unit forward
	float sx = (float(gx) + 0.5 - 160.0) / 256.0;
	float a = yaw - atan(sx);                                              // its bearing: 0 north, positive left
	float d = sqrt(1.0 + sx * sx) / up;                                    // how far out it meets the sheet, sheet heights
	if (d > CIRRUS_FAR) return 0;
	vec2 p = d * vec2(-sin(a), cos(a));                                    // the meeting point, x east and z north
	vec2 w = normalize(CIRRUS_WIND);
	float s = dot(p, w) - cloud_clock * CIRRUS_DRIFT;                      // along the wind (drifting with it)
	float c = dot(p, vec2(-w.y, w.x));                                     // across it
	float band = 0.65 * _cirrus_noise(vec2(c * CIRRUS_BAND, s * CIRRUS_BAND_LEN))
	           + 0.35 * _cirrus_noise(vec2(c * CIRRUS_BAND * 2.3 + 17.0, s * CIRRUS_BAND_LEN * 2.5));
	band = smoothstep(0.6, 0.8, band)
	     * smoothstep(0.45, 0.65, _cirrus_noise(vec2(c * CIRRUS_PATCH + 31.0, s * CIRRUS_PATCH + 7.0)));   // open sky between groups of bands
	float fibre = _cirrus_noise(vec2(c * CIRRUS_FIBRE, s * CIRRUS_FIBRE_LEN));
	fibre = mix(fibre, 0.6, smoothstep(3.0, 10.0, d));                    // far out a game pixel spans many fibres: their mean
	float v = band * mix(0.35, 1.0, fibre) * (1.0 - smoothstep(0.5 * CIRRUS_FAR, CIRRUS_FAR, d));
	return v > 0.6 ? 1 : v > 0.3 ? 3 : 0;
}

int cloud_at(int gx, int gy) { return cloud_on ? cloud_in(gx, gy, cloud_yaw) : 0; }

// The sky's colour at the pixel with a cloud of kind k (1 body, 2 top, 3 faint) on it: that colour lightened toward the sky's
// white (white through the sky's own fade, so it darkens at night with the bands), 0..255 a channel.
// With SKY's time of day (world_colour.gdshaderinc tod_band) the light on a cloud follows the sun's height
// instead: white by day, warm in the golden hour, lit pink-red from below just after sunset, then grey-blue and dark at night
// (docs/clouds-reference.md "Dawn and dusk"); lift: degrees the cloud sees the sun above the ground's horizon - the high
// cirrus stays lit after the low cumulus has gone dark.
vec3 cloud_sun_nib(float e) {
	if (e >= 10.0) return vec3(15.0);
	if (e >= 0.0) return mix(nibbles(0xFB8), vec3(15.0), e / 10.0);                       // golden: ~3000 K
	if (e >= -6.0) return mix(nibbles(0xFB8), nibbles(0xA67), -e / 6.0);                  // lit from below, pink-red, fading
	if (e >= -12.0) return mix(nibbles(0xA67), nibbles(0x335), (-6.0 - e) / 6.0);
	return mix(nibbles(0x335), nibbles(0x112), clamp((-12.0 - e) / 6.0, 0.0, 1.0));
}

vec3 cloud_white8_at(float lift) {
	if (tod_on) return 17.0 * tod_lit(cloud_sun_nib(tod_elev + lift));
	return 17.0 * (death_step > 0 ? nibbles(death_faded(0xFFF, death_step)) : nibbles(view_faded(0xFFF, sky_level)));
}

vec3 cloud_white8() { return cloud_white8_at(0.0); }

vec3 cloud_rgb8(vec3 sky8, int k) {
	return floor(mix(sky8, cloud_white8_at(3.0), k == 2 ? 0.95 : k == 3 ? 0.55 : 0.85) + 0.5);   // white cirrus (docs/clouds-reference.md); high, so lit 3 degrees longer
}

// The LOW layer (the look from the cloud atlas, docs/extras.md): fair-weather cumulus -
// LOW_CLOUD_N heaps at fixed places over the map and a little past it, drifting one way on the game's clock, every flat
// base at low_cloud_y. Each is 2-5 rounded heaps side by side (small flat / wide lumpy / taller kinds), stepped in
// blocks. Drawn by lowclouds.gdshader as upright cards facing the eye. SHADED: each heap is a rounded lump (half an ellipsoid on the flat base, as deep as it is wide), the lump that bulges
// nearest the eye shows at each block, and the sun lights it from its own side - a bright top, a lit side, a shaded
// side, the flat base in shadow; the heaps 1.4x taller than the first flat try.
uniform float low_cloud_y = 6144.0;     // world units up: half again the highest ground (255 x 16). A flier has no ceiling in the movement (rules/Movement.cs Settle $2AF2: only the height word's 32767), so the helicopter can climb above
uniform float low_fade_near = 800.0;    // near the camera a cloud dissolves in dots: gone by here
uniform float low_fade_far = 3000.0;    // and whole from here
const int LOW_CLOUD_N = 64;
const float LOW_CLOUD_DRIFT = 24.0;     // world units a second
const float LOW_CLOUD_SPAN = 98304.0;   // the map (65536) and half its width again, wrapped as they drift
const float LOW_CLOUD_STEPS = 24.0;     // blocks across a cloud
const float LOW_CLOUD_TALL = 1.4;       // the heaps' height over the first (flat) try's
const int LOW_CLOUD_DOTS[16] = int[](0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5);

struct LowCloud { float x; float z; float width; float aspect; float box; uint seed; int heaps; };
struct LowHeap { float o; float a; float b; };   // the heap's middle across (-0.5..0.5), half width and height, shares of the cloud's width

float _cloud_unit(uint h) { return float(h & 0xFFFFu) / 65535.0; }

LowCloud low_cloud(int id) {
	LowCloud c;
	c.seed = _cloud_hash(uint(id) * 2654435761u + 0x51u);
	uint h2 = _cloud_hash(c.seed ^ 0x9E37u), h3 = _cloud_hash(h2 + 7u);
	c.x = -16384.0 + mod(_cloud_unit(c.seed) * LOW_CLOUD_SPAN + cloud_clock * LOW_CLOUD_DRIFT, LOW_CLOUD_SPAN);
	c.z = -16384.0 + _cloud_unit(h2) * LOW_CLOUD_SPAN;
	int kind = int((h3 >> 16u) % 5u);                                         // 0, 1 small flat; 2, 3 wide lumpy; 4 taller
	float r = _cloud_unit(h3);
	c.width = kind < 2 ? mix(1500.0, 4000.0, r) : kind < 4 ? mix(4000.0, 9000.0, r) : mix(3000.0, 5500.0, r);
	c.aspect = (kind < 2 ? mix(0.25, 0.4, r) : kind < 4 ? mix(0.5, 0.7, r) : mix(0.9, 1.2, r)) * LOW_CLOUD_TALL;
	c.box = c.width * 0.5 * 0.65 * c.aspect;                                  // the tallest a heap can reach
	c.heaps = 2 + int((h2 >> 20u) % 4u);
	return c;
}

LowHeap low_heap(LowCloud c, int i) {
	uint hh = _cloud_hash(c.seed + uint(i) * 977u);
	LowHeap h;
	h.o = i == 0 ? mix(-0.15, 0.15, _cloud_unit(hh)) : mix(-0.35, 0.35, _cloud_unit(hh));
	float w = i == 0 ? mix(0.45, 0.65, _cloud_unit(hh >> 8u)) : mix(0.25, 0.5, _cloud_unit(hh >> 8u));
	float hgt = i == 0 ? 1.0 : mix(0.6, 0.9, _cloud_unit(hh >> 16u));
	h.a = w * 0.5;
	h.b = hgt * w * 0.5 * c.aspect;
	return h;
}

// The shade of cloud c at the card's point uv (across 0..1, up from the base 0..1), lit from the sun's side sun_x (-1
// the left, 1 the right, 0 straight above): -1 sky, 0 the flat base's shadow, 1 the shaded side, 2 the body, 3 the lit
// side, 4 the bright top. Judged at the block's middle, so the shade steps in blocks like the shape.
int low_cloud_level(LowCloud c, vec2 uv, float sun_x) {
	float step_h = c.width / LOW_CLOUD_STEPS;                                  // blocks are square
	float u = (min(LOW_CLOUD_STEPS - 1.0, floor(uv.x * LOW_CLOUD_STEPS)) + 0.5) / LOW_CLOUD_STEPS - 0.5;
	float y = (floor(uv.y * c.box / step_h) + 0.5) * step_h / c.width;
	float best = 0.0;
	vec3 n = vec3(0.0);
	LowHeap front = low_heap(c, 0);
	bool found = false;
	for (int i = 0; i < 5; i++) {
		if (i >= c.heaps) break;
		LowHeap h = low_heap(c, i);
		float dx = (u - h.o) / h.a, dy = y / h.b;
		float q = 1.0 - dx * dx - dy * dy;
		if (q <= 0.0) continue;
		float z = h.a * sqrt(q);                                               // how far the lump bulges toward the eye here
		if (!found || z > best) { found = true; best = z; front = h; n = normalize(vec3(dx / h.a, dy / h.b, sqrt(q) / h.a)); }
	}
	if (!found) return -1;
	vec3 l = normalize(vec3(sun_x * 0.75, 0.6, 0.45));                        // from the sun's side, above, a little from the eye
	float k = dot(n, l);
	int lvl = k > 0.8 ? 4 : k > 0.5 ? 3 : k > 0.1 ? 2 : 1;
	if (y < min(c.box / c.width * 0.14, front.b * 0.25)) lvl = 0;              // the flat base, in its own shadow
	return lvl;
}

// A low cloud's colour (docs/clouds-reference.md): a white sunlit top, the lit side near white, the body paler, the
// shaded side grey-blue, the flat base darker; through the sky's fade (darker at night), paler and bluer far off - over
// their own reach, not the land's haze, whose far edge (5248 at distance 11) is nearer than the clouds' own height: every
// cloud came out the sky's blue.
uniform float low_haze_far = 49152.0;   // a cloud this far is the sky's colour (half the clouds' span)
vec3 low_cloud_rgb8(int level, float depth, float fx) {                    // fx: the viewport column (SKY's time of day: the sky behind it there)
	vec3 sky5 = sky_nib_x(5, fx) * 17.0, sky4 = sky_nib_x(4, fx) * 17.0, white = cloud_white8();
	vec3 base = mix(sky4, white * 0.75, 0.6);
	vec3 c = level == 4 ? white : level == 3 ? mix(sky5, white, 0.92) : level == 2 ? mix(sky5, white, 0.78)
	       : level == 1 ? mix(sky5, white, 0.55) : mix(base, sky4, 0.3);
	float f = haze_mode == 0 ? 0.0 : clamp((depth - 0.25 * low_haze_far) / (0.75 * low_haze_far), 0.0, 1.0);
	return floor(mix(c, sky5, f) + 0.5);
}
