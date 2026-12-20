"""Writes the sample data folder the README recordings run on: a config with
nothing personal (sounds, notifications, media and Windows' banner changes off,
so nothing real or audible shows up), made-up Home Assistant devices, notes, a
made-up clipboard history, and the songs and video shown playing (tracks.json:
real titles with their covers, which are fetched by hand into .work/media and
never committed: fake-friend.jpg, ribs.jpg, paradise.jpg, smii7y.jpg).

  python sample_data.py [notch|pill] [hello]
"""
import json, os, sys
from datetime import datetime, timedelta
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
WORK = HERE / ".work"
HOME = WORK / "home"
PORT = 8125


def pinned_apps():
    """The launcher's row of pinned apps: well-known ones, those that are installed here (their icons come from Windows)."""
    menus = [Path(os.environ[v]) / "Microsoft" / "Windows" / "Start Menu" / "Programs" for v in ("APPDATA", "PROGRAMDATA")]
    pins = []
    for title, link in (("Spotify", "Spotify.lnk"), ("Discord", "Discord.lnk"), ("Chrome", "Google Chrome.lnk"), ("Plex", "Plex/Plex.lnk")):
        found = next((m / link for m in menus if (m / link).exists()), None)
        if found:
            pins.append(f"{title}|{found}")
    return pins + ["Store|shell:AppsFolder\\Microsoft.WindowsStore_8wekyb3d8bbwe!App",
                   "Settings|shell:AppsFolder\\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel"]


def write(style="notch", hello=False, media=False, focus=False, calendar=False, theme="glass", pins=False):
    HOME.mkdir(parents=True, exist_ok=True)
    for f in HOME.iterdir():
        if f.suffix == ".log" or f.name.startswith(("timer", "isola.log")):
            f.unlink()
    cfg = json.loads((ROOT / "isola.config.example.json").read_text(encoding="utf-8"))
    cfg.update({
        "Style": style, "HelloOnLaunch": hello, "AutoHideMinutes": 0,
        # Sea glass over a plain page color is that color under its tint, so the take is exact
        "Theme": theme, "Glow": True, "GlowColors": "auto",
        "ShowOnTrackChange": False,
        "BluetoothAlerts": True, "AirPods": False, "DisplayAlerts": False, "BatteryAlerts": False,
        "VolumeHud": False, "CapsLockHud": False, "KeyboardLayoutHud": False,
        "Notifications": False, "Calls": False, "HideWindowsBanners": False, "Sounds": False,
        "AutoUpdate": False, "Clipboard": True, "Shelf": True,
        # the palette's quick answers (only what's typed in the take goes out); lyrics for the songs shown
        "WebAnswers": True, "Lyrics": True, "HoldWhileFocused": focus,
        # recordings with music use ShowcaseMedia (tracks.json): shown, never played. Bluetooth is on for its
        # tab, with made-up devices (ISOLA_SHOWCASE_DEVICES, set by record_all.py): never the real ones
        "Media": media, "MediaWaveform": True, "SpotifyVolume": False,
        # downloads go to a scratch folder here, never the real Downloads
        "Downloads": True, "DownloadTo": "folder", "DownloadFolder": str(WORK / "Downloads"), "DownloadQuality": "480", "DownloadCodec": "any",
        "WeatherSource": "homeassistant", "WeatherEntity": "weather.home",
        "HaBaseUrl": f"http://127.0.0.1:{PORT}", "HaToken": "sample",
        # the Calendar tab only in its own take: its meeting pill would show in every other one. The link is never
        # read (ISOLA_SHOWCASE_CALENDAR, set by record_all.py, shows a made-up day instead)
        "PinnedApps": pinned_apps() if pins else [],
        "Calendar": calendar, "CalendarLinks": ["https://calendar.example.com/sample.ics"] if calendar else [],
        "HaEntities": ["light.living_room", "light.desk_lamp", "light.kitchen", "scene.movie_night",
                       "climate.thermostat", "fan.bedroom_fan", "lock.front_door", "switch.coffee_maker"],
    })
    (HOME / "isola.config.json").write_text(json.dumps(cfg, indent=2), encoding="utf-8")

    now = datetime.now().astimezone()

    def st(eid, state, **attrs):
        t = (now - timedelta(minutes=12)).isoformat()
        return {"entity_id": eid, "state": state, "attributes": attrs, "last_changed": t, "last_updated": t}

    states = [
        st("light.living_room", "on", friendly_name="Living Room", brightness=204, color_mode="brightness", supported_color_modes=["brightness"]),
        st("light.desk_lamp", "on", friendly_name="Desk Lamp", brightness=140, color_mode="brightness", supported_color_modes=["brightness"]),
        st("light.kitchen", "off", friendly_name="Kitchen", supported_color_modes=["brightness"]),
        st("scene.movie_night", (now - timedelta(hours=20)).isoformat(), friendly_name="Movie Night"),
        st("climate.thermostat", "heat", friendly_name="Thermostat", current_temperature=21.5, temperature=22,
           hvac_modes=["off", "heat", "cool", "auto"], min_temp=7, max_temp=35),
        st("fan.bedroom_fan", "on", friendly_name="Bedroom Fan", percentage=50, percentage_step=25),
        st("lock.front_door", "locked", friendly_name="Front Door"),
        st("switch.coffee_maker", "off", friendly_name="Coffee Maker"),
        st("weather.home", "partlycloudy", friendly_name="Home", temperature=22, temperature_unit="°C", humidity=48, wind_speed=11),
    ]
    (WORK / "states.json").write_text(json.dumps(states, indent=1), encoding="utf-8")

    notes = [
        {"Text": "Book tickets for Saturday", "Done": False, "Created": (now - timedelta(hours=4)).isoformat()},
        {"Text": "Pick up the dry cleaning", "Done": False, "Created": (now - timedelta(hours=3)).isoformat()},
        {"Text": "Call the dentist about Thursday", "Done": False, "Created": (now - timedelta(hours=2)).isoformat()},
        {"Text": "Send the slides before lunch", "Done": True, "Created": (now - timedelta(hours=1)).isoformat()},
    ]
    (HOME / "notes.json").write_text(json.dumps(notes, indent=1), encoding="utf-8")

    # the shelf: a video and a song to convert, a picture, a link and a note. The files are real (empty but for their
    # size, so the tiles say "MP4 · 48.2 MB"); the picture is a plain gradient drawn here
    files = WORK / "shelf-files"
    files.mkdir(parents=True, exist_ok=True)
    for name, size in (("Holiday clip.mp4", 48_200_000), ("Podcast episode 12.mp3", 31_400_000), ("Trip to the coast.mov", 44_100_000)):
        with open(files / name, "wb") as f:
            f.truncate(size)
    sketch = files / "Evening sky.png"
    if not sketch.exists():
        from PIL import Image
        img = Image.new("RGB", (640, 400))
        top, bottom = (255, 159, 90), (94, 72, 196)
        for y in range(400):
            k = y / 399
            img.paste(tuple(round(a + (b - a) * k) for a, b in zip(top, bottom)), (0, y, 640, y + 1))
        img.save(sketch)
    shelf = [
        {"Kind": "file", "Path": str(sketch), "Added": (now - timedelta(minutes=12)).isoformat()},
        {"Kind": "file", "Path": str(files / "Holiday clip.mp4"), "Added": (now - timedelta(minutes=30)).isoformat()},
        {"Kind": "file", "Path": str(files / "Podcast episode 12.mp3"), "Added": (now - timedelta(minutes=50)).isoformat()},
        {"Kind": "link", "Text": "https://github.com/Scriptily/isola-notch", "Title": "Isola on GitHub", "Added": (now - timedelta(days=3)).isoformat()},
        {"Kind": "text", "Text": "Flight AB 123 lands 18:40, terminal 2", "Added": (now - timedelta(days=15)).isoformat()},
    ]
    (HOME / "shelf.json").write_text(json.dumps(shelf, indent=1), encoding="utf-8")

    # a made-up clipboard history (ISOLA_SHOWCASE_CLIPBOARD): Windows' own is never read in a take
    clips = [
        {"Kind": "text", "Text": "Ship it on Friday, then celebrate"},
        {"Kind": "text", "Text": "https://github.com/Scriptily/isola-notch"},
        {"Kind": "text", "Text": "Grocery list: oat milk, coffee beans, lemons, basil"},
        {"Kind": "files", "Text": "Holiday clip.mp4"},
        {"Kind": "text", "Text": "Meeting moved to 3:30 pm in room B"},
    ]
    (WORK / "clipboard.json").write_text(json.dumps(clips, indent=1), encoding="utf-8")

    # what's shown playing (ShowcaseMedia; nothing is played): three songs with word-timed lyrics on LRCLIB,
    # each starting at a moment with clean lines, and a video in the browser
    media = WORK / "media"
    media.mkdir(exist_ok=True)
    tracks = [
        {"Title": "fake friend", "Artist": "nothing,nowhere.", "Album": "Trauma Factory", "App": "Spotify", "Art": "fake-friend.jpg", "Duration": 169.45, "Position": 16.1, "Bpm": 140},
        {"Title": "Ribs", "Artist": "Poppy", "Album": "Empty Hands", "App": "Spotify", "Art": "ribs.jpg", "Duration": 219.55, "Position": 13.3, "Bpm": 76},
        {"Title": "Paradise", "Artist": "I Prevail, Amira Elfeky", "Album": "Paradise", "App": "Spotify", "Art": "paradise.jpg", "Duration": 197, "Position": 90, "Bpm": 150},
        {"Title": "Prop Hunt But With Paint", "Artist": "SMii7Y", "Album": "", "App": "Chrome", "Art": "smii7y.jpg", "Duration": 2025, "Position": 412, "Bpm": 110},
    ]
    (media / "tracks.json").write_text(json.dumps(tracks, indent=1), encoding="utf-8")
    # the same with the video first, for the YouTube takes
    (media / "tracks-video.json").write_text(json.dumps(tracks[3:] + tracks[:3], indent=1), encoding="utf-8")
    # the music take: Ribs, then a skip that lands just before "fake friend" sings a line, so the take can end
    # once that line has filled, in the pause before the next (lines that end mid-fill looked cut off)
    music = [dict(tracks[1], Position=15.2), dict(tracks[0], Position=21.9), tracks[2], tracks[3]]
    (media / "tracks-music.json").write_text(json.dumps(music, indent=1), encoding="utf-8")
    (WORK / "Downloads").mkdir(exist_ok=True)
    for f in ("downloads.json",):
        try: (HOME / f).unlink()
        except FileNotFoundError: pass


if __name__ == "__main__":
    write(sys.argv[1] if len(sys.argv) > 1 else "notch", "hello" in sys.argv[2:])
    print(HOME)
