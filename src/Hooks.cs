using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Autocopy
{
    internal enum CopyReason { Drag, MultiClick, Keyboard }

    /// <summary>
    /// Low-level mouse and keyboard hooks plus the gesture state machines.
    /// Everything here runs on the UI thread (low-level hooks are delivered to the thread that installed them),
    /// and the hook procedures only make instant decisions: input is never synthesized from inside them,
    /// the controller is asked to do it later through events.
    /// </summary>
    internal sealed class GestureEngine : IDisposable
    {
        private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_ESCAPE = 0x1B, VK_V = 0x56;
        private const int VK_LBUTTON = 0x02, VK_MBUTTON = 0x04, VK_XBUTTON1 = 0x05, VK_XBUTTON2 = 0x06;
        private const int VK_PRIOR = 0x21, VK_NEXT = 0x22, VK_END = 0x23, VK_HOME = 0x24;
        private const int VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28, VK_A = 0x41;
        private const uint GA_ROOT = 2;

        private enum RState { None, Hold, Armed, Pass }

        // ---- questions the engine asks the controller (all on the UI thread) ----
        public Func<bool> InterceptRightClick;
        public Func<bool> LeftLongPressEnabled;
        public Func<bool> MiddlePasteEnabled;
        public Func<bool> DragCopyEnabled;
        public Func<bool> MultiClickCopyEnabled;
        public Func<bool> ClipboardHasText;

        public int DragThresholdPx = 6;
        public int LongPressMs = 2000;

        // ---- things the engine asks the controller to do ----
        public event Action<CopyReason> CopyGesture;
        public event Action CancelKeyboard;
        public event Action SelectionKey;
        /// <summary>Paste requested. The argument is the previous clipboard content captured when the
        /// button went down (null = paste the current clipboard, e.g. the middle button).</summary>
        public event Action<string> PasteGesture;
        public event Action BaseMenuGesture;
        /// <summary>Ctrl+V was intercepted while a fresh selection copy is pending: swap the clipboard first.</summary>
        public event Action PastePreviousCommand;
        /// <summary>true = "release to paste", false = "release for the base menu"; the string is the previous
        /// clipboard text captured when the button went down (null = paste the current clipboard).</summary>
        public event Action<bool, string> CueShow;
        public event Action CueHide;
        /// <summary>Replays a right click that was held back: down only (a drag follows) or a complete click.</summary>
        public event Action<bool> ReplayRight;
        /// <summary>Delivers a held-back left press: false = down only (a drag or a chord follows), true = a
        /// complete click. Deferred to the message loop — SendInput from inside a hook freezes the input.</summary>
        public event Action<bool> ReplayLeft;
        /// <summary>Controller query, safe to call from inside a hook: the text a paste right now would
        /// substitute, or null when there is no fresh selection copy.</summary>
        public Func<string> FreshPasteText;
        /// <summary>Any user input between the selection and the paste invalidates the fresh copy.</summary>
        public event Action ClearFreshPaste;

        public IntPtr LastUserHwnd { get; private set; }

        /// <summary>Root window under the cursor, refreshed whenever a button is pressed; read by the controller from inside the hook.</summary>
        public IntPtr CursorWindow { get; private set; }

        public int LastHookTick { get; private set; }

        private IntPtr _mouseHook, _keyboardHook;
        private Native.HookProc _mouseProc, _keyboardProc;
        private readonly Timer _leftTimer, _rightTimer;

        // left button
        private bool _leftDown, _leftMoved, _leftArmed;
        private bool _leftHeldBack;        // the application has not received this left button-down yet
        private string _leftPastePrevText; // the previous clipboard content captured when this press began
        private bool _swallowVUp;          // swallow the key-up matching an intercepted Ctrl+V
        private int _leftDownTick, _lastLeftDownTick, _clickCount;
        private Native.POINT _leftDownPt, _lastLeftDownPt;
        private IntPtr _lastForegroundSeen;

        // middle button (optional paste trigger)
        private bool _middleDown, _middleMoved;
        private Native.POINT _middleDownPt;

        // right button
        private RState _right = RState.None;
        private Native.POINT _rightDownPt;

        public GestureEngine()
        {
            _leftTimer = new Timer();
            _leftTimer.Tick += delegate { _leftTimer.Stop(); OnLeftLongPress(); };
            _rightTimer = new Timer();
            _rightTimer.Tick += delegate { _rightTimer.Stop(); OnRightLongPress(); };
        }

        // ------------------------------------------------------------------ installation

        public bool Install()
        {
            Uninstall();
            _mouseProc = MouseProc;
            _keyboardProc = KeyboardProc;
            IntPtr module = Marshal.GetHINSTANCE(typeof(GestureEngine).Module);
            _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, module, 0);
            _keyboardHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _keyboardProc, module, 0);
            if (_mouseHook == IntPtr.Zero || _keyboardHook == IntPtr.Zero)
            {
                Log.Write("hooks: install failed, error " + Marshal.GetLastWin32Error());
                Uninstall();
                return false;
            }
            LastHookTick = Environment.TickCount;
            Log.Write("hooks installed");
            return true;
        }

        private void Uninstall()
        {
            if (_mouseHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
            if (_keyboardHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_keyboardHook); _keyboardHook = IntPtr.Zero; }
        }

        public void Dispose()
        {
            Uninstall();
            _leftTimer.Dispose();
            _rightTimer.Dispose();
        }

        /// <summary>Pause, exit or similar: finish or hand back everything the engine is holding.</summary>
        public void AbortGestures()
        {
            if (_leftArmed) { _leftArmed = false; Raise(CueHide); }
            if (_leftHeldBack) { _leftHeldBack = false; Raise(ReplayLeft, false); }
            if (_right == RState.Hold || _right == RState.Armed) ReleaseDelayedRight();
            _leftTimer.Stop();
            _rightTimer.Stop();
            _leftDown = false;
            _middleDown = false;
            _leftPastePrevText = null;
            _swallowVUp = false;
            if (ClearFreshPaste != null) ClearFreshPaste();
        }

        // ------------------------------------------------------------------ hook procedures

        private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0) return Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            bool swallow = false;
            try
            {
                Native.MSLLHOOKSTRUCT ms = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                if (!InputSender.IsOurs(ms.dwExtraInfo))
                {
                    LastHookTick = Environment.TickCount;
                    swallow = OnMouse(wParam.ToInt32(), ms.pt);
                }
            }
            catch (Exception ex) { Log.Error("mouse hook", ex); }
            return swallow ? (IntPtr)1 : Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0) return Native.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
            bool swallow = false;
            try
            {
                int msg = wParam.ToInt32();
                if (msg == Native.WM_KEYDOWN || msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYDOWN || msg == Native.WM_SYSKEYUP)
                {
                    Native.KBDLLHOOKSTRUCT kb = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                    if (!InputSender.IsOurs(kb.dwExtraInfo))
                    {
                        LastHookTick = Environment.TickCount;
                        swallow = OnKey(msg, kb.vkCode);
                    }
                }
            }
            catch (Exception ex) { Log.Error("keyboard hook", ex); }
            return swallow ? (IntPtr)1 : Native.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        // ------------------------------------------------------------------ mouse

        private bool OnMouse(int msg, Native.POINT pt)
        {
            switch (msg)
            {
                case Native.WM_MOUSEMOVE: OnMouseMove(pt); return false;
                case Native.WM_LBUTTONDOWN: return OnLeftDown(pt); // held back while a selection copy is fresh
                case Native.WM_LBUTTONUP: return OnLeftUp();
                case Native.WM_RBUTTONDOWN: return OnRightDown(pt);
                case Native.WM_RBUTTONUP: return OnRightUp();
                case Native.WM_MBUTTONDOWN: return OnMiddleDown(pt);
                case Native.WM_MBUTTONUP: return OnMiddleUp();
                case Native.WM_XBUTTONDOWN:
                case Native.WM_XBUTTONUP:
                    if (_leftHeldBack) { _leftHeldBack = false; Raise(ReplayLeft, false); }
                    if (ClearFreshPaste != null) ClearFreshPaste();
                    if (_right == RState.Hold || _right == RState.Armed) ReleaseDelayedRight();
                    return false;
            }
            return false;
        }

        private void OnMouseMove(Native.POINT pt)
        {
            if (_leftDown && !_leftMoved && Distance(pt, _leftDownPt) >= DragThresholdPx)
            {
                _leftMoved = true;
                if (_leftArmed) CancelLeftLongPress();
                if (_leftHeldBack)
                {
                    // the press turns into a drag: hand the button-down to the application now
                    _leftHeldBack = false;
                    Raise(ReplayLeft, false);
                }
            }
            if (_middleDown && !_middleMoved && Distance(pt, _middleDownPt) >= DragThresholdPx) _middleMoved = true;
            if ((_right == RState.Hold || _right == RState.Armed) && Distance(pt, _rightDownPt) >= DragThresholdPx)
                ReleaseDelayedRight();
            TrackForeground();
        }

        /// <summary>Returns true when the press must not reach the application (held back for the
        /// replace-selection paste).</summary>
        private bool OnLeftDown(Native.POINT pt)
        {
            int now = Environment.TickCount;
            int dblTime = Native.GetDoubleClickTime();
            int dblRect = Native.GetSystemMetrics(Native.SM_CXDOUBLECLK);
            _clickCount = (now - _lastLeftDownTick <= dblTime && Distance(pt, _lastLeftDownPt) <= dblRect) ? _clickCount + 1 : 1;
            _lastLeftDownTick = now;
            _lastLeftDownPt = pt;

            _leftDown = true;
            _leftMoved = false;
            _leftDownPt = pt;
            _leftDownTick = now;

            if (_right == RState.Hold || _right == RState.Armed) ReleaseDelayedRight(); // a chord: do not hold anything back
            // Capture the previous clipboard content before this very click invalidates it.
            _leftPastePrevText = FreshPasteText != null ? FreshPasteText() : null;
            if (ClearFreshPaste != null) ClearFreshPaste();

            // With a fresh selection copy the press is held back: if it turns into the replace-selection
            // paste, the application must never see the button-down — it would collapse the selection
            // and the paste would insert instead of replace.
            _leftHeldBack = _leftPastePrevText != null && LeftLongPressEnabled != null && LeftLongPressEnabled();

            Raise(CancelKeyboard);
            TrackWindowAtCursor();
            if (LeftLongPressEnabled != null && LeftLongPressEnabled())
            {
                _leftTimer.Interval = LongPressMs;
                _leftTimer.Start();
            }
            if (Log.Enabled) Log.Write("left down: heldBack=" + _leftHeldBack);
            return _leftHeldBack;
        }

        private bool OnLeftUp()
        {
            bool wasDown = _leftDown;
            bool heldBack = _leftHeldBack;
            _leftDown = false;
            _leftHeldBack = false;
            _leftTimer.Stop();
            if (Log.Enabled) Log.Write("left up: moved=" + _leftMoved + " clicks=" + _clickCount + " heldBack=" + heldBack);

            if (_leftArmed)
            {
                _leftArmed = false;
                Raise(CueHide);
                if (wasDown && !_leftMoved) Raise(PasteGesture, _leftPastePrevText);
                _leftPastePrevText = null;
                return heldBack; // held back: the application never saw the press, swallow the orphan up too
            }

            if (heldBack)
            {
                // a quick click (or the first click of a double click): deliver it, late but complete
                Raise(ReplayLeft, true);
                _leftPastePrevText = null;
                if (!wasDown) return true;
                if (_leftMoved)
                {
                    if (DragCopyEnabled != null && DragCopyEnabled()) Raise(CopyGesture, CopyReason.Drag);
                }
                else if (_clickCount >= 2)
                {
                    if (MultiClickCopyEnabled != null && MultiClickCopyEnabled()) Raise(CopyGesture, CopyReason.MultiClick);
                }
                return true; // our own down+up pair was injected, the real up stays swallowed
            }

            _leftPastePrevText = null;
            if (!wasDown) return false;
            if (_leftMoved)
            {
                if (DragCopyEnabled != null && DragCopyEnabled()) Raise(CopyGesture, CopyReason.Drag);
            }
            else if (_clickCount >= 2)
            {
                if (MultiClickCopyEnabled != null && MultiClickCopyEnabled()) Raise(CopyGesture, CopyReason.MultiClick);
            }
            return false;
        }

        private void OnLeftLongPress()
        {
            if (!_leftDown || _leftMoved || _leftArmed) return;
            if (LeftLongPressEnabled == null || !LeftLongPressEnabled()) return;
            if (_leftPastePrevText == null && ClipboardHasText != null && !ClipboardHasText()) return; // nothing to paste: do not arm
            _leftArmed = true;
            Raise(CueShow, true, _leftPastePrevText);
        }

        private void CancelLeftLongPress()
        {
            _leftTimer.Stop();
            _leftArmed = false;
            _leftPastePrevText = null;
            Raise(CueHide);
        }

        private bool OnMiddleDown(Native.POINT pt)
        {
            if (_leftHeldBack) { _leftHeldBack = false; Raise(ReplayLeft, false); }
            if (ClearFreshPaste != null) ClearFreshPaste();
            if (_right == RState.Hold || _right == RState.Armed) { ReleaseDelayedRight(); return false; }
            if (_leftDown || MiddlePasteEnabled == null || !MiddlePasteEnabled()) return false;
            _middleDown = true;
            _middleMoved = false;
            _middleDownPt = pt;
            return true; // swallowed, so autoscroll and the like do not start
        }

        private bool OnMiddleUp()
        {
            if (!_middleDown) return false;
            _middleDown = false;
            if (!_middleMoved) Raise(PasteGesture, null);
            return true;
        }

        /// <summary>
        /// The right click is held back to tell a click from a long press: it is replayed on release
        /// when the button was released early, and never replayed when the long press wins.
        /// </summary>
        private bool OnRightDown(Native.POINT pt)
        {
            if (_leftHeldBack) { _leftHeldBack = false; Raise(ReplayLeft, false); } // a chord: the app learns about the left press now
            if (ClearFreshPaste != null) ClearFreshPaste();
            Raise(CancelKeyboard);
            TrackWindowAtCursor();
            if (_right != RState.None) { _right = RState.Pass; return false; }
            if (_leftDown || _middleDown || KeyDown(VK_LBUTTON) || KeyDown(VK_MBUTTON) || KeyDown(VK_XBUTTON1) || KeyDown(VK_XBUTTON2))
            {
                _right = RState.Pass;
                return false;
            }
            if (InterceptRightClick == null || !InterceptRightClick())
            {
                _right = RState.Pass;
                return false;
            }
            _right = RState.Hold;
            _rightDownPt = pt;
            _rightTimer.Interval = LongPressMs;
            _rightTimer.Start();
            return true;
        }

        private bool OnRightUp()
        {
            _rightTimer.Stop();
            switch (_right)
            {
                case RState.Hold:
                    _right = RState.None;
                    Raise(ReplayRight, false); // a normal click: the program shows its own menu
                    return true;
                case RState.Armed:
                    _right = RState.None;
                    Raise(CueHide);
                    Raise(BaseMenuGesture);
                    return true;
                default:
                    _right = RState.None;
                    return false;
            }
        }

        private void OnRightLongPress()
        {
            if (_right != RState.Hold) return;
            _right = RState.Armed;
            Raise(CueShow, false, null);
        }

        /// <summary>Gives the held-back press back to the program: the rest of the gesture passes through unchanged.</summary>
        private void ReleaseDelayedRight()
        {
            _rightTimer.Stop();
            if (_right == RState.Armed) Raise(CueHide);
            _right = RState.Pass;
            Raise(ReplayRight, true);
        }

        // ------------------------------------------------------------------ keyboard

        /// <summary>Returns true when the key must not reach the application (an intercepted paste).</summary>
        private bool OnKey(int msg, uint vk)
        {
            bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
            if (!down)
            {
                if (_swallowVUp && vk == VK_V) { _swallowVUp = false; return true; }
                return false;
            }

            if (vk == VK_ESCAPE)
            {
                CancelLeftLongPress();
                if (_leftHeldBack) { _leftHeldBack = false; Raise(ReplayLeft, false); } // the app gets its press, the release follows
                if (_right == RState.Hold || _right == RState.Armed) ReleaseDelayedRight();
                Raise(CancelKeyboard);
                Raise(ClearFreshPaste);
                return false;
            }
            if (IsModifier(vk)) return false;

            bool ctrl = KeyDown(VK_CONTROL), shift = KeyDown(VK_SHIFT), alt = KeyDown(VK_MENU);
            bool win = KeyDown(VK_LWIN) || KeyDown(VK_RWIN);
            if (ctrl && !shift && !alt && !win && vk == VK_V && !_leftDown)
            {
                if (_swallowVUp) return true; // key repeat of the intercepted paste
                if (FreshPasteText != null && FreshPasteText() != null)
                {
                    _swallowVUp = true;
                    Raise(CancelKeyboard); // stops a pending keyboard-selection copy, keeps the fresh state
                    Raise(PastePreviousCommand);
                    return true; // the real keystroke is replaced by ours after the clipboard is swapped
                }
            }
            if (IsSelectionKey(vk, ctrl, shift, alt))
            {
                Raise(SelectionKey);
                Raise(ClearFreshPaste);
                TrackForeground();
                return false;
            }
            Raise(CancelKeyboard);
            Raise(ClearFreshPaste);
            TrackForeground();
            return false;
        }

        private static bool IsModifier(uint vk)
        {
            switch (vk)
            {
                case VK_SHIFT: case VK_CONTROL: case VK_MENU: case VK_LWIN: case VK_RWIN:
                case 0xA0: case 0xA1: case 0xA2: case 0xA3: case 0xA4: case 0xA5:
                    return true;
            }
            return false;
        }

        /// <summary>Shift+arrows / Home / End / PgUp / PgDn (with or without Ctrl) and Ctrl+A.</summary>
        private static bool IsSelectionKey(uint vk, bool ctrl, bool shift, bool alt)
        {
            if (alt) return false;
            if (vk == VK_A && ctrl && !shift) return true;
            if (!shift) return false;
            switch (vk)
            {
                case VK_PRIOR: case VK_NEXT: case VK_END: case VK_HOME:
                case VK_LEFT: case VK_UP: case VK_RIGHT: case VK_DOWN:
                    return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>The window the user works in: any application window except ours and the shell surfaces.</summary>
        public void TrackForeground()
        {
            IntPtr foreground = Native.GetForegroundWindow();
            if (foreground == _lastForegroundSeen) return;
            _lastForegroundSeen = foreground;
            ConsiderUserWindow(foreground);
        }

        private void TrackWindowAtCursor()
        {
            Native.POINT p;
            if (!Native.GetCursorPos(out p)) return;
            IntPtr window = Native.WindowFromPoint(p);
            if (window == IntPtr.Zero) return;
            IntPtr root = Native.GetAncestor(window, GA_ROOT);
            CursorWindow = root;
            ConsiderUserWindow(root);
        }

        private void ConsiderUserWindow(IntPtr window)
        {
            if (window == IntPtr.Zero) return;
            WinInfo info = Foreground.Describe(window);
            if (info == null || info.IsOurs || Foreground.IsShell(info)) return;
            LastUserHwnd = window;
        }

        private static bool KeyDown(int vk)
        {
            return (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        private static int Distance(Native.POINT a, Native.POINT b)
        {
            int dx = a.X - b.X, dy = a.Y - b.Y;
            return (int)Math.Sqrt(dx * dx + dy * dy);
        }

        private void Raise(Action handler)
        {
            if (handler != null) handler();
        }

        private void Raise<T>(Action<T> handler, T arg)
        {
            if (handler != null) handler(arg);
        }

        private void Raise<T1, T2>(Action<T1, T2> handler, T1 arg1, T2 arg2)
        {
            if (handler != null) handler(arg1, arg2);
        }
    }
}
