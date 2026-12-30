using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CraftZero;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CraftZeroExtension
{
    // OverlayPlugin handlers are synchronous. Keep model loading and ordered live requests
    // on a worker, with a bounded number of outstanding results for disconnected overlays.
    internal sealed class NativeInference : IDisposable
    {
        private readonly Dictionary<string, Task<JObject>> _pending = new Dictionary<string, Task<JObject>>();
        private Task _tail = Task.CompletedTask;
        private Inference _engine;
        private Task<string> _update;
        private string _modelPath;
        private string _craftId;
        private volatile bool _closed;

        public JObject Submit(JObject message)
        {
            var operation = (string)message["operation"];
            if (operation != "health" && operation != "lookup" && operation != "advise")
                return Error("Unknown operation");
            var payload = message["payload"]?.ToString(Formatting.None) ?? "{}";
            if (payload.Length > 16384) return Error("Request too large");
            lock (_pending)
            {
                if (_closed) return Error("Plugin stopped");
                if (_pending.Count >= 16)
                {
                    var old = new List<string>();
                    foreach (var pair in _pending)
                        if (pair.Value.IsCompleted) old.Add(pair.Key);
                    foreach (var key in old) _pending.Remove(key);
                    if (_pending.Count >= 16) return Error("Inference queue full");
                }
                var id = Guid.NewGuid().ToString("N");
                var task = _tail.ContinueWith(_ => Run(operation, payload), TaskScheduler.Default);
                _pending.Add(id, task);
                _tail = task;
                return new JObject { ["id"] = id };
            }
        }

        private JObject Run(string operation, string payload)
        {
            if (_closed) return Error("Plugin stopped");
            try
            {
                var dir = Path.GetDirectoryName(typeof(NativeInference).Assembly.Location);
                var bundled = Path.Combine(dir, "exit44_soup.safetensors");
                if (_engine == null)
                {
                    var updates = new ModelUpdates(bundled);
                    var local = updates.LocalPath();
                    if (!File.Exists(local)) local = updates.UpdateAsync().GetAwaiter().GetResult();
                    try { SwitchModel(dir, local); }
                    catch (InvalidOperationException) when (local != bundled && File.Exists(bundled))
                    {
                        SwitchModel(dir, bundled);
                    }
                    _update = Task.Run(async () =>
                    {
                        try { return await updates.UpdateAsync().ConfigureAwait(false); }
                        catch (Exception) { return null; } // Offline or another host is updating.
                    });
                }
                if (operation == "health") return new JObject { ["status"] = "ok", ["model"] = Path.GetFileName(_modelPath) };
                if (operation == "advise")
                {
                    var craftId = (string)JObject.Parse(payload)["craft_id"];
                    if (!string.IsNullOrEmpty(craftId) && craftId != _craftId &&
                        _update?.Status == TaskStatus.RanToCompletion)
                    {
                        var next = _update.Result;
                        _update = null;
                        if (next != null && next != _modelPath)
                        {
                            try { SwitchModel(dir, next); }
                            catch (InvalidOperationException) { /* Continue with the loaded model. */ }
                        }
                    }
                    _craftId = craftId;
                }
                return JObject.Parse(operation == "lookup" ? _engine.LookupJson(payload) : _engine.AdviseJson(payload));
            }
            catch (Exception ex) { return Error(ex.Message); }
        }

        private void SwitchModel(string dir, string model)
        {
            var next = new Inference(model, Path.Combine(dir, "raphael_catalog.json"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CraftZero", "cache", "solver"));
            var previous = _engine;
            _engine = next;
            _modelPath = model;
            previous?.Dispose();
        }

        public JObject Poll(JObject message)
        {
            lock (_pending)
            {
                var id = (string)message["id"] ?? "";
                if (!_pending.TryGetValue(id, out var task)) return Error("Unknown request");
                if (!task.IsCompleted) return new JObject { ["pending"] = true };
                _pending.Remove(id);
                return task.Result;
            }
        }

        private static JObject Error(string detail) => new JObject { ["__error"] = detail };

        public void Dispose()
        {
            lock (_pending)
            {
                if (_closed) return;
                _closed = true;
                _pending.Clear();
                _tail.ContinueWith(_ => _engine?.Dispose(), TaskScheduler.Default);
            }
        }
    }
}
