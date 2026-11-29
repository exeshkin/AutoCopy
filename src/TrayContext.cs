using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;

namespace Autocopy
{
    /// <summary>The tray icon, its menu, the hooks and the message window that ties everything together.</summary>
    internal sealed class TrayContext : ApplicationContext
    {
        private const int WmReplay = 0x8002; // replay a right click that was held back (wParam: 1 = down only)
        private const int WmPaste = 0x8003;  // paste into the active window
        private const int WmBase = 0x8004;   // open the base menu at the cursor
        private const int WmPastePrev = 0x8005; // restore the previous clipboard content and paste it
        private const int WmReplayLeft = 0x8006; // deliver a held-back left press (wParam: 1 = down only)
        private const int HotkeySaveId = 1, HotkeyBaseId = 2;
        private const int MaxTipLength = 63; // the shell does not show more

        private readonly string _exePath;
        private readonly Settings _settings;
        private readonly Snippets _base;
        private readonly Form _owner; // never shown: the owner of message boxes
        private readonly MessageWindow _messageWindow;
        private readonly GestureEngine _engine;
        private readonly ActionController _actions;
        private readonly CueForm _cue;
        private readonly Icon _iconNormal, _iconPaused, _iconCopied;
        private readonly ContextMenuStrip _menu;
        private readonly NotifyIcon _tray;
        private readonly Timer _flashTimer, _healTimer;
        private readonly bool _isElevated;
        private ContextMenuStrip _cursorMenu; // the popup opened at the cursor; disposed when replaced
        private string _pendingPastePrev;     // the previous-clipboard text captured by the armed gesture
        private AboutForm _about;             // the About window; opened once, reactivated afterwards
        private DateTime _iniStamp;
        private bool _paused, _shutDown, _hotkeySaveOn, _hotkeyBaseOn;

        public TrayContext()
        {
            _exePath = Application.ExecutablePath;
            _settings = Settings.Load();
            _isElevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
            _iniStamp = _settings.IniStamp;
            S.SetLanguage(_settings.Language);
            Log.Configure(_settings.DataDir, _settings.LogEnabled);

            _base = Snippets.Load(Path.Combine(_settings.DataDir, "Autocopy.base.json"));

            _owner = new Form();
            _owner.ShowInTaskbar = false;
            _owner.FormBorderStyle = FormBorderStyle.None;
            _owner.Opacity = 0;
            _messageWindow = new MessageWindow(this);
            Native.AddClipboardFormatListener(_messageWindow.Handle);

            _engine = new GestureEngine();
            _engine.InterceptRightClick = CanHoldBackRightClick;
            _engine.LeftLongPressEnabled = delegate { return _settings.LeftLongPress && !_paused; };
            _engine.MiddlePasteEnabled = delegate { return _settings.MiddleButton && !_paused; };
            _engine.DragCopyEnabled = delegate { return _settings.AutoCopyEnabled && _settings.Drag && !_paused; };
            _engine.MultiClickCopyEnabled = delegate { return _settings.AutoCopyEnabled && _settings.MultiClick && !_paused; };
            _engine.ClipboardHasText = delegate { return ClipboardMonitor.HasText(); };
            _engine.CopyGesture += delegate(CopyReason reason) { if (!_paused) _actions.ScheduleCopy(reason); };
            _engine.CancelKeyboard += delegate { _actions.CancelKeyboard(); };
            _engine.SelectionKey += delegate { if (!_paused) _actions.OnSelectionKey(); };
            _engine.CueShow += ShowCue;
            _engine.CueHide += delegate { _cue.HideCue(); };
            // Input is never synthesized inside a hook procedure: these three are carried over by window messages.
            _engine.PasteGesture += delegate(string previousText)
            {
                if (previousText != null)
                {
                    _pendingPastePrev = previousText;
                    Native.PostMessage(_messageWindow.Handle, WmPastePrev, IntPtr.Zero, IntPtr.Zero);
                }
                else
                {
                    Native.PostMessage(_messageWindow.Handle, WmPaste, IntPtr.Zero, IntPtr.Zero);
                }
            };
            _engine.BaseMenuGesture += delegate { Native.PostMessage(_messageWindow.Handle, WmBase, IntPtr.Zero, IntPtr.Zero); };
            _engine.ReplayRight += delegate(bool downOnly)
            {
                Native.PostMessage(_messageWindow.Handle, WmReplay, downOnly ? new IntPtr(1) : IntPtr.Zero, IntPtr.Zero);
            };
            _engine.ReplayLeft += delegate(bool fullClick)
            {
                Native.PostMessage(_messageWindow.Handle, WmReplayLeft, fullClick ? IntPtr.Zero : new IntPtr(1), IntPtr.Zero);
            };

            _actions = new ActionController(_settings, _engine, _base);
            _actions.MessageWindow = delegate { return _messageWindow.Handle; };
            _actions.Copied += OnCopied;
            _actions.Notify += Balloon;
            _engine.FreshPasteText = delegate { return _actions.FreshPasteText(); };
            _engine.ClearFreshPaste += delegate { _actions.ClearFresh(); };
            _engine.PastePreviousCommand += delegate { Native.PostMessage(_messageWindow.Handle, WmPastePrev, IntPtr.Zero, IntPtr.Zero); };
            _cue = new CueForm();

            int iconSize = Native.GetSystemMetrics(Native.SM_CXSMICON);
            _iconNormal = Icons.Get(IconKind.Normal, iconSize);
            _iconPaused = Icons.Get(IconKind.Paused, iconSize);
            _iconCopied = Icons.Get(IconKind.Copied, iconSize);

            _menu = new ContextMenuStrip();
            _menu.Opening += OnMenuOpening;
            _tray = new NotifyIcon();
            _tray.ContextMenuStrip = _menu;
            _tray.MouseClick += OnTrayMouseClick;
            _flashTimer = new Timer();
            _flashTimer.Tick += delegate { _flashTimer.Stop(); UpdateTrayIcon(); };
            _healTimer = new Timer();
            _healTimer.Interval = 30000;
            _healTimer.Tick += OnHealTimer;

            ApplySettings();
            Log.Write("start: version " + VersionText + ", data dir " + _settings.DataDir + (_isElevated ? ", elevated" : ", not elevated"));

            _tray.Visible = true;
            _healTimer.Start();
            if (!_engine.Install()) Balloon(S.HooksFailed);
        }

        private static string VersionText
        {
            get
            {
                Version version = Assembly.GetExecutingAssembly().GetName().Version;
                return version.Major + "." + version.Minor + "." + version.Build;
            }
        }

        /// <summary>Version shown in the About window: 1.0.&lt;commit count&gt; plus the short commit hash.</summary>
        private static string VersionFull
        {
            get
            {
                AssemblyInformationalVersionAttribute attr = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>();
                string full = attr != null && attr.InformationalVersion.Length > 0 ? attr.InformationalVersion : VersionText;
                int plus = full.IndexOf('+'); // the SDK appends its own source revision after "+"
                return plus > 0 ? full.Substring(0, plus) : full;
            }
        }

        /// <summary>Opens the About window once; repeated calls just bring the existing one to the front.</summary>
        private void ShowAbout()
        {
            if (_about == null || _about.IsDisposed)
            {
                _about = new AboutForm(S.AppName, VersionFull, S.AboutBody(_settings.LongPressMs), S.AboutEmail);
                _about.Show(_owner);
                return;
            }
            if (_about.WindowState == FormWindowState.Minimized) _about.WindowState = FormWindowState.Normal;
            _about.Show(_owner);
            _about.Activate();
        }

        // ------------------------------------------------------------------ settings

        private void ApplySettings()
        {
            S.SetLanguage(_settings.Language);
            Log.Configure(_settings.DataDir, _settings.LogEnabled);
            _engine.DragThresholdPx = _settings.DragThresholdPx;
            _engine.LongPressMs = _settings.LongPressMs;
            RegisterHotkeys();
            UpdateTrayIcon();
        }

        /// <summary>The INI can be edited by hand while the program runs: changes are picked up when the menu opens.</summary>
        private void ReloadSettingsIfChanged()
        {
            DateTime stamp = _settings.IniStamp;
            if (stamp == _iniStamp) return;
            _iniStamp = stamp;
            Log.Write("settings file changed on disk, reloading");
            _settings.Reload();
            ApplySettings();
        }

        private void Persist()
        {
            _settings.Save();
            _iniStamp = _settings.IniStamp;
        }

        private void RegisterHotkeys()
        {
            if (_hotkeySaveOn) { Native.UnregisterHotKey(_messageWindow.Handle, HotkeySaveId); _hotkeySaveOn = false; }
            if (_hotkeyBaseOn) { Native.UnregisterHotKey(_messageWindow.Handle, HotkeyBaseId); _hotkeyBaseOn = false; }
            uint modifiers, key;
            if (Hotkeys.TryParse(_settings.HotkeySave, out modifiers, out key))
            {
                _hotkeySaveOn = Native.RegisterHotKey(_messageWindow.Handle, HotkeySaveId, modifiers | Native.MOD_NOREPEAT, key) != 0;
                if (!_hotkeySaveOn) Log.Write("hotkey SaveToBase is taken by another program: " + _settings.HotkeySave);
            }
            if (Hotkeys.TryParse(_settings.HotkeyBase, out modifiers, out key))
            {
                _hotkeyBaseOn = Native.RegisterHotKey(_messageWindow.Handle, HotkeyBaseId, modifiers | Native.MOD_NOREPEAT, key) != 0;
                if (!_hotkeyBaseOn) Log.Write("hotkey ShowBase is taken by another program: " + _settings.HotkeyBase);
            }
        }

        // ------------------------------------------------------------------ tray

        private void OnTrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            // NotifyIcon shows its menu for the right button only; this private method is the usual way to show it for the left one.
            MethodInfo show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
            if (show != null) show.Invoke(_tray, null);
            else _menu.Show(Cursor.Position);
        }

        private void OnMenuOpening(object sender, EventArgs e)
        {
            ReloadSettingsIfChanged();

            ToolStripItemCollection items = _menu.Items;
            items.Clear();
            items.Add(Check(S.MenuAutoCopy, _settings.AutoCopyEnabled, delegate { _settings.AutoCopyEnabled = !_settings.AutoCopyEnabled; Persist(); }));
            items.Add(Check(S.MenuLeftLongPress, _settings.LeftLongPress, delegate { _settings.LeftLongPress = !_settings.LeftLongPress; Persist(); }));
            items.Add(Check(S.MenuRightLongPress, _settings.RightLongPress, delegate { _settings.RightLongPress = !_settings.RightLongPress; Persist(); }));
            items.Add(Check(S.MenuPause, _paused, delegate { SetPaused(!_paused); }));
            items.Add(new ToolStripSeparator());

            ToolStripMenuItem save = Item(S.MenuSaveToBase, delegate { _actions.SaveToBase(); });
            items.Add(save);
            ToolStripMenuItem paste = new ToolStripMenuItem(S.MenuPasteFromBase);
            BaseMenu.Fill(paste.DropDownItems, _owner, _actions, false);
            items.Add(paste);
            ToolStripMenuItem delete = new ToolStripMenuItem(S.MenuDeleteFromBase);
            BaseMenu.Fill(delete.DropDownItems, _owner, _actions, true);
            items.Add(delete);
            items.Add(new ToolStripSeparator());

            IntPtr last = _engine.LastUserHwnd;
            WinInfo lastWindow = last != IntPtr.Zero && Native.IsWindow(last) ? Foreground.Describe(last) : null;
            if (lastWindow != null && !lastWindow.IsOurs)
            {
                bool excluded = Foreground.IsExcluded(lastWindow, _settings);
                items.Add(Item(excluded ? S.MenuIncludeApp(lastWindow.Exe) : S.MenuExcludeApp(lastWindow.Exe),
                    delegate { ToggleExcluded(lastWindow); }));
            }
            bool autostart = Autostart.IsEnabled(_exePath);
            items.Add(Check(S.MenuAutostart, autostart, delegate { Autostart.Set(_exePath, !autostart); }));
            items.Add(new ToolStripSeparator());

            items.Add(Item(S.MenuSettings, OpenSettings));
            items.Add(Item(S.MenuOpenFolder, delegate { OpenInExplorer(_settings.DataDir); }));
            if (!_isElevated) items.Add(Item(S.MenuRestartElevated, RestartElevated));
            items.Add(Item(S.MenuAbout, ShowAbout));
            items.Add(Item(S.MenuExit, Shutdown));
        }

        private static ToolStripMenuItem Check(string text, bool on, Action onClick)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.Checked = on;
            item.Click += delegate { onClick(); };
            return item;
        }

        private static ToolStripMenuItem Item(string text, Action onClick)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.Click += delegate { onClick(); };
            return item;
        }

        private void UpdateTrayIcon()
        {
            _tray.Icon = _paused ? _iconPaused : _iconNormal;
            _tray.Text = _paused ? S.TipPaused : S.TipActive;
        }

        private void OnCopied(string preview)
        {
            _tray.Icon = _iconCopied;
            _tray.Text = Tip(S.TipCopied(preview));
            _flashTimer.Interval = 800;
            _flashTimer.Start();
        }

        private static string Tip(string text)
        {
            return text.Length <= MaxTipLength ? text : text.Substring(0, MaxTipLength - 1) + "…";
        }

        private void Balloon(string text)
        {
            Log.Write("notice: " + text);
            _tray.BalloonTipTitle = S.AppName;
            _tray.BalloonTipText = text;
            _tray.BalloonTipIcon = ToolTipIcon.Info;
            _tray.ShowBalloonTip(3000);
        }

        private void SetPaused(bool paused)
        {
            _paused = paused;
            _actions.Paused = paused;
            _engine.AbortGestures();
            _actions.CancelAll();
            UpdateTrayIcon();
            Log.Write(paused ? "paused" : "resumed");
        }

        private void ToggleExcluded(WinInfo window)
        {
            bool excluded = Foreground.IsExcluded(window, _settings);
            // A console is hosted by conhost/Windows Terminal: excluding it by process name would be too broad, so the class is used.
            bool byClass = window.Class.IndexOf("Console", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           window.Class.StartsWith("CASCADIA_", StringComparison.OrdinalIgnoreCase) ||
                           window.Exe.Equals("conhost.exe", StringComparison.OrdinalIgnoreCase);
            if (excluded)
            {
                _settings.ExcludeProcesses.RemoveAll(delegate(string p) { return string.Equals(p, window.Exe, StringComparison.OrdinalIgnoreCase); });
                _settings.ExcludeClasses.RemoveAll(delegate(string c) { return string.Equals(c, window.Class, StringComparison.OrdinalIgnoreCase); });
            }
            else if (byClass)
            {
                if (!_settings.ExcludeClasses.Contains(window.Class)) _settings.ExcludeClasses.Add(window.Class);
            }
            else if (!_settings.ExcludeProcesses.Contains(window.Exe))
            {
                _settings.ExcludeProcesses.Add(window.Exe);
            }
            Persist();
            Log.Write((excluded ? "enabled in " : "disabled in ") + window.Exe + " [" + window.Class + "]");
        }

        // ------------------------------------------------------------------ gestures from the engine

        /// <summary>
        /// The right click is held back only where the held-back click can be replayed later: in an elevated
        /// window a non-elevated Autocopy cannot inject input, so the button is left alone there.
        /// </summary>
        private bool CanHoldBackRightClick()
        {
            if (!_settings.RightLongPress || _paused) return false;
            IntPtr window = _engine.CursorWindow;
            if (window == IntPtr.Zero) return false;
            WinInfo info = Foreground.Describe(window);
            if (info == null || info.IsOurs || Foreground.IsShell(info) || Foreground.IsExcluded(info, _settings)) return false;
            return _isElevated || !Foreground.IsElevated(info);
        }

        private void ShowCue(bool forPaste, string previousText)
        {
            string text;
            if (!forPaste) text = S.CueBase;
            else if (previousText != null) text = S.CuePastePrevious(ClipboardMonitor.MakePreview(previousText, 60));
            else text = S.CuePaste(ClipboardMonitor.Preview());
            _cue.ShowCue(text);
            if (_settings.CueSound) System.Media.SystemSounds.Asterisk.Play();
            Log.Write(forPaste
                ? (previousText != null ? "armed: release to paste the previous content" : "armed: release to paste")
                : "armed: release for the base menu");
        }

        private void ShowBaseMenu(Point at)
        {
            ContextMenuStrip previous = _cursorMenu;
            _cursorMenu = null;
            if (previous != null) { try { previous.Dispose(); } catch { } }

            ContextMenuStrip menu = BaseMenu.CreateCursorMenu(_owner, _actions);
            _cursorMenu = menu;
            Log.Write("base menu opened at the cursor");
            menu.Show(at);
            // A popup shown by a background process does not get keyboard focus on its own;
            // the Alt-press workaround grants it, so the menu can be driven with the keyboard.
            InputSender.ForceForeground(menu.Handle);
        }

        // ------------------------------------------------------------------ messages

        internal void OnMessage(int msg, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                switch (msg)
                {
                    case Native.WM_CLIPBOARDUPDATE:
                        _actions.OnClipboardUpdate();
                        break;
                    case Native.WM_HOTKEY:
                        if (wParam.ToInt32() == HotkeySaveId) _actions.SaveToBase();
                        else if (wParam.ToInt32() == HotkeyBaseId) ShowBaseMenu(Cursor.Position);
                        break;
                    case Native.WM_APP_CMD:
                        HandleCommand(wParam.ToInt32());
                        break;
                    case WmReplay:
                        InputSender.Mouse(Native.MOUSEEVENTF_RIGHTDOWN, "right down (replayed)");
                        if (wParam == IntPtr.Zero) InputSender.Mouse(Native.MOUSEEVENTF_RIGHTUP, "right up (replayed)");
                        break;
                    case WmReplayLeft:
                        InputSender.Mouse(Native.MOUSEEVENTF_LEFTDOWN, "left down (replayed)");
                        if (wParam == IntPtr.Zero) InputSender.Mouse(Native.MOUSEEVENTF_LEFTUP, "left up (replayed)");
                        break;
                    case WmPaste:
                        _actions.PasteNow();
                        break;
                    case WmPastePrev:
                    {
                        string previous = _pendingPastePrev;
                        _pendingPastePrev = null;
                        _actions.PastePreviousNow(previous);
                        break;
                    }
                    case WmBase:
                        ShowBaseMenu(Cursor.Position);
                        break;
                }
            }
            catch (Exception ex)
            {
                Log.Error("message " + msg, ex);
            }
        }

        private void HandleCommand(int command)
        {
            switch (command)
            {
                case Native.CmdExit: Shutdown(); break;
                case Native.CmdSave: _actions.SaveToBase(); break;
                case Native.CmdBase: ShowBaseMenu(Cursor.Position); break;
                case Native.CmdPause: SetPaused(!_paused); break;
            }
        }

        /// <summary>
        /// Windows drops a low-level hook without a word when its procedure is too slow. If the user keeps
        /// typing while our hooks report nothing, the hooks are installed again.
        /// </summary>
        private void OnHealTimer(object sender, EventArgs e)
        {
            Native.LASTINPUTINFO info = new Native.LASTINPUTINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(Native.LASTINPUTINFO));
            if (!Native.GetLastInputInfo(ref info)) return;
            int now = Environment.TickCount;
            bool userActive = unchecked(now - (int)info.dwTime) < 30000;
            bool hooksSilent = unchecked(now - _engine.LastHookTick) > 10000;
            if (!userActive || !hooksSilent) return;
            Log.Write("no hook events although there is input: reinstalling the hooks");
            if (_engine.Install()) UpdateTrayIcon();
        }

        // ------------------------------------------------------------------ commands

        private void OpenSettings()
        {
            try
            {
                Process.Start("notepad.exe", "\"" + _settings.IniPath + "\"");
            }
            catch (Exception ex)
            {
                Log.Error("open settings", ex);
                Balloon(ex.Message);
            }
        }

        private static void OpenInExplorer(string path)
        {
            try { Process.Start("explorer.exe", "\"" + path + "\""); }
            catch (Exception ex) { Log.Error("open folder", ex); }
        }

        private void RestartElevated()
        {
            try
            {
                ProcessStartInfo start = new ProcessStartInfo(_exePath, "--replace");
                start.Verb = "runas";
                start.UseShellExecute = true;
                start.WorkingDirectory = Path.GetDirectoryName(_exePath);
                Process.Start(start);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // the UAC prompt was cancelled
                return;
            }
            catch (Exception ex)
            {
                Log.Error("restart elevated", ex);
                return;
            }
            Shutdown();
        }

        private void Shutdown()
        {
            if (_shutDown) return;
            _shutDown = true;
            Log.Write("exit");

            _flashTimer.Stop();
            _healTimer.Stop();
            try { _engine.AbortGestures(); } catch { }
            _actions.CancelAll();
            if (_hotkeySaveOn) Native.UnregisterHotKey(_messageWindow.Handle, HotkeySaveId);
            if (_hotkeyBaseOn) Native.UnregisterHotKey(_messageWindow.Handle, HotkeyBaseId);
            _engine.Dispose();
            Native.RemoveClipboardFormatListener(_messageWindow.Handle);

            _cue.Close();
            _menu.Close();
            _tray.Visible = false;
            _tray.Dispose();
            _menu.Dispose();
            if (_cursorMenu != null) { try { _cursorMenu.Dispose(); } catch { } }
            if (_about != null) { try { _about.Dispose(); } catch { } }
            _cue.Dispose();
            _owner.Dispose();
            _messageWindow.Dispose();
            ExitThread();
        }
    }
}
