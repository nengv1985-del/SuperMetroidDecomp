using Engine.Content;
using Engine.Core;
using Engine.Ui;
using Godot;

namespace Game.Menus;

/// <summary>
/// The options menu's pages as a page of the pause screen (#4692), drawn with the pieces the pause screen's own pictures
/// are cut into (<see cref="IPageRing.OptionsPictures"/>), after the mock-up a player drafted for it: the pause screen's
/// frame and grid, as wide as the display lets it be and down to the bar of buttons at the foot, its name in the gap of
/// the frame's top as an area's is; and a page's rows in boxes framed as the equipment page frames its own, a box for each
/// group of rows, headed with the group's name. The boxes stand in as many columns as the widest of them lets the frame
/// hold, all as wide, each column taking them in order while they fit, spread evenly down it; the last takes the rest,
/// and where they reach past the frame the boxes move up and down beneath it to show the row chosen. Its words are the
/// pause screen's: one colour, without the menus' shadow. A row that is on or off is the equipment page's label, lit
/// while it is on and dim while it is off, its field the label's colour and its bullet the label's; any other row is a bullet and a name, with a level at its right as a slider
/// and any other setting between the brackets of the reserves' mode, the brackets of a box standing in one column. A
/// row under another (a sub-item) is joined to it by a line ending in an arrow where its bullet would be, in the lit
/// label's colour, and shows its setting between the brackets, whatever kind it is. The equipment page's selector stands
/// about the row chosen. Nothing of it is the cartridge's.
/// </summary>
public sealed class PauseOptionsLook : IOptionsLook
{
    /// <summary>A character's cell, which every piece is laid out in.</summary>
    private const int Cell = 8;

    /// <summary>The middle of the standard screen across, which the frame and its name stand about.</summary>
    private const int Middle = OptionsMenuLook.ScreenWidth / 2;

    /// <summary>How tall the frame is, in cells, from the screen's top: its last row lies under the bar.</summary>
    private const int FrameCells = 25;

    /// <summary>The least room left between the boxes, and between them and the frame's sides.</summary>
    private const int Gap = 4;

    /// <summary>The room between the frame's name and the ends of its gap, as an area's name has.</summary>
    private const int TitleRoom = Cell;

    /// <summary>The room either side of a box's heading in its field.</summary>
    private const int HeadingRoom = 4;

    /// <summary>Where a row's name stands from its start: past the bullet's cell and two pixels, as the equipment page's labels are lettered.</summary>
    private const int NameIndent = Cell + 2;

    /// <summary>
    /// How far a bullet stands above its cell. The equipment page's bullet is laid out beside its own short
    /// letters, two pixels down their cell; the menus' letters begin at its top. A pixel up, it stands beside them.
    /// </summary>
    private const int BulletRise = 1;

    /// <summary>The least room between a row's name and its setting, and after the name of a label.</summary>
    private const int SettingRoom = Cell;

    /// <summary>The room inside the brackets about a setting, before its words and after them, as the reserves' mode has.</summary>
    private const int OpenRoom = 4, CloseRoom = 3;

    /// <summary>
    /// A slider: the least length of its line, the room between the line and the minus and plus at its ends, and the row
    /// of the cell the line is drawn along, the middle of the letters.
    /// </summary>
    private const int SliderLeast = 5 * Cell, SliderRoom = 1, SliderLine = 3;

    /// <summary>
    /// The line joining a row to one under it, in the cell of the lower row's bullet: the column it comes down, the row
    /// it turns along, where its arrow starts and how many columns the arrow is, narrowing to its point.
    /// </summary>
    private const int JoinColumn = 2, JoinRow = 3, ArrowStart = 5, ArrowLength = 3;

    /// <summary>How a held row is shown: at half its brightness, as the options' own lists show it.</summary>
    private static readonly Color Held = new(0.5f, 0.5f, 0.5f);

    private readonly GameSession _session;
    private readonly IPageRing _ring;
    private readonly DataNode _pictures;
    private readonly Color _letters;
    private readonly Color _joins;
    private readonly ScreenLayer _layer;
    private readonly ScreenCover _backdrop;
    private readonly List<Node> _parts = [];
    private readonly List<Control> _rows = [];
    private readonly List<Rect2I> _rowPlaces = [];
    private readonly List<int> _rowBoxes = [];
    private readonly List<Rect2I> _boxes = [];
    private OptionsPage? _page;
    private IReadOnlyList<OptionsRow> _shown = [];
    private Control? _plane;
    private NinePatchRect? _selector;
    private int _row;
    private int _scroll;
    private int _viewHeight;
    private int _planeHeight;

    /// <summary>How far either side of the middle the frame reaches, which the display's width decides.</summary>
    private int _reach;

    /// <summary>The look laid over <paramref name="owner"/> at <paramref name="depth"/> among the screen's layers, as a page of <paramref name="ring"/>.</summary>
    public PauseOptionsLook(Node owner, GameSession session, IPageRing ring, int depth)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _ring = ring ?? throw new ArgumentNullException(nameof(ring));
        _pictures = ring.OptionsPictures;
        _letters = new Color(_pictures.Text("letters"));
        _joins = new Color(_pictures.Get("label").Get("lit").Text("field"));
        _layer = new ScreenLayer { Name = "Screen", Layer = depth };
        owner.AddChild(_layer);
        _backdrop = new ScreenCover { Name = "Backdrop", Color = ring.Backdrop };
        _layer.AddChild(_backdrop);
    }

    /// <summary>How a row shows what it is set to.</summary>
    private enum Setting
    {
        /// <summary>As a label, lit or dim.</summary>
        Label,

        /// <summary>As a slider.</summary>
        Slider,

        /// <summary>Between the brackets.</summary>
        Bracketed,

        /// <summary>Not at all: a row that opens a page, does something, or leaves.</summary>
        None,
    }

    /// <inheritdoc/>
    public void Show(OptionsPage page, IReadOnlyList<OptionsRow> rows, int row)
    {
        _page = page ?? throw new ArgumentNullException(nameof(page));
        _shown = rows ?? throw new ArgumentNullException(nameof(rows));
        (_row, _scroll) = (row, 0);
        Lay();
    }

    /// <inheritdoc/>
    public void ShowValues()
    {
        // The brackets of a box stand in one column, as wide as the widest setting between them.
        var widest = new int[_boxes.Count];
        for (int row = 0; row < _rows.Count; row++)
        {
            if (SettingOf(_shown[row]) == Setting.Bracketed)
                widest[_rowBoxes[row]] = Math.Max(widest[_rowBoxes[row]], WordsWidth(_shown[row].Shows()));
        }

        for (int row = 0; row < _rows.Count; row++)
            ShowRow(_rows[row], _shown[row], _rowPlaces[row].Size.X, widest[_rowBoxes[row]], SliderStart(row));
    }

    /// <inheritdoc/>
    public void Choose(int row)
    {
        _row = row;
        Rect2I place = _rowPlaces[row], box = _boxes[_rowBoxes[row]];

        // The boxes move no further than it takes to show the row, and its box's heading or foot where it is the first or last.
        int top = place.Position.Y == box.Position.Y + Cell ? box.Position.Y : place.Position.Y - 1;
        int bottom = place.End.Y == box.End.Y - Cell ? box.End.Y : place.End.Y + 1;
        _scroll = Math.Clamp(Math.Clamp(_scroll, bottom - _viewHeight, top), 0, Math.Max(0, _planeHeight - _viewHeight));
        (_plane ?? throw NotShown()).Position = new Vector2(0, -_scroll);

        // The selector stands about the row, a pixel out, its own bullet over the row's.
        NinePatchRect selector = _selector ?? throw NotShown();
        selector.Position = new Vector2(place.Position.X - 1, place.Position.Y - 1);
        selector.Size = new Vector2(place.Size.X + 2, selector.RegionRect.Size.Y);
    }

    /// <inheritdoc/>
    public void Step(int row)
    {
        // A window set to another shape gives the frame another width: the page is laid out again for it.
        if (Reach() != _reach)
            Lay();
    }

    /// <summary>How far either side of the middle the frame reaches on the display as it is: whole cells, within it.</summary>
    private int Reach() => Math.Max(Middle, (int)((Middle - ScreenLayer.WholeDisplayAround(_backdrop).Position.X) / Cell) * Cell);

    /// <summary>How <paramref name="row"/> shows what it is set to: a sub-item between the brackets whatever it is.</summary>
    private static Setting SettingOf(OptionsRow row)
    {
        if (row.Sub)
            return row.Shows().Length > 0 ? Setting.Bracketed : Setting.None;
        if (row.IsOn is not null)
            return Setting.Label;
        if (row.Level is not null)
            return Setting.Slider;
        return row.Shows().Length > 0 ? Setting.Bracketed : Setting.None;
    }

    /// <summary>Lays out the page shown: the frame and its name, the boxes and their rows, the bar, and the selector on the row chosen.</summary>
    private void Lay()
    {
        OptionsPage page = _page ?? throw NotShown();
        foreach (Node part in _parts)
            part.QueueFree();
        _parts.Clear();
        _rows.Clear();
        _rowPlaces.Clear();
        _rowBoxes.Clear();
        _boxes.Clear();

        _reach = Reach();
        int left = Middle - _reach, width = 2 * _reach;
        Add(new NinePatchRect
        {
            Name = "Frame", Texture = Picture("frame"), Position = new Vector2(left, 0), Size = new Vector2(width, FrameCells * Cell),
            PatchMarginLeft = Cell, PatchMarginTop = Cell, PatchMarginRight = Cell, PatchMarginBottom = Cell,
            AxisStretchHorizontal = NinePatchRect.AxisStretchMode.Tile, AxisStretchVertical = NinePatchRect.AxisStretchMode.Tile,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        AddTitle(page.Heading);

        // The boxes stand within the frame's edges, above the bar, which lies over the frame's last row.
        Node2D bar = Add(_ring.OptionsBar());

        // The page's words stand at the top of the frame, a line above its boxes.
        IReadOnlyList<string> notice = page.Notice is { } words ? OptionsMenuLook.Wrapped(words, (width - 2 * Cell - 2 * Gap) / Cell) : [];
        for (int line = 0; line < notice.Count; line++)
            Add(Words($"Notice{line}", notice[line], Middle - WordsWidth(notice[line]) / 2, (line + 2) * Cell));
        int noticeHeight = notice.Count > 0 ? (notice.Count + 2) * Cell : 0;
        var view = new Control
        {
            Name = "View", ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(left + Cell, Cell + noticeHeight), Size = new Vector2(width - 2 * Cell, (int)bar.Position.Y - 2 * Cell - noticeHeight),
        };
        _layer.MoveChild(Add(view), bar.GetIndex());
        _viewHeight = (int)view.Size.Y;
        _plane = new Control { Name = "Boxes", MouseFilter = Control.MouseFilterEnum.Ignore };
        view.AddChild(_plane);
        LayBoxes(_plane, (int)view.Size.X);
        AddJoins(_plane);

        Texture2D selector = Picture("selector");
        _selector = new NinePatchRect
        {
            Name = "Selector", Texture = selector, RegionRect = ContentLibrary.ImageOf(selector).GetUsedRect(),
            PatchMarginLeft = Cell, PatchMarginTop = 1, PatchMarginRight = 1, PatchMarginBottom = 1,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _plane.AddChild(_selector);
        ShowValues();
        Choose(_row);
    }

    /// <summary>The frame's name in the gap of its top, between the gap's ends, in the middle.</summary>
    private void AddTitle(string heading)
    {
        int words = WordsWidth(heading);
        int width = 2 * (Cell + TitleRoom) + words;
        int x = Middle - width / 2;
        Add(new NinePatchRect
        {
            Name = "Title", Texture = Picture("title"), Position = new Vector2(x, 0), Size = new Vector2(width, Cell),
            PatchMarginLeft = Cell, PatchMarginRight = Cell, AxisStretchHorizontal = NinePatchRect.AxisStretchMode.Tile,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        Add(Words("TitleWords", heading, x + Cell + TitleRoom));
    }

    /// <summary>
    /// Lays a box for each group of rows on <paramref name="plane"/>, <paramref name="width"/> across: in as many columns as
    /// the widest box lets stand side by side, all as wide, each column taking the boxes in order while they fit and
    /// spreading them evenly down it, the last taking the rest one under another, no closer than the least room.
    /// </summary>
    private void LayBoxes(Control plane, int width)
    {
        var groups = new List<(string? Heading, int First, int Count)>();
        for (int row = 0; row < _shown.Count; row++)
        {
            if (row == 0 || _shown[row].Group != _shown[row - 1].Group)
                groups.Add((_shown[row].Group, row, 0));
            groups[^1] = (groups[^1].Heading, groups[^1].First, groups[^1].Count + 1);
        }

        int narrowest = groups.Max(group => MinimumWidth(group.First, group.Count)) + 2 * Cell;
        int columns = Math.Clamp((width - Gap) / (narrowest + Gap), 1, groups.Count);
        int boxWidth = (width - (columns + 1) * Gap) / columns;
        int Height((string? Heading, int First, int Count) group) => (group.Count + 2) * Cell;

        int next = 0;
        _planeHeight = 0;
        for (int column = 0; column < columns; column++)
        {
            int first = next, height = 0;
            while (next < groups.Count && (column == columns - 1 || height + Height(groups[next]) <= _viewHeight))
                height += Height(groups[next++]);
            int count = next - first;
            float spread = Math.Max(Gap, (_viewHeight - height) / (float)(count + 1));
            int x = Gap + column * (boxWidth + Gap), y = 0;
            for (int at = 0; at < count; at++)
            {
                (string? heading, int firstRow, int rows) = groups[first + at];
                int top = y + (int)MathF.Round(spread * (at + 1));
                var box = new Rect2I(x, top, boxWidth, Height(groups[first + at]));
                AddBox(plane, box, heading);
                _boxes.Add(box);
                for (int row = 0; row < rows; row++)
                {
                    var place = new Rect2I(x + Cell, top + Cell * (row + 1), boxWidth - 2 * Cell, Cell);
                    var holder = new Control { Name = $"Row{firstRow + row + 1}", Position = place.Position, MouseFilter = Control.MouseFilterEnum.Ignore };
                    plane.AddChild(holder);
                    _rows.Add(holder);
                    _rowPlaces.Add(place);
                    _rowBoxes.Add(_boxes.Count - 1);
                }

                y += box.Size.Y;
            }

            _planeHeight = Math.Max(_planeHeight, y + (int)MathF.Round(spread * (count + 1)));
        }
    }

    /// <summary>A box at <paramref name="box"/>, headed with <paramref name="heading"/> in a field of the box's black over the middle of its top, where it has one.</summary>
    private void AddBox(Control plane, Rect2I box, string? heading)
    {
        plane.AddChild(new NinePatchRect
        {
            Name = $"Box{heading}", Texture = Picture("box"), Position = box.Position, Size = box.Size,
            PatchMarginLeft = Cell, PatchMarginTop = Cell, PatchMarginRight = Cell, PatchMarginBottom = Cell,
            AxisStretchHorizontal = NinePatchRect.AxisStretchMode.Tile, AxisStretchVertical = NinePatchRect.AxisStretchMode.Tile,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        if (heading is null)
            return;
        int words = WordsWidth(heading);
        int x = box.Position.X + (box.Size.X - words) / 2;
        plane.AddChild(new TextureRect
        {
            Name = $"Heading{heading}", Texture = Picture("heading"), Position = new Vector2(x - HeadingRoom, box.Position.Y),
            Size = new Vector2(words + 2 * HeadingRoom, Cell), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Tile, TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        plane.AddChild(Words($"HeadingWords{heading}", heading, x, box.Position.Y));
    }

    /// <summary>
    /// The lines that join each row to the rows under it (its sub-items): down the column of their bullets from the row
    /// above, turning to an arrow at each, and ending at the last.
    /// </summary>
    private void AddJoins(Control plane)
    {
        for (int row = 0; row < _shown.Count; row++)
        {
            if (!_shown[row].Sub)
                continue;
            bool last = row + 1 == _shown.Count || !_shown[row + 1].Sub || _rowBoxes[row + 1] != _rowBoxes[row];
            Vector2I at = _rowPlaces[row].Position;
            AddLine(plane, at.X + JoinColumn, at.Y, 1, last ? JoinRow + 1 : Cell);
            AddLine(plane, at.X + JoinColumn + 1, at.Y + JoinRow, ArrowStart - JoinColumn - 1, 1);
            for (int column = 0; column < ArrowLength; column++)
            {
                int reach = ArrowLength - 1 - column;
                AddLine(plane, at.X + ArrowStart + column, at.Y + JoinRow - reach, 1, 2 * reach + 1);
            }
        }
    }

    private void AddLine(Control plane, int x, int y, int width, int height) => plane.AddChild(new ColorRect
    {
        Name = "Join", Color = _joins, Position = new Vector2(x, y), Size = new Vector2(width, height), MouseFilter = Control.MouseFilterEnum.Ignore,
    });

    /// <summary>
    /// The least the rows <paramref name="count"/> from <paramref name="first"/> take across, as one box's: each its
    /// bullet and name and its setting as it now stands; a slider its least length past the longest name of the sliders.
    /// </summary>
    private int MinimumWidth(int first, int count)
    {
        IEnumerable<OptionsRow> rows = _shown.Skip(first).Take(count);
        int names = rows.Where(row => SettingOf(row) == Setting.Slider).Select(row => WordsWidth(row.Name)).DefaultIfEmpty(0).Max();
        return rows.Max(row => NameIndent + WordsWidth(row.Name) + SettingRoom + SettingOf(row) switch
        {
            Setting.Slider => names - WordsWidth(row.Name) + 2 * (Cell + SliderRoom) + SliderLeast,
            Setting.Bracketed => BracketedWidth(WordsWidth(row.Shows())),
            _ => 0,
        });
    }

    /// <summary>Where the sliders of <paramref name="row"/>'s box start, past the longest of their names, so that they stand in one column.</summary>
    private int SliderStart(int row)
    {
        int names = Enumerable.Range(0, _shown.Count)
            .Where(each => _rowBoxes[each] == _rowBoxes[row] && SettingOf(_shown[each]) == Setting.Slider)
            .Select(each => WordsWidth(_shown[each].Name)).DefaultIfEmpty(0).Max();
        return NameIndent + names + SettingRoom;
    }

    /// <summary>
    /// Shows <paramref name="row"/> in <paramref name="holder"/>, <paramref name="width"/> across, as it now stands: the
    /// label lit or dim, or its bullet (a sub-item's is the arrow joining it to the row above), its name and its setting,
    /// between brackets as wide as <paramref name="field"/> or as a slider from <paramref name="sliderStart"/>; held, at
    /// half its brightness.
    /// </summary>
    private void ShowRow(Control holder, OptionsRow row, int width, int field, int sliderStart)
    {
        foreach (Node part in holder.GetChildren())
        {
            holder.RemoveChild(part);
            part.QueueFree();
        }

        holder.Modulate = row.Locked?.Invoke() == true ? Held : Colors.White;
        Setting setting = SettingOf(row);
        if (setting == Setting.Label)
        {
            DataNode label = _pictures.Get("label").Get(row.IsOn!() ? "lit" : "dim");
            holder.AddChild(new ColorRect
            {
                Name = "Label", Color = new Color(label.Text("field")), Size = new Vector2(width, Cell), MouseFilter = Control.MouseFilterEnum.Ignore,
            });
            holder.AddChild(Bullet(label));
            holder.AddChild(OptionsMenuLook.Lettered("Name", row.Name, new Color(label.Text("letters")), NameIndent, 0));
            return;
        }

        if (!row.Sub)
            holder.AddChild(Bullet(_pictures.Get("label").Get("lit")));
        holder.AddChild(Words("Name", row.Name, NameIndent));
        if (setting == Setting.Slider)
            ShowSlider(holder, row.Level!(), sliderStart, width);
        else if (setting == Setting.Bracketed)
            ShowBracketed(holder, row.Shows(), field, width);
    }

    /// <summary>
    /// Shows a level <paramref name="share"/> full, from none to one, as a slider from <paramref name="x"/> to
    /// <paramref name="end"/>: a minus, a line with the knob along it as far as the level is, and a plus.
    /// </summary>
    private void ShowSlider(Control holder, float share, int x, int end)
    {
        holder.AddChild(Words("Minus", "-", x));
        holder.AddChild(Words("Plus", "+", end - Cell));
        int from = x + Cell + SliderRoom, length = end - Cell - SliderRoom - from;
        holder.AddChild(new ColorRect
        {
            Name = "Line", Color = _letters, Position = new Vector2(from, SliderLine), Size = new Vector2(length, 1),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        Texture2D knob = Picture("knob");
        int travel = length - knob.GetWidth();
        holder.AddChild(Placed("Knob", knob, from + (int)MathF.Round(Math.Clamp(share, 0, 1) * travel)));
    }

    /// <summary>Shows <paramref name="words"/> at the right of the brackets, which hold <paramref name="field"/> across and end at <paramref name="end"/>.</summary>
    private void ShowBracketed(Control holder, string words, int field, int end)
    {
        Texture2D open = Bracket("open"), close = Bracket("close");
        int closeX = end - close.GetWidth();
        holder.AddChild(Placed("Open", open, end - BracketedWidth(field)));
        holder.AddChild(Words("Setting", words, closeX - CloseRoom - WordsWidth(words)));
        holder.AddChild(Placed("Close", close, closeX));
    }

    /// <summary>Brackets holding <paramref name="field"/> across, with their room, across.</summary>
    private int BracketedWidth(int field) => Bracket("open").GetWidth() + OpenRoom + field + CloseRoom + Bracket("close").GetWidth();

    private static int WordsWidth(string words) => words.Length * OptionsMenuLook.CellWidth;

    /// <summary>Words in the page's colour, without a shadow, the corner of their first cell at (<paramref name="x"/>, <paramref name="y"/>): by itself, the top of a row.</summary>
    private Label Words(string name, string words, int x, int y = 0) => OptionsMenuLook.Lettered(name, words, _letters, x, y);

    private Texture2D Bracket(string which) => _session.Content.LoadTexture(_pictures.Get("brackets").Text(which));

    private Texture2D Picture(string name) => _session.Content.LoadTexture(_pictures.Text(name));

    /// <summary>The bullet of <paramref name="label"/> at the start of a row, a pixel up beside the row's letters.</summary>
    private Sprite2D Bullet(DataNode label) => Placed("Bullet", _session.Content.LoadTexture(label.Text("bullet")), 0, -BulletRise);

    /// <summary>A picture with its corner at <paramref name="x"/> across a row, <paramref name="y"/> down from its top.</summary>
    private static Sprite2D Placed(string name, Texture2D picture, int x, int y = 0) => new()
    {
        Name = name, Texture = picture, Centered = false, Position = new Vector2(x, y), TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
    };

    /// <summary>Adds a part of the page shown to its layer, which goes as the page is laid out again.</summary>
    private T Add<T>(T part)
        where T : Node
    {
        _layer.AddChild(part);
        _parts.Add(part);
        return part;
    }

    private static InvalidOperationException NotShown() => new("The options page has not been shown.");
}
