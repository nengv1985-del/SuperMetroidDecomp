using Engine.Content;
using Godot;

namespace Engine.World;

/// <summary>
/// The pictures of a room's tiles packed into a few large textures, so that the room is drawn in a few draw calls
/// rather than one for each tile: every picture the room shows, as each tile shows it, and the part of it drawn in front
/// of the room's things. Each page is one texture as a picture of the game is (<see cref="ContentLibrary.LoadTexture"/>):
/// the pictures, the maps of how their surfaces face, and their maps of regions, laid out alike. A picture is packed the
/// first time it is asked for; a room packs what it will show as it is loaded, and a picture asked for later (a block
/// as it breaks) is packed then, its page sent to the graphics card again once, before the next frame is drawn.
/// </summary>
/// <remarks>
/// Each picture lies in a cell of its own, with a border of one pixel of its own edge pixels around it, so that a
/// tile drawn at a place between pixels never reads its neighbour's. Whatever reads past a picture's edge on purpose
/// finds where its cell lies (<see cref="Cell"/>, <see cref="Inset"/>) rather than reading the border.
/// <para>
/// Where the assets have high-detail copies of their pictures (<see cref="ContentLibrary.DetailScale"/>), each page's
/// pictures are drawn from a second image that many times larger, which its texture draws in place of the page at the
/// page's size: every region, cell and inset stays in the pictures' own pixels. A tile with no copy of its own is
/// enlarged as it is, and a copy of another scale is enlarged or reduced to the page's.
/// </para>
/// </remarks>
public sealed class TileAtlas
{
    /// <summary>The pixels across a page, and down it.</summary>
    private const int PageSize = 512;

    /// <summary>The pixels of border about each picture.</summary>
    public const int Inset = 1;

    private readonly ContentLibrary _content;
    private readonly int _pictureSize;
    private readonly int _cellsAcross;
    private readonly int _detail;
    private readonly List<Page> _pages = [];
    private readonly Dictionary<string, (Page Page, Rect2 Region)> _placed = new(StringComparer.Ordinal);
    private bool _sending;

    /// <summary>An atlas of pictures <paramref name="pictureSize"/> pixels square, read from <paramref name="content"/>.</summary>
    public TileAtlas(ContentLibrary content, int pictureSize)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pictureSize);
        _content = content;
        _pictureSize = pictureSize;
        _detail = content.DetailScale;
        Cell = pictureSize + 2 * Inset;
        _cellsAcross = PageSize / Cell;
        if (_cellsAcross == 0)
            throw new ArgumentOutOfRangeException(nameof(pictureSize), $"Pictures {pictureSize} pixels square do not fit a page of {PageSize}.");
    }

    /// <summary>The pixels across each picture's cell, its border included: the cells lie in a grid of them from each page's corner.</summary>
    public int Cell { get; }

    /// <summary>
    /// The page the picture at <paramref name="path"/> lies on, as a texture to draw with, and the part of it the
    /// picture is; packed now if it never was.
    /// </summary>
    /// <exception cref="ContentException">The picture is not the atlas's size.</exception>
    public (Texture2D Page, Rect2 Region) Get(string path)
    {
        if (_placed.TryGetValue(path, out (Page Page, Rect2 Region) known))
            return (known.Page.Texture, known.Region);
        ContentLibrary.PictureSurfaces surfaces = _content.TileSurfaces(path);
        if (surfaces.Picture.GetWidth() != _pictureSize || surfaces.Picture.GetHeight() != _pictureSize)
            throw new ContentException(path, $"is {surfaces.Picture.GetWidth()} by {surfaces.Picture.GetHeight()}, not a tile's {_pictureSize} square.");

        if (_pages.Count == 0 || _pages[^1].Used == _cellsAcross * _cellsAcross)
            _pages.Add(new Page(_detail));
        Page page = _pages[^1];
        int cell = page.Used++;
        var at = new Vector2I(cell % _cellsAcross * Cell, cell / _cellsAcross * Cell);
        Put(page.Picture, surfaces.Picture, at, _pictureSize, Inset);
        Put(page.Surface, surfaces.Surface, at, _pictureSize, Inset);
        if (surfaces.Regions is { } regions)
            Put(page.Regions, regions, at, _pictureSize, Inset);
        if (page.Detail is { } detail)
            Put(detail, DetailOf(surfaces), at * _detail, _pictureSize * _detail, Inset * _detail);
        page.Changed = true;
        Send();

        var region = new Rect2(at.X + Inset, at.Y + Inset, _pictureSize, _pictureSize);
        _placed[path] = (page, region);
        return (page.Texture, region);
    }

    /// <summary>Packs every picture of <paramref name="paths"/> not yet packed.</summary>
    public void Pack(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        foreach (string path in paths)
            Get(path);
    }

    /// <summary>
    /// The picture of <paramref name="surfaces"/> as the detail page draws it, <see cref="_detail"/> times its size: its
    /// high-detail copy, or the picture, made that size by nearest neighbour where it is not.
    /// </summary>
    private Image DetailOf(ContentLibrary.PictureSurfaces surfaces)
    {
        int size = _pictureSize * _detail;
        Image source = surfaces.Detail ?? surfaces.Picture;
        if (source.GetWidth() == size && source.GetHeight() == size)
            return source;
        var made = (Image)source.Duplicate();
        made.Resize(size, size, Image.Interpolation.Nearest);
        return made;
    }

    /// <summary>
    /// Puts <paramref name="picture"/>, <paramref name="size"/> pixels square and four bytes a pixel as every picture of
    /// a tile is read (<see cref="ContentLibrary.TileSurfaces"/>), on <paramref name="page"/> at <paramref name="at"/>,
    /// its cell's border, <paramref name="inset"/> pixels deep, its own edge pixels.
    /// </summary>
    private static void Put(Image page, Image picture, Vector2I at, int size, int inset)
    {
        int last = size - 1;
        var inside = new Vector2I(at.X + inset, at.Y + inset);
        page.BlitRect(picture, new Rect2I(0, 0, size, size), inside);
        for (int deep = 0; deep < inset; deep++)
        {
            page.BlitRect(picture, new Rect2I(0, 0, size, 1), new Vector2I(inside.X, at.Y + deep));
            page.BlitRect(picture, new Rect2I(0, last, size, 1), new Vector2I(inside.X, inside.Y + size + deep));
            page.BlitRect(picture, new Rect2I(0, 0, 1, size), new Vector2I(at.X + deep, inside.Y));
            page.BlitRect(picture, new Rect2I(last, 0, 1, size), new Vector2I(inside.X + size + deep, inside.Y));
        }

        page.FillRect(new Rect2I(at.X, at.Y, inset, inset), picture.GetPixel(0, 0));
        page.FillRect(new Rect2I(inside.X + size, at.Y, inset, inset), picture.GetPixel(last, 0));
        page.FillRect(new Rect2I(at.X, inside.Y + size, inset, inset), picture.GetPixel(0, last));
        page.FillRect(new Rect2I(inside.X + size, inside.Y + size, inset, inset), picture.GetPixel(last, last));
    }

    /// <summary>Has the pages changed since they were last sent sent to the graphics card before the next frame is drawn, once.</summary>
    private void Send()
    {
        if (_sending)
            return;
        _sending = true;
        RenderingServer.FramePreDraw += SendChanged;
    }

    /// <summary>Sends every page changed since it was last sent to the graphics card.</summary>
    private void SendChanged()
    {
        RenderingServer.FramePreDraw -= SendChanged;
        _sending = false;
        foreach (Page page in _pages)
        {
            if (!page.Changed)
                continue;
            page.Changed = false;
            // A detail page is sent past the texture's own check of its size, which is the page's
            // (ContentLibrary.DetailScale): the renderer takes the larger image and keeps the size the texture says.
            if (page.Detail is { } detail)
                RenderingServer.Texture2DUpdate(page.PictureTexture.GetRid(), detail, 0);
            else
                page.PictureTexture.Update(page.Picture);
            page.SurfaceTexture.Update(page.Surface);
            page.RegionsTexture.Update(page.Regions);
        }
    }

    /// <summary>
    /// One page: its three images, its detail image where the pictures have high-detail copies, the textures made of them,
    /// and how many of its cells are taken.
    /// </summary>
    private sealed class Page
    {
        /// <summary>A page whose pictures are drawn <paramref name="detail"/> times larger than they are (1 for as they are).</summary>
        public Page(int detail)
        {
            Picture = Image.CreateEmpty(PageSize, PageSize, false, Image.Format.Rgba8);
            Surface = Image.CreateEmpty(PageSize, PageSize, false, Image.Format.Rgba8);
            Regions = Image.CreateEmpty(PageSize, PageSize, false, Image.Format.Rgba8);
            // A picture without a map of regions lies all in the first, which a map shows as white.
            Regions.Fill(Colors.White);
            if (detail > 1)
            {
                Detail = Image.CreateEmpty(PageSize * detail, PageSize * detail, false, Image.Format.Rgba8);
                PictureTexture = ImageTexture.CreateFromImage(Detail);
                PictureTexture.SetSizeOverride(new Vector2I(PageSize, PageSize));
                ContentLibrary.MarkDetailed(PictureTexture);
            }
            else
            {
                PictureTexture = ImageTexture.CreateFromImage(Picture);
            }

            SurfaceTexture = ImageTexture.CreateFromImage(Surface);
            RegionsTexture = ImageTexture.CreateFromImage(Regions);
            Texture = new CanvasTexture
            {
                DiffuseTexture = PictureTexture,
                NormalTexture = SurfaceTexture,
                SpecularTexture = RegionsTexture,
                SpecularColor = Colors.Black,
            };
        }

        public Image Picture { get; }

        /// <summary>The pictures drawn larger, which the page's texture draws; null for a page drawn as its pictures are.</summary>
        public Image? Detail { get; }

        public Image Surface { get; }

        public Image Regions { get; }

        public ImageTexture PictureTexture { get; }

        public ImageTexture SurfaceTexture { get; }

        public ImageTexture RegionsTexture { get; }

        public CanvasTexture Texture { get; }

        public int Used { get; set; }

        public bool Changed { get; set; }
    }
}
