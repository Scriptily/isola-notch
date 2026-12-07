# Security

## Reporting a problem

Please report security problems privately, through GitHub's
[private vulnerability reporting](https://github.com/Scriptily/isola-notch/security/advisories/new)
for this repository, not in a public issue. Include what you found, how to
reproduce it, and which version you tested (Settings -> About & Logs).

Only the latest release gets fixes.

## What Isola does that matters for security

- It runs as your user, never as administrator, and installs into your own
  profile.
- Updates come only from this repository's releases. A download runs only if
  its SHA-256 matches both the release notes and GitHub's digest for the file.
- Everything it keeps for itself in `%LOCALAPPDATA%\Isola` (settings, notes,
  the shelf's list, the Spotify sign-in, its state files) is encrypted with
  Windows' data protection for your account, and tokens (Home Assistant,
  Spotify) once more on their own. A file changed outside Isola fails the
  data protection's own check and is set aside instead of being read. The log
  stays plain for bug reports, with names, folders, addresses, titles and
  queries left out.
- It listens on the network only while you connect Spotify: a one-time
  listener on `127.0.0.1:4381` for the sign-in reply, checked against a random
  state value, closed as soon as the reply arrives or after three minutes.
- It changes Windows' per-app notification banner and sound settings while it
  shows notifications itself, and puts them back. See "What it changes in
  Windows" in the [README](README.md#what-it-changes-in-windows).
