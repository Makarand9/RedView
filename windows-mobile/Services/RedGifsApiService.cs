using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using RedViewW10M.Models;
using Windows.Data.Json;
using Windows.Networking.Connectivity;
using Windows.Storage;

namespace RedViewW10M.Services
{
    public class RedGifsApiService
    {
        private const string SharedUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";
        private const string CacheFolderName = "rv_video_cache";

        private readonly HttpClient _http;
        private string _bearerToken = "";
        private DateTime _tokenFetchedAt = DateTime.MinValue;
        private readonly SemaphoreSlim _tokenLock = new SemaphoreSlim(1, 1);

        public string ApiBaseUrl { get; set; }
        public int CacheLimitMb { get; set; }

        public RedGifsApiService()
        {
            ApiBaseUrl = "https://api.redgifs.com/v2";
            CacheLimitMb = 60;

            HttpClientHandler handler = new HttpClientHandler();
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            _http = new HttpClient(handler);
            _http.Timeout = TimeSpan.FromSeconds(25);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", SharedUserAgent);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://www.redgifs.com/");
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Origin", "https://www.redgifs.com");
        }

        private string BaseUrl
        {
            get
            {
                string u = string.IsNullOrWhiteSpace(ApiBaseUrl) ? "https://api.redgifs.com/v2" : ApiBaseUrl.Trim();
                while (u.EndsWith("/")) u = u.Substring(0, u.Length - 1);
                return u;
            }
        }

        public async Task<string> EnsureTokenAsync(bool forceRefresh = false)
        {
            // RedGIFs temporary tokens expire ~10 mins; refresh every 8 mins proactively
            if (!forceRefresh && !string.IsNullOrEmpty(_bearerToken) &&
                (DateTime.UtcNow - _tokenFetchedAt).TotalMinutes < 8)
            {
                return _bearerToken;
            }

            await _tokenLock.WaitAsync();
            try
            {
                if (!forceRefresh && !string.IsNullOrEmpty(_bearerToken) &&
                    (DateTime.UtcNow - _tokenFetchedAt).TotalMinutes < 8)
                {
                    return _bearerToken;
                }

                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, BaseUrl + "/auth/temporary"))
                {
                    using (HttpResponseMessage resp = await _http.SendAsync(req))
                    {
                        string body = await resp.Content.ReadAsStringAsync();
                        if (!resp.IsSuccessStatusCode)
                        {
                            throw new Exception("Auth failed (" + (int)resp.StatusCode + ")");
                        }

                        JsonObject root;
                        if (JsonObject.TryParse(body, out root))
                        {
                            string tok = JsonUtil.GetString(root, "token");
                            if (!string.IsNullOrEmpty(tok))
                            {
                                _bearerToken = tok;
                                _tokenFetchedAt = DateTime.UtcNow;
                                return _bearerToken;
                            }
                        }
                        throw new Exception("No temporary token returned by API.");
                    }
                }
            }
            finally
            {
                _tokenLock.Release();
            }
        }

        private async Task<JsonObject> GetJsonAsync(string relativePath)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                string token = await EnsureTokenAsync(attempt > 0);
                string url = relativePath.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? relativePath
                    : BaseUrl + relativePath;

                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using (HttpResponseMessage resp = await _http.SendAsync(req))
                    {
                        if (resp.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                        {
                            continue;
                        }
                        string body = await resp.Content.ReadAsStringAsync();
                        if (!resp.IsSuccessStatusCode)
                        {
                            throw new Exception("API error " + (int)resp.StatusCode);
                        }
                        JsonObject root;
                        if (!JsonObject.TryParse(body, out root))
                        {
                            throw new Exception("Invalid JSON from API.");
                        }
                        return root;
                    }
                }
            }
            throw new Exception("Authentication expired.");
        }

        public async Task<List<GifItem>> GetGlobalFeedAsync(string order, int page, int count = 30)
        {
            string ord = MapOrder(order);
            string path = "/gifs/search?order=" + Uri.EscapeDataString(ord) + "&count=" + count + "&page=" + page;
            JsonObject root = await GetJsonAsync(path);
            return ParseGifList(root);
        }

        public async Task<List<GifItem>> SearchGifsAsync(string query, string order, int page, int count = 30)
        {
            string ord = MapOrder(order);
            string path = "/gifs/search?search_text=" + Uri.EscapeDataString(query ?? "") +
                          "&order=" + Uri.EscapeDataString(ord) + "&count=" + count + "&page=" + page;
            JsonObject root = await GetJsonAsync(path);
            return ParseGifList(root);
        }

        public async Task<List<GifItem>> GetCreatorGifsAsync(string userName, string order, int page, int count = 30)
        {
            string ord = string.Equals(order, "latest", StringComparison.OrdinalIgnoreCase) ? "new" : MapOrder(order);
            string path = "/users/" + Uri.EscapeDataString(userName ?? "") + "/search?order=" +
                          Uri.EscapeDataString(ord) + "&count=" + count + "&page=" + page;
            JsonObject root = await GetJsonAsync(path);
            return ParseGifList(root);
        }

        public async Task<CreatorProfile> GetCreatorProfileAsync(string userName)
        {
            CreatorProfile p = new CreatorProfile();
            p.UserName = userName ?? "";
            try
            {
                JsonObject root = await GetJsonAsync("/users/" + Uri.EscapeDataString(userName ?? ""));
                JsonObject userObj = JsonUtil.GetObject(root, "user") ?? root;
                p.UserName = JsonUtil.GetString(userObj, "username", userName);
                p.Name = JsonUtil.GetString(userObj, "name", p.UserName);
                p.Description = JsonUtil.GetString(userObj, "description", "");
                p.Followers = (long)JsonUtil.GetDouble(userObj, "followers", 0);
                p.GifsCount = (long)JsonUtil.GetDouble(userObj, "gifs", 0);
                p.Views = (long)JsonUtil.GetDouble(userObj, "views", 0);
                p.Verified = JsonUtil.GetBool(userObj, "verified", false);
                p.ProfileImageUrl = JsonUtil.GetString(userObj, "profileImageUrl", "");
            }
            catch
            {
            }
            return p;
        }

        public async Task<List<CreatorProfile>> GetTrendingCreatorsAsync(int page = 1, int count = 30)
        {
            List<CreatorProfile> list = new List<CreatorProfile>();
            try
            {
                JsonObject root = await GetJsonAsync("/creators/search/best?order=trending&count=" + count + "&page=" + page);
                JsonArray arr = JsonUtil.GetArray(root, "items") ?? JsonUtil.GetArray(root, "creators") ?? JsonUtil.GetArray(root, "users");
                if (arr != null)
                {
                    for (int i = 0; i < arr.Count; i++)
                    {
                        if (arr[i].ValueType != JsonValueType.Object) continue;
                        JsonObject o = arr[i].GetObject();
                        CreatorProfile p = new CreatorProfile();
                        p.UserName = JsonUtil.GetString(o, "username");
                        if (string.IsNullOrEmpty(p.UserName)) p.UserName = JsonUtil.GetString(o, "userName");
                        p.Name = JsonUtil.GetString(o, "name", p.UserName);
                        p.Description = JsonUtil.GetString(o, "description");
                        p.Followers = (long)JsonUtil.GetDouble(o, "followers", 0);
                        p.GifsCount = (long)JsonUtil.GetDouble(o, "gifs", 0);
                        p.Views = (long)JsonUtil.GetDouble(o, "views", 0);
                        p.Verified = JsonUtil.GetBool(o, "verified", false);
                        p.ProfileImageUrl = JsonUtil.GetString(o, "profileImageUrl");
                        if (!string.IsNullOrEmpty(p.UserName)) list.Add(p);
                    }
                }
            }
            catch
            {
            }

            // Guaranteed fallback: extract trending creators from the live trending feed
            if (list.Count == 0)
            {
                List<GifItem> feed = await GetGlobalFeedAsync("trending", page, 40);
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (GifItem g in feed)
                {
                    if (string.IsNullOrEmpty(g.UserName) || seen.Contains(g.UserName)) continue;
                    seen.Add(g.UserName);
                    list.Add(new CreatorProfile
                    {
                        UserName = g.UserName,
                        Name = g.UserName,
                        Views = g.Views,
                        Followers = g.Likes,
                        Verified = g.Verified,
                        ProfileImageUrl = !string.IsNullOrEmpty(g.AvatarUrl) ? g.AvatarUrl : g.BestThumbUrl
                    });
                }
            }
            return list;
        }

        public async Task<List<NicheItem>> GetNichesAsync(int page = 1, int count = 30)
        {
            List<NicheItem> list = new List<NicheItem>();
            JsonObject root = await GetJsonAsync("/niches?count=" + count + "&page=" + page);
            JsonArray arr = JsonUtil.GetArray(root, "niches");
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i].ValueType != JsonValueType.Object) continue;
                JsonObject o = arr[i].GetObject();
                NicheItem n = new NicheItem();
                n.Id = JsonUtil.GetString(o, "id");
                n.Name = JsonUtil.GetString(o, "name", n.Id);
                n.Description = JsonUtil.GetString(o, "description");
                n.Subscribers = (long)JsonUtil.GetDouble(o, "subscribers", 0);
                n.GifsCount = (long)JsonUtil.GetDouble(o, "gifs", 0);
                n.ThumbnailUrl = JsonUtil.GetString(o, "thumbnail");
                if (!string.IsNullOrEmpty(n.Id)) list.Add(n);
            }
            return list;
        }

        public async Task<List<GifItem>> GetNicheGifsAsync(string nicheId, string order, int page, int count = 30)
        {
            string ord = MapOrder(order);
            string path = "/niches/" + Uri.EscapeDataString(nicheId ?? "") + "/gifs?order=" +
                          Uri.EscapeDataString(ord) + "&count=" + count + "&page=" + page;
            JsonObject root = await GetJsonAsync(path);
            return ParseGifList(root);
        }

        public async Task<GifItem> GetGifByIdAsync(string gifId)
        {
            JsonObject root = await GetJsonAsync("/gifs/" + Uri.EscapeDataString(gifId ?? ""));
            JsonObject gifObj = JsonUtil.GetObject(root, "gif") ?? root;
            return ParseSingleGif(gifObj, null);
        }

        public async Task<List<GifItem>> GetSubscriptionsFeedAsync(List<string> creators, string order, int page)
        {
            List<GifItem> merged = new List<GifItem>();
            if (creators == null || creators.Count == 0) return merged;

            int perCreator = creators.Count <= 3 ? 12 : 6;
            int maxCreators = Math.Min(creators.Count, 8);
            List<Task<List<GifItem>>> tasks = new List<Task<List<GifItem>>>();
            for (int i = 0; i < maxCreators; i++)
            {
                string c = creators[i];
                tasks.Add(SafeGetCreatorGifsAsync(c, order, page, perCreator));
            }
            List<GifItem>[] results = await Task.WhenAll(tasks);
            foreach (List<GifItem> batch in results)
            {
                if (batch != null) merged.AddRange(batch);
            }
            return merged.OrderByDescending(g => g.CreateDate).ToList();
        }

        private async Task<List<GifItem>> SafeGetCreatorGifsAsync(string userName, string order, int page, int count)
        {
            try
            {
                return await GetCreatorGifsAsync(userName, order, page, count);
            }
            catch
            {
                return new List<GifItem>();
            }
        }

        public string ResolveVideoUrl(GifItem item, string qualityPref)
        {
            if (item == null) return "";
            bool preferHd = false;
            if (string.Equals(qualityPref, "HD", StringComparison.OrdinalIgnoreCase))
            {
                preferHd = true;
            }
            else if (string.Equals(qualityPref, "Auto", StringComparison.OrdinalIgnoreCase))
            {
                preferHd = !IsMeteredConnection();
            }

            if (preferHd)
            {
                if (!string.IsNullOrEmpty(item.HdUrl)) return item.HdUrl;
                return item.SdUrl ?? "";
            }
            else
            {
                if (!string.IsNullOrEmpty(item.SdUrl)) return item.SdUrl;
                return item.HdUrl ?? "";
            }
        }

        public async Task<StorageFile> DownloadVideoToCacheAsync(GifItem item, string qualityPref, CancellationToken ct)
        {
            if (item == null || string.IsNullOrEmpty(item.Id)) return null;

            string qTag = string.Equals(qualityPref, "HD", StringComparison.OrdinalIgnoreCase)
                ? "hd"
                : (string.Equals(qualityPref, "SD", StringComparison.OrdinalIgnoreCase) ? "sd" : (IsMeteredConnection() ? "sd" : "hd"));

            StorageFolder cacheFolder = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync(
                CacheFolderName, CreationCollisionOption.OpenIfExists);

            string safeId = SanitizeFileName(item.Id) + "_" + qTag + ".mp4";
            IStorageItem existing = await cacheFolder.TryGetItemAsync(safeId);
            if (existing is StorageFile)
            {
                StorageFile cached = (StorageFile)existing;
                var props = await cached.GetBasicPropertiesAsync();
                if (props.Size > 4096) return cached;
            }

            string videoUrl = ResolveVideoUrl(item, qualityPref);
            if (string.IsNullOrEmpty(videoUrl))
            {
                GifItem refreshed = await GetGifByIdAsync(item.Id);
                if (refreshed != null)
                {
                    item.SdUrl = refreshed.SdUrl;
                    item.HdUrl = refreshed.HdUrl;
                    videoUrl = ResolveVideoUrl(item, qualityPref);
                }
            }
            if (string.IsNullOrEmpty(videoUrl)) return null;

            for (int attempt = 0; attempt < 2; attempt++)
            {
                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, videoUrl))
                {
                    using (HttpResponseMessage resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        if ((resp.StatusCode == HttpStatusCode.Forbidden || resp.StatusCode == HttpStatusCode.Gone || resp.StatusCode == HttpStatusCode.Unauthorized) && attempt == 0)
                        {
                            GifItem refreshed = await GetGifByIdAsync(item.Id);
                            if (refreshed != null)
                            {
                                item.SdUrl = refreshed.SdUrl;
                                item.HdUrl = refreshed.HdUrl;
                                videoUrl = ResolveVideoUrl(item, qualityPref);
                                if (!string.IsNullOrEmpty(videoUrl)) continue;
                            }
                        }

                        if (!resp.IsSuccessStatusCode)
                            throw new Exception("Video load failed (" + (int)resp.StatusCode + ")");

                        StorageFile target = await cacheFolder.CreateFileAsync(safeId, CreationCollisionOption.ReplaceExisting);
                        using (Stream netStream = await resp.Content.ReadAsStreamAsync())
                        using (Stream fileStream = await target.OpenStreamForWriteAsync())
                        {
                            await netStream.CopyToAsync(fileStream, 32768, ct);
                            await fileStream.FlushAsync(ct);
                        }

                        var trimTask = TrimCacheAsync(cacheFolder);
                        return target;
                    }
                }
            }
            return null;
        }

        public async Task<long> ClearVideoCacheAsync()
        {
            long freed = 0;
            try
            {
                IStorageItem item = await ApplicationData.Current.TemporaryFolder.TryGetItemAsync(CacheFolderName);
                if (item is StorageFolder)
                {
                    StorageFolder folder = (StorageFolder)item;
                    IReadOnlyList<StorageFile> files = await folder.GetFilesAsync();
                    foreach (StorageFile f in files)
                    {
                        try
                        {
                            var p = await f.GetBasicPropertiesAsync();
                            freed += (long)p.Size;
                            await f.DeleteAsync();
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }
            return freed;
        }

        private async Task TrimCacheAsync(StorageFolder folder)
        {
            try
            {
                long limitBytes = (long)Math.Max(20, CacheLimitMb) * 1024L * 1024L;
                IReadOnlyList<StorageFile> files = await folder.GetFilesAsync();
                List<Tuple<StorageFile, ulong, DateTimeOffset>> entries = new List<Tuple<StorageFile, ulong, DateTimeOffset>>();
                ulong total = 0;
                foreach (StorageFile f in files)
                {
                    var p = await f.GetBasicPropertiesAsync();
                    total += p.Size;
                    entries.Add(Tuple.Create(f, p.Size, p.DateModified));
                }
                if ((long)total <= limitBytes) return;

                entries.Sort((a, b) => a.Item3.CompareTo(b.Item3));
                foreach (var entry in entries)
                {
                    if ((long)total <= (limitBytes * 3) / 4) break;
                    try
                    {
                        await entry.Item1.DeleteAsync();
                        total = total > entry.Item2 ? total - entry.Item2 : 0;
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        }

        private static bool IsMeteredConnection()
        {
            try
            {
                ConnectionProfile profile = NetworkInformation.GetInternetConnectionProfile();
                if (profile == null) return false;
                ConnectionCost cost = profile.GetConnectionCost();
                if (cost == null) return false;
                return cost.NetworkCostType == NetworkCostType.Fixed ||
                       cost.NetworkCostType == NetworkCostType.Variable ||
                       cost.Roaming;
            }
            catch
            {
                return false;
            }
        }

        private static string MapOrder(string order)
        {
            if (string.IsNullOrWhiteSpace(order)) return "trending";
            string lower = order.Trim().ToLowerInvariant();
            if (lower == "trending" || lower == "latest" || lower == "new" || lower == "top7" || lower == "top28" || lower == "best")
                return lower;
            return "trending";
        }

        private static string SanitizeFileName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "clip";
            char[] chars = id.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '_' && chars[i] != '-')
                    chars[i] = '_';
            }
            return new string(chars);
        }

        private static List<GifItem> ParseGifList(JsonObject root)
        {
            List<GifItem> result = new List<GifItem>();
            if (root == null) return result;

            Dictionary<string, string> avatarMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            JsonObject usersObj = JsonUtil.GetObject(root, "users");
            if (usersObj != null)
            {
                foreach (var kv in usersObj)
                {
                    if (kv.Value.ValueType == JsonValueType.Object)
                    {
                        JsonObject uo = kv.Value.GetObject();
                        string av = JsonUtil.GetString(uo, "profileImageUrl");
                        if (!string.IsNullOrEmpty(av)) avatarMap[kv.Key] = av;
                    }
                }
            }

            JsonArray gifs = JsonUtil.GetArray(root, "gifs");
            if (gifs == null) return result;

            for (int i = 0; i < gifs.Count; i++)
            {
                if (gifs[i].ValueType != JsonValueType.Object) continue;
                GifItem item = ParseSingleGif(gifs[i].GetObject(), avatarMap);
                if (item != null && !string.IsNullOrEmpty(item.Id))
                    result.Add(item);
            }
            return result;
        }

        private static GifItem ParseSingleGif(JsonObject obj, Dictionary<string, string> avatarMap)
        {
            if (obj == null) return null;
            GifItem g = new GifItem();
            g.Id = JsonUtil.GetString(obj, "id");
            g.UserName = JsonUtil.GetString(obj, "userName");
            g.Description = JsonUtil.GetString(obj, "description");
            g.Duration = JsonUtil.GetDouble(obj, "duration", 0);
            g.Width = (int)JsonUtil.GetDouble(obj, "width", 720);
            g.Height = (int)JsonUtil.GetDouble(obj, "height", 1280);
            g.Likes = (long)JsonUtil.GetDouble(obj, "likes", 0);
            g.Views = (long)JsonUtil.GetDouble(obj, "views", 0);
            g.HasAudio = JsonUtil.GetBool(obj, "hasAudio", false);
            g.Verified = JsonUtil.GetBool(obj, "verified", false);
            g.CreateDate = (long)JsonUtil.GetDouble(obj, "createDate", 0);

            JsonObject urls = JsonUtil.GetObject(obj, "urls");
            if (urls != null)
            {
                g.SdUrl = JsonUtil.GetString(urls, "sd");
                g.HdUrl = JsonUtil.GetString(urls, "hd");
                g.PosterUrl = JsonUtil.GetString(urls, "poster");
                g.ThumbnailUrl = JsonUtil.GetString(urls, "thumbnail");
                if (string.IsNullOrEmpty(g.PosterUrl))
                    g.PosterUrl = JsonUtil.GetString(urls, "vthumbnail");
            }

            JsonArray tags = JsonUtil.GetArray(obj, "tags");
            if (tags != null)
            {
                for (int i = 0; i < tags.Count; i++)
                {
                    if (tags[i].ValueType == JsonValueType.String)
                        g.Tags.Add(tags[i].GetString());
                }
            }

            if (avatarMap != null && !string.IsNullOrEmpty(g.UserName) && avatarMap.ContainsKey(g.UserName))
            {
                g.AvatarUrl = avatarMap[g.UserName];
            }

            return g;
        }
    }
}
