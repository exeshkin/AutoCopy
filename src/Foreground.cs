using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Autocopy
{
    /// <summary>What we know about a top-level window.</summary>
    internal sealed class WinInfo
    {
        public IntPtr Hwnd;
        public uint ProcessId;
        public string Exe;
        public string Class;
        public bool IsOurs;
    }

    internal static class Foreground
    {
        private const uint GA_ROOT = 2;
        private static readonly Dictionary<IntPtr, WinInfo> Cache = new Dictionary<IntPtr, WinInfo>();
        private static readonly Dictionary<uint, bool> ElevatedCache = new Dictionary<uint, bool>();
        private static readonly string[] ShellClasses =
        {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow",
            "Shell_CharmBar", "Shell_Flyout", "MultitaskingViewFrame", "Xaml_WindowedPopupClass",
            "#32768", "#32770", "Tooltips_class32", // popup menus, dialogs, tooltips
        };
        private static readonly uint OurPid = (uint)Process.GetCurrentProcess().Id;

        /// <summary>Describes the top-level window that owns hwnd (or hwnd itself if it is top-level).</summary>
        public static WinInfo Describe(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd)) return null;
            hwnd = Native.GetAncestor(hwnd, GA_ROOT);

            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);

            WinInfo info;
            if (Cache.TryGetValue(hwnd, out info) && info.ProcessId == pid) return info;

            info = new WinInfo();
            info.Hwnd = hwnd;
            info.ProcessId = pid;
            info.Exe = GetExeName(pid) ?? ("pid:" + pid);
            info.Class = GetClassName(hwnd) ?? "";
            info.IsOurs = pid == OurPid;
            if (Cache.Count > 512) Cache.Clear();
            Cache[hwnd] = info;
            return info;
        }

        public static bool IsExcluded(WinInfo w, Settings s)
        {
            if (w == null) return false;
            foreach (string p in s.ExcludeProcesses)
                if (string.Equals(p, w.Exe, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (string c in s.ExcludeClasses)
                if (string.Equals(c, w.Class, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static bool IsRemote(WinInfo w, Settings s)
        {
            return w != null && s.RemoteProcesses.Contains(w.Exe);
        }

        /// <summary>Taskbar, desktop and similar surfaces: not a target for paste or "save to base".</summary>
        public static bool IsShell(WinInfo w)
        {
            if (w == null) return false;
            foreach (string c in ShellClasses)
                if (string.Equals(c, w.Class, StringComparison.OrdinalIgnoreCase)) return true;
            if (w.Class.StartsWith("Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase) ||
                w.Class.StartsWith("Xaml_WindowedPopupClass", StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        /// <summary>True if the process runs elevated (as administrator). Unknown → false.</summary>
        public static bool IsElevated(WinInfo w)
        {
            if (w == null) return false;
            bool value;
            if (ElevatedCache.TryGetValue(w.ProcessId, out value)) return value;
            value = QueryElevation(w.ProcessId);
            if (ElevatedCache.Count > 256) ElevatedCache.Clear();
            ElevatedCache[w.ProcessId] = value;
            return value;
        }

        private static bool QueryElevation(uint pid)
        {
            IntPtr process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (process == IntPtr.Zero) return false;
            try
            {
                IntPtr token;
                if (!Native.OpenProcessToken(process, Native.TOKEN_QUERY, out token)) return false;
                try
                {
                    Native.TOKEN_ELEVATION elevation;
                    int len;
                    return Native.GetTokenInformation(token, Native.TokenElevation, out elevation, Marshal.SizeOf(typeof(Native.TOKEN_ELEVATION)), out len)
                        && elevation.TokenIsElevated != 0;
                }
                finally { Native.CloseHandle(token); }
            }
            finally { Native.CloseHandle(process); }
        }

        private static string GetExeName(uint pid)
        {
            if (pid == 0) return null;
            IntPtr process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (process == IntPtr.Zero) return null;
            try
            {
                StringBuilder sb = new StringBuilder(1024);
                uint size = (uint)sb.Capacity;
                if (!Native.QueryFullProcessImageName(process, 0, sb, ref size)) return null;
                string path = sb.ToString();
                int slash = path.LastIndexOfAny(new[] { '\\', '/' });
                return slash >= 0 ? path.Substring(slash + 1) : path;
            }
            finally { Native.CloseHandle(process); }
        }

        private static string GetClassName(IntPtr hwnd)
        {
            StringBuilder sb = new StringBuilder(256);
            int n = Native.GetClassName(hwnd, sb, sb.Capacity);
            return n > 0 ? sb.ToString() : "";
        }
    }
}
