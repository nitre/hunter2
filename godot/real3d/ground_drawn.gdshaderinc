// The ground as groundgpu.gdshader draws it, for any pass that must meet it exactly (gpushadow.gdshader).
// Needs ground_height.gdshaderinc and ground_cell.gdshaderinc.

// GROUND: TRUE HEIGHT (Ground.Height $36AA): every drawn triangle cut into cuts x cuts small triangles whose
// corners take ground_height at their own (x, z) - the card's ground follows the game's smooth bilinear height
// inside the cell. 1 = the flat triangle below, bit for bit. The mesh is 128*128*2*3*cuts*cuts (GpuWorld).
uniform int cuts = 1;

// The cut's lattice corners can sit exactly on the world's far edge (x = 65536), one column past ground_height's
// texture; the game's memory walk carries that into the next row's first point (ground_point does the same walk),
// which is ground_height at x = 0 one cell down (the x fraction is 0 there, so no other term survives).
int cut_height(sampler2D hmap, int x, int z) {
    if (z >= 65536) return 0;                                      // past the last row the memory walk is zero
    if (x >= 65536) return z + 512 >= 65536 ? 0 : ground_height(hmap, 0, z + 512);
    return ground_height(hmap, x, z);
}

// The heights one square either side of (x, z) - west, east, z - 512, z + 512 - the world's edge held at the edge:
// what SUN SHADING takes a ground point's slope from (sunshade.gdshaderinc ground_point_k).
ivec4 ground_point_sides(sampler2D hmap, int x, int z) {
    int xl = max(x - 512, 0), xr = min(x + 512, 65536), zb = max(z - 512, 0), zf = min(z + 512, 65536);
    return ivec4(cut_height(hmap, xl, z), cut_height(hmap, xr, z), cut_height(hmap, x, zb), cut_height(hmap, x, zf));
}

// The height groundgpu draws at the world spot (x, z): the cell's land triangle holding it (ground_cell_triangle),
// flat between its corners at cuts 1, else the small triangle of its cuts x cuts lattice holding it (a lattice
// square's "up" half below its anti-diagonal, its "down" half above), flat between that one's cut_height corners;
// or the water's flat 0 (ground_water_triangle). False where nothing is drawn. The far edge's pull (ground_far_edge)
// is left out: it moves only points past haze_far, where a shadow has faded out.
// water: the spot is on the water's triangle, not the land's.
bool drawn_ground(sampler2D hmap, sampler2D tmap, vec2 at, out float h, out bool water) {
    h = 0.0;
    water = false;
    vec2 q = at - 65536.0 * floor(at / 65536.0);                  // on the map, 0 .. 65536
    int col = min(int(q.x) >> 9, 127), row = min(int(q.y) >> 9, 127);
    for (int s = 0; s < 2; s++) {
        ivec3 t = ground_cell_triangle(tmap, col, row, s);
        water = false;
        if (t.x < 0) {
            t = ground_water_triangle(tmap, col, row, s);
            if (t.x < 0) continue;
            water = true;
        }
        ivec3 ca = ground_corner(hmap, col, row, t.x), cb = ground_corner(hmap, col, row, t.y), cc = ground_corner(hmap, col, row, t.z);
        vec2 e1 = vec2(cb.xz - ca.xz), e2 = vec2(cc.xz - ca.xz), r = q - vec2(ca.xz);
        float det = e1.x * e2.y - e1.y * e2.x;
        float u = (r.x * e2.y - r.y * e2.x) / det, v = (e1.x * r.y - e1.y * r.x) / det;
        if (u < -1e-4 || v < -1e-4 || u + v > 1.0001) continue;
        if (water) return true;
        int n = max(cuts, 1);
        if (n == 1) {
            h = float(ca.y) + u * float(cb.y - ca.y) + v * float(cc.y - ca.y);
            return true;
        }
        ivec2 pa = ca.xz, d10 = (cb.xz - ca.xz) / n, d01 = (cc.xz - ca.xz) / n;
        float fu = clamp(u, 0.0, 1.0) * float(n), fv = clamp(v, 0.0, 1.0) * float(n);
        int i = min(int(fu), n - 1), j = min(int(fv), n - 1);
        fu -= float(i); fv -= float(j);
        ivec2 a00 = pa + i * d10 + j * d01, a10 = a00 + d10, a01 = a00 + d01, a11 = a10 + d01;
        float h10 = float(cut_height(hmap, a10.x, a10.y)), h01 = float(cut_height(hmap, a01.x, a01.y));
        if (fu + fv <= 1.0) {
            float h00 = float(cut_height(hmap, a00.x, a00.y));
            h = h00 + fu * (h10 - h00) + fv * (h01 - h00);
        } else {
            float h11 = float(cut_height(hmap, a11.x, a11.y));
            h = h11 + (1.0 - fu) * (h01 - h11) + (1.0 - fv) * (h10 - h11);
        }
        return true;
    }
    return false;
}

bool drawn_height(sampler2D hmap, sampler2D tmap, vec2 at, out float h) {
    bool water;
    return drawn_ground(hmap, tmap, at, h, water);
}
