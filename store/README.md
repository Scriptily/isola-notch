# Microsoft Store package

Isola ships in two forms built from the same tag with the same version:

| | GitHub release | Microsoft Store |
|---|---|---|
| File | `IsolaSetup.exe` (per-user installer) | MSIX package |
| Signing | none (see [CODE_SIGNING_POLICY.md](../CODE_SIGNING_POLICY.md)) | signed by Microsoft when it passes certification |
| Updates | Isola updates itself from GitHub releases | the Store updates it; Isola never checks GitHub |
| Start with Windows | sign-in task and Run entry | the package's startup task |
| Hiding Windows' own banners | Isola turns them off per app and restores them | the same, written by a copy of Isola outside the package (`src/Services/OutsidePackage.cs`) |
| Settings, notes, shelf | `%LOCALAPPDATA%\Isola` | that same folder if it already exists (a GitHub install made it); otherwise the package's private copy, removed on uninstall |
| The other one installed | the setup asks first whether to replace the Store version | asks at first start whether to replace the GitHub install |

Replacing either way keeps settings, notes and shelf unless the user switches
that off (`src/App/Switchover.cs`). The Store version removes the GitHub
install with that install's own uninstaller, which runs outside the package,
so the sign-in task, uninstall entry and shortcut really go and Windows'
banners are restored. The GitHub setup copies the Store version's private data
(if any) into `%LOCALAPPDATA%\Isola` before removing the package with
`Remove-AppxPackage`, and leaves the package alone if that copy fails.

The package is unsigned when it's uploaded: Partner Center signs it with
Microsoft's certificate after certification, so it doesn't wait on code
signing for the GitHub download.

## Files

| | |
|---|---|
| `AppxManifest.xml` | The package manifest, with `{{tokens}}` for the identity and version |
| `identity.json` | The package identity from Partner Center (public values, not secrets). Placeholders until the name is reserved |
| `build-msix.ps1` | Builds `dist\Isola-<version>.msix` (version from `VERSION`: x.y as x.y.0.0, x.y.z as x.y.z.0); `-Register` installs the unpacked build on this computer |
| `make_tiles.py` | Redraws the tile and logo images in `assets/` from `assets/island.png` |

## Releasing

Every `vX.Y` (or `vX.Y.Z`) tag runs `.github/workflows/release.yml`, which builds the GitHub
setup and this package from the same source, and submits the package to
Partner Center. Certification takes up to three business days, and the Store
updates installed copies itself.

To submit a package yourself instead (with a listing update, say), set the
repository variable `STORE_SUBMIT` to `manual` before tagging: the run still
builds the package and keeps it as the artifact `Isola-<version>-msix`
(`gh run download <run> -n Isola-<version>-msix`). Delete the variable to go
back to automatic submission. A release must never run while a submission is
open in Partner Center: the Store tool deletes a pending one it finds.

## One-time setup

1. **Partner Center account.** Register as an individual developer at
   [storedeveloper.microsoft.com](https://storedeveloper.microsoft.com/) (free for
   individuals; it asks for ID verification).
2. **Reserve the name.** Apps and games -> New product -> MSIX or PWA app. Done:
   "Isola" was taken, so the first Store name was Isola Notch. Since 1.20 the
   listing is called **Isola - Notch for Windows**. The package keeps "Isola
   Notch" as its display name, so that name has to stay reserved too. The app
   calls itself Isola.
3. **Copy the identity.** Done: `identity.json` holds the values from the
   product's Product identity page. The Store ID is **9NW22R7PVDQT**
   (listing: https://apps.microsoft.com/detail/9NW22R7PVDQT).
4. **First submission, by hand.** Done: 1.2.1 passed certification and went
   live on 2026-11-16 (https://apps.microsoft.com/detail/9NW22R7PVDQT). The
   first attempt was refused only for `unvirtualizedResources` (see below).
5. **Automatic submission.** Done on 2026-11-16. Partner Center's "Create"
   button under Tenants leads into a Microsoft business account that needs a
   tax number, so the directory came from a free Azure account instead:
   - azure.microsoft.com/free (individual) creates a "Default Directory". The
     trial subscription can lapse; the directory and the app below stay free.
   - In that directory: a user `admin@<domain>.onmicrosoft.com` with the
     Global Administrator role (Partner Center's **Associate** only accepts a
     work account), and an app registration "Isola releases" with a client
     secret.
   - Partner Center -> Account settings -> Tenants -> Associate, signed in as that
     admin; then User management -> Microsoft Entra applications -> add "Isola
     releases" as **Manager**. Seller ID is under Legal info -> Developer.
   - Repository secret `REPORT_KEY`: what the app's reports to the hub are signed
     with (`tools/report-key.ps1`). The release stops without it.
   - Repository secrets `AZURE_AD_TENANT_ID`, `AZURE_AD_APPLICATION_CLIENT_ID`,
     `AZURE_AD_APPLICATION_SECRET`, `SELLER_ID`; variables
     `STORE_PRODUCT_ID=9NW22R7PVDQT` and `STORE_SECRET_EXPIRES` (the secret's
     expiry date).

## Keeping access working

The client secret expires (24 months at most) and can't renew itself.
`.github/workflows/store-check.yml` signs in and reads the listing on the 1st of
every month without submitting anything, and `release.yml` does the same before
each submission. Within 60 days of `STORE_SECRET_EXPIRES`, or if sign-in fails,
it opens an issue titled "Renew the Microsoft Store client secret" with the
steps, and closes it once the check passes. Test it with
`gh workflow run store-check.yml -f pretend_days_left=30`.

GitHub pauses scheduled workflows in a public repository after 60 days without
a commit, so in a quiet stretch the monthly check stops; the check in
`release.yml` still catches an expired secret at the next release.

If certification fails or Partner Center is down, the package is still an
artifact of the release run (`Isola-<version>-msix`) and can be uploaded by
hand: Isola - Notch for Windows -> Update -> Packages.

## Trying the package on this computer

Turn on Developer Mode (Settings -> System -> For developers), close the GitHub
install's island, then:

```powershell
.\store\build-msix.ps1 -Register      # installs the unpacked build
Get-AppxPackage *Isola* | Remove-AppxPackage   # removes it again
```

Microsoft's certification checks can be run locally with the App
Certification Kit (as administrator):

```powershell
& "${env:ProgramFiles(x86)}\Windows Kits\10\App Certification Kit\appcert.exe" test -appxpackagepath dist\Isola-<version>.msix -reportoutputpath wack.xml
```

## Listing text

The listing as of 1.24. Partner Center takes it by hand, in a
submission made with `STORE_SUBMIT=manual` (see Releasing above).

**Name**

> Isola - Notch for Windows

**Short description**

> A Dynamic Island for Windows: a notch or floating pill at the top of your screen with your music and its lyrics, notifications you can answer, calls, your calendar and a launcher, plus a better clipboard panel and Alt+Tab than Windows' own. Free, open source and private.

**Description**

> Isola is a Dynamic Island for Windows: a notch that blends into the top of your screen, or a floating pill, that shows what's going on as it happens. The song playing with its cover and lyrics. Notifications with their buttons and a reply box. Calls from your phone or in Discord, Teams and Zoom, with one key to mute you everywhere. Your next meeting with a Join button. AirPods battery as they connect. A download, a timer, a focus session.
>
> Click it for its tabs: Now Playing, Home Assistant, weather, your calendar, the computer's processor, graphics and memory, switches for Wi-Fi, Focus and the power mode, reminders and to-dos, a shelf for files, downloads, a converter, clipboard history, a timer and stopwatch, and a camera mirror. Press Alt+Space for a launcher that finds apps and files, does math and units, and runs commands. Ctrl+Alt+F1 to F4 take a screenshot, record a video or GIF, copy the text in an area or pick a color.
>
> It also does two of Windows' own jobs better. Win+V opens a clipboard panel where you're typing: search what you copied, paste several texts at once, clean the tracking off a link, find an emoji by what you'd call it. Copied passwords are blurred. And if you turn it on, Alt+Tab opens on the screen you're using, with your windows live: type to find one, press its number, or put them side by side without letting go of Alt.
>
> Isola can read your notifications out loud too, and tell you who's calling, in one of 37 natural voices in eight languages. The voice is made on your PC and is off until you turn it on.
>
> Pick one of six themes, from a colored glow to frosted Sea glass or plain black. While you play, the island becomes a slim strip with your frames a second and how busy the computer is.
>
> Isola shows your notifications from the start, in place of Windows' own popups. It tells you so once, and one click brings Windows' popups back. For downloading and converting it gets three open-source tools (yt-dlp, FFmpeg and QuickJS) from GitHub on first start, about 130 MB, and keeps them up to date; Settings -> Downloads removes them.
>
> It's light (about 35 MB of memory, under 0.1% CPU at rest), has no account, no ads and no usage tracking, and is free and open source under GPL-3.0.

**Product features** (one per line)

- A notch or floating pill at the top of the screen, in six themes including frosted Sea glass
- The song playing, with its cover, a visualizer and lyrics that light up word by word
- Notifications with their buttons and a reply box; calls from your phone through Phone Link
- Calls in Discord, Teams and Zoom with a timer, and Ctrl+Alt+M to mute you in every app
- A better clipboard panel than Windows' own on Win+V: search, paste several texts at once, emoji and symbols
- A better Alt+Tab, if you want it: live windows on the screen you're using, found as you type
- Notifications and callers read out loud in a natural voice made on your PC
- Your calendar's meetings with a Join button for Teams, Zoom, Meet and Webex
- Screenshots, screen recordings and GIFs, text from any area, and a color picker
- A launcher on Alt+Space: apps, files, math, units, web answers and 60+ commands
- A performance strip in games: frames a second, temperatures, memory and network
- Home Assistant lights, scenes, climate and locks, a click away
- Reminders typed like you say them, a timer with focus sessions, and a stopwatch
- Download a video or its audio from a link; convert, compress or zip videos, songs and pictures
- AI coding agents: progress, and Allow or Deny their requests from the island
- Bluetooth devices and AirPods battery as they connect
- About 35 MB of memory, no account, no ads, no usage tracking, open source

**Search terms** (seven at most, 30 characters each)

- dynamic island
- notch
- lyrics
- notifications
- clipboard history
- alt tab
- launcher

**Screenshots:** ten 3840x2160 PNGs and the 16:9 hero art, made from the
trailer's takes by `store/trailer/stills.py` (see store/trailer/README.md),
each the island large over the trailer's desktop with a headline. The
clipboard panel, the window switcher and the spoken call are drawn by the
tests' runner instead. The
trailer is uploaded at 1920x1080, the only size the Store takes, scaled down
from the 4K render; its thumbnail is the frame at 8.5 s: the lyrics with a
line half sung.

**Privacy policy URL:** `https://github.com/Scriptily/isola-notch/blob/main/PRIVACY.md`

**Website / support:** `https://github.com/Scriptily/isola-notch`

**Restricted capability: why Isola needs it**

> runFullTrust: Isola is a desktop app. It draws its window at the top of the screen with Direct2D, reads media sessions, Bluetooth devices and the clipboard history, and controls Phone Link calls through UI Automation, none of which run in an app container.

The first submission also asked for `unvirtualizedResources` (so the Store
version could hide Windows' own banners and share the GitHub version's data
folder). Microsoft denied it on 2026-11-15, so the package no longer declares
it, and its data stays in the package's own folder.

The Store version hides Windows' banners without it. The package's own registry
writes stay private, but a program outside the package writes to the real
registry, so Isola copies its exe into its data folder (`helper\Isola.exe`) and
runs the copy for those writes and for the watcher that restores them. Isola's
own exe started by its path from inside the package still writes privately
(measured), and the copy has to be started by its real path (under
`Packages\<family>\LocalCache` for a Store-only install) or the watcher it
launches can't find itself. Measured on 2026-12-13 with the package registered
locally: banners go off, come back on quit, after the island is killed, and
when the package is uninstalled while running. Halo DynamicWin, also in the
Store, uses the same copy-outside-the-package approach.
