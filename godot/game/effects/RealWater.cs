using Engine.Content;
using Engine.Shared;
using Engine.World;
using Godot;

namespace Game.Effects;

/// <summary>
/// The look of a room's water (the experiment of #3999, in place of the cartridge's tiled water pictures): what lies
/// behind the water seen through it, bent by its moving, losing the colours the water has not more the deeper it lies,
/// with a net of light gathered by the surface playing on it near the top, what lies above mirrored faintly just under
/// the surface, and a surface that swells in slow waves, drawn as a fine bright line with glints running along it. It
/// takes no light itself: it draws again all that lies behind it, Samus and what stands in front of her too, and a
/// light on it would fall on all of that alike; a lamp's beam shows in the water as it does in air (<see cref="AirLight"/>),
/// at the depth it is thrown at, which the water shows through. It is not darkened twice by the world's dark. It takes its colours
/// from the water's own picture and draws from the water's surface to the bottom of the display. The water itself (the
/// liquid placed beside it with its own number),
/// its level and its rising and falling, stays the room's liquid's, which it hides and follows. Presentation alone:
/// nothing of play reads it.
/// </summary>
public partial class RealWater : Node2D, IPlaced
{
    /// <summary>
    /// Its looks' uniforms, each named once: a name given as text is made a new name each time it is set, an
    /// object the collector must finalize.
    /// </summary>
    private static readonly StringName DarkensUniform = "darkens";
    private static readonly StringName DaylightUniform = "daylight";
    private static readonly StringName DeepUniform = "deep";
    private static readonly StringName ShallowUniform = "shallow";
    private static readonly StringName SurfaceUniform = "surface";
    private static readonly StringName SurfacedUniform = "surfaced";
    private static readonly StringName WarbleUniform = "warble";

    private const string Code = """
        shader_type canvas_item;
        uniform sampler2D screen : hint_screen_texture, filter_linear;
        uniform vec4 shallow : source_color;
        uniform vec4 deep : source_color;
        uniform float surface;
        uniform float daylight = 1.0;
        // 1 while what lies in the water darkens the deeper it lies, 0 while that is switched off.
        uniform float darkens = 1.0;
        // Whether its surface lies within the room, below its top row: water filling the room to its top goes on up
        // past it, as deep as can be anywhere in sight.
        uniform bool surfaced = true;
        varying vec2 world;
        void vertex() {
            world = VERTEX;
        }
        float hash(vec2 p) {
            return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
        }
        float noise(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            vec2 u = f * f * (3.0 - 2.0 * f);
            return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), u.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), u.x), u.y);
        }
        """ + EffectNoise.LiquidBendCode + """
        // Light gathered by the rippling surface onto what lies below: a net of thin bright lines, wandering.
        float caustics(vec2 at, float time) {
            vec2 p = mod(at * 6.28318, 6.28318) - 250.0;
            vec2 i = p;
            float c = 1.0;
            for (int n = 0; n < 4; n++) {
                float t = time * (1.0 - 3.5 / float(n + 1));
                i = p + vec2(cos(t - i.x) + sin(t + i.y), sin(t - i.y) + cos(t + i.x));
                c += 1.0 / length(vec2(p.x / (sin(i.x + t) / 0.005), p.y / (cos(i.y + t) / 0.005)));
            }
            c = 1.17 - pow(c / 4.0, 1.4);
            return pow(abs(c), 8.0);
        }
        void fragment() {
            // The surface swells in a few long, slow waves and a little ripple.
            float wave = sin(world.x * 0.045 + TIME * 1.3) * 0.9 + sin(world.x * 0.11 - TIME * 1.9) * 0.4
                + (noise(vec2(world.x * 0.09, TIME * 0.7)) - 0.5) * 0.7;
            float below = surfaced ? world.y - surface - wave : 1000.0;
            if (below < 0.0) {
                discard;
            }
            // How many of the room's pixels one of the display's spans, to measure on the display.
            float pixel = max(abs(dFdy(world.y)), 0.0001);
            // What lies behind, bent by the water's moving, less so right at the surface.
            vec2 bend = liquid_bend(world, TIME, below, SCREEN_PIXEL_SIZE);
            vec3 behind = texture(screen, SCREEN_UV + bend).rgb;
            // Water takes the colours it does not have out of the light through it, more the deeper it is, and
            // scatters a little of its own colour back.
            // Darker the deeper it lies, down to a display's height below the surface, past which it is no darker:
            // stopped five tiles down, the water was no darker deep in a room than just under its surface.
            float soaked = min(below, 240.0);
            vec3 tint = mix(shallow.rgb, deep.rgb, soaked / 240.0);
            vec3 seen = behind * exp(-(vec3(1.0) - tint) * soaked * 0.005 * darkens);
            seen += tint * daylight * 0.1 * (1.0 - exp(-soaked * 0.02)) * darkens;
            // Light gathered by the surface plays on what lies below it, fading with depth.
            float play = caustics(world / 150.0, TIME * 0.45);
            seen += mix(tint, vec3(1.0), 0.4) * play * 0.22 * daylight * exp(-below / 70.0);
            // Just under the surface, what lies above shows in it, mirrored, and soon gone.
            vec2 above = SCREEN_UV - vec2(0.0, 2.0 * below / pixel * SCREEN_PIXEL_SIZE.y) + bend * 0.5;
            seen = mix(seen, texture(screen, above).rgb, 0.3 * exp(-below / 5.0));
            // Light caught just under the surface: a soft brighter band.
            seen += mix(tint, vec3(1.0), 0.5) * 0.12 * max(daylight, 0.5) * exp(-below / 2.5);
            // The surface itself: a fine bright line, as thin as the display draws, with glints running along it
            // where the ripples catch the light.
            float line = 1.0 - smoothstep(0.0, pixel * 1.5, below);
            float glint = pow(max(0.0, sin(world.x * 0.55 + TIME * 2.6 + noise(vec2(world.x * 0.2, TIME)) * 4.0)), 24.0);
            seen = mix(seen, mix(tint, vec3(1.0), 0.65) * max(daylight, 0.5), line * (0.45 + 0.55 * glint));
            // The world's dark is drawn over the water as over everything, but what it shows was darkened already:
            // its own modulate (the dark undone) keeps it from being darkened twice.
            COLOR = vec4(seen, 1.0) * COLOR;
        }
        """;

    /// <summary>The look, compiled once for every water.</summary>
    private static readonly Shader Look = new() { Code = Code };

    /// <inheritdoc/>
    [Export]
    public Condition? PresentWhen { get; set; }

    private Liquid? _water;
    private Room? _room;
    private ShaderMaterial? _look;

    /// <inheritdoc/>
    public override void _Ready()
    {
        // It is the look of the liquid placed beside it with its own number: "WaterLook2" of "Liquid2".
        string number = Name.ToString()["WaterLook".Length..];
        _water = GetParent().GetNode<Liquid>($"Liquid{number}");
        _room = GetParent() as Room;
        _look = new ShaderMaterial { Shader = Look };
        Material = _look;
        ZIndex = RoomDepth.Liquid;
        ZAsRelative = false;
        LightMask = 0;
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (_water is not { } water || _room is not { } room || _look is not { } look)
            return;

        // With real water switched off, the liquid draws itself as the cartridge's does, and none of this shows.
        bool real = room.Session.Light.Shows(Engine.World.Look.InDepth);
        Visible = real;
        water.Visible = !real;
        if (!real)
            return;
        look.SetShaderParameter(DarkensUniform, room.Session.Light.Shows(Engine.World.Look.Lighting) ? 1f : 0f);
        look.SetShaderParameter(WarbleUniform, room.Session.Light.Shows(Engine.World.Look.InDepth) ? 1f : 0f);

        // The liquid draws itself no more; its colours, once it is set up, are this one's.
        if (look.GetShaderParameter(ShallowUniform).VariantType == Variant.Type.Nil && water.Type.Body is { } body)
        {
            Color own = OwnColour(room.Session.Content.DrawnWith(room.Terrain.Graphics).LoadTexture(body.Steps[0].Picture));
            look.SetShaderParameter(ShallowUniform, own.Lightened(0.25f));
            look.SetShaderParameter(DeepUniform, own.Darkened(0.55f));
        }

        look.SetShaderParameter(SurfaceUniform, water.Surface.Whole);
        // A surface resting within the room's top row of tiles is the cartridge's water filling the room to its top: it
        // goes on up past it, with no surface anywhere, and all of the room lies as deep as can be. Its resting level
        // decides, not its tide: a tide lifting and dropping it across that row drew a surface, and lightened the water
        // below it, on every swell (the West Sand Hall).
        look.SetShaderParameter(SurfacedUniform, !FillsRoom(water, room));
        SelfModulate = room.Session.Light.Shining;
        look.SetShaderParameter(DaylightUniform, room.Session.Light.Left * 2.2f);
        QueueRedraw();
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        if (_water is not { } water || _room is not { } room || water.LiesBelowRoom)
            return;
        // Across all the display shows, as the liquid is (Room.LiquidArea), from just above the surface down; from the
        // top, where it fills the room.
        PixelRect shown = room.LiquidArea;
        var area = new Rect2(shown.Left, shown.Top, shown.Width, shown.Height);
        float top = FillsRoom(water, room) ? area.Position.Y : Math.Max(area.Position.Y, water.Surface.Whole - 4);
        float bottom = area.End.Y;
        if (top < bottom && area.Size.X > 0)
            DrawRect(new Rect2(area.Position.X - Position.X, top - Position.Y, area.Size.X, bottom - top), Colors.White);
    }

    /// <summary>Whether <paramref name="water"/> fills <paramref name="room"/> to its top: its surface rests within the room's top row of tiles.</summary>
    private static bool FillsRoom(Liquid water, Room room) => water.Level.Whole <= room.Terrain.TileSize;

    /// <summary>A picture's own colour: the average of its opaque pixels, brightened to its brightest part.</summary>
    private static Color OwnColour(Texture2D picture)
    {
        Texture2D own = picture is CanvasTexture { DiffuseTexture: { } diffuse } ? diffuse : picture;
        Image image = ContentLibrary.ImageOf(own);
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        byte[] pixels = image.GetData();
        float red = 0, green = 0, blue = 0, count = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            float a = pixels[i + 3] / 255f;
            (red, green, blue, count) = (red + pixels[i] * a, green + pixels[i + 1] * a, blue + pixels[i + 2] * a, count + a);
        }

        if (count == 0)
            return new Color(0.3f, 0.5f, 0.9f);
        var colour = new Color(red / count / 255f, green / count / 255f, blue / count / 255f);
        float brightest = Math.Max(colour.R, Math.Max(colour.G, colour.B));
        return brightest > 0 ? new Color(colour.R / brightest, colour.G / brightest, colour.B / brightest) * 0.8f : colour;
    }
}
