"""Re-records every image and GIF in the README into assets/readme/, in a
dark version (GitHub's dark page color, #0d1117) and a white one, notch style.
The dark ones wear Sea glass. Over plain white that is a flat mid grey, so the
white ones wear Aurora.

Build the Debug island first (dotnet build Isola.csproj), then:

  python record_all.py            # everything
  python record_all.py home open  # only these
  python record_all.py home-dark  # only its dark version
"""
import os, subprocess, sys, time
from pathlib import Path

import sample_data

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
OUT = ROOT / "assets" / "readme"
PY = sys.executable

# name, showcase state, seconds, start delay, fps, still, extra, needs ("media": real tracks shown,
# "tools": the download tools, for a real download into the scratch folder)
VIDEO = "https://archive.org/details/BigBuckBunny_124"   # Big Buck Bunny, CC BY 3.0, from a site that lets scripts download
# Every clip opens straight into the island at work (no idle pill waiting first) and is over in a few seconds.
JOBS = [
    # ends after "You turned yours on me" has filled, before the next line
    ("lyrics", "expand:media", 6.9, 3.0, 30, False, ["--from-open", "150"], "media"),
    ("music", "peek;next@3.4", 7.85, 1.75, 30, False, ["--from-open", "150"], "music"),
    # opens on its pinned apps, then a question is typed over them
    ("search", "search;search:who is ada lovelace@1.5", 8.0, 1.9, 25, False, ["--from-open", "150"], ""),
    ("popups", "alert:10/2.3;alert:12/2.6@2.5;alert:0/2.8@5.3", 8.4, 1.65, 25, False, [], ""),
    # notices arriving while music plays wait, then come back as one summary once it's paused
    ("focus", "alert:10@0.2;alert:13@0.5;alert:0@0.8;pause@2.1", 6.5, 2.8, 25, False, [], "media"),
    # a real download: the waits (finding the video, the transfer) are sped up six times
    ("downloads", f"download:{VIDEO};downloads@3.2", 34, 0, 20, False, ["--from-open", "150", "--squeeze", "4"], "tools"),
    ("tour", "timer:754;expand:notes@0.1;expand:timer@1.8;expand:clipboard@3.5;expand:shelf@5.2", 7, 1.75, 30, False, ["--from-open", "150"], "media"),
    # two videos ready on the Convert tab, with what they can become
    ("convert", "convert:" + str(sample_data.WORK / "shelf-files" / "Holiday clip.mp4") + "|" + str(sample_data.WORK / "shelf-files" / "Trip to the coast.mov"), 6, 0, 5, True, [], "tools"),
    ("shelf", "expand:shelf", 6, 0, 5, True, [], ""),
    ("home", "expand:home", 6, 0, 5, True, [], ""),
    ("media", "expand:media", 7, 0, 5, True, [], "video"),
    ("weather", "expand:weather", 6, 0, 5, True, [], ""),
    ("system", "expand:system", 6, 0, 5, True, [], ""),
    ("calendar", "expand:calendar", 6, 0, 5, True, [], ""),
    ("controls", "expand:controls", 6, 0, 5, True, [], ""),
    ("notes", "expand:notes", 6, 0, 5, True, [], ""),
    ("clipboard", "expand:clipboard", 6, 0, 5, True, [], ""),
    ("devices", "expand:devices", 6, 0, 5, True, [], ""),
    ("timer", "timer:754;expand:timer", 6, 0, 5, True, [], ""),
    # the strip with a song under it, recorded after a minute so its graphs have filled
    ("strip", "strip", 6, 61, 20, False, [], "music"),
]


def main(only):
    sample_data.WORK.mkdir(parents=True, exist_ok=True)
    stub = subprocess.Popen([PY, str(HERE / "stub_ha.py"), str(sample_data.WORK / "states.json"), str(sample_data.PORT),
                             str(sample_data.WORK / "calls.log")])
    try:
        time.sleep(1)
        for theme, bg in (("dark", "0d1117"), ("light", "ffffff")):
            for name, state, secs, delay, fps, still, extra, needs in JOBS:
                if only and name not in only and f"{name}-{theme}" not in only:
                    continue
                sample_data.write("notch", hello=(name == "hello"), media=True, focus=(name == "focus"), calendar=(name == "calendar"), pins=(name == "search"),
                                  theme="glass" if theme == "dark" else "aurora")
                # animations as WebP: full color, so the glow's gradients stay smooth (GIF's 256 colors banded them)
                out = OUT / f"{name}-{theme}.{'png' if still else 'webp'}"
                cmd = [PY, str(HERE / "record.py"), state, str(secs), str(out), "--delay", str(delay), "--fps", str(fps), "--bg", bg, *extra]
                if still:
                    cmd.append("--still")
                env = dict(os.environ)
                env["ISOLA_SHOWCASE_CLIPBOARD"] = str(sample_data.WORK / "clipboard.json")   # never the real clipboard
                env["ISOLA_SHOWCASE_DEVICES"] = "1"   # made-up Bluetooth devices (the sample config turns Bluetooth on)
                # every take has a song (or the video) on, so Now Playing is among the tabs
                env["ISOLA_SHOWCASE_MEDIA"] = str(sample_data.WORK / "media" / {"video": "tracks-video.json", "music": "tracks-music.json"}.get(needs, "tracks.json"))
                env["ISOLA_SHOWCASE_PERF"] = "1"   # a made-up laptop in the System tab, never this one's apps
                env["ISOLA_SHOWCASE_TIME"] = "2026-06-09T09:41:00"   # a made-up time of day, never the recording's
                if name == "calendar":
                    env["ISOLA_SHOWCASE_CALENDAR"] = "1"   # a made-up day of meetings, never a real calendar
                if name == "strip":
                    env["ISOLA_SHOWCASE_FPS"] = "141"
                if needs == "tools":
                    env["ISOLA_TOOLS"] = str(sample_data.WORK / "tools")
                    env["ISOLA_DOWNLOAD_RATE"] = "40M"   # a 480p copy (about 55 MB); the take speeds through the wait
                r = subprocess.run(cmd, capture_output=True, text=True, env=env)
                print(name, theme, (r.stdout.strip().splitlines() or [""])[-1], r.stderr.strip()[-300:])
    finally:
        stub.terminate()


if __name__ == "__main__":
    main(set(sys.argv[1:]))
