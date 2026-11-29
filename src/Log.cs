using System;
using System.IO;
using System.Text;

namespace Autocopy
{
    /// <summary>Optional diagnostic log (Autocopy.log next to the program).</summary>
    internal static class Log
    {
        private static readonly object Gate = new object();
        private static string _filePath;

        public static bool Enabled { get; private set; }

        public static void Configure(string dir, bool enabled)
        {
            Enabled = enabled;
            _filePath = enabled && dir != null ? Path.Combine(dir, "Autocopy.log") : null;
        }

        public static void Write(string message)
        {
            if (!Enabled || _filePath == null) return;
            try
            {
                lock (Gate)
                {
                    File.AppendAllText(_filePath, DateTime.Now.ToString("HH:mm:ss.fff ") + message + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch
            {
                // the log must never break the program
            }
        }

        public static void Error(string where, Exception ex)
        {
            Write("ERROR " + where + ": " + (ex == null ? "?" : ex.ToString()));
        }
    }
}
