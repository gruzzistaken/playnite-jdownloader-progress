using Playnite.SDK;
using System;
using System.Collections.Generic; // Playnite's ObservableObject lives in this namespace
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

namespace JDProgress
{
    /// <summary>One row in the search results.</summary>
    public class FeedResultVM
    {
        public string Title { get; private set; }
        public string Detail { get; private set; }
        public RelayCommand UseCommand { get; private set; }
        public RelayCommand OpenCommand { get; private set; }

        public FeedResultVM(FeedItem item, FindDownloadViewModel owner)
        {
            Title = item.Title;
            var parts = new List<string>();
            parts.Add(item.Kind);
            parts.Add(item.Source);
            if (item.Published.HasValue) { parts.Add(item.Published.Value.LocalDateTime.ToShortDateString()); }
            parts.Add(new Uri(item.Link).Host);
            Detail = string.Join("  ·  ", parts.Distinct());

            UseCommand = new RelayCommand(async () => await owner.UseAsync(item));
            OpenCommand = new RelayCommand(() => owner.OpenInBrowser(item.Link));
        }
    }

    /// <summary>The "Find download" window for one game: collect links, then send them to JDownloader.</summary>
    public class FindDownloadViewModel : ObservableObject
    {
        private readonly JDSettingsViewModel settings;
        private readonly JDClient client;
        private readonly FeedSearch feeds;
        private readonly JsonApiSearch apis = new JsonApiSearch();
        private readonly ArchiveSearch archive;
        private string query;
        private string links = "";
        private bool autoStart = true;
        private int searchNumber; // A new search replaces the one before it, which then leaves the page alone.
        private bool isSending;
        private string searchNotice = "";
        private string sendNotice = "";

        /// <summary>For the "Choose files first" box, which all pages share.</summary>
        public JDSettingsViewModel Options { get { return settings; } }
        public string GameName { get; private set; }
        public ObservableCollection<FeedResultVM> Results { get; private set; }

        public string Query { get { return query; } set { SetValue(ref query, value); } }
        public string Links { get { return links; } set { SetValue(ref links, value); } }
        public bool AutoStart { get { return autoStart; } set { SetValue(ref autoStart, value); } }
        public string SearchNotice { get { return searchNotice; } set { SetValue(ref searchNotice, value); } }
        public string SendNotice { get { return sendNotice; } set { SetValue(ref sendNotice, value); } }

        public RelayCommand SearchFeedsCommand { get; private set; }
        public RelayCommand SearchArchiveCommand { get; private set; }
        public RelayCommand SearchWebCommand { get; private set; }
        public RelayCommand PasteCommand { get; private set; }
        public RelayCommand SendCommand { get; private set; }

        public FindDownloadViewModel(string gameName, JDSettingsViewModel settings, JDClient client, FeedSearch feeds,
            ArchiveSearch archive)
        {
            this.settings = settings;
            this.client = client;
            this.feeds = feeds;
            this.archive = archive;
            GameName = gameName;
            query = gameName;
            Results = new ObservableCollection<FeedResultVM>();

            SearchFeedsCommand = new RelayCommand(async () => await SearchFeedsAsync());
            SearchArchiveCommand = new RelayCommand(async () => await SearchArchiveAsync());
            SearchWebCommand = new RelayCommand(() => SearchWeb());
            PasteCommand = new RelayCommand(() => Paste());
            SendCommand = new RelayCommand(async () => await SendAsync());
        }

        /// <summary>Called when the window opens. Searches straight away if there is anything to search.</summary>
        public void Start()
        {
            var ignored = SearchFeedsAsync();
        }

        private async Task SearchFeedsAsync()
        {
            var number = ++searchNumber;
            var text = (Query ?? "").Trim();
            var urls = FeedSearch.ParseFeedList(settings.Settings.FeedUrls);
            var apiLines = FeedSearch.ParseFeedList(settings.Settings.JsonApis);
            var count = urls.Count + apiLines.Count;
            Results.Clear();
            if (count == 0)
            {
                SearchNotice = "No RSS feeds or APIs yet. Add your own under Add-ons > Extensions settings > JDownloader Progress.";
                return;
            }
            if (text.Length == 0)
            {
                SearchNotice = "Type a name to search for.";
                return;
            }

            SearchNotice = "Searching " + count + (count == 1 ? " source..." : " sources...");
            try
            {
                // One broken source must not hide the results of the others.
                var problems = new List<string>();
                var found = new List<FeedItem>();
                var searches = urls.Select(u => new { Url = u, Task = feeds.SearchAsync(u, text) })
                    .Concat(apiLines.Select(JsonApi.Parse).Select(a => new { Url = a.Address, Task = apis.SearchAsync(a, text) }))
                    .ToList();
                foreach (var s in searches)
                {
                    try
                    {
                        found.AddRange(await s.Task);
                    }
                    catch (Exception ex)
                    {
                        var reason = ex is TaskCanceledException ? "timed out" : ex.Message;
                        problems.Add("Couldn't read " + new Uri(s.Url).Host + ": " + reason);
                    }
                }

                if (number != searchNumber) { return; }
                var unique = found.GroupBy(i => i.Link).Select(g => g.First())
                    .OrderByDescending(i => i.Published ?? DateTimeOffset.MinValue).ToList();
                foreach (var item in unique) { Results.Add(new FeedResultVM(item, this)); }

                var summary = unique.Count == 0
                    ? "Nothing in your feeds or APIs matches. Most feeds only list recent posts."
                    : unique.Count + (unique.Count == 1 ? " match" : " matches");
                SearchNotice = string.Join(Environment.NewLine, new[] { summary }.Concat(problems));
            }
            catch (Exception ex)
            {
                if (number == searchNumber) { SearchNotice = "Search failed: " + ex.Message; }
            }
        }

        private async Task SearchArchiveAsync()
        {
            var number = ++searchNumber;
            var text = (Query ?? "").Trim();
            Results.Clear();
            if (text.Length == 0)
            {
                SearchNotice = "Type a name to search for.";
                return;
            }

            SearchNotice = "Searching the Internet Archive...";
            try
            {
                var found = await archive.SearchAsync(text);
                if (number != searchNumber) { return; }
                foreach (var item in found) { Results.Add(new FeedResultVM(item, this)); }
                SearchNotice = found.Count == 0
                    ? "The Internet Archive has no demo or shareware by that name. It mostly has older games; a shorter name may find more."
                    : found.Count + (found.Count == 1 ? " match" : " matches") + ". These are demos, shareware and freeware, not full commercial games.";
            }
            catch (Exception ex)
            {
                if (number != searchNumber) { return; }
                SearchNotice = "Couldn't search the Internet Archive: " + (ex is TaskCanceledException ? "timed out" : ex.Message);
            }
        }

        private void SearchWeb()
        {
            var text = (Query ?? "").Trim();
            if (text.Length == 0)
            {
                SearchNotice = "Type a name to search for.";
                return;
            }
            OpenInBrowser("https://www.google.com/search?q=" + Uri.EscapeDataString(text + " download"));
        }

        internal void OpenInBrowser(string url)
        {
            // Starting a non-web address could run a local program, and feed links are untrusted.
            if (!FeedSearch.IsWebAddress(url)) { return; }
            try
            {
                System.Diagnostics.Process.Start(url);
            }
            catch (Exception ex)
            {
                SearchNotice = "Couldn't open the browser: " + ex.Message;
            }
        }

        /// <summary>Puts a result's download links in the box.</summary>
        internal async Task UseAsync(FeedItem item)
        {
            if (item.FindFiles == null)
            {
                AddToLinks(item.Link);
                return;
            }
            try
            {
                SendNotice = "Looking up the files...";
                var files = await item.FindFiles();
                SendNotice = files.Count == 0 ? "That item has no files to download. Press Open to look at its page." : "";
                foreach (var file in files) { AddToLinks(file); }
            }
            catch (Exception ex)
            {
                SendNotice = "Couldn't look up the files: " + (ex is TaskCanceledException ? "timed out" : ex.Message);
            }
        }

        private void AddToLinks(string text)
        {
            var current = (Links ?? "").TrimEnd();
            if (current.Split('\r', '\n').Contains(text)) { return; }
            Links = current.Length == 0 ? text : current + Environment.NewLine + text;
            SendNotice = "";
        }

        private void Paste()
        {
            try
            {
                var text = System.Windows.Clipboard.GetText();
                if (string.IsNullOrWhiteSpace(text))
                {
                    SendNotice = "The clipboard has no text.";
                    return;
                }
                AddToLinks(text.Trim());
            }
            catch (Exception ex)
            {
                SendNotice = "Couldn't read the clipboard: " + ex.Message;
            }
        }

        private async Task SendAsync()
        {
            if (isSending) { return; }
            var text = (Links ?? "").Trim();
            if (text.Length == 0)
            {
                SendNotice = "Paste a link, or pick one from the results, first.";
                return;
            }

            isSending = true;
            try
            {
                SendNotice = "Sending to JDownloader...";
                var job = await client.AddLinksAsJobAsync(text, GameName);
                Links = "";
                if (!AutoStart)
                {
                    SendNotice = "Sent to JDownloader's LinkGrabber (not started).";
                    return;
                }

                SendNotice = "Sent. Waiting for JDownloader to check the links...";
                var started = await client.StartJobAsync(job, TimeSpan.FromMinutes(2), Options.FileChooser(GameName));
                SendNotice = started > 0
                    ? "Downloading " + started + (started == 1 ? " file." : " files.") + " See the JDownloader tab for progress."
                    : "JDownloader found nothing it can download there. Check its LinkGrabber, or open the page and copy the download link itself.";
            }
            catch (LinksNotStartedException ex)
            {
                SendNotice = ex.Message;
            }
            catch (Exception ex)
            {
                SendNotice = "Couldn't send to JDownloader: " + ex.Message;
            }
            finally
            {
                isSending = false;
            }
        }
    }
}
