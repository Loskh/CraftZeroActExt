using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CraftZero;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CraftZeroExtension
{
    // Calls the CraftZero core library in-process (craftzero_inference.dll).
    // OverlayPlugin handlers are synchronous. Keep model loading and ordered live requests
    // on a worker, with a bounded number of outstanding results for disconnected overlays.
    internal sealed class NativeInference : IDisposable
    {
        internal const string CatalogFile = "raphael_catalog.json";

        private readonly Dictionary<string, Task<JObject>> _pending = new Dictionary<string, Task<JObject>>();
        private Task _tail = Task.CompletedTask;
        private Inference _engine;
        private string _model;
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
                if (_engine == null) _engine = Create();
                switch (operation)
                {
                    case "health":
                        var info = JObject.Parse(_engine.InfoJson());
                        return new JObject
                        {
                            ["status"] = info["status"],
                            ["model"] = Path.GetFileName(_model),
                            ["table_free"] = info["options"]?["table_free"],
                            ["max_steps"] = info["max_steps"],
                        };
                    case "lookup":
                        return JObject.Parse(_engine.LookupJson(payload));
                    default:
                        return JObject.Parse(_engine.AdviseJson(payload));
                }
            }
            catch (Exception ex) { return Error(ex.Message); }
        }

        // The weights, catalog and native library ship next to the plugin assembly.
        private Inference Create()
        {
            var dir = Path.GetDirectoryName(typeof(NativeInference).Assembly.Location);
            // Exactly one weights file ships with the plugin; its name is not fixed.
            var models = Directory.GetFiles(dir, "*.safetensors");
            if (models.Length != 1)
                throw new FileNotFoundException(
                    $"Expected one .safetensors file next to the plugin, found {models.Length}", dir);
            var model = models[0];
            var options = new JObject { ["model"] = model, ["table_free"] = true };
            var catalog = Path.Combine(dir, CatalogFile);
            if (File.Exists(catalog)) options["catalog"] = catalog;
            var engine = Inference.FromOptionsJson(options.ToString(Formatting.None));
            _model = model;
            return engine;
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
