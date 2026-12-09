namespace SuperMetroid.AssetExtraction.Engine;

/// <summary>
/// Makes the assets of Super Metroid Rebirth, the Godot game, from the player's own ROM: the one door by which the
/// program beside the Windows game and the Android game itself have them made.
/// </summary>
public static partial class RebirthAssets
{
    /// <summary>
    /// Makes the assets from the ROM at <paramref name="rom"/> into the folder <paramref name="assets"/>, telling
    /// <paramref name="progress"/> how far it has come each time that changes. The ROM is read and never changed.
    /// </summary>
    /// <remarks>
    /// The folder holds all of the assets or is not touched: they are written into a folder beside it, named as it is
    /// with <c>.making</c> after, which takes its place only once every file is written. It is removed whatever happens,
    /// and one left by a run that was cut short is removed first; it lies beside the assets so that it is on the same
    /// storage, which on a handheld is the one place the game may write this much.
    /// </remarks>
    /// <param name="rom">The ROM file.</param>
    /// <param name="assets">The folder the game reads its assets from.</param>
    /// <param name="progress">Told how far the making has come, one report at a time, from whichever thread did the work.</param>
    /// <param name="refuseCopies">
    /// Whether the making fails on a picture drawn twice, with an error naming both (#1635, #4749): true where the
    /// extractor is worked on, false in the games, which make their assets on the player's machine and are spared the cost.
    /// </param>
    /// <param name="detailScale">
    /// How many times larger the high-detail copy of each picture is made, in the folder <c>hd</c> of the assets, for
    /// drawing over at the window's resolution (<see cref="DefaultDetailScale"/>); 1 for none. Only how the pictures look
    /// can change: everything the game plays by stays in the cartridge's pixels.
    /// </param>
    public static void Make(string rom, string assets, IProgress<RebirthAssetsProgress> progress, bool refuseCopies, int detailScale = DefaultDetailScale)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(detailScale, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(detailScale, MostDetailScale);
        ArgumentException.ThrowIfNullOrWhiteSpace(rom);
        ArgumentException.ThrowIfNullOrWhiteSpace(assets);
        ArgumentNullException.ThrowIfNull(progress);
        assets = Path.TrimEndingDirectorySeparator(Path.GetFullPath(assets));
        string making = assets + ".making";
        Remove(making);
        var tally = new Tally(progress);
        try
        {
            EngineAssetWriter.Write(rom, making, tally, tally.Wrote, refuseCopies, detailScale);
            Remove(assets);
            Directory.Move(making, assets);
        }
        finally
        {
            Remove(making);
        }
    }

    /// <summary>
    /// How many times larger the high-detail copy of each picture is made where the making names no scale: six, so that a
    /// picture drawn at the game's 256 by 224 meets a 1536 by 1344 window pixel for pixel, and an artist has six pixels
    /// each way for every one of the cartridge's.
    /// </summary>
    public const int DefaultDetailScale = 6;

    /// <summary>The largest scale the high-detail copies may be made at.</summary>
    public const int MostDetailScale = 16;

    /// <summary>
    /// What tells the assets one extractor makes from another's (#4566): the identity of this code and of the shared
    /// library it decodes the cartridge with, with the encoder and generators they run, and of the old game's code they
    /// read their definitions from, as their tokens are, and of the data the shared library carries in itself, byte for
    /// byte. Assets made under another are to be made again. It is the same for the same code however it is built: an
    /// assembly's own identity changes with every build of it.
    /// </summary>
    public static string Version { get; } =
        $"{CodeIdentity.Value} {AssetExtraction.CodeIdentity.Value} {Core.CodeIdentity.Value} {CarriedData()}";

    /// <summary>The SHA-256, in hexadecimal, of the names and bytes of every resource the shared library carries in itself.</summary>
    private static string CarriedData()
    {
        System.Reflection.Assembly shared = typeof(DecodedCartridge).Assembly;
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (string name in shared.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(name + "\0"));
            using Stream resource = shared.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The extractor's resource {name} could not be opened.");
            using var bytes = new MemoryStream();
            resource.CopyTo(bytes);
            hash.AppendData(bytes.ToArray());
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Removes a folder and all in it, if it is there.</summary>
    private static void Remove(string folder)
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    /// <summary>
    /// Keeps how far a making has come and tells its watcher each time that changes, one report at a time however
    /// many threads are at work. It is the listener the writing names its parts to.
    /// </summary>
    private sealed partial class Tally(IProgress<RebirthAssetsProgress> progress) : IProgress<string>
    {
        /// <summary>Taken around each change and its report.</summary>
        private readonly Lock _gate = new();
        private string _doing = "";
        private int _part;
        private int _files;

        /// <summary>Takes the part of the writing now starting.</summary>
        public void Report(string value)
        {
            lock (_gate)
            {
                _doing = value;
                _part++;
                Tell();
            }
        }

        /// <summary>Takes how many files have been written.</summary>
        internal void Wrote(int files)
        {
            lock (_gate)
            {
                _files = files;
                Tell();
            }
        }

        private void Tell() => progress.Report(new RebirthAssetsProgress(_doing, _part, EngineAssetWriter.PartCount, _files));
    }
}
