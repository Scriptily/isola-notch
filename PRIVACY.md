# Privacy policy

Isola has no account, no usage tracking, no analytics and no ads. Nobody, including
the people who make it, is told how you use it. When Isola crashes or an
antivirus stops it, it sends the developer a crash report with personal details
removed. You can turn that off in Settings -> About -> Send crash reports, and the
[table below](#what-it-sends-and-where) says what's in one.

## What stays on your computer

Isola reads these on your computer to show them in the island, and never sends them
anywhere:

- Notifications and Phone Link calls (the app, the sender and the message).
  A one-time code you copy from one is kept out of Windows' clipboard history,
  its cloud clipboard and Isola's own Clipboard tab. What a click on one does
  and its buttons are read from Windows' own notification database on your
  computer (read-only, just that notification), so a click in the island can do
  what Windows' banner would. Isola also watches that database's folder for
  changes, to know the moment one arrives. The names of the apps that notified
  you, and the day each last did, are kept in Isola's encrypted settings for the
  list in Settings -> Notifications -> Apps, never what they said
- With Settings -> Notifications -> Announce notifications on (it's off by
  default), the app, title and, if you chose it, the message, to say them out loud,
  and who's calling, your reminders and events, unless you turn those off. The voice is
  made on your PC by a helper of Isola's own. What it says is never sent, saved or
  written to the log. Codes and passwords it recognizes aren't said
- What's playing in your media apps, and the cover art
- How loud each playing media app is, so the waveform follows its own sound.
  Isola listens to the app's audio for that and keeps only its loudness:
  nothing is recorded, saved or sent
- Your clipboard history (Win+V), while the clipboard panel or the Clipboard
  tab is on, and what you pin there, each with the name and program file of the app it was copied from
  (never a window's title or a page's address). Pictures too big for Windows' own history are read from the clipboard by Isola. The history is kept in memory and gone after a restart. With
  Settings -> Clipboard & Emoji -> Save the clipboard history on (it's off by default),
  the text and pictures in it, and those apps, are also saved in Isola's folder, encrypted, until
  you delete them, turn the setting (or both the panel and the tab) off, or 30 days have passed since you last
  copied them (you can choose 1, 7 or 14 days, or never). What an app marks as private, as
  password managers and Chrome's Incognito windows do, is never kept. To blur passwords and keys in
  these lists and on the shelf, Isola looks at the copied text on this PC; what it
  recognizes isn't saved or sent
- The keys you press while the clipboard and emoji panel is open, so it can be
  worked without taking the focus from the app you're in. With Win+V or Win+.
  set to open it, as they are at first, Isola also watches the keyboard for those two shortcuts the
  rest of the time. No key is saved or logged. When the panel opens, Isola asks
  Windows where the text cursor is, to open there. The emoji you used last are
  saved, encrypted, to list them first
- Where the text cursor is and which window is in front, while you type in a window
  that reaches under the island, and whether `Ctrl` is tapped on it, so the island
  can move out of the way. Isola looks only at the cursor's place, never at what
  you type, and saves none of it. Settings -> Behavior turns this off
- While you choose a shortcut in Settings: the keys you press, and which shortcuts a
  running AutoHotkey script or PowerToys already uses, read from their own files
  on this PC. Nothing of it is saved
- The names, icons and pictures of your open windows, and your desktops, while the
  window switcher is open (Settings -> Windows turns it off). While it's on, Isola
  watches the keyboard for Alt+Tab, and reads what you type only while the
  switcher is open. Nothing of it is saved. The pictures are drawn by Windows
- Where your open windows are and how big, and the pointer while you drag one, while
  Arrange windows with Isola is on (Settings -> Windows turns it off). It watches the
  keyboard for the Windows key with an arrow. Nothing of it is saved
- Bluetooth devices and battery levels, including AirPods
- The files you drop on the shelf (a copy is kept in Isola's own folder when
  the original sits in a temporary folder or comes from a web page or an email,
  and goes to the Recycle Bin when you remove it), your notes and reminders,
  your timer and stopwatch, and the apps you pin to the launcher
- The names and sizes of files your browser is downloading to your Downloads
  folder, while it downloads (Settings -> Live Activities -> Browser
  downloads). Finished ones join the download history; nothing is read from
  the browser itself
- Wi-Fi, Bluetooth, Windows' Focus, the power mode and the built-in screen's
  brightness, for the Controls tab, read from Windows and switched only when
  you press them
- The screen, only when you start a capture (a screenshot, a recording,
  copying text or picking a color). Screenshots go to your clipboard and
  `Pictures\Isola`, recordings to your clipboard and `Videos\Isola`, or to the
  folders you pick in Settings -> Capture. A recording is made by Isola's own
  copy of FFmpeg on your PC, and text is read by Windows' own text recognition
  on your PC. Isola sends none of it anywhere. If you've set OneDrive or another
  program to back up those folders, it uploads what's in them, these files too
- The computer's sound, only while you record a video with "Record the
  computer's sound" on (Settings -> Capture): every app's but Isola's own,
  written to a temporary file on your PC, joined into the recording and then
  deleted (after a crash or a power cut, at Isola's next start). Nothing is sent
  anywhere
- Search results from your apps and folders, from Isola's own index on your PC
- Which apps are using a camera or recording from a microphone (as Windows
  reports it, the same as its own in-use indicators), to name them as they
  start and stop (Settings -> Notifications -> Privacy)
- How loud your microphone is, only if you tap "Show live level" in the Sound
  tab (or turn on Settings -> Widgets -> Microphone level, off by default) and
  only while that tab is open. Windows measures the loudness only while something
  listens, so Isola opens the microphone and drops what comes in without
  reading it: nothing is recorded, saved or sent. Windows shows the microphone as
  in use meanwhile. Isola lets go of it when you leave the tab, close the island or
  mute it, and never opens a Bluetooth microphone. If an app is already using the
  microphone, Isola reads the loudness from Windows without opening it. It
  doesn't use the microphone for anything else
- The text you copied, when you open the teleprompter (or press Ctrl+V in
  it), to show it. It's kept only while the teleprompter is open
- Your camera's picture, only if you turn on the Mirror (Settings -> Widgets
  -> Tools, off by default) and only while its tab is open on the island. It's
  shown and dropped frame by frame: never saved, recorded or sent. The camera
  is let go the moment you leave the tab or the island closes. Isola reads
  Windows' camera privacy settings (not the camera) to grey the switch out
  when the camera is blocked
- The computer's load for the System tab, the performance strip and the
  optional struggling-computer notices: processor, graphics, memory, disk and
  network use, temperatures, the battery, and which apps use the most. They're
  kept in memory for the tab's last hour and never written to disk
- Notices from your own scripts (`Isola.exe notify`), if Settings ->
  Notifications -> Scripts is on. They come through a named pipe that only your
  Windows account can open. Isola doesn't listen on the network
- What your AI coding agents report through their hooks, if Settings ->
  Notifications -> AI coding agents is on and you connected the agent: when it
  starts and finishes a task, its last message, the project folder's name, and
  the command or file it asks to use. It comes through a named pipe only your
  Windows account can open, stays in Recent while Isola runs, and is never
  written to disk or the log (the log names only the agent and what kind of
  thing it asked for). Connecting an agent adds Isola's hooks to that agent's own settings
  file (`.claude\settings.json`, `.codex\hooks.json` or `.cursor\hooks.json`
  in your user folder), and disconnecting takes them out, leaving the rest of
  the file as it was

Your settings, notes, shelf and log are stored in `%LOCALAPPDATA%\Isola` for
your Windows account only. Everything Isola keeps there for itself (the
settings, notes, the shelf's list, clipboard pins, the clipboard history if you
chose to keep it, the Spotify sign-in, the
timer and stopwatch, the download history, what the launcher has learned from
what you open, and its smaller state files) is encrypted with Windows' data protection
for your account, so a copy can't be read on another account or PC, and a file
changed outside Isola is set aside rather than trusted. Beside the settings,
notes and other lists (but not the clipboard history) is the version saved just before (`.bak`), encrypted the
same way, in case a power cut damages the newest; something you delete is gone
from it too after Isola's next start. A note you haven't finished typing is kept
the same way until you add or clear it. The Home Assistant
token and the Spotify sign-in are encrypted once more on their own inside it.
Your screenshots, recordings and the files you put on the shelf stay ordinary
files, so other apps can open them. The log stays readable, so it can be
attached to a report, but it leaves private things out: your account and
computer names, your user folder, the Home Assistant address, an owner's name
in a device's name, and the Spotify account; song and video titles and search
queries appear only as their length and a short fingerprint. It records which
app a notification came from, never who sent it or what it said, and that a
reminder, a meeting or a download was shown, never its words. The log is
always the detailed one, kept for three days, and it stays on your PC unless
you attach it to a report yourself or Isola crashes with crash reports on.

To tell a crash from being closed, Isola keeps a small note in its folder while
it runs. If the last run ended without a word, it looks in Windows' own event
log for a crash of Isola's, and in Microsoft Defender's for a block of Isola's
files, on your computer. Quitting Isola, ending it in Task Manager or losing
power isn't a crash, and nothing is sent.

## What it sends, and where

Isola connects only to these, and only for the reason given:

| Service | When | What it sends | Turn it off |
|---|---|---|---|
| Your own Home Assistant | if you enter its address and token | your token, to the address you entered, to read and control the devices you picked (and, for an air conditioner, its last ten days of states, once, to know the mode it comes back on in) | clear the address in Settings -> Home Assistant |
| [Open-Meteo](https://open-meteo.com/en/terms#privacy) | for weather, when Home Assistant isn't the source | the city or coordinates you entered | Settings -> Widgets -> Weather |
| Your calendar's own service (Google, Outlook, or whoever hosts the iCal link you gave) | every ten minutes while Calendar is on | a request for that link, nothing else. The week's events it returns stay in memory and aren't written to disk; the link itself is kept in your encrypted settings and left out of the log | Settings -> Widgets -> Calendar |
| [Spotify](https://www.spotify.com/legal/privacy-policy/) | if you connect it | your sign-in, to read and change Spotify's playback and volume, and to show your Spotify display name in Settings | disconnect in Settings -> Spotify |
| [GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement) | when Isola starts, once a day, and when you press Check now | a request for this project's latest release; nothing about you | Settings -> About -> Update automatically |
| [Microsoft Store](https://privacy.microsoft.com/privacystatement) | the Store version only: when Isola starts and once a day | Windows asks the Store whether an update for Isola is waiting, through the Store's own connection; nothing beyond what the Store already has | none: the GitHub version updates itself instead |
| [GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement) | when you open What's new (the version number in Settings -> About), at most every ten minutes; the Store version too | a request for this project's list of releases, to show their changelogs; nothing about you | don't open What's new |
| [LRCLIB](https://lrclib.net) | with Lyrics on (the default), when you hover the island or open Now Playing on a song from a music app or web player; once per song | the song's title, artist, album and length, to find its timed lyrics; nothing about you | Settings -> Live Activities -> Lyrics |
| Isola's feedback service, on [Cloudflare](https://www.cloudflare.com/privacypolicy/) | only when you press Send feedback (what you've written and not sent yet stays on this computer, encrypted) | your subject and description, Feature request or Bug, your ID (a one-way 16-digit number made from this computer, shown as @User and the digits, the same in every app by this developer; Windows' machine ID itself never leaves it, and a second one-way number lets the service tell computers apart), the Isola and Windows versions, your time zone's offset from UTC, whether it's the Store or GitHub version, and, unless you turn off Attach logs, the log, with your computer's specs at its top (the Windows version, the maker and model, the processor, graphics, memory, drives with their size and free space, the screens with their resolution, refresh rate, scaling and HDR, and whether it's on battery) and your account and computer names, folders, addresses, emails and tokens removed first. It's kept in a private database that only the developer, and anyone they give access to Isola's reports, can open (each with a password and a code from their phone); your IP address is kept only as a salted hash, to limit how often reports can be sent | don't send feedback |
| Isola's crash reports, to the same service | when Isola starts again after a crash, after Windows closed it for not responding, or after an antivirus stopped it or took its update; at most five a day, the same crash once a day. One that can't be sent waits on this computer, encrypted, until the internet is back | what went wrong and where in Isola's code (or in which driver or system file), or the antivirus' name for it; the log of that run alone, with your computer's specs, cleaned as for feedback, and with file paths and anything quoted in an error taken out too; how long Isola had run; a random number for the report itself, so one sent twice is counted once; the same ID, versions, time zone offset and source as feedback. Kept in the same private database: each report for 90 days, and logs for the newest 20 of the same crash | Settings -> About -> Send crash reports |
| Isola's feedback service | when you open Settings, and once a minute at most while its Feedback page is open | nothing about you: it only asks whether feedback is open, so the page can say when it's paused | don't open Settings |
| Isola's feedback service | only once this computer has sent feedback: a minute after Isola starts, every six hours (every half hour while it can't be reached), and when you open Settings -> Feedback (at most once a minute) | the second one-way number described above, so the service can list the reports this computer sent with their status and the developer's reply. Nothing else is sent, and what came back is kept on this computer only as which status you were last told of | don't send feedback |
| [GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement) | with downloads on (the default): at the end of the setup wizard, or when Isola starts without them (never on a metered connection, and not after you've removed them in Settings until something needs them); then when Isola starts, once a day (with Update automatically on) and when you press Check now; and when you record the screen without FFmpeg, for FFmpeg alone | requests for the latest releases of yt-dlp, FFmpeg (Gyan's builds) and QuickJS, and their files; nothing about you | Settings -> Downloads |
| [Hugging Face](https://huggingface.co/privacy) and [PyPI](https://policies.python.org/pypi.org/Privacy-Notice/) | when you turn on Announce notifications, or pick a voice or language you don't have yet | requests for the voice files, which are the same for everyone; nothing about you or your notifications | Settings -> Notifications -> Announce notifications |
| [Google](https://policies.google.com/privacy) | with Settings -> Search & Keys -> Web suggestions and answers on (it's off at first): a moment after you stop typing in search | what you typed, for search suggestions, and for translations when you ask for one (`translate ... to ...`, `... in Spanish`); never a file or folder path or a file name | Settings -> Search & Keys -> Web suggestions and answers |
| [Free Dictionary API](https://dictionaryapi.dev/) | with web answers on, when you ask what a word means (`... meaning`, `define ...`) | the word | the same setting |
| [Wikipedia](https://foundation.wikimedia.org/wiki/Policy:Privacy_policy) | with web answers on, when you ask who or what something is (`who is ...`, `what is ...`) | what you asked about | the same setting |
| The site a link points to | only when you download from a link | the link, to that site (yt-dlp downloads it as your browser would, without your sign-ins or cookies) | don't download |

Each of these services sees your IP address when Isola connects, as with any
connection, and handles it under its own privacy policy linked above. Home
Assistant is your own server.

The setup program gets the download tools from GitHub, as in the table above.
On Windows 10, where the Segoe Fluent Icons font is missing, the setup
program (or, in the Microsoft Store version, Isola itself on first start)
downloads it from Microsoft. Isola installs no other apps.

## Changes Isola makes to Windows

While Isola shows notifications itself, it turns off Windows' own banner and
chime for each app, so each notification appears once. This is on by default;
the first time, a notice on the island says so, with a button to have Windows'
popups back. Nothing changes until Windows lets Isola read notifications. It saves the original
settings first and puts them back when it stops showing notifications, when it
quits, when you sign out, if it crashes, and when you uninstall it. To have
Windows show them again, turn off Settings -> Notifications -> Show
notifications in the island.

While one of Isola's sounds plays over music or a video, it turns that app's
own volume down for a moment and back up after, the way a phone does. Windows'
volume and other apps aren't touched. It always puts the app back where it
was, also after a crash (on its next start), and leaves alone a volume you
change meanwhile. Turn it off in Settings -> Sounds -> Lower
the media for sounds.

With "Start with Windows" on, it adds a sign-in task for your account (or a
startup entry, if the task can't be added). The uninstaller removes them, and can remove your data too.

The Microsoft Store version (Isola - Notch for Windows) does the same with notifications and
the media's volume. It starts with Windows through its package's startup task, which you can also turn off in
Windows' Startup apps, and keeps its data in its own package folder, which
Windows removes when you uninstall it.

## Questions

Open an issue at
[github.com/Scriptily/isola-notch/issues](https://github.com/Scriptily/isola-notch/issues),
or report a security problem privately as described in [SECURITY.md](SECURITY.md).

Changes to this policy are listed in the [changelog](CHANGELOG.md).
