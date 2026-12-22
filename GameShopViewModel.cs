using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

namespace JDProgress
{
    /// <summary>One game in the shop.</summary>
    public class ShopGameVM : ObservableObject
    {
        private string buttonText = "Download";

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

        public ShopGameVM(FeedItem item, GameShopViewModel owner)
        {
            Title = item.Title;
            Source = item.Source;
            Image = item.Image == null ? null : new Uri(item.Image);
            Description = item.Description ?? "This API doesn't give a description.";
            Version = item.Version == null ? null : "Version " + item.Version;
            SelectCommand = new RelayCommand(() => owner.SelectedGame = this);
            DownloadCommand = new RelayCommand(async () => await owner.DownloadAsync(this, item));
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

        internal async Task DownloadAsync(ShopGameVM game, FeedItem item)
        {
            if (game.ButtonText != "Download") { return; }
            try
            {
                game.ButtonText = "Sending...";
                var links = item.FindFiles == null ? new List<string> { item.Link } : await item.FindFiles();
                var job = await client.AddLinksAsJobAsync(string.Join(Environment.NewLine, links), item.Title);
                Notice = "Sent " + item.Title + " to JDownloader. It is checking the links...";
                var started = await client.StartJobAsync(job, TimeSpan.FromMinutes(2), Options.FileChooser(item.Title));
                Notice = started > 0
                    ? "Downloading " + item.Title + ". See the JDownloader tab for progress."
                    : "JDownloader found nothing it can download for " + item.Title + ".";
                game.ButtonText = started > 0 ? "Started" : "Download";
            }
            catch (LinksNotStartedException ex)
            {
                Notice = item.Title + ": " + ex.Message;
                game.ButtonText = "Sent"; // Sending it again would add it twice.
            }
            catch (Exception ex)
            {
                Notice = "Couldn't send " + item.Title + " to JDownloader: " + ex.Message;
                game.ButtonText = "Download";
            }
        }
    }
}
