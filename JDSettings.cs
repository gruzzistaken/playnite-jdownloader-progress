using Playnite.SDK;
using Playnite.SDK.Data;
using System;
using System.Collections.Generic;

namespace JDProgress
{
    public class JDSettings : ObservableObject
    {
        private string host = "127.0.0.1";
        private int port = 3128;
        private int pollSeconds = 2;
        private string feedUrls = "";
        private string jsonApis = "";
        private bool checkForUpdates = true;
        private bool chooseFiles;

        public string Host { get { return host; } set { SetValue(ref host, value); } }
        public int Port { get { return port; } set { SetValue(ref port, value); } }
        public int PollSeconds { get { return pollSeconds; } set { SetValue(ref pollSeconds, value); } }

        /// <summary>The user's own RSS/Atom feeds, one address per line.</summary>
        public string FeedUrls { get { return feedUrls; } set { SetValue(ref feedUrls, value); } }

        /// <summary>The user's own JSON APIs, one per line. See <see cref="JsonApi"/>.</summary>
        public string JsonApis { get { return jsonApis; } set { SetValue(ref jsonApis, value); } }

        public bool CheckForUpdates { get { return checkForUpdates; } set { SetValue(ref checkForUpdates, value); } }

        /// <summary>Ask which files to download when there are several. Set on the pages that send links, not in the settings.</summary>
        public bool ChooseFiles { get { return chooseFiles; } set { SetValue(ref chooseFiles, value); } }

        /// <summary>True once the notice that the extension is no longer maintained has been shown.</summary>
        public bool EndNoticeShown { get; set; }

        [DontSerialize]
        public string BaseUrl { get { return "http://" + Host + ":" + Port; } }
    }

    public class JDSettingsViewModel : ObservableObject, ISettings
    {
        private readonly JDProgressPlugin plugin;
        private JDSettings backup;

        // The same instance is kept for the lifetime of the plugin so open views always see current values.
        public JDSettings Settings { get; }

        public RelayCommand BrowseApisCommand { get; }

        /// <summary>The "Choose files first" box. It is on several pages, which share this one choice.</summary>
        public bool ChooseFiles
        {
            get { return Settings.ChooseFiles; }
            set
            {
                if (Settings.ChooseFiles == value) { return; }
                Settings.ChooseFiles = value;
                OnPropertyChanged(nameof(ChooseFiles));
                plugin.SavePluginSettings(Settings);
            }
        }

        /// <summary>What to pass to <see cref="JDClient.StartJobAsync"/>: asks for the files if the box is ticked.</summary>
        public Func<List<JDCrawledLink>, HashSet<long>> FileChooser(string title)
        {
            if (!ChooseFiles) { return null; }
            return links => plugin.AskForFiles(title, links);
        }

        public JDSettingsViewModel(JDProgressPlugin plugin)
        {
            this.plugin = plugin;
            Settings = plugin.LoadPluginSettings<JDSettings>() ?? new JDSettings();
            BrowseApisCommand = new RelayCommand(() => plugin.ShowApiShop(true));
        }

        public void BeginEdit()
        {
            backup = Serialization.GetClone(Settings);
        }

        public void CancelEdit()
        {
            Settings.Host = backup.Host;
            Settings.Port = backup.Port;
            Settings.PollSeconds = backup.PollSeconds;
            Settings.FeedUrls = backup.FeedUrls;
            Settings.JsonApis = backup.JsonApis;
            Settings.CheckForUpdates = backup.CheckForUpdates;
        }

        public void EndEdit()
        {
            plugin.SavePluginSettings(Settings);
        }

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();
            if (string.IsNullOrWhiteSpace(Settings.Host)) { errors.Add("Host can't be empty."); }
            if (Settings.Port < 1 || Settings.Port > 65535) { errors.Add("Port must be between 1 and 65535."); }
            if (Settings.PollSeconds < 1 || Settings.PollSeconds > 60) { errors.Add("Refresh interval must be 1-60 seconds."); }
            foreach (var feed in FeedSearch.ParseFeedList(Settings.FeedUrls))
            {
                if (!FeedSearch.IsWebAddress(feed.Replace(FeedSearch.QueryPlaceholder, "x")))
                {
                    errors.Add("Not a web address: " + feed);
                }
            }
            foreach (var line in FeedSearch.ParseFeedList(Settings.JsonApis))
            {
                try
                {
                    JsonApi.Parse(line);
                }
                catch (FormatException ex)
                {
                    errors.Add(ex.Message);
                }
            }
            return errors.Count == 0;
        }
    }
}
