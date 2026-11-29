using System;
using System.Threading;
using System.Windows.Forms;

namespace Autocopy
{
    internal static class Program
    {
        /// <summary>Window class of the hidden message window; a second instance uses it to find the first one.</summary>
        public const string WindowClass = "Autocopy.MainWindow.A7C3";
        private const string MutexName = "Local\\Autocopy.SingleInstance";

        [STAThread]
        private static int Main(string[] args)
        {
            int command = 0;
            foreach (string arg in args)
            {
                string a = (arg ?? "").Trim().ToLowerInvariant();
                if (a == "--exit" || a == "--quit") command = Native.CmdExit;
                else if (a == "--save" || a == "--save-to-base") command = Native.CmdSave;
                else if (a == "--base" || a == "--base-menu") command = Native.CmdBase;
                else if (a == "--pause") command = Native.CmdPause;
                else if (a == "--replace") command = CmdReplace;
            }

            bool isNew;
            Mutex mutex = new Mutex(true, MutexName, out isNew);
            try
            {
                if (!isNew && command == CmdReplace) isNew = ReplaceRunning(ref mutex);
                if (!isNew)
                {
                    SendToRunning(command);
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    Log.Error("ui", e.Exception);
                    try { MessageBox.Show(S.ErrorText(e.Exception.Message), S.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error); }
                    catch { }
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    Log.Error("fatal", e.ExceptionObject as Exception);
                };

                using (TrayContext context = new TrayContext())
                {
                    Application.Run(context);
                }
            }
            finally
            {
                mutex.Dispose();
            }
            return 0;
        }

        private const int CmdReplace = 100;

        /// <summary>"Restart as administrator": the new instance asks the running one to exit and waits for it.</summary>
        private static bool ReplaceRunning(ref Mutex mutex)
        {
            IntPtr window = Native.FindWindow(WindowClass, null);
            if (window != IntPtr.Zero) Native.PostMessage(window, Native.WM_APP_CMD, new IntPtr(Native.CmdExit), IntPtr.Zero);
            for (int i = 0; i < 60 && Native.FindWindow(WindowClass, null) != IntPtr.Zero; i++) Thread.Sleep(100);
            Thread.Sleep(300);

            bool freshIsNew;
            Mutex fresh = new Mutex(true, MutexName, out freshIsNew);
            if (freshIsNew)
            {
                mutex.Dispose();
                mutex = fresh;
            }
            else
            {
                fresh.Dispose();
            }
            return freshIsNew;
        }

        /// <summary>A second instance only passes a command to the first one.</summary>
        private static void SendToRunning(int command)
        {
            IntPtr window = Native.FindWindow(WindowClass, null);
            if (window != IntPtr.Zero && command != 0)
            {
                Native.PostMessage(window, Native.WM_APP_CMD, new IntPtr(command), IntPtr.Zero);
                return;
            }
            S.SetLanguage(null);
            MessageBox.Show(S.AlreadyRunning, S.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information,
                MessageBoxDefaultButton.Button1, MessageBoxOptions.DefaultDesktopOnly);
        }
    }
}
