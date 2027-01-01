<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/branding/hostspal-logo-dark.svg">
    <img src="assets/branding/hostspal-logo.svg" alt="HostsPal" width="263">
  </picture>
</p>

# HostsPal – hosts file manager for Windows

Blocks ads, trackers and malware sites with the Windows hosts file. One EXE, built with C#, .NET 10 and WPF,
without NuGet packages. The user interface is available in English, German, Spanish, French, Italian,
Dutch, Polish and Portuguese, with a light and a dark theme.

[Website](https://www.hostspal.net) · [Download](https://www.hostspal.net/download/windows/HostsPal.exe) · [Android app](https://github.com/HostsPal/HostsPal-Android)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/screenshot-dark.png">
  <img src="assets/screenshot.png" alt="HostsPal with its remote sources">
</picture>

## Why HostsPal

HostsMan was the tool for the hosts file for years; its last official version is from 2017. HostsPal picks up the
idea for Windows 10 and 11. HostsMan is a product of abelhadigital, HostsPal is an independent project.

## Features

- **Blocklists** from any URL (hosts format, domain lists, simple adblock rules), updated after boot and every 24 hours
- **Own entries** in groups, with search and in-place editing
- **Whitelist** with `example.com` or `*.example.com`
- **Protection switch** in the window and the notification area, with pauses of 5 minutes or 1 hour
- **Backup** before every write, with preview and restore
- **Other programs' sections** in the hosts file, e.g. Docker Desktop, stay untouched
- **Program updates**, checked with SHA-256
- **Export and import** of the configuration

## Installation

Start `HostsPal.exe`, confirm the administrator prompt and choose "Set up now". HostsPal then starts in the
notification area at sign-in. To uninstall it, use *Windows Settings → Installed apps*.

The EXE is not signed with a paid certificate, so SmartScreen may warn about an unknown publisher. The SHA-256
checksum is on the website.

## Load time

Windows loads the whole hosts file into memory after every change, and since Windows 11 24H2 also after every start,
wake-up and network change. Until that is done, no name resolves. Measured on Windows 11 with the full StevenBlack
list (81,676 names):

| | Load time |
|---|---|
| all names on 0.0.0.0 | 130 s |
| spread over 0.0.x.y, at most 100 names each (default) | 35 s |

HostsPal measures the load time after every write. The default lists, AdAway and Peter Lowe, have about 10,000 names
and take about 5 s. A hosts file only blocks exact names; for wildcard lists such as OISD, use a DNS filter.

## Command line

| Parameter | Effect |
|---|---|
| `--install`, `--uninstall` | Install or uninstall |
| `--quiet` | With `--install` or `--uninstall`: no dialogs. Uninstalling takes the blocklists out of the hosts file and keeps own entries and settings |
| `--tray` | Start in the notification area |
| `--silent-update` | Background sync, if due (`--force`: always) |
| `--no-elevate` | No administrator prompt, read-only |
| `--hosts-file <path>` | Use another file, for tests |

Data and log are in `C:\ProgramData\HostsPal`. With a file named `portable.txt` next to the EXE, HostsPal keeps
everything in its own folder.

## Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
.\publish.ps1
```

The result is `publish\HostsPal.exe` with its `latest.json`, the file the updater reads.

**New language:** copy `src\HostsPal\Resources\Lang\en.json`, translate the values, add the language in `Loc.cs` and
run `tools\check-lang.ps1`.

## License

[MIT](LICENSE). Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The blocklists come from
their publishers and are not part of HostsPal.
