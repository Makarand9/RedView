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

        private class InflightDownload
        {
            public Task<StorageFile> Task;
            public CancellationTokenSource Cts;
            public int Waiters;
        }

        private readonly HttpClient _http;
        private readonly HttpClient _httpMedia;
        private string _bearerToken = "";
        private DateTime _tokenFetchedAt = DateTime.MinValue;
        private readonly SemaphoreSlim _tokenLock = new SemaphoreSlim(1, 1);
        private readonly object _dlLock = new object();
        private class CachedJsonEntry
        {
            public string RawJson;
            public DateTime FetchedUtc;
        }

        private readonly Dictionary<string, InflightDownload> _inflightDownloads = new Dictionary<string, InflightDownload>(StringComparer.OrdinalIgnoreCase);
        private readonly object _jsonCacheLock = new object();
        private readonly Dictionary<string, CachedJsonEntry> _jsonCache = new Dictionary<string, CachedJsonEntry>(StringComparer.OrdinalIgnoreCase);

        public string ApiBaseUrl { get; set; }
        public int CacheLimitMb { get; set; }
        public string ActiveCacheFileName { get; set; }

        public RedGifsApiService()
        {
            ApiBaseUrl = "https://api.redgifs.com/v2";
            CacheLimitMb = 60;

            HttpClientHandler handler = new HttpClientHandler();
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            _http = new HttpClient(handler);
            _http.Timeout = TimeSpan.FromSeconds(12);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", SharedUserAgent);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://www.redgifs.com/");
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Origin", "https://www.redgifs.com");

            HttpClientHandler mediaHandler = new HttpClientHandler();
            mediaHandler.AutomaticDecompression = DecompressionMethods.None;
            _httpMedia = new HttpClient(mediaHandler);
            _httpMedia.Timeout = TimeSpan.FromSeconds(25);
            _httpMedia.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", SharedUserAgent);
            _httpMedia.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "*/*");
            _httpMedia.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://www.redgifs.com/");
            _httpMedia.DefaultRequestHeaders.TryAddWithoutValidation("Origin", "https://www.redgifs.com");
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

        private Task<JsonObject> GetJsonAsync(string relativePath)
        {
            return GetJsonAsync(relativePath, CancellationToken.None);
        }

        private async Task<JsonObject> GetJsonAsync(string relativePath, CancellationToken ct)
        {
            string cacheKey = relativePath ?? "";
            lock (_jsonCacheLock)
            {
                CachedJsonEntry hit;
                if (_jsonCache.TryGetValue(cacheKey, out hit) && (DateTime.UtcNow - hit.FetchedUtc).TotalSeconds < 120)
                {
                    JsonObject cachedObj;
                    if (JsonObject.TryParse(hit.RawJson, out cachedObj))
                    {
                        return cachedObj;
                    }
                }
            }

            for (int attempt = 0; attempt < 2; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                string token = await EnsureTokenAsync(attempt > 0);
                ct.ThrowIfCancellationRequested();
                string url = relativePath.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? relativePath
                    : BaseUrl + relativePath;

                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using (HttpResponseMessage resp = await _http.SendAsync(req, ct))
                    {
                        if (resp.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                        {
                            continue;
                        }
                        string body = await resp.Content.ReadAsStringAsync();
                        if (!resp.IsSuccessStatusCode)
                        {
                            string detail = "";
                            JsonObject errRoot;
                            if (JsonObject.TryParse(body, out errRoot))
                            {
                                JsonObject errObj = JsonUtil.GetObject(errRoot, "error");
                                if (errObj != null)
                                {
                                    string code = JsonUtil.GetString(errObj, "code");
                                    string msg = JsonUtil.GetString(errObj, "message");
                                    detail = (!string.IsNullOrEmpty(code) ? code + ": " : "") + msg;
                                }
                            }
                            throw new Exception("API error " + (int)resp.StatusCode + (string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")"));
                        }
                        JsonObject root;
                        if (!JsonObject.TryParse(body, out root))
                        {
                            throw new Exception("Invalid JSON from API.");
                        }
                        lock (_jsonCacheLock)
                        {
                            if (_jsonCache.Count > 45) _jsonCache.Clear();
                            _jsonCache[cacheKey] = new CachedJsonEntry { RawJson = body, FetchedUtc = DateTime.UtcNow };
                        }
                        return root;
                    }
                }
            }
            throw new Exception("Authentication expired.");
        }

        private static int ClampPage(int page) { return page < 1 ? 1 : (page > 100 ? 100 : page); }
        private static int ClampCount(int count) { return count < 1 ? 1 : (count > 100 ? 100 : count); }

        public async Task<List<GifItem>> GetGlobalFeedAsync(string order, int page, int count = 30, CancellationToken ct = default(CancellationToken))
        {
            int p = ClampPage(page);
            int c = ClampCount(count);
            string ord = MapOrder(order);
            try
            {
                string path = "/gifs/search?order=" + Uri.EscapeDataString(ord) + "&type=g&count=" + c + "&page=" + p;
                JsonObject root = await GetJsonAsync(path, ct);
                return ParseGifList(root);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                if (ord != "trending" && ex.Message.IndexOf("400", StringComparison.Ordinal) >= 0)
                {
                    JsonObject root = await GetJsonAsync("/gifs/search?order=trending&type=g&count=" + c + "&page=" + p, ct);
                    return ParseGifList(root);
                }
                throw;
            }
        }


        public async Task<List<GifItem>> GetImagesFeedAsync(string order, int page, int count = 30, CancellationToken ct = default(CancellationToken))
        {
            int p = ClampPage(page);
            int c = ClampCount(count);
            string ord = MapOrder(order);
            if (p == 1 && ord == "trending")
            {
                try
                {
                    JsonObject tr = await GetJsonAsync("/explore/trending-images", ct);
                    List<GifItem> trList = ParseGifList(tr);
                    if (trList.Count > 0)
                    {
                        foreach (GifItem item in trList) item.IsImage = true;
                        return trList;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { }
            }
            string path = "/gifs/search?type=i&order=" + Uri.EscapeDataString(ord) + "&count=" + c + "&page=" + p;
            JsonObject root = await GetJsonAsync(path, ct);
            List<GifItem> items = ParseGifList(root);
            foreach (GifItem item in items) item.IsImage = true;
            return items;
        }

        public async Task<List<GifItem>> GetGalleryAsync(string galleryId, CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(galleryId)) return new List<GifItem>();
            JsonObject root = await GetJsonAsync("/gallery/" + Uri.EscapeDataString(galleryId.Trim()), ct);
            List<GifItem> items = ParseGifList(root);
            foreach (GifItem item in items) item.IsImage = true;
            return items;
        }

        public async Task<List<GifItem>> SearchGifsWithTypeAsync(string query, string order, string mediaType, int page, int count = 30, CancellationToken ct = default(CancellationToken))
        {
            string mt = string.IsNullOrWhiteSpace(mediaType) ? "g" : mediaType.Trim().ToLowerInvariant();
            if (mt == "g") return await SearchGifsAsync(query, order, page, count, ct);

            string clean = (query ?? "").Trim();
            while (clean.StartsWith("#")) clean = clean.Substring(1).Trim();
            LastResolvedTagQuery = clean;
            if (string.IsNullOrWhiteSpace(clean))
            {
                return mt == "i"
                    ? await GetImagesFeedAsync(order, page, count, ct)
                    : await GetGlobalFeedAsync(order, page, count, ct);
            }

            int p = ClampPage(page);
            int c = ClampCount(count);
            string ord = MapOrder(order);
            string normalizedTags = string.Join(",",
                clean.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                     .Select(t => t.Trim().TrimStart('#').Trim())
                     .Where(t => !string.IsNullOrWhiteSpace(t)));

            string typeParam = (mt == "i") ? "&type=i" : "";
            string path = "/gifs/search?order=" + Uri.EscapeDataString(ord) + typeParam +
                          "&count=" + c + "&page=" + p + "&tags=" + Uri.EscapeDataString(normalizedTags);
            JsonObject root = await GetJsonAsync(path, ct);
            List<GifItem> list = ParseGifList(root);
            if (mt == "i")
            {
                foreach (GifItem g in list) g.IsImage = true;
            }
            return list;
        }

        public async Task<List<GifItem>> GetCreatorMediaAsync(string userName, string order, string mediaType, int page, int count = 30)
        {
            int p = ClampPage(page);
            int c = ClampCount(count);
            string ord = MapCreatorOrder(order);
            string mt = string.IsNullOrWhiteSpace(mediaType) ? "g" : mediaType.Trim().ToLowerInvariant();
            try
            {
                string path = "/users/" + Uri.EscapeDataString((userName ?? "").Trim()) + "/search?order=" +
                              Uri.EscapeDataString(ord) + "&type=" + Uri.EscapeDataString(mt) + "&count=" + c + "&page=" + p;
                JsonObject root = await GetJsonAsync(path);
                List<GifItem> list = ParseGifList(root);
                if (mt == "i")
                {
                    foreach (GifItem g in list) g.IsImage = true;
                }
                return list;
            }
            catch (Exception ex)
            {
                if (ord != "new" && ex.Message.IndexOf("400", StringComparison.Ordinal) >= 0)
                {
                    string path = "/users/" + Uri.EscapeDataString((userName ?? "").Trim()) + "/search?order=new&type=" +
                                  Uri.EscapeDataString(mt) + "&count=" + c + "&page=" + p;
                    JsonObject root = await GetJsonAsync(path);
                    List<GifItem> list = ParseGifList(root);
                    if (mt == "i")
                    {
                        foreach (GifItem g in list) g.IsImage = true;
                    }
                    return list;
                }
                throw;
            }
        }

        public async Task<List<CollectionItem>> GetCreatorCollectionsAsync(string userName)
        {
            List<CollectionItem> list = new List<CollectionItem>();
            try
            {
                string path = "/users/" + Uri.EscapeDataString((userName ?? "").Trim()) + "/collections?count=40&page=1";
                JsonObject root = await GetJsonAsync(path);
                JsonArray arr = JsonUtil.GetArray(root, "collections") ?? JsonUtil.GetArray(root, "items");
                if (arr != null)
                {
                    for (int i = 0; i < arr.Count; i++)
                    {
                        if (arr[i].ValueType != JsonValueType.Object) continue;
                        JsonObject o = arr[i].GetObject();
                        CollectionItem col = new CollectionItem();
                        col.FolderId = JsonUtil.GetString(o, "folderId");
                        if (string.IsNullOrEmpty(col.FolderId)) col.FolderId = JsonUtil.GetString(o, "id");
                        col.FolderName = JsonUtil.GetString(o, "folderName");
                        if (string.IsNullOrEmpty(col.FolderName)) col.FolderName = JsonUtil.GetString(o, "name", "Collection");
                        col.GifsCount = (long)JsonUtil.GetDouble(o, "gifsCount", 0);
                        if (col.GifsCount == 0) col.GifsCount = (long)JsonUtil.GetDouble(o, "gifs", 0);
                        col.ThumbnailUrl = JsonUtil.GetString(o, "thumbnail");
                        if (string.IsNullOrEmpty(col.ThumbnailUrl)) col.ThumbnailUrl = JsonUtil.GetString(o, "cover");
                        col.UserName = userName ?? "";
                        if (!string.IsNullOrEmpty(col.FolderId)) list.Add(col);
                    }
                }
            }
            catch { }
            return list;
        }

        public async Task<List<GifItem>> GetCollectionGifsAsync(string userName, string folderId, int page = 1, int count = 30)
        {
            int p = ClampPage(page);
            int c = ClampCount(count);
            string path = "/users/" + Uri.EscapeDataString((userName ?? "").Trim()) + "/collections/" +
                          Uri.EscapeDataString((folderId ?? "").Trim()) + "/gifs?count=" + c + "&page=" + p;
            JsonObject root = await GetJsonAsync(path);
            return ParseGifList(root);
        }

        public async Task<List<NicheItem>> GetNichesSortedAsync(string nicheOrder, int page = 1, int count = 30)
        {
            string ord = string.IsNullOrWhiteSpace(nicheOrder) ? "subscribers" : nicheOrder.Trim().ToLowerInvariant();
            if (ord == "subscribers")
            {
                try
                {
                    return await GetNichesAsync(page, count);
                }
                catch { }
            }
            List<NicheItem> list = new List<NicheItem>();
            int p = ClampPage(page);
            int c = ClampCount(count);
            try
            {
                string path = "/niches/search?order=" + Uri.EscapeDataString(ord) + "&count=" + c + "&page=" + p;
                JsonObject root = await GetJsonAsync(path);
                JsonArray arr = JsonUtil.GetArray(root, "niches");
                if (arr != null)
                {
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
                }
            }
            catch { }
            if (list.Count == 0)
            {
                list = await GetNichesAsync(page, count);
                if (ord == "posts") list = list.OrderByDescending(x => x.GifsCount).ToList();
                else if (ord == "alphabetical_asc") list = list.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
            }
            return list;
        }

        public async Task<List<CreatorProfile>> GetCreatorsSortedAsync(string order, bool verifiedOnly, int page = 1, int count = 30)
        {
            List<CreatorProfile> list = new List<CreatorProfile>();
            string ord = string.IsNullOrWhiteSpace(order) ? "trending" : order.Trim().ToLowerInvariant();
            try
            {
                string path = "/creators/search/best?order=" + Uri.EscapeDataString(ord) + "&count=" + count + "&page=" + page +
                              (verifiedOnly ? "&verified=y" : "");
                JsonObject root = await GetJsonAsync(path);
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
                        if (!string.IsNullOrEmpty(p.UserName) && (!verifiedOnly || p.Verified)) list.Add(p);
                    }
                }
            }
            catch { }

            if (list.Count == 0)
            {
                list = await GetTrendingCreatorsAsync(page, count);
                if (verifiedOnly) list = list.Where(c => c.Verified).ToList();
                if (ord == "top" || ord == "views") list = list.OrderByDescending(c => c.Views).ToList();
            }
            return list;
        }

        public string LastResolvedTagQuery { get; private set; }

        public async Task<List<string>> GetTrendingTagsAsync(CancellationToken ct = default(CancellationToken))
        {
            List<string> tags = new List<string>();
            try
            {
                JsonObject root = await GetJsonAsync("/tags/trending", ct);
                JsonArray arr = JsonUtil.GetArray(root, "tags");
                if (arr != null)
                {
                    for (int i = 0; i < arr.Count; i++)
                    {
                        if (arr[i].ValueType == JsonValueType.String)
                        {
                            string t = arr[i].GetString();
                            if (!string.IsNullOrWhiteSpace(t)) tags.Add(t.Trim());
                        }
                        else if (arr[i].ValueType == JsonValueType.Object)
                        {
                            string t = JsonUtil.GetString(arr[i].GetObject(), "name");
                            if (!string.IsNullOrWhiteSpace(t)) tags.Add(t.Trim());
                        }
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
            return tags;
        }

        public async Task<List<string>> GetTagSuggestionsAsync(string query, CancellationToken ct = default(CancellationToken))
        {
            List<string> results = new List<string>();
            string clean = (query ?? "").Trim();
            while (clean.StartsWith("#")) clean = clean.Substring(1).Trim();
            if (clean.Length < 1) return results;

            try
            {
                JsonObject root = null;
                try
                {
                    root = await GetJsonAsync("/search/suggest?query=" + Uri.EscapeDataString(clean), ct);
                }
                catch (OperationCanceledException) { throw; }
                catch
                {
                    root = await GetJsonAsync("/tags/suggest?query=" + Uri.EscapeDataString(clean), ct);
                }
                JsonArray arr = JsonUtil.GetArray(root, "tags") ?? JsonUtil.GetArray(root, "suggestions");
                if (arr != null)
                {
                    for (int i = 0; i < arr.Count; i++)
                    {
                        if (arr[i].ValueType == JsonValueType.String)
                        {
                            string t = arr[i].GetString();
                            if (!string.IsNullOrWhiteSpace(t)) results.Add(t.Trim());
                        }
                        else if (arr[i].ValueType == JsonValueType.Object)
                        {
                            string t = JsonUtil.GetString(arr[i].GetObject(), "name");
                            if (!string.IsNullOrWhiteSpace(t)) results.Add(t.Trim());
                        }
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
            return results;
        }

        public async Task<List<GifItem>> SearchGifsAsync(string query, string order, int page, int count = 30, CancellationToken ct = default(CancellationToken))
        {
            string clean = (query ?? "").Trim();
            while (clean.StartsWith("#")) clean = clean.Substring(1).Trim();
            LastResolvedTagQuery = clean;
            if (string.IsNullOrWhiteSpace(clean)) return await GetGlobalFeedAsync(order, page, count, ct);

            int p = ClampPage(page);
            int c = ClampCount(count);
            string ord = MapOrder(order);

            // RedGIFs v2 /gifs/search filters by the 'tags' query parameter (comma-separated).
            // Passing 'search_text' alone is ignored by the server and returns the global home feed!
            string normalizedTags = string.Join(",",
                clean.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                     .Select(t => t.Trim().TrimStart('#').Trim())
                     .Where(t => !string.IsNullOrWhiteSpace(t)));

            if (string.IsNullOrWhiteSpace(normalizedTags)) return new List<GifItem>();

            List<GifItem> items = await QueryByTagsAsync(normalizedTags, ord, p, c, ct);
            if (items.Count > 0)
            {
                LastResolvedTagQuery = normalizedTags;
                return items;
            }

            // If direct tag returned 0 clips, resolve canonical tag via /v2/tags/suggest (just like redgifs.com search bar)
            if (clean.IndexOf(',') < 0)
            {
                List<string> suggestions = await GetTagSuggestionsAsync(clean, ct);
                if (suggestions.Count > 0)
                {
                    string bestTag = suggestions[0];
                    LastResolvedTagQuery = bestTag;
                    items = await QueryByTagsAsync(bestTag, ord, p, c, ct);
                    if (items.Count > 0) return items;
                }

                // Multi-word fallback: try comma-joining individual words as combined tags
                string[] words = clean.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length > 1)
                {
                    string multiTag = string.Join(",", words);
                    items = await QueryByTagsAsync(multiTag, ord, p, c, ct);
                    if (items.Count > 0)
                    {
                        LastResolvedTagQuery = multiTag;
                        return items;
                    }
                }
            }

            return new List<GifItem>();
        }

        private async Task<List<GifItem>> QueryByTagsAsync(string tagsParam, string ord, int page, int count, CancellationToken ct)
        {
            string encoded = Uri.EscapeDataString(tagsParam);
            try
            {
                string path = "/gifs/search?tags=" + encoded +
                              "&order=" + Uri.EscapeDataString(ord) + "&type=g&count=" + count + "&page=" + page;
                JsonObject root = await GetJsonAsync(path, ct);
                return ParseGifList(root);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                if (ex.Message.IndexOf("400", StringComparison.Ordinal) >= 0)
                {
                    if (ord != "trending")
                    {
                        try
                        {
                            string path = "/gifs/search?tags=" + encoded + "&order=trending&type=g&count=" + count + "&page=" + page;
                            JsonObject root = await GetJsonAsync(path, ct);
                            return ParseGifList(root);
                        }
                        catch { return new List<GifItem>(); }
                    }
                    return new List<GifItem>();
                }
                throw;
            }
        }

        public async Task<List<CreatorProfile>> SearchCreatorsAsync(string query, int page = 1, int count = 24, CancellationToken ct = default(CancellationToken))
        {
            List<CreatorProfile> list = new List<CreatorProfile>();
            string clean = (query ?? "").Trim().TrimStart('@').Trim();
            if (string.IsNullOrWhiteSpace(clean)) return list;
            try
            {
                string path = "/creators/search/best?search_text=" + Uri.EscapeDataString(clean) + "&order=trending&count=" + ClampCount(count) + "&page=" + ClampPage(page);
                JsonObject root = await GetJsonAsync(path, ct);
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
            catch (OperationCanceledException) { throw; }
            catch { }
            return list;
        }

        public async Task<List<NicheItem>> SearchNichesAsync(string query, int page = 1, int count = 24, CancellationToken ct = default(CancellationToken))
        {
            List<NicheItem> list = new List<NicheItem>();
            string clean = (query ?? "").Trim().TrimStart('#').Trim();
            if (string.IsNullOrWhiteSpace(clean)) return list;
            try
            {
                JsonObject root = await GetJsonAsync("/niches?search_text=" + Uri.EscapeDataString(clean) + "&count=" + ClampCount(count) + "&page=" + ClampPage(page), ct);
                JsonArray arr = JsonUtil.GetArray(root, "niches");
                if (arr != null)
                {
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
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
            return list;
        }

        public async Task<List<GifItem>> GetCreatorGifsAsync(string userName, string order, int page, int count = 30)
        {
            int p = ClampPage(page);
            int c = ClampCount(count);
            string ord = MapCreatorOrder(order);
            try
            {
                string path = "/users/" + Uri.EscapeDataString((userName ?? "").Trim()) + "/search?order=" +
                              Uri.EscapeDataString(ord) + "&count=" + c + "&page=" + p;
                JsonObject root = await GetJsonAsync(path);
                return ParseGifList(root);
            }
            catch (Exception ex)
            {
                if (ord != "new" && ex.Message.IndexOf("400", StringComparison.Ordinal) >= 0)
                {
                    string path = "/users/" + Uri.EscapeDataString((userName ?? "").Trim()) + "/search?order=new&count=" + c + "&page=" + p;
                    JsonObject root = await GetJsonAsync(path);
                    return ParseGifList(root);
                }
                throw;
            }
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
            int p = ClampPage(page);
            int c = ClampCount(count);
            JsonObject root;
            try
            {
                root = await GetJsonAsync("/niches?count=" + c + "&page=" + p);
            }
            catch (Exception ex)
            {
                if (ex.Message.IndexOf("400", StringComparison.Ordinal) >= 0)
                    root = await GetJsonAsync("/niches");
                else
                    throw;
            }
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

        private static string MapNicheOrder(string order)
        {
            if (string.IsNullOrWhiteSpace(order)) return "hot";
            string lower = order.Trim().ToLowerInvariant();
            if (lower == "trending") return "hot";
            if (lower == "top" || lower == "top7" || lower == "top28" || lower == "best") return "best";
            if (lower == "latest" || lower == "new") return "latest";
            if (lower == "oldest" || lower == "hot") return lower;
            return "hot";
        }

        public async Task<List<GifItem>> GetNicheGifsAsync(string nicheId, string order, int page, int count = 30)
        {
            int p = ClampPage(page);
            int c = ClampCount(count);
            string idEnc = Uri.EscapeDataString((nicheId ?? "").Trim());
            string primary = MapNicheOrder(order);
            string[] candidates = new string[] { primary, "hot", "latest", "best", "" };
            Exception lastEx = null;
            HashSet<string> tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string ord in candidates)
            {
                if (tried.Contains(ord)) continue;
                tried.Add(ord);
                try
                {
                    string path = string.IsNullOrEmpty(ord)
                        ? "/niches/" + idEnc + "/gifs?count=" + c + "&page=" + p
                        : "/niches/" + idEnc + "/gifs?order=" + Uri.EscapeDataString(ord) + "&count=" + c + "&page=" + p;
                    JsonObject root = await GetJsonAsync(path);
                    return ParseGifList(root);
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    if (ex.Message.IndexOf("400", StringComparison.Ordinal) < 0)
                        throw;
                }
            }
            throw lastEx ?? new Exception("Could not load niche clips.");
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

        public string GetQualityTag(string qualityPref)
        {
            if (string.Equals(qualityPref, "HD", StringComparison.OrdinalIgnoreCase)) return "hd";
            if (string.Equals(qualityPref, "SD", StringComparison.OrdinalIgnoreCase)) return "sd";
            return IsMeteredConnection() ? "sd" : "hd";
        }

        public string GetCacheFileName(string gifId, string qualityPref)
        {
            return SanitizeFileName(gifId) + "_" + GetQualityTag(qualityPref) + ".mp4";
        }

        public async Task DeleteCachedVideoAsync(string gifId, string qualityPref)
        {
            if (string.IsNullOrEmpty(gifId)) return;
            try
            {
                IStorageItem folderItem = await ApplicationData.Current.TemporaryFolder.TryGetItemAsync(CacheFolderName);
                if (folderItem is StorageFolder)
                {
                    StorageFolder folder = (StorageFolder)folderItem;
                    string safeId = GetCacheFileName(gifId, qualityPref);
                    IStorageItem fileItem = await folder.TryGetItemAsync(safeId);
                    if (fileItem is StorageFile)
                    {
                        await ((StorageFile)fileItem).DeleteAsync();
                    }
                }
            }
            catch
            {
            }
        }

        private async Task<bool> IsValidMp4FileAsync(StorageFile file)
        {
            try
            {
                var props = await file.GetBasicPropertiesAsync();
                if (props.Size < 4096) return false;
                byte[] header = new byte[16];
                using (Stream fs = await file.OpenStreamForReadAsync())
                {
                    int read = await fs.ReadAsync(header, 0, header.Length);
                    if (read < 12) return false;
                }
                // Check ISO BMFF 'ftyp' box signature at bytes 4..7 (or within first 16 bytes)
                for (int i = 0; i <= header.Length - 4; i++)
                {
                    if (header[i] == (byte)'f' && header[i + 1] == (byte)'t' && header[i + 2] == (byte)'y' && header[i + 3] == (byte)'p')
                        return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        public Task<StorageFile> DownloadVideoToCacheAsync(GifItem item, string qualityPref, CancellationToken ct)
        {
            return DownloadVideoToCacheAsync(item, qualityPref, ct, null);
        }

        public async Task<StorageFile> TryGetCachedVideoAsync(GifItem item, string qualityPref)
        {
            if (item == null || string.IsNullOrEmpty(item.Id)) return null;
            try
            {
                string safeId = GetCacheFileName(item.Id, qualityPref);
                StorageFolder cacheFolder = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync(
                    CacheFolderName, CreationCollisionOption.OpenIfExists);
                IStorageItem existing = await cacheFolder.TryGetItemAsync(safeId);
                if (existing is StorageFile)
                {
                    StorageFile cached = (StorageFile)existing;
                    if (await IsValidMp4FileAsync(cached)) return cached;
                }
            }
            catch { }
            return null;
        }

        public async Task<StorageFile> DownloadVideoToCacheAsync(GifItem item, string qualityPref, CancellationToken ct, Action<int> onProgress)
        {
            if (item == null || string.IsNullOrEmpty(item.Id)) return null;
            ct.ThrowIfCancellationRequested();

            string safeId = GetCacheFileName(item.Id, qualityPref);

            InflightDownload entry = null;
            bool isOwner = false;
            lock (_dlLock)
            {
                if (!_inflightDownloads.TryGetValue(safeId, out entry) || entry.Cts.IsCancellationRequested)
                {
                    CancellationTokenSource dlCts = new CancellationTokenSource();
                    entry = new InflightDownload
                    {
                        Cts = dlCts,
                        Waiters = 1,
                        Task = DownloadVideoInternalAsync(item, qualityPref, safeId, dlCts.Token, onProgress)
                    };
                    _inflightDownloads[safeId] = entry;
                    isOwner = true;
                }
                else
                {
                    entry.Waiters++;
                }
            }

            if (isOwner)
            {
                InflightDownload ownedEntry = entry;
                var cleanup = ownedEntry.Task.ContinueWith(t =>
                {
                    lock (_dlLock)
                    {
                        InflightDownload current;
                        if (_inflightDownloads.TryGetValue(safeId, out current) && ReferenceEquals(current, ownedEntry))
                        {
                            _inflightDownloads.Remove(safeId);
                        }
                    }
                    try { ownedEntry.Cts.Dispose(); } catch { }
                });
            }

            try
            {
                if (!ct.CanBeCanceled)
                {
                    return await entry.Task;
                }

                TaskCompletionSource<bool> cancelTcs = new TaskCompletionSource<bool>();
                using (ct.Register(() => cancelTcs.TrySetResult(true)))
                {
                    Task completed = await Task.WhenAny(entry.Task, cancelTcs.Task);
                    if (completed != entry.Task)
                    {
                        ct.ThrowIfCancellationRequested();
                    }
                    return await entry.Task;
                }
            }
            finally
            {
                // If caller cancelled or left and no other caller needs this file, abort the wire transfer immediately
                // so Windows 10 Mobile's 2-connection pool is freed instantly for the active clip!
                lock (_dlLock)
                {
                    entry.Waiters--;
                    if (entry.Waiters <= 0 && !entry.Task.IsCompleted)
                    {
                        try { entry.Cts.Cancel(); } catch { }
                        InflightDownload current;
                        if (_inflightDownloads.TryGetValue(safeId, out current) && ReferenceEquals(current, entry))
                        {
                            _inflightDownloads.Remove(safeId);
                        }
                    }
                }
            }
        }

        private async Task<StorageFile> DownloadVideoInternalAsync(GifItem item, string qualityPref, string safeId, CancellationToken ct, Action<int> onProgress)
        {
            ct.ThrowIfCancellationRequested();
            StorageFolder cacheFolder = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync(
                CacheFolderName, CreationCollisionOption.OpenIfExists);

            IStorageItem existing = await cacheFolder.TryGetItemAsync(safeId);
            if (existing is StorageFile)
            {
                StorageFile cached = (StorageFile)existing;
                if (await IsValidMp4FileAsync(cached))
                {
                    if (onProgress != null) onProgress(100);
                    return cached;
                }
                try { await cached.DeleteAsync(); } catch { }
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
                ct.ThrowIfCancellationRequested();
                string partName = safeId + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part";
                StorageFile partFile = null;
                try
                {
                    using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, videoUrl))
                    {
                        req.Headers.Accept.Clear();
                        req.Headers.Accept.ParseAdd("*/*");
                        req.Headers.TryAddWithoutValidation("Referer", "https://www.redgifs.com/");

                        using (HttpResponseMessage resp = await _httpMedia.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct))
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

                            string ctype = resp.Content.Headers.ContentType != null ? (resp.Content.Headers.ContentType.MediaType ?? "") : "";
                            if (ctype.IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                ctype.IndexOf("application/json", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                if (attempt == 0)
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
                                throw new Exception("Invalid video response (" + ctype + ")");
                            }

                            long? expectedLen = resp.Content.Headers.ContentLength;
                            partFile = await cacheFolder.CreateFileAsync(partName, CreationCollisionOption.ReplaceExisting);
                            long totalWritten = 0;
                            int lastReportedPct = -1;
                            using (Stream netStream = await resp.Content.ReadAsStreamAsync())
                            using (Stream fileStream = await partFile.OpenStreamForWriteAsync())
                            {
                                byte[] buffer = new byte[131072]; // 128 KB high-throughput buffer
                                int bytesRead;
                                while ((bytesRead = await netStream.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                                {
                                    ct.ThrowIfCancellationRequested();
                                    await fileStream.WriteAsync(buffer, 0, bytesRead, ct);
                                    totalWritten += bytesRead;
                                    if (onProgress != null && expectedLen.HasValue && expectedLen.Value > 0)
                                    {
                                        int pct = (int)((totalWritten * 100L) / expectedLen.Value);
                                        if (pct > 100) pct = 100;
                                        if (pct >= lastReportedPct + 8 || pct == 100)
                                        {
                                            lastReportedPct = pct;
                                            onProgress(pct);
                                        }
                                    }
                                }
                                await fileStream.FlushAsync();
                            }

                            if (expectedLen.HasValue && expectedLen.Value > 0 && totalWritten < expectedLen.Value)
                            {
                                try { await partFile.DeleteAsync(); } catch { }
                                partFile = null;
                                if (attempt == 0) continue;
                                throw new Exception("Incomplete video download");
                            }

                            if (!await IsValidMp4FileAsync(partFile))
                            {
                                try { await partFile.DeleteAsync(); } catch { }
                                partFile = null;
                                if (attempt == 0) continue;
                                throw new Exception("Corrupted video file");
                            }

                            await partFile.RenameAsync(safeId, NameCollisionOption.ReplaceExisting);
                            StorageFile finalFile = partFile;
                            partFile = null;

                            var trimTask = TrimCacheAsync(cacheFolder, safeId);
                            return finalFile;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    if (partFile != null)
                    {
                        try { await partFile.DeleteAsync(); } catch { }
                    }
                    throw;
                }
                catch
                {
                    if (partFile != null)
                    {
                        try { await partFile.DeleteAsync(); } catch { }
                    }
                    if (attempt == 1) throw;
                }
            }
            return null;
        }

        public async Task<long> GetVideoCacheSizeBytesAsync()
        {
            long total = 0;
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
                            total += (long)p.Size;
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return total;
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
                        if (!string.IsNullOrEmpty(ActiveCacheFileName) &&
                            string.Equals(f.Name, ActiveCacheFileName, StringComparison.OrdinalIgnoreCase))
                            continue;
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

        private async Task TrimCacheAsync(StorageFolder folder, string keepFileName)
        {
            try
            {
                long limitBytes = (long)Math.Max(20, CacheLimitMb) * 1024L * 1024L;
                IReadOnlyList<StorageFile> files = await folder.GetFilesAsync();
                List<Tuple<StorageFile, ulong, DateTimeOffset>> entries = new List<Tuple<StorageFile, ulong, DateTimeOffset>>();
                ulong total = 0;
                foreach (StorageFile f in files)
                {
                    // Clean up stale leftover .part files older than 2 minutes
                    if (f.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            var pp = await f.GetBasicPropertiesAsync();
                            if ((DateTimeOffset.UtcNow - pp.DateModified).TotalMinutes > 2)
                                await f.DeleteAsync();
                        }
                        catch { }
                        continue;
                    }
                    var p = await f.GetBasicPropertiesAsync();
                    total += p.Size;
                    entries.Add(Tuple.Create(f, p.Size, p.DateModified));
                }
                if ((long)total <= limitBytes) return;

                entries.Sort((a, b) => a.Item3.CompareTo(b.Item3));
                foreach (var entry in entries)
                {
                    if ((long)total <= (limitBytes * 3) / 4) break;
                    string fname = entry.Item1.Name;
                    if (string.Equals(fname, keepFileName, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrEmpty(ActiveCacheFileName) && string.Equals(fname, ActiveCacheFileName, StringComparison.OrdinalIgnoreCase)))
                        continue;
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
            if (lower == "top") return "best";
            if (lower == "new") return "latest";
            if (lower == "trending" || lower == "best" || lower == "latest" || lower == "top7" || lower == "top28")
                return lower;
            return "trending";
        }

        private static string MapCreatorOrder(string order)
        {
            if (string.IsNullOrWhiteSpace(order)) return "new";
            string lower = order.Trim().ToLowerInvariant();
            if (lower == "latest" || lower == "new") return "new";
            if (lower == "top" || lower == "top7" || lower == "top28" || lower == "best") return "top";
            if (lower == "trending") return "trending";
            return "new";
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
            g.GalleryId = JsonUtil.GetString(obj, "gallery");
            int typeNum = (int)JsonUtil.GetDouble(obj, "type", 1);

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
            bool hdIsImg = !string.IsNullOrEmpty(g.HdUrl) && (g.HdUrl.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || g.HdUrl.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) || g.HdUrl.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || g.HdUrl.EndsWith(".webp", StringComparison.OrdinalIgnoreCase));
            g.IsImage = (typeNum == 2) || hdIsImg || (!string.IsNullOrEmpty(g.GalleryId)) || (g.Duration <= 0.01 && string.IsNullOrEmpty(g.SdUrl) && !string.IsNullOrEmpty(g.BestThumbUrl));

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
