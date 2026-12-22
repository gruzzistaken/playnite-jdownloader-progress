using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

namespace JDProgress
{
    /// <summary>One of a game's files in the details panel.</summary>
    public class ShopFileVM : ObservableObject
    {
        private readonly Action changed;
        private bool isWanted = true;
        private bool isSent;

        public string Name { get; private set; }
        public string Link { get; private set; }
        public bool IsWanted
        {
            get { return isWanted; }
            set
            {
                if (isWanted == value) { return; }
                SetValue(ref isWanted, value);
                changed();
            }
        }
        /// <summary>JDownloader has this file already, so it can't be left out here any more.</summary>
        public bool IsSent
        {
            get { return isSent; }
            set
            {
                SetValue(ref isSent, value);
                OnPropertyChanged(nameof(CanChoose));
            }
        }
        public bool CanChoose { get { return !isSent; } }

        public ShopFileVM(FileLink file, Action changed)
        {
            this.changed = changed;
            Name = file.Name;
            Link = file.Link;
        }
    }

    /// <summary>The files of a game that are on one site.</summary>
    public class ShopHostVM
    {
        public string Name { get; private set; }
        public string Count { get; private set; }
        public List<ShopFileVM> Files { get; private set; }
        /// <summary>With only one host there is nothing to tell apart.</summary>
        public bool ShowHeader { get; private set; }
        public RelayCommand UseCommand { get; private set; }

        public ShopHostVM(string name, List<ShopFileVM> files, bool showHeader, Action<ShopHostVM> use)
        {
            Name = name;
            Files = files;
            ShowHeader = showHeader;
            Count = files.Count + (files.Count == 1 ? " file" : " files");
            UseCommand = new RelayCommand(() => use(this));
        }

        private static readonly string[] SharedEndings = { "co", "com", "net", "org", "ac", "edu", "gov", "ne", "or" };

        /// <summary>The site a link is on, without the "www" or server name in front: "example.com" for "dl3.example.com".</summary>
        public static string NameOf(string link)
        {
            var address = new Uri(link);
            var host = address.Host.ToLowerInvariant();
            var parts = host.Split('.');
            if (address.HostNameType != UriHostNameType.Dns || parts.Length < 3) { return host; }
            // Names such as "example.co.uk" need three parts.
            var keep = parts[parts.Length - 1].Length == 2 && SharedEndings.Contains(parts[parts.Length - 2]) ? 3 : 2;
            return string.Join(".", parts.Skip(parts.Length - keep));
        }
    }

    /// <summary>One game in the shop.</summary>
    public class ShopGameVM : ObservableObject
    {
        private string buttonText = "Download";
        private string filesSummary;

        public string Title { get; private set; }
        public string Source { get; private set; }
        /// <summary>The cover's web address, or null.</summary>
        public Uri Image { get; private set; }
        public string ButtonText { get { return buttonText; } set { SetValue(ref buttonText, value); } }
        public string Description { get; private set; }
        /// <summary>Such as "Version 1.2", or null if the API doesn't say.</summary>
        public string Version { get; private set; }
        public RelayCommand DownloadCommand { get; private set; }
        public RelayCommand SelectCommand { get; private set; }
        public RelayCommand AllFilesCommand { get; private set; }
        public RelayCommand NoFilesCommand { get; private set; }

        public List<ShopFileVM> Files { get; private set; }
        /// <summary>The same files, separated by the site they are on.</summary>
        public List<ShopHostVM> Hosts { get; private set; }
        public bool HasSeveralFiles { get { return Files.Count > 1; } }
        public bool HasOneFile { get { return Files.Count == 1; } }
        public string FilesSummary { get { return filesSummary; } set { SetValue(ref filesSummary, value); } }

        public ShopGameVM(FeedItem item, GameShopViewModel owner)
        {
            Title = item.Title;
            Source = item.Source;
            Image = item.Image == null ? null : new Uri(item.Image);
            Description = item.Description ?? "This API doesn't give a description.";
            Version = item.Version == null ? null : "Version " + item.Version;
            Files = (item.Files ?? new List<FileLink> { new FileLink { Name = item.Title, Link = item.Link } })
                .Select(f => new ShopFileVM(f, FilesChanged)).ToList();
            var groups = Files.GroupBy(f => ShopHostVM.NameOf(f.Link)).ToList();
            Hosts = groups.Select(g => new ShopHostVM(g.Key, g.ToList(), groups.Count > 1, UseHost)).ToList();
            // Several hosts usually offer the same files, and downloading each of them more than once is no use.
            UseHost(Hosts[0]);
            FilesChanged();
            AllFilesCommand = new RelayCommand(() => SetAll(true));
            NoFilesCommand = new RelayCommand(() => SetAll(false));
            SelectCommand = new RelayCommand(() => owner.SelectedGame = this);
            DownloadCommand = new RelayCommand(async () => await owner.DownloadAsync(this));
        }

        /// <summary>Ticks this host's files and no others.</summary>
        private void UseHost(ShopHostVM host)
        {
            foreach (var file in Files.Where(f => f.CanChoose)) { file.IsWanted = host.Files.Contains(file); }
        }

        private void SetAll(bool wanted)
        {
            foreach (var file in Files.Where(f => f.CanChoose)) { file.IsWanted = wanted; }
        }

        private void FilesChanged()
        {
            FilesSummary = Files.Count(f => f.IsWanted) + " of " + Files.Count + " files";
            // Files that were left out the first time can still be downloaded after the others.
            var more = Files.Any(f => f.IsWanted && !f.IsSent);
            if (more && (ButtonText == "Started" || ButtonText == "Sent")) { ButtonText = "Download"; }
            else if (!more && ButtonText == "Download" && Files.Any(f => f.IsSent)) { ButtonText = "Started"; }
        }
    }

    /// <summary>The "Game shop" page: every game the user's JSON APIs offer, with a button to download it.</summary>
    public class GameShopViewModel : ObservableObject
    {
        public const string AllApis = "All APIs";
        private const int BatchSize = 40;

        /// <summary>One API's games: those fetched but not shown yet, and where to get more.</summary>
        private class Shelf
        {
            public JsonApi Api;
            public Queue<FeedItem> Waiting = new Queue<FeedItem>();
            public int NextPage = 1;
            public bool Finished;
        }

        private readonly JDSettingsViewModel settings;
        private readonly JDClient client;
        private readonly JsonApiSearch search = new JsonApiSearch();
        private readonly HashSet<string> shownLinks = new HashSet<string>();
        private List<Shelf> shelves = new List<Shelf>();
        private string loadedApis;
        private string activeQuery = "";
        private int loadNumber;
        private string query = "";
        private string selectedApi = AllApis;
        private string notice = "";
        private bool hasMore;
        private ShopGameVM selectedGame;

        /// <summary>For the "Choose files first" box, which all pages share.</summary>
        public JDSettingsViewModel Options { get { return settings; } }
        public ObservableCollection<ShopGameVM> Games { get; private set; }
        public ObservableCollection<string> ApiNames { get; private set; }

        public string Query { get { return query; } set { SetValue(ref query, value); } }
        public string Notice { get { return notice; } set { SetValue(ref notice, value); } }
        public bool HasMore { get { return hasMore; } set { SetValue(ref hasMore, value); } }
        /// <summary>The game in the details panel, or null if the panel is closed.</summary>
        public ShopGameVM SelectedGame { get { return selectedGame; } set { SetValue(ref selectedGame, value); } }
        public string SelectedApi
        {
            get { return selectedApi; }
            set
            {
                // The box clears its choice while its list is being refilled.
                if (value == null || value == selectedApi) { return; }
                SetValue(ref selectedApi, value);
                var ignored = SearchAsync();
            }
        }

        public RelayCommand SearchCommand { get; private set; }
        public RelayCommand MoreCommand { get; private set; }
        public RelayCommand AddApisCommand { get; private set; }
        public RelayCommand CloseDetailsCommand { get; private set; }

        public GameShopViewModel(JDSettingsViewModel settings, JDClient client, Action addApis)
        {
            this.settings = settings;
            this.client = client;
            Games = new ObservableCollection<ShopGameVM>();
            ApiNames = new ObservableCollection<string> { AllApis };
            SearchCommand = new RelayCommand(async () => await SearchAsync());
            MoreCommand = new RelayCommand(async () => await MoreAsync());
            CloseDetailsCommand = new RelayCommand(() => SelectedGame = null);
            AddApisCommand = new RelayCommand(() =>
            {
                addApis();
                Start();
            });
        }

        /// <summary>Called when the page opens. Keeps what was there unless the APIs have changed.</summary>
        public void Start()
        {
            if (loadedApis != null && loadedApis == settings.Settings.JsonApis) { return; }
            var ignored = SearchAsync();
        }

        /// <summary>Shows the games matching the search box, or everything the APIs list if it is empty.</summary>
        public async Task SearchAsync()
        {
            var lines = settings.Settings.JsonApis ?? "";
            var apis = new List<JsonApi>();
            foreach (var line in FeedSearch.ParseFeedList(lines))
            {
                try { apis.Add(JsonApi.Parse(line)); }
                catch (FormatException) { } // The settings page explains what is wrong with it.
            }
            loadedApis = lines;
            activeQuery = (Query ?? "").Trim();

            var names = apis.Select(NameOf).Distinct().ToList();
            if (!ApiNames.Skip(1).SequenceEqual(names))
            {
                while (ApiNames.Count > 1) { ApiNames.RemoveAt(1); }
                foreach (var name in names) { ApiNames.Add(name); }
                if (!names.Contains(selectedApi)) { selectedApi = AllApis; }
                OnPropertyChanged(nameof(SelectedApi)); // The box lost its choice if that name was taken out.
            }

            Games.Clear();
            SelectedGame = null;
            shownLinks.Clear();
            HasMore = false;
            shelves = apis.Where(a => selectedApi == AllApis || NameOf(a) == selectedApi)
                .Select(a => new Shelf { Api = a }).ToList();
            if (shelves.Count == 0)
            {
                loadNumber++; // Stops a load that is still running from filling the page.
                Notice = "No APIs yet. Press Add APIs to pick where your games come from.";
                return;
            }
            await MoreAsync();
        }

        private static string NameOf(JsonApi api)
        {
            return new Uri(api.Address.Replace(FeedSearch.QueryPlaceholder, "x")).Host;
        }

        private async Task MoreAsync()
        {
            var load = ++loadNumber;
            HasMore = false;
            Notice = "Getting games...";
            var current = shelves;
            var text = activeQuery;
            var problems = new List<string>();
            var needsSearch = 0;

            var fetches = current.Where(s => s.Waiting.Count == 0 && !s.Finished).Select(s => new
            {
                Shelf = s,
                Task = text.Length > 0 ? search.SearchPageAsync(s.Api, text, s.NextPage) : search.BrowsePageAsync(s.Api, s.NextPage)
            }).ToList();
            foreach (var fetch in fetches)
            {
                ApiPage page = null;
                var failed = false;
                try
                {
                    page = await fetch.Task;
                    if (page == null) { needsSearch++; }
                }
                catch (Exception ex)
                {
                    failed = true;
                    problems.Add("Couldn't read " + NameOf(fetch.Shelf.Api) + ": " +
                                 (ex is TaskCanceledException ? "timed out" : ex.Message));
                }
                // A newer search has replaced this one.
                if (load != loadNumber) { continue; }
                // Leave the shelf as it was, so that "Show more" tries the same page again.
                if (failed) { continue; }
                if (page != null)
                {
                    foreach (var item in page.Items) { fetch.Shelf.Waiting.Enqueue(item); }
                }
                fetch.Shelf.NextPage++;
                fetch.Shelf.Finished = page == null || page.IsPastEnd || !fetch.Shelf.Api.HasPages(text.Length > 0);
            }
            if (load != loadNumber) { return; }

            // Take turns, so that one big API doesn't hide the others.
            var added = 0;
            while (added < BatchSize && current.Any(s => s.Waiting.Count > 0))
            {
                foreach (var shelf in current.Where(s => s.Waiting.Count > 0))
                {
                    var item = shelf.Waiting.Dequeue();
                    if (!shownLinks.Add(item.Link)) { continue; }
                    Games.Add(new ShopGameVM(item, this));
                    added++;
                }
            }

            HasMore = current.Any(s => s.Waiting.Count > 0 || !s.Finished);
            var summary = Games.Count > 0 ? Games.Count + (Games.Count == 1 ? " game" : " games") + (HasMore ? " so far" : "")
                : HasMore ? "Nothing yet. Press Show more to keep looking."
                : text.Length > 0 ? "No game by that name."
                : needsSearch > 0 ? "Type a name to search for. These APIs can't list all their games."
                : "No games found.";
            Notice = string.Join(Environment.NewLine, new[] { summary }.Concat(problems));
        }

        /// <summary>Says which hosts were used, if there was a choice.</summary>
        private static string HostsOf(ShopGameVM game, List<ShopFileVM> files)
        {
            if (game.Hosts.Count < 2) { return ""; }
            return " from " + string.Join(" and ", game.Hosts.Where(h => h.Files.Any(files.Contains)).Select(h => h.Name));
        }

        private static void MarkSent(List<ShopFileVM> files)
        {
            foreach (var file in files) { file.IsSent = true; }
        }

        /// <summary>For the "Choose files first" box. Doesn't ask again about files that were just ticked in the panel.</summary>
        private Func<List<JDCrawledLink>, HashSet<long>> FileChooser(ShopGameVM game, int sent)
        {
            var ask = Options.FileChooser(game.Title);
            if (ask == null || !game.HasSeveralFiles) { return ask; }
            // More files than links means that some link led to several, which the panel couldn't show.
            return found => found.Count > sent ? ask(found) : new HashSet<long>(found.Select(l => l.uuid));
        }

        internal async Task DownloadAsync(ShopGameVM game)
        {
            if (game.ButtonText != "Download") { return; }
            var files = game.Files.Where(f => f.IsWanted && !f.IsSent).ToList();
            if (files.Count == 0)
            {
                Notice = "No files are ticked for " + game.Title + ". Click the game and tick the ones you want.";
                return;
            }
            try
            {
                game.ButtonText = "Sending...";
                var job = await client.AddLinksAsJobAsync(string.Join(Environment.NewLine, files.Select(f => f.Link)), game.Title);
                Notice = "Sent " + game.Title + " to JDownloader. It is checking the links...";
                var started = await client.StartJobAsync(job, TimeSpan.FromMinutes(2), FileChooser(game, files.Count));
                Notice = started > 0
                    ? "Downloading " + game.Title + HostsOf(game, files) + ". See the JDownloader tab for progress."
                    : "JDownloader found nothing it can download for " + game.Title + ".";
                if (started > 0) { MarkSent(files); }
                game.ButtonText = started > 0 ? "Started" : "Download";
            }
            catch (LinksNotStartedException ex)
            {
                Notice = game.Title + ": " + ex.Message;
                MarkSent(files); // Sending them again would add them twice.
                game.ButtonText = "Sent";
            }
            catch (Exception ex)
            {
                Notice = "Couldn't send " + game.Title + " to JDownloader: " + ex.Message;
                game.ButtonText = "Download";
            }
        }
    }
}
