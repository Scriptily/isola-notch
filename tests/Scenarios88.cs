using System.Diagnostics;
using Isola.App;
using Isola.Island;
using Isola.Services;
using Isola.Services.Voice;

namespace Isola.Tests;

/// <summary>A helper that behaves as a real one does on a bad day: what mode.txt in its folder says. Started by VoiceClient, as Isola's own is.</summary>
static class FakeHelper
{
    public static int Run(string dir)
    {
        File.AppendAllText(Path.Combine(dir, "starts.txt"), "x");
        int starts = (int)new FileInfo(Path.Combine(dir, "starts.txt")).Length; string mode = File.ReadAllText(Path.Combine(dir, "mode.txt"));
        var to = new BinaryWriter(Console.OpenStandardOutput());
        for (string l; (l = Console.In.ReadLine()) != null;)
        {
            var p = l.Split('\t', 4); if (p.Length < 4) continue; int id = int.Parse(p[0]);
            if (mode == "closing" && starts == 1) return 0;          // its time was up as this was asked
            if (mode == "half") { to.Write(id); to.Write(4); to.Write(new byte[8]); to.Flush(); Thread.Sleep(50); return 0; }
            if (mode == "crash") return 5;
            if (mode == "hang") { Thread.Sleep(60_000); return 0; }
            if (mode == "broken") { var why = "DllNotFoundException"u8.ToArray(); to.Write(id); to.Write(-why.Length); to.Write(why); to.Flush(); continue; }
            to.Write(id); to.Write(4); to.Write(new byte[8]); to.Write(id); to.Write(0); to.Flush();
        }
        return 0;
    }
}

/// <summary>Announcing when things go wrong or change halfway: the helper process, its files, headphones, calls.</summary>
public static partial class Scenarios
{
    [Scenario("announcing: a sentence asked for just as the helper closes is asked again; one that crashes, hangs or can't speak is given up on, and nothing waits for it for ever")]
    public static void HelperOnABadDay()
    {
        void With(string mode, Action<VoiceClient, Func<string, string>, Func<int>> body)
        {
            Ui.Reset(); string dir = Path.Combine(Path.GetTempPath(), "isola-helper-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "mode.txt"), mode);
            var c = new VoiceClient(dir);
            string Ask(string text, int ms)
            {
                string got = ""; c.Make("en", "serena", text, p => got += p.Length + " ", ok => got += ok ? "well" : "failed");
                for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < ms && !got.EndsWith("l") && !got.EndsWith("d");) { Ui.Drain(); Thread.Sleep(2); }
                return got;
            }
            try { body(c, t => Ask(t, mode == "hang" ? 700 : 8000), () => (int)new FileInfo(Path.Combine(dir, "starts.txt")).Length); }
            finally { c.Close(); try { Directory.Delete(dir, true); } catch { } }
        }
        With("ok", (c, ask, starts) => { Eq("4 well", ask("hi"), "as usual"); Eq("4 well", ask("again"), "again"); Eq(1, starts(), "by the same helper"); c.Close(); Eq("4 well", ask("after it was closed"), "a new one"); for (int i = 0; i < 4; i++) { c.Close(); ask("x"); } Eq("4 well", ask("still"), "closing it is no failure"); });
        With("closing", (c, ask, starts) => { Eq("4 well", ask("hi"), "said by the next one"); Eq(2, starts(), "started once more"); });
        With("half", (c, ask, starts) => { Eq("4 failed", ask("hi"), "half said isn't said twice"); Eq(1, starts(), "nor started again for it"); });
        With("crash", (c, ask, starts) => { int told = 0; c.Failing = () => told++; Eq("failed", ask("hi"), "given up"); Eq(2, starts(), "after one more try"); ask("two"); ask("three"); int n = starts(); True(n <= 3, $"left alone after three ({n})"); Eq("failed", ask("four"), "at once"); Eq(n, starts(), "not started any more"); True(told > 0, "its files are looked at"); });
        With("broken", (c, ask, starts) => { int told = 0; c.Failing = () => told++; Eq("failed", ask("hi"), "it says so"); Eq(1, told, "and its files are looked at"); });
        With("hang", (c, ask, starts) =>
        {
            Eq("", ask("hi"), "no answer"); True(c.Running, "though it runs"); c.Stuck(); False(c.Running, "ended"); Ui.Drain();
            Eq("", ask("next"), "a new one is tried"); Eq(2, starts(), "started"); c.Stuck(); ask("third"); c.Stuck(); Eq("failed", ask("fourth"), "and then not any more, for a while");
        });
    }

    [Scenario("announcing: a voice file damaged on the disk, though as long as it should be, or taken away, is found, removed and downloaded again")]
    public static void VoiceFilesAreMended()
    {
        Ui.Reset(); var (p, web, dir, list) = VoiceShop(); var serena = Voices.Of("serena");
        try
        {
            p.Get(new[] { serena }); Settle(p); False(p.Check(new[] { serena }).Result, "all well"); True(p.Has(serena), "kept"); int asked = web.Asked.Count;
            string dll = Path.Combine(dir, "run", "engine.dll"); var b = File.ReadAllBytes(dll); b[5000] ^= 1; File.WriteAllBytes(dll, b); True(p.Has(serena), "nothing to see from outside");
            True(p.Check(new[] { serena }).Result, "found"); False(File.Exists(dll), "removed"); False(p.Has(serena), "not ready"); p.Get(new[] { serena }); Settle(p); True(p.Has(serena), "here again"); Eq(asked + 1, web.Asked.Count, "only that file");
            File.Delete(dll); True(p.Has(serena), "remembered as here"); True(p.Check(new[] { serena }).Result, "but it's gone"); False(p.Has(serena), "so it's downloaded");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("announcing: headphones taken off, a call joined, the sounds muted or a game come up halfway stop the voice; a reminder a ringtone cut is said after it; a voice tried in Settings isn't talked over")]
    public static void ThingsChangeHalfway()
    {
        int Hushed(Action<VoiceRig> then, Action<VoiceRig> set = null) { var v = new VoiceRig(); v.S.Seconds = 6; set?.Invoke(v); v.Send(); v.Go(2); Eq(1, v.Said.Count, "speaking"); then(v); v.Go(0.4); int h = v.Hushed; v.Go(3); True(h == 0 || !v.A.Speaking, "and it's over"); return h; }
        Eq(0, Hushed(_ => { }), "nothing changes"); Eq(1, Hushed(v => v.Phones = false, v => { v.Cfg.AnnounceOnlyHeadphones = true; v.Phones = true; }), "the headphones come off"); Eq(0, Hushed(v => v.Phones = false, v => v.Phones = true), "with speakers allowed it goes on");
        Eq(1, Hushed(v => v.Call = true), "a call is joined"); Eq(1, Hushed(v => v.Game = true), "a game comes up"); Eq(1, Hushed(v => v.Cfg.SoundLevel = 0), "muted");

        Alert Remind(string key = "reminder:1") => new() { Key = key, Kind = "reminder", Sound = Sounds.Notice, Says = new("reminder", "Water the plants") };
        var r = new VoiceRig(); r.A.On(Remind(), _ => 0.5); r.Go(1.2); Eq(1, r.Said.Count, "a reminder is being said"); r.A.On(Alerts.Call("7", "Sam", null, null, null, null), _ => 30); Eq(1, r.Hushed, "a call rings"); r.Go(12);
        Eq("Reminder: Water the plants. | Sam is calling. | Reminder: Water the plants.", string.Join(" | ", r.S.Made), "who's calling, then the reminder, from its start");
        var q = new VoiceRig(); q.Send(); q.Go(1.2); q.A.On(Remind(), _ => 0.5); q.A.On(Alerts.Call("7", "Sam", null, null, null, null), _ => 30); q.A.Dismissed("reminder:1"); q.Go(12); Eq("Sam is calling.", q.S.Made[^1], "one dismissed meanwhile isn't");
        var j = new VoiceRig(); j.Send(); j.Go(1.2); j.A.On(Remind(), _ => 0.5); j.A.On(Alerts.Call("7", "Sam", null, null, null, null), _ => 30); j.Call = true; j.Go(12); False(j.S.Made.Contains("Reminder: Water the plants."), "nor over the call once it's answered"); False(j.A.Speaking, "nothing left waiting");

        var h = new VoiceRig(); h.A.Hear("serena"); double at = h.R.Clock.Now; Eq(1, h.Said.Count, "a voice says hello"); h.Send(); h.Go(0.9); Eq(1, h.Said.Count, "not over it"); h.Go(6); Eq(2, h.Said.Count, "then the notification"); True(h.Said[1].at - at > 2, $"after it ({h.Said[1].at - at:0.0} s)");
    }

    [Scenario("announcing: a text from a number that isn't saved comes from an unknown number, in every language, not digit by digit")]
    public static void UnknownNumbersText()
    {
        string W(string app, string title, string body, params string[] voices) => Wording.Of(app, title, body, "message", voices.Length == 0 ? English : voices.Select(Voices.Of).ToArray()).text;
        Eq("New message from an unknown number.", W("Messages", "+1 (415) 555-0132", ""), "a text"); Eq("New message from an unknown number. Running late.", W("Messages", "+1 415 555 0132", "Running late"), "and what it says"); Eq("New message from an unknown number.", W("WhatsApp", "+44 7700 900123", ""), "in a chat app"); Eq("New message from an unknown number.", W("Messages", "72645", ""), "a short one");
        Eq("From Clock: 7:30.", W("Clock", "7:30", ""), "another app's numbers are its news");
        foreach (var l in Voices.Languages) { var v = Voices.All.First(x => x.Language == l.Id); string t = Wording.Of("Messages", "+1 415 555 0132", "", "title", new[] { v }).text; True(t.Length > 10 && !t.Any(char.IsDigit), l.Id + ": " + t); }
    }

    [Scenario("with Announce notifications on, what isn't a notification still goes: the volume, mute and Caps Lock popups, a tray hint and a notice, alone and while the voice speaks")]
    public static void PopupsGoWithTheVoiceOn()
    {
        foreach (bool on in new[] { true, false }) foreach (var kind in new[] { HudKind.Volume, HudKind.Mute, HudKind.Mic, HudKind.CapsLock })
        {
            var v = new VoiceRig(); v.Cfg.Announce = on; v.R.Isl.Hud(kind, 0.5f); v.Go(0.3); Eq(Mode.Hud, v.R.Isl.Mode, kind + " shows"); v.Go(6); True(v.R.Isl.Mode != Mode.Hud, $"{kind} goes away (announcing {on})");
        }
        var s = new VoiceRig(); s.S.Seconds = 5; s.Send(); s.Go(1.5); True(s.A.Speaking, "speaking"); s.R.Isl.Hud(HudKind.Volume, 0.4f); s.Go(9); True(s.R.Isl.Mode != Mode.Hud && s.R.Isl.CurrentAlert == null, "over a notification being read, too");
    }

    [Scenario("announcing: what real notifications hold: a time isn't German, an email's address is who sent it, dots and marks are nothing, a link is one, and numbers don't make it long")]
    public static void WhatNotificationsHold()
    {
        string W(string app, string title, string body, int turn = 0) => Wording.Of(app, title, body, "message", English, turn).text;
        Eq("From Calendar: Dentist. 10:00 AM - 11:00 AM.", W("Calendar", "Dentist", "10:00 AM - 11:00 AM"), "a time"); Eq("From Calendar: Team sync. 9 am to 10 a.m.", W("Calendar", "Team sync", "9 am to 10 a.m."), "however it's written");
        Eq("New email from Example. Your order shipped.", W("Mail", "no-reply@example.com", "Your order shipped"), "an address"); Eq("New email from Example.", W("Outlook", "news@mail.example.co.uk", ""), "a longer one"); Eq("New email from Sam Moore.", W("Gmail", "sam.moore@gmail.com", ""), "a person's"); Eq("From Discord: email me at sam@example.com.", W("Discord", "email me at sam@example.com", ""), "only a sender's");
        Eq("Discord sent you a notification.", W("Discord", "...", ""), "nothing said"); Eq("Discord sent you a notification.", W("Discord", "!!!", "???"), "nor here"); Eq("From Discord: hello there.", W("Discord", "...", "hello there"), "but what's under it");
        Eq("Sam on Discord says: a link.", W("Discord", "Sam", "https://example.com/a?b=c"), "a link"); Eq("Sam on Discord says: look at a link now.", W("Discord", "Sam", "look at https://example.com now"), "among words");
        foreach (var body in new[] { "1,234,567.89 USD on 12/28/2026", "Card 4821: 1,999,999.99 paid 11/12/2026 at 23:59:59", string.Concat(Enumerable.Repeat("9 8 7 6 ", 12)) }) True(SpokenText.Normalize(W("Telegram", "Sam", body)).Length <= Wording.Longest + 45, "short in words too: " + SpokenText.Normalize(W("Telegram", "Sam", body)));
    }
}
