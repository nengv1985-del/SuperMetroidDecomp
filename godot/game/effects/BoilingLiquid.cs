using Engine.Content;
using Engine.Actors.Components;
using Engine.Shared;
using Engine.World;
using Godot;

namespace Game.Effects;

/// <summary>
/// The look of a room's lava or acid (the experiment of #3999, in place of the cartridge's tiled pictures), a hot
/// liquid that boils, in the colours of its own pictures (<see cref="Liquid"/>, which it hides and follows: the liquid,
/// its level and its moving stay the room's).
/// <list type="bullet">
/// <item>Lava is thick molten rock: the original overlay's own colour, plain, added over what lies behind it as the
/// original layer is, so what is under its surface (Samus wading in it) shows through, small bright bubbles rising
/// through its top. Its surface lies
/// nearly still, too thick to wave, stirring only in a small, slow swell: its bubbles break it, swelling into domes all
/// along it and bursting, flinging glowing droplets up that arc and fall back.</item>
/// <item>Acid is a seething liquid: what lies behind it seen through it, darkened and tinted by it, small bubbles
/// fizzing up through it fast and popping in a froth along a bright surface.</item>
/// </list>
/// Both shine of themselves whatever the world's dark, and give off light from the surface: lamps just over it, spread
/// along each stretch of it open to the air (each pool its own, one at the least), each casting the terrain's shadows
/// as every light does, so the rock about it is lit on the faces turned to it, along their edges, and Samus with it,
/// and shown in the room's air. With effects in depth switched off (<see cref="Engine.World.Look.InDepth"/>) the liquid shows
/// its own pictures, as the cartridge's, and only the lights stand over it. Presentation alone: nothing of play reads it.
/// </summary>
public partial class BoilingLiquid : Node2D, IPlaced
{
    /// <summary>
    /// Its looks' uniforms, each named once: a name given as text is made a new name each time it is set, an
    /// object the collector must finalize.
    /// </summary>
    private static readonly StringName BodyUniform = "body";
    private static readonly StringName HotUniform = "hot";
    private static readonly StringName LavaUniform = "lava";
    private static readonly StringName SurfaceUniform = "surface";
    private static readonly StringName SurfacedUniform = "surfaced";

    private const string Code = """
        shader_type canvas_item;
        render_mode unshaded;
        uniform sampler2D screen : hint_screen_texture, filter_linear;
        uniform vec4 body : source_color;
        uniform vec4 hot : source_color;
        uniform float surface;
        uniform bool surfaced = true;
        uniform bool lava = true;
        varying vec2 world;
        void vertex() {
            world = VERTEX;
        }
        float hash(vec2 p) {
            return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
        }
        float hash1(float n) {
            return fract(sin(n * 91.345) * 47453.5453);
        }
        float noise(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            vec2 u = f * f * (3.0 - 2.0 * f);
            return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), u.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), u.x), u.y);
        }
        """ + EffectNoise.LiquidBendCode + """
        // Lava's bubbles: along the surface, a bubble in each stretch swells into a dome and bursts on its own beat.
        // Returns the dome's height over the surface at x, and whether a droplet it flung lies at the point.
        const float STRETCH = 12.0;
        float dome(float x, float time) {
            float lane = floor(x / STRETCH);
            float beat = 1.2 + 1.6 * hash1(lane);
            float life = fract(time / beat + hash1(lane + 7.0));
            float middle = (lane + 0.25 + 0.5 * hash1(lane + 3.0)) * STRETCH;
            float size = 2.0 + 3.5 * hash1(lane + 11.0);
            float grown = smoothstep(0.0, 0.62, life) * step(life, 0.66);
            float r = size * grown;
            float across = x - middle;
            return sqrt(max(0.0, r * r - across * across));
        }
        float droplets(vec2 at, float level, float time) {
            float lit = 0.0;
            float lane0 = floor(at.x / STRETCH);
            for (int k = -2; k <= 2; k++) {
                float lane = lane0 + float(k);
                float beat = 1.2 + 1.6 * hash1(lane);
                float life = fract(time / beat + hash1(lane + 7.0));
                if (life < 0.66) {
                    continue;
                }
                float flown = (life - 0.66) * beat;
                float middle = (lane + 0.25 + 0.5 * hash1(lane + 3.0)) * STRETCH;
                for (int d = 0; d < 4; d++) {
                    float seed = lane * 13.0 + float(d);
                    vec2 speed = vec2((hash1(seed) - 0.5) * 55.0, -(38.0 + 40.0 * hash1(seed + 5.0)));
                    vec2 drop = vec2(middle, level) + speed * flown + vec2(0.0, 0.5 * 150.0 * flown * flown);
                    float radius = 1.3 * (1.0 - smoothstep(0.6, 1.2, flown));
                    if (drop.y < level + 1.0) {
                        lit = max(lit, 1.0 - smoothstep(radius * 0.4, radius, length(at - drop)));
                    }
                }
            }
            return lit;
        }
        // Lava's bubbles rising through the top of the melt: in lanes, some rising at once, slow, bright and round.
        float rising(vec2 at, float level, float time) {
            const float LANE = 10.0;
            float lane = floor(at.x / LANE);
            float lit = 0.0;
            for (int b = 0; b < 2; b++) {
                float seed = lane * 5.0 + float(b) * 37.0;
                if (hash1(seed + 31.0 + floor(time * 0.5 + hash1(seed) * 4.0)) > 0.5) {
                    continue;
                }
                float speed = 9.0 + 14.0 * hash1(seed);
                float reach = 30.0;
                float rise = fract(time * speed / reach + hash1(seed + 2.0));
                vec2 bubble = vec2((lane + 0.2 + 0.6 * hash1(seed + 4.0)) * LANE, level + reach * (1.0 - rise));
                float radius = 1.0 + 1.4 * hash1(seed + 9.0);
                lit = max(lit, smoothstep(radius + 0.5, radius - 0.3, length(at - bubble)) * smoothstep(0.0, 0.3, rise));
            }
            return lit;
        }
        // Acid's bubbles: in narrow lanes, small bubbles rising fast through the top of it; how much of a ring is here.
        float fizz(vec2 at, float level, float time) {
            const float LANE = 9.0;
            float lane = floor(at.x / LANE);
            float lit = 0.0;
            for (int b = 0; b < 2; b++) {
                float seed = lane * 3.0 + float(b) * 41.0;
                // Only some lanes have a bubble rising at once.
                if (hash1(seed + 23.0 + floor(time * 0.7 + hash1(seed) * 3.0)) > 0.35) {
                    continue;
                }
                float speed = 22.0 + 26.0 * hash1(seed);
                float reach = 36.0;
                float rise = fract(time * speed / reach + hash1(seed + 2.0));
                vec2 bubble = vec2((lane + 0.2 + 0.6 * hash1(seed + 4.0)) * LANE + sin(time * 5.0 + seed) * 0.8, level + reach * (1.0 - rise));
                float radius = 0.5 + 0.7 * hash1(seed + 9.0) + rise * 0.4;
                float d = length(at - bubble);
                float ring = smoothstep(radius + 0.5, radius, d) * smoothstep(radius - 0.8, radius - 0.3, d);
                lit = max(lit, ring * smoothstep(0.0, 0.6, rise));
            }
            return lit;
        }
        // Acid's froth along its surface: tiny round bubbles, one to a narrow lane, each swelling on its own beat and
        // popping; how much of one is here. Round and soft-edged, so the froth shows no squares (#4515).
        float froth(vec2 at, float level, float time) {
            const float LANE = 3.0;
            float lane0 = floor(at.x / LANE);
            float lit = 0.0;
            for (int k = -1; k <= 1; k++) {
                float lane = lane0 + float(k);
                float beat = 0.45 + 0.7 * hash1(lane + 17.0);
                float life = fract(time / beat + hash1(lane + 29.0));
                float radius = (0.5 + 0.8 * hash1(lane + 5.0)) * smoothstep(0.0, 0.8, life) * step(life, 0.85);
                vec2 middle = vec2((lane + 0.5 + (hash1(lane + 2.0) - 0.5) * 0.6) * LANE, level - radius * 0.4);
                lit = max(lit, (1.0 - smoothstep(radius - 0.4, radius, length(at - middle))) * step(0.15, radius));
            }
            return lit;
        }
        void fragment() {
            float time = TIME;
            vec3 seen;
            float alpha = 1.0;
            if (lava) {
                // A nearly still surface: lava is thick, and only stirs in a small, slow swell; its bubbles break it.
                float swell = sin(world.x * 0.05 + time * 0.8) * 0.6 + sin(world.x * 0.13 - time * 1.1) * 0.35;
                float level = surfaced ? surface + swell : -100000.0;
                float top = level - dome(world.x, time);
                float below = world.y - top;
                if (below < 0.0) {
                    float drop = droplets(world, level, time);
                    if (drop <= 0.0) {
                        discard;
                    }
                    seen = vec3(1.0, 0.68, 0.25);
                    alpha = drop;
                } else {
                    // The melt: the original overlay's own colour, plain, added over what lies behind it as the
                    // original layer is, so what is under its surface shows through it (Samus wading in it); bent by
                    // the liquid's moving as water bends it, less so right at the surface.
                    vec2 bend = liquid_bend(world, time, below, SCREEN_PIXEL_SIZE);
                    vec3 molten = texture(screen, SCREEN_UV + bend).rgb + body.rgb;
                    // Bubbles rising through the top of it, hot and bright.
                    float bubble = rising(world, level, time);
                    molten = mix(molten, vec3(1.0, 0.8, 0.35), bubble * 0.8);
                    // A dome is the hottest of all, thin-skinned and bright.
                    float swelling = smoothstep(0.0, 3.0, level - top);
                    float domed = swelling * (1.0 - smoothstep(0.0, 4.0, below));
                    molten = mix(molten, vec3(1.0, 0.72, 0.3), domed * 0.75);
                    // The surface itself: a hot seam.
                    float seam = 1.0 - smoothstep(0.0, 1.6, below);
                    molten = mix(molten, vec3(1.0, 0.75, 0.32), seam * 0.7);
                    seen = molten;
                }
            } else {
                // Acid shows yellow: its own colours drawn toward a sulphur yellow, as the cartridge adds them on bright.
                vec3 sharp = mix(hot.rgb, vec3(1.0, 0.88, 0.18), 0.65);
                vec3 murk = mix(body.rgb, vec3(0.8, 0.62, 0.06), 0.6);
                float wave = sin(world.x * 0.16 + time * 3.1) * 0.5 + sin(world.x * 0.05 - time * 1.7) * 0.6
                    + (noise(vec2(world.x * 0.2, time * 1.3)) - 0.5) * 0.7;
                float level = surfaced ? surface + wave : -100000.0;
                float below = world.y - level;
                // A froth of tiny bursting bubbles just over the surface.
                float frothed = below < 0.0 ? froth(world, level, time) : 0.0;
                if (below < 0.0 && frothed <= 0.0) {
                    discard;
                }
                if (below < 0.0) {
                    seen = sharp;
                    alpha = frothed * 0.75;
                } else {
                    // What lies behind, seen through it, wavering, darkened and tinted, with its own colour scattered back.
                    vec2 bend = (vec2(noise(world * 0.1 + time * 0.6), noise(world * 0.1 - time * 0.5)) - 0.5) * SCREEN_PIXEL_SIZE * 4.0;
                    vec3 behind = texture(screen, SCREEN_UV + bend).rgb;
                    float deep = smoothstep(0.0, 120.0, below);
                    vec3 tint = mix(sharp, murk, deep);
                    seen = behind * tint * 0.7 + mix(sharp * 0.62, murk * 0.6, deep);
                    float churn = noise(world * 0.05 + vec2(time * 0.5, -time * 0.8));
                    seen += sharp * 0.14 * churn * (1.0 - deep);
                    seen = mix(seen, mix(sharp, vec3(1.0, 0.95, 0.6), 0.3), fizz(world, level, time) * 0.65);
                    seen = mix(seen, mix(sharp, vec3(1.0, 0.95, 0.6), 0.35), (1.0 - smoothstep(0.0, 1.5, below)) * 0.8);
                }
            }
            // It shines of itself: drawn unshaded, the world's dark (a canvas modulate, which darkens only what light
            // falls on) does not reach it.
            COLOR = vec4(seen, alpha);
        }
        """;

    /// <summary>The look, compiled once for every hot liquid.</summary>
    private static readonly Shader Look = new() { Code = Code };

    /// <summary>How far apart the lamps along its surface stand, in the room's pixels: about half how far each reaches, so their light meets, and few enough that a long lake of lava does not cast a dozen lamps' shadows every frame.</summary>
    private const int LampsApart = 128;

    /// <summary>How far each lamp's light reaches, as a share of its picture: some two hundred pixels about it.</summary>
    private const float LampReach = 1.7f;

    /// <summary>How high over the surface its lamps stand, in pixels: over it, so the rock at its banks casts their shadows.</summary>
    private const int LampsOver = 5;

    /// <summary>The liquid whose look it is.</summary>
    [Export]
    public NodePath Liquid { get; set; } = "";

    /// <inheritdoc/>
    [Export]
    public Condition? PresentWhen { get; set; }

    private Liquid? _liquid;
    private Room? _room;
    private ShaderMaterial? _look;
    private bool _isLava;
    /// <summary>The lamps along its surface, standing where the room's own pixels put them, so they do not slide with the view.</summary>
    private readonly List<PointLight2D> _lamps = [];

    /// <summary>Where along the surface its lamps stand, worked out for the surface's height (<see cref="_placedFor"/>).</summary>
    private List<(float X, bool Shadows)> _lampsAt = [];

    /// <summary>
    /// The narrowest stretch of open surface whose lamp casts the rock's shadows, in pixels. Every lamp casting shadows
    /// is drawn again for each occluder about it; over lava broken into many short stretches (the Green Bubbles Missile
    /// Room's, thirty lamps on screen) the frame took a twentieth of a second. A lamp over a narrower stretch lights all
    /// about it evenly.
    /// </summary>
    private const int NarrowestShadowed = 48;

    /// <summary>The narrowest gap between platforms, or stretch of open surface, that has a lamp, in pixels.</summary>
    private const int NarrowestGap = 4;

    /// <summary>
    /// The resting level its lamps were placed for, its tide left out; none yet. Placed again at every height of its
    /// surface, the tide rising and falling across a floor of pillars it lies just under opened and shut the gaps the
    /// lamps stand over, and its lamps, and the light on the pillars, went on and off with every swell.
    /// </summary>
    private int? _placedFor;

    /// <summary>The colour of its light: its brightest colour.</summary>
    private Color _lightColour;

    /// <summary>What it draws, after the screen is read afresh for it: something behind the room may have read it before.</summary>
    private readonly Node2D _drawn = new() { Name = "Drawn", ZIndex = RoomDepth.Liquid, ZAsRelative = false, LightMask = 0 };

    /// <summary>The screen read afresh for what it draws.</summary>
    private readonly BackBufferCopy _readScreen = new() { Name = "ReadScreen", CopyMode = BackBufferCopy.CopyModeEnum.Viewport, ZIndex = RoomDepth.Liquid, ZAsRelative = false };

    /// <inheritdoc/>
    public override void _Ready()
    {
        if (Liquid.IsEmpty)
            throw new InvalidOperationException($"The hot liquid's look \"{Name}\" names no liquid.");
        _liquid = GetNode<Liquid>(Liquid);
        _room = GetParent<Room>();
        _look = new ShaderMaterial { Shader = Look };
        _drawn.Material = _look;
        _drawn.Draw += DrawLiquid;
        // Both show what lies behind them, read from the screen as it stands at the liquid's depth.
        AddChild(_readScreen);
        AddChild(_drawn);

    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (_liquid is not { } liquid || _room is not { } room || _look is not { } look)
            return;

        // The liquid draws itself no more; its colours, once it is set up, are this one's. With effects in depth switched
        // off (#4630, #4640) the liquid shows the cartridge's pictures, and this draws none of its own look: only its lamps
        // stay, so the liquid still gives off its light.
        bool inDepth = room.Session.Light.Shows(Engine.World.Look.InDepth);
        liquid.Visible = !inDepth;
        _drawn.Visible = _readScreen.Visible = inDepth;
        if (look.GetShaderParameter(BodyUniform).VariantType == Variant.Type.Nil)
        {
            _isLava = liquid.Type.Name switch
            {
                "lava" => true,
                "acid" => false,
                _ => throw new InvalidOperationException($"The hot liquid's look \"{Name}\" is laid over the liquid \"{liquid.Type.Name}\", neither lava nor acid."),
            };
            FrameTimeline own = liquid.Type.Body ?? throw new InvalidOperationException($"The liquid \"{liquid.Type.Name}\" has no picture of its body to take its colours from.");
            (Color body, Color hot) = ColoursOf(room.Session.Content.DrawnWith(room.Terrain.Graphics).LoadTexture(own.Steps[0].Picture));
            look.SetShaderParameter(BodyUniform, body);
            look.SetShaderParameter(HotUniform, hot);
            look.SetShaderParameter(LavaUniform, _isLava);
            _lightColour = hot;
        }

        look.SetShaderParameter(SurfaceUniform, liquid.Surface.Whole);
        look.SetShaderParameter(SurfacedUniform, liquid.Surface.Whole > room.Terrain.TileSize);

        // Its lamps stand over each stretch of its surface open to the air, a lamp's reach past what the display shows.
        PixelRect shown = room.Session.Shown.RectOf(room.Session.Camera);
        bool lit = !liquid.LiesBelowRoom && liquid.Surface.Whole > room.Terrain.TileSize && room.Terrain.HasShadows;
        int surfaceY = liquid.Surface.Whole;
        int restsAt = liquid.Level.Whole;
        if (lit && _placedFor != restsAt)
        {
            _lampsAt = LampsAlong(room.Terrain, restsAt);
            _placedFor = restsAt;
        }

        float reach = LightPictures.Round.GetWidth() / 2f * LampReach;
        float time = (float)Time.GetTicksMsec() / 1000f;
        int used = 0;
        for (int at = 0; lit && at < _lampsAt.Count; at++)
        {
            (float x, bool shadows) = _lampsAt[at];
            if (x < shown.Left - reach || x > shown.Left + shown.Width + reach)
                continue;
            if (used == _lamps.Count)
            {
                var made = new PointLight2D
                {
                    Name = $"Lamp{_lamps.Count}", Texture = LightPictures.Round, TextureScale = LampReach, Height = 40,
                    ShadowEnabled = true, ShadowFilter = Light2D.ShadowFilterEnum.Pcf5, ShadowItemCullMask = 1 | BlocksLight.Mask,
                };
                AirLight.ShowIn(made);
                AddChild(made);
                _lamps.Add(made);
            }

            PointLight2D lamp = _lamps[used++];
            lamp.Enabled = true;
            lamp.ShadowEnabled = shadows;
            // It rises and falls with the surface, over the same place along it.
            lamp.Position = new Vector2(x, surfaceY - LampsOver) - Position;
            lamp.Color = _lightColour;
            // Each flickers a little on its own, as the surface it stands over burns.
            float flicker = 1 + 0.08f * MathF.Sin(time * 3.1f + at * 1.7f) + 0.05f * MathF.Sin(time * 7.3f + at * 0.9f);
            // At the share every light is given (#4673).
            lamp.Energy = (_isLava ? 0.62f : 0.32f) * flicker * room.Session.Light.Given;
        }

        for (int unused = used; unused < _lamps.Count; unused++)
            _lamps[unused].Enabled = false;

        _drawn.QueueRedraw();
    }

    /// <summary>Draws the liquid on its drawn part.</summary>
    private void DrawLiquid()
    {
        if (_liquid is not { } liquid || _room is not { } room || liquid.LiesBelowRoom)
            return;
        // Across all the display shows, as the liquid is (Room.LiquidArea), from a little above the surface (where
        // lava's droplets fly) down.
        PixelRect shown = room.LiquidArea;
        var area = new Rect2(shown.Left, shown.Top, shown.Width, shown.Height);
        float top = Math.Max(area.Position.Y, liquid.Surface.Whole - 40);
        float bottom = area.End.Y;
        if (top < bottom && area.Size.X > 0)
            _drawn.DrawRect(new Rect2(area.Position.X - Position.X, top - Position.Y, area.Size.X, bottom - top), Colors.White);
    }

    /// <summary>
    /// Where along its resting surface <paramref name="restsAt"/> its lamps stand: a light between each pair of
    /// platforms, and along a long open stretch spaced evenly (the owner's, 2026-12-03, #4399). The surface is broken
    /// where a lamp could not stand, at <see cref="LampsOver"/> over it and open above it as deep as light goes into
    /// rock (<see cref="OpenAbove"/>): rock standing in the liquid, a platform's foot or a post, parts one stretch from
    /// the next, and rock lying on it with only a slit of air between (the bridge in Crocomire's room, over acid two
    /// pixels below it) has none, as a lamp under it lit the rock through, and the rock shone as if it gave off light of
    /// its own (#4270). Every stretch at least <see cref="NarrowestGap"/> across has its lamp, and as many more as its
    /// length asks, spread evenly over it about <see cref="LampsApart"/> apart. Rock is told as light meets it
    /// (<see cref="Terrain.StopsLightAt"/>): counting the tiles drawn took the scenery between the Acid Statue room's
    /// posts, which stops no light, for posts, and stood its lamps inside them; and telling the gaps by rock hanging
    /// over them stood the Volcano Room's lamps on its mounds' slopes. Each lamp casts shadows when its stretch is at
    /// least <see cref="NarrowestShadowed"/> wide: the lamps over narrow gaps, casting none, cost little, as the many
    /// short stretches of the Green Bubbles Missile Room's lava need.
    /// </summary>
    private static List<(float X, bool Shadows)> LampsAlong(Terrain terrain, int restsAt)
    {
        Transform2D canvas = terrain.GetGlobalTransform();
        int y = restsAt - LampsOver;
        var at = new List<(float X, bool Shadows)>();
        int? from = null;
        for (int x = 0; x <= terrain.WidthInPixels; x++)
        {
            bool open = x < terrain.WidthInPixels && OpenAbove(terrain, canvas, x, y);
            if (open && from is null)
                from = x;
            if (open || from is not { } start)
                continue;
            from = null;
            float length = x - start;
            if (length < NarrowestGap)
                continue;
            bool wide = length >= NarrowestShadowed;
            int lamps = Math.Max(1, (int)Math.Round(length / LampsApart));
            for (int i = 0; i < lamps; i++)
                at.Add((start + (i + 0.5f) * length / lamps, wide));
        }

        return at;
    }

    /// <summary>
    /// Whether the room is open to light at column <paramref name="x"/> from height <paramref name="y"/> up through
    /// <see cref="TerrainShadows.Reach"/> pixels above it: a lamp standing there lies no nearer rock over it than light
    /// goes into rock.
    /// </summary>
    private static bool OpenAbove(Terrain terrain, Transform2D canvas, int x, int y)
    {
        for (int up = 0; up <= TerrainShadows.Reach; up++)
        {
            if (terrain.StopsLightAt(canvas * new Vector2(x + 0.5f, y - up + 0.5f)))
                return false;
        }

        return true;
    }

    /// <summary>A liquid's colours from its picture: the colour most of it is, and its brightest.</summary>
    private static (Color Body, Color Hot) ColoursOf(Texture2D picture)
    {
        Texture2D own = picture is CanvasTexture { DiffuseTexture: { } diffuse } ? diffuse : picture;
        Image image = ContentLibrary.ImageOf(own);
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        byte[] pixels = image.GetData();
        var counts = new Dictionary<int, int>();
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 128)
                continue;
            int colour = (pixels[i] << 16) | (pixels[i + 1] << 8) | pixels[i + 2];
            counts[colour] = counts.GetValueOrDefault(colour) + 1;
        }

        if (counts.Count == 0)
            throw new InvalidOperationException("A hot liquid's picture has no pixel to take its colours from.");
        static Color Of(int colour) => Color.Color8((byte)(colour >> 16), (byte)(colour >> 8), (byte)colour);
        Color body = Of(counts.MaxBy(pair => pair.Value).Key);
        Color hot = counts.Keys.Select(Of).MaxBy(colour => colour.Luminance);
        return (body, hot);
    }
}
