using Engine.Actors.Components;
using Engine.Content;
using Engine.Shared;
using Godot;

namespace Engine.World;

/// <summary>
/// A room-wide condition that may show as pictures laid over the whole view, tiled and drifting: fog, rain, falling
/// spores. Like any room effect it may also do ongoing damage, and one given no look shows nothing: heat. It affects
/// play in no other way.
/// </summary>
/// <remarks>
/// Its look is a data file:
/// <code>
/// { "timeline": { "steps": [ { "picture": "effects/{graphics}/rain_0.png", "updates": 10 } ], "loops_to": 0 },
///   "drift": { "x": 0, "y": 6 }, "winds": [ -6, 6, -4, 4 ], "winds_from": 2, "follows_room": 0, "blend": "add",
///   "behind": false }
/// </code>
/// "timeline" gives its pictures in turn, each tiled across the view. "drift" is how far they move each update, across
/// and down; "winds", when given, are drifts across, a power of two of them, of which one is added to the drift as
/// the room is set up: the one counted by the binary digits of the number the room's chance last drew, starting
/// "winds_from" digits up from its lowest. No number is drawn for it. "follows_room" is how much of the camera's movement moves the pictures on the screen, from none (they
/// stay with the screen) to all (they stay with the room). "blend" is "add" for pictures that brighten what is under
/// them, "subtract" for ones that darken it, and "mix" for ones that cover it. "behind" puts them behind the room's
/// terrain and what stands in it, over only the backdrop.
/// <para>
/// One of the lighting experiment's looks may stand in for its pictures (#3999: fog, rain, spores drawn otherwise):
/// a kind of overlay that has one (<see cref="Own"/>) draws it while that look is shown, and its pictures, as the
/// cartridge's, while it is switched off (<see cref="WorldLight.Shows"/>). Its pictures go on being stepped either way,
/// so it can be switched at any update.
/// </para>
/// </remarks>
public partial class OverlayEffect : RoomEffect
{
    /// <summary>The data file of its look; empty for an effect that shows nothing.</summary>
    [Export(PropertyHint.File)]
    public string LookFile { get; set; } = "";

    private ContentLibrary? _content;
    private TimelinePlayer? _player;
    private Room? _shownIn;
    private CanvasItemMaterial? _tiled;
    private int _tiledDepth;
    private Vector2 _drift;
    private float _followsRoom;
    private Vector2 _drifted;
    private PixelRect _view;

    /// <inheritdoc/>
    protected override void OnSetup(Room room)
    {
        _shownIn = room;
        _player = null;
        _drifted = Vector2.Zero;
        if (LookFile.Length == 0)
            return;
        DataNode look = room.Content.ReadData(LookFile);
        _content = room.Content;
        _player = new TimelinePlayer(FrameTimeline.Read(look.Get("timeline")));
        _drift = new Vector2(look.Get("drift").Distance("x").ToDisplay(), look.Get("drift").Distance("y").ToDisplay());
        if (look.Has("winds"))
        {
            IReadOnlyList<DataNode> winds = look.List("winds");
            int digits = System.Numerics.BitOperations.Log2((uint)Math.Max(1, winds.Count));
            if (winds.Count == 0 || 1 << digits != winds.Count)
                throw look.Problem("names winds and lists none, or a number of them that is not a power of two");

            // The wind is read from the number last drawn and draws none: what is only for show never moves the
            // room's chance on.
            _drift.X += winds[room.Session.Random.Last.Part(look.Int("winds_from"), digits)].AsPixels().ToDisplay();
        }

        _followsRoom = look.Distance("follows_room").ToDisplay();
        _tiled = new CanvasItemMaterial { BlendMode = BlendOf(look, look.Text("blend")) };
        _tiledDepth = look.Flag("behind") ? RoomDepth.BehindRoom : RoomDepth.Overlay;
        ShowAs(ShowsOwn);
    }

    /// <summary>
    /// The lighting experiment's look that stands in for its pictures, drawn by <see cref="DrawOwn"/> while it is shown;
    /// none for an overlay that shows only the cartridge's pictures.
    /// </summary>
    protected virtual Look? Own => null;

    /// <summary>How its own look is drawn: its material, its depth in the room, and the lights that fall on it.</summary>
    protected virtual Material? OwnMaterial => null;

    /// <inheritdoc cref="OwnMaterial"/>
    protected virtual int OwnDepth => RoomDepth.Overlay;

    /// <inheritdoc cref="OwnMaterial"/>
    protected virtual int OwnLightMask => 0;

    /// <summary>
    /// Whether it shows its pictures while its own look is switched off: not where the cartridge has no such overlay and
    /// its own look is all there is of it, which then shows nothing.
    /// </summary>
    protected virtual bool ShowsPictures => true;

    /// <summary>Whether it shows its own look now, in place of its pictures.</summary>
    protected bool ShowsOwn => Own is { } own && _shownIn?.Session.Light.Shows(own) == true;

    /// <summary>Draws its own look, where it has one, in place of its pictures.</summary>
    protected virtual void DrawOwn()
    {
    }

    /// <summary>Takes up the way of drawing of its own look, or of its pictures.</summary>
    private void ShowAs(bool own)
    {
        Material = own ? OwnMaterial : _tiled;
        // A picture laid over the view is the air's (haze, spores), not a surface: no light of the room falls on it (the
        // experiment of #3999), as it lies over all, in front of what the light falls on.
        LightMask = own ? OwnLightMask : 0;
        (ZIndex, ZAsRelative) = own ? (OwnDepth, false) : (_tiledDepth, true);
    }

    /// <summary>The way of drawing that a look's "blend" names.</summary>
    internal static CanvasItemMaterial.BlendModeEnum BlendOf(DataNode look, string blend) => blend switch
    {
        "add" => CanvasItemMaterial.BlendModeEnum.Add,
        "subtract" => CanvasItemMaterial.BlendModeEnum.Sub,
        "mix" => CanvasItemMaterial.BlendModeEnum.Mix,
        _ => throw look.Problem($"names the blend \"{blend}\", which is none of \"add\", \"subtract\" and \"mix\""),
    };

    /// <inheritdoc/>
    protected override void OnStep(Room room)
    {
        if (_player is null)
            return;
        _player.Step();
        _drifted += _drift;
    }

    /// <summary>
    /// Lays the overlay over <paramref name="onDisplay"/>, the part of the room's area now on the display, its pictures lying
    /// as the standard screen's place in the room, <paramref name="view"/>, places them; a still picture fixed to the
    /// screen lies on <paramref name="display"/>, the whole display, instead. The room does this whenever it shows itself,
    /// so the overlay is there from the moment the room is, whether or not it has yet been stepped.
    /// </summary>
    internal void Follow(PixelRect view, PixelRect onDisplay, PixelRect display)
    {
        ShowAs(ShowsOwn);
        _view = view;
        _onDisplay = onDisplay;
        _display = display;
        QueueRedraw();
    }

    /// <summary>The whole display, in the room's pixels.</summary>
    private PixelRect _display;

    /// <summary>The part of the room on the display, which the overlay covers.</summary>
    private PixelRect _onDisplay;

    /// <inheritdoc/>
    public override void _Draw()
    {
        if (ShowsOwn)
        {
            DrawOwn();
            return;
        }

        if (!ShowsPictures || _player is null || _content is null || !IsActive || _player.Shown.Picture.Length == 0)
            return;
        Texture2D texture = _content.LoadTexture(_player.Shown.Picture);
        Vector2 size = texture.GetSize();

        // Tiles cover the view from the first one that reaches into it. They are laid in the room's own pixels, which
        // are the overlay's but for where it is put in the room: the room itself is moved against the screen.
        float startX = Before(_view.Left - Wrap(_view.Left * _followsRoom - _drifted.X, size.X), _onDisplay.Left, size.X);
        float startY = Before(_view.Top - Wrap(_view.Top * _followsRoom - _drifted.Y, size.Y), _onDisplay.Top, size.Y);
        // A still picture fixed to the screen is a picture of the whole screen, as a haze growing toward its bottom:
        // laid once down the display, its bottom at the display's, and repeated only across.
        bool screenPicture = _followsRoom == 0 && _drift.Y == 0;
        if (screenPicture)
            startY = _display.Bottom - size.Y;
        for (float y = startY; y < _onDisplay.Bottom && (!screenPicture || y == startY); y += size.Y)
        {
            for (float x = startX; x < _onDisplay.Right; x += size.X)
            {
                // Each picture is cut at the edges of what it is laid over, which never reaches past the room's area.
                Rect2 tile = new Rect2(x, y, size.X, size.Y).Intersection(new Rect2(_onDisplay.Left, _onDisplay.Top, _onDisplay.Width, _onDisplay.Height));
                if (tile.Size.X > 0 && tile.Size.Y > 0)
                    DrawTextureRectRegion(texture, new Rect2(tile.Position - Position, tile.Size), new Rect2(tile.Position - new Vector2(x, y), tile.Size),
                        clipUV: ContentLibrary.ClipsRegion(texture));
            }
        }

        static float Wrap(float value, float period) => ((value % period) + period) % period;

        // The first tile that reaches into the display, of those lying a whole tile apart from the one at the view.
        static float Before(float atView, float edge, float period) => atView - Mathf.Ceil((atView - edge) / period) * period;
    }
}
