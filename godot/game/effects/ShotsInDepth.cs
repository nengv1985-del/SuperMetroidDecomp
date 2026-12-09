using Engine.Content;
using Engine.Actors;
using Engine.Actors.Components;
using Engine.Core;
using Engine.Shared;
using Engine.World;
using Godot;

namespace Game.Effects;

/// <summary>
/// Samus's beam shots and her charge drawn in three dimensions (the experiment of #3999). A scene of its own, drawn at
/// the window's size and added onto the room at the depth of what is launched, holds each of her beam shots modelled
/// from its picture (<see cref="ShotModel"/>): smooth forms (spheres, stars of cones, cylinders, tori, bars of energy
/// with a bolt over them, a bullet trailing a jet of flame) as large as the picture's pieces and lying as they lie,
/// coloured from the picture. It stands where the shot's picture stands and turns as the picture is
/// mirrored, and casts the picture's most coloured colour into the room as a light. The blasts her weapons leave (each
/// beam's burst, the missiles' and the bomb's explosions, a shot's spark on what it cannot hurt) are drawn
/// as designed effects of their own (<see cref="BlastInDepth"/>), wherever they burn, each lighting the room as it flares and fades. While she charges, the flare at
/// her cannon is built from its own pictures too (<see cref="FlareInDepth"/>). Her grapple beam is a bundle of thin
/// crackling strands of lightning from her cannon to the line's end, in the line's colour, over everything of the room as the line is drawn, a knot of
/// light at its end and lights along it, and the charge flare's starburst at her cannon in the line's colour, the burst
/// it leaves from; and a space pirate's eye beam is one too, laid across its picture's length in its
/// colour, flickering as its picture goes bright and dim, the flare at the pirate's eye before it a knot of light alone
/// (<see cref="BoltInDepth"/>). What an enemy spits in flight is built in a scene of its own behind all the room's
/// things, so it comes out of its spitter's mouth (<see cref="SpitInDepth"/>: a Fune's or a Namihe's fireball, an eye
/// door's spit), its bursts blasts. The shots', the flare's, the line's, the beams' and the
/// spits' own pictures are made clear, not
/// hidden, so everything of play goes on reading them as before. With effects in depth switched off
/// (<see cref="Look.InDepth"/>) none of it is drawn and every one of those pictures shows as it is, from the next
/// frame. Presentation alone: nothing of play reads it.
/// </summary>
public partial class ShotsInDepth : Node2D
{
    /// <summary>One shot in the scene: its picture made solid, and its light in the room.</summary>
    private sealed class Solid
    {
        public required MeshInstance3D Body { get; init; }
        public required PointLight2D Light { get; init; }
        public bool Seen { get; set; }

        /// <summary>The rainbow laid over a hyper shot's body, made the first time it is one.</summary>
        public StandardMaterial3D? Rainbow { get; set; }
    }

    /// <summary>How far round the rainbow a hyper shot's colour moves each second, in turns.</summary>
    private const float RainbowTurns = 3f;

    /// <summary>A picture's 3D body, its own colour for its light (its most coloured pixel's), and how far it reaches from its middle.</summary>
    private sealed record Made(ShotModel.Form Form, Color Colour, float Reach);

    private static readonly HitKind Beam = new("beam");
    /// <summary>
    /// Each shot picture's body, by the picture's path: worked out once a session. Kept by the picture's texture, it was
    /// worked out again in every room, the texture let go of with the room before (a missile's first flight in a room
    /// held its frame 15 to 30 ms); a shot's pictures are few.
    /// </summary>
    private static readonly Dictionary<string, Made> Solids = new(StringComparer.Ordinal);

    /// <summary>The Samus whose shots and charge these are.</summary>
    internal Samus? Of { get; set; }

    /// <summary>
    /// A 3D scene of its own covering the display, a unit to a game pixel, drawn at the window's size and added onto the
    /// room at one depth: one for the shots, among what is launched, and one for the blasts, over everything of the room.
    /// </summary>
    private sealed class Layer
    {
        public SubViewport Scene { get; } = new()
        {
            Name = "Scene", OwnWorld3D = true, TransparentBg = false, Msaa3D = Viewport.Msaa.Msaa4X, Size = new Vector2I(2, 2),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };

        public Camera3D Camera { get; } = new()
        {
            Name = "Camera", Projection = Camera3D.ProjectionType.Orthogonal, Near = 1, Far = 400,
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black,
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White, AmbientLightEnergy = 0.75f,
            },
        };

        public Sprite2D Shown { get; } = new() { Name = "Shown", Centered = false, ZAsRelative = false, ZIndex = RoomDepth.Launched };

        public Layer(Node owner, string name)
        {
            (Scene.Name, Shown.Name) = (name + "Scene", name + "Shown");
            Scene.AddChild(Camera);

            // A light from above and to the left, so each form shows its roundness.
            Scene.AddChild(new DirectionalLight3D { Name = "Key", Rotation = new Vector3(Mathf.DegToRad(-40), Mathf.DegToRad(-35), 0), LightEnergy = 0.6f });
            owner.AddChild(Scene);
            Shown.Texture = Scene.GetTexture();
            Shown.Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add, LightMode = CanvasItemMaterial.LightModeEnum.Unshaded };
            owner.AddChild(Shown);
        }

        /// <summary>Covers <paramref name="shown"/>, the display in the room, drawn at the window's size.</summary>
        public void Cover(Room room, PixelRect shown, Vector2I window)
        {
            if (Scene.Size != window)
                Scene.Size = window;
            Shown.Visible = true;
            // What is drawn gives off its own light: the world's dark does not dim it.
            Shown.SelfModulate = room.Session.Light.Shining;
            Shown.GlobalPosition = room.ToGlobal(new Vector2(shown.Left, shown.Top));
            Shown.Scale = new Vector2((float)shown.Width / window.X, (float)shown.Height / window.Y);
            // The scene is the room's, a unit to a pixel, its Y turned up; the camera looks at the part on the display, so
            // what is thrown into the scene stays where it is in the room as the display moves (#4509).
            Camera.Size = shown.Height;
            Camera.Position = new Vector3(shown.Left + shown.Width / 2f, -(shown.Top + shown.Height / 2f), 100);
        }
    }

    /// <summary>
    /// How far from the display, in pixels, a spark is built (<see cref="SparkInDepth"/>): the furthest anything of it
    /// reaches, its light (128 pixels across its picture's middle, at 0.55) and the sparks it throws (falling 260 pixels a
    /// second each second for their 0.75 seconds, 73 pixels), five tiles.
    /// </summary>
    private const int SparkReach = 80;

    private readonly Layer _shotsLayer;
    private readonly Layer _blastsLayer;
    private readonly Layer _spitsLayer;

    /// <summary>
    /// For each depth an enemy or a pickup drawn in the scene stands at, a scene drawn at that depth, made the first
    /// time one stands there: a rinka in front of the room's tiles, as its picture is, over the pipe it comes out of.
    /// </summary>
    private readonly Dictionary<int, Layer> _standingLayers = [];
    private readonly Dictionary<ulong, Solid> _shots = [];

    /// <summary>A blast burning in the scene, and its light in the room.</summary>
    private sealed class Burning
    {
        public required BlastInDepth Blast { get; init; }
        public required PointLight2D Light { get; init; }
        public bool Seen { get; set; }
    }

    private readonly Dictionary<ulong, Burning> _blasts = [];

    /// <summary>A space pirate's eye beam in the scene, and its light in the room.</summary>
    private sealed class Zapping
    {
        public required BoltInDepth Bolt { get; init; }
        public required PointLight2D Light { get; init; }
        public bool Seen { get; set; }
    }

    private readonly Dictionary<ulong, Zapping> _beams = [];

    /// <summary>What an enemy spits, in the scene (<see cref="SpitInDepth"/>), and where in the room it stood last.</summary>
    private sealed class Spitting
    {
        public required SpitInDepth Spit { get; init; }
        public bool Seen { get; set; }
        public Vector2? Last { get; set; }
    }

    private readonly Dictionary<ulong, Spitting> _spits = [];

    /// <summary>A Wrecked Ship spark, in the scene (<see cref="SparkInDepth"/>).</summary>
    private sealed class Sparking
    {
        public required SparkInDepth Spark { get; init; }
        public bool Seen { get; set; }
    }

    private readonly Dictionary<ulong, Sparking> _sparks = [];

    /// <summary>For each picture, how far across its drawn pixels reach from its middle, worked out once.</summary>
    private static readonly PerPicture<float> HalfWidths = new();

    /// <summary>Her grapple beam's bolt, the burst at her cannon it leaves from, and its lights, made the first time it is shown.</summary>
    private BoltInDepth? _grappleBolt;
    private FlareInDepth? _grappleBurst;
    private readonly List<PointLight2D> _grappleLights = [];
    private static readonly PerPicture<Color> Coloured = new();
    private FlareInDepth? _flare;

    public ShotsInDepth()
    {
        _shotsLayer = new Layer(this, "Shots");
        // A blast is drawn over every tile of the room, the tiles drawn in front of what stands in it as well (a door's
        // shell, the near side of a pipe): it bursts where the shot meets them. What lies in front of the room lies in
        // front of it, as the cartridge draws such things over its bursts.
        _blastsLayer = new Layer(this, "Blasts");
        _blastsLayer.Shown.ZIndex = RoomDepth.Blasts;
        // What an enemy spits lies behind all the room's things, as launched things that they are drawn over: a
        // fireball comes out of its spitter's mouth, not over its face.
        _spitsLayer = new Layer(this, "Spits");
        _spitsLayer.Shown.ZIndex = RoomDepth.BehindAllThings;
    }

    /// <summary>A blast of every kind, made as the scene of blasts is and freed once drawn (<see cref="BlastInDepth.WarmUp"/>).</summary>
    private List<BlastInDepth>? _warming;

    /// <summary>How many frames the blasts made ready have been drawn.</summary>
    private int _warmed;

    /// <inheritdoc/>
    public override void _Ready()
    {
        _shotsLayer.Camera.Current = true;
        _blastsLayer.Camera.Current = true;
        _warming = BlastInDepth.WarmUp(_blastsLayer.Scene);
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        // The blasts made ready are drawn in the middle of the scene of blasts, which shows nothing of them, and freed
        // once they have been drawn twice.
        if (_warming is { } warming)
        {
            if (++_warmed > 2)
            {
                foreach (BlastInDepth blast in warming)
                    blast.Free();
                _warming = null;
                _blastsLayer.Shown.Modulate = Colors.White;
            }
            else
            {
                Vector3 middle = _blastsLayer.Camera.Position with { Z = 0 };
                foreach (BlastInDepth blast in warming)
                    blast.Show(middle, (float)delta);
                _blastsLayer.Shown.Modulate = new Color(1, 1, 1, 0);
            }
        }

        if (Of is not { } samus || samus.GetParent() is not Room room)
        {
            _shotsLayer.Shown.Visible = false;
            _blastsLayer.Shown.Visible = false;
            _spitsLayer.Shown.Visible = false;
            foreach (Layer standing in _standingLayers.Values)
                standing.Shown.Visible = false;
            return;
        }

        if (!room.Session.Light.Shows(Look.InDepth))
        {
            ShowPictures(samus, room);
            return;
        }

        // Each scene covers the display, a unit to a pixel of the game, drawn at the window's size.
        PixelRect shown = room.Session.Shown.RectOf(room.Session.Camera);
        // Every light the effects throw is given at the share every light is (#4673); what is drawn of them stands in
        // for the cartridge's pictures, and shows whatever it.
        float given = room.Session.Light.Given;
        Vector2I window = GamePicture.PixelsAround(this);
        _shotsLayer.Cover(room, shown, window);
        _blastsLayer.Cover(room, shown, window);
        _spitsLayer.Cover(room, shown, window);
        foreach (Layer standing in _standingLayers.Values)
            standing.Cover(room, shown, window);

        // The scene drawn at the depth a thing stands at, made and laid over the display the first time.
        Layer StandingAt(int depth)
        {
            if (!_standingLayers.TryGetValue(depth, out Layer? layer))
            {
                _standingLayers[depth] = layer = new Layer(this, $"Standing{depth}");
                layer.Shown.ZIndex = depth;
                layer.Cover(room, shown, window);
            }

            return layer;
        }

        Vector3 InScene(Vector2 global)
        {
            Vector2 inRoom = room.ToLocal(global);
            return new Vector3(inRoom.X, -inRoom.Y, 0);
        }

        foreach (Solid solid in _shots.Values)
            solid.Seen = false;
        foreach (Zapping zapping in _beams.Values)
            zapping.Seen = false;
        foreach (Spitting spitting in _spits.Values)
            spitting.Seen = false;
        foreach (Projectile shot in ChildrenOf<Projectile>(room))
        {
            if (Showing(shot) is not { } visual)
                continue;
            if (IsBeamShotInDepth(shot, visual, samus))
                Show(shot, visual);
            else if (IsPirateBeam(visual.Picture))
                Zap(shot, visual);
            else if (shot is Enemies.DraygonCannonShot { IsLetLoose: false })
                // A wall cannon's shot gathering in its cannon shows nothing: no electricity shows on a turret until it
                // is broken (#4275).
                visual.Modulate = new Color(1, 1, 1, 0);
            else if (!BlastInDepth.IsBlast(visual.Picture, room.Content) && SpitInDepth.Of(visual.Picture) is { } spat)
                Spit(shot, visual, spat, _spitsLayer);
        }

        // An enemy that is itself something spat in flight, as a rinka is, and the energy enemies leave to be picked up:
        // built as what they show.
        foreach (Node2D thing in ChildrenOf<Node2D>(room).Where(thing => thing is Enemy or Pickup))
        {
            if (Showing(thing) is { } visual && SpitInDepth.Of(visual.Picture) is { } spat)
                Spit(thing, visual, spat, StandingAt(visual.ZAsRelative ? thing.ZIndex + visual.ZIndex : visual.ZIndex));
        }

        foreach ((ulong gone, Spitting kept) in _spits)
        {
            if (kept.Seen)
                continue;
            kept.Spit.Free();
            _spits.Remove(gone);
        }

        // The Wrecked Ship's sparks, the ones they drip and the trails those leave: built as what they show, at the depth
        // each stands at. Only those near enough to the display for anything of them to reach into it are: one further
        // off is let go, as one gone is, and built again as it comes near. The awakened Wrecked Ship's main shaft built
        // every spark on its walls and every spark they dripped, the whole shaft over, each frame (#4590).
        foreach (Sparking sparking in _sparks.Values)
            sparking.Seen = false;
        Rect2 near = new Rect2(shown.Left, shown.Top, shown.Width, shown.Height).Grow(SparkReach);
        foreach (Node2D thing in ChildrenOf<Node2D>(room).Where(thing => thing is Enemy or Projectile or Effect))
        {
            if (!near.HasPoint(room.ToLocal(thing.GlobalPosition)))
                continue;
            if (ChildrenOf<ActorVisual>(thing).FirstOrDefault() is { } visual && SparkInDepth.Of(visual.Picture) is { } sparked)
                Spark(thing, visual, sparked, StandingAt(visual.ZAsRelative ? thing.ZIndex + visual.ZIndex : visual.ZIndex));
        }

        foreach ((ulong gone, Sparking kept) in _sparks)
        {
            if (kept.Seen)
                continue;
            kept.Spark.Free();
            _sparks.Remove(gone);
        }

        foreach ((ulong gone, Zapping kept) in _beams)
        {
            if (kept.Seen)
                continue;
            kept.Bolt.Free();
            kept.Light.QueueFree();
            _beams.Remove(gone);
        }

        ShowGrapple();

        // The blasts her weapons leave (each beam's burst, the missiles', the bomb's, a shot's on what it cannot hurt) are
        // each a designed effect of their own, lighting the room as they burn.
        foreach (Burning burning in _blasts.Values)
            burning.Seen = false;
        foreach (Node2D thing in ChildrenOf<Node2D>(room))
        {
            // An enemy's death plays on its remains, which then leave its drop; an effect, a shot's burst, plays on its own.
            if (thing is not (Effect or Projectile or Remains) || Showing(thing) is not { ShownPicture: { } picture } visual
                || !BlastInDepth.IsBlast(visual.Picture, room.Content)
                || (thing is Remains remains && Crumbling(room, remains)))
                continue;
            visual.Modulate = new Color(1, 1, 1, 0);
            ulong id = thing.GetInstanceId();
            if (!_blasts.TryGetValue(id, out Burning? burning))
            {
                if (BlastInDepth.Begin(_blastsLayer.Scene, visual.Picture, MostColoured(picture), room.Content) is not { } begun)
                    continue;


                _blasts[id] = burning = new Burning { Blast = begun, Light = MakeLight() };
            }

            burning.Seen = true;
            Vector2 middle = visual.ToGlobal(visual.ShownMiddle);
            burning.Blast.Show(InScene(middle), (float)delta);
            burning.Light.Enabled = burning.Blast.Brightness > 0.02f;
            burning.Light.GlobalPosition = middle;
            burning.Light.Color = burning.Blast.Colour;
            burning.Light.Energy = 3.6f * burning.Blast.Brightness * given;
            burning.Light.TextureScale = 0.35f + burning.Blast.Reach / 28f;
        }

        foreach ((ulong gone, Burning kept) in _blasts)
        {
            if (kept.Seen)
                continue;
            kept.Blast.Free();
            kept.Light.QueueFree();
            _blasts.Remove(gone);
        }

        foreach ((ulong gone, Solid kept) in _shots)
        {
            if (kept.Seen)
                continue;
            kept.Body.QueueFree();
            kept.Light.QueueFree();
            _shots.Remove(gone);
        }

        (_flare ??= new FlareInDepth(_shotsLayer.Scene, this)).Show(samus, InScene, given);

        // A pirate's eye beam: a bolt across its picture's length, or the knot of its flare alone, and its light.
        void Zap(Node2D thing, ActorVisual visual)
        {
            visual.Modulate = new Color(1, 1, 1, 0);
            ulong id = thing.GetInstanceId();
            if (!_beams.TryGetValue(id, out Zapping? zapping))
                _beams[id] = zapping = new Zapping { Bolt = new BoltInDepth(_shotsLayer.Scene, BoltInDepth.Zigzag), Light = MakeLight() };
            zapping.Seen = true;
            if (visual.ShownPicture is not { } picture)
            {
                zapping.Bolt.Hide();
                zapping.Light.Enabled = false;
                return;
            }

            string name = System.IO.Path.GetFileNameWithoutExtension(visual.Picture);
            float half = HalfWidthOf(picture);
            Color colour = MostColoured(picture);
            float strength = name.EndsWith("_dim", StringComparison.Ordinal) ? 0.55f : 1f;
            Vector2 middle = visual.ToGlobal(visual.ShownMiddle);
            Vector3 at = InScene(middle);
            if (name.Contains("_flare_", StringComparison.Ordinal))
                zapping.Bolt.Show(at, at, 0, colour, strength, half * 2.6f, (float)delta);
            else
                zapping.Bolt.Show(at - new Vector3(half, 0, 0), at + new Vector3(half, 0, 0), 5, colour, strength, 0, (float)delta);
            zapping.Light.Enabled = true;
            zapping.Light.GlobalPosition = middle;
            zapping.Light.Color = colour;
            zapping.Light.Energy = 2.2f * strength * given;
            zapping.Light.TextureScale = 0.3f + half / 40f;
        }

        // What an enemy spits, its picture made clear, built in the scene in flight.
        void Spit(Node2D thing, ActorVisual visual, SpitInDepth.Kind kind, Layer layer)
        {
            visual.Modulate = new Color(1, 1, 1, 0);
            ulong id = thing.GetInstanceId();
            if (!_spits.TryGetValue(id, out Spitting? spitting))
                _spits[id] = spitting = new Spitting { Spit = new SpitInDepth(layer.Scene, this, kind) };
            spitting.Seen = true;
            // Hidden, as a killed rinka waiting to form again is (#4705), it shows nothing.
            if (visual.ShownPicture is not { } picture || !visual.IsVisibleInTree())
            {
                spitting.Spit.Hide();
                return;
            }

            Vector2 middle = visual.ToGlobal(visual.ShownMiddle);
            // The way it flies, in the room, from where it stood last: none while it stands.
            Vector2 inRoom = room.ToLocal(middle);
            Vector2 going = spitting.Last is { } last ? inRoom - last : Vector2.Zero;
            spitting.Last = inRoom;
            // Its colours as they are shown now, frozen or flashing from a hit (#4710); a spit's pictures are of one region.
            spitting.Spit.Show(middle, InScene(middle), visual.Picture, picture, colour => visual.ShownAs(colour, 0), (float)delta, going, given);
        }

        // A Wrecked Ship spark, its picture made clear, built in the scene: its knot, arcs and sparks while its picture
        // shows, its sparks burning out between.
        void Spark(Node2D thing, ActorVisual visual, SparkInDepth.Kind kind, Layer layer)
        {
            visual.Modulate = new Color(1, 1, 1, 0);
            ulong id = thing.GetInstanceId();
            if (!_sparks.TryGetValue(id, out Sparking? sparking))
                _sparks[id] = sparking = new Sparking { Spark = new SparkInDepth(layer.Scene, this, kind) };
            sparking.Seen = true;
            if (visual.ShownPicture is not { } picture || !visual.IsVisibleInTree())
            {
                sparking.Spark.Hide();
                return;
            }

            Vector2 middle = visual.ToGlobal(visual.ShownMiddle);
            sparking.Spark.Show(middle, InScene(middle), visual.Picture, MostColoured(picture), (float)delta, given);
        }

        // Her grapple beam: a bolt from her cannon to the line's end, its pictures made clear, and lights along it.
        void ShowGrapple()
        {
            if (samus.Grapple is not { } grapple)
                return;
            Texture2D? linkPicture = null;
            foreach (ActorVisual part in ChildrenOf<ActorVisual>(grapple))
            {
                part.Modulate = new Color(1, 1, 1, 0);
                linkPicture ??= part.Visible ? part.ShownPicture : null;
            }

            if (grapple.ShownLine is not { } line || linkPicture is null)
            {
                _grappleBolt?.Hide();
                _grappleBurst?.Hide();
                foreach (PointLight2D light in _grappleLights)
                    light.Enabled = false;
                return;
            }

            Vector2 from = room.ToGlobal(new Vector2(line.From.X.Whole, line.From.Y.Whole));
            Vector2 to = room.ToGlobal(new Vector2(line.To.X.Whole, line.To.Y.Whole));
            Color colour = MostColoured(linkPicture);
            (_grappleBolt ??= new BoltInDepth(_blastsLayer.Scene, BoltInDepth.Crackling)).Show(InScene(from), InScene(to), 1.3f, colour, 1f, 8, (float)delta);
            // The burst at her cannon it leaves from: the charge flare's starburst, in the beam's colour.
            (_grappleBurst ??= new FlareInDepth(_blastsLayer.Scene, this)).ShowBurst(from, InScene(from), colour, given);
            while (_grappleLights.Count < 3)
                _grappleLights.Add(MakeLight());
            for (int i = 0; i < _grappleLights.Count; i++)
            {
                PointLight2D light = _grappleLights[i];
                light.Enabled = true;
                light.GlobalPosition = from.Lerp(to, (i + 1) / 3f);
                light.Color = colour;
                light.Energy = 1.6f * given;
                light.TextureScale = 0.45f;
            }
        }

        // A shot's or a blast's picture made clear, and its 3D body and its light in its place.
        void Show(Node2D thing, ActorVisual visual)
        {
            visual.Modulate = new Color(1, 1, 1, 0);
            ulong id = thing.GetInstanceId();
            if (!_shots.TryGetValue(id, out Solid? solid))
                _shots[id] = solid = MakeSolid();
            solid.Seen = true;
            if (visual.ShownPicture is not { } picture)
            {
                solid.Body.Visible = false;
                solid.Light.Enabled = false;
                return;
            }

            Made made = SolidOf(room.Content.Named(visual.Picture), picture);
            Vector2 middle = visual.ToGlobal(visual.ShownMiddle);
            solid.Body.Visible = true;
            ShotModel.Dress(solid.Body, made.Form);
            solid.Body.Position = InScene(middle);
            solid.Body.Scale = new Vector3(visual.ShownMirrored ? -1 : 1, 1, 1);
            solid.Light.Enabled = true;
            solid.Light.Energy = ShotStrength * given;
            solid.Light.GlobalPosition = middle;
            solid.Light.Color = made.Colour;
            // A hyper shot cycles through the rainbow, as the cartridge's does: its body washed in the colour and its
            // light that colour (the owner's, 2026-12-01).
            if (thing is Projectile { Settings.Timeline: { } timeline } && timeline.Contains("/hyper_", StringComparison.Ordinal))
            {
                Color hue = Color.FromHsv(Time.GetTicksMsec() / 1000f * RainbowTurns % 1f, 0.85f, 1f);
                solid.Rainbow ??= new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BlendMode = BaseMaterial3D.BlendModeEnum.Mul,
                };
                solid.Rainbow.AlbedoColor = hue;
                solid.Body.MaterialOverlay = solid.Rainbow;
                solid.Light.Color = hue;
            }
            else
            {
                solid.Body.MaterialOverlay = null;
            }

            // A ball of energy lights the room about it, as far again as it is large and more, and shows in the air.
            solid.Light.TextureScale = 0.45f + made.Reach / 50f;
        }
    }


    /// <summary>
    /// Whether <paramref name="shot"/>, shown by <paramref name="visual"/>, is one of her beam shots, which are drawn in
    /// depth: known by their pictures, since a shinespark's echoes hit as a beam does and repeat her body's picture. A VAR
    /// Beam shot is not: it is black with white highlights (<see cref="VarBeamLook"/>, #4624), which a scene added onto the
    /// room cannot show, so its picture shows as it is, in that look.
    /// </summary>
    private static bool IsBeamShotInDepth(Projectile shot, ActorVisual visual, Samus samus) =>
        ReferenceEquals(shot.Launcher, samus) && shot.Hit.Kinds.Contains(Beam) && visual.Picture.StartsWith("samus/shots/", StringComparison.Ordinal)
        && shot.GetNodeOrNull<VarBeamLook>("Look") is null;

    /// <summary>
    /// Effects in depth switched off: nothing of them drawn or lit, and every picture they would be drawn in place of
    /// shown as it is: her beam shots, the blasts, the pirates' eye beams, what enemies spit, her grapple beam and the
    /// flare at her cannon; each giving off light as its effect would (<see cref="InPlaceGlow"/>, #4633 to #4637).
    /// </summary>
    private void ShowPictures(Samus samus, Room room)
    {
        _shotsLayer.Shown.Visible = false;
        _blastsLayer.Shown.Visible = false;
        _spitsLayer.Shown.Visible = false;
        foreach (Layer standing in _standingLayers.Values)
            standing.Shown.Visible = false;
        foreach (Solid solid in _shots.Values)
        {
            solid.Body.QueueFree();
            solid.Light.QueueFree();
        }

        foreach (Burning burning in _blasts.Values)
        {
            burning.Blast.Free();
            burning.Light.QueueFree();
        }

        foreach (Zapping zapping in _beams.Values)
        {
            zapping.Bolt.Free();
            zapping.Light.QueueFree();
        }

        foreach (Spitting spitting in _spits.Values)
            spitting.Spit.Free();
        _shots.Clear();
        _blasts.Clear();
        _beams.Clear();
        _spits.Clear();
        foreach (Sparking sparking in _sparks.Values)
            sparking.Spark.Free();
        _sparks.Clear();
        _grappleBolt?.Hide();
        _grappleBurst?.Hide();
        foreach (PointLight2D light in _grappleLights)
            light.Enabled = false;
        _flare?.Hide();

        foreach (Node2D thing in ChildrenOf<Node2D>(room))
        {
            if (thing is not (Effect or Projectile or Remains or Enemy or Pickup) || Showing(thing) is not { } visual)
                continue;
            bool drawnInDepth = (thing is not (Enemy or Pickup) && BlastInDepth.IsBlast(visual.Picture, room.Content)) || IsPirateBeam(visual.Picture) || SpitInDepth.Of(visual.Picture) is not null
                || SparkInDepth.Of(visual.Picture) is not null
                || (thing is Projectile shot && IsBeamShotInDepth(shot, visual, samus));
            if (drawnInDepth)
            {
                visual.Modulate = Colors.White;
                InPlaceGlow.Give(visual);
            }
        }

        if (samus.Grapple is { } grapple)
        {
            foreach (ActorVisual part in ChildrenOf<ActorVisual>(grapple))
            {
                part.Modulate = Colors.White;
                InPlaceGlow.Give(part);
            }
        }

        if (samus.Flare is { } flare)
        {
            foreach (ActorVisual part in ChildrenOf<ActorVisual>(flare))
            {
                part.Modulate = Colors.White;
                InPlaceGlow.Give(part);
            }
        }
    }

    /// <summary>
    /// The visual of <paramref name="thing"/> while it shows a picture: none before its first, as an effect just made,
    /// whose picture is not yet named.
    /// </summary>
    /// <summary>Whether the death of an enemy a power bomb killed is crumbling to dust (DustCrumble), and is not seen.</summary>
    private static bool Crumbling(Room room, Remains remains)
    {
        foreach (DustCrumble crumble in ChildrenOf<DustCrumble>(room))
        {
            if (crumble.Hides(remains))
                return true;
        }

        return false;
    }

    private static ActorVisual? Showing(Node thing) =>
        ChildrenOf<ActorVisual>(thing).FirstOrDefault() is { ShownPicture: not null } visual ? visual : null;

    /// <summary>
    /// The children of <paramref name="parent"/> of a kind, in its order, read a child at a time: taken whole, as Godot
    /// hands them, they were a new array each time, several times a frame, for the collector to finalize (#4326).
    /// </summary>
    private static IEnumerable<T> ChildrenOf<T>(Node parent)
        where T : Node
    {
        for (int i = 0; i < parent.GetChildCount(); i++)
        {
            if (parent.GetChild(i) is T child)
                yield return child;
        }
    }

    /// <summary>Whether a picture is a space pirate's eye beam's (its flare's too): in a pirate's folder of its laser.</summary>
    private static bool IsPirateBeam(string picture) =>
        picture.Contains("_pirate_", StringComparison.Ordinal)
        && (picture.Contains("/laser_left/", StringComparison.Ordinal) || picture.Contains("/laser_right/", StringComparison.Ordinal));

    /// <summary>How far across a picture's drawn pixels reach from its middle, worked out once: an eye beam's half length.</summary>
    private static float HalfWidthOf(Texture2D picture)
    {
        if (HalfWidths.TryGetValue(picture, out float known))
            return known;
        Texture2D own = picture is CanvasTexture { DiffuseTexture: { } diffuse } ? diffuse : picture;
        Image image = ContentLibrary.ImageOf(own);
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        int width = image.GetWidth(), height = image.GetHeight(), left = width, right = -1;
        byte[] data = image.GetData();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (data[(y * width + x) * 4 + 3] < 128)
                    continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
            }
        }

        return HalfWidths[picture] = right < left ? 0 : (right - left + 1) / 2f;
    }

    /// <summary>How strongly a shot's light falls, at the usual darkness.</summary>
    private const float ShotStrength = 3.2f;

    /// <summary>A light in the room for a shot or a blast, showing in the air too.</summary>
    private PointLight2D MakeLight()
    {
        var light = new PointLight2D
        {
            Texture = LightPictures.Round, Height = 40, Energy = ShotStrength, ShadowEnabled = true, ShadowFilter = Light2D.ShadowFilterEnum.Pcf5, ShadowItemCullMask = 1 | BlocksLight.Mask,
        };
        AirLight.ShowIn(light);
        AddChild(light);
        return light;
    }

    /// <summary>A picture's most coloured pixel's colour, worked out once: a blast's colour, which its first picture shows.</summary>
    private static Color MostColoured(Texture2D picture)
    {
        if (Coloured.TryGetValue(picture, out Color known))
            return known;
        Texture2D own = picture is CanvasTexture { DiffuseTexture: { } diffuse } ? diffuse : picture;
        Image image = ContentLibrary.ImageOf(own);
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        Color coloured = Colors.White;
        float most = -1;
        for (int y = 0; y < image.GetHeight(); y++)
        {
            for (int x = 0; x < image.GetWidth(); x++)
            {
                Color colour = image.GetPixel(x, y);
                if (colour.A >= 0.5f && colour.S * colour.V > most)
                    (most, coloured) = (colour.S * colour.V, colour);
            }
        }

        return Coloured[picture] = coloured;
    }

    private Solid MakeSolid()
    {
        var body = new MeshInstance3D();
        _shotsLayer.Scene.AddChild(body);
        return new Solid { Body = body, Light = MakeLight() };
    }

    /// <summary>
    /// A picture's 3D body, worked out once (<see cref="ShotModel"/>); its most coloured pixel's colour for its light;
    /// and how far its pixels reach from its middle.
    /// </summary>
    private static Made SolidOf(string path, Texture2D picture)
    {
        if (Solids.TryGetValue(path, out Made? known))
            return known;
        Texture2D own = picture is CanvasTexture { DiffuseTexture: { } diffuse } ? diffuse : picture;
        Image image = ContentLibrary.ImageOf(own);
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        int width = image.GetWidth(), height = image.GetHeight();
        byte[] data = image.GetData();
        Color coloured = Colors.White;
        float mostColoured = -1, reach = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                if (data[i + 3] < 128)
                    continue;
                Color colour = Color.Color8(data[i], data[i + 1], data[i + 2]);
                if (colour.S * colour.V > mostColoured)
                    (mostColoured, coloured) = (colour.S * colour.V, colour);
                reach = Math.Max(reach, new Vector2(x + 0.5f - width / 2f, y + 0.5f - height / 2f).Length());
            }
        }

        return Solids[path] = new Made(ShotModel.Build(image), coloured, reach);
    }
}
