using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace JDProgress
{
    public class GitHubAsset
    {
        public string name { get; set; }
        public string browser_download_url { get; set; }
    }

    public class GitHubRelease
    {
        public string tag_name { get; set; }
        public bool draft { get; set; }
        public List<GitHubAsset> assets { get; set; }
    }

    public class AvailableUpdate
    {
        public Version Version { get; set; }
        public string PackageUrl { get; set; }
    }

    /// <summary>Looks for newer versions on this extension's GitHub releases page.</summary>
    public class UpdateChecker
    {
        private const string Repo = "gruzzistaken/playnite-jdownloader-progress";
        // The releases are pre-releases, which GitHub's "latest release" address leaves out.
        private const string ReleasesUrl = "https://api.github.com/repos/" + Repo + "/releases?per_page=30";
        private const string PackagePrefix = "https://github.com/" + Repo + "/releases/download/";

        private readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        public UpdateChecker()
        {
            // GitHub refuses requests without a User-Agent.
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "JDProgress-Playnite");
        }

        /// <summary>The version in the extension.yaml next to this dll, or null if it can't be read.</summary>
        public static Version InstalledVersion()
        {
            var folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            var manifest = File.ReadAllText(Path.Combine(folder, "extension.yaml"));
            var match = Regex.Match(manifest, @"^Version:\s*(\S+)", RegexOptions.Multiline);
            return match.Success ? ParseVersion(match.Groups[1].Value) : null;
        }

        /// <summary>Returns the newest release if it is newer than the installed version, otherwise null.</summary>
        public async Task<AvailableUpdate> FindAsync(Version installed)
        {
            var json = await http.GetStringAsync(ReleasesUrl).ConfigureAwait(false);
            return FindNewer(Serialization.FromJson<List<GitHubRelease>>(json), installed);
        }

        public static AvailableUpdate FindNewer(IEnumerable<GitHubRelease> releases, Version installed)
        {
            return releases
                .Where(r => !r.draft)
                .Select(r => new AvailableUpdate
                {
                    Version = ParseVersion(r.tag_name),
                    PackageUrl = (r.assets ?? new List<GitHubAsset>())
                        .Where(a => a.name.EndsWith(".pext", StringComparison.OrdinalIgnoreCase))
                        .Select(a => a.browser_download_url)
                        .FirstOrDefault(u => u.StartsWith(PackagePrefix, StringComparison.OrdinalIgnoreCase))
                })
                .Where(u => u.Version != null && u.PackageUrl != null && u.Version > installed)
                .OrderByDescending(u => u.Version)
                .FirstOrDefault();
        }

        /// <summary>Downloads the update's .pext file and returns where it was saved.</summary>
        public async Task<string> DownloadAsync(AvailableUpdate update)
        {
            var bytes = await http.GetByteArrayAsync(update.PackageUrl).ConfigureAwait(false);
            var path = Path.Combine(Path.GetTempPath(), "JDProgress-" + update.Version + ".pext");
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private static Version ParseVersion(string text)
        {
            Version version;
            return Version.TryParse((text ?? "").TrimStart('v', 'V'), out version) ? version : null;
        }
    }
}
