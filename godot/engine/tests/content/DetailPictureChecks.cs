using Engine.Content;
using Engine.World;
using Godot;

namespace Engine.Tests.Content;

/// <summary>
/// Checks of the high-detail copies of pictures (<see cref="ContentLibrary.DetailFolder"/>): drawn in place of their
/// pictures at the pictures' own size, so that only how a picture looks changes, and never a size, region or box the
/// game plays by.
/// </summary>
public sealed class DetailPictureChecks
{
    private const int Width = 3, Height = 2, Scale = 6;

    /// <summary>The colour of the stored picture's pixel at (<paramref name="x"/>, <paramref name="y"/>): each its own.</summary>
    private static Color Stored(int x, int y) => Color.Color8((byte)(40 + x * 60), (byte)(30 + y * 120), 200);

    /// <summary>
    /// The colour of the high-detail copy's pixel at (<paramref name="x"/>, <paramref name="y"/>): its picture's pixel
    /// there, but for one pixel drawn in each square of <see cref="Scale"/>, the detail an artist adds.
    /// </summary>
    private static Color Detailed(int x, int y) =>
        x % Scale == 1 && y % Scale == 1 ? Color.Color8(255, 0, (byte)(x / Scale * 10 + y / Scale)) : Stored(x / Scale, y / Scale);

    private static byte[] Png(int width, int height, Func<int, int, Color> colour)
    {
        Image image = Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
                image.SetPixel(x, y, colour(x, y));
        }

        return image.SavePngToBuffer();
    }

    /// <summary>
    /// A folder with one picture, its name turned four ways, its copy at <paramref name="scale"/> where one is given and
    /// the copies' scale written where <paramref name="writeScale"/> says.
    /// </summary>
    private static TempAssets Assets(int? copyWidth = Width * Scale, int? copyHeight = Height * Scale, bool writeScale = true)
    {
        var assets = new TempAssets().WithBytes("pictures/plain.png", Png(Width, Height, Stored));
        assets.WithTurned("pictures/flipped.png", "pictures/plain.png", PictureTurn.FlipX);
        assets.WithTurned("pictures/quarter.png", "pictures/plain.png", PictureTurn.SwapAxes | PictureTurn.FlipX);
        if (writeScale)
            assets.With($"{ContentLibrary.DetailFolder}/{ContentLibrary.DetailScaleFile}", $"{Scale}\n");
        if (copyWidth is { } across && copyHeight is { } down)
        {
            string relative = Path.GetRelativePath(assets.Folder, assets.FileOf("pictures/plain.png"));
            string file = Path.Combine(assets.Folder, ContentLibrary.DetailFolder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, Png(across, down, (x, y) => Detailed(x * Width * Scale / across, y * Height * Scale / down)));
        }

        return assets;
    }

    private static Image Drawn(Texture2D texture) =>
        ((texture as CanvasTexture)?.DiffuseTexture ?? texture).GetImage();

    /// <summary>
    /// A picture with a copy is drawn from the copy, its texture saying it is the picture's size; whatever reads its
    /// pixels reads the picture's own.
    /// </summary>
    [Check]
    public void APicturesCopyIsDrawnInItsPlaceAtThePicturesSize()
    {
        using TempAssets assets = Assets();
        Expect.Equal(Scale, assets.Library.DetailScale);
        Texture2D texture = assets.Library.LoadTexture("pictures/plain.png");
        Expect.Equal(new Vector2(Width, Height), texture.GetSize());
        Texture2D diffuse = ((CanvasTexture)texture).DiffuseTexture!;
        Expect.Equal(new Vector2(Width, Height), diffuse.GetSize());
        Expect.Equal(Width, diffuse.GetWidth());

        Image drawn = Drawn(texture);
        Expect.Equal(new Vector2I(Width * Scale, Height * Scale), drawn.GetSize());
        for (int y = 0; y < Height * Scale; y++)
        {
            for (int x = 0; x < Width * Scale; x++)
                Expect.Equal(Detailed(x, y), drawn.GetPixel(x, y), $"the drawn pixel at ({x}, {y})");
        }

        Image own = ContentLibrary.ImageOf(texture);
        Expect.Equal(new Vector2I(Width, Height), own.GetSize());
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
                Expect.Equal(Stored(x, y), own.GetPixel(x, y), $"the picture's own pixel at ({x}, {y})");
        }

        // Its reader may change what it reads without changing what the next reads.
        own.Fill(Colors.Black);
        Expect.Equal(Stored(0, 0), ContentLibrary.ImageOf(assets.Library.LoadPicture("pictures/plain.png")).GetPixel(0, 0));
    }

    /// <summary>A name that shows its picture turned draws the copy turned the same way, at the turned size.</summary>
    [Check]
    public void ACopyIsTurnedAsItsPicturesNameShowsIt()
    {
        using TempAssets assets = Assets();
        Texture2D flipped = assets.Library.LoadTexture("pictures/flipped.png");
        Expect.Equal(new Vector2(Width, Height), flipped.GetSize());
        Image drawn = Drawn(flipped);
        int last = Width * Scale - 1;
        for (int y = 0; y < Height * Scale; y++)
        {
            for (int x = 0; x < Width * Scale; x++)
                Expect.Equal(Detailed(last - x, y), drawn.GetPixel(x, y), $"the flipped pixel at ({x}, {y})");
        }

        Texture2D quarter = assets.Library.LoadTexture("pictures/quarter.png");
        Expect.Equal(new Vector2(Height, Width), quarter.GetSize());
        Expect.Equal(new Vector2I(Height * Scale, Width * Scale), Drawn(quarter).GetSize());
        Expect.Equal(new Vector2I(Height, Width), ContentLibrary.ImageOf(quarter).GetSize());
    }

    /// <summary>A copy that is not a whole number of times its picture's size, the same each way, is passed over.</summary>
    [Check]
    public void ACopyOfTheWrongSizeIsPassedOver()
    {
        foreach ((int across, int down) in new[] { (Width * Scale + 1, Height * Scale), (Width * 6, Height * 4), (Width, Height) })
        {
            using TempAssets assets = Assets(across, down);
            Texture2D texture = assets.Library.LoadTexture("pictures/plain.png");
            Expect.Equal(new Vector2I(Width, Height), Drawn(texture).GetSize(), $"the picture drawn with a copy of {across} by {down}");
        }
    }

    /// <summary>Without the file of the copies' scale, the copies are not drawn: the tree is as the extractor made it before.</summary>
    [Check]
    public void WithoutAScaleNoCopyIsDrawn()
    {
        using TempAssets assets = Assets(writeScale: false);
        Expect.Equal(1, assets.Library.DetailScale);
        Expect.Equal(new Vector2I(Width, Height), Drawn(assets.Library.LoadTexture("pictures/plain.png")).GetSize());
    }

    /// <summary>A copy at another whole scale than the tree's is drawn at its own.</summary>
    [Check]
    public void ACopyAtAnotherScaleIsDrawnAtItsOwn()
    {
        using TempAssets assets = Assets(Width * 2, Height * 2);
        Texture2D texture = assets.Library.LoadTexture("pictures/plain.png");
        Expect.Equal(new Vector2(Width, Height), texture.GetSize());
        Expect.Equal(new Vector2I(Width * 2, Height * 2), Drawn(texture).GetSize());
    }

    /// <summary>
    /// A tile packed where the tree has copies lies on its page at the same region, in the pictures' own pixels, as
    /// without: its page says it is the page's size, whatever it draws from.
    /// </summary>
    [Check]
    public void ATilesRegionIsInItsOwnPixelsWhereThePagesDrawCopies()
    {
        using var assets = new TempAssets().WithBytes("tiles/a.png", Png(8, 8, (x, y) => Stored(x % Width, y % Height)));
        using var plainAssets = new TempAssets().WithBytes("tiles/a.png", Png(8, 8, (x, y) => Stored(x % Width, y % Height)));
        assets.With($"{ContentLibrary.DetailFolder}/{ContentLibrary.DetailScaleFile}", $"{Scale}\n");

        (Texture2D page, Rect2 region) = new TileAtlas(assets.Library, 8).Get("tiles/a.png");
        (Texture2D plainPage, Rect2 plainRegion) = new TileAtlas(plainAssets.Library, 8).Get("tiles/a.png");
        Expect.Equal(plainRegion, region);
        Expect.Equal(plainPage.GetSize(), page.GetSize());
        Expect.Equal(plainPage.GetSize(), ((CanvasTexture)page).DiffuseTexture!.GetSize());
    }
}
