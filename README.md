# JDownloader Progress for Playnite

Check your JDownloader 2 downloads without leaving Playnite. This extension adds a **JDownloader**
button to Playnite's sidebar that opens a tab showing every package with a progress bar, speed, ETA
and file count, plus Start / Pause / Stop buttons and a "Hide finished" toggle. It checks this GitHub page for new
versions when Playnite starts and offers to install them.

It talks to JDownloader's local API, so there's no my.jdownloader.org account or login involved.

> Status: untested against a live Playnite/JDownloader setup. Issues and PRs welcome.

Website: https://gruzzistaken.github.io/playnite-jdownloader-progress/

## Features
- **Overview:** every package with a progress bar, speed, ETA and file count, plus global Start / Pause / Stop.
- **Add links:** paste links into the box and press **Add** (or **Paste** to pull from the clipboard).
  They go through JDownloader's LinkGrabber; with "Start downloading right away" ticked they begin automatically.
- **Find download:** right-click a game and choose **Find download**. Paste links there, search the web in your
  browser, or search your own RSS/Atom feeds for the game's name. The links go to JDownloader in a package named
  after the game. No feeds are included: add yours in the extension's settings, one per line. Most feeds only list
  recent posts; if a site offers a search feed, put `{query}` in its address where the game's name goes.
- **Internet Archive search:** in the Find download window, **Search Archive** looks for the game on archive.org.
  It only covers demos, shareware and freeware: the Archive's MS-DOS and Windows 3.x shareware collections, and the
  entries in its Classic PC Games collection whose title says demo, shareware, freeware or trial. These are mostly
  older games. The rest of the Archive is left out because it also has uploads of full commercial games.
- **Updates from GitHub:** each time Playnite starts, the extension asks GitHub whether this page has a newer
  release. If so, you get a Playnite notification; click it to download and install the update. Nothing is installed
  without your OK, and you can turn the check off in the settings.
- **Per-package controls:** **Pause / Resume** (disables or enables the package), **Force** (start now,
  ignoring queue limits), **Folder** (opens the download folder, local JDownloader only) and **Remove**
  (removes it from the list, asks first, and does not delete downloaded files).
- **Per-file view:** click the arrow on a package to see its files with their own progress, speed, host and status.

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
