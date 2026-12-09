using Engine.Collision;
using Engine.Content;
using Engine.Shared;
using Godot;

namespace Engine.Actors.Components;

/// <summary>
/// A thing whose surface gives off light (the experiment of #3999): its picture, as its visual shows it now, drawn
/// again over itself unlit and added on, at the picture's own depth and with the world's dark undone for it, so its
/// surface shines whatever the dark (only what its emission map shows, where the picture has one beside it: a door's
/// cap, not the band behind it), over the part drawn in front of the room's things too; and a light cast
/// from all of it, shaped as the picture spread out and softened, in the picture's own colour, that shows in the room's
/// air about it too. It follows its visual from picture to picture and
/// goes dark while the visual shows nothing, or while its thing is dark (<see cref="IDarkened"/>). No other light
/// falls on the picture. Presentation alone: nothing of play
/// reads it.
/// </summary>
public partial class SurfaceEmission : Node2D
{
    /// <summary>
    /// Its looks' uniforms, each named once: a name given as text is made a new name each time it is set, an
    /// object the collector must finalize.
    /// </summary>
    private static readonly StringName FollowedUniform = "followed";
    private static readonly StringName FollowedBrightestUniform = "followed_brightest";
    private static readonly StringName FollowsUniform = "follows";
    private static readonly StringName GlowUniform = "glow";
    private static readonly StringName HasRegionsUniform = "has_regions";
    private static readonly StringName PicturedUniform = "pictured";
    private static readonly StringName PicturedRegionUniform = "pictured_region";
    private static readonly StringName RegionsUniform = "regions";
    private static readonly StringName ShiningUniform = "shining";
    private static readonly StringName ShownUniform = "shown";
    private static readonly StringName WholeUniform = "whole";
    private static readonly StringName MasksUniform = "masks";
    private static readonly StringName[] MaskUniforms = ["mask_0", "mask_1", "mask_2", "mask_3"];

    /// <summary>The visual whose picture gives off light.</summary>
    [Export]
    public NodePath Visual { get; set; } = "../Visual";

    /// <summary>How strongly the picture glows on itself.</summary>
    [Export]
    public float Glow { get; set; } = 0.9f;

    /// <summary>How strongly its light falls on what is around it; none for a surface that shines and lights nothing about it (a space pirate's eyes).</summary>
    [Export]
    public float Strength { get; set; } = 2.6f;

    /// <summary>
    /// Whether only what its pictures' emission maps show glows, so that a picture without one gives off nothing: a
    /// door's cap, whose open look is its metal band alone. Otherwise a picture without one glows all over.
    /// </summary>
    [Export]
    public bool GlowsByMap { get; set; }

    /// <summary>
    /// The map of its pictures it glows by (<see cref="ContentLibrary.LoadMapOf"/>): their emission maps unless it names
    /// another, as a jet ripper's eye, which shines by a map of its own beside its flame's and lights nothing.
    /// </summary>
    [Export]
    public string Map { get; set; } = ContentLibrary.EmissionMap;

    /// <summary>
    /// The colliders of its thing that its light does not pass, each stopping it as a closed door stops light
    /// (<see cref="BlocksLight"/>, on <see cref="BlocksLight.OwnGlowMask"/>) while it is enabled, and no other light: Spore
    /// Spawn's shells, above and below the lights in his mouth, which throw theirs out between them (#4401).
    /// </summary>
    [Export]
    public Godot.Collections.Array<NodePath> BlockedBy { get; set; } = [];

    /// <summary>
    /// Whether its maps hold its pictures' own colours as they are pictured, each to shine in the colour its visual
    /// shows it as now, its changes of colours applied (read by the picture's map of regions where it has one): a
    /// gunship's band of lights, pictured black and pulsing red as its glow turns, shines in the red it shows. Each shade
    /// is shown as it is pictured, the world's dark undone for it, so a surface of several shades (the gunship's visor)
    /// keeps the lines drawn across it and one pictured dimmer in one look (a power bomb's pulse) stays dimmer. Its light
    /// takes the brightest of them, and is as strong as that is bright.
    /// </summary>
    [Export]
    public bool FollowsColours { get; set; }

    /// <summary>
    /// Whether, glowing over all of its picture, it shines past the picture's own colours, as a glow over part of one
    /// does: a fireball, a blast of fire, which blaze. Otherwise a picture glowing all over shows its own colours, its
    /// shading kept (a blue viola's face).
    /// </summary>
    [Export]
    public bool ShinesPast { get; set; }

    /// <summary>
    /// Whether, glowing over part of its picture, its light falls on the rest of the picture too, as on the room about
    /// it: a power-up's orb, whose shell would otherwise show darker than the wall its core lights (#4400). Otherwise
    /// the rest of the picture takes no glow's light, as its own, thrown from its middle, fell hardest on it.
    /// </summary>
    [Export]
    public bool LightsOwnPicture { get; set; }

    /// <summary>
    /// The hue, in degrees, its glow ramps up with, where it follows its visual's colours; none (below 0) for a glow
    /// always as strong as it is. With one, it glows as much as its colours are shown in that hue, colourfully: the
    /// Golden Torizo's whole body, nothing while he is a grey statue and more as he turns gold (the owner's,
    /// 2026-12-01).
    /// </summary>
    [Export]
    public float RampsWithHue { get; set; } = -1;

    /// <summary>
    /// The name of the colours its visual must be showing for it to glow, as they are shown under it; empty for a glow
    /// that needs none. A ninja pirate's whole body glows only while its dive-kick flashes it gold (#4244).
    /// </summary>
    [Export]
    public string GlowsWithColours { get; set; } = "";

    /// <summary>
    /// Whether it gives off nothing while its enemy shows frozen (<see cref="Enemy.ShowsFrozenLook"/>): a Metroid's
    /// shell, which stays its own green over the frozen blue of the body seen through it, and whose green shine hid that
    /// blue; and its brain's own glow, which shone red over the blue, another glow following its colours shining then
    /// (#4614).
    /// </summary>
    [Export]
    public bool DarkWhileFrozen { get; set; }

    /// <summary>
    /// Whether it gives off nothing while another glow of its visual lights the room from the picture shown now
    /// (<see cref="LightsRoomFrom"/>): the glow of a picture drawn in place of an effect in depth, which shines all
    /// over only where no glow of the thing's own lights it. A blast left by an effect, whose glow goes by maps that its
    /// pictures have none of, took the room's dark in its place, a missile's burst in Ceres a dull grey.
    /// </summary>
    public bool GivesWay { get; set; }

    /// <summary>Whether it lights the room from <paramref name="visual"/>'s picture shown now, as far as its maps tell: one by maps only while that picture has one.</summary>
    private bool LightsRoomFrom(ActorVisual visual) => !_faint && Strength > 0 && (!GlowsByMap || visual.ShownMap(Map) is not null);

    /// <summary>Whether a glow of <paramref name="visual"/>'s besides it, one that does not give way, lights the room from the picture shown now.</summary>
    private bool OtherLightsRoom(ActorVisual visual)
    {
        Node parent = GetParent();
        for (int i = 0; i < parent.GetChildCount(); i++)
        {
            if (parent.GetChild(i) is SurfaceEmission { GivesWay: false } other && other != this && other._of == visual && other.LightsRoomFrom(visual))
                return true;
        }

        return false;
    }

    /// <summary>
    /// How strongly an item's faint glow shines (<see cref="AddFaintTo"/>): the red Waver's (#4336), which the owner
    /// found "the perfect balance of visible and subtle" (2026-12-03, #4395), as items glow (#4403).
    /// </summary>
    public const float PickupGlow = 0.35f;

    /// <summary>
    /// How strongly a creature's faint glow shines (<see cref="AddFaintTo"/>), an enemy's and what it launches: 30% less
    /// than an item's (the owner's, 2026-12-03, #4395: "dim the general enemy emission by 30%"), and 30% less again (the
    /// owner's, 2026-12-04, #4466: "lower the emit by 30%"), and 20% less again, the glows set for particular parts as
    /// they are (the owner's, 2026-12-05, #4559: "lower the global enemy brightness by another 20%. Only the global emit
    /// though, not the specifically targeted areas with their own emit").
    /// </summary>
    public const float CreatureGlow = PickupGlow * 0.7f * 0.7f * 0.8f;

    /// <summary>The most other glows of its visual a faint glow leaves their pixels to.</summary>
    private const int MostMasks = 4;

    /// <summary>
    /// Whether it is a thing's faint glow (<see cref="AddFaintTo"/>): all of its picture glows faintly in its own
    /// colours, lighting nothing, but for the pixels its visual's other glows show now, which it leaves as they are; and
    /// the picture still takes the room's lights.
    /// </summary>
    private bool _faint;

    /// <summary>
    /// Gives <paramref name="visual"/> a faint glow (#4395, #4403), as strong as <paramref name="glow"/> (<see
    /// cref="CreatureGlow"/> or <see cref="PickupGlow"/>): a subtle glow over every pixel of its pictures that
    /// no other glow of it shows, in their own colours, lighting nothing, under which the room's lights still fall on it,
    /// so a creature, an enemy or an item lying in the dark can be made out. It stands beside the visual.
    /// </summary>
    /// <exception cref="InvalidOperationException">The visual stands under nothing.</exception>
    public static void AddFaintTo(ActorVisual visual, float glow)
    {
        ArgumentNullException.ThrowIfNull(visual);
        Node parent = visual.GetParent() ?? throw new InvalidOperationException($"The visual \"{visual.Name}\" stands under nothing to glow beside.");
        parent.AddChild(new SurfaceEmission { Name = $"{visual.Name}Faint", Visual = $"../{visual.Name}", Glow = glow, Strength = 0, _faint = true });
    }

    /// <summary>How far from <see cref="RampsWithHue"/> a colour's hue may lie to count, in degrees.</summary>
    private const float RampHueReach = 30;

    /// <summary>How colourful, in its ramp's hue, its colours must be shown for it to glow fully: their mean saturation.</summary>
    private const float RampFullAt = 0.5f;

    /// <summary>
    /// How fully it glows by its ramp now (<see cref="RampsWithHue"/>): the mean, over the colours of <paramref name="map"/>
    /// as <paramref name="visual"/> shows them, of each one's saturation where its hue lies within reach of the ramp's,
    /// against <see cref="RampFullAt"/>; fully where it ramps with none.
    /// </summary>
    private float RampShare(ActorVisual visual, Texture2D map, Texture2D picture)
    {
        if (RampsWithHue < 0)
            return 1;
        Texture2D? regions = picture is CanvasTexture { SpecularTexture: { } held } ? held : null;
        (Color Colour, int Region)[] colours = FollowedIn(map, regions);
        if (colours.Length == 0)
            return 0;
        float sum = 0;
        float pictured = 0;
        foreach ((Color colour, int region) in colours)
        {
            Color now = visual.ShownAs(colour, region);
            if (InRampHue(now))
                sum += now.S;
            if (InRampHue(colour))
                pictured += colour.S;
        }

        // Full once its colours are shown as colourfully as its pictures draw them in the hue, where they draw them so (a
        // gold pirate's pale gold), or no less than half so (the Golden Torizo, pictured a grey statue).
        float full = pictured > 0 ? Math.Min(pictured / colours.Length, RampFullAt) : RampFullAt;
        return Math.Clamp(sum / colours.Length / full, 0, 1);
    }

    /// <summary>Whether a colour's hue lies within reach of the one its glow ramps with (<see cref="RampsWithHue"/>).</summary>
    private bool InRampHue(Color colour)
    {
        float apart = Math.Abs(colour.H * 360 - RampsWithHue);
        return Math.Min(apart, 360 - apart) <= RampHueReach;
    }

    /// <summary>The most colours a map that follows its visual's colours may hold.</summary>
    private const int MostFollowed = 32;

    /// <summary>For each map, the colours in it with the region each lies in, found once.</summary>
    private static readonly PerPicture<(Color Colour, int Region)[]> Followed = new();

    private ActorVisual? _of;

    /// <summary>
    /// How the glow is added: as much of each pixel's own colour as the glow asks, but no more than brings a full colour
    /// to full over what the world's dark leaves of it, every pixel of every picture by the same share, so each colour
    /// shines at its own hue, the picture keeps its shading and its design (a blue viola's face, which each pixel brought
    /// to full on its own washed flat), and every picture of a thing shines alike (a fire chain's links, each picture
    /// raised by its own brightest, shone in two shades); drawn back up by the world's shining, as the world's dark is
    /// laid over it as over everything.
    /// </summary>
    private const string GlowCode = """
        shader_type canvas_item;
        render_mode blend_add, unshaded;
        uniform float glow = 0.9;
        uniform float shining = 1.0;
        uniform bool follows = false;
        uniform bool whole = false;
        uniform int followed = 0;
        uniform vec3 pictured[32];
        uniform int pictured_region[32];
        uniform vec3 shown[32];
        uniform bool has_regions = false;
        uniform float followed_brightest = 1.0;
        uniform sampler2D regions : filter_nearest;
        // A faint glow leaves the pixels its visual's other glows show to them: their maps, laid over the picture.
        uniform int masks = 0;
        uniform sampler2D mask_0 : filter_nearest;
        uniform sampler2D mask_1 : filter_nearest;
        uniform sampler2D mask_2 : filter_nearest;
        uniform sampler2D mask_3 : filter_nearest;
        void fragment() {
            if ((masks > 0 && texture(mask_0, UV).a > 0.0) || (masks > 1 && texture(mask_1, UV).a > 0.0)
                || (masks > 2 && texture(mask_2, UV).a > 0.0) || (masks > 3 && texture(mask_3, UV).a > 0.0)) {
                discard;
            }
            vec4 seen = texture(TEXTURE, UV);
            // Every pixel raised by as much as brings a full colour to full: a picture's shading and its own brightness
            // against its others' are kept; for a surface that follows its colours, each shade as pictured.
            float strongest = 1.0;
            if (follows) {
                int region = has_regions ? int(round((1.0 - texture(regions, UV).r) * 255.0)) : 0;
                for (int i = 0; i < followed; i++) {
                    if (distance(seen.rgb, pictured[i]) < 0.004 && pictured_region[i] == region) {
                        seen.rgb = shown[i];
                        break;
                    }
                }
                // Each shade is shown as it is pictured, the world's dark undone for it, its brightness against the
                // others kept: the lines drawn across a surface (the gunship's visor's) stay as they are drawn, and a
                // surface pictured dimmer in one look than another (a power bomb's pulse) stays so.
                strongest = 1.0;
            }
            float added = strongest > 0.0 ? clamp(1.0 / strongest - 1.0 / shining, 0.0, glow) : 0.0;
            // The glow itself is not darkened by the world's dark: what is added on is what shows. Over a surface that
            // follows its colours, or a picture that glows all over, the dark leaves 1 / shining of each shade, so this
            // much more brings each back to its own colour as pictured (the gunship's visor's lines, and a blue viola's
            // face, measured in the game: drawn back up by the shining too, every shade clipped flat). A part that
            // glows on a picture lit by the room (an eye, a flame) shines past its own colour, drawn back up.
            COLOR = vec4(seen.rgb * added * (follows || whole ? 1.0 : shining), seen.a);
        }
        """;

    /// <summary>The glow's shader, compiled once.</summary>
    private static readonly Shader GlowShader = new() { Code = GlowCode };

    /// <summary>
    /// Hands its shader the colours of <paramref name="map"/> as <paramref name="visual"/> shows them now, read by the
    /// map of regions of <paramref name="picture"/> where it has one; the colour of its light, the brightest of them at
    /// full, and its strength, as strong as that is bright.
    /// </summary>
    /// <exception cref="InvalidOperationException">The map holds more colours than the glow can follow.</exception>
    private (Color Colour, float Strength) Follow(ActorVisual visual, Texture2D map, Texture2D picture)
    {
        Texture2D? regions = picture is CanvasTexture { SpecularTexture: { } held } ? held : null;
        (Color Colour, int Region)[] colours = FollowedIn(map, regions);
        Array.Clear(_pictured);
        Array.Clear(_picturedRegions);
        Array.Clear(_shown);
        Color brightest = Colors.Black;
        for (int i = 0; i < colours.Length; i++)
        {
            Color now = visual.ShownAs(colours[i].Colour, colours[i].Region);
            _pictured[i] = new Vector3(colours[i].Colour.R, colours[i].Colour.G, colours[i].Colour.B);
            _picturedRegions[i] = colours[i].Region;
            _shown[i] = new Vector3(now.R, now.G, now.B);
            if (Math.Max(now.R, Math.Max(now.G, now.B)) > Math.Max(brightest.R, Math.Max(brightest.G, brightest.B)))
                brightest = now;
        }

        _look.SetShaderParameter(FollowsUniform, true);
        _look.SetShaderParameter(FollowedUniform, colours.Length);
        _look.SetShaderParameter(PicturedUniform, _pictured);
        _look.SetShaderParameter(PicturedRegionUniform, _picturedRegions);
        _look.SetShaderParameter(ShownUniform, _shown);
        _look.SetShaderParameter(HasRegionsUniform, regions is not null);
        if (regions is not null)
            _look.SetShaderParameter(RegionsUniform, regions);
        float level = Math.Max(brightest.R, Math.Max(brightest.G, brightest.B));
        _look.SetShaderParameter(FollowedBrightestUniform, level);
        return level > 0 ? (new Color(brightest.R / level, brightest.G / level, brightest.B / level), Strength * level) : (Colors.Black, 0);
    }

    /// <summary>The colours of <paramref name="map"/>, each with the region it lies in by <paramref name="regions"/> (all in the first without one), found once a map.</summary>
    private static (Color Colour, int Region)[] FollowedIn(Texture2D map, Texture2D? regions)
    {
        if (Followed.TryGetValue(map, out (Color, int)[]? known))
            return known;
        Image image = ContentLibrary.ImageOf(map);
        image.Convert(Image.Format.Rgba8);
        Image? regionImage = regions is null ? null : ContentLibrary.ImageOf(regions);
        regionImage?.Convert(Image.Format.Rgba8);
        // Read whole, each pixel's bytes, not a pixel at a time across to Godot: a region is its map's red counted down
        // from 255.
        byte[] pixels = image.GetData();
        byte[]? regionPixels = regionImage?.GetData();
        var found = new HashSet<(Color, int)>();
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] == 0)
                continue;
            int region = regionPixels is null ? 0 : 255 - regionPixels[i];
            found.Add((Color.Color8(pixels[i], pixels[i + 1], pixels[i + 2]), region));
        }

        if (found.Count > MostFollowed)
            throw new InvalidOperationException($"A glow's map holds {found.Count} colours to follow; it follows {MostFollowed} at most.");
        return Followed[map] = [.. found];
    }

    /// <summary>Its own glow's settings.</summary>
    private readonly ShaderMaterial _look = new() { Shader = GlowShader };

    /// <summary>Its light, one for each picture it is shaped as (<see cref="World.LightPerPicture"/>).</summary>
    private World.LightPerPicture? _lights;

    private World.LightPerPicture Lights => _lights ??= new World.LightPerPicture(this, World.GlowLight.Make);

    /// <summary>
    /// The colours it hands its shader to follow (<see cref="Follow"/>), each as its map holds it, the region it is read
    /// in and as it is shown now: kept and filled again each frame, not made anew for the collector (#4326).
    /// </summary>
    private readonly Vector3[] _pictured = new Vector3[MostFollowed], _shown = new Vector3[MostFollowed];

    private readonly int[] _picturedRegions = new int[MostFollowed];

    /// <summary>
    /// How much of its glow and its light it gives off now: as much as every light and glow is given (<see
    /// cref="World.WorldLight.Given"/>), none at no darkness, as the cartridge's world shows no light of its own, and all
    /// at the usual darkness or more (#4535, #4673).
    /// </summary>
    private float Share => FindRoom()?.Session.Light.Given ?? 1;

    /// <inheritdoc/>
    public override void _Ready()
    {
        _of = GetNode<ActorVisual>(Visual);
        foreach (NodePath blocking in BlockedBy)
        {
            Collider collider = GetNode<Collider>(blocking);
            AddChild(new BlocksLight { Name = $"Blocks{collider.Name}", Blocking = collider.GetPath(), OccluderLightMask = BlocksLight.OwnGlowMask });
        }
        Material = _look;
        _look.SetShaderParameter(GlowUniform, Glow);
        // Nothing glows until its first update has seen its thing (dark for a door held shut, at the world's light),
        // which comes before its first frame is drawn: lit as it was made, a room coming into view through a door
        // showed every glow for a frame.
        Visible = false;
    }

    /// <inheritdoc/>
    public override void _Process(double delta) => Follow();

    /// <summary>
    /// What blocks light beside it, under its parent, if anything does: read a child at a time each frame, not as a new
    /// Godot array of them (#4326).
    /// </summary>
    private BlocksLight? BlocksBeside()
    {
        Node parent = GetParent();
        for (int i = 0; i < parent.GetChildCount(); i++)
        {
            if (parent.GetChild(i) is BlocksLight blocks)
                return blocks;
        }

        return null;
    }

    /// <summary>Follows its visual and its thing as they are now: what glows, how brightly, and its light.</summary>
    private void Follow()
    {
        QueueRedraw();
        // Dark (a door held shut, or showing a picture with nothing on it that glows), it gives off nothing and takes the
        // room's lights as anything does.
        // A visual made clear (its picture drawn another way, as a blast in three dimensions) has nothing to glow.
        // Its look switched off, it gives off nothing.
        // A glow that ramps with a hue gives off nothing while its colours are shown out of it.
        // A glow that needs colours of its visual's shown gives off nothing while they are not.
        // One dark while its enemy shows frozen gives off nothing then.
        // One that gives way gives off nothing while another glow of its visual lights the room.
        float ramp = _of is { ShownPicture: { } rampPicture } rampVisual && rampVisual.ShownMap(Map) is { } rampMap ? RampShare(rampVisual, rampMap, rampPicture) : 1;
        float share = Share;
        _look.SetShaderParameter(GlowUniform, Glow * ramp * share);
        bool dark = share <= 0 || GetParent() is IDarkened { IsDark: true } || (GlowsByMap && _of?.ShownMap(Map) is null) || _of is { Modulate.A: <= 0 } || ramp <= 0.02f
            || (GlowsWithColours.Length > 0 && _of?.ShowsColours(GlowsWithColours) != true)
            || (DarkWhileFrozen && GetParent() is Enemy { ShowsFrozenLook: true })
            || (GivesWay && _of is { } yielding && OtherLightsRoom(yielding))
            || FindRoom()?.Session.Light.Shows(World.Look.Lighting) == false;
        // A faint glow is dark where its visual's other glows show all of the picture.
        if (_faint && !dark && _of is { } masked)
            dark = !MaskByOthers(masked);
        // Only a glow over all of the picture gives it light of its own, which no other light piles onto; one over a part
        // of it (an eye, a flame) leaves the rest of it lit by the room's lights as anything is, and so does a faint glow.
        bool allOver = !dark && !_faint && _of?.ShownPicture is { } whole && GlowsAllOver(whole, _of.ShownMap(Map));
        _of?.GivesOwnLightBy(this, allOver);
        // A glow over part of it leaves the rest of the picture to the room's lights, but not to its own: thrown from its
        // middle, it fell hardest on the picture itself (a sova's legs shone in its flames' light).
        _of?.GlowsInPartBy(this, !LightsOwnPicture && !dark && !_faint && _of.ShownPicture is not null && !allOver);
        // A faint glow keeps the picture's own colours, as a glow over all of one does.
        _look.SetShaderParameter(WholeUniform, (allOver || _faint) && !ShinesPast);
        if (_of is not { } visual || !visual.IsVisibleInTree() || visual.ShownPicture is not { } picture || dark)
        {
            Lights.Off();
            Visible = false;
            return;
        }

        Visible = true;
        // The world's dark is drawn over the glow as over everything: undone for it, the picture shines at its full
        // brightness and more, as a lamp's does, whatever the dark.
        float shining = FindRoom()?.Session.Light.Shining.R ?? 1f;
        _look.SetShaderParameter(ShiningUniform, shining);

        // The part of the picture drawn in front of the room's things glows too, at its own depth over it.
        if (visual.HasFront && _frontGlow is null)
        {
            _frontGlow = new GlowFront { Name = "FrontGlow", Draws = DrawFront, ZAsRelative = false, ZIndex = World.RoomDepth.TilesInFront, UseParentMaterial = true };
            AddChild(_frontGlow);
        }

        if (_frontGlow is not null)
        {
            _frontGlow.Visible = visual.HasFront;
            _frontGlow.QueueRedraw();
        }
        // Its glow is drawn at its picture's own depth, over the picture: behind it, an opaque picture hides it.
        (ZIndex, ZAsRelative) = (visual.ZIndex, visual.ZAsRelative);

        // A picture with an emission map gives off light from what the map shows alone (a door's cap, not the metal
        // band behind it); one without, from all of it.
        Texture2D surface = visual.ShownMap(Map) ?? picture;
        float strength = Strength;
        Color followed = Colors.Black;
        if (FollowsColours)
            (followed, strength) = Follow(visual, surface, picture);
        strength *= share;
        // A glow that lights nothing has no light to shape: the picture of one, made for every picture it shows, cost a
        // frame's time each (#4326).
        if (strength <= 0)
        {
            Lights.Off();
            return;
        }

        (ImageTexture shape, Color colour, Vector2 drawn) = World.GlowLight.ShapeOf(surface);
        if (FollowsColours)
            colour = followed;
        PointLight2D light = Lights.Of(shape);
        if (BlockedBy.Count > 0)
            light.ShadowItemCullMask |= BlocksLight.OwnGlowMask;
        light.Color = colour;
        light.Energy = strength;
        light.Enabled = strength > 0;
        Vector2 middle = visual.Position + visual.ShownMiddle;
        // The light stands at the middle of what glows, and its shape, spread about the middle of the light's picture,
        // is laid so that what glows lies where it is drawn: spread about the picture's middle, a glow far from it (a
        // statue's eye) lit the wall twice as far off, at nothing (#4422). A light's offset is in the room's pixels,
        // not its picture's: taken as its picture's, the eye's light still fell half as far off.
        Vector2 glowAt = visual.ShownMirrored ? new Vector2(-drawn.X, drawn.Y) : drawn;
        Vector2 source = middle + glowAt;
        Vector2 spreadFrom = source - glowAt * World.GlowLight.Reach;
        light.Position = source;
        light.Offset = spreadFrom - source;

        // A surface set in rock, as an elevator's pad over the blocks it rests on, casts its light from the open
        // nearest its middle, its light's picture still laid over it: from inside the rock, the rock's own shadow
        // would swallow it all.
        if (FindRoom() is { Terrain.HasShadows: true } room && room.Terrain.OpenNear(GetGlobalTransform(), source, GetParent().Name) is var open && open != source)
        {
            light.Position = open;
            light.Offset = spreadFrom - open;
        }

        // A thing that blocks light, as a closed door, lights only what lies before its surface: the light stands
        // just outside what it blocks, on its surface's side, and takes its shadow, so nothing behind it is lit.
        if (BlocksBeside() is { } blocks && visual.ShownMap(Map) is not null)
        {
            Vector2 surfaceMiddle = source;
            PixelRect covers = blocks.Covers;
            Vector2 away = surfaceMiddle - new Vector2(covers.Left + covers.Width / 2f, covers.Top + covers.Height / 2f);
            if (away == Vector2.Zero)
                throw new InvalidOperationException($"The surface of \"{GetParent().Name}\" lies at the middle of what it blocks: no side of it is its front.");
            Vector2 before = Math.Abs(away.X) >= Math.Abs(away.Y)
                ? new Vector2(away.X > 0 ? covers.Right + 1 : covers.Left - 1, surfaceMiddle.Y)
                : new Vector2(surfaceMiddle.X, away.Y > 0 ? covers.Bottom + 1 : covers.Top - 1);
            light.Position = before;
            // The light's picture stays laid over the surface; its offset is in the room's pixels.
            light.Offset = spreadFrom - before;
            light.ShadowItemCullMask |= BlocksLight.Mask;
        }
    }

    /// <summary>
    /// Hands its shader, as a faint glow, the maps of what the other glows beside it on <paramref name="visual"/> show now,
    /// to leave those pixels to them; returns whether anything of the picture is left to it: nothing is where one of them
    /// shows the whole picture, having no map.
    /// </summary>
    /// <exception cref="InvalidOperationException">More glows show on the visual than a faint glow leaves pixels to.</exception>
    private bool MaskByOthers(ActorVisual visual)
    {
        Node parent = GetParent();
        int masks = 0;
        for (int i = 0; i < parent.GetChildCount(); i++)
        {
            if (parent.GetChild(i) is not SurfaceEmission { _faint: false, Visible: true } other || other._of != visual)
                continue;
            if (visual.ShownMap(other.Map) is not { } map)
                return false;
            if (masks == MostMasks)
                throw new InvalidOperationException($"More than {MostMasks} glows show on \"{visual.Name}\" of \"{parent.Name}\"; its faint glow leaves pixels to {MostMasks} at most.");
            // A loaded map is drawn with its surface beside it, as every picture is; a shader samples only the map's own
            // colours, as a sampler given the whole sampled it clear nowhere and left the faint glow nothing (#4403).
            Texture2D colours = map is CanvasTexture drawn
                ? drawn.DiffuseTexture ?? throw new InvalidOperationException($"The map \"{other.Map}\" of \"{visual.Name}\" of \"{parent.Name}\" has no colours.")
                : map;
            _look.SetShaderParameter(MaskUniforms[masks++], colours);
        }

        _look.SetShaderParameter(MasksUniform, masks);
        return true;
    }

    /// <summary>The glow of the part of the picture drawn in front of the room's things, made the first time there is one.</summary>
    private GlowFront? _frontGlow;

    private void DrawFront(CanvasItem on)
    {
        if (_of is { } visual && visual.IsVisibleInTree())
        {
            if (DrawnMap(visual) is { } map)
                visual.DrawMapOn(on, map, visual.Transform);
            else
                visual.DrawFrontOn(on, visual.Transform);
        }
    }

    /// <summary>The room it is in: the nearest above it.</summary>
    private World.Room? FindRoom()
    {
        for (Node? node = GetParent(); node is not null; node = node.GetParent())
        {
            if (node is World.Room room)
                return room;
        }

        return null;
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        // What glows: its emission map where it has one, else all of its picture; drawn where the picture is in front
        // of the room's things by FrontGlow, over that part, when it has one.
        if (_of is { } visual && visual.IsVisibleInTree() && !(visual.HasFront && DrawnMap(visual) is not null))
        {
            if (DrawnMap(visual) is { } map)
                visual.DrawMapOn(this, map, visual.Transform);
            else
                visual.DrawShownOn(this, visual.Transform);
        }
    }

    /// <summary>The map of <paramref name="visual"/>'s picture it draws, none for all of the picture: a faint glow draws all of it.</summary>
    private Texture2D? DrawnMap(ActorVisual visual) => _faint ? null : visual.ShownMap(Map);

    /// <summary>For each picture and the map it glows by, whether the map covers all of it, found once.</summary>
    private static readonly PerPicture<PerPicture<bool>> AllOver = new();

    /// <summary>The share of a picture's drawn pixels its map must glow on for the glow to count as all of it.</summary>
    private const float AllOverShare = 0.9f;

    /// <summary>
    /// Whether what glows of <paramref name="picture"/> is all of it: it has no map, glowing all over, or its map
    /// (<paramref name="map"/>) glows on nearly every pixel it draws.
    /// </summary>
    private static bool GlowsAllOver(Texture2D picture, Texture2D? map)
    {
        if (map is null)
            return true;
        if (!AllOver.TryGetValue(picture, out PerPicture<bool>? byMap))
            AllOver[picture] = byMap = new PerPicture<bool>();
        if (byMap.TryGetValue(map, out bool known))
            return known;
        static int Drawn(Texture2D texture)
        {
            Image image = ContentLibrary.ImageOf(texture);
            if (image.IsCompressed())
                image.Decompress();
            image.Convert(Image.Format.Rgba8);
            byte[] pixels = image.GetData();
            int count = 0;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] > 0)
                    count++;
            }

            return count;
        }

        int drawn = Drawn(picture);
        return byMap[map] = drawn > 0 && Drawn(map) >= AllOverShare * drawn;
    }
}

/// <summary>The glow of the part of a glowing picture drawn in front of the room's things, at that part's own depth.</summary>
internal partial class GlowFront : Node2D
{
    /// <summary>What it draws: the front part of the glowing picture.</summary>
    internal Action<CanvasItem>? Draws { get; init; }

    /// <inheritdoc/>
    public override void _Draw() => Draws?.Invoke(this);
}
