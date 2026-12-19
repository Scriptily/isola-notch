using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

/// <summary>The Store version's review ask.</summary>
public static partial class Scenarios
{
    [Scenario("the review ask stops for good once a review is sent, or once a click had to fall back to the Store page; closing the form keeps next month's ask")]
    public static void ReviewStopsOnceReviewed()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"isola-review-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var first = new DateTime(2026, 11, 1, 9, 0, 0);
            var dec = new DateTime(2026, 12, 1, 0, 0, 1);
            DateTime Late(DateTime month) => new(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month), 23, 59, 0);

            // declined: the form was seen and closed, so next month asks again
            var declined = new ReviewAsk(Path.Combine(dir, "declined.json"), new Random(1));
            declined.Due(first);
            True(declined.Due(Late(first)), "November's ask is due");
            declined.Asked(Late(first));
            bool opened = false;
            declined.Clicked(ReviewAsk.Outcome.Declined, () => opened = true);
            False(opened, "closing the form doesn't open the Store page");
            Eq("", declined.Done, "still asking");
            var next = new ReviewAsk(Path.Combine(dir, "declined.json"), new Random(2));
            next.Due(dec);
            True(next.Due(next.At.AddSeconds(1)), "December asks again");

            // reviewed: the form said a review was sent, so never again, through restarts
            var reviewed = new ReviewAsk(Path.Combine(dir, "reviewed.json"), new Random(3));
            reviewed.Due(first); reviewed.Asked(Late(first));
            reviewed.Clicked(ReviewAsk.Outcome.Reviewed, () => opened = true);
            False(opened, "a sent review doesn't open the Store page");
            Eq("reviewed", reviewed.Done, "done");
            var again = new ReviewAsk(Path.Combine(dir, "reviewed.json"), new Random(4));
            Eq("reviewed", again.Done, "remembered after a restart");
            for (var m = dec; m < new DateTime(2027, 6, 1); m = m.AddMonths(1))
            {
                again.Due(m);
                False(again.Due(Late(m)) || again.Due(again.At.AddSeconds(1)), $"never asks again ({m:yyyy-MM})");
            }

            // unavailable: the form couldn't open, the Store page opens instead and that counts
            var fallback = new ReviewAsk(Path.Combine(dir, "fallback.json"), new Random(5));
            fallback.Due(first); fallback.Asked(Late(first));
            fallback.Clicked(ReviewAsk.Outcome.Unavailable, () => opened = true);
            True(opened, "the Store page opened instead");
            Eq("opened", fallback.Done, "done");
            var later = new ReviewAsk(Path.Combine(dir, "fallback.json"), new Random(6));
            later.Due(dec);
            False(later.Due(Late(dec)), "December doesn't ask");

            // an older review.json without the field still asks
            File.Delete(Path.Combine(dir, "old.json"));
            var old = new ReviewAsk(Path.Combine(dir, "old.json"), new Random(7));
            old.Due(first);
            Eq("", old.Done, "a fresh file asks");
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>A signed-in Spotify on a fake Web API, on the given clock.</summary>
    static (SpotifyService sp, FakeSpotify fake) SpotifyOn(IClock clock)
    {
        string dir = Path.Combine(Path.GetTempPath(), "di-sp-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        var fake = new FakeSpotify();
        var sp = new SpotifyService(clock, fake) { ClientId = () => "0123456789abcdef0123456789abcdef", TokenFile = Path.Combine(dir, "spotify.json") };
        File.WriteAllText(sp.TokenFile, "{\"refresh_token\":\"refresh-1\"}");
        sp.Load();
        return (sp, fake);
    }

    [Scenario("Spotify's volume is read ahead in the background: hovering the island, or a Spotify song coming on, has it ready, so Now Playing opens with its slider instead of a spinner")]
    public static void SpotifyVolumeReadAhead()
    {
        using var off = new Offscreen(900, 600);
        // hovering: the island is about to be opened
        var (isl, _, clock) = NewIsland(new Config { SpotifyVolume = true });
        var (sp, fake) = SpotifyOn(clock);
        fake.Volume = 37;
        isl.Svc.Media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Paper Lanterns", Playing = true } };
        isl.Svc.Spotify = sp;
        clock.Advance(0.1, isl);
        Eq(null, sp.Volume, "nothing read yet");
        isl.SetMode(Mode.Peek, "hover");
        Settle(clock, () => sp.Volume != null);
        Eq(37, sp.Volume, "hovering read it");
        // from here every read hangs: whatever the panel shows has to come from the read ahead
        fake.PlayerGate = new TaskCompletionSource().Task;
        isl.Expand(isl.P.Dashboard.TabIndex("media"));
        bool spinner = false;
        for (int f = 0; f < 30; f++)
        {
            clock.Advance(1 / 60.0, isl);
            off.Draw(c => isl.Render(c));
            spinner |= off.Canvas.LoaderDrawn;
        }
        True(isl.Ux.Find("spvol") != null, "Now Playing opens with the slider");
        False(spinner, "and never shows a spinner for it");

        // a Spotify song coming on, the island never touched
        var (sp2, fake2, clock2, _) = NewSpotify(signedIn: true);
        fake2.Volume = 64;
        var ms = new MediaService(clock2, null) { AppPeak = _ => 0.5f, OutputPeak = () => 0.5f, WarmSpotify = () => sp2.Warm() };
        ms.Track(Playing("Spotify", "Spotify.exe"));
        ms.StartWatching();
        Settle(clock2, () => sp2.Volume != null);
        Eq(64, sp2.Volume, "read while it played, with the island closed");

        // nothing to read (paused, no device): one try a minute, not one every few seconds
        var (sp3, fake3, clock3, _) = NewSpotify(signedIn: true);
        fake3.NoDevice = true;
        int Reads() { lock (fake3.Log) return fake3.Log.Count(l => l == "GET api.spotify.com/v1/me/player"); }
        sp3.Warm(); Settle(clock3, () => Reads() == 1);
        for (int k = 0; k < 30; k++) { clock3.Advance(1); sp3.Warm(); }
        Settle(clock3, () => false, 0.2);
        Eq(1, Reads(), "half a minute later: still one read");
        clock3.Advance(31); sp3.Warm(); Settle(clock3, () => Reads() == 2);
        Eq(2, Reads(), "a minute on: tried again");
    }

    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint waveOutGetNumDevs();

    [Scenario("hovering the island reads the Sound tab's devices ahead, so it opens on them rather than on skeleton rows (this PC's real audio)")]
    public static void SoundTabReadAhead()
    {
        if (waveOutGetNumDevs() == 0) { Console.WriteLine("        (no audio device here: skipped)"); return; }   // GitHub's build machines
        var (isl, _, clock) = NewIsland(new Config());
        var au = new AudioService();
        au.Start();
        isl.Svc.Audio = au;
        clock.Advance(0.1, isl);
        Eq(0, au.Outputs.Count, "nothing read yet");
        isl.SetMode(Mode.Peek, "hover");
        Settle(clock, () => au.Outputs.Count > 0, 5);
        True(au.Outputs.Count > 0, $"hovering read the outputs ({au.Outputs.Count})");
    }
}
