using Engine.Actors.Components;
using Engine.Content;
using Engine.Shared;
using Engine.World;
using Godot;

namespace Game.Effects;

/// <summary>
/// Spores falling through a room as petals one by one (the experiment of #3999, in place of the cartridge's tiled
/// spore pictures): the same little petals, cut from the overlay's own pictures (its look file, as an
/// <see cref="OverlayEffect"/> reads it), each tumbling through its shapes as the pictures step, drifting down at the
/// look's own drift (a little faster or slower each) and swaying from side to side, lying in the room or on the screen
/// as the look says, drawn as the look blends and behind the room where it says so. Lying in the room, they fill all of
/// it from the start and fall through it, from its bottom round to its top, so wherever the view goes they are already
/// falling there; only those about the view are drawn. Where they start is chosen by a
/// generator of the effect's own, never the game's random number. Presentation alone: nothing of play reads it.
/// </summary>
public partial class FallingSpores : OverlayEffect
{
    /// <summary>One petal: where it is, which petal it is, how fast it falls and how it sways, and how far through its tumbling.</summary>
    private struct Petal
    {
        public Vector2 At;
        public int Kind;
        public float Fall;
        public float Sway;
        public float SwayPhase;
        public float Updates;
    }

    /// <summary>How many petals fall over a display's worth of the room (lying in the room, so many to each display's worth of it).</summary>
    private const int Petals = 90;

    /// <summary>How far a petal sways to each side at most, in pixels, and how quickly, in turns a second.</summary>
    private const float SwayMost = 5f, SwaySpeed = 0.35f;

    private readonly Random _chance = new();
    private readonly List<Petal> _petals = [];

    /// <summary>Each petal's shapes in the order it tumbles through them, and how many updates each is shown.</summary>
    private List<Texture2D[]> _kinds = [];
    private int _updatesEach = 10;
    private Vector2 _drift;
    private bool _followsRoom;
    private Room? _room;
    private PixelRect _view;

    /// <inheritdoc/>
    protected override void OnSetup(Room room)
    {
        _room = room;
        _petals.Clear();
        DataNode look = room.Content.ReadData(LookFile);
        FrameTimeline timeline = FrameTimeline.Read(look.Get("timeline"));
        ContentLibrary pictures = room.Session.Content.DrawnWith(room.Terrain.Graphics);
        _kinds = PetalsOf([.. timeline.Steps.Select(step => pictures.LoadTexture(step.Picture))]);
        _updatesEach = timeline.Steps[0].Updates;
        _drift = new Vector2(look.Get("drift").Distance("x").ToDisplay(), look.Get("drift").Distance("y").ToDisplay());
        _followsRoom = look.Distance("follows_room").ToDisplay() > 0;
        _ownLook = new CanvasItemMaterial { BlendMode = BlendOf(look, look.Text("blend")) };
        _ownDepth = look.Flag("behind") ? RoomDepth.BehindRoom : RoomDepth.Overlay;
        base.OnSetup(room);
    }

    private CanvasItemMaterial? _ownLook;
    private int _ownDepth;

    /// <inheritdoc/>
    protected override Look? Own => Look.InDepth;

    /// <summary>Drawn as the look blends.</summary>
    protected override Material? OwnMaterial => _ownLook;

    /// <summary>Behind the room where the look says so.</summary>
    protected override int OwnDepth => _ownDepth;

    /// <summary>The petals are lit by the room's lights as anything in it is.</summary>
    protected override int OwnLightMask => 1 | Engine.World.GlowLight.Mask;

    /// <summary>
    /// The petals in the overlay's pictures: each separate mark of the first picture, with the marks at the same place
    /// in the pictures after it, as one petal tumbling; one of each different tumble. Each picture's marks are found once,
    /// from its bytes: found again for every petal, a pixel at a time through the engine, they held the update the
    /// Dachora room came in on for 450 ms on the desktop, seconds on the handheld (#4584).
    /// </summary>
    private static List<Texture2D[]> PetalsOf(Texture2D[] frames)
    {
        Picture[] pictures = [.. frames.Select(frame =>
        {
            Texture2D own = frame is CanvasTexture { DiffuseTexture: { } diffuse } ? diffuse : frame;
            Image image = ContentLibrary.ImageOf(own);
            if (image.IsCompressed())
                image.Decompress();
            image.Convert(Image.Format.Rgba8);
            return new Picture(image.GetWidth(), image.GetHeight(), image.GetData());
        })];
        List<Rect2I>[] marks = [.. pictures.Select(Marks)];
        var kinds = new List<Texture2D[]>();
        var known = new HashSet<string>();
        foreach (Rect2I mark in marks[0])
        {
            // The same petal in each picture lies about the same place: the marks of each picture over the first's,
            // a pixel around it.
            var around = new Rect2I(mark.Position - Vector2I.One, mark.Size + Vector2I.One * 2);
            Image[] shapes = [.. pictures.Select((picture, at) => Cut(picture, marks[at].Where(other => other.Intersects(around)).Aggregate(around, (all, other) => all.Merge(other))))];
            string key = string.Join("|", shapes.Select(shape => Convert.ToBase64String(shape.GetData())));
            if (known.Add(key))
                kinds.Add([.. shapes.Select(shape => (Texture2D)ImageTexture.CreateFromImage(shape))]);
        }

        if (kinds.Count == 0)
            throw new InvalidOperationException("The spores' pictures hold no petal.");
        return kinds;
    }

    /// <summary>A picture's pixels, four bytes each (red, green, blue, clearness), row by row.</summary>
    private sealed record Picture(int Width, int Height, byte[] Pixels)
    {
        /// <summary>Whether the pixel at a place is not black.</summary>
        public bool Lit(int x, int y)
        {
            int at = (y * Width + x) * 4;
            return Pixels[at] > 0 || Pixels[at + 1] > 0 || Pixels[at + 2] > 0;
        }
    }

    /// <summary>The rectangles of a picture's separate marks: what is not black, its pixels touching, corners included.</summary>
    private static List<Rect2I> Marks(Picture picture)
    {
        int width = picture.Width, height = picture.Height;
        var seen = new bool[width * height];
        var marks = new List<Rect2I>();
        var open = new Stack<Vector2I>();
        for (int y0 = 0; y0 < height; y0++)
        {
            for (int x0 = 0; x0 < width; x0++)
            {
                if (seen[y0 * width + x0] || !picture.Lit(x0, y0))
                    continue;
                var rect = new Rect2I(x0, y0, 1, 1);
                open.Push(new Vector2I(x0, y0));
                seen[y0 * width + x0] = true;
                while (open.Count > 0)
                {
                    Vector2I at = open.Pop();
                    rect = rect.Expand(at).Expand(at + Vector2I.One);
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int x = at.X + dx, y = at.Y + dy;
                            if (x >= 0 && y >= 0 && x < width && y < height && !seen[y * width + x] && picture.Lit(x, y))
                            {
                                seen[y * width + x] = true;
                                open.Push(new Vector2I(x, y));
                            }
                        }
                    }
                }

                marks.Add(rect);
            }
        }

        return marks;
    }

    /// <summary>The part of a picture within a rectangle, kept to the picture, its black made clear.</summary>
    private static Image Cut(Picture picture, Rect2I rect)
    {
        rect = rect.Intersection(new Rect2I(0, 0, picture.Width, picture.Height));
        var part = new byte[rect.Size.X * rect.Size.Y * 4];
        for (int y = 0; y < rect.Size.Y; y++)
        {
            for (int x = 0; x < rect.Size.X; x++)
            {
                int from = ((rect.Position.Y + y) * picture.Width + rect.Position.X + x) * 4, to = (y * rect.Size.X + x) * 4;
                // Black is made clear: Godot's clear colour, white with no clearness left.
                if (picture.Lit(rect.Position.X + x, rect.Position.Y + y))
                    Array.Copy(picture.Pixels, from, part, to, 4);
                else
                    (part[to], part[to + 1], part[to + 2]) = (255, 255, 255);
            }
        }

        return Image.CreateFromData(rect.Size.X, rect.Size.Y, false, Image.Format.Rgba8, part);
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (_room is not { } room || _kinds.Count == 0)
            return;
        PixelRect view = room.Session.Shown.RectOf(room.Session.Camera);
        float updates = (float)delta * 60;
        Rect2 area = room.DrawnArea;
        if (_petals.Count == 0 && _followsRoom)
        {
            // Lying in the room, they fill all of it from the start, as many to a display's worth of it as fall on
            // the screen, as though they had been falling all along: wherever the view goes they are already there.
            int count = (int)Math.Ceiling(Petals * area.Size.X * area.Size.Y / (view.Width * view.Height));
            for (int i = 0; i < count; i++)
                _petals.Add(NewPetal(area.Position.X + (float)_chance.NextDouble() * area.Size.X, area.Position.Y + (float)_chance.NextDouble() * area.Size.Y));
        }
        else if (_petals.Count == 0)
        {
            // Lying on the screen, the first are spread over the whole view, as though they had been falling all along.
            for (int i = 0; i < Petals; i++)
                _petals.Add(NewPetal(view, anywhere: true));
        }
        else if (!_followsRoom)
        {
            // Lying on the screen, they move with the view.
            Vector2 moved = new(view.Left - _view.Left, view.Top - _view.Top);
            for (int i = 0; i < _petals.Count; i++)
                _petals[i] = _petals[i] with { At = _petals[i].At + moved };
        }

        _view = view;
        for (int i = 0; i < _petals.Count; i++)
        {
            Petal petal = _petals[i];
            petal.At += new Vector2(_drift.X, petal.Fall) * updates;
            petal.Updates += updates;
            if (_followsRoom)
            {
                // Lying in the room, a petal fallen out of its bottom falls again from its top, somewhere along it, and
                // one drifted out of a side comes in at the other.
                if (petal.At.Y > area.End.Y + 8)
                    petal = NewPetal(area.Position.X + (float)_chance.NextDouble() * area.Size.X, area.Position.Y - 8);
                else if (petal.At.X < area.Position.X - 16)
                    petal.At.X += area.Size.X + 32;
                else if (petal.At.X > area.End.X + 16)
                    petal.At.X -= area.Size.X + 32;
            }
            // Lying on the screen, one fallen past the view, or left behind by it, falls again from just above it.
            else if (petal.At.Y > view.Top + view.Height + 8 || petal.At.X < view.Left - 24 || petal.At.X > view.Left + view.Width + 24
                || petal.At.Y < view.Top - 40)
                petal = NewPetal(view, anywhere: false);
            _petals[i] = petal;
        }

        QueueRedraw();
    }

    /// <summary>A new petal lying on the screen: just above the view, or anywhere in it at the start.</summary>
    private Petal NewPetal(PixelRect view, bool anywhere) => NewPetal(
        view.Left - 16 + (float)_chance.NextDouble() * (view.Width + 32),
        anywhere ? view.Top + (float)_chance.NextDouble() * view.Height : view.Top - 4 - (float)_chance.NextDouble() * 24);

    /// <summary>A new petal at a place, of a kind, speed, sway and turn of its tumbling of its own.</summary>
    private Petal NewPetal(float x, float y)
    {
        return new Petal
        {
            At = new Vector2(x, y),
            Kind = _chance.Next(_kinds.Count),
            Fall = _drift.Y * (0.6f + (float)_chance.NextDouble() * 0.8f),
            Sway = SwayMost * (0.3f + 0.7f * (float)_chance.NextDouble()),
            SwayPhase = (float)_chance.NextDouble() * Mathf.Tau,
            Updates = (float)_chance.NextDouble() * _updatesEach * 3,
        };
    }

    /// <inheritdoc/>
    protected override void DrawOwn()
    {
        if (!IsActive)
            return;
        var at = new Vector2(Position.X, Position.Y);
        // Only those about the view are drawn: lying in the room, the rest of the room's are out of sight.
        var shown = new Rect2(_view.Left - 24, _view.Top - 24, _view.Width + 48, _view.Height + 48);
        foreach (Petal petal in _petals)
        {
            if (!shown.HasPoint(petal.At))
                continue;
            Texture2D[] tumble = _kinds[petal.Kind];
            Texture2D shape = tumble[(int)(petal.Updates / _updatesEach) % tumble.Length];
            float sway = Mathf.Sin(petal.SwayPhase + petal.Updates / 60f * SwaySpeed * Mathf.Tau) * petal.Sway;
            DrawTexture(shape, (petal.At + new Vector2(sway, 0) - at).Round());
        }
    }
}
