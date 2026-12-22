using System.Windows.Controls;

namespace JDProgress
{
    public partial class DownloadsView : UserControl
    {
        private readonly DownloadsViewModel vm;

        public DownloadsView(JDSettingsViewModel settings, JDClient client, FileChoices choices)
        {
            InitializeComponent();
            vm = new DownloadsViewModel(settings, client, choices);
            DataContext = vm;
        }

        public void Start() { vm.Start(); }
        public void Stop() { vm.Stop(); }
    }
}
