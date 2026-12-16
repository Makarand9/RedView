using System;
using System.Collections.Generic;
using Windows.Data.Json;

namespace RedViewW10M.Models
{
    public class GifItem
    {
        public string Id { get; set; }
        public string UserName { get; set; }
        public string Description { get; set; }
        public double Duration { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public long Likes { get; set; }
        public long Views { get; set; }
        public bool HasAudio { get; set; }
        public bool Verified { get; set; }
        public long CreateDate { get; set; }
        public List<string> Tags { get; set; }
        public string SdUrl { get; set; }
        public string HdUrl { get; set; }
        public string PosterUrl { get; set; }
        public string ThumbnailUrl { get; set; }
        public string AvatarUrl { get; set; }
        public bool IsImage { get; set; }
        public string GalleryId { get; set; }

        public GifItem()
        {
            Id = "";
            UserName = "";
            Description = "";
            Width = 720;
            Height = 1280;
            Tags = new List<string>();
            SdUrl = "";
            HdUrl = "";
            PosterUrl = "";
            ThumbnailUrl = "";
            AvatarUrl = "";
            IsImage = false;
            GalleryId = "";
        }

        public string WebUrl
        {
            get { return "https://www.redgifs.com/watch/" + Id; }
        }

        public string BestThumbUrl
        {
            get
            {
                if (!string.IsNullOrEmpty(PosterUrl)) return PosterUrl;
                if (!string.IsNullOrEmpty(ThumbnailUrl)) return ThumbnailUrl;
                return "";
            }
        }

        public string GridThumbUrl
        {
            get
            {
                if (!string.IsNullOrEmpty(ThumbnailUrl)) return ThumbnailUrl;
                if (!string.IsNullOrEmpty(PosterUrl)) return PosterUrl;
                return "";
            }
        }

        public double AspectRatio
        {
            get
            {
                if (Width > 0 && Height > 0)
                {
                    double r = (double)Width / (double)Height;
                    if (r < 0.45) r = 0.45;
                    if (r > 2.2) r = 2.2;
                    return r;
                }
                return 0.75;
            }
        }

        public string DurationText
        {
            get
            {
                int sec = (int)Math.Round(Duration);
                if (sec <= 0) return "0:00";
                int m = sec / 60;
                int s = sec % 60;
                return m.ToString() + ":" + s.ToString("D2");
            }
        }

        public static string FormatCount(long n)
        {
            if (n >= 1000000) return (n / 1000000.0).ToString("0.0") + "M";
            if (n >= 1000) return (n / 1000.0).ToString("0.0") + "K";
            return n.ToString();
        }

        public JsonObject ToJson()
        {
            JsonObject obj = new JsonObject();
            obj.SetNamedValue("id", JsonValue.CreateStringValue(Id ?? ""));
            obj.SetNamedValue("userName", JsonValue.CreateStringValue(UserName ?? ""));
            obj.SetNamedValue("description", JsonValue.CreateStringValue(Description ?? ""));
            obj.SetNamedValue("duration", JsonValue.CreateNumberValue(Duration));
            obj.SetNamedValue("width", JsonValue.CreateNumberValue(Width));
            obj.SetNamedValue("height", JsonValue.CreateNumberValue(Height));
            obj.SetNamedValue("likes", JsonValue.CreateNumberValue(Likes));
            obj.SetNamedValue("views", JsonValue.CreateNumberValue(Views));
            obj.SetNamedValue("hasAudio", JsonValue.CreateBooleanValue(HasAudio));
            obj.SetNamedValue("verified", JsonValue.CreateBooleanValue(Verified));
            obj.SetNamedValue("createDate", JsonValue.CreateNumberValue(CreateDate));
            obj.SetNamedValue("sdUrl", JsonValue.CreateStringValue(SdUrl ?? ""));
            obj.SetNamedValue("hdUrl", JsonValue.CreateStringValue(HdUrl ?? ""));
            obj.SetNamedValue("posterUrl", JsonValue.CreateStringValue(PosterUrl ?? ""));
            obj.SetNamedValue("thumbnailUrl", JsonValue.CreateStringValue(ThumbnailUrl ?? ""));
            obj.SetNamedValue("avatarUrl", JsonValue.CreateStringValue(AvatarUrl ?? ""));
            obj.SetNamedValue("isImage", JsonValue.CreateBooleanValue(IsImage));
            obj.SetNamedValue("galleryId", JsonValue.CreateStringValue(GalleryId ?? ""));

            JsonArray tagsArr = new JsonArray();
            if (Tags != null)
            {
                foreach (string t in Tags)
                {
                    if (!string.IsNullOrEmpty(t))
                        tagsArr.Add(JsonValue.CreateStringValue(t));
                }
            }
            obj.SetNamedValue("tags", tagsArr);
            return obj;
        }

        public static GifItem FromLocalJson(JsonObject obj)
        {
            GifItem g = new GifItem();
            if (obj == null) return g;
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
            g.SdUrl = JsonUtil.GetString(obj, "sdUrl");
            g.HdUrl = JsonUtil.GetString(obj, "hdUrl");
            g.PosterUrl = JsonUtil.GetString(obj, "posterUrl");
            g.ThumbnailUrl = JsonUtil.GetString(obj, "thumbnailUrl");
            g.AvatarUrl = JsonUtil.GetString(obj, "avatarUrl");
            g.IsImage = JsonUtil.GetBool(obj, "isImage", false);
            g.GalleryId = JsonUtil.GetString(obj, "galleryId");

            if (obj.ContainsKey("tags") && obj["tags"].ValueType == JsonValueType.Array)
            {
                JsonArray arr = obj["tags"].GetArray();
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i].ValueType == JsonValueType.String)
                        g.Tags.Add(arr[i].GetString());
                }
            }
            return g;
        }
    }

    public class NicheItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public long Subscribers { get; set; }
        public long GifsCount { get; set; }
        public string ThumbnailUrl { get; set; }

        public NicheItem()
        {
            Id = "";
            Name = "";
            Description = "";
            ThumbnailUrl = "";
        }
    }

    public class CreatorProfile
    {
        public string UserName { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public long Followers { get; set; }
        public long GifsCount { get; set; }
        public long Views { get; set; }
        public bool Verified { get; set; }
        public string ProfileImageUrl { get; set; }

        public CreatorProfile()
        {
            UserName = "";
            Name = "";
            Description = "";
            ProfileImageUrl = "";
        }
    }

    public class AppSettings
    {
        public string Theme { get; set; }
        public string DefaultFeed { get; set; }
        public string LayoutMode { get; set; }
        public int GridColumns { get; set; }
        public string VideoQuality { get; set; }
        public bool AutoScroll { get; set; }
        public bool StartMuted { get; set; }
        public bool RandomizeFavorites { get; set; }
        public string SortOrder { get; set; }
        public string ApiBaseUrl { get; set; }
        public int CacheLimitMb { get; set; }
        public bool AppLockEnabled { get; set; }
        public string AppLockPinHash { get; set; }
        public string AppLockPatternHash { get; set; }
        public string AppLockDefaultMethod { get; set; }
        public bool LockOnResume { get; set; }
        public string AppLockTiming { get; set; }
        public bool PrivacyShieldEnabled { get; set; }

        public AppSettings()
        {
            Theme = "AMOLED";
            DefaultFeed = "Global";
            LayoutMode = "Staggered";
            GridColumns = 2;
            VideoQuality = "Auto";
            AutoScroll = true;
            StartMuted = false;
            RandomizeFavorites = false;
            SortOrder = "trending";
            ApiBaseUrl = "https://api.redgifs.com/v2";
            CacheLimitMb = 60;
            AppLockEnabled = false;
            AppLockPinHash = "";
            AppLockPatternHash = "";
            AppLockDefaultMethod = "PIN";
            LockOnResume = true;
            AppLockTiming = "Immediate";
            PrivacyShieldEnabled = true;
        }

        public JsonObject ToJson()
        {
            JsonObject obj = new JsonObject();
            obj.SetNamedValue("theme", JsonValue.CreateStringValue(Theme ?? "AMOLED"));
            obj.SetNamedValue("defaultFeed", JsonValue.CreateStringValue(DefaultFeed ?? "Global"));
            obj.SetNamedValue("layoutMode", JsonValue.CreateStringValue(LayoutMode ?? "Staggered"));
            obj.SetNamedValue("gridColumns", JsonValue.CreateNumberValue(GridColumns));
            obj.SetNamedValue("videoQuality", JsonValue.CreateStringValue(VideoQuality ?? "Auto"));
            obj.SetNamedValue("autoScroll", JsonValue.CreateBooleanValue(AutoScroll));
            obj.SetNamedValue("startMuted", JsonValue.CreateBooleanValue(StartMuted));
            obj.SetNamedValue("randomizeFavorites", JsonValue.CreateBooleanValue(RandomizeFavorites));
            obj.SetNamedValue("sortOrder", JsonValue.CreateStringValue(SortOrder ?? "trending"));
            obj.SetNamedValue("apiBaseUrl", JsonValue.CreateStringValue(ApiBaseUrl ?? "https://api.redgifs.com/v2"));
            obj.SetNamedValue("cacheLimitMb", JsonValue.CreateNumberValue(CacheLimitMb));
            obj.SetNamedValue("appLockEnabled", JsonValue.CreateBooleanValue(AppLockEnabled));
            obj.SetNamedValue("appLockPinHash", JsonValue.CreateStringValue(AppLockPinHash ?? ""));
            obj.SetNamedValue("appLockPatternHash", JsonValue.CreateStringValue(AppLockPatternHash ?? ""));
            obj.SetNamedValue("appLockDefaultMethod", JsonValue.CreateStringValue(AppLockDefaultMethod ?? "PIN"));
            obj.SetNamedValue("lockOnResume", JsonValue.CreateBooleanValue(LockOnResume));
            obj.SetNamedValue("appLockTiming", JsonValue.CreateStringValue(AppLockTiming ?? "Immediate"));
            obj.SetNamedValue("privacyShieldEnabled", JsonValue.CreateBooleanValue(PrivacyShieldEnabled));
            return obj;
        }

        public static AppSettings FromJson(JsonObject obj)
        {
            AppSettings s = new AppSettings();
            if (obj == null) return s;
            s.Theme = JsonUtil.GetString(obj, "theme", "AMOLED");
            s.DefaultFeed = JsonUtil.GetString(obj, "defaultFeed", "Global");
            s.LayoutMode = JsonUtil.GetString(obj, "layoutMode", "Staggered");
            s.GridColumns = (int)JsonUtil.GetDouble(obj, "gridColumns", 2);
            if (s.GridColumns < 2 || s.GridColumns > 4) s.GridColumns = 2;
            s.VideoQuality = JsonUtil.GetString(obj, "videoQuality", "Auto");
            s.AutoScroll = JsonUtil.GetBool(obj, "autoScroll", true);
            s.StartMuted = JsonUtil.GetBool(obj, "startMuted", false);
            s.RandomizeFavorites = JsonUtil.GetBool(obj, "randomizeFavorites", false);
            s.SortOrder = JsonUtil.GetString(obj, "sortOrder", "trending");
            s.ApiBaseUrl = JsonUtil.GetString(obj, "apiBaseUrl", "https://api.redgifs.com/v2");
            if (string.IsNullOrWhiteSpace(s.ApiBaseUrl)) s.ApiBaseUrl = "https://api.redgifs.com/v2";
            s.CacheLimitMb = (int)JsonUtil.GetDouble(obj, "cacheLimitMb", 60);
            if (s.CacheLimitMb < 20) s.CacheLimitMb = 20;
            s.AppLockEnabled = JsonUtil.GetBool(obj, "appLockEnabled", false);
            s.AppLockPinHash = JsonUtil.GetString(obj, "appLockPinHash", "");
            s.AppLockPatternHash = JsonUtil.GetString(obj, "appLockPatternHash", "");
            s.AppLockDefaultMethod = JsonUtil.GetString(obj, "appLockDefaultMethod", "PIN");
            s.LockOnResume = JsonUtil.GetBool(obj, "lockOnResume", true);
            s.AppLockTiming = JsonUtil.GetString(obj, "appLockTiming", s.LockOnResume ? "Immediate" : "LaunchOnly");
            s.PrivacyShieldEnabled = JsonUtil.GetBool(obj, "privacyShieldEnabled", true);
            return s;
        }
    }

    public class LocalUserData
    {
        public List<string> Subscriptions { get; set; }
        public List<GifItem> Favorites { get; set; }
        public List<GifItem> WatchHistory { get; set; }
        public List<string> SearchHistory { get; set; }
        public List<string> ExcludedTags { get; set; }
        public List<string> ExcludedCreators { get; set; }
        public AppSettings Settings { get; set; }

        public LocalUserData()
        {
            Subscriptions = new List<string>();
            Favorites = new List<GifItem>();
            WatchHistory = new List<GifItem>();
            SearchHistory = new List<string>();
            ExcludedTags = new List<string>();
            ExcludedCreators = new List<string>();
            Settings = new AppSettings();
        }
    }

    public static class JsonUtil
    {
        public static string GetString(JsonObject obj, string key, string fallback = "")
        {
            if (obj == null || !obj.ContainsKey(key)) return fallback;
            IJsonValue val = obj[key];
            if (val.ValueType == JsonValueType.String) return val.GetString();
            if (val.ValueType == JsonValueType.Number) return val.GetNumber().ToString();
            return fallback;
        }

        public static double GetDouble(JsonObject obj, string key, double fallback = 0)
        {
            if (obj == null || !obj.ContainsKey(key)) return fallback;
            IJsonValue val = obj[key];
            if (val.ValueType == JsonValueType.Number) return val.GetNumber();
            if (val.ValueType == JsonValueType.String)
            {
                double parsed;
                if (double.TryParse(val.GetString(), out parsed)) return parsed;
            }
            return fallback;
        }

        public static bool GetBool(JsonObject obj, string key, bool fallback = false)
        {
            if (obj == null || !obj.ContainsKey(key)) return fallback;
            IJsonValue val = obj[key];
            if (val.ValueType == JsonValueType.Boolean) return val.GetBoolean();
            return fallback;
        }

        public static JsonObject GetObject(JsonObject obj, string key)
        {
            if (obj == null || !obj.ContainsKey(key)) return null;
            IJsonValue val = obj[key];
            if (val.ValueType == JsonValueType.Object) return val.GetObject();
            return null;
        }

        public static JsonArray GetArray(JsonObject obj, string key)
        {
            if (obj == null || !obj.ContainsKey(key)) return null;
            IJsonValue val = obj[key];
            if (val.ValueType == JsonValueType.Array) return val.GetArray();
            return null;
        }
    }

    public class CollectionItem
    {
        public string FolderId { get; set; }
        public string FolderName { get; set; }
        public long GifsCount { get; set; }
        public string ThumbnailUrl { get; set; }
        public string UserName { get; set; }

        public CollectionItem()
        {
            FolderId = "";
            FolderName = "";
            ThumbnailUrl = "";
            UserName = "";
        }
    }

}
