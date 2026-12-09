using Engine.Content;
using Engine.Shared;
using Godot;

namespace Engine.World.Objects;

/// <summary>
/// Parts of a room kept hidden on a display larger than the camera's view until the player has been in one of the
/// places that reveal it, and shown for good from then on: for a secret the cartridge hides only by the edges of its
/// screen, which a larger display would show. It covers what it hides with black, or, where black would stand out
/// against what is about it, with a picture of the room's own repeated (<see cref="Cover"/>, #4532), whatever the camera
/// shows: what it hides is to lie where the cartridge's camera never goes before a place that reveals it is reached. Revealed while
/// the room is played it fades away; found revealed as the room is entered, by progress, by where the player arrives or
/// by what reveals it then (<see cref="RevealedWhen"/>), it is not there at all. Its revealing is remembered in progress by its name, so it stays shown however the
/// room is left and come back to. Presentation alone: nothing of play reads it.
/// </summary>
/// <remarks>
/// What it hides (<see cref="Hides"/>) and the places that reveal it (<see cref="Reveals"/>) are given in the room's own
/// pixels; it stands at the room's corner. It is drawn over everything of the room, and no light falls on it: a cover of
/// the room's rock is as dark as the rock deep in it. A black cover lies under the room's liquid, its overlays and its fog,
/// which lie over the dark past the room's edges too, so it looks as that does (<see cref="RoomDepth.NotThere"/>, #4602);
/// a cover of the room's rock lies over them, as the rock would (<see cref="RoomDepth.HiddenUnderRock"/>, #4534).
/// </remarks>
public partial class HiddenArea : RoomObject
{
    /// <summary>How many updates it takes to fade away once revealed.</summary>
    private const int FadeUpdates = 15;

    /// <summary>What it hides until it is revealed, each a rectangle in the room's own pixels.</summary>
    [Export]
    public Godot.Collections.Array<Rect2I> Hides { get; set; } = [];

    /// <summary>The places that reveal it when the player's middle is within one, each a rectangle in the room's own pixels.</summary>
    [Export]
    public Godot.Collections.Array<Rect2I> Reveals { get; set; } = [];

    /// <summary>
    /// What reveals it, if true as the room is entered, wherever the player arrives: the Climb's escape route, revealed
    /// from Mother Brain's defeat on, so that it is there already as Samus comes to it in the escape (#4617). None for
    /// one revealed by its places alone.
    /// </summary>
    [Export]
    public Condition? RevealedWhen { get; set; }

    /// <summary>
    /// The picture it covers with, in the room's set of graphics (<c>{graphics}</c> in its path), laid again and again
    /// across what it hides from the room's corner, so its pattern keeps to the room's own; empty covers with black.
    /// </summary>
    [Export]
    public string Cover { get; set; } = "";

    /// <summary>The part of <see cref="Cover"/> laid again and again: the whole picture where it has no size.</summary>
    [Export]
    public Rect2I CoverPart { get; set; }

    /// <summary>
    /// Where the room's own tiles it covers with lie, whole tiles in the room's own pixels: those tiles, as they are
    /// shown, laid again and again across what it hides from the room's corner, so it is covered with the rock about it,
    /// its pattern of tiles kept, under the fog laid over the room as the tiles about it are (the Pit's shaft and chamber
    /// under its floor, #4554). None to cover with <see cref="Cover"/>.
    /// </summary>
    [Export]
    public Rect2I CoverFrom { get; set; }

    /// <inheritdoc/>
    public override bool MustBeRemembered => true;

    /// <summary>The picture it covers with; null for black.</summary>
    private Texture2D? _coverPicture;

    /// <summary>How much of the cover is left: 1 whole, 0 gone.</summary>
    private float _cover;

    /// <inheritdoc/>
    protected override void OnEnterRoom()
    {
        ZAsRelative = false;
        _coverPicture = Cover.Length > 0 ? Room.Content.LoadTexture(Cover) : null;
        // A picture of the room's rock lies over the fog, as over a low haze lying on the hidden floor. Black, or the room's
        // own tiles, looks as what lies past the room's edges does: under the room's liquid and what is laid over the
        // room, which lie over that dark too, with no edge between them.
        ZIndex = _coverPicture is not null ? RoomDepth.HiddenUnderRock : RoomDepth.NotThere;
        LightMask = 0;
        if (!IsRemembered && (PlayerIsInAReveal() || RevealedWhen?.IsTrue(Room) == true))
            Remember();
        _cover = IsRemembered ? 0 : 1;
        QueueRedraw();
    }

    /// <inheritdoc/>
    protected override void OnStep()
    {
        if (_cover <= 0)
            return;
        if (IsRemembered)
            _cover = Math.Max(0, _cover - 1f / FadeUpdates);
        else if (PlayerIsInAReveal())
            Remember();
        QueueRedraw();
    }

    /// <summary>Whether the player's middle is within one of the places that reveal it.</summary>
    private bool PlayerIsInAReveal()
    {
        PixelPosition player = Room.Player.Position;
        var at = new Vector2I(player.X.Whole, player.Y.Whole);
        foreach (Rect2I reveal in Reveals)
        {
            if (reveal.HasPoint(at))
                return true;
        }

        return false;
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        if (_cover <= 0)
            return;
        if (CoverFrom.HasArea())
        {
            DrawRoomTiles();
            return;
        }

        if (_coverPicture is not { } picture)
        {
            var black = new Color(0, 0, 0, _cover);
            foreach (Rect2I hidden in Hides)
                DrawRect(hidden, black);
            return;
        }

        Rect2I part = CoverPart.HasArea() ? CoverPart : new Rect2I(Vector2I.Zero, (Vector2I)picture.GetSize());
        var shade = new Color(1, 1, 1, _cover);
        foreach (Rect2I hidden in Hides)
        {
            // Each laying of the part from the room's corner that meets what it hides, cut to it.
            for (int top = hidden.Position.Y - Mathf.PosMod(hidden.Position.Y, part.Size.Y); top < hidden.End.Y; top += part.Size.Y)
            {
                for (int left = hidden.Position.X - Mathf.PosMod(hidden.Position.X, part.Size.X); left < hidden.End.X; left += part.Size.X)
                {
                    Rect2I shown = new Rect2I(left, top, part.Size.X, part.Size.Y).Intersection(hidden);
                    var from = new Rect2I(part.Position + shown.Position - new Vector2I(left, top), shown.Size);
                    DrawTextureRectRegion(picture, shown, from, shade, clipUV: ContentLibrary.ClipsRegion(picture));
                }
            }
        }
    }

    /// <summary>
    /// Covers what it hides with the room's tiles in <see cref="CoverFrom"/>, each tile of it the one that lies as far
    /// into that rectangle, counted again and again from the room's corner.
    /// </summary>
    private void DrawRoomTiles()
    {
        Terrain terrain = Room.Terrain;
        int size = terrain.TileSize;
        if (CoverFrom.Position.X % size != 0 || CoverFrom.Position.Y % size != 0 || CoverFrom.Size.X % size != 0 || CoverFrom.Size.Y % size != 0)
            throw new InvalidOperationException($"{Name}'s CoverFrom {CoverFrom} is not whole tiles of {size} pixels.");
        Vector2I from = CoverFrom.Position / size, across = CoverFrom.Size / size;
        var shade = new Color(1, 1, 1, _cover);
        foreach (Rect2I hidden in Hides)
        {
            for (int row = hidden.Position.Y / size; row * size < hidden.End.Y; row++)
            {
                for (int column = hidden.Position.X / size; column * size < hidden.End.X; column++)
                {
                    string picture = terrain.PictureShownAt(from.Y + Mathf.PosMod(row - from.Y, across.Y), from.X + Mathf.PosMod(column - from.X, across.X));
                    if (picture.Length == 0)
                        continue;
                    Rect2I shown = new Rect2I(column * size, row * size, size, size).Intersection(hidden);
                    var part = new Rect2I(shown.Position - new Vector2I(column * size, row * size), shown.Size);
                    Texture2D texture = Room.Content.LoadTexture(picture);
                    DrawTextureRectRegion(texture, shown, part, shade, clipUV: ContentLibrary.ClipsRegion(texture));
                }
            }
        }
    }
}
