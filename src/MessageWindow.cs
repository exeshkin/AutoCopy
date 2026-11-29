using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Autocopy
{
    /// <summary>
    /// Hidden Win32 window that receives clipboard notifications, hotkeys, commands from second
    /// instances and messages deferred out of the hook procedures. Built on raw RegisterClassEx /
    /// CreateWindowEx: NativeWindow refuses to register a custom class name under .NET Framework.
    /// </summary>
    internal sealed class MessageWindow : IDisposable
    {
        private static readonly Native.WndProcDelegate Proc = Callback;
        private static bool _classRegistered;
        private static GCHandle _ownerRef;

        private IntPtr _hwnd;
        private readonly TrayContext _owner;

        public MessageWindow(TrayContext owner)
        {
            _owner = owner;
            _ownerRef = GCHandle.Alloc(owner);

            if (!_classRegistered)
            {
                Native.WNDCLASSEX wc = new Native.WNDCLASSEX();
                wc.cbSize = (uint)Marshal.SizeOf(typeof(Native.WNDCLASSEX));
                wc.style = 0;
                wc.lpfnWndProc = Proc;
                wc.hInstance = Native.GetModuleHandle(null);
                wc.lpszClassName = Program.WindowClass;
                ushort atom = Native.RegisterClassEx(ref wc);
                if (atom == 0)
                {
                    // 1410 = class already exists, which is fine (another app domain or a restart)
                    int error = Marshal.GetLastWin32Error();
                    if (error != 1410) throw new Win32Exception(error, "RegisterClassEx(" + Program.WindowClass + ")");
                }
                _classRegistered = true;
            }

            _hwnd = Native.CreateWindowEx(0, Program.WindowClass, "Autocopy", 0,
                0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, Native.GetModuleHandle(null), IntPtr.Zero);
            if (_hwnd == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowEx(message window)");
        }

        public IntPtr Handle
        {
            get { return _hwnd; }
        }

        private static IntPtr Callback(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam)
        {
            TrayContext owner = _ownerRef.IsAllocated ? (TrayContext)_ownerRef.Target : null;
            if (owner != null) owner.OnMessage(msg, wParam, lParam);
            return Native.DefWindowProc(hwnd, msg, wParam, lParam);
        }

        public void Dispose()
        {
            if (_hwnd != IntPtr.Zero)
            {
                Native.DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }
            if (_ownerRef.IsAllocated) _ownerRef.Free();
        }
    }
}
