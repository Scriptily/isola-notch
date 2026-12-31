using Isola.Services;
using Isola.Services.Voice;

namespace Isola.App;

/// <summary>
/// Reads notifications out as they come on the island (Settings -> Notifications -> Announce notifications). The
/// chime first, then the voice, which is being made while the chime plays: on most PCs there's no wait to hear. One
/// at a time, short, never put the same way twice running, and only when it's fine to talk: not in a call, on a locked PC or, unless asked for, over a game.
/// Calls, timers, reminders and the like speak up too, a ringing one quieter under the voice, and none is lost among
/// "3 more notifications". A notification dismissed takes its voice along; one that only ran out of time is finished.
/// </summary>
internal sealed class Announcer
{
    sealed class Talk
    {
        public string Key; public VoiceInfo Voice; public string Text; public bool Own;
        public string App; public int Count = 1; public double Asked; public List<string> Keys = new();   // several told as one
        public int Id; public double From, Ends; public bool Over, Started, Fading;
        public readonly Queue<short[]> Pieces = new();
        public double Gain, Most = double.MaxValue; public long Timer;
    }

    readonly Func<Config> cfg;
    readonly Func<VoiceInfo, bool> has;
    readonly ISpeaker speaker;
    readonly Func<bool> media;
    readonly Ducker ducker;
    /// <summary>A game has the PC; someone's in a call; the PC is locked; what's heard is heard in headphones.</summary>
    public Func<bool> InGame = () => false, InCall = () => false, Locked = () => false, Headphones = () => false;
    /// <summary>48 kHz mono samples, their volume, and frames of silence for the output to wake on.</summary>
    internal Action<short[], float, int> Out = SoundOut.Speak;
    internal Action Hush = SoundOut.Hush;
    internal Func<double> Waking = Sounds.Waking;

    Talk now; readonly List<Talk> next = new();
    /// <summary>The breath between a chime and the voice, and between one notification and the next.</summary>
    internal const double AfterChime = 0.1, Between = 0.45;
    /// <summary>How long a call or a timer rings, at most, before the voice says what it is.</summary>
    internal const double RingFirst = 2;
    /// <summary>A voice this late (a PC busy with something else) isn't about what's on screen any more.</summary>
    internal const double TooLate = 12;

    /// <param name="has">A voice is downloaded.</param>
    /// <param name="media">Media is playing and heard.</param>
    public Announcer(Func<Config> cfg, Func<VoiceInfo, bool> has, ISpeaker speaker, Func<bool> media, Ducker ducker)
    { this.cfg = cfg; this.has = has; this.speaker = speaker; this.media = media; this.ducker = ducker; }

    public bool Speaking => now != null;
    List<VoiceInfo> Ready => Voices.Picked(cfg().AnnounceVoices).Where(has).ToList();

    /// <summary>Which way of putting it comes next: a different one each time, and not the same first one at every start.</summary>
    internal int Turns = Random.Shared.Next(1000);
    /// <summary>The same sender within this long is "another message", not the whole introduction once more.</summary>
    internal const double SoonAfter = 90;
    (string app, string title, double at) last;

    float Volume() => App.VoiceVolumeOf(cfg()) * App.WhilePlayingScale(cfg(), Sounds.Notification, media());

    bool Free() => cfg() is { Announce: true, Notifications: true } c && !Locked() && !InCall() && (c.AnnounceInGames || !InGame()) && (!c.AnnounceOnlyHeadphones || Headphones()) && Volume() > 0;

    /// <summary>This notice will be read out (one the app itself wanted silent has no sound, and isn't).</summary>
    public bool Takes(Alert a) => a is { Quiet: false, Announced: false, Sound: not null } && (a.Spoken != null || a.Key == "notif:summary" ? a.Sound == Sounds.Notification && (a.Spoken != null || a.FoldedAloud.Count > 0) : a.Says != null && cfg().AnnounceMore)
        && Free() && Ready.Count > 0;

    /// <summary>This notification is being read out, or waits for its turn to be.</summary>
    public bool Reads(string key) => !string.IsNullOrEmpty(key) && (now is { Fading: false } && now.Keys.Contains(key) || next.Any(t => t.Key == key));

    /// <summary>A notification is on its way: the voice gets ready while Windows hands it over.</summary>
    public void Near()
    {
        if (!Free() || Ready is not { Count: > 0 } v) return;
        Sounds.Expect(6);
        if (now == null) speaker.Make(v[0].Language, "", "", null, null);
    }

    /// <summary>A notice came on screen. <paramref name="play"/> plays its own sound and says how long that goes on.</summary>
    public void On(Alert a, Func<Alert, double> play)
    {
        // one that comes while the voice is still on the last waits its turn, without a chime over the words
        bool rings = a.Sound != null && Sounds.Loops(a.Sound), takes = Takes(a);
        double chime = Speaking && !rings && (a.Sound == Sounds.Notification || takes) && Free() ? 0 : play(a);
        if (rings)
        {
            // what it was saying can wait; who's calling can't. A reminder is still said after, from its start
            var after = next.Where(t => t.Own).ToList();
            if (now is { Own: true, Fading: false } cut) after.Insert(0, new Talk { Key = cut.Key, Keys = cut.Keys, Own = true, App = cut.App, Voice = cut.Voice, Text = cut.Text, Asked = cut.Asked });
            Quiet("something rings");
            if (takes) next.AddRange(after);
        }
        if (!takes) return;
        next.RemoveAll(t => t.Key == a.Key && a.Key != "");
        a.Announced = true;
        // something that rings is let ring first (once through, or so), then goes on under the voice
        if (rings) chime = Math.Min(chime, RingFirst);
        var talk = new Talk { Key = a.Key, Asked = Ui.Clock.Now, From = Ui.Clock.Now + chime + (chime > 0 ? AfterChime : 0) };
        if (Hearing != null) talk.From = Math.Max(talk.From, heardUntil + Between);   // a voice is being tried in Settings
        if (a.Says is { Kind: not "plain" } own)
        {
            talk.Own = true; talk.App = own.App;
            (talk.Voice, talk.Text) = Wording.Own(own, cfg().AnnounceRead, Ready, Turns++);
        }
        else if (a.Spoken is { } said)
        {
            bool again = last.app == said.App && last.title == said.Title && Ui.Clock.Now - last.at < SoonAfter;
            last = (said.App, said.Title, Ui.Clock.Now);
            talk.App = said.App; (talk.Voice, talk.Text) = Wording.Of(said.App, said.Title, said.Body, cfg().AnnounceRead, Ready, Turns++, again, a.Says != null);
        }
        else
        {
            // the island's own "3 more notifications": one that isn't shown each can't be read each either
            // (of the apps that are read out: one that's to be shown only isn't counted out loud either)
            talk.App = a.FoldedAloud.Distinct().Count() == 1 && a.FoldedAloud[0].Length > 0 ? a.FoldedAloud[0] : null; talk.Count = a.FoldedAloud.Count;
            (talk.Voice, talk.Text) = Wording.Many(talk.Count, talk.App, Ready);
        }
        talk.Keys.Add(a.Key);
        if (now != null) next.Insert(rings ? 0 : next.Count, talk); else Begin(talk);
    }

    /// <summary>
    /// Whose turn it is. The island shows notifications that come back to back for three seconds each, and saying one
    /// takes longer: read in turn, the voice would fall further behind with every one, on about something long gone.
    /// So several that came while it was speaking are told in one line, and it's caught up.
    /// </summary>
    Talk Turn()
    {
        // a reminder or a call says what it is, in its own turn: "3 more notifications" would hide it
        if (next.FirstOrDefault(n => n.Own) is { } own) { next.Remove(own); return own; }
        if (next.Count == 1 && Ui.Clock.Now - next[0].Asked > TooLate) next.Clear();
        if (next.Count == 0) return null;
        var t = next[0];
        if (next.Count > 1)
        {
            var ready = Ready;
            if (ready.Count == 0) { next.Clear(); return null; }
            string app = next.All(n => n.App == t.App) ? t.App : null; int count = next.Sum(n => n.Count);
            var (voice, text) = Wording.Many(count, app, ready);
            t = new Talk { Key = next[^1].Key, Voice = voice, Text = text, App = app, Count = count, Asked = t.Asked, From = 0, Keys = next.SelectMany(n => n.Keys).ToList() };
        }
        next.Clear();
        return t;
    }

    void Begin(Talk t)
    {
        now = t;
        double asked = Ui.Clock.Now;
        t.Id = speaker.Make(t.Voice.Language, t.Voice.Key, t.Text, pcm =>
        {
            if (now != t || t.Fading) return;
            if (!t.Started && t.Pieces.Count == 0) Log.D("voice", $"first sound after {Ui.Clock.Now - asked:0.00} s ({t.Voice.Key}, {t.Text.Length} letters)");
            t.Pieces.Enqueue(pcm); Pump(t);
        }, well => { if (now != t) return; t.Over = true; Pump(t); });
        Ui.Cancel(ref t.Timer);
        if (now == t && !t.Over && !t.Started) t.Timer = Ui.After(Math.Max(0, t.From - Ui.Clock.Now) + TooLate, () => { t.Timer = 0; Log.I("voice", "the voice took too long; left out"); Drop(t); speaker.Stuck(); });
    }

    /// <summary>
    /// While it's heard: the headphones may come off (Windows goes on with the speakers, for the whole room), a call
    /// be joined, a game come up or the sounds be muted. The rest isn't said then.
    /// </summary>
    void Watch(Talk t) => Ui.After(0.2, () => { if (now != t || t.Fading) return; if (Free()) Watch(t); else Quiet("it isn't the time any more"); });

    void Pump(Talk t)
    {
        double at = Ui.Clock.Now;
        if (t.Pieces.Count > 0 && !t.Started && at < t.From - 0.005) { Wake(t, t.From - at); return; }
        if (t.Pieces.Count > 0)
        {
            // asked again right before it speaks: a call may have begun, or the PC been locked, during the chime
            bool free = t.Started || Ui.Timed("whether it may speak", Free);
            if (!free) { Drop(t); return; }
            double wait = 0;
            if (!t.Started)
            {
                t.Started = true; Watch(t);
                if (ducker != null && App.DuckFor(cfg(), media())) wait = Ui.Timed("turning the media down", () => ducker.Duck(1, t));
                var first = Array.ConvertAll(t.Pieces.Peek(), s => s / 32768f);
                t.Gain = VoiceSamples.Gain(first);
                t.Most = 0.98 / Math.Max(0.001, first.Max(Math.Abs));   // turned all the way up, it still never clips
            }
            double lead = Math.Max(wait, Ui.Timed("whether the output is awake", Waking));
            while (t.Pieces.TryDequeue(out var pcm))
            {
                Out(Twice(pcm), (float)Math.Min(Volume() * t.Gain, t.Most), (int)(lead * Sounds.Rate));
                t.Ends = Math.Max(t.Ends, at + lead) + pcm.Length / (double)Speaker.Rate;
            }
            Sounds.Heard(t.Ends);
        }
        if (!t.Over) { if (t.Started) Wake(t, Math.Max(0, t.Ends - at) + TooLate); return; }
        if (t.Started && at < t.Ends - 0.005) { Wake(t, t.Ends - at); return; }
        Done(t, Between);
    }

    void Wake(Talk t, double seconds) { Ui.Cancel(ref t.Timer); t.Timer = Ui.After(seconds, () => { t.Timer = 0; if (now == t) { if (t.Started && !t.Over && Ui.Clock.Now >= t.Ends + TooLate - 0.01) { Drop(t); speaker.Stuck(); } else Pump(t); } }); }

    /// <summary>Not said after all: canceled if it's still being made, faded out if it's being heard.</summary>
    void Drop(Talk t)
    {
        if (t.Fading) return;
        t.Fading = true; t.Pieces.Clear();
        speaker.Cancel(t.Id);
        if (t.Started) Hush();
        Done(t, t.Started ? SoundOut.Mixer.HushFade + Between : 0);
    }

    void Done(Talk t, double pause)
    {
        Ui.Cancel(ref t.Timer);
        ducker?.Release(t);
        if (now != t) return;
        if (next.Count == 0 && pause <= Between) { now = null; return; }
        // still the one speaking until the pause is over, so the next doesn't start into it
        t.Over = true; t.Fading = true; t.Pieces.Clear();
        t.Timer = Ui.After(pause, () =>
        {
            t.Timer = 0;
            if (now != t) return;
            now = null;
            if (!Free()) next.Clear(); else if (Turn() is { } n) Begin(n);
        });
    }

    /// <summary>Its notification was dismissed, clicked or cleared: nobody needs to hear the rest.</summary>
    public void Dismissed(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        next.RemoveAll(t => t.Key == key);
        if (now != null && now.Keys.Contains(key)) Drop(now);
    }

    /// <summary>Everything stops: a call rings, the PC was locked, the setting was turned off.</summary>
    public void Quiet(string why)
    {
        next.Clear();
        if (now == null || now.Fading) return;
        Log.D("voice", "stopped: " + why);
        Drop(now);
    }

    string heard; double heardUntil;
    /// <summary>The voice saying hello in Settings right now, or null.</summary>
    public string Hearing => Ui.Clock.Now < heardUntil ? heard : null;

    /// <summary>Settings: a voice saying hello, from the samples Isola comes with. Another one takes its place.</summary>
    public void Hear(string key)
    {
        Quiet("a voice is tried");
        if (VoiceSamples.Of(key) is not { } pcm) return;
        Hush();
        double wake = Waking();
        Out(Twice(pcm), Math.Max(0.05f, App.VoiceVolumeOf(cfg())), (int)(wake * Sounds.Rate));
        heard = key; heardUntil = Ui.Clock.Now + wake + pcm.Length / (double)Speaker.Rate;
        Sounds.Heard(Ui.Clock.Now + wake + pcm.Length / (double)Speaker.Rate);
    }

    /// <summary>24 kHz to the island's 48: the samples between are worked out with a filter, so nothing above the voice's own range is added.</summary>
    internal static short[] Twice(short[] x)
    {
        var o = new short[x.Length * 2];
        for (int i = 0; i < x.Length; i++)
        {
            o[i * 2] = x[i];
            double s = 0;
            for (int k = 0; k < half.Length; k++) s += half[k] * (At(i - k) + At(i + 1 + k));
            o[i * 2 + 1] = (short)Math.Clamp(s, short.MinValue, short.MaxValue);
        }
        return o;
        int At(int i) => i >= 0 && i < x.Length ? x[i] : 0;
    }
    static readonly double[] half = MakeHalf(12);
    static double[] MakeHalf(int n)
    {
        var h = new double[n];
        for (int k = 0; k < n; k++) { double t = k + 0.5; h[k] = Math.Sin(Math.PI * t) / (Math.PI * t) * (0.5 + 0.5 * Math.Cos(Math.PI * t / n)); }
        double sum = h.Sum() * 2;
        for (int k = 0; k < n; k++) h[k] /= sum;
        return h;
    }
}
