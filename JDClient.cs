using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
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
        private readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        private readonly Func<string> baseUrl;
        private long rid = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // Whether object params are sent as JSON strings (the my.jdownloader style) or as raw objects.
        // The client tries one and falls back to the other automatically, then remembers what worked.
        private bool paramsAsStrings = true;

        public JDClient(Func<string> baseUrl)
        {
            this.baseUrl = baseUrl;
        }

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
                speed = true,
                status = true,
                maxResults = -1,
                startAt = 0
            });
        }

        public Task<string> GetStateAsync() { return CallAsync<string>("/downloadcontroller/getCurrentState"); }
        public Task<long> GetSpeedAsync() { return CallAsync<long>("/downloadcontroller/getSpeedInBps"); }
        public Task StartAsync() { return CallAsync<bool>("/downloadcontroller/start"); }
        public Task StopAsync() { return CallAsync<bool>("/downloadcontroller/stop"); }
        public Task PauseAsync(bool value) { return CallAsync<bool>("/downloadcontroller/pause", value); }

        private async Task<T> CallAsync<T>(string path, params object[] args)
        {
            string text;
            try
            {
                text = await PostAsync(path, args, paramsAsStrings).ConfigureAwait(false);
            }
            catch (HttpRequestException) when (HasObjectArg(args))
            {
                // Try the other param encoding once.
                text = await PostAsync(path, args, !paramsAsStrings).ConfigureAwait(false);
                paramsAsStrings = !paramsAsStrings;
            }

            // The API may answer {"data": ...} or a bare value. Wrap bare values so everything parses
            // through Envelope<T> (FromJson<T> only accepts reference types, and we need long/bool too).
            var trimmed = text.TrimStart();
            if (!(trimmed.StartsWith("{") && trimmed.Contains("\"data\"")))
            {
                text = "{\"data\":" + text + "}";
            }
            return Serialization.FromJson<Envelope<T>>(text).data;
        }

        private static bool HasObjectArg(object[] args)
        {
            foreach (var a in args)
            {
                if (!(a is bool)) { return true; }
            }
            return false;
        }

        private async Task<string> PostAsync(string path, object[] args, bool asStrings)
        {
            var ps = new List<object>();
            foreach (var a in args)
            {
                ps.Add(asStrings && !(a is bool) ? (object)Serialization.ToJson(a) : a);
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
