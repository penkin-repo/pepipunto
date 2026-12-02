using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Pepipunto.Core
{
    /// <summary>
    /// Выполняет программную замену текста в активном окне через SendInput (с флагом KEYEVENTF_UNICODE)
    /// и переключение раскладки клавиатуры окна.
    /// Все отправленные клавиши помечаются Windows флагом LLKHF_INJECTED и игнорируются KeyboardListener.
    /// </summary>
    public sealed class TextReplacer
    {
        private static readonly int InputSize = Marshal.SizeOf(typeof(NativeMethods.INPUT));

        /// <summary>
        /// Удаляет указанное количество символов (Backspace) и печатает новый текст + опциональный разделитель.
        /// </summary>
        public void ReplaceLastWord(int charsToDelete, string replacementText, int trailingDelimiterVk, TextScript targetScript)
        {
            if (charsToDelete <= 0 && string.IsNullOrEmpty(replacementText))
                return;

            // Отпускаем Shift/Ctrl/Alt на случай, если пользователь ещё держит их
            ReleaseModifierKeys();

            // Удаляем набранное слово (+ разделитель, если он уже ушёл в окно)
            if (charsToDelete > 0)
            {
                SendKeyRepeated(NativeMethods.VK_BACK, charsToDelete);
                Thread.Sleep(15);
            }

            // Переключаем раскладку активного окна
            if (targetScript == TextScript.Russian)
            {
                SwitchActiveWindowLayout(NativeMethods.LANG_RUSSIAN);
            }
            else if (targetScript == TextScript.English)
            {
                SwitchActiveWindowLayout(NativeMethods.LANG_ENGLISH);
            }

            // Вводим заменённый текст через Unicode SendInput (не зависит от текущей раскладки)
            if (!string.IsNullOrEmpty(replacementText))
            {
                SendUnicodeString(replacementText);
            }

            // Восстанавливаем разделитель (пробел / Enter / Tab), если он был удалён
            if (trailingDelimiterVk != 0)
            {
                SendKeyRepeated((ushort)trailingDelimiterVk, 1);
            }
        }

        /// <summary>
        /// Копирует выделенный текст из активного окна (Ctrl+C), применяет преобразование и вставляет обратно (Ctrl+V / Unicode).
        /// Должен вызываться в STA-потоке (например, UI-поток WPF).
        /// </summary>
        public bool TransformSelectionInSta(Func<string, string> transformer, TextScript? switchToScriptAfter)
        {
            if (transformer == null)
                return false;

            // Собственное копирование/вставка не должно попадать в историю буфера обмена
            ClipboardMonitor.SuppressCapture(1500);

            // Сохраняем текущее содержимое буфера обмена, чтобы вернуть его после замены.
            // Используем Win32-буфер напрямую: он не привязан к WPF-диспетчеру и не может
            // заблокировать поток хука (иначе «виснет» клавиатура во всей системе).
            string previousClipboard;
            bool clipboardReadable = NativeMethods.TryGetClipboardText(out previousClipboard);
            bool hadText = clipboardReadable && !string.IsNullOrEmpty(previousClipboard);

            try
            {
                ReleaseModifierKeys();
                string sentinel = "__PEPIPUNTO_SENTINEL_" + Guid.NewGuid().ToString("N");
                if (!NativeMethods.TrySetClipboardText(sentinel))
                    return false;

                SendChord(NativeMethods.VK_CONTROL, NativeMethods.VK_C);

                // Ожидаем обновления буфера обмена (Ctrl+C). Обычно это единицы миллисекунд,
                // но даём запас для «тяжёлых» редакторов/браузеров.
                string selected = sentinel;
                for (int waitStep = 0; waitStep < 6; waitStep++)
                {
                    Thread.Sleep(15);

                    string probe;
                    if (!NativeMethods.TryGetClipboardText(out probe))
                        continue;

                    selected = probe;
                    if (!string.IsNullOrEmpty(selected) && selected != sentinel)
                        break;
                }

                if (string.IsNullOrEmpty(selected) || selected == sentinel)
                {
                    return false;
                }

                string transformed = transformer(selected);
                if (string.IsNullOrEmpty(transformed) || transformed == selected)
                {
                    return false;
                }

                if (switchToScriptAfter.HasValue)
                {
                    if (switchToScriptAfter.Value == TextScript.Russian)
                        SwitchActiveWindowLayout(NativeMethods.LANG_RUSSIAN);
                    else if (switchToScriptAfter.Value == TextScript.English)
                        SwitchActiveWindowLayout(NativeMethods.LANG_ENGLISH);
                }

                if (!NativeMethods.TrySetClipboardText(transformed))
                    return false;

                Thread.Sleep(15);
                SendChord(NativeMethods.VK_CONTROL, NativeMethods.VK_V);
                // Даём целевому окну время прочитать буфер обмена до его восстановления
                Thread.Sleep(80);

                return true;
            }
            finally
            {
                if (hadText)
                {
                    NativeMethods.TrySetClipboardText(previousClipboard);
                }
                else if (clipboardReadable)
                {
                    // Буфер был пуст — очищаем за собой (но только если смогли его прочитать)
                    NativeMethods.TryClearClipboard();
                }
            }
        }

        /// <summary>
        /// Переключает раскладку клавиатуры активного окна на нужный LANGID (0x0409 EN / 0x0419 RU).
        /// </summary>
        public void SwitchActiveWindowLayout(ushort targetLangId)
        {
            IntPtr hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
                return;

            IntPtr targetHkl = FindInstalledLayout(targetLangId);
            if (targetHkl == IntPtr.Zero)
            {
                string klid = targetLangId == NativeMethods.LANG_RUSSIAN ? "00000419" : "00000409";
                targetHkl = NativeMethods.LoadKeyboardLayout(klid, NativeMethods.KLF_ACTIVATE);
            }

            if (targetHkl != IntPtr.Zero)
            {
                NativeMethods.PostMessage(hwnd, NativeMethods.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, targetHkl);
            }
        }

        private static IntPtr FindInstalledLayout(ushort langId)
        {
            int count = NativeMethods.GetKeyboardLayoutList(0, null);
            if (count <= 0)
                return IntPtr.Zero;

            IntPtr[] list = new IntPtr[count];
            NativeMethods.GetKeyboardLayoutList(count, list);

            for (int i = 0; i < list.Length; i++)
            {
                ushort currentLang = (ushort)((long)list[i] & 0xFFFF);
                if (currentLang == langId)
                    return list[i];
            }

            return IntPtr.Zero;
        }

        /// <summary>
        /// Отпускает Shift/Ctrl/Alt, если они ещё физически зажаты, чтобы Unicode-ввод
        /// не превратился в управляющие символы. Также используется модулем быстрых фраз.
        /// </summary>
        public static void ReleaseModifierKeys()
        {
            int[] modifiers =
            {
                NativeMethods.VK_LSHIFT, NativeMethods.VK_RSHIFT, NativeMethods.VK_SHIFT,
                NativeMethods.VK_LCONTROL, NativeMethods.VK_RCONTROL, NativeMethods.VK_CONTROL,
                NativeMethods.VK_LMENU, NativeMethods.VK_RMENU, NativeMethods.VK_MENU
            };

            List<NativeMethods.INPUT> inputs = new List<NativeMethods.INPUT>();
            for (int i = 0; i < modifiers.Length; i++)
            {
                if (NativeMethods.IsKeyDown(modifiers[i]))
                {
                    inputs.Add(CreateKeyInput((ushort)modifiers[i], 0, NativeMethods.KEYEVENTF_KEYUP));
                }
            }

            if (inputs.Count > 0)
            {
                NativeMethods.SendInput((uint)inputs.Count, inputs.ToArray(), InputSize);
                Thread.Sleep(15);
            }
        }

        private static void SendKeyRepeated(ushort vk, int count)
        {
            if (count <= 0)
                return;

            NativeMethods.INPUT[] inputs = new NativeMethods.INPUT[count * 2];
            for (int i = 0; i < count; i++)
            {
                inputs[i * 2] = CreateKeyInput(vk, 0, 0);
                inputs[i * 2 + 1] = CreateKeyInput(vk, 0, NativeMethods.KEYEVENTF_KEYUP);
            }

            NativeMethods.SendInput((uint)inputs.Length, inputs, InputSize);
        }

        /// <summary>
        /// Отправляет простое сочетание клавиш (модификатор + клавиша), например Ctrl + V.
        /// </summary>
        public static void SendChord(ushort modifierVk, ushort keyVk)
        {
            NativeMethods.INPUT[] inputs = new NativeMethods.INPUT[4];
            inputs[0] = CreateKeyInput(modifierVk, 0, 0);
            inputs[1] = CreateKeyInput(keyVk, 0, 0);
            inputs[2] = CreateKeyInput(keyVk, 0, NativeMethods.KEYEVENTF_KEYUP);
            inputs[3] = CreateKeyInput(modifierVk, 0, NativeMethods.KEYEVENTF_KEYUP);

            NativeMethods.SendInput((uint)inputs.Length, inputs, InputSize);
        }

        /// <summary>
        /// Печатает произвольный Unicode-текст в активное окно (независимо от раскладки).
        /// </summary>
        public static void SendUnicodeString(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;

            List<NativeMethods.INPUT> inputs = new List<NativeMethods.INPUT>(text.Length * 2);
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\r')
                    continue;

                if (ch == '\n')
                {
                    inputs.Add(CreateKeyInput(NativeMethods.VK_RETURN, 0, 0));
                    inputs.Add(CreateKeyInput(NativeMethods.VK_RETURN, 0, NativeMethods.KEYEVENTF_KEYUP));
                    continue;
                }

                inputs.Add(CreateKeyInput(0, ch, NativeMethods.KEYEVENTF_UNICODE));
                inputs.Add(CreateKeyInput(0, ch, NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP));
            }

            if (inputs.Count > 0)
            {
                NativeMethods.SendInput((uint)inputs.Count, inputs.ToArray(), InputSize);
            }
        }

        private static NativeMethods.INPUT CreateKeyInput(ushort vk, ushort scan, uint flags)
        {
            NativeMethods.INPUT input = new NativeMethods.INPUT();
            input.type = NativeMethods.INPUT_KEYBOARD;
            input.U.ki = new NativeMethods.KEYBDINPUT
            {
                wVk = vk,
                wScan = scan,
                dwFlags = flags,
                time = 0,
                dwExtraInfo = UIntPtr.Zero
            };
            return input;
        }
    }
}
