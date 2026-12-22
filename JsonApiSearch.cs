using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace JDProgress
{
    /// <summary>
    /// One line of the user's API list: an address, then optional parts separated by " | ", such as
    /// https://example.com/search?q={query} | title=name | link=files.url | header=X-Api-Key: abc
    /// </summary>
    public class JsonApi
    {
        public string Address { get; private set; }
        /// <summary>Lists games without a search, or null if the API can't.</summary>
        public string BrowseAddress { get; private set; }
        public string[] ImagePaths { get; private set; }
        public string[] DescriptionPaths { get; private set; }
        public string[] VersionPaths { get; private set; }
        /// <summary>Replaced by the page number, counting from 1.</summary>
        public const string PagePlaceholder = "{page}";

        /// <summary>Where the list of results is, or null to look for it.</summary>
        public string ListPath { get; private set; }
        public string[] TitlePaths { get; private set; }
        public string[] LinkPaths { get; private set; }
        /// <summary>The names of the files behind the links, or null to look for them next to the links.</summary>
        public string FilePath { get; private set; }
        public List<KeyValuePair<string, string>> Headers { get; private set; }

        /// <summary>Whether there may be another page after this one.</summary>
        public bool HasPages(bool searching)
        {
            return ((searching ? Address : BrowseAddress) ?? "").Contains(PagePlaceholder);
        }

        private static bool IsAddress(string address)
        {
            return FeedSearch.IsWebAddress(address.Replace(FeedSearch.QueryPlaceholder, "x").Replace(PagePlaceholder, "1"));
        }

        public static JsonApi Parse(string line)
        {
            // Only a "|" with spaces around it separates, because some API keys contain one.
            var parts = Regex.Split((line ?? "").Trim(), @"\s+\|\s+");
            var api = new JsonApi
            {
                Address = parts[0],
                TitlePaths = new[] { "title", "name" },
                LinkPaths = new[] { "download_url", "link", "url" },
                ImagePaths = new[] { "image", "cover", "cover_url", "thumbnail" },
                DescriptionPaths = new[] { "description", "summary" },
                VersionPaths = new[] { "version" },
                Headers = new List<KeyValuePair<string, string>>()
            };
            // Messages leave the rest of the line out, since it may hold a key.
            if (!IsAddress(api.Address))
            {
                throw new FormatException("An API line must start with a web address.");
            }

            foreach (var part in parts.Skip(1))
            {
                var split = part.IndexOf('=');
                var name = split < 0 ? "" : part.Substring(0, split).Trim().ToLowerInvariant();
                var value = split < 0 ? "" : part.Substring(split + 1).Trim();
                var colon = value.IndexOf(':');
                if (name == "list" && value.Length > 0) { api.ListPath = value; }
                else if (name == "title" && value.Length > 0) { api.TitlePaths = new[] { value }; }
                else if (name == "link" && value.Length > 0) { api.LinkPaths = new[] { value }; }
                else if (name == "file" && value.Length > 0) { api.FilePath = value; }
                else if (name == "image" && value.Length > 0) { api.ImagePaths = new[] { value }; }
                else if (name == "description" && value.Length > 0) { api.DescriptionPaths = new[] { value }; }
                else if (name == "version" && value.Length > 0) { api.VersionPaths = new[] { value }; }
                else if (name == "browse" && IsAddress(value)) { api.BrowseAddress = value; }
                else if (name == "header" && colon > 0)
                {
                    api.Headers.Add(new KeyValuePair<string, string>(
                        value.Substring(0, colon).Trim(), value.Substring(colon + 1).Trim()));
                }
                else
                {
                    throw new FormatException("The API " + new Uri(api.Address).Host + " has a part that isn't " +
                                              "title=..., link=..., file=..., list=..., image=..., description=..., version=..., browse=a web address or header=Name: value.");
                }
            }
            // An address that doesn't ask for a name lists everything anyway.
            if (api.BrowseAddress == null && !api.Address.Contains(FeedSearch.QueryPlaceholder)) { api.BrowseAddress = api.Address; }
            return api;
        }
    }

    /// <summary>One page of an API's answer.</summary>
    public class ApiPage
    {
        /// <summary>The usable results; when searching, only those that match.</summary>
        public List<FeedItem> Items { get; set; }
        /// <summary>True if the API itself had nothing on this page, so there are no pages after it either.</summary>
        public bool IsPastEnd { get; set; }
    }

    /// <summary>Searches the user's own JSON APIs by title. No APIs are built in.</summary>
    public class JsonApiSearch
    {
        private const int MaxBytes = 10 * 1024 * 1024;

        private readonly HttpClient http;

        public JsonApiSearch()
        {
            http = new HttpClient(new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                // Following a redirect would hand the user's key to whatever site it leads to.
                AllowAutoRedirect = false
            });
            http.Timeout = TimeSpan.FromSeconds(15);
            http.MaxResponseContentBufferSize = MaxBytes;
        }

        /// <summary>The first page's matches.</summary>
        public async Task<List<FeedItem>> SearchAsync(JsonApi api, string query)
        {
            return (await SearchPageAsync(api, query, 1).ConfigureAwait(false)).Items;
        }

        public async Task<ApiPage> SearchPageAsync(JsonApi api, string query, int page)
        {
            var found = await SearchExactAsync(api, query, page).ConfigureAwait(false);
            // Some APIs care about capitals, so try "Tobu Girl" when "tobu girl" finds nothing.
            var capitalized = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(query);
            if (found.Items.Count > 0 || capitalized == query) { return found; }
            var retried = await SearchExactAsync(api, capitalized, page).ConfigureAwait(false);
            retried.IsPastEnd = retried.IsPastEnd && found.IsPastEnd;
            return retried;
        }

        private async Task<ApiPage> SearchExactAsync(JsonApi api, string query, int page)
        {
            var found = await GetAsync(api, api.Address.Replace(FeedSearch.QueryPlaceholder, Uri.EscapeDataString(query)), page)
                .ConfigureAwait(false);
            return new ApiPage
            {
                Items = found.Where(i => FeedSearch.Matches(i.Title, query)).ToList(),
                IsPastEnd = found.Count == 0
            };
        }

        /// <summary>Everything the API lists without a search, or null if it can't do that.</summary>
        public async Task<ApiPage> BrowsePageAsync(JsonApi api, int page)
        {
            if (api.BrowseAddress == null) { return null; }
            var found = await GetAsync(api, api.BrowseAddress.Replace(FeedSearch.QueryPlaceholder, ""), page).ConfigureAwait(false);
            return new ApiPage { Items = found, IsPastEnd = found.Count == 0 };
        }

        private async Task<List<FeedItem>> GetAsync(JsonApi api, string address, int page)
        {
            var url = new Uri(address.Replace(JsonApi.PagePlaceholder, page.ToString(CultureInfo.InvariantCulture)));
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", "JDProgress-Playnite");
                request.Headers.TryAddWithoutValidation("Accept", "application/json");
                foreach (var header in api.Headers)
                {
                    request.Headers.Remove(header.Key);
                    if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value))
                    {
                        throw new InvalidOperationException("the header " + header.Key + " can't be used");
                    }
                }
                using (var response = await http.SendAsync(request).ConfigureAwait(false))
                {
                    var status = (int)response.StatusCode;
                    if (status >= 300 && status < 400)
                    {
                        throw new InvalidOperationException("the API has moved to " + response.Headers.Location +
                                                            ". Use that address if you trust it");
                    }
                    if (status == 401 || status == 403)
                    {
                        throw new InvalidOperationException("the API refused access (" + status + "). Check the key");
                    }
                    response.EnsureSuccessStatusCode();
                    var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    return Parse(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'), api, url);
                }
            }
        }

        public static List<FeedItem> Parse(string json, JsonApi api, Uri url)
        {
            object root;
            try
            {
                root = new JavaScriptSerializer { MaxJsonLength = MaxBytes }.DeserializeObject(json);
            }
            catch (ArgumentException)
            {
                throw new InvalidOperationException("the answer isn't JSON");
            }

            if (api.ListPath != null)
            {
                return Items(Values(root, api.ListPath).OfType<Dictionary<string, object>>().ToList(), api, url);
            }

            // Take the first list whose entries have a title and a link, starting from the outermost.
            List<Dictionary<string, object>> other = null;
            var queue = new Queue<object>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                var fields = node as Dictionary<string, object>;
                var list = node as object[];
                if (list != null)
                {
                    var entries = list.OfType<Dictionary<string, object>>().ToList();
                    var items = Items(entries, api, url);
                    if (items.Count > 0) { return items; }
                    if (other == null && entries.Count > 0) { other = entries; }
                }
                foreach (var child in fields != null ? fields.Values : (IEnumerable<object>)list ?? new object[0])
                {
                    queue.Enqueue(child);
                }
            }

            if (other != null)
            {
                throw new InvalidOperationException("no result has both a title and a web link. Set title= and link= " +
                    "in the settings. Its fields: " + string.Join(", ", other[0].Keys.Take(15)));
            }
            return new List<FeedItem>();
        }

        private static List<FeedItem> Items(List<Dictionary<string, object>> entries, JsonApi api, Uri url)
        {
            var items = new List<FeedItem>();
            foreach (var entry in entries)
            {
                var title = Texts(entry, api.TitlePaths).FirstOrDefault();
                var files = Files(entry, api, url);
                var links = files.Select(f => f.Link).ToList();
                if (title == null || links.Count == 0) { continue; }

                items.Add(new FeedItem
                {
                    Title = WebUtility.HtmlDecode(title),
                    Link = links[0],
                    Kind = links.Count == 1 ? "Link" : links.Count + " links",
                    FindFiles = links.Count == 1 ? (Func<Task<List<string>>>)null : () => Task.FromResult(links),
                    Files = files,
                    Source = url.Host,
                    Image = FeedSearch.Absolute(TextsOrFill(entry, api.ImagePaths).FirstOrDefault(), url),
                    Description = PlainText(Texts(entry, api.DescriptionPaths).FirstOrDefault()),
                    Version = PlainText(Texts(entry, api.VersionPaths).FirstOrDefault())
                });
            }
            return items;
        }

        /// <summary>Takes out HTML, which many APIs have in their descriptions. Null if nothing is left.</summary>
        private static string PlainText(string text)
        {
            if (text == null) { return null; }
            text = Regex.Replace(text, @"<br\s*/?>|</p>|</li>", "\n", RegexOptions.IgnoreCase);
            text = WebUtility.HtmlDecode(Regex.Replace(text, @"</?[a-zA-Z][^<>]*>", ""));
            text = Regex.Replace(text.Replace("\r\n", "\n"), @"\n\s*\n\s*", "\n\n").Trim();
            return text.Length == 0 ? null : text;
        }

        private static List<FileLink> Files(object entry, JsonApi api, Uri url)
        {
            var links = TextsOrFill(entry, api.LinkPaths);
            var names = FileNames(entry, api);
            // With a name missing somewhere, there is no telling which file each name belongs to.
            if (names.Count != links.Count) { names = null; }
            return links
                .Select((l, i) => new { Link = FeedSearch.Absolute(l, url), Name = names == null ? null : names[i] })
                .Where(f => f.Link != null)
                .GroupBy(f => f.Link).Select(g => g.First())
                .Select(f => new FileLink { Link = f.Link, Name = f.Name ?? NameFromLink(f.Link) }).ToList();
        }

        private static List<string> FileNames(object entry, JsonApi api)
        {
            if (api.FilePath != null) { return Texts(entry, new[] { api.FilePath }); }
            // For "files.url", try "files.name". Without a dot that would be the game's own name.
            var path = api.LinkPaths[0];
            var dot = path.LastIndexOf('.');
            return dot < 0 || path.Contains("{") ? new List<string>() : Texts(entry, new[] { path.Substring(0, dot) + ".name" });
        }

        /// <summary>The end of the address, which is usually the file's name.</summary>
        private static string NameFromLink(string link)
        {
            var address = new Uri(link);
            var name = Uri.UnescapeDataString(address.AbsolutePath.TrimEnd('/').Split('/').Last());
            // "download.php" says nothing without the part that tells which file it is.
            if (address.Query.Length > 1) { name += Uri.UnescapeDataString(address.Query); }
            return name.Length > 0 ? name : address.Host;
        }

        private static List<string> TextsOrFill(object entry, string[] paths)
        {
            // Only a path that was set can be a pattern; the default field names have no braces.
            return paths[0].Contains("{") ? Fill(entry, paths[0]) : Texts(entry, paths);
        }

        /// <summary>
        /// Builds links from a pattern such as "/files/{id}/{files.name}". If the last field has several values,
        /// each gives a link; the others use their first value. Empty if the entry lacks one of the fields.
        /// </summary>
        private static List<string> Fill(object entry, string pattern)
        {
            var links = new List<string> { pattern };
            var fields = Regex.Matches(pattern, @"\{([^{}]+)\}").Cast<Match>().ToList();
            foreach (var field in fields)
            {
                // Escaped so that a "#" or "?" in a file name stays part of the name. Slashes may be folders.
                var values = Texts(entry, new[] { field.Groups[1].Value })
                    .Select(v => Uri.EscapeDataString(v).Replace("%2F", "/"))
                    .Take(field == fields.Last() ? int.MaxValue : 1).ToList();
                links = links.SelectMany(l => values.Select(v => l.Replace(field.Value, v))).ToList();
            }
            return links;
        }

        /// <summary>The text at the first of these paths that has any.</summary>
        private static List<string> Texts(object node, string[] paths)
        {
            return paths
                .Select(p => Values(node, p)
                    .Where(v => v != null && !(v is Dictionary<string, object>))
                    .Select(v => Convert.ToString(v, CultureInfo.InvariantCulture).Trim())
                    .Where(t => t.Length > 0).ToList())
                .FirstOrDefault(t => t.Count > 0) ?? new List<string>();
        }

        /// <summary>Follows a path such as "files.url". A list on the way means every entry in it.</summary>
        private static IEnumerable<object> Values(object node, string path)
        {
            var nodes = Flatten(node);
            foreach (var name in path.Split('.'))
            {
                nodes = nodes.OfType<Dictionary<string, object>>().Where(d => d.ContainsKey(name))
                    .SelectMany(d => Flatten(d[name]));
            }
            return nodes;
        }

        private static IEnumerable<object> Flatten(object node)
        {
            var list = node as object[];
            return list == null ? new[] { node } : list.SelectMany(Flatten);
        }
    }
}
