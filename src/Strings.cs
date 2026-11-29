using System;

namespace Autocopy
{
    /// <summary>User-facing strings (Russian by default, English with Language=en).</summary>
    internal static class S
    {
        private static bool _en;

        public static string AppName { get { return "Autocopy"; } }

        public static void SetLanguage(string lang)
        {
            _en = lang != null && lang.Trim().Equals("en", StringComparison.OrdinalIgnoreCase);
        }

        private static string R(string ru, string en) { return _en ? en : ru; }

        public static string TipActive { get { return R("Autocopy — включён", "Autocopy — on"); } }
        public static string TipPaused { get { return R("Autocopy — пауза", "Autocopy — paused"); } }
        public static string TipCopied(string preview) { return R("Скопировано: " + preview, "Copied: " + preview); }

        public static string MenuAutoCopy { get { return R("Автокопирование при выделении", "Auto-copy on selection"); } }
        public static string MenuLeftLongPress { get { return R("Вставка долгим нажатием левой кнопки", "Paste with left button long press"); } }
        public static string MenuRightLongPress { get { return R("Меню базы долгим нажатием правой кнопки", "Base menu with right button long press"); } }
        public static string MenuPause { get { return R("Пауза всех функций", "Pause everything"); } }
        public static string MenuSaveToBase { get { return R("Сохранить в базу", "Save to base"); } }
        public static string MenuPasteFromBase { get { return R("Вставить из базы", "Paste from base"); } }
        public static string MenuDeleteFromBase { get { return R("Удалить из базы", "Delete from base"); } }
        public static string MenuExcludeApp(string exe) { return R("Отключить в " + exe, "Disable in " + exe); }
        public static string MenuIncludeApp(string exe) { return R("Включить в " + exe, "Enable in " + exe); }
        public static string MenuAutostart { get { return R("Автозапуск с Windows", "Start with Windows"); } }
        public static string MenuSettings { get { return R("Настройки (Autocopy.ini)", "Settings (Autocopy.ini)"); } }
        public static string MenuOpenFolder { get { return R("Открыть папку программы", "Open program folder"); } }
        public static string MenuRestartElevated { get { return R("Перезапустить от администратора", "Restart as administrator"); } }
        public static string MenuAbout { get { return R("О программе", "About"); } }
        public static string MenuExit { get { return R("Выход", "Exit"); } }

        public static string BaseEmpty { get { return R("(база пуста)", "(base is empty)"); } }
        public static string CuePaste(string preview) { return R("Отпустить — вставить «" + preview + "»", "Release to paste \"" + preview + "\""); }
        public static string CuePastePrevious(string preview) { return R("Отпустить — вставить прежнее «" + preview + "»", "Release to paste the previous \"" + preview + "\""); }
        public static string CueBase { get { return R("Отпустить — меню базы", "Release to open the base menu"); } }

        public static string SavedToBase(string title) { return R("Сохранено в базу: «" + title + "»", "Saved to base: \"" + title + "\""); }
        public static string AlreadyInBase { get { return R("Этот фрагмент уже есть в базе", "This snippet is already in the base"); } }
        public static string NoSelection { get { return R("Не найден выделенный текст", "No selected text found"); } }
        public static string CantActivate { get { return R("Не удалось переключиться в окно. Фрагмент — в буфере обмена, вставьте его вручную (Ctrl+V)", "Could not switch to the window. The snippet is on the clipboard — paste it manually (Ctrl+V)"); } }
        public static string ClipboardBusy { get { return R("Буфер обмена занят другой программой", "The clipboard is busy in another program"); } }
        public static string DeleteConfirm(string title) { return R("Удалить фрагмент «" + title + "»?", "Delete the snippet \"" + title + "\"?"); }
        public static string AlreadyRunning { get { return R("Autocopy уже запущен (смотрите в системном трее).", "Autocopy is already running (see the system tray)."); } }
        public static string HooksFailed { get { return R("Не удалось установить перехват мыши и клавиатуры — автокопирование не заработает. Попробуйте перезапустить программу.", "Could not install the mouse and keyboard hooks — auto-copy will not work. Try restarting the program."); } }
        public static string ErrorText(string message) { return R("Произошла ошибка. Программа продолжит работу, если это возможно.\n\n" + message, "An error occurred. The program will continue if possible.\n\n" + message); }

        public static string PreviewFiles(int n) { return R("файлы: " + n, "files: " + n); }
        public static string PreviewImage { get { return R("изображение", "image"); } }
        public static string PreviewNonText { get { return R("не текст", "non-text"); } }

        public static string AboutEmail { get { return "mail@alsnet.ru"; } }
        public static string MenuContact { get { return R("Связь:", "Contact:"); } }

        public static string AboutBody(int longPressMs)
        {
            string sec = (longPressMs / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            return R(
                "• Выделите текст мышью или клавиатурой — он сразу попадёт в буфер обмена (иконка мигает).\n" +
                "• Долгое нажатие левой кнопки (" + sec + " с) — вставка в месте нажатия.\n" +
                "• Выделили другой текст и сразу вставляете — подставится прежнее содержимое буфера.\n" +
                "• Долгое нажатие правой кнопки (" + sec + " с) — меню базы у курсора.\n" +
                "• Ctrl+V работает как обычно.\n\n" +
                "Подробнее о настройке и ограничениях — в README.md.",
                "• Select text with the mouse or keyboard — it is copied to the clipboard at once (the icon flashes).\n" +
                "• Long press of the left button (" + sec + " s) — paste where you pressed.\n" +
                "• Select new text and paste at once — the previous clipboard content is pasted instead.\n" +
                "• Long press of the right button (" + sec + " s) — base menu at the cursor.\n" +
                "• Ctrl+V works as usual.\n\n" +
                "See README.md for settings and limitations.");
        }
    }
}
