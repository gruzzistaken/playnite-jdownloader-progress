using Playnite.SDK.Data;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace JDProgress
{
    public class JDPackage
    {
        public long uuid { get; set; }
        public string name { get; set; }
        public long bytesLoaded { get; set; }
        public long bytesTotal { get; set; }
        public long speed { get; set; }
        public long eta { get; set; }
        public bool finished { get; set; }
        public bool running { get; set; }
        public bool enabled { get; set; }
        public int childCount { get; set; }
        public string status { get; set; }
        public string saveTo { get; set; }
    }

    public class JDLink
    {
        public long uuid { get; set; }
        public string name { get; set; }
        public long bytesLoaded { get; set; }
        public long bytesTotal { get; set; }
        public long speed { get; set; }
        public long eta { get; set; }
        public bool finished { get; set; }
        public bool running { get; set; }
        public bool enabled { get; set; }
        public bool skipped { get; set; }
        public string status { get; set; }
        public string host { get; set; }
    }

    /// <summary>A link in the LinkGrabber, before it is moved to the download list.</summary>
    public class JDCrawledLink
    {
        public long uuid { get; set; }
        public string name { get; set; }
        public string availability { get; set; }
    }

    public class JDJob
    {
        public long id { get; set; }
    }

    /// <summary>JDownloader has the links, but they couldn't be started. The message is written for the user.</summary>
    public class LinksNotStartedException : Exception
    {
        public LinksNotStartedException(Exception inner)
            : base("JDownloader has the links, but stopped answering before they were started. Start them in JDownloader itself.", inner)
        {
        }
    }

    public class Envelope<T>
    {
        public T data { get; set; }
    }

    /// <summary>
    /// Talks to JDownloader's local "Deprecated API" (Advanced Settings -> RemoteAPI: Deprecated API).
    /// Unlike the my.jdownloader.org route, the local API needs no login or request signing.
    /// </summary>
    public class JDClient
    {
        private const int MaxFailedChecks = 5;

        private readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        private readonly Func<string> baseUrl;
        private long rid = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // Whether complex object params are sent as JSON strings (the my.jdownloader style) or as raw objects.
        // Booleans, numbers, strings and arrays are always sent raw. The client tries one style and falls
        // back to the other automatically, then remembers what worked.
        private bool paramsAsStrings = true;

        public JDClient(Func<string> baseUrl)
        {
            this.baseUrl = baseUrl;
        }

        // ---- reading ----------------------------------------------------------------

        public Task<List<JDPackage>> QueryPackagesAsync()
        {
            return CallAsync<List<JDPackage>>("/downloadsV2/queryPackages", new
            {
                bytesLoaded = true,
                bytesTotal = true,
                childCount = true,
                enabled = true,
                eta = true,
                finished = true,
                running = true,
                saveTo = true,
                speed = true,
                status = true,
                maxResults = -1,
                startAt = 0
            });
        }

        public Task<List<JDLink>> QueryLinksAsync(long packageId)
        {
            return CallAsync<List<JDLink>>("/downloadsV2/queryLinks", new
            {
                packageUUIDs = new[] { packageId },
                bytesLoaded = true,
                bytesTotal = true,
                enabled = true,
                eta = true,
                finished = true,
                host = true,
                running = true,
                skipped = true,
                speed = true,
                status = true,
                maxResults = -1,
                startAt = 0
            });
        }

        public Task<string> GetStateAsync() { return CallAsync<string>("/downloadcontroller/getCurrentState"); }
        public Task<long> GetSpeedAsync() { return CallAsync<long>("/downloadcontroller/getSpeedInBps"); }

        // ---- global controls ----------------------------------------------------------

        public Task StartAsync() { return CommandAsync("/downloadcontroller/start"); }
        public Task StopAsync() { return CommandAsync("/downloadcontroller/stop"); }
        public Task PauseAsync(bool value) { return CommandAsync("/downloadcontroller/pause", value); }

        // ---- package controls ---------------------------------------------------------

        /// <summary>Disabling a package is how JDownloader "pauses" it; enabling resumes it.</summary>
        public Task SetPackageEnabledAsync(long packageId, bool enabled)
        {
            return CommandAsync("/downloadsV2/setEnabled", enabled, new long[0], new[] { packageId });
        }

        public Task ForceStartPackageAsync(long packageId)
        {
            return CommandAsync("/downloadcontroller/forceDownload", new long[0], new[] { packageId });
        }

        /// <summary>Removes the package from JDownloader's list (it does not delete files).</summary>
        public Task RemovePackageAsync(long packageId)
        {
            return CommandAsync("/downloadsV2/removeLinks", new long[0], new[] { packageId });
        }

        // ---- adding links -------------------------------------------------------------

        /// <summary>
        /// Adds links to the LinkGrabber without starting them, grouped in one package if a name is given, and returns the
        /// job id that identifies them.
        /// </summary>
        public async Task<long> AddLinksAsJobAsync(string links, string packageName)
        {
            var job = await CallAsync<JDJob>("/linkgrabberv2/addLinks", new
            {
                assignJobID = true,
                autostart = false,
                links = links,
                packageName = packageName,
                // Some sites' links come with a package name of their own, which would win otherwise.
                overwritePackagizerRules = packageName != null
            }).ConfigureAwait(false);
            if (job == null) { throw new InvalidOperationException("JDownloader didn't confirm the links."); }
            return job.id;
        }

        /// <summary>
        /// Waits until JDownloader has checked a job's links, then moves the usable ones to the download list
        /// and starts downloading. Returns how many were started. This is done here because JDownloader's own
        /// autostart option was seen leaving links in the LinkGrabber.
        /// </summary>
        /// <exception cref="LinksNotStartedException">JDownloader stopped answering.</exception>
        public async Task<int> StartJobAsync(long jobId, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            var usable = new List<long>();
            var lastCount = -1;
            var failures = 0;
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(2000).ConfigureAwait(false);
                List<JDCrawledLink> found;
                bool collecting;
                try
                {
                    found = await CallAsync<List<JDCrawledLink>>("/linkgrabberv2/queryLinks", new
                    {
                        jobUUIDs = new[] { jobId },
                        availability = true,
                        maxResults = -1,
                        startAt = 0
                    }).ConfigureAwait(false) ?? new List<JDCrawledLink>();
                    collecting = await CallAsync<bool>("/linkgrabberv2/isCollecting").ConfigureAwait(false);
                    failures = 0;
                }
                catch (Exception ex)
                {
                    // JDownloader can be slow while it checks links, so one missed answer is no reason to give up.
                    if (++failures >= MaxFailedChecks) { throw new LinksNotStartedException(ex); }
                    continue;
                }

                usable = found.Where(l => l.availability != "OFFLINE").Select(l => l.uuid).ToList();
                // Links can keep arriving, so wait for two equal counts with the crawler idle.
                if (!collecting && found.Count == lastCount) { break; }
                lastCount = found.Count;
            }
            if (usable.Count == 0) { return 0; }

            try
            {
                await CommandAsync("/linkgrabberv2/moveToDownloadlist", usable, new long[0]).ConfigureAwait(false);
                await StartAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                throw new LinksNotStartedException(ex);
            }
            return usable.Count;
        }

        // ---- plumbing -----------------------------------------------------------------

        private async Task<T> CallAsync<T>(string path, params object[] args)
        {
            var text = await SendAsync(path, args).ConfigureAwait(false);

            // The API may answer {"data": ...} or a bare value. Wrap bare values so everything parses
            // through Envelope<T> (FromJson<T> only accepts reference types, and we need long/bool too).
            var trimmed = text.TrimStart();
            if (!(trimmed.StartsWith("{") && trimmed.Contains("\"data\"")))
            {
                text = "{\"data\":" + text + "}";
            }
            return Serialization.FromJson<Envelope<T>>(text).data;
        }

        /// <summary>For calls where only success matters (some return nothing at all).</summary>
        private async Task CommandAsync(string path, params object[] args)
        {
            await SendAsync(path, args).ConfigureAwait(false);
        }

        private async Task<string> SendAsync(string path, object[] args)
        {
            try
            {
                return await PostAsync(path, args, paramsAsStrings).ConfigureAwait(false);
            }
            catch (HttpRequestException) when (HasComplexArg(args))
            {
                // Try the other param encoding once.
                var text = await PostAsync(path, args, !paramsAsStrings).ConfigureAwait(false);
                paramsAsStrings = !paramsAsStrings;
                return text;
            }
        }

        private static bool IsComplex(object a)
        {
            return a != null && !(a is bool) && !(a is string) && !(a is IEnumerable) && !a.GetType().IsPrimitive;
        }

        private static bool HasComplexArg(object[] args)
        {
            foreach (var a in args)
            {
                if (IsComplex(a)) { return true; }
            }
            return false;
        }

        private async Task<string> PostAsync(string path, object[] args, bool asStrings)
        {
            var ps = new List<object>();
            foreach (var a in args)
            {
                ps.Add(asStrings && IsComplex(a) ? (object)Serialization.ToJson(a) : a);
            }

            var body = Serialization.ToJson(new { @params = ps, rid = ++rid, apiVer = 1 });
            using (var content = new StringContent(body, Encoding.UTF8, "application/json"))
            using (var resp = await http.PostAsync(baseUrl() + path, content).ConfigureAwait(false))
            {
                var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    throw new HttpRequestException((int)resp.StatusCode + " " + resp.ReasonPhrase + ": " + text);
                }
                return text;
            }
        }
    }
}
