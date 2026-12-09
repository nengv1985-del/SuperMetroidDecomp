using Engine.Content;
using Godot;

namespace Engine.World;

/// <summary>
/// The light a glowing surface throws onto what is about it (<see cref="Actors.Components.SurfaceEmission"/>, a room's
/// lamps set in its tiles, <see cref="TileLamps"/>): shaped as the glowing picture spread out and softened. It falls
/// on everything lit (the room's tiles, its things, what is drawn in front of the player) and shows in the room's air,
/// but not on a picture lit by a glow of its own over part of it. Its lamp stands at the glow's middle, nearer to that
/// picture than to anything, and fell on it hardest of all: a sova's legs shone in its flames' light as if they glowed
/// themselves, and a lava horse's body in its throat's. The rest of such a picture takes every other light. Presentation
/// alone: nothing of play reads it.
/// </summary>
public static class GlowLight
{
    /// <summary>The light mask a glow's light reaches: everything lit has it but a picture lit by a glow of its own over part of it.</summary>
    public const int Mask = 128;

    /// <summary>Has <paramref name="lamp"/>, a glow's, fall on what has <see cref="Mask"/> and show in the room's air, the air over the tiles drawn in front too.</summary>
    public static void Throw(PointLight2D lamp)
    {
        ArgumentNullException.ThrowIfNull(lamp);
        lamp.RangeItemCullMask = Mask | AirLight.Mask | AirLight.FrontMask;
        lamp.ShadowItemCullMask |= AirLight.Mask | AirLight.FrontMask;
    }

    /// <summary>How far a glow's light, its softened shape (<see cref="ShapeOf"/>), is spread past its own size.</summary>
    public const float Reach = 2;

    /// <summary>
    /// A glow's light, off until shown, made as each picture it is shaped as is first shown (<see cref="LightPerPicture"/>):
    /// its softened shape spread twice as far again (<see cref="Reach"/>), so it reaches well past the picture, and showing in
    /// the room's air, as a lamp's does (<see cref="Throw"/>).
    /// </summary>
    public static PointLight2D Make()
    {
        var light = new PointLight2D
        {
            Name = "Light", Height = 60, ShadowEnabled = true, ShadowFilter = Light2D.ShadowFilterEnum.Pcf5, TextureScale = Reach, Enabled = false,
        };
        Throw(light);
        return light;
    }

    /// <summary>How far the light spreads past the picture's edges, in pixels.</summary>
    private const int Spread = 40;

    /// <summary>
    /// The lights cast by each picture, each picture's own colour, and how far the middle of its drawn pixels lies from
    /// the picture's middle, made once.
    /// </summary>
    private static readonly PerPicture<(ImageTexture Light, Color Colour, Vector2 Drawn)> Cast = new();

    /// <summary>The light a picture casts, and its own colour: the colour of its most coloured parts.</summary>
    public static (ImageTexture Light, Color Colour, Vector2 Drawn) ShapeOf(Texture2D picture)
    {
        if (Cast.TryGetValue(picture, out (ImageTexture, Color, Vector2) made))
            return made;
        Texture2D own = picture is CanvasTexture { DiffuseTexture: { } diffuse } ? diffuse : picture;
        Image image = ContentLibrary.ImageOf(own);
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        int width = image.GetWidth(), height = image.GetHeight();
        byte[] pixels = image.GetData();

        // The colour: each pixel counted as much as it is opaque and coloured; and where its drawn pixels lie.
        float red = 0, green = 0, blue = 0, weight = 0;
        Vector2 drawnSum = Vector2.Zero;
        float drawnCount = 0;
        var alpha = new float[(width + 2 * Spread) * (height + 2 * Spread)];
        int across = width + 2 * Spread;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                var colour = Color.Color8(pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]);
                float counted = colour.A * (0.15f + colour.S);
                (red, green, blue, weight) = (red + colour.R * counted, green + colour.G * counted, blue + colour.B * counted, weight + counted);
                alpha[(y + Spread) * across + x + Spread] = colour.A;
                if (colour.A >= 0.5f)
                    (drawnSum, drawnCount) = (drawnSum + new Vector2(x + 0.5f, y + 0.5f), drawnCount + 1);
            }
        }

        Color own_colour = weight > 0 ? new Color(red / weight, green / weight, blue / weight) : Colors.White;
        float brightest = Math.Max(own_colour.R, Math.Max(own_colour.G, own_colour.B));
        if (brightest > 0)
            own_colour = new Color(own_colour.R / brightest, own_colour.G / brightest, own_colour.B / brightest);

        // The light: the picture's shape softened outward, by boxes passed over it again and again.
        int down = height + 2 * Spread;
        for (int pass = 0; pass < 4; pass++)
            // Four passes reach four times as far as one: within the margin, so the light never meets its picture's edge.
            alpha = Soften(alpha, across, down, Spread / 5);
        float peak = alpha.Max();
        // Written whole, cut to eight bits as Godot's own conversion of a colour cuts it, not a pixel at a time across to Godot.
        var lightPixels = new byte[across * down * 4];
        for (int i = 0; i < alpha.Length; i++)
        {
            float s = peak > 0 ? alpha[i] / peak : 0;
            byte level = (byte)Math.Clamp(s * 255f, 0f, 255f);
            lightPixels[i * 4] = lightPixels[i * 4 + 1] = lightPixels[i * 4 + 2] = lightPixels[i * 4 + 3] = level;
        }

        Image light = Image.CreateFromData(across, down, false, Image.Format.Rgba8, lightPixels);

        if (drawnCount == 0)
            throw new InvalidOperationException("A glowing picture draws nothing to give off light from.");
        made = (ImageTexture.CreateFromImage(light), own_colour, drawnSum / drawnCount - new Vector2(width / 2f, height / 2f));
        Cast[picture] = made;
        return made;
    }

    /// <summary>
    /// One pass of a box blur <paramref name="reach"/> pixels each way, across and then down, the edge pixels standing
    /// for what lies past them: each sum carried along a row or column, a pixel added at its front and one dropped at
    /// its back, so a pass costs the same however far it reaches.
    /// </summary>
    private static float[] Soften(float[] values, int width, int height, int reach)
    {
        var across = new float[values.Length];
        var down = new float[values.Length];
        float share = 1f / (2 * reach + 1);
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            float sum = 0;
            for (int d = -reach; d <= reach; d++)
                sum += values[row + Math.Clamp(d, 0, width - 1)];
            for (int x = 0; x < width; x++)
            {
                across[row + x] = sum * share;
                sum += values[row + Math.Min(x + reach + 1, width - 1)] - values[row + Math.Max(x - reach, 0)];
            }
        }

        for (int x = 0; x < width; x++)
        {
            float sum = 0;
            for (int d = -reach; d <= reach; d++)
                sum += across[Math.Clamp(d, 0, height - 1) * width + x];
            for (int y = 0; y < height; y++)
            {
                down[y * width + x] = sum * share;
                sum += across[Math.Min(y + reach + 1, height - 1) * width + x] - across[Math.Max(y - reach, 0) * width + x];
            }
        }

        return down;
    }
}
