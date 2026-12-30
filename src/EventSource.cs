using CraftZeroExtension.Events;
using Newtonsoft.Json.Linq;
using RainbowMage.OverlayPlugin;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace CraftZeroExtension
{
    public class EventSource : EventSourceBase, IDisposable
    {
        private readonly NativeInference _native = new NativeInference();
        private CraftEvents _eventsModule;
        private readonly List<string> _eventBind = new List<string>();

        public EventSource(TinyIoCContainer container)
            : base(container)
        {
            Name = "CraftZeroExtension";
            InitializeEvents();
            RegisterEventHandler("craftZeroNative", _native.Submit);
            RegisterEventHandler("craftZeroResult", _native.Poll);
            RegisterEventHandler("getCraftZeroState", _ => _eventsModule?.GetSnapshot() ?? new JObject());
            RegisterEventHandler("getCraftZeroStats", _ => _eventsModule?.GetStatsSnapshot() ?? new JObject());
        }

        private void InitializeEvents()
        {
            _eventsModule = new CraftEvents(this);
            var methods = _eventsModule
                .GetType()
                .GetMethods()
                .Where(m => m.GetCustomAttribute<EventNameAttribute>() != null);

            foreach (var method in methods)
            {
                var attr = method.GetCustomAttribute<EventNameAttribute>();
                if (attr != null && !_eventBind.Contains(attr.EventName))
                {
                    _eventBind.Add(attr.EventName);
                }
            }

            RegisterEventTypes(_eventBind);
        }

        public void DispatchToJS(JSEvent e)
        {
            var ev = new JObject
            {
                ["type"] = e.EventName(),
                ["detail"] = JObject.FromObject(e),
            };
            DispatchEvent(ev);
        }

        public new void Dispose()
        {
            _native.Dispose();
            _eventsModule?.Dispose();
            _eventsModule = null;
            base.Dispose();
        }

        public override Control CreateConfigControl()
        {
            return null;
        }

        public override void LoadConfig(IPluginConfig config)
        {
        }

        public override void SaveConfig(IPluginConfig config)
        {
        }

        protected override void Update()
        {
        }

        public void LogDebug(params object[] args)
        {
            Log(LogLevel.Debug, "[CraftZeroExtension] {0}", args);
        }

        public void LogError(params object[] args)
        {
            Log(LogLevel.Error, "[CraftZeroExtension] {0}", args);
        }

        public void LogWarning(params object[] args)
        {
            Log(LogLevel.Warning, "[CraftZeroExtension] {0}", args);
        }

        public void LogInfo(params object[] args)
        {
            Log(LogLevel.Info, "[CraftZeroExtension] {0}", args);
        }
    }
}
