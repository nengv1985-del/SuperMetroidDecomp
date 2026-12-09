using Engine.Content;
using Godot;

namespace Engine.World;

/// <summary>
/// One layer drawn behind or in front of a room: a picture that may scroll more slowly than the room, as distant
/// scenery does. It affects nothing in play. A picture may have beside it the part of it that lies in front of the
/// things standing in the room, as a tile's may: the picture stays whole where it is, and that part is drawn again
/// at its own depth (<see cref="RoomDepth.BackdropInFront"/>), over the room's things and the tiles behind them.
/// </summary>
[Tool]
public partial class Backdrop : Node2D, IPlaced, Ui.IRecoloured
{
    /// <summary>
    /// The light mask of what lies far behind the room (the experiment of #3999): no light in the room reaches it,
    /// a shot's or the visor's glow lighting the rock about it and not the sky beyond.
    /// </summary>
    public const int FarLightMask = 2;

    /// <summary>A backdrop is far behind the room, out of reach of its lights.</summary>
    public Backdrop() => LightMask = FarLightMask;

    /// <summary>The colours of its picture shown as others, made the first time any is asked for.</summary>
    private Ui.Recolouring? _recolouring;

    /// <inheritdoc/>
    public virtual void Recolour(string source, IReadOnlyList<Shared.ColourSwap> swaps)
    {
        (_recolouring ??= new Ui.Recolouring(this)).Recolour(source, swaps);
        _redGlow?.Show(source, swaps);
    }

    /// <summary>
    /// Whether it glows red as its colour effects show it (<see cref="Ui.RedAsShown"/>): what lies behind the escape's
    /// rooms flashing red, which shines red in a flash through the world's dark (#4283).
    /// </summary>
    [Export]
    public bool GlowsRedAsShown { get; set; }

    /// <summary>What draws its picture again glowing red as shown, made as it is set up when it glows so.</summary>
    private BackdropRedGlow? _redGlow;

    /// <summary>The picture it shows as its room's content names it, with the room's set of graphics put in; empty before it is set up or with no picture.</summary>
    private string _pictureNamed = "";

    /// <inheritdoc/>
    public bool ShowsPicturesIn(string place) => _pictureNamed.Length > 0 && Ui.Recolouring.LiesIn(_pictureNamed, place);

    /// <summary>The layer's picture, as a path within the assets tree.</summary>
    [Export(PropertyHint.File)]
    public string Picture { get; set; } = "";

    /// <summary>How much of the view's scrolling the layer follows: 1 scrolls with the room, 0 stays still on screen.</summary>
    [Export]
    public Vector2 ScrollShare { get; set; } = Vector2.One;

    /// <summary>
    /// The data file of the pictures the layer steps through, as a path within the assets tree; empty for a layer
    /// that shows its one picture. It lists the whole picture as it is shown by turns ("pictures") and how many
    /// updates each is shown ("updates"), counted as a room's moving tiles are, so the two keep time.
    /// </summary>
    [Export(PropertyHint.File)]
    public string MovingFile { get; set; } = "";

    /// <summary>The pictures the layer steps through, none for one that shows one picture; how long each is shown; and the updates it has been stepped.</summary>
    private Texture2D[] _moving = [];
    private int _movingUpdates = 1;
    private long _updates;

    /// <summary>
    /// Whether it shines through the world's dark (the experiment of #3999), as what gives off light does: the open
    /// sky over the escape, flashing red, the light of the scene. Otherwise it is darkened as everything is.
    /// </summary>
    [Export]
    public bool Shines { get; set; }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (!Shines || Godot.Engine.IsEditorHint())
            return;
        for (Node? node = GetParent(); node is not null; node = node.GetParent())
        {
            if (node is Room room)
            {
                SelfModulate = room.Session.Light.Shining;
                return;
            }
        }
    }

    /// <summary>
    /// Whether the picture is not shown behind the room but taken from the colours of the room it lies behind: its
    /// tiles, what stands in it and the colour behind everything are darkened by it, and where it has nothing they are
    /// as they are. The cartridge shows a background so where a room's effect lays the background behind the room
    /// with the effect's own picture, as its waterfall rooms do (the Colosseum's waterfalls). The room draws
    /// such a layer over itself (<see cref="RoomDepth.TakenFromRoom"/>); no part of it is drawn again in front of the
    /// room's things.
    /// </summary>
    [Export]
    public bool DarkensRoom { get; set; }

    /// <summary>Whether the picture repeats to fill the room.</summary>
    [Export]
    public bool Repeats { get; set; } = true;

    /// <summary>Where the layer's picture lies in the room, in pixels.</summary>
    [Export]
    public Vector2I LiesAt { get; set; }

    /// <inheritdoc/>
    [Export]
    public Condition? PresentWhen { get; set; }

    /// <summary>The loaded picture.</summary>
    private Texture2D? _texture;

    /// <summary>The loaded picture, for a kind of backdrop that draws it its own way.</summary>
    protected Texture2D? Texture => _texture;

    /// <summary>The part of the picture that lies in front of the room's things; null for a picture with none.</summary>
    private Texture2D? _textureInFront;

    /// <summary>What draws that part, made the first time a picture has one.</summary>
    private BackdropFront? _front;

    /// <summary>The emission map of each picture it steps through (of its one picture), null where one has none; and what draws the one shown, made the first time any has one.</summary>
    private Texture2D?[] _maps = [];
    private Texture2D? _map;
    private BackdropGlow? _glow;

    /// <summary>The size of the room the layer fills, in pixels.</summary>
    private Vector2I _roomSize;

    /// <summary>The room's area, in the room's pixels, once a room has placed it: it is drawn only within it.</summary>
    private Rect2? _roomArea;

    /// <summary>
    /// What a repeating picture fills, in the layer's own pixels: the room's area, wherever the layer lies in it once a
    /// room has placed it, for a kind of backdrop that draws its picture its own way.
    /// </summary>
    protected Rect2 Fills => _roomArea is { } area ? new Rect2(area.Position - Position, area.Size) : new Rect2(Vector2.Zero, _roomSize);

    /// <summary>
    /// Draws the part <paramref name="from"/> of a picture at <paramref name="to"/>, the same size, on
    /// <paramref name="on"/>: only what lies within the room, once a room has placed the layer, so what lies behind a
    /// room never shows past its edges.
    /// </summary>
    protected void DrawWithinRoom(CanvasItem on, Texture2D texture, Rect2 to, Rect2 from)
    {
        Rect2 shown = _roomArea is not null ? to.Intersection(Fills) : to;
        if (shown.Size.X <= 0 || shown.Size.Y <= 0)
            return;
        on.DrawTextureRectRegion(texture, shown, new Rect2(from.Position + (shown.Position - to.Position), shown.Size), clipUV: ContentLibrary.ClipsRegion(texture));
    }

    /// <summary>Loads the layer's picture.</summary>
    internal virtual void Setup(ContentLibrary content, Vector2I roomSize)
    {
        _roomSize = roomSize;

        // One that darkens its room is drawn taking its picture from what is under it; a change of its colours keeps
        // that blend (Ui.Recolouring).
        if (DarkensRoom)
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Sub };
        _texture = Picture.Length > 0 ? content.LoadTexture(Picture) : null;
        _textureInFront = Picture.Length > 0 && !DarkensRoom ? content.LoadFrontOf(Picture) : null;
        _pictureNamed = Picture.Length > 0 ? content.Named(Picture) : "";
        (_moving, _updates) = ([], 0);
        _maps = Picture.Length > 0 ? [content.LoadMapOf(Picture, ContentLibrary.EmissionMap)] : [];
        if (MovingFile.Length > 0)
        {
            DataNode moving = content.ReadData(MovingFile);
            _moving = [.. moving.List("pictures").Select(picture => content.LoadTexture(picture.AsText()))];
            _maps = [.. moving.List("pictures").Select(picture => content.LoadMapOf(picture.AsText(), ContentLibrary.EmissionMap))];
            _movingUpdates = moving.Int("updates");
            if (_moving.Length == 0 || _movingUpdates < 1)
                throw moving.Problem("lists no pictures, or shows each for no time");
            _texture = _moving[0];
        }

        _map = _maps.Length > 0 ? _maps[0] : null;
        if (_maps.Any(map => map is not null) && _glow is null)
        {
            _glow = new BackdropGlow { Name = "Glow", Of = this, ShowBehindParent = false };
            AddChild(_glow, forceReadableName: false, InternalMode.Back);
        }

        if (GlowsRedAsShown && _redGlow is null)
        {
            _redGlow = new BackdropRedGlow { Name = "RedGlow", Of = this, ShowBehindParent = false };
            AddChild(_redGlow, forceReadableName: false, InternalMode.Back);
        }

        if (_textureInFront is not null && _front is null)
        {
            _front = new BackdropFront
            {
                Name = "Front", Of = this, ZAsRelative = false, ZIndex = RoomDepth.BackdropInFront, UseParentMaterial = true, LightMask = FarLightMask,
            };
            AddChild(_front, forceReadableName: false, InternalMode.Back);
        }

        QueueRedraw();
        _front?.QueueRedraw();
        _glow?.QueueRedraw();
        _redGlow?.QueueRedraw();
    }

    /// <summary>
    /// Waves the layer's rows as <paramref name="wave"/> says, or not at all for null: what a room's
    /// <see cref="BackdropWaveEffect"/> asks of what lies behind the room. A kind that places its picture some other
    /// way than by its share of the view's place is not waved.
    /// </summary>
    internal virtual void ShowWave(Ui.RowWave? wave)
    {
        if (wave is null && _recolouring is null)
            return;
        (_recolouring ??= new Ui.Recolouring(this)).Wave(wave);
    }

    /// <summary>Moves a layer that steps through pictures on by one update, with the room's tiles.</summary>
    internal void Step()
    {
        if (_moving.Length == 0)
            return;
        _updates++;
        int at = (int)(_updates / _movingUpdates % _moving.Length);
        Texture2D shown = _moving[at];
        if (ReferenceEquals(shown, _texture))
            return;
        (_texture, _map) = (shown, _maps[at]);
        QueueRedraw();
        _glow?.QueueRedraw();
        _redGlow?.QueueRedraw();
    }

    /// <summary>
    /// Places the layer, in its room, for a standard screen whose top-left corner is at <paramref name="viewTopLeft"/>
    /// in the room, and draws it only within <paramref name="area"/>, the room's area in the room's pixels.
    /// </summary>
    internal virtual void Follow(Vector2I viewTopLeft, Vector2I thrown, Rect2 area)
    {
        var position = new Vector2(
            LiesAt.X + viewTopLeft.X * (1 - ScrollShare.X) + thrown.X,
            LiesAt.Y + viewTopLeft.Y * (1 - ScrollShare.Y) + thrown.Y);
        if (_roomArea == area && position == Position)
            return;
        (Position, _roomArea) = (position, area);
        QueueRedraw();
        _front?.QueueRedraw();
        _glow?.QueueRedraw();
        _redGlow?.QueueRedraw();
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        if (_texture is not null)
            DrawPicture(this, _texture);
    }

    /// <summary>
    /// Draws <paramref name="texture"/>, the picture shown now, on <paramref name="on"/> as the layer shows it: laid
    /// where it lies. A kind of backdrop that shows its picture another way draws it so here, for itself and for what
    /// draws it again over it.
    /// </summary>
    protected virtual void DrawPicture(CanvasItem on, Texture2D texture) => Lay(on, texture);

    /// <summary>Draws the picture again where it is shown now, and what draws it again over it.</summary>
    protected void RedrawPicture()
    {
        QueueRedraw();
        _redGlow?.QueueRedraw();
    }

    /// <summary>Draws, on <paramref name="glow"/>, the picture shown now as the layer shows it, to glow red as shown.</summary>
    internal void DrawRedGlow(CanvasItem glow)
    {
        if (_texture is not null)
            DrawPicture(glow, _texture);
    }

    /// <summary>Draws, on <paramref name="front"/>, the part of the picture that lies in front of the room's things, laid as the picture is.</summary>
    internal void DrawFront(CanvasItem front)
    {
        if (_textureInFront is not null)
            Lay(front, _textureInFront);
    }

    /// <summary>
    /// Draws, on <paramref name="glow"/>, the emission map of the picture shown now, laid as the picture is drawn: a
    /// kind that shows its picture another way (a turning floor) lays its map that way too.
    /// </summary>
    internal void DrawGlow(CanvasItem glow)
    {
        if (_map is not null)
            DrawPicture(glow, _map);
    }

    /// <summary>Where, in the layer's own pixels, a picture laid once has its top-left corner.</summary>
    protected virtual Vector2I PictureAt => Vector2I.Zero;

    /// <summary>The picture it shows as its room's content names it, the room's set of graphics put in; empty before it is set up or with no picture.</summary>
    internal string PictureNamed => _pictureNamed;

    /// <summary>
    /// Where, in the layer's own pixels, its picture is laid once: where something drawn over one laying of it, a light
    /// from what glows of it, stands (#4394).
    /// </summary>
    internal Vector2I LaidAt => PictureAt;

    /// <summary>Draws <paramref name="texture"/>, the picture's size, on <paramref name="on"/> laid as the picture is drawn now: what glows of it (#4394).</summary>
    internal void DrawLaid(CanvasItem on, Texture2D texture) => DrawPicture(on, texture);

    /// <summary>Lays a picture where the layer lies: once, or over and over as far as the layer fills.</summary>
    private void Lay(CanvasItem on, Texture2D texture)
    {
        Vector2 size = texture.GetSize();
        var whole = new Rect2(Vector2.Zero, size);
        if (!Repeats)
        {
            DrawWithinRoom(on, texture, new Rect2(PictureAt, size), whole);
            return;
        }

        // The pictures lie a whole picture apart from the layer's own corner, as far as it fills each way.
        Rect2 fills = Fills;
        for (float y = Mathf.Floor(fills.Position.Y / size.Y) * size.Y; y < fills.End.Y; y += size.Y)
        {
            for (float x = Mathf.Floor(fills.Position.X / size.X) * size.X; x < fills.End.X; x += size.X)
                DrawWithinRoom(on, texture, new Rect2(new Vector2(x, y), size), whole);
        }
    }
}
