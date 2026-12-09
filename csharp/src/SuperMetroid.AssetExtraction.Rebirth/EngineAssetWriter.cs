using System.Text.Json.Nodes;
using SuperMetroid.AssetExtraction.Cartridge;
using SuperMetroid.AssetExtraction.Installation;
using SuperMetroid.Core.Enemies;

namespace SuperMetroid.AssetExtraction.Engine;

/// <summary>
/// Writes the Godot game's assets from an installation: its pictures cut from the installed sheets, and its data
/// files, whose values and timelines come from the old game's own definitions. The Godot project names every file
/// it wants; what is written here is written under those names.
/// </summary>
public sealed partial class EngineAssetWriter
{
    private readonly EngineAssetTree _tree;
    private readonly EngineSheets _sheets;

    /// <summary>The cartridge's decoded parts, which every data file and picture not cut from a sheet is written from.</summary>
    private readonly DecodedCartridge _cartridge;
    private EngineRoomObjects? _roomObjects;

    /// <summary>
    /// Whether what runs is a part written alongside the rooms (<see cref="AlongsideParts"/>), on that part's thread or
    /// one it started: such a part reads neither the rooms' layouts nor their objects, which the rooms' parts are
    /// changing meanwhile.
    /// </summary>
    private readonly AsyncLocal<bool> _alongsideTheRooms = new();

    /// <summary>The pictures of the things drawn with a room's own blocks; there once the layouts have said which sets of graphics there are.</summary>
    /// <exception cref="InvalidOperationException">A part written alongside the rooms asks for them, or they are asked for before the layouts are written.</exception>
    private EngineRoomObjects RoomObjects => _alongsideTheRooms.Value
        ? throw new InvalidOperationException("A part written alongside the rooms asks for the room objects' pictures: it belongs with the rooms (RoomParts).")
        : _roomObjects ?? throw new InvalidOperationException("The room objects' pictures are asked for before the layouts are written.");

    /// <summary>
    /// The pictures the parts read back once written, each part's by its own rule, which the tree keeps as given
    /// (<see cref="EngineAssetTree.KeepForReading"/>).
    /// </summary>
    private static readonly Func<string, bool>[] PicturesReadBack =
    [
        // The emission maps of the glowing enemies that glow by their maps of regions, given after their pictures.
        IsPictureGlowingInRegions,
        // The gates' lamps.
        IsGateColumnPicture,
        // The shutters' and the elevator platforms' lamps and the glass of Mother Brain's tank, from the rooms' blocks.
        IsRoomBlockPicture,
        // The pause screen's options field and page.
        IsPausePicture,
        // The guardians' eyes in the statue hall.
        IsStatueHallPicture,
        // The stars beside a planet in the menus' and Ceres's space.
        IsSpaceBesidePlanet,
    ];

    /// <summary>Whether <paramref name="path"/> is a picture of one of the rooms' blocks.</summary>
    private static bool IsRoomBlockPicture(string path) => path.StartsWith("tiles/", StringComparison.Ordinal);

    private EngineAssetWriter(DecodedCartridge cartridge, EngineAssetTree tree, Task audio)
    {
        _tree = tree;
        foreach (Func<string, bool> pictures in PicturesReadBack)
            tree.KeepForReading(pictures);
        tree.WhenGiven(IsOnePicture, GiveEnemyGlows);
        _sheets = new EngineSheets(cartridge);
        _cartridge = cartridge;
        _audio = audio;
    }

    /// <summary>
    /// The parts that make the rooms, in the order they are written, each with what a watcher is told is being written:
    /// the layouts, what is drawn with the rooms' own blocks, and everything that gives the layouts their patches, whose
    /// order is the order of the patches. Written alongside <see cref="AlongsideParts"/>.
    /// </summary>
    private static readonly (string Writing, Action<EngineAssetWriter> Write)[] RoomParts =
    [
        ("the rooms' tiles", writer => writer.BuildLayouts()),
        ("the rooms' filled spaces", writer => writer.WriteFills()),
        ("the doors' caps", writer => writer.WriteDoorCaps()),
        ("the gates", writer => writer.WriteGates()),
        ("the stations", writer => writer.WriteStations()),
        ("the items", writer => writer.WriteItems()),
        ("the glass tube", writer => writer.WriteGlassTube()),
        ("Spore Spawn", writer => writer.WriteSporeSpawn()),
        ("Kraid", writer => writer.WriteKraid()),
        ("Crocomire", writer => writer.WriteCrocomire()),
        ("Botwoon", writer => writer.WriteBotwoon()),
        ("the baby Metroid", writer => writer.WriteBabyMetroid()),
        ("Mother Brain", writer => writer.WriteMotherBrain()),
        ("the eye doors", writer => writer.WriteEyeDoorEye()),
        ("the Chozo statues", writer => writer.WriteChozoStatues()),
        ("the Torizos", writer => writer.WriteTorizos()),
        ("Draygon", writer => writer.WriteDraygon()),
        ("the rooms' patches", writer => writer.WriteRoomPatches()),
        ("the backdrops", writer => writer.WriteBackdrops()),
        ("the doors' lit colours", writer => writer.WriteDoorLitColours()),
        ("the statue hall", writer => writer.WriteStatueHall()),
        ("the liquids and overlays", writer => writer.WriteLiquidsAndOverlays()),
        ("Ceres's floors", writer => writer.WriteCeresFloors()),
        ("Ceres's debris", writer => writer.WriteCeresDebris()),
        ("Ridley's wings at Ceres", writer => writer.WriteCeresGetawayWings()),
        ("the arrival at Ceres", writer => writer.WriteCeresArrival()),
        ("the Samus eaters", writer => writer.WriteSamusEaters()),
        ("the status bar", writer => writer.WriteHud()),
        ("the menus", writer => writer.WriteMenus()),
        ("the rooms' scrolling", writer => writer.WriteScrollLayouts()),
    ];

    /// <summary>
    /// The parts written alongside the rooms (<see cref="RoomParts"/>), in the order they are written: none reads the
    /// rooms' layouts or their objects, which those parts are making meanwhile, and one that tries fails
    /// (<see cref="_alongsideTheRooms"/>).
    /// </summary>
    private static readonly (string Writing, Action<EngineAssetWriter> Write)[] AlongsideParts =
    [
        ("what the rooms share", writer => writer.WriteShared()),
        ("the enemies", writer => writer.WriteEnemies()),
        ("the rooms' objects", writer => writer.WriteObjects()),
        ("the animals", writer => writer.WriteAnimals()),
        ("the Yard", writer => writer.WriteYard()),
        ("the Magdollite", writer => writer.WriteMagdollite()),
        ("Shaktool", writer => writer.WriteShaktool()),
        ("the Nuclear Waffle", writer => writer.WriteNuclearWaffle()),
        ("Phantoon", writer => writer.WritePhantoon()),
        ("Ridley", writer => writer.WriteRidley()),
        ("Samus", writer => writer.WriteSamus()),
        ("the escape shaft's wall's blast", writer => writer.WriteEscapeShaftWallBlast()),
        ("the opening", writer => writer.WriteIntro()),
        ("Ceres's destruction", writer => writer.WriteCeresDestruction()),
        ("the ending", writer => writer.WriteEnding()),
        ("the pause screen", writer => writer.WritePause()),
        ("the choice of saved game", writer => writer.WriteFileSelect()),
        ("the options", writer => writer.WriteOptions()),
        ("the save map", writer => writer.WriteSaveMap()),
        ("the music sets", writer => writer.WriteMusicSets()),
    ];

    /// <summary>
    /// The parts written once the rooms and what is written alongside them are done, in the order they are written:
    /// those that read what the others gave.
    /// </summary>
    private static readonly (string Writing, Action<EngineAssetWriter> Write)[] FinishingParts =
    [
        // The sounds and the music, begun with the writing (Write): this part waits for them.
        ("the sounds and the music", writer => writer._audio.GetAwaiter().GetResult()),
        // The words once everything that shows words has given them.
        ("the words", writer => writer.WriteWords()),
        // The looks of the rooms' enemies after everything that writes an enemy.
        ("the looks of the rooms' enemies", writer => writer.WriteRoomLooks()),
        // The glass of Mother Brain's tank marks its tiles as lighting once its patches are given, before the layouts are written.
        ("the glass of Mother Brain's tank", writer => writer.WriteMotherBrainGlassGlows()),
        // The layouts after everything that gives them their patches.
        ("the rooms", writer => writer.Layouts.WriteAll()),
        // The rooms' colour effects read the rooms' pictures as they were cut, and give nothing to anything else.
        ("the rooms' colour effects", writer => writer.WriteRoomColourEffects()),
        // The hot rooms' glow reads the rooms' blocks as they were cut and their heat effects' colours.
        ("the hot rooms' glow", writer => writer.WriteHeatGlows()),
        // The lamps over the growing shutters read the rooms' blocks as they were cut.
        ("the shutters' lamps", writer => writer.WriteShutterLampGlows()),
        // The elevator platforms' zaps and lamps read the rooms' blocks as they were cut.
        ("the elevator platforms' lamps", writer => writer.WriteElevatorPlatformGlows()),
        // The glowing enemies' emission maps read their pictures once every enemy has written them.
        ("the glowing enemies", writer => writer.WriteEnemyGlows()),
        // The pictures' names once every picture and map has been given, with the ids of what each shows.
        ("the pictures' names", writer => writer._tree.WritePictureNames()),
    ];

    /// <summary>Writes <paramref name="parts"/> in order, telling <paramref name="progress"/> of each as it begins.</summary>
    private static void WriteParts(EngineAssetWriter writer, (string Writing, Action<EngineAssetWriter> Write)[] parts, IProgress<string>? progress)
    {
        foreach ((string writing, Action<EngineAssetWriter> write) in parts)
        {
            progress?.Report($"Writing {writing}…");
            write(writer);
        }
    }

    /// <summary>Writes <see cref="AlongsideParts"/>, as parts that never read the rooms.</summary>
    private void WriteAlongsideTheRooms(IProgress<string>? progress)
    {
        _alongsideTheRooms.Value = true;
        WriteParts(this, AlongsideParts, progress);
    }

    /// <summary>How many parts the assets are written in: how many times <see cref="Write"/> tells its progress.</summary>
    public static int PartCount => RoomParts.Length + AlongsideParts.Length + FinishingParts.Length;

    /// <summary>
    /// Writes the assets from the ROM at <paramref name="rom"/> into the directory <paramref name="assets"/>, which is
    /// the Godot project's <c>assets</c> folder, with the empty <c>.gdignore</c> that keeps the Godot editor from
    /// importing them: the sounds and the music, begun at once, and everything else from the cartridge's decoded parts.
    /// </summary>
    /// <param name="rom">The ROM file the assets are written from.</param>
    /// <param name="assets">The folder the assets are written into.</param>
    /// <param name="progress">Told each part of the writing as it starts; null for a writing nobody watches.</param>
    /// <param name="written">Told how many files have been written, after each; null for a writing nobody watches.</param>
    /// <param name="refuseCopies">Whether a picture drawn twice is refused (<see cref="EngineAssetTree.WritePicture"/>).</param>
    /// <param name="detailScale">
    /// How many times larger the high-detail copy of each picture is made (<see cref="EngineAssetTree.DetailFolder"/>); 1
    /// for none.
    /// </param>
    internal static void Write(string rom, string assets, IProgress<string>? progress, Action<int>? written, bool refuseCopies, int detailScale = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rom);
        ArgumentException.ThrowIfNullOrWhiteSpace(assets);
        // The sounds and the music read the cartridge alone and nothing else reads them, and they render on every core:
        // they are written alongside everything else rather than after it, on the processors the rest leaves idle, as
        // nothing waits on them until the end.
        using var idle = new IdleProcessorScheduler();
        using var tree = new EngineAssetTree(assets, refuseCopies, written) { DetailScale = detailScale };
        Task audio = idle.Run(() => EngineAudio.Write(tree, rom));
        var failures = new List<Exception>();
        try
        {
            byte[] bytes;
            using (Stream source = File.OpenRead(rom))
                bytes = SupportedCartridge.Read(source);
            var cartridge = new DecodedCartridge(new CartridgeImportAddressSpace(bytes));
            var writer = new EngineAssetWriter(cartridge, tree, audio);

            // The rooms, and what never reads them, are written at once, each in its own order, on threads of their
            // own; what reads what both gave is written once both are done, and not at all if either failed.
            Task rooms = Task.Factory.StartNew(
                () => WriteParts(writer, RoomParts, progress), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Task alongside = Task.Factory.StartNew(
                () => writer.WriteAlongsideTheRooms(progress), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            try
            {
                Task.WaitAll(rooms, alongside);
            }
            catch (AggregateException lanes)
            {
                failures.AddRange(lanes.InnerExceptions);
            }

            if (failures.Count == 0)
                WriteParts(writer, FinishingParts, progress);
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        // Whatever happened to the rest, the sounds and the music, and every file the tree was given, are done before
        // the writing is: never left writing into a folder about to be removed. Every failure is told, each once.
        try
        {
            audio.GetAwaiter().GetResult();
        }
        catch (Exception audioFailed)
        {
            Told(audioFailed);
        }

        try
        {
            tree.Finish();
        }
        catch (AggregateException treeFailed)
        {
            foreach (Exception each in treeFailed.InnerExceptions)
                Told(each);
        }

        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1)
            throw new AggregateException(failures);

        // Godot leaves a folder holding a .gdignore alone: the game reads its assets as files, never as imported resources.
        File.WriteAllBytes(Path.Combine(assets, ".gdignore"), []);

        void Told(Exception failure)
        {
            if (!failures.Contains(failure))
                failures.Add(failure);
        }
    }

    /// <summary>The writing of the sounds and the music, begun before the installation is read.</summary>
    private readonly Task _audio;

    /// <summary>Reads the rooms' layouts, which say which sets of graphics there are, and readies the pictures of what is drawn with them.</summary>
    private void BuildLayouts()
    {
        var layouts = new EngineLayouts(_tree, _sheets, _cartridge.RoomTerrain, _cartridge.RoomObjectFrames, _cartridge.XrayRevealDocument);
        layouts.BuildAll();
        _layouts = layouts;
        _roomObjects = new EngineRoomObjects(_tree, _sheets, _cartridge.RoomObjectFrames, layouts.GraphicsSets);
    }

    /// <summary>
    /// Starts an enemy's data file: its pictures are cut from the installed sheet named for the old enemy, into a
    /// folder beside the file named as the file is.
    /// </summary>
    /// <param name="file">The data file, as the Godot project names it.</param>
    /// <param name="type">The Godot type that reads the file.</param>
    /// <param name="id">The old game's enemy.</param>
    /// <param name="sheets">
    /// The installed sheets its pictures are on, where they are not the one sheet named as the old enemy is: the
    /// sheets of each of its parts.
    /// </param>
    /// <remarks>
    /// One drawn from the sheet of its own name that the old game draws in colours of the room's own, a look for some
    /// rooms and another for others, has a set of its pictures for each look, in a folder named as its own with an
    /// underscore and the look's word after it, which its timelines name by <see cref="LookPlaceholder"/>; the room
    /// places it with the look it is drawn in there, as <see cref="WriteRoomLooks"/> writes for the room generator.
    /// </remarks>
    /// <exception cref="InvalidDataException">Two of its looks differ in more than their colours.</exception>
    internal EngineEnemy Enemy(string file, string type, EnemyDefinitionId id, params ReadOnlySpan<string> sheets)
    {
        string folder = file[..file.LastIndexOf('.')];
        if (sheets.Length > 0)
        {
            var named = new List<string>();
            foreach (string sheet in sheets)
                named.Add(_sheets.EnemySheet(sheet));
            return Enemy(file, type, id, named, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [folder] = named }, cutsPictures: true);
        }

        string enemy = EnemyDefinitionIdKeys.Installed.Of(id);
        IReadOnlyList<EngineEnemyLook> looks = _sheets.EnemyLooks(enemy);
        if (looks.Count == 1)
            return Enemy(file, type, id, [looks[0].Sheet], new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [folder] = [looks[0].Sheet] }, cutsPictures: true);

        // Its pictures are shown only from its looks' folders, so they are laid out under its own name and not cut there.
        var places = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (EngineEnemyLook look in looks)
            places[$"{folder}_{look.Word}"] = [look.Sheet];
        EngineEnemy drawn = Enemy(file, type, id, [looks[0].Sheet], places, cutsPictures: false);
        CutLooks(folder, enemy, looks, drawn.Pictures);
        return drawn.PictureSets(LookPlaceholder);
    }

    /// <summary>
    /// Cuts a set of the pictures of <paramref name="enemy"/>, an old enemy drawn in more than one look, for each of
    /// its looks, into the folder named <paramref name="folder"/> with an underscore and the look's word after it, and
    /// keeps which look each room's enemy population draws it in, for <see cref="WriteRoomLooks"/>.
    /// </summary>
    /// <param name="folder">The folder its pictures are named under where they name no look.</param>
    /// <param name="enemy">The old enemy, by the installation's name for it.</param>
    /// <param name="looks">Its looks, as the installation lists them.</param>
    /// <param name="laidOut">Its pictures as one of its looks lays them out, which every look's set must match.</param>
    /// <exception cref="InvalidDataException">
    /// Two of its looks differ in more than their colours, or the rooms of one population draw it in two looks.
    /// </exception>
    private void CutLooks(string folder, string enemy, IReadOnlyList<EngineEnemyLook> looks, EngineSheetPictures laidOut)
    {
        foreach (EngineEnemyLook look in looks)
        {
            EngineSheetPictures set = _sheets.Cut(_tree, GameInstallationLayout.EnemySheetDirectoryName, $"{folder}_{look.Word}", look.Sheet);
            if (!set.LaidOutAs(laidOut))
                throw new InvalidDataException($"The look {look.Word} of {enemy} ({look.Sheet}) differs from its look {looks[0].Word} ({looks[0].Sheet}) in more than its colours.");
            foreach (string population in look.Populations)
            {
                lock (_roomLooksGate)
                {
                    if (!_roomLooks.TryGetValue(population, out SortedDictionary<string, string>? drawnThere))
                        _roomLooks[population] = drawnThere = new SortedDictionary<string, string>(StringComparer.Ordinal);
                    if (drawnThere.TryGetValue(enemy, out string? had) && had != look.Word)
                        throw new InvalidDataException($"The rooms of {population} draw {enemy} in the looks {had} and {look.Word}.");
                    drawnThere[enemy] = look.Word;
                }
            }
        }
    }

    /// <summary>
    /// Starts the data file of an enemy that only the rooms whose enemy populations are <paramref name="populations"/>
    /// place: its pictures are cut from the sheet those rooms draw it from, whatever other rooms draw it in.
    /// </summary>
    /// <exception cref="InvalidDataException">The rooms do not all draw it, or draw it in more than one look.</exception>
    internal EngineEnemy EnemyPlacedIn(string file, string type, EnemyDefinitionId id, IEnumerable<string> populations)
    {
        string sheet = _sheets.EnemySheetIn(EnemyDefinitionIdKeys.Installed.Of(id), populations);
        return Enemy(file, type, id, [sheet], new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [file[..file.LastIndexOf('.')]] = [sheet] }, cutsPictures: true);
    }

    /// <summary>What a picture's name holds where the word of the look it is shown in goes, after the enemy's folder and an underscore.</summary>
    private const string LookPlaceholder = "_{look}";

    /// <summary>The data file the room generator reads the looks of the rooms' enemies from.</summary>
    private const string RoomLooksFile = "enemies/looks_by_room.json";

    /// <summary>For each room's enemy population, the word of the look each enemy drawn in a look of the room's own is drawn in there.</summary>
    private readonly SortedDictionary<string, SortedDictionary<string, string>> _roomLooks = new(StringComparer.Ordinal);

    /// <summary>Taken around each change of <see cref="_roomLooks"/>: enemies are written in the rooms' parts and alongside them at once.</summary>
    private readonly Lock _roomLooksGate = new();

    /// <summary>
    /// Writes, for the room generator, which look each room's enemy population draws each enemy in that is drawn in a
    /// look of the room's own: by the population's name, each such enemy by its name in the old game's list of
    /// enemies, with the word of its look.
    /// </summary>
    private void WriteRoomLooks()
    {
        var written = new System.Text.Json.Nodes.JsonObject();
        foreach ((string population, SortedDictionary<string, string> drawn) in _roomLooks)
        {
            var enemies = new System.Text.Json.Nodes.JsonObject();
            foreach ((string enemy, string word) in drawn)
                enemies[enemy] = word;
            written[population] = enemies;
        }

        _tree.WriteData(RoomLooksFile, written);
    }

    /// <summary>
    /// Starts an enemy's data file whose pictures are cut from the sheets <paramref name="named"/> into a folder beside
    /// the file named as the file is, with the colours of its hurt flash and of its being frozen for the places
    /// <paramref name="places"/> its pictures are shown from. Where <paramref name="cutsPictures"/> is not asked, they
    /// are only laid out there, for one shown from other folders alike.
    /// </summary>
    private EngineEnemy Enemy(
        string file, string type, EnemyDefinitionId id, IReadOnlyList<string> named, IReadOnlyDictionary<string, IReadOnlyList<string>> places, bool cutsPictures)
    {
        const string family = GameInstallationLayout.EnemySheetDirectoryName;
        string folder = file[..file.LastIndexOf('.')];
        EngineSheetPictures pictures = cutsPictures ? _sheets.Cut(_tree, family, folder, [.. named]) : _sheets.LayOut(family, folder, [.. named]);
        var enemy = new EngineEnemy(_tree, _sheets, file, type, id, pictures, places);

        // The colours it is shown in on the updates its hurt flash shows: the cartridge's one flash shade over its
        // own pictures, each of their colours as a pale grey or white.
        System.Text.Json.Nodes.JsonObject flash = ShadeChange(SuperMetroid.Core.Enemies.Drawing.EnemyShades.HurtFlash.Key, family, places);

        // One whose sheets give the flash no colours of its own (a statue, a Torizo, which show a hurt their own way)
        // says nothing, and is shown brighter by the engine.
        if (flash.Any(place => place.Value is System.Text.Json.Nodes.JsonObject { Count: > 0 }))
            enemy.Group("hurt_colours", flash);

        // The colours it is shown in while it shows frozen: the cartridge's one frozen shade over its own pictures.
        // One whose sheets have no such shade, or give it no colours of its own, says nothing, and is tinted by the
        // engine if it is ever frozen.
        string frozenShade = SuperMetroid.Core.Enemies.Drawing.EnemyShades.Frozen.Key;
        if (places.Values.SelectMany(sheets => sheets).All(sheet => _sheets.HasShade(family, sheet, frozenShade)))
        {
            System.Text.Json.Nodes.JsonObject frozen = ShadeChange(frozenShade, family, places);
            if (frozen.Any(place => place.Value is System.Text.Json.Nodes.JsonObject { Count: > 0 }))
                enemy.Group("frozen_colours", frozen);
        }
        return enemy;
    }
}
