using Engine.Content;
using Engine.Core;
using Godot;

namespace Engine.Ui;

/// <summary>
/// Space beyond the sides of the standard screen, on a display wider than it: a picture of stars repeated over the
/// display's columns left and right of the standard screen, never over the screen itself, out to the display's edges
/// and down its whole height, as stars are repeated (#4435, #4518). It is what a cinematic's space shows there where its
/// own picture of space has more than stars at its edge: the vortex's nebula was shown again beside it. Where the stars
/// of the standard screen move, it is moved with them (<see cref="Scroll"/>). Drawn nearest-pixel, on a
/// <see cref="ScreenLayer"/>.
/// </summary>
public partial class SpaceBeyond : Node2D
{
    private Texture2D? _picture;
    private Vector2 _scroll;
    private Rect2 _display;

    /// <summary>Space beyond the standard screen, drawn from the corner of its picture, nearest-pixel.</summary>
    public SpaceBeyond() => TextureFilter = TextureFilterEnum.Nearest;

    /// <summary>The picture of stars it shows; nothing until it is given one.</summary>
    public Texture2D? Picture
    {
        get => _picture;
        set
        {
            _picture = value;
            QueueRedraw();
        }
    }

    /// <summary>
    /// How far its stars have moved from where they lie at first, in whole pixels: at none, a picture ends against the
    /// standard screen's left side and another begins against its right, their tops at the screen's top.
    /// </summary>
    public Vector2 Scroll
    {
        get => _scroll;
        set
        {
            _scroll = value;
            QueueRedraw();
        }
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        Rect2 display = ScreenLayer.WholeDisplayAround(this);
        if (display == _display)
            return;
        _display = display;
        QueueRedraw();
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        if (_picture is not { } picture)
            return;
        Rect2 display = Transform.AffineInverse() * ScreenLayer.WholeDisplayAround(this);
        int screen = GameSession.StandardScreen.X;
        DrawSide(picture, display, display.Position.X, 0, anchor: 0);
        DrawSide(picture, display, screen, display.End.X, anchor: screen);
    }

    /// <summary>
    /// Draws the picture over the display's columns from <paramref name="from"/> to <paramref name="to"/>, repeated in a
    /// grid from <paramref name="anchor"/> as its stars have moved.
    /// </summary>
    private void DrawSide(Texture2D picture, Rect2 display, float from, float to, float anchor)
    {
        if (to <= from)
            return;
        Vector2 size = picture.GetSize();
        float left = anchor + _scroll.X, top = _scroll.Y;
        for (int k = (int)Mathf.Floor((from - left) / size.X); left + k * size.X < to; k++)
        {
            float tileX = left + k * size.X;
            float x0 = Math.Max(tileX, from), x1 = Math.Min(tileX + size.X, to);
            for (int j = (int)Mathf.Floor((display.Position.Y - top) / size.Y); top + j * size.Y < display.End.Y; j++)
            {
                float tileY = top + j * size.Y;
                float y0 = Math.Max(tileY, display.Position.Y), y1 = Math.Min(tileY + size.Y, display.End.Y);
                DrawTextureRectRegion(picture, new Rect2(x0, y0, x1 - x0, y1 - y0), new Rect2(x0 - tileX, y0 - tileY, x1 - x0, y1 - y0),
                    clipUV: ContentLibrary.ClipsRegion(picture));
            }
        }
    }
}
