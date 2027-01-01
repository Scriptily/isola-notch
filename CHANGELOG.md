# Changelog

Version numbers are MAJOR.MINOR, with a third number only for fixes. The major
number changes only for big overhauls. The minor number goes up for new
features or substantial changes (by more than one when a release brings many).
A release that only fixes and adjusts things adds one to the patch number, so
the first after 1.21 is 1.21.1, then 1.21.2. Three older releases counted their
changes there instead and were renumbered: 1.8.2 is now 1.8.1, 1.9.4 is 1.9.1
and 1.12.11 is 1.12.1. Releases that used to end in .0 (1.4.0, 1.11.0) were
renamed without it. Each release's section below is also its GitHub release
notes.

## [1.25] - 2027-01-01

# **Isola 1.25 is the first release of 2027**

Happy New Year, and thank you for using Isola. The year starts with a big one:
Isola now arranges your windows. Bring two together and glass joins them, drag
one to a side, a corner or the top of the screen to give it its place, or use
`Win` and the arrow keys. You can also choose app by app which notifications
show and which are read out, and two crashes around videos in a browser are
fixed. Your settings, notes and shelf carry over as they are.

### Added

- Arrange windows with Isola. Bring one window slowly to another and glass comes
  out of both, bends toward the other and joins; let go and the window moves up
  beside it, takes its height, and one outline runs around the two. From then on
  they belong together: drag the edge between them to size both, click one and the
  others come forward too, hold `Shift` to move them all, or pull one away in the
  size it has by then. Windows also stick to each other, side by side or one above
  the other, line up with one they lie over, stick to the screen's edges, and
  slide on when you let go in motion.
  - A side of the screen gives a window half of it, a corner a quarter, the top
    all of it, right up to the edges; the gap is only between windows. Pulled out
    of its place, a window has the size it had before. At the top middle six
    layouts come out under the island, and move down with it when a notification
    arrives. The place it would get shows before you let go, and Isola then offers
    your other windows for the space that's left, unless you turn that off. All of that
    works for a window dragged by a browser's tab too, and its tab still goes back into
    another window.
    Between two screens, the side they share is the way over; stop there for a
    moment and it counts as a side.
  - `Win` and the arrow keys do the same from the keyboard, in place of Windows'
    own. The same arrow again goes on to the next screen, or with one screen to a
    third and two thirds.
  - `Ctrl` while dragging moves a window freely, and `Esc` puts it back where it
    was. Alt+Tab in the middle of a drag works: the window stays in your hand,
    over the one you went to.
  - All of it works with a finger on a touchscreen, except the keys.
  - With Reduce motion on, the glass is a thin outline that holds still, windows go
    straight to their places, and a window let go in motion doesn't slide on.

  Windows' own snapping, with its layouts at the top of the screen and over the
  maximize button, stands aside while this is on. Turn it off, or quit Isola, and
  it's back as you had it. It's on by default: Settings -> Windows -> Arrange
  windows with Isola. How far windows stick, the gap between them and each part of
  it can be set there. Dragging a game's window is left alone, though `Win` and the
  arrow keys place one that runs in a window; programs running as administrator are
  never moved.
  The sticking and sliding are modeled on m417z's Slick Window Arrangement for
  Windhawk; with that mod on, dragging is left to it.
- A list of the apps that notify you, in Settings -> Notifications -> Apps, in place
  of the box to type names in. An app joins it with its first notification, and
  apps on your phone are listed apart from the ones on your PC. Each has a switch to
  show its notifications on the island and one to have them read out, and "New apps"
  sets how the next ones start. Past ten apps, the list scrolls in its own box.
  Names you had typed still count. An app that's turned off doesn't pop up in
  Windows either now; its notifications only wait in the notification center.
- A volume for the voice that announces notifications, from 50% to 150% (Settings ->
  Notifications -> Voice volume).

### Changed

- Isola's window switcher is on by default in new installations. If you already
  use Isola, it stays as you have it.
- Windows put side by side from Isola's window switcher (`Space`) are arranged like
  dragged ones: joined, with the same gap, and each gets its old size back when you
  pull it away.
- Huge pictures no longer hold Isola up. Pasting one from the clipboard history,
  adding one to the Shelf or the Convert tab, and keeping a big temporary file on
  the Shelf happen in the background. The clipboard history keeps pictures of up
  to 64 megapixels and 60 MB each (8K fits), 150 MB in all, and saves at most
  200 MB of them on the disk.
- The settings of Isola's window switcher moved from Search & Keys to the new
  Windows page.
- The selected window in Isola's window switcher and the selected item in the
  clipboard and emoji panel are outlined in the island's accent color. Over windows
  in the switcher, the pointer stays an arrow.
- "Frosted glass over games" covers the glass around arranged windows too: with it
  off, that glass is solid wherever a game is in sight.

### Fixed

- Isola could crash while a browser started and stopped videos in quick
  succession. Windows sometimes hands out what a player is doing after having
  thrown it away; Isola now reads it at the one moment it's safe to.
- Isola could also crash as a browser went on to its next video while the
  waveform was moving to its sound.
- A new screenshot pushed older pictures and texts out of the clipboard history,
  and a big one wasn't listed at all. Windows' history has room for about 4 MB in
  all, and Isola showed only what was left in it. Isola now keeps what Windows
  drops and adds the pictures it refuses. What you delete or clear in Windows'
  list still goes from Isola's.
- A password made in the command palette (type `password`) went into Windows'
  clipboard history when you copied it, and to your other devices if Windows syncs
  your clipboard. It's only on the clipboard now. About one in ten also had no
  digit or no symbol in it, which many sites refuse; each has both.
- A number and a name copied from a link, like a game's, were blurred as if they
  were a password.
- Pressing `Win` and an arrow quickly, to take a window from one screen to
  another, could leave the list of windows for the free half on screen after the
  window had moved on. Windows are now offered only beside where yours ends up,
  and the list closes if that window leaves its place.
- With Reduce motion on, Isola's window switcher stayed on the screen for about a
  third of a second after you had picked a window. It's gone at once now.
- Going back up a Settings page with the arrow keys left the first heading out of
  sight. The page now scrolls all the way up.

### VirusTotal

2 of 69 security vendors flagged `IsolaSetup.exe` on 2027-01-01. [Full report](https://www.virustotal.com/gui/file/5093ad2c95596e71e9ba1347ee6f3e44d93edd9dab1b262814aac9597290de3b)

- Bkav: W32.Malware.459E4C22
- Microsoft: Trojan:Win32/Wacatac.B!ml

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.24] - 2026-12-30

### Added

- The island gets out of your way. Type in a box behind it, like a search bar at
  the top of a window, and it slides away until you're done. For anything else
  under it, point at the island and tap `Ctrl`, or shake the mouse across it. It
  leaves at once, your next click goes to what was behind it, and it comes back
  when you move off. Sending it off also dismisses the notification it was showing
  and stops the voice, the chime or the ringing; a call comes back, silent, to be
  answered. New notifications and calls still show meanwhile, and nothing changes
  over a game. The resting eyes like being stroked, so shake quickly over them:
  slow strokes are petting. Settings -> Behavior turns each of these off.
- Crash reports. When Isola crashes, stops responding or is stopped by an
  antivirus, its next start sends the developer what went wrong, the log of that
  run and the computer's specs, so it can be fixed without you having to write in.
  Names, folders, file names, addresses and quoted text are taken out first.
  Quitting it or ending it in Task Manager sends nothing. It's on by default, the
  island says so the first time one is sent, and Settings -> About -> Send crash
  reports turns it off. A report made offline waits, encrypted, and goes as soon as
  the internet is back. The [privacy policy](PRIVACY.md) lists what's in one.
- `Shift+click` in the clipboard panel pastes an item and keeps the panel open, so
  you can paste it again or go on to the next. It used to paste as plain text,
  which is still `Shift+Enter`.
- Pin up to three windows in Isola's window switcher and they're always listed first,
  with the rest behind them by when you last used them. Point at a window and click
  its pin, or press `Ctrl+P`. A quick `Alt+Tab` still goes back to the window you were
  in before, pinned or not. With a window pinned, press it again within a second and it
  goes on along the list, one window a press. A window stays pinned until it closes.
- The clipboard panel's details page says which app an item was copied from. It's
  left out where Windows doesn't say, like a script copying in the background, and
  for what you copied before this version.
- Double-click a speaker or microphone in the Sound tab to open its Properties
  window: levels, enhancements, format, spatial sound.

### Changed

- The clipboard panel and the window switcher are frosted, with what's behind them
  showing through, whichever theme the island has. They were only with Sea glass.
  Over a game they turn solid, as Sea glass does, to leave it its frames and not make
  a G-Sync screen flicker. Settings -> Games -> Frosted glass over games keeps all
  three frosted there.
- The performance strip keeps the theme's glow while you play. It went out over a
  game, though the README showed it. It holds still there, so it adds no frames.
  Settings -> Games -> Glow on the strip turns it off.
- On a new install, the performance strip goes to whichever screen your game is on,
  and the island comes back after. It used to stay away from games on another screen
  unless you turned that on. If you already use Isola, your setting stays as it is:
  Settings -> Games -> Move the strip to the game's screen.
- Feedback and crash reports are signed by the released app, and the feedback
  service refuses anything else, so nobody can flood it with made-up ones. A copy
  you build from the source can't send them. Versions before this one can send
  feedback until March 2027.
- Sea glass has the same faint outline as the other island styles. It was brighter,
  and read as a grey border around the island.
- The Sound tab lists every microphone, without having to open the list first, and
  shows every device's volume, not only when you point at it.
- Hold Shift and scroll to change any volume or brightness slider on the island, a Home
  Assistant light, or a slider in Settings, also in lists that scroll.
  Without Shift the wheel only scrolls, so it can't change a volume by accident.
- With the keyboard, Left and Right go past a slider to what's beside it, and Shift
  with them changes it. They used to change it and there was no way off it sideways.
  `+`, `-`, `Page Up` and `Page Down` still work too.
- "Your feedback ID" in Settings -> Feedback is now "Your ID", as crash reports go
  by the same number.

### Fixed

- Scrolling the clipboard panel wasn't smooth while the island was moving too, as it
  does all through a song. The two drew through one connection to the graphics card,
  and the panel waited for the island's turn, so about every other refresh of the
  screen was missed. It now has its own, keeps to its own screen's refresh, and each
  notch of the wheel glides to its place without a bounce. The window switcher does
  the same, and scrolls smoothly instead of jumping a row at a time.
- The island opened and closed in jerks while another program kept the processor
  busy. Its animations now go before other programs' work, except over a game. A
  movement that began after a rest also skipped its first part, up to a third of it.
- With two screens at different refresh rates, the island could miss a refresh
  whenever the pointer was moving, so it opened and closed unevenly under it.
- The island could freeze for a moment while it read a notification aloud, for
  seconds if the headphones were slow to answer. Sounds, starting the voice and the
  look at Windows' own notification settings no longer hold it up. Neither does turning
  Windows' banners off and back on around a game, which took a tenth of a second on a PC
  with settings for 2,000 apps.
- Over a fullscreen video, `Alt+Tab` or another app's small popup (its Caps Lock or
  volume notice, say) brought the island out and sent it away again. It took the video
  for closed.
- The performance strip could hide by itself a moment after a game came to the front,
  until you left the game and came back. The island had been about to tuck itself away
  for lack of use, and took the strip with it.
- The bars of a song's waveform stayed on the performance strip for up to half a minute
  after you went into a game, barely moving.
- With Sea glass and Frosted glass over games on, the song or notice under the
  performance strip was solid. It's frosted like the strip now.
- Opening Settings from the island made it close in jerks. It now closes once the
  window is there.
- An eye shut as soon as the pointer touched it, so stroking the eyes kept poking
  them. It now shuts only when the pointer stays on it for half a second. Looking at
  a pointer between them, the eyes no longer bunch up.
- The announcer read a TikTok message as news ("TikTok has news", and the name). It
  now says who messaged you on TikTok, and who something is from on TikTok, X,
  YouTube and the like when it's a post or a like.
- `Alt+Tab` from a fullscreen Minecraft could open the window switcher and close it
  at once: the game minimizes itself when it loses the keyboard, and the switcher
  took the next window coming up for you moving on. It now stays open.
- A program that wasn't responding was in Isola's window switcher twice, like a modded
  Minecraft while it loads: its own window, and the one Windows puts over it. It's one
  card now, marked Not Responding, and it keeps its pin and its place in the list.
- For the first seconds of a browser video in fullscreen, `Alt+Tab` opened Windows'
  switcher instead of Isola's, and the clipboard panel didn't open.
- With Isola's window switcher on, Windows could go on taking `Tab` for held after a
  slow moment, like a game loading, until you pressed it again.
- Pressing `Ctrl` after `Alt+Tab`, with Alt still held, made the window switcher stay
  open. Only `Ctrl+Alt+Tab` does that now.
- Some microphones, headsets and speakers have a volume Windows can't change. Their
  slider moved and then jumped back. It now stays still and says the volume is fixed.
- In the System tab, two warnings at once (memory nearly full and a hot processor,
  say) were written on top of each other. Each has its own line now.
- A muted speaker, microphone or app showed its volume at 0, and a step with the
  keys, the wheel or the mouse set it from there: unmuted, it stayed almost silent.
  Its slider now keeps its place, in grey.
- Pasting from the clipboard panel took a quarter of a second longer when the item
  was the last one copied or pasted.
- A quick `Alt+Tab` with Isola's window switcher changed windows without showing
  the switcher. It now shows with every press, however short, with its live
  pictures from the first frame. You're in the other window as soon as you let go,
  while the switcher fades from over it, just as fast after every press. It fades
  over a fullscreen video too, where it used to vanish.
- `Esc` in a window switcher that stays open (`Ctrl+Alt+Tab`) also reached the app
  behind it, and a fullscreen video left fullscreen. The switcher keeps the whole
  press now. A number, `Enter` or `Esc` held a little too long is no longer typed
  into the window that comes forward either.
- Holding `Alt+Tab` stopped at the last window. It now goes round to the first and
  keeps going, as Windows' own does, and `Shift` goes round the other way.
- `Space` in the window switcher could be ignored once, when Windows had missed the
  key being let go the time before.
- Pressing an air conditioner's temperature a few times quickly in the Home tab
  could leave it a degree off: the second change went out while the device was still
  busy with the first, Home Assistant refused it, and the tile showed the
  temperature you asked for anyway. A device now gets one change at a time, quick
  presses go as one, and a refused change is sent again. If it still doesn't work,
  the tile goes back to the real temperature right away.
- Reduce motion had no effect on the Settings window, and left transitions over
  games on. It now covers both, and "Smooth transitions over games" is greyed out
  while it's on.
- After some errors in Isola's own code the island didn't come back by itself, as it
  does after any other crash.
- When an antivirus takes the setup of an update, Settings -> About says so. It used
  to say it couldn't reach GitHub.
- The line under the clipboard panel's selected tab ended before its name did.
- A log attached to feedback hid Isola's version number, taking it for an address.
- Temperature steps of half a degree, or of one degree in Fahrenheit, could jump
  back on the tile for a moment.
- An air conditioner's buttons stop at the lowest and highest temperature it takes.

### VirusTotal

2 of 69 security vendors flagged `IsolaSetup.exe` on 2026-12-30. [Full report](https://www.virustotal.com/gui/file/a08e2d193397e18fcf659278de89f4436e702c8538cbe0f55694d63695d4daa6)

- Bkav: W32.Malware.A5F796A7
- Trapmine: suspicious.low.ml.score

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.23] - 2026-12-28

### Added

- A better clipboard panel than Windows' own. `Win+V` opens it where you're typing,
  or in the bottom right corner of the screen when you aren't typing anywhere, and
  Enter pastes the item you pick into the app you were in. Unlike Windows' panel, it
  has a search, pastes several items at once, keeps files as well as text and
  pictures, and changes an item as you paste it. Tab filters by kind, `Ctrl+1` to
  `Ctrl+9` paste one of the first nine, Shift+Enter pastes without formatting,
  `Ctrl+P` pins, Delete removes and `Ctrl+Z` brings back; F1 lists the rest. The app
  you're in keeps the focus, so nothing loses its place. It can open at the pointer
  instead.
- Paste several texts and links at once. Mark them with Shift and the arrows, or
  Ctrl+click, and Enter pastes them together in the order they're numbered.
- Paste an item another way with `Ctrl+E`: a link without its tracking, text on
  one line or as a list, JSON laid out, a color as RGB, HSL or OKLCH, or the
  text inside a picture, read on this PC.
- The same panel has emoji, kaomoji and symbols, on `Win+.`. Search finds
  them by what people call them ("lol", "ship it", "shrug"), the ones you used
  last come first, and `Ctrl+T` changes the skin tone.
- Passwords, access tokens and keys, card numbers and recovery phrases you've
  copied are blurred in the clipboard panel, its tab and on the shelf. Rest the
  pointer on one for a second to read it; it blurs again when you move away. Isola
  recognizes them by their shape, on this PC, so it can miss one or blur something
  harmless, and it doesn't check pictures. Settings -> Clipboard & Emoji -> Blur
  passwords and keys turns it off.
- `Win+V` and `Win+.` open Isola's panel in place of Windows' from the start.
  Each has a switch that gives it back to Windows, and then the panel opens with
  its own shortcuts, `Win+Alt+V` and `Win+Alt+.`. Or turn the panel off; the
  island's Clipboard tab works either way. The panel, the tab and the saved history
  each have their place under Settings -> Clipboard & Emoji.
- The clipboard history can survive a restart. Settings -> Clipboard & Emoji ->
  Save the clipboard history keeps text and pictures on this PC, encrypted to your
  Windows account, and brings them back after a restart, a crash or a power
  cut. It's off unless you turn it on, because what you copy is often private.
  Items are deleted 30 days after you last copied them, or after 1, 7 or 14 days
  or never, as you choose. Pinned ones stay. Deleting an item deletes it from the
  disk, and turning the setting off deletes them all, after asking you.
- The panel opens over games in a window or borderless fullscreen. It stays
  closed when a game has the screen to itself, since opening a window there
  would throw you out of the game. Next to an anti-cheat it copies instead of
  typing into the game.
- A better `Alt+Tab` than Windows' own, if you want it (Settings -> Search & Keys ->
  Isola's window switcher). It opens on the screen your pointer is on, with a live
  picture of every window, and your desktops in a row above them if you have more
  than one. Type to find a window, or press 1 to 9 to go straight to one. Hold Ctrl
  as well and it stays open when you let go. Click a window to go to it, or point at
  it and click its X to close it. It's off until you turn it on.
- Arrange your windows from the switcher while you hold Alt. Space puts them side by
  side, up to six of them. Shift and the arrows keep a window on top, put it away or
  move it to another screen. Delete closes it. F1 lists all the keys.
- With several screens, `Alt+Tab` lists the windows on all of them and
  `Win+Alt+Tab` only those on the screen your pointer is on. You can swap the two,
  have the switcher always open on your main screen, and choose whether it's
  `Alt+Tab` or `Ctrl+Alt+Tab` that stays open when you let go.
- Alt and the key above Tab go through the windows of the app you're in.
- When a game has the screen to itself, or runs next to an anti-cheat, Alt+Tab
  stays Windows' own. It also goes back to Windows if Isola's switcher ever stops
  working on your PC.
- Isola can read your notifications out loud (Settings -> Notifications ->
  Announce notifications). After the chime, a natural-sounding voice tells you
  about it in a sentence, like "Sam just messaged you on Discord", and reads the message
  too if you want it. There are 37 voices in English,
  German, Spanish, French, Hindi, Italian, Portuguese and Russian, and you hear each one
  as you pick it. The voice is made on your PC, so nothing you receive is sent
  anywhere. It's off until you turn it on, and then downloads about 31 MB.
- It says who's calling too, with the ringtone turned down while it speaks, and
  speaks up for timers, reminders, calendar events, a low battery and AI agents
  waiting for you. "Calls, timers and reminders" turns those off.
- Announcements are short. A long message is left out, and for a long title you hear
  "Discord sent you a notification." One in a language you haven't added is
  "Discord sent a notification I can't read." When several come while it's speaking, it
  tells you how many instead of reading each. Codes and passwords it recognizes are left out.
  A notification stays on screen until it's been read, if no others are waiting, and
  dismissing it fades the voice out. It keeps quiet in calls and while
  the PC is locked, and over games unless you allow it. It follows your sound volume
  and what you've chosen for sounds while media plays, and can speak only through
  headphones. If Windows has your headphones down as speakers, or the other way
  around, you can say which they are.
- See what's making noise. In the Sound tab, a live level moves under the volume of
  each app, in the color of its icon, and under the speakers' volume.
- Your microphone is in the Sound tab too, with its volume, a mute for every app at
  once and a switch to another microphone. Tap "Show live level" to see how loud
  you are. Isola then listens while the tab is open, keeps nothing, and lets the
  microphone go when you leave. It never opens a Bluetooth one, because that would drop
  your music to phone-call quality. Those show their level while an app is using them.
- All of Isola works from the keyboard. `Win+Alt+I` opens the island with an
  outline on the open tab. The arrows and Tab reach every control, Enter presses
  it, `Ctrl+Tab` changes tabs and Esc closes. If a notice is showing, the
  shortcut goes to that first, so you can answer a message without the mouse.
- Text you add to a screenshot is a real text box. Click to place the cursor, drag or
  double-click to select, and copy, paste and undo as usual. Long lines wrap at the
  edge of the screen. `Ctrl+V` with no text open puts what you copied on the
  screenshot as new text, and `Win+V` and `Win+.` work there too, so you can add an
  emoji in color.
- Settings and the setup window work from the keyboard too. Start typing in
  Settings to search it, and Enter takes you to the setting itself. `Ctrl+Up`
  and `Ctrl+Down` reorder tabs and tiles.

### Changed

- What you delete crumbles to dust and the rest closes up over it: clipboard
  items, notes, shelf items, downloads, files to convert, the Recent list and Home
  Assistant entities in Settings.
- A shortcut box no longer takes keys that something else uses. It turns red,
  shakes and says whose they are: another of Isola's shortcuts, Windows, an app, a
  running AutoHotkey script or PowerToys. The keys you try there don't set anything
  off. An app that watches the keyboard by itself can't be recognized.
- Tab on the island goes from one control to the next. `Ctrl+Tab` changes tabs.
- "Hide from screen sharing" is now "Hide the island from recordings", in
  Settings -> Behavior. Among the notification settings it looked as if it hid
  only those. It hides the whole island, like before.
- The stopwatch has a watch face instead of a ring that filled up every minute as
  if it were about to end. In the pill it's a stopwatch icon.

### Removed

- The switch that kept Windows' own popups next to the island's, so every
  notification showed twice. The island shows them, or Windows does when
  notifications are off in Isola.
- The setting that let go of the launcher's and the island's shortcuts in
  fullscreen. They now always do, so a fullscreen game or video gets those keys.
  Every other shortcut keeps working there.

### Fixed

- Isola stood still while its tray menu or a folder window was open, while you
  dragged something out of the shelf and while you moved Settings. It now carries
  on.
- In some fast songs, a lyrics line lit up almost at once and then sat finished
  until the next one, because the word times in the lyrics database are wrong. Its words
  now fill in evenly over the time the line has.
- The last word of a lyrics line often lit up at once instead of filling in. It
  now fills in over about as long as it's sung.
- With Windows' clipboard history off, Isola read the clipboard the moment it
  changed, which could make another program's copy or paste fail. It now waits
  until that program is done.
- While a game was running, other apps' screenshots and recordings left out the
  whole island, even on the desktop. They now leave out only the strip, while
  you play.
- The island or the launcher, opened with its shortcut during a screenshot, was
  hidden behind it but still took what you typed. It now opens on top.
- On Bluetooth headphones, the first sound that answers something you do in the
  island, like pasting on the shelf with nothing copied, came almost half a
  second late. The headphones now wake as you use a tab that can answer that
  way. Previews in Settings -> Sounds no longer wait when you use the keyboard
  or come from a search.
- Removing a finished download from the list played the notification sound
  each time, as if it had just finished again.
- Some sites give a whole post as the title of its video. The pill showed the
  lines above and below the title cut off at its edges. A title with line
  breaks is now one line everywhere.
- Copying text from the screen or a picture on the shelf kept its lines apart
  only in some apps. In others, like older text boxes, they ran together. They
  now paste as separate lines everywhere.
- Clicking a notification in Recent after clearing it in Windows could open an
  empty notification center. It now opens the notification's app.
- Holding Enter a little long to finish a text on a screenshot also took the
  screenshot.
- After you closed the tray menu with Esc, the window you were in didn't get the
  keyboard back.
- In any of Isola's text boxes, `Ctrl+Z` right after deleting everything you'd just
  typed didn't bring it back.
- The timer's digits jumped when its time went from minutes to hours or back.
  They now roll and make room, like every other change.
- A note's words shifted sideways for a moment as it joined the list. A new note
  now fades in at the top while the others make room.
- The words in the empty search box of Settings, and in the reply box of a
  notification, moved a little when you clicked it.
- Lists in Settings opened with the words on their right standing still while the
  names moved. They now open as one piece.
- The shake that says "not like that", for a reminder in the past, a timer
  that isn't a time or a link that can't be downloaded, was too small to see.

### VirusTotal

1 of 70 security vendors flagged `IsolaSetup.exe` on 2026-12-28. [Full report](https://www.virustotal.com/gui/file/f23706e37977b4452926e4c5908bc39b6b15b6cc63d5c7c46b87cfb5bbd5b7d9)

- Bkav: W32.Malware.4F337650

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.22] - 2026-12-24

# **Merry Christmas, everyone!**

Isola 1.22 comes out on Christmas Eve. Thank you for using it, for every bug
report and for every idea. Have a wonderful Christmas and a happy new year.

### Added

- You can play with the eyes. Stroke them with the pointer and they lean in,
  smile and blush. Keep going and they turn into hearts; go faster and it
  tickles. Circle them until they're dizzy and they shake it off. Do that three
  times and they get cross and look away, until you pet them. Point at one and
  it shuts, point between them and they go cross-eyed, stare at them and they
  turn shy. The hover card waits until the petting is over. Settings ->
  Appearance -> Eyes react to the pointer turns it off.
- The eyes also react to more of what happens. They turn into stars when a
  focus session or an AI task finishes, shed a tear when a download fails,
  sweat on a performance alert, shake their head at full volume, wink after a
  screenshot, widen when you carry a file past them, and yawn when you're back
  after hours away. Left alone, they sometimes watch a firefly go by.
- The performance strip shows over Minecraft Java in fullscreen (F11), and over
  other OpenGL games made the same way. Those games draw straight to the screen,
  past every other window, so Isola makes the game's window one pixel taller for as
  long as it's fullscreen. That adds 5 to 10 ms of input delay on a
  120 Hz screen, as a borderless window does. The game's frame rate stays the same.
  Settings -> Games -> Show over fullscreen Minecraft turns it off.
- You choose what clicking a notification does. By default it opens what it's
  about, as clicking Windows' own popup does; Settings -> Notifications ->
  Clicking a notification can make a click only dismiss it.
- Settings -> Capture has a folder for screenshots and one for recordings. Type
  or paste a path, or browse for it. If Isola can't save there, because the drive
  is unplugged for example, it keeps the capture in its own folder and moves it
  over later.
- Clicking a notification in Recent opens it, as in Windows' own list.
- A recording cut off by a crash, a power cut or closing Isola is finished the
  next time Isola starts, with its sound. It lost everything before, or came out
  without sound.
- A note you were typing is still there after a crash or a restart.

### Changed

- The performance strip counts frames a second on its own. There's no
  administrator prompt and no signing out first, and it works in DirectX 9, 11
  and 12, OpenGL and Vulkan games. If Windows hides a game's frames, because it
  runs as an administrator for example, Settings -> Games offers the old
  permission for it.
- Isola's sounds are close and dry again. In 1.21 they were wider, with some
  room around them, and on headphones that sounded like an echo in a big hall.
  The notes are the same.
- Screenshots are saved in `Pictures\Isola`, and recordings and GIFs in
  `Videos\Isola`, where you can find them. They were in a folder inside Isola's
  own data, which Windows deletes when you uninstall the Microsoft Store
  version. Isola moves the ones you already have, and says so when it's done.
  If OneDrive backs up your Pictures or Videos, it uploads these too. A portable
  copy still keeps them beside itself.
- Settings -> Downloads saves to a folder or to the shelf. The folder is a path you
  can type, paste or browse for, and it's your Downloads folder until you change
  it.
- The eyes in the hello follow the word as it's written, look at you and wink.
  They used to blink and then close right after.

### Fixed

- Microsoft Store version: every video and audio download failed with "yt-dlp
  stopped (code -1)". Windows keeps a Store app's data folder in a private
  place that only the app itself sees at its usual path, and Isola gave that
  path to yt-dlp, which couldn't open its own file there. Isola now gives
  other programs the real path.
- Microsoft Store version: recordings were kept as .mkv files instead of MP4,
  and GIFs couldn't be made, for the same reason.
- Games in exclusive fullscreen, like Rainbow Six Siege, froze and dropped to the
  desktop over and over, because the performance strip kept trying to show on top
  of them. Nothing can show over a game in that mode, so Isola now hides
  completely until you leave it. Calls and alarms still sound, and come up
  afterward. To see the strip, set the game to borderless.
- A power cut or a hard shutdown can't damage what Isola saves. Screenshots,
  recordings, downloads, converted files and pictures on the shelf get their name
  only once they're completely on the disk; until now one finished a moment
  before could come back blank. Settings, notes, clipboard pins and the shelf's
  list also go back to the version saved just before if the newest is damaged.
- Clicking in and out of a game with a notification up played its sound and
  started its time over on every click, so it could stay up for good. It chimes
  once and keeps its clock. Notifications waiting behind it are no longer
  dropped when you leave the game.
- Microsoft Store version: opening the Captures folder, the data folder or the
  log, and dragging or pasting files Isola keeps itself (recordings, pictures
  on the shelf) into another app, didn't find the file, for the same reason as
  the downloads.
- With a borderless game still showing on one screen and you working on another,
  the island stayed away and Windows' own popups came up in its place. It's back
  as soon as you leave the game.
- A press between or just beside a notification's buttons went through to the
  notification, which opened its app or closed. It does nothing now, and a
  finger that just misses a button presses that button.
- A notification you clicked on the island stayed in Windows' notification
  center. It's now removed, as when you click Windows' own popup.
- A call ringing, a timer or a reminder on the island vanished when a fullscreen
  video started, or a fullscreen game with the strip hidden. They now stay up, as
  they do when they come in over one. A notification that was up steps aside and
  comes back if you leave within a minute.
- A long notification under the performance strip left after 8 seconds, halfway
  through its message. It now goes past once at a reading pace and stays until
  it's done, for up to 20 seconds, and short ones stay for the time you set in
  Settings.
- Hiding the performance strip over a fullscreen game showed the notification
  that was under it in full, over the game, even with notifications set to stay
  away from fullscreen apps. It now waits until you show the strip again or
  leave the game.
- With "Hold notifications until you're done" on, a notification still on the
  island when you started a game or a fullscreen video was lost, or stayed under
  the strip. It now waits with the rest, in the same summary.
- With the feedback service down or out of reach, Settings -> Feedback said
  nothing until you pressed Send, and some errors counted as feedback you'd sent,
  so you had to wait a day to try again. The page now says so when it opens, and
  what you write is kept, even if you restart Isola, until it's sent.
- If Isola crashed or was ended during a screen recording, FFmpeg went on
  recording by itself. It now stops with Isola.
- A download the PC shut off on starts over, since its last part may be blank,
  and could end up as a video that broke in the middle.
- If a paused recording's parts couldn't be joined and one of them couldn't be
  saved either, that part was deleted. It's now kept, and Isola tries again at
  its next start.
- After a power cut at the wrong moment, some apps' Windows banners stayed off
  for good.
- The download tools couldn't be installed in the minutes after one of them
  published a new version, before its Windows file was up. Isola now uses the
  version before it.
- A quick double click or tap on a notification could also click the next one
  that came up in its place, and so could letting go of a press after the
  notification had changed.
- A key that registers twice for one press hid the performance strip again the
  moment it came down, and could unmute the microphone just as you muted it. A
  shortcut now acts once per press.
- An app's own reminder was gone for good once you hid the strip over a
  fullscreen game, and a call's time started over each time you did.
- After tabbing out of a fullscreen game and back with the strip hidden, showing
  it again made it pop in with no slide: it was sliding in behind the game.
- Opening the island over a game in a window, by starting Isola again or from
  the tray, showed its buttons but sent every click to the game behind it.
- Under the performance strip, a right-to-left message scrolled left to right
  when its sender's name was in English letters. It now starts at the right, with
  its punctuation on the correct side.
- After you left a game, the Sea glass island stayed solid black for as long as
  the game's window showed. The glass now comes back a moment after you click out.
- Started while a game was running, the Sea glass island turned solid black
  halfway through its hello. The hello keeps its glass, and the glass now fades
  to solid as a game comes up.
- With Sea glass, the performance strip slid in over a fullscreen game with the
  glass still fading out, which can flicker a G-Sync screen. It comes in solid.
- Waking a tucked-away island after a game showed the performance strip for a
  moment before the song.
- As you left a game with a song on, a thin black line showed past both sides of
  the island for a moment.
- When a notification went away over a paused song, the pause sign was on the
  song from the first frame. The song comes back first and the sign eases in.
- A notification or volume notice under the strip lost its text in one frame
  while the empty pill faded after it. They leave together.
- The strip's GPU temperature could turn into a dash and back. It keeps the last
  reading when the sensor skips one, and Windows' software renderer is never
  taken for your graphics card.
- The FPS permission's "Allow" button did nothing for Windows accounts with a
  space in their name ("Sam Example"): only the first word reached Windows.
- After Windows' prompt for the FPS permission, its row went on saying "Allow"
  until the pointer moved, then went away. It now says so at once, and tells you
  to sign out and back in.
- Microsoft Store version: `Isola.exe notify` and `Isola.exe agent-event`
  didn't work from scripts, because Windows doesn't let other programs start a
  Store app by its path. `Isola.exe` is now a command that works anywhere.
- Microsoft Store version on Windows 10: the launcher's Dark / light mode did
  nothing.
- Two screens of the same model had the same name in the list under Settings ->
  Behavior -> Show the island on. They're numbered now.
- With mirrored screens of different refresh rates, the island goes by the
  slower one, so it doesn't take the difference for dropped frames.
- Searching "isola settings" in the launcher opened a web search instead of
  Isola's settings.
- A long search ran on under the hint beside it.
- When yt-dlp can't start, the island says so, and the log has yt-dlp's own
  words.

### VirusTotal

1 of 69 security vendors flagged `IsolaSetup.exe` on 2026-12-24. [Full report](https://www.virustotal.com/gui/file/3a48cac34949bf014b30b5fda457d5b25d1b261ac3407fbdc174ad5c5165c460)

- Bkav: W32.Malware.8BA69ED8

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.21] - 2026-12-22

### Added

- The launcher learns what you open. Pick something for `bud` and it comes
  first the next time you type `bud`, or `bu`. Things you open often rank a
  little higher, and habits fade after a few weeks, so an old project stops
  crowding the list. It only reorders results that already match. What it
  learns stays on your PC, encrypted to your Windows account. Settings ->
  Search & Keys can switch it off or forget it all.
- Paste or drop several links on the Downloads tab, or type them in the
  launcher, and they all start. They're found inside a message too, and work
  without `https://`. A link dropped on the tab starts right away, and the box
  keeps the cursor for the next one.
- Select several things on the shelf with Ctrl+click or Shift+click, then drag
  them out together, convert, copy or remove them in one go. Remove and Clear
  can be undone for a few seconds.
- Isola works by touch. Press and hold opens an item's menu, and holding then
  pulling drags the file out. Buttons that sit close together move apart under
  a finger, and Windows' touch keyboard comes up for text boxes. Every capture
  mode has buttons to start and to close, so none needs a keyboard.
- Pictures dragged from a web page and attachments dragged from an email now
  land on the shelf as files.
- The eyes react. They smile when a download finishes or you unlock the PC,
  droop when one fails or the battery runs low, look around on their own, get
  curious about a pointer that stays near them, and get dizzy if you circle
  them.
- Drag a finished download or conversion straight out of its row, into a chat
  or a folder. With two or more going, Cancel all stops the lot.

### Changed

- The tabs are less crowded. A file on the shelf shows one ... button when you
  point at it, and its menu has the rest: convert, copy, show in folder,
  select, remove. Copied lines show Pin and Delete only under the pointer, a
  click on a finished download opens it, and the Sound tab shows a volume
  slider for the output in use. Right-click hides the island wherever it
  lands, shelf files included.
- Downloads, conversions and ZIPs no longer wait on each other. Three
  downloads run at once beside two video or audio conversions, two pictures
  and a ZIP, so a picture is done in a second even with long videos going.
  Files started together get one notification at the end instead of one each.
- A download that loses its connection waits and picks up where it stopped.
  Downloads that were running when Isola closed go on the next time it
  starts, and Try again continues in the same row from what it already had.
  The PC stays awake until they're done.
- Converting keeps what already fits. MKV to MP4, or a video's own sound to
  M4A, takes seconds and loses nothing, where it used to be encoded again. A
  song keeps its cover.
- Notifications stay on screen for 10 seconds instead of 5. If you've used
  Isola before, your own setting is kept. A message too long to fit scrolls at
  reading pace, stays until it has scrolled through (up to 20 seconds), and
  scrolls by hand with the wheel. With a short time set, it used to race past.
- Notifications come up sooner: with ten waiting in the notification center,
  Isola reads a new one in about 0.1 seconds instead of half a second.
- Isola's sounds are wider and sit in a more natural room, with the same notes
  as before. A new sound fades out the one before it instead of cutting it off,
  and quiet volumes keep their detail.
- Uninstalling Isola from Windows' Settings -> Apps or Control Panel opens
  Isola's setup wizard on its Repair / Uninstall page, with Uninstall chosen,
  instead of a bare "Uninstall Isola?" box. Modify opens the same page with
  Repair chosen. Setup runs from a temporary copy, so it can replace or remove
  its own folder.
- Settings -> Search & Keys: "Search apps and files" turned off the whole
  launcher, shortcut included. It's now called Launcher, and Files and folders
  has its own switch: off, the launcher finds apps only and Isola stops
  indexing your folders.
- The log keeps the last three days, one file per day (isola.log for today,
  then isola.log.2026-12-20 and so on). It used to be four 1 MB files, which
  could cover a few hours or a few days depending on how busy Isola was. A
  report sent just after midnight also includes the end of the day before.
- Settings -> Feedback attaches Isola's log by default. It's on each time you
  open the page, and stays off once you switch it off. Without the log, a
  report rarely says enough to find the problem.
- Clicking a "Downloaded" or "converted" notification opens the file, or its
  folder when there are several. The Devices tab stays off the island on a PC
  without Bluetooth.
- The launcher offers a reminder for anything with a time in it, like
  `call Sam at 5`, without `remind me` in front. It finds an app when one
  letter is wrong (`notepda`), and its calculator reads `200-15%`, `3x4` and
  `1,5+1`.
- Isola never runs as administrator. It doesn't need to, and it kept files from
  being dragged onto the island and opened everything from the launcher as
  administrator too. Started that way, Isola or its setup starts again as a
  normal app.
- The setup wizard shows Isola's name and tagline at the top.
- Dragging something to the top of the screen brings a hidden island out to
  catch it. It closes again by itself after the drop, or if you drag away. The
  picture of what you're dragging stays under the pointer, going in and coming
  out.
- The launcher opens a result with one click. The ... on a row shows its other
  actions. New apps and files turn up sooner, because the index
  refreshes in the background when you open the launcher.

### Fixed

- Icons show on Windows 10 in the Microsoft Store version. Isola draws its
  icons with Segoe Fluent Icons, which Windows 10 doesn't have. The GitHub
  setup installs it, but the Store version has no setup, so every icon was
  blank. Isola now downloads its own copy from Microsoft on first start and
  uses Windows 10's Segoe MDL2 Assets until it arrives.
- In capture mode, a blur or pixelate patch you were still dragging when you
  pressed Enter was left out of the picture, so what it covered could be read.
  It's now always in, wherever it had got to. Enter while you're still drawing
  the area takes that area, not the window under the pointer.
- The log, which can be attached to a report, held launcher searches in full,
  opened file names, reminder text, meeting titles and text copied from the
  screen. The privacy policy said searches weren't readable there. None of
  these are written any more.
- With Windows' clipboard history off, Isola could keep a password from an app
  that marks passwords in an older or less common way. It now skips every kind
  of mark in use. A copy that another app blocks says so instead of showing
  "Copied", and a long list of screenshots no longer takes hundreds of
  megabytes of memory.
- An app's first notification left the island after about a second, or never
  appeared if another was showing. Isola takes that first one off Windows'
  screen, since Windows shows it too, and closed its own copy with it. It now
  stays for its full time.
- Typing fast in the launcher and pressing Enter could open a web search, or
  the row above the one you meant, because the results changed under the
  selection. Enter now waits the few milliseconds the results need, and the row
  you pick stays picked.
- Downloads and conversions got in each other's way. Canceling one deleted the
  unfinished parts of the others, two files with the same name could overwrite
  each other, and closing Isola left its download program running. Each now
  works in its own folder and stops with Isola.
- A repeating reminder you didn't answer wasn't shown again until Isola
  restarted, so one ignored day silenced a daily reminder. It now comes at its
  next time regardless. Clicking a reminder away opens the Reminders tab, and
  it no longer returns as "Missed" every time Isola starts.
- A reminder, or an AI agent asking for permission, could hide every
  notification behind it for up to ten minutes, a second reminder included. It
  now makes way for each one and comes back quietly afterwards.
- Signing out or shutting down during a screen recording lost the recording,
  and could leave Windows' notifications off. Isola now saves the recording and
  turns them back on first. An automatic update waits until you're done
  recording or on a call.
- Notes, the shelf and downloads that couldn't be saved (a full disk, a file
  held by another program) were gone after a restart. Isola keeps trying now. A
  screenshot that couldn't be saved says why instead of leaving an empty file.
- If another program had the settings file open as Isola started, such as a
  backup or an antivirus scan, Isola came up with default settings. It now
  waits for the file.
- With Settings open, anything changed elsewhere (a tab reordered on the
  island, a shortcut, a snoozed app) was undone by the next click in Settings.
  Both changes are now kept.
- Starting Isola normally while it was already running as administrator opened
  a second island on top of the first. Only one runs now, including when both
  the GitHub and Microsoft Store versions are installed.
- If the island couldn't be closed, uninstalling still said "Isola was removed"
  with the island on the screen. Setup now closes it, or says what's in the way
  and changes nothing.
- When the Microsoft Store updated Isola while it ran, the island was gone for
  half a minute and stayed closed until you next signed in. It closes at once
  and comes back.
- Closing the setup wizard after installing left Isola not running until the
  next sign-in, right after it said the island was at the top of the screen.
  The last page now has one button, Done, and the island starts however the
  wizard is closed.
- On Windows 10, Uninstall in Control Panel or Settings -> Apps did nothing,
  and setup crashed whenever it showed one of its own message boxes. Uninstall
  now opens the setup wizard, and canceling it no longer makes Windows ask
  whether Isola uninstalled correctly.
- With several notifications waiting, a one-time code could be gone after three
  seconds, and "Code copied" came up long after you pressed the button. Codes
  now go ahead of the rest and stay long enough to read, and what you press is
  answered at once.
- Notifications from an app installed while Isola was running were left to
  Windows until the next restart. Isola now looks again when a new app shows
  one. Apps you unmute come back to the island alone, not to Windows as well.
- A reply you were typing was lost when the same chat sent another message. It
  now stays, and goes to the newer message.
- A reply an app wouldn't take vanished with its notification. Isola now says
  it wasn't sent, copies it and opens the app so you can paste it.
- Notifications still waiting when a game or video went fullscreen didn't show
  until another one arrived. They now come out when you leave it.
- Clicking the "12 more notifications" summary only closed it. It now opens
  Recent, and what's listed there doesn't pop up again afterwards.
- Clicking Windows' own notices on the island did nothing (AutoPlay's "Choose
  what to do with this disc", for example), because only Windows can answer
  them. Isola now leaves their banners to Windows, and a click on the island
  presses the real notice, as it already did for apps like Git's updater.
- Phone calls through Phone Link ring on the island in any language Windows is
  set to, with working Answer and Decline buttons. Only English worked.
- Apps whose notifications are left to Windows showed their plain ones twice. A
  notification's lines stay on their own lines, where an email's subject ran
  into its first sentence. Desktop apps with no Start menu entry show their own
  icon instead of a bell, and clicking one of their notifications no longer
  brings up a "Windows cannot find" box.
- Opening the shelf or the Convert tab could freeze the island for a second or
  more with large photos, or with a file on a network drive that had gone
  offline. Previews and file details now load in the background.
- Capture mode by touch or pen: an area or a stroke began a little past where
  you put your finger down. It now starts right there, the buttons and corners
  are easier to hit, and a color is picked when your finger lifts, so you can
  aim.
- Pressing Next for a song playing in a browser (YouTube Music, Spotify's web
  player) could leave the old song on the island for 20 seconds, because Isola
  took the new one for an ad.
- When a Windows notification waiting for an answer had the keyboard, the
  launcher opened but nothing you typed reached it.
- The launcher ranks results by how well the name matches. Typing a word's
  first letters finds the app (`tm` for Task Manager, `ms store` for Microsoft
  Store), and one or two letters no longer match the middle of words (`ps`
  listed every "...Apps" shortcut). An app only jumps ahead of files when its
  name really matches: `word` put 1Password above files whose names start with
  "word".
- On Bluetooth headphones, a sound's first moment could be lost if the
  connection was slow to open. A ringtone now carries on in headphones that
  connect while it rings.
- The Harp ringtone was out of tune, some notes by half a semitone.
- Search ignores accents, both ways: `resume` finds "Résumé 2026.docx". This
  covers the launcher, the clipboard history and looking up lyrics.
- Ctrl+V with the Shelf or Convert tab open pasted into the window behind it.
  Click the tab first and it pastes there (in Downloads, into the link box). On
  the Shelf, Ctrl+A, Ctrl+C, Delete, Ctrl+Z and Escape work too.
- Dates follow your region. Isola wrote every date the American way ("Monday,
  December 21"), even where the day comes first. On a UK PC it's now "Monday 21
  December", and the same goes for the calendar, weather, reminders, history
  and the launcher.
- Settings and the setup wizard could open larger than the screen, with their
  buttons under the taskbar, on a small laptop at 125% or 150% scale.
- Opening Settings from the island closes the island. On a small screen, the
  island stayed open over the Settings window it had just opened, covering its
  title and search.
- Photos from an iPhone came out duller when converted, because their wider
  color range was dropped. Their colors now carry over.
- Photos taken with the phone on its side came out sideways when converted, and
  in the shelf's previews.
- Browser downloads: one that finished before the browser named it (Chrome) or
  any in Firefox was taken for a canceled one and left without a word.
  Firefox's showed random letters for a name, Chrome's just "Download", and
  Opera's didn't show at all.
- Download speeds and time left jumped around on every frame. They now show the
  average of the last few seconds, updated once a second, and go away once the
  file is in. A finished or failed download is no longer announced twice with
  its own tab open.
- A failed download or conversion says why in plain words, like "There's no
  sound in this file" or "The disk is full", instead of FFmpeg's own message.
- ZIPs skipped empty folders, cut off folder names with a dot in them ("Trip
  v1.2" became "Trip v1"), failed on files open in another program, and
  couldn't be canceled in the middle of a big file.
- Something dragged to the shelf from a program's temporary folder, such as an
  archive opened in 7-Zip, was gone once that program closed. The shelf now
  keeps its own copy.
- Very long text on the shelf or in the clipboard history made the island
  stutter and used a lot of memory. Dropped or pasted on the shelf, it's kept
  as a text file now.
- With no connection, the Weather tab showed Windows' own network error. It
  says so in plain words now, and looks again within seconds instead of five
  minutes later, so the weather is there soon after you sign in or wake the
  computer.
- Weather for a city in another time zone started at this PC's hour. It now
  follows the city's own clock, and changing the city while it's loading shows
  the new one.
- Calendar feeds: an event set in another time zone, or repeating on "the last
  weekday of the month" or "Friday the 13th", could show at the wrong time or
  on the wrong day. One entry Isola can't read no longer hides the rest, and a
  calendar that didn't load is tried again after a minute.
- Changing the PC's clock, time zone or date format left the calendar,
  reminders and dates as they were until Isola restarted.
- When Windows Explorer restarted, Isola's tray icon stayed gone until Isola
  was restarted. It now comes back with the taskbar.
- A timer you set a few minutes before a meeting was hidden behind the
  meeting's countdown. The timer now shows, with the meeting under it when you
  point at the island.
- A focus session that ended while Isola was closed didn't count toward the
  long break, and the notice offered to run it again as a plain timer.
- On a PC without a graphics driver (a new install still waiting for one, a
  virtual machine, or Remote Desktop), Windows draws no blur. Settings'
  background then showed the desktop through sharp, icon labels and all, under
  its rows, and the Sea glass island came out black. Settings and the setup
  wizard now have a solid background there, and Sea glass waits, saying why,
  with the island solid.
- Letters typed with AltGr (such as @ or € on many European keyboards) were
  taken for shortcuts in Isola's text boxes. Backspace and the arrow keys treat
  an emoji or accented letter as one character, a long paste keeps the part
  that fits, and Ctrl+Y redoes.
- Something typed in a Settings box was lost if you closed the window within
  half a second.
- Copying could fail without a word while another program had the clipboard
  open. Isola tries again for a moment.
- Capture mode: two quick clicks on Undo undid only one step, and the second of
  two quick strokes could be lost. The check button with no area chosen took
  the window behind the toolbar, not the whole screen. Right-clicking a text
  you were changing deleted it for good. Canceling a capture over the desktop
  left the keyboard on the Start button. A paused recording whose pieces
  couldn't be joined kept only the first one.
- AI agents: a long command or file edit could fail to reach the island, and
  letters outside English came out wrong. Connecting an agent keeps a settings
  file that's a symbolic link as one.
- With Windows' clipboard history off, as Windows comes, the Clipboard tab
  showed loading placeholders until you copied something. It now says it's
  empty. The Sound tab did the same on a PC with no speakers or headphones.
- The Devices tab kept Bluetooth devices you had removed, and showed some
  headsets and speakers with the wrong icon. Plugging in a Bluetooth or Wi-Fi
  adapter while Isola runs is now noticed, and AirPods battery keeps updating
  after the PC sleeps or Bluetooth is switched off and on.
- Muting an app, or moving its volume, changed only one of its sounds when it
  was playing several.
- After a dropped connection, the launcher kept showing no answer for the same
  question. A tool download or update that went quiet halfway never gave up.
- Connecting Spotify could hang if the browser page was closed. Press the
  button again to reopen the page.
- A Home Assistant address works as you'd type it, without `http://` or copied
  from the browser with a page after it.
- The processor temperature was stuck at one number on PCs with a sensor that
  never changes. Isola leaves that sensor out.
- Moving through launcher results with the arrow keys, the actions panel didn't
  change when the next result had the same buttons, so it looked stuck on the
  first. It now shows the selected result's name above its buttons, and they
  swap in with a quick blur as the selection moves.
- Starting Isola while it's running opens the island to show where it is. It
  stayed open until you hovered it; it now closes by itself after 8 seconds.
- Lists you had scrolled down went blank when rows were taken away, like Notes
  after "Clear done" or the shelf after removing files.
- The outline around selected Shelf items was cut thin along the top row and
  left column.
- Turning Now Playing off and on again listened to every player twice. Artists
  with a comma in their name keep all of it ("Tyler, The Creator" showed as
  "Tyler"), long text is never cut in the middle of an emoji, and videos of ten
  hours or more show their whole time.
- Small ones in Settings and setup: moving a shortcut from one action to
  another could say another app was using it, a cleared text box showed its old
  text again for a moment, the note under Glow colors was cut off, and setup
  shows Windows by its name ("Windows 11 Home 25H2").
- A clear night said "Sunny" beside the moon, calls through Phone Link said
  "iPhone" even from an Android phone, and the System tab showed "Radeon" and
  "Iris Xe" with a stray (TM).
- With the mouse pointer left resting on the island, notifications after the
  first one waited behind it, unseen and silent, until you moved it. They now
  take their turn once the pointer has been still for 8 seconds.
- Microsoft Store version: the notice that an update is ready was lost if a
  fullscreen app covered the island when it came. It now waits until you're at
  the PC and nothing is fullscreen. The monthly review notice waits the same
  way, and two of them are at least 20 days apart.
- Opening the Mirror tab no longer brings up a notice that Isola is using your
  camera.
- Start with Windows was set up again at every start when Isola's folder had
  letters outside English in its path. If Isola's data folder can't be opened,
  Isola now starts on a temporary one instead of closing without a word.
- Notepad, Calculator and other Windows apps were listed twice in the launcher.

### Removed

- Everything (voidtools). The launcher no longer hands file search to it, and
  the setup and Settings no longer offer to install it. Isola's own index of
  your apps and main folders answers in about a millisecond, and a whole-disk
  index mostly filled the launcher with system and program files.
- MagicPods. Isola no longer reads its log, and the setup and Settings no
  longer offer it. Isola reads AirPods battery from their own Bluetooth
  broadcast, in 10% steps, so nothing else needs installing.
- The "Case open" card for AirPods, which only MagicPods' log could trigger.

### VirusTotal

1 of 70 security vendors flagged `IsolaSetup.exe` on 2026-12-22. [Full report](https://www.virustotal.com/gui/file/9acd8b629928e9c3e7fb9deb13bb071ca019247ec4cacaba96d8411f662c90f0)

- Bkav: W32.Malware.26BC52B7

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.20] - 2026-12-20

# **Isola 1.20 is a major update**

The version jumps from 1.12 to 1.20 because this is the biggest Isola release
so far: 27 new features, 17 changes and 34 fixes. A normal feature release
moves the number up by one. This one brings six themes, six new tabs, AI
coding agents, reminders, a teleprompter and a first start that needs no setup,
which is several releases' worth, so the number moves up by eight. Your
settings, notes and shelf carry over as they are.

### Added

- Themes, under Appearance -> Theme. Aurora is the look Isola has always had and
  stays the default. Sea glass makes the island or the notch frosted, with
  what's behind it showing through, blurred; Windows does the blur, so it costs
  almost nothing. Halo lights a thin line around the edge, Tinted washes the
  island in the glow's colors, Graphite makes it a raised dark grey, and Ink is
  black and white throughout, with only warnings left in red. Browse them with
  the arrows, each with a picture of the island in it, and click one to use it.
  The glow settings follow the theme and grey out for Ink. Sea glass turns solid
  over games and is greyed out while Windows' transparency effects or the energy
  saver keep blur off.
- AI coding agents in the island. Claude Code, Codex and Cursor show a pill
  while they work, and a notice when one finishes (with its last message) or is
  waiting for you. When Claude Code or Codex asks to run a command or edit a
  file, the question comes to the island with Allow and Deny. Close it and the
  agent asks in its own window as usual. Connect each agent under Settings ->
  Notifications -> AI coding agents; Isola adds its hooks to the agent's own
  settings and takes them out again when you disconnect or turn the setting off.
  Other agents and harnesses can use `Isola.exe agent-event`. Off by default.
- Your calendar in the island. Paste your calendar's iCal link (Google
  Calendar's secret address, or a calendar published from Outlook) under
  Settings -> Widgets -> Calendar. A Calendar tab lists the week, a notice comes
  a few minutes before each meeting, and the pill shows it until it starts.
  Meetings with a Teams, Zoom, Meet or Webex link get a Join button. Repeating
  meetings, moved or skipped ones, and other time zones (including daylight
  saving changes) come out at the right time. Off by default.
- A Convert tab. Drop files on it, paste them, pick them from a folder or take
  them from the Shelf, one or many at once, and it offers what suits them: a
  video becomes an MP4, WebM, GIF or just its sound, a song an MP3, M4A, WAV or
  FLAC, a picture a PNG, JPG, WebP or icon (ICO). The likeliest choice comes
  first and a file is never offered its own format. Compress makes any of them
  smaller (a video up to 1280 px wide, a picture up to 2560 px, a song at a
  lower bitrate, a GIF with fewer colors) and says how much it saved; if a file
  can't get any smaller, it says so and keeps nothing. ZIP puts files and
  folders in one archive. Pictures and ZIPs are made by Windows itself, so they
  work before the download tools are installed. In search, "convert", "compress"
  and "zip" offer what's on the Shelf or a path you type, and "convert clip to
  gif" picks the file by name.
- A System tab on the island: processor, graphics card, memory and disk use,
  each with its last minute, and the apps using the most processor or memory.
  Click a tile for its last hour and details (each core, each graphics card's
  video and memory use, each disk's reads and writes and free space). A line at
  the top points out what needs a look, such as a drive nearly full or one app
  taking most of the processor. Hover an app to end it; it asks once more first,
  and Windows' own processes can't be ended from here. The list holds still
  while the pointer is on it, so the app you're about to end doesn't move away.
- Reminders, in the tab that was called Notes. A to-do with a time or date in it
  becomes a reminder, without "remind me" in front: "call Sam at 5", "stretch in
  20 min", "call Sarah on Saturday", "dentist Dec 3 at 4", "pay rent on the
  1st", "taxes 4/15", "follow up in 2 weeks" or "standup every weekday at 9:30".
  Numbers are read as dates in the order Windows writes them, and "1/2 cup"
  stays a plain to-do. Before you press Enter, a chip under the box shows the
  time it read, and its x keeps the line a plain to-do. The clock at the end of
  the box offers quick times: in 20 minutes, in an hour, this evening or
  tomorrow morning. "remind me ..." also works in the launcher. The island calls
  each reminder on time with In 10 min and Done, and a repeating one moves to
  its next time. One that comes due while the PC sleeps or Isola is closed is
  called as soon as it can be, and the notice says when you missed it ("Missed
  yesterday at 5:00 PM"). Ticked off, a reminder keeps its time in the list.
- Focus sessions and a stopwatch in the Timer tab, beside the timer. A focus
  session (25, 50 or 90 minutes) starts its break on its own when it ends, and
  every fourth break is longer. After a break, the island asks before the next
  session. The stopwatch keeps laps. Both show in the island's pill and keep
  going across a restart. "Focus" and "Stopwatch" are in the launcher too.
- A Controls tab with switches for Wi-Fi, night light and Windows' Focus (do not
  disturb), the power mode, and a slider for the built-in screen's brightness.
  Bluetooth and the volume join them when you hide the Devices or Sound tab. On
  a laptop the power mode is the one for how it's running now, plugged in or on
  battery, and the tab says which. Windows lets only some apps start Focus;
  where it refuses Isola, the Focus tile opens Windows' Focus page instead and
  says "In Settings". The Store version opens night light's settings page, since
  it can't change it. While Focus is on, however it was turned on, the island
  holds notices in Recent until it ends; calls still come through.
- Browser downloads in the island. A file Chrome, Edge or Firefox is downloading
  to your Downloads folder shows in the pill with its speed, then the usual
  Downloaded notice with Open. Canceled downloads leave quietly, and a paused
  one steps out until it picks up again. Settings -> Live Activities -> Browser
  downloads.
- A teleprompter. Type "teleprompter" in search and your script scrolls up in
  the island, right under the camera, after a 3-2-1. It reads what you copied;
  or paste it with its Paste button or Ctrl+V, drop a text or Markdown file on
  it, or pick a note or text file from the Shelf with From Shelf. Space pauses,
  the arrow keys scroll or change the pace (in words a minute), and Esc closes
  it. The island stays open while you read, and notices and calls wait until
  you're done.
- A Mirror tab: your camera's picture, flipped like a mirror, to check yourself
  before a call. The camera stays off until you press "Turn on camera", each
  time you open the tab, so landing on it by accident never shows your picture.
  It turns off the moment you leave the tab. It looks through a camera another
  app is already using, and says so when Windows' privacy settings block it. Off
  by default, under Settings -> Widgets -> Tools, and greyed out there while
  Windows blocks the camera.
- Clipboard pins and search. Pin text or a picture and it stays at the top of
  the Clipboard tab, through Clear all and restarts. Pins are stored encrypted
  to your Windows account. The search field finds any part of what you copied,
  ignoring case and accents, and Enter copies the first match.
- You can put the island's tabs in your own order and hide the ones you don't
  use, under Settings -> Widgets. Drag a tab by its grip to move it, or clear
  its check to hide it. A hidden tab still opens when something sends you there,
  like adding a note from search, and leaves again once the island closes.
- Pin up to six apps to the launcher (Tab on an app, then Pin to the launcher).
  They wait under the search bar before you type, and Ctrl+1 to Ctrl+6 opens
  them.
- Hide from screen sharing (Settings -> Notifications -> Privacy): meetings,
  streams, recordings and screenshots leave the island out, while you still see
  it.
- The time, date and battery along the top of the open island and the song's
  hover card, like a phone's status bar. Hovering the time shows your time zone,
  and hovering the battery shows how long it has left. On the charger the
  battery turns green, with a bolt while it charges and a plug while it's full
  or held at a charge limit. A computer without a battery shows only the time.
  Settings -> Appearance -> "Time and battery at the top" turns it off.
- Reset to default, under Settings -> About. It puts every setting back to how
  it first was and keeps your connections, notes, shelf, pinned apps and
  history. A popup asks first, and Undo takes it back.
- Scroll over the resting or hover island to change the volume, 2% a notch like
  the volume keys (Settings -> Notifications -> System). The wheel also moves
  the volume sliders in the Sound tab and Spotify's, and dims a Home Assistant
  light 5% a notch, but in a list with more than fits, the wheel always scrolls
  the list: scrolling never changes a slider or a light on the way.
- You choose what sits either side of the resting island's eyes or clock: the
  date, the time, the battery, the weather, or how busy the processor, memory,
  graphics card or network is. On Auto, the clock keeps the date and the
  weather, and the battery shows up only when it's low or charging.
- The hover card with nothing playing can show how busy the computer is instead
  of the weather. On Auto it keeps the clock and the weather, and adds a line
  when something needs a look, like a drive nearly full.
- The performance strip can also show the graphics card's memory, disk use and
  the battery, with what the game draws from it while unplugged.
- The music along the bottom of the island can be a soft wave instead of bars:
  Settings -> Live Activities -> Live waveform. Bars stay the default.
- Drift speed and Drift distance in Settings -> Appearance -> Glow set how fast
  the glow's colors wander and how far they go. Rows that can't change anything
  right now are greyed out: drift with Reduce motion on, the colors under the
  Ink theme.
- Settings -> Feedback lists the feedback you've sent, with what became of each:
  open, planned, fixed, done, not planned, a duplicate, or couldn't be
  reproduced, and the developer's reply when there is one. When a status
  changes, the island tells you, at launch or while Isola runs. A change has to
  stand for ten minutes first and you only hear how it ended up, so a report
  closed by mistake and reopened soon after doesn't reach you.
- Notices from scripts: `Isola.exe notify "Backup done" "212 files"` shows a
  notice on the island, with `--icon check|warning|error|bell|info` and
  `--seconds`. It's off by default (Settings -> Notifications -> Scripts). It
  goes through a named pipe that only your Windows account can open, so other
  users and other computers can't reach it.
- An optional notice when the computer has struggled for a minute: the processor
  maxed, memory or the Windows drive nearly full, or a part running hot.
  Clicking it opens the System tab. It's off by default, under Settings ->
  Notifications -> Your computer, and stays quiet while you play.
- Sending feedback ends with a thank-you and a small burst of confetti from the
  Send button.

### Changed

- A new install is ready from the start. Notifications now show on the island by
  default, with Windows' own popups put away while Isola runs; a notice says so
  once, with a button to have Windows' popups back. The clock and the
  temperature follow your Windows region, and on the second day Isola offers the
  weather, which only needs your city. The performance strip starts with the
  frame rate, processor, graphics, memory and time, and the island tucks itself
  away after 5 idle minutes instead of 2. If you already use Isola, your
  settings stay as they are.
- The download tools (yt-dlp, FFmpeg and QuickJS, about 130 MB) now come with
  Isola, so downloads, conversion and screen recording work from the start. The
  setup wizard gets them as its last step, and the Store version on its first
  start; updating to this version gets them too if they're missing. If that
  fails, Isola tries again every ten minutes, and it waits while you're on a
  metered connection. You can still remove them in Settings -> Downloads. They
  now stay removed until something needs them; before, they came back by
  themselves within a day.
- The open island's tabs sit together in their own track, with room between it
  and the search, bell and settings buttons on either side, so the buttons no
  longer read as more tabs. When more tabs are on than fit, they scroll inside
  the track, with an arrow at each end that has more beyond it; an end with
  nothing beyond it has no arrow and no empty space, so the track fits the first
  or last tab. A tab scrolled out of view no longer takes clicks meant for the
  bell or the buttons beside it.
- Downloads have their own tab, with the link bar at the top and every download
  under it, newest first. Conversions moved to the Convert tab. Each tab's Clear
  clears only its own list. Both grow to fit what they list instead of opening
  at a fixed height.
- The Shelf is laid out as a grid of tiles, four to a row, each with a picture
  or icon, its name, and one line on what it is ("MP4 · 48.2 MB", "7 words", a
  link's site, a picture's size, or "Moved or deleted"). Its buttons (remove,
  convert, use as a teleprompter script, copy a picture's text) show only when
  you hover a tile, and Paste, Capture and Clear sit in one small row at the
  top. Dragging files over the Shelf splits it in two: drop on the left to keep
  them, on the right to convert them.
- A day or hour opened in the Weather tab fills the island: the temperature
  (with the low, for a day) and how it compares with now or today, a curve of
  the hours or days around it to click through, arrows to step, and tiles for
  feels like, chance of rain, rain, humidity, wind, UV, and sunrise and sunset,
  with meters for rain, humidity and UV. Before, it was a short list of readings
  with a lot of empty space.
- The Microsoft Store version hides Windows' own notification popups and chime
  while the island shows notifications, as the GitHub version does. You used to
  have to turn them off yourself in Windows' settings. Windows keeps a packaged
  app's registry changes private, so the Store version makes these changes
  through a copy of Isola outside its package. The watcher that puts them back
  runs from that copy too, so the popups come back even if Isola is closed,
  crashes or is uninstalled while it's running.
- Shortcuts in Settings are recorded instead of typed. Click one and press the
  keys; Esc leaves it with none. It tells you when another of Isola's shortcuts
  or another app already has those keys, and F13 to F24, Pause and PrintScreen
  work on their own.
- The capture shortcuts are now Ctrl+Alt+F1 (screenshot), F2 (record), F3 (copy
  text) and F4 (pick a color) on a new install.
- The island's accents take the glow's colors: the song's controls, the tiles
  that are on and selected buttons follow the song's cover under Auto, or the
  palette you picked. Text on them turns dark or white by how light the color
  is.
- The glow's colors drift about twice as fast and further, so you can see them
  move: one swing every 11 to 18 seconds. They hold still with Glow drift off or
  Reduce motion on.
- Motion details: the timer's digits roll as they change, a cleared note or
  search dissolves word by word, the weather sharpens out of its loading
  placeholder, a finished download's check comes into focus out of a blur, a
  notification's message follows its title in, and lists in Settings open out of
  the button you pressed. Swapped icons also scale slightly as they crossfade.
- The island reads ahead what its tabs show. Spotify's volume is read in the
  background while a Spotify song plays, and hovering the island reads the Sound
  tab's devices and your Home Assistant tiles. Now Playing opens with its volume
  slider and the Sound tab with its devices, with no spinner or placeholder
  filling in a moment later.
- The Weather tab stays off the island until it has somewhere to get the weather
  from: a city, or Home Assistant. Before, it showed "No weather yet" until you
  set one.
- Spotify's volume row under Now Playing only shows once you've connected
  Spotify. Before, every Spotify song had a "Connect Spotify" button under it.
- The Microsoft Store version's monthly "Enjoying Isola?" notice opens the
  Store's rating form right over the island, and stops for good once you send a
  review. If the form can't open, the notice opens Isola's Store page instead
  and doesn't ask again.
- The bars that move with your music along the bottom of the island soften
  toward their tops and stop before the rounded corners, which used to cut the
  outer ones off. They grow straight out of the island's edge, and are quieter
  in the Ink theme.

### Fixed

- Sounds start sooner. Isola looked for new notifications every second and a
  half, so each one and its sound came up to that much late; it now looks the
  moment Windows stores one. Bluetooth headphones also need time to wake, and
  Isola starts waking them as the notification arrives, or as you point at the
  Sounds page, instead of when the sound is due.
- After the island tucked itself away for inactivity, a new pill (a timer, a
  download, a call, a meeting about to start) stayed out of sight; only media
  brought it back. Anything new in the pill now brings the island back, and it
  stays out while that runs.
- A slight swipe on a touchpad over the open island's tabs raced through all of
  them. A touchpad sends a swipe as dozens of small scroll steps, and each one
  moved a tab. The tabs now follow your fingers: every short stretch of travel
  moves one tab while you swipe, the selection leans toward the next tab on the
  way, and a quick flick can't race through them all or keep going after you
  stop. A swipe that drifts off the tabs onto what's under them stays with the
  tabs. Each click of a mouse wheel still moves one tab, and scrolling stops at
  the first and last tab instead of wrapping around.
- Converting a GIF to WebM always failed, and so did converting one to MP4 when
  its width or height was an odd number. A GIF's frames carry a transparency
  layer the WebM encoder won't take, and MP4's needs even sides; Isola now
  converts the frames to the usual video format first and rounds the sides down
  to even.
- App icons are sharp, with smooth edges. In the launcher, the Sound tab, the
  Shelf and the Convert tab, Isola asked Windows for a small icon and stretched
  it on a scaled screen, and drew the soft pixels around its edge as solid ones,
  so round icons looked cut into steps.
- The launcher closes the moment you open something. It used to stay on screen
  until Windows had started the app, over a second the first time. Links,
  folders and Windows' settings pages opened from anywhere in Isola no longer
  make it wait either.
- The Fahrenheit setting works with Home Assistant weather. Isola showed the
  weather in whatever unit Home Assistant sent, so the setting only changed
  Open-Meteo. Every source is now shown in °F, mph and inches (or °C, km/h and
  mm), and changing the setting updates the Weather tab at once rather than at
  the next refresh.
- The battery level on the island follows the battery down while you're
  unplugged. Windows tells apps when the charger comes or goes but not when the
  level drops a percent, so the island kept showing the level from when you
  unplugged. Isola now asks Windows to say when the percentage changes, and
  reads it once a minute as well.
- The check for a finished video shows every time. Browsers sometimes close
  their media session before saying the video stopped, and Isola only looked for
  the stop.
- Settings scrolls at your screen's full refresh rate while the island is
  moving. Both drew on one graphics device, and when two windows hand Windows a
  frame in the same refresh from one device, the second waits until about the
  next refresh. Settings missed every other frame, so a scroll ran at 60 frames
  a second on a 120 Hz screen. Settings now has a device of its own, and so do
  setup, the capture overlay and the recording controls.
- Scrolling in Settings is smoother on a laptop with a faster second screen
  plugged in. Each frame had to wait until the one before it was on screen, and
  that wait often ran past the laptop's next refresh, so a scroll ran at about
  75 frames a second on a 120 Hz screen.
- The last lines of the log and your settings survive a crash or a power cut.
  Both are now pushed through to the disk itself. A line is written before
  anything a driver might not survive (opening the graphics card, the camera or
  a recording, changing the brightness, Wi-Fi or Bluetooth), and a slow disk
  holds that up for 50 ms at most.
- The performance strip fits the screen with every reading turned on. It was
  wider than the window it's drawn in, so both ends were cut off. With only a
  reading or two, the strip now widens when a song or a notification hangs under
  it, instead of being narrower than what's under it.
- Clicking away from a text box on the island (a note, the timer, a link, the
  clipboard search) left the caret in it, and typing went on into it. A click
  anywhere else on the island, or in another window, now takes the caret out.
- Over a game the glow's colors hold still, and pick up where they left off
  afterwards. They kept drifting, and the frames that took weren't held to the
  two a second Isola draws over a game, so a G-Sync or FreeSync screen could
  flicker.
- On a 12-hour clock, the hover card's big clock now says AM or PM beside the
  time. It showed a bare "3:00".
- Settings and the island draw much faster on computers without a working
  graphics card. Faded list edges, greyed-out rows and check marks each drew the
  whole page a second time; there, they now redraw only what they cover, and
  some Settings pages take a fifth of the time they did.
- Previewing a ringtone or timer sound plays a couple of whole rounds and lets
  the last one ring out. It stopped after three seconds, often mid-note.
- The glow behind the song's cover fades out behind the tabs instead of ending
  in a straight line above the cover.
- Moving between tabs of different heights, the tab you're leaving keeps its
  layout until it's gone. Its buttons and lists used to jump up or down partway
  through.
- A Home Assistant script tapped in the Home tab no longer says "Running…" for
  15 seconds after it's done. A short script finishes before Isola looks again,
  so Isola now also takes a new "last run" time as the sign it ran.
- While Settings scrolls on a computer that can't keep up, a resting island
  animates at half its rate, so the window you're using stays smooth. It's back
  to full rate as soon as you point at it.
- The About page scrolls smoothly. It read Isola's memory use on every frame,
  and each read took about 7 ms; now it's read once a second.
- Closing an hour or day in the Weather tab fades it out, quicker than it
  opened, instead of cutting away in one frame. Switching between Hours and Days
  closes it the same way.
- While the launcher looks up an answer ("who is ada lovelace"), its placeholder
  looks like the card that's coming. It left a gap with a lone icon in it, and
  the results seemed to have slipped to the middle.
- The launcher no longer offers commands that only share scattered letters with
  what you typed: "who" put Downloads first. Missing letters ("clpbrd") and
  initials ("erb" for Empty Recycle Bin) still work.
- The small status text on Home Assistant tiles that are on is darker, so it's
  easy to read on the light tile.
- Buttons with an icon on the island kept their icon and label against the left
  edge, so a button wider than its label had all the spare room on the right
  ("Privacy settings", and others before it). Icon and label are now centered
  together, and in a narrow button the padding shrinks before the label is cut.
- A notice with two buttons cut off the end of its second line. Its width now
  allows for each button beside the text.
- Notes under a group of settings sat right on top of the next section's title.
  They now sit just under the group they belong to, in line with its text, with
  room before the next section.
- Dragging a Home Assistant light's brightness on its tile showed it at full
  brightness until the light reported back.
- Turning Weather off left its last temperature on the island's clock.
- A download whose file was moved, renamed or deleted keeps its size in the
  Downloads list and says "moved or deleted". It said 1 KB.
- The highlighted output device in the Sound tab shows its rounded left edge,
  which was cut off.

### VirusTotal

No security vendor flagged `IsolaSetup.exe`: 0 of 69 on 2026-12-20. [Full report](https://www.virustotal.com/gui/file/afdf239be08e9fec5bdc37d9f985eae9a2fc4e89e33d9a325ee3f5774e33dd08)

## [1.12.1] - 2026-12-12

### Changed

- Automations on the Home tab run when you click them, like scenes and
  scripts. A click used to switch the automation itself on or off. One that's
  turned off in Home Assistant still runs, and its tile says it's off.

### Fixed

- Windows Defender flagged Isola as Behavior:Win32/Persistence.A!ml on one PC
  and quarantined it. Isola registered its sign-in task again every time it
  started, and kept a Run entry in the registry next to the task, which is the
  kind of repeated startup writing that detection looks for. The task is now
  registered once and left alone, and the Run entry is only used when the task
  can't be made (an old one is removed).
- When an antivirus stopped Isola, its watcher took that for a crash and
  started it again right away. Being stopped that way no longer counts as a
  crash.
- Checking for updates by hand showed the download's progress in the pill, then
  interrupted it a few seconds later with "is available, downloading it now".
  That notice now only appears when nothing else is showing the download.
- After an update, the taskbar could keep showing the old icon for Settings,
  because Windows cached it. Setup now tells Windows the app and its shortcut
  changed, so the new icon shows.
- The Home tab with nothing chosen yet looked crowded, and its button had
  extra room after its label. The words and the button are now centered
  together with space around them, and the button is as wide as its label.
- A long name on a climate tile ran into its Mode button. It now ends before
  the controls.
- In Settings -> Home Assistant, the numbers on the kind buttons stayed the
  same while you typed a search. They now count what the search matches.
- A video could show "LIVE" for its whole length (seen with a YouTube
  premiere). Its length was read once as it started, sometimes before the
  browser had it, and not again. It's now read again once the title arrives,
  and a few more times while it's still missing.
- Ads in a browser video took over the island: YouTube hands each ad to
  Windows as if it were a video, with its own title and the advertiser as the
  artist, so the island showed the ad and announced it as a new track. It now
  keeps the video through the ads, with its progress held where they cut in.
  Something that turns out longer than an ad, or never gives way to the video,
  still shows.
- Long titles in right-to-left languages, such as Arabic and Hebrew, slid like
  English ones and opened on their last words. They now open on their first
  words, at the right, and slide the other way.

### VirusTotal

1 of 69 security vendors flagged `IsolaSetup.exe` on 2026-12-12. [Full report](https://www.virustotal.com/gui/file/889374906da92008e6dcac7a7f2aebce170ebda764386cde6c818cd1007e8507)

- Tamiza: ML:Win64/Generic.T5

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.12] - 2026-12-09

### Added

- Custom glow colors. Choose Custom under Glow colors, then click any of the
  three circles below it to open a color wheel. Drag on the wheel for the hue
  and saturation, use the slider for brightness, or type a code such as
  `#8B5CF6` or `rgb(139, 92, 246)`. The glow changes while you drag.

### Changed

- A new icon: a lowercase i in Isola's teal-to-violet gradient, cut with a
  slanted top and a square dot, on a dark tile with a soft glow behind it. The
  old one looked too much like another app's. At 32 px and under (the tray,
  title bars, a taskbar at 100%) the glow is left out, because at that size it
  bleeds into the letter and hides it.
- Version numbers drop the trailing ".0": this release is 1.12, and one with
  three fixes after it would be 1.12.3. Older releases were renamed to match
  (1.11.0 is now 1.11), and Isola shows its version the same way.
- The log is always the detailed one, and Settings no longer has a "Verbose
  log" switch. A report about a glitch is only useful with what the island
  decided along the way, and the switch was usually off when it mattered. The
  log stays on your PC unless you attach it to a report.
- The settings search lists only what you can set. Links (Support Isola),
  versions (FFmpeg), folders and files to open, previews, the Home Assistant
  list's filter and the Feedback form no longer show up as results. When the
  search names a page, such as "feedback" or "logs", that page shows up as a
  link at the top, and Enter opens it.
- The "About & Logs" page in Settings is now just "About". The log file is
  still at its foot.
- Home Assistant tiles read the way Home Assistant words things. A time shows
  as how long ago or until ("11 h ago", "In 12 h") rather than a raw
  timestamp, numbers are rounded and carry their unit ("472 MiB", not
  "472.001953125 MiB"), and a binary sensor says what it senses ("Open",
  "Connected", "Detected"). Sensors get icons that match what they measure,
  air purifiers show their preset, dehumidifiers their mode and the room's
  humidity, and media players what's playing.
- Settings -> Home Assistant is easier to arrange. Drag the grip at the end of
  a row to reorder, with a mouse or a finger, and the other rows step aside
  (the up and down buttons are gone). Search finds every word in any order,
  across names, IDs and kinds, and pills with counts narrow the list to one
  kind. Clicking anywhere on a row adds it, and each row shows its state the
  way the island words it.
- Tapping a media player's tile fits its state: off turns it on, playing
  pauses, paused or idle plays, and on with nothing playing turns it off.

### Fixed

- Dragging the island's size or glow strength slider in Settings no longer
  lags or spins up the fans. Every mouse move applied all of Isola's settings
  and saved the encrypted settings file, up to hundreds of times a second, so
  the faster the drag, the worse it got. The island now follows the slider
  once per frame, and the setting is saved once, when you let go.
- The tray icon is sharp on a scaled screen. Isola loaded it at 16 px and
  Windows stretched it (to 28 px on a screen at 175%); it now loads the size
  the screen's scale needs and swaps it when the scale changes.
- Settings and the setup's title bar showed the icon's 256 px picture shrunk
  to 16 px. They now use the picture made for their size.
- Turning Weather off now stops it at once. Until the next launch it went on
  asking Open-Meteo (or Home Assistant) for the weather every 20 minutes.
- Turning Media off now stops songs from popping out and from coloring the
  glow. The media watcher keeps running until the next launch, and the island
  went on listening to it.
- Turning the clipboard history on now starts it. If it was off when Isola
  started, it stayed off until the next launch.
- "Live waveform" is dimmed while the glow is off. The bars rise out of the
  glow, so the switch did nothing.
- With the timer turned off, the search no longer offers to start one.
- Changing Glow colors now changes the glow right away. Before, the new colors
  waited for the next song, notification or mode change.
- Turning an air conditioner on from the island showed a mode it wasn't in
  (the first in its list, "dry" for one) until Home Assistant caught up a
  second later. It now shows the mode it last ran in, from what Isola has seen
  or from Home Assistant's history, and plain "On" if neither knows.
- Sensor tiles looked like switches: a binary sensor that was on lit up like
  a device, and tapping it asked Home Assistant to toggle something that
  can't be toggled. Sensors now take no taps.
- A fan's tile showed an icon of window blinds. It shows moving air now.
- An air conditioner that reports no target temperature while off showed
  plus and minus buttons that did nothing. They're dimmed until there's a
  temperature to step from.
- Settings checks whether feedback is open every time it opens. A pause or
  resume made while Settings was closed only showed after Isola restarted,
  and the Feedback page showed the form for a moment before the paused notice
  replaced it. While the answer is on its way, the page shows a spinner.
- Pausing a song on Now Playing shrank the island by the visualizer's room
  under the lyrics while the lyrics stayed where they were, and playing grew
  it back, so it bounced on every pause. The room now stays while paused (it
  showed most with Spotify playing on a phone, where Isola can't hear it).

- The camera check set aside a new 1 KB buffer for each camera, inside its
  loop, so a PC with many cameras could in theory run out of stack. One buffer
  now serves them all.

### VirusTotal

1 of 69 security vendors flagged `IsolaSetup.exe` on 2026-12-09. [Full report](https://www.virustotal.com/gui/file/0a416dc41809d16087b7765db188f130db8429e9cded258b7e4b576db17622b7)

- Bkav: W32.Malware.64510C21

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.11] - 2026-12-08

### Added

- Capture mode, like ShareX's (Alt+Shift+S): it freezes the screen the
  pointer is on and holds the pointer there. A bar along the top picks a
  screenshot, a video, a GIF, the text in an area or a color. Tab switches,
  and so does another capture key pressed while it's open (the record key
  goes between video and GIF). Drag an area or click a window, move and
  resize it, then
  double-click it or press Enter. Right-click it to clear it, right-click
  elsewhere or press Esc to close. It's drawn at each screen's own resolution
  and scale. It opens from the shelf and the tray icon's menu too, and its
  keys sit under the left hand. Closed with a click or a key, it waits for
  the release before going, so the release never reaches the app under it.
- Screenshots: the tools under the bar draw on the area first (pen, arrow,
  box, ellipse, text, pixelate and blur, in seven colors), with undo (Ctrl+Z)
  and redo (Ctrl+Y). Undo also brings back a drawing removed with a
  right-click. The picture is copied and saved in Isola's Captures folder,
  and the island offers to keep it on the shelf.
- Drawings can be changed before the screenshot is taken, as in ShareX: click
  one to select it, then drag it, pull its handles to resize it, pick a color
  to recolor it, or change its size with the mouse wheel or the size button.
  Double-click a text to edit it, and Delete removes what's selected. Undo
  and redo cover all of it. A box or ellipse without a fill is picked by its
  line, so drawing inside one doesn't grab it.
- Boxes and ellipses can be drawn filled: the Fill button next to the size
  button, or F. With one selected, Fill fills or empties it.
- Blur next to Pixelate: a soft blur that hides what's under it without
  blocks.
- Screen recording, as a video or a GIF (Alt+Shift+R): a thin red frame marks
  the area, and a small bar beside it shows the time with Pause, Stop and
  Discard (the tray menu has Pause and Stop too). A paused recording comes
  out as one file without the pause. The file is copied, ready to paste into
  a chat, and saved in the Captures folder. Settings -> Capture picks its
  quality (Smaller, Balanced or Best) and frame rate (30 or 60). It uses the
  graphics chip's own encoder (NVIDIA, AMD, Intel, or Windows' own on
  Snapdragon) and falls back to the processor, with Isola's own FFmpeg.
- Videos record the computer's sound: every app's but Isola's own (its
  capture sounds stay out), within about 30 ms of the picture, measured on
  both ways Isola records the screen and on every encoder. Settings ->
  Capture -> "Record the computer's sound" turns it off. GIFs have none.
- Capture mode says what a mode is missing instead of failing: video and GIF
  need FFmpeg, offered with a Download button and its progress, and Text
  needs a text recognition language, with a button to Windows' language
  settings. Settings -> Capture shows FFmpeg's version, or a Download button.
- Isola leaves itself out of what you capture: the island and the strip are
  hidden from captures while capture mode is open or a recording is going,
  and capture mode and the recording frame never show up in any recording,
  Isola's or another app's like OBS.
- Capture sounds: a shutter for a screenshot, two notes up as a recording
  starts and down as it stops, a tap when text is copied and a droplet for a
  color. Each plays the moment it happens, whether or not music is on, since
  it answers something you just did, and replaces the usual notice chime.
  Settings -> Capture can turn them off.
- Copy text from the screen (Alt+Shift+T): the same area picker, and the text
  in it is copied, read offline by Windows. A picture on the shelf has a
  button that copies its text too.
- Pick a color from the screen (Alt+Shift+C), with a magnifier: its hex code
  is copied, and the notice shows it as RGB too.
- Search has "Screenshot", "Record the screen", "Record a GIF", "Copy text
  from the screen" and "Pick a color from the screen". The Screenshot command
  used to open the Snipping Tool.
- The Store version says when an update is waiting in the Microsoft Store,
  once per version, and a click opens Isola's Store page to update it. It
  asks the Store, not GitHub, so it only speaks up once the Store has the
  update. Settings -> About & Logs shows it too.

### Changed

- A notice's Keep on shelf button opens the shelf on what it kept, marked for
  a moment, instead of just closing. Over a game or while the island is
  stepped aside for a fullscreen app, it keeps the item quietly.
- A finished video's check can be dismissed by hand: click the island to
  open it (you can still replay it from Now Playing), and when the island
  closes the finished video goes, instead of after its minute.
- A download on the island says what it's doing instead of just
  "Downloading": its steps while it gets ready ("Opening TikTok", "Reading
  the formats", "Solving YouTube's check", "Starting 1080p"), then the size
  and speed as it comes down ("1080p · 4.2 MB/s"), then "Merging" and the
  other finishing steps. It works for every site yt-dlp supports.
- Finished downloads show how long ago they finished (`· 3d`), and hovering
  one shows the date and time.
- The Recent and Clipboard tabs show how long ago each item came (`5m`, `2h`)
  in place of its clock time, which shows on hover. Notes show how long ago
  each was added, and the Weather tab says how long ago it was updated.
- Shelf items show how long they've been there in their corner (`30m`, `3d`,
  `2w`), and hovering one shows what it is (a file's type and size, a
  picture's dimensions, a note's length, a link's site) and when it was
  added.
- Isola encrypts what it keeps on disk: the settings, notes, the shelf's
  list, the Spotify sign-in, the timer, the download history and its other
  small files are sealed with Windows' data protection for your account. A
  copy is useless on another account or PC, and a file changed outside Isola
  is set aside (as `.unreadable`) instead of being trusted. Files from
  earlier versions are sealed the first time this version starts. The
  settings file can't be edited by hand anymore. Screenshots, recordings and
  the files on the shelf stay ordinary files, since other apps open them.
- The log leaves private things out: your account and computer names, your
  user folder, the Home Assistant address, an owner's name in a device's
  name ("Alex's AirPods"), and the Spotify account. Song and video titles
  and search queries are logged only as their length and a short
  fingerprint, so a report can still tell two apart without saying what
  they were.
- Settings has three new tabs, so no tab is crowded: Games (the performance
  strip and its shortcut, out of Live Activities), Sounds (out of
  Notifications & Sounds, which is now Notifications) and Capture. In a short
  window the tabs scroll on their own, and the wheel over them no longer
  scrolls the page.
- The song's progress fill slides quickly to where you skip to instead of
  jumping there. A restart or a new song fades its fill in from the start
  (the old one fading out where it stood) instead of sweeping back across the
  island, and a new song's fill waits for its own position. With "Smooth
  transitions over games" off, it moves in one frame while a game is on
  screen.
- The hover card shows the third line Now Playing has (the app and album).
  In both, the title, artist and that line are centered against the cover,
  instead of sitting at its top with a gap under them, and the time and seek
  bar sit further from it. A video with no album shows its browser there.
- The visualizer is more accurate, and no bar copies another. The bars
  along the island's lower edge now run from bass on the left to treble on
  the right, instead of mirroring from the middle, with no more bars than
  there are bands. The bass is read over a longer stretch of sound, so its
  low notes no longer blur into one. All bands share one scale, so a single
  note lifts its own bar instead of a whole stretch of them. The treble is
  lifted less, so the mids (voices and most instruments) move again instead
  of sitting near the floor. Bands also read half a bin too high before.
- A long album name in the hover card and Now Playing slides back and forth
  like a long title, instead of ending in "...". While the card grows or
  shrinks it waits at the start.
- Settings search shows the matching settings themselves, grouped under
  their sections: switches, chips, dropdowns, sliders, text boxes and buttons
  all work right there, instead of a list of links that opened each section.

### Fixed

- Downloads with the quality set to "Best there is" came out as YouTube's
  old 360p file. Without a size limit, Isola didn't ask yt-dlp to rank by
  size at all, and among the formats in the chosen codec it ranked by
  language, which only that old file has. Now the sharpest one in the codec
  wins: 1080p for H.264, and up to 4K for VP9 and AV1. The codec setting
  also says how far each goes on YouTube, which has no H.265.
- A download whose title had a character outside plain English (a video
  ending in "…") failed with "It finished, but no file came out", though the
  file was in Downloads. yt-dlp reported the file's name in the PC's old
  codepage, so Isola looked for a garbled name. It now reports in UTF-8, and
  if a name still doesn't match, Isola finds the file it just wrote.
- A title with a run of emoji made the island lag: Windows 11 draws each color
  emoji from its vector layers every time, so the resting pill took 3.5 ms a
  frame instead of 0.4, and the open island 10 ms, too slow for a 120 Hz
  screen. Text with emoji is now drawn once into an image and reused, and costs
  what plain text does. That covers everywhere the island draws text: titles,
  notifications and their messages, Recent, the shelf, search, typing boxes and
  lone emoji (a chat message full of emoji took 6 ms a frame).
- A note entered from its right end (where its delete button comes in on
  hover) didn't light up or take a click: its area stopped short of that end.
- With MagicPods installed, every start showed an AirPods "Case open" card (and
  put it in Recent), even with Bluetooth off. To learn the battery levels,
  Isola reads back the recent part of MagicPods' log, and it was replaying the
  old lines' events as if they were happening then. The read-back now only
  restores the state.
- With nothing on the shelf, the Downloads list couldn't be reached: its
  button only showed once something was kept. An empty shelf now has a
  Downloads button beside its other two whenever there are downloads to list.
  Its clipboard button now reads "Add what's on the clipboard".
- A finished download's row under the link bar vanished after eight seconds,
  even with the shelf open in front of you. It now stays while the island is
  open; closed and opened again, the download is in the Downloads list.
- With "Smooth transitions over games" off, long titles still scrolled over a
  game (the song under the strip, for one), and each step of a scroll is a
  frame drawn over the game. They now hold still there, cut off with "…".
- A download's row in the Downloads list opened the video when clicked, and
  took its buttons' clicks with it: the folder button played the video
  instead of showing its folder. The row is now only for hovering, and its
  buttons do what they say. A failed or canceled row also lit up only while
  the pointer was on its Try again button.
- Rows in the Recent tab couldn't be hovered, so a long message never
  scrolled inside its row as it was meant to.
- Hover labels on the island's buttons (a notice's buttons, the timer's, the
  call's mute) were set but never drawn. They show now, after the usual
  400 ms warm-up.
- "Now playing" came a second and a half after a video or song showed in the
  pill. It waited that long so that websites' silent previews wouldn't pop
  it up, but a track whose sound has been heard can't be one of those, so it
  now shows as soon as the track is heard. One not heard yet still waits.
- Maximizing a window (Photos, for one) could put it over the island for a
  second or more: Windows raised it without a change of focus, so nothing
  told Isola to look. It now also looks when the window in front moves or
  changes size.
- The island could sink behind ordinary windows (Discord and Chrome over it)
  and stay there: Windows had put both of its windows under them while still
  marking them always-on-top, and Isola's own re-pin used a flag that made
  Windows skip the move. It now checks every two seconds and whenever a
  window comes forward, and puts itself back on top.
- Clicking a notice's button, or the notice, no longer opens the island's
  hover preview under the click, which looked as if the click had gone
  through to the island. The buttons on a notice show their names on hover.
- Text in Settings' boxes (search, the app lists and the rest) couldn't be
  selected with the mouse, only with Ctrl+A. Dragging selects now,
  Shift+click extends the selection and a double-click selects a word.
- Esc closed Settings as it was pressed, so its release went to the window
  behind, a game or a fullscreen video, which could act on it. Settings now
  closes when Esc is let go.
- A text box emptied with Ctrl+Backspace could stay blank without its
  placeholder: Windows sends that key as an invisible character too, and it
  was typed. It's ignored now.
- A notification cleared from Windows' notification center kept its buttons
  and reply box in Recent, and pressing them did nothing. Recent still lists
  it, without them.
- The red frame around a recording of a maximized window ran off the screen
  on one side and onto the next screen (a TV beside the laptop) on the
  other. Against a screen's edge it's now drawn just inside, which no
  recording shows.
- The island could vanish for up to two seconds after switching windows (closing
  Photos back to Chrome, clicking back into a game) and then reappear. When
  Windows gives the focus to a window, it sometimes puts that window above
  every always-on-top window a moment later; a plain always-on-top test
  window sank the same way, so this is Windows' doing. Isola only looked
  again every two seconds. It now also looks over the second after any
  window comes forward, starting within a few frames, so a sink is put
  right before it shows.
- The island put itself back on top whenever any ordinary window sat above
  it in Windows' order, even one on another screen that hid nothing, and
  each time it changed the window order while you were switching windows.
  It now only does so when a window really covers it, and the log notes
  which window was in front when it did.
- An automatic update showed two notices for the same version: "is
  available, downloading" and, seconds later after the restart, "Updated to".
  The first now only shows when the download is still going after a few
  seconds.

### VirusTotal

No security vendor flagged `IsolaSetup.exe`: 0 of 62 on 2026-12-08. [Full report](https://www.virustotal.com/gui/file/30e13240225e56c27758f343c9452b64585770ce85ca2eb1032f5f14d15408c6)

## [1.10] - 2026-12-06

### Added

- A performance strip for games. While you play, the island becomes one slim
  line at the top of the screen: frames a second, CPU and graphics card use
  and temperatures, memory, download and upload speed, and the time, each
  over a faint graph of its last minute. Settings -> Live Activities -> Games
  chooses what it shows, and Ctrl+Alt+F shows or hides it anywhere.
- Under the strip, a song, the timer or a download sits in its own pill
  (hanging from the strip in the notch style). Nothing covers the strip:
  notifications, calls, the volume and Caps Lock come in that pill as one
  line, then the song comes back, and a new song changes there instead of
  popping up over the game. Turn the pill off to see only the strip.
- Over a game the island takes no clicks, so every click goes to the game,
  and it makes no sound, whatever "Sounds while media plays" is set to. It
  doesn't hide while you play, and the strip shows even if the island was
  hidden. "Hold notifications until you're done" counts a game as focused,
  in a window as well as fullscreen.
- The strip is light on the game. Nothing is injected into it, the window
  keeps one size, and it redraws at most twice a second. Screen recordings
  and screenshots leave it out unless you turn that on (a capture card still
  records it). With G-Sync or FreeSync any frame drawn over a game can make
  the screen flicker, so "Smooth transitions over games" can be turned off to
  make every change in a single frame. Settings goes fully opaque while a
  game runs, so Windows doesn't blend it over the game.
- Isola tells a game by what it does: fullscreen with the graphics card busy,
  steady frames in a window, or a known game (Roblox, Minecraft) or one from a
  game library (Steam, Epic, Xbox, Riot) that's drawing. A video in Chrome or
  Plex, ShareX or Wallpaper Engine from Steam, Blender and OBS don't count.
  Once a game is known, its strip comes back the moment you return to it.
- The strip shows on the island's screen. With "Move the strip to the game's
  screen" on, the island slides over to the screen the game is on while you
  play, and back after.
- Frames a second are counted from the frame events Windows records, the ones
  PresentMon and the Xbox Game Bar read, by when each frame happened, so a
  game held at 140 reads 140. DirectX games are counted from DirectX's events;
  OpenGL and Vulkan games (Minecraft: Java Edition) from the graphics kernel's.
  Windows lets an account read them once it's in the Performance Log Users
  group, and the Allow button in Settings adds yours after one administrator
  prompt. In exclusive fullscreen (Minecraft's F11) Windows draws nothing over
  a game, the strip included; borderless or windowed shows it.
- Calls in apps show on the island: Discord, Teams, Zoom, Slack, WhatsApp and
  other call apps, or a meeting in your browser, with how long the call has
  gone and whether your microphone is on. The microphone button mutes you in
  every app at once, and Ctrl+Alt+M does the same from anywhere, fullscreen
  games included. Settings -> Notifications & Sounds -> Calls turns it off or
  changes the key.
- A song stays in the pill when a call, the timer or a download comes on, and
  that one shows in its own pill under the song (one shape in the notch
  style). Before, only the call showed, and each new song popped up over it.
- A notification you can reply to gets a box to type in on the island, with
  Send beside it. Enter sends too, and the notice waits while you type. The
  reply reaches the app the same way it does from Windows' banner. Texts from
  Phone Link get a Reply button that opens the conversation instead, since
  Phone Link only takes replies from Windows' own banner.
- More of what Windows notifications carry comes through: the sender's
  picture in place of the app's icon (round when the app asks for it), the
  line saying where a notification came from, progress bars, and green or red
  buttons. A notification that asks for no sound gets none, a long one stays
  25 seconds, and reminders and alarms stay until you deal with them (up to
  ten minutes).
- Settings has a search (Ctrl+F). It finds a setting by the words you'd use
  for it, not only the ones on the row ("fps", "keybind", "startup",
  "screenshot"), typos too, best match first. A result opens its section with
  the setting lit up for a moment.
- The song's pill shows how far along it is: a soft wash of the cover's color
  across the whole shape, fading out where the song has got to. YouTube and
  other players get it too.

### Changed

- Settings is 18 rows shorter, with every choice still there:
  - What the strip shows is one row of chips, and so are the indicators
    (volume, Caps Lock, keyboard language).
  - Each sound picker starts with Off, so a sound and its switch are one row.
    The three device sounds (connecting, charger, low battery) can each be
    off on their own, and the timer's sound moved from Widgets to the other
    sounds.
  - Peek on hover is one choice (Off, Quick, Normal or Relaxed) instead of a
    switch and a millisecond slider.
  - "In fullscreen apps" is one choice (Stay, Step aside or Only alerts)
    instead of two switches, the second of which only worked with the first
    on.
  - The rim's strength slider turns it off at 0%, replacing its own switch.
  - All four shortcuts are under Search & Keys.
  - The 24-hour clock moved to Appearance, since it changes the idle clock
    and the strip as well as the weather.
  - The frame counter's row only shows while it still needs your OK, and the
    MagicPods row only where MagicPods is installed.
  - The alert time is dimmed with notifications off, since it only times
    notifications.
- "Show the island on" is a dropdown of the connected screens, so it has room
  for several. A screen picked before and since unplugged stays listed as not
  connected.
- A new install starts as the notch, which blends into the top edge of the
  screen, instead of the floating pill. Anyone who already chose the pill
  keeps it.
- The tray icon's menu follows Windows' dark mode.
- Settings and the setup wizard draw their title bar in the same glass as the
  rest of the window. Windows' own title bar was lighter, so over something
  bright it glowed above a tinted window. The window buttons, Snap Layouts,
  dragging and resizing work as before.
- About & Logs names the apps Isola works with, MagicPods and Everything, with
  links to their websites.
- The README shows the performance strip, with a song under it.

### Removed

- The brightness indicator setting, which had nothing behind it.

### Fixed

- Clicking into or out of a game flashed the screen black with G-Sync. Every
  time any window came to the front, Isola put its windows back on top, and
  moving a window over the game made Windows recompose it. Isola now steps
  back on top only when a window actually covers the island, and Alt+Tab no
  longer counts.
- On Now Playing and in the hover card, the playback buttons jumped 36 to
  56 px when you skipped between songs with and without lyrics. The card was
  sized from the island's moving height instead of its final one.
- Hovering the island while a song had lyrics and a call or the timer was
  running drew the lyrics over that row. The row now sits under them.
- The island's bounce as it shrank dipped below its new size for a moment and
  cut its text off.
- A button on the notice of an app that only takes a click on Windows' own
  banner (Yes on Git's update question) opened the notification center and
  did nothing. It now presses that same button on Windows' notification.
- Recent showed a notification's text but not its buttons or reply box. They
  come along now and still work after the notice has gone.
- Caps Lock pressed while a video was fullscreen on another screen showed
  nothing. It shows now, unless a game or fullscreen app is on the island's
  own screen.
- The Caps Lock, keyboard and microphone notices took the colors of the music
  or video playing. They use the theme's, like the timer; the volume notice
  keeps the song's.
- The Microsoft Store version installed next to the GitHub one opened the
  setup wizard. It now starts straight away (asking a running GitHub island to
  quit) and offers to bring the settings over and remove the GitHub version.
- A paused video showed a check and disappeared a minute later after a video
  in another tab of the same browser played to its end and its tab closed.
  Every tab of a browser is one app to Windows, and the paused tab inherited
  the closed one's end. A session that takes another's place now starts
  fresh, and Isola follows its own changes.
- A video that finished stayed on the island with its check for a minute even
  after you closed its tab, opened another page or quit the browser. It now
  goes as soon as it's closed. A video whose site closes it the moment it
  ends (YouTube does) still shows the check for its minute.
- Escape, pressed to close search, also reached the window behind the island,
  so a video fullscreen on another screen left fullscreen. The window behind
  gets the keyboard back only once Escape (or Enter) is let go.
- Esc with a dropdown open in Settings closed the whole window instead of the
  dropdown.
- The Sound tab could list an app as "PID 1234". An app whose file Windows
  won't show is now named by its process, and one that has quit is left out.
- The setup wizard's pages slid slowly and in jerks, because it paused a fifth
  of a second between frames. It now draws every frame while something moves,
  and Windows' own minimize button no longer shows through behind its own.
- Settings looked like a different window when maximized, with a much heavier
  tint. It's now the same glass at any size.
- Settings maximized over a browser playing a video showed flat grey glass. A
  browser stops drawing a window that something fully opaque covers, so the
  glass blurred a blank page. Settings is now 254 of 255 opaque, which you
  can't see, and the video keeps showing through.
- The computer's details sent with feedback read the screens as it's sent, so
  a screen's scaling changed since Isola started is reported as it is now.

### VirusTotal

2 of 69 security vendors flagged `IsolaSetup.exe` on 2026-12-06. [Full report](https://www.virustotal.com/gui/file/7a1fa9e35b08bcf4b11d874669ecf7017595b3dd6a112bec5f5e64a2b07c4df8)

- Bkav: W32.Malware.1AF908BC
- Elastic: malicious (moderate confidence)

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.9.1] - 2026-12-01

### Added

- Clicking a notification in the island does what clicking Windows' own banner
  would: the chat, the download or the update it's about opens. Isola reads
  what the click does from Windows' notification database on your computer,
  then opens the link, calls the app's own handler the way Windows does, or
  starts the Store app. Before, a click only closed the notice.
- A notification's own buttons show under its text and work as they do on
  Windows' banner ("Stop reminders" on a Windows Security reminder, "Dismiss",
  an app's "Open"): all of them, up to the five Windows allows, in one row or
  two when their words don't fit one, on the notice and at the bottom of the
  open island alike. A tap works the same as a click, and dragging a notice up
  to send it away never presses a button. Windows' Snooze isn't offered, since
  nothing outside Windows can bring another app's notification back later.
- Feedback with the log attached starts with the computer's specs: the
  Windows version, the maker and model, the processor, graphics, memory,
  drives, the screens (resolution, refresh rate, scaling, HDR) and power. No
  names or folders are in it, and it goes through the same redaction as the
  log.

### Changed

- An app whose notifications only it can act on keeps Windows' own banner.
  Git's updater shows its "install the update?" question for 15 seconds and
  waits for a click on that banner; with the banner hidden and its first
  notification taken off Windows' screen, the update was never offered.
  Isola now notices such apps, leaves their banners alone, and a click on
  one in the island opens the notification center, where the real one is.

### VirusTotal

2 of 67 security vendors flagged `IsolaSetup.exe` on 2026-12-01. [Full report](https://www.virustotal.com/gui/file/bd8e0cc18970ed932c85eb8bd26fad76f63b939142702768ebf226957efa2eb8)

- Bkav: W32.Malware.BE9088B9
- Elastic: malicious (moderate confidence)

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.9] - 2026-11-29

### Added

- Lyrics for the song playing, under its buttons when you hover the island
  or open Now Playing: the line being sung lit and glowing, each word filling
  in over the time it's sung where the lyrics have word timings (a held word
  sweeps slowly, a quick one fades in), with the next two lines below sliding
  up as the song goes on. Right-to-left languages fill from the right, and
  scripts without spaces fill character by character. Only for music (music apps, and web
  players such as Spotify in a browser), never videos. They come from LRCLIB,
  a free, open lyrics database, and only on a strict match (the same title,
  artist and length); otherwise it says the song has no lyrics here. Turn
  them off in Settings -> Live Activities -> Lyrics.
- Pause and cancel buttons on the timer's row, under the hovered or open
  island, so a timer can be stopped without going to the Timer tab.
- What's new: click the version number in Settings -> About & Logs to read
  the changelog of every release, loaded from GitHub when you open it, in a
  popup over the page. Click beside it, press Esc or switch tabs to close it.
- The Microsoft Store version asks for a review about once a month, at a
  random moment: a notice on the island for 15 seconds that opens Isola's
  Store page when you click it. It never asks in the first three days, over
  something else on the island, or while notices wait for your media or game
  to finish. The GitHub version never asks.
- Signs over the pill: paused, it dims with a faint pause sign; played
  again, a play sign shows for a moment and fades; played to the end, a check
  stays for a minute, then the island goes back to its eyes. The next song,
  or YouTube's autoplay starting the next video, takes over at once.

### Changed

- The glow's pulse, the cover's glow and the bars move with the music measured
  against the song's own recent peak, so music played quietly (Spotify at
  75% in its own app peaks near a fifth of full scale) moves as much as loud
  music. They barely moved.
- With the island open, notices come in at its bottom: the island grows a
  row for them, with their buttons (Copy, Answer and Decline, Again and
  Stop). They used to drop in over the top of the island, and a timer's
  alarm or a call closed what you had open. Closing the island with a call or
  an alarm showing moves it to the pill.
- A song or video resumed part way through, or one already playing that
  takes the island (Spotify turned up from 0%), no longer pops out as if it
  had just started. The popup is for a track starting from its beginning.
- The waveform and the bars along the glow show the frequencies of what's
  playing, read from that app's own sound, so a kick drum lifts the bass bars
  and a cymbal the treble ones. Each frequency range is measured against its
  own recent peak, so the treble moves as much as the bass. They used to
  follow a single loudness level with made-up motion on top. In the pill the
  bass is on the left; along the glow it's in the middle, with the treble
  toward the ends. Where Windows can't capture an app's sound, the bars follow
  its loudness as before.
- Paused media stays in the pill for as long as it's open, and "Stay while
  media plays" keeps the island on screen for up to 30 minutes of pause. It
  used to go after a minute, so the island could hide itself after a pause.
  Once the media ends or is closed, or has been paused half an hour, the
  island can tuck itself away after the inactivity time again.
- The next song, or a skip, changes the title in the pill when it's already
  showing that app's music. The popup with the cover is for music starting,
  another app taking over, or the island tucked away; it used to come at
  every song, as if the music had only just started. Music you can't hear,
  like Spotify playing at 0% in its own app, never pops out.

### Fixed

- Isola could crash and restart itself, rarely (a few times a month), while
  music or a video played. Windows' media component can free a song's
  timeline twice when an app reads it just as the player replaces it, and
  Isola read it on every update, several a second from a browser. It now
  waits for a burst of updates to settle and reads at most once a second
  (the progress bar fills in between as before), and stops re-reading every
  player's timeline each time a site's preview opens or closes a session.
  The race is in Windows, so this makes it much rarer rather than impossible;
  if it happens, the island still comes back by itself.
- A summary of notifications named Messages twice ("Messages, Messages · Phone
  Link") when texts came from both your phone and your PC. A phone's app
  relayed by Phone Link is now named once, as the app it is.
- Pausing a video that had played for a while sent the island straight to its
  sleeping eyes. Windows reports only changes, so after ten minutes without
  one the pause looked like it came ten minutes after the video last played.
- A YouTube video that ended on its own vanished from the island at once: the
  tab closes its media session the moment the video ends. The island switched
  to Spotify, playing at 0%, and announced its song. The video now keeps its
  check for the minute; only music you can hear takes over sooner.
- Scrolling in Settings, and in the island's lists, was choppy on fast
  screens. Settings drew only when Windows' coarse timer woke it, and both
  windows waited for the display twice per frame, so a frame often came every
  other refresh. With two screens at different rates (a 120 Hz panel and a
  144 Hz monitor) the windows also kept time with the faster one, so one frame
  in six was thrown away on the slower. Each window now keeps time with its own
  screen. The text in a scrolling list also hopped a pixel at a time after any
  row with a sliding title, and Isola now draws on the GPU your screens are
  connected to (on a laptop set to use its discrete GPU for the display, every
  frame used to be copied across).
- What's new now opens with its transition (it appeared at once; closing had
  it), scales as one piece instead of its text reflowing as it opened and
  closed, and scrolls smoothly: the page behind it was drawn and blurred
  again for every frame.
- An app picked under Now Playing and then paused kept the island while
  another app became audible (Spotify turned up from 0%), until that one was
  paused and played again. It now lets go as soon as the other can be heard.
- Taking a screenshot with a tool like ShareX closed the open island: its
  capture overlay counts as fullscreen for a tenth of a second. The island
  now steps aside only for something that stays fullscreen.
- The glow's visualizer showed under the timer in the pill while music
  played; it shows only with the music.
- A video that started while a notice was over the tucked-away island didn't
  bring it back: when the notice ended, the island went back to hidden and
  stayed there for the whole video.
- A code at the start of a text, like "1938 is your OTP", got no Copy button
  when it looked like a year.
- A bank text that names the code, then the purchase, then the code ("OTP for
  your purchase of USD 125.00 at STORE is 482913") got no Copy button: the
  code was too far from the word "OTP". After "is", "use" or "enter" it can
  sit twice as far now.
- Texts that start with `<#>` (written for Android's automatic code reading)
  never offered their code, because the "#" made it look like an order number.

### VirusTotal

2 of 68 security vendors flagged `IsolaSetup.exe` on 2026-11-29. [Full report](https://www.virustotal.com/gui/file/4a5aa7c5b9452fee1384de62fa0a4ff783106b0450fa277e9e06d04e4c6aafd4)

- Bkav: W32.Malware.BC663E96
- Elastic: malicious (moderate confidence)

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.8.1] - 2026-11-21

### Fixed

- Switching between two players, the island took 1.5 seconds to follow even
  when the one you started could be heard and the one on screen was paused or
  silent. It follows at once now; a muted preview still waits its moment.
- "Sounds while media plays" turned notifications down, or off, for media
  that said it was playing but made no sound, like Spotify left playing at 0%
  in its own app. It now applies only when the media can actually be heard.

### VirusTotal

2 of 71 security vendors flagged `IsolaSetup.exe` on 2026-11-21. [Full report](https://www.virustotal.com/gui/file/a3d18172d60c3ab9a4bcefec74cc712e945f852a88695b5c66df5251879ed07a)

- Bkav: W32.Malware.2658C44E
- Elastic: malicious (moderate confidence)

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.8] - 2026-11-21

### Added

- More download options in Settings -> Downloads, as dropdowns: video
  quality from 480p to 4K, the video codec (H.264, H.265, VP9, AV1, or any;
  only ones your PC can play are offered), the file type (MP4, MKV, WebM),
  frame rate, English subtitles kept in the video, the audio format (MP3, M4A,
  Opus, FLAC, WAV) and its bitrate.
- A short notice names any app that starts or stops using the camera or
  microphone (Settings -> Notifications & Sounds -> Privacy, on by default).
  It's silent, and an app that uses them on and off all day, like a game
  recorder, only shows once in a while. It covers every camera, including
  the infrared one Windows Hello uses, and Isola never uses the camera or
  microphone itself.
- An island that tucked itself away after inactivity comes back when music or
  a video starts, and "Stay while media plays" keeps it there (turned off, it
  hides again after the inactivity time). One you hid yourself stays hidden.

### Changed

- Isola checks for updates when it starts and once a day, instead of every
  six hours. The download tools (yt-dlp, FFmpeg, QuickJS) follow the same
  schedule and Settings -> About & Logs -> Update automatically, and Check now
  checks them too once they're installed.
- "Remove the tools" stays in Settings -> Downloads, dimmed while the tools
  aren't downloaded, instead of appearing and disappearing.
- The clock face shows the date on the left and the weather on the right of
  the time, with AM/PM beside it (or the 24-hour time).
- Settings that depend on another one are dimmed, and don't respond, while it
  rules them out, with a note saying why where it isn't obvious: "Stay while
  media plays" when Hide after inactivity is Never, every sound setting when
  Island sounds is off, each sound choice when its own chime is off, glow
  options when the rim is off, weather details when Weather is off, "Lower
  the media for sounds" when sounds are muted while media plays, download
  options when Downloads is off, and more.
- A notice that changes in place, like the sound output as you cycle through
  them, fades from the old text to the new instead of swapping it.

### Fixed

- A notification dragged down opened search. It now springs back.
- The Downloads page scrolled a few pixels for nothing, and its note was cut
  off with "..." when downloads were off. "Update now" is gone once the tools
  are installed (Check for updates in About & Logs keeps them current), and
  "Get them now" shows while they aren't.
- The fades at the top and bottom of a scrolling list (and Settings) snapped
  on the moment it moved. They now come in gradually as you scroll away from
  an end, and ease off as you get back to it.
- An app's very first notification also showed as a Windows banner, since
  Windows only creates an app's notification settings as it first notifies.
  The island shows it and takes Windows' copy off the screen, and that app's
  banners stay off from then on.
- A text from your phone showed Phone Link's icon. It now shows as Messages
  with the sender's initials, or a message icon when the sender is a number,
  and an app relayed from your phone without its icon shows its first letter.
  Phone Link's own icon is only for Phone Link's own notices.
- A long notification was cut off after two lines. It shows up to three, as
  many as it really wraps to, and anything longer scrolls up slowly so you can
  read it all in the time it's on screen. Recent shows each message on up to
  three lines too, and longer ones scroll while you point at them.
- A code after a colon, like "Delivery code: 3036", gets a Copy button, also
  in a few other languages. A message that only mentions a code, like
  "could you provide an access code", no longer offers to copy a number from
  somewhere else in it.
- A Home Assistant tile you tapped went back to how it was a second later,
  then changed again once Home Assistant caught up (a cloud device like an
  air conditioner takes seconds to report). The tile now keeps showing what
  you asked for until Home Assistant reports it, for up to 15 seconds, and
  goes straight back if the change couldn't be sent.
- Stepping through an air conditioner's modes went back and forth, and could
  turn it off. Modes are now a list to pick from, without Off, since tapping
  the tile turns it on and off. Home Assistant select tiles use the same list.
- Home Assistant tiles have even space above and below, and the air
  conditioner's temperature buttons line up with its mode list.
- The Bluetooth switch in Devices sits beside its settings button.
- A video playing by itself never counted as heard, so a Spotify paused for
  hours, the one on the island, kept its place: the island didn't switch to
  the video, and notification sounds ignored Quieter and didn't lower it.

### VirusTotal

2 of 71 security vendors flagged `IsolaSetup.exe` on 2026-11-21. [Full report](https://www.virustotal.com/gui/file/9166d8acf0edd4fbd70ba229bc507aa413e44cb88c1fb9ad1b7dfeaaea08539d)

- Bkav: W32.Malware.13F9C3DF
- Elastic: malicious (moderate confidence)

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.7] - 2026-11-19

### Added

- Search suggests as you type and answers some questions itself, with no
  browser: definitions (`subsidized meaning`), translations
  (`translate subsidized to spanish`) and Wikipedia summaries
  (`who is alan turing`). Enter copies the answer. Off until you turn on
  Settings -> Search & Keys -> Web suggestions and answers, since it sends
  what you type to Google, the dictionary and Wikipedia. File and folder
  paths are never sent. See PRIVACY.md.
- While you're focused (Settings -> Notifications & Sounds): notification,
  call and notice sounds can play at full volume, quieter or not at all while
  media plays. The playing app dips while a chime or ringtone plays and comes
  back up gradually, the way a phone does (it always returns to its exact
  volume, even after a crash, and a volume you change meanwhile stays yours).
  Another setting holds notifications, calls and notices while
  media plays or a game or video is fullscreen on any screen. They come back
  as one summary when it stops, when fullscreen ends, or when you open the
  island. Timers and low battery always come through.
- "Stay while media plays" (Settings -> Behavior, on by default): music or a
  video keeps the island on screen, and the inactivity timer starts when it
  stops. Turned off, the island hides after inactivity as before.
- The island shows Isola's own updates: when one is found, how far it has
  downloaded, and when it starts installing.
- The download tools (yt-dlp, FFmpeg, QuickJS) show their progress on the
  island, with one notice when they're ready, updated or removed.
- A title too long for the island slides slowly back and forth so you can
  read it, its edges fading where there's more.
- A Recent tab lists every notification, call and notice the island showed
  since Isola started.
- The Weather tab switches between the next hours and the next days. Days
  show their high and low, rain chances show in blue, and clicking an hour
  or a day opens its details: feels like, rain, humidity, wind, UV and, for
  today, sunrise and sunset.
- A download, timer, update or tool download in progress also shows when you
  hover over the island or open it, not only in the pill.
- A soft sound for notices: fully charged, on battery, a display or sound
  output change, updates and the download tools, with its own switch and
  choice of four tones in Settings -> Notifications & Sounds.

### Changed

- Notifications and notices that arrive while you're typing in search wait
  until it closes, with a note in the search bar saying how many. Before, a
  banner dropped over the box you were typing in. A call or a timer still
  comes through, and when it's over search comes back with what you'd typed.
  If you moved to another app meanwhile, the text is there the next time you
  open search.
- The pill shows the song's artist after the title, in grey: "The Break Up -
  mgk". A new song pops up with every artist for a moment, then tucks back
  into one line, and the pill crossfades from one song to the next.
- A notification that arrives while the island is open drops in as a banner
  at its top instead of waiting until you close it. Clicking a notification
  or a call dismisses it, and hovering keeps it on screen.
- Every list, and Settings, shows a scroll bar when it has more to show. It
  stays dim until the pointer is over the list, the list makes room for it, and
  you can drag it or click along it.
- Weather icons follow the real sunrise and sunset instead of a fixed 6 am
  and 7 pm.
- The tabs scroll sideways when they don't all fit, and the open island never
  grows wider than its screen.
- Choosing which player to show works for any number of them. The one you
  can hear comes first, and of two you can hear, the one started last.
  Pausing the one on the island keeps it there, and a player picked by hand
  stays until another one starts.
- Switching between apps crossfades, in the pill and in Now Playing, and
  notices crossfade into each other.
- The waveform eases between moving and still, and lies still while the app
  makes no sound.
- The glow takes the song's colors only while the island shows the song. On
  the eyes, or the plain island, it goes back to your theme's colors. A
  notification or call shows its app's colors, or your theme's if it has none,
  and the song's come back when it goes. A new song's popup keeps the song's.
- New default sounds: Bloom for notifications, Warm for calls, Triple for the
  timer, Bubble for devices, Energy for the charger and Sink for low battery.
  Sounds you picked yourself stay as they are.
- Tooltips in Settings appear sooner, and they and the "?" popovers fade away
  instead of vanishing.
- The bell that opens Recent sits beside settings, and the tabs are centered
  between the buttons, with even space around each label.

### Fixed

- A phone call shows the caller's initials, as the iPhone does, instead of
  Phone Link's app icon (which only showed when looking it up worked, and
  said nothing about who was calling). A call relayed from a phone app, like
  WhatsApp, keeps that app's icon.
- A player turned to 0% in its own app (Spotify, for one) still moved the
  waveform and could take the island from what you were listening to.
  Isola now measures each app's own sound, for any player: Store apps like
  Apple Music and Media Player, browsers, Plex and the rest.
- Play and pause could show the wrong state when the app was slow to
  report, so the next press went the wrong way.
- Clicking along the progress bar briefly jumped back to the old position.
- Switching to Spotify with the island open squeezed its volume row against
  the controls until the island was closed and opened again.
- Tooltips in Settings waited for the mouse to move before they appeared.
- The Shelf's "Keep what's on the clipboard" did nothing for copied files and
  pictures; it keeps those now, and says so when the clipboard is empty.
- Pressing Tab in search typed a tab instead of moving to the result's actions.
- Sliding titles and scrolling lists moved in visible steps; they glide now.
- The glow faded to the theme's colors while a song popup slid away into the
  hidden island.
- Opening onto a tall tab, like Weather, made the island swell past its
  height and then shrink back.
- Opening Home with many tiles hitched, and showed a scroll bar for a moment.
  What the island shows is now laid out once, at the size it's growing to.
- Opening the island on Home before Home Assistant had connected kept another
  tab's height.
- Grabbing a scroll bar's thumb made the list jump to the pointer; it now
  moves only as you drag.
- The Weather tab's footer sat against the forecast, and the Shelf's button
  had more space after its label than before its icon.

### VirusTotal

1 of 71 security vendors flagged `IsolaSetup.exe` on 2026-11-19. [Full report](https://www.virustotal.com/gui/file/3c2cf2a4de4b9ea25f2ae1ba82abc27082a80c3572759ddd4eda018068dd7ac9)

- Bkav: W32.Malware.EDBC4E18

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.6] - 2026-11-19

### Added

- Touchscreen support. Tap the island to open it, drag sliders and the
  progress bar, scroll lists by dragging, swipe to change tabs or songs, and
  pull the island down to search. A tap just beside a button still presses
  it, and buttons that only showed on hover stay visible after a touch.
  Settings scrolls with a finger, stretching a little at either end.
- Right-click the island to hide it at once, instead of dragging it up.
  Right-click the top edge to bring it back.

### Changed

- Pressed buttons shrink a little less (to 97%), the same amount everywhere.
- New items on the Shelf and the help popovers in Settings fade in from 97%
  instead of growing from much smaller.
- The setup wizard slides each new page in from the right, and from the left
  when you go back.
- When you let go of the island after pulling it, it springs back at the
  speed it was actually moving.
- The island gets in the way less. It opens on hover only once the pointer
  has rested on it for 450 ms (it was 200), never while a mouse button is held,
  and not for a moment after you click near the top of the screen. Once
  hidden, it comes back only for a pointer resting at the top edge right above
  it, not anywhere across half the screen, and not when the pointer just
  passes over it.
- Dragging the island with the mouse does what you meant. A small nudge up no
  longer hides it, a drag that stops before you let go no longer flings it,
  and dragging it sideways skips the song or changes the tab instead of
  opening it.

### Fixed

- An island opened with a tap closed again a second later.
- Sliders couldn't be dragged with a finger.
- Tooltips in Settings never appeared. Now the first one shows after a short
  pause, and the next ones show right away.
- With two apps playing, a song changing in one you couldn't hear (Spotify at
  0% under a YouTube video) took over the island. The island now shows the
  app you can hear, and its waveform follows that app's sound instead of
  everything the speakers play.

### VirusTotal

1 of 65 security vendors flagged `IsolaSetup.exe` on 2026-11-19. [Full report](https://www.virustotal.com/gui/file/d85234310ac78bc3a27f522679572269ef0d58861e38df3b70438c48871f26bb)

- Bkav: W32.Malware.141CA1D4

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.5.2] - 2026-11-18

### Changed

- Settings: the Notifications tab is now Notifications & Sounds, since the
  island's sounds and their volume are set there too.

### VirusTotal

No security vendor flagged `IsolaSetup.exe`: 0 of 70 on 2026-11-18. [Full report](https://www.virustotal.com/gui/file/8fbfc0f3ae3bf0bd3812107b3947260b9ea4b04e07c6f0c9a6dda0bd565e889f)

## [1.5.1] - 2026-11-18

### Fixed

- Real phone calls showed as an ordinary notification and never rang. Phone
  Link puts the caller first and "Incoming call" under it, and 1.4 (while
  stopping messages that mention "calling" from ringing) only looked at the
  first line. A call is now recognized when "Incoming call" is a whole line of
  Phone Link's own notification, wherever it sits, and the caller shown is the
  name or number beside it.

### VirusTotal

1 of 66 security vendors flagged `IsolaSetup.exe` on 2026-11-18. [Full report](https://www.virustotal.com/gui/file/867c1d2f6c6dc6bfaba2bdaa55c64cc89dace594c913a4de7ff4baf93d40828c)

- Bkav: W32.Malware.220C3002

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.5] - 2026-11-18

### Added

- Downloads and conversion. Paste a link into the new bar at the top of the
  Shelf tab, choose Video or Audio, and press Enter: it downloads from YouTube
  and most other video and music sites, as an MP4 up to 1080p (or the best
  there is) or as MP3 or M4A. The progress shows in the pill while you do
  something else, and a popup says when it's done, with Open and Show in
  folder. Files go to your Downloads folder, a folder you choose, or the Shelf
  (Settings -> Downloads).
- Any video or song on the Shelf converts to MP4, MP3, GIF, M4A, WAV or WebM,
  or to a smaller MP4, from the button on its tile. Search results that are
  videos or songs offer it too.
- In search: `download` or `audio` and a link, `convert mp3` (or gif, mp4 and
  the rest), and `downloads` for the history. Pasting a link offers to
  download it.
- A Downloads panel on the Shelf lists every download and conversion, newest
  first, with its progress, a way to cancel, and Open, Show in folder or Try
  again when it's over.
- The work is done by yt-dlp, FFmpeg (the essentials build) and QuickJS. They
  aren't in the installer: Isola fetches them from each project's GitHub
  releases the first time you download (about 130 MB), checks each file
  against the checksum GitHub publishes, and updates them once a day. They're
  kept across Isola's updates and removed when you uninstall it. If Node.js is
  installed, YouTube downloads start about twice as fast.
- A sound volume setting, from 50% to 150%, with 100% in the middle. Letting go
  of the slider plays a chime at the new level. Your earlier volume carries
  over.

### Changed

- Sounds play the moment something happens. Each one used to start with a
  short silence (0.15 s, or 0.4 s on Bluetooth headphones) so a dozing output
  couldn't swallow its start. Now that silence is added only when the output
  really is asleep, not when music is playing or another sound just played.
  Each sound is also built once instead of for every volume, and Settings
  builds them all ahead, so a preview never waits.
- Checking a to-do in Notes draws its check mark instead of popping an icon in.
- The glow takes the colors of the cover of whatever is playing from the
  moment Isola starts, not only after the first track change.
- The README's animations are full-color WebP instead of GIF, so the glow no
  longer bands, and they show real songs, downloads and the Shelf.

### Fixed

- Three command icons in search were emoji (YouTube, UUID and Shut down). They
  use Isola's own icons now, like everything else.

### VirusTotal

No security vendor flagged `IsolaSetup.exe`: 0 of 71 on 2026-11-18. [Full report](https://www.virustotal.com/gui/file/e99fcd41007564a82cbdf56b80c23ac99bd89b5cb6f56f02ff30c9bf1fa8a1d8)

## [1.4] - 2026-11-17

### Added

- Settings -> Feedback: send a feature request or a bug report with a subject
  and a description, and optionally the log, with your account and computer names,
  folders, addresses, emails and tokens removed first. Each report carries a
  feedback ID, a one-way 16-digit number made from your computer, so reports from
  the same person can be told apart, and gets a report number of its own. It goes to
  the developer privately (a private database behind Isola's feedback
  service), one a day, and never the same report twice. A bug report's
  description shows how to lay out the steps to reproduce it.
- Settings -> About & Logs says who made Isola; the name opens the project's
  GitHub page. Support Isola opens its GitHub Sponsors page, and the repository
  has a Sponsor button.
- A notification with a sign-in or verification code (an SMS through Phone
  Link, an email, WhatsApp) gets a Copy button and stays 20 seconds, like
  Windows' own banners. The copied code stays out of clipboard history.
- If feedback is paused for a while, Settings -> Feedback says so (the form
  greyed out behind a notice, with Check again) instead of letting you write
  something that can't be sent.
- Quit Isola at the bottom of Settings stops it for now. It starts again the
  next time you open it, or with Windows if it's set to.

### Changed

- Scrolling lists (Sound, Home, Notes, Shelf, Clipboard and every Settings
  page) fade out at an edge with more to scroll toward, instead of cutting a
  row or tile in half.
- Icons that change (play and pause, mute) blur from one to the other instead
  of swapping in a single frame.
- Small round buttons can be clicked a few pixels outside the circle, and
  switches a little above and below the track. The Home Assistant entity rows
  in Settings space their move and remove buttons further apart.
- Navigation steps in text read "Settings -> Notifications" instead of using
  an arrow character.
- The repository's New issue page now points to Settings -> Feedback (and to
  private vulnerability reporting for security problems).
- New sounds, in higher quality: five notification chimes, six ringtones, six
  timer alarms, and their own sets for devices connecting, the charger and low
  battery. Each fades out instead of stopping short, they're matched in
  loudness (a held ringtone no longer sounds far louder than a click), and
  they play in stereo with a little room around them. Earlier choices move to
  the new defaults.
- The release pipeline runs each GitHub action at a fixed commit rather than a
  version tag that could be moved, and Dependabot proposes updates and
  security fixes for the actions and the NuGet packages. Secret scanning and
  push protection are on for the repository.

### Fixed

- A message relayed from the phone that happened to contain "calling" (a
  shopping app's "Your cart is calling") rang as an incoming call. Only Phone
  Link's own call notification counts as a call now.
- A ringtone could keep playing forever once its call left the screen
  another way than timing out (opening the island over it, a fullscreen app
  hiding it). It now stops whenever its call does, and any looping sound
  stops by itself after two minutes, whatever happens.

### VirusTotal

1 of 70 security vendors flagged `IsolaSetup.exe` on 2026-11-17. [Full report](https://www.virustotal.com/gui/file/b3142922d6854f73764fb174a82a0be4b6cb39b3f8e12ffe252b49e07e87c425)

- Bkav: W32.Malware.2E399881

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.3] - 2026-11-16

### Added

- The GitHub setup and the Microsoft Store version each offer to replace the
  other. The setup asks first when Isola Notch is installed; Isola Notch asks
  the first time it opens next to a GitHub install. Settings, notes and shelf
  carry over unless you choose to start fresh. Only one copy can run at a
  time, so having both meant the second one never started.

### VirusTotal

2 of 71 security vendors flagged `IsolaSetup.exe` on 2026-11-16. [Full report](https://www.virustotal.com/gui/file/ae71382c5e95896c7b050076a5bc5178c91234a329c14457ba897b07ad97a6f6)

- Bkav: W32.Malware.1693FFCB
- Rising: Trojan.Kryptik@AI.82 (RDML:5gcqf2nd3uhiqR2yRNE2UQ)

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.2.1] - 2026-11-16

### Changed

- The Microsoft Store version doesn't change Windows' notification settings and
  keeps its data in its own package folder: Microsoft didn't allow the
  capability both need. Its Settings link to Windows' notification settings
  instead, so you can turn off banners for the apps the island shows. The
  GitHub version is unchanged.

### VirusTotal

1 of 71 security vendors flagged `IsolaSetup.exe` on 2026-11-16. [Full report](https://www.virustotal.com/gui/file/9007fbb642dcccec4d2f852087f1b434b51a09c71e15c9b6e1f9299c373c9d3e)

- Rising: Trojan.Kryptik@AI.82 (RDML:9wZR37Vi+fkAkkVRblteLQ)

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.2] - 2026-11-15

### Added

- A Microsoft Store version, built from every release tag with the same
  version (store/README.md). As a Store app, Isola is updated by the Store
  instead of updating itself, starts with Windows through its package's
  startup task, and keeps its settings in the same folder as the GitHub
  version.

### VirusTotal

1 of 71 security vendors flagged `IsolaSetup.exe` on 2026-11-15. [Full report](https://www.virustotal.com/gui/file/e2ddf940e42f6390ee91c9e997f0fc2e8d29e9cd183b1fa83ec91320cd38b9f1)

- Rising: Trojan.Kryptik@AI.82 (RDML:etbeo/0+1VFCCcFGZOYM2g)

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.1] - 2026-11-15

### Added

- The setup's Options page links to the new privacy policy (PRIVACY.md).

### Changed

- The "Hide Windows' own popups and chime" switch says plainly that it changes
  each app's Windows notification setting and puts it back.
- Isola.exe and IsolaSetup.exe show Isola as product and company in their file
  properties.
- The volume popup shows the muted speaker and 0 when muted, instead of a
  "Muted" label that didn't fit.
- Settings uses a stronger tint when maximized, so a busy background doesn't
  wash color across the whole window.

### Fixed

- Hovering video previews on a web page (a TikTok profile, for example) made
  the island switch between the page and the song playing two or three times a
  second, re-coloring its glow each time. A newly playing session now has to
  keep playing for a moment (longer if it's only "a site is playing media")
  before it takes over. Sessions you pick, and falling back when one closes,
  are still instant.
- Each of those short-lived sessions left three event subscriptions behind.
- Sound previews in Settings: a ringtone picked within three seconds of
  another was cut short by the first one's stop. Short sounds now start with a
  moment of silence, longer on Bluetooth headphones, so an output waking from
  idle no longer clips them or swallows them until a second click.
- The "Spotify isn't playing on any device" line sat right under the play
  button; it now has room of its own.

### VirusTotal

2 of 71 security vendors flagged `IsolaSetup.exe` on 2026-11-15. [Full report](https://www.virustotal.com/gui/file/8d0c9ead8c4765ef6de81e74c6b428f680a74efc4b4b7c7ff2ca3b4f635729de)

- Bkav: W32.Malware.786E714D
- Rising: Trojan.Kryptik@AI.82 (RDML:h7SfisYideFMnCoejses7Q)

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.0.1] - 2026-11-15

### Fixed

- A Home Assistant token saved before 1.0, or typed into the config file by
  hand, stayed in plain text on disk until a setting next changed. Isola now
  encrypts it the first time it starts.
- The install carried the project's logo images, which the app never uses.
  Only its icon is installed now.

### VirusTotal

2 of 71 security vendors flagged `IsolaSetup.exe` on 2026-11-15. [Full report](https://www.virustotal.com/gui/file/48f1b08c526a3c90f8bbad5ea21dbea1c030303315d994e1cffa0cbdf1a1fa46)

- Bkav: W32.Malware.FBFF05A7
- Rising: Trojan.Kryptik@AI.82 (RDML:1Jdy4OrnpWnt0ZrElcCnyA)

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.

## [1.0] - 2026-11-15

The first public release.

### Added

- A dynamic island at the top of the screen, as a floating pill or a notch,
  that peeks on hover and opens into a dashboard on click.
- Popups for notifications (with the app's icon), Phone Link calls with answer
  and decline, track changes, Bluetooth devices and AirPods battery, screens,
  the charger and battery, volume, Caps Lock and the timer. Bursts queue and
  fold into a summary, and calls always go first.
- Isola's own notification chime, ringtone, timer bell and device sounds, each
  with several choices and its own switch.
- Dashboard tabs: Now Playing, Sound (output device and per-app volume), Home
  Assistant tiles, Weather, Notes, Shelf, Clipboard history, Timer and Devices.
- A launcher on `Alt+Space` with math, units, colors, world time, more than 60
  commands, quick notes and timers, web searches, and app and file search
  (through Everything when it's running, otherwise Isola's own index).
- Spotify's in-app volume under Now Playing, through a Spotify app of your own.
- A setup wizard that installs per user without administrator rights, and can
  update, repair or uninstall an existing install.
- Automatic updates from this repository's releases, checked against the
  release notes' SHA-256 and GitHub's own digest before they run.
- A help button next to settings that need explaining, such as the Home
  Assistant token and the Spotify Client ID.

### Security

- The Home Assistant token and the Spotify sign-in are stored encrypted with
  Windows' data protection for your account.
- The log records which app a notification or call came from, never who sent
  it or what it says, and the detailed log is off by default.
- Search replies are accepted only from Everything's own window and are read
  with every length checked against the message.
- Settings warns when Home Assistant is reached over plain `http://` outside
  your local network.

### VirusTotal

2 of 71 security vendors flagged `IsolaSetup.exe` on 2026-11-15. [Full report](https://www.virustotal.com/gui/file/eadf6631841398d7deba1fe98403dee29580c8ec2a562419526aa5684940e92a)

- Bkav: W32.Malware.DC1A85E5
- Rising: Trojan.Kryptik@AI.82 (RDML:ZYZ9i+F12CoNAy15plJ/Gg)

The setup isn't code-signed yet, and a new unsigned program often trips a few engines' heuristics. The source and the build are public, and the SHA-256 in the release notes is the file this report covers.
