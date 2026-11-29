using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Autocopy
{
    /// <summary>A small pill near the cursor ("release to paste"). It never takes focus or the mouse.</summary>
    internal sealed class CueForm : Form
    {
        private const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8, WS_EX_NOACTIVATE = 0x08000000;
        private const TextFormatFlags TextStyle = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        // The corners are cut out by a transparency colour key. Black is used as the key, so the anti-aliased
        // edge of the pill blends towards black and looks like a soft shadow instead of a coloured fringe.
        private static readonly Color KeyColor = Color.Black;
        private static readonly Color PillColor = Color.FromArgb(37, 41, 48);

        private string _text = "";

        public CueForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = KeyColor;
            TransparencyKey = KeyColor;
            DoubleBuffered = true;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE;
                cp.Parent = IntPtr.Zero;
                return cp;
            }
        }

        public void ShowCue(string text)
        {
            _text = text ?? "";
            Size textSize = TextRenderer.MeasureText(_text, Font, new Size(int.MaxValue, int.MaxValue), TextStyle);
            int width = textSize.Width + 28, height = textSize.Height + 10;
            Size = new Size(width, height);

            Point cursor = Cursor.Position;
            Rectangle area = Screen.FromPoint(cursor).WorkingArea;
            int x = cursor.X + 18, y = cursor.Y + 26;
            if (x + width > area.Right) x = cursor.X - width - 14;
            if (y + height > area.Bottom) y = cursor.Y - height - 14;
            if (x < area.Left) x = area.Left;
            if (y < area.Top) y = area.Top;
            Location = new Point(x, y);

            if (!Visible) Show();
            else { Invalidate(); Update(); }
        }

        public void HideCue()
        {
            if (Visible) Hide();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // Composed on a bitmap, so that the anti-aliasing of the text blends with the pill colour,
            // not with the transparency key.
            using (Bitmap buffer = new Bitmap(Math.Max(1, Width), Math.Max(1, Height)))
            using (Graphics g = Graphics.FromImage(buffer))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(KeyColor);
                Rectangle outer = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath path = Gfx.RoundedRect(outer, outer.Height))
                using (SolidBrush brush = new SolidBrush(PillColor))
                    g.FillPath(brush, path);

                Rectangle textRect = new Rectangle(14, 0, Width - 28, Height);
                TextRenderer.DrawText(g, _text, Font, textRect, Color.White, PillColor, TextStyle);
                e.Graphics.DrawImageUnscaled(buffer, 0, 0);
            }
        }
    }
}
