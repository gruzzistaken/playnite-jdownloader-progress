using Playnite.SDK;
using System;
using System.Collections.Generic; // Playnite's ObservableObject lives in this namespace
using System.Linq;

namespace JDProgress
{
    /// <summary>One file in the "Choose files" window.</summary>
    public class FileChoiceVM : ObservableObject
    {
        private readonly Action changed;
        private bool isWanted = true;

        public long Uuid { get; private set; }
        public long Bytes { get; private set; }
        public string Name { get; private set; }
        public string Size { get; private set; }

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

        public FileChoiceVM(JDCrawledLink link, Action changed)
        {
            this.changed = changed;
            Uuid = link.uuid;
            Name = link.name;
            Bytes = Math.Max(0, link.bytesTotal);
            Size = Bytes > 0 ? Fmt.Bytes(Bytes) : "Size unknown";
        }
    }

    /// <summary>The window that asks which files to download before any of them start.</summary>
    public class ChooseFilesViewModel : ObservableObject
    {
        private string summary;
        private bool canDownload;

        public string Title { get; private set; }
        public List<FileChoiceVM> Files { get; private set; }
        public string Summary { get { return summary; } set { SetValue(ref summary, value); } }
        public bool CanDownload { get { return canDownload; } set { SetValue(ref canDownload, value); } }

        public RelayCommand AllCommand { get; private set; }
        public RelayCommand NoneCommand { get; private set; }
        public RelayCommand DownloadCommand { get; private set; }

        /// <summary>The chosen files, or null if the window was closed without choosing.</summary>
        public HashSet<long> Chosen { get; private set; }

        public ChooseFilesViewModel(string title, IEnumerable<JDCrawledLink> links, Action close)
        {
            Title = title;
            Files = links.Select(l => new FileChoiceVM(l, UpdateSummary)).ToList();
            AllCommand = new RelayCommand(() => SetAll(true));
            NoneCommand = new RelayCommand(() => SetAll(false));
            DownloadCommand = new RelayCommand(() =>
            {
                Chosen = new HashSet<long>(Files.Where(f => f.IsWanted).Select(f => f.Uuid));
                close();
            });
            UpdateSummary();
        }

        private void SetAll(bool wanted)
        {
            foreach (var file in Files) { file.IsWanted = wanted; }
        }

        private void UpdateSummary()
        {
            var wanted = Files.Where(f => f.IsWanted).ToList();
            var bytes = wanted.Sum(f => f.Bytes);
            Summary = wanted.Count + " of " + Files.Count + " files" + (bytes > 0 ? "  ·  " + Fmt.Bytes(bytes) : "");
            CanDownload = wanted.Count > 0;
        }
    }
}
