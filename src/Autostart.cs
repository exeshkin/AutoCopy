using System;
using System.IO;
using System.Reflection;

namespace Autocopy
{
    /// <summary>"Start with Windows" through a shortcut in the Startup folder. The registry is not touched.</summary>
    internal static class Autostart
    {
        private static string ShortcutPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Autocopy.lnk"); }
        }

        public static bool IsEnabled(string exePath)
        {
            try
            {
                if (!File.Exists(ShortcutPath)) return false;
                object shortcut = CreateShortcut();
                string target = (string)Get(shortcut, "TargetPath");
                return string.Equals(target, exePath, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Log.Error("autostart read", ex);
                return false;
            }
        }

        public static bool Set(string exePath, bool on)
        {
            try
            {
                if (!on)
                {
                    if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath);
                    return true;
                }
                object shortcut = CreateShortcut();
                Set(shortcut, "TargetPath", exePath);
                Set(shortcut, "WorkingDirectory", Path.GetDirectoryName(exePath));
                Call(shortcut, "Save", null);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("autostart set", ex);
                return false;
            }
        }

        private static object CreateShortcut()
        {
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            return Call(shell, "CreateShortcut", ShortcutPath);
        }

        private static object Call(object target, string member, object argument)
        {
            return target.GetType().InvokeMember(member, BindingFlags.InvokeMethod, null, target,
                argument == null ? new object[0] : new[] { argument });
        }

        private static object Get(object target, string member)
        {
            return target.GetType().InvokeMember(member, BindingFlags.GetProperty, null, target, null);
        }

        private static void Set(object target, string member, object value)
        {
            target.GetType().InvokeMember(member, BindingFlags.SetProperty, null, target, new[] { value });
        }
    }
}
