using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CraftZeroExtension.Helper
{
    internal static class Theme
    {
        public static readonly Color Border = Color.FromArgb(70, 70, 70);
        public static readonly Color Background = Color.FromArgb(30, 30, 32);
        public static readonly Color Header = Color.FromArgb(20, 20, 22);
        public static readonly Color Panel = Color.FromArgb(42, 42, 46);
        public static readonly Color Text = Color.FromArgb(238, 238, 238);
        public static readonly Color Muted = Color.FromArgb(158, 158, 158);
        public static readonly Color Accent = Color.FromArgb(38, 198, 218);
        public static readonly Color Ok = Color.FromArgb(102, 187, 106);
        public static readonly Color Warn = Color.FromArgb(255, 183, 77);
        public static readonly Color Error = Color.FromArgb(239, 83, 80);

        // Bar colors follow Craftimizer's synthesis helper.
        public static readonly Color Progress = Color.FromArgb(112, 166, 46);
        public static readonly Color Quality = Color.FromArgb(66, 181, 176);
        public static readonly Color Cp = Color.FromArgb(161, 94, 191);
        public static readonly Color Durability = Color.FromArgb(33, 133, 237);

        public const string FontFamily = "Microsoft YaHei UI";
    }

    // Labeled value bar: "进展  1200 / 9300".
    internal sealed class StatBar : Control
    {
        private string _label = "";
        private int _value;
        private int _max;
        private bool _known;

        public Color BarColor { get; set; } = Theme.Accent;

        public StatBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Font = new Font(Theme.FontFamily, 8.25f);
            ForeColor = Theme.Text;
            BackColor = Theme.Panel;
        }

        public void SetValue(string label, int value, int max, bool known)
        {
            if (_label == label && _value == value && _max == max && _known == known) return;
            _label = label;
            _value = value;
            _max = max;
            _known = known;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (_known && _max > 0)
            {
                float ratio = Math.Max(0f, Math.Min(1f, _value / (float)_max));
                using (var brush = new SolidBrush(Color.FromArgb(150, BarColor)))
                {
                    g.FillRectangle(brush, 0, 0, Width * ratio, Height);
                }
            }
            var pad = (int)(4 * DeviceDpi / 96f);
            var rect = new Rectangle(pad, 0, Width - pad * 2, Height);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g, _label, Font, rect, ForeColor, flags | TextFormatFlags.Left);
            var text = _known ? (_max > 0 ? $"{_value} / {_max}" : _value.ToString()) : "-";
            TextRenderer.DrawText(g, text, Font, rect, ForeColor, flags | TextFormatFlags.Right);
        }
    }

    // Square action icon with a colored frame and a text fallback while the image loads.
    internal sealed class ActionIcon : Control
    {
        private Image _image;
        private string _fallback = "CZ";
        private Color _frame = Theme.Muted;

        public ActionIcon()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
            ForeColor = Theme.Accent;
            Font = new Font(Theme.FontFamily, 14f, FontStyle.Bold);
        }

        public void SetContent(Image image, string fallback, Color frame, Color fallbackColor)
        {
            _image = image;
            _fallback = fallback ?? "";
            _frame = frame;
            ForeColor = fallbackColor;
            Invalidate();
        }

        public void SetImage(Image image)
        {
            _image = image;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (_image != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(_image, new Rectangle(0, 0, Width, Height));
            }
            else
            {
                TextRenderer.DrawText(g, _fallback, Font, ClientRectangle, ForeColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
            using (var pen = new Pen(_frame, Math.Max(1f, DeviceDpi / 96f)))
            {
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
        }
    }
}
