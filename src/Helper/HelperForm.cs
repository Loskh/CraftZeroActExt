using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CraftZeroExtension.Helper
{
    // Borderless, always-on-top helper window. Layout follows Craftimizer's CraftZero synthesis helper:
    // next action with icon, solver heads, progress bars, then target quality and skill switches.
    internal sealed class HelperForm : Form
    {
        private const int ContentWidth = 248;

        private readonly CraftAdvisor _advisor;
        private readonly WebAssets _web;
        private readonly Timer _pollTimer = new Timer { Interval = 3000 };
        private readonly ToolTip _tip = new ToolTip();

        private Label _engineLabel;
        private ActionIcon _icon;
        private Label _actionName;
        private Label _elapsed;
        private Label _detail;
        private StatBar _progressBar;
        private StatBar _qualityBar;
        private StatBar _cpBar;
        private StatBar _durabilityBar;
        private FlowLayoutPanel _tierPanel;
        private CheckBox _optSpecialist;
        private CheckBox _optStellar;
        private CheckBox _optMiracle;
        private Panel _settingsPanel;
        private Label _settingsToggle;
        private Label _gameStatus;
        private Label _jobStatus;
        private Label _statsLabel;
        private NumericUpDown _sims;
        private NumericUpDown _stellarCharges;
        private CheckBox _cfgManipulation;
        private CheckBox _cfgSplendorous;
        private Button _copyDebug;
        private Label _debugSummary;

        private string _tierKey = "";
        private int? _shownAction;
        private int _shownJob;
        private int _iconJob;
        private bool _syncing;
        private bool _dismissed;
        private bool _forcedVisible;
        private bool _settingsOpen;

        public HelperForm(CraftAdvisor advisor, WebAssets web)
        {
            _advisor = advisor;
            _web = web;

            SuspendLayout();
            Text = "CraftZero";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = Theme.Border;
            ForeColor = Theme.Text;
            Font = new Font(Theme.FontFamily, 9f);
            Padding = new Padding(1);
            Opacity = 0.95;

            var root = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.Background,
                Margin = Padding.Empty,
                Padding = new Padding(0, 0, 0, 6),
            };
            root.Controls.Add(BuildHeader());
            root.Controls.Add(BuildAdviceRow());
            root.Controls.Add(BuildBars());
            root.Controls.Add(BuildTargetRow());
            root.Controls.Add(BuildOptionsRow());
            root.Controls.Add(BuildSettingsPanel());
            Controls.Add(root);
            EnableDrag(root);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();

            PlaceWindow();
            _advisor.Changed += Render;
            _pollTimer.Tick += (s, e) => _advisor.Poll();
            _pollTimer.Start();
            SyncSettings();
            Render();
        }

        // ---- Window behavior --------------------------------------------------------------

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                const int WS_EX_TOPMOST = 0x8;
                const int WS_EX_TOOLWINDOW = 0x80;
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private void EnableDrag(Control control)
        {
            if (control is ButtonBase || control is NumericUpDown || control is TextBoxBase) return;
            if (control.Tag as string == "click") return;
            control.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                const int WM_NCLBUTTONDOWN = 0xA1;
                const int HTCAPTION = 2;
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            };
            foreach (Control child in control.Controls) EnableDrag(child);
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            _advisor.ChangeSetting(s => { s.WindowX = Left; s.WindowY = Top; }, recompute: false);
        }

        private void PlaceWindow()
        {
            var s = _advisor.Settings;
            var saved = new Point(s.WindowX, s.WindowY);
            bool onScreen = s.WindowX != int.MinValue &&
                Screen.AllScreens.Any(sc => sc.WorkingArea.Contains(new Point(saved.X + 20, saved.Y + 10)));
            if (onScreen)
            {
                Location = saved;
                return;
            }
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Right - Width - 40, area.Top + 160);
        }

        public void ResetPosition()
        {
            _advisor.ChangeSetting(s => { s.WindowX = int.MinValue; s.WindowY = int.MinValue; }, recompute: false);
            PlaceWindow();
            _dismissed = false;
            _forcedVisible = true;
            UpdateVisibility();
        }

        public void UpdateVisibility()
        {
            var s = _advisor.Settings;
            bool want = _forcedVisible || (s.ShowWindow && !_dismissed &&
                (!s.OnlyWhenCrafting || _advisor.Mode != HelperMode.Idle || _settingsOpen));
            if (want && !Visible) Show();
            else if (!want && Visible) Hide();
        }

        // ---- Layout -----------------------------------------------------------------------

        private static Label MakeLabel(string text, Color color, float size = 9f, FontStyle style = FontStyle.Regular)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                ForeColor = color,
                BackColor = Color.Transparent,
                Font = new Font(Theme.FontFamily, size, style),
                Margin = Padding.Empty,
            };
        }

        private Label MakeHeaderButton(string text, string tip, Action click)
        {
            var b = MakeLabel(text, Theme.Muted, 10f);
            b.Tag = "click";
            b.Cursor = Cursors.Hand;
            b.Padding = new Padding(5, 1, 5, 1);
            b.MouseEnter += (s, e) => b.ForeColor = Theme.Text;
            b.MouseLeave += (s, e) => b.ForeColor = b == _settingsToggle && _settingsOpen ? Theme.Accent : Theme.Muted;
            b.Click += (s, e) => click();
            _tip.SetToolTip(b, tip);
            return b;
        }

        private Control BuildHeader()
        {
            var header = new Panel
            {
                Size = new Size(ContentWidth, 24),
                BackColor = Theme.Header,
                Margin = Padding.Empty,
            };
            var title = MakeLabel("CraftZero", Theme.Accent, 9f, FontStyle.Bold);
            title.Location = new Point(8, 4);
            _engineLabel = MakeLabel("", Theme.Muted, 8f);
            _engineLabel.Location = new Point(84, 5);

            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Right,
                AutoSize = true,
                WrapContents = false,
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                Padding = new Padding(0, 2, 2, 0),
            };
            buttons.Controls.Add(MakeHeaderButton("✕", "隐藏（下次制作时重新显示）", () =>
            {
                _dismissed = true;
                _forcedVisible = false;
                UpdateVisibility();
            }));
            _settingsToggle = MakeHeaderButton("⚙", "设置与调试", ToggleSettings);
            buttons.Controls.Add(_settingsToggle);
            buttons.Controls.Add(MakeHeaderButton("↻", "重新求解", () => _advisor.Recompute()));

            header.Controls.Add(buttons);
            header.Controls.Add(title);
            header.Controls.Add(_engineLabel);
            return header;
        }

        private Control BuildAdviceRow()
        {
            var row = new Panel
            {
                Size = new Size(ContentWidth, 60),
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
            };
            _icon = new ActionIcon { Location = new Point(8, 6), Size = new Size(48, 48) };
            _actionName = MakeLabel("等待制作", Theme.Text, 12f, FontStyle.Bold);
            _actionName.Location = new Point(64, 8);
            _elapsed = MakeLabel("", Theme.Muted, 8f);
            _elapsed.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _elapsed.AutoSize = false;
            _elapsed.TextAlign = ContentAlignment.TopRight;
            _elapsed.Bounds = new Rectangle(ContentWidth - 78, 12, 70, 16);
            _detail = MakeLabel("", Theme.Muted, 8.25f);
            _detail.Location = new Point(64, 34);
            _detail.MaximumSize = new Size(ContentWidth - 70, 0);
            row.Controls.Add(_icon);
            row.Controls.Add(_elapsed);
            row.Controls.Add(_actionName);
            row.Controls.Add(_detail);
            return row;
        }

        private Control BuildBars()
        {
            var panel = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                BackColor = Color.Transparent,
                Margin = new Padding(8, 2, 8, 4),
            };
            StatBar Bar(Color color)
            {
                var bar = new StatBar { BarColor = color, Size = new Size(ContentWidth - 16, 17), Margin = new Padding(0, 0, 0, 3) };
                panel.Controls.Add(bar);
                return bar;
            }
            _progressBar = Bar(Theme.Progress);
            _qualityBar = Bar(Theme.Quality);
            _cpBar = Bar(Theme.Cp);
            _durabilityBar = Bar(Theme.Durability);
            return panel;
        }

        private Control BuildTargetRow()
        {
            var panel = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                BackColor = Color.Transparent,
                Margin = new Padding(8, 2, 8, 0),
            };
            panel.Controls.Add(MakeLabel("目标品质", Theme.Muted, 8.25f));
            _tierPanel = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = true,
                MaximumSize = new Size(ContentWidth - 16, 0),
                MinimumSize = new Size(ContentWidth - 16, 0),
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
            };
            panel.Controls.Add(_tierPanel);
            return panel;
        }

        private CheckBox MakeCheck(string text, string tip)
        {
            var c = new CheckBox
            {
                Text = text,
                AutoSize = true,
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 8, 0),
            };
            c.FlatAppearance.BorderColor = Theme.Muted;
            c.FlatAppearance.CheckedBackColor = Theme.Accent;
            if (tip != null) _tip.SetToolTip(c, tip);
            return c;
        }

        private Control BuildOptionsRow()
        {
            var panel = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = true,
                MaximumSize = new Size(ContentWidth - 16, 0),
                BackColor = Color.Transparent,
                Margin = new Padding(8, 4, 8, 0),
            };
            _optSpecialist = MakeCheck("专家技能", "是否使用专家技能（专心致志 / 设计变动 / 快速改革）");
            _optStellar = MakeCheck("宇宙稳手", "是否使用宇宙稳手");
            _optMiracle = MakeCheck("奇迹之材", "是否使用奇迹之材");
            _optSpecialist.CheckedChanged += (s, e) => { if (!_syncing) _advisor.ChangeSetting(x => x.UseSpecialist = _optSpecialist.Checked); };
            _optStellar.CheckedChanged += (s, e) => { if (!_syncing) _advisor.ChangeSetting(x => x.UseStellarSteadyHand = _optStellar.Checked); };
            _optMiracle.CheckedChanged += (s, e) => { if (!_syncing) _advisor.ChangeSetting(x => x.UseMaterialMiracle = _optMiracle.Checked); };
            panel.Controls.Add(_optSpecialist);
            panel.Controls.Add(_optStellar);
            panel.Controls.Add(_optMiracle);
            return panel;
        }

        private NumericUpDown MakeNumber(int min, int max, int step)
        {
            return new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                Increment = step,
                Width = 64,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 0, 8, 0),
            };
        }

        private Control BuildSettingsPanel()
        {
            var panel = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                BackColor = Theme.Panel,
                Margin = new Padding(8, 8, 8, 0),
                Padding = new Padding(6),
                MinimumSize = new Size(ContentWidth - 16, 0),
                MaximumSize = new Size(ContentWidth - 16, 0),
                Visible = false,
            };
            _settingsPanel = panel;
            int inner = ContentWidth - 16 - 12;

            var status = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(inner, 0), Margin = Padding.Empty, BackColor = Color.Transparent };
            _gameStatus = MakeLabel("FFXIV: 检测中", Theme.Muted, 8f);
            _gameStatus.Margin = new Padding(0, 0, 8, 2);
            _jobStatus = MakeLabel("职业: -", Theme.Muted, 8f);
            status.Controls.Add(_gameStatus);
            status.Controls.Add(_jobStatus);
            panel.Controls.Add(status);

            panel.Controls.Add(MakeLabel("游戏属性（自动读取）", Theme.Muted, 8f));
            _statsLabel = MakeLabel("", Theme.Text, 8.25f);
            _statsLabel.MaximumSize = new Size(inner, 0);
            _statsLabel.Margin = new Padding(0, 0, 0, 6);
            panel.Controls.Add(_statsLabel);

            var numbers = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(inner, 0), Margin = new Padding(0, 0, 0, 4), BackColor = Color.Transparent };
            _sims = MakeNumber(1, 2048, 32);
            _stellarCharges = MakeNumber(1, 4, 1);
            _stellarCharges.Width = 44;
            var simsLabel = MakeLabel("模拟次数", Theme.Muted, 8.25f);
            var chargesLabel = MakeLabel("稳手默认次数", Theme.Muted, 8.25f);
            simsLabel.Margin = chargesLabel.Margin = new Padding(0, 4, 4, 0);
            numbers.Controls.Add(simsLabel);
            numbers.Controls.Add(_sims);
            numbers.SetFlowBreak(_sims, true);
            _sims.Margin = new Padding(0, 0, 8, 4);
            numbers.Controls.Add(chargesLabel);
            numbers.Controls.Add(_stellarCharges);
            panel.Controls.Add(numbers);
            _sims.ValueChanged += (s, e) => { if (!_syncing) _advisor.ChangeSetting(x => x.Sims = (int)_sims.Value, recompute: false); };
            _stellarCharges.ValueChanged += (s, e) => { if (!_syncing) _advisor.ChangeSetting(x => x.DefaultStellarCharges = (int)_stellarCharges.Value); };

            var checks = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 6), BackColor = Color.Transparent };
            _cfgManipulation = MakeCheck("已解锁掌握", null);
            _cfgSplendorous = MakeCheck("辉煌主手", null);
            _cfgManipulation.CheckedChanged += (s, e) => { if (!_syncing) _advisor.ChangeProfile(p => p.Manipulation = _cfgManipulation.Checked); };
            _cfgSplendorous.CheckedChanged += (s, e) => { if (!_syncing) _advisor.ChangeProfile(p => p.SplendorousBuff = _cfgSplendorous.Checked); };
            checks.Controls.Add(_cfgManipulation);
            checks.Controls.Add(_cfgSplendorous);
            panel.Controls.Add(checks);

            _copyDebug = new Button
            {
                Text = "复制Debug信息",
                FlatStyle = FlatStyle.Flat,
                ForeColor = Theme.Text,
                BackColor = Color.FromArgb(40, 70, 76),
                Size = new Size(inner, 24),
                Margin = new Padding(0, 0, 0, 6),
            };
            _copyDebug.FlatAppearance.BorderColor = Theme.Accent;
            _copyDebug.Click += (s, e) => CopyDebug();
            panel.Controls.Add(_copyDebug);

            _debugSummary = MakeLabel("", Color.FromArgb(204, 204, 204), 8f);
            _debugSummary.MaximumSize = new Size(inner, 0);
            panel.Controls.Add(_debugSummary);
            return panel;
        }

        // ---- Interaction ------------------------------------------------------------------

        private void ToggleSettings()
        {
            _settingsOpen = !_settingsOpen;
            _settingsPanel.Visible = _settingsOpen;
            _settingsToggle.ForeColor = _settingsOpen ? Theme.Accent : Theme.Muted;
            if (_settingsOpen)
            {
                SyncSettings();
                _advisor.Poll();
                _ = _advisor.CheckHealthAsync();
            }
            UpdateVisibility();
        }

        private async void CopyDebug()
        {
            _copyDebug.Enabled = false;
            try
            {
                Clipboard.SetText(_advisor.BuildDebugReport());
                _copyDebug.Text = "已复制Debug信息";
            }
            catch (Exception ex)
            {
                Log.Warn($"Copy debug failed: {ex.Message}");
                _copyDebug.Text = "复制失败";
            }
            await System.Threading.Tasks.Task.Delay(1600);
            if (IsDisposed) return;
            _copyDebug.Text = "复制Debug信息";
            _copyDebug.Enabled = true;
        }

        public void OnCraftStart()
        {
            _dismissed = false;
            _forcedVisible = false;
        }

        // Pull option values from settings, e.g. when the job (and with it the profile) changes.
        private void SyncSettings()
        {
            _syncing = true;
            try
            {
                var s = _advisor.Settings;
                var prof = _advisor.Profile;
                _optSpecialist.Checked = s.UseSpecialist;
                _optStellar.Checked = s.UseStellarSteadyHand;
                _optMiracle.Checked = s.UseMaterialMiracle;
                _sims.Value = Math.Max(_sims.Minimum, Math.Min(_sims.Maximum, s.Sims));
                _stellarCharges.Value = Math.Max(_stellarCharges.Minimum, Math.Min(_stellarCharges.Maximum, s.DefaultStellarCharges));
                _cfgManipulation.Checked = prof.Manipulation;
                _cfgSplendorous.Checked = prof.SplendorousBuff;
            }
            finally
            {
                _syncing = false;
            }
        }

        private void RebuildTiers()
        {
            var key = string.Join(";", _advisor.TierOptions.Select(o => o.Value + "=" + o.Label)) + "|" + _advisor.SelectedTier;
            if (key == _tierKey) return;
            _tierKey = key;
            _tierPanel.SuspendLayout();
            foreach (Control c in _tierPanel.Controls.Cast<Control>().ToList()) c.Dispose();
            _tierPanel.Controls.Clear();
            foreach (var option in _advisor.TierOptions)
            {
                var value = option.Value;
                var radio = new RadioButton
                {
                    Text = option.Label,
                    AutoSize = true,
                    ForeColor = Theme.Text,
                    BackColor = Color.Transparent,
                    FlatStyle = FlatStyle.Flat,
                    Margin = new Padding(0, 0, 8, 0),
                    Checked = value == _advisor.SelectedTier,
                };
                radio.CheckedChanged += (s, e) =>
                {
                    if (radio.Checked && value != _advisor.SelectedTier) _advisor.SetTier(value);
                };
                _tierPanel.Controls.Add(radio);
            }
            _tierPanel.ResumeLayout();
        }

        // ---- Rendering --------------------------------------------------------------------

        private void Render()
        {
            if (IsDisposed) return;
            var a = _advisor;

            _engineLabel.Text = a.EngineStatus;
            _engineLabel.ForeColor = a.EngineOk == true ? Theme.Ok : a.EngineOk == false ? Theme.Error : Theme.Muted;
            _tip.SetToolTip(_engineLabel, a.EngineDetail);

            RenderAdvice();

            bool board = a.HasBoard;
            _progressBar.SetValue("进展", a.Progress, a.MaxProgress, board);
            _qualityBar.SetValue("品质", a.Quality, a.MaxQuality, board);
            _cpBar.SetValue("制作力", a.CurrentCp, a.MaxCp, board && a.MaxCp > 0);
            _durabilityBar.SetValue("耐久", a.Durability, a.MaxDurability, board);

            RebuildTiers();

            if (a.JobId != _shownJob)
            {
                _shownJob = a.JobId;
                SyncSettings();
            }
            if (_settingsOpen)
            {
                _gameStatus.Text = a.GameConnected ? "FFXIV: 已连接" : "FFXIV: 等待插件";
                _gameStatus.ForeColor = a.GameConnected ? Theme.Ok : Theme.Warn;
                bool known = ActionCatalog.JobNames.TryGetValue(a.JobId, out var job);
                _jobStatus.Text = $"职业: {(known ? job : $"Job {a.JobId}")}";
                _jobStatus.ForeColor = known ? Theme.Ok : Theme.Muted;
                _statsLabel.Text = a.StatsText;
                _statsLabel.ForeColor = a.StatsOk ? Color.FromArgb(179, 229, 252) : Theme.Error;
                _debugSummary.Text = a.DebugSummary;
            }

            UpdateVisibility();
        }

        private void RenderAdvice()
        {
            var a = _advisor;
            switch (a.Mode)
            {
                case HelperMode.Active when a.ActionId.HasValue:
                    _actionName.Text = a.Message;
                    _actionName.ForeColor = Theme.Text;
                    _elapsed.Text = a.Solving ? "求解中…" : $"{a.ElapsedMs:F0} ms";
                    _detail.Text = a.PSuccess.HasValue
                        ? $"预估胜率 {a.PSuccess.Value:P1}  预计剩余 {a.RemSteps ?? 0:F1} 步"
                        : a.DecisionSource ?? "";
                    ShowActionIcon(a.ActionId.Value, a.JobId);
                    break;
                case HelperMode.Active:
                    _actionName.Text = a.Message;
                    _actionName.ForeColor = Theme.Muted;
                    _elapsed.Text = "";
                    _detail.Text = a.Solving ? "正在求解下一步…" : "等待盘面更新…";
                    ShowStateIcon("…", Theme.Accent, Theme.Accent);
                    break;
                case HelperMode.Done:
                    _actionName.Text = a.Message;
                    _actionName.ForeColor = Theme.Ok;
                    _elapsed.Text = "";
                    _detail.Text = "没有可推荐的动作";
                    ShowStateIcon(a.Message == "制作完成" ? "OK" : "--", Theme.Ok, Theme.Ok);
                    break;
                case HelperMode.Error:
                    _actionName.Text = a.Message;
                    _actionName.ForeColor = Theme.Error;
                    _elapsed.Text = "";
                    _detail.Text = a.EngineOk == false ? a.EngineDetail : "";
                    ShowStateIcon("!", Theme.Error, Theme.Error);
                    break;
                default:
                    _actionName.Text = a.Message;
                    _actionName.ForeColor = Theme.Muted;
                    _elapsed.Text = "";
                    _detail.Text = "";
                    ShowStateIcon("CZ", Theme.Border, Theme.Muted);
                    break;
            }
        }

        private void ShowStateIcon(string text, Color frame, Color color)
        {
            _shownAction = null;
            _icon.SetContent(null, text, frame, color);
        }

        private async void ShowActionIcon(int actionId, int jobId)
        {
            if (_shownAction == actionId && _iconJob == jobId) return;
            _shownAction = actionId;
            _iconJob = jobId;
            var name = ActionCatalog.Name(actionId);
            _icon.SetContent(null, name.Substring(0, 1), Theme.Accent, Theme.Accent);
            var image = await _web.GetIconAsync(ActionCatalog.IconId(actionId, jobId));
            if (IsDisposed || _shownAction != actionId || _iconJob != jobId || image == null) return;
            _icon.SetImage(image);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _advisor.Changed -= Render;
                _pollTimer.Dispose();
                _tip.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
