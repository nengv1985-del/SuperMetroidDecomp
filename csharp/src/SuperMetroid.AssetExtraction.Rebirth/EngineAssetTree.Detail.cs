using System.Text;
using SuperMetroid.AssetExtraction.Artwork;
using SuperMetroid.Core.Assets;
using SuperMetroid.Core.Spatial;

namespace SuperMetroid.AssetExtraction.Engine;

/// <summary>
/// The high-detail copies of the tree's pictures: every stored picture in colours (not a map of regions, which is data
/// the game reads by its pixels) written a second time under <see cref="DetailFolder"/>, at the same path within it,
/// enlarged <see cref="DetailScale"/> times, each pixel a square of that many pixels across.
/// </summary>
/// <remarks>
/// <para>
/// The game draws a high-detail copy in place of its picture at the picture's own size, so whatever is drawn more finely
/// in it shows at the window's resolution while every place, size and box the game plays by stays in the cartridge's
/// pixels: hit boxes, collision and movement are untouched, and nothing of the game's timing or logic can change.
/// </para>
/// <para>
/// A copy is enlarged by nearest neighbour, so out of the extractor it looks exactly as the picture does: it is the
/// canvas an artist draws the detail on, at the right size and with the right pixels to go by. The copies are written
/// beside the assets they belong to, and are made again, as the rest are, each time the assets are made: keep edited
/// copies elsewhere, and copy them back over <see cref="DetailFolder"/> after a making.
/// </para>
/// </remarks>
internal sealed partial class EngineAssetTree
{
    /// <summary>The folder of the tree, with its slash, that holds the high-detail copies of the stored pictures.</summary>
    internal const string DetailFolder = "hd/";

    /// <summary>
    /// The file at the top of <see cref="DetailFolder"/> that says how many times larger its copies are made: one line, the
    /// number. A copy too large to be made so is made at the largest scale under it that fits (<see cref="DetailScaleOf"/>);
    /// the game reads each copy's scale from its size.
    /// </summary>
    internal const string DetailScalePath = DetailFolder + "scale.txt";

    /// <summary>The most pixels across or down a picture the game can make a texture of.</summary>
    internal const int MostDetailSide = 16384;

    /// <summary>How many times larger each high-detail copy is made; 1 where none are.</summary>
    private int _detailScale = 1;

    /// <summary>How many times larger each high-detail copy is made; 1 where none are. Set before any picture is given.</summary>
    internal int DetailScale
    {
        get => _detailScale;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 16);
            _detailScale = value;
        }
    }

    /// <summary>
    /// How many times larger the copy of a picture of <paramref name="width"/> by <paramref name="height"/> is made when
    /// copies are made <paramref name="scale"/> times larger: that, or the largest scale under it that keeps the copy
    /// within <see cref="MostDetailSide"/> each way; 1, and no copy, where even twice is too large.
    /// </summary>
    internal static int DetailScaleOf(int width, int height, int scale)
    {
        int largest = MostDetailSide / Math.Max(1, Math.Max(width, height));
        int fits = Math.Min(scale, largest);
        return fits >= 2 ? fits : 1;
    }

    /// <summary>
    /// The pixels of a picture of <paramref name="width"/> by <paramref name="height"/>, row by row, enlarged
    /// <paramref name="scale"/> times by nearest neighbour: each pixel a square of <paramref name="scale"/> by
    /// <paramref name="scale"/>, row by row.
    /// </summary>
    internal static RgbaPixel[] Enlarged(ReadOnlySpan<RgbaPixel> pixels, int width, int height, int scale)
    {
        if (pixels.Length != width * height)
            throw new ArgumentException($"A picture of {width} by {height} has {width * height} pixels, not {pixels.Length}.", nameof(pixels));
        ArgumentOutOfRangeException.ThrowIfLessThan(scale, 1);
        int across = width * scale;
        var enlarged = new RgbaPixel[across * height * scale];
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<RgbaPixel> row = pixels.Slice(y * width, width);
            Span<RgbaPixel> first = enlarged.AsSpan(y * scale * across, across);
            for (int x = 0; x < width; x++)
                first.Slice(x * scale, scale).Fill(row[x]);
            for (int again = 1; again < scale; again++)
                first.CopyTo(enlarged.AsSpan((y * scale + again) * across, across));
        }

        return enlarged;
    }

    /// <summary>
    /// The PNG of the high-detail copy of a picture of <paramref name="size"/> whose pixels are <paramref name="pixels"/>,
    /// or null where it gets none (<see cref="DetailScaleOf"/>).
    /// </summary>
    private byte[]? EncodeDetail(Extent16<ImagePixels> size, ReadOnlySpan<RgbaPixel> pixels)
    {
        int scale = DetailScaleOf(size.X, size.Y, _detailScale);
        if (scale < 2)
            return null;
        RgbaPixel[] enlarged = Enlarged(pixels, size.X, size.Y, scale);
        return RgbaPng.Encode(new Extent16<ImagePixels>(size.X * scale, size.Y * scale), enlarged, Buffers);
    }

    /// <summary>Writes the file that says how many times larger the high-detail copies are, where any are made.</summary>
    private void WriteDetailScale()
    {
        if (_detailScale > 1)
            Write(DetailScalePath, Encoding.ASCII.GetBytes($"{_detailScale}\n"));
    }
}
