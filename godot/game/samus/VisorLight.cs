using Engine.Content;
using Engine.Actors;
using Engine.Actors.Components;
using Engine.Shared;
using Engine.World;
using Godot;

namespace Game;

/// <summary>
/// The light Samus's visor gives off (the experiment of #3999). The light is inside her helmet and comes out through
/// its glass: a long, bright cone thrown the way she looks, which is the way she aims (ahead, up, down or slanting),
/// strong enough to see by, and a glint on the glass itself, nothing out behind her; facing the screen, a soft glow
/// about the glass. Spinning in a jump (a wall jump, the space jump and the screw attack too) she looks nowhere for long:
/// her cone is out, the glint on the glass alone kept, and so it is while her X-ray scope is open, whose beam lights nothing. All but the glint cast the terrain's shadows. It stands at her
/// visor as the picture she shows now has it, in every pose (hanging from the grapple, sparking, curled in a jump): its
/// bright green, found once a picture, where the picture shows it (and so where any turn of the room shows her). A
/// picture that shows no visor (she has turned from us) keeps the light where her visor was last seen, as far from her
/// as it was then; before any has been seen, near the top of her body's box, a little toward the way she faces, where
/// a standing figure's helmet is. Presentation alone: nothing of play reads it.
/// </summary>
public partial class VisorLight : Node2D
{
    /// <summary>The visor's colour.</summary>
    private static readonly Color Visor = new(0.55f, 1f, 0.7f);

    /// <summary>How wide her visor's cones are, in degrees.</summary>
    private const float Across = 104;

    /// <summary>How far below the top of her body, and how far toward the way she faces, a standing figure's visor is, in pixels.</summary>
    private const int Below = 4, Toward = 3;

    /// <summary>The bright green of her visor in her pictures, the colour it is pictured in whatever suit she wears.</summary>
    private static readonly Color VisorGreen = Color.Color8(0x00, 0xff, 0x73);

    /// <summary>For each of her pictures, where her visor is in it from its middle; null for one that shows none. Found once a picture.</summary>
    private static readonly PerPicture<Vector2?> Visors = new();

    /// <summary>The Toilet, the glass tube she goes down through: her visor gives off no light in it (the owner's, #4417).</summary>
    private const string DarkTube = "res://game/rooms/maridia/toilet.tscn";

    /// <summary>The gunship of the room she was last in, looked for once a room; null in a room without one.</summary>
    private (Room Room, Game.Objects.Gunship? Ship)? _gunshipOf;

    /// <summary>Whether she is aboard the gunship of <paramref name="room"/>, where it has one.</summary>
    private bool Aboard(Room room)
    {
        if (_gunshipOf is not { } known || known.Room != room)
        {
            Game.Objects.Gunship? ship = null;
            for (int i = 0; i < room.GetChildCount() && ship is null; i++)
                ship = room.GetChild(i) as Game.Objects.Gunship;
            _gunshipOf = (room, ship);
        }

        return _gunshipOf.Value.Ship is { HasHerAboard: true };
    }

    /// <summary>Where her visor was last seen, from where she is shown; null before it has been.</summary>
    private Vector2? _seenFromHer;

    /// <summary>The Samus whose visor it is.</summary>
    internal Samus? Of { get; set; }

    /// <summary>How strongly the glint on her glass, her beam and the glow about her glass facing the screen light, at the usual darkness.</summary>
    private const float GlintStrength = 1.2f, BeamStrength = 1.8f, FrontStrength = 0.7f;

    private readonly PointLight2D _point = new()
    {
        Name = "Glint", Texture = LightPictures.Round, TextureScale = 0.035f, Color = Visor, Energy = GlintStrength, Height = 8,
    };

    /// <summary>How far her beam reaches, as a scale of its cone's picture.</summary>
    private const float BeamReach = 1.7f;

    /// <summary>
    /// How far the cone shown in the air reaches, as a share of how far her beam lights what it falls on: 20% short of it
    /// (the owner's, 2026-12-04, #4467: "lower the stretch of samus visor by 20%. ONLY THE CONE").
    /// </summary>
    private const float ShownInAir = 0.8f;

    /// <summary>Her beam as it falls on what it lights: the rock, her foes, the room's things.</summary>
    private readonly PointLight2D _beam = new()
    {
        Name = "Beam", TextureScale = BeamReach, Color = Visor, Energy = BeamStrength, Height = 160,
        // Its shadows' edges are softened, so the skin of rock it lights fades into the dark.
        ShadowEnabled = true, ShadowFilter = Light2D.ShadowFilterEnum.Pcf13, ShadowFilterSmooth = 4, ShadowItemCullMask = 1 | BlocksLight.Mask,
        RangeItemCullMask = BehindFront.Mask,
    };

    /// <summary>
    /// Her beam as it shows in the room's air, the cone that shows where her light is cast: the same cone, at the same
    /// angle, ending sooner (<see cref="ShownInAir"/>), and stopped by rock as her beam is.
    /// </summary>
    private readonly PointLight2D _beamInAir = new()
    {
        Name = "BeamInAir", TextureScale = BeamReach * ShownInAir, Color = Visor, Energy = BeamStrength, Height = 160,
        ShadowEnabled = true, ShadowFilter = Light2D.ShadowFilterEnum.Pcf13, ShadowFilterSmooth = 4, ShadowItemCullMask = 1 | BlocksLight.Mask,
        RangeItemCullMask = 0,
    };

    private readonly PointLight2D _front = new()
    {
        Name = "Front", Texture = LightPictures.Round, TextureScale = 0.3f, Color = Visor, Energy = FrontStrength, Height = 160, Enabled = false,
        ShadowEnabled = true, ShadowFilter = Light2D.ShadowFilterEnum.Pcf13, ShadowFilterSmooth = 4, ShadowItemCullMask = 1 | BlocksLight.Mask,
    };

    public VisorLight()
    {
        // Her light shows in the room's air, as a lamp's beam does, where nothing stands for it to light; thrown from
        // inside her helmet, it never falls on what is drawn in front of her (a door's frame and rim, a tube she is inside).
        // Her beam's two lights share that between them: one lights what it falls on, the other shows in the air.
        BehindFront.Throw(_front);
        BehindFront.ShowInAir(_beamInAir);
        // The glint on the glass shows on what it falls on alone, not in the air.
        _point.RangeItemCullMask = BehindFront.Mask;

        _beam.Texture = _beamInAir.Texture = LightPictures.Cone(Across);
        AddChild(_front);
        AddChild(_point);
        AddChild(_beam);
        AddChild(_beamInAir);
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        // Out of a room she has no body to work her helmet out from, and gives off nothing.
        if (Of is not { } samus || samus.GetParent() is not Room room)
        {
            Visible = false;
            return;
        }

        // Curled into the ball she has no visor to see out of; through a crystal flash her body is the light (the owner's,
        // 2026-11-30).
        Visible = samus.Visible && samus.Form != Player.Crawling && samus.State is not CrystalFlashState && room.Session.Light.Shows(Look.Lighting)
            // A lit room needs no light of hers (#4329).
            && !room.Session.Light.RoomLit
            // Aboard her gunship, and through the Toilet's tube, it showed through what holds her (#4381, #4417).
            && !Aboard(room) && room.SceneFilePath != DarkTube;
        int facing = samus.ViewFacing == Facing.Left ? -1 : 1;
        GlobalPosition = VisorOf(samus, room, facing);
        // Each light at the share every light is given (#4673).
        float given = room.Session.Light.Given;
        _point.Energy = GlintStrength * given;
        _beam.Energy = _beamInAir.Energy = BeamStrength * given;
        _front.Energy = FrontStrength * given;
        // Each cone's light stands at the visor, with the cone's picture for the way it is thrown. Facing the screen,
        // she throws her light out toward whoever looks on, not across the room: a soft glow about the glass instead.
        // Facing the screen (on an elevator, saving, in her gunship, appearing) her aim is left as it was: the look
        // says so, as her form does while she is given a suit.
        bool facesScreen = SamusLooks.FacesOut(samus) || samus.Form == Samus.FacingForward;
        // While her X-ray scope is open its own beam is all she throws: it darkens the room about it and lights nothing,
        // and her visor's cone, thrown the same way, made the X-ray's beam glow.
        _beam.Enabled = _beamInAir.Enabled = !facesScreen && samus.State is not SpinJumpingState && samus.Xray is not { IsOpen: true };
        _front.Enabled = facesScreen;
        // The cone turns to the way she looks: the way she aims, ahead of the way she faces, up, down or slanting.
        int down = samus.Aim switch
        {
            Aim.Up or Aim.DiagonalUp => -1,
            Aim.Down or Aim.DiagonalDown => 1,
            _ => 0,
        };
        int across = samus.Aim is Aim.Up or Aim.Down ? 0 : facing;
        float looking = new Vector2(across, down).Angle();
        _beam.Rotation = _beamInAir.Rotation = looking;
    }

    /// <summary>
    /// Where her visor is shown now: where the picture she shows has it; where it was last seen, as far from her as
    /// then, while her picture shows none; and, before any has been seen, where a standing figure's is in her body's box.
    /// </summary>
    private Vector2 VisorOf(Samus samus, Room room, int facing)
    {
        ActorVisual picture = samus.GetNode<ActorVisual>("Visual/Picture");
        if (picture.IsVisibleInTree() && picture.ShownPicture is { } shown && VisorIn(shown) is { } at)
        {
            Vector2 visor = picture.ToGlobal(picture.ShownMiddle + (picture.ShownMirrored ? new Vector2(-at.X, at.Y) : at));
            _seenFromHer = visor - samus.GlobalPosition;
            return visor;
        }

        if (_seenFromHer is { } seen)
            return samus.GlobalPosition + seen;
        PixelRect body = samus.BodyRect;
        var standing = new Vector2(body.Left + body.Width / 2f + facing * Toward, body.Top + Below);
        // Where the room is shown turned (the Ceres shaft tilting), she is shown where the turn puts her, and her visor
        // with her.
        if (room.ShownTurn is { } turn)
        {
            PixelPosition turned = turn.Turned(samus.Position);
            standing += new Vector2(turned.X.Whole - samus.Position.X.Whole, turned.Y.Whole - samus.Position.Y.Whole);
        }

        return room.ToGlobal(standing);
    }

    /// <summary>Where her visor is in <paramref name="picture"/>, from its middle: the middle of its bright green; null where it shows none.</summary>
    private static Vector2? VisorIn(Texture2D picture)
    {
        if (Visors.TryGetValue(picture, out Vector2? known))
            return known;
        // Her picture's own pixels, as the cartridge drew them, not a high-detail copy's (ContentLibrary.ImageOf):
        // read from a copy six times larger, her visor was found six times as far from her middle.
        Image image = ContentLibrary.ImageOf(picture);
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        int width = image.GetWidth(), height = image.GetHeight();
        byte[] data = image.GetData();
        Vector2 sum = Vector2.Zero;
        int count = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                if (data[i + 3] >= 128 && data[i] == VisorGreen.R8 && data[i + 1] == VisorGreen.G8 && data[i + 2] == VisorGreen.B8)
                {
                    sum += new Vector2(x + 0.5f, y + 0.5f);
                    count++;
                }
            }
        }

        return Visors[picture] = count > 0 ? sum / count - new Vector2(width / 2f, height / 2f) : null;
    }
}
