using System.Reflection;
using Engine.Content;
using Engine.Tests;
using Engine.Tests.Content;
using Godot;

namespace Game.Tests;

/// <summary>
/// Checks that what the game works out from a picture's pixels is the same whether or not the picture has a high-detail
/// copy (<see cref="ContentLibrary.DetailFolder"/>): it reads the picture's own pixels, as the cartridge drew them.
/// </summary>
public sealed class DetailPictureReadersChecks
{
    private const int Width = 8, Height = 12, Scale = 6;

    /// <summary>A picture of Samus with her visor's bright green at (5, 3) and (6, 3), and a copy six times larger.</summary>
    private static TempAssets Assets(bool withCopy, Color green)
    {
        Image picture = Image.CreateEmpty(Width, Height, false, Image.Format.Rgba8);
        picture.Fill(new Color(0.8f, 0.7f, 0.1f));
        picture.SetPixel(5, 3, green);
        picture.SetPixel(6, 3, green);
        var assets = new TempAssets().WithBytes("samus/body/standing.png", picture.SavePngToBuffer());
        if (withCopy)
        {
            assets.With($"{ContentLibrary.DetailFolder}/{ContentLibrary.DetailScaleFile}", $"{Scale}\n");
            Image copy = (Image)picture.Duplicate();
            copy.Resize(Width * Scale, Height * Scale, Image.Interpolation.Nearest);
            string file = Path.Combine(assets.Folder, ContentLibrary.DetailFolder, Path.GetRelativePath(assets.Folder, assets.FileOf("samus/body/standing.png")));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, copy.SavePngToBuffer());
        }

        return assets;
    }

    /// <summary>
    /// Samus's visor light stands where her visor is in her picture: found in her picture's own pixels, it is where it is
    /// without a copy, not six times as far from her middle (the light shown far above her).
    /// </summary>
    [Check]
    public void TheVisorIsFoundInSamussOwnPixelsNotHerCopys()
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;
        var green = (Color)typeof(VisorLight).GetField("VisorGreen", Hidden)!.GetValue(null)!;
        MethodInfo visorIn = typeof(VisorLight).GetMethod("VisorIn", Hidden)!;
        Vector2? Found(bool withCopy)
        {
            using TempAssets assets = Assets(withCopy, green);
            Texture2D texture = assets.Library.LoadTexture("samus/body/standing.png");
            if (withCopy)
                Expect.Equal(new Vector2I(Width * Scale, Height * Scale), ((CanvasTexture)texture).DiffuseTexture!.GetImage().GetSize());
            return (Vector2?)visorIn.Invoke(null, [texture]);
        }

        Vector2? plain = Found(withCopy: false);
        Expect.Equal(new Vector2(6f - Width / 2f, 3.5f - Height / 2f), plain!.Value);
        Expect.Equal(plain, Found(withCopy: true));
    }
}
