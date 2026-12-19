# JDownloader Progress for Playnite

Check your JDownloader 2 downloads without leaving Playnite. This extension adds a **JDownloader**
button to Playnite's sidebar that opens a tab showing every package with a progress bar, speed, ETA
and file count, plus Start / Pause / Stop buttons and a "Hide finished" toggle.

It talks to JDownloader's local API, so there's no my.jdownloader.org account or login involved.

> Status: untested against a live Playnite/JDownloader setup. Issues and PRs welcome.

## Install
Download `JDProgress-<version>.pext` from the [Releases](../../releases) page and double-click it
(Playnite installs it), or build it yourself (see below). Then do the JDownloader setup in step 1.

## Setup
1. In JDownloader: Settings > Advanced Settings > search `RemoteAPI` > enable **Deprecated API**
   (keep "localhost only" on if JDownloader runs on the same PC). The default port is 3128.
2. Quick test from PowerShell (should print JSON):

       curl.exe -X POST http://127.0.0.1:3128/downloadcontroller/getCurrentState -H "Content-Type: application/json" -d "{\"params\":[]}"

3. Build (needs the .NET SDK on Windows):

       dotnet build -c Release

4. Copy `JDProgress.dll` and `extension.yaml` from `bin\Release\net462\` into
   `%AppData%\Playnite\Extensions\JDProgress\` and restart Playnite.

Host, port and refresh interval are under Add-ons > Extensions settings > JDownloader Progress.

## Notes
- Targets .NET Framework 4.6.2 and the Playnite SDK 6.x (Playnite 10). Newer Playnite versions may
  need the SDK package version or target framework updated.
- If the sidebar tab says JDownloader isn't reachable, check that the Deprecated API is enabled and
  that the port matches.

## License
MIT
