using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SuperMetroid.AssetExtraction.Artwork;
using SuperMetroid.Core.Assets;
using SuperMetroid.Core.Spatial;

namespace SuperMetroid.AssetExtraction.Engine;

/// <summary>
/// The tree of files the Godot game loads its assets from: pictures as PNG and data as JSON, each named by its path
/// within the tree, with forward slashes, as the game names it.
/// </summary>
/// <remarks>
/// A file is taken at once and made on one of the tree's own threads, one for each of the processor's, so that the
/// pictures are encoded on every core while the writer goes on, beside whatever else is at work there (the sounds and
/// the music): the tree holds a file from the moment it is given. Once made, it is put on the disk by threads of their
/// own (<see cref="FolderWrites"/>), so nothing that makes files waits on the disk. What is made from a picture's
/// pixels is made as the picture is given (<see cref="WhenGiven"/>); a part that reads pictures back once others are
/// done declares which before any is given (<see cref="KeepForReading"/>), and reads their pixels as they were given
/// (<see cref="ReadPicture"/>), and a map of regions as its greys (<see cref="ReadRegionMap"/>): nothing written is
/// decoded again.
/// A picture is given by its name, the path the game asks for it by, and stored once by what it shows (#4749), with
/// every flip and rotation of it (<see cref="StoredPicture"/>): in a file named by its id, the first digits of the
/// least SHA-256 of its eight turns (<see cref="PictureTurn"/>, <see cref="PictureFile"/>), the way round most of its
/// names show it, so that a picture no other flips or rotates is on the disk as it is drawn; and every name showing it
/// is listed with that id, and the turn that makes what it shows from the file, in one data file at the tree's root
/// (<see cref="PictureNamesPath"/>, written by <see cref="WritePictureNames"/>), which the game reads whole as it
/// starts. Names that show the same pixels, or a flip or rotation of them, name one file, so no picture is on the disk
/// twice, the right way round or turned.
/// The first file that fails to be written fails the next thing given to the tree or read from it, and
/// <see cref="Finish"/> waits for every file and fails with every failure. Disposing the tree ends its threads.
/// </remarks>
internal sealed partial class EngineAssetTree : IDisposable
{
    /// <summary>
    /// The paths given so far, each with the making of its file, which gives the SHA-256 of its bytes in hexadecimal, and
    /// its writing to the disk.
    /// </summary>
    private readonly Dictionary<string, (Task<string> Made, Task OnDisk)> _written = new(StringComparer.Ordinal);

    /// <summary>Every writing begun: each first writing of a path to the disk, and each second making of one.</summary>
    private readonly List<Task> _writings = [];

    /// <summary>Taken around <see cref="_written"/> and <see cref="_writings"/>: the sounds and the music are written alongside the rest.</summary>
    private readonly Lock _writtenGate = new();

    /// <summary>
    /// The writings waiting for a thread: no more than twice as many as there are threads, as each holds what its file
    /// is made from (a picture's pixels), so the writer does not run far ahead of the writing.
    /// </summary>
    private readonly WaitingWork<Action> _waiting = new(Environment.ProcessorCount * 2);

    /// <summary>The threads the files are made on.</summary>
    private readonly Thread[] _writers;

    /// <summary>Each folder of the tree a file has been given in, with the files waiting to be put in it.</summary>
    private readonly ConcurrentDictionary<string, FolderWrites> _folders = new(StringComparer.Ordinal);

    /// <summary>The folders with files waiting, each given to one thread of <see cref="_diskWriters"/> at a time.</summary>
    private readonly WaitingWork<FolderWrites> _foldersWaiting = new();

    /// <summary>
    /// The threads the files are put on the disk by. The disk adds one file to a folder at a time, so each takes a
    /// folder with files waiting and puts them in, alone; the folders are filled all at once.
    /// </summary>
    private readonly Thread[] _diskWriters;

    /// <summary>
    /// Each picture's name given so far, with the making of the id of the file that holds what it shows
    /// (<see cref="PictureFile"/>) and the turn that makes it from the file. Taken around by <see cref="_writtenGate"/>.
    /// </summary>
    private readonly Dictionary<string, Task<(string Id, PictureTurn Turn)>> _pictureNames = new(StringComparer.Ordinal);

    /// <summary>Each picture stored, with every flip and rotation of it, by its id (<see cref="StoredPicture"/>).</summary>
    private readonly ConcurrentDictionary<string, StoredPicture> _stored = new(StringComparer.Ordinal);

    /// <summary>How many files have been given to be put on the disk.</summary>
    private int _files;

    /// <summary>
    /// The data file of the pictures' names, at the root of the tree: <c>{ "pictures": { name: { "id": id, "turn": turn } } }</c>.
    /// The game asks for a picture by its name, reads the file of its id (<see cref="PictureFile"/>) and turns it by the
    /// name's turn (<see cref="PictureTurn"/>, as its number).
    /// </summary>
    internal const string PictureNamesPath = "pictures.json";

    /// <summary>How many hexadecimal digits of a picture's SHA-256 its id is.</summary>
    private const int IdDigits = 16;

    /// <summary>The first failure of a writing; null while none has failed.</summary>
    private Exception? _failure;

    /// <summary>
    /// What is done with the pictures given, each by its own rule (<see cref="WhenGiven"/>): the pictures whose paths it
    /// takes, and what is done with each. Replaced whole, under <see cref="_writtenGate"/>, as one is added.
    /// </summary>
    private (Func<string, bool> Pictures, PictureGiven Given)[] _whenGiven = [];

    /// <summary>Each picture kept for reading back, by its path, with its size and its pixels row by row.</summary>
    private readonly ConcurrentDictionary<string, (Extent16<ImagePixels> Size, RgbaPixel[] Pixels)> _kept = new(StringComparer.Ordinal);

    /// <summary>Told how many files have been written, after each; null when nobody watches.</summary>
    private readonly Action<int>? _onWritten;

    /// <summary>The buffers every picture is encoded with on this thread.</summary>
    [ThreadStatic]
    private static RgbaPngBuffers? t_buffers;

    /// <summary>
    /// The maps of regions given so far, by their names beside their pictures: each map's size, its greys, and what
    /// tells it from another, for a part that reads them back (<see cref="ReadRegionMap"/>). Taken around by <see cref="_writtenGate"/>.
    /// </summary>
    private readonly Dictionary<string, (int Width, int Height, byte[] Greys, string Content)> _regionMaps = new(StringComparer.Ordinal);

    /// <summary>
    /// The names of the pictures drawn so far, where the tree refuses a picture drawn twice (<see cref="WritePicture"/>);
    /// null where it does not. Taken around by <see cref="_writtenGate"/>.
    /// </summary>
    private readonly HashSet<string>? _drawn;

    /// <summary>Each picture's name drawn more than once, with how many times more. Taken around by <see cref="_writtenGate"/>.</summary>
    private readonly SortedDictionary<string, int> _redrawn = new(StringComparer.Ordinal);

    /// <summary>A tree rooted at <paramref name="root"/>, which is created if it is not there.</summary>
    /// <param name="root">The directory the tree is in.</param>
    /// <param name="refuseCopies">
    /// Whether a picture drawn twice is refused (<see cref="WritePicture"/>): so it is where the extractor is worked on,
    /// and not where the games make their assets, which are spared the cost.
    /// </param>
    /// <param name="written">Told how many files have been written, after each; null when nobody watches.</param>
    internal EngineAssetTree(string root, bool refuseCopies, Action<int>? written = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _drawn = refuseCopies ? new() : null;
        _onWritten = written;
        _root = Path.GetFullPath(root);
        Directory.CreateDirectory(_root);
        _writers = new Thread[Environment.ProcessorCount];
        for (int index = 0; index < _writers.Length; index++)
        {
            _writers[index] = new Thread(WriteWaiting) { IsBackground = true, Name = $"Asset tree writer {index}" };
            _writers[index].Start();
        }
        _diskWriters = new Thread[Environment.ProcessorCount];
        for (int index = 0; index < _diskWriters.Length; index++)
        {
            _diskWriters[index] = new Thread(PutFoldersWaiting) { IsBackground = true, Name = $"Asset tree disk writer {index}" };
            _diskWriters[index].Start();
        }
    }

    /// <summary>Ends the tree's threads, once every writing given has been done.</summary>
    public void Dispose()
    {
        _waiting.CompleteAdding();
        foreach (Thread writer in _writers)
            writer.Join();
        _waiting.Dispose();
        // Only the making threads give folders files, so once they are done no folder is given another.
        _foldersWaiting.CompleteAdding();
        foreach (Thread writer in _diskWriters)
            writer.Join();
        _foldersWaiting.Dispose();
    }

    /// <summary>What each disk writer does: the folders with files waiting, one at a time, until the tree is disposed.</summary>
    private void PutFoldersWaiting()
    {
        foreach (FolderWrites folder in _foldersWaiting.Taken())
            folder.PutWaiting();
    }

    /// <summary>What each of the tree's threads does: the writings waiting, one at a time, until the tree is disposed.</summary>
    private void WriteWaiting()
    {
        foreach (Action writing in _waiting.Taken())
            writing();
    }

    /// <summary>The directory the tree is in.</summary>
    private readonly string _root;

    /// <summary>Whether a file, or a picture by its name, has been given at <paramref name="path"/>.</summary>
    internal bool Holds(string path)
    {
        lock (_writtenGate)
            return _written.ContainsKey(path) || _pictureNames.ContainsKey(path);
    }

    /// <summary>
    /// The path of every file and the name of every picture given so far, for a part that writes beside what others
    /// wrote (the glowing enemies' emission maps).
    /// </summary>
    internal IReadOnlyList<string> WrittenPaths
    {
        get
        {
            lock (_writtenGate)
                return [.. _written.Keys, .. _pictureNames.Keys];
        }
    }

    /// <summary>The file of the picture whose id is <paramref name="id"/>, in a folder of the ids beginning with its first two digits.</summary>
    internal static string PictureFile(string id) => $"pictures/{id[..2]}/{id}.png";

    /// <summary>What is done with a picture as it is given: its path, its size and its pixels row by row, for the while of the call.</summary>
    internal delegate void PictureGiven(string path, Extent16<ImagePixels> size, ReadOnlySpan<RgbaPixel> pixels);

    /// <summary>
    /// Does <paramref name="given"/> with every picture given from now on whose path <paramref name="pictures"/> takes,
    /// on the thread that gives it, before the picture is written. Declared before the pictures are given.
    /// </summary>
    internal void WhenGiven(Func<string, bool> pictures, PictureGiven given)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentNullException.ThrowIfNull(given);
        lock (_writtenGate)
            _whenGiven = [.. _whenGiven, (pictures, given)];
    }

    /// <summary>
    /// Keeps, as given, every picture given from now on whose path <paramref name="pictures"/> takes, for a part that
    /// reads it back once others are done (<see cref="ReadPicture"/>). Declared before the pictures are given.
    /// </summary>
    internal void KeepForReading(Func<string, bool> pictures) =>
        WhenGiven(pictures, (path, size, pixels) => _kept.TryAdd(path, (size, pixels.ToArray())));

    /// <summary>The pixels of the picture given at <paramref name="path"/>, as given: the reader's own copy, to change as it will.</summary>
    /// <exception cref="InvalidOperationException">
    /// No picture is kept at the path: none was given there, or no part that reads pictures back declared it
    /// (<see cref="KeepForReading"/>).
    /// </exception>
    internal RgbaPixel[] ReadPicture(string path, out Extent16<ImagePixels> size)
    {
        ThrowIfFailed();
        if (!_kept.TryGetValue(path, out var kept))
            throw new InvalidOperationException($"No picture is kept at {path} to read back: none was given there, or no part that reads pictures back declared it.");
        size = kept.Size;
        return [.. kept.Pixels];
    }

    /// <summary>The greys of the map of regions written at <paramref name="path"/> (<see cref="RegionMapPath"/>), one a pixel.</summary>
    /// <exception cref="InvalidOperationException">No map of regions is written at the path.</exception>
    internal byte[] ReadRegionMap(string path)
    {
        lock (_writtenGate)
        {
            return _regionMaps.TryGetValue(path, out var map)
                ? [.. map.Greys]
                : throw new InvalidOperationException($"No map of regions is written at {path}.");
        }
    }

    /// <summary>
    /// Waits for every file given to be written, and fails with every writing that failed: those begun while it waits
    /// too, as a picture's file is begun once what it shows is known.
    /// </summary>
    internal void Finish()
    {
        int waited = -1;
        while (true)
        {
            Task[] writings;
            lock (_writtenGate)
            {
                if (_writings.Count == waited)
                    return;
                writings = [.. _writings];
            }

            Task.WaitAll(writings);
            waited = writings.Length;
        }
    }

    /// <summary>
    /// Gives a picture of <paramref name="width"/> by <paramref name="height"/> pixels, row by row, by its name
    /// <paramref name="path"/>: one the game shows. It is stored once by what it shows, whatever other names show it
    /// too (<see cref="PictureFile"/>). Where the tree refuses a picture drawn twice, a name given a second time is
    /// refused (#1635, #4749): whatever shows a picture again names it, and is not drawn again. Every name drawn again is
    /// kept, and the making fails once all are known (<see cref="WritePictureNames"/>), naming each, so that one making
    /// tells them all. What goes with a picture, beside it or over a layout (its front part, what of it gives off light,
    /// what glows), is not a picture of its own and is given by <see cref="WriteMap"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">(From the writing) A different picture was given by the name.</exception>
    internal void WritePicture(string path, int width, int height, ReadOnlySpan<RgbaPixel> pixels)
    {
        CheckPicture(path, width, height, pixels.Length);
        if (_drawn is not null)
        {
            lock (_writtenGate)
            {
                if (!_drawn.Add(path))
                    _redrawn[path] = _redrawn.GetValueOrDefault(path) + 1;
            }
        }

        GiveColours(path, width, height, pixels);
    }

    /// <summary>
    /// Gives a map of <paramref name="width"/> by <paramref name="height"/> pixels, row by row, by its name
    /// <paramref name="path"/>: what goes with a picture, beside it (<see cref="MapPath"/>, <see cref="FrontPath"/>,
    /// <see cref="EmissionPath"/>) or over a layout, and is shown only with it. It is stored once by what it shows, as a
    /// picture is.
    /// </summary>
    /// <exception cref="InvalidOperationException">(From the writing) A different map was given by the name.</exception>
    internal void WriteMap(string path, int width, int height, ReadOnlySpan<RgbaPixel> pixels)
    {
        CheckPicture(path, width, height, pixels.Length);
        GiveColours(path, width, height, pixels);
    }

    /// <exception cref="ArgumentException">The pixels are not as many as the size holds, or the name is not a path within the tree.</exception>
    private static void CheckPicture(string path, int width, int height, int pixels)
    {
        if (pixels != width * height)
            throw new ArgumentException($"The picture {path} is {width} by {height} but has {pixels} pixels.", nameof(pixels));
        if (!path.EndsWith(".png", StringComparison.Ordinal))
            throw new ArgumentException($"A picture is named as a PNG is: {path}", nameof(path));
        CheckPath(path);
    }

    /// <summary>Gives a picture or map in colours, checked: tells those who take what is given, and stores it.</summary>
    private void GiveColours(string path, int width, int height, ReadOnlySpan<RgbaPixel> pixels)
    {
        var size = new Extent16<ImagePixels>(width, height);
        foreach ((Func<string, bool> taken, PictureGiven given) in Volatile.Read(ref _whenGiven))
        {
            if (taken(path))
                given(path, size, pixels);
        }

        int count = pixels.Length;
        RgbaPixel[] copy = ArrayPool<RgbaPixel>.Shared.Rent(count);
        pixels.CopyTo(copy);
        GiveStored(path, width, height, grey: false, copy, count, (turnedSize, turned) => RgbaPng.Encode(turnedSize, turned, Buffers),
            () => ArrayPool<RgbaPixel>.Shared.Return(copy), _detailScale > 1 ? EncodeDetail : null);
    }

    /// <summary>
    /// Takes the picture named <paramref name="path"/>, of <paramref name="width"/> by <paramref name="height"/>, whose
    /// first <paramref name="count"/> <paramref name="pixels"/> are its colours or greys row by row, and on another
    /// thread stores it (#4749). A picture and every flip and rotation of it are one stored picture
    /// (<see cref="StoredPicture"/>), whose id is the first digits of the least SHA-256 of its eight turns
    /// (<see cref="PictureTurn"/>), whatever order they come in; it is kept the way round most of its names show it,
    /// encoded (<paramref name="encode"/>) from the pixels of whichever name makes that way round the most shown, and
    /// written once every name is given (<see cref="WritePictureNames"/>). A picture no other flips or rotates is kept as
    /// it is drawn. A name given again must show the same. <paramref name="done"/> is called once it is dealt with,
    /// whatever happened. <paramref name="encodeDetail"/>, where given, encodes its high-detail copy
    /// (<see cref="DetailFolder"/>) beside it, or gives null for none.
    /// </summary>
    private void GiveStored<TPixel>(
        string path, int width, int height, bool grey, TPixel[] pixels, int count, Func<Extent16<ImagePixels>, ReadOnlySpan<TPixel>, byte[]> encode,
        Action done, Func<Extent16<ImagePixels>, ReadOnlySpan<TPixel>, byte[]?>? encodeDetail = null)
        where TPixel : unmanaged
    {
        ThrowIfFailed();
        var named = new TaskCompletionSource<(string Id, PictureTurn Turn)>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<(string Id, PictureTurn Turn)>? first;
        lock (_writtenGate)
        {
            first = _pictureNames.GetValueOrDefault(path);
            if (first is null)
                _pictureNames[path] = named.Task;
            _writings.Add(named.Task);
        }

        _waiting.Add(() =>
        {
            TPixel[] turned = ArrayPool<TPixel>.Shared.Rent(count);
            try
            {
                ReadOnlySpan<TPixel> given = pixels.AsSpan(0, count);
                // What each turn of it shows in whole: whether it is in greys or colours, its size and its bytes.
                byte[]? least = null;
                PictureTurn stored = PictureTurn.None;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                foreach (PictureTurn turn in PictureTurns.All)
                {
                    (int across, int down) = PictureTurns.Turn(given, width, height, turn, turned);
                    hash.AppendData([grey ? (byte)1 : (byte)0]);
                    hash.AppendData(BitConverter.GetBytes(across));
                    hash.AppendData(BitConverter.GetBytes(down));
                    hash.AppendData(MemoryMarshal.AsBytes(turned.AsSpan(0, count)));
                    byte[] content = hash.GetHashAndReset();
                    if (least is null || content.AsSpan().SequenceCompareTo(least) < 0)
                        (least, stored) = (content, turn);
                }

                string whole = Convert.ToHexStringLower(least!);
                string id = whole[..IdDigits];
                // The file holds the picture turned as stored; the name shows it turned back.
                (string Id, PictureTurn Turn) shown = (id, PictureTurns.Undoing(stored));
                if (first is not null)
                {
                    if (first.GetAwaiter().GetResult() != shown)
                        throw new InvalidOperationException($"Two different pictures were given by the name {path}.");
                    named.SetResult(shown);
                    return;
                }

                StoredPicture picture = _stored.GetOrAdd(id, _ => new StoredPicture(whole));
                if (picture.Whole != whole)
                {
                    throw new InvalidDataException(
                        $"The picture {path} shows other pixels than a picture stored before it, but has its id {id}: an id of " +
                        $"{IdDigits} digits no longer tells the pictures apart.");
                }

                lock (picture)
                {
                    // Only the way round this name shows can have become the most shown: it alone has gained a name.
                    if (picture.Show(shown.Turn, path))
                    {
                        var size = new Extent16<ImagePixels>(width, height);
                        picture.Keep(shown.Turn, encode(size, given), encodeDetail?.Invoke(size, given));
                    }
                }

                named.SetResult(shown);
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref _failure, exception, null);
                named.TrySetException(exception);
            }
            finally
            {
                ArrayPool<TPixel>.Shared.Return(turned);
                done();
            }
        });
    }

    /// <summary>
    /// Writes the pictures' names, each with the id of the file that holds what it shows and the turn that makes it from
    /// the file, as its number (<see cref="PictureNamesPath"/>), once every picture and map has been given:
    /// <c>{ "pictures": { name: { "id": id, "turn": turn } } }</c>, in order of name, without spaces, as only the game
    /// reads it.
    /// </summary>
    /// <exception cref="InvalidDataException">The tree refuses a picture drawn twice, and a name was drawn more than once.</exception>
    internal void WritePictureNames()
    {
        (string Name, Task<(string Id, PictureTurn Turn)> Shown)[] names;
        lock (_writtenGate)
        {
            if (_redrawn.Count > 0)
            {
                throw new InvalidDataException(
                    $"{_redrawn.Count} pictures were drawn more than once, each by a name given before. A picture is drawn once " +
                    "(#1635, #4749): whatever shows it again names the picture already drawn. Drawn again (times more):" +
                    string.Concat(_redrawn.Select(each => $"{Environment.NewLine}  {each.Key} ({each.Value})")));
            }

            names = [.. _pictureNames.Select(each => (each.Key, each.Value))];
        }

        // Every name is stored once its making is done: each stored picture is now kept the way round it is written.
        (string Name, string Id, PictureTurn Turn)[] shown =
            [.. names.Select(each => (each.Name, each.Shown.GetAwaiter().GetResult())).Select(each => (each.Name, each.Item2.Id, each.Item2.Turn))];
        foreach ((string id, StoredPicture picture) in _stored)
        {
            var onDisk = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_writtenGate)
                _writings.Add(onDisk.Task);
            Put(PictureFile(id), picture.Encoded, onDisk);
            if (picture.EncodedDetail is { } detail)
            {
                var detailOnDisk = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (_writtenGate)
                    _writings.Add(detailOnDisk.Task);
                Put(DetailFolder + PictureFile(id), detail, detailOnDisk);
            }
        }

        WriteDetailScale();

        var pictures = new JsonObject();
        foreach ((string name, string id, PictureTurn turn) in shown.OrderBy(each => each.Name, StringComparer.Ordinal))
        {
            // The name shows its picture turned from the least turn; the file holds it turned another way: undone, then turned.
            PictureTurn fromFile = PictureTurns.After(turn, PictureTurns.Undoing(_stored[id].Kept));
            pictures[name] = new JsonObject { ["id"] = id, ["turn"] = (int)fromFile };
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            new JsonObject { ["pictures"] = pictures }.WriteTo(writer);
        Write(PictureNamesPath, stream.ToArray());
    }

    /// <summary>
    /// The path of the part of the picture at <paramref name="picture"/> that lies in front of the things standing in a
    /// room, which lies beside it: a picture of a room's tiles has one where some of it is drawn over what stands there.
    /// </summary>
    internal static string FrontPath(string picture) => picture.EndsWith(".png", StringComparison.Ordinal)
        ? picture[..^4] + ".front.png"
        : throw new ArgumentException($"A front part lies beside a picture, which {picture} is not.", nameof(picture));

    /// <summary>
    /// The path of the emission map that lies beside the picture at <paramref name="picture"/>: the picture's own pixels
    /// where it gives off light of its own, clear elsewhere (the experiment of #3999).
    /// </summary>
    internal static string EmissionPath(string picture) => MapPath(picture, "emission");

    /// <summary>
    /// The path of the map named <paramref name="map"/> that lies beside the picture at <paramref name="picture"/>, as
    /// the game's content library looks for it (<c>ContentLibrary.LoadMapOf</c>): its name before the picture's ending.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="picture"/> is not a picture.</exception>
    internal static string MapPath(string picture, string map) => picture.EndsWith(".png", StringComparison.Ordinal)
        ? picture[..^4] + $".{map}.png"
        : throw new ArgumentException($"A map lies beside a picture, which {picture} is not.", nameof(picture));

    /// <summary>The most regions a picture's map of regions tells apart.</summary>
    internal const int MostRegions = 256;

    /// <summary>The path of the map of regions that lies beside the picture at <paramref name="picture"/>.</summary>
    internal static string RegionMapPath(string picture) => picture.EndsWith(".png", StringComparison.Ordinal)
        ? picture[..^4] + ".regions.png"
        : throw new ArgumentException($"A map of regions lies beside a picture, which {picture} is not.", nameof(picture));

    /// <summary>
    /// Gives the map of regions of the picture at <paramref name="picture"/>, named beside it (<see cref="RegionMapPath"/>):
    /// a map of the same size in greys, each pixel as far from white as the number of the region the picture's pixel
    /// there lies in, so the first region is white. What changes a picture's colours where it is drawn reads it to tell
    /// apart two parts of the picture that have one colour and are changed differently. A map of the first region alone
    /// tells nothing apart, and none is written: a picture with no map reads as all in the first region. It is stored
    /// once by what it shows, as a picture is, so a boss's pose drawn in each of its states of colour shares one map.
    /// </summary>
    /// <exception cref="InvalidDataException">A region's number is not one a map can hold.</exception>
    /// <exception cref="InvalidOperationException">A different map was already given for the picture.</exception>
    internal void WriteRegionMap(string picture, int width, int height, ReadOnlySpan<int> regions)
    {
        if (regions.Length != width * height)
            throw new ArgumentException($"The picture {picture} is {width} by {height} but has {regions.Length} regions.", nameof(regions));
        var greys = new byte[regions.Length];
        bool tellsApart = false;
        for (int pixel = 0; pixel < regions.Length; pixel++)
        {
            int region = regions[pixel];
            if (region < 0 || region >= MostRegions)
                throw new InvalidDataException($"The picture {picture} has a pixel in the region {region}; a map of regions holds 0 through {MostRegions - 1}.");
            greys[pixel] = (byte)(MostRegions - 1 - region);
            tellsApart |= region != 0;
        }

        if (!tellsApart)
            return;
        string path = RegionMapPath(picture);
        CheckPicture(path, width, height, greys.Length);
        string content = $"{width}x{height}:{Convert.ToHexString(SHA256.HashData(greys))}";
        lock (_writtenGate)
        {
            if (_regionMaps.TryGetValue(path, out var given))
            {
                if (given.Content != content)
                    throw new InvalidOperationException($"Two different maps of regions were given for the picture {picture}.");
                return;
            }

            _regionMaps[path] = (width, height, greys, content);
        }

        GiveStored(path, width, height, grey: true, greys, greys.Length, (turnedSize, turned) => RgbaPng.EncodeGrey(turnedSize, turned, Buffers), static () => { });
    }

    /// <summary>Writes a data file.</summary>
    /// <exception cref="InvalidOperationException">Different data was already written at the path.</exception>
    internal void WriteData(string path, JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        EngineDefaults.Check(path, data);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            data.WriteTo(writer);
        Write(path, stream.ToArray());
    }

    /// <summary>Writes a file's bytes, once; writing the same bytes again changes nothing.</summary>
    private void Write(string path, byte[] bytes)
    {
        CheckPath(path);
        Write(path, () => bytes);
    }

    /// <summary>The buffers pictures are encoded with on the calling thread.</summary>
    private static RgbaPngBuffers Buffers => t_buffers ??= new RgbaPngBuffers();

    /// <exception cref="ArgumentException"><paramref name="path"/> is not a path within the tree with forward slashes.</exception>
    private static void CheckPath(string path)
    {
        if (path.Contains('\\') || path.StartsWith('/') || path.Contains(".."))
            throw new ArgumentException($"An asset is named by its path within the tree, with forward slashes: {path}", nameof(path));
    }

    /// <summary>
    /// Takes the file at <paramref name="path"/>, whose bytes <paramref name="make"/> makes, and writes it on another
    /// thread, once: a second file given at the path is made too, and must have the same bytes as the first.
    /// <paramref name="done"/> is called once the bytes are made and dealt with, whatever happened.
    /// </summary>
    /// <exception cref="InvalidOperationException">(From the writing) A different file was already given at the path.</exception>
    private void Write(string path, Func<byte[]> make, Action? done = null)
    {
        ThrowIfFailed();
        var making = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var onDisk = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool isFirst;
        Task<string> firstMade;
        lock (_writtenGate)
        {
            isFirst = !_written.TryGetValue(path, out var given);
            if (isFirst)
            {
                _written[path] = (making.Task, onDisk.Task);
                _writings.Add(onDisk.Task);
            }
            else
            {
                _writings.Add(making.Task);
            }
            firstMade = isFirst ? making.Task : given.Made;
        }

        _waiting.Add(() =>
        {
            try
            {
                byte[] bytes = make();
                string content = Convert.ToHexString(SHA256.HashData(bytes));
                if (!isFirst)
                {
                    if (firstMade.GetAwaiter().GetResult() != content)
                        throw new InvalidOperationException($"Two different files were written as the asset {path}.");
                    making.SetResult(content);
                }
                else
                {
                    making.SetResult(content);
                    Put(path, bytes, onDisk);
                }
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref _failure, exception, null);
                making.TrySetException(exception);
                onDisk.TrySetException(exception);
            }
            finally
            {
                done?.Invoke();
            }
        });
    }

    /// <summary>Gives the file at <paramref name="path"/>, made, to its folder's turn on the disk; <paramref name="onDisk"/> is done once it is there.</summary>
    private void Put(string path, byte[] bytes, TaskCompletionSource onDisk)
    {
        string full = Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar));
        FolderWrites folder = _folders.GetOrAdd(Path.GetDirectoryName(full)!, made => new FolderWrites(this, made));
        if (folder.Give(new FileWrite(full, bytes, onDisk, Interlocked.Increment(ref _files))))
            _foldersWaiting.Add(folder);
    }

    /// <summary>
    /// A picture stored with every flip and rotation of it: how many names show it each way round, from the turn of it
    /// that hashes least, and the first of them by name; and the way round it is kept, with its encoding. It is kept the
    /// way round most of its names show it, and of two shown by as many, the one whose first name is first by name; so
    /// what is kept is the same whatever order the names come in. Taken around by itself.
    /// </summary>
    /// <param name="whole">The whole SHA-256 of its turn that hashes least, which tells two that share an id apart.</param>
    private sealed partial class StoredPicture(string whole)
    {
        private readonly int[] _shown = new int[PictureTurns.All.Length];
        private readonly string?[] _firstNames = new string?[PictureTurns.All.Length];
        private byte[]? _encoded;
        private byte[]? _encodedDetail;

        /// <summary>The whole SHA-256 of its turn that hashes least.</summary>
        internal string Whole { get; } = whole;

        /// <summary>The way round it is kept, from the turn that hashes least.</summary>
        internal PictureTurn Kept { get; private set; }

        /// <summary>Its file's bytes, the way round it is kept.</summary>
        internal byte[] Encoded => _encoded ?? throw new InvalidOperationException("A stored picture is kept no way round before a name shows it.");

        /// <summary>Its high-detail copy's file's bytes, the way round it is kept, or null where it has none (<see cref="DetailFolder"/>).</summary>
        internal byte[]? EncodedDetail => _encodedDetail;

        /// <summary>
        /// Counts the name <paramref name="name"/>, which shows it turned by <paramref name="turn"/>; true where that way
        /// round is now the most shown and was not kept, and must be kept (<see cref="Keep"/>) from that name's pixels.
        /// </summary>
        internal bool Show(PictureTurn turn, string name)
        {
            int way = (int)turn;
            _shown[way]++;
            if (_firstNames[way] is null || string.CompareOrdinal(name, _firstNames[way]) < 0)
                _firstNames[way] = name;
            return (_encoded is null || Kept != turn) && Leads(way);
        }

        /// <summary>Whether the way round <paramref name="way"/> is shown by more names than any other, or by as many with the first name.</summary>
        private bool Leads(int way)
        {
            for (int other = 0; other < _shown.Length; other++)
            {
                if (other != way && _shown[other] > 0
                    && (_shown[other] > _shown[way] || (_shown[other] == _shown[way] && string.CompareOrdinal(_firstNames[other], _firstNames[way]) < 0)))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Keeps it the way round <paramref name="turn"/>, its file's bytes <paramref name="encoded"/>, and its high-detail
        /// copy's <paramref name="encodedDetail"/>, or none.
        /// </summary>
        internal void Keep(PictureTurn turn, byte[] encoded, byte[]? encodedDetail = null) =>
            (Kept, _encoded, _encodedDetail) = (turn, encoded, encodedDetail);
    }

    /// <summary>A file made and waiting to be put on the disk.</summary>
    /// <param name="Full">Its full path.</param>
    /// <param name="Bytes">Its bytes.</param>
    /// <param name="OnDisk">Done once it is on the disk.</param>
    /// <param name="Count">How many files had been given when it was.</param>
    private sealed partial record FileWrite(string Full, byte[] Bytes, TaskCompletionSource OnDisk, int Count);

    /// <summary>
    /// One folder of the tree and the files waiting to be put in it. The disk adds one file to a folder at a time: threads
    /// creating files in one folder at once wait on each other, and in turn hold up every thread making files, so a
    /// folder's files are put in by one thread at a time, while the folders are filled at once.
    /// </summary>
    private sealed partial class FolderWrites(EngineAssetTree tree, string folder)
    {
        /// <summary>The files waiting, in the order they were made.</summary>
        private readonly ConcurrentQueue<FileWrite> _waiting = new();

        /// <summary>Whether the folder has been made on the disk; only the thread putting its files in reads it.</summary>
        private bool _made;

        /// <summary>1 while the folder is waiting for a disk writer or held by one, 0 while it is not.</summary>
        private int _held;

        /// <summary>
        /// Gives the folder <paramref name="file"/>; true when the folder was idle and must now be given to a disk writer,
        /// false when one already holds it, or is to, and will put the file in.
        /// </summary>
        internal bool Give(FileWrite file)
        {
            _waiting.Enqueue(file);
            return Interlocked.CompareExchange(ref _held, 1, 0) == 0;
        }

        /// <summary>
        /// Puts in every file waiting, and every file given while it does, then lets the folder go: a file given as it
        /// lets go is put in by this thread too, as the folder is not given to another.
        /// </summary>
        internal void PutWaiting()
        {
            do
            {
                while (_waiting.TryDequeue(out FileWrite? file))
                    Put(file);
                Volatile.Write(ref _held, 0);
            }
            while (!_waiting.IsEmpty && Interlocked.CompareExchange(ref _held, 1, 0) == 0);
        }

        /// <summary>Puts <paramref name="file"/> on the disk: one create, with its whole length given at once, and one write.</summary>
        private void Put(FileWrite file)
        {
            try
            {
                if (!_made)
                {
                    Directory.CreateDirectory(folder);
                    _made = true;
                }
                using (Microsoft.Win32.SafeHandles.SafeFileHandle handle = File.OpenHandle(file.Full, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, FileOptions.None, file.Bytes.Length))
                    RandomAccess.Write(handle, file.Bytes, 0);
                tree._onWritten?.Invoke(file.Count);
                file.OnDisk.SetResult();
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref tree._failure, exception, null);
                file.OnDisk.SetException(exception);
            }
        }
    }

    /// <summary>Fails with the first failure of a writing, if one has failed.</summary>
    private void ThrowIfFailed()
    {
        if (Volatile.Read(ref _failure) is { } failure)
            ExceptionDispatchInfo.Throw(failure);
    }
}
