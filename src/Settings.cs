using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Autocopy
{
    /// <summary>Minimal INI file: comments and key order are preserved when a value is changed.</summary>
    internal sealed class IniFile
    {
        private readonly List<string> _lines = new List<string>();

        public IniFile(string path, string defaultContent)
        {
            FilePath = path;
            string text = null;
            try { if (File.Exists(path)) text = File.ReadAllText(path, Encoding.UTF8); }
            catch { }
            if (text == null) text = defaultContent ?? "";
            text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            _lines.AddRange(text.Split('\n'));
            while (_lines.Count > 0 && _lines[_lines.Count - 1].Trim().Length == 0) _lines.RemoveAt(_lines.Count - 1);
        }

        public string FilePath { get; private set; }

        private static bool TrySection(string line, out string name)
        {
            name = null;
            string t = line.Trim();
            if (t.Length >= 2 && t[0] == '[' && t[t.Length - 1] == ']')
            {
                name = t.Substring(1, t.Length - 2).Trim();
                return true;
            }
            return false;
        }

        private static bool IsCommentOrBlank(string line)
        {
            string t = line.Trim();
            return t.Length == 0 || t[0] == ';' || t[0] == '#';
        }

        private static bool TryKeyValue(string line, out string key, out string value)
        {
            key = null;
            value = null;
            if (IsCommentOrBlank(line)) return false;
            int eq = line.IndexOf('=');
            if (eq < 0) return false;
            key = line.Substring(0, eq).Trim();
            if (key.Length == 0) return false;
            value = line.Substring(eq + 1).Trim();
            return true;
        }

        public string Get(string section, string key, string def)
        {
            bool inSection = false;
            string name, k, v;
            foreach (string line in _lines)
            {
                if (TrySection(line, out name))
                {
                    inSection = string.Equals(name, section, StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inSection) continue;
                if (TryKeyValue(line, out k, out v) && string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) return v;
            }
            return def;
        }

        public void Set(string section, string key, string value)
        {
            string entry = key + "=" + value;
            int sectionStart = -1, sectionEnd = _lines.Count, lastKeyLine = -1;
            bool inSection = false, found = false;
            string name, k, v;
            for (int i = 0; i < _lines.Count; i++)
            {
                string line = _lines[i];
                if (TrySection(line, out name))
                {
                    if (inSection) { sectionEnd = i; break; }
                    inSection = string.Equals(name, section, StringComparison.OrdinalIgnoreCase);
                    if (inSection) sectionStart = i;
                    continue;
                }
                if (!inSection) continue;
                if (TryKeyValue(line, out k, out v))
                {
                    lastKeyLine = i;
                    if (!found && string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                    {
                        _lines[i] = entry;
                        found = true;
                    }
                }
            }
            if (found) return;
            if (sectionStart >= 0)
            {
                // after the last key of the section, so that trailing comments stay at the end
                _lines.Insert(lastKeyLine >= 0 ? lastKeyLine + 1 : sectionStart + 1, entry);
            }
            else
            {
                if (_lines.Count > 0) _lines.Add(string.Empty);
                _lines.Add("[" + section + "]");
                _lines.Add(entry);
            }
        }

        public void Save()
        {
            string dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(FilePath, string.Join(Environment.NewLine, _lines.ToArray()) + Environment.NewLine, new UTF8Encoding(true));
        }
    }

    /// <summary>All user settings; lives in Autocopy.ini next to the exe.</summary>
    internal sealed class Settings
    {
        public const string Template = @"; Autocopy — настройки. Файл можно редактировать: изменения подхватятся при открытии меню трея.

[General]
; Язык интерфейса: ru или en
Language=ru
; Вести журнал Autocopy.log (1/0) — для поиска проблем
Log=0

[AutoCopy]
Enabled=1
; Копировать после выделения протягиванием / после двойного и тройного клика / после выделения с клавиатуры
Drag=1
MultiClick=1
KeyboardSelection=1
; Смещение мыши в пикселях, с которого протягивание считается выделением
DragThresholdPx=6
; Пауза (мс) после последней клавиши выделения перед копированием
KeyboardIdleMs=400
; Пауза (мс) перед отправкой Ctrl+C и ожидание изменения буфера (мс)
SendDelayMs=40
CopyTimeoutMs=800

[Remote]
; Программы удалённого доступа: для их окон задержки больше
Processes=mstsc.exe,msrdc.exe,AnyDesk.exe,TeamViewer.exe,RustDesk.exe,vncviewer.exe,vmconnect.exe,vmware.exe,VirtualBox.exe
SendDelayMs=250
CopyTimeoutMs=2500

[Paste]
; Вставка долгим нажатием левой кнопки (1/0), длительность нажатия (мс), звуковой сигнал при срабатывании (1/0)
LeftLongPress=1
LongPressMs=2000
CueSound=1
; Вставка средней кнопкой мыши (1/0)
MiddleButton=0
; «Выделить и сразу вставить»: если вставка идёт первым действием после выделения, в буфер
; возвращается то, что было там до выделения, и вставляется оно (1/0)
PastePrevious=1

[Base]
; Меню базы долгим нажатием правой кнопки (1/0). 0 — правый клик не перехватывается вовсе
RightLongPress=1

[Exclude]
; Программы, где Autocopy ничего не делает (Ctrl+C там прерывает выполнение). Через запятую
Processes=
; То же по классу окна
Classes=ConsoleWindowClass,CASCADIA_HOSTING_WINDOW_CLASS,PseudoConsoleWindow,PuTTY,mintty

[Hotkeys]
; Глобальные хоткеи (пусто = выключено), формат: Ctrl+Alt+S, Win+Alt+B, F9
SaveToBase=
ShowBase=
";

        public string DataDir, IniPath;

        public string Language = "ru";
        public bool LogEnabled;

        public bool AutoCopyEnabled = true, Drag = true, MultiClick = true, KeyboardSelection = true;
        public int DragThresholdPx = 6, KeyboardIdleMs = 400, SendDelayMs = 40, CopyTimeoutMs = 800;

        public HashSet<string> RemoteProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public int RemoteSendDelayMs = 250, RemoteCopyTimeoutMs = 2500;

        public bool LeftLongPress = true, CueSound = true, MiddleButton;
        public bool PastePrevious = true;
        public int LongPressMs = 2000;

        public bool RightLongPress = true;

        public List<string> ExcludeProcesses = new List<string>();
        public List<string> ExcludeClasses = new List<string>();

        public string HotkeySave = "", HotkeyBase = "";

        private IniFile _ini;

        public static Settings Load()
        {
            Settings s = new Settings();
            s.DataDir = ResolveDataDir();
            s.IniPath = Path.Combine(s.DataDir, "Autocopy.ini");
            s.Reload();
            if (!File.Exists(s.IniPath)) s.Save();
            return s;
        }

        /// <summary>Re-reads the INI into this same instance (other components hold a reference to it).</summary>
        public void Reload()
        {
            IniFile ini = new IniFile(IniPath, Template);
            try
            {
                Language = ini.Get("General", "Language", Language);
                LogEnabled = ToBool(ini.Get("General", "Log", null), LogEnabled);

                AutoCopyEnabled = ToBool(ini.Get("AutoCopy", "Enabled", null), AutoCopyEnabled);
                Drag = ToBool(ini.Get("AutoCopy", "Drag", null), Drag);
                MultiClick = ToBool(ini.Get("AutoCopy", "MultiClick", null), MultiClick);
                KeyboardSelection = ToBool(ini.Get("AutoCopy", "KeyboardSelection", null), KeyboardSelection);
                DragThresholdPx = ToInt(ini.Get("AutoCopy", "DragThresholdPx", null), DragThresholdPx, 2, 200);
                KeyboardIdleMs = ToInt(ini.Get("AutoCopy", "KeyboardIdleMs", null), KeyboardIdleMs, 100, 5000);
                SendDelayMs = ToInt(ini.Get("AutoCopy", "SendDelayMs", null), SendDelayMs, 0, 5000);
                CopyTimeoutMs = ToInt(ini.Get("AutoCopy", "CopyTimeoutMs", null), CopyTimeoutMs, 200, 10000);

                RemoteProcesses = ToSet(ini.Get("Remote", "Processes", null)) ?? RemoteProcesses;
                RemoteSendDelayMs = ToInt(ini.Get("Remote", "SendDelayMs", null), RemoteSendDelayMs, 0, 5000);
                RemoteCopyTimeoutMs = ToInt(ini.Get("Remote", "CopyTimeoutMs", null), RemoteCopyTimeoutMs, 500, 15000);

                LeftLongPress = ToBool(ini.Get("Paste", "LeftLongPress", null), LeftLongPress);
                LongPressMs = ToInt(ini.Get("Paste", "LongPressMs", null), LongPressMs, 300, 10000);
                CueSound = ToBool(ini.Get("Paste", "CueSound", null), CueSound);
                MiddleButton = ToBool(ini.Get("Paste", "MiddleButton", null), MiddleButton);
                PastePrevious = ToBool(ini.Get("Paste", "PastePrevious", null), PastePrevious);

                RightLongPress = ToBool(ini.Get("Base", "RightLongPress", null), RightLongPress);

                ExcludeProcesses = ToList(ini.Get("Exclude", "Processes", null)) ?? ExcludeProcesses;
                ExcludeClasses = ToList(ini.Get("Exclude", "Classes", null)) ?? ExcludeClasses;

                HotkeySave = ini.Get("Hotkeys", "SaveToBase", HotkeySave) ?? "";
                HotkeyBase = ini.Get("Hotkeys", "ShowBase", HotkeyBase) ?? "";
            }
            catch (Exception ex)
            {
                Log.Error("settings", ex);
            }
            _ini = ini;
        }

        public void Save()
        {
            try
            {
                IniFile ini = _ini;
                ini.Set("General", "Language", Language);
                ini.Set("General", "Log", B(LogEnabled));
                ini.Set("AutoCopy", "Enabled", B(AutoCopyEnabled));
                ini.Set("AutoCopy", "Drag", B(Drag));
                ini.Set("AutoCopy", "MultiClick", B(MultiClick));
                ini.Set("AutoCopy", "KeyboardSelection", B(KeyboardSelection));
                ini.Set("AutoCopy", "DragThresholdPx", DragThresholdPx.ToString());
                ini.Set("AutoCopy", "KeyboardIdleMs", KeyboardIdleMs.ToString());
                ini.Set("AutoCopy", "SendDelayMs", SendDelayMs.ToString());
                ini.Set("AutoCopy", "CopyTimeoutMs", CopyTimeoutMs.ToString());
                ini.Set("Remote", "Processes", string.Join(",", new List<string>(RemoteProcesses).ToArray()));
                ini.Set("Remote", "SendDelayMs", RemoteSendDelayMs.ToString());
                ini.Set("Remote", "CopyTimeoutMs", RemoteCopyTimeoutMs.ToString());
                ini.Set("Paste", "LeftLongPress", B(LeftLongPress));
                ini.Set("Paste", "LongPressMs", LongPressMs.ToString());
                ini.Set("Paste", "CueSound", B(CueSound));
                ini.Set("Paste", "MiddleButton", B(MiddleButton));
                ini.Set("Paste", "PastePrevious", B(PastePrevious));
                ini.Set("Base", "RightLongPress", B(RightLongPress));
                ini.Set("Exclude", "Processes", string.Join(",", ExcludeProcesses.ToArray()));
                ini.Set("Exclude", "Classes", string.Join(",", ExcludeClasses.ToArray()));
                ini.Set("Hotkeys", "SaveToBase", HotkeySave ?? "");
                ini.Set("Hotkeys", "ShowBase", HotkeyBase ?? "");
                ini.Save();
            }
            catch (Exception ex)
            {
                Log.Error("settings save", ex);
            }
        }

        /// <summary>Last write time of the INI as seen by us; used to pick up external edits.</summary>
        public DateTime IniStamp
        {
            get { try { return File.GetLastWriteTimeUtc(IniPath); } catch { return DateTime.MinValue; } }
        }

        private static string B(bool v) { return v ? "1" : "0"; }

        private static bool ToBool(string v, bool def)
        {
            if (v == null) return def;
            v = v.Trim();
            if (v.Length == 0) return def;
            return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase) || v.Equals("on", StringComparison.OrdinalIgnoreCase);
        }

        private static int ToInt(string v, int def, int min, int max)
        {
            if (v == null) return def;
            int n;
            if (!int.TryParse(v.Trim(), out n)) return def;
            return n < min ? min : (n > max ? max : n);
        }

        private static List<string> ToList(string v)
        {
            if (v == null) return null;
            List<string> list = new List<string>();
            foreach (string part in v.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string p = part.Trim();
                if (p.Length > 0) list.Add(p);
            }
            return list;
        }

        private static HashSet<string> ToSet(string v)
        {
            List<string> list = ToList(v);
            if (list == null) return null;
            return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Everything is stored next to the exe; if that folder is read-only, fall back to %LOCALAPPDATA%.</summary>
        private static string ResolveDataDir()
        {
            string exeDir;
            try { exeDir = AppDomain.CurrentDomain.BaseDirectory; }
            catch { exeDir = "."; }
            try
            {
                string probe = Path.Combine(exeDir, ".autocopy-write-test");
                File.WriteAllBytes(probe, new byte[0]);
                File.Delete(probe);
                return exeDir;
            }
            catch
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Autocopy");
            }
        }
    }
}
