using System;
using System.Linq;
using Godot;
using Hunter.Rules;

namespace Hunter;

// HUNTER_LIVE's commands (Live.cs): read and change the running game. Numbers: decimal, or 0x hex.
public partial class GameView
{
    readonly Live? live = OS.HasFeature("editor") && System.Environment.GetEnvironmentVariable("HUNTER_LIVE") is { } port ? new Live(int.Parse(port)) : null;   // never in an exported game
    FreeCamera? liveCam = HeldCamera();                    // cam: held over every other camera until "cam off"

    /// <summary>Recording only (HUNTER_CAM=x,y,z,yaw,pitch[,zoom], set by run_game --cam): the 3D camera held there for the whole
    /// run, as the live "cam" command holds it - world units (x east, y height, z north), radians (yaw 0 north, pitch down).</summary>
    static FreeCamera? HeldCamera()
    {
        if (System.Environment.GetEnvironmentVariable("HUNTER_CAM") is not { Length: > 0 } s) return null;
        var a = s.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        GD.Print($"HUNTER_CAM: held at {a[0]},{a[1]},{a[2]} yaw {a[3]} pitch {a[4]}");
        return new FreeCamera((a[0], a[1], a[2]), (float)a[3], (float)a[4], a.Length > 5 ? (float)a[5] : 1f);
    }
    (int Row, int Type, int Model, int X, int Z, int Heading, int Lift)? livePose;   // pose: one record drawn as another thing

    /// <summary>The live "pose" around the card's upload: record Row dressed as Type / Model at X Z, facing Heading, for this
    /// draw only - the game's record put back after (the game rebuilds its live records from its store each frame anyway).</summary>
    void WithPose(Action draw)
    {
        if (livePose is not { } p || p.Row < 0 || p.Row >= play.State.Entities.All.Length) { draw(); return; }
        var e = play.State.Entities.All[p.Row];
        var saved = (byte[])e.B.Clone();
        var (hf, pf, rf) = (e.HeadingFine, e.PitchFine, e.RollFine);
        var g = play.State.Ground.Height((ushort)p.X, (ushort)p.Z);
        e.B[0] = 1; e.B[0x1C] = 1;                                              // in use, and in view (the game set +$1C where the record really is)
        e.SetW(4, p.Type); e.B[0x24] = 0; e.B[0x25] = (byte)p.Model;
        e.SetW(0x4A, p.X); e.SetW(0x4E, p.Z); e.SetW(0x4C, g + p.Lift); e.SetW(0x74, g);
        e.SetW(0x50, p.X); e.SetW(0x52, g + p.Lift); e.SetW(0x54, p.Z);
        e.SetW(0x7E, p.Heading); e.HeadingFine = (ushort)p.Heading;
        e.B[0x7C] = 0; e.B[0x80] = 0; e.PitchFine = 0; e.RollFine = 0; e.SetW(0x3E, 0);
        try { draw(); }
        finally { saved.CopyTo(e.B, 0); (e.HeadingFine, e.PitchFine, e.RollFine) = (hf, pf, rf); }
    }

    Joystick liveJoy;                                      // joy: held over the real stick for liveJoyLeft passes
    int liveJoyLeft;

    bool liveFreeze;                                       // freeze on: the game moves only while joy or run has frames left
    int liveRunLeft;
    int liveSteps;                                         // game steps run (frame): Audio.Frame counts the recording's passes, frozen ones too

    /// <summary>Freeze on and nothing held or running: this frame does nothing (the clock stands too).</summary>
    bool LiveFrozen()
    {
        if (liveFreeze && liveJoyLeft == 0)
        {
            if (liveRunLeft == 0) return true;
            liveRunLeft--;
        }
        liveSteps++;
        return false;
    }

    Func<string>? liveWatch;                               // watch: what is watched, read as text
    string? liveWatchWas, liveWatchHit;

    /// <summary>Once a frame: a watched value that changed stops the game (freeze on, nothing held or running)
    /// and keeps what it was, what it became and what the game was doing.</summary>
    void LiveWatch()
    {
        if (liveWatch is null) return;
        var now = liveWatch();
        if (now == liveWatchWas) return;
        liveWatchHit = $"changed at frame {liveSteps}: {liveWatchWas} -> {now}; mode {play.Mode}, waiting {play.Waiting}, quit {play.Quit}, "
            + $"paused {play.Paused}, inside {play.State.InsideView}, end screens {ending is not null}, briefing {brief is not null}";
        liveWatchWas = now;
        liveFreeze = true; liveJoyLeft = 0; liveRunLeft = 0;
    }

    Joystick? LiveJoy()
    {
        if (liveJoyLeft == 0) return null;
        liveJoyLeft--;
        return liveJoy;
    }

    Hunter.Rules.FineGround? cardFine; byte[]? cardMap;

    /// <summary>run_game --input "N:freeze": the live tool's "freeze on" at frame N.</summary>
    public void LiveFreeze() => liveFreeze = true;

    const string LiveHelp = """
        ents                      live records: row type x y z ground model(+$25) shadow(+$24)
        pose ROW TYPE MODEL X Z HEADING [LIFT] | pose off   the card draws record ROW as that type and model at X Z (LIFT up), facing HEADING - the picture only
        get ROW OFF [N]           N bytes (default 2) of record ROW from OFF, hex
        set ROW OFF HEXBYTES      write bytes into record ROW from OFF (e.g. set 0 0x25 3c)
        move ROW X Z [Y]          place record ROW (Y default: the ground there)
        place REC X Z [TURN] [keep] [y=H]  move world grid record REC (tools/probes/world_types.py's number); keep: it stays
                                  in its own slot, only its place changes (a frozen still: past the 8 a patch holds); y=H: H above the ground
        setting KEY LABEL         a setting as the menu words it (e.g. setting haze FINE)
        ground X Z [X Z ...]      the ground's height at each place
        clock HOUR MINUTE         the game clock (the sun follows)
        cam X Y Z YAW PITCH [ZOOM] | cam off   hold the 3D camera (world units, radians)
        pause                     press p: the game's own pause, on/off (the clock stops)
        shot PATH                 the window as a PNG
        shot3d PATH               the 3D view alone at its own size (HUNTER_VIEW_SCALE=n: n x the game's pixels, past the window)
        frame                     the frame number, clock, player place
        wire on|off               Godot's own wireframe of the 3D view (a test)
        eye                       the camera's eye height, its place, the smooth and drawn ground there, the highest ground to the player
        flames                    Stuntin': each boost flame's foot (row, stack, x y z with Godot's z) and its pipe's open-end corner numbers
        flamegap                  Stuntin': the player's car's flame feet less their pipes' drawn open ends (x y z each), one frame - true only frozen
        corners ROW [shadow|raw|old]  where the card puts ROW's triangle corners (or its shadow's; raw = before the ground fit;
                                  old = the fit by heights only, as before vehicles turned, with the turned body's lift;
                                  ids = as drawn, the colour replaced by corner number x 8 + bake marks, + 100000 past the model's corners)
        joy DIRS FRAMES           hold the stick (letters u d l r f, f = fire; "-" = let go) for FRAMES frames
        log                       the log book's places as its little map marks them (to the nearest 512-unit square), from you
        carry                     what you carry: each item and how many
        status                    the play checks in one: place and clock, screen open or not, on foot / swimming / in what, last message
        dronemap                  the marks the last drone map (the screen the drone opens) drew: kind and place on the map (what a player sees, as data)
        overlay [X Y W H]         the overlay map (key M, drawn over play) as rows of colour digits, and where you are on it
        radar                     the panel's radar as rows of dots (when it is on)
        view                      what the 3D view shows, nearest first: name, left / right / ahead, how far
        buttons                   the open screen's buttons (map, log book ...) and where to click each
        watch ROW OFF [N] | watch state NAME | watch hit | watch off
                                  stop the game (freeze) the frame the value changes; "watch hit" says when and what the game was doing
        freeze on|off        on: the game stands still (clock too) except while joy or run has frames left
        run FRAMES                let the game run FRAMES frames with the stick let go (for freeze on)
        key HEX                   a key going down (raw Amiga code, e.g. key 0x40 = space)
        click X Y                 a left click at game-picture X Y (320 x 200)
        state [NAME [OFF N]]      the game's state (rules WorldState): no NAME lists every name; a byte array prints N bytes hex from OFF
                                  (e.g. state Items 0 64 = what is carried, rules Games.cs Unmet reads it)
        text                      the last 200 lines of text drawn anywhere (messages, log book, map, store, menus), oldest first
        savecheck [restore]       the sand island: the game written as a save block (no file), its planet block read back
                                  (load, bank, the refinery's words); restore: put back over the running planet
        mission                   the mission record ($9072 + $20A, 16 bytes hex), day, hour, objectives still open (Games.Unmet)
        """;

    /// <summary>Moves world grid record rec (tools/probes/world_types.py's number) to x:z - into the first free slot
    /// of that place's cell ($82BA), as a write-back would; the old slot freed; turn: the turn byte (0 = north,
    /// growing east). HUNTER_PLACE and the live "place".</summary>
    string PlaceRecord(int rec, int x, int z, int? turn, bool keep = false, int lift = 0)
    {
        var grid = play.State.Grid;
        var from = rec * 16;
        var cell = ((z >> 1) & 0x7800) + ((x >> 5) & 0x780);
        var to = keep ? from : Enumerable.Range(0, 8).Select(k => cell + k * 16).FirstOrDefault(r => (grid[r] | grid[r + 1]) == 0, -1);
        if (to < 0) return $"cell of {x}:{z} full";
        Array.Copy(grid, from, grid, to, 16);
        if (to != from) Array.Clear(grid, from, 16);
        grid[to + 6] = (byte)(x >> 8); grid[to + 7] = (byte)x;
        grid[to + 10] = (byte)(z >> 8); grid[to + 11] = (byte)z;
        // its height too (+8): the ground at the new place. Left as the old place's, the thing hung in the air or sat in
        // the ground there, and the game's pitch for a parked vehicle ($42A6: its height less the ground ahead) came out steep
        var h = play.State.Ground.Height((ushort)x, (ushort)z) + lift;   // y=: that far above the ground (a bird in the sky)
        grid[to + 8] = (byte)(h >> 8); grid[to + 9] = (byte)h;
        if (turn is { } t) grid[to + 12] = (byte)t;
        return $"record {rec} -> slot {to / 16} at {x}:{z}";
    }

    // "corners": the card's own placing (gpumodels.gdshader's model_clip: the fit, walls down; gpushadow.gdshader: on the
    // ground) run for one record's triangle corners, read back - world units, 16ths, 24 bits a value
    const string CornersShader = """
        shader_type canvas_item;
        render_mode blend_disabled;
        #include "res://real3d/place.gdshaderinc"
        #include "res://real3d/world_colour.gdshaderinc"
        #include "res://real3d/sunshade.gdshaderinc"
        #include "res://real3d/gpumodels.gdshaderinc"
        #include "res://real3d/view.gdshaderinc"
        #include "res://real3d/ground_contact.gdshaderinc"
        uniform int live_row;
        uniform int live_raw;                                   // 1: the corners as turned and placed, without the ground fit; 2: the fit by heights only (the rule before vehicles turned)

        void fragment() {
            ivec2 fc = ivec2(FRAGCOORD.xy);
            int id = live_row * tri_slots * 3 + fc.y;
            vec3 p; int colour; bool pull; vec3 rot; bool own_side;
            bool ok;
            if (layer == 0) {
                ok = gpu_model_vertex_rot(id, p, colour, pull, rot, own_side);
                vec4 fit; vec2 c;
                if (ok && live_raw != 1 && contact_fit_row(live_row, fit, c)) {
                    if (live_raw == 2) fit.w = CONTACT_NO_TURN;
                    p = contact_turn(fit, c, p, rot.x * 0.5, rot.z * 0.5); p.y = walls_down(c, p.x, p.z, p.y);
                }
            } else {
                ok = gpu_model_vertex(id, p, colour, pull);
                if (ok && cam_on && !inside_view) p.y = float(ground_height(cam_map, int(round(p.x)) & 0xFFFF, int(round(p.z)) & 0xFFFF));
            }
            if (live_raw == 3 && ok) {                          // "ids": in place of the colour, the model corner number x 8 + its bake marks (1 slab copy, 2 rod copy, 4 rod centre), + 100000 past the model's own corners
                vec4 mi = texelFetch(model_tex, ivec2(_eb(ent_tex, live_row, 0x25), 0), 0);
                int start = int(mi.g + 0.5), base = int(mi.r + 0.5), slot = fc.y / 3, cn = fc.y - slot * 3;
                vec4 tri = texelFetch(tri_tex, tri_texel(start + slot, 0), 0);
                int vidx = int((cn == 0 ? tri.r : (cn == 1 ? tri.g : tri.b)) + 0.5);
                int mk = (int(floor(texelFetch(tri_tex, tri_texel(start + slot, 2), 0).a + 0.5)) >> (3 * cn)) & 7;
                colour = vidx * 8 + mk + (vidx >= _head(_at(base)).z ? 100000 : 0);
            }
            if (live_raw == 4 && ok) {                          // "fit": the fit's own sums for this corner (ground_contact.gdshaderinc contact_fit): x = the height the
                // fit's turn gives it, y = as drawn, z = the same sums on the drawing's own corner (place.gdshaderinc model_local; = x unless the walk and it differ); colour = 1 contact + 2 rides + 4 a vehicle's wheel rule
                vec4 mi = texelFetch(model_tex, ivec2(_eb(ent_tex, live_row, 0x25), 0), 0);
                int start = int(mi.g + 0.5), base = int(mi.r + 0.5), slot = fc.y / 3, cn = fc.y - slot * 3;
                vec4 tri = texelFetch(tri_tex, tri_texel(start + slot, 0), 0);
                int vidx = int((cn == 0 ? tri.r : (cn == 1 ? tri.g : tri.b)) + 0.5);
                int at = _at(base); int count = _head(at).z;
                int ex = _euw(ent_tex, live_row, 0x4A), ey = _ew(ent_tex, live_row, 0x4C), ez = _euw(ent_tex, live_row, 0x4E), eg = _ew(ent_tex, live_row, 0x74);
                ivec4 artic = entity_artic(ent_tex, entprev_tex, anim_tex, 0, 1, live_row, base);
                ivec3 ang = ivec3(_eb(ent_tex, live_row, 0x80), _eb(ent_tex, live_row, 0x7C), _eb(ent_tex, live_row, 0x7E));
                int low = model_min_y(trig_tex, at, artic, ang, 0, ivec3(0, ey, 0));
                int lift = lift_to_ground(eg, low);
                bool wheeled = _ew(ent_tex, live_row, 4) <= 0x12;
                _Walk w = _Walk(ivec3(0), ivec3(0), ivec3(0), 0); bool rides = true; int bottom = 32767;
                for (int k = 0; k < count; k++) {
                    int f = _corner(at, k).w;
                    if (f != 0) rides = ((f >> 4) & 7) == 0 || (((f >> 4) & 7) == 1 && ((f >> 2) & 3) == 0);
                    int oy = _walk_step(w, trig_tex, at, k, artic).y;
                    if (!wheeled || rides) bottom = min(bottom, oy);
                }
                w = _Walk(ivec3(0), ivec3(0), ivec3(0), 0); rides = true; ivec3 own = ivec3(0); bool mine = false;
                for (int k = 0; k < count && k <= vidx; k++) {
                    int f = _corner(at, k).w;
                    if (f != 0) rides = ((f >> 4) & 7) == 0 || (((f >> 4) & 7) == 1 && ((f >> 2) & 3) == 0);
                    own = _walk_step(w, trig_tex, at, k, artic);
                    mine = k == vidx;
                }
                vec4 fit2; vec2 c2; float ty = -9999.0;
                if (mine && contact_fit_row(live_row, fit2, c2)) {
                    vec3 vv = corner_fine(own, ang, entity_frac(ent_tex, live_row), trig_tex);    // as contact_fit turns it
                    float h = vv.y + float(ey + _waterline(at) + lift);
                    ty = contact_turn(fit2, c2, vec3(float(ex) + vv.x * 0.5, h, float(ez) + vv.z * 0.5), vv.x * 0.5, vv.z * 0.5).y;
                }
                float tf = -9999.0;                             // the same with the drawing's corner (fine angles, place.gdshaderinc entity_corner_rot)
                if (mine && contact_fit_row(live_row, fit2, c2)) {
                    vec3 vf = corner_fine(model_local(trig_tex, at, vidx, artic), ang, entity_frac(ent_tex, live_row), trig_tex);
                    float h = vf.y + float(ey + _waterline(at) + lift);
                    tf = contact_turn(fit2, c2, vec3(float(ex) + vf.x * 0.5, h, float(ez) + vf.z * 0.5), vf.x * 0.5, vf.z * 0.5).y;
                }
                bool contact = mine && own.y <= bottom + 3 && (!wheeled || rides);
                p = vec3(ty, p.y, tf);
                colour = (contact ? 1 : 0) + (rides ? 2 : 0) + (wheeled ? 4 : 0) + (mine ? 0 : 1000);
            }
            float v = fc.x == 0 ? p.x : (fc.x == 1 ? p.y : (fc.x == 2 ? p.z : (ok ? float(colour) + 1.0 : 0.0)));
            int iv = int(round(v * 16.0));
            COLOR = vec4(float(iv & 0xFF) / 255.0, float((iv >> 8) & 0xFF) / 255.0, float((iv >> 16) & 0xFF) / 255.0, 1.0);
        }
        """;

    const string PartsShader = """
        shader_type canvas_item;
        render_mode blend_disabled;
        #include "res://real3d/place.gdshaderinc"
        #include "res://real3d/world_colour.gdshaderinc"
        #include "res://real3d/sunshade.gdshaderinc"
        #include "res://real3d/gpumodels.gdshaderinc"
        uniform int live_row;

        void fragment() {
            ivec2 fc = ivec2(FRAGCOORD.xy);
            int b25 = _eb(ent_tex, live_row, 0x25);
            int base = int(texelFetch(model_tex, ivec2(b25, 0), 0).r + 0.5);
            int at = _at(base);
            ivec4 artic = entity_artic(ent_tex, entprev_tex, anim_tex, 0, 1, live_row, base);
            bool ok = fc.y < _measured(at);
            ivec3 v = ok ? model_local(trig_tex, at, fc.y, artic) : ivec3(0);
            float f = fc.x == 0 ? float(v.x) : (fc.x == 1 ? float(v.y) : (fc.x == 2 ? float(v.z) : (ok ? float(_corner(at, fc.y).w) + 1.0 : 0.0)));
            int iv = int(round(f * 16.0));
            COLOR = vec4(float(iv & 0xFF) / 255.0, float((iv >> 8) & 0xFF) / 255.0, float((iv >> 16) & 0xFF) / 255.0, 1.0);
        }
        """;

    /// <summary>Record row's model's corners as the card's part walk turns them this frame (model_local: each part by its
    /// articulation, before the record's own turn and place): "corner x y z flag" a line, the model's own units.</summary>
    async System.Threading.Tasks.Task<string> LiveParts(int row)
    {
        var gpu = real3d?.Gpu ?? throw new InvalidOperationException("no card view (renderer=3d)");
        var src = gpu.ModelsMaterial;
        var mat = new ShaderMaterial { Shader = new Shader { Code = PartsShader } };
        foreach (var u in src.Shader.GetShaderUniformList())
        {
            var name = (string)u.AsGodotDictionary()["name"];
            mat.SetShaderParameter(name, src.GetShaderParameter(name));
        }
        mat.SetShaderParameter("live_row", row);
        var size = new Vector2I(4, 1024);
        var vp = new SubViewport { Size = size, Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Once };
        AddChild(vp);
        vp.AddChild(new ColorRect { Size = size, Material = mat });
        await ToSignal(GetTree(), "process_frame");
        await ToSignal(GetTree(), "process_frame");
        var img = vp.GetTexture().GetImage();
        vp.QueueFree();
        double V(int x, int y) { var c = img.GetPixel(x, y); return ((c.R8 | c.G8 << 8 | c.B8 << 16) << 8 >> 8) / 16.0; }
        var lines = new System.Collections.Generic.List<string>();
        for (var y = 0; y < size.Y; y++)
            if (V(3, y) > 0) lines.Add($"{y} {V(0, y)} {V(1, y)} {V(2, y)} {V(3, y) - 1}");
        return lines.Count == 0 ? "none" : string.Join("\n", lines);
    }

    /// <summary>STUNTIN: each of the player's car's boost flames' foot against its pipe's open end as the card draws it, taken in the same
    /// frame (the feet copied and the card's inputs copied before the readback renders): "stack dx dy dz" in world units, and the
    /// slide's fraction then.</summary>
    async System.Threading.Tasks.Task<string> LiveFlameGap()
    {
        if (real3d is null) return "ERROR no 3D view";
        var f = Engine.GetPhysicsInterpolationFraction();
        var feet = flameFeet.Where(t => t.Row == 0).ToList();
        if (feet.Count == 0) return "no flames";
        var model = play.State.Entities.All[0].W(4) == ScrRace.Jeep ? real3d.Gpu.JeepRacerModel : real3d.Gpu.RacerModel;
        var stacks = play.State.Entities.All[0].W(4) == ScrRace.Jeep ? JeepKit.Stacks : RacingKit.Stacks;
        var cs = real3d.Gpu.Store.Models[model].Corners;
        var text = await LiveCorners(0, false, 3);
        var drawn = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<(double X, double Y, double Z)>>();
        foreach (var l in text.Split('\n'))
        {
            var p = l.Split(' ');
            if (p.Length != 6) continue;
            var id = (int)double.Parse(p[5], System.Globalization.CultureInfo.InvariantCulture);
            if (id >= 100000) continue;
            double P(int i) => double.Parse(p[i], System.Globalization.CultureInfo.InvariantCulture);
            if (!drawn.TryGetValue(id / 8, out var list)) drawn[id / 8] = list = [];
            list.Add((P(2), P(3), P(4)));
        }
        var lines = new System.Collections.Generic.List<string> { $"f {f:0.000}" };
        foreach (var (_, stack, at) in feet)
        {
            var (tip, _) = stacks[stack];
            var pts = Enumerable.Range(0, cs.Length).Where(k =>
            {
                double dx = cs[k].X / (double)RacingKit.Fine - tip.X, dy = cs[k].Y / (double)RacingKit.Fine - tip.Y, dz = cs[k].Z / (double)RacingKit.Fine - tip.Z;
                return Math.Abs(Math.Sqrt(dx * dx + dy * dy + dz * dz) - RacingKit.StackR) < 0.3;
            }).SelectMany(k => drawn.TryGetValue(k, out var q) ? q : []).ToList();
            if (pts.Count == 0) { lines.Add($"{stack} not drawn"); continue; }
            double cx = pts.Average(q => q.X), cy = pts.Average(q => q.Y), cz = pts.Average(q => q.Z);
            static string S(double v) => (v >= 0 ? "+" : "") + v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            lines.Add($"{stack} {S(at.X - cx)} {S(at.Y - cy)} {S(-at.Z - cz)}");
        }
        return string.Join("\n", lines);
    }

    /// <summary>Where the card puts record row's triangle corners this frame: "slot corner x y z colour" a line,
    /// world units; shadow = its shadow layer (on the ground), else the model as drawn.</summary>
    async System.Threading.Tasks.Task<string> LiveCorners(int row, bool shadow, int raw = 0)
    {
        var gpu = real3d?.Gpu ?? throw new InvalidOperationException("no card view (renderer=3d)");
        var src = shadow ? gpu.ShadowsMaterial : gpu.ModelsMaterial;
        var slots = (int)src.GetShaderParameter("tri_slots");
        var mat = new ShaderMaterial { Shader = new Shader { Code = CornersShader } };
        foreach (var u in src.Shader.GetShaderUniformList())
        {
            var name = (string)u.AsGodotDictionary()["name"];
            mat.SetShaderParameter(name, src.GetShaderParameter(name));
        }
        mat.SetShaderParameter("layer", shadow ? 1 : 0);
        mat.SetShaderParameter("live_row", row);
        mat.SetShaderParameter("live_raw", raw);
        var size = new Vector2I(4, slots * 3);
        var vp = new SubViewport { Size = size, Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Once };
        AddChild(vp);
        vp.AddChild(new ColorRect { Size = size, Material = mat });
        await ToSignal(GetTree(), "process_frame");
        await ToSignal(GetTree(), "process_frame");
        var img = vp.GetTexture().GetImage();
        vp.QueueFree();
        double V(int x, int y) { var c = img.GetPixel(x, y); return ((c.R8 | c.G8 << 8 | c.B8 << 16) << 8 >> 8) / 16.0; }
        var lines = new System.Collections.Generic.List<string>();
        for (var y = 0; y < size.Y; y++)
            if (V(3, y) > 0) lines.Add($"{y / 3} {y % 3} {V(0, y)} {V(1, y)} {V(2, y)} {V(3, y) - 1}");
        return lines.Count == 0 ? "none drawn" : string.Join("\n", lines);
    }

    // "breakstars": the small stars where a blast's panels break (pieces.gdshaderinc break_star_at / break_star_corner), run for
    // one blast row at t frames after it blew up and read back - world units, 16ths
    const string BreakStarsShader = """
        shader_type canvas_item;
        render_mode blend_disabled;
        #include "res://real3d/place.gdshaderinc"
        #include "res://real3d/world_colour.gdshaderinc"
        #include "res://real3d/sunshade.gdshaderinc"
        #include "res://real3d/own_colours.gdshaderinc"
        #include "res://real3d/gpumodels.gdshaderinc"
        #include "res://real3d/view.gdshaderinc"
        #include "res://real3d/ground_cell.gdshaderinc"
        #include "res://real3d/pieces.gdshaderinc"
        uniform sampler2D blast_tex : filter_nearest;
        uniform int star_slots;
        uniform int live_row;
        uniform float live_t;

        void fragment() {
            ivec2 fc = ivec2(FRAGCOORD.xy);
            int per = 1 + star_slots * 3;                       // a star's lines: where it stands, then its corners
            int n = fc.y / per, r = fc.y - n * per;
            vec4 info = texelFetch(blast_info, ivec2(live_row, 0), 0), from = texelFetch(blast_info, ivec2(live_row, 1), 0);
            vec3 p = vec3(0.0), pm = vec3(0.0); float a = 0.0, b = 0.0;
            bool ok;
            if (r == 0) {
                vec3 at; float tb, radius;
                ok = break_star_at(blast_tex, cam_map, live_row, from, n, at, tb, radius);
                p = vec3(at.x * 0.5, at.y, at.z * 0.5); a = tb; b = radius;
                    if (ok && break_panel_at(blast_tex, cam_map, live_row, from, n, live_t, at)) pm = vec3(at.x * 0.5, at.y, at.z * 0.5);
            } else {
                int colour;
                ok = break_star_corner(blast_tex, cam_map, live_row, from, int(info.b + 0.5), n, (r - 1) / 3, (r - 1) % 3, live_t, p, colour);
                a = float(colour);
            }
            if (ok && r != 0) b = float(ground_height(cam_map, int(round(p.x)) & 0xFFFF, int(round(p.z)) & 0xFFFF));
            float v = fc.x == 0 ? p.x : (fc.x == 1 ? p.y : (fc.x == 2 ? p.z : (fc.x == 3 ? a : (fc.x == 4 ? b : (fc.x == 5 ? (ok ? 1.0 : 0.0) : pm[fc.x - 6])))));
            int iv = int(round(v * 16.0));
            COLOR = vec4(float(iv & 0xFF) / 255.0, float((iv >> 8) & 0xFF) / 255.0, float((iv >> 16) & 0xFF) / 255.0, 1.0);
        }
        """;

    /// <summary>"breakstars": the blasts kept; "breakstars ROW [T [KICK [ARMS]]]": that blast's small stars T frames after it blew up (left
    /// out: now) - "star n at x y z breaks tb size r panel x y z" a star (panel: its panel's middle at T, whole), then "n slot corner x y z colour ground" a drawn corner.</summary>
    async System.Threading.Tasks.Task<string> LiveBreakStars(int row, float t, float kick = float.NaN, float arms = float.NaN)
    {
        var gpu = real3d?.Gpu ?? throw new InvalidOperationException("no card view (renderer=3d)");
        var src = gpu.BreakStarsMaterial;
        var clock = (float)src.GetShaderParameter("piece_clock");
        if (row < 0)
            return string.Join("\n", Enumerable.Range(0, gpu.BlastRows).Select(i => { var b = gpu.BlastRow(i); return $"blast {i}: model {b.Model:X2}, {clock - b.Start} frames ago, {(b.Hit ? $"hit, star model {b.Star:X2}" : "no hit")}"; }).DefaultIfEmpty("no blasts"));
        var slots = (int)src.GetShaderParameter("star_slots");
        var mat = new ShaderMaterial { Shader = new Shader { Code = BreakStarsShader } };
        foreach (var u in src.Shader.GetShaderUniformList())
        {
            var name = (string)u.AsGodotDictionary()["name"];
            mat.SetShaderParameter(name, src.GetShaderParameter(name));
        }
        var info = gpu.BlastRow(row);
        if (float.IsNaN(t)) t = clock - info.Start;
        mat.SetShaderParameter("live_row", row);
        mat.SetShaderParameter("live_t", t);
        if (!float.IsNaN(kick)) mat.SetShaderParameter("piece_kick", kick);   // the readback only: the flight with another kick (0 = none)
        if (!float.IsNaN(arms)) mat.SetShaderParameter("piece_arms", arms);   // and another pull to the star's arms
        var per = 1 + slots * 3;
        var size = new Vector2I(9, GpuWorld.BreakStars * per);
        var vp = new SubViewport { Size = size, Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Once };
        AddChild(vp);
        vp.AddChild(new ColorRect { Size = size, Material = mat });
        await ToSignal(GetTree(), "process_frame");
        await ToSignal(GetTree(), "process_frame");
        var img = vp.GetTexture().GetImage();
        vp.QueueFree();
        double V(int x, int y) { var c = img.GetPixel(x, y); return ((c.R8 | c.G8 << 8 | c.B8 << 16) << 8 >> 8) / 16.0; }
        var lines = new System.Collections.Generic.List<string> { $"blast {row}: model {info.Model:X2}, t {t}, {(info.Hit ? $"hit, star model {info.Star:X2}" : "no hit")}, pieces {(src.GetShaderParameter("pieces_on").AsBool() ? "on" : "off")}" };
        for (var y = 0; y < size.Y; y++)
        {
            if (V(5, y) <= 0) continue;
            int n = y / per, r = y % per;
            lines.Add(r == 0 ? $"star {n} at {V(0, y)} {V(1, y)} {V(2, y)} breaks {V(3, y)} size {V(4, y)} panel {V(6, y)} {V(7, y)} {V(8, y)}" : $"{n} {(r - 1) / 3} {(r - 1) % 3} {V(0, y)} {V(1, y)} {V(2, y)} {V(3, y)} {V(4, y)}");
        }
        return string.Join("\n", lines);
    }

    // "pieces": a blast's own pieces (pieces.gdshaderinc piece_corner, as gpupieces.gdshader calls it), run for one blast
    // row at t frames after it blew up and read back - world units, 16ths
    const string PiecesShader = """
        shader_type canvas_item;
        render_mode blend_disabled;
        #include "res://real3d/place.gdshaderinc"
        #include "res://real3d/world_colour.gdshaderinc"
        #include "res://real3d/sunshade.gdshaderinc"
        #include "res://real3d/own_colours.gdshaderinc"
        #include "res://real3d/gpumodels.gdshaderinc"
        #include "res://real3d/view.gdshaderinc"
        #include "res://real3d/ground_cell.gdshaderinc"
        #include "res://real3d/pieces.gdshaderinc"
        uniform sampler2D blast_tex : filter_nearest;
        uniform sampler2D types : filter_nearest;
        uniform int live_row;
        uniform float live_t;

        void fragment() {
            ivec2 fc = ivec2(FRAGCOORD.xy);
            int slot = fc.y / 3, k = fc.y - slot * 3;
            vec3 p; int colour; vec3 n; bool resting; float t_break, t_rest;
            bool ok = piece_corner(blast_tex, cam_map, types, live_row, texelFetch(blast_info, ivec2(live_row, 1), 0), slot, k, live_t, p, colour, n, resting, t_break, t_rest);
            float g = ok ? float(ground_height(cam_map, int(round(p.x)) & 0xFFFF, int(round(p.z)) & 0xFFFF)) : 0.0;
            float v = fc.x == 0 ? p.x : (fc.x == 1 ? p.y : (fc.x == 2 ? p.z : (fc.x == 3 ? t_break : (fc.x == 4 ? g : (ok ? (resting ? 2.0 : 1.0) : 0.0)))));
            int iv = int(round(v * 16.0));
            COLOR = vec4(float(iv & 0xFF) / 255.0, float((iv >> 8) & 0xFF) / 255.0, float((iv >> 16) & 0xFF) / 255.0, 1.0);
        }
        """;

    /// <summary>"pieces ROW T [KICK [ARMS]]": every piece corner of that blast T frames after it blew up, as the card places
    /// it - "slot corner x y z breaks ground lying" a line (lying 1 = it has come to rest).</summary>
    async System.Threading.Tasks.Task<string> LivePieces(int row, float t, float kick = float.NaN, float arms = float.NaN)
    {
        var gpu = real3d?.Gpu ?? throw new InvalidOperationException("no card view (renderer=3d)");
        var src = gpu.PiecesMaterial;
        var mat = new ShaderMaterial { Shader = new Shader { Code = PiecesShader } };
        foreach (var u in src.Shader.GetShaderUniformList())
        {
            var name = (string)u.AsGodotDictionary()["name"];
            mat.SetShaderParameter(name, src.GetShaderParameter(name));
        }
        mat.SetShaderParameter("live_row", row);
        mat.SetShaderParameter("live_t", t);
        if (!float.IsNaN(kick)) mat.SetShaderParameter("piece_kick", kick);
        if (!float.IsNaN(arms)) mat.SetShaderParameter("piece_arms", arms);
        var size = new Vector2I(6, (int)src.GetShaderParameter("tri_slots") * 3);
        var vp = new SubViewport { Size = size, Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Once };
        AddChild(vp);
        vp.AddChild(new ColorRect { Size = size, Material = mat });
        await ToSignal(GetTree(), "process_frame");
        await ToSignal(GetTree(), "process_frame");
        var img = vp.GetTexture().GetImage();
        vp.QueueFree();
        double V(int x, int y) { var c = img.GetPixel(x, y); return ((c.R8 | c.G8 << 8 | c.B8 << 16) << 8 >> 8) / 16.0; }
        var lines = new System.Collections.Generic.List<string>();
        for (var y = 0; y < size.Y; y++)
            if (V(5, y) > 0) lines.Add($"{y / 3} {y % 3} {V(0, y)} {V(1, y)} {V(2, y)} {V(3, y)} {V(4, y)} {(V(5, y) > 1.5 ? 1 : 0)}");
        return lines.Count == 0 ? "no pieces" : string.Join("\n", lines);
    }

    // "smoke": the smoke where a star went out (smoke.gdshaderinc), run for one of the card's smoke rows at t frames after
    // the star went out and read back - world units, 16ths
    const string SmokeShader = """
        shader_type canvas_item;
        render_mode blend_disabled;
        #include "res://real3d/place.gdshaderinc"
        #include "res://real3d/world_colour.gdshaderinc"
        #include "res://real3d/sunshade.gdshaderinc"
        #include "res://real3d/own_colours.gdshaderinc"
        #include "res://real3d/gpumodels.gdshaderinc"
        #include "res://real3d/view.gdshaderinc"
        #include "res://real3d/ground_cell.gdshaderinc"
        #include "res://real3d/pieces.gdshaderinc"
        #include "res://real3d/smoke.gdshaderinc"
        uniform vec4 live_at;
        uniform float live_size;
        uniform float live_t;

        void fragment() {
            ivec2 fc = ivec2(FRAGCOORD.xy);
            int per = 1 + SMOKE_TRIS * 3;                       // a shape's lines: its middle, then its corners
            int puff = fc.y / per, r = fc.y - puff * per;
            vec3 p = vec3(0.0); float a = 0.0, age = 0.0;
            bool ok;
            if (r == 0) ok = smoke_puff_at(live_at, live_size, live_t, puff, p, a, age);
            else ok = smoke_corner(live_at, live_size, live_t, puff, (r - 1) / 3, (r - 1) % 3, p, a);
            float g = ok ? float(ground_height(cam_map, int(p.x) & 0xFFFF, int(p.z) & 0xFFFF)) : 0.0;
            float v = fc.x == 0 ? p.x : (fc.x == 1 ? p.y : (fc.x == 2 ? p.z : (fc.x == 3 ? a : (fc.x == 4 ? g : (ok ? 1.0 : 0.0)))));
            int iv = int(round(v * 16.0));
            COLOR = vec4(float(iv & 0xFF) / 255.0, float((iv >> 8) & 0xFF) / 255.0, float((iv >> 16) & 0xFF) / 255.0, 1.0);
        }
        """;

    /// <summary>"smoke": the card's smoke rows; "smoke ROW T": that row's shapes T frames after its star went out -
    /// "shape n at x y z size r ground g" a shape, then "n side corner x y z light ground" a corner.</summary>
    async System.Threading.Tasks.Task<string> LiveSmoke(int row, float t)
    {
        var gpu = real3d?.Gpu ?? throw new InvalidOperationException("no card view (renderer=3d)");
        var src = gpu.SmokeMaterial;
        var clock = (float)src.GetShaderParameter("piece_clock");
        if (row < 0)
            return string.Join("\n", Enumerable.Range(0, GpuWorld.Smokes).Select(i => (i, s: gpu.SmokeRow(i))).Where(p => p.s.Reach > 0)
                .Select(p => $"smoke {p.i}: at {p.s.At.X} {p.s.At.Y} {p.s.At.Z}, the star reached {p.s.Reach}, went out {clock - p.s.Start} frames ago, pieces {(src.GetShaderParameter("pieces_on").AsBool() ? "on" : "off")}").DefaultIfEmpty("no smoke"));
        var mat = new ShaderMaterial { Shader = new Shader { Code = SmokeShader } };
        foreach (var u in src.Shader.GetShaderUniformList())
        {
            var name = (string)u.AsGodotDictionary()["name"];
            mat.SetShaderParameter(name, src.GetShaderParameter(name));
        }
        var info = gpu.SmokeRow(row);
        mat.SetShaderParameter("live_at", info.At);
        mat.SetShaderParameter("live_size", info.Reach);
        mat.SetShaderParameter("live_t", t);
        var per = 1 + GpuWorld.SmokeTris * 3;
        var size = new Vector2I(6, GpuWorld.SmokePuffs * per);
        var vp = new SubViewport { Size = size, Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Once };
        AddChild(vp);
        vp.AddChild(new ColorRect { Size = size, Material = mat });
        await ToSignal(GetTree(), "process_frame");
        await ToSignal(GetTree(), "process_frame");
        var img = vp.GetTexture().GetImage();
        vp.QueueFree();
        double V(int x, int y) { var c = img.GetPixel(x, y); return ((c.R8 | c.G8 << 8 | c.B8 << 16) << 8 >> 8) / 16.0; }
        var lines = new System.Collections.Generic.List<string>();
        for (var y = 0; y < size.Y; y++)
        {
            if (V(5, y) <= 0) continue;
            int n = y / per, r = y % per;
            lines.Add(r == 0 ? $"shape {n} at {V(0, y)} {V(1, y)} {V(2, y)} size {V(3, y)} ground {V(4, y)}" : $"{n} {(r - 1) / 3} {(r - 1) % 3} {V(0, y)} {V(1, y)} {V(2, y)} {V(3, y)} {V(4, y)}");
        }
        return lines.Count == 0 ? "none there" : string.Join("\n", lines);
    }

    System.Threading.Tasks.Task<string> LiveRun(string line)
    {
        var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (a.Length > 2 && a[0] == "pieces") { float F(int i) => a.Length > i ? float.Parse(a[i], System.Globalization.CultureInfo.InvariantCulture) : float.NaN; return LivePieces(ParseNum(a[1]), F(2), F(3), F(4)); }
        if (a[0] == "smoke") return LiveSmoke(a.Length > 1 ? ParseNum(a[1]) : -1, a.Length > 2 ? float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture) : 0f);
        if (a[0] == "breakstars") return LiveBreakStars(a.Length > 1 ? ParseNum(a[1]) : -1, a.Length > 2 ? float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture) : float.NaN, a.Length > 3 ? float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture) : float.NaN, a.Length > 4 ? float.Parse(a[4], System.Globalization.CultureInfo.InvariantCulture) : float.NaN);
        if (a.Length > 1 && a[0] == "corners") return LiveCorners(ParseNum(a[1]), a.Length > 2 && a[2] == "shadow", a.Length < 3 ? 0 : a[2] == "raw" ? 1 : a[2] == "old" ? 2 : a[2] == "ids" ? 3 : a[2] == "fit" ? 4 : 0);
        if (a.Length > 1 && a[0] == "parts") return LiveParts(ParseNum(a[1]));
        if (a[0] == "flamegap") return LiveFlameGap();
        return System.Threading.Tasks.Task.FromResult(LiveCommand(line));
    }

    // the shell's screens outside play (MenuUp): play.Mode stays Play under them and the freeze does not hold them
    string? ShellScreen() =>
        brief is not null ? "the briefing / HQ report" : ending is not null ? "the HQ report (the game's end screens)"
        : soldierScreen is not null ? "the soldier panel" : options is not null ? "the options menu"
        : confirm is not null ? "a yes / no box" : DiskUp ? "the disk menu" : null;

    string LiveCommand(string line)
    {
        var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (a.Length == 0) return "";
        int N(int i) => ParseNum(a[i]);
        var ents = play.State.Entities.All;
        switch (a[0])
        {
            case "help": return LiveHelp;
            case "rts": return OverheadLive(a);                                            // Wormie's overhead view, as the mouse drives it
            case "ents":
                return string.Join("\n", Enumerable.Range(0, ents.Length).Where(r => ents[r].B[0] != 0).Select(r =>
                {
                    var e = ents[r];
                    return $"{r} ${e.W(4):X2} {e.UW(0x4A)} {e.W(0x4C)} {e.UW(0x4E)} {e.W(0x74)} {e.B[0x25]} {e.B[0x24]}";
                }));
            case "get":
            {
                var e = ents[N(1)];
                int o = N(2), n = a.Length > 3 ? N(3) : 2;
                return string.Join(" ", e.B.Skip(o).Take(n).Select(b => b.ToString("x2")));
            }
            case "set":
            {
                var e = ents[N(1)];
                var bytes = Convert.FromHexString(string.Concat(a.Skip(3)));
                bytes.CopyTo(e.B, N(2));
                return $"ok {bytes.Length}";
            }
            case "move":
            {
                var e = ents[N(1)];
                int x = N(2), z = N(3);
                e.SetW(0x4A, x); e.SetW(0x4E, z);
                var g = play.State.Ground.Height((ushort)x, (ushort)z);
                e.SetW(0x4C, a.Length > 4 ? N(4) : g);
                e.SetW(0x74, g);                                                        // the ground under it, as the game keeps it
                return "ok";
            }
            case "place":
            {
                var extra = a.Skip(4).ToList();                             // [TURN] [keep] [y=HEIGHT above the ground]
                var lift = extra.FirstOrDefault(e => e.StartsWith("y=")) is { } ys ? int.Parse(ys[2..]) : 0;
                var turnArg = extra.FirstOrDefault(e => e != "keep" && !e.StartsWith("y="));
                return PlaceRecord(N(1), N(2), N(3), turnArg is null ? null : ParseNum(turnArg), extra.Contains("keep"), lift);
            }
            case "setting": SettingsApply(a[1], string.Join(' ', a.Skip(2))); return "ok";
            case "ground": return string.Join(" ", Enumerable.Range(0, (a.Length - 1) / 2).Select(i =>   // height, and L (land) or S (sea) as movement's $36AA sees it
            {
                var (h, land, _) = play.State.Ground.Sample((ushort)N(1 + 2 * i), (ushort)N(2 + 2 * i));
                return $"{h}{(land ? "L" : "S")}";
            }));
            case "clock": play.State.Hour = (short)N(1); play.State.Minute = (short)N(2); return "ok";
            case "pose":
                if (a.Length > 1 && a[1] == "off") { livePose = null; return "ok"; }
                livePose = (N(1), N(2), N(3), N(4), N(5), N(6), a.Length > 7 ? N(7) : 0);
                return "ok";
            case "cam":
                if (a.Length > 1 && a[1] == "off") { liveCam = null; return "ok"; }
                liveCam = new FreeCamera((double.Parse(a[1]), double.Parse(a[2]), double.Parse(a[3])), float.Parse(a[4]), float.Parse(a[5]),
                    a.Length > 6 ? float.Parse(a[6]) : 1f);
                return "ok";
            case "joy":
                liveJoy = new Joystick(a[1].Contains('u'), a[1].Contains('d'), a[1].Contains('l'), a[1].Contains('r'), a[1].Contains('f'));
                liveJoyLeft = N(2);
                return "ok";
            case "key": KeyDown((byte)N(1)); return "ok";
            case "dronemap":                                                                  // what the drone map shows: kind, place on the map
            {
                string[] kinds = ["vehicle", "ground gun", "structure", "building", "person"];   // mask bits 0-4: the buttons' moveq values (Screens.Click)
                var marks = play.Screens.MapMarks;
                return marks.Count == 0 ? "no map drawn yet"
                    : "map pixels, 64 world units each; you at 112-119, 64-71 (x right = east, y down = south)\n"
                      + string.Join("\n", marks.Select(m => $"{(m.Bit < kinds.Length ? kinds[m.Bit] : "bit " + m.Bit)} {m.X} {m.Y}"));
            }
            case "overlay":                                                                 // the overlay map (M): its 128 x 128 pixels as colour digits
            {
                var m = play.State.Log.Marks;                                               // as MapMarksGpu.Encode reads it
                int x0 = a.Length > 1 ? N(1) : 0, y0 = a.Length > 2 ? N(2) : 0, w = a.Length > 3 ? N(3) : 128, h = a.Length > 4 ? N(4) : 128;
                var p = ents[0];
                var sb = new System.Text.StringBuilder($"overlay map {(play.State.MapMarks ? "on" : "off")}; a pixel = 512 world units, x = east, y = 128 - north; you at {p.UW(0x4A) >> 9} {128 - (p.UW(0x4E) >> 9)}; '.' = no mark, else the colour (hex)\n");
                for (var row = y0; row < Math.Min(128, y0 + h); row++)
                {
                    sb.Append($"{row,3} ");
                    for (var col = x0; col < Math.Min(128, x0 + w); col++)
                    {
                        int at = row * 16 + (col >> 3), bit = 7 - (col & 7);
                        sb.Append((m[0x2000 + at] >> bit & 1) == 0 ? '.'
                            : "0123456789abcdef"[(m[at] >> bit & 1) | (m[at + 0x800] >> bit & 1) << 1 | (m[at + 0x1000] >> bit & 1) << 2 | (m[at + 0x1800] >> bit & 1) << 3]);
                    }
                    sb.Append('\n');
                }
                return sb.ToString();
            }
            case "radar":                                                                   // the panel's radar as a player sees it
            {
                if (!play.State.Radar) return "radar off (key r, when you carry the radar)";
                var rows = play.State.Panel.RadarRows();
                return "radar: a cell = 256 world units, north up, you at the + (row 16, column 15); # = something there\n"
                    + string.Join("\n", rows.Select((r, y) => new string(Enumerable.Range(0, 32).Select(c =>
                        (r >> (31 - c) & 1) != 0 ? '#' : y == 16 && c == 15 ? '+' : '.').ToArray())));
            }
            case "view":                                                                    // what the game draws in the 3D view (+$1C, Objects.Place), as words
            {
                var main = play.State.Data.Main;
                var inside = play.State.InsideView;                                         // inside: every room thing (+$20), the room's camera stands still
                var seen = Enumerable.Range(1, ents.Length - 1).Where(r => ents[r].B[0] != 0 && (inside ? ents[r].B[0x20] != 0 : ents[r].B[0x1C] != 0 && ents[r].B[0x20] == 0)).Select(r =>
                {
                    var e = ents[r];
                    int cx = inside ? (short)(e.W(0x4A) - ents[0].W(0x4A)) : (e.W(0x56) - ents[0].W(0x56)) / 2,   // from the player; camera units are doubled world units
                        cz = inside ? (short)(e.W(0x4E) - ents[0].W(0x4E)) : (e.W(0x5A) - ents[0].W(0x5A)) / 2;
                    var name = System.Text.Encoding.Latin1.GetString(Text.TableText(main, 1, e.W(4))).Trim();
                    if (e.W(4) == 0x60) name += " (explosion pieces)";             // the game's own name for it is "a"
                    var side = cz < 0 ? "behind" : Math.Abs(cx) < cz / 4 ? "ahead" : cx < 0 ? "left" : "right";
                    var door = "";
                    if (e.W(0x68) != e.W(0x62))                                             // a door box (+$62-$68, Buildings.DoorTest): its middle on the south face
                    {
                        int dx = (short)(e.W(0x4A) + (e.W(0x62) + e.W(0x68)) / 2 - ents[0].W(0x4A)), dz = (short)(e.W(0x4E) + e.W(0x66) - ents[0].W(0x4E));
                        door = $"; door {Math.Abs(dx)} {(dx < 0 ? "left" : "right")}, {Math.Abs(dz)} {(dz < 0 ? "behind" : "ahead")} (walk north into it)";
                    }
                    return (Dist: (int)Math.Sqrt(cx * cx + cz * cz), Line: $"{name}: {side}, {(int)Math.Sqrt(cx * cx + cz * cz)} away ({Math.Abs(cx)} {(cx < 0 ? "left" : "right")}, {Math.Abs(cz)} {(cz < 0 ? "behind" : "ahead")}){door}, row {r}");
                }).OrderBy(t => t.Dist).Select(t => t.Line);
                return "in view (the view faces north; from you, in world units):\n" + string.Join("\n", seen);
            }
            case "buttons":                                                                 // the open screen's buttons: where to click
                if (ShellScreen() is { } up)
                    return brief is not null || ending is not null || soldierScreen is not null
                        ? $"{up}: one click anywhere leaves it (click 160 100)" : $"{up}: its buttons are not listed yet";
                return play.Mode == PlayMode.Play ? "no screen open (in play)"
                    : string.Join("\n", play.Screens.Buttons.Select(b => $"{b.Text}: click {(b.X0 + b.X1) / 2} {(b.Y0 + b.Y1) / 2} (x {b.X0}-{b.X1}, y {b.Y0}-{b.Y1})"));
            case "watch":
            {
                if (a.Length > 1 && a[1] == "off") { liveWatch = null; return "watch off"; }
                if (a.Length > 1 && a[1] == "hit") return liveWatchHit ?? "no change yet";
                if (a.Length > 2 && a[1] == "state") { var path = a[2]; liveWatch = () => LiveCommand("state " + path); }
                else { int row = N(1), off = N(2), n = a.Length > 3 ? N(3) : 2; liveWatch = () => string.Join(" ", ents[row].B.Skip(off).Take(n).Select(b => b.ToString("x2"))); }
                liveWatchWas = liveWatch(); liveWatchHit = null;
                return $"watching: {liveWatchWas}";
            }
            case "freeze": liveFreeze = a[1] == "on"; return $"freeze {(liveFreeze ? "on" : "off")}";
            case "run": liveRunLeft = N(1); return "ok";
            case "click":                                                                   // the pointer first: a press lands where the pointer is, and a scripted run never hovers
                mouseX = N(1); mouseY = N(2); play.Mouse(mouseX, ClickY(mouseY));
                Click(N(1), N(2)); return "ok";
            case "state":                                                                   // any field or property of the game's state, by name
            {
                var s = play.State;
                if (a.Length < 2)
                    return string.Join(" ", s.GetType().GetFields().Select(f => f.Name).Concat(s.GetType().GetProperties().Select(p => p.Name)).Order());
                object? v = s;                                                              // a dotted path goes deeper (Soldier.R)
                foreach (var part in a[1].Split('.'))
                    v = v?.GetType().GetField(part)?.GetValue(v) ?? v?.GetType().GetProperty(part)?.GetValue(v);
                if (v is byte[] b)
                {
                    int o = a.Length > 2 ? N(2) : 0, n = a.Length > 3 ? N(3) : Math.Min(64, b.Length - o);
                    return $"{b.Length} bytes; from {o}: " + string.Join(" ", b.Skip(o).Take(n).Select(x => x.ToString("x2")));
                }
                return v is System.Collections.IEnumerable e and not string ? string.Join(" ", e.Cast<object>()) : $"{v ?? "no such name"}";
            }
            case "text": Ui.Drawn.Flush(); lock (Ui.Drawn.Lines) return string.Join("\n", Ui.Drawn.Lines);
            case "mission":
            {
                var s = play.State;
                var rec = 0x9072 + s.Mission;
                var bytes = string.Join(" ", s.Data.Main.Skip(rec - 0x800).Take(16).Select(b => b.ToString("x2")));
                return $"mission ${s.Mission:X2} record {bytes} day {s.Day} hour {s.Hour} open {Games.Unmet(s, rec)}";
            }
            case "pause": KeyDown(0x19); return play.State.PauseKey ? "paused" : "running";   // the 'p' key ($B33A raw $19): PauseLoop's own way in and out
            case "shot":
                if (real3d is null) { Save(a[1]); return "ok, the game's own picture"; }   // the 3D view off: the window's picture read back all black here
                GetViewport().GetTexture().GetImage().SavePng(a[1]); return "ok";
            case "shot3d":                                                                  // the 3D view's own picture at its own size (HUNTER_VIEW_SCALE: larger than the window)
                if (real3d is null) return "no 3D view";
                var img3d = real3d.Viewport.GetTexture().GetImage();
                img3d.SavePng(a[1]);
                return $"ok {img3d.GetWidth()} x {img3d.GetHeight()}";
            case "carry":                                                                   // the player's item table: count +$00, most +$02 per item ($A240)
            {
                var t = play.State.PlayerAt(0).Items;
                var main = play.State.Data.Main;
                string[] names = { "hover", "clock", "radar", "log book", "map marks", "item 14 (adds energy)", "item 15 (adds fuel)", "flare", "drone", "item 18 (gets you out, as Space)", "item 19 (changes your look)" };   // items 9-19 (re/formats/game.md, the item table)
                var o = new System.Text.StringBuilder();
                for (var i = 0; i < 30; i++)
                {
                    int at = 0x28 + i * 32, count = (short)(t[at] << 8 | t[at + 1]), most = (short)(t[at + 2] << 8 | t[at + 3]);
                    if (count <= 0 && (sbyte)t[at + 0x19] >= 0) continue;
                    var shot = t[at + 0x1E] << 8 | t[at + 0x1F];
                    var name = i < 9 ? (shot != 0 ? "gun firing " + System.Text.Encoding.Latin1.GetString(Text.TableText(main, 1, shot & 0xFF)).Trim() : "weapon " + i)
                        : i < 20 ? names[i - 9] : "item " + i;
                    o.Append($"{name}: {count} (most {most})\n");
                }
                return o.Length == 0 ? "carrying nothing" : o.ToString().TrimEnd();
            }
            case "log":                                                                  // the log book's places as its map marks them: a 512-unit square ($4076 x >> 9, z >> 9)
            {
                var lb = play.State.Log;
                var me = ents[0];
                return string.Join("\n", Enumerable.Range(0, LogBook.Entries).Where(lb.Noted).Select(n =>
                {
                    int o = n * LogBook.Size, x = (lb.Places[o] << 8 | lb.Places[o + 1]) >> 9 << 9 | 256, z = (lb.Places[o + 2] << 8 | lb.Places[o + 3]) >> 9 << 9 | 256;
                    int dx = x - me.UW(0x4A), dz = z - me.UW(0x4E);
                    return $"{n}{(n == lb.Selected ? " (selected)" : "")} {lb.Name(n).Trim()}: about x {x} z {z} - {Math.Abs(dx)} {(dx < 0 ? "west" : "east")}, {Math.Abs(dz)} {(dz < 0 ? "south" : "north")} of you";
                }));
            }
            case "focus":                                                                   // whether the game takes its window for the selected one, and the pointer it holds
                return $"window {GetWindow().HasFocus()} system {DisplayServer.WindowIsFocused()} pointer {mouseX},{mouseY}";
            case "status":                                                                  // the play checks in one: place, screen, vehicle, last message
            {
                Ui.Drawn.Flush();
                string last; lock (Ui.Drawn.Lines) last = Ui.Drawn.Lines.LastOrDefault()?.Trim() ?? "";
                var type = ents[0].W(4);
                return LiveCommand("frame") + $"\n{(ShellScreen() is { } shell ? $"A SCREEN IS OPEN: {shell} (see buttons)" : play.Mode == PlayMode.Play ? "no screen open" :$"A SCREEN IS OPEN: {play.Mode} ${play.Screens.Routine:X4}{(play.Fade.FadeActive ? ", fading" : "")} (see buttons)")}"
                    + $"\n{(type == 0x1E ? ((play.State.PlayerAt(play.State.PlayerOf(ents[0])).Status219 & 0x40) != 0 ? "SWIMMING - in the sea: sharks, energy drains, get out" : "on foot") : "in a "+ System.Text.Encoding.Latin1.GetString(Text.TableText(play.State.Data.Main, 1, type)).Trim())}"
                    + $"\nlast message: {last}"
                    + (play.Pilot is null ? "" : $"\nplayed by {play.Pilot.GetType().Name}{(play.Pilot is Bot { Brain: Hunt h } ? $": {h.Doing}" : "")}");   // a bot run: who has the stick and what it is doing
            }
            case "palette": return real3d?.PaletteText ?? "no card view";   // the view's 16 colours, $RGB, colour 0 first
            case "frame":
            {
                var p = ents[0];
                return $"frame {liveSteps} clock {play.State.Hour:00}:{play.State.Minute:00} player {p.UW(0x4A)} {p.W(0x4C)} {p.UW(0x4E)} inside {play.State.InsideView}";
            }
            case "savecheck":   // Refinery: the game written as a save block (no file) and its planet block read back - and, with "restore", put back over the running planet
            {
                if (play.State.Planet is not { } pl0) return "ERROR no planet";
                var sp = Hunter.Rules.SaveGame.ParsePlanet(play.SaveInPlay());
                if (sp is null) return "ERROR no planet block";
                var loads = play.State.Entities.All.Where(e => e.Alive && e.W(4) == Hunter.Rules.ExtraKinds.Harvester).Select(e => e.Load);
                var words = $"load {string.Join(',', loads)} bank {sp.Spice >> 16} shelf {(sp.Shelf is null ? "none" : string.Join(' ', sp.Shelf))}";
                if (a.Length > 1 && a[1] == "restore")
                {
                    play.State.SpiceBank = play.State.SpiceKnockers = 0; System.Array.Clear(play.State.ShelfStock); pl0.Knockers.Clear();
                    pl0.Restore(sp);
                    words += $" | restored: bank {play.State.SpiceBank} knockers {play.State.SpiceKnockers} stock {string.Join(' ', play.State.ShelfStock)} planted {pl0.Knockers.Count}";
                }
                return words;
            }
            case "planet":   // PLANET: planet N - he goes to face N (the sand zone is 2) at its land point nearest the middle; no N = where he is
            {
                if (play.State.Planet is not { } pl) return "ERROR no planet (WORLD page: PLANET ON, 3D WORLD on, a new game)";
                if (a.Length > 1)
                {
                    var face = N(1);
                    var t = pl.Faces[face].Terrain;
                    var best = (C: 64, R: 64, D: int.MaxValue);
                    for (var r = 0; r < Terrain.Size; r++)
                        for (var c = 0; c < Terrain.Size; c++)
                            if (t.Type(c, r) != 0 && (pl.Faces[face].Sand is not { } z || z.Kind[r * Terrain.Size + c] == SandZone.Sand)
                                && (c - 64) * (c - 64) + (r - 64) * (r - 64) < best.D) best = (c, r, (c - 64) * (c - 64) + (r - 64) * (r - 64));
                    pl.Enter(face, best.C * 512 + 256, best.R * 512 + 256);
                }
                var me = play.State.Entities.All[0];
                return $"planet face {pl.Current} at {me.UW(0x4A)},{me.UW(0x4E)} worm {(pl.Worm is { } w ? $"{w.X},{w.Z} left {w.Left} depth {w.Depth}{(w.Rising ? " rising" : "")}{(w.Backing ? " backing" : "")} target {w.Target} trail {w.Trail.Count}" : "none")} meals {pl.WormMeals} row {WormRow}";
            }
            case "wormcard":   // PLANET: the worm's rows as the card holds them, and its models' baked triangle counts
            {
                if (real3d is null || play.State.Planet is null) return "ERROR no 3D view or no planet";
                var gw = real3d.Gpu;
                var info = gw.ModelTable!.GetImage();
                string Tris(int m) => m < 0 ? "-" : $"{m}:{(int)info.GetPixel(m, 0).B} tris";
                var sb = new System.Text.StringBuilder($"models head {Tris(gw.WormModel)} segment {Tris(gw.WormSegmentModel)} funnel {Tris(gw.WormFunnelModel)} sign {Tris(gw.WormSignModel)} slots {gw.TriSlots}; worm row {WormRow}");
                if (WormRow >= 0)
                    for (var r = WormRow; r < WormRow + 14; r++)
                    {
                        int U(int o) => gw.RecordByte(r, o) << 8 | gw.RecordByte(r, o + 1);
                        sb.Append($"\n row {r}: alive {gw.RecordByte(r, 0)} seen {gw.RecordByte(r, 0x1C)} b20 {gw.RecordByte(r, 0x20)} b24 {gw.RecordByte(r, 0x24)} model {gw.RecordByte(r, 0x25)} at {U(0x4A)},{(short)U(0x4C)},{U(0x4E)} ground {(short)U(0x74)} heading {gw.RecordByte(r, 0x7E)} pitch {gw.RecordByte(r, 0x7C)}");
                    }
                return sb.ToString();
            }
            case "yaw":   // the 3D view turned as Q / E turn it: yaw N, N in 256ths of a turn (64 = looking east)
                if (real3d is null) return "ERROR no 3D view";
                real3d.Yaw = -N(1) / 256f * Mathf.Tau;
                return $"yaw {N(1)}";
            case "wire":   // a test: Godot's own wireframe of the 3D view (does it follow the shaders that place the world?)
                if (real3d is null) return "ERROR no 3D view";
                real3d.Viewport.DebugDraw = a.Length > 1 && a[1] == "on" ? Viewport.DebugDrawEnum.Wireframe : Viewport.DebugDrawEnum.Disabled;
                return $"wire {real3d.Viewport.DebugDraw}";
            case "flames":   // STUNTIN: each boost flame's foot as FlameStep placed it (world, Godot's z) and its pipe's open-end corners (model numbers)
            {
                if (real3d is null) return "ERROR no 3D view";
                var lines = new System.Collections.Generic.List<string>();
                foreach (var (row, stack, at) in flameFeet)
                {
                    var jeep = ents[row].W(4) == ScrRace.Jeep;
                    var model = jeep ? real3d.Gpu.JeepRacerModel : real3d.Gpu.RacerModel;
                    var (tip, _) = (jeep ? JeepKit.Stacks : RacingKit.Stacks)[stack];
                    var cs = real3d.Gpu.Store.Models[model].Corners;
                    // the open end's ring: the corners StackR from the tip (the kit's units, RacingKit.Fine to a unit)
                    var ring = Enumerable.Range(0, cs.Length).Where(k =>
                    {
                        double dx = cs[k].X / (double)RacingKit.Fine - tip.X, dy = cs[k].Y / (double)RacingKit.Fine - tip.Y, dz = cs[k].Z / (double)RacingKit.Fine - tip.Z;
                        return Math.Abs(Math.Sqrt(dx * dx + dy * dy + dz * dz) - RacingKit.StackR) < 0.3;
                    });
                    lines.Add($"{row} {stack} {at.X:0.000} {at.Y:0.000} {at.Z:0.000} tip {tip.X:0.00} {tip.Y:0.00} {tip.Z:0.00} ring {string.Join(",", ring)}");
                }
                return lines.Count == 0 ? "no flames" : string.Join("\n", lines);
            }
            case "eye":   // the camera's eye (Ground.Place: $0E = max(y, smooth ground there) + $5A + lift) against the drawn ground
            {
                var s = play.State; var c = s.Camera; var g = s.Ground; var p = ents[0];
                ushort cx = (ushort)((uint)c.G1548 >> 1), cz = (ushort)((uint)c.G1544 >> 1);
                int px = p.UW(0x4A), pz = p.UW(0x4E), top = int.MinValue, atX = 0, atZ = 0;
                for (var i = 0; i <= 32; i++)                                     // the highest drawn ground from the camera to the player
                {
                    ushort x = (ushort)(cx + (px - cx) * i / 32), z = (ushort)(cz + (pz - cz) * i / 32);
                    int h = g.Height(x, z); if (h > top) { top = h; atX = x; atZ = z; }
                }
                return $"eye {c.Height0E} lift {s.Lift} distance {s.Distance} camera {cx} {cz} smooth {g.SmoothHeight(cx, cz)} drawn {g.Height(cx, cz)} " +
                       $"player {px} {p.W(0x4C)} {pz} highest-between {top} at {atX} {atZ}" +
                       $" | card built from: fine {(ReferenceEquals(cardFine, g.Fine) ? "same" : "OTHER")} map {(ReferenceEquals(cardMap, s.Terrain.Map) ? "same" : "OTHER")}" +
                       (cardFine is { } cf ? $" card ground at camera {cf.Height(cx, cz)}" : "") +
                       (play.PictureCamera is { } pc ? $" | picture camera {(uint)pc.G1548 >> 1} {(uint)pc.G1544 >> 1} eye {pc.Height0E}" : " | no picture camera");
            }
            default: return "ERROR unknown command (help)";
        }
    }
}
