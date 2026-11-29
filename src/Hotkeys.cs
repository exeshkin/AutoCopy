using System;

namespace Autocopy
{
    /// <summary>Global hotkeys from the INI, written as Ctrl+Alt+S, Win+Alt+B, F9.</summary>
    internal static class Hotkeys
    {
        public static bool TryParse(string text, out uint modifiers, out uint virtualKey)
        {
            modifiers = 0;
            virtualKey = 0;
            if (string.IsNullOrEmpty(text)) return false;

            string[] parts = text.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                uint modifier, key;
                if (TryModifier(part, out modifier))
                {
                    modifiers |= modifier;
                    continue;
                }
                if (i != parts.Length - 1 || !TryKey(part, out key)) return false; // the key must be the last item
                virtualKey = key;
            }
            return virtualKey != 0;
        }

        private static bool TryModifier(string name, out uint modifier)
        {
            switch (name.ToLowerInvariant())
            {
                case "ctrl": case "control": modifier = Native.MOD_CONTROL; return true;
                case "alt": modifier = Native.MOD_ALT; return true;
                case "shift": modifier = Native.MOD_SHIFT; return true;
                case "win": case "windows": modifier = Native.MOD_WIN; return true;
            }
            modifier = 0;
            return false;
        }

        private static bool TryKey(string name, out uint key)
        {
            key = 0;
            if (name.Length == 1)
            {
                char c = char.ToUpperInvariant(name[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) key = c;
                return key != 0;
            }
            if (name.Length >= 2 && name.Length <= 3 && (name[0] == 'F' || name[0] == 'f'))
            {
                int n;
                if (int.TryParse(name.Substring(1), out n) && n >= 1 && n <= 24) key = (uint)(0x70 + n - 1);
                return key != 0;
            }
            switch (name.ToLowerInvariant())
            {
                case "space": key = 0x20; break;
                case "tab": key = 0x09; break;
                case "insert": key = 0x2D; break;
                case "delete": key = 0x2E; break;
                case "home": key = 0x24; break;
                case "end": key = 0x23; break;
                case "pageup": key = 0x21; break;
                case "pagedown": key = 0x22; break;
                case "left": key = 0x25; break;
                case "up": key = 0x26; break;
                case "right": key = 0x27; break;
                case "down": key = 0x28; break;
                case "scrolllock": key = 0x91; break;
                case "pause": key = 0x13; break;
                case "backtick": case "oemtilde": key = 0xC0; break;
                case "minus": case "oemminus": key = 0xBD; break;
                case "plus": case "oemplus": key = 0xBB; break;
                case "comma": case "oemcomma": key = 0xBC; break;
                case "period": case "oemperiod": key = 0xBE; break;
                case "numpad0": key = 0x60; break;
                case "numpad1": key = 0x61; break;
                case "numpad2": key = 0x62; break;
                case "numpad3": key = 0x63; break;
                case "numpad4": key = 0x64; break;
                case "numpad5": key = 0x65; break;
                case "numpad6": key = 0x66; break;
                case "numpad7": key = 0x67; break;
                case "numpad8": key = 0x68; break;
                case "numpad9": key = 0x69; break;
            }
            return key != 0;
        }
    }
}
