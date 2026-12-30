using System;
using System.IO;
using System.Threading.Tasks;
using CraftZero;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CraftZeroExtension
{
    // Calls the CraftZero core library in-process (craftzero_inference.dll).
    // Model loading and live requests run in submission order on a worker so the UI never blocks.
    internal sealed class NativeInference : IDisposable
    {
        internal const string CatalogFile = "raphael_catalog.json";

        private readonly object _lock = new object();
        private readonly string _directory;
        private Task _tail = Task.CompletedTask;
        private Inference _engine;
        private string _model;
        private volatile bool _closed;

        // ACT loads plugins from a byte array (Assembly.Location is empty), so the
        // plugin folder must be supplied by the caller.
        public NativeInference(string directory)
        {
            _directory = string.IsNullOrEmpty(directory) ? AppDomain.CurrentDomain.BaseDirectory : directory;
        }

        public Task<JObject> RunAsync(string operation, JObject payload)
        {
            if (operation != "health" && operation != "lookup" && operation != "advise")
                throw new ArgumentException("Unknown operation", nameof(operation));
            var json = payload?.ToString(Formatting.None) ?? "{}";
            lock (_lock)
            {
                if (_closed) return Task.FromException<JObject>(new ObjectDisposedException(nameof(NativeInference)));
                var task = _tail.ContinueWith(_ => Run(operation, json), TaskScheduler.Default);
                _tail = task;
                return task;
            }
        }

        private JObject Run(string operation, string payload)
        {
            if (_closed) throw new ObjectDisposedException(nameof(NativeInference));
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

        // The weights, catalog and native library ship next to the plugin assembly.
        private Inference Create()
        {
            var dir = _directory;
            // Exactly one weights file ships with the plugin; its name is not fixed.
            var models = Directory.GetFiles(dir, "*.safetensors");
            if (models.Length != 1)
                throw new FileNotFoundException(
                    $"Expected one .safetensors file next to the plugin, found {models.Length}", dir);
            var model = models[0];
            var options = new JObject { ["model"] = model, ["table_free"] = true };
            var catalog = Path.Combine(dir, CatalogFile);
            if (File.Exists(catalog)) options["catalog"] = catalog;
            Inference.LibraryDirectory = dir;
            var engine = Inference.FromOptionsJson(options.ToString(Formatting.None));
            _model = model;
            return engine;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_closed) return;
                _closed = true;
                _tail.ContinueWith(_ => _engine?.Dispose(), TaskScheduler.Default);
            }
        }
    }
}
