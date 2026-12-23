using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JDProgress
{
    public class JDProgressPlugin : GenericPlugin
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly JDSettingsViewModel settingsVm;
        private readonly JDClient client;
        private readonly FeedSearch feeds = new FeedSearch();
        private readonly ArchiveSearch archive = new ArchiveSearch();
        private readonly UpdateChecker updates = new UpdateChecker();
        private readonly GameShopViewModel gameShop;
        private readonly FileChoices fileChoices;
        private DownloadsView view;

        public override Guid Id { get; } = Guid.Parse("7f3c1a6e-5b2d-4e8a-9c41-2d7e0a9b6f13");

        public JDProgressPlugin(IPlayniteAPI api) : base(api)
        {
            settingsVm = new JDSettingsViewModel(this);
            client = new JDClient(() => settingsVm.Settings.BaseUrl);
            fileChoices = new FileChoices(Path.Combine(GetPluginUserDataPath(), "unwanted-files.json"));
            gameShop = new GameShopViewModel(settingsVm, client, () => ShowApiShop(false));
            Properties = new GenericPluginProperties { HasSettings = true };
        }

        public override IEnumerable<SidebarItem> GetSidebarItems()
        {
            yield return new SidebarItem
            {
                Type = SiderbarItemType.View,
                Title = "JDownloader",
                Icon = new TextBlock
                {
                    Text = "\uE896", // "Download" glyph from Segoe MDL2 Assets
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 20
                },
                Opened = () =>
                {
                    view = new DownloadsView(settingsVm, client, fileChoices);
                    view.Start();
                    return view;
                },
                Closed = () =>
                {
                    if (view != null) { view.Stop(); }
                }
            };
            yield return new SidebarItem
            {
                Type = SiderbarItemType.View,
                Title = "Game shop",
                Icon = new TextBlock
                {
                    Text = "\uE719", // "Shop" glyph
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 20
                },
                Opened = () =>
                {
                    gameShop.Start();
                    return new GameShopView { DataContext = gameShop };
                }
            };
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            // The window is about one game, so leave the item out when several are selected.
            if (args.Games.Count != 1) { yield break; }
            yield return new GameMenuItem
            {
                Description = "Find download",
                Action = a => ShowFindDownload(a.Games[0].Name)
            };
        }

        private void ShowFindDownload(string gameName)
        {
            var vm = new FindDownloadViewModel(gameName, settingsVm, client, feeds, archive);
            var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false });
            window.Title = "Find download";
            window.Width = 760;
            window.Height = 620;
            window.Content = new FindDownloadView { DataContext = vm };
            window.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.Show();
            vm.Start();
        }

        /// <summary>
        /// Asks which files to download. Returns null if the window is closed without choosing. Can be called from any
        /// thread, and waits for the answer.
        /// </summary>
        internal HashSet<long> AskForFiles(string title, List<JDCrawledLink> links)
        {
            return Application.Current.Dispatcher.Invoke(() =>
            {
                var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false });
                var vm = new ChooseFilesViewModel(title, links, () => window.Close());
                window.Title = "Choose files";
                window.Width = 640;
                window.Height = 520;
                window.Content = new ChooseFilesView { DataContext = vm };
                window.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                window.ShowDialog();
                return vm.Chosen;
            });
        }

        /// <summary>Modal, because it can be opened from the settings, which are too.</summary>
        internal void ShowApiShop(bool inSettings)
        {
            var vm = new ApiShopViewModel(new ApiShop(), settingsVm.Settings, inSettings);
            var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false });
            window.Title = "Browse APIs";
            window.Width = 680;
            window.Height = 520;
            window.Content = new ApiShopView { DataContext = vm };
            window.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var ignored = vm.LoadAsync();
            window.ShowDialog();
            if (!inSettings) { SavePluginSettings(settingsVm.Settings); }
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            ShowEndNotice();
            if (settingsVm.Settings.CheckForUpdates) { var ignored = CheckForUpdatesAsync(); }
        }

        /// <summary>Says once that this is the last version.</summary>
        private void ShowEndNotice()
        {
            if (settingsVm.Settings.EndNoticeShown) { return; }
            PlayniteApi.Notifications.Add(new NotificationMessage(
                "JDProgress-end",
                "JDownloader Progress is no longer maintained. This is the last version. It keeps working, but a future " +
                "Playnite or JDownloader update may break it.",
                NotificationType.Info));
            settingsVm.Settings.EndNoticeShown = true;
            SavePluginSettings(settingsVm.Settings);
        }

        private async Task CheckForUpdatesAsync()
        {
            try
            {
                var installed = UpdateChecker.InstalledVersion();
                if (installed == null) { return; }
                var update = await updates.FindAsync(installed);
                if (update == null) { return; }
                PlayniteApi.Notifications.Add(new NotificationMessage(
                    "JDProgress-update",
                    "JDownloader Progress " + update.Version + " is available (you have " + installed + "). Click to install it.",
                    NotificationType.Info,
                    () => { var ignored = InstallUpdateAsync(update); }));
            }
            catch (Exception ex)
            {
                // Being offline is normal, so don't bother the user about it.
                logger.Warn(ex, "Couldn't check GitHub for updates.");
            }
        }

        private async Task InstallUpdateAsync(AvailableUpdate update)
        {
            var answer = PlayniteApi.Dialogs.ShowMessage(
                "Download JDownloader Progress " + update.Version + " from GitHub and install it?\n\nPlaynite needs to restart to finish.",
                "Update JDownloader Progress", MessageBoxButton.YesNo);
            if (answer != MessageBoxResult.Yes) { return; }
            try
            {
                var package = await updates.DownloadAsync(update);
                // The same command Windows runs when a .pext file is double-clicked; Playnite does the installing.
                var playnite = Path.Combine(PlayniteApi.Paths.ApplicationPath, "Playnite.DesktopApp.exe");
                System.Diagnostics.Process.Start(playnite, "--installext \"" + package + "\"");
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Couldn't install the update.");
                PlayniteApi.Dialogs.ShowErrorMessage("Couldn't install the update: " + ex.Message, "JDownloader Progress");
            }
        }

        public override ISettings GetSettings(bool firstRunSettings)
        {
            return settingsVm;
        }

        public override UserControl GetSettingsView(bool firstRunSettings)
        {
            return new JDSettingsView { DataContext = settingsVm };
        }
    }
}
