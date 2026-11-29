using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Autocopy
{
    internal enum IconKind { Normal, Paused, Copied }

    internal static class Gfx
    {
        /// <summary>A rounded rectangle path; the corners have the given diameter.</summary>
        public static GraphicsPath RoundedRect(RectangleF rect, float diameter)
        {
            float d = Math.Min(diameter, Math.Min(rect.Width, rect.Height));
            GraphicsPath path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal static class Icons
    {
        private static readonly Dictionary<string, Icon> Cache = new Dictionary<string, Icon>();

        /// <summary>Icons are created once and kept for the lifetime of the process (the handles are never released).</summary>
        public static Icon Get(IconKind kind, int size)
        {
            if (size < 16) size = 16;
            string key = (int)kind + ":" + size;
            Icon icon;
            if (!Cache.TryGetValue(key, out icon))
            {
                using (Bitmap bitmap = Draw(kind, size)) icon = ToIcon(bitmap);
                Cache[key] = icon;
            }
            return icon;
        }

        /// <summary>The picture of Autocopy.ico, in three colours.</summary>
        public static Bitmap Draw(IconKind kind, int size)
        {
            Bitmap bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float u = size / 16f;
                Color from, to, clip;
                if (kind == IconKind.Paused)
                {
                    from = Color.FromArgb(150, 150, 150);
                    to = Color.FromArgb(105, 105, 105);
                    clip = Color.FromArgb(95, 95, 95);
                }
                else if (kind == IconKind.Copied)
                {
                    from = Color.FromArgb(34, 197, 94);
                    to = Color.FromArgb(5, 150, 105);
                    clip = Color.FromArgb(4, 120, 87);
                }
                else
                {
                    from = Color.FromArgb(37, 99, 235);
                    to = Color.FromArgb(13, 148, 136);
                    clip = Color.FromArgb(30, 64, 175);
                }

                RectangleF background = new RectangleF(0.5f * u, 0.5f * u, 15f * u, 15f * u);
                using (GraphicsPath path = Gfx.RoundedRect(background, 3.5f * u))
                using (LinearGradientBrush brush = new LinearGradientBrush(background, from, to, 45f))
                    g.FillPath(brush, path);

                RectangleF page = new RectangleF(4.5f * u, 4.5f * u, 7f * u, 9f * u);
                using (GraphicsPath path = Gfx.RoundedRect(page, 1.2f * u))
                using (SolidBrush brush = new SolidBrush(Color.White))
                    g.FillPath(brush, path);

                RectangleF clipRect = new RectangleF(6f * u, 2.5f * u, 4f * u, 3f * u);
                using (GraphicsPath path = Gfx.RoundedRect(clipRect, 1.2f * u))
                using (SolidBrush brush = new SolidBrush(clip))
                    g.FillPath(brush, path);

                if (kind == IconKind.Copied)
                {
                    // a check mark instead of the text lines
                    PointF[] mark =
                    {
                        new PointF(5.8f * u, 9.2f * u), new PointF(7.4f * u, 10.8f * u), new PointF(10.4f * u, 7.0f * u),
                    };
                    using (Pen pen = new Pen(Color.FromArgb(21, 128, 61), Math.Max(1.6f, 1.5f * u)))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;
                        g.DrawLines(pen, mark);
                    }
                }
                else if (size >= 24)
                {
                    using (Pen pen = new Pen(Color.FromArgb(148, 163, 184), Math.Max(1f, 0.9f * u)))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawLine(pen, 6f * u, 7.8f * u, 10f * u, 7.8f * u);
                        g.DrawLine(pen, 6f * u, 9.8f * u, 9f * u, 9.8f * u);
                    }
                }
            }
            return bitmap;
        }

        public static Icon ToIcon(Bitmap bitmap)
        {
            IntPtr handle = bitmap.GetHicon();
            return handle == IntPtr.Zero ? SystemIcons.Application : Icon.FromHandle(handle);
        }
    }
}
