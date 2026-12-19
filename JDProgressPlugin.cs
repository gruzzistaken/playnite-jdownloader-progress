using Playnite.SDK;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Media;

namespace JDProgress
{
    public class JDProgressPlugin : GenericPlugin
    {
        private readonly JDSettingsViewModel settingsVm;
        private readonly JDClient client;
        private DownloadsView view;

        public override Guid Id { get; } = Guid.Parse("7f3c1a6e-5b2d-4e8a-9c41-2d7e0a9b6f13");

        public JDProgressPlugin(IPlayniteAPI api) : base(api)
        {
            settingsVm = new JDSettingsViewModel(this);
            client = new JDClient(() => settingsVm.Settings.BaseUrl);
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
                    view = new DownloadsView(settingsVm, client);
                    view.Start();
                    return view;
                },
                Closed = () =>
                {
                    if (view != null) { view.Stop(); }
                }
            };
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
