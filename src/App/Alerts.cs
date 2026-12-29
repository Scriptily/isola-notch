using Vortice.Mathematics;
using Isola.Render;
using Isola.Services;

namespace Isola.App;

/// <summary>
/// Every kind of popup the island shows, built in one place: the real events
/// and Settings -> Sounds -> Preview popups both come here, so what the
/// preview shows is what the events will show.
/// </summary>
public static class Alerts
{
    public static Alert BluetoothRadio(bool on) => new()
    {
        Key = "btradio", Kind = "bluetooth", Title = on ? "Bluetooth On" : "Bluetooth Off", Subtitle = on ? "Devices can reconnect" : "Wireless devices disconnected",
        Glyph = Glyph.Bluetooth, Accent = on ? Col.Hex(0x0a84ff) : Col.Gray(0.45f), Seconds = 2.5, Sound = on ? Sounds.Connect : Sounds.Disconnect,
    };

    public static Alert Battery(string e, int percent) => e switch
    {
        "plugged" => new() { Key = "battery", Kind = "battery", Feel = Isola.Island.Feeling.Happy, Title = "Charging", Subtitle = $"{percent}%", Glyph = Glyph.Charging, Accent = Col.Hex(0x34c759), Seconds = 2.8, Sound = Sounds.Charge, Batteries = { ("", percent, true) } },
        "unplugged" => new() { Key = "battery", Kind = "battery", Title = "On battery", Subtitle = $"{percent}% remaining", Glyph = Glyph.Battery, Accent = Col.Gray(0.5f), Sound = Sounds.Notice, Seconds = 2.5, Batteries = { ("", percent, false) } },
        "low" => new() { Key = "battery", Kind = "battery", Feel = Isola.Island.Feeling.Sad, Title = "Low battery", Subtitle = $"{percent}% remaining · plug in soon", Glyph = Glyph.Battery, Accent = Col.Hex(0xff453a), Seconds = 6, Priority = 1, Sound = Sounds.Low, Says = new("battery", "", percent), Batteries = { ("", percent, false) } },
        _ => new() { Key = "battery", Kind = "battery", Feel = Isola.Island.Feeling.Happy, Title = "Fully charged", Subtitle = "100%", Glyph = Glyph.Battery, Accent = Col.Hex(0x34c759), Sound = Sounds.Notice, Seconds = 3, Batteries = { ("", 100, false) } },
    };

    /// <summary>A Bluetooth device connecting or going; AirPods get their three battery rings.</summary>
    public static Alert Device(string id, string name, char glyph, bool connected, int battery, AirPodsState pods)
    {
        var a = new Alert
        {
            Key = "bt:" + id, Kind = "bluetooth", Title = name, Subtitle = connected ? "Connected" : "Disconnected",
            Glyph = glyph, Accent = connected ? Col.Hex(0x0a84ff) : Col.Gray(0.45f), Seconds = connected ? 3.5 : 2.5,
            Feel = connected ? Isola.Island.Feeling.Happy : null, Sound = connected ? Sounds.Connect : Sounds.Disconnect,
        };
        if (connected && pods != null) AddPods(a, pods);
        else if (connected && battery >= 0) a.Batteries.Add(("", battery, false));
        return a;
    }

    static void AddPods(Alert a, AirPodsState s)
    {
        if (s.Left < 0 && s.Right < 0) return;
        a.Batteries.Add(("L", s.Left, s.LeftCharging));
        a.Batteries.Add(("R", s.Right, s.RightCharging));
        if (s.Case >= 0) a.Batteries.Add(("Case", s.Case, s.CaseCharging));
        a.Glyph = Glyph.Headphones;
    }

    /// <summary>
    /// A caller's initials for their picture: "Sam Moore" is SM, "Mom" is M, "Dr. Ana Lee" is AL; null for a
    /// number or nothing (the phone glyph then).
    /// </summary>
    public static string Initials(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var words = name.Split(new[] { ' ', '-', '_', '.', ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => char.IsLetter(w[0]) && !(w.Length <= 3 && name.Contains(w + ".") && w is "Dr" or "Mr" or "Mrs" or "Ms" or "Mx"))
            .ToList();
        if (words.Count == 0) return null;
        string first = char.ToUpperInvariant(words[0][0]).ToString();
        return words.Count == 1 ? first : first + char.ToUpperInvariant(words[^1][0]);
    }

    /// <summary>
    /// What stands in for a missing picture: a caller's or a texter's initials, a relayed app's first letter; null
    /// for the glyph (a number calling, an app with nothing better).
    /// </summary>
    public static string Monogram(Alert a)
    {
        if (a == null || a.Image != null) return null;
        if (a.Kind == "call" || a.Message) return Initials(a.Title);
        if (a.Kind == "notification" && a.Subtitle.EndsWith(" · Phone Link")) return Initials(a.Subtitle[..^" · Phone Link".Length]) is { } ap ? ap[..1] : null;
        return null;
    }

    /// <summary>
    /// A text from the phone. Phone Link sends texts as its own notifications, so its logo stood in for them: it's
    /// shown as Messages, with the sender's initials (a message glyph on green for a number).
    /// </summary>
    public static Alert Text(string id, string sender, string body, double seconds) => new()
    {
        Key = "notif:" + id, Kind = "notification", Message = true, Title = Cap(sender, 160), Subtitle = "Messages · Phone Link", Detail = Cap(body, 400),
        Sound = Sounds.Notification, Glyph = Glyph.Message, Accent = Col.Hex(0x34c759), Seconds = seconds,
    };

    /// <summary>An app started or stopped using the camera or the microphone: brief and silent (it can be often).</summary>
    public static Alert DeviceUse(string device, string app, bool on) => new()
    {
        Key = "device:" + device + ":" + app, Kind = "privacy", Title = app,
        Subtitle = (on ? "Using the " : "Stopped using the ") + device,
        Glyph = device == "camera" ? '\uE722' : '\uE720',
        // the colors of the phone's own indicators: green for the camera, orange for the microphone
        Accent = !on ? Col.Hex(0x8e8e93) : device == "camera" ? Col.Hex(0x34c759) : Col.Hex(0xff9f0a),
        Seconds = on ? 2.5 : 1.8,
    };

    public static Alert Call(string id, string caller, byte[] icon, Action decline, Action answer, Action open) => new()
    {
        Key = "call:" + id, Kind = "call", Title = caller, Subtitle = "Incoming call · Phone Link", Glyph = Glyph.Phone, Image = icon,
        // outranks the timer; gives up after 75 s even if the call's end is never seen
        Accent = Col.Hex(0x34c759), Priority = 3, Sticky = true, MaxSeconds = 75, Seconds = 30, Sound = Sounds.Call, Says = new("call", caller),
        Actions =
        {
            new AlertAction { Label = "Decline", Glyph = Glyph.PhoneEnd, Tint = Col.Hex(0xff453a), Run = decline },
            new AlertAction { Label = "Answer", Glyph = Glyph.Phone, Tint = Col.Hex(0x34c759), Run = answer },
        },
    };

    // A notification can carry pages of text; the popup shows two lines at most,
    // and laying out the rest every frame is wasted work.
    internal static string Cap(string s, int max) => string.IsNullOrEmpty(s) ? s ?? "" : s.Length <= max ? s : Cut(s, max).TrimEnd() + "…";
    /// <summary>The first <paramref name="max"/> characters, never half of an emoji (which shows as a broken box).</summary>
    internal static string Cut(string s, int max) => s.Length <= max ? s : s[..(max > 0 && char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)];

    /// <summary>A notice's lines where there's room for one: "Quarterly plan · Hi all", and tabs and runs of spaces as
    /// one space. After a line that ends in its own punctuation, only a space.</summary>
    public static string OneLine(string s)
    {
        if (string.IsNullOrEmpty(s)) return s ?? "";
        var sb = new System.Text.StringBuilder(s.Length);
        for (int i = 0; i < s.Length;)
        {
            if (!char.IsWhiteSpace(s[i])) { sb.Append(s[i++]); continue; }
            bool line = false;
            for (; i < s.Length && char.IsWhiteSpace(s[i]); i++) line |= s[i] is '\n' or '\r';
            if (sb.Length == 0 || i == s.Length) continue;   // none at the ends
            sb.Append(line && !char.IsPunctuation(sb[^1]) ? " · " : " ");
        }
        return sb.ToString();
    }

    public static Alert Notification(string id, string app, string title, string body, byte[] icon, double seconds) => new()
    {
        Key = "notif:" + id, Kind = "notification", Title = Cap(title, 160), Subtitle = Cap(app, 80), Detail = Cap(body, 400), Image = icon, Sound = Sounds.Notification,
        Glyph = Glyph.Bell, Accent = Col.Hex(0x0a84ff), Seconds = seconds,
    };

    /// <summary>
    /// What a Windows notification carries beyond its text, onto its notice: the sender's picture in place of the
    /// app's icon (round when the app asked), the attribution line, a progress bar, its sound (or none), how long it
    /// stays (long ones 25 s; reminders and alarms until dealt with, as Windows keeps them), and its buttons (green or
    /// red where the app styled them). A reply box comes with its Send beside it when the app can take the text
    /// (<paramref name="canReply"/>: it registered a handler); when it can't (Phone Link's texts, which Windows
    /// delivers only from its own notification), the notice offers Reply instead, opening the conversation.
    /// </summary>
    internal static void FromToast(Alert a, ToastInfo t, byte[] avatar, bool canReply, Action<ToastButton> press, Action<ToastButton, string> reply)
    {
        if (t == null) return;
        if (avatar != null) { a.Image = avatar; a.ImageRound = t.LogoCircle; }
        if (t.Attribution.Length > 0) a.Subtitle = Cap(a.Subtitle.Length > 0 ? a.Subtitle + " · " + t.Attribution : t.Attribution, 80);
        if (t.Progress is double pv) { a.Progress = (float)pv; a.ProgressStatus = t.ProgressStatus; }
        if (t.Silent) a.Sound = null;
        if (t.Long) a.Seconds = Math.Max(a.Seconds, 25);
        if (t.Scenario is "reminder" or "alarm") { a.Sticky = true; a.MaxSeconds = 600; }
        var box = t.Inputs.FirstOrDefault(i => i.Type == "text");
        var send = box == null ? null : t.Buttons.FirstOrDefault(b => b.InputId == box.Id);
        if (box != null && canReply)
            a.Reply = new ReplySpec
            {
                Placeholder = box.Placeholder.Length > 0 ? box.Placeholder : box.Title.Length > 0 ? box.Title : "Type a reply",
                SendLabel = send?.Label ?? "Send",
                Send = typed => reply(send, typed),
            };
        foreach (var b in t.Buttons)
        {
            if (a.Actions.Count >= MaxToastButtons) break;
            if (box != null && b.InputId == box.Id) continue;   // its Send sits beside the box (or, without one, Reply stands in)
            var tint = b.Style.Equals("Success", StringComparison.OrdinalIgnoreCase) ? Col.Hex(0x34c759)
                     : b.Style.Equals("Critical", StringComparison.OrdinalIgnoreCase) ? Col.Hex(0xff453a) : Col.Hex(0x0a84ff);
            a.Actions.Add(new AlertAction { Label = b.Label, Run = () => press(b), Tint = tint, Primary = b.Style.Length > 0 });
        }
        if (box != null && !canReply) a.Actions.Insert(0, new AlertAction { Label = "Reply", Glyph = Glyph.Message, Run = () => press(null), Tint = Col.Hex(0x0a84ff) });
        a.ButtonRow = a.Actions.Count > 0;
    }

    /// <summary>A notification with its own buttons in a row under its text (the preview's sample).</summary>
    internal static Alert WithButtons(Alert a, params string[] labels)
    {
        foreach (var l in labels) a.Actions.Add(new AlertAction { Label = l, Tint = Col.Hex(0x0a84ff) });
        a.ButtonRow = true;
        return a;
    }

    /// <summary>A notification with a box to type a reply in (the preview's sample).</summary>
    internal static Alert WithReply(Alert a) { a.Reply = new ReplySpec { Placeholder = "Type a reply", Send = _ => { } }; return a; }

    /// <summary>A notification with a progress bar (the preview's sample).</summary>
    internal static Alert WithProgress(Alert a, float progress, string status) { a.Progress = progress; a.ProgressStatus = status; return a; }

    /// <summary>The most of a notification's own buttons shown: Windows allows five, and the notice lays them in up to two rows.</summary>
    internal const int MaxToastButtons = 5;

    /// <summary>How long a notification with a one-time code stays, to read or copy it.</summary>
    internal const double CodeSeconds = 20;

    /// <summary>
    /// Adds a Copy button to a notification that carries a one-time code (as
    /// Windows' own banners do), and keeps it on screen long enough to use.
    /// With message previews off, the code isn't shown, only offered.
    /// </summary>
    public static Alert OfferCode(Alert a, string code, bool previews, Action<string> copy)
    {
        if (a == null || string.IsNullOrEmpty(code)) return a;
        a.Seconds = Math.Max(a.Seconds, CodeSeconds);
        a.Next = true; a.AtLeast = 8;   // with a queue of others it was gone after three seconds, before it could be read
        if (!previews) a.Detail = "A one-time code is ready to copy";
        a.Actions.Add(new AlertAction { Label = "Copy code", Glyph = Glyph.Copy, Tint = Col.Hex(0x0a84ff), Primary = true, Run = () => copy(code) });
        return a;
    }

    /// <summary>A download or conversion finished: open it, or show it in its folder.</summary>
    public static Alert DownloadDone(DownloadJob job, Action open, Action reveal) => new()
    {
        Key = "download:" + job.Id, Kind = "download", ListedOn = job.IsConversion ? "convert" : "downloads", Feel = Isola.Island.Feeling.Happy,
        Title = !job.IsConversion ? "Downloaded" : job.Format == "small" ? "Compressed" : job.Format == "zip" ? "Zipped" : "Converted",
        // the file's name already says what it is; on the shelf, say where it went; compressed, by how much
        Subtitle = job.More > 0 ? $"{job.Label} and {job.More} more" : job.ToShelf ? job.Label : Path.GetFileName(job.Output),
        Detail = string.Join(" · ", new[] { Services.Downloads.Saved(job), job.ToShelf ? "On your shelf" : null }.Where(x => x != null)),
        Glyph = Glyph.Download, Accent = Col.Hex(0x34c759), Seconds = 6, Sound = Services.Sounds.Notification,
        Opens = open,   // as a screenshot's notice does
        Actions =
        {
            new AlertAction { Label = "Open", Glyph = Glyph.Play, Tint = Col.Hex(0x0a84ff), Primary = true, Run = open },
            new AlertAction { Label = "Show in folder", Glyph = Glyph.Folder, Run = reveal },
        },
    };

    static string Names(List<DownloadJob> jobs) => string.Join(", ", jobs.Take(jobs.Count > 3 ? 2 : 3).Select(j => j.Label)) + (jobs.Count > 3 ? $" and {jobs.Count - 2} more" : "");

    /// <summary>Several started together are through: how many worked, and what to do about the rest. One notice, not one each.</summary>
    public static Alert BatchDone(IReadOnlyList<DownloadJob> jobs, Action reveal, Action retry)
    {
        var done = jobs.Where(j => j.State == "done").ToList(); var failed = jobs.Where(j => j.State == "failed").ToList();
        bool conv = jobs[0].IsConversion, small = jobs[0].Format == "small";
        string did = conv ? small ? "compressed" : "converted" : "downloaded", make = conv ? small ? "compress" : "convert" : "download";
        string Files(int n) => n == 1 ? "1 file" : $"{n} files";
        long before = done.Sum(j => j.SourceBytes), after = done.Sum(j => j.OutputBytes);
        string saved = conv && small && before > 0 && after < before * 0.9 ? $"{(1 - (double)after / before) * 100:0}% smaller in all" : null;
        var a = new Alert
        {
            Key = "download:" + jobs[0].Batch, Kind = "download", ListedOn = conv ? "convert" : "downloads", Feel = done.Count > 0 ? Isola.Island.Feeling.Happy : Isola.Island.Feeling.Crying,
            Title = done.Count == 0 ? $"Couldn't {make} {Files(failed.Count)}" : $"{Files(done.Count)} {did}",
            Subtitle = done.Count == 0 ? failed[0].Error : failed.Count > 0 ? $"{failed.Count} couldn't be: {failed[0].Error}"
                : saved ?? (done.Any(j => j.ToShelf) ? "On your shelf" : Names(done)),
            Glyph = failed.Count > 0 ? Glyph.Warning : Glyph.Download, Accent = failed.Count > 0 ? Col.Hex(0xff9f0a) : Col.Hex(0x34c759), Seconds = failed.Count > 0 ? 8 : 6, Sound = Services.Sounds.Notification,
            Opens = done.Count > 0 ? reveal : null,
        };
        if (failed.Count > 0) a.Actions.Add(new AlertAction { Label = failed.Count == 1 ? "Try it again" : "Try those again", Glyph = Glyph.Refresh, Tint = Col.Hex(0x0a84ff), Primary = true, Run = retry });
        if (done.Count > 0) a.Actions.Add(new AlertAction { Label = "Show in folder", Glyph = Glyph.Folder, Tint = Col.Hex(0x0a84ff), Primary = failed.Count == 0, Run = reveal });
        return a;
    }

    /// <summary>It didn't work: why, in words, and a way to try again.</summary>
    public static Alert DownloadFailed(DownloadJob job, Action retry) => new()
    {
        Key = "download:" + job.Id, Kind = "download", ListedOn = job.IsConversion ? "convert" : "downloads", Feel = Isola.Island.Feeling.Crying, Title = !job.IsConversion ? "Couldn't download it" : job.Format == "small" ? "Couldn't compress it" : job.Format == "zip" ? "Couldn't make the ZIP" : "Couldn't convert it",
        Subtitle = job.Error, Detail = job.Label,
        Glyph = Glyph.Warning, Accent = Col.Hex(0xff9f0a), Seconds = 8,
        Actions = { new AlertAction { Label = "Try again", Glyph = Glyph.Refresh, Tint = Col.Hex(0x0a84ff), Primary = true, Run = retry } },
    };

    /// <summary>The Store version started next to a GitHub install: bring its settings over and remove it.</summary>
    public static Alert GitHubCopy(Action bringOver)
    {
        var a = new Alert
        {
            Key = "github-copy", Kind = "info", Title = "The GitHub version is installed too",
            Subtitle = "Bring its settings over and remove it", Glyph = Glyph.Download, Accent = Col.Hex(0x0a84ff),
            Seconds = 14,
        };
        a.Actions.Add(new AlertAction { Label = "Bring over", Run = bringOver, Tint = Col.Hex(0x0a84ff), Primary = true });
        a.Actions.Add(new AlertAction { Label = "Not now", Run = () => { }, Tint = Col.Hex(0x0a84ff) });
        a.ButtonRow = true;
        return a;
    }

    /// <summary>The mute key with no microphone to mute.</summary>
    public static Alert NoMicrophone() => new()
    {
        Key = "mic", Kind = "info", Title = "No microphone", Subtitle = "There's nothing to mute", Glyph = Glyph.MicOff,
        Accent = Col.Hex(0xff453a), Seconds = 2.5,
    };

    /// <summary>The window switcher kept failing, so Alt+Tab went back to Windows.</summary>
    public static Alert SwitcherOff() => new()
    {
        Key = "switcher-off", Next = true, Kind = "error", Title = "Alt+Tab is Windows' again", Subtitle = "Isola's window switcher stopped working", Glyph = Glyph.Warning,
        Accent = Col.Hex(0xff9f0a), Seconds = 8, Sound = Sounds.Notice,
    };

    /// <summary>The app didn't take a reply typed on the island; it opens, and the words are on the clipboard.</summary>
    public static Alert ReplyNotSent(string app) => new()
    {
        Key = "reply-failed", Next = true, Kind = "error", Feel = Isola.Island.Feeling.Sad, Title = "Reply not sent", Subtitle = $"It's copied: paste it in {app}", Glyph = Glyph.Warning,
        Accent = Col.Hex(0xff9f0a), Priority = 1, Seconds = 8, Sound = Sounds.Notice,
    };

    /// <summary>The moment after copying: a check, briefly.</summary>
    public static Alert Copied() => new()
    {
        Key = "copied", Next = true, Kind = "copied", Title = "Code copied", Subtitle = "Paste it where it's asked for",
        Glyph = Glyph.Check, Accent = Col.Hex(0x34c759), Seconds = 1.8,
    };

    public static Alert Display(string name, string detail, bool connected) => new()
    {
        Key = "display:" + name, Kind = "display", Title = name, Subtitle = connected ? $"Connected · {detail}" : "Disconnected",
        Glyph = Glyph.Display, Accent = connected ? Col.Hex(0x5e5ce6) : Col.Gray(0.45f), Sound = Sounds.Notice, Seconds = 3.5,
    };

    /// <summary>
    /// Windows names a Bluetooth output "{endpoint} ({device})", and AirPods'
    /// device is their Find My record: "AirPods Pro 2 (AirPods Pro 2 - Find My)".
    /// The suffix goes, and so does a parenthesis that only repeats the name.
    /// </summary>
    internal static string OutputName(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        name = name.Replace(" - Find My", "", StringComparison.OrdinalIgnoreCase).Trim();
        int open = name.IndexOf(" (", StringComparison.Ordinal);
        if (open > 0 && name.EndsWith(')') && name[(open + 2)..^1].Trim().Equals(name[..open].Trim(), StringComparison.OrdinalIgnoreCase)) name = name[..open].Trim();
        return name;
    }

    public static Alert Output(string name) => new()
    {
        Key = "output", Kind = "audio", Title = OutputName(name), Subtitle = "Sound output", Glyph = Glyph.Volume3, Accent = Col.Hex(0x0a84ff), Sound = Sounds.Notice, Seconds = 2.5,
    };

    public static Alert Track(string title, string artist, byte[] art, Color4 accent) => new()
    {
        Key = "track", Kind = "track", Title = title, Subtitle = artist, Image = art, Glyph = Glyph.Music, Seconds = 3.5, Accent = accent,
    };

    public static Alert Timer(double length, bool whileClosed, Action again, Action stop, Action ended, Action shown = null)
    {
        string what = CountdownTimer.Describe(length) + " timer";
        return new Alert
        {
            Key = "timer", Kind = "timer", Feel = Isola.Island.Feeling.Happy, Glyph = Glyph.Timer, Accent = Col.Hex(0xff9f0a), Priority = 2, Seconds = whileClosed ? 12 : 60,
            Title = whileClosed ? "Timer ended" : "Timer done",
            Subtitle = whileClosed ? what + " ended while the island wasn't running" : what,
            // the alarm plays while the popup is on screen: a call interrupting it
            // silences it, and it rings again when the popup comes back
            Ended = ended, Shown = shown, Suspended = ended,
            Sound = whileClosed ? null : Sounds.Timer, Says = new("timer", "", length % 60 == 0 ? (int)(length / 60) : 0),
            Actions =
            {
                new AlertAction { Label = "Again", Glyph = Glyph.Repeat, Tint = Col.Hex(0xff9f0a), Run = again },
                new AlertAction { Label = "Stop", Glyph = Glyph.Close, Tint = Col.White, Primary = true, Run = stop },
            },
        };
    }

    /// <summary>A reminder that's due: it stays until it's dealt with, as Windows' reminders do.</summary>
    public static Alert Reminder(Note n, DateTime now, bool h24, Action snooze, Action done, Action open = null)
    {
        var due = n.Due ?? now;
        bool late = (now - due).TotalMinutes >= 2;
        string at = due.ToString(h24 ? "HH:mm" : "h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
        return new Alert
        {
            Key = "reminder:" + n.Created.Ticks, Kind = "reminder", Glyph = Glyph.Bell, Accent = Col.Hex(0xff9f0a), Priority = 2,
            Title = n.Text,
            // missed on another day (the PC was off, Isola closed), the time alone would read as today's
            Subtitle = late ? due.Date == now.Date ? $"Missed at {at}" : due.Date == now.Date.AddDays(-1) ? $"Missed yesterday at {at}" : $"Missed {(due.Year == now.Year ? Dates.WithWeekday(due) : Dates.MonthDay(due, year: true))} at {at}" : n.Repeat switch { "daily" => "Every day", "weekdays" => "Every weekday", "weekly" => "Every " + due.ToString("dddd", System.Globalization.CultureInfo.InvariantCulture), _ => "Reminder" },
            Sticky = true, MaxSeconds = 600, Seconds = 30, Sound = Sounds.Notice, Opens = open, Says = new("reminder", n.Text),
            Actions =
            {
                new AlertAction { Label = "In 10 min", Glyph = Glyph.Timer, Tint = Col.White, Run = snooze },
                new AlertAction { Label = "Done", Glyph = Glyph.Check, Tint = Col.Hex(0xff9f0a), Primary = true, Run = done },
            },
        };
    }

    public static readonly Color4 FocusColor = Col.Hex(0xff6b5a), BreakColor = Col.Hex(0x34c759);

    /// <summary>A focus session ended and its break has started.</summary>
    public static Alert FocusDone(int round, double breakLength, Action skip, Action stop) => new()
    {
        Key = "timer", Kind = "timer", Feel = Isola.Island.Feeling.Starry, Glyph = Glyph.Timer, Accent = BreakColor, Priority = 2, Seconds = 10,
        Title = round == 1 ? "1 focus session done" : $"{round} focus sessions done",
        Subtitle = $"Take {CountdownTimer.Describe(breakLength)}" + (CountdownTimer.LongBreakAfter(round) ? ", a longer break" : ""),
        Sound = Sounds.Notice, Says = new("break"),
        Actions =
        {
            new AlertAction { Label = "Skip break", Glyph = Glyph.Next, Tint = FocusColor, Run = skip },
            new AlertAction { Label = "Stop", Glyph = Glyph.Close, Tint = Col.White, Primary = true, Run = stop },
        },
    };

    /// <summary>A focus session ended while Isola wasn't running: its break waits to be started, it may have been taken already.</summary>
    public static Alert FocusMissed(int round, Action rest, Action stop) => new()
    {
        Key = "timer", Kind = "timer", Feel = Isola.Island.Feeling.Starry, Glyph = Glyph.Timer, Accent = BreakColor, Priority = 2, Seconds = 12,
        Title = round == 1 ? "1 focus session done" : $"{round} focus sessions done",
        Subtitle = "It ended while the island wasn't running",
        Actions =
        {
            new AlertAction { Label = "Take a break", Glyph = Glyph.Play, Tint = BreakColor, Primary = true, Run = rest },
            new AlertAction { Label = "Done", Glyph = Glyph.Check, Tint = Col.White, Run = stop },
        },
    };

    /// <summary>A break between focus sessions ended: the next one starts when you say.</summary>
    public static Alert BreakOver(int round, Action next, Action stop) => new()
    {
        Key = "timer", Kind = "timer", Feel = Isola.Island.Feeling.Happy, Glyph = Glyph.Timer, Accent = FocusColor, Priority = 2, Seconds = 30,
        Title = "Break's over",
        Subtitle = $"Ready for session {round + 1}?",
        Sound = Sounds.Notice, Says = new("break-over"),
        Actions =
        {
            new AlertAction { Label = "Focus", Glyph = Glyph.Play, Tint = FocusColor, Primary = true, Run = next },
            new AlertAction { Label = "Done", Glyph = Glyph.Check, Tint = Col.White, Run = stop },
        },
    };

    /// <summary>A first start: notifications come to the island from now on, and Windows' popups are a press away.</summary>
    public static Alert NotificationsHere(Action windowsPopups)
    {
        var a = new Alert
        {
            Key = "intro", Kind = "info", Title = "Notifications show here now", Subtitle = "Windows' popups rest while Isola runs",
            Glyph = Glyph.Bell, Accent = Col.Hex(0x0a84ff), Seconds = 12, Sound = Sounds.Notice, ButtonRow = true,
        };
        a.Actions.Add(new AlertAction { Label = "Use Windows' popups", Run = windowsPopups });
        return a;
    }

    /// <summary>Once, on someone's second day: the weather needs only a city.</summary>
    public static Alert WeatherOffer(Action setCity)
    {
        var a = new Alert
        {
            Key = "intro", Kind = "info", Title = "Want the weather here?", Subtitle = "It only needs your city",
            Glyph = Glyph.Sun, Accent = Col.Hex(0xffcc00), Seconds = 15, Sound = Sounds.Notice, Opens = setCity, ButtonRow = true,
        };
        a.Actions.Add(new AlertAction { Label = "Set my city", Run = setCity, Primary = true });
        return a;
    }

    /// <summary>The island was in someone's way: how to send it off for a moment, with what's turned on.</summary>
    public static Alert InTheWay(bool ctrl, bool shake) => new()
    {
        Key = "aside", Kind = "info", Title = "Is Isola in the way?", Glyph = Glyph.Mouse, Accent = Col.Hex(0x0a84ff), Seconds = 9, Sound = Sounds.Notice,
        Subtitle = ctrl ? "Point at it and tap Ctrl" + (shake ? ", or shake the mouse" : "") : "Shake the mouse over it",
    };

    /// <summary>The Store version's monthly ask for a review: a click opens Isola's page in the Store.</summary>
    public static Alert Review(Action open) => new()
    {
        Key = "review", Kind = "info", Title = "Enjoying Isola?", Subtitle = "Leave us a review in the Microsoft Store", Glyph = Glyph.Star,
        Accent = Col.Hex(0xffcc00), Seconds = ReviewAsk.ShowFor, Opens = open,
    };

    /// <summary>The first crash report that went by itself: that it did, and a click to where that's turned off.</summary>
    public static Alert CrashSent(bool blocked, Action open) => new()
    {
        Key = "crash", Kind = "info", Title = blocked ? "An antivirus stopped Isola" : "Isola crashed", Subtitle = "We got a report. Click to change that", Glyph = Glyph.Message,
        Accent = Col.Hex(0x0a84ff), Sound = Sounds.Notice, Seconds = 7, Opens = open,
    };

    /// <summary>How long a download runs before the island says one is coming (a quick one just shows "Updated to").</summary>
    internal const double AnnounceUpdateAfter = 6;
    /// <summary>Whether the update found is still downloading: installing, done or given up, it isn't news any more.</summary>
    internal static bool StillDownloading(string phase, Version incoming, Version found) => phase == "downloading" && incoming == found;

    /// <summary>The "is available, downloading" notice is news only where the pill isn't already showing the update's
    /// own ring ("Updating to v..." filling up): over it, the notice broke into the ring to say the same thing, and
    /// the ring came back.</summary>
    internal static bool AnnounceFound(string phase, Version incoming, Version found, string pillShows) =>
        StillDownloading(phase, incoming, found) && pillShows != "update";

    /// <summary>A newer Isola was found; the island then shows it downloading.</summary>
    public static Alert UpdateFound(string version) => new()
    {
        Key = "update-found", Kind = "info", Title = $"Isola {version} is available", Subtitle = "Downloading it now", Glyph = Glyph.Download, Accent = Col.Hex(0x34c759), Sound = Sounds.Notice, Seconds = 3,
    };

    /// <summary>
    /// The download tools that just arrived, in one notice: the first time, downloads are ready; later,
    /// what was updated (one tool by name and version, several by name).
    /// </summary>
    public static Alert ToolsFetched(IReadOnlyList<(string name, string version, bool update)> got)
    {
        static string Names(IEnumerable<string> n) { var l = n.ToList(); return l.Count == 1 ? l[0] : string.Join(", ", l.Take(l.Count - 1)) + " and " + l[^1]; }
        bool updates = got.All(g => g.update);
        string title = !updates ? "Downloads are ready" : got.Count == 1 ? $"{got[0].name} updated" : "Download tools updated";
        string sub = updates && got.Count == 1 ? got[0].version : Names(got.Select(g => g.name));
        return new() { Key = "tools", Kind = "info", Title = title, Subtitle = Cap(sub, 40), Glyph = Glyph.Check, Accent = Col.Hex(0x34c759), Sound = Sounds.Notice, Seconds = 3 };
    }

    /// <summary>The download tools were removed from Settings.</summary>
    public static Alert ToolsRemoved(long bytes) => new()
    {
        Key = "tools", Kind = "info", Title = "Download tools removed", Subtitle = bytes > 0 ? $"{bytes / 1_000_000} MB freed" : "They come back when something needs them",
        Glyph = Glyph.Delete, Accent = Col.Gray(0.6f), Sound = Sounds.Notice, Seconds = 2.5,
    };

    /// <summary>The Store version: an update is waiting in the Store. A click opens Isola's Store page, where its Update button is.</summary>
    public static Alert StoreUpdate(string version, Action open) => new()
    {
        Key = "store-update", Kind = "info", Title = version == null ? "An update for Isola is ready" : $"Isola {version} is ready",
        Subtitle = "Click to update it in the Microsoft Store", Glyph = Glyph.Download, Accent = Col.Hex(0x34c759), Sound = Sounds.Notice, Seconds = 8, Opens = open,
    };

    /// <summary>Something put on the shelf couldn't be kept there.</summary>
    public static Alert NotKept(string why) => new()
    {
        Key = "shelf-failed", Next = true, Kind = "info", Title = "Couldn't keep the picture", Subtitle = char.ToUpperInvariant(why[0]) + why[1..],
        Glyph = Glyph.Folder, Accent = Col.Hex(0xff9f0a), Seconds = 6, Sound = Sounds.Notice,
    };

    /// <summary>A screenshot was taken: its picture, its size, and where it went.</summary>
    public static Alert Screenshot(int w, int h, bool copied, string file, byte[] thumb, Action keep, string unsaved = null, string wanted = null)
    {
        var a = new Alert
        {
            Key = "capture", Next = true, Kind = "info", Feel = Isola.Island.Feeling.Wink, Title = copied ? "Screenshot copied" : "Screenshot taken",
            Subtitle = unsaved != null ? "Not saved: " + unsaved : $"{w} × {h}" + (file != null ? " · " + Services.CaptureFiles.SavedIn(file, wanted) : ""), Image = thumb, Glyph = Glyph.Check,
            Accent = Col.Hex(0x34c759), Seconds = unsaved != null || Elsewhere(file, wanted) ? 7 : 4, Sound = Sounds.Notice,
            Opens = file != null ? () => Services.Shell.Open(file) : null,
        };
        if (keep != null) a.Actions.Add(new AlertAction { Label = "Keep on shelf", Glyph = Glyph.Add, Run = keep });
        if (file != null) a.Actions.Add(new AlertAction { Label = "Show in folder", Glyph = Glyph.Folder, Run = () => Services.Shell.RevealInExplorer(file) });
        return a;
    }

    static bool Elsewhere(string file, string wanted) => file != null && wanted != null && !Services.CaptureFiles.Same(Path.GetDirectoryName(file), wanted);

    /// <summary>A screen recording saved (and copied as a file, ready to paste into a chat), with a still from it.</summary>
    public static Alert Recorded(string file, long bytes, bool copied, byte[] still, Action keep, string wanted = null)
    {
        bool gif = file.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
        string size = bytes >= 1_000_000 ? $"{bytes / 1_000_000.0:0.#} MB" : $"{Math.Max(1, bytes / 1000)} KB";
        var a = new Alert
        {
            Key = "capture", Next = true, Kind = "info", Title = (gif ? "GIF" : "Recording") + (copied ? " copied" : " saved"),
            Subtitle = size + " · " + Services.CaptureFiles.SavedIn(file, wanted), Image = still, Glyph = Glyph.Video,
            Accent = Col.Hex(0x34c759), Seconds = Elsewhere(file, wanted) ? 8 : 5, Sound = Sounds.Notice,
            Opens = () => Services.Shell.Open(file),
        };
        if (keep != null) a.Actions.Add(new AlertAction { Label = "Keep on shelf", Glyph = Glyph.Add, Run = keep });
        a.Actions.Add(new AlertAction { Label = "Show in folder", Glyph = Glyph.Folder, Run = () => Services.Shell.RevealInExplorer(file) });
        return a;
    }

    /// <summary>Captures an earlier version kept in Isola's own folder are now with the user's pictures and videos.</summary>
    public static Alert CapturesMoved(IReadOnlyCollection<string> files)
    {
        var dirs = files.Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var a = new Alert
        {
            Key = "captures-moved", Next = true, Kind = "info", Title = files.Count == 1 ? "Your capture moved" : $"Your {files.Count} captures moved",
            Subtitle = "Now in " + string.Join(" and ", dirs.Select(Services.CaptureFiles.Short)), Glyph = Glyph.Folder, Accent = Col.Hex(0x0a84ff), Seconds = 10, Sound = Sounds.Notice,
        };
        foreach (var d in dirs.Take(2)) a.Actions.Add(new AlertAction { Label = dirs.Count == 1 ? "Open folder" : "Open " + Services.CaptureFiles.Short(d).Split('\\')[0], Glyph = dirs.Count == 1 ? Glyph.Folder : files.Any(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && Services.CaptureFiles.Same(Path.GetDirectoryName(f), d)) ? Glyph.Camera : Glyph.Video, Run = () => Services.Shell.Open(d) });
        return a;
    }

    /// <summary>Text read off the screen and copied, or why there was none.</summary>
    public static Alert TextCopied(string text, string unavailable, Action keep)
    {
        if (text == null)
            return new Alert { Key = "capture", Next = true, Kind = "error", Title = "Can't read text here", Subtitle = unavailable ?? "Text recognition isn't available", Glyph = Glyph.Warning, Accent = Col.Hex(0xff9f0a), Seconds = 4, Sound = Sounds.Notice };
        if (text.Length == 0)
            return new Alert { Key = "capture", Next = true, Kind = "info", Title = "No text found", Subtitle = "Try a larger area, or text with more contrast", Glyph = Glyph.Search, Accent = Col.Gray(0.6f), Seconds = 3, Sound = Sounds.Notice };
        var lines = text.Split('\n');
        string first = lines[0].Trim();
        var a = new Alert
        {
            Key = "capture", Next = true, Kind = "info", Title = "Text copied", Subtitle = Cap(first, 90),
            Detail = lines.Length > 1 ? $"{lines.Length} lines" : "", Glyph = Glyph.Copy, Accent = Col.Hex(0x34c759), Seconds = 4, Sound = Sounds.Notice,
        };
        if (keep != null) a.Actions.Add(new AlertAction { Label = "Keep on shelf", Glyph = Glyph.Add, Run = keep });
        return a;
    }

    /// <summary>
    /// A color picked off the screen and copied as hex. No button: a Copy button on a notice saying it's copied read as
    /// doing nothing (its RGB was its other form, which the notice shows).
    /// </summary>
    public static Alert ColorPicked(string hex, string rgb, Color4 color) => new()
    {
        Key = "capture", Next = true, Kind = "info", Title = $"{hex} copied", Subtitle = rgb, Glyph = Glyph.Drop, Accent = color, Seconds = 4, Sound = Sounds.Notice,
    };

    /// <summary>The color a report's status is shown in, on the island and in Settings -> Feedback.</summary>
    public static Color4 FeedbackColor(Feedback.Mine r) => r.Closed
        ? r.Reason switch { "fixed" or "done" or null => Col.Hex(0x34c759), "cant-reproduce" => Col.Hex(0xff9f0a), _ => Col.Hex(0x98989f) }
        : r.Planned ? Col.Hex(0xbf5af2) : Col.Hex(0x0a84ff);

    /// <summary>What a report's new status says to the person who sent it, in their words ("idea" or "report").</summary>
    public static string FeedbackHeadline(Feedback.Mine r)
    {
        string noun = r.Kind == "bug" ? "report" : "idea";
        if (!r.Closed) return r.Planned ? "Your idea is planned" : $"Your {noun} is open again";
        return r.Reason switch
        {
            "fixed" => "Fixed, thanks to your report",
            "not-planned" => "Your idea isn't planned for now",
            "duplicate" => "Already on the list",
            "cant-reproduce" => "We couldn't reproduce your report",
            _ => $"Your {noun} is done",
        };
    }

    /// <summary>
    /// News of the person's own feedback (Feedback.TakeNews): one report by name, with the developer's reply if there
    /// is one; several as a count. A click opens Settings -> Feedback, where the list is.
    /// </summary>
    public static Alert FeedbackNews(IReadOnlyList<Feedback.Mine> news, Action open)
    {
        if (news.Count == 1)
        {
            var r = news[0];
            bool reply = r.Closed && r.Reply is { Length: > 0 };
            return new()
            {
                Key = "feedback-news", Kind = "info", Title = FeedbackHeadline(r), Subtitle = r.Subject,
                Detail = reply ? "\u201c" + r.Reply + "\u201d" : "",
                Glyph = r.Closed ? r.Reason is "fixed" or "done" or null ? Glyph.Check : Glyph.Message : r.Planned ? Glyph.Sparkle : Glyph.Refresh,
                Accent = FeedbackColor(r), Seconds = reply ? 9 : 6, Sound = Sounds.Notice, Opens = open,
            };
        }
        return new()
        {
            Key = "feedback-news", Kind = "info", Title = $"{news.Count} updates on your feedback", Subtitle = "Click to see them in Settings",
            Glyph = Glyph.Message, Accent = Col.Hex(0x0a84ff), Seconds = 6, Sound = Sounds.Notice, Opens = open,
        };
    }

    /// <summary>A script's notice (`Isola.exe notify`): its title and line, with the icon it asked for.</summary>
    public static Alert Script(ScriptNotice n) => new()
    {
        Key = "script", Kind = "info", Title = n.Title, Subtitle = n.Body,
        Glyph = n.Icon switch { "check" => Glyph.Check, "warning" => Glyph.Warning, "error" => Glyph.Error, "bell" => Glyph.Bell, _ => Glyph.Bell },
        Accent = n.Icon switch { "check" => Col.Hex(0x34c759), "warning" => Col.Hex(0xff9f0a), "error" => Col.Hex(0xff453a), _ => Col.Hex(0x0a84ff) },
        Seconds = n.Seconds, Sound = Sounds.Notice,
    };

    /// <summary>A meeting about to start (in so many minutes), or starting now; Join when it has a video-call link.</summary>
    public static Alert Meeting(CalEvent e, DateTime now, bool starting, bool h24, Action join)
    {
        var col = Isola.Island.DashboardPage.CalendarColor;
        int mins = Math.Max(1, (int)Math.Ceiling((e.Start - now).TotalMinutes - 0.01));
        string range = $"{Isola.Island.DashboardPage.Clock(e.Start, h24)} \u2013 {Isola.Island.DashboardPage.Clock(e.End, h24)}";
        string where = string.IsNullOrEmpty(e.Location) || e.Location.Contains("http", StringComparison.OrdinalIgnoreCase) ? "" : " \u00b7 " + e.Location;
        var a = new Alert
        {
            Key = "meeting:" + e.Key, Kind = "meeting", Glyph = Glyph.Calendar, Accent = col, Priority = 1,
            Title = starting ? e.Title + " is starting" : $"{e.Title} in {mins} min",
            Subtitle = range + where, Seconds = starting ? 20 : 12, Sound = Sounds.Notice, Says = new("event", e.Title, starting ? 0 : mins),
        };
        if (join != null && e.Join != null) a.Actions.Add(new AlertAction { Label = "Join", Glyph = Glyph.Video, Tint = col, Primary = true, Run = join });
        return a;
    }

    /// <summary>The agents' color: OKLCH lightness 80%, like the System tab's, its hues drifting while one works.</summary>
    public static readonly Color4[] AgentHues = { Col.Hex(0xd9a3ff), Col.Hex(0x91bbff), Col.Hex(0x75d78d), Col.Hex(0xffa659) };

    static string Asks(AgentEvent e) => e.Tool switch
    {
        "Bash" or "PowerShell" or "shell" or "exec_command" => "wants to run a command",
        "Write" or "Edit" or "MultiEdit" or "NotebookEdit" or "apply_patch" => "wants to edit a file",
        "Read" => "wants to read a file",
        "WebFetch" => "wants to open a page",
        "WebSearch" => "wants to search the web",
        null or "" => "is asking",
        _ => "wants to use " + e.Tool,
    };

    /// <summary>An agent asking to use a tool: Allow or Deny here, or close it to answer in the agent instead.</summary>
    public static Alert AgentAsks(AgentEvent e, string key, Action allow, Action deny) => new()
    {
        Key = key, Kind = "agent", Glyph = Glyph.Sparkle, Accent = AgentHues[0], Priority = 2,
        Title = e.Agent + " " + Asks(e),
        Subtitle = e.Detail ?? "",
        Detail = string.IsNullOrEmpty(e.Project) ? "" : "In " + e.Project,
        Sticky = true, MaxSeconds = AgentChannel.AnswerWithin.TotalSeconds - 30, Seconds = 30, Sound = Sounds.Notice, Says = new("agent-waits", e.Agent),
        Actions =
        {
            new AlertAction { Label = "Deny", Glyph = Glyph.Close, Tint = Col.White, Run = deny },
            new AlertAction { Label = "Allow", Glyph = Glyph.Check, Tint = Col.Hex(0x34c759), Primary = true, Run = allow },
        },
    };

    /// <summary>An agent finished its turn: what it said last, under the project's name.</summary>
    public static Alert AgentDone(AgentEvent e) => new()
    {
        Key = "agent-done:" + e.Agent + e.Session, Kind = "agent", Feel = Isola.Island.Feeling.Starry, Glyph = Glyph.Check, Accent = AgentHues[2],
        Title = e.Agent + " finished", Subtitle = string.IsNullOrEmpty(e.Project) ? e.Message ?? "" : e.Project,
        Detail = string.IsNullOrEmpty(e.Project) ? "" : e.Message ?? "",
        Seconds = 8, Sound = Sounds.Notice, Says = new("agent-done", e.Agent),
    };

    /// <summary>An agent waiting on you in its own window (a question, or it's been idle at the prompt).</summary>
    public static Alert AgentInput(AgentEvent e) => new()
    {
        Key = "agent-input:" + e.Agent + e.Session, Kind = "agent", Glyph = Glyph.Bell, Accent = AgentHues[3],
        Title = e.Agent + " needs you", Subtitle = e.Message ?? e.Project ?? "",
        Detail = e.Message != null && !string.IsNullOrEmpty(e.Project) ? "In " + e.Project : "",
        Seconds = 10, Sound = Sounds.Notice, Says = new("agent-waits", e.Agent),
    };

    /// <summary>The computer struggling for a minute (Settings, off by default), in the System tab's words; opens the tab.</summary>
    public static Alert PerfAlert((string text, string kind) said, Action open) => new()
    {
        Key = "perf-alert", Kind = "info", Feel = Isola.Island.Feeling.Hot, Title = said.text, Subtitle = "Click to see what's using it",
        Glyph = '\uE9D9', Accent = Isola.Island.DashboardPage.KindColor(said.kind), Seconds = 6, Sound = Sounds.Notice, Opens = open,
    };

    public static Alert Updated(string version) => new()
    {
        Key = "updated", Kind = "info", Feel = Isola.Island.Feeling.Starry, Title = $"Updated to v{version}", Subtitle = "Isola", Glyph = Glyph.Check, Accent = Col.Hex(0x34c759), Sound = Sounds.Notice, Seconds = 3.5,
    };

    /// <summary>
    /// One of each, with sample data, for Settings -> Sounds -> Preview
    /// popups: each shows for 3.5 s in turn, and its buttons only close it.
    /// </summary>
    public static List<Alert> Samples(Action<string> dismiss, byte[] art, Color4 artAccent)
    {
        var pods = new AirPodsState { Name = "AirPods Pro 2", Left = 80, Right = 80, Case = 60, CaseCharging = true };
        var list = new List<Alert>
        {
            Device("preview-pods", "AirPods Pro 2", Glyph.Headphones, true, -1, pods),
            Device("preview-speaker", "Bluetooth Speaker", Glyph.Volume3, true, 60, null),
            Device("preview-gone", "Wireless Keyboard", Glyph.Bluetooth, false, -1, null),
            BluetoothRadio(true),
            Display("Living Room TV", "HDMI · 3840×2160 @ 120 Hz", true),
            Display("Living Room TV", "", false),
            Battery("plugged", 93), Battery("low", 15), Battery("full", 100),
            Output("Speakers (High Definition Audio)"),
            Notification("preview", "Messages", "Sam", "Are you still coming tonight? We're leaving around 8 if you want a ride", null, 3.5),
            Track("Golden Hour", "Isola Sample", art, artAccent),
            Call("preview", "Mom", null, () => dismiss("call:preview"), () => dismiss("call:preview"), null),
            Text("preview-text", "Sam Moore", "Running late, the traffic on the bridge is terrible. Grab us a table by the window if you can, and order the garlic bread. Be there in twenty minutes. Door code: 4821", 10),
            DeviceUse("camera", "Microsoft Teams", true),
            Timer(600, false, () => dismiss("timer"), () => dismiss("timer"), null),
            Updated("1.0.0"),
            WithButtons(Notification("preview-buttons", "Windows Security", "A scan is recommended", "It's been a while since your device was last scanned.", null, 3.5), "Scan now", "Stop reminders"),
            WithReply(WithButtons(Notification("preview-reply", "Messages", "Sam", "Are you still coming tonight?", null, 3.5), "Mark as read")),
            WithProgress(Notification("preview-progress", "Photos", "Backing up your library", "", null, 3.5), 0.62f, "412 of 664 photos"),
        };
        // the Store version's own: an update waiting in the Store (the GitHub version updates itself instead)
        if (Packaging.IsStore) list.Insert(list.FindIndex(x => x.Key == "updated") + 1, StoreUpdate("1.0.0", null));
        // Unique keys: two display samples (or three battery ones) sharing a key
        // would replace each other in the queue and the preview would skip them.
        for (int i = 0; i < list.Count; i++)
        {
            var a = list[i];
            a.Key = $"preview:{i}:{a.Key}"; a.Seconds = 3.5; a.Sticky = false; a.Priority = 0;
            a.Says = null;   // seen, not read out: they pass too quickly for the voice, which was cut off by each next one
            foreach (var act in a.Actions) act.Run = () => dismiss(a.Key);
            if (a.Reply != null) a.Reply.Send = _ => dismiss(a.Key);
        }
        return list;
    }
}
