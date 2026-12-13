<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/readme/lyrics-dark.webp">
    <img src="assets/readme/lyrics-light.webp" alt="Now Playing on the island with the song's lyrics lighting up word by word as they're sung">
  </picture>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/wordmark-dark.png">
    <img src="assets/wordmark-light.png" alt="Isola, purpose-built to be your companion" width="380">
  </picture>
</p>

<p align="center">
  <a href="https://github.com/Scriptily/isola-notch/releases/latest"><b>Download</b></a> ·
  <a href="#install">Install</a> ·
  <a href="#feedback">Feedback</a> ·
  <a href="PRIVACY.md">Privacy</a> ·
  <a href="CODE_SIGNING_POLICY.md">Code signing policy</a> ·
  <a href="CHANGELOG.md">Changelog</a> ·
  <a href="#build-it-yourself">Build</a> ·
  <a href="#support-isola">Support</a>
</p>

<p align="center">
  <a href="https://apps.microsoft.com/detail/9NW22R7PVDQT?mode=direct"><img src="https://get.microsoft.com/images/en-us%20dark.svg" alt="Get it from Microsoft" width="200"></a>
</p>

Isola lives at the top of your screen, as a notch that blends into the edge or
a floating pill, and keeps you company through the day. It shows the song
you're playing with its lyrics, a text or a call from your phone, and your
AirPods as they connect. Hover it for a glance, click it for your smart home,
notes, timers, a shelf for files and a video downloader, and press `Alt+Space`
for a launcher that answers questions before you finish typing.

## Why Isola

There are other notch apps for Windows. I wanted one that I'd actually leave
running, so Isola is:

* **Free, for good.** No trial, no Pro tier, no ads, no account. Every feature
  is in the download.
* **Light.** One native program, about 35 MB of memory, under 0.1% CPU when
  nothing's moving. It draws only while something moves and sleeps the rest
  of the time. [The numbers](#light-on-your-computer).
* **Open source.** Every line is on GitHub under GPL-3.0, and every release
  is built in public by GitHub Actions and scanned on VirusTotal, with the
  report linked in its notes.
* **Private.** No telemetry and no analytics. Notifications, media, your
  clipboard and Bluetooth stay on your computer, and anything that would go
  online (lyrics, web answers, weather) is listed in [Privacy](#privacy) and
  can be turned off.
* **Yours to shape.** Notch or pill, which tabs show, what pops up, sounds,
  shortcuts, how long things stay, when it hides. Almost everything is a
  setting, and every setting applies the moment you change it.
* **Easy.** Install it and it works: it finds your music, notifications and
  devices by itself. Nothing to configure unless you want to.
* **Listening.** Settings -> Feedback sends a bug or an idea straight to the
  developer, privately, and every one gets read. You hear back on the island
  when it's planned, fixed or closed.

## What it does

### Lyrics and music

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/music-dark.webp"><img src="assets/readme/music-light.webp" alt="Hovering a song in the pill shows its lyrics; skipping brings in the next song and its first line"></picture></p>

Whatever is playing (Spotify, YouTube in a browser, Apple Music, Plex, any
media app) sits in the pill with its cover and a visualizer. Hover it for the
lyrics, or open Now Playing for the cover, seek, skip, shuffle and repeat with
the lyrics underneath. The line being sung lights up, filling in word by word
where the lyrics have word timings, and the next lines glide up as the song
moves on. A pause in the singing shows breathing dots. Lyrics come from
[LRCLIB](https://lrclib.net), only for music and only when they match the song
exactly, so they're never out of sync or for the wrong song. You can turn them
off. When a video in your browser cuts to an ad, the island keeps showing the
video instead of the ad.

The visualizer follows that app's own sound, its volume control included, not
everything your speakers play. Its bars show the sound's frequencies the way a
real visualizer does, bass on the left and treble on the right: the kick drum
moves the left bars, the cymbals the right ones, and every bar has its own
slice of the sound.
While the song is on the island, the glow along the bottom takes its colors
from the cover. To keep one look instead, pick a set in Settings ->
Appearance -> Glow colors, or choose Custom and set its three colors on a
color wheel. A title too long for the pill slides slowly so you can read
all of it.

With several apps playing, the island shows the one you can hear, and the one
you started last if you can hear more than one. A player turned down to
nothing never takes over, and pausing what's on the island keeps it there.
Pick another with the buttons under Now Playing; it stays until something else
starts playing. Paused media stays in the pill under a faint pause sign until
you close it, and with "Stay while media plays" the island stays on screen
too, for up to half an hour. The next song changes the title in the pill; the
cover pops out when music starts or while the island is tucked away. When a
song or video plays to its end with nothing after it, a check stays for a
minute, then the island goes back to its eyes.

### Notifications and calls

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/popups-dark.webp"><img src="assets/readme/popups-light.webp" alt="A message, an incoming call from a phone, then AirPods connecting with each bud's battery"></picture></p>

Notifications show with the sending app's icon. Texts and calls from your
phone come through Phone Link, and you can answer or decline a call right on
the island. Bluetooth devices show their battery as they connect, AirPods per
bud and case, along with screens and chargers, the timer, and volume and Caps
Lock changes. A burst of notifications queues up, and anything past the newest
four folds into one summary. A call always goes first. With the island open,
notices come in at its bottom instead of over what you're doing, buttons and
all.

Calls in apps show too. While Discord, Teams, Zoom or a meeting in your
browser has your microphone, the island shows the app and how long the call
has gone, with a microphone that turns red when you're muted. Press it, or
Ctrl+Alt+M from anywhere (a fullscreen game too), to mute or unmute yourself
in every app at once.

Click a notification and it does what clicking Windows' own banner would: the
chat, the download or the update it's about opens. Its buttons come along too,
in a row under the text ("Stop reminders" on a Windows Security reminder, say),
and each one does its own thing. A message you can reply to gets a box to type
in, with Send beside it, and the reply reaches the app as it would from
Windows' banner (Phone Link's texts open their conversation instead). Progress
bars, the sender's picture and green or red buttons come through as well. A few apps can only take a click on Windows'
banner while they wait for it, such as Git's updater asking whether to install;
for those, Isola leaves Windows' banner on so the click reaches them in time.

A notification with a sign-in or verification code, a text from your phone or
an email included, gets a Copy button and stays a little longer. When an app
starts or stops using the camera or microphone, a short notice names it, so
nothing records you unnoticed.

Isola has its own sounds, made in code: chimes for notifications, ringtones
for calls, alarms for the timer, and soft clicks and tones for devices, the
charger and low battery. Each has four to six to pick from, all matched in
loudness, or you can turn them off. One volume setting (50% to 150%) sets them
all. Over music or a video, the playing app dips for a moment while the sound
plays and comes back up after, the way a phone does.

### While you're focused

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/focus-dark.webp"><img src="assets/readme/focus-light.webp" alt="A song plays in the pill; when it's paused, the three notices that waited come back as one summary"></picture></p>

While you watch, listen or play, notifications can wait. Turn on "While you're
focused" and anything that arrives while media plays or a game or video is
fullscreen goes straight into Recent, then comes back as one summary when you
stop. Their sounds can go quieter or silent too. A timer you set and low
battery never wait.

### While you play

While you play, the island turns into a slim strip at the top of the screen:
frames a second, CPU and graphics card use and temperatures, memory, download
and upload speed and the time, each over a faint graph of its last minute.
You choose what it shows. A song, the timer or a download stacks under it.

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/strip-dark.webp"><img src="assets/readme/strip-light.webp" alt="The performance strip across the top of the screen: frames a second, CPU and GPU use and temperature, memory, network speed and the time, each over a faint graph, with the playing song in a smaller notch under it"></picture></p>

Isola tells a game by what it does: fullscreen with the graphics card busy,
steady frames in a window, or a known game (Roblox, Minecraft) or one from a
game library. A video fullscreen in Chrome or Plex isn't a game, so the island
still steps aside for it. The strip shows on the island's screen, or, if you
like, moves to whichever screen the game is on and comes back after.

With your permission once (an administrator's OK, the same one the Xbox Game
Bar's counter asks for), it counts the game's frames from the frame events
Windows itself records: DirectX's for DirectX games, and the graphics kernel's
for OpenGL and Vulkan games such as Minecraft: Java Edition.

The strip is a separate small window. Nothing is injected into the game, so
anti-cheat and the NVIDIA, Steam or Ubisoft overlays aren't touched. It takes
no clicks and redraws once a second, and screen recordings and screenshots
leave it out unless you ask for it. Ctrl+Alt+F shows or hides it anywhere.

### Screenshots, recordings, text and colors

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/capture-dark.webp"><img src="assets/readme/capture-light.webp" alt="Capture mode over a window: an area dragged out, a box and a note drawn on it, an email address pixelated, the box moved and recolored, then the screenshot taken; then copying a paragraph's text, picking a color from a chart, and recording part of the window with its red frame and Stop bar"></picture></p>

Press **Alt+Shift+S** to open capture mode on the screen the pointer is on.
The screen freezes, and the pointer stays on it until you're done. The bar
along the top picks what you're making: a screenshot, a video, a GIF, the text
in an area or a color (Tab switches). Each one also has its own key, all under
the left hand: **Alt+Shift+R** records, **Alt+Shift+T** copies text and
**Alt+Shift+C** picks a color. Pressed while capture mode is open, a key
switches to its mode in place. Capture mode is on the shelf and in the tray
icon's menu too. Picking the area works like ShareX's region capture:

* Drag an area, or click a window to take its outline. Drag inside the area
  to move it, or drag an edge or corner to resize it. Arrow keys move it a
  pixel at a time, and Ctrl+arrows and Alt+arrows resize it.
* Double-click the area or press Enter to take it. Space takes the whole
  screen.
* Right-click the area to clear it. Right-click anywhere else, or press Esc,
  to close.
* Draw on it before you take it with the tools along the top: pen, arrow,
  box, ellipse, text, pixelate and blur, in seven colors, with undo (Ctrl+Z)
  and redo (Ctrl+Y). Boxes and ellipses can be filled (the Fill button, or
  F). Click a drawing to select it, then drag it, resize it by its handles,
  recolor it or change its size with the mouse wheel; double-click a text to
  edit it. Delete or a right-click removes it.

A screenshot is copied, saved in Isola's `Captures` folder, and shown on
the island with a button to keep it on the shelf, which opens the shelf on it.

A video or GIF starts recording when you double-click the area. A thin red
frame marks it, and a small bar beside it shows the time with Pause, Stop and
Discard (Alt+Shift+R stops it too). A paused recording is still one file,
without the pause. Settings -> Capture sets the quality (Smaller, Balanced or
Best) and the frame rate (30 or 60). The recording is copied as a file, ready
to paste into a chat, and saved in the same folder. Isola records with your
graphics chip's own video encoder (NVIDIA, AMD, Intel, or Windows' own on
Snapdragon), and with the processor when there's none. Videos have the
computer's sound, every app's but Isola's own, in step with the picture (turn
it off under Settings -> Capture). It uses its own copy of FFmpeg, never
another one on your PC: the first time, capture mode offers to download it
from GitHub, with its progress.

Text is copied from the area even off a picture or a paused video, read by
Windows on your PC, offline; a picture on the shelf has a button that copies
its text too. A color is the hex code of the pixel you click, with a magnifier
to aim. Everything is in search as well ("screenshot", "record", "gif", "copy
text", "pick a color").

Each capture has its own short sound: a shutter for a screenshot, two notes up
as a recording starts and down as it stops, a tap when text is copied and a
droplet for a color. Turn them off under Settings -> Capture.

Isola stays out of everything you capture: the island and the performance
strip are left out while capture mode is open or a recording is going, and
capture mode's frozen screen and the recording's frame and bar never show up
in any recording, Isola's or another app's like OBS. The shortcuts, the
pointer in recordings and the folder are under Settings -> Capture.

### Search and quick answers

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/search-dark.webp"><img src="assets/readme/search-light.webp" alt="Typing who is ada lovelace into the launcher: a Wikipedia answer and Google suggestions appear as you type"></picture></p>

`Alt+Space` (or pull the island down) opens a command palette that answers as
you type: math (`15% of 80`), units (`10 km to mi`), colors (`#ff8800`), the
time in a city, and more than 60 commands for power, Windows settings and your
folders. `note buy milk` adds a note, `timer 10m` starts a timer, `vol 40` sets
the volume, and `g`, `yt`, `w` or `gh` followed by a query search the web.
Apps and files come first, and with [Everything](https://www.voidtools.com/)
running it finds any file on your disk instantly. Type `help` to see
everything.

Turn on web suggestions and answers (Settings -> Search & Keys) and it also
suggests Google searches as you type and answers some questions itself,
without opening a browser: `subsidized meaning` shows the definition,
`translate subsidized to spanish` the translation, and `who is ada lovelace` a
Wikipedia summary. Enter copies the answer. It's off until you turn it on,
because it sends what you type to those services. File and folder paths are
never sent.

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/commands-dark.png"><img src="assets/readme/commands-light.png" alt="The help list in the launcher"></picture></p>

### Your smart home

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/open-dark.webp"><img src="assets/readme/open-light.webp" alt="The Home tab: turning on the kitchen light and the coffee maker"></picture></p>

Connect [Home Assistant](https://www.home-assistant.io/) and the lights,
scenes, automations, climate, fans, locks, media players and sensors you pick
become tiles a click away: switch a light, set the thermostat, run a scene or
an automation, or glance at a reading. Sensors read the way Home Assistant words them ("Open", "11 h ago",
"472 MiB"). In Settings -> Home Assistant, search your entities or narrow
them by kind, click one to add it, and drag the grip at a row's end to put
them in order. The tab shows up only while Home Assistant is reachable.

### Notes, timers, shelf and clipboard

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/tour-dark.webp"><img src="assets/readme/tour-light.webp" alt="Moving through the Notes, Timer, Clipboard and Shelf tabs while a timer runs"></picture></p>

Click the island and scroll sideways through the tabs:

* **Now Playing** for any app's media, with lyrics, seek, shuffle and repeat,
  and Spotify's own volume once you connect it
* **Sound**: switch the output device and set each app's volume
* **Home**: your [Home Assistant](https://www.home-assistant.io/) tiles
* **Weather** from Home Assistant or [Open-Meteo](https://open-meteo.com/):
  the next hours or days, with highs, lows and rain. Click an hour or a day
  for its details
* **System**: how busy the processor, graphics card, memory and disks are,
  each with its last minute, and the apps using the most. Click a tile for
  the last hour and the details behind it. When something needs a look (a
  drive nearly full, one app taking half the processor), a line says so at
  the top. Hover an app to end it; it asks once more before it does
* **Notes** and to-dos
* **Shelf**: drop files, text, links or images on the island to park them,
  then drag them back out anywhere. Each item shows how long it has been
  there, and hovering one shows what it is (its type, size or dimensions) and
  when it was added. Its bar downloads from a link (see
  [Downloads and conversion](#downloads-and-conversion))
* **Clipboard**: your Windows clipboard history (Win+V)
* **Timer**: tap a length or type one (`7m`, `1:30`, `1h 20m`). It counts down
  in the pill, keeps running through a restart, and can be paused or canceled
  from its row under the hovered or open island
* **Devices**: Bluetooth on and off, what's connected, and AirPods battery
* **Recent**: every notification, call and notice the island showed since
  Isola started

Settings -> Widgets lists the tabs: drag one by its grip to move it, or clear
its check to hide it. A tab shows only once it has something to show: Home
waits for Home Assistant, and Weather waits for a city or Home Assistant.

The time and date run along the top of the open island, as on a phone, with
the battery on the right on a laptop. Hover the time for your time zone, or
the battery for how long it has left. The song's hover card has the same row.
Settings -> Appearance turns it off.

| | |
|---|---|
| <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/media-dark.png"><img src="assets/readme/media-light.png" alt="Now Playing with a video playing in the browser" width="420"></picture> | <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/home-dark.png"><img src="assets/readme/home-light.png" alt="Home Assistant tiles" width="420"></picture> |
| <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/notes-dark.png"><img src="assets/readme/notes-light.png" alt="Notes and to-dos" width="420"></picture> | <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/timer-dark.png"><img src="assets/readme/timer-light.png" alt="A timer counting down" width="420"></picture> |
| <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/clipboard-dark.png"><img src="assets/readme/clipboard-light.png" alt="Clipboard history" width="420"></picture> | <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/devices-dark.png"><img src="assets/readme/devices-light.png" alt="Devices: AirPods battery per bud and case, and what's paired" width="420"></picture> |
| <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/weather-dark.png"><img src="assets/readme/weather-light.png" alt="Weather" width="420"></picture> | <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/system-dark.png"><img src="assets/readme/system-light.png" alt="The System tab: processor, graphics, memory and disk tiles over the busiest apps" width="420"></picture> |

### Downloads and conversion

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/downloads-dark.webp"><img src="assets/readme/downloads-light.webp" alt="A YouTube link pasted into the Shelf, found, downloaded and ready to open (the wait sped up)"></picture></p>

Paste a link into the bar on the Shelf tab, pick Video or Audio, and press
Enter. It works with YouTube and most other video and music sites. Its
progress shows in the pill while you do something else, and the file lands in
your Downloads folder, a folder you choose, or on the Shelf. Videos come as
MP4 up to 1080p (or the best there is), audio as MP3 or M4A.

Any video or song on the Shelf converts to MP4, MP3, GIF, M4A, WAV or WebM, or
to a smaller MP4, from the button on its tile. The launcher does both too:
`download` or `audio` followed by a link, `convert mp3`, and `downloads` for
the history.

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/shelf-dark.png"><img src="assets/readme/shelf-light.png" alt="The Downloads panel: one download finding its audio, one finished"></picture></p>

The work is done by [yt-dlp](https://github.com/yt-dlp/yt-dlp),
[FFmpeg](https://ffmpeg.org/) (the "essentials" build by
[Gyan](https://www.gyan.dev/ffmpeg/builds/)) and
[QuickJS](https://github.com/quickjs-ng/quickjs). They aren't in the installer:
Isola fetches them from each project's GitHub releases the first time you
download (about 130 MB), checks every file against the checksum GitHub
publishes, and updates them once a day. They sit in Isola's own folder and go
when you uninstall it. Download only what you have the right to keep.

### Touchscreens

On a touchscreen laptop, tap the island to open it. It stays open until you
leave it alone for a few seconds or swipe it up. Drag sliders and the song's
progress bar with a finger, scroll any list by dragging it, and swipe sideways
to change tabs or skip a song. Pull the island down to search. A tap that
lands just beside a button still presses it, and buttons that normally appear
on hover stay visible after a touch. Settings scrolls with a finger too.

### Make it your own

Either side of the resting island's eyes or clock can show the date, the
time, the battery, the weather, or how busy the processor, memory, graphics
card or network is. On Auto, the clock keeps the date and the weather beside
it, and the battery shows up only when it's low or charging. Hovering with
nothing playing shows the clock and the weather, how busy the computer is,
or (on Auto) the clock with a line when something needs a look, like a drive
nearly full.

Notch or floating pill, which tabs show, what pops up and for how long, the
sounds, the shortcuts, when it hides: it's all in Settings (the gear on the
dashboard, or the tray icon), and every change applies as you make it. The
search at the top of Settings (`Ctrl+F`) finds a setting by the words you'd
use: "fps", "keybind", "startup" or "screenshot", typos too. The results are
the settings themselves, so you can change one without leaving the search. Related choices
share a row: what the strip shows is a set of chips, each sound picker starts
with Off, and each shortcut sits with the feature it opens. Click the version
number in About to see what changed in each release. Every option is listed with its default in
[`isola.config.example.json`](isola.config.example.json).

Isola steps aside for fullscreen videos and games on its screen, and can slide
out of sight after a few quiet minutes. Right-click the island to hide it
yourself, or press `Ctrl+Alt+I`. To get it back, rest the pointer at the top
edge above it for a moment, or right-click there. Pointing at it only opens it
once the pointer settles, and never while you're dragging something or just
after you click near it, so it stays out of the way while you work at the top
of the screen.

## Light on your computer

Isola is one native program, compiled ahead of time, so there's no .NET or
other runtime to install. It runs as your user and doesn't need administrator
rights.

| At rest, measured on a 16-thread Ryzen laptop | |
|---|---|
| Memory | 30 to 40 MB working set |
| CPU, nothing moving | under 0.1% |
| CPU, music playing (the waveform moves) | about 0.4% |
| Download | 8 MB installer |
| On disk | 19 MB, plus 130 MB for the download tools once you use them |

It draws frames only while something moves, paced to your display, on the
power-saving GPU. The drifting glow and the waveform are what keep it drawing;
both can be turned off in Settings. The System tab and the hover card read
the computer's counters every 5 seconds, so the tab's last hour is ready when
you open it, and every second while the tab is open. With the tab hidden and
the hover card set to Clock, nothing reads them. A second, smaller process
(about 23 MB) watches over it, so Windows' own notification banners come
back if Isola ever stops (more on that [below](#what-it-changes-in-windows)).

## Works even better with

Both are optional.

* **[Everything](https://www.voidtools.com/)** searches your whole disk
  instantly. With it running, the launcher finds any file. Without it, Isola
  uses its own index of your apps and personal folders.
* **[MagicPods](https://apps.microsoft.com/detail/9P6SKKFKSHKM)** gives exact AirPods battery levels.
  Without it, Isola reads the AirPods' own Bluetooth broadcast, which reports
  battery in 10% steps.

Isola isn't affiliated with Everything, MagicPods, Apple, Spotify or Home
Assistant.

## Install

There are two ways to get Isola, both free and updated with every release.

**From the Microsoft Store.** [Get Isola Notch](https://apps.microsoft.com/detail/9NW22R7PVDQT?mode=direct)
(the Store name; "Isola" was taken), or run `winget install 9NW22R7PVDQT`. The
Store signs and updates it, and when an update is waiting in the Store, the
island says so; click the notice to open Isola's Store page. About
once a month a notice asks whether you'd leave a review; ignore it and it goes
away after 15 seconds. Once you've sent a review it stops asking.

**From GitHub.** This version updates itself from the releases here:

1. Download `IsolaSetup.exe` from the
   [latest release](https://github.com/Scriptily/isola-notch/releases/latest).
2. Run it. Windows may say it protected your computer, because the setup isn't
   code-signed (see the [code signing policy](CODE_SIGNING_POLICY.md)):
   choose **More info**, then **Run anyway**. Every release is built by GitHub
   Actions from the public source, and its notes link a
   [VirusTotal](https://www.virustotal.com/) scan of the setup and list
   anything it found.
3. The setup shows what it found on your computer, lets you choose options, and
   opens the island.

It installs for your account only (no administrator rights), adds Isola to the
Start menu, starts it when you sign in, and adds an uninstaller to Settings ->
Apps. Run the setup again any time to repair, update or uninstall.

**Switching between them.** Only one copy runs at a time, so each asks first
when it finds the other: the GitHub setup when Isola Notch is installed, and
Isola Notch the first time it opens next to a GitHub install. Choose
**Replace** and the other copy is removed, its sign-in start and shortcut
included. Your settings, notes and shelf come along unless you switch that off.

Isola needs Windows 11, or Windows 10 version 2004 or later. It's developed and
tested on Windows 11. On Windows 10 the setup installs the Segoe Fluent Icons
font for your account if it's missing.

Updates install themselves. Isola checks GitHub when it starts and once a day, and downloads
a new setup only from this repository's releases, then runs it only if the
file's SHA-256 matches both the release notes and GitHub's own record of it.

```powershell
IsolaSetup.exe              # the setup wizard
IsolaSetup.exe /silent      # no questions (add /nolaunch or /noautostart)
IsolaSetup.exe /uninstall   # asks whether to keep your settings
```

## Spotify volume

Windows can't reach the volume slider inside the Spotify app, so Isola uses
Spotify's Web API for it. That needs Spotify Premium and a free developer app
of your own, which takes about a minute. Settings -> Spotify walks you through
it:

1. In the [Spotify developer dashboard](https://developer.spotify.com/dashboard),
   create an app.
2. Add the redirect URI `http://127.0.0.1:4381/callback`, tick Web API, and save.
3. Paste the app's Client ID into Settings -> Spotify. No client secret is needed.
4. Press Connect and agree in the browser.

Spotify ends these sign-ins after six months. Isola shows the date and puts a
one-click Renew link under the slider in the last two weeks.

## Feedback

Found a bug or want something added? Use **Settings -> Feedback** in Isola
rather than a GitHub issue. Pick Feature request or Bug or glitch, write a
subject and what happened, and if you like, attach the log, with your
computer's specs (Windows, the processor, graphics, memory, drives and screens)
at its top and your name, folders and addresses taken out. It reaches the developer privately and gets a
report number. You can send one a day, so each one gets read.

Under the form, **Your feedback** lists what you've sent and what became of
each: open, planned, fixed, done, not planned, a duplicate, or couldn't be
reproduced, with the developer's reply when there is one. When the status
changes, the island tells you, at launch or while Isola is running. A change
has to stand for ten minutes first, and you only hear where it ended up, so a
report closed by mistake and reopened a minute later never reaches you.

Security problems go through
[private vulnerability reporting](https://github.com/Scriptily/isola-notch/security/advisories/new)
instead (see [SECURITY.md](SECURITY.md)).

## Privacy

Isola has no account, no telemetry and no analytics. It talks only to:

| Service | When | What it sends |
|---|---|---|
| Your Home Assistant | if you set it up | your token, to the address you entered |
| Open-Meteo | weather, if Home Assistant isn't the source | the city or coordinates you entered |
| Spotify | if you connect it | your sign-in, to read and set playback |
| LRCLIB | lyrics on, when you hover or open the island on a song | the song's title, artist, album and length |
| GitHub | update checks when Isola starts and once a day; with downloads on, the download tools' releases at the same times; the release notes when you open What's new | nothing about you |
| The site a link points to | when you download from a link | the link, as a browser would, without your sign-ins |
| Isola's feedback service | when you open Settings -> Feedback, to see whether it's open (nothing about you); when you press Send feedback; and, once you've sent some, every few hours to see what became of it | what you wrote, a one-way ID made from your computer, the app and Windows versions, and the log if you attach it; to list your reports, only the one-way number |

Notifications, media, the clipboard and Bluetooth are read on your computer and stay
there. Your settings, notes, the shelf's list, the Spotify sign-in and Isola's
other files are encrypted with Windows' data protection for your account, so a
copy is useless anywhere else, and a file changed outside Isola isn't trusted.
The log records which app a notification came from, never who sent it or what
it said; it leaves out your account and computer names, your folders and the
Home Assistant address, and names songs and searches only by a fingerprint.
The detailed log is off unless you turn it on.

Your settings, notes and shelf live in `%LOCALAPPDATA%\Isola`. The full
[privacy policy](PRIVACY.md) lists everything and how to turn each part off.

## What it changes in Windows

So that each notification appears once, Isola turns off Windows' own banner
and chime for each app while it's showing notifications itself. It writes the
original values to a journal first and puts them back whenever it stops showing
notifications: when you turn the setting off, when a fullscreen app is in front,
on quit, on sign-out, and if Isola crashes or is ended from Task Manager. Apps
you had already silenced stay silenced, and an app whose notifications only it
can act on (Git's updater) keeps Windows' banner. You can turn this off in
Settings -> Notifications -> Hide Windows' own popups.

While "Start with Windows" is on, it adds a sign-in task for your account (or
a Run entry, if the task can't be added).
The uninstaller removes all of it and restores anything still in the journal.

If you press Allow next to "Count frames per second" (Settings ->
Games), Windows asks for an administrator's OK and adds your account to its
Performance Log Users group, so Isola can read the frame events Windows
records (the Xbox Game Bar's counter asks for the same). Isola never changes
it otherwise, and uninstalling doesn't remove you from the group, since other
tools may rely on it. Remove it in Computer Management -> Local Users and
Groups if you want to.

The Microsoft Store version does the same. Windows keeps a packaged app's
registry changes private, so the Store version makes these changes through a
copy of Isola in its data folder, outside the package. That copy also runs the
watcher, so the popups come back even if Isola is uninstalled while it's
running.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and, for the
native build, the Visual Studio Build Tools with the C++ workload.

```powershell
dotnet run                  # run it from the project folder
.\build.ps1                 # run the tests, then build dist\IsolaSetup.exe
cd tests; dotnet run        # just the tests
```

Run from the project folder, Isola keeps its settings and log beside the
project, never registers itself for startup, and never updates itself, so a
development copy and an installed one don't interfere. Only one runs at a time.

The source is C# drawn with Direct2D into a DirectComposition swap chain:
`src/App` (startup, settings, setup wizard), `src/Island` (the state machine,
pages and launcher), `src/Render` (springs and drawing), `src/Services` (media,
audio, Bluetooth, Home Assistant, search, updates) and `src/Shell` (windows,
displays, fullscreen). The tests run the real code against simulated windows,
displays, clocks, Bluetooth and Home Assistant; see
[`tests/README.md`](tests/README.md).

## Known limits

* A window that Task Manager sets to "Always on top" can cover the island.
  Only apps signed for UI Access can sit above those.
* The touch keyboard doesn't open by itself for Isola's search and text
  boxes. On a tablet with no keyboard attached, open it from the taskbar.
* Windows only. There's no macOS or Linux version.

## Support Isola

Isola is free and always will be. If it's become part of your day and you'd
like to say thanks, you can
[sponsor its development on GitHub](https://github.com/sponsors/Scriptily?frequency=one-time&sponsor=Scriptily),
once or monthly. It also has a link in Settings -> About.

## License

[GPL-3.0](LICENSE). Isola is free, and so is any version of it that someone
else shares.
