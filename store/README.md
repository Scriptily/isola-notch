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
   "Isola" was taken, so the Store name is **Isola Notch** (the app still calls
   itself Isola).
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
hand: Isola Notch -> Update -> Packages.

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

The listing as it stands since 1.9. Partner Center takes it by hand, in a
submission made with `STORE_SUBMIT=manual` (see Releasing above).

**Short description**

> Purpose-built to be your companion. Isola sits at the top of your screen as a notch or a floating pill: your music with its lyrics, texts and calls from your phone, a launcher that answers as you type, your smart home, notes, timers and a video downloader. Free, light, open source and private.

**Description**

> Isola lives at the top of your screen, as a notch that blends into the edge (lovely on an OLED) or a floating pill, and keeps you company through the day. Hover it for a glance, click it for everything, press Alt+Space to search.
>
> What it does:
>
> - Lyrics that light up word by word as they're sung, under the song that's playing. Spotify, YouTube in your browser, Apple Music or any media app shows in the pill with its cover, a visualizer that follows the music and a glow in the cover's colors.
> - Notifications with each app's icon, and texts and calls from your phone through Phone Link: answer or decline a call right on the island. Sign-in codes get a Copy button.
> - While you're focused: notices that arrive while music plays or a game is fullscreen wait, then come back as one summary.
> - A command palette on Alt+Space: apps and files (instantly with Everything), math, units, colors, time zones, more than 60 commands, and quick answers from Google suggestions, Wikipedia and dictionaries without opening a browser.
> - Home Assistant lights, scenes, climate, fans and locks, a click away.
> - Notes and to-dos, timers you can pause or cancel from the island, weather, a shelf for files, links and text, and your clipboard history.
> - Download a video or its audio from YouTube and most other sites by pasting a link (yt-dlp and FFmpeg, fetched and updated for you), or convert a file to MP3, MP4, GIF and more.
> - AirPods battery per bud and case as they connect (exact levels with MagicPods), and every Bluetooth device.
>
> Why Isola:
>
> - Free. No trial, no Pro tier, no ads, no account.
> - Light. About 35 MB of memory and under 0.1% CPU at rest. It draws only while something moves.
> - Open source under GPL-3.0, built in public on GitHub.
> - Private. No telemetry and no analytics. Anything that goes online is listed in the privacy policy and can be turned off.
> - Yours to shape. Notch or pill, which tabs show, what pops up, sounds, shortcuts and when it hides, all applied as you change them.
> - Open to feedback. Settings -> Feedback sends a bug or an idea straight to the developer.

**Product features** (one per line)

- Lyrics that light up word by word as they're sung
- Your music and videos in the pill, with cover, visualizer and a glow in its colors
- Notifications with each app's icon, and a Copy button on sign-in codes
- Texts and calls from your phone through Phone Link, answered on the island
- While you're focused: notices wait, then come back as one summary
- Command palette on Alt+Space with quick answers, math, units and 60+ commands
- Find any file instantly with Everything
- Home Assistant lights, scenes, climate and locks, a click away
- Notes, to-dos and timers you can pause or cancel
- A shelf for files and links, plus your clipboard history
- Download videos or audio from YouTube and most sites, or convert files
- AirPods battery per bud and case, exact with MagicPods
- Notch or floating pill, and almost everything else is a setting
- Free, open source, about 35 MB of memory, no account, no telemetry

**Search terms** (seven at most, 30 characters each)

- dynamic island
- notch
- lyrics
- now playing
- airpods battery
- phone link
- home assistant

**Screenshots:** ten 3840x2160 PNGs and the 16:9 hero art, made from the
trailer's takes by `store/trailer/stills.py` (see store/trailer/README.md),
each the island large over the trailer's desktop with a headline. The
trailer is uploaded at 1920x1080, the only size the Store takes, scaled down
from the 4K render; its thumbnail is the frame at 8.5 s: the lyrics with a
line half sung.
`store/screenshots` holds the ones from 1.9.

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
