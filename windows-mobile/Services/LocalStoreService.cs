using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RedViewW10M.Models;
using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace RedViewW10M.Services
{
    public class LocalStoreService
    {
        private const string DataFileName = "redview_data.json";
        private const string BackupFileName = "redview_data.json.bak";
        private const int MaxHistory = 200;
        private const int MaxSearchHistory = 50;
        private static readonly SemaphoreSlim _ioLock = new SemaphoreSlim(1, 1);

        public LocalUserData Data { get; private set; }

        public LocalStoreService()
        {
            Data = new LocalUserData();
        }

        public async Task LoadAsync()
        {
            await _ioLock.WaitAsync();
            try
            {
                StorageFolder folder = ApplicationData.Current.LocalFolder;
                if (await TryLoadFileAsync(folder, DataFileName)) return;
                if (await TryLoadFileAsync(folder, BackupFileName)) return;
            }
            catch
            {
            }
            finally
            {
                _ioLock.Release();
            }
        }

        private async Task<bool> TryLoadFileAsync(StorageFolder folder, string fileName)
        {
            try
            {
                IStorageItem item = await folder.TryGetItemAsync(fileName);
                if (item is StorageFile)
                {
                    string jsonText = await FileIO.ReadTextAsync((StorageFile)item);
                    return ImportFromJsonText(jsonText);
                }
            }
            catch { }
            return false;
        }

        public async Task SaveAsync()
        {
            await _ioLock.WaitAsync();
            try
            {
                StorageFolder folder = ApplicationData.Current.LocalFolder;
                string payload = await Task.Run(() => ExportToJsonText());
                if (string.IsNullOrWhiteSpace(payload)) return;

                string tmpName = DataFileName + ".tmp";
                StorageFile tmp = await folder.CreateFileAsync(tmpName, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(tmp, payload);
                await tmp.RenameAsync(DataFileName, NameCollisionOption.ReplaceExisting);

                StorageFile bakTmp = await folder.CreateFileAsync(BackupFileName + ".tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(bakTmp, payload);
                await bakTmp.RenameAsync(BackupFileName, NameCollisionOption.ReplaceExisting);
            }
            catch
            {
            }
            finally
            {
                _ioLock.Release();
            }
        }

        public string ExportToJsonText()
        {
            JsonObject root = new JsonObject();
            root.SetNamedValue("version", JsonValue.CreateNumberValue(1));
            root.SetNamedValue("exportedAt", JsonValue.CreateStringValue(DateTime.UtcNow.ToString("o")));
            root.SetNamedValue("settings", Data.Settings.ToJson());
            root.SetNamedValue("subscriptions", StringListToJson(Data.Subscriptions));
            root.SetNamedValue("searchHistory", StringListToJson(Data.SearchHistory));
            root.SetNamedValue("excludedTags", StringListToJson(Data.ExcludedTags));
            root.SetNamedValue("excludedCreators", StringListToJson(Data.ExcludedCreators));
            root.SetNamedValue("favorites", GifListToJson(Data.Favorites));
            root.SetNamedValue("watchHistory", GifListToJson(Data.WatchHistory));
            return root.Stringify();
        }

        public bool ImportFromJsonText(string jsonText)
        {
            if (string.IsNullOrWhiteSpace(jsonText)) return false;
            JsonObject root;
            if (!JsonObject.TryParse(jsonText, out root)) return false;

            LocalUserData loaded = new LocalUserData();
            JsonObject settingsObj = JsonUtil.GetObject(root, "settings");
            if (settingsObj != null) loaded.Settings = AppSettings.FromJson(settingsObj);

            loaded.Subscriptions = JsonToStringList(JsonUtil.GetArray(root, "subscriptions"));
            loaded.SearchHistory = JsonToStringList(JsonUtil.GetArray(root, "searchHistory"));
            loaded.ExcludedTags = JsonToStringList(JsonUtil.GetArray(root, "excludedTags"));
            loaded.ExcludedCreators = JsonToStringList(JsonUtil.GetArray(root, "excludedCreators"));
            loaded.Favorites = JsonToGifList(JsonUtil.GetArray(root, "favorites"));
            loaded.WatchHistory = JsonToGifList(JsonUtil.GetArray(root, "watchHistory"));

            Data = loaded;
            return true;
        }

        public async Task<string> ExportToFileAsync()
        {
            try
            {
                FileSavePicker picker = new FileSavePicker();
                picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                picker.FileTypeChoices.Add("JSON Backup", new List<string> { ".json" });
                picker.SuggestedFileName = "RedView_Backup_" + DateTime.Now.ToString("yyyyMMdd");
                StorageFile file = await picker.PickSaveFileAsync();
                if (file == null) return "Export cancelled.";
                await FileIO.WriteTextAsync(file, ExportToJsonText());
                return "Exported to " + file.Name;
            }
            catch
            {
                try
                {
                    StorageFile fallback = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                        "RedView_Backup.json", CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteTextAsync(fallback, ExportToJsonText());
                    return "Saved to local folder: " + fallback.Name;
                }
                catch (Exception ex)
                {
                    return "Export failed: " + ex.Message;
                }
            }
        }

        public async Task<string> ImportFromFileAsync()
        {
            try
            {
                FileOpenPicker picker = new FileOpenPicker();
                picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                picker.FileTypeFilter.Add(".json");
                StorageFile file = await picker.PickSingleFileAsync();
                if (file == null) return "Import cancelled.";
                string text = await FileIO.ReadTextAsync(file);
                if (ImportFromJsonText(text))
                {
                    await SaveAsync();
                    return "Imported data from " + file.Name;
                }
                return "Invalid JSON backup file.";
            }
            catch (Exception ex)
            {
                return "Import failed: " + ex.Message;
            }
        }

        public bool IsFavorite(string gifId)
        {
            if (string.IsNullOrEmpty(gifId)) return false;
            return Data.Favorites.Any(g => string.Equals(g.Id, gifId, StringComparison.OrdinalIgnoreCase));
        }

        public bool ToggleFavorite(GifItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.Id)) return false;
            GifItem existing = Data.Favorites.FirstOrDefault(g => string.Equals(g.Id, item.Id, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                Data.Favorites.Remove(existing);
                return false;
            }
            Data.Favorites.Insert(0, item);
            return true;
        }

        public bool IsSubscribed(string userName)
        {
            if (string.IsNullOrEmpty(userName)) return false;
            return Data.Subscriptions.Any(u => string.Equals(u, userName, StringComparison.OrdinalIgnoreCase));
        }

        public bool ToggleSubscription(string userName)
        {
            if (string.IsNullOrWhiteSpace(userName)) return false;
            string existing = Data.Subscriptions.FirstOrDefault(u => string.Equals(u, userName, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                Data.Subscriptions.Remove(existing);
                return false;
            }
            Data.Subscriptions.Insert(0, userName.Trim());
            return true;
        }

        public void RecordWatch(GifItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.Id)) return;
            Data.WatchHistory.RemoveAll(g => string.Equals(g.Id, item.Id, StringComparison.OrdinalIgnoreCase));
            Data.WatchHistory.Insert(0, item);
            if (Data.WatchHistory.Count > MaxHistory)
            {
                Data.WatchHistory.RemoveRange(MaxHistory, Data.WatchHistory.Count - MaxHistory);
            }
        }

        public void RecordSearch(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return;
            string clean = query.Trim();
            Data.SearchHistory.RemoveAll(s => string.Equals(s, clean, StringComparison.OrdinalIgnoreCase));
            Data.SearchHistory.Insert(0, clean);
            if (Data.SearchHistory.Count > MaxSearchHistory)
            {
                Data.SearchHistory.RemoveRange(MaxSearchHistory, Data.SearchHistory.Count - MaxSearchHistory);
            }
        }

        public void AddExcludedTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return;
            string clean = tag.Trim().ToLowerInvariant();
            if (!Data.ExcludedTags.Any(t => string.Equals(t, clean, StringComparison.OrdinalIgnoreCase)))
                Data.ExcludedTags.Insert(0, clean);
        }

        public void RemoveExcludedTag(string tag)
        {
            Data.ExcludedTags.RemoveAll(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
        }

        public void AddExcludedCreator(string creator)
        {
            if (string.IsNullOrWhiteSpace(creator)) return;
            string clean = creator.Trim().ToLowerInvariant();
            if (!Data.ExcludedCreators.Any(c => string.Equals(c, clean, StringComparison.OrdinalIgnoreCase)))
                Data.ExcludedCreators.Insert(0, clean);
        }

        public void RemoveExcludedCreator(string creator)
        {
            Data.ExcludedCreators.RemoveAll(c => string.Equals(c, creator, StringComparison.OrdinalIgnoreCase));
        }

        public List<GifItem> FilterExcluded(List<GifItem> items)
        {
            if (items == null) return new List<GifItem>();
            if (Data.ExcludedTags.Count == 0 && Data.ExcludedCreators.Count == 0) return items;

            List<GifItem> result = new List<GifItem>();
            foreach (GifItem g in items)
            {
                if (!string.IsNullOrEmpty(g.UserName) &&
                    Data.ExcludedCreators.Any(c => string.Equals(c, g.UserName, StringComparison.OrdinalIgnoreCase)))
                    continue;

                bool blockedTag = false;
                if (g.Tags != null)
                {
                    foreach (string t in g.Tags)
                    {
                        if (Data.ExcludedTags.Any(ex => string.Equals(ex, t, StringComparison.OrdinalIgnoreCase)))
                        {
                            blockedTag = true;
                            break;
                        }
                    }
                }
                if (!blockedTag) result.Add(g);
            }
            return result;
        }

        private static JsonArray StringListToJson(List<string> list)
        {
            JsonArray arr = new JsonArray();
            if (list != null)
            {
                foreach (string s in list)
                {
                    if (!string.IsNullOrEmpty(s))
                        arr.Add(JsonValue.CreateStringValue(s));
                }
            }
            return arr;
        }

        private static List<string> JsonToStringList(JsonArray arr)
        {
            List<string> list = new List<string>();
            if (arr == null) return list;
            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i].ValueType == JsonValueType.String)
                    list.Add(arr[i].GetString());
            }
            return list;
        }

        private static JsonArray GifListToJson(List<GifItem> list)
        {
            JsonArray arr = new JsonArray();
            if (list != null)
            {
                foreach (GifItem g in list)
                {
                    if (g != null && !string.IsNullOrEmpty(g.Id))
                        arr.Add(g.ToJson());
                }
            }
            return arr;
        }

        private static List<GifItem> JsonToGifList(JsonArray arr)
        {
            List<GifItem> list = new List<GifItem>();
            if (arr == null) return list;
            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i].ValueType == JsonValueType.Object)
                    list.Add(GifItem.FromLocalJson(arr[i].GetObject()));
            }
            return list;
        }
    }
}
