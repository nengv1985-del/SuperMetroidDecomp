using Engine.Content;
using Engine.Actors.Components;
using Engine.World;
using Godot;

namespace Game.Effects;

/// <summary>
/// The charge flare at the end of Samus's arm cannon, built in three dimensions from the flare's own pictures (the
/// experiment of #3999). Its glow goes through the flare's stages as the pictures do, each its picture made solid: the
/// ember, a small sphere in the beam's colour; the glow, a little larger and lighter with a small cross of points; the
/// white ball, a white sphere in a shell of the beam's colour; the starburst, a white core in a shell with eight
/// points, as far as the picture's arms reach or as short as its shorter ones, coming out a new random way each update
/// and flickering: a ball of energy spiking out all ways, not a still cross. The sparks of the rings closing in are motes
/// in the room (<see cref="Mote"/>): each time a ring begins again from its widest, a small glowing sphere is born where
/// each of its pixels is, in its colour, and from then on lives in the room, not on her arm: drawn toward the cannon
/// where it is now, strongly close by and not at all from afar, so standing she gathers them in and running she leaves
/// them behind to fade (the owner's, 2026-11-30). Sizes and
/// colours come from the pictures; which stage shows is the flare's own picture's name. Its starburst is shown in a
/// colour asked for too (<see cref="ShowBurst"/>): the burst at her cannon as her grapple beam leaves it, in the beam's
/// colour. Its spheres, points and shell are not smooth about their outsides: pushed in and out by the moving noise as
/// a blast's orb is, as strongly for their size (the owner's, 2026-11-30). Presentation alone: nothing of play reads it.
/// </summary>
public sealed class FlareInDepth
{
    /// <summary>
    /// Its looks' uniforms, each named once: a name given as text is made a new name each time it is set, an
    /// object the collector must finalize.
    /// </summary>
    private static readonly StringName ColourUniform = "colour";
    private static readonly StringName GlowUniform = "glow";
    private static readonly StringName SeedUniform = "seed";
    private static readonly StringName SizeUniform = "size";
    private static readonly StringName StretchUniform = "stretch";

    /// <summary>A picture's colours: its most coloured, its brightest that is not white, and each opaque pixel with its place from the picture's middle.</summary>
    private sealed record Colours(Color Beam, Color Light, (Vector2 At, Color Colour)[] Pixels);

    private static readonly PerPicture<Colours> Known = new();

    /// <summary>
    /// How a piece's surface is pushed in and out, as a blast's orb's is (<see cref="BlastInDepth"/>): the moving noise
    /// sampled over the piece at its own size (<c>size</c>, a sphere's radius or a point's width), pushing it as far as
    /// 0.38 of that size. A piece is a unit form stretched by its node (<c>stretch</c>), so the noise is worked out on
    /// the form as stretched, and the push undone by the stretch it is then given.
    /// </summary>
    private const string RoughCode = """
        uniform float size = 1.0;
        uniform vec3 stretch = vec3(1.0);
        uniform float seed;
        """ + EffectNoise.Code + """
        void vertex() {
            vec3 at = VERTEX * stretch;
            vec3 outward = normalize(NORMAL / stretch);
            VERTEX = (at + outward * churn(at / size * 2.4, seed) * 0.38 * size) / stretch;
        }
        """;

    /// <summary>A solid piece, shaded, that glows with its own colour too; rough about its outside.</summary>
    private static readonly Shader SolidLook = new()
    {
        Code = """
            shader_type spatial;
            uniform vec3 colour : source_color;
            uniform vec3 glow : source_color;
            """ + RoughCode + """
            void fragment() {
                ALBEDO = colour;
                EMISSION = glow * 0.9;
                ROUGHNESS = 0.25;
                RIM = 0.8;
                RIM_TINT = 0.3;
            }
            """,
    };

    /// <summary>A see-through shell, added on; rough about its outside.</summary>
    private static readonly Shader ShellLook = new()
    {
        Code = """
            shader_type spatial;
            render_mode unshaded, blend_add, depth_draw_never;
            uniform vec4 colour : source_color;
            """ + RoughCode + """
            void fragment() {
                ALBEDO = colour.rgb;
                ALPHA = colour.a;
            }
            """,
    };

    private readonly Node3D _root = new() { Name = "Flare" };
    private readonly MeshInstance3D _core = Solid();
    private readonly MeshInstance3D _shell = Glowing();
    private readonly MeshInstance3D _halo = Halo();
    private readonly MeshInstance3D[] _points = [.. Enumerable.Range(0, 8).Select(_ => Solid())];
    private readonly List<(MeshInstance3D Spark, MeshInstance3D Halo)> _sparks = [];

    /// <summary>
    /// A spark of the charge, in the room: where it is in the room's pixels, how far it goes an update, its colour, and
    /// the updates it has lived.
    /// </summary>
    private sealed class Mote(Vector2 at, Color colour)
    {
        public Vector2 At = at;
        public Vector2 Speed;
        public readonly Color Colour = colour;
        public int Age;
    }

    /// <summary>How far from the cannon, in pixels, a mote is drawn toward it at all.</summary>
    private const float MoteReach = 48;

    /// <summary>
    /// How much a mote at the cannon is drawn toward it an update, in pixels an update; less the farther it is, none at its
    /// reach. Slowed by a third from 0.6, its life lengthened to match (the owner's, 2026-12-03, #4405).
    /// </summary>
    private const float MotePull = 0.4f;

    /// <summary>How much of its speed a mote keeps from one update to the next.</summary>
    private const float MoteKeeps = 0.85f;

    /// <summary>How near the cannon, in pixels, a mote is taken in.</summary>
    private const float MoteTakenIn = 2;

    /// <summary>The updates a mote lives at most, and the last of them it shrinks away over.</summary>
    private const int MoteLife = 54, MoteFades = 14;

    /// <summary>
    /// How far from the cannon, in pixels, a mote left behind begins to shrink away, and how far it is gone: running, she
    /// leaves only a short trail (the owner's, 2026-11-30).
    /// </summary>
    private const float MoteFadesFrom = 12, MoteGoneAt = 28;

    /// <summary>The cannon's place in the room as last seen, which the motes are drawn toward and fade away from.</summary>
    private Vector2? _cannonAt;

    private readonly List<Mote> _motes = [];

    /// <summary>The picture each ring showed when last looked at, to tell when it begins again.</summary>
    private readonly Dictionary<string, Texture2D> _ringShown = [];

    /// <summary>The update the motes were last moved on; -1 while none have been.</summary>
    private long _movedOn = -1;
    private readonly RandomNumberGenerator _random = new();

    /// <summary>The share of its strength its light is given, as last shown (<see cref="Engine.World.WorldLight.Given"/>).</summary>
    private float _given = 1;

    private readonly PointLight2D _light = new()
    {
        Texture = LightPictures.Round, Height = 40, ShadowEnabled = true, ShadowFilter = Light2D.ShadowFilterEnum.Pcf5, ShadowItemCullMask = 1 | BlocksLight.Mask,
    };

    /// <summary>The flare's pieces, put into <paramref name="scene"/>, its light among <paramref name="lights"/>.</summary>
    public FlareInDepth(Node scene, Node lights)
    {
        _root.AddChild(_halo);
        _root.AddChild(_shell);
        _root.AddChild(_core);
        foreach (MeshInstance3D point in _points)
            _root.AddChild(point);
        scene.AddChild(_root);
        lights.AddChild(_light);
    }

    /// <summary>Shows nothing.</summary>
    public void Hide()
    {
        _root.Visible = false;
        _light.Enabled = false;
    }

    /// <summary>
    /// Shows the flare's starburst at <paramref name="middle"/> (<paramref name="at"/> in the scene) in
    /// <paramref name="colour"/>, its light the colour made lighter, with no sparks: the burst at her cannon as her
    /// grapple beam leaves it.
    /// </summary>
    public void ShowBurst(Vector2 middle, Vector3 at, Color colour, float given)
    {
        _given = given;
        HideSparksFrom(0);
        Lay(middle, at, "flare_main_starburst", new Colours(colour, colour.Lerp(Colors.White, 0.45f), []));
    }

    /// <summary>
    /// Shows the flare as Samus's is now, its pictures made clear; nothing while it shows nothing. Its light is given at
    /// <paramref name="given"/> of its strength, the share every light is (<see cref="Engine.World.WorldLight.Given"/>, #4673).
    /// </summary>
    public void Show(Samus samus, Func<Vector2, Vector3> inScene, float given)
    {
        _given = given;
        Hide();
        if (samus.Flare is not { } flare)
        {
            _motes.Clear();
            _ringShown.Clear();
            _movedOn = -1;
            HideSparksFrom(0);
            return;
        }

        // Each of its pictures made clear, not the flare as a whole: the glow each gives off with the 3D effects off
        // (InPlaceGlow) goes dark only as its own picture is made clear.
        foreach (Node child in flare.GetChildren())
        {
            if (child is ActorVisual part)
                part.Modulate = new Color(1, 1, 1, 0);
        }

        Room room = samus.Room;
        ActorVisual? glow = flare.GetNodeOrNull<ActorVisual>("Glow") is { Visible: true, ShownPicture: not null } shownGlow ? shownGlow : null;
        Vector2? cannon = glow is null ? null : room.ToLocal(glow.ToGlobal(glow.ShownMiddle));
        if (glow is { ShownPicture: { } shown })
        {
            Vector2 middle = glow.ToGlobal(glow.ShownMiddle);
            Lay(middle, inScene(middle), Path.GetFileNameWithoutExtension(glow.Picture), ColoursOf(shown));
        }

        _cannonAt = cannon;
        // No glow shown (the charge fired, let go or lost, or her arm not held out): nothing of the flare shows, its
        // sparks neither. They are the charge's, gone with it on the same update, not left adrift where it was.
        if (glow is null)
        {
            _motes.Clear();
            _ringShown.Clear();
            _movedOn = -1;
            HideSparksFrom(0);
            _root.Visible = false;
            return;
        }

        // Once an update: rings begun again give their motes, and every mote moves.
        long update = room.Session.UpdateNumber;
        if (update != _movedOn)
        {
            _movedOn = update;
            BeginMotes(flare, room);
            MoveMotes(cannon);
        }

        int sparks = 0;
        foreach (Mote mote in _motes)
        {
            float left = Math.Min(Math.Clamp((MoteLife - mote.Age) / (float)MoteFades, 0, 1), Near(mote));
            (MeshInstance3D spark, MeshInstance3D sparkHalo) = Spark(sparks++);
            spark.Position = inScene(room.ToGlobal(mote.At)) - _root.Position;
            // A spark faded to nothing has no form to give it.
            spark.Visible = left > 0;
            if (spark.Visible)
                Shape(spark, UnitSphere, Vector3.One * 0.75f * left, 0.75f * left);
            Paint(spark, mote.Colour, mote.Colour);
            sparkHalo.Position = spark.Position + new Vector3(0, 0, -2);
            sparkHalo.Scale = new Vector3(5 * left, 5 * left, 1);
            Tint(sparkHalo, mote.Colour with { A = 0.7f * left });
        }

        HideSparksFrom(sparks);
        _root.Visible = glow is not null || sparks > 0;
    }

    /// <summary>
    /// Each ring that has begun again from its widest, its picture now further out than the one it showed before, gives
    /// a mote where each of its pixels is in the room.
    /// </summary>
    private void BeginMotes(Node2D flare, Room room)
    {
        foreach (string ring in new[] { "SlowSparks", "FastSparks" })
        {
            if (flare.GetNodeOrNull<ActorVisual>(ring) is not { Visible: true, ShownPicture: { } picture } visual)
            {
                _ringShown.Remove(ring);
                continue;
            }

            Colours now = ColoursOf(picture);
            bool begun = !_ringShown.TryGetValue(ring, out Texture2D? before)
                || (before != picture && Spread(now) > Spread(ColoursOf(before)));
            _ringShown[ring] = picture;
            if (!begun)
                continue;
            foreach ((Vector2 at, Color colour) in now.Pixels)
            {
                Vector2 place = visual.ToGlobal(visual.ShownMiddle + (visual.ShownMirrored ? new Vector2(-at.X, at.Y) : at));
                _motes.Add(new Mote(room.ToLocal(place), colour));
            }
        }

        // How far a picture's pixels lie from its middle, on the whole.
        static float Spread(Colours colours) => colours.Pixels.Length == 0 ? 0 : colours.Pixels.Average(pixel => pixel.At.Length());
    }

    /// <summary>
    /// Moves every mote an update: drawn toward the cannon at <paramref name="cannon"/> (none while no glow shows), as
    /// strongly as it is near, slowed a little; taken in once at the cannon, and gone once it has lived its life.
    /// </summary>
    private void MoveMotes(Vector2? cannon)
    {
        foreach (Mote mote in _motes)
        {
            if (cannon is { } to)
            {
                Vector2 toward = to - mote.At;
                float apart = toward.Length();
                if (apart > 0 && apart < MoteReach)
                    mote.Speed += toward / apart * MotePull * (1 - apart / MoteReach);
            }

            mote.Speed *= MoteKeeps;
            mote.At += mote.Speed;
            mote.Age++;
        }

        _motes.RemoveAll(mote => mote.Age >= MoteLife || Near(mote) <= 0 || (cannon is { } at && mote.At.DistanceTo(at) < MoteTakenIn));
    }

    /// <summary>How much of a mote is left by its distance from the cannon: all of it near, none past its reach.</summary>
    private float Near(Mote mote) => _cannonAt is { } at
        ? Math.Clamp((MoteGoneAt - mote.At.DistanceTo(at)) / (MoteGoneAt - MoteFadesFrom), 0, 1)
        : 1;

    /// <summary>Hides the sparks from the one numbered <paramref name="first"/> on.</summary>
    private void HideSparksFrom(int first)
    {
        for (int unused = first; unused < _sparks.Count; unused++)
        {
            _sparks[unused].Spark.Visible = false;
            _sparks[unused].Halo.Visible = false;
        }
    }

    /// <summary>Lays the flare's glow at a stage, at <paramref name="middle"/> (<paramref name="at"/> in the scene), in its colours.</summary>
    private void Lay(Vector2 middle, Vector3 at, string stage, Colours colours)
    {
        _root.Visible = true;
        _root.Position = at;
        (float core, float shell, float straight, float slanted, float halo, float light, Color centre) = stage switch
        {
            "flare_main_ember" => (1.3f, 0f, 0f, 0f, 7f, 0.5f, colours.Beam),
            "flare_main_glow" => (1.5f, 2.1f, 1.4f, 0f, 9f, 0.7f, colours.Light),
            "flare_main_white_ball" => (1.8f, 3.3f, 0f, 0f, 12f, 1.0f, Colors.White),
            "flare_main_starburst" => (2.9f, 3.7f, 6.4f, 3.8f, 18f, 1.6f, Colors.White),
            _ => throw new InvalidOperationException($"The flare shows a picture of no stage it is built for: \"{stage}\"."),
        };

        Shape(_core, UnitSphere, Vector3.One * core, core);
        Paint(_core, centre, centre.Lerp(colours.Light, 0.3f));
        // A stage without a shell shows none, and a ball of no size has no form to give it.
        _shell.Visible = shell > 0;
        if (_shell.Visible)
            Shape(_shell, UnitSphere, Vector3.One * shell, shell);
        Tint(_shell, (stage == "flare_main_starburst" ? colours.Light : colours.Beam) with { A = 0.6f });
        _halo.Scale = new Vector3(halo, halo, 1);
        Tint(_halo, colours.Beam with { A = 0.8f });

        // The spikes: a ball of energy spiking out all ways (the owner's, 2026-11-30). As many as the picture has
        // points (four at the glow, eight at the starburst), each update every one comes out a new random way, mostly
        // across the picture and some toward or away from the eye, as long as the picture's points reach or as short as
        // its shorter ones, from inside the core; and each now and then goes out for an update, so they flicker.
        int spikes = slanted > 0 ? _points.Length : straight > 0 ? _points.Length / 2 : 0;
        float shortest = slanted > 0 ? slanted : straight * 0.5f;
        for (int i = 0; i < _points.Length; i++)
        {
            MeshInstance3D point = _points[i];
            point.Visible = i < spikes && _random.Randf() < 0.8f;
            if (!point.Visible)
                continue;
            float length = _random.RandfRange(shortest, straight) + core * 0.6f;
            float width = core * _random.RandfRange(0.3f, 0.45f);
            float angle = _random.RandfRange(0, Mathf.Tau);
            var way = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), _random.RandfRange(-0.6f, 0.6f)).Normalized();
            point.Basis = Pointing(way);
            Shape(point, UnitPoint, new Vector3(width, length, width), width);
            point.Position = way * (length / 2 + core * 0.35f);
            Paint(point, colours.Beam, colours.Beam);
        }

        _light.Enabled = true;
        _light.GlobalPosition = middle;
        _light.Color = colours.Beam;
        _light.Energy = 1.4f * light * _given;
        _light.TextureScale = 0.1f + 0.12f * light;
    }

    private (MeshInstance3D Spark, MeshInstance3D Halo) Spark(int index)
    {
        while (_sparks.Count <= index)
        {
            (MeshInstance3D spark, MeshInstance3D halo) made = (Solid(), Halo());
            _root.AddChild(made.halo);
            _root.AddChild(made.spark);
            _sparks.Add(made);
        }

        (MeshInstance3D spark, MeshInstance3D halo) = _sparks[index];
        spark.Visible = true;
        halo.Visible = true;
        return (spark, halo);
    }

    /// <summary>
    /// The forms the flare is made of, each made once at a unit size and stretched by the piece showing it: the flare
    /// changes size every update while she charges, its spikes a random size each, and a form made for each size held
    /// a new mesh on the graphics card for every one it ever took (#4103).
    /// </summary>
    private static readonly SphereMesh UnitSphere = new() { Radius = 1, Height = 2, RadialSegments = 20, Rings = 10 };
    private static readonly CylinderMesh UnitPoint = new() { TopRadius = 0, BottomRadius = 1, Height = 1, RadialSegments = 12, Rings = 8 };

    /// <summary>A turn that stands a point (made along its up) pointing <paramref name="way"/>.</summary>
    private static Basis Pointing(Vector3 way)
    {
        Vector3 side = way.Cross(Mathf.Abs(way.Z) < 0.9f ? Vector3.Back : Vector3.Right).Normalized();
        return new Basis(side, way, side.Cross(way).Normalized());
    }

    /// <summary>A solid, shaded piece that glows with its own colour too.</summary>
    private static MeshInstance3D Solid() => new() { MaterialOverride = Rough(SolidLook) };

    /// <summary>A see-through shell, added on.</summary>
    private static MeshInstance3D Glowing() => new() { MaterialOverride = Rough(ShellLook) };

    /// <summary>A rough look of its own, its noise begun at a place of its own so no two pieces move alike.</summary>
    private static ShaderMaterial Rough(Shader look)
    {
        var made = new ShaderMaterial { Shader = look };
        made.SetShaderParameter(SeedUniform, GD.Randf() * 100);
        return made;
    }

    /// <summary>Gives a rough piece its form, and the size its noise is reckoned at.</summary>
    /// <summary>Shows <paramref name="form"/> on <paramref name="piece"/> stretched by <paramref name="stretch"/>, rough at <paramref name="size"/>.</summary>
    private static void Shape(MeshInstance3D piece, Mesh form, Vector3 stretch, float size)
    {
        piece.Mesh = form;
        piece.Scale = stretch;
        var look = (ShaderMaterial)piece.MaterialOverride;
        look.SetShaderParameter(SizeUniform, size);
        look.SetShaderParameter(StretchUniform, stretch);
    }

    /// <summary>A soft round glow facing the camera, added on.</summary>
    private static MeshInstance3D Halo() => new()
    {
        Mesh = new QuadMesh { Size = Vector2.One },
        Position = new Vector3(0, 0, -4),
        MaterialOverride = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add, AlbedoTexture = LightPictures.Round,
        },
    };

    private static void Paint(MeshInstance3D piece, Color colour, Color glow)
    {
        var look = (ShaderMaterial)piece.MaterialOverride;
        look.SetShaderParameter(ColourUniform, colour);
        look.SetShaderParameter(GlowUniform, glow);
    }

    /// <summary>Gives a shell or a halo its colour, its alpha how much of it is added.</summary>
    private static void Tint(MeshInstance3D piece, Color colour)
    {
        if (piece.MaterialOverride is ShaderMaterial shell)
            shell.SetShaderParameter(ColourUniform, colour);
        else
            ((StandardMaterial3D)piece.MaterialOverride).AlbedoColor = colour;
    }

    /// <summary>A picture's colours and opaque pixels, worked out once.</summary>
    private static Colours ColoursOf(Texture2D picture)
    {
        if (Known.TryGetValue(picture, out Colours? known))
            return known;
        Texture2D own = picture is CanvasTexture { DiffuseTexture: { } diffuse } ? diffuse : picture;
        Image image = ContentLibrary.ImageOf(own);
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        int width = image.GetWidth(), height = image.GetHeight();
        byte[] data = image.GetData();
        var pixels = new List<(Vector2, Color)>();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                if (data[i + 3] >= 128)
                    pixels.Add((new Vector2(x + 0.5f - width / 2f, y + 0.5f - height / 2f), Color.Color8(data[i], data[i + 1], data[i + 2])));
            }
        }

        if (pixels.Count == 0)
            throw new InvalidOperationException("A flare picture shows nothing to build from.");
        Color beam = pixels.MaxBy(p => p.Item2.S * p.Item2.V).Item2;
        // Its light colour is its brightest coloured pixel; a picture with none coloured (the last sparks, near white)
        // has its most coloured as its light too.
        var coloured = pixels.Where(p => p.Item2.S > 0.15f).ToList();
        Color light = coloured.Count > 0 ? coloured.MaxBy(p => p.Item2.V).Item2 : beam;
        return Known[picture] = new Colours(beam, light, [.. pixels]);
    }
}
