using Engine.Content;
using Engine.Actors.Components;
using Engine.World;
using Godot;

namespace Game.Effects;

/// <summary>
/// What an enemy spits, drawn in flight as a designed 3D effect (the experiment of #3999), built from what its pictures
/// mean and not from their pixels. The Fune's fireball is, in the owner's words, an example of a perfect "reimagining"
/// (2026-11-30): a sprite's meaning, a ball of blue fire spat across the room, designed anew in three dimensions, not a
/// copy of its pixels; the way every effect of the experiment is to be made.
/// <list type="bullet">
/// <item>A Fune's or a Namihe's fireball: a white-hot core of blue fire in a blue shell, a tail of blue flame streaming
/// behind it the way it flies, licking and flickering (a flame shader of its own), a soft glow about it.</item>
/// <item>An eye door's spit as it forms and flies: a ring of blue energy that tightens and fills into a ball, as its
/// pictures go (a faint ring, a ring, a ring with a core, the whole ball), the ball white at its heart in a blue shell,
/// pulsing, a soft glow about it.</item>
/// <item>Ridley's fireball: the Fune's fireball's make in Ridley's fire, its tail streaming behind it the way it flies,
/// whichever way that is.</item>
/// <item>A flame of Phantoon's: the same make in his ghostly blue, burning upward as a flame stands, as large as its
/// picture is tall, so it kindles, falls and gutters out as its pictures do; it looks out of its head as the cartridge's
/// flames do, an iris of its deep blue and a white pupil (#4511).</item>
/// <item>A shot of Draygon's wall cannons: an orb of green energy, its heart white, as large as its picture, pulsing, a
/// soft glow about it; and the sparks drawing in as it gathers, motes of light where its picture's sparks lie.</item>
/// <item>A rinka: a ring of fire turning slowly, glowing in the colours its picture pulses through.</item>
/// <item>The energy an enemy leaves to be picked up: an orb of its magenta energy, white at its heart, that swells and
/// throws off a ring of light as its pictures pulse (bright, ringed, dark, scattered), as large as its pictures; where it
/// lies, when it blinks out and how it is picked up stay the pickup's own.</item>
/// <item>Mother Brain's blue ring (#4427): a thin hoop of cyan energy, white-hot along its middle, its edge boiling, as
/// large as its picture as it forms and spreads, tilting as it flies and shimmering, nothing in its middle; it lights the
/// room about it in its cyan, more widely as it grows.</item>
/// <item>The beam from Mother Brain's hand (#4428): a fire of its own, redder and fiercer than any other, each piece a
/// ball of boiling red fire about a white-yellow heart, flames licking up from it, as large and as hot as its picture
/// (small and red as it is laid, white as it flares); it lights the room about it in its red.</item>
/// </list>
/// Its colours are its picture's (its brightest, its most coloured and its darkest). Each lights the room about it in its
/// colour, flickering, the eye door's spit more brightly as it fills. Its burst, and the cloud of fire a shot leaves of
/// the eye door's spit, are blasts (<see cref="BlastInDepth"/>). It lies in a scene drawn a unit to a game pixel
/// (<see cref="ShotsInDepth"/>). Presentation alone: nothing of play reads it.
/// </summary>
public sealed class SpitInDepth
{
    /// <summary>
    /// Its looks' uniforms, each named once: a name given as text is made a new name each time it is set, an
    /// object the collector must finalize.
    /// </summary>
    private static readonly StringName ColourUniform = "colour";
    private static readonly StringName DeepUniform = "deep";
    private static readonly StringName DriftUniform = "drift";
    private static readonly StringName HotUniform = "hot";
    private static readonly StringName MidUniform = "mid";
    private static readonly StringName RoughPxUniform = "rough_px";
    private static readonly StringName SeedUniform = "seed";

    /// <summary>What is spat.</summary>
    public enum Kind
    {
        /// <summary>A Fune's or a Namihe's fireball.</summary>
        Fireball,

        /// <summary>An eye door's spit as it forms and flies.</summary>
        EnergyBall,

        /// <summary>Ridley's fireball, flying any way.</summary>
        Blaze,

        /// <summary>A flame of Phantoon's, burning upward.</summary>
        Flame,

        /// <summary>A shot of Draygon's wall cannons, and the sparks it gathers.</summary>
        Orb,

        /// <summary>A rinka's ring of fire.</summary>
        Ring,

        /// <summary>The energy an enemy leaves to be picked up.</summary>
        Energy,

        /// <summary>Mother Brain's blue ring.</summary>
        BlueRing,

        /// <summary>A piece of the beam from Mother Brain's hand.</summary>
        HandFire,
    }

    /// <summary>What a picture is the spit of, if it is one's in flight.</summary>
    public static Kind? Of(string picture) =>
        picture.Contains("/projectile_fune_namihe_fireball_", StringComparison.Ordinal) ? Kind.Fireball
        : picture.StartsWith("enemies/eye_door_spit/fired/", StringComparison.Ordinal) ? Kind.EnergyBall
        : picture.StartsWith("bosses/ridley/fireball/", StringComparison.Ordinal) ? Kind.Blaze
        : picture.StartsWith("bosses/phantoon/flame_", StringComparison.Ordinal) ? Kind.Flame
        : picture.StartsWith("bosses/draygon/cannon_shot/", StringComparison.Ordinal) ? Kind.Orb
        : picture.StartsWith("enemies/rinka/", StringComparison.Ordinal) ? Kind.Ring
        : picture.StartsWith("pickups/small_energy_timeline/", StringComparison.Ordinal) || picture.StartsWith("pickups/big_energy_timeline/", StringComparison.Ordinal) ? Kind.Energy
        : picture.StartsWith("bosses/mother_brain/ring/", StringComparison.Ordinal) ? Kind.BlueRing
        : picture.StartsWith("bosses/mother_brain/hand_beam/", StringComparison.Ordinal) ? Kind.HandFire
        : null;

    /// <summary>A picture's colours: its brightest, its most coloured, and its darkest.</summary>
    private sealed record Colours(Color Hot, Color Mid, Color Deep);

    private static readonly PerPicture<Colours> Known = new();

    /// <summary>How long the fireball's tail of flame is, and how tall, in game pixels; how far along it its round head's middle lies.</summary>
    private const float FlameLength = 26, FlameHeight = 13, FlameHead = 0.22f * FlameLength;

    /// <summary>
    /// How much of their own colours its pieces show: the scene is brightened as it is laid over the room (the world's dark
    /// undone), and at full strength they would wash out to one flat colour.
    /// </summary>
    private const float CoreShows = 0.5f, ShellShows = 0.25f, HaloShows = 0.3f;

    /// <summary>How much of its deep colour the iris of a flame of Phantoon's shows: dark against the flame's bright head.</summary>
    private const float IrisShows = 0.6f;

    private readonly Kind _kind;
    private readonly Node3D _root = new() { Name = "Spit" };
    private readonly MeshInstance3D _core = Solid();
    private readonly MeshInstance3D _shell = Glowing();
    private readonly MeshInstance3D _ring = Glowing();

    /// <summary>The white-hot line along the middle of Mother Brain's blue ring.</summary>
    private readonly MeshInstance3D _glint = Glowing();
    private readonly MeshInstance3D _halo = Halo();

    /// <summary>
    /// The eye of a flame of Phantoon's, as the cartridge's flames have one (#4511): its iris, a ball of the flame's deep
    /// colour at the middle of its head, and its pupil, a smaller white ball high on the iris toward the left, where the
    /// cartridge's glint is. Shown for its flames alone.
    /// </summary>
    private readonly MeshInstance3D _iris = Solid(), _pupil = Solid();
    private readonly MeshInstance3D _flame;
    private readonly ShaderMaterial _flameLook = new() { Shader = EffectNoise.Flame };
    private readonly RandomNumberGenerator _random = new();
    private float _age;

    /// <summary>Its light in the room.</summary>
    private readonly PointLight2D _light = new()
    {
        Texture = LightPictures.Round, Height = 40, ShadowEnabled = true, ShadowFilter = Light2D.ShadowFilterEnum.Pcf5,
        ShadowItemCullMask = 1 | BlocksLight.Mask,
    };

    /// <summary>A spit of a kind, put into <paramref name="scene"/>, its light among <paramref name="lights"/>.</summary>
    public SpitInDepth(Node scene, Node lights, Kind kind)
    {
        _kind = kind;
        _random.Randomize();
        if (kind == Kind.EnergyBall)
        {
            // The eye door's spit is not smooth about its outside: its ring at half a shot's full roughness, its orb in
            // full (the owner's, 2026-11-30). The Fune's fireball is left as the owner took it, untouched.
            _core.MaterialOverride = Rough(OrbRough);
            _shell.MaterialOverride = Rough(OrbRough);
            _ring.MaterialOverride = Rough(RingRough);
        }
        else if (kind == Kind.BlueRing)
        {
            _ring.MaterialOverride = Rough(RingRough);
        }
        else if (kind == Kind.HandFire)
        {
            // The hand's fire boils all over, its heart less than its shell.
            _core.MaterialOverride = Rough(HandFireHeartRough);
            _shell.MaterialOverride = Rough(TurretRough);
        }
        else if (kind == Kind.Orb)
        {
            // A cannon's orb boils over all its outside, its heart too (the owner's, 2026-12-01: a smooth ball had not
            // nearly enough to it).
            _core.MaterialOverride = Rough(TurretRough);
            _shell.MaterialOverride = Rough(TurretRough);
        }
        _flame = new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(FlameLength, FlameHeight) }, MaterialOverride = _flameLook, Visible = kind is Kind.Fireball or Kind.Blaze or Kind.Flame or Kind.HandFire };
        _flameLook.SetShaderParameter(SeedUniform, _random.RandfRange(0, 100));
        // A rinka's ring is thicker than the eye door's (the owner's, 2026-12-01); Mother Brain's is a thin hoop.
        _ring.Mesh = kind switch
        {
            Kind.Ring => new TorusMesh { InnerRadius = 3.3f, OuterRadius = 6.1f, Rings = 32, RingSegments = 12 },
            Kind.BlueRing => new TorusMesh { InnerRadius = 4.7f, OuterRadius = 5.6f, Rings = 48, RingSegments = 10 },
            _ => new TorusMesh { InnerRadius = 4, OuterRadius = 5.6f, Rings = 32, RingSegments = 12 },
        };
        _glint.Mesh = new TorusMesh { InnerRadius = 5.05f, OuterRadius = 5.25f, Rings = 48, RingSegments = 6 };
        _glint.Visible = false;
        // A torus lies flat; stood up, it faces the camera.
        _ring.Rotation = new Vector3(Mathf.Pi / 2, 0, 0);
        _ring.AddChild(_glint);
        _root.AddChild(_halo);
        _root.AddChild(_flame);
        _root.AddChild(_ring);
        _root.AddChild(_shell);
        _root.AddChild(_core);
        (_iris.Visible, _pupil.Visible) = (false, false);
        _root.AddChild(_iris);
        _root.AddChild(_pupil);
        scene.AddChild(_root);
        AirLight.ShowIn(_light);
        lights.AddChild(_light);
    }

    /// <summary>Shows nothing.</summary>
    public void Hide()
    {
        _root.Visible = false;
        _light.Enabled = false;
    }

    /// <summary>
    /// Shows it at <paramref name="middle"/> (<paramref name="at"/> in the scene) as its picture
    /// <paramref name="picture"/>, shown as <paramref name="shown"/>, has it, its colours as <paramref name="shownAs"/>
    /// shows them now (a frozen enemy's, or one flashing from a hit), <paramref name="delta"/> seconds on, flying
    /// the way <paramref name="going"/> points in the room (none while it stands); its light given at <paramref
    /// name="given"/> of its strength, the share every light is (<see cref="Engine.World.WorldLight.Given"/>, #4673).
    /// </summary>
    public void Show(Vector2 middle, Vector3 at, string picture, Texture2D shown, Func<Color, Color> shownAs, float delta, Vector2 going, float given)
    {
        ArgumentNullException.ThrowIfNull(shownAs);
        _age += delta;
        Colours pictured = _kind == Kind.HandFire ? HandFireColours : ColoursOf(shown);
        Colours colours = _kind == Kind.HandFire ? pictured : new Colours(shownAs(pictured.Hot), shownAs(pictured.Mid), shownAs(pictured.Deep));
        float flicker = _random.RandfRange(0.85f, 1.15f);
        _root.Visible = true;
        _root.Position = at;
        float light = _kind switch
        {
            Kind.Fireball => ShowFireball(colours, flicker, new Vector2(picture.Contains("_left_", StringComparison.Ordinal) ? -1 : 1, 0), 1, FireballShape),
            Kind.EnergyBall => ShowEnergyBall(picture, colours),
            // Ridley's fireball flies any way; standing, its tail hangs behind it as it last flew.
            Kind.Blaze => ShowFireball(colours, flicker, going == Vector2.Zero ? _lastGoing : _lastGoing = going.Normalized(), 1, FireballShape),
            // A flame burns upward: its round head below, its tip above, as large as its picture is tall.
            Kind.Flame => ShowFireball(colours, flicker, Vector2.Down, Math.Clamp(ExtentOf(shown).Y / FlameStands, 0.2f, 1.4f), FlameShape),
            Kind.Orb => ShowOrb(picture, shown, colours, flicker),
            Kind.Ring => ShowRing(shown, colours, recoloured: colours != pictured, flicker),
            Kind.BlueRing => ShowBlueRing(shown, colours, flicker),
            Kind.HandFire => ShowHandFire(picture, shown, colours, flicker),
            _ => ShowEnergy(picture, shown, colours),
        };
        _light.Enabled = true;
        _light.GlobalPosition = middle;
        _light.Color = colours.Mid;
        _light.Energy = 2.0f * light * flicker * given;
        // A cannon's orb lights the chamber about it far and wide; Mother Brain's ring more widely as it grows; a spit,
        // the room just about it.
        _light.TextureScale = _kind switch
        {
            Kind.Orb => 1.2f,
            Kind.BlueRing => 0.2f + ExtentOf(shown).X / 60f,
            _ => 0.3f,
        };
    }

    /// <summary>Takes it out of the scene and the room.</summary>
    public void Free()
    {
        _root.QueueFree();
        _light.QueueFree();
    }

    /// <summary>The way it last flew, for one that stands: its tail hangs behind it as it was.</summary>
    private Vector2 _lastGoing = Vector2.Right;

    /// <summary>How tall a flame of Phantoon's stands at its full size, in game pixels: its picture burning brightest, 16 by 32.</summary>
    private const float FlameStands = 32;

    /// <summary>
    /// The make of a fireball at its full size, in game pixels: how far ahead of its picture's middle its head lies, its
    /// core's radius and its shell's, how wide its halo is, its eye's iris and pupil (their radii, and where the pupil
    /// lies from the iris's middle, across and up), and how its tail of flame is stretched along it and across it.
    /// </summary>
    private sealed record Shape(float HeadAhead, float Core, float Shell, float Halo, float Iris, float Pupil, Vector2 PupilAt, float TailAlong, float TailAcross);

    /// <summary>The Fune's and Ridley's fireballs, and the hand's.</summary>
    private static readonly Shape FireballShape = new(2.5f, 3f, 4.4f, 18, 1.9f, 0.7f, new Vector2(-0.7f, 0.7f), 1, 1);

    /// <summary>
    /// A flame of Phantoon's, as its burning picture is drawn on the cartridge (#4682): its head the picture's ball, 16
    /// across, its middle 8 below the picture's; its eye the dark middle of the picture's ring, 4 across inside the ring's
    /// 8, the ring itself the bright head about it, and its glint, 2 across, 2 left of the eye's middle and 1 above; its
    /// tips at the picture's top, 24 above the ball's middle. Its core keeps the fireball's share of its shell, and its
    /// halo grows with its shell.
    /// </summary>
    private static readonly Shape FlameShape = new(8, 8 * 3f / 4.4f, 8, 18 * 8 / 4.4f, 2, 1, new Vector2(-2, 1),
        24 / (FlameLength - FlameHead), 16 / FlameHeight);

    /// <summary>
    /// The fireball: its core and shell at its head, its tail of flame behind it, away from the way it goes
    /// (<paramref name="going"/>, in the room, down the screen positive), all of it <paramref name="size"/> times its full
    /// size; how bright its light is.
    /// </summary>
    private float ShowFireball(Colours colours, float flicker, Vector2 going, float size, Shape shape)
    {
        // In the scene up is positive: the room's way down is the scene's way down.
        var way = new Vector3(going.X, -going.Y, 0);
        Vector3 head = way * shape.HeadAhead * size + new Vector3(0, 0, 2);
        _core.Visible = true;
        _core.Mesh = Sphere(shape.Core * size);
        _core.Position = head;
        Paint(_core, Shown(colours.Hot, CoreShows));
        _shell.Visible = true;
        _shell.Mesh = Sphere(shape.Shell * flicker * size);
        _shell.Position = head;
        Tint(_shell, colours.Mid with { A = ShellShows });
        _ring.Visible = false;
        _halo.Scale = new Vector3(shape.Halo * size, shape.Halo * size, 1);
        Tint(_halo, colours.Mid with { A = HaloShows });
        // A flame of Phantoon's looks out of its head: its iris before its core, its pupil before its iris.
        bool eyed = _kind == Kind.Flame;
        (_iris.Visible, _pupil.Visible) = (eyed, eyed);
        if (eyed)
        {
            _iris.Mesh = Sphere(shape.Iris * size);
            _iris.Position = head + new Vector3(0, 0, (shape.Shell - shape.Iris / 2) * size);
            Paint(_iris, Shown(colours.Deep, IrisShows));
            _pupil.Mesh = Sphere(shape.Pupil * size);
            _pupil.Position = head + new Vector3(shape.PupilAt.X * size, shape.PupilAt.Y * size, (shape.Shell + shape.Iris / 2) * size);
            Paint(_pupil, Shown(Colors.White, CoreShows));
        }
        // Its round head about the ball, its tip behind it: the flame drawn along its length the way it streams back,
        // turned to the way it flies, so the head is always the ball's side.
        _flame.Visible = true;
        _flame.Position = head - way * (FlameLength / 2 - FlameHead) * shape.TailAlong * size + new Vector3(0, 0, -3);
        _flame.Rotation = new Vector3(0, 0, Mathf.Atan2(-way.Y, -way.X));
        _flame.Scale = new Vector3(shape.TailAlong * size, shape.TailAcross * size, 1);
        _flameLook.SetShaderParameter(HotUniform, colours.Hot);
        _flameLook.SetShaderParameter(MidUniform, colours.Mid);
        _flameLook.SetShaderParameter(DeepUniform, colours.Deep);
        return 1;
    }

    /// <summary>
    /// A shot of Draygon's wall cannons: an orb as large as its picture, white at its heart in a shell of its green,
    /// pulsing; or, while it gathers, a mote of light where each of its picture's sparks lies. How bright its light is.
    /// </summary>
    private float ShowOrb(string picture, Texture2D shown, Colours colours, float flicker)
    {
        _flame.Visible = false;
        _ring.Visible = false;
        float pulse = 1 + 0.1f * Mathf.Sin(_age * 22);
        if (Path.GetFileNameWithoutExtension(picture).Contains("_sparks_", StringComparison.Ordinal))
        {
            _core.Visible = false;
            _shell.Visible = false;
            IReadOnlyList<Vector2> sparks = SparksOf(shown);
            for (int i = 0; i < _motes.Count || i < sparks.Count; i++)
            {
                if (i >= _motes.Count)
                {
                    MeshInstance3D made = Solid();
                    made.Mesh = Sphere(0.9f);
                    _root.AddChild(made);
                    _motes.Add(made);
                }

                _motes[i].Visible = i < sparks.Count;
                if (i < sparks.Count)
                {
                    _motes[i].Position = new Vector3(sparks[i].X, -sparks[i].Y, 3);
                    Paint(_motes[i], Shown(colours.Hot, CoreShows * flicker));
                }
            }

            _halo.Scale = new Vector3(8, 8, 1);
            Tint(_halo, colours.Mid with { A = HaloShows * 0.4f });
            return 0.35f;
        }

        foreach (MeshInstance3D mote in _motes)
            mote.Visible = false;
        float radius = Math.Max(1f, ExtentOf(shown).X / 2);
        _core.Visible = true;
        _core.Mesh = Sphere(radius * 0.7f);
        _core.Position = Vector3.Zero;
        _core.Scale = new Vector3(pulse, pulse, pulse);
        // A cannon's orb blazes: its heart at full, its shell and halo twice as strong as a spit's, and it lights the
        // room strongly (the owner's, 2026-12-01: far too dim, and lighting nothing).
        Paint(_core, Colors.White.Lerp(colours.Hot, 0.25f));
        _shell.Visible = true;
        _shell.Mesh = Sphere(radius * flicker);
        _shell.Position = Vector3.Zero;
        _shell.Scale = new Vector3(pulse, pulse, pulse);
        Tint(_shell, colours.Mid.Lightened(0.35f) with { A = ShellShows * 3 });
        _halo.Scale = new Vector3(radius * 6, radius * 6, 1);
        Tint(_halo, colours.Mid with { A = HaloShows * 2 });
        return 2.5f;
    }

    /// <summary>The motes of light of a cannon's gathering sparks, made as many are needed and kept.</summary>
    private readonly List<MeshInstance3D> _motes = [];

    /// <summary>A rinka: a ring of fire as large as its picture, turning slowly, glowing in its picture's colours. How bright its light is.</summary>
    private static readonly Color RinkaYellow = new(1f, 0.85f, 0.2f);

    private float ShowRing(Texture2D shown, Colours colours, bool recoloured, float flicker)
    {
        _flame.Visible = false;
        _core.Visible = false;
        _shell.Visible = false;
        float size = ExtentOf(shown).X / RingAcross;
        _ring.Visible = true;
        _ring.Scale = new Vector3(size, size, size);
        _ring.Rotation = new Vector3(Mathf.Pi / 2 + 0.35f * Mathf.Sin(_age * 2.1f), 0.35f * Mathf.Cos(_age * 1.7f), 0);
        // Yellower than its picture's own fire (the owner's, 2026-12-01), but in the colours it is shown in while they
        // are changed, frozen or flashing from a hit (#4710).
        Tint(_ring, Shown(recoloured ? colours.Mid : colours.Mid.Lerp(RinkaYellow, 0.6f), flicker) with { A = 0.9f });
        // A ring and nothing in its middle: no soft glow over it, which filled the hole (the owner's: a "cheerio").
        _halo.Scale = Vector3.Zero;
        return 0.8f;
    }

    /// <summary>
    /// Mother Brain's blue ring: a thin hoop as large as its picture, white-hot along its middle, its edge boiling,
    /// tilting as it flies and shimmering, nothing in its middle. How bright its light is.
    /// </summary>
    private float ShowBlueRing(Texture2D shown, Colours colours, float flicker)
    {
        _flame.Visible = false;
        _core.Visible = false;
        _shell.Visible = false;
        float size = ExtentOf(shown).X / RingAcross;
        _ring.Visible = true;
        _ring.Scale = new Vector3(size, size, size);
        _ring.Rotation = new Vector3(Mathf.Pi / 2 + 0.45f * Mathf.Sin(_age * 3.1f), 0.3f * Mathf.Cos(_age * 2.3f), _age * 0.8f);
        Tint(_ring, Shown(colours.Mid, 0.75f * flicker) with { A = 0.85f });
        _glint.Visible = true;
        Tint(_glint, Shown(colours.Hot.Lerp(Colors.White, 0.6f), 0.7f * flicker) with { A = 0.9f });
        // A hoop and nothing in its middle: no soft glow over it to fill the hole.
        _halo.Scale = Vector3.Zero;
        return 0.6f + 0.04f * ExtentOf(shown).X;
    }

    /// <summary>The colours of the hand's fire, whatever its picture's: a white-yellow heart, a fierce red, a deep red at its edge.</summary>
    private static readonly Colours HandFireColours = new(new Color(1f, 0.93f, 0.55f), new Color(1f, 0.2f, 0.03f), new Color(0.5f, 0.02f, 0f));

    /// <summary>How rough the hand fire's heart is, in game pixels: less than its shell (<see cref="TurretRough"/>).</summary>
    private const float HandFireHeartRough = 2f;

    /// <summary>How wide a piece of the hand's fire stands at its own size (<see cref="ShowFireball"/>'s), in game pixels.</summary>
    private const float HandFireAcross = 9f;

    /// <summary>
    /// A piece of the beam from Mother Brain's hand: a ball of boiling red fire about a white-yellow heart, flames licking
    /// up from it, as large as its picture and as hot as its picture's stage (small and red as it is laid, white as it
    /// flares). How bright its light is.
    /// </summary>
    private float ShowHandFire(string picture, Texture2D shown, Colours colours, float flicker)
    {
        string stage = Path.GetFileNameWithoutExtension(picture);
        float heat = stage switch
        {
            "projectile_mother_brain_hand_beam_orb_small" => 0.45f,
            "projectile_mother_brain_hand_beam_orb_red" => 0.6f,
            "projectile_mother_brain_hand_beam_orb_red_yellow_core" => 0.75f,
            "projectile_mother_brain_hand_beam_orb_orange" => 0.85f,
            "projectile_mother_brain_hand_beam_orb_yellow" => 0.95f,
            "projectile_mother_brain_hand_beam_orb_white_core" => 1.05f,
            "projectile_mother_brain_hand_beam_orb_white" => 1.2f,
            _ => throw new InvalidOperationException($"The hand's fire shows a picture of no stage it is built for: \"{picture}\"."),
        };
        float size = Math.Max(0.5f, ExtentOf(shown).X / HandFireAcross);
        // Its flames rise from it: the ball below, their tips above.
        ShowFireball(colours, flicker, Vector2.Down, size, FireballShape);
        _core.Position = Vector3.Zero;
        _shell.Position = Vector3.Zero;
        _flame.Position = new Vector3(0, (FlameLength / 2 - FlameHead) * size * 0.6f, -3);
        _flame.Scale = new Vector3(size * 0.6f, size * 0.8f, 1);
        Paint(_core, Shown(colours.Hot.Lerp(Colors.White, Math.Max(0, heat - 0.8f)), Math.Min(1f, CoreShows * (0.6f + heat))));
        Tint(_shell, Shown(colours.Mid, 0.6f + 0.5f * heat) with { A = ShellShows * 2.2f });
        _halo.Scale = new Vector3(16 * size, 16 * size, 1);
        Tint(_halo, colours.Mid with { A = HaloShows * (0.8f + 0.6f * heat) });
        return 0.8f * heat;
    }

    /// <summary>
    /// Energy to be picked up: its orb white at its heart in a shell of its magenta, and the ring of light it throws off,
    /// each as its picture's stage has it, all as large as its picture. How bright its light is.
    /// </summary>
    private float ShowEnergy(string picture, Texture2D shown, Colours colours)
    {
        string name = Path.GetFileNameWithoutExtension(picture);
        (float core, float shell, float ring, float strength) = name.EndsWith("_bright", StringComparison.Ordinal) ? (0.55f, 0.85f, 0f, 1f)
            : name.EndsWith("_ringed", StringComparison.Ordinal) ? (0.35f, 0.55f, 0.85f, 0.75f)
            : name.EndsWith("_dark", StringComparison.Ordinal) ? (0.25f, 0.4f, 1f, 0.45f)
            : name.EndsWith("_scattered", StringComparison.Ordinal) ? (0.15f, 0.3f, 1.15f, 0.3f)
            : throw new InvalidOperationException($"The energy shows a picture of no stage it is built for: \"{picture}\".");
        _flame.Visible = false;
        float radius = Math.Max(2f, ExtentOf(shown).X / 2);
        float pulse = 1 + 0.06f * Mathf.Sin(_age * 9);
        _core.Visible = true;
        _core.Mesh = Sphere(radius * core * pulse);
        _core.Position = Vector3.Zero;
        Paint(_core, Shown(colours.Hot.Lerp(Colors.White, 0.5f), CoreShows * (0.6f + 0.4f * strength)));
        _shell.Visible = true;
        _shell.Mesh = Sphere(radius * shell * pulse);
        _shell.Position = Vector3.Zero;
        Tint(_shell, colours.Mid with { A = ShellShows * (0.5f + 0.5f * strength) });
        _ring.Visible = ring > 0;
        float across = radius * 2 * ring / RingAcross;
        _ring.Scale = new Vector3(across, across, across);
        _ring.Rotation = new Vector3(Mathf.Pi / 2, 0, 0);
        Tint(_ring, colours.Mid with { A = 0.5f * strength });
        _halo.Scale = new Vector3(radius * 5, radius * 5, 1);
        Tint(_halo, colours.Mid with { A = HaloShows * strength });
        return 0.6f * strength;
    }

    /// <summary>How wide the ring's torus stands at its own size, in game pixels: its outer radius twice.</summary>
    private const float RingAcross = 11.2f;

    /// <summary>For each picture, how far across and down its drawn pixels reach, found once.</summary>
    private static readonly PerPicture<Vector2> Extents = new();

    /// <summary>For each picture, where its drawn pixels lie from its middle, found once: a cannon's gathering sparks.</summary>
    private static readonly PerPicture<Vector2[]> Sparks = new();

    /// <summary>How far across and down a picture's drawn pixels reach.</summary>
    private static Vector2 ExtentOf(Texture2D picture)
    {
        if (Extents.TryGetValue(picture, out Vector2 known))
            return known;
        Vector2[] drawn = DrawnOf(picture);
        if (drawn.Length == 0)
            throw new InvalidOperationException("A spit's picture shows nothing to take its size from.");
        float left = drawn.Min(at => at.X), right = drawn.Max(at => at.X), top = drawn.Min(at => at.Y), bottom = drawn.Max(at => at.Y);
        return Extents[picture] = new Vector2(right - left + 1, bottom - top + 1);
    }

    /// <summary>Where a picture's drawn pixels lie from its middle: a cannon's sparks.</summary>
    private static IReadOnlyList<Vector2> SparksOf(Texture2D picture)
    {
        if (!Sparks.TryGetValue(picture, out Vector2[]? known))
            Sparks[picture] = known = DrawnOf(picture);
        return known;
    }

    /// <summary>Each drawn pixel of a picture, its middle, from the picture's middle.</summary>
    private static Vector2[] DrawnOf(Texture2D picture)
    {
        Texture2D own = picture is CanvasTexture { DiffuseTexture: { } diffuse } ? diffuse : picture;
        Image image = ContentLibrary.ImageOf(own);
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        byte[] data = image.GetData();
        int width = image.GetWidth(), height = image.GetHeight();
        var drawn = new List<Vector2>();
        for (int i = 0; i < data.Length; i += 4)
        {
            if (data[i + 3] >= 128)
                drawn.Add(new Vector2((i / 4) % width + 0.5f - width / 2f, (i / 4) / width + 0.5f - height / 2f));
        }

        return [.. drawn];
    }

    /// <summary>The eye door's spit: its ring tightening and filling into a ball as its picture goes; how bright its light is.</summary>
    private float ShowEnergyBall(string picture, Colours colours)
    {
        _flame.Visible = false;
        string stage = Path.GetFileNameWithoutExtension(picture);
        (float ring, float ringStrength, float core, float shell, float light) = stage switch
        {
            "projectile_eye_door_ball_ring_faint" => (1.15f, 0.45f, 0f, 0f, 0.35f),
            "projectile_eye_door_ball_ring" => (1f, 0.9f, 0f, 0f, 0.6f),
            "projectile_eye_door_ball_ring_cored" => (0.95f, 0.9f, 2.4f, 0f, 0.8f),
            "projectile_eye_door_ball_whole" => (0f, 0f, 3.6f, 5f, 1f),
            _ => throw new InvalidOperationException($"The eye door's spit shows a picture of no stage it is built for: \"{picture}\"."),
        };
        float pulse = 1 + 0.08f * Mathf.Sin(_age * 18);
        _ring.Visible = ring > 0;
        _ring.Scale = new Vector3(ring, ring, ring);
        Tint(_ring, colours.Mid with { A = ringStrength * 0.6f });
        _core.Visible = core > 0;
        if (core > 0)
        {
            _core.Mesh = Sphere(core);
            _core.Scale = new Vector3(pulse, pulse, pulse);
            _core.Position = Vector3.Zero;
            Paint(_core, Shown(colours.Hot, CoreShows));
        }

        _shell.Visible = shell > 0;
        if (shell > 0)
        {
            _shell.Mesh = Sphere(shell);
            _shell.Scale = new Vector3(pulse, pulse, pulse);
            _shell.Position = Vector3.Zero;
            Tint(_shell, colours.Mid with { A = ShellShows });
        }

        _halo.Scale = new Vector3(10 + 8 * light, 10 + 8 * light, 1);
        Tint(_halo, colours.Mid with { A = HaloShows * (0.5f + 0.5f * light) });
        return light;
    }

    /// <summary>How rough the eye door's spit's orb and ring are, in game pixels (a shot's full, and half of it), and a cannon's orb.</summary>
    private const float OrbRough = 3f, RingRough = 1.5f, TurretRough = 5f;

    /// <summary>A rough glow (<see cref="EffectNoise.RoughGlow"/>) as rough as <paramref name="pixels"/>.</summary>
    private ShaderMaterial Rough(float pixels)
    {
        var look = new ShaderMaterial { Shader = EffectNoise.RoughGlow };
        look.SetShaderParameter(RoughPxUniform, pixels);
        look.SetShaderParameter(DriftUniform, _random.RandfRange(0, 100));
        return look;
    }

    /// <summary>The spheres it is made of, made once for each size and kept.</summary>
    private static readonly Dictionary<float, SphereMesh> Spheres = [];

    private static SphereMesh Sphere(float radius)
    {
        radius = MathF.Round(radius * 10) / 10;
        if (!Spheres.TryGetValue(radius, out SphereMesh? sphere))
            Spheres[radius] = sphere = new SphereMesh { Radius = radius, Height = radius * 2, RadialSegments = 20, Rings = 10 };
        return sphere;
    }

    /// <summary>A piece that shines in its own colour.</summary>
    private static MeshInstance3D Solid() => new()
    {
        MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
    };

    /// <summary>A see-through piece, added on.</summary>
    private static MeshInstance3D Glowing() => new()
    {
        MaterialOverride = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
        },
    };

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

    /// <summary>A colour at so much of its strength.</summary>
    private static Color Shown(Color colour, float by) => new(colour.R * by, colour.G * by, colour.B * by);

    private static void Paint(MeshInstance3D piece, Color colour) => Tint(piece, colour);

    /// <summary>Gives a piece its colour: a rough glow's by its setting, any other's as its albedo.</summary>
    private static void Tint(MeshInstance3D piece, Color colour)
    {
        if (piece.MaterialOverride is ShaderMaterial rough)
            rough.SetShaderParameter(ColourUniform, colour);
        else
            ((StandardMaterial3D)piece.MaterialOverride).AlbedoColor = colour;
    }

    /// <summary>A picture's colours, worked out once.</summary>
    private static Colours ColoursOf(Texture2D picture)
    {
        if (Known.TryGetValue(picture, out Colours? known))
            return known;
        Texture2D own = picture is CanvasTexture { DiffuseTexture: { } diffuse } ? diffuse : picture;
        Image image = ContentLibrary.ImageOf(own);
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        byte[] data = image.GetData();
        var pixels = new List<Color>();
        for (int i = 0; i < data.Length; i += 4)
        {
            if (data[i + 3] >= 128)
                pixels.Add(Color.Color8(data[i], data[i + 1], data[i + 2]));
        }

        if (pixels.Count == 0)
            throw new InvalidOperationException("A spit's picture shows nothing to take its colours from.");
        // Brightest and darkest by all their light together: by value alone a full blue ties with near white.
        return Known[picture] = new Colours(pixels.MaxBy(c => c.R + c.G + c.B), pixels.MaxBy(c => c.S * c.V), pixels.MinBy(c => c.R + c.G + c.B));
    }
}
