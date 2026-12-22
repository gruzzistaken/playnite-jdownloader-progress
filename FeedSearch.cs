using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace JDProgress
{
    /// <summary>A file's link, with a name to show for it.</summary>
    public class FileLink
    {
        public string Name { get; set; }
        public string Link { get; set; }
    }

    /// <summary>One search result: an entry of an RSS or Atom feed or a JSON API, or an Internet Archive item.</summary>
    public class FeedItem
    {
        public string Title { get; set; }
        public string Link { get; set; }
        /// <summary>What Link leads to, in words for the user.</summary>
        public string Kind { get; set; }
        /// <summary>Looks up the files to download when Link itself is only a page about them; otherwise null.</summary>
        public Func<Task<List<string>>> FindFiles { get; set; }
        /// <summary>The files to download, if they are known already; otherwise null. Only JSON APIs give them.</summary>
        public List<FileLink> Files { get; set; }
        public string Source { get; set; }
        /// <summary>A picture's web address, or null. Only JSON APIs give one.</summary>
        public string Image { get; set; }
        /// <summary>Plain text about the game, or null. Only JSON APIs give one.</summary>
        public string Description { get; set; }
        /// <summary>The game's version, or null. Only JSON APIs give one.</summary>
        public string Version { get; set; }
        public DateTimeOffset? Published { get; set; }
    }

    /// <summary>Searches the user's own RSS/Atom feeds by title. No feeds are built in.</summary>
    public class FeedSearch
    {
        /// <summary>Feeds with this in their address are asked for the game instead of just being read.</summary>
        public const string QueryPlaceholder = "{query}";

        private const long MaxFeedBytes = 10 * 1024 * 1024;

        private readonly HttpClient http;

        public FeedSearch()
        {
            http = new HttpClient(new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            });
            http.Timeout = TimeSpan.FromSeconds(15);
            http.MaxResponseContentBufferSize = MaxFeedBytes;
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; FeedReader/1.0)");
        }

        /// <summary>Splits the settings text into feed addresses, one per line.</summary>
        public static List<string> ParseFeedList(string text)
        {
            return (text ?? "").Split('\r', '\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .Distinct()
                .ToList();
        }

        public static bool IsWebAddress(string address)
        {
            Uri uri;
            return Uri.TryCreate(address, UriKind.Absolute, out uri) &&
                   (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }

        public async Task<List<FeedItem>> SearchAsync(string feedUrl, string query)
        {
            var url = feedUrl.Replace(QueryPlaceholder, Uri.EscapeDataString(query));
            var bytes = await http.GetByteArrayAsync(url).ConfigureAwait(false);
            return Parse(bytes, new Uri(url)).Where(i => Matches(i.Title, query)).ToList();
        }

        public static List<FeedItem> Parse(byte[] feed, Uri feedUri)
        {
            // Feeds are untrusted: never fetch or expand anything a DTD points to.
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            XDocument doc;
            using (var stream = new MemoryStream(feed))
            using (var reader = XmlReader.Create(stream, settings))
            {
                doc = XDocument.Load(reader);
            }

            // Compare local names only, so RSS 2.0, RSS 1.0 (RDF) and Atom all go through the same code.
            var channel = doc.Root.Name.LocalName == "feed" ? doc.Root : Child(doc.Root, "channel") ?? doc.Root;
            var source = Text(channel, "title");
            if (source.Length == 0) { source = feedUri.Host; }

            var items = new List<FeedItem>();
            foreach (var e in doc.Descendants().Where(x => x.Name.LocalName == "item" || x.Name.LocalName == "entry"))
            {
                var file = FindFile(e);
                var link = Absolute(file ?? FindPage(e), feedUri);
                if (link == null) { continue; }

                DateTimeOffset date;
                var dateText = new[] { "pubDate", "published", "updated", "date" }
                    .Select(n => Text(e, n)).FirstOrDefault(t => t.Length > 0);
                var hasDate = DateTimeOffset.TryParse(dateText, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out date);

                items.Add(new FeedItem
                {
                    Title = WebUtility.HtmlDecode(Text(e, "title")),
                    Link = link,
                    // An enclosure is a file the feed attached; anything else is a web page.
                    Kind = file != null ? "File" : "Web page",
                    Source = source,
                    Published = hasDate ? date : (DateTimeOffset?)null
                });
            }
            return items;
        }

        /// <summary>True when every word of the query is a word in the title, ignoring case, accents and punctuation.</summary>
        public static bool Matches(string title, string query)
        {
            var wanted = Words(query);
            if (wanted.Count == 0) { return false; }
            var have = new HashSet<string>(Words(title));
            return wanted.All(have.Contains);
        }

        internal static List<string> Words(string text, bool keepApostrophes = false)
        {
            var sb = new StringBuilder();
            foreach (var c in (text ?? "").Normalize(NormalizationForm.FormD))
            {
                // "Baldur's" and "Pokémon" should match "Baldurs" and "Pokemon".
                if (c == '\'' || c == '\u2019')
                {
                    if (keepApostrophes) { sb.Append('\''); }
                    continue;
                }
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) { continue; }
                sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
            }
            return Regex.Split(sb.ToString(), @"\s+").Where(w => w.Trim('\'').Length > 0).ToList();
        }

        private static XElement Child(XElement e, string name)
        {
            return e.Elements().FirstOrDefault(x => x.Name.LocalName == name);
        }

        private static string Text(XElement e, string name)
        {
            var child = Child(e, name);
            return child == null ? "" : child.Value.Trim();
        }

        private static string FindFile(XElement item)
        {
            foreach (var e in item.Elements())
            {
                var isEnclosure = e.Name.LocalName == "enclosure";
                var isAtomEnclosure = e.Name.LocalName == "link" && (string)e.Attribute("rel") == "enclosure";
                if (!isEnclosure && !isAtomEnclosure) { continue; }
                // Many blogs attach the post's picture as an enclosure.
                if (((string)e.Attribute("type") ?? "").StartsWith("image/", StringComparison.OrdinalIgnoreCase)) { continue; }

                var url = (string)e.Attribute(isEnclosure ? "url" : "href");
                if (!string.IsNullOrWhiteSpace(url)) { return url; }
            }
            return null;
        }

        private static string FindPage(XElement item)
        {
            foreach (var e in item.Elements().Where(x => x.Name.LocalName == "link"))
            {
                var href = (string)e.Attribute("href");
                if (href == null) { return e.Value.Trim(); } // RSS
                var rel = (string)e.Attribute("rel");
                if (rel == null || rel == "alternate") { return href; } // Atom
            }
            return null;
        }

        internal static string Absolute(string link, Uri feedUri)
        {
            Uri uri;
            if (string.IsNullOrWhiteSpace(link) || !Uri.TryCreate(feedUri, link.Trim(), out uri)) { return null; }
            return IsWebAddress(uri.AbsoluteUri) ? uri.AbsoluteUri : null;
        }
    }
}
