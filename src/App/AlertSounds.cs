using Isola.Services;

namespace Isola.App;

/// <summary>
/// What plays when an alert comes on screen and stops when it goes: its chosen sound at the chosen level,
/// quieter or not at all while media plays (by the setting), with the media dipped under it first. Its own
/// class so the tests drive the real thing with the island, a fake clock and fake playback.
/// </summary>
internal sealed class AlertSounds
{
    readonly Func<Config> cfg;
    readonly Func<bool> playing, heard;
    readonly Ducker ducker;
    internal Action<string, float, string> Play = Sounds.Play;
    internal Action Stop = Sounds.Stop;
    internal Func<string, string, double> Length = Sounds.Length;
    long pending; Alert pendingFor;

    /// <param name="playing">Media is playing.</param>
    /// <param name="heard">And can be heard (not paused, not at 0): only then is there anything to dip.</param>
    public AlertSounds(Func<Config> cfg, Func<bool> playing, Func<bool> heard, Ducker ducker)
    { this.cfg = cfg; this.playing = playing; this.heard = heard; this.ducker = ducker; }

    /// <summary>The island plays no sound at all now (a game is in front with the strip): no chime, no ringtone.</summary>
    public Func<bool> Silenced;

    internal Action<double> Expect = Sounds.Expect;
    /// <summary>A notice may answer what's being done any moment: the output wakes for it, if it would be heard.</summary>
    public void Near()
    {
        var c = cfg();
        if (c.Sounds && c.NoticeSound && App.SoundVolumeOf(c) > 0 && Silenced?.Invoke() != true) Expect(6);
    }

    internal Func<string, string, double> Over = Sounds.Over;

    /// <summary>Returns how long the sound is heard for, from now: 0 when it isn't played.</summary>
    public double On(Alert a)
    {
        var c = cfg();
        if (!App.SoundAllowed(c, a)) return 0;
        if (Silenced?.Invoke() == true) { Log.D("sound", $"{a.Sound} not played: a game is in front"); return 0; }
        // media that says it's playing but makes no sound (Spotify left "playing" at 0%, or paused without telling
        // Windows) isn't playing for this: the chime keeps its own volume, and there's nothing to dip
        bool media = playing() && heard();
        float v = App.SoundVolumeOf(c) * App.WhilePlayingScale(c, a.Sound, media);
        if (v <= 0) return 0;   // muted while media plays: nothing to make room for either
        string kind = a.Sound, tone = App.ToneFor(c, kind);
        // the media dips first, then the sound plays into the room it made
        double wait = ducker != null && App.DuckFor(c, media) ? ducker.Duck(Length(kind, tone), Sounds.Loops(kind) ? a : null) : 0;
        double over = wait + Over(kind, tone);
        Ui.Cancel(ref pending); pendingFor = null;
        if (wait < 0.005) Play(kind, v, tone);
        else { pendingFor = a; pending = Ui.After(wait, () => { pending = 0; pendingFor = null; Play(kind, v, tone); }); }
        return over;
    }

    /// <summary>Whatever is playing or about to, a chime or a ringtone.</summary>
    public void Quiet()
    {
        Ui.Cancel(ref pending);
        if (pendingFor != null) { ducker?.Release(pendingFor); pendingFor = null; }
        Stop();
    }

    public void Off(Alert a)
    {
        if (pendingFor == a) { Ui.Cancel(ref pending); pendingFor = null; }   // gone before its sound started
        if (a.Sound != null && Sounds.Loops(a.Sound)) Stop();
        ducker?.Release(a);
    }
}
