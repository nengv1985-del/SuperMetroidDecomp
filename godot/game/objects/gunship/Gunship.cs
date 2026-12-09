using Engine.Actors;
using Engine.Actors.Components;
using Engine.Content;
using Engine.Core;
using Engine.Input;
using Engine.Shared;
using Engine.World;
using Game.Data;
using Godot;

namespace Game.Objects;

/// <summary>
/// Samus's gunship. It hovers where it landed, bobbing. When she stands on its hatch and presses down it takes her
/// in, refills everything she carries, asks whether to save, and lets her out again. Told to "land", it comes down
/// out of the sky with her aboard. Once the escape has begun, taking her in is the end: it fires its engines and
/// leaves the planet.
/// </summary>
/// <remarks>
/// Its visuals are "Top" and "Bottom", its two halves, which show the pictures its data names "top" and "bottom",
/// and "Pad", its hatch, which plays the timelines its data names "pad_closed", "pad_opening" and "pad_closing".
/// Its data also says how far its bottom half lies below its top one and its hatch above it, and lists the
/// "dust_effects" its engines raise, one for each place they rise from. Its lights glow for as long as its room is
/// there: its data names the steps of that change of colours ("glow"), which it adds to the room's effects as it is
/// set up and shows on its three visuals. The hull she stands on is the room's own
/// terrain; where the gunship stands is the place of its top half at rest.
/// <para>
/// Lit (the experiment of #3999): its visor and its band of lights shine on its halves ("BottomGlow", "TopGlow", which
/// throw no light), the band in the red its glow shows; and the band throws its light down, red, black to full as strong
/// as it is bright, so it pulses with the glow: from every pixel of the band light falls downward, widening as it goes
/// and fading with distance, so the light spreads down from the band's whole length as a soft fan below the hull (a
/// picture of it made once from the band's pixels in its glow's map). Presentation alone: nothing of play reads it.
/// </para>
/// </remarks>
public partial class Gunship : RoomObject, ITriggerTarget
{
    /// <summary>The name its visor's colours are changed under.</summary>
    private const string VisorColours = "GunshipVisor";

    /// <summary>
    /// Its visor's greens, shown greener: the cartridge's lean to teal (much blue in them), and the owner found the visor
    /// too teal (2026-11-30). Each keeps its brightness; its blue is mostly taken out.
    /// </summary>
    private static readonly ColourSwap[] VisorGreener =
    [
        new(Color.Color8(0x00, 0xff, 0x73), Color.Color8(0x1a, 0xff, 0x3a)),
        new(Color.Color8(0x00, 0xa5, 0x4a), Color.Color8(0x10, 0xa5, 0x2a)),
        new(Color.Color8(0x00, 0x63, 0x29), Color.Color8(0x00, 0x63, 0x18)),
    ];

    /// <summary>The colour its band of lights is pictured in, and the region of its bottom half's picture it lies in.</summary>
    private static readonly Color BandPictured = Colors.Black;
    private const int BandRegion = 1;

    /// <summary>The red of the band's light: the owner's, "the original was just black to red", not the band's pink.</summary>
    private static readonly Color Red = new(1f, 0.06f, 0.02f);

    /// <summary>How strongly the band's light falls at its brightest.</summary>
    private const float BandStrength = 4f;

    /// <summary>
    /// How far below the band its light reaches and past the hull's sides, in pixels; how much wider it spreads for each
    /// pixel it falls; and over how many pixels it fades to a third.
    /// </summary>
    private const int BandFall = 120, BandSide = 72;
    private const float BandSpread = 0.6f, BandFade = 42;

    /// <summary>
    /// For each picture's glow map, the picture of the light its band throws down; and that picture for each band, by
    /// where its pixels lie. The light is made once a band, and the maps whose band lies the same share it, as all the
    /// gunship's do: made again for each of its six maps, it held the frame 20 ms each time the band first showed in a
    /// map, and each new picture had Godot build its atlas of lights' pictures again (#4326).
    /// </summary>
    private static readonly PerPicture<ImageTexture> BandFans = new();

    private static readonly Dictionary<string, ImageTexture> FansByBand = new(StringComparer.Ordinal);

    /// <summary>Where its bottom half's visual is, named once and not made from its text each frame.</summary>
    private static readonly NodePath BottomPath = "Bottom";

    /// <summary>The band's light, made once.</summary>
    private readonly PointLight2D _bandLight = new() { Name = "BandLight", Height = 40, ShadowEnabled = false, Enabled = false };

    /// <summary>What is told to "start" once it has left the planet: the departure that follows it.</summary>
    [Export]
    public Godot.Collections.Array<NodePath> ToldWhenAway { get; set; } = [];

    /// <summary>The question it asks once it has refilled her, by name, answered yes or no.</summary>
    [Export]
    public string SaveQuestion { get; set; } = "";

    /// <summary>The message shown once the game is saved, by name.</summary>
    [Export]
    public string SavedMessage { get; set; } = "";

    /// <summary>
    /// The entry point a game saved in it resumes at: on the ship, with the view where the cartridge puts both as it
    /// loads a game saved there.
    /// </summary>
    [Export]
    public string SavesAt { get; set; } = "";

    /// <summary>The timelines of its hatch, by their data files.</summary>
    [Export, DataValue("pad_closed")]
    public string PadClosed { get; set; } = "";

    /// <summary>The timeline of its hatch opening.</summary>
    [Export, DataValue("pad_opening")]
    public string PadOpening { get; set; } = "";

    /// <summary>The timeline of its hatch closing.</summary>
    [Export, DataValue("pad_closing")]
    public string PadClosing { get; set; } = "";

    /// <summary>The picture of its top half.</summary>
    [Export, DataValue("top")]
    public string TopPicture { get; set; } = "";

    /// <summary>The steps of its lights' glow, by their data file.</summary>
    [Export(PropertyHint.File), DataValue("glow")]
    public string GlowFile { get; set; } = "";

    /// <summary>The picture of its bottom half.</summary>
    [Export, DataValue("bottom")]
    public string BottomPicture { get; set; } = "";

    /// <summary>How far its bottom half lies below its top one, in pixels.</summary>
    [Export, DataValue("bottom_below_top")]
    public int BottomBelowTop { get; set; }

    /// <summary>How far its hatch lies above its top half, in pixels.</summary>
    [Export, DataValue("pad_above_top")]
    public int PadAboveTop { get; set; }

    /// <summary>The sound of it hovering, by name.</summary>
    [Export, DataValue("hover_sound")]
    public string HoverSound { get; set; } = "";

    /// <summary>The sound of its hatch opening.</summary>
    [Export, DataValue("pad_opening_sound")]
    public string PadOpeningSound { get; set; } = "";

    /// <summary>The sound of its hatch closing.</summary>
    [Export, DataValue("pad_closing_sound")]
    public string PadClosingSound { get; set; } = "";

    /// <summary>The sound of the game being saved, heard as its question goes away answered yes.</summary>
    [Export, DataValue("saving_sound")]
    public string SavingSound { get; set; } = "";

    /// <summary>How many updates pass between its question going away answered yes and its message of having saved.</summary>
    [Export, DataValue("saving_updates")]
    public int SavingUpdates { get; set; }

    /// <summary>How many updates its message of having saved stays up before it can be dismissed.</summary>
    [Export, DataValue("saved_message_hold_updates")]
    public int SavedMessageHoldUpdates { get; set; }

    /// <summary>How many updates nothing shows before its message of having saved begins to open.</summary>
    [Export, DataValue("saved_message_before_opening_updates")]
    public int SavedMessageBeforeOpeningUpdates { get; set; }

    private enum Phase
    {
        DescendToLand,
        LandingBrakes,
        WaitForLandingHatch,
        RaiseArrival,
        FinishLanding,
        Idle,
        WaitForHatchToOpen,
        LowerSamus,
        WaitForHatchToClose,
        RefillOrLeave,
        AskToSave,
        WaitForExitHatch,
        RaiseSamus,
        FinishExit,
        WaitForEngines,
        FireUpEngines,
        SteadyLiftoff,
        AcceleratingLiftoff,
        Away,
    }

    /// <summary>How far each update of its settling moves it, and how far each beat of its bobbing does.</summary>
    private static readonly int[] LandingBrakes = [1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, -1, -1, -1, -1, -1, -1];
    private static readonly int[] Bobs = [1, -1, -1, 1];
    private static readonly int[] DustAcross = [64, 72, 80, -64, -72, -80];

    /// <summary>How many updates its hatch takes to open or close, and each beat of its bobbing lasts.</summary>
    private const int HatchUpdates = 144, BobUpdates = 16;

    /// <summary>How far above her middle its top half sits while she is aboard.</summary>
    private const int TopAboveSamus = 17;

    /// <summary>How much of each thing she carries the ship gives her each update she is aboard.</summary>
    private const int RefillEach = 2;

    private Phase _phase;

    /// <summary>
    /// Whether she is inside it now: coming down with it and rising out of it, taken in, refilled, asked and let out
    /// again, or leaving the planet. Her visor gives off no light while she is (#4381): it showed through the hull.
    /// </summary>
    public bool HasHerAboard => _phase is not (Phase.Idle or Phase.FinishLanding or Phase.FinishExit or Phase.WaitForHatchToOpen);

    private int _timer;
    private int _restY;
    private int _bob;
    private int _bobWait;
    private int _hoverWait;
    private int _brake;
    private int _rumble;
    private Pixels _escapeSpeed;
    private TimelinePlayer? _pad;
    private readonly List<string> _dustEffects = [];

    /// <inheritdoc/>
    public override void ReadValues(DataNode data)
    {
        base.ReadValues(data);
        _dustEffects.Clear();
        _dustEffects.AddRange(data.List("dust_effects").Select(effect => effect.AsText()));
        if (_dustEffects.Count != DustAcross.Length)
            throw data.Problem($"must name {DustAcross.Length} dust effects, one for each place its engines raise dust");
    }

    /// <inheritdoc/>
    protected override void OnEnterRoom()
    {
        _restY = Position.Y.Whole;
        (_phase, _bob, _bobWait, _hoverWait) = (Phase.Idle, 0, 1, 71);
        GetNodeOrNull<ActorVisual>("Top")?.Show(TopPicture);
        if (GetNodeOrNull<ActorVisual>("Bottom") is { } bottom)
        {
            bottom.Position = new Vector2(0, BottomBelowTop);
            bottom.Show(BottomPicture);
        }

        if (GetNodeOrNull<ActorVisual>("Pad") is { } pad)
            pad.Position = new Vector2(0, -PadAboveTop);
        ShowPad(PadClosed);

        // Its lights glow from the room's first update on, among the room's changes of colours.
        var glow = new ColourEffect { Name = "GunshipGlow", StepsFile = GlowFile, OnTerrain = false, OnBackdrops = false };
        Room.AddEffect(glow);
        foreach (ActorVisual piece in GetChildren().OfType<ActorVisual>())
        {
            glow.ShowOn(piece);
            // Its visor greener than the cartridge's, which leans to teal (the owner's, 2026-11-30, #3999).
            piece.Recolour(VisorColours, VisorGreener);
        }
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        base._Process(delta);
        if (GetNodeOrNull<ActorVisual>(BottomPath) is not { } bottom)
            return;
        if (_bandLight.GetParent() is null)
        {
            AirLight.ShowIn(_bandLight);
            AddChild(_bandLight);
        }

        // The band's red as its glow shows it now, its light as strong as that is bright.
        Color red = bottom.ShownAs(BandPictured, BandRegion);
        float level = Math.Max(red.R, Math.Max(red.G, red.B));
        _bandLight.Enabled = bottom.IsVisibleInTree() && bottom.ShownEmission is not null && level > 0 && Room.Session.Light.Shows(Look.Lighting);
        if (!_bandLight.Enabled || bottom.ShownEmission is not { } map)
            return;
        _bandLight.Texture = BandFan(map);
        // The light thrown down is red, black to full as the band pulses: the band's own reds lean to pink (their blue).
        _bandLight.Color = Red;
        _bandLight.Energy = BandStrength * level * Room.Session.Light.Given;
        _bandLight.GlobalPosition = bottom.ToGlobal(bottom.ShownMiddle);
    }

    /// <summary>
    /// The light the band throws down, as a picture centred on its bottom half's picture's middle: from each pixel of the
    /// band (its pictured colour in the glow's map) light falls straight down, spreading wider as it goes and fading
    /// with distance, against its brightest place and lifted (its square root), so it reads well below the band. Made
    /// once a band (<see cref="BandFans"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The map shows no band.</exception>
    private static ImageTexture BandFan(Texture2D map)
    {
        if (BandFans.TryGetValue(map, out ImageTexture? made))
            return made;
        Image image = ContentLibrary.ImageOf(map);
        image.Convert(Image.Format.Rgba8);
        int mapWidth = image.GetWidth(), mapHeight = image.GetHeight();
        byte[] mapPixels = image.GetData();
        var band = new List<(int X, int Y)>();
        for (int y = 0; y < mapHeight; y++)
        {
            for (int x = 0; x < mapWidth; x++)
            {
                int at = 4 * (y * mapWidth + x);
                if (mapPixels[at + 3] > 0 && mapPixels[at] == BandPictured.R8 && mapPixels[at + 1] == BandPictured.G8 && mapPixels[at + 2] == BandPictured.B8)
                    band.Add((x, y));
            }
        }

        if (band.Count == 0)
            throw new InvalidOperationException("The gunship's glow map shows no band of lights to throw light down from.");
        string lies = $"{mapWidth}x{mapHeight}:{string.Join(';', band)}";
        if (!FansByBand.TryGetValue(lies, out ImageTexture? fan))
            FansByBand[lies] = fan = FanOf(band, mapWidth, mapHeight);
        return BandFans[map] = fan;
    }

    /// <summary>The light a band of pixels lying in a map so wide and high throws down (<see cref="BandFan"/>).</summary>
    private static ImageTexture FanOf(List<(int X, int Y)> band, int mapWidth, int mapHeight)
    {
        // Centred on the picture's middle: as far above it as below, so the light's middle is the picture's.
        int width = mapWidth + 2 * BandSide, half = mapHeight / 2 + BandFall, height = 2 * half;
        int left = BandSide, top = half - mapHeight / 2;
        // How much each pixel of the band throws on each pixel it falls by and lies across from it, the same for every
        // pixel of the band: worked out once, not again for each (that held the frame 21 ms as the gunship was first
        // seen leaving, #4326).
        var reaches = new int[BandFall];
        var weights = new float[BandFall][];
        for (int fall = 0; fall < BandFall; fall++)
        {
            float spread = 1.5f + fall * BandSpread;
            float fading = MathF.Exp(-fall / BandFade) / spread;
            int reach = reaches[fall] = (int)MathF.Ceiling(spread * 3);
            weights[fall] = new float[2 * reach + 1];
            for (int dx = -reach; dx <= reach; dx++)
            {
                float across = dx / spread;
                weights[fall][dx + reach] = fading * MathF.Exp(-across * across);
            }
        }

        var strength = new float[width * height];
        foreach ((int bx, int by) in band)
        {
            for (int fall = 0; fall < BandFall; fall++)
            {
                int y = top + by + fall;
                int reach = reaches[fall];
                float[] thrown = weights[fall];
                for (int dx = -reach; dx <= reach; dx++)
                {
                    int x = left + bx + dx;
                    if (x < 0 || x >= width)
                        continue;
                    strength[y * width + x] += thrown[dx + reach];
                }
            }
        }

        float brightest = strength.Max();
        var pixels = new byte[strength.Length * 4];
        for (int i = 0; i < strength.Length; i++)
        {
            // Its spread lifted, so the light reads well below the band and not only at it; grey, as clear as bright.
            float s = MathF.Sqrt(strength[i] / brightest);
            byte level = (byte)Math.Clamp(s * 255.0, 0, 255);
            pixels[4 * i] = pixels[4 * i + 1] = pixels[4 * i + 2] = pixels[4 * i + 3] = level;
        }

        return ImageTexture.CreateFromImage(Image.CreateFromData(width, height, false, Image.Format.Rgba8, pixels));
    }

    /// <inheritdoc/>
    public void Triggered(string what)
    {
        if (what != "land")
            throw new ArgumentException($"The gunship can be told to \"land\", not \"{what}\".", nameof(what));
        // It starts about Samus, where she arrives high over the landing site, with her aboard.
        Player samus = Room.Player;
        samus.ChangeState(new FacingForwardState());
        PlaceAbout(samus);
        (_phase, _hoverWait) = (Phase.DescendToLand, 1);
    }

    /// <inheritdoc/>
    protected override void OnStep()
    {
        Player samus = Room.Player;
        if (--_hoverWait <= 0)
        {
            _hoverWait = 70;
            Sound(HoverSound);
        }

        if (_phase is >= Phase.WaitForLandingHatch and <= Phase.WaitForEngines)
            Bob();
        _pad?.Step();
        if (_pad is not null)
            GetNodeOrNull<ActorVisual>("Pad")?.Show(_pad.Shown);

        switch (_phase)
        {
            case Phase.DescendToLand:
                MoveWithSamus(samus, Pixels.FromNumber(Position.Y.Whole < _restY - 351 ? 4.5 : 2.5));
                if (Position.Y.Whole < _restY)
                    break;

                // The ship alone is set at its landing height, keeping its part of a pixel; Samus stays as far down
                // as the last of the descent took her.
                Position = new PixelPosition(Position.X, Position.Y.WithWhole(_restY));
                (_phase, _brake) = (Phase.LandingBrakes, 0);
                break;

            case Phase.LandingBrakes:
                MoveWithSamus(samus, Pixels.FromWhole(LandingBrakes[_brake]));
                if (++_brake < LandingBrakes.Length)
                    break;
                (_bob, _bobWait) = (0, 1);

                // She is put a pixel right of the ship's middle, which the view does not follow as a move of hers.
                samus.Position = new PixelPosition(samus.Position.X.WithWhole(Position.X.Whole + 1), samus.Position.Y);
                Room.Session.Camera.TakePlayerToHaveStoodAtX(samus.Position.X.Whole);
                OpenHatch();
                _phase = Phase.WaitForLandingHatch;
                break;

            case Phase.WaitForLandingHatch:
                if (--_timer <= 0)
                    _phase = Phase.RaiseArrival;
                break;

            case Phase.RaiseArrival:
                samus.Position -= PixelOffset.FromWhole(0, 1);
                if (samus.Position.Y.Whole >= _restY - 30)
                    break;
                CloseHatch(sounding: false);
                _phase = Phase.FinishLanding;
                break;

            case Phase.FinishLanding:
                if (--_timer > 0)
                    break;
                _phase = Phase.Idle;

                // She is let go still in the front view.
                samus.ChangeState(new StandingForwardState());
                // Having landed, the game is saved.
                Save();
                break;

            case Phase.Idle:
                TakeSamusIn(samus);
                break;

            case Phase.WaitForHatchToOpen:
                if (--_timer <= 0)
                    _phase = Phase.LowerSamus;
                break;

            case Phase.LowerSamus:
                samus.Position += PixelOffset.FromWhole(0, 2);
                if (samus.Position.Y.Whole < _restY + 18)
                    break;
                CloseHatch(sounding: false);
                _phase = Phase.WaitForHatchToClose;
                break;

            case Phase.WaitForHatchToClose:
                if (--_timer <= 0)
                    _phase = Phase.RefillOrLeave;
                break;

            case Phase.RefillOrLeave:
                if (Room.Session.Progress.Has(StoryEvents.EscapeStarted))
                {
                    // She has made it: the countdown stops.
                    Room.Session.Service<Escape>().Stop();
                    (_phase, _timer) = (Phase.WaitForEngines, 5);
                    break;
                }

                if (!Refill(samus))
                    _phase = Phase.AskToSave;
                break;

            case Phase.AskToSave:
                // The saving is heard and told of before the answer comes back: play stays stopped through both,
                // and the answer is back before the ship's next turn.
                if (SaveQuestion.Length > 0)
                    Room.Session.RequestQuestion(SaveQuestion, Answered, SavedMessage.Length == 0 ? null
                        : new MessageAfterYes(SavingSound, SavingUpdates, SavedMessage, SavedMessageHoldUpdates, SavedMessageBeforeOpeningUpdates));
                else
                    Answered(yes: false);
                break;

            case Phase.WaitForExitHatch:
                if (--_timer <= 0)
                    _phase = Phase.RaiseSamus;
                break;

            case Phase.RaiseSamus:
                samus.Position -= PixelOffset.FromWhole(0, 2);
                if (samus.Position.Y.Whole >= _restY - 30)
                    break;
                CloseHatch(sounding: true);
                _phase = Phase.FinishExit;
                break;

            case Phase.FinishExit:
                if (--_timer > 0)
                    break;
                _phase = Phase.Idle;
                samus.ChangeState(new StandingForwardState());
                break;

            case Phase.WaitForEngines:
                if (--_timer <= 0)
                    (_phase, _rumble) = (Phase.FireUpEngines, 0);
                break;

            case Phase.FireUpEngines:
                // It shakes on the ground, harder as its engines catch, and raises dust.
                int shake = (_rumble >= 64 ? 2 : 1) * (_rumble % 2 == 1 ? 1 : -1);
                samus.Position += PixelOffset.FromWhole(0, shake);
                PlaceAbout(samus);
                if (++_rumble == 64)
                {
                    // Each cloud is one of the enemies' shots on the cartridge: it holds one of the room's places while
                    // it plays, and is not made with none free.
                    for (int cloud = 0; cloud < DustAcross.Length; cloud++)
                        Room.Spawn(Effect.Of(FrameTimeline.Read(Room.Content.ReadData(_dustEffects[cloud])), samus.Position + PixelOffset.FromWhole(DustAcross[cloud], 80), holdsPlace: true));
                }

                if (_rumble >= 128)
                    _phase = Phase.SteadyLiftoff;
                break;

            case Phase.SteadyLiftoff:
                samus.Position -= PixelOffset.FromWhole(0, 2);
                PlaceAbout(samus);
                if (Position.Y.Whole < _restY - 223)
                    (_phase, _escapeSpeed) = (Phase.AcceleratingLiftoff, Pixels.FromWhole(2));
                break;

            case Phase.AcceleratingLiftoff:
                Accelerate(samus);
                if (Position.Y.Whole >= _restY - 863)
                    break;
                _phase = Phase.Away;
                foreach (NodePath path in ToldWhenAway)
                    (GetNode(path) as ITriggerTarget ?? throw new InvalidOperationException($"The gunship is to tell \"{path}\" to start once it is away, but that is nothing that can be told.")).Triggered("start");
                break;

            case Phase.Away:
                Accelerate(samus);
                break;

            default:
                throw new InvalidOperationException($"The gunship has no step {_phase}.");
        }
    }

    /// <summary>With Samus standing on its hatch, a press of down takes her in.</summary>
    private void TakeSamusIn(Player samus)
    {
        if (!samus.Input.WasPressed(GameAction.Down) || samus.State is not (StandingState or StandingForwardState))
            return;
        PixelOffset from = samus.Position - Position;
        if (from.X.Whole <= -8 || from.X.Whole > 8 || from.Y.Whole <= -64 || from.Y.Whole > 0)
            return;
        samus.ChangeState(new FacingForwardState(turned: true));

        // Going aboard ends an elevator's ride and disarms its door.
        ElevatorJourney.Of(Room.Session).End();

        // She is put over the ship's middle, keeping her part of a pixel, and the view does not follow that.
        if (samus.Position.X.Whole != Position.X.Whole)
        {
            samus.Position = new PixelPosition(samus.Position.X.WithWhole(Position.X.Whole), samus.Position.Y);
            Room.Session.Camera.TakePlayerToHaveStoodAtX(samus.Position.X.Whole);
        }

        OpenHatch();
        _phase = Phase.WaitForHatchToOpen;
    }

    /// <summary>Gives her a little of everything she is short of. Returns whether she is still short of anything.</summary>
    /// <summary>
    /// Her answer has come back: a yes saves, and either way the pad opens to let her out, with its sound. It is
    /// acted on as it comes back, on the turn that asked, and the pad's wait counts from the ship's next turn: the
    /// cartridge's ship asks, saves and opens its pad in one turn (<c>$A2:AB1F</c>).
    /// </summary>
    private void Answered(bool yes)
    {
        if (yes)
            Save();
        OpenHatch();
        _phase = Phase.WaitForExitHatch;
    }

    /// <summary>Saves the game, to resume at the entry point it names.</summary>
    private void Save()
    {
        if (SavesAt.Length == 0)
            throw new InvalidOperationException($"The gunship \"{Name}\" names no entry point for a game saved in it to resume at.");
        Room.Session.RequestSave(Room.SceneFilePath, SavesAt);
    }

    private static bool Refill(Player samus)
    {
        Inventory inventory = samus.Inventory;

        // Her energy takes its two; what of them it has no room for goes to her reserves, on the same update.
        EnergyRestore.Give(inventory, RefillEach);
        bool shortOfAny = !inventory.IsFull(Inventory.Energy) || !inventory.IsFull(Amounts.ReserveEnergy);
        foreach (string amount in new[] { Amounts.Missiles, Amounts.SuperMissiles, Amounts.PowerBombs })
        {
            inventory.Add(amount, RefillEach);
            shortOfAny |= !inventory.IsFull(amount);
        }

        return shortOfAny;
    }

    private void Accelerate(Player samus)
    {
        _escapeSpeed += Pixels.FromNumber(0.25);
        if (_escapeSpeed >= Pixels.FromWhole(10))
            _escapeSpeed = Pixels.FromWhole(9);
        samus.Position -= new PixelOffset(Pixels.Zero, _escapeSpeed);
        PlaceAbout(samus);
    }

    /// <summary>Sets the ship about Samus: its top a set height above her whole place, keeping its own part of a pixel.</summary>
    private void PlaceAbout(Player samus) =>
        Position = new PixelPosition(Position.X, Position.Y.WithWhole(samus.Position.Y.Whole - TopAboveSamus));

    /// <summary>Moves the ship, and Samus with it.</summary>
    private void MoveWithSamus(Player samus, Pixels down)
    {
        Position += new PixelOffset(Pixels.Zero, down);
        samus.Position += new PixelOffset(Pixels.Zero, down);
    }

    /// <summary>It bobs where it hovers.</summary>
    private void Bob()
    {
        if (--_bobWait > 0)
            return;
        _bobWait = BobUpdates;
        Position += PixelOffset.FromWhole(0, Bobs[_bob]);
        _bob = (_bob + 1) % Bobs.Length;
    }

    private void OpenHatch()
    {
        ShowPad(PadOpening);
        _timer = HatchUpdates;
        Sound(PadOpeningSound);
    }

    private void CloseHatch(bool sounding)
    {
        ShowPad(PadClosing);
        _timer = HatchUpdates;
        if (sounding)
            Sound(PadClosingSound);
    }

    private void ShowPad(string timeline)
    {
        if (timeline.Length > 0)
            _pad = new TimelinePlayer(FrameTimeline.Read(Room.Content.ReadData(timeline)));
    }

    private void Sound(string sound)
    {
        if (sound.Length > 0)
            Room.Session.Sounds.Request(sound, channel: "objects");
    }
}
