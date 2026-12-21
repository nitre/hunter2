shader_type spatial;
render_mode unshaded, cull_disabled;

// STUNTIN': the start crane's chains (GameView.CraneStep). One chain's mesh, built once standing at the origin at heading
// 0 (world units x, height, -z, as the road's), drawn once a chain: INSTANCE_CUSTOM = its foot's place (x, height, z) and
// the car's heading (radians). Turned, placed, swung, then moved to the eye and coloured as the road is (road.gdshader):
// UV.x = the colour word, UV.y = the light.

#include "res://real3d/world_colour.gdshaderinc"
#include "res://real3d/view.gdshaderinc"

// A chain's swing (GameView.ChainSwing): a row a chain, a texel a node up from its foot (sway_gap world units apart,
// a height unit half a world unit): how far it is off the straight line, world x and z.
uniform sampler2D sway_tex : filter_nearest;
uniform float sway_gap = 6.0;
uniform int sway_nodes = 32;

varying flat float word_;
varying float light_;
varying float depth_;

void vertex() {
    word_ = UV.x;
    light_ = UV.y;
    float c = cos(INSTANCE_CUSTOM.w), s = sin(INSTANCE_CUSTOM.w);
    float lx = VERTEX.x, lz = -VERTEX.z;                                   // the mesh's z is the game's, negated
    // let go, it swings: its way off the straight line (x, z) at this height, slid between the two nodes round it
    float n = VERTEX.y * 0.5 / sway_gap;
    int i = int(floor(n));
    vec2 lo = i < sway_nodes ? texelFetch(sway_tex, ivec2(i, INSTANCE_ID), 0).rg : vec2(0.0);
    vec2 hi = i + 1 < sway_nodes ? texelFetch(sway_tex, ivec2(i + 1, INSTANCE_ID), 0).rg : vec2(0.0);
    vec2 off = mix(lo, hi, fract(n));
    vec3 at = vec3(INSTANCE_CUSTOM.x + lx * c + lz * s + off.x, INSTANCE_CUSTOM.y + VERTEX.y, -(INSTANCE_CUSTOM.z - lx * s + lz * c + off.y));
    POSITION = PROJECTION_MATRIX * vec4((MODELVIEW_MATRIX * vec4(view_rel(at), 1.0)).xyz, 1.0);
    depth_ = POSITION.w;
}

void fragment() {
    int lv = min(15, fade_level + 15 - day_level);
    int c = faded(int(round(word_)), lv >= 15 ? 16 : lv);
    vec3 rgb = nibbles(death_step > 0 ? death_faded(c, death_step) : c) * 17.0;
    vec3 lit = min(rgb * light_, vec3(255.0));
    ALBEDO = to_linear(floor(mix(lit, sky_nib(5) * 17.0, haze_amount(depth_)) + 0.5) / 255.0);
}
