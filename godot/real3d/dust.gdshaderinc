// STUNTIN's DUST (the flat desert's colour at a ground point), for the ground (ground_bands.gdshaderinc) and for the
// plane that carries the land on past the map's edge (world.gdshader): one colour rule, so the two meet unseen.

const int DUST_KEYS[4] = int[](0x653, 0x764, 0x875, 0x986);
const float DUST_PATCH = 2600.0, DUST_FINE = 700.0, DUST_RIPPLE = 70.0;
float dust_hash(ivec2 p) {
    uint h = uint(p.x) * 374761393u + uint(p.y) * 668265263u;
    h = (h ^ (h >> 13u)) * 1274126177u;
    return float((h ^ (h >> 16u)) & 0xFFFFu) / 65535.0;
}
float dust_noise(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    ivec2 c = ivec2(i);
    return mix(mix(dust_hash(c), dust_hash(c + ivec2(1, 0)), f.x), mix(dust_hash(c + ivec2(0, 1)), dust_hash(c + ivec2(1, 1)), f.x), f.y);
}

int band_mix(int a, int b, int step, int steps) {
    int w = 0;
    for (int sh = 8; sh >= 0; sh -= 4) {
        int ca = (a >> sh) & 15, cb = (b >> sh) & 15;
        w |= ((ca * steps + (cb - ca) * step + steps / 2) / steps) << sh;
    }
    return w;
}

// the dust's $0RGB at a ground point: patches and ripples to a share 0..1 along the keys, stepped (12 steps) as the bands are
int dust_word(ivec2 at, int shore, int h) {
    vec2 p = vec2(at);
    float blot = dust_noise(p / DUST_PATCH) * 0.65 + dust_noise(p / DUST_FINE + 17.0) * 0.35;
    float ripple = sin((p.x * 0.8 + p.y * 0.6) / DUST_RIPPLE + blot * 9.0);
    float s = clamp(blot * 1.1 - 0.05 + ripple * 0.06, 0.0, 0.999);
    int st = int(s * 12.0), k = st / 4;
    int land = band_mix(DUST_KEYS[k], DUST_KEYS[k + 1], st % 4, 4);
    int t = clamp(max(shore * 4 / 256, h * 4 / 24), 0, 4);
    return t == 0 ? 0x542 : band_mix(0x653, land, t - 1, 3);
}
