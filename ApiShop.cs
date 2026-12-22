using Playnite.SDK;
using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace JDProgress
{
    /// <summary>One entry of apis.json.</summary>
    public class ApiListing
    {
        public string name { get; set; }
        public string description { get; set; }
        public string website { get; set; }
        /// <summary>The line to put in the settings. See <see cref="JsonApi"/>.</summary>
        public string api { get; set; }
        /// <summary>How to get a key, if the API needs one. The line then has <see cref="ApiShop.KeyPlaceholder"/> in it.</summary>
        public string key { get; set; }
    }

    /// <summary>Gets the list of ready-made API entries from this extension's GitHub page.</summary>
    public class ApiShop
    {
        public const string ListUrl = "https://raw.githubusercontent.com/gruzzistaken/playnite-jdownloader-progress/main/apis.json";
        public const string SuggestUrl = "https://github.com/gruzzistaken/playnite-jdownloader-progress/issues/new?template=api.yml";
        public const string KeyPlaceholder = "YOUR_KEY";

        private readonly HttpClient http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = 1024 * 1024
        };

        public async Task<List<ApiListing>> LoadAsync(string url = ListUrl)
        {
            return Parse(await http.GetStringAsync(url).ConfigureAwait(false));
        }

        /// <summary>Reads the list, leaving out entries this version can't use.</summary>
        public static List<ApiListing> Parse(string json)
        {
            return (Serialization.FromJson<List<ApiListing>>(json) ?? new List<ApiListing>()).Where(IsUsable).ToList();
        }

        private static bool IsUsable(ApiListing listing)
        {
            // A line break would add a second API that the list doesn't show.
            if (listing == null || string.IsNullOrWhiteSpace(listing.name) || listing.api == null ||
                FeedSearch.ParseFeedList(listing.api).Count != 1)
            {
                return false;
            }
            try
            {
                JsonApi.Parse(listing.api);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }

    /// <summary>One row in the shop.</summary>
    public class ApiListingVM : ObservableObject
    {
        private readonly JDSettings settings;
        private readonly string address;

        public string Name { get; private set; }
        public string Description { get; private set; }
        public string Detail { get; private set; }
        public bool HasWebsite { get; private set; }
        public bool IsAdded { get { return Lines().Any(IsThis); } }
        public string ButtonText { get { return IsAdded ? "Remove" : "Add"; } }
        public RelayCommand ToggleCommand { get; private set; }
        public RelayCommand WebsiteCommand { get; private set; }

        public ApiListingVM(ApiListing listing, JDSettings settings, ApiShopViewModel owner)
        {
            this.settings = settings;
            address = JsonApi.Parse(listing.api).Address;
            Name = listing.name.Trim();
            Description = listing.description;
            // The host comes from the address itself, so an entry can't claim to be another site.
            Detail = "Searches " + new Uri(address).Host + (string.IsNullOrWhiteSpace(listing.key) ? "" : "  ·  needs a key");
            HasWebsite = FeedSearch.IsWebAddress(listing.website);
            WebsiteCommand = new RelayCommand(() => owner.OpenInBrowser(listing.website));
            ToggleCommand = new RelayCommand(() =>
            {
                var added = !IsAdded;
                var lines = added ? Lines().Concat(new[] { listing.api.Trim() }) : Lines().Where(l => !IsThis(l));
                settings.JsonApis = string.Join(Environment.NewLine, lines);
                OnPropertyChanged(nameof(IsAdded));
                OnPropertyChanged(nameof(ButtonText));
                owner.Notice = !added ? "Removed " + Name + "." + owner.SaveHint
                    : string.IsNullOrWhiteSpace(listing.key) ? "Added " + Name + "." + owner.SaveHint
                    : "Added " + Name + ". Replace " + ApiShop.KeyPlaceholder + " in the extension's settings with your own key. " + listing.key;
            });
        }

        private List<string> Lines()
        {
            return FeedSearch.ParseFeedList(settings.JsonApis);
        }

        /// <summary>Compares addresses only, so an entry with the user's key filled in as a header still counts.</summary>
        private bool IsThis(string line)
        {
            try
            {
                return JsonApi.Parse(line).Address == address;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }

    /// <summary>The window for picking ready-made APIs.</summary>
    public class ApiShopViewModel : ObservableObject
    {
        private readonly ApiShop shop;
        private readonly JDSettings settings;
        private readonly bool inSettings;
        private string notice = "";

        public ObservableCollection<ApiListingVM> Listings { get; private set; }
        public string Notice { get { return notice; } set { SetValue(ref notice, value); } }
        public RelayCommand SuggestCommand { get; private set; }

        /// <param name="inSettings">True if the settings page is open, where changes only stay if the user saves it.</param>
        public ApiShopViewModel(ApiShop shop, JDSettings settings, bool inSettings)
        {
            this.inSettings = inSettings;
            this.shop = shop;
            this.settings = settings;
            Listings = new ObservableCollection<ApiListingVM>();
            SuggestCommand = new RelayCommand(() => OpenInBrowser(ApiShop.SuggestUrl));
        }

        public async Task LoadAsync(string url = ApiShop.ListUrl)
        {
            Notice = "Getting the list from GitHub...";
            try
            {
                foreach (var listing in await shop.LoadAsync(url)) { Listings.Add(new ApiListingVM(listing, settings, this)); }
                Notice = Listings.Count == 0 ? "The list is empty." : "";
            }
            catch (Exception ex)
            {
                Notice = "Couldn't get the list from GitHub: " + (ex is TaskCanceledException ? "timed out" : ex.Message);
            }
        }

        /// <summary>What to do for a change to last.</summary>
        internal string SaveHint { get { return inSettings ? " Save the settings to keep the change." : ""; } }

        internal void OpenInBrowser(string url)
        {
            // Starting a non-web address could run a local program.
            if (!FeedSearch.IsWebAddress(url)) { return; }
            try
            {
                System.Diagnostics.Process.Start(url);
            }
            catch (Exception ex)
            {
                Notice = "Couldn't open the browser: " + ex.Message;
            }
        }
    }
}
