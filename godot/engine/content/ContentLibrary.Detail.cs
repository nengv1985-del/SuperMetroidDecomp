using Godot;

namespace Engine.Content;

/// <summary>
/// The high-detail copies of the tree's pictures: under <see cref="DetailFolder"/>, at the path its file lies at in the
/// tree, a picture may have a copy a whole number of times larger, which is drawn in its place at the picture's own size.
/// </summary>
/// <remarks>
/// <para>
/// A copy changes how a picture looks and nothing else. The texture made of it says it is the picture's size
/// (<see cref="ImageTexture.SetSizeOverride"/>), so every size, region and place the game reads from it, and every box it
/// plays by, is in the cartridge's pixels as before; and the game's picture is drawn at the window's resolution
/// (<see cref="Core.GamePicture"/>), so the copy's finer pixels show. Whatever reads a picture's pixels to work something
/// out from them (its outline, its colours) reads the picture's own, not the copy's (<see cref="ImageOf"/>).
/// </para>
/// <para>
/// The extractor writes a copy of every picture, enlarged by nearest neighbour, and says how much larger in
/// <see cref="DetailScaleFile"/>: drawn over, they are the game in high detail. A copy that is not a whole number of
/// times its picture's size, the same each way, is passed over with a warning, and the picture drawn as it is. A picture
/// laid over the tree from a folder of replacements (<see cref="ReplaceFrom"/>) has no copy.
/// </para>
/// </remarks>
public sealed partial class ContentLibrary
{
    /// <summary>The folder of the tree that holds the high-detail copies of its pictures.</summary>
    public const string DetailFolder = "hd";

    /// <summary>The file, in <see cref="DetailFolder"/>, that says how many times larger the copies were made: one line, the number.</summary>
    public const string DetailScaleFile = "scale.txt";

    /// <summary>What a texture drawn from a high-detail copy keeps of its picture's own pixels (<see cref="ImageOf"/>).</summary>
    private static readonly StringName PlainPixels = "content_plain_pixels";

    /// <summary>What marks a texture drawn from high-detail copies (<see cref="MarkDetailed"/>, <see cref="ClipsRegion"/>).</summary>
    private static readonly StringName Detailed = "content_detailed";

    /// <summary>
    /// How many times larger the tree's high-detail copies were made, as <see cref="DetailScaleFile"/> says; 1 where the
    /// tree has none. Whatever packs pictures together draws its copies at this scale (<see cref="World.TileAtlas"/>).
    /// </summary>
    public int DetailScale => _textures.DetailScale ??= ReadDetailScale();

    /// <summary>The scale <see cref="DetailScaleFile"/> says, or 1 where there is none or it says no whole number over 1.</summary>
    private int ReadDetailScale()
    {
        string file = Path.Combine(_root, DetailFolder, DetailScaleFile);
        if (!File.Exists(file))
            return 1;
        if (int.TryParse(File.ReadAllText(file).Trim(), out int scale) && scale >= 1 && scale <= 16)
            return scale;
        GD.PushWarning($"{file} says no scale from 1 to 16; the high-detail pictures are not drawn.");
        return 1;
    }

    /// <summary>
    /// The high-detail copy of the picture named <paramref name="path"/>, whose own pixels are <paramref name="picture"/>,
    /// read and turned as the name shows it; null where it has none, or one that is no whole number of times its size.
    /// </summary>
    private Image? ReadDetail(string path, Image picture)
    {
        if (DetailScale <= 1 || Replacement(path) is not null)
            return null;
        string relative = Path.GetRelativePath(_root, RequireFile(path));
        string file = Path.Combine(_root, DetailFolder, relative);
        if (!IsPresent(file))
            return null;

        Image? detail = Image.LoadFromFile(file);
        if (detail is null || detail.IsEmpty())
        {
            GD.PushWarning($"The high-detail picture {file} cannot be read; {path} is drawn as it is.");
            return null;
        }

        PictureTurns.Turn(detail, TurnOf(path));
        int width = picture.GetWidth(), height = picture.GetHeight();
        int across = detail.GetWidth(), down = detail.GetHeight();
        if (width == 0 || height == 0 || across % width != 0 || down % height != 0 || across / width != down / height || across / width < 2)
        {
            GD.PushWarning(
                $"The high-detail picture {file} is {across} by {down}, not a whole number of times {path}'s {width} by {height} " +
                "the same each way; it is drawn as it is.");
            return null;
        }

        return detail;
    }

    /// <summary>
    /// The texture a picture read as <paramref name="read"/> is drawn with: its high-detail copy where it has one, saying it
    /// is the picture's size, and keeping the picture's own pixels for whatever reads them (<see cref="ImageOf"/>); or the
    /// picture.
    /// </summary>
    private static Texture2D DiffuseOf(PictureSurfaces read)
    {
        if (read.Detail is not { } detail)
            return ImageTexture.CreateFromImage(read.Picture);
        ImageTexture texture = ImageTexture.CreateFromImage(detail);
        texture.SetSizeOverride(new Vector2I(read.Picture.GetWidth(), read.Picture.GetHeight()));
        texture.SetMeta(PlainPixels, read.Picture);
        MarkDetailed(texture);
        return texture;
    }

    /// <summary>
    /// Marks <paramref name="texture"/> as drawn from high-detail copies: larger than the size it says it is, which a
    /// region of it is drawn without clipping by (<see cref="ClipsRegion"/>).
    /// </summary>
    public static void MarkDetailed(Texture2D texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        texture.SetMeta(Detailed, true);
    }

    /// <summary>
    /// Whether a region of <paramref name="texture"/> is drawn clipped, as Godot draws one unless told not to: false for a
    /// texture drawn from high-detail copies. Godot keeps what a region draws half a pixel in from its edges, a pixel of
    /// the size the texture says it is, which for a copy six times larger is three of its own pixels: each edge of each
    /// region would show its fourth pixel in, three times over. Every region the game draws lies on whole pixels of its
    /// picture, and every picture packed with others has a border of its own edge (<see cref="World.TileAtlas"/>), so a
    /// copy needs no clipping. Pass it as the clipping of each region drawn of a texture that may be one.
    /// </summary>
    public static bool ClipsRegion(Texture2D texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        if (texture is CanvasTexture { DiffuseTexture: { } diffuse })
            texture = diffuse;
        return !texture.HasMeta(Detailed);
    }

    /// <summary>
    /// The pixels of the picture <paramref name="texture"/> draws, at its own size, as a copy to change as its reader will:
    /// for a texture drawn from a high-detail copy, the picture's own pixels, which every reader of a picture's pixels
    /// works out its outline, colours and shapes from, as the cartridge's; for any other, its image. A canvas texture's
    /// pixels are its diffuse texture's.
    /// </summary>
    public static Image ImageOf(Texture2D texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        if (texture is CanvasTexture { DiffuseTexture: { } diffuse })
            texture = diffuse;
        return texture.HasMeta(PlainPixels) && texture.GetMeta(PlainPixels).As<Image>() is { } plain
            ? (Image)plain.Duplicate()
            : texture.GetImage();
    }
}
