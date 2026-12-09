using Godot;

namespace Engine.Content;

/// <summary>
/// Loads the game's assets: art, sound, room layouts and data files, each named by its path within the assets tree.
/// It is the one place that turns such a path into a file, and the one place that knows where the assets tree is:
/// the project's own assets folder while developing, the installed folder in an exported game, or the folder the
/// command line names after <see cref="FolderArgument"/> in place of either. A picture's path is its name: the picture
/// is stored once, by what it shows, with every flip and rotation of it, and its name turned into its file and the turn
/// that makes it from the file by the tree's list of names, read whole as the library is made
/// (<see cref="PictureNames"/>, <see cref="PictureTurn"/>, #4749). A folder of replacements may be laid over the tree
/// (<see cref="ReplaceFrom"/>): a file in it is read in place of the tree's file or picture of the same name.
/// </summary>
public sealed partial class ContentLibrary
{
    /// <summary>
    /// The argument that has the running program read its assets from another folder, the folder after it, in place of
    /// the project's or the installed one: assets made from another ROM, or edited, are tried without being copied
    /// over those. An exported game makes nothing into a folder named so; it reads it as it is.
    /// </summary>
    public const string FolderArgument = "--assets=";

    /// <summary>
    /// The folder <paramref name="arguments"/> ask the assets to be read from, after <see cref="FolderArgument"/>, as
    /// an absolute path; null when none asks.
    /// </summary>
    /// <exception cref="ArgumentException">The argument names no folder.</exception>
    /// <exception cref="DirectoryNotFoundException">There is no folder where it names.</exception>
    public static string? AskedFolder(IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        string? asked = arguments.FirstOrDefault(argument => argument.StartsWith(FolderArgument, StringComparison.Ordinal));
        if (asked is null)
            return null;
        string folder = asked[FolderArgument.Length..];
        if (folder.Length == 0)
            throw new ArgumentException($"\"{asked}\" names no folder to read the assets from.");
        folder = Path.GetFullPath(folder);
        return Directory.Exists(folder) ? folder : throw new DirectoryNotFoundException($"There is no assets folder at {folder}, as \"{asked}\" asks.");
    }

    /// <summary>
    /// The folder the running program's command line names for its assets (<see cref="FolderArgument"/>), or null. An
    /// exported game takes arguments it does not know of among its own; one started from the editor, after "--".
    /// </summary>
    private static readonly Lazy<string?> CommandLineFolder = new(() => AskedFolder([.. OS.GetCmdlineArgs(), .. OS.GetCmdlineUserArgs()]));

    /// <summary>Whether the running program's command line names the folder its assets are read from (<see cref="FolderArgument"/>).</summary>
    public static bool IsFolderAsked => CommandLineFolder.Value is not null;

    /// <summary>
    /// The folder an exported game's assets are installed in. They are made from the player's own ROM and never
    /// ship with the game, so they lie outside it, in a folder named "assets": beside the game's executable, or on
    /// Android in the game's own folder of the device's storage, which a computer can copy into and the game needs
    /// no permission to read.
    /// </summary>
    public static string InstalledFolder => Path.Combine(
        OS.GetName() == "Android"
            ? OS.GetSystemDir(OS.SystemDir.Documents, sharedStorage: false)
            : Path.GetDirectoryName(OS.GetExecutablePath()) ?? throw new InvalidOperationException("The game's executable has no folder."),
        "assets");

    /// <summary>The assets tree's folder, as an absolute path.</summary>
    private readonly string _root;

    /// <summary>
    /// The textures loaded and kept, by their files (<see cref="TextureKey"/>), each with the stretch of play it was last
    /// asked for in: names that show the same picture share one. A library and those made from it for a set of graphics
    /// share them.
    /// </summary>
    private readonly LoadedPictures _textures;

    /// <summary>The textures a library keeps, and the stretch of play now under way (<see cref="LetGoOfUnusedPictures"/>).</summary>
    private sealed class LoadedPictures
    {
        public Dictionary<string, (Texture2D Texture, int Stretch)> ByPath { get; } = new(StringComparer.Ordinal);

        /// <summary>The textures kept for as long as the library, never let go of between rooms (<see cref="LoadKeptTexture"/>).</summary>
        public HashSet<string> Kept { get; } = new(StringComparer.Ordinal);

        public int Stretch { get; set; }

        /// <summary>The pictures of rooms' tiles read so far, as images, by their files (<see cref="TextureKey"/>, <see cref="TileSurfaces"/>).</summary>
        public Dictionary<string, PictureSurfaces> Tiles { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// The files found in the assets folder, by their full path: a file found stays, as nothing takes assets away
        /// while the game runs. One not found is looked for again, as one extracted meanwhile may be there. Every picture
        /// read looked on the disk for it and its map of regions, as much of reading it as reading the picture (#4439).
        /// </summary>
        public HashSet<string> Present { get; } = new(StringComparer.Ordinal);

        /// <summary>Each picture asked for so far and the name of its map of regions, by name; none where it has none (<see cref="RegionsOf"/>).</summary>
        public Dictionary<string, string?> RegionMaps { get; } = new(StringComparer.Ordinal);

        /// <summary>Each picture's map by each name, by the picture's name; null for a picture with none (<see cref="MapOf"/>).</summary>
        public Dictionary<(string Path, string Map), string?> Maps { get; } = [];

        /// <summary>Each picture's front part by the picture's name; null for one with none (<see cref="FrontOf"/>).</summary>
        public Dictionary<string, string?> Fronts { get; } = new(StringComparer.Ordinal);

        /// <summary>The folder of replacements laid over the tree, as an absolute path; null while none is (<see cref="ReplaceFrom"/>).</summary>
        public string? Replacements { get; set; }

        /// <summary>How many times larger the tree's high-detail copies are, once read (<see cref="DetailScale"/>).</summary>
        public int? DetailScale { get; set; }
    }

    /// <summary>
    /// The scenes loaded so far, by path, by every library of the process: Godot's loader finds a scene, and the
    /// resources it carries, by its path from anywhere, so a scene is kept for as long as the process runs, however
    /// many libraries come and go in it.
    /// </summary>
    private static readonly Dictionary<string, PackedScene> Scenes = new(StringComparer.Ordinal);

    /// <summary>The tree's pictures by their names, read whole as the library is made. A library and those made from it share them.</summary>
    private readonly PictureNames _pictures;

    /// <summary>What a picture's path has put for <see cref="GraphicsPlaceholder"/>; empty for a library that puts nothing.</summary>
    private readonly string _graphics = "";

    /// <summary>
    /// What stands in a picture's path for the set of graphics a room is drawn with. Something that looks different
    /// from one set of graphics to another, as a door's cap does, keeps a picture for each set and names them all by
    /// one path with this in it.
    /// </summary>
    public const string GraphicsPlaceholder = "{graphics}";

    /// <summary>A library reading the assets tree at <paramref name="rootFolder"/>, an absolute path.</summary>
    public ContentLibrary(string rootFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootFolder);
        _root = Path.GetFullPath(rootFolder);
        _textures = new LoadedPictures();
        _pictures = PictureNames.Of(_root);
    }

    private ContentLibrary(ContentLibrary whole, string graphics)
    {
        _root = whole._root;
        _textures = whole._textures;
        _pictures = whole._pictures;
        _graphics = graphics;
    }

    /// <summary>
    /// The names of the picture at <paramref name="picture"/>: every name that shows its pixels, itself among them, as
    /// one stored picture is named for each thing that shows it. Whatever is drawn in place of a picture can be drawn in
    /// place of the others.
    /// </summary>
    public IReadOnlyList<string> TwinsOf(string picture)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(picture);
        return _pictures.Sharing(picture);
    }

    /// <summary>
    /// This library as a room drawn with the set of graphics named <paramref name="graphics"/> reads it: the same
    /// files, with that name put for <see cref="GraphicsPlaceholder"/> in the path of every picture loaded and every
    /// file read.
    /// </summary>
    public ContentLibrary DrawnWith(string graphics)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        return graphics == _graphics ? this : new ContentLibrary(this, graphics);
    }

    /// <summary>
    /// The running program's assets folder: the one its command line names (<see cref="FolderArgument"/>), or else the
    /// project's assets folder, or the installed one when exported.
    /// </summary>
    public static string ProjectFolder =>
#if TOOLS
        CommandLineFolder.Value ?? ProjectSettings.GlobalizePath("res://assets");
#else
        CommandLineFolder.Value ?? InstalledFolder;
#endif

    /// <summary>The library for the running program, reading <see cref="ProjectFolder"/>.</summary>
    public static ContentLibrary ForProject() => new(ProjectFolder);

    /// <summary>Whether the assets tree holds a file at <paramref name="path"/>, or a picture by that name, or its replacements do.</summary>
    public bool Has(string path) => Replacement(path) is not null || (IsPicture(path) ? _pictures.Has(ForSet(path)) : IsPresent(Resolve(path)));

    /// <summary>
    /// Lays the folder at <paramref name="folder"/>, an absolute path, over the tree, in place of any laid over it before,
    /// for this library and every one made from it or it from: a file in it is read in place of the tree's file of the
    /// same name, a picture in it, unturned, in place of the tree's picture of that name. Null lays none. A player's own
    /// pictures of a character are laid over the tree so. What was loaded from the folder laid over the tree before, or
    /// from this one, is let go of, as its files may have been made anew; what is shown already is not loaded again:
    /// whoever shows it loads it again. Returns whether it changed what is laid over the tree.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">There is no folder at <paramref name="folder"/>.</exception>
    public bool ReplaceFrom(string? folder)
    {
        string? full = folder is null ? null : Path.GetFullPath(folder);
        if (full == _textures.Replacements)
            return false;
        if (full is not null && !Directory.Exists(full))
            throw new DirectoryNotFoundException($"There is no folder of replacements at {full}.");

        // What was read from either folder may be read again from files made anew there since.
        foreach (string? folderWas in (string?[])[_textures.Replacements, full])
        {
            if (folderWas is null)
                continue;
            bool Within(string key) => key.StartsWith(folderWas + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            foreach (string key in _textures.ByPath.Keys.Where(Within).ToArray())
                _textures.ByPath.Remove(key);
            foreach (string key in _textures.Tiles.Keys.Where(Within).ToArray())
                _textures.Tiles.Remove(key);
            _textures.Kept.RemoveWhere(Within);
            _textures.Present.RemoveWhere(Within);
        }

        _textures.Replacements = full;

        // What a name was found to be may be another file now.
        _textures.RegionMaps.Clear();
        _textures.Maps.Clear();
        _textures.Fronts.Clear();
        return true;
    }

    /// <summary>The file laid over the tree for <paramref name="path"/>, as an absolute path, or null where none is.</summary>
    private string? Replacement(string path)
    {
        if (_textures.Replacements is not { } folder)
            return null;
        string file = Path.GetFullPath(Path.Combine(folder, ForSet(path)));
        if (!file.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ContentException(path, "is not a path inside the folder of replacements.");
        return IsPresent(file) ? file : null;
    }

    /// <summary>The turn the picture named <paramref name="path"/> is read by: none for one laid over the tree.</summary>
    private PictureTurn TurnOf(string path) => Replacement(path) is null ? _pictures.TurnOf(ForSet(path)) : PictureTurn.None;

    /// <summary>Whether <paramref name="path"/> names a picture, which is found by its name (<see cref="PictureNames"/>) rather than as a file.</summary>
    private static bool IsPicture(string path) => path.EndsWith(".png", StringComparison.Ordinal);

    /// <summary>Whether the file at <paramref name="file"/>, a full path, is there, as found once or looked for now.</summary>
    private bool IsPresent(string file)
    {
        if (_textures.Present.Contains(file))
            return true;
        if (!File.Exists(file))
            return false;
        _textures.Present.Add(file);
        return true;
    }

    /// <summary>The text of the file at <paramref name="path"/>.</summary>
    public string ReadText(string path) => File.ReadAllText(RequireFile(path));

    /// <summary>The data file at <paramref name="path"/>.</summary>
    public DataNode ReadData(string path) => DataNode.Parse(path, ReadText(path));

    /// <summary>What a picture's map of regions is named: the picture's own name with this in place of its ending.</summary>
    public const string RegionMapEnding = ".regions.png";

    /// <summary>
    /// The scene at <paramref name="path"/>, a path of the project's. A scene is loaded once and kept for as long as
    /// the process runs, and everything made from a scene named by its path is made from this one: a room, a shot's
    /// projectile, a weapon's. A scene loaded for one use and let go is found again by Godot's loader for as long as
    /// it exists, and one found after the collector has taken its managed half and before its finalizer has run has
    /// none: for a scene that is an error in the log, and for the scripted resources a scene carries (a room's
    /// versions and their conditions) it ends the process. The loader finds them from any library, so a library let
    /// go must not take its scenes with it, as a run of checks making a library for each play found: kept for the
    /// process, a scene and what it carries live as long as they can be asked for.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no scene at the path.</exception>
    public PackedScene LoadScene(string path)
    {
        if (Scenes.TryGetValue(path, out PackedScene? loaded))
            return loaded;
        PackedScene scene = ResourceLoader.Load<PackedScene>(path)
            ?? throw new InvalidOperationException($"There is no scene at \"{path}\".");
        Scenes[path] = scene;
        return scene;
    }

    /// <summary>
    /// The picture at <paramref name="path"/>, as a texture. A picture is loaded once and shared while it is kept
    /// (<see cref="LetGoOfUnusedPictures"/>). A picture with a map
    /// of regions beside it (the same name ending <see cref="RegionMapEnding"/>: greys, each pixel as far from white
    /// as the number of the region the picture's pixel there lies in) is a texture drawn with that map as its
    /// specular texture, which whatever changes its colours region by region reads (<see cref="Ui.Recolouring"/>).
    /// </summary>
    public Texture2D LoadTexture(string path)
    {
        path = ForSet(path);
        string key = TextureKey(path);
        if (_textures.ByPath.TryGetValue(key, out (Texture2D Texture, int) loaded))
        {
            _textures.ByPath[key] = (loaded.Texture, _textures.Stretch);
            return loaded.Texture;
        }

        PictureSurfaces read = ReadSurfaces(path);

        // The specular texture is the map of regions, read by whatever changes a picture's colours region by region; it
        // gives no shine.
        Texture2D texture = new CanvasTexture
        {
            DiffuseTexture = DiffuseOf(read),
            NormalTexture = ImageTexture.CreateFromImage(read.Surface),
            SpecularTexture = read.Regions is { } regions ? ImageTexture.CreateFromImage(regions) : null,
            SpecularColor = Colors.Black,
        };
        _textures.ByPath[key] = (texture, _textures.Stretch);
        return texture;
    }

    /// <summary>
    /// What tells one loaded picture from another, for the picture named <paramref name="path"/> (its set of graphics
    /// put in): its file and its map of regions' file, each with the turn it is read by, which names that show the same
    /// pixels with the same map share.
    /// </summary>
    private string TextureKey(string path) => RegionsOf(path) is { } regions
        ? $"{Stored(path)}|{Stored(regions)}"
        : Stored(path);

    /// <summary>
    /// The picture at <paramref name="path"/> alone, its own colours and clearness, as a shader samples a picture it is
    /// given: the texture <see cref="LoadTexture"/> draws with, without the surface and regions drawn beside it.
    /// </summary>
    public Texture2D LoadPicture(string path) =>
        ((CanvasTexture)LoadTexture(path)).DiffuseTexture ?? throw new InvalidOperationException($"The picture \"{path}\" has no colours.");

    /// <summary>
    /// Ends a stretch of play (a room's) and begins the next, letting go of each picture kept that nothing draws now
    /// and that was not asked for in the stretch ending: one asked for again is loaded again. Kept for ever, every
    /// picture of a long session stays on the graphics card, until a device runs out of room for them (#4103).
    /// </summary>
    public void LetGoOfUnusedPictures()
    {
        // The library's own hold on a texture is its one reference; a texture drawn by anything has more.
        foreach ((string path, (Texture2D texture, int stretch)) in _textures.ByPath.ToArray())
        {
            if (stretch < _textures.Stretch && texture.GetReferenceCount() <= 1 && !_textures.Kept.Contains(path))
                _textures.ByPath.Remove(path);
        }

        _textures.Stretch++;
    }

    /// <summary>
    /// A picture of a room's tiles as images, four bytes a pixel, as <see cref="LoadTexture"/> makes a texture of them:
    /// the picture, the map of how its surface faces, and its map of regions where it has one beside it. For whatever
    /// packs many pictures into one texture (<see cref="World.TileAtlas"/>) and reads where a tile is drawn. Each is read
    /// once and kept for as long as the library, by it and those made from it, in memory and never on the graphics
    /// card: every room read each of its tiles' pictures from its file as it was entered, twice, most of the time
    /// entering it took (#4439). Whoever asks reads them and changes nothing of them.
    /// </summary>
    public PictureSurfaces TileSurfaces(string path)
    {
        path = ForSet(path);
        string key = TextureKey(path);
        if (_textures.Tiles.TryGetValue(key, out PictureSurfaces? known))
            return known;
        PictureSurfaces read = ReadSurfaces(path);
        read.Picture.Convert(Image.Format.Rgba8);
        read.Detail?.Convert(Image.Format.Rgba8);
        return _textures.Tiles[key] = read;
    }

    /// <summary>
    /// A picture as images, read from its files: the picture, the map of how its surface faces, and its map of regions
    /// where it has one beside it.
    /// </summary>
    private PictureSurfaces ReadSurfaces(string path)
    {
        Image image = ReadImage(path);
        string? regions = RegionsOf(path);

        // A map of regions is written in greys, one value a pixel; it is read as every picture is, four bytes a pixel, its
        // grey in each colour.
        Image? regionImage = regions is null ? null : ReadImage(regions);
        regionImage?.Convert(Image.Format.Rgba8);

        // Every picture carries a map of how its surface faces, worked out from its own shape and shading, so that a
        // light falling on it picks out its edges and bevels (the experiment of #3999).
        return new PictureSurfaces(image, SurfaceOf(image), regionImage, ReadDetail(path, image));
    }

    /// <summary>
    /// The name of the map of regions of the picture named <paramref name="path"/>, beside it, or null where it has none.
    /// Looked for once.
    /// </summary>
    private string? RegionsOf(string path)
    {
        if (!_textures.RegionMaps.TryGetValue(path, out string? regions))
        {
            string beside = Path.ChangeExtension(path, null) + RegionMapEnding;
            _textures.RegionMaps[path] = regions = !path.EndsWith(RegionMapEnding, StringComparison.Ordinal) && Has(beside) ? beside : null;
        }

        return regions;
    }

    /// <summary>
    /// A picture as images: the picture, the map of how its surface faces, its map of regions or none, and its
    /// high-detail copy or none (<see cref="DetailFolder"/>): the picture drawn a whole number of times larger, which is
    /// drawn in its place at its size.
    /// </summary>
    public sealed record PictureSurfaces(Image Picture, Image Surface, Image? Regions, Image? Detail = null);

    /// <summary>
    /// The picture at <paramref name="path"/>, read as a plain image with nothing beside it, four bytes a pixel: for a
    /// picture that is light itself rather than something light falls on (a hot room's glow), which needs no map of how
    /// its surface faces, and which its reader changes as it goes. Read each time it is asked for; whoever asks keeps it.
    /// </summary>
    public Image ReadPicture(string path)
    {
        Image image = ReadImage(ForSet(path));
        image.Convert(Image.Format.Rgba8);
        return image;
    }

    /// <summary>
    /// What the front part of a picture of a room's tiles, or of what lies behind a room, is named: the picture's
    /// own name with this in place of its ending.
    /// </summary>
    public const string FrontEnding = ".front.png";

    /// <summary>
    /// The name of a picture's emission map, the map most glows go by (<see cref="LoadMapOf"/>): the picture's own pixels
    /// where it gives off light of its own, clear elsewhere (a door cap's surface in its colour, not the metal band
    /// behind it).
    /// </summary>
    public const string EmissionMap = "emission";

    /// <summary>
    /// The map named <paramref name="map"/> of the picture at <paramref name="path"/>, as a texture, or null for a
    /// picture with none: what of the picture glows by that map, beside it named as it is with the map's name before its
    /// ending (<c>x.emission.png</c> beside <c>x.png</c>). A picture may have several, each for a glow of its own: a
    /// jet ripper's flame, which lights what is about it, and its eye (<c>eye</c>), which lights nothing. Looked for once.
    /// </summary>
    public Texture2D? LoadMapOf(string path, string map) => MapOf(path, map) is { } found ? LoadTexture(found) : null;

    /// <summary>The path of the map named <paramref name="map"/> beside the picture at <paramref name="path"/> (<see cref="LoadMapOf"/>), or null where it has none. Looked for once.</summary>
    public string? MapOf(string path, string map)
    {
        path = ForSet(path);
        if (!_textures.Maps.TryGetValue((path, map), out string? found))
        {
            string ending = $".{map}.png";
            string beside = Path.ChangeExtension(path, null) + ending;
            _textures.Maps[(path, map)] = found = !path.EndsWith(ending, StringComparison.Ordinal) && Has(beside) ? beside : null;
        }

        return found;
    }

    /// <summary>
    /// The picture at <paramref name="path"/> as <see cref="LoadTexture"/> makes it, kept for as long as the library and
    /// those made from it: never let go of between rooms. For the player's own pictures, shown in every room, which were
    /// read again, and their surfaces worked out again, as she came to show each again after a room she did not show it
    /// in (#4439). They are a bounded set, the player's alone, where #4103's leak grew without bound.
    /// </summary>
    public Texture2D LoadKeptTexture(string path)
    {
        Texture2D texture = LoadTexture(path);
        _textures.Kept.Add(TextureKey(ForSet(path)));
        return texture;
    }

    /// <summary>
    /// The part of the picture at <paramref name="path"/> that lies in front of the things standing in a room, as a
    /// texture, or null for a picture with none: a picture of a room's tiles, or of what lies behind a room, has
    /// that part beside it, named as it is with <see cref="FrontEnding"/> for its ending. Looked for once.
    /// </summary>
    public Texture2D? LoadFrontOf(string path)
    {
        return FrontOf(path) is { } front ? LoadTexture(front) : null;
    }

    /// <summary>
    /// The path of the part of the picture at <paramref name="path"/> that lies in front of the things standing in a
    /// room (<see cref="LoadFrontOf"/>), or null for a picture with none. Looked for once.
    /// </summary>
    public string? FrontOf(string path)
    {
        path = ForSet(path);
        if (_textures.Fronts.TryGetValue(path, out string? known))
            return known;
        string front = Path.ChangeExtension(path, null) + FrontEnding;
        return _textures.Fronts[path] = !path.EndsWith(FrontEnding, StringComparison.Ordinal) && Has(front) ? front : null;
    }

    /// <summary>
    /// The picture named <paramref name="path"/>, read as an image: its file read and turned as the name shows it
    /// (<see cref="PictureNames.TurnOf"/>).
    /// </summary>
    private Image ReadImage(string path)
    {
        Image image = Image.LoadFromFile(RequireFile(path)) ?? throw new ContentException(path, "is not a picture the game can read.");
        PictureTurns.Turn(image, TurnOf(path));
        return image;
    }

    /// <summary>What tells the picture named <paramref name="path"/> from others: its file and the turn it is read by.</summary>
    private string Stored(string path) => $"{RequireFile(path)}#{TurnOf(path)}";

    /// <summary>How steep a picture's surface is made from the change in its height from pixel to pixel.</summary>
    private const float SurfaceSteepness = 3f;

    /// <summary>
    /// The map of how a picture's surface faces, as a normal map in Godot's convention (right, up and toward the
    /// viewer as red, green and blue). The surface is taken to stand as high as each pixel is opaque, lifted a little
    /// more where it is bright, so a picture's outline and its lighter parts stand up from what is around them. Past its
    /// edge it is read as its mirror within, so its edge rises or falls no more than the picture does there: read as its
    /// edge pixel again, a dithered sheet that goes on into the next tile (falling sand) rose steeply at every tile's edge,
    /// and light showed every tile's edge, a grid (#4416).
    /// </summary>
    private static Image SurfaceOf(Image picture)
    {
        // Read as it is where it is already four bytes a pixel, as a picture read from its file is; otherwise a copy is.
        Image image = picture;
        if (image.IsCompressed() || image.GetFormat() != Image.Format.Rgba8)
        {
            image = (Image)picture.Duplicate();
            if (image.IsCompressed())
                image.Decompress();
            image.Convert(Image.Format.Rgba8);
        }

        int width = image.GetWidth(), height = image.GetHeight();
        byte[] colours = image.GetData();
        var heights = new float[width * height];
        for (int at = 0; at < heights.Length; at++)
        {
            int i = at * 4;
            float bright = (0.299f * colours[i] + 0.587f * colours[i + 1] + 0.114f * colours[i + 2]) / 255f;
            heights[at] = colours[i + 3] / 255f * (0.55f + 0.45f * bright);
        }

        // Worked out in plain arithmetic, a picture's every pixel, as Godot's own normalising works it. Each pixel's
        // neighbours either side are found once for the picture, and its rows are worked out side by side, each only
        // writing its own: a backdrop's map was most of the time its room took to come in (#4439).
        var normals = new byte[width * height * 4];
        int[] lefts = new int[width], rights = new int[width];
        for (int x = 0; x < width; x++)
            (lefts[x], rights[x]) = (Mirrored(x - 1, width), Mirrored(x + 1, width));
        System.Threading.Tasks.Parallel.For(0, height, y => SurfaceRow(heights, normals, lefts, rights, y, width, height));
        return Image.CreateFromData(width, height, false, Image.Format.Rgba8, normals);
    }

    /// <summary>Works out one row, <paramref name="y"/>, of a picture's map of how its surface faces (<see cref="SurfaceOf"/>).</summary>
    private static void SurfaceRow(float[] heights, byte[] normals, int[] lefts, int[] rights, int y, int width, int height)
    {
        int row = y * width, above = Mirrored(y - 1, height) * width, below = Mirrored(y + 1, height) * width;
        for (int x = 0; x < width; x++)
        {
            float across = (heights[row + rights[x]] - heights[row + lefts[x]]) * SurfaceSteepness;
            float down = (heights[below + x] - heights[above + x]) * SurfaceSteepness;
            float length = MathF.Sqrt(across * across + down * down + 1);
            int i = (row + x) * 4;
            normals[i] = (byte)Math.Round((-across / length * 0.5f + 0.5f) * 255);
            normals[i + 1] = (byte)Math.Round((down / length * 0.5f + 0.5f) * 255);
            normals[i + 2] = (byte)Math.Round((1 / length * 0.5f + 0.5f) * 255);
            normals[i + 3] = 255;
        }
    }

    /// <summary>A place along a picture <paramref name="length"/> pixels long, one past its edge read as its mirror within.</summary>
    private static int Mirrored(int at, int length) =>
        at < 0 ? Math.Min(-at, length - 1) : at >= length ? Math.Max(2 * length - 2 - at, 0) : at;

    /// <summary>A path as this library reads it: with its set of graphics put where the path leaves the set to be named.</summary>
    public string Named(string path) => ForSet(path);

    /// <summary>What a list of a sound's layers' files is named: the sound's own name with this in place of its ending.</summary>
    public const string SoundLayersEnding = ".layers.json";

    /// <summary>
    /// The sound at <paramref name="path"/>, an Ogg Vorbis file. One that says in its comments where it loops from
    /// (<see cref="OggVorbisHeaders.LoopStart"/>) plays to its end and goes on from there, over and over. A sound of
    /// several layers, each looping on its own (an old game's channels), is played as all of them together: its first
    /// layer is the file at the path and the rest lie beside it numbered before its ending, or, where the sound shares
    /// layers with another, it is a list of its layers' files in place of the file (<see cref="SoundLayersEnding"/>),
    /// so that each layer is kept once however many sounds play it.
    /// </summary>
    public AudioStream LoadSound(string path)
    {
        AudioStream Read(string file)
        {
            byte[] bytes = File.ReadAllBytes(RequireFile(file));
            AudioStreamOggVorbis sound = AudioStreamOggVorbis.LoadFromBuffer(bytes)
                ?? throw new ContentException(file, "is not a sound the game can read.");
            OggVorbisHeaders headers;
            long? loopStart;
            try
            {
                headers = OggVorbisHeaders.Read(bytes);
                loopStart = headers.LoopStart;
            }
            catch (InvalidDataException problem)
            {
                throw new ContentException(file, problem.Message);
            }

            if (loopStart is { } frame)
            {
                if (frame >= (long)Math.Round(sound.GetLength() * headers.SampleRate))
                    throw new ContentException(file, $"loops from frame {frame}, past its end.");
                sound.Loop = true;
                // Godot's player takes the loop's start in seconds and goes back to the frame that many seconds make,
                // rounded down: half a frame on, it is that frame whatever the rounding of the division.
                sound.LoopOffset = (frame + 0.5) / headers.SampleRate;
            }

            return sound;
        }

        string stem = Path.ChangeExtension(path, null);
        string list = stem + SoundLayersEnding;
        var layers = new List<AudioStream>();
        if (Has(list))
        {
            if (Has(path))
                throw new ContentException(path, $"is both a sound and the list of layers {list}; a sound is one or the other.");
            IReadOnlyList<DataNode> files = ReadData(list).List("layers");
            if (files.Count == 0)
                throw new ContentException(list, "lists no layers.");
            foreach (DataNode file in files)
                layers.Add(Read(file.AsText()));
        }
        else
        {
            layers.Add(Read(path));
            for (int layer = 1; Has($"{stem}.{layer}{Path.GetExtension(path)}"); layer++)
                layers.Add(Read($"{stem}.{layer}{Path.GetExtension(path)}"));
        }

        if (layers.Count == 1)
            return layers[0];
        var together = new AudioStreamSynchronized { StreamCount = layers.Count };
        for (int layer = 0; layer < layers.Count; layer++)
        {
            together.SetSyncStream(layer, layers[layer]);
            together.SetSyncStreamVolume(layer, 0);
        }

        return together;
    }

    /// <summary>
    /// The file at <paramref name="path"/>, which must exist: the one laid over the tree for it, or for a picture, the
    /// file its name is stored in.
    /// </summary>
    private string RequireFile(string path)
    {
        if (Replacement(path) is { } replaced)
            return replaced;
        if (IsPicture(path))
        {
            return _pictures.FileOf(ForSet(path)) is { } stored
                ? Resolve(stored)
                : throw new ContentException(path, $"is not a picture of the assets folder: {PictureNames.File} names none so.");
        }

        string file = Resolve(path);
        return IsPresent(file) ? file : throw new ContentException(path, "does not exist in the assets folder.");
    }

    /// <summary>A path with this library's set of graphics put where the path leaves the set to be named.</summary>
    private string ForSet(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!path.Contains(GraphicsPlaceholder, StringComparison.Ordinal))
            return path;
        if (_graphics.Length == 0)
            throw new ContentException(path, "is a file for a set of graphics, asked for where no set of graphics is known.");
        return path.Replace(GraphicsPlaceholder, _graphics, StringComparison.Ordinal);
    }

    /// <summary>The absolute file a path within the assets tree names. The path must stay inside the tree.</summary>
    private string Resolve(string path)
    {
        path = ForSet(path);
        string file = Path.GetFullPath(Path.Combine(_root, path));
        if (!file.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ContentException(path, "is not a path inside the assets folder.");
        return file;
    }
}
