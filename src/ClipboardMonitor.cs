using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Autocopy
{
    /// <summary>Reading the clipboard safely (it may be locked by another program at any moment).</summary>
    internal static class ClipboardMonitor
    {
        /// <summary>Cheap check without opening the clipboard.</summary>
        public static bool HasText()
        {
            return Native.IsClipboardFormatAvailable(Native.CF_UNICODETEXT);
        }

        /// <summary>Returns false if the clipboard stayed busy; then text is null.</summary>
        public static bool TryGetText(out string text)
        {
            text = null;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    if (!Clipboard.ContainsText(TextDataFormat.UnicodeText)) return true;
                    text = Clipboard.GetText(TextDataFormat.UnicodeText);
                    return true;
                }
                catch (ExternalException) { Thread.Sleep(25); }
                catch (Exception ex) { Log.Error("clipboard get", ex); return false; }
            }
            return false;
        }

        public static bool SetText(string text)
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    Clipboard.SetText(text ?? "", TextDataFormat.UnicodeText);
                    return true;
                }
                catch (ExternalException) { Thread.Sleep(25); }
                catch (Exception ex) { Log.Error("clipboard set", ex); return false; }
            }
            return false;
        }

        /// <summary>First line of the text, collapsed and cut, for tooltips and cues.</summary>
        public static string MakePreview(string text, int max)
        {
            if (text == null) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            bool space = false;
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (sb.Length == 0) continue;
                    space = true;
                    continue;
                }
                if (space) { sb.Append(' '); space = false; if (sb.Length > max) break; }
                sb.Append(c);
                if (sb.Length > max) break;
            }
            string s = sb.ToString();
            if (s.Length > max) s = s.Substring(0, max - 1) + "…";
            return s;
        }

        /// <summary>Short description of the current clipboard content.</summary>
        public static string Preview()
        {
            if (HasText())
            {
                string text;
                if (ClipboardMonitor.TryGetText(out text) && text != null) return MakePreview(text, 60);
            }
            try
            {
                IDataObject data = Clipboard.GetDataObject();
                if (data != null)
                {
                    if (data.GetDataPresent(DataFormats.FileDrop))
                    {
                        string[] files = data.GetData(DataFormats.FileDrop) as string[];
                        return S.PreviewFiles(files == null ? 0 : files.Length);
                    }
                    if (data.GetDataPresent(DataFormats.Bitmap)) return S.PreviewImage;
                }
            }
            catch { }
            return S.PreviewNonText;
        }
    }

    /// <summary>Full copy of the clipboard (all global-memory formats), used to put it back after a forced copy.</summary>
    internal sealed class ClipboardSnapshot
    {
        private const long MaxFormatBytes = 64L * 1024 * 1024;
        private readonly List<KeyValuePair<uint, byte[]>> _data = new List<KeyValuePair<uint, byte[]>>();

        public int Count { get { return _data.Count; } }

        public static ClipboardSnapshot Capture(IntPtr owner)
        {
            ClipboardSnapshot snapshot = new ClipboardSnapshot();
            if (!OpenRetry(owner)) return snapshot;
            try
            {
                uint format = 0;
                while ((format = Native.EnumClipboardFormats(format)) != 0)
                {
                    if (IsHandleFormat(format)) continue; // bitmaps, metafiles: not stored as global memory
                    IntPtr h = Native.GetClipboardData(format);
                    if (h == IntPtr.Zero) continue;
                    ulong size = Native.GlobalSize(h).ToUInt64();
                    if (size == 0 || size > MaxFormatBytes) continue;
                    IntPtr p = Native.GlobalLock(h);
                    if (p == IntPtr.Zero) continue;
                    try
                    {
                        byte[] buffer = new byte[(int)size];
                        Marshal.Copy(p, buffer, 0, buffer.Length);
                        snapshot._data.Add(new KeyValuePair<uint, byte[]>(format, buffer));
                    }
                    finally { Native.GlobalUnlock(h); }
                }
            }
            catch (Exception ex) { Log.Error("clipboard capture", ex); }
            finally { Native.CloseClipboard(); }
            return snapshot;
        }

        public bool Restore(IntPtr owner)
        {
            if (_data.Count == 0) return false;
            if (!OpenRetry(owner)) return false;
            try
            {
                Native.EmptyClipboard();
                foreach (KeyValuePair<uint, byte[]> pair in _data)
                {
                    byte[] buffer = pair.Value;
                    IntPtr h = Native.GlobalAlloc(Native.GMEM_MOVEABLE, (UIntPtr)(ulong)buffer.Length);
                    if (h == IntPtr.Zero) continue;
                    IntPtr p = Native.GlobalLock(h);
                    if (p == IntPtr.Zero) { Native.GlobalFree(h); continue; }
                    Marshal.Copy(buffer, 0, p, buffer.Length);
                    Native.GlobalUnlock(h);
                    if (Native.SetClipboardData(pair.Key, h) == IntPtr.Zero) Native.GlobalFree(h);
                }
                return true;
            }
            catch (Exception ex) { Log.Error("clipboard restore", ex); return false; }
            finally { Native.CloseClipboard(); }
        }

        private static bool IsHandleFormat(uint format)
        {
            switch (format)
            {
                case 2:      // CF_BITMAP
                case 3:      // CF_METAFILEPICT
                case 9:      // CF_PALETTE
                case 10:     // CF_PENDATA
                case 14:     // CF_ENHMETAFILE
                case 0x80:   // CF_OWNERDISPLAY
                case 0x81:   // CF_DSPTEXT
                case 0x82:   // CF_DSPBITMAP
                case 0x83:   // CF_DSPMETAFILEPICT
                case 0x8E:   // CF_DSPENHMETAFILE
                    return true;
            }
            return false;
        }

        private static bool OpenRetry(IntPtr owner)
        {
            for (int i = 0; i < 10; i++)
            {
                if (Native.OpenClipboard(owner)) return true;
                Thread.Sleep(30);
            }
            return false;
        }
    }
}
