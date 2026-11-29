using System;
using System.Windows.Forms;

namespace Autocopy
{
    /// <summary>
    /// Everything Autocopy does to other programs: auto-copy, paste, save to the base, paste from the base.
    /// Runs on the UI thread. Input is only ever sent from timers, never from inside a hook procedure.
    /// </summary>
    internal sealed class ActionController
    {
        private enum SavePhase { None, Activating, WaitingClipboard }

        private sealed class PendingCopy
        {
            public IntPtr Hwnd;
            public CopyReason Reason;
            public bool Remote, Sent;
            public int Retries;
            public uint SequenceBefore;
            public string Exe;
            public string PreText; // the clipboard text before our forced Ctrl+C
        }

        /// <summary>The clipboard content before the most recent auto-copy. A paste issued right after
        /// the selection ("select what to replace, then paste") substitutes this.</summary>
        private sealed class FreshCopy
        {
            public string Text;
            public uint Sequence;
            public IntPtr Window;
        }

        private FreshCopy _fresh;

        /// <summary>Mirrors the pause state of the tray context.</summary>
        public bool Paused;

        private readonly Settings _settings;
        private readonly GestureEngine _engine;
        private readonly Snippets _base;
        private readonly Timer _sendTimer, _waitTimer, _settleTimer, _keyboardIdleTimer, _deferTimer, _pasteTimer, _saveTimer;

        private PendingCopy _pending;
        private int _pasteRetries, _saveRetries;
        private IntPtr _pasteTarget;
        private SavePhase _savePhase;
        private IntPtr _saveTarget;
        private ClipboardSnapshot _snapshot;

        /// <summary>Handle of our message window: clipboard access needs a window.</summary>
        public Func<IntPtr> MessageWindow;

        /// <summary>An auto-copy succeeded; the argument is a short preview of what was copied.</summary>
        public event Action<string> Copied;

        /// <summary>Tell the user something (balloon).</summary>
        public event Action<string> Notify;

        public ActionController(Settings settings, GestureEngine engine, Snippets baseStore)
        {
            _settings = settings;
            _engine = engine;
            _base = baseStore;

            _sendTimer = new Timer();
            _sendTimer.Tick += delegate { _sendTimer.Stop(); SendCopy(); };
            _waitTimer = new Timer();
            _waitTimer.Tick += delegate { _waitTimer.Stop(); FinishCopy(); };
            _settleTimer = new Timer();
            _settleTimer.Tick += delegate { _settleTimer.Stop(); OnSettle(); };
            _keyboardIdleTimer = new Timer();
            _keyboardIdleTimer.Tick += delegate { _keyboardIdleTimer.Stop(); ScheduleCopy(CopyReason.Keyboard); };
            _deferTimer = new Timer();
            _deferTimer.Tick += delegate { _deferTimer.Stop(); PasteNow(); };
            _pasteTimer = new Timer();
            _pasteTimer.Tick += delegate { _pasteTimer.Stop(); PasteStep(); };
            _saveTimer = new Timer();
            _saveTimer.Tick += delegate { _saveTimer.Stop(); SaveStep(); };
        }

        public Snippets Base
        {
            get { return _base; }
        }

        // ------------------------------------------------------------------ auto-copy

        /// <summary>A selection gesture has just completed: copy after a short delay.</summary>
        public void ScheduleCopy(CopyReason reason)
        {
            if (!_settings.AutoCopyEnabled) return;
            if (reason == CopyReason.Keyboard && !_settings.KeyboardSelection) return;

            IntPtr foreground = Native.GetForegroundWindow();
            if (foreground == IntPtr.Zero) return;
            WinInfo window = Foreground.Describe(foreground);
            if (window == null || window.IsOurs) return;
            if (Log.Enabled) Log.Write("copy (" + reason + "): scheduled, foreground " + window.Exe + " [" + window.Class + "]");
            if (Foreground.IsExcluded(window, _settings))
            {
                Log.Write("copy (" + reason + ") skipped, excluded: " + window.Exe);
                return;
            }

            PendingCopy pending = new PendingCopy();
            pending.Hwnd = foreground;
            pending.Exe = window.Exe;
            pending.Reason = reason;
            pending.Remote = Foreground.IsRemote(window, _settings);
            _pending = pending; // a newer gesture replaces the previous one
            Start(_sendTimer, pending.Remote ? _settings.RemoteSendDelayMs : _settings.SendDelayMs);
        }

        private void SendCopy()
        {
            PendingCopy pending = _pending;
            if (pending == null || pending.Sent) return;

            if (Native.GetForegroundWindow() != pending.Hwnd)
            {
                _pending = null;
                Log.Write("copy (" + pending.Reason + ") cancelled: focus moved");
                return;
            }
            if (!InputSender.ModifiersClear())
            {
                // Shift or Alt is still held (typical after Shift+arrows): give the user time to release it
                if (++pending.Retries <= (pending.Reason == CopyReason.Keyboard ? 150 : 25))
                {
                    Start(_sendTimer, 20);
                    return;
                }
                _pending = null;
                Log.Write("copy (" + pending.Reason + ") cancelled: Shift/Alt still down");
                return;
            }

            pending.SequenceBefore = Native.GetClipboardSequenceNumber();
            string preText;
            pending.PreText = ClipboardMonitor.TryGetText(out preText) ? preText : null;
            pending.Sent = true;
            InputSender.SendCtrlKey('C');
            Log.Write("copy (" + pending.Reason + "): Ctrl+C sent to " + pending.Exe);
            Start(_waitTimer, pending.Remote ? _settings.RemoteCopyTimeoutMs : _settings.CopyTimeoutMs);
        }

        /// <summary>WM_CLIPBOARDUPDATE. The clipboard often changes several times in a row: wait until it settles.</summary>
        public void OnClipboardUpdate()
        {
            if ((_pending != null && _pending.Sent) || _savePhase == SavePhase.WaitingClipboard) Start(_settleTimer, 120);
        }

        private void OnSettle()
        {
            if (_pending != null && _pending.Sent)
            {
                _waitTimer.Stop();
                FinishCopy();
            }
            if (_savePhase == SavePhase.WaitingClipboard)
            {
                _saveTimer.Stop();
                ReadSavedText();
            }
        }

        private void FinishCopy()
        {
            PendingCopy pending = _pending;
            if (pending == null) return;
            _pending = null;

            if (Native.GetClipboardSequenceNumber() == pending.SequenceBefore)
            {
                _fresh = null; // nothing was copied: the old content is still on the clipboard
                Log.Write("copy (" + pending.Reason + "): nothing was selected -> " + pending.Exe);
                return;
            }
            if (pending.PreText != null)
            {
                FreshCopy fresh = new FreshCopy();
                fresh.Text = pending.PreText;
                fresh.Sequence = Native.GetClipboardSequenceNumber();
                fresh.Window = pending.Hwnd;
                _fresh = fresh;
            }
            else
            {
                _fresh = null; // the clipboard held no text before the copy: nothing to fall back to
            }
            string preview = ClipboardMonitor.Preview();
            Log.Write("copy (" + pending.Reason + "): " + preview + " <- " + pending.Exe);
            Action<string> handler = Copied;
            if (handler != null) handler(preview);
        }

        /// <summary>A selection key was pressed (Shift+arrows, Ctrl+A): copy after a pause.</summary>
        public void OnSelectionKey()
        {
            if (_settings.AutoCopyEnabled && _settings.KeyboardSelection) Start(_keyboardIdleTimer, _settings.KeyboardIdleMs);
        }

        /// <summary>A key that does not select anything, or a click: the user moved on.</summary>
        public void CancelKeyboard()
        {
            _keyboardIdleTimer.Stop();
            CancelPendingCopy();
        }

        public void CancelPendingCopy()
        {
            if (_pending != null && !_pending.Sent)
            {
                _pending = null;
                _sendTimer.Stop();
            }
        }

        /// <summary>The text a paste issued right now would substitute, or null when there is no
        /// fresh selection copy. Called from the hook procedures: must stay fast.</summary>
        public string FreshPasteText()
        {
            FreshCopy fresh = _fresh;
            if (fresh == null) return null;
            if (!_settings.PastePrevious || Paused) return null;
            if (Native.GetClipboardSequenceNumber() != fresh.Sequence) return null; // the clipboard changed since
            if (Native.GetForegroundWindow() != fresh.Window) return null;
            return fresh.Text;
        }

        /// <summary>Any user input between the selection and the paste invalidates the fresh copy.</summary>
        public void ClearFresh()
        {
            _fresh = null;
        }

        /// <summary>Restores the previous clipboard content and pastes it. capturedText comes from the
        /// long-press gesture (captured when the button went down); null means the Ctrl+V path, which
        /// still finds the live state.</summary>
        public void PastePreviousNow(string capturedText)
        {
            string text = capturedText;
            if (text == null)
            {
                FreshCopy fresh = _fresh;
                _fresh = null;
                if (fresh != null && Native.GetClipboardSequenceNumber() == fresh.Sequence) text = fresh.Text;
            }
            else
            {
                _fresh = null;
            }
            if (text != null)
            {
                Log.Write("paste previous: " + ClipboardMonitor.MakePreview(text, 40));
                if (!ClipboardMonitor.SetText(text)) NotifyUser(S.ClipboardBusy);
            }
            PasteNow();
        }

        // ------------------------------------------------------------------ paste

        /// <summary>Paste into the active window (long press of the left or middle button).</summary>
        public void PasteNow()
        {
            IntPtr foreground = Native.GetForegroundWindow();
            if (foreground == IntPtr.Zero) return;
            WinInfo window = Foreground.Describe(foreground);
            if (window == null || window.IsOurs) return;

            if (!InputSender.ModifiersClear())
            {
                if (++_pasteRetries <= 25)
                {
                    Start(_deferTimer, 20);
                    return;
                }
                _pasteRetries = 0;
                Log.Write("paste cancelled: Shift/Alt still down");
                return;
            }
            _pasteRetries = 0;
            InputSender.SendCtrlKey('V');
            Log.Write("paste: Ctrl+V sent to " + window.Exe);
        }

        /// <summary>Puts the snippet on the clipboard and pastes it into the user's window.</summary>
        public void PasteSnippet(SnippetItem item)
        {
            if (item == null) return;
            if (!ClipboardMonitor.SetText(item.Text))
            {
                NotifyUser(S.ClipboardBusy);
                return;
            }

            IntPtr target = _engine.LastUserHwnd;
            if (target == IntPtr.Zero || !Native.IsWindow(target) || !Activate(target))
            {
                NotifyUser(S.CantActivate);
                return;
            }
            Log.Write("paste from base: " + item.Title + " -> " + target.ToInt64());
            _pasteTarget = target;
            _pasteRetries = 0;
            Start(_pasteTimer, 150);
        }

        private void PasteStep()
        {
            if (Native.GetForegroundWindow() != _pasteTarget)
            {
                NotifyUser(S.CantActivate);
                return;
            }
            if (!InputSender.ModifiersClear())
            {
                if (++_pasteRetries <= 40)
                {
                    Start(_pasteTimer, 25);
                    return;
                }
            }
            _pasteRetries = 0;
            PasteNow();
        }

        // ------------------------------------------------------------------ base

        /// <summary>Saves what is selected in the user's window right now, not merely what is on the clipboard.</summary>
        public void SaveToBase()
        {
            if (_savePhase != SavePhase.None) return;

            IntPtr target = _engine.LastUserHwnd;
            WinInfo window = (target != IntPtr.Zero && Native.IsWindow(target)) ? Foreground.Describe(target) : null;

            // Ctrl+C would interrupt something in an excluded program (a terminal), and without a window there is
            // nothing to select from: in both cases the clipboard is taken as it is.
            if (window == null || window.IsOurs || Foreground.IsExcluded(window, _settings) || Foreground.IsShell(window))
            {
                string current;
                CompleteSave(ClipboardMonitor.TryGetText(out current) ? current : null);
                return;
            }

            _snapshot = ClipboardSnapshot.Capture(Window());
            if (!Activate(target))
            {
                RestoreSnapshot();
                NotifyUser(S.CantActivate);
                return;
            }
            Log.Write("save: activating " + window.Exe);
            _saveTarget = target;
            _saveRetries = 0;
            _savePhase = SavePhase.Activating;
            Start(_saveTimer, 150);
        }

        private void SaveStep()
        {
            if (_savePhase == SavePhase.None) return;

            if (_savePhase == SavePhase.WaitingClipboard) // timed out: the program copied nothing
            {
                _savePhase = SavePhase.None;
                RestoreSnapshot();
                CompleteSave(null);
                return;
            }

            if (Native.GetForegroundWindow() != _saveTarget)
            {
                FailSave(S.CantActivate);
                return;
            }
            if (!InputSender.ModifiersClear())
            {
                if (++_saveRetries <= 40)
                {
                    Start(_saveTimer, 25);
                    return;
                }
                FailSave(S.CantActivate);
                return;
            }

            Log.Write("save: Ctrl+C sent");
            InputSender.SendCtrlKey('C');
            _savePhase = SavePhase.WaitingClipboard;
            Start(_saveTimer, 1500);
        }

        private void ReadSavedText()
        {
            _savePhase = SavePhase.None;
            string text;
            bool read = ClipboardMonitor.TryGetText(out text);
            RestoreSnapshot();
            CompleteSave(read ? text : null);
        }

        private void FailSave(string message)
        {
            _savePhase = SavePhase.None;
            RestoreSnapshot();
            NotifyUser(message);
        }

        /// <summary>Puts the user's clipboard back after our forced copy.</summary>
        private void RestoreSnapshot()
        {
            ClipboardSnapshot snapshot = _snapshot;
            _snapshot = null;
            if (snapshot != null) snapshot.Restore(Window());
        }

        private void CompleteSave(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                Log.Write("save: nothing selected");
                NotifyUser(S.NoSelection);
                return;
            }
            if (text.Length > Snippets.MaxTextLength) text = text.Substring(0, Snippets.MaxTextLength);

            SnippetItem item = _base.Add(text);
            if (item == null)
            {
                Log.Write("save: already in the base");
                NotifyUser(S.AlreadyInBase);
                return;
            }
            _base.Save();
            Log.Write("save: " + item.Title);
            NotifyUser(S.SavedToBase(item.Title));
        }

        // ------------------------------------------------------------------ common

        /// <summary>Pause or exit: drop everything that is in flight.</summary>
        public void CancelAll()
        {
            _sendTimer.Stop();
            _waitTimer.Stop();
            _settleTimer.Stop();
            _keyboardIdleTimer.Stop();
            _deferTimer.Stop();
            _pasteTimer.Stop();
            _saveTimer.Stop();
            _pending = null;
            _fresh = null;
            if (_savePhase != SavePhase.None)
            {
                _savePhase = SavePhase.None;
                RestoreSnapshot();
            }
        }

        /// <summary>Brings a window to the front. Returns false if Windows still refuses.</summary>
        private static bool Activate(IntPtr window)
        {
            if (Native.GetForegroundWindow() == window) return true;
            if (Native.IsIconic(window)) Native.ShowWindow(window, Native.SW_RESTORE);
            InputSender.ForceForeground(window);
            return Native.GetForegroundWindow() == window;
        }

        private IntPtr Window()
        {
            return MessageWindow != null ? MessageWindow() : IntPtr.Zero;
        }

        private void NotifyUser(string message)
        {
            Action<string> handler = Notify;
            if (handler != null) handler(message);
        }

        private static void Start(Timer timer, int milliseconds)
        {
            timer.Interval = milliseconds;
            timer.Start();
        }
    }
}
