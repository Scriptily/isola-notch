namespace Isola.App;

/// <summary>
/// Everything the island writes lives in one folder. Run from the project, that
/// is the project folder, the way the rest of this repository works (only from
/// bin\, where a build puts it: a finished build in publish\ is the app itself,
/// and uses the app's own settings); a portable
/// copy keeps it beside the exe; an installed copy keeps it in
/// %LOCALAPPDATA%\Isola, apart from the program files an update replaces.
/// ISOLA_HOME overrides all of these.
/// </summary>
public static class Paths
{
    static string home;

    public static string Home
    {
        get
        {
            if (home != null) return home;
            string env = Environment.GetEnvironmentVariable("ISOLA_HOME");
            if (!string.IsNullOrWhiteSpace(env)) { apart = true; return home = Usable(env); }
            // Running from bin\<cfg>\... during development: keep data at the
            // project root, beside the config example, rather than in the build
            // output that a clean would delete.
            string exeDir = AppContext.BaseDirectory.TrimEnd('\\');
            var dir = new DirectoryInfo(exeDir);
            if (DevelopmentHome(dir) is { } dev) { apart = true; return home = dev; }
            // A portable copy (portable.txt beside the exe) keeps everything beside itself.
            if (File.Exists(Path.Combine(exeDir, "portable.txt"))) { apart = true; return home = exeDir; }
            // Installed: settings, notes, the shelf and logs live apart from the
            // program folder, so an update can replace the program freely and an
            // uninstall can choose to leave your data.
            return home = Usable(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isola"));
        }
        set { home = value; apart = true; }
    }
    static bool apart;
    /// <summary>The data folder is one of its own (a portable copy, a development build, ISOLA_HOME): everything stays in it.</summary>
    public static bool Apart { get { _ = Home; return apart; } }

    /// <summary>
    /// Where crash reports go. Nowhere from a test run or a development build: their crashes are made on purpose. Nor
    /// from someone's own build, which has no key to sign them with (Signed).
    /// ISOLA_CRASH_HUB names another place for those only, never for a real install.
    /// </summary>
    public static string CrashHub => Environment.GetEnvironmentVariable("ISOLA_HOME") is { Length: > 0 } || DevelopmentHome(new DirectoryInfo(AppContext.BaseDirectory.TrimEnd('\\'))) != null
        ? Environment.GetEnvironmentVariable("ISOLA_CRASH_HUB") : Services.Signed.Can ? Services.Crashes.Endpoint : null;

    /// <summary>
    /// The folder, made if it isn't there. One that can't be (its drive is gone, Windows refuses) is replaced by a
    /// temporary one: Isola closed at once without a word, where running on fresh settings is still an island.
    /// </summary>
    internal static string Usable(string folder)
    {
        try { return Directory.CreateDirectory(folder).FullName; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Isola", "data")).FullName;
        }
    }

    /// <summary>
    /// The project folder, for an exe somewhere under its bin\; null for any other. A build left in publish\ to try
    /// out used to count too: run by hand, it came up with the project's sample settings instead of yours.
    /// </summary>
    internal static string DevelopmentHome(DirectoryInfo exeDir)
    {
        string under = null;
        for (var d = exeDir; d != null; under = d.Name, d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Isola.csproj"))) return string.Equals(under, "bin", StringComparison.OrdinalIgnoreCase) ? d.FullName : null;
        return null;
    }

    public static string Config => Path.Combine(Home, "isola.config.json");
    public static string LogFile => Path.Combine(Home, "isola.log");
    public static string Notes => Path.Combine(Home, "notes.json");
    public static string RecentGlyphs => Path.Combine(Home, "emoji-recent.dat");
    public static string ClipPins => Path.Combine(Home, "clip-pins.json");
    /// <summary>The clipboard history, when it's to be kept through a restart (see ClipKept).</summary>
    public static string ClipKept => Path.Combine(Home, "clip-history");
    public static string SearchMemory => Path.Combine(Home, "search-memory.dat");
    public static string Shelf => Path.Combine(Home, "shelf.json");
    /// <summary>
    /// Isola's own folder for captures: used only when the one they belong in can't be written to (see
    /// CaptureFiles; versions up to 1.21 kept all of them here).
    /// </summary>
    public static string Captures => Path.Combine(Home, "Captures");
    /// <summary>Notes on recordings being made, so one Isola didn't get to finish is finished at the next start.</summary>
    public static string RecordingNotes => Path.Combine(Home, "recording");
    /// <summary>A note typed and not added yet.</summary>
    public static string NoteDraft => Path.Combine(Home, "note-draft.txt");
    public static string SpotifyToken => Path.Combine(Home, "spotify.json");
    public static string TimerFile => Path.Combine(Home, "timer.json");
    public static string StopwatchFile => Path.Combine(Home, "stopwatch.json");
    /// <summary>Windows banner settings the island switched off, to put back (see WindowsBanners).</summary>
    public static string BannerJournal => Path.Combine(Home, "banners.journal");
    public static string State => Path.Combine(Home, "state.json");
    /// <summary>When feedback was last sent and what (as fingerprints), for the once-a-day and no-repeat limits.</summary>
    public static string FeedbackState => Path.Combine(Home, "feedback.json");
    /// <summary>Crash reports still to send, and what was sent today.</summary>
    public static string CrashState => Path.Combine(Home, "crashes.json");
    public static string ReviewState => Path.Combine(Home, "review.json");
    /// <summary>The downloads and conversions so far (the last hundred).</summary>
    public static string DownloadsHistory => Path.Combine(Home, "downloads.json");

    /// <summary>Isola's own copy of Segoe Fluent Icons, where Windows has none (Windows 10; see Canvas.IconFamily).</summary>
    public static string IconFontFile => Path.Combine(Home, "fonts", "SegoeIcons.ttf");

    /// <summary>There while the download tools are removed on purpose (DownloadTools.RemovedNote).</summary>
    public static string ToolsRemoved => Path.Combine(Home, "download-tools.removed");

    /// <summary>
    /// yt-dlp, FFmpeg and QuickJS (DownloadTools). Installed: in the program
    /// folder, so uninstalling removes them and the setup carries them across
    /// updates. The Store version, a portable copy and a development build keep
    /// them in their data folder (the Store's is removed with the app).
    /// </summary>
    public static string DownloadTools => Program("ISOLA_TOOLS", Isola.Shared.ToolsCarry.Folder);
    /// <summary>The announcing voices (VoicePack), beside them.</summary>
    public static string Voices => Program("ISOLA_VOICES", Isola.Shared.ToolsCarry.VoicesFolder);

    static string Program(string variable, string folder)
    {
        if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } t) return t;
        string exeDir = AppContext.BaseDirectory.TrimEnd('\\');
        string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Isola");
        return !Packaging.IsStore && string.Equals(exeDir, installed, StringComparison.OrdinalIgnoreCase) ? Path.Combine(exeDir, folder) : Path.Combine(Home, folder);
    }
}
