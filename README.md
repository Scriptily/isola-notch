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

Isola is a Dynamic Island for Windows. It sits at the top of your screen, as a
notch that blends into the edge or a floating pill, and shows what's going on:
the song playing with its lyrics, a text or a call, your next meeting, a
download, a timer. Hover it for a glance, click it for its tabs, and press
`Alt+Space` for a launcher.

## Why Isola

* **Free.** No trial, no Pro tier, no ads, no account.
* **Light.** One native program, about 35 MB of memory and under 0.1% CPU at
  rest. [The numbers](#light-on-your-computer).
* **Open source.** GPL-3.0. Every release is built in public by GitHub
  Actions and scanned on VirusTotal, with the report in its notes.
* **Private.** No account, no usage tracking. What goes online is listed in
  [Privacy](#privacy), and each part can be turned off.
* **Works on its own.** Nothing else to install. It finds your music,
  notifications and devices by itself, and follows Windows for the clock and
  temperature. Every setting applies the moment you change it.

## What it does

### Music and lyrics

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/music-dark.webp"><img src="assets/readme/music-light.webp" alt="Hovering a song in the pill shows its lyrics; skipping brings in the next song and its first line"></picture></p>

Spotify, YouTube in a browser, Apple Music or any other player shows in the
pill with its cover and a visualizer that moves with that app's sound. Hover
for the lyrics, or open Now Playing to seek, skip, shuffle and repeat. The
line being sung lights up word by word. Lyrics come from
[LRCLIB](https://lrclib.net), only when they match the song exactly. Ads in a
browser video don't take over the island.

### Notifications and calls

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/popups-dark.webp"><img src="assets/readme/popups-light.webp" alt="A message, an incoming call from a phone, then AirPods connecting with each bud's battery"></picture></p>

Notifications show with their app's icon, their buttons and a reply box where
the app has one. Clicking one does what clicking Windows' banner would, or
only closes it if you'd rather (Settings -> Notifications -> Clicking a
notification). Texts and calls from your phone come through Phone Link. Codes
get a Copy button. Bluetooth devices show their battery as they connect, AirPods
per bud and case.

Every app that notifies you joins a list in Settings -> Notifications -> Apps, the
ones on your phone too, where you turn each on or off. One that's off doesn't pop up in Windows either.

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/announce-dark.webp"><img src="assets/readme/announce-light.webp" alt="A message, a call and a meeting arrive on the island, with the sentence Isola says out loud for each lighting up below: Sam just messaged you on Discord, Mia Reyes is calling, Design review starts in 10 minutes"></picture></p>

Isola can also read notifications out loud after the chime, in one of 37 voices
and eight languages (Settings -> Notifications -> Announce notifications). It
says who's calling, and speaks up for timers, reminders and events. You choose
which apps it reads and how loud it is. The
voice is made on your PC. It's off until you turn it on, then downloads about 31 MB.

Calls in Discord, Teams, Zoom or a browser meeting show the app and how long
you've been on, with a microphone button. `Ctrl+Alt+M` mutes you in every app
at once, even from a fullscreen game.

Turn on "While you're focused" and notices that arrive while you watch, listen
or play wait in Recent, then come back as one summary.

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/focus-dark.webp"><img src="assets/readme/focus-light.webp" alt="A song plays in the pill; when it's paused, the three notices that waited come back as one summary"></picture></p>

### Themes

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/themes-dark.webp"><img src="assets/readme/themes-light.webp" alt="The six themes on the notch: Aurora, Sea glass, Halo, Tinted, Graphite and Ink"></picture></p>

Six looks under Settings -> Appearance -> Theme. **Aurora** has colored light
rising from the lower edge, taken from the song's cover or a palette you
pick. **Sea glass** is frosted, with what's behind it showing through.
**Halo** draws a thin line of light around the edge, **Tinted** takes on the
glow's colors, **Graphite** is a raised dark grey, and **Ink** is black and
white throughout, with only warnings left in red. The island's accents, like
the song's controls and the tiles that are on, take the glow's colors too.
Sea glass turns solid over a game, unless you turn on Settings -> Games ->
Frosted glass over games.

### Tabs

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/tour-dark.webp"><img src="assets/readme/tour-light.webp" alt="Moving through the Reminders, Timer, Clipboard and Shelf tabs while a timer runs"></picture></p>

Click the island and scroll sideways through its tabs:

* **Now Playing**: cover, seek, lyrics, and Spotify's own volume if you
  [connect it](#spotify-volume)
* **Sound**: your speakers, your microphone and each app, with a volume, a
  mute and a live level for each; double-click a device for its properties
* **Home**: your [Home Assistant](https://www.home-assistant.io/) lights,
  scenes, climate, locks and sensors as tiles
* **Weather** from Home Assistant or [Open-Meteo](https://open-meteo.com/)
* **Calendar**: the week from your calendar's iCal link, a notice before each
  meeting and a Join button for Teams, Zoom, Meet and Webex
* **System**: processor, graphics, memory and disks, the busiest apps, and a
  line when something needs a look
* **Controls**: Wi-Fi, Focus, night light, the power mode and brightness
* **Reminders**: to-dos, and a reminder for any with a time in it ("call Sam
  at 5"), or one picked from the quick times
* **Shelf**: drop files, text, links or pictures from a web page on it, and
  drag them out again later, one or several together
* **Downloads**: videos or their sound, from one link or a whole list
* **Convert**: drop files to turn them into another format, make them
  smaller, or zip them
* **Clipboard**: your clipboard history, with pins and search
* **Timer**: a timer, focus sessions with breaks, and a stopwatch
* **Mirror**: your camera, to check yourself before a call. The camera is on
  only while the tab is open
* **Devices**: Bluetooth and AirPods battery
* **Recent**: every notice the island showed since Isola started. Click a
  notification to open it

Reorder or hide tabs under Settings -> Widgets. A tab shows up once it's set
up.

| | |
|---|---|
| <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/media-dark.png"><img src="assets/readme/media-light.png" alt="Now Playing with a video playing in the browser" width="420"></picture> | <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/calendar-dark.png"><img src="assets/readme/calendar-light.png" alt="The Calendar tab: the next meeting with a Join button, then the rest of the week" width="420"></picture> |
| <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/system-dark.png"><img src="assets/readme/system-light.png" alt="The System tab: processor, graphics, memory and disk tiles over the busiest apps" width="420"></picture> | <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/controls-dark.png"><img src="assets/readme/controls-light.png" alt="The Controls tab: Wi-Fi, Focus, night light and the power mode over a brightness slider" width="420"></picture> |
| <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/home-dark.png"><img src="assets/readme/home-light.png" alt="Home Assistant tiles" width="420"></picture> | <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/weather-dark.png"><img src="assets/readme/weather-light.png" alt="Weather" width="420"></picture> |
| <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/notes-dark.png"><img src="assets/readme/notes-light.png" alt="Reminders and to-dos" width="420"></picture> | <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/timer-dark.png"><img src="assets/readme/timer-light.png" alt="A timer counting down" width="420"></picture> |
| <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/shelf-dark.png"><img src="assets/readme/shelf-light.png" alt="The Shelf: a picture, a video, a song, a link and a note as tiles, each with its type and size" width="420"></picture> | <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/convert-dark.png"><img src="assets/readme/convert-light.png" alt="The Convert tab: two videos ready, with Compress picked and WebM, GIF, MP3, M4A, WAV and ZIP to choose from" width="420"></picture> |
| <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/clipboard-dark.png"><img src="assets/readme/clipboard-light.png" alt="Clipboard history" width="420"></picture> | <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/devices-dark.png"><img src="assets/readme/devices-light.png" alt="Devices: AirPods battery per bud and case, and what's paired" width="420"></picture> |

### Search and quick answers

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/search-dark.webp"><img src="assets/readme/search-light.webp" alt="The launcher opens with six pinned apps in a row; typing who is ada lovelace brings a Wikipedia answer and Google suggestions"></picture></p>

`Alt+Space`, or pulling the island down, opens a launcher. It finds apps
(type a few letters, or their first letters: `tm` for Task Manager) and the
files in your own folders, which Isola indexes itself. It learns what you
open: pick something for `bud` once and it comes first the next time you
type `bud`. It also answers math (`15% of 80`), units (`10 km to mi`), colors and
time zones as you type. Over 60 commands cover power, Windows settings and
Isola itself: `note buy milk`, `timer 10m`, `vol 40`, `convert clip to gif`,
`teleprompter`. Pin up to six apps there and open them with `Ctrl+1` to
`Ctrl+6`. Type `help` for the full list.

With web answers on (off at first), it also suggests Google searches and
answers definitions, translations and "who is" questions without opening a
browser.

### A better clipboard and emoji panel

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/panel-dark.webp"><img src="assets/readme/panel-light.webp" alt="Writing an email: Win+V opens Isola's clipboard history at the text cursor and a link is pasted from it, then Win+. opens the emoji and typing party finds the one that's inserted"></picture></p>

`Win+V` opens Isola's panel in place of Windows', where you're typing, on any
screen and over any app. Pick with the arrows, press Enter, and it's pasted
where you were typing. It does what Windows' clipboard history can't:

* **Search.** Start typing to find something you copied.
* **Paste several at once.** Mark texts and links with Shift and the arrows.
* **Paste again and again.** `Shift+click` pastes an item and keeps the panel open
  for the next one.
* **Paste another way** with `Ctrl+E`: a link without its tracking, text on one
  line, tidy JSON, a color in another format, or the text inside a picture.
* **Files too,** next to text, links, colors and pictures.
* **See where it's from.** An item's details show the app you copied it in.
* **Undo.** `Ctrl+Z` brings back what you deleted.

`Ctrl+1` to `Ctrl+9` paste one of the first nine, and `Ctrl+P` pins. `Win+.`
opens the same panel on emoji, kaomoji and symbols, found by what people call
them ("lol", "ship it").

Copied passwords, tokens and card numbers are blurred until you rest the pointer
on them for a second.

Prefer Windows' own `Win+V` and `Win+.`? Give either one back and Isola's panel
opens with `Win+Alt+V` and `Win+Alt+.`. You can also have it open at the pointer,
or turn it off (Settings -> Clipboard & Emoji). It opens over borderless games
and stays out of exclusive fullscreen ones. The history is gone after a restart
unless you turn on "Save the clipboard history", which saves it encrypted for 30
days, or as long as you choose.

### Windows that hold together

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/arrange-dark.webp"><img src="assets/readme/arrange-light.webp" alt="A chat is dragged slowly toward a web page: glass comes out of both windows, bends across and joins. Let go, the chat stands beside the page at its height, the edge between them resizes both, and thrown to the left it slides to the side of the screen"></picture></p>

Isola arranges your windows (Settings -> Windows -> Arrange windows with Isola
turns it off). Bring one slowly to another: glass comes out of both, bends across
and joins. Let go, and the window moves up beside the other at the
same height, with one outline around the two.

Joined windows act as one. Drag the edge between them and both change size. Click
one and the others come forward. Pull one away and it keeps the size it
has. Windows also stick one above the other, and line up with one they lie over.

| While dragging a window | |
| --- | --- |
| To a side, a corner or the top | Half the screen, a quarter, or all of it |
| To the top middle | Six layouts to drop it into, under the island |
| Let go in motion | It slides on and sticks to what it meets |
| `Ctrl` | Nothing sticks |
| `Shift`, held from the start | The joined windows come along |
| `Esc` | Back to where it was |

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/layouts-dark.webp"><img src="assets/readme/layouts-light.webp" alt="A window dragged to the top middle brings up six layouts under the island. Dropped into one, it takes two thirds of the screen, Isola offers the other windows for the rest, and Win and the up arrow makes room for a third"></picture></p>

`Win` and the arrow keys do it from the keyboard: halves, quarters, all of the
screen and back. The same arrow again goes to the next screen, or with one screen
to a third and two thirds. When space is left beside a window, Isola offers your
other windows for it; "Suggest a window to put beside it" in Settings -> Windows
turns that off. On a touchscreen a finger does what the mouse does.

Dragging a game's window is left alone, and programs running as administrator are
never moved. With Reduce motion on (Settings -> Appearance), the glass is a thin
outline that holds still, and windows go to their places without sliding.

Windows' own snapping and its layouts stand aside meanwhile. Turn Isola's off, or
quit Isola, and they're back as you had them.

### A better Alt+Tab

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/switcher-dark.webp"><img src="assets/readme/switcher-light.webp" alt="Alt+Tab opens the switcher with a live picture of every window and the desktops above them: Tab goes on to a playing video, typing kyo finds a travel page, and Space puts it side by side with the trip plan"></picture></p>

Isola's window switcher takes the place of Windows' `Alt+Tab` (Settings ->
Windows -> Isola's window switcher turns it off). It opens on the
screen your pointer is on, finds a window as you type, and arranges them without
letting go of Alt. Your windows are shown live, the last one you used first, with
your desktops above them if you have more than one.

`Win+Alt+Tab` lists only the windows on that screen, and `Ctrl+Alt+Tab` stays
open when you let go. Click a window to go to it, or point at it and click its X
to close it, or its pin to always have it listed first. A quick `Alt+Tab` goes
back to the window you were in before. With a window pinned, press it again
within a second and it goes on along the list. In Settings you can swap which
shortcut does which, or have the switcher always open on your main screen.

Keep holding Alt to do more:

| Keys | |
| --- | --- |
| Letters | Find a window by its name or app |
| `1` to `9` | Go straight to one |
| `Space` | Put it side by side with the one you're in, or mark up to six to share the screen |
| `Shift+Up`, `Shift+Down` | Keep it on top, or put it away |
| `Shift+Left`, `Shift+Right` | Move it to another screen |
| `Ctrl+Left`, `Ctrl+Right` | Look at another desktop |
| `Ctrl+P` | Pin it to the front of the list, up to three |
| `Delete` | Close it |
| `F1` | All the keys |

Alt and the key above Tab go through the windows of the app you're in. In an
exclusive fullscreen game, or next to an anti-cheat, Alt+Tab stays Windows' own.
It's also Windows' own while a program running as administrator, or one that has
stopped responding, is in front: Windows keeps those keys from other apps.

### Screenshots, recordings, text and colors

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/capture-dark.webp"><img src="assets/readme/capture-light.webp" alt="Capture mode over a window: an area dragged out, a box and a note drawn on it, an email address pixelated, the box moved and recolored, then the screenshot taken; then copying a paragraph's text, picking a color from a chart, and recording part of the window with its red frame and Stop bar"></picture></p>

`Ctrl+Alt+F1` freezes the screen for a screenshot. Drag an area or click a
window, draw on it (arrows, boxes, text, pixelate, blur), and take it: it's
copied, and saved in `Pictures\Isola`. Other modes record a video or GIF of an area with sound
(`Ctrl+Alt+F2`), copy the text in an area (`Ctrl+Alt+F3`, read offline by
Windows), or pick a color (`Ctrl+Alt+F4`). The island stays out of all of it.
`Win+V`, `Win+.` and Isola's window switcher work over a screenshot too, and what
you paste goes on it as text.
If the PC loses power while you're recording, Isola finishes the recording the
next time it starts.
Recordings are saved in `Videos\Isola`. Settings -> Capture changes either folder.
Change any shortcut in Settings: click it and press the keys.

### While you play

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/strip-dark.webp"><img src="assets/readme/strip-light.webp" alt="The performance strip across the top of the screen: frames a second, CPU and GPU use and temperature, memory, network speed and the time, each over a faint graph, with the playing song in a smaller notch under it"></picture></p>

In a game, the island becomes a slim strip: frames a second, processor,
graphics, memory and the time, each over a graph of its last minute.
Temperatures, network, disk and battery can join them. Your song and any
notification hang under it, and the theme's glow stays on, holding still. If the
game is on another screen, the strip goes there while you play. Nothing is
injected into the game, so anti-cheat isn't touched. It shows over borderless
fullscreen games too. Over Minecraft's F11 that adds a little input delay, and
you can turn it off. A game set to exclusive fullscreen keeps the screen to
itself, so Isola stays out of its way. `Ctrl+Alt+F` shows or hides it.

### Downloads and conversion

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/downloads-dark.webp"><img src="assets/readme/downloads-light.webp" alt="A link pasted into the Downloads tab, found, downloaded and ready to open (the wait sped up)"></picture></p>

Paste a link from YouTube or most video and music sites into the Downloads
tab and save it as video or audio. Paste several and they all start. A
download that loses its connection waits and carries on, and one that was
running when Isola closed goes on the next time it starts. Downloads from
Chrome, Edge, Firefox and Opera show in the pill too.

The Convert tab takes files dropped on it, pasted, picked from a folder or
taken from the Shelf, and offers what suits them: a video becomes an MP4,
WebM, GIF or just its sound, a song an MP3, M4A, WAV or FLAC, a picture a
PNG, JPG, WebP or icon. Compress makes any of them smaller, and ZIP puts
several in one archive. Drag files over the Shelf to send them either way.
Pictures and ZIPs are made by Windows itself; the rest uses
[yt-dlp](https://github.com/yt-dlp/yt-dlp), [FFmpeg](https://ffmpeg.org/) and
[QuickJS](https://github.com/quickjs-ng/quickjs). Isola downloads them from
GitHub by itself, checked against their checksums, and keeps them up to date.
Settings -> Downloads removes them. Download only what you have the right to keep.

### Teleprompter

Type `teleprompter` in the launcher and your script scrolls up right under
the camera. Paste it, drop a text file on it, or pick a note or text file
from the Shelf.
Space pauses and the arrow keys change the pace. Notices wait until you're
done.

### AI coding agents

Claude Code, Codex and Cursor show a pill while they work and a notice when
they finish or need you. When Claude Code or Codex asks to run a command or
edit a file, you can Allow or Deny it from the island. Connect them under
Settings -> Notifications -> AI coding agents. Other tools can report through
`Isola.exe agent-event`.

### Notices from scripts

`Isola.exe notify "Backup done" "212 files"` shows a notice on the island.
It's off until you turn it on (Settings -> Notifications -> Scripts), and only
your own Windows account can send one.

### Make it your own

Notch or pill, the theme, what sits beside the resting island, what pops up and
for how long, sounds, shortcuts: it's all in Settings, which has its own search
(`Ctrl+F`). Scroll over the island to change the volume, or hold Shift and
scroll over any slider on it. Right-click the island or press `Ctrl+Alt+I` to
hide it. If it covers something you need, tap `Ctrl` while pointing at it or
shake the mouse across it, and it moves out of the way until you're done, quiet
if it was ringing or reading something out. It also makes room by itself while
you type in a box behind it. Prefer the keyboard? `Win+Alt+I` opens the island,
and the arrows, Tab, Enter and Esc work everything on it, in Settings too. Shift
with Left or Right changes a slider. It steps aside for fullscreen videos and
games, and Settings -> Behavior can keep it out of screen shares and recordings.

The resting eyes are good company. They watch the pointer, smile when you
stroke them, get dizzy when you circle them, and react to what happens on
your PC. Or show a clock there, or nothing.

On a touchscreen, tap to open it, swipe to change tabs, and pull it down to
search. Press and hold an item for its menu, or hold and pull to drag it out.
Capture mode works with a finger or a pen too.

## Light on your computer

Isola is one native program with no runtime to install, and runs without
administrator rights.

| At rest, measured on a 16-thread Ryzen laptop | |
|---|---|
| Memory | 25 to 50 MB |
| CPU, nothing moving | under 0.1% |
| CPU, music playing | about 0.4% |
| Download | 15 MB installer |
| On disk | 23 MB, plus 130 MB for the download tools |

It draws only while something moves, on the power-saving graphics chip. A
second, small process makes sure Windows' own notification banners come back
if Isola ever stops.

## Install

**Microsoft Store:** [Get Isola - Notch for Windows](https://apps.microsoft.com/detail/9NW22R7PVDQT?mode=direct),
or `winget install 9NW22R7PVDQT`. The Store signs and updates it.

**GitHub:** download `IsolaSetup.exe` from the
[latest release](https://github.com/Scriptily/isola-notch/releases/latest) and
run it. Windows may warn that it protected your computer, because the setup
isn't code-signed ([why](CODE_SIGNING_POLICY.md)): choose **More info**, then
**Run anyway**. It installs for your account only and updates itself from this
repository's releases, checking each download's SHA-256 against GitHub.

```powershell
IsolaSetup.exe              # the setup wizard
IsolaSetup.exe /silent      # no questions (add /nolaunch or /noautostart)
IsolaSetup.exe /uninstall   # the wizard, on Repair / Uninstall
IsolaSetup.exe /uninstall /silent   # removes it, keeping your settings (add /wipe to remove them too)
```

Uninstall in Windows' Settings -> Apps (or Control Panel) opens the same
wizard page, with Uninstall chosen. Modify opens it with Repair chosen.

Only one copy runs at a time. Installing one version over the other offers to
replace it, settings, notes and shelf included.

Isola needs Windows 11, or Windows 10 version 2004 or later.

## Spotify volume

Windows can't reach Spotify's own volume slider, so Isola uses Spotify's Web
API. That needs Spotify Premium and a free developer app of your own:

1. In the [Spotify developer dashboard](https://developer.spotify.com/dashboard),
   create an app.
2. Add the redirect URI `http://127.0.0.1:4381/callback`, tick Web API, and save.
3. Paste its Client ID into Settings -> Spotify and press Connect.

Spotify ends the sign-in after six months; Isola shows a Renew link before then.

## Feedback

Use **Settings -> Feedback** for bugs and ideas. It reaches the developer
privately, can include the log with your name and folders taken out, and lists
what you've sent with what became of each. The island tells you when a status
changes.

Security problems go through
[private vulnerability reporting](https://github.com/Scriptily/isola-notch/security/advisories/new)
(see [SECURITY.md](SECURITY.md)).

## Privacy

Isola has no account, no usage tracking and no analytics. Notifications, media,
the clipboard, the camera and Bluetooth stay on your computer. Your settings
and notes are encrypted to your Windows account. If Isola crashes, it sends the
developer a report with personal details removed, unless you turn off
Settings -> About -> Send crash reports. It talks only to:

| Service | When |
|---|---|
| Your Home Assistant | if you set it up |
| Open-Meteo | for weather, if Home Assistant isn't the source |
| Your calendar's host | while Calendar is on, every ten minutes |
| Spotify | if you connect it |
| LRCLIB | for lyrics, once per song |
| GitHub | update checks, the download tools, and What's new |
| Google, Wikipedia, Free Dictionary | only with web answers on, for what you typed |
| Hugging Face, PyPI | for the voices, if you turn on Announce notifications |
| The site a link points to | when you download from it |
| Isola's feedback service | when you send feedback or open its page, and after a crash |

[PRIVACY.md](PRIVACY.md) lists exactly what each one gets and how to turn it
off.

## What it changes in Windows

* While Isola shows notifications, it turns off Windows' own banner and chime
  for each app, and puts them back when it stops, quits, crashes or is
  uninstalled. This is on from the start, and the island says so once, with a
  button to undo it. Turning off Settings -> Notifications -> Show
  notifications in the island brings Windows' popups back too.
* "Start with Windows" adds a sign-in task for your account.
* Frames a second need no permission in most games. If Windows hides a game's
  frames, Settings -> Games offers "Count frames in every game", which adds your
  account to Windows' Performance Log Users group, after an administrator's OK.
  Uninstalling leaves the group as it is.
* Connecting an AI coding agent adds Isola's hooks to that agent's settings,
  and disconnecting takes them out.

The uninstaller removes the rest.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and, for the
native build, the Visual Studio Build Tools with the C++ workload.

```powershell
dotnet run                  # run it from the project folder
.\build.ps1                 # run the tests, then build dist\IsolaSetup.exe
cd tests; dotnet run        # just the tests
```

A copy run from the project folder keeps its settings beside the project and
never registers itself or updates itself. The source is C# drawn with
Direct2D and DirectComposition; the tests drive the real code against
simulated windows, displays, clocks and devices
([`tests/README.md`](tests/README.md)).

## Known limits

* A window set to "Always on top" by Task Manager can cover the island.
* Windows only.

## Support Isola

Isola is free and always will be. If you'd like to say thanks, you can
[sponsor it on GitHub](https://github.com/sponsors/Scriptily?frequency=one-time&sponsor=Scriptily).

## License

[GPL-3.0](LICENSE). Isola isn't affiliated with Apple, Spotify or Home Assistant.

The emoji names and search words come from Unicode, under the
[Unicode License](https://www.unicode.org/license.txt).

Sticking and sliding windows are modeled on
[Slick Window Arrangement](https://github.com/ramensoftware/windhawk-mods/blob/main/mods/slick-window-arrangement.wh.cpp)
by m417z (GPL-3.0).

The announcing voices are [Kitten TTS 2 Nano](https://huggingface.co/KittenML/kitten-tts-2-nano)
(Apache-2.0). They run on [ONNX Runtime](https://github.com/microsoft/onnxruntime) (MIT) with
[eSpeak NG](https://github.com/espeak-ng/espeak-ng) (GPL-3.0) and the word lists of
[misaki](https://github.com/hexgrad/misaki) (Apache-2.0).
