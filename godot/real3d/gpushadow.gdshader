shader_type spatial;
render_mode unshaded, cull_disabled, blend_mix, depth_draw_never, depth_test_disabled;
stencil_mode read, write, compare_not_equal, 1;

// ENHANCEMENT (renderer = 3d): a thing's flat ground shadow ($52A2: every corner at the ground
// height), computed on the card like gpumodels.gdshader. Each corner lies on the ground under it ($36AA there).
// Outdoors the shadow is laid over the ground drawn there, as the flat picture paints it: no depth test. Each pixel
// takes the point the picture shows there (the depth picture, along the ray from the eye through this flat point) and
// is darkened only when that point is the ground (within GROUND_SLACK of the height groundgpu draws there,
// ground_drawn.gdshaderinc) - a thing standing in the shadow is not, as the flat picture draws it after. When the
// ground came before the flat point, the ray must stay under the ground on the way to it (samples HILL_STEP apart):
// a hill between the eye and a shadow behind it is left alone. With the depth test a triangle bigger than a ground
// cell, as a building's thrown 500 and more, passed under the slopes between its corners and the stretch along the
// wall's foot was hidden. Indoors, or with the camera off: the depth test as before, done here.
// (layer = 1 is set on this shader's material by GpuWorld.)
// The colour, with SHADOWS: MORE off: the original's 13 shadows in their faces' own paint - colour 0, black (Objects.Draw:
// Faces(v, m, OwnShadows), halfBright only with the setting on). With it on, every shadow (those 13 too, as the flat
// picture): the original's half-bright bit (Play.ScreenOf's EHB mark): the colour already drawn under the shadow
// (the screen as the solid pass left it), each channel of its $0RGB word halved, the remainder dropped. An in-between
// colour no 16-level word gives (A1200 colours, the living sea) is halved in its 256 levels. Twice is still once,
// as the bit: every shadow reads the unshadowed picture, and the stencil lets the first one only.
// ENHANCEMENT (row HAZE): the ground under the shadow fades toward the far sea's colour with depth (world_hazed),
// so the shadow fades with it - the half mixes up to no darkening at all at the far edge (haze_amount of the same
// POSITION.w depth the card's colours haze by), in full colour. Haze off, or indoors: the half.
// ENHANCEMENT: on a sea square (type 0)
// the darkening is SEA_SHADOW of the land's, times the water's own brightness against SEA_BRIGHT - a lit patch
// shows the shadow, a dark one hardly - so the shadow breaks up with the sea's own pattern.
// ENHANCEMENT (SHADOWS: REAL): the sun's depth picture covers a square round the player, and the land alone reads it. Land
// inside that square is left to it here; land past it, and all the sea, takes this shadow. Past it the land keeps the light
// the picture's shadow would leave it (sunshadow.gdshaderinc SHADOW_K), so a shadow does not change as it comes into the square.

#include "res://real3d/place.gdshaderinc"
#include "res://real3d/world_colour.gdshaderinc"
#include "res://real3d/sunshade.gdshaderinc"
#include "res://real3d/gpumodels.gdshaderinc"
#include "res://real3d/view.gdshaderinc"
#include "res://real3d/ground_cell.gdshaderinc"
#include "res://real3d/ground_drawn.gdshaderinc"
#include "res://real3d/sunshadow.gdshaderinc"

uniform sampler2D under_tex : hint_screen_texture, filter_nearest;
uniform sampler2D shadow_types : filter_nearest;  // 128 x 128: the cell type bytes (0 = sea)
uniform sampler2D scene_depth : hint_depth_texture, filter_nearest;   // the solid pass's depth

const float SEA_SHADOW = 0.5;                     // a sea shadow's darkening, of the land's
const float SEA_BRIGHT = 0.19;                    // the sea's lit patches, brightness 0..1 (measured in the demo)
const float PULL = 0.996;                         // each corner drawn this share of its way from the eye
const float GROUND_SLACK = 1.0;                   // world units: a shown point this near the drawn ground is ground (measured: within 0.5)
const float HILL_STEP = 32.0;                     // world units between the hill test's samples (8 at most)

varying float depth_;                             // HAZE: how far ahead of the eye (POSITION.w), as gpupoints
varying flat int paint_;                          // the face's own colour (SHADOWS: MORE off)
varying vec2 ground_xz;                           // where on the map the shadow lies, world units
varying float ground_h;                           // and its height there (the flat triangle's)
varying vec3 ray_;                                // from the eye to that point: x, height, z

int cell_at(float v) { return int(floor(v)) & 0xFFFF; }     // a world place as the map's own 16 bits

void vertex() {
    PROJECTION_MATRIX = wide_projection(PROJECTION_MATRIX);   // the TV looks' wide game pixels (world_colour.gdshaderinc)
    vec3 p; int colour; bool pull;
    paint_ = 0;
    ground_xz = vec2(0.0);
    ground_h = 0.0;
    ray_ = vec3(0.0);
    if (gpu_model_vertex(block_vertex(INSTANCE_ID, VERTEX_ID), p, colour, pull)) {   // the slot's number (GpuWorld.DrawBlocks)
        paint_ = colour;
        ground_xz = p.xz;
        vec3 rel;
        if (cam_on && !inside_view) {
            p.y = float(ground_height(cam_map, int(round(p.x)) & 0xFFFF, int(round(p.z)) & 0xFFFF));
            float yaw, pitch;
            vec3 eye = view_eye(yaw, pitch);
            ray_ = p - eye;
            rel = view_from(vec3(p.x, p.y, -p.z), eye.x, eye.y, eye.z, yaw, pitch);   // = view_rel
        } else
            rel = view_rel(vec3(p.x, p.y, -p.z));
        ground_h = p.y;
        POSITION = PROJECTION_MATRIX * vec4((MODELVIEW_MATRIX * vec4(rel, 1.0)).xyz * PULL, 1.0);
        depth_ = POSITION.w;
    } else {
        POSITION = vec4(2.0, 2.0, 2.0, 1.0);
        depth_ = 0.0;
    }
}

void fragment() {
    vec3 spot = vec3(ground_xz.x, ground_h, ground_xz.y);           // where the shadow lies: the shown ground, outdoors
    bool water = false;
    float d = texture(scene_depth, SCREEN_UV).r;
    vec4 v = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, d, 1.0);
    float shown = -v.z / v.w;                                       // the picture's depth here, as POSITION.w
    if (!cam_on || inside_view) {
        if (depth_ > shown * 1.00001) discard;                     // the depth test
    } else {
        if (d <= 0.0) discard;                                      // nothing drawn here (the sky)
        float t = shown * PULL / depth_;                            // along the ray: 1 = this flat point
        vec3 off = ray_ * (t - 1.0);                                // from this flat point to the shown one
        vec3 at = vec3(ground_xz.x, ground_h, ground_xz.y) + off;
        float under;
        if (!drawn_ground(cam_map, shadow_types, at.xz, under, water) || abs(at.y - under) > GROUND_SLACK) discard;   // a thing, not the ground
        if (t < 1.0) {                                              // the ground first: under it all the way to this point?
            int n = min(int(length(off) / HILL_STEP), 8);
            for (int i = 1; i <= n; i++) {
                vec3 s = at - off * (float(i) / float(n + 1));
                float g;
                if (drawn_height(cam_map, shadow_types, s.xz, g) && s.y > g + GROUND_SLACK) discard;   // over open ground: a hill in front
            }
        }
        spot = at;
    }
    ivec2 cell = (ivec2(floor(spot.xz)) & ivec2(0xFFFF)) / 512;
    bool sea = !cam_interior && (int(texelFetch(shadow_types, cell, 0).r + 0.5) == 0 || real_shadows && water);   // a coast square's water too: the picture is not read there
    bool real = real_shadows && cam_on && !inside_view && !sea;
    if (real && in_sun_picture(spot)) discard;
    if (!own_shadows)
        ALBEDO = world_hazed(paint_, FRAGCOORD, cam_interior ? 0.0 : depth_);
    else {
        vec3 c = floor(to_display(texture(under_tex, SCREEN_UV).rgb) * 255.0 + 0.5);   // 0..255 a channel
        vec3 nib = floor(c / 17.0 + 0.5);
        bool word = all(equal(nib * 17.0, c));                                           // a 16-level colour: its $0RGB word
        vec3 half_ = word ? floor(nib / 2.0) * 17.0 : floor(c / 2.0);
        float f = haze_amount(cam_interior ? 0.0 : depth_);
        if (real) {
            ivec4 n = ground_point_sides(cam_map, cell_at(spot.x), cell_at(spot.z));
            half_ = c * min(ground_sun_level(SHADOW_K) / ground_sun_level(ground_point_k(n.x, n.y, n.z, n.w)), 1.0);
        }
        if (sea) {
            float lit = clamp(dot(c / 255.0, vec3(0.299, 0.587, 0.114)) / SEA_BRIGHT, 0.0, 1.0);
            f = 1.0 - (1.0 - f) * SEA_SHADOW * lit;
        }
        vec3 m = mix(half_, c, f);
        if (f > 0.0 || real) m = floor(m + 0.5);                                                 // full colour, as world_hazed8
        ALBEDO = to_linear(m / 255.0);
    }
}
