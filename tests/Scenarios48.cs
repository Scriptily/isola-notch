using Isola.App;
using Isola.Services;
using Microsoft.Win32;

namespace Isola.Tests;

/// <summary>The Store version hiding Windows' banners through its copy outside the package.</summary>
public static partial class Scenarios
{
    /// <summary>A helper standing in for the copy outside the package: applies each batch to the "real" registry, or fails.</summary>
    sealed class FakeHelper
    {
        public readonly List<IReadOnlyList<string>> Runs = new();
        public bool Works = true;
        public bool Run(FakeBanners real, IReadOnlyList<string> lines)
        {
            Runs.Add(lines);
            if (!Works) return false;
            return HelperBanners.Apply(real, lines) == 0;
        }
    }

    [Scenario("Store version: banners off and back through the helper outside the package, one run per round; nothing is written from inside the package")]
    public static void StoreBannersThroughHelper()
    {
        Ui.Reset(); var clock = new FakeClock(); Ui.Clock = clock;
        var j = TempJournal();
        var real = new FakeBanners { Journal = j };
        real.Values["Discord"] = null; real.Values["Mail"] = 1; real.Values["UserTurnedOff"] = 0;
        real.Sounds["Mail"] = "ms-winsoundevent:Notification.Mail";
        var helper = new FakeHelper();
        var store = new HelperBanners(real);
        store.Run = lines => helper.Run(real, lines);
        var b = new WindowsBanners(store, j);

        b.Suppress();
        Eq(1, helper.Runs.Count, "every app in one run of the helper");
        Eq(0, real.Values["Discord"], "Discord off"); Eq(0, real.Values["Mail"], "Mail off");
        Eq("", real.Sounds["Mail"], "Mail's chime silenced");
        Eq(0, real.SetWithoutJournal.Count, "journaled before the helper ran");
        True(b.Active, "active");
        b.Suppress();
        Eq(1, helper.Runs.Count, "nothing new: the helper isn't run again");

        b.Restore("test");
        Eq(2, helper.Runs.Count, "one run to put them back");
        Eq(null, real.Values["Discord"], "Discord back"); Eq(1, real.Values["Mail"], "Mail back");
        Eq("ms-winsoundevent:Notification.Mail", real.Sounds["Mail"], "Mail's chime back");
        Eq(0, real.Values["UserTurnedOff"], "the user's own off untouched");
        False(File.Exists(j), "journal gone");
    }

    [Scenario("Store version: a helper that can't run changes nothing and assumes nothing; tried again after five minutes, not every second; a failed restore keeps the journal")]
    public static void StoreBannersHelperFails()
    {
        Ui.Reset(); var clock = new FakeClock(); Ui.Clock = clock;
        var j = TempJournal();
        var real = new FakeBanners { Journal = j };
        real.Values["Discord"] = null;
        var helper = new FakeHelper { Works = false };
        var store = new HelperBanners(real); store.Run = lines => helper.Run(real, lines);
        var b = new WindowsBanners(store, j);

        b.Suppress();
        Eq(null, real.Values["Discord"], "Windows still shows Discord's banners");
        False(b.Active, "not taken as done");
        Eq(0, b.Count, "nothing held");
        Eq(0, WindowsBanners.RestoreJournal(new FakeBanners(), j), "the journal holds nothing to undo");
        for (int i = 0; i < 10; i++) { clock.Advance(1); b.Suppress(); }
        Eq(1, helper.Runs.Count, "not retried every second");
        clock.Advance(WindowsBanners.RetryAfter);
        helper.Works = true; b.Suppress();
        Eq(2, helper.Runs.Count, "retried later");
        Eq(0, real.Values["Discord"], "and done");

        // putting them back fails (the helper went missing): the journal keeps them for the watcher or the next start
        helper.Works = false;
        b.Restore("test");
        True(File.Exists(j), "journal kept");
        Eq(0, WindowsBanners.RestoreJournal(store, j), "the journal can't be restored through a broken helper either");
        True(File.Exists(j), "still kept");
        Eq(1, WindowsBanners.RestoreJournal(real, j), "the watcher (outside the package) restores it");
        Eq(null, real.Values["Discord"], "Discord back");
    }

    [Scenario("the helper's --banner-apply: the real program reads the batch on its input and writes the registry (a test key, not Windows' own)")]
    public static void StoreBannerHelperProcess()
    {
        // the app's own build, beside the project
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Isola.csproj"))) dir = Path.GetDirectoryName(dir.TrimEnd('\\'));
        True(dir != null, "project found");
        string bin = Path.Combine(dir!, "bin", "Release");
        string Built() => Directory.Exists(bin) ? Directory.GetFiles(bin, "Isola.exe", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() : null;
        if (Built() == null)   // a fresh copy of the source (a build machine runs the tests first): build it
            using (var b = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("dotnet", "build Isola.csproj -c Release -v q -nologo") { WorkingDirectory = dir, UseShellExecute = false }))
                True(b!.WaitForExit(240_000) && b.ExitCode == 0, "the app builds");
        string exe = Built();
        True(exe != null, "the app is built");
        string root = $@"Software\IsolaTests\Banners-{Guid.NewGuid():N}";
        Environment.SetEnvironmentVariable("ISOLA_BANNER_ROOT", root);
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(root + @"\Fake.App")) k.SetValue("ShowBanner", 1, RegistryValueKind.DWord);
            using (var k = Registry.CurrentUser.CreateSubKey(root + @"\Other.App")) k.SetValue("SoundFile", "x", RegistryValueKind.String);
            var store = new HelperBanners();
            store.Run = lines => OutsidePackage.Run("--banner-apply", lines, exe);
            store.Set("Fake.App", 0); store.SetSound("Fake.App", ""); store.DeleteSound("Other.App");
            True(Registry.CurrentUser.OpenSubKey(root + @"\Fake.App")!.GetValue("ShowBanner") is 1, "nothing written before the commit");
            True(store.Commit(), "the helper did all of it");
            using (var k = Registry.CurrentUser.OpenSubKey(root + @"\Fake.App")!)
            {
                Eq(0, k.GetValue("ShowBanner"), "banner off");
                Eq("", k.GetValue("SoundFile"), "chime silenced");
            }
            Eq(null, Registry.CurrentUser.OpenSubKey(root + @"\Other.App")!.GetValue("SoundFile"), "a value removed");
            store.Delete("Fake.App"); store.Set("Fake.App", 1);
            True(store.Commit(), "a second batch");
            Eq(1, Registry.CurrentUser.OpenSubKey(root + @"\Fake.App")!.GetValue("ShowBanner"), "in order: deleted, then set");
            store.Set("No.Such.App", 0);
            True(store.Commit(), "an app with no settings key is skipped, as before");
            False(OutsidePackage.Run("--banner-apply", new[] { "Bogus\tFake.App" }, exe), "a line it doesn't understand is reported");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ISOLA_BANNER_ROOT", null);
            Registry.CurrentUser.DeleteSubKeyTree(root, false);
        }
    }

    [Scenario("the watcher's launcher passes the Store version's journal path (with spaces) and flag on to the watcher")]
    public static void StoreBannerGuardArgs()
    {
        string passed = WindowsBanners.GuardArgs(new[] { "1234", "--store", "--journal", @"C:\Users\Some One\AppData\Local\Isola\banners.journal" });
        Eq(@"--banner-guard 1234 --store --journal ""C:\Users\Some One\AppData\Local\Isola\banners.journal""", passed, "quoted where it has spaces");
        Eq(@"C:\Users\Some One\AppData\Local\Isola", OutsidePackage.RealPath(@"C:\Users\Some One\AppData\Local\Isola"), "a path that doesn't exist comes back as it was");
        string tmp = Path.GetTempPath().TrimEnd('\\');
        True(string.Equals(OutsidePackage.RealPath(tmp), tmp, StringComparison.OrdinalIgnoreCase) || OutsidePackage.RealPath(tmp).EndsWith(Path.GetFileName(tmp), StringComparison.OrdinalIgnoreCase), $"a real folder: its own path ({OutsidePackage.RealPath(tmp)})");
    }
}
