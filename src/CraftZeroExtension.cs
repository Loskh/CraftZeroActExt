using Advanced_Combat_Tracker;
using CraftZeroExtension.Events;
using CraftZeroExtension.Helper;
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace CraftZeroExtension
{
    public class CraftZeroExtension : IActPluginV1
    {
        private Label _statusLabel;
        private HelperSettings _settings;
        private NativeInference _native;
        private WebAssets _web;
        private CraftEvents _events;
        private CraftAdvisor _advisor;
        private HelperForm _form;

        // ACT calls this on its UI thread.
        public void InitPlugin(TabPage pluginScreenSpace, Label pluginStatusText)
        {
            _statusLabel = pluginStatusText;
            try
            {
                _settings = HelperSettings.Load();
                _native = new NativeInference(ResolvePluginDirectory());
                _web = new WebAssets();
                _events = new CraftEvents(OnCraftEvent, OnLogLine);
                _advisor = new CraftAdvisor(_events, _native, _web, _settings);
                _form = new HelperForm(_advisor, _web);
                // Create the handle now so packet threads can marshal onto the UI thread.
                var handle = _form.Handle;
                BuildTab(pluginScreenSpace);
                _form.UpdateVisibility();
                _ = _advisor.CheckHealthAsync();
                pluginStatusText.Text = "Ready.";
            }
            catch (Exception ex)
            {
                Log.Error($"Init failed: {ex}");
                pluginStatusText.Text = $"Init failed: {ex.Message}";
            }
        }

        // ACT loads plugins from a byte array, so Assembly.Location is empty.
        // Resolve the plugin folder from ACT's plugin list instead.
        private string ResolvePluginDirectory()
        {
            try
            {
                var plugins = ActGlobals.oFormActMain?.ActPlugins;
                if (plugins != null)
                {
                    foreach (var plugin in plugins)
                    {
                        if (plugin != null && ReferenceEquals(plugin.pluginObj, this) && plugin.pluginFile != null)
                            return Path.GetDirectoryName(plugin.pluginFile.FullName);
                    }
                }
            }
            catch
            {
                // Fall back to the assembly location when ACT is not fully initialized.
            }
            var location = typeof(CraftZeroExtension).Assembly.Location;
            if (!string.IsNullOrEmpty(location))
                return Path.GetDirectoryName(location);
            return AppDomain.CurrentDomain.BaseDirectory;
        }

        public void DeInitPlugin()
        {
            try
            {
                _events?.Dispose();
                _form?.Dispose();
                _native?.Dispose();
                _web?.Dispose();
                _settings?.Save();
            }
            catch
            {
                // Ignore teardown errors during ACT shutdown.
            }
            finally
            {
                _events = null;
                _form = null;
                _native = null;
                _web = null;
                if (_statusLabel != null) _statusLabel.Text = "Stopped.";
            }
        }

        private void OnUi(Action action)
        {
            var form = _form;
            if (form == null || form.IsDisposed || !form.IsHandleCreated) return;
            try
            {
                form.BeginInvoke(action);
            }
            catch (InvalidOperationException)
            {
                // The window closed while a packet was in flight.
            }
        }

        private void OnCraftEvent(CraftZeroEvent evt)
        {
            OnUi(() =>
            {
                if (evt.kind == "start") _form?.OnCraftStart();
                _advisor?.OnCraftEvent(evt);
            });
        }

        private void OnLogLine(string[] line)
        {
            OnUi(() => _advisor?.OnLogLine(line));
        }

        private void BuildTab(TabPage page)
        {
            if (page == null) return;
            page.Text = "CraftZero";
            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(12),
                AutoScroll = true,
            };
            var show = new CheckBox { Text = "显示 CraftZero 窗口", AutoSize = true, Checked = _settings.ShowWindow };
            var onlyCrafting = new CheckBox { Text = "仅在制作时显示", AutoSize = true, Checked = _settings.OnlyWhenCrafting };
            var reset = new Button { Text = "显示并重置窗口位置", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            var hint = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(520, 0),
                Margin = new Padding(3, 12, 3, 3),
                Text = "窗口可拖动。开始制作后显示下一步建议，标题栏的 ⚙ 打开设置与调试信息。\n" +
                       "需要 FFXIV_ACT_Plugin，不再需要 OverlayPlugin 悬浮窗。",
            };
            show.CheckedChanged += (s, e) =>
            {
                _settings.ShowWindow = show.Checked;
                _settings.Save();
                _form?.UpdateVisibility();
            };
            onlyCrafting.CheckedChanged += (s, e) =>
            {
                _settings.OnlyWhenCrafting = onlyCrafting.Checked;
                _settings.Save();
                _form?.UpdateVisibility();
            };
            reset.Click += (s, e) => _form?.ResetPosition();
            panel.Controls.Add(show);
            panel.Controls.Add(onlyCrafting);
            panel.Controls.Add(reset);
            panel.Controls.Add(hint);
            page.Controls.Add(panel);
        }
    }
}
