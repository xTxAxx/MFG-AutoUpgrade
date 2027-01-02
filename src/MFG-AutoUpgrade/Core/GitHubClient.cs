using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace MFG.AutoUpgrade.Core
{
    public class GitHubException : Exception
    {
        public int StatusCode { get; private set; }
        public bool IsRateLimit { get; private set; }
        public bool IsNetwork { get; private set; }
        public string ProxyMode { get; private set; }

        public GitHubException(string message, int statusCode, bool rateLimit, bool network, string proxyMode)
            : base(message)
        {
            StatusCode = statusCode;
            IsRateLimit = rateLimit;
            IsNetwork = network;
            ProxyMode = proxyMode;
        }

        public string Key
        {
            get
            {
                if (IsRateLimit) return "error.github.rateLimit";
                if (IsNetwork) return "error.github.network";
                return "error.github.http";
            }
        }
    }

    public class DownloadProgress
    {
        public string AssetName = "";
        public long BytesReceived;
        public long? TotalBytes;
    }

    public class DownloadedAsset
    {
        public string FilePath = "";
        public string Sha256 = "";
    }

    public class GitHubClient : IDisposable
    {
        readonly HttpClient _httpCheck;
        readonly HttpClient _httpDownload;
        readonly string _proxyMode;
        readonly string _userAgent;
        public const int MaxAttempts = 3;
        // Only the newest page is fetched; the anonymous API quota is 60 requests/hour per IP.
        public const int ReleasesPerPage = 30;
        static readonly TimeSpan DefaultRateLimitCooldown = TimeSpan.FromMinutes(10);
        DateTime _rateLimitUntilUtc = DateTime.MinValue;

        public GitHubClient(string proxyMode, string manualProxy, string userAgent)
            : this(proxyMode, manualProxy, "all", userAgent)
        {
        }

        public GitHubClient(string proxyMode, string manualProxy, string proxyScope, string userAgent)
        {
            _proxyMode = string.IsNullOrEmpty(proxyMode) ? "direct" : proxyMode;
            _userAgent = string.IsNullOrEmpty(userAgent) ? "MFG-AutoUpgrade" : userAgent;
            var checkMode = EffectiveProxyMode(_proxyMode, proxyScope, false);
            var downloadMode = EffectiveProxyMode(_proxyMode, proxyScope, true);
            _httpCheck = new HttpClient(CreateHandler(checkMode, manualProxy), true);
            _httpCheck.Timeout = TimeSpan.FromSeconds(100);
            _httpDownload = new HttpClient(CreateHandler(downloadMode, manualProxy), true);
            _httpDownload.Timeout = TimeSpan.FromSeconds(100);
        }

        public GitHubClient(HttpMessageHandler handler, string proxyMode, string userAgent)
        {
            _proxyMode = string.IsNullOrEmpty(proxyMode) ? "direct" : proxyMode;
            _userAgent = string.IsNullOrEmpty(userAgent) ? "MFG-AutoUpgrade" : userAgent;
            _httpCheck = new HttpClient(handler ?? new HttpClientHandler(), true);
            _httpCheck.Timeout = TimeSpan.FromSeconds(100);
            _httpDownload = _httpCheck;
        }

        public static string EffectiveProxyMode(string proxyMode, string proxyScope, bool forDownload)
        {
            var mode = string.IsNullOrEmpty(proxyMode) ? "direct" : proxyMode;
            if (mode == "direct") return "direct";
            var scope = SettingsStore.NormalizeProxyScope(proxyScope);
            if (scope == "check") return forDownload ? "direct" : mode;
            if (scope == "download") return forDownload ? mode : "direct";
            return mode;
        }

        public static HttpClientHandler CreateHandler(string proxyMode, string manualProxy)
        {
            var handler = new HttpClientHandler();
            if (proxyMode == "manual")
            {
                handler.UseProxy = true;
                handler.Proxy = new WebProxy(new Uri((manualProxy ?? SettingsStore.DefaultManualProxy).Trim()));
            }
            else if (proxyMode == "system")
            {
                handler.UseProxy = true;
                handler.Proxy = null;
            }
            else
            {
                handler.UseProxy = false;
            }
            try { handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; } catch { }
            return handler;
        }

        public async Task<List<ReleaseInfo>> FetchReleasesAsync(string owner, string repo, CancellationToken ct)
        {
            // Single request: newest page only (no pagination) to stay well inside the anonymous rate limit.
            var all = new List<ReleaseInfo>();
            var url = "https://api.github.com/repos/" + owner + "/" + repo + "/releases?per_page=" + ReleasesPerPage + "&page=1";
            var text = await GetStringAsync(url, "application/vnd.github+json", ct).ConfigureAwait(false);
            object parsed;
            try { parsed = Json.Parse(text); }
            catch (Exception ex) { throw new GitHubException("Invalid JSON response: " + ex.Message, 200, false, false, _proxyMode); }
            var arr = Json.AsArray(parsed);
            if (arr == null) throw new GitHubException("Unexpected response from GitHub API", 200, false, false, _proxyMode);
            foreach (var item in arr)
            {
                var rel = ReleaseCache.FromGitHubObject(Json.AsObject(item));
                if (rel != null) all.Add(rel);
            }
            all.Sort(ComponentCatalog.CompareNewestFirst);
            return all;
        }

        async Task<string> GetStringAsync(string url, string accept, CancellationToken ct)
        {
            using (var response = await SendAsync(_httpCheck, delegate
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
                return request;
            }, HttpCompletionOption.ResponseContentRead, true, ct).ConfigureAwait(false))
            {
                return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }

        async Task<HttpResponseMessage> SendAsync(HttpClient http, Func<HttpRequestMessage> requestFactory, HttpCompletionOption option, bool apiRequest, CancellationToken ct)
        {
            Exception last = null;
            for (int attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                // After a rate-limit rejection, skip further API calls until the reset time instead of hitting the wall again.
                if (apiRequest && DateTime.UtcNow < _rateLimitUntilUtc)
                {
                    throw new GitHubException("HTTP 403 rate limit; retry after " + _rateLimitUntilUtc.ToLocalTime().ToString("HH:mm"), 403, true, false, _proxyMode);
                }
                HttpResponseMessage response = null;
                try
                {
                    var request = requestFactory();
                    request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
                    response = await http.SendAsync(request, option, ct).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode) return response;
                    var code = (int)response.StatusCode;
                    var reason = response.ReasonPhrase ?? "";
                    if (code == 403 || code == 429)
                    {
                        if (apiRequest) _rateLimitUntilUtc = ComputeRateLimitUntil(response);
                        response.Dispose();
                        throw new GitHubException("HTTP " + code + " " + reason, code, true, false, _proxyMode);
                    }
                    response.Dispose();
                    if (code >= 500 && attempt < MaxAttempts)
                    {
                        await Task.Delay(500 * attempt, ct).ConfigureAwait(false);
                        continue;
                    }
                    throw new GitHubException("HTTP " + code + " " + reason, code, false, false, _proxyMode);
                }
                catch (GitHubException)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) throw;
                    if (response != null) { try { response.Dispose(); } catch { } }
                    last = new TimeoutException("Request timed out");
                    if (attempt >= MaxAttempts) break;
                    await Task.Delay(500 * attempt, ct).ConfigureAwait(false);
                }
                catch (HttpRequestException ex)
                {
                    if (response != null) { try { response.Dispose(); } catch { } }
                    last = ex;
                    if (attempt >= MaxAttempts) break;
                    await Task.Delay(500 * attempt, ct).ConfigureAwait(false);
                }
            }
            var detail = last != null ? last.Message : "network error";
            throw new GitHubException(detail, 0, false, true, _proxyMode);
        }

        static DateTime ComputeRateLimitUntil(HttpResponseMessage response)
        {
            try
            {
                IEnumerable<string> values;
                if (response.Headers.TryGetValues("x-ratelimit-reset", out values))
                {
                    foreach (var raw in values)
                    {
                        long seconds;
                        if (long.TryParse((raw ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds) && seconds > 0)
                        {
                            var until = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
                            if (until > DateTime.UtcNow) return until;
                        }
                    }
                }
            }
            catch { }
            return DateTime.UtcNow.Add(DefaultRateLimitCooldown);
        }

        public async Task<DownloadedAsset> EnsureAssetAsync(string owner, string repo, string tag, ReleaseAsset asset, string downloadCacheDir, IProgress<DownloadProgress> progress, CancellationToken ct)
        {
            if (asset == null) throw new ArgumentNullException("asset");
            if (!FileSystemUtil.IsSafeFileName(asset.Name)) throw new IOException("Unsafe asset name: " + asset.Name);
            var expectedSha = asset.Sha256Hex;
            var tagSegment = FileSystemUtil.SanitizeSegment(tag);
            var dir = Path.Combine(Path.Combine(Path.Combine(downloadCacheDir, owner), repo), tagSegment);
            var cachePath = Path.Combine(dir, asset.Name);

            if (File.Exists(cachePath))
            {
                var info = new FileInfo(cachePath);
                if (asset.Size <= 0 || info.Length == asset.Size)
                {
                    var existingSha = FileSystemUtil.Sha256File(cachePath);
                    if (expectedSha.Length == 0 || string.Equals(existingSha, expectedSha, StringComparison.OrdinalIgnoreCase))
                    {
                        return new DownloadedAsset { FilePath = cachePath, Sha256 = existingSha };
                    }
                }
            }

            Directory.CreateDirectory(dir);
            var temp = cachePath + ".part-" + Guid.NewGuid().ToString("N");
            var url = !string.IsNullOrEmpty(asset.BrowserDownloadUrl) ? asset.BrowserDownloadUrl : asset.ApiUrl;
            if (string.IsNullOrEmpty(url)) throw new IOException("Asset has no download URL: " + asset.Name);
            try
            {
                await DownloadToFileAsync(url, temp, asset.Name, progress, ct).ConfigureAwait(false);
                if (asset.Size > 0)
                {
                    var length = new FileInfo(temp).Length;
                    if (length != asset.Size)
                        throw new IOException("Size mismatch for " + asset.Name + ": expected " + asset.Size + ", got " + length);
                }
                var sha = FileSystemUtil.Sha256File(temp);
                if (expectedSha.Length > 0 && !string.Equals(sha, expectedSha, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("SHA-256 mismatch for " + asset.Name);
                FileSystemUtil.AtomicReplace(temp, cachePath);
                return new DownloadedAsset { FilePath = cachePath, Sha256 = sha };
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        async Task DownloadToFileAsync(string url, string destinationPath, string assetName, IProgress<DownloadProgress> progress, CancellationToken ct)
        {
            using (var response = await SendAsync(_httpDownload, delegate
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
                return request;
            }, HttpCompletionOption.ResponseHeadersRead, false, ct).ConfigureAwait(false))
            using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var file = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var total = response.Content.Headers.ContentLength;
                var buffer = new byte[81920];
                long received = 0;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                    if (read <= 0) break;
                    await file.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
                    received += read;
                    if (progress != null)
                    {
                        progress.Report(new DownloadProgress { AssetName = assetName, BytesReceived = received, TotalBytes = total });
                    }
                }
                await file.FlushAsync(ct).ConfigureAwait(false);
            }
        }

        public void Dispose()
        {
            try { _httpCheck.Dispose(); } catch { }
            if (!ReferenceEquals(_httpCheck, _httpDownload))
            {
                try { _httpDownload.Dispose(); } catch { }
            }
        }
    }
}
