using Playnite.SDK;
using System;
using System.Collections.Generic; // Playnite's ObservableObject lives in this namespace
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace JDProgress
{
    public class PackageVM : ObservableObject
    {
        private string name;
        private double percent;
        private string detail;

        public long Uuid { get; }
        public string Name { get { return name; } set { SetValue(ref name, value); } }
        public double Percent { get { return percent; } set { SetValue(ref percent, value); } }
        public string Detail { get { return detail; } set { SetValue(ref detail, value); } }

        public PackageVM(long uuid) { Uuid = uuid; }

        public void Update(JDPackage p)
        {
            Name = p.name;
            Percent = p.bytesTotal > 0 ? p.bytesLoaded * 100.0 / p.bytesTotal : 0;

            var parts = new System.Collections.Generic.List<string>();
            if (p.finished)
            {
                parts.Add("Finished");
                if (p.bytesTotal > 0) { parts.Add(Fmt.Bytes(p.bytesTotal)); }
            }
            else
            {
                if (!p.enabled) { parts.Add("Disabled"); }
                else if (!p.running) { parts.Add("Waiting"); }
                parts.Add(Fmt.Bytes(p.bytesLoaded) + (p.bytesTotal > 0 ? " / " + Fmt.Bytes(p.bytesTotal) : ""));
                if (p.running && p.speed > 0) { parts.Add(Fmt.Bytes(p.speed) + "/s"); }
                if (p.running && p.eta > 0) { parts.Add("ETA " + Fmt.Duration(p.eta)); }
            }
            if (p.childCount > 0) { parts.Add(p.childCount + (p.childCount == 1 ? " file" : " files")); }
            if (!string.IsNullOrEmpty(p.status) && !p.finished) { parts.Add(p.status); }
            Detail = string.Join("  ·  ", parts);
        }
    }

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

    public class DownloadsViewModel : ObservableObject
    {
        private readonly JDSettingsViewModel settings;
        private readonly JDClient client;
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private bool busy;
        private bool paused;
        private bool hideFinished;
        private string headline = "JDownloader";
        private string status = "Connecting...";
        private double overallPercent;

        public ObservableCollection<PackageVM> Packages { get; } = new ObservableCollection<PackageVM>();

        public string Headline { get { return headline; } set { SetValue(ref headline, value); } }
        public string Status { get { return status; } set { SetValue(ref status, value); } }
        public double OverallPercent { get { return overallPercent; } set { SetValue(ref overallPercent, value); } }
        public string PauseLabel { get { return paused ? "Resume" : "Pause"; } }

        public bool HideFinished
        {
            get { return hideFinished; }
            set
            {
                if (SetValueCore(ref hideFinished, value)) { var _ = RefreshAsync(); }
            }
        }

        public RelayCommand StartCommand { get; }
        public RelayCommand PauseCommand { get; }
        public RelayCommand StopCommand { get; }

        public DownloadsViewModel(JDSettingsViewModel settings, JDClient client)
        {
            this.settings = settings;
            this.client = client;
            timer.Tick += async (s, e) => await RefreshAsync();

            StartCommand = new RelayCommand(async () => await RunAsync(() => client.StartAsync()));
            StopCommand = new RelayCommand(async () => await RunAsync(() => client.StopAsync()));
            PauseCommand = new RelayCommand(async () =>
            {
                await RunAsync(() => client.PauseAsync(!paused));
                paused = !paused;
                OnPropertyChanged(nameof(PauseLabel));
            });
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
            var _ = RefreshAsync();
        }

        public void Stop()
        {
            timer.Stop();
        }

        private async Task RunAsync(Func<Task> action)
        {
            try
            {
                await action();
                await RefreshAsync();
            }
            catch (Exception ex)
            {
                Status = "Command failed: " + ex.Message;
            }
        }

        private async Task RefreshAsync()
        {
            if (busy) { return; }
            busy = true;
            try
            {
                var packages = await client.QueryPackagesAsync() ?? new System.Collections.Generic.List<JDPackage>();
                var state = await client.GetStateAsync();
                var speed = await client.GetSpeedAsync();

                var loaded = packages.Sum(p => p.bytesLoaded);
                var total = packages.Sum(p => p.bytesTotal);
                OverallPercent = total > 0 ? loaded * 100.0 / total : 0;

                var active = packages.Count(p => p.running && !p.finished);
                Headline = "JDownloader  ·  " + (state ?? "?") + (speed > 0 ? "  ·  " + Fmt.Bytes(speed) + "/s" : "");
                Status = packages.Count(p => !p.finished) + " in queue, " + active + " active, " +
                         packages.Count(p => p.finished) + " finished";

                Merge(packages.Where(p => !hideFinished || !p.finished).ToList());
            }
            catch (Exception)
            {
                Headline = "JDownloader  ·  not reachable";
                Status = "Can't connect to " + settings.Settings.BaseUrl +
                         ". Is JDownloader running with the Deprecated API enabled? (Settings > Advanced Settings > RemoteAPI)";
            }
            finally
            {
                busy = false;
            }
        }

        // Update rows in place when the list is unchanged so the UI doesn't flicker or reset scrolling.
        private void Merge(System.Collections.Generic.List<JDPackage> packages)
        {
            bool sameOrder = packages.Count == Packages.Count;
            for (int i = 0; sameOrder && i < packages.Count; i++)
            {
                if (Packages[i].Uuid != packages[i].uuid) { sameOrder = false; }
            }

            if (!sameOrder)
            {
                Packages.Clear();
                foreach (var p in packages) { Packages.Add(new PackageVM(p.uuid)); }
            }

            for (int i = 0; i < packages.Count; i++)
            {
                Packages[i].Update(packages[i]);
            }
        }
    }
}
