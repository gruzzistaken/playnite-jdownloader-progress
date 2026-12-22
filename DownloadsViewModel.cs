using Playnite.SDK;
using System;
using System.Collections.Generic; // Playnite's ObservableObject lives in this namespace
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace JDProgress
{
    internal static class Fmt
    {
        public static string Bytes(long b)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double v = b;
            int i = 0;
            while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
            return (i == 0 ? v.ToString("0") : v.ToString("0.##")) + " " + units[i];
        }

        public static string Duration(long seconds)
        {
            var t = TimeSpan.FromSeconds(seconds);
            if (t.TotalHours >= 1) { return (int)t.TotalHours + "h " + t.Minutes.ToString("00") + "m"; }
            if (t.TotalMinutes >= 1) { return t.Minutes + "m " + t.Seconds.ToString("00") + "s"; }
            return t.Seconds + "s";
        }
    }

    /// <summary>One file inside a package.</summary>
    public class FileVM : ObservableObject
    {
        private string name;
        private double percent;
        private string detail;
        private bool isWanted = true;
        private bool canChoose = true;

        public long Uuid { get; private set; }
        public string Name { get { return name; } set { SetValue(ref name, value); } }
        public double Percent { get { return percent; } set { SetValue(ref percent, value); } }
        public string Detail { get { return detail; } set { SetValue(ref detail, value); } }
        /// <summary>Whether the file is downloaded with its package.</summary>
        public bool IsWanted { get { return isWanted; } set { SetValue(ref isWanted, value); } }
        /// <summary>A finished file is there already, so there is nothing left to choose.</summary>
        public bool CanChoose { get { return canChoose; } set { SetValue(ref canChoose, value); } }

        public RelayCommand ToggleCommand { get; private set; }

        public FileVM(long uuid, PackageVM package)
        {
            Uuid = uuid;
            ToggleCommand = new RelayCommand(async () =>
            {
                // Right away, like the box itself. If JDownloader refuses, the next refresh puts it back.
                IsWanted = !IsWanted;
                await package.SetWantedAsync(new[] { Uuid }, IsWanted);
            });
        }

        public void Update(JDLink l, bool wanted, bool paused)
        {
            IsWanted = wanted;
            CanChoose = !l.finished;
            Name = l.name;
            Percent = l.bytesTotal > 0 ? l.bytesLoaded * 100.0 / l.bytesTotal : (l.finished ? 100 : 0);

            var parts = new List<string>();
            if (!wanted && !l.finished) { parts.Add("Won't download"); }
            else if (paused && !l.finished) { parts.Add("Paused"); }
            if (l.finished)
            {
                parts.Add("Finished");
                if (l.bytesTotal > 0) { parts.Add(Fmt.Bytes(l.bytesTotal)); }
            }
            else
            {
                parts.Add(Fmt.Bytes(l.bytesLoaded) + (l.bytesTotal > 0 ? " / " + Fmt.Bytes(l.bytesTotal) : ""));
                if (l.running && l.speed > 0) { parts.Add(Fmt.Bytes(l.speed) + "/s"); }
                if (l.running && l.eta > 0) { parts.Add("ETA " + Fmt.Duration(l.eta)); }
            }
            if (!string.IsNullOrEmpty(l.host)) { parts.Add(l.host); }
            if (l.skipped) { parts.Add("Skipped"); }
            if (!string.IsNullOrEmpty(l.status) && !l.finished) { parts.Add(l.status); }
            Detail = string.Join("  ·  ", parts);
        }
    }

    /// <summary>One download package, with its controls and (when expanded) its files.</summary>
    public class PackageVM : ObservableObject
    {
        private readonly DownloadsViewModel owner;
        private string name;
        private double percent;
        private string detail;
        private string saveTo;
        private string filesStatus = "";
        private bool enabled = true;
        private bool isExpanded;
        private bool hasSeveralFiles;
        private int changes; // Goes up when a change to the files begins and ends, to spot answers from before it.
        private readonly SemaphoreSlim changing = new SemaphoreSlim(1, 1);

        public long Uuid { get; private set; }
        public string Name { get { return name; } set { SetValue(ref name, value); } }
        public double Percent { get { return percent; } set { SetValue(ref percent, value); } }
        public string Detail { get { return detail; } set { SetValue(ref detail, value); } }
        public string SaveTo { get { return saveTo; } set { SetValue(ref saveTo, value); } }
        public string FilesStatus { get { return filesStatus; } set { SetValue(ref filesStatus, value); } }

        public bool HasSeveralFiles { get { return hasSeveralFiles; } set { SetValue(ref hasSeveralFiles, value); } }

        public ObservableCollection<FileVM> Files { get; private set; }

        public bool Enabled
        {
            get { return enabled; }
            set
            {
                if (enabled == value) { return; }
                enabled = value;
                OnPropertyChanged(nameof(Enabled));
                OnPropertyChanged(nameof(PauseLabel));
            }
        }

        public string PauseLabel { get { return enabled ? "Pause" : "Resume"; } }

        public bool IsExpanded
        {
            get { return isExpanded; }
            set
            {
                if (isExpanded == value) { return; }
                isExpanded = value;
                OnPropertyChanged(nameof(IsExpanded));
                if (value)
                {
                    FilesStatus = "Loading files...";
                    var ignored = RefreshFilesAsync();
                }
            }
        }

        public RelayCommand TogglePauseCommand { get; private set; }
        public RelayCommand ForceStartCommand { get; private set; }
        public RelayCommand OpenFolderCommand { get; private set; }
        public RelayCommand RemoveCommand { get; private set; }
        public RelayCommand WantAllCommand { get; private set; }
        public RelayCommand WantNoneCommand { get; private set; }

        public PackageVM(long uuid, DownloadsViewModel owner)
        {
            Uuid = uuid;
            this.owner = owner;
            Files = new ObservableCollection<FileVM>();

            TogglePauseCommand = new RelayCommand(async () => await ChangeAsync(TogglePauseAsync));
            ForceStartCommand = new RelayCommand(async () => await ChangeAsync(ForceStartAsync));
            WantAllCommand = new RelayCommand(async () => await SetWantedAsync(null, true));
            WantNoneCommand = new RelayCommand(async () => await SetWantedAsync(null, false));
            OpenFolderCommand = new RelayCommand(() => OpenFolder());
            RemoveCommand = new RelayCommand(async () => await RemoveAsync());
        }

        public void Update(JDPackage p)
        {
            Name = p.name;
            Percent = p.bytesTotal > 0 ? p.bytesLoaded * 100.0 / p.bytesTotal : 0;
            Enabled = p.enabled;
            SaveTo = p.saveTo;

            var parts = new List<string>();
            if (p.finished)
            {
                parts.Add("Finished");
                if (p.bytesTotal > 0) { parts.Add(Fmt.Bytes(p.bytesTotal)); }
            }
            else
            {
                if (!p.enabled) { parts.Add("Paused"); }
                else if (!p.running) { parts.Add("Waiting"); }
                parts.Add(Fmt.Bytes(p.bytesLoaded) + (p.bytesTotal > 0 ? " / " + Fmt.Bytes(p.bytesTotal) : ""));
                if (p.running && p.speed > 0) { parts.Add(Fmt.Bytes(p.speed) + "/s"); }
                if (p.running && p.eta > 0) { parts.Add("ETA " + Fmt.Duration(p.eta)); }
            }
            if (p.childCount > 0) { parts.Add(p.childCount + (p.childCount == 1 ? " file" : " files")); }
            if (!string.IsNullOrEmpty(p.status) && !p.finished) { parts.Add(p.status); }
            Detail = string.Join("  ·  ", parts);
        }

        // JDownloader pauses a package by disabling all of its files, so a file that is disabled while others aren't is one
        // the user doesn't want. Which files those were in a paused package is remembered in owner.Choices.
        private static bool IsPaused(List<JDLink> links)
        {
            return links.Count > 0 && links.All(l => !l.enabled);
        }

        private HashSet<long> FindUnwanted(List<JDLink> links)
        {
            if (!IsPaused(links)) { return new HashSet<long>(links.Where(l => !l.enabled).Select(l => l.uuid)); }
            var remembered = owner.Choices.Get(Uuid);
            return new HashSet<long>(links.Select(l => l.uuid).Where(remembered.Contains));
        }

        /// <summary>
        /// Runs a change to this package's files, one at a time. The change gets the files as they are now, and returns
        /// something to tell the user, or null.
        /// </summary>
        private async Task ChangeAsync(Func<List<JDLink>, Task<string>> change)
        {
            await changing.WaitAsync();
            changes++;
            string message = null;
            try
            {
                await owner.RunAsync(async () =>
                {
                    try
                    {
                        message = await change(await owner.Client.QueryLinksAsync(Uuid) ?? new List<JDLink>());
                    }
                    finally
                    {
                        changes++;
                    }
                });
                if (message != null) { owner.Notice = message; }
                await RefreshFilesAsync();
            }
            finally
            {
                changing.Release();
            }
        }

        private const string NothingTicked = "No files are ticked in this package. Open it and tick the ones you want.";

        private async Task<string> TogglePauseAsync(List<JDLink> links)
        {
            var unwanted = FindUnwanted(links);
            if (!IsPaused(links))
            {
                owner.Choices.Set(Uuid, unwanted);
                await owner.Client.SetPackageEnabledAsync(Uuid, false);
                return null;
            }
            var wanted = links.Select(l => l.uuid).Where(id => !unwanted.Contains(id)).ToList();
            if (wanted.Count == 0) { return NothingTicked; }
            await owner.Client.SetFilesEnabledAsync(wanted, true);
            return null;
        }

        private async Task<string> ForceStartAsync(List<JDLink> links)
        {
            var unwanted = FindUnwanted(links);
            var wanted = links.Select(l => l.uuid).Where(id => !unwanted.Contains(id)).ToList();
            if (wanted.Count == 0) { return NothingTicked; }
            await owner.Client.ForceStartFilesAsync(wanted);
            return null;
        }

        /// <summary>Ticks or unticks files, or all of them if <paramref name="ids"/> is null. Finished files are left alone.</summary>
        internal async Task SetWantedAsync(IEnumerable<long> ids, bool wanted)
        {
            var shouldDownload = false;
            await ChangeAsync(async links =>
            {
                var unwanted = FindUnwanted(links);
                var targets = links.Where(l => !l.finished && (ids == null || ids.Contains(l.uuid)) && unwanted.Contains(l.uuid) == wanted)
                    .Select(l => l.uuid).ToList();
                if (targets.Count == 0) { return null; }

                var paused = IsPaused(links);
                // With no file ticked, the package only looks paused, so ticking one is enough to download it.
                var nothingTicked = links.All(l => unwanted.Contains(l.uuid));
                if (wanted) { unwanted.ExceptWith(targets); }
                else { unwanted.UnionWith(targets); }

                if (paused && !(wanted && nothingTicked))
                {
                    owner.Choices.Set(Uuid, unwanted); // Used when the package is resumed.
                    return null;
                }

                if (links.All(l => unwanted.Contains(l.uuid))) { owner.Choices.Set(Uuid, unwanted); }
                await owner.Client.SetFilesEnabledAsync(targets, wanted);
                shouldDownload = wanted;
                return null;
            });
            if (!shouldDownload) { return; }

            // JDownloader stops by itself when it has nothing left to do, and is still "RUNNING" for a moment while it does.
            await owner.WarnIfStoppedAsync();
            await Task.Delay(3000);
            await owner.WarnIfStoppedAsync();
        }

        public async Task RefreshFilesAsync()
        {
            if (!isExpanded) { return; }
            try
            {
                var before = changes;
                var links = await owner.Client.QueryLinksAsync(Uuid) ?? new List<JDLink>();
                // The files were changed in the meantime, so this answer would put the old ticks back.
                if (before != changes) { return; }
                var unwanted = FindUnwanted(links);
                MergeFiles(links, unwanted);
                HasSeveralFiles = links.Count > 1;
                FilesStatus = links.Count == 0 ? "No files in this package."
                    : links.Count == 1 ? ""
                    : unwanted.Count == 0 ? "Untick the files you don't want."
                    : (links.Count - unwanted.Count) + " of " + links.Count + " files ticked.";
            }
            catch (Exception ex)
            {
                FilesStatus = "Couldn't load files: " + ex.Message;
            }
        }

        // Update rows in place when the list is unchanged so the UI doesn't flicker.
        private void MergeFiles(List<JDLink> links, HashSet<long> unwanted)
        {
            bool same = links.Count == Files.Count;
            for (int i = 0; same && i < links.Count; i++)
            {
                if (Files[i].Uuid != links[i].uuid) { same = false; }
            }

            if (!same)
            {
                var old = new Dictionary<long, FileVM>();
                foreach (var f in Files) { old[f.Uuid] = f; }
                Files.Clear();
                foreach (var l in links)
                {
                    FileVM vm;
                    if (!old.TryGetValue(l.uuid, out vm)) { vm = new FileVM(l.uuid, this); }
                    Files.Add(vm);
                }
            }

            var paused = IsPaused(links);
            for (int i = 0; i < links.Count; i++)
            {
                Files[i].Update(links[i], !unwanted.Contains(links[i].uuid), paused);
            }
        }

        private void OpenFolder()
        {
            if (string.IsNullOrEmpty(SaveTo))
            {
                owner.Notice = "JDownloader didn't report a folder for this package.";
                return;
            }
            if (!owner.IsLocalHost)
            {
                owner.Notice = "JDownloader is on another machine. Folder: " + SaveTo;
                return;
            }
            try
            {
                var dir = SaveTo;
                if (!System.IO.Directory.Exists(dir))
                {
                    dir = System.IO.Path.GetDirectoryName(SaveTo.TrimEnd('\\', '/'));
                }
                if (string.IsNullOrEmpty(dir) || !System.IO.Directory.Exists(dir))
                {
                    owner.Notice = "Folder doesn't exist yet: " + SaveTo;
                    return;
                }
                System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex)
            {
                owner.Notice = "Couldn't open the folder: " + ex.Message;
            }
        }

        private async Task RemoveAsync()
        {
            var answer = System.Windows.MessageBox.Show(
                "Remove \"" + Name + "\" from JDownloader's list?\n\nThis removes it from the list only; it does not delete downloaded files.",
                "Remove package",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question);
            if (answer != System.Windows.MessageBoxResult.Yes) { return; }
            await owner.RunAsync(async () =>
            {
                await owner.Client.RemovePackageAsync(Uuid);
                owner.Choices.Forget(Uuid);
            });
        }
    }

    public class DownloadsViewModel : ObservableObject
    {
        private readonly JDSettingsViewModel settings;
        private readonly JDClient client;
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private bool busy;
        private const string NothingToPause = "Nothing is downloading, so there is nothing to pause.";
        private const string PressStart = "JDownloader is stopped. Press Start to download the files you ticked.";
        private bool isAdding;
        private int failedRefreshes;
        private string state = ""; // as JDownloader last reported it
        private bool hideFinished;
        private string headline = "JDownloader";
        private string status = "Connecting...";
        private string notice = "";
        private double overallPercent;
        private string newLinks = "";
        private bool autoStart = true;
        private string addNotice = "";

        public ObservableCollection<PackageVM> Packages { get; private set; }

        internal JDClient Client { get { return client; } }
        internal FileChoices Choices { get; private set; }
        /// <summary>For the "Choose files first" box, which all pages share.</summary>
        public JDSettingsViewModel Options { get { return settings; } }

        public bool IsLocalHost
        {
            get
            {
                var h = (settings.Settings.Host ?? "").Trim().ToLowerInvariant();
                return h == "127.0.0.1" || h == "localhost" || h == "::1";
            }
        }

        public string Headline { get { return headline; } set { SetValue(ref headline, value); } }
        public string Status { get { return status; } set { SetValue(ref status, value); } }
        public string Notice { get { return notice; } set { SetValue(ref notice, value); } }
        public double OverallPercent { get { return overallPercent; } set { SetValue(ref overallPercent, value); } }
        private bool IsPaused { get { return state == "PAUSE"; } }
        public string PauseLabel { get { return IsPaused ? "Resume" : "Pause"; } }

        public string NewLinks { get { return newLinks; } set { SetValue(ref newLinks, value); } }
        public bool AutoStart { get { return autoStart; } set { SetValue(ref autoStart, value); } }
        public string AddNotice { get { return addNotice; } set { SetValue(ref addNotice, value); } }

        public bool HideFinished
        {
            get { return hideFinished; }
            set
            {
                if (SetValueCore(ref hideFinished, value)) { var ignored = RefreshAsync(); }
            }
        }

        public RelayCommand StartCommand { get; private set; }
        public RelayCommand PauseCommand { get; private set; }
        public RelayCommand StopCommand { get; private set; }
        public RelayCommand AddLinksCommand { get; private set; }
        public RelayCommand PasteCommand { get; private set; }

        public DownloadsViewModel(JDSettingsViewModel settings, JDClient client, FileChoices choices)
        {
            Choices = choices;
            this.settings = settings;
            this.client = client;
            Packages = new ObservableCollection<PackageVM>();
            timer.Tick += async (s, e) => await RefreshAsync();

            StartCommand = new RelayCommand(async () => await RunAsync(() => client.StartAsync()));
            StopCommand = new RelayCommand(async () => await RunAsync(() => client.StopAsync()));
            PauseCommand = new RelayCommand(async () => await TogglePauseAsync());
            AddLinksCommand = new RelayCommand(async () => await AddLinksAsync());
            PasteCommand = new RelayCommand(() => PasteLinks());
        }

        // SetValue from ObservableObject returns void in some SDK versions, so wrap it.
        private bool SetValueCore(ref bool field, bool value)
        {
            if (field == value) { return false; }
            field = value;
            OnPropertyChanged(nameof(HideFinished));
            return true;
        }

        public void Start()
        {
            timer.Interval = TimeSpan.FromSeconds(Math.Max(1, settings.Settings.PollSeconds));
            timer.Start();
            var ignored = RefreshAsync();
        }

        public void Stop()
        {
            timer.Stop();
        }

        /// <summary>Runs a command against JDownloader, reports failures in the Notice line, then refreshes.</summary>
        internal async Task RunAsync(Func<Task> action)
        {
            try
            {
                await action();
                Notice = "";
                await RefreshAsync();
            }
            catch (Exception ex)
            {
                Notice = "Command failed: " + ex.Message;
            }
        }

        /// <summary>Tells the user to press Start if JDownloader isn't downloading.</summary>
        internal async Task WarnIfStoppedAsync()
        {
            try
            {
                SetState(await client.GetStateAsync());
                if (state != "RUNNING" && !IsPaused) { Notice = PressStart; }
            }
            catch (Exception)
            {
                // The page already says so when JDownloader can't be reached.
            }
        }

        private async Task TogglePauseAsync()
        {
            var nothingToPause = false;
            await RunAsync(async () =>
            {
                // Ask first: JDownloader may have been paused, resumed or stopped in its own window.
                SetState(await client.GetStateAsync());
                if (IsPaused) { await client.PauseAsync(false); }
                else if (state == "RUNNING") { await client.PauseAsync(true); }
                else { nothingToPause = true; }
            });
            if (nothingToPause) { Notice = NothingToPause; }
        }

        private void SetState(string value)
        {
            state = value ?? "";
            if (state == "RUNNING" && (Notice == NothingToPause || Notice == PressStart)) { Notice = ""; }
            OnPropertyChanged(nameof(PauseLabel));
        }

        private async Task AddLinksAsync()
        {
            if (isAdding) { return; }
            var text = (NewLinks ?? "").Trim();
            if (text.Length == 0)
            {
                AddNotice = "Paste one or more links first.";
                return;
            }
            isAdding = true;
            try
            {
                AddNotice = "Sending to JDownloader...";
                var job = await client.AddLinksAsJobAsync(text, null);
                NewLinks = "";
                if (!AutoStart)
                {
                    AddNotice = "Sent to JDownloader's LinkGrabber (not started).";
                    return;
                }

                AddNotice = "Sent. Waiting for JDownloader to check the links...";
                var started = await client.StartJobAsync(job, TimeSpan.FromMinutes(2), Options.FileChooser("Your links"));
                AddNotice = started > 0
                    ? "Downloading " + started + (started == 1 ? " file." : " files.")
                    : "JDownloader found nothing it can download there. Check its LinkGrabber.";
                await RefreshAsync();
            }
            catch (LinksNotStartedException ex)
            {
                AddNotice = ex.Message;
            }
            catch (Exception ex)
            {
                AddNotice = "Couldn't add links: " + ex.Message;
            }
            finally
            {
                isAdding = false;
            }
        }

        private void PasteLinks()
        {
            try
            {
                var text = System.Windows.Clipboard.GetText();
                if (string.IsNullOrWhiteSpace(text))
                {
                    AddNotice = "The clipboard has no text.";
                    return;
                }
                NewLinks = string.IsNullOrWhiteSpace(NewLinks) ? text : NewLinks.TrimEnd() + Environment.NewLine + text;
                AddNotice = "";
            }
            catch (Exception ex)
            {
                AddNotice = "Couldn't read the clipboard: " + ex.Message;
            }
        }

        private async Task RefreshAsync()
        {
            if (busy) { return; }
            busy = true;
            try
            {
                var packages = await client.QueryPackagesAsync() ?? new List<JDPackage>();
                SetState(await client.GetStateAsync());
                var speed = await client.GetSpeedAsync();
                failedRefreshes = 0;

                var loaded = packages.Sum(p => p.bytesLoaded);
                var total = packages.Sum(p => p.bytesTotal);
                OverallPercent = total > 0 ? loaded * 100.0 / total : 0;

                var active = packages.Count(p => p.running && !p.finished);
                Headline = "JDownloader  ·  " + (state.Length > 0 ? state : "?") + (speed > 0 ? "  ·  " + Fmt.Bytes(speed) + "/s" : "");
                Status = packages.Count(p => !p.finished) + " in queue, " + active + " active, " +
                         packages.Count(p => p.finished) + " finished";

                Merge(packages.Where(p => !hideFinished || !p.finished).ToList());

                foreach (var vm in Packages.Where(p => p.IsExpanded).ToList())
                {
                    await vm.RefreshFilesAsync();
                }
            }
            catch (Exception)
            {
                Headline = "JDownloader  ·  not reachable";
                Status = "Can't connect to " + settings.Settings.BaseUrl +
                         ". Is JDownloader running with the Deprecated API enabled? (Settings > Advanced Settings > RemoteAPI)";
                // One slow answer is no reason to empty the list, but after two the rows are out of date.
                if (++failedRefreshes >= 2)
                {
                    Packages.Clear();
                    OverallPercent = 0;
                    SetState("");
                }
            }
            finally
            {
                busy = false;
            }
        }

        // Update rows in place when the list is unchanged so the UI doesn't flicker or reset scrolling.
        // Existing rows are reused (not recreated) so expanded packages stay expanded.
        private void Merge(List<JDPackage> packages)
        {
            bool sameOrder = packages.Count == Packages.Count;
            for (int i = 0; sameOrder && i < packages.Count; i++)
            {
                if (Packages[i].Uuid != packages[i].uuid) { sameOrder = false; }
            }

            if (!sameOrder)
            {
                var old = new Dictionary<long, PackageVM>();
                foreach (var p in Packages) { old[p.Uuid] = p; }
                Packages.Clear();
                foreach (var p in packages)
                {
                    PackageVM vm;
                    if (!old.TryGetValue(p.uuid, out vm)) { vm = new PackageVM(p.uuid, this); }
                    Packages.Add(vm);
                }
            }

            for (int i = 0; i < packages.Count; i++)
            {
                Packages[i].Update(packages[i]);
            }
        }
    }
}
