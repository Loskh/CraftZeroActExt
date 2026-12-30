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
        private string _modelSha256 = "";
        private string _traceOptions = "{}";
        private SolveTrace _trace;
        private (string Root, string CraftId) _traced;
        private volatile string _traceDirectory;
        private volatile int _traceKeep = SolveTrace.DefaultKeep;
        private volatile bool _closed;

        // ACT loads plugins from a byte array (Assembly.Location is empty), so the
        // plugin folder must be supplied by the caller.
        public NativeInference(string directory)
        {
            _directory = string.IsNullOrEmpty(directory) ? AppDomain.CurrentDomain.BaseDirectory : directory;
        }

        // Null turns the solve trace off. While on, each craft resets the engine and starts its own
        // file, so every file can be replayed on its own.
        public string TraceDirectory
        {
            get => _traceDirectory;
            set => _traceDirectory = value;
        }

        // Most trace files to keep, including the current one. Applies when the next file starts.
        public int TraceKeep
        {
            get => _traceKeep;
            set => _traceKeep = Math.Max(1, Math.Min(SolveTrace.MaxKeep, value));
        }

        public Task<JObject> RunAsync(string operation, JObject payload)
        {
            if (operation != "health" && operation != "lookup" && operation != "advise")
                throw new ArgumentException("Unknown operation", nameof(operation));
            var json = payload?.ToString(Formatting.None) ?? "{}";
            var craftId = (string)payload?["craft_id"];
            var recipeId = (int?)payload?["recipe"]?["recipe_id"] ?? 0;
            lock (_lock)
            {
                if (_closed) return Task.FromException<JObject>(new ObjectDisposedException(nameof(NativeInference)));
                var task = _tail.ContinueWith(_ => Run(operation, json, craftId, recipeId), TaskScheduler.Default);
                _tail = task;
                return task;
            }
        }

        private JObject Run(string operation, string payload, string craftId, int recipeId)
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
                    // Reads the catalog only. It never touches search state, so it is not traced.
                    return JObject.Parse(_engine.LookupJson(payload));
                default:
                    PrepareTrace(craftId ?? "", recipeId);
                    string result;
                    try
                    {
                        result = _engine.AdviseJson(payload);
                    }
                    catch (InvalidOperationException ex)
                    {
                        _trace?.Advise(payload, null, ex.Message);
                        throw;
                    }
                    _trace?.Advise(payload, result, null);
                    return JObject.Parse(result);
            }
        }

        // Worker only. A trace must begin on a fresh engine state; cz_reset keeps the loaded model.
        private void PrepareTrace(string craftId, int recipeId)
        {
            var root = _traceDirectory;
            var wanted = root == null ? default((string, string)) : (root, craftId);
            if (wanted == _traced) return;
            _trace?.Dispose();
            _trace = null;
            _traced = wanted;
            if (root == null) return;
            _engine.Reset();
            try
            {
                _trace = new SolveTrace(root, craftId, recipeId, Path.GetFileName(_model), _modelSha256, _traceOptions, _traceKeep);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // An unwritable trace folder only loses the trace, never the advice.
                Log.Warn($"Solve trace unavailable: {ex.Message}");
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
            // Paths are machine-specific and stay out of the trace.
            var portable = new JObject { ["table_free"] = true };
            var options = (JObject)portable.DeepClone();
            options["model"] = model;
            var catalog = Path.Combine(dir, CatalogFile);
            if (File.Exists(catalog)) options["catalog"] = catalog;
            Inference.LibraryDirectory = dir;
            var engine = Inference.FromOptionsJson(options.ToString(Formatting.None));
            _model = model;
            _modelSha256 = (string)JObject.Parse(engine.InfoJson())["model"]?["sha256"] ?? "";
            _traceOptions = portable.ToString(Formatting.None);
            return engine;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_closed) return;
                _closed = true;
                _tail.ContinueWith(_ =>
                {
                    _trace?.Dispose();
                    _engine?.Dispose();
                }, TaskScheduler.Default);
            }
        }
    }
}
