using Godot;

namespace Engine.World;

/// <summary>
/// The light on what stands in front of the room's lights (the experiment of #3999): a thing drawn in front of the
/// player, the part of a picture drawn in front of the room's things, grass and machines she passes behind. Every light
/// in the room lies behind it, so it is lit only about its outline, as a wall is about its face: what it draws is
/// drawn again, black, and added on, with a light function that adds the light falling on it faded by how far inside
/// its picture's outline the pixel lies, from all of it at the outline to none <see cref="TerrainShadows.Reach"/>
/// pixels in, and only on the side of the outline that faces the light. The outline, and which way it faces, are read
/// from the picture's own clear pixels about it. Whatever it lights takes no light
/// itself. Presentation alone: nothing of play reads it.
/// </summary>
public partial class EdgeLight : Node2D
{
    /// <summary>
    /// Its looks' uniforms, each named once: a name given as text is made a new name each time it is set, an
    /// object the collector must finalize.
    /// </summary>
    private static readonly StringName CellUniform = "cell";
    private static readonly StringName CellInsetUniform = "cell_inset";
    private static readonly StringName PastEdgeCoveredUniform = "past_edge_covered";
    private static readonly StringName PictureSizeUniform = "picture_size";
    private static readonly StringName ReachUniform = "reach";
    private static readonly StringName OwnColoursUniform = "own_colours";

    /// <summary>
    /// The lights that reach what stands in front of the room's lights: every light but her visor's (<see
    /// cref="BehindFront"/>), glows' too (<see cref="GlowLight"/>).
    /// </summary>
    public const int FrontLit = 1 | GlowLight.Mask;

    /// <summary>Lit as what stands in front is (<see cref="FrontLit"/>) unless it is told otherwise.</summary>
    public EdgeLight() => LightMask = FrontLit;

    private const string Code = """
        shader_type canvas_item;
        render_mode blend_add;
        // Whether its picture goes on past its edge, read round from its other side, as a tile's goes on into the next
        // (a sheet of falling sand, dithered, whose holes go on past every tile's edge: taken for covered there, every
        // edge of every tile showed darker, a grid), or past its edge is clear.
        uniform bool past_edge_covered = false;
        uniform float reach = 8.0;
        global uniform float light_given;
        // Where its pictures lie in its texture: each in a cell of this many pixels square from the texture's corner,
        // this many in from the cell's edge and this many across; the whole texture is one picture for no cells.
        uniform float cell = 0.0;
        uniform float cell_inset = 0.0;
        uniform float picture_size = 0.0;
        // Whether the light caught is of its picture's own colours, as on a thing seen, or of the light's own colour, as
        // on a thing whose colours are unseen.
        uniform bool own_colours = true;
        // What of a light this pixel takes, and which way its outline lies, whichever light it is: worked out once a
        // pixel, not once a light (#4608).
        varying vec3 takes;
        varying vec2 edge_outward;
        void fragment() {
            // A clear pixel takes none, whatever colour it keeps: only what the picture shows is lit. One that takes none
            // is let go before its outline is looked for, as before the lights are worked out for it (#4608).
            vec4 own = texture(TEXTURE, UV);
            vec3 catches = (own_colours ? own.rgb : vec3(1.0)) * own.a;
            if (catches == vec3(0.0)) {
                discard;
            }
            // Where the picture this pixel is of lies in the texture, in its pixels: in the pixels of the picture it draws,
            // which a texture drawn from a high-detail copy says it is (ContentLibrary.DetailScale), not the copy's.
            vec2 size = 1.0 / TEXTURE_PIXEL_SIZE;
            vec2 low = vec2(0.0);
            vec2 high = size;
            if (cell > 0.0) {
                low = floor(UV * size / cell) * cell + cell_inset;
                high = low + picture_size;
            }
            // How near the outline, and which way it lies: the nearest clear pixel among those about it, eight ways, out
            // to how far light reaches, and the ways the clear pixels lie, the nearer the more.
            float nearest = reach;
            vec2 outward = vec2(0.0);
            for (int way = 0; way < 8; way++) {
                float turn = float(way) * 0.7853982;
                vec2 along = vec2(cos(turn), sin(turn));
                // The size of the picture's pixels from the picture itself: a light function on the handheld has no other.
                vec2 step = along / size;
                for (float apart = 1.0; apart <= reach; apart += 1.0) {
                    vec2 at = UV + step * apart;
                    vec2 pixel = at * size;
                    bool beyond = pixel.x < low.x || pixel.y < low.y || pixel.x > high.x || pixel.y > high.y;
                    if (beyond && past_edge_covered) {
                        vec2 span = high - low;
                        pixel = low + mod(pixel - low, span);
                        at = pixel / size;
                    }
                    // Read at its one level: a loop left early gives a read that picks its own level nothing to go by.
                    bool clear = beyond && !past_edge_covered ? true : textureLod(TEXTURE, at, 0.0).a < 0.5;
                    if (clear) {
                        nearest = min(nearest, apart);
                        outward += along * (reach + 1.0 - apart);
                        break;
                    }
                }
            }
            float left = 1.0 - clamp((nearest - 0.5) / reach, 0.0, 1.0);
            // As much as every light is given (WorldLight.Given, #4673).
            takes = catches * left * left * light_given;
            edge_outward = outward;
            // A pixel that takes none of any light adds nothing: it is let go before the lights are worked out for it (#4608).
            if (takes == vec3(0.0) || length(outward) == 0.0) {
                discard;
            }
            // Nothing of its own colour is added: only the light on it.
            COLOR = vec4(0.0, 0.0, 0.0, COLOR.a);
        }
        void light() {
            // Only the edge that faces the light catches it: the light comes from the side the outline faces.
            vec2 toward = normalize(LIGHT_DIRECTION.xy + vec2(0.0001));
            float side = length(edge_outward) > 0.0 ? clamp(dot(normalize(edge_outward), toward), 0.0, 1.0) : 0.0;
            float facing = clamp(dot(normalize(NORMAL), normalize(LIGHT_DIRECTION)), 0.0, 1.0);
            LIGHT = vec4(takes * LIGHT_COLOR.rgb * facing * side, LIGHT_COLOR.a);
        }
        """;

    private static readonly Shader Look = new() { Code = Code };

    /// <summary>What it lights, drawn again on it: the thing's own drawing.</summary>
    internal Action<CanvasItem>? Draws { get; init; }

    /// <summary>Whether its picture goes on past its edge, read round from its other side (a tile's picture goes on into the next), or past its edge is clear.</summary>
    internal bool PastEdgeCovered { get; init; }

    /// <summary>Whether it draws a whole every update, as a thing that moves and changes does; a terrain's is redrawn when its tiles are.</summary>
    internal bool RedrawsEveryUpdate { get; init; }

    /// <summary>
    /// Where the pictures it lights lie in the texture they are drawn from, for pictures packed together
    /// (<see cref="TileAtlas"/>): each picture's size, how far in from its cell's edge it lies, and the cell's size, in
    /// pixels. None for a texture that is one picture. It may be told once it is known: a terrain's atlas is made as
    /// its layout loads, which may be after its lights are.
    /// </summary>
    internal (int Picture, int Inset, int Cell)? Cells
    {
        get => _cells;
        set
        {
            _cells = value;
            if (Material is ShaderMaterial look)
                ShowCells(look);
        }
    }

    private (int Picture, int Inset, int Cell)? _cells;

    /// <summary>
    /// Whether the light its outline catches is of its picture's own colours, as on a thing seen, or of the light's own
    /// colour, as on a thing whose colours are unseen, shown see-through: hidden Ridley's, a dark purple, let almost
    /// none of the visor's light show (#4550).
    /// </summary>
    internal bool OwnColours
    {
        get => _ownColours;
        set
        {
            if (_ownColours == value)
                return;
            _ownColours = value;
            if (Material is ShaderMaterial look)
                look.SetShaderParameter(OwnColoursUniform, value);
        }
    }

    private bool _ownColours = true;

    /// <inheritdoc/>
    public override void _EnterTree()
    {
        var look = new ShaderMaterial { Shader = Look };
        look.SetShaderParameter(PastEdgeCoveredUniform, PastEdgeCovered);
        look.SetShaderParameter(ReachUniform, (float)TerrainShadows.Reach);
        look.SetShaderParameter(OwnColoursUniform, _ownColours);
        ShowCells(look);
        Material = look;
    }

    /// <summary>Hands its look where its pictures lie, where it has been told.</summary>
    private void ShowCells(ShaderMaterial look)
    {
        if (_cells is not { } cells)
            return;
        look.SetShaderParameter(CellUniform, (float)cells.Cell);
        look.SetShaderParameter(CellInsetUniform, (float)cells.Inset);
        look.SetShaderParameter(PictureSizeUniform, (float)cells.Picture);
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (RedrawsEveryUpdate && Visible)
            QueueRedraw();
    }

    /// <inheritdoc/>
    public override void _Draw() => Draws?.Invoke(this);
}
