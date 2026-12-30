using Advanced_Combat_Tracker;
using RainbowMage.OverlayPlugin;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;

namespace CraftZeroExtension
{
    public class CraftZeroExtension : IActPluginV1, IOverlayAddonV2
    {
        public string pluginPath = "";
        private static readonly object InitLock = new object();
        private static EventSource _eventSource;
        private static TinyIoCContainer _container;
        private static Registry _registry;

        public void InitPlugin(TabPage pluginScreenSpace, Label pluginStatusText)
        {
            pluginStatusText.Text = "Ready.";

            if (pluginScreenSpace?.Parent is TabControl tabControl)
            {
                tabControl.TabPages.Remove(pluginScreenSpace);
            }

            foreach (var plugin in ActGlobals.oFormActMain.ActPlugins)
            {
                if (plugin.pluginObj == this)
                {
                    pluginPath = plugin.pluginFile.FullName;
                    break;
                }
            }

            Init();
        }

        public void DeInitPlugin()
        {
            lock (InitLock)
            {
                try
                {
                    if (_eventSource != null)
                    {
                        _eventSource.Dispose();
                    }

                    if (_registry != null)
                    {
                        var fieldInfo = typeof(Registry).GetField("_eventSources", BindingFlags.Instance | BindingFlags.NonPublic);
                        if (fieldInfo?.GetValue(_registry) is List<IEventSource> list && _eventSource != null)
                        {
                            list.Remove(_eventSource);
                        }
                    }
                }
                catch
                {
                    // Ignore teardown errors during ACT shutdown.
                }
                finally
                {
                    _eventSource = null;
                }
            }
        }

        public void Init()
        {
            lock (InitLock)
            {
                if (_eventSource != null)
                {
                    return;
                }

                _container = Registry.GetContainer();
                _registry = _container?.Resolve<Registry>();
                if (_registry == null)
                {
                    return;
                }

                foreach (var existing in _registry.EventSources)
                {
                    if (existing != null && existing.Name == "CraftZeroExtension")
                    {
                        return;
                    }
                }

                _eventSource = new EventSource(_container);
                _registry.StartEventSource(_eventSource);
            }
        }
    }
}
