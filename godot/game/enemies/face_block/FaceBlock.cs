using Engine.Actors;
using Engine.Actors.Components;
using Engine.Content;
using Engine.Shared;
using Engine.Ui;
using Godot;

namespace Game.Enemies;

/// <summary>
/// A face block: a carved face in the rock that does nothing until Samus has the Morph Ball. From then on it glows,
/// each with a glow of its own, and turns its eyes to her the first
/// time she comes near on the side it watches. It is solid to her, a block wide and high; her shots and bombs
/// take no notice of it and fly on, her grapple's line is stopped by it, and nothing harms it.
/// </summary>
/// <remarks>
/// Its timelines are "looking_ahead", "samus_left" and "samus_right". Its data lists the glow's levels under "glow",
/// in the order the glow goes through them and round again: each a change of the colours of its pictures, and of
/// whatever else shares them, written place by place as any change of colours is. "glow_updates" is how long each
/// level lasts.
/// <para>
/// Glowing (the experiment of #3999), what of its picture the glow recolours (its eyes) shines on its surface: a mask of
/// those pixels, picture by picture, each as bright as it is against the brightest of them, squared (its darker reds
/// dimmer), drawn again over the block, added on and unshaded and the world's dark undone, so they glow as a space
/// pirate's eyes do whatever the dark;
/// and gives off a red light from them, the mask spread out and softened as any glowing surface's light is, from its
/// middle and casting no shadow, so it spills over the block's own faces and the rock about it, though not into the
/// room's air (the air lies behind the block, where its light would show as a halo behind it). The shine's strength,
/// and the light's colour and strength, follow the glow's level, so they pulse with it. Presentation alone: nothing of
/// play reads it.
/// </para>
/// </remarks>
public partial class FaceBlock : Enemy, Engine.World.ISetInRock
{
    /// <summary>It is the room's rock, and glows no more than the rock does (the owner's, 2026-12-03, #4402).</summary>
    protected override bool GlowsFaintly => false;

    /// <summary>How near Samus must come, in pixels across and down, for it to look at her.</summary>
    [Export]
    public int TriggerDistance { get; set; } = 64;

    /// <summary>The equipment the world must have given Samus for it to wake: not what she carried over from another.</summary>
    [Export, DataValue("wakes_with")]
    public string WakesWith { get; set; } = "";

    /// <summary>How many updates each level of its glow lasts.</summary>
    [Export, DataValue("glow_updates")]
    public int GlowUpdates { get; set; } = 16;

    /// <summary>The name its glow's colours are asked under on its visual.</summary>
    private const string GlowColours = "face_block_glow";

    private ColourChange[] _glowLevels = [];

    /// <summary>Whether it glows yet, the level of its glow it shows, and the updates that level has left.</summary>
    private bool _glowing;
    private int _glowAt;
    private int _glowLeft;
    private bool _looked;

    /// <summary>How strongly its light falls about it at the glow's brightest level.</summary>
    private const float LightStrength = 2.4f;

    /// <summary>
    /// How strongly its glowing pixels shine on its surface at the glow's brightest level, the world's dark undone, as a
    /// space pirate's eyes shine.
    /// </summary>
    private const float ShineStrength = 1.1f;

    /// <summary>Its glowing pixels shining over it: the mask of the picture shown now, drawn where the picture lies.</summary>
    private readonly Node2D _shine = new()
    {
        Name = "Shine", LightMask = 0,
        Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add, LightMode = CanvasItemMaterial.LightModeEnum.Unshaded },
    };

    /// <summary>The mask the shine draws now; none while it does not glow.</summary>
    private ImageTexture? _shining;

    /// <summary>How far its light's softened shape is spread past its own size.</summary>
    private const float LightReach = 2;

    /// <summary>Its light, made once.</summary>
    private readonly PointLight2D _light = new() { Name = "GlowLight", Enabled = false, ShadowEnabled = false, Height = 60 };

    /// <summary>For each picture, the mask of what of it the glow recolours, made once.</summary>
    private static readonly PerPicture<ImageTexture> GlowMasks = new();

    /// <inheritdoc/>
    public override void ReadValues(DataNode data)
    {
        base.ReadValues(data);
        _glowLevels = [.. data.List("glow").Select(ColourChange.Read)];
        if (_glowLevels.Length == 0)
            throw data.Problem("must give at least one level of its glow");
    }

    /// <summary>Set up, it glows from its first level if Samus already has what wakes it.</summary>
    protected override void OnEnterRoom()
    {
        Play("looking_ahead");
        (_looked, _glowing) = (false, false);
        if (_light.GetParent() is null)
        {
            AddChild(_light);
            _shine.Draw += DrawShine;
            AddChild(_shine);
        }

        _light.Enabled = false;
        _shining = null;
        _shine.QueueRedraw();
        if (IsAwake)
            Glow();
    }

    /// <inheritdoc/>
    protected override void Behave()
    {
        if (!IsAwake)
            return;
        Glow();
        if (_looked)
            return;
        if (Math.Abs(Target.Y.Whole - Position.Y.Whole) >= TriggerDistance)
            return;
        int across = Target.X.Whole - Position.X.Whole;
        if (Math.Abs(across) >= TriggerDistance)
            return;
        Facing side = across < 0 ? Facing.Left : Facing.Right;
        if (side != Facing)
            return;
        Play(side == Facing.Left ? "samus_left" : "samus_right", restart: true);
        _looked = true;
    }

    /// <summary>
    /// Its glow, its own: it begins on its first level, and each level lasts its updates and gives way to the next,
    /// round and round. The blocks of a room that wake together glow together only because each counts alike.
    /// </summary>
    private void Glow()
    {
        if (Visual is not { } visual)
            return;
        if (!_glowing)
            (_glowing, _glowAt, _glowLeft) = (true, 0, GlowUpdates);
        else if (--_glowLeft > 0)
            return;
        else
            (_glowAt, _glowLeft) = ((_glowAt + 1) % _glowLevels.Length, GlowUpdates);
        _glowLevels[_glowAt].ShowOn(visual, GlowColours);
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        base._Process(delta);
        if (!_glowing || Visual is not { } visual || !visual.IsVisibleInTree() || visual.ShownPicture is not { } picture
            || !Room.Session.Light.Shows(Engine.World.Look.Lighting))
        {
            _light.Enabled = false;
            _shining = null;
            _shine.QueueRedraw();
            return;
        }

        // Its light: shaped from what of the picture shown now the glow recolours, coloured and as strong as the level
        // shown now, against the brightest of its levels.
        IReadOnlyList<ColourSwap> level = _glowLevels[_glowAt].On(visual);
        float brightest = _glowLevels.Max(each => Brightness(each.On(visual)));
        float now = Brightness(level);
        if (now <= 0 || brightest <= 0)
        {
            _light.Enabled = false;
            _shining = null;
            _shine.QueueRedraw();
            return;
        }

        // Its colour: the reddest the level shows, the glow of its eyes.
        Color colour = level.Select(swap => swap.To).MaxBy(c => c.R - Math.Max(c.G, c.B));
        ImageTexture mask = MaskOf(picture, visual);
        _light.Texture = Engine.World.GlowLight.ShapeOf(mask).Light;
        // Its glowing pixels shine on its surface, at its picture's own depth, over it.
        (_shine.ZIndex, _shine.ZAsRelative) = (visual.ZIndex, visual.ZAsRelative);
        float given = Room.Session.Light.Given;
        float shine = ShineStrength * Room.Session.Light.Shining.R * now / brightest * given;
        _shining = mask;
        _shine.QueueRedraw();
        _light.TextureScale = LightReach;
        float strongest = Math.Max(colour.R, Math.Max(colour.G, colour.B));
        _light.Color = new Color(colour.R / strongest, colour.G / strongest, colour.B / strongest);
        // Its glowing pixels shine in the red the level shows, at its full brightness.
        _shine.SelfModulate = new Color(_light.Color.R * shine, _light.Color.G * shine, _light.Color.B * shine);
        _light.Energy = LightStrength * now / brightest * given;
        _light.Position = visual.Position + visual.ShownMiddle;
        _light.Enabled = true;
    }

    /// <summary>Draws its glowing pixels where its picture lies.</summary>
    private void DrawShine()
    {
        if (_shining is not { } mask || Visual is not { } visual)
            return;
        visual.DrawOverPicture(_shine, mask, visual.Transform);
    }

    /// <summary>How bright a level of the glow is: the brightest channel of the brightest colour it shows.</summary>
    private static float Brightness(IReadOnlyList<ColourSwap> level) =>
        level.Count == 0 ? 0 : level.Max(swap => Math.Max(swap.To.R, Math.Max(swap.To.G, swap.To.B)));

    /// <summary>
    /// The mask of what of <paramref name="picture"/> its glow recolours: its own pixels whose colour some level of the
    /// glow changes, in the region the change names (as the picture's map of regions numbers it) or anywhere for one
    /// that names none; clear elsewhere. Made once a picture.
    /// </summary>
    private ImageTexture MaskOf(Texture2D picture, ActorVisual visual)
    {
        if (GlowMasks.TryGetValue(picture, out ImageTexture? made))
            return made;
        if (picture is not CanvasTexture { DiffuseTexture: { } diffuse } canvas)
            throw new InvalidOperationException($"The face block's picture has no colours of its own to find its glow in.");
        Image image = ContentLibrary.ImageOf(diffuse);
        image.Convert(Image.Format.Rgba8);
        Image? regions = canvas.SpecularTexture is { } specular ? ContentLibrary.ImageOf(specular) : null;
        regions?.Convert(Image.Format.Rgba8);
        ColourSwap[] swaps = [.. _glowLevels.SelectMany(each => each.On(visual))];
        int width = image.GetWidth(), height = image.GetHeight();
        Image mask = Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
        var glowing = new List<(int X, int Y, Color Colour)>();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Color shown = image.GetPixel(x, y);
                if (shown.A <= 0)
                    continue;
                int region = regions is null ? 0 : (int)Math.Round((1 - regions.GetPixel(x, y).R) * 255);
                if (swaps.Any(swap => (swap.Region == ColourSwap.Everywhere || swap.Region == region)
                    && Math.Abs(swap.From.R8 - shown.R8) + Math.Abs(swap.From.G8 - shown.G8) + Math.Abs(swap.From.B8 - shown.B8) == 0))
                    glowing.Add((x, y, shown));
            }
        }

        // How strongly each glows, white, its colour given by the glow's level as it shines (its picture's own colours
        // are those the glow recolours, not the red it shows): as bright as it is against the brightest of them,
        // squared, as a space pirate's eye does, its darker pixels dimmer, so it keeps its shading.
        float brightest = glowing.Count == 0 ? 0 : glowing.Max(each => each.Colour.Luminance);
        foreach ((int x, int y, Color colour) in glowing)
        {
            float by = brightest > 0 ? MathF.Pow(colour.Luminance / brightest, 2) : 0;
            mask.SetPixel(x, y, new Color(by, by, by, colour.A));
        }

        return GlowMasks[picture] = ImageTexture.CreateFromImage(mask);
    }

    /// <summary>Whether the world has given Samus what wakes it.</summary>
    private bool IsAwake => Room.Player.Inventory.Collected(WakesWith);
}
