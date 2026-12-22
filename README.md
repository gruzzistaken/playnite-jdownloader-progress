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
- **Game shop:** a page in Playnite's sidebar with the games your JSON APIs list. Browse or search them, and press
  **Download** to send one to JDownloader. Click a game to see its description, version and files, and untick the files you
  don't want before anything goes to JDownloader. If the files are on several hosts, they are listed by host and only the
  first host's are ticked; press **Use** on another one to switch. It starts empty: press **Add APIs** to choose where its games come from.
- **JSON APIs:** Find download can also search JSON APIs. None are on by default. In the settings, press
  **Browse APIs** to pick from a list of ready-made ones, or write your own, one per line. **Search feeds** searches
  them together with your feeds. See [JSON APIs](#json-apis) below.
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
- **Choose files:** untick a file in the per-file view to leave it out of the download, and tick it to add it back.
  To choose before anything starts, tick **Choose files first** where you add links, in Find download or in the game shop.
  Resuming or forcing a package from JDownloader's own window starts the files you left out as well.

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

## JSON APIs
Each line is an address with `{query}` where the game's name goes, then any of these parts, separated by ` | `:

| Part | Meaning | If you leave it out |
|---|---|---|
| `title=name` | Field with the result's title | `title`, then `name` |
| `link=files.url` | Field with the link, or a pattern (see below) | `download_url`, then `link`, then `url` |
| `file=files.label` | Field with the names of the files behind the links, for the game shop's list of files | For `files.url`, `files.name`; otherwise the end of each link |
| `list=data.results` | Where the list of results is | The first list whose entries have a title and a link |
| `image=art.cover` | Field or pattern with the cover's address, for the game shop. Tall and wide covers both fit | `image`, then `cover`, `cover_url`, `thumbnail` |
| `description=about.text` | Field with the game's description, for the game shop | `description`, then `summary` |
| `version=release.number` | Field with the game's version, for the game shop | `version` |
| `browse=https://...` | Address that lists games without a search, for the game shop | Only searching works, unless the main address has no `{query}` |
| `header=X-Api-Key: abc` | Header to send, for example a key. Can be repeated | No extra headers |

Use dots to reach a field inside another one. If there is a list on the way, all of its links are used. For example,
this searches GitHub projects:

    https://api.github.com/search/repositories?q={query} | title=full_name | link=html_url

If the API gives file names but not whole links, write `link` as a pattern with field names in braces, such as
`link=https://example.com/files/{id}/{files.name}`. If the last field is a list, each entry gives a link.

If the API gives its results in pages, put `{page}` in the address where the page number goes.

- Only results whose title contains every word of the name are shown, and only `http` and `https` links are used.
- Only GET requests work. Redirects aren't followed, so that a key is never passed on to another site.
- Keys are saved as plain text in the extension's settings on your PC.

### Sharing an API
**Browse APIs** shows the entries in [apis.json](apis.json), read from this page each time you open it. To suggest one,
[fill in this form](../../issues/new?template=api.yml) or open a pull request that adds it to the file:

| Field | Meaning |
|---|---|
| `name`, `description` | What people see in the list |
| `website` | The site's address |
| `api` | The line for the settings, as above. Write `YOUR_KEY` where a key goes |
| `key` | Only if it needs a key: how to get one |

Everything an entry links to must be free or shared with the owner's permission. Entries for pirated games, cracks or
repacks aren't accepted.

## Notes
- Targets .NET Framework 4.6.2 and the Playnite SDK 6.x (Playnite 10). Newer Playnite versions may
  need the SDK package version or target framework updated.
- If the sidebar tab says JDownloader isn't reachable, check that the Deprecated API is enabled and
  that the port matches.

## License
MIT
