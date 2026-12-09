using Engine.Actors.Components;
using Engine.Content;
using Engine.Shared;
using Godot;

namespace Game.Effects;

/// <summary>
/// The look of the VAR Beam's shots, Spazer with Plasma switched on together (#4624, the owner's design): black, their
/// brightest colours white, a palette of their own. A child of the shot's scene; it has each picture the shot shows
/// recoloured, each of its colours swapped for black or white, as every other change of a picture's colours is made
/// (<see cref="Engine.Ui.Recolouring"/>), and switches the shot's shine off, which would show the picture's own colours
/// over the look. <see cref="ShotsInDepth"/> leaves its shots' pictures to show, in this look, rather than drawing them
/// in depth, where black cannot show. Presentation alone; nothing of play reads it.
/// </summary>
public partial class VarBeamLook : Node
{
    /// <summary>The name its change of colours is kept under.</summary>
    private const string Source = "var_beam";

    /// <summary>How bright, in its brightest channel, a colour must be to be shown white.</summary>
    private const float Highlight = 0.8f;

    /// <summary>Each picture's colours swapped for black or white, worked out once a picture.</summary>
    private static readonly PerPicture<IReadOnlyList<ColourSwap>> SwapsByPicture = new();

    /// <summary>The picture last recoloured.</summary>
    private Texture2D? _recoloured;

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        // The shot's picture is made as the shot is launched, beside this node, and changes as its timeline plays.
        if (GetParent().GetNodeOrNull<ActorVisual>("Visual") is not { ShownPicture: { } shown } picture || ReferenceEquals(shown, _recoloured))
            return;
        if (_recoloured is null && GetParent().GetNodeOrNull<SurfaceEmission>("Shine") is { } shine)
            shine.Visible = false;
        _recoloured = shown;
        if (!SwapsByPicture.TryGetValue(shown, out IReadOnlyList<ColourSwap>? swaps))
            SwapsByPicture[shown] = swaps = SwapsOf(shown);
        picture.Recolour(Source, swaps);
    }

    /// <summary>Every colour <paramref name="shown"/> has, swapped for white if it is a highlight and for black if not.</summary>
    private static IReadOnlyList<ColourSwap> SwapsOf(Texture2D shown)
    {
        Image image = ContentLibrary.ImageOf(shown);
        var colours = new HashSet<Color>();
        for (int y = 0; y < image.GetHeight(); y++)
        {
            for (int x = 0; x < image.GetWidth(); x++)
            {
                Color pixel = image.GetPixel(x, y);
                if (pixel.A > 0)
                    colours.Add(new Color(pixel.R, pixel.G, pixel.B));
            }
        }

        return [.. colours.Select(colour => new ColourSwap(colour, Math.Max(colour.R, Math.Max(colour.G, colour.B)) >= Highlight ? Colors.White : Colors.Black))];
    }
}
