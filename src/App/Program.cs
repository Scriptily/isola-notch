using System.Runtime.InteropServices;
using Isola.Native;

namespace Isola.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // A script's notice for the running island: sent and done, without the log (the island owns that file)
        if (args.Length > 0 && args[0] == "notify") return Services.ScriptChannel.Notify(args);
        // an AI coding agent's hook, or any agent's event: handed to the running island and done
        if (args.Length > 0 && args[0] == "agent") return Services.AgentChannel.Hook(args);
        if (args.Length > 0 && args[0] == "agent-event") return Services.AgentChannel.Event(args);
        // The banner watcher and the uninstaller's restore run before anything
        // else, without the log (the running island owns that file).
        int li = Array.IndexOf(args, "--banner-guard-launch");
        if (li >= 0 && li + 1 < args.Length && Environment.ProcessPath != null)
        {
            // the rest passed on as it came: the pid, and the Store version's journal path and flag
            Win32.StartDetached(Environment.ProcessPath, Services.WindowsBanners.GuardArgs(args.Skip(li + 1)));
            return 0;
        }
        int gi = Array.IndexOf(args, "--banner-guard");
        if (gi >= 0 && gi + 1 < args.Length && int.TryParse(args[gi + 1], out int guarded))
        {
            // the Store version's watcher runs outside the package, where the island's data folder may be elsewhere: it's told where
            int ji = Array.IndexOf(args, "--journal");
            string journal = ji >= 0 && ji + 1 < args.Length ? args[ji + 1] : Paths.BannerJournal;
            return Services.WindowsBanners.Guard(guarded, journal, args.Contains("--store"));
        }
        // the Store version's helper: the banner changes on standard input, written to the real registry
        if (args.Contains("--banner-apply"))
        {
            var lines = new List<string>();
            for (string l; (l = Console.In.ReadLine()) != null;) lines.Add(l);
            return Services.HelperBanners.Apply(new Services.RegistryBanners(), lines) == 0 ? 0 : 2;
        }
        // the announcing voice, in a process of its own (VoiceHost)
        if (args.Length == 2 && args[0] == Services.Voice.VoiceHost.Verb) return Services.Voice.VoiceHost.Run(args[1]);
        // the same helper: Windows between dark and light
        if (args.Contains(Island.Launcher.FlipVerb)) { Island.Launcher.FlipTheme(); return 0; }
        // run elevated by Settings' "Allow" for the FPS counter: the account joins Performance Log Users, nothing else
        int fi = Array.IndexOf(args, "--allow-frame-counting");
        if (fi >= 0 && fi + 1 < args.Length) return Services.FrameCounter.AddToGroup(args[fi + 1]);
        if (args.Contains("--restore-banners")) { Services.WindowsBanners.RestoreJournal(new Services.RegistryBanners(), Paths.BannerJournal); return 0; }

        // The setup wizard: run by IsolaSetup.exe from a temporary copy,
        // with its own log (the running island owns the main one).
        if (args.Contains("--setup-wizard"))
        {
            // in the temp folder: uninstalling may remove the data folder
            Log.Init(Path.Combine(Path.GetTempPath(), "Isola-setup-wizard.log"));
            return SetupWizard.Run(args);
        }

        bool console = args.Contains("--console");
        Log.Echo = console;
        Log.Init(Paths.LogFile);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { Log.Crash("unhandled", e.ExceptionObject as Exception); Services.Crashes.Note(Paths.Home, e.ExceptionObject as Exception, DateTime.UtcNow); Log.Flush(); LaterFile.Flush(1500); };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.E("task", "unobserved task fault", e.Exception); e.SetObserved(); };

        // never as administrator: a plain Isola is started in this one's place (AsYourself), before it counts as the one island
        if (Shared.AsYourself.Handed(Packaging.IsPackaged ? $"shell:AppsFolder\\{Shared.Switchover.StoreFamily}!Isola" : Environment.ProcessPath, args, m => Log.I("app", m)))
        {
            Log.Flush();
            return 0;
        }

        // From the island's "Bring over" (the Store version next to a GitHub install): the question to replace the
        // GitHub one, asked with the island closed so the settings it brings over aren't being written meanwhile;
        // the island starts again after, whatever the answer
        if (Packaging.IsPackaged && args.Contains("--replace-github"))
        {
            Log.I("app", "replace the GitHub install: " + SetupWizard.RunReplace() switch { 0 => "replaced", 2 => "not now", 3 => "couldn't ask", _ => "failed" });
            Log.Flush();
            Win32.StartDetached(Environment.ProcessPath, "");
            return 0;
        }

        // The Store version next to a GitHub install: it starts as itself straight away, the first time too (it
        // asked whether to replace the GitHub one first, in the setup wizard). Only one island runs, so a GitHub
        // island that's running is asked to quit; the island then offers to bring the settings over and remove it.
        if (Packaging.IsPackaged && !args.Contains(Shared.Autostart.Arg) && Shared.Switchover.GitHubInstalled())
            Shared.Switchover.QuitGitHubIsland(m => Log.I("app", m));

        // One island per user session. A second launch just wakes the first.
        bool replacing = args.Contains("--restarted") || args.Contains("--updated");
        bool exists = !OneIsland.Claim(OneIsland.Name, replacing ? 15000 : 0, out nint mutex);
        // The Run backup firing after the sign-in task already started us: no
        // need to wake the running island (that would pop it open at sign-in).
        if (exists && args.Contains(Shared.Autostart.Arg)) { Log.D("app", "already started at sign-in"); Log.Flush(); return 0; }
        if (exists)
        {
            nint other = Win32.FindWindowW("Isola.Input", null);
            if (other != 0) Win32.PostMessageW(other, App.WM_SHOW_EXISTING, 0, 0);
            Log.I("app", "already running; asked the running island to show itself");
            Log.Flush();
            return 0;
        }

        int code;
        try
        {
            var app = new App(args);
            code = app.Run();
        }
        catch (Exception ex)
        {
            Log.Crash("fatal", ex);
            Services.Crashes.Note(Paths.Home, ex, DateTime.UtcNow);
            Log.Flush();
            LaterFile.Flush(1500);   // a note added a moment ago is still on its way
            // the exit code of a crash, not Task Manager's 1: the watcher left the island gone after this
            code = unchecked((int)0xE0434352);
        }
        if (code == 0) Services.Crashes.End(Paths.Home);
        Log.I("app", $"exit {code}");
        Log.Flush();
        GC.KeepAlive(mutex);
        return code;
    }
}
