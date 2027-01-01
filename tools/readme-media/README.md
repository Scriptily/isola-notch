# README media

The scripts that make the images and animations (WebP, full color, so the
glow's gradients don't band as they did in GIFs) in the main README and the logos in
`assets/`. Re-record whenever a feature on the page changes, so the page
always shows the app as it is.

They run the development build on a made-up data folder (sample Home Assistant
devices, notes, weather), so nothing from your own computer appears, and they send no
keyboard or mouse input: each state is opened with the `ISOLA_SHOWCASE`
switch, over a solid backdrop drawn with `ISOLA_BACKDROP`.

Windows only. Needs Python 3 with Pillow (`pip install pillow`).

```powershell
dotnet build Isola.csproj                         # the Debug build the scripts run
python tools\readme-media\record_all.py           # every README image, dark and light
python tools\readme-media\record_all.py lyrics    # just one
python tools\readme-media\capture.py              # the capture-mode animation, dark and light
python tools\readme-media\panel.py                # the clipboard and emoji animation, dark and light (build tests in Release first)
python tools\readme-media\switcher.py             # the window switcher animation
python tools\readme-media\arrange.py              # the two animations of arranging windows: joining, and the layouts
python tools\readme-media\announce.py             # the Announce notifications animation
python tools\readme-media\logos.py                # the logos and wordmarks
python tools\readme-media\themes.py               # the six themes side by side, from assets\themes
```

| | |
|---|---|
| `record_all.py` | Every README image, each in a dark (`#0d1117`, GitHub's dark page) and a white version, in the notch style: Sea glass on the dark page, Aurora on the white one, where the glass would be a flat grey |
| `record.py` | One take of one state. Closes the installed island for the take and starts it again afterwards |
| `sample_data.py` | Writes the sample data folder into `.work/` (ignored by git) |
| `stub_ha.py` | A stand-in Home Assistant serving the sample devices on `127.0.0.1:8125` |
| `capture.py` | The capture-mode animation. Capture mode freezes what's on screen, so it draws a made-up desktop, has the tests' runner drive a real capture overlay over it (`--capture-reel`: its own mouse handlers, clicks on its bars, drags and typing, never shown), then adds Windows' own cursors, click rings, the shutter flash and the recording's frame and bar |
| `panel.py` | The clipboard and emoji animation. Draws an email being written on a made-up desktop, and the tests' runner opens the real panel over it off screen (`--panel-reel`: its own keys, a made-up clipboard, never shown) at the text cursor |
| `switcher.py` | The window switcher animation. Draws made-up windows on a made-up desktop, and the tests' runner opens the real switcher over them off screen (`--switch-reel`: its own keys, none of this computer's windows, never shown) |
| `arrange.py` | The two animations of arranging windows. Draws `switcher.py`'s made-up windows at every size they have on their way, and the tests' runner drags them off screen with a made-up hand (`--arrange-reel`) through the app's own snapping, glass, layouts and offers |
| `announce.py` | The Announce notifications animation. The tests' runner shows made-up notices on the real island off screen (`--announce-reel`) and has Isola's own voice say them, so the words light up when they're heard; nothing is played. Needs the English voice Serena, which Settings -> Notifications downloads |
| `themes.py` | The themes picture: the theme picker's own pictures (`assets/themes`, drawn by the island's renderer; make them again with the tests' `--theme-previews` command), named, on each page color |
| `logos.py` | The icon with the name, with and without the tagline, and the name alone |
| `social.py` | The repository's social preview (1280x640) from the Store's hero art; upload it in Settings -> General -> Social preview |

`ISOLA_SHOWCASE_PERF` (a made-up laptop for the System tab and the battery) and
`ISOLA_SHOWCASE_TIME` (a made-up time of day) keep this computer out of every take.

Two more switches for recordings: `ISOLA_SHOWCASE_MEDIA` (a tracks.json in
`.work/media`) shows real songs playing without playing anything, and
`ISOLA_TOOLS` points at a copy of the download tools so a take downloads for
real (slowed by `ISOLA_DOWNLOAD_RATE`, into `.work/Downloads`). Showcase states
chain: `download:<link>;rest@6;expand:shelf@13.5`.

A take keeps a frame only if the window's edges show the backdrop. Until the
island draws its first frame, its window shows whatever is behind it on the
desktop, so a take that never gets clean is thrown away instead of saved.

The README switches each image by theme with
`<picture><source media="(prefers-color-scheme: dark)" ...>`, so neither theme
shows a box around them.
