using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace JDProgress
{
    /// <summary>
    /// Searches the Internet Archive for games that were released to be shared: demos, shareware and freeware.
    /// </summary>
    public class ArchiveSearch
    {
        private const string Site = "https://archive.org";

        // The Archive also holds uploads of full commercial games, and licence fields are filled in by whoever
        // uploaded the item, so neither a plain search nor a licence filter is safe. These collections are curated.
        // "Classic PC Games" is only mostly demos and shareware, so there the title has to say so as well.
        private const string FreeToShare =
            "((collection:classicpcgames AND title:(demo OR shareware OR freeware OR trial))" +
            " OR collection:(softwarelibrary_msdos_shareware OR softwarelibrary_win3_shareware))" +
            " AND mediatype:software AND NOT title:(patch OR trainer OR crack OR cracks OR keygen)";

        // An item also holds screenshots and the Archive's own bookkeeping.
        private static readonly HashSet<string> NotGameFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".gif", ".webp", ".xml", ".sqlite", ".torrent"
        };

        private readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        public ArchiveSearch()
        {
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "JDProgress-Playnite");
        }

        public async Task<List<FeedItem>> SearchAsync(string query)
        {
            // The Archive only finds "Baldur's" with its apostrophe.
            var words = FeedSearch.Words(query, keepApostrophes: true);
            if (words.Count == 0) { return new List<FeedItem>(); }

            var url = Site + "/advancedsearch.php?output=json&rows=100&fl[]=identifier&fl[]=title&fl[]=year" +
                      "&sort[]=" + Uri.EscapeDataString("downloads desc") +
                      "&q=" + Uri.EscapeDataString(FreeToShare + " AND title:(" + string.Join(" AND ", words) + ")");
            var json = await http.GetStringAsync(url).ConfigureAwait(false);
            var result = Serialization.FromJson<ArchiveResult>(json);
            if (result.response == null) { throw new InvalidOperationException("the Internet Archive didn't answer the search"); }

            return result.response.docs
                .Where(d => d.title != null && FeedSearch.Matches(d.title.ToString(), query))
                .Select(d => new FeedItem
                {
                    Title = d.title.ToString(),
                    Link = Site + "/details/" + Uri.EscapeDataString(d.identifier),
                    Source = "Internet Archive",
                    Kind = d.year == null ? "Demo or shareware" : "Demo or shareware, " + d.year,
                    FindFiles = () => FindFilesAsync(d.identifier)
                })
                .ToList();
        }

        /// <summary>The game's own files. JDownloader would otherwise fetch every screenshot of the item too.</summary>
        private async Task<List<string>> FindFilesAsync(string identifier)
        {
            var id = Uri.EscapeDataString(identifier);
            var json = await http.GetStringAsync(Site + "/metadata/" + id + "/files").ConfigureAwait(false);
            var files = Serialization.FromJson<ArchiveFiles>(json).result ?? new List<ArchiveFile>();
            return files
                .Where(f => f.source == "original" && f.format != "Metadata" &&
                            !NotGameFiles.Contains(Path.GetExtension(f.name.Split('/').Last())))
                .Select(f => Site + "/download/" + id + "/" +
                             string.Join("/", f.name.Split('/').Select(Uri.EscapeDataString)))
                .ToList();
        }

        private class ArchiveResult { public ArchiveResponse response { get; set; } }
        private class ArchiveResponse { public List<ArchiveDoc> docs { get; set; } }

        private class ArchiveDoc
        {
            public string identifier { get; set; }
            // The Archive sometimes answers with a list or a number here.
            public object title { get; set; }
            public object year { get; set; }
        }

        private class ArchiveFiles { public List<ArchiveFile> result { get; set; } }

        private class ArchiveFile
        {
            public string name { get; set; }
            public string source { get; set; }
            public string format { get; set; }
        }
    }
}
