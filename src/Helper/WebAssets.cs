using Advanced_Combat_Tracker;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace CraftZeroExtension.Helper
{
    // XIVAPI downloads: action icons (cached on disk) and recipe collectability.
    internal sealed class WebAssets : IDisposable
    {
        private static readonly Func<string, string>[] IconProviders =
        {
            full => $"https://xivapi-v2.xivcdn.com/api/asset?path={Uri.EscapeDataString($"ui/icon/{full}_hr1.tex")}&format=png",
            full => $"https://v2.xivapi.com/api/asset?path={Uri.EscapeDataString($"ui/icon/{full}_hr1.tex")}&format=png",
            full => $"https://cafemaker.wakingsands.com/i/{full}_hr1.png",
            full => $"https://xivapi.com/i/{full}_hr1.png",
        };

        private readonly HttpClient _http;
        private readonly Dictionary<int, Image> _icons = new Dictionary<int, Image>();
        private readonly Dictionary<int, Task<Image>> _loading = new Dictionary<int, Task<Image>>();
        private readonly string _iconDir;
        private int _preferredProvider;

        public WebAssets()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("CraftZeroExtension/2.0");
            var root = ActGlobals.oFormActMain?.AppDataFolder?.FullName ?? Path.GetTempPath();
            _iconDir = Path.Combine(root, "Config", "CraftZeroExtension", "icons");
        }

        // Call on the UI thread. Returns null when every source fails.
        public Task<Image> GetIconAsync(int iconId)
        {
            if (iconId <= 0) return Task.FromResult<Image>(null);
            if (_icons.TryGetValue(iconId, out var cached)) return Task.FromResult(cached);
            if (_loading.TryGetValue(iconId, out var pending)) return pending;
            var task = LoadIconAsync(iconId);
            _loading[iconId] = task;
            return task;
        }

        private async Task<Image> LoadIconAsync(int iconId)
        {
            try
            {
                var file = Path.Combine(_iconDir, iconId + ".png");
                var bytes = await Task.Run(() => File.Exists(file) ? File.ReadAllBytes(file) : null).ConfigureAwait(true);
                var image = Decode(bytes);
                if (image == null)
                {
                    bytes = await DownloadIconAsync(ActionCatalog.IconPath(iconId)).ConfigureAwait(true);
                    image = Decode(bytes);
                    if (image != null) SaveQuietly(file, bytes);
                }
                if (image != null) _icons[iconId] = image;
                return image;
            }
            finally
            {
                _loading.Remove(iconId);
            }
        }

        private async Task<byte[]> DownloadIconAsync(string full)
        {
            var urls = new List<KeyValuePair<int, string>>();
            for (int i = 0; i < IconProviders.Length; i++)
            {
                int idx = (_preferredProvider + i) % IconProviders.Length;
                urls.Add(new KeyValuePair<int, string>(idx, IconProviders[idx](full)));
            }
            // Non-HR1 fallbacks in case a mirror lacks _hr1 for newer icons.
            urls.Add(new KeyValuePair<int, string>(0, $"https://xivapi-v2.xivcdn.com/api/asset?path={Uri.EscapeDataString($"ui/icon/{full}.tex")}&format=png"));
            urls.Add(new KeyValuePair<int, string>(1, $"https://v2.xivapi.com/api/asset?path={Uri.EscapeDataString($"ui/icon/{full}.tex")}&format=png"));

            foreach (var candidate in urls)
            {
                var bytes = await GetBytesAsync(candidate.Value, 2500).ConfigureAwait(true);
                if (bytes != null && Decode(bytes) is Image probe)
                {
                    probe.Dispose();
                    _preferredProvider = candidate.Key;
                    return bytes;
                }
            }
            return null;
        }

        public async Task<CollectableMeta> GetCollectableAsync(int recipeId)
        {
            var url = $"https://xivapi-v2.xivcdn.com/api/sheet/Recipe/{recipeId}?fields=ItemResult.IsCollectable,CollectableMetadataKey,CollectableMetadata";
            var bytes = await GetBytesAsync(url, 3000).ConfigureAwait(true);
            if (bytes == null) return null;
            try
            {
                var fields = JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes))["fields"];
                var meta = new CollectableMeta();
                if ((bool?)fields?["ItemResult"]?["fields"]?["IsCollectable"] == true)
                {
                    var mf = fields["CollectableMetadata"]?["fields"];
                    meta.IsCollectable = true;
                    meta.Low = ReadTier(mf, "LowCollectability", "BaseCollectableRating");
                    meta.Mid = ReadTier(mf, "MidCollectability", "MidCollectableRating");
                    meta.High = ReadTier(mf, "HighCollectability", "HighCollectableRating");
                }
                return meta;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static int ReadTier(JToken fields, string name, string legacy)
        {
            var token = fields?[name] ?? fields?[legacy];
            if (token == null || (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)) return 0;
            var value = (double)token;
            return value > 0 ? (int)Math.Truncate(value) : 0;
        }

        private async Task<byte[]> GetBytesAsync(string url, int timeoutMs)
        {
            using (var cts = new CancellationTokenSource(timeoutMs))
            {
                try
                {
                    using (var resp = await _http.GetAsync(url, cts.Token).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode) return null;
                        return await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    }
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        private static Image Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                // Copy out of the stream: GDI+ needs the source stream for the image's lifetime.
                using (var ms = new MemoryStream(bytes))
                using (var img = Image.FromStream(ms))
                {
                    return new Bitmap(img);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void SaveQuietly(string file, byte[] bytes)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllBytes(file, bytes);
            }
            catch (Exception)
            {
                // The disk cache is optional.
            }
        }

        public void Dispose()
        {
            _http.Dispose();
            foreach (var img in _icons.Values) img.Dispose();
            _icons.Clear();
        }
    }
}
