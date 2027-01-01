# Store trailer

The 60-second trailer for the Store listing. The island in it is the real
island: `tests` runs it off screen at 4K and feeds it a pointer and keys that
move the way a hand does. Tabs, lyrics, themes and the command palette all
change through the island's own handlers and transitions. `edit.py` lays those
takes over a desktop wallpaper or a game, pushes the camera in, and adds the
captions, a feature grid, the name and the Microsoft Store badge, all cut to
the beat.

`cut.json` holds the song, its tempo, where its drop lands and the beats each
scene plays over. The takes and the edit both read it: a take's clicks are
timed to land on its beats, and the island's visualizer moves to the trailer's
own music. Changing the song or a scene's length means changing that file,
then recording the takes it affects again.

The music is "Electro Dreams" from Mixkit (https://mixkit.co/free-stock-music/,
track 190), under the Mixkit Stock Music Free License. That license doesn't
allow sharing the track on its own, so it isn't in the repository. It runs at
120 BPM, starts 10.04 s in, and its drop lands on the trailer's beat 12
(0:06), where the island opens. Its quiet stretch runs from beat 76 to 108,
and the closing grid comes in as the drums return.

The scene of windows (`windows_take.py`: arranging, Alt+Tab and the clipboard
panel, in one go) is drawn by `tests/ArrangeReel.cs` over made-up windows, with
its drops, clicks and keys on the beats of `cut.json`. Its captions compare
Isola with Windows, so they only say what was measured: on a Windows 11 test
machine (two cores, no graphics card), the middle of eleven tries each, Win+V
was all there after 126 ms (Windows' own: 325 ms) and Alt+Tab started to show
after 123 ms (Windows' own: 173 ms). Measure again before changing those words.

Calls, Home Assistant and reminders have no scene of their own anymore. Their
takes still fill their tiles in the closing grid, so keep them.

The wallpaper's recording is 35 s and its end doesn't meet its start, so it's
never looped: the opening and the scenes after the game each play a stretch of
it (`WALL_OPENING` and `WALL_REST` in `edit.py`), and the edit stops if a scene
would run past its end. `capture_take.py` takes the moment the capture overlay
opens in it, `WALL_REST` + 0.117.

Everything it reads lives in a work folder outside git (`.work/trailer`):
`media/real` (the songs on the island: `tracks.json`, covers, timed lyrics),
`wallpaper.mp4` (the desktop), `cs2/cs2-clip.mp4` (the game under the
performance strip), `music/mp3/190.mp3`, the same song as raw samples for the
visualizer (`ffmpeg -i mp3/190.mp3 -ac 1 -ar 48000 -f f32le 190.f32`), and `brand/badge.png` (the Store
badge as a PNG).

```powershell
# the island's takes, 4 pixels to the DIP so the close-ups stay sharp in 4K
cd tests
$env:TRAILER_SCALE = 4
foreach ($s in 'music','themes','strip','reply','call','download','convert','home','notes','palette','search','pins','tabs') {
  dotnet run -c Release -- --trailer $s ..\.work\trailer\takes\$s ..\.work\trailer\media\real
}
cd ..\store\trailer
python cs2clip.py <gameplay.mkv> 912.0 5.8 ..\..\.work\trailer\cs2\cs2-clip.mp4
python capture_take.py ..\..\.work\trailer 6.117     # the capture overlay over a made-up window
python windows_take.py ..\..\.work\trailer            # the scene of windows, after capture_take.py
python edit.py ..\..\.work\trailer preview.mp4 --scale 0.5     # a quick 1080p look
python edit.py ..\..\.work\trailer isola-trailer.mp4           # the 4K60 upload
```

The Store's screenshots and its hero art come from the same takes:

```powershell
python windows_take.py ..\..\.work\trailer --still 2.8   # the layouts without the island, for the picture of windows
python stills.py ..\..\.work\trailer ..\..\.work\partner-center\1.20
```

A take says when a click comes late for its beat: give the scene more room or
the pointer more speed. For a preview, record with `TRAILER_SCALE` 2 into
another folder and pass it as `--takes`.

`--png 12.5,30` writes single frames for checking, and `--from`/`--to` render
part of it. The GPU encodes by default (`--encoder x264` uses the CPU). Run
one render at a time: a 4K render holds about 5 GB.

## The first trailer

The 30-second trailer before it: a 3D laptop (Three.js) with the
README's real recordings on its screen, captions, and a soundtrack cut to it.
Rendered frame by frame in a headless Edge, so the timing is exact on any
machine. The Store screenshots, the hero art and the banner loop below still
come from it.

The music is "Ramp It Up" from Mixkit (https://mixkit.co/free-stock-music/,
track 69), under the Mixkit Stock Music Free License: free for commercial use,
including online ads, with no attribution. That license doesn't allow sharing
the track on its own, so it isn't in the repository: download it as
`tracks/69.mp3`. It runs at 120 BPM (119.84, nudged 0.13%); started 11.617 s
in, its drop lands on the first cut at 4 s and every scene change after is
on a downbeat.

```powershell
python tools\readme-media\record_all.py           # the recordings it uses (dark versions)
cd store\trailer
python frames.py                                   # the recordings as frames, backdrop keyed out
# Three.js 0.169.0 into lib\ (build\three.module.js and the examples\jsm files scene.js imports)
# and the Store badge: https://get.microsoft.com/images/en-us%20dark.svg as store-badge.svg
ffmpeg -i tracks\69.mp3 -af "atrim=start=11.617,asetpts=PTS-STARTPTS,atempo=1.00134,atrim=end=30,afade=t=in:d=0.4,afade=t=out:st=27:d=3:curve=qsin,highshelf=f=7000:g=-3,loudnorm=I=-16:TP=-1.5:LRA=11,volume=-2dB" -ar 48000 music.wav
node capture.mjs 60 0 30                           # out\00000.png ...
ffmpeg -framerate 60 -i out\%05d.png -i music.wav -c:v libx264 -preset slow -crf 15 -pix_fmt yuv420p -movflags +faststart -c:a aac -b:a 320k -shortest isola-trailer.mp4
```

`node capture.mjs still 5 12.5 ...` renders single frames to `stills\` for checking.
The output (frames, video, lib) stays out of git.

The Store screenshots come from the same scene: one composed frame each, the
island on the laptop's screen with the trailer's captions (`shots.json` lists
them):

```powershell
node capture.mjs shots shots.json ..\screenshots
```

The 16:9 Super hero art (artwork only, no text: the Store needs it for the
trailer to play at the top of the listing, and shows it after the trailer):

```powershell
node capture.mjs shots art.json ..\screenshots\art
```

The banner loop (the first trailer, which the Store plays muted behind the
listing's title): five scenes with no captions, the island kept right of
center in the middle of the frame, where the Store's wide banner crops it.
It is 20 s, ten bars of the music, and its last frame leads back into its
first. A stopped render picks up from the frames it already wrote.

```powershell
node capture.mjs banner banner.json bannerframes 60 4.8
python banner_encode.py
```

