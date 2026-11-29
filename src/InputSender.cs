using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Autocopy
{
    /// <summary>Synthesizes keystrokes and clicks. Everything sent here is tagged, so our hooks ignore it.</summary>
    internal static class InputSender
    {
        /// <summary>Marks every input we inject, so our own hooks can tell it from the user's.</summary>
        public static readonly UIntPtr Tag = (UIntPtr)0xA17C0F01UL;

        private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

        public static bool IsOurs(UIntPtr extraInfo)
        {
            return extraInfo == Tag;
        }

        private static bool IsDown(int vk)
        {
            return (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        /// <summary>Shift, Alt and Win must be released: with them Ctrl+C / Ctrl+V mean something else in many programs.</summary>
        public static bool ModifiersClear()
        {
            return !IsDown(VK_SHIFT) && !IsDown(VK_MENU) && !IsDown(VK_LWIN) && !IsDown(VK_RWIN);
        }

        /// <summary>Ctrl+C / Ctrl+V. If the user is physically holding Ctrl, it is not pressed and released again.</summary>
        public static void SendCtrlKey(ushort vk)
        {
            List<Native.INPUT> list = new List<Native.INPUT>(4);
            bool ctrlDown = IsDown(VK_CONTROL);
            if (!ctrlDown) list.Add(Key(VK_CONTROL, false));
            list.Add(Key(vk, false));
            list.Add(Key(vk, true));
            if (!ctrlDown) list.Add(Key(VK_CONTROL, true));
            Send(list, "Ctrl+" + vk);
        }

        /// <summary>A bare Alt tap: lets the current process activate another window (the usual SetForegroundWindow workaround).</summary>
        public static void TapAlt()
        {
            Native.keybd_event(VK_MENU, 0, 0, Tag);
            Native.keybd_event(VK_MENU, 0, Native.KEYEVENTF_KEYUP, Tag);
        }

        /// <summary>
        /// Brings a window to the front even when the foreground lock would refuse:
        /// the documented Alt-press workaround (press Alt, set the foreground, release Alt).
        /// </summary>
        public static void ForceForeground(IntPtr window)
        {
            if (window == IntPtr.Zero || Native.GetForegroundWindow() == window) return;
            Native.keybd_event(VK_MENU, 0, 0, Tag);
            Native.SetForegroundWindow(window);
            Native.keybd_event(VK_MENU, 0, Native.KEYEVENTF_KEYUP, Tag);
        }

        public static void Mouse(uint flags, string what)
        {
            Native.INPUT input = new Native.INPUT();
            input.type = Native.INPUT_MOUSE;
            input.u.mi.dwFlags = flags;
            input.u.mi.dwExtraInfo = Tag;
            Send(new List<Native.INPUT> { input }, what);
        }

        private static Native.INPUT Key(ushort vk, bool up)
        {
            Native.INPUT input = new Native.INPUT();
            input.type = Native.INPUT_KEYBOARD;
            input.u.ki.wVk = vk;
            input.u.ki.wScan = (ushort)Native.MapVirtualKey(vk, 0 /* MAPVK_VK_TO_VSC */);
            input.u.ki.dwFlags = up ? Native.KEYEVENTF_KEYUP : 0;
            input.u.ki.dwExtraInfo = Tag;
            return input;
        }

        private static void Send(List<Native.INPUT> list, string what)
        {
            uint sent = Native.SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(Native.INPUT)));
            if (sent != list.Count) Log.Write("SendInput(" + what + "): sent " + sent + " of " + list.Count);
        }
    }
}
