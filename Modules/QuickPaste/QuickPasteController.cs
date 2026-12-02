using System;
using System.Threading;
using System.Windows;
using Pepipunto.Core;
using Pepipunto.Models;
using Pepipunto.Services;

namespace Pepipunto.Modules.QuickPaste
{
    /// <summary>
    /// Связывает Ctrl + U, окно быстрых фраз и вставку текста в предыдущее активное окно.
    /// Работает на UI-потоке: хук только просит открыть попап через событие ядра.
    /// </summary>
    public sealed class QuickPasteController : IDisposable
    {
        private readonly SwitcherEngine _engine;
        private readonly QuickDataService _data;
        private readonly AppSettings _settings;
        private readonly ClipboardMonitor _monitor;

        private QuickPastePopup _popup;
        private IntPtr _previousWindow = IntPtr.Zero;
        private string _pendingText;
        private int _lastToggleTick = int.MinValue / 2;
        private bool _disposed;

        public QuickPasteController(SwitcherEngine engine, QuickDataService data, AppSettings settings, ClipboardMonitor monitor)
        {
            _engine = engine;
            _data = data;
            _settings = settings;
            _monitor = monitor;

            if (_engine != null)
            {
                _engine.QuickPasteRequested += OnQuickPasteRequested;
            }

            if (monitor != null)
            {
                monitor.TextCopied += OnClipboardTextCopied;
            }
        }

        /// <summary>
        /// Вызывается из потока хука: никакой работы здесь, только переключение на UI-поток.
        /// </summary>
        private void OnQuickPasteRequested(object sender, EventArgs e)
        {
            // Игнорируем автоповтор удержания Ctrl + U
            int now = Environment.TickCount;
            if (unchecked(now - _lastToggleTick) < 350)
                return;

            _lastToggleTick = now;

            Application app = Application.Current;
            if (app == null)
                return;

            try
            {
                app.Dispatcher.BeginInvoke(new Action(TogglePopup));
            }
            catch
            {
                // Приложение закрывается — открывать нечего
            }
        }

        private void TogglePopup()
        {
            if (_disposed)
                return;

            if (_popup != null)
            {
                ClosePopup();
                return;
            }

            _previousWindow = NativeMethods.GetForegroundWindow();
            _pendingText = null;

            // Незаконченное слово в буфере хука уже не актуально: продолжение набора
            // после вставки не должно слипаться с ним в одно «слово».
            if (_engine != null && _engine.Listener != null)
            {
                _engine.Listener.ClearBuffer();
            }

            QuickPastePopup popup = new QuickPastePopup(_data.Root, _data.History);
            popup.InsertRequested += Popup_InsertRequested;
            popup.Closed += Popup_Closed;
            _popup = popup;

            // Пока окошко открыто, хук не должен собирать буфер слова и ловить свои же хоткеи
            if (_engine != null && _engine.Listener != null)
            {
                _engine.Listener.IsPaused = true;
            }

            popup.Show();

            // Просто Show()/Activate() не отбирают фокус у чужого процесса, поэтому
            // активируем окно через Win32 и уже потом ставим курсор в строку поиска.
            IntPtr handle = new System.Windows.Interop.WindowInteropHelper(popup).Handle;
            NativeMethods.ForceForegroundWindow(handle);
            popup.Activate();
            popup.FocusSearch();
        }

        private void Popup_InsertRequested(object sender, string text)
        {
            _pendingText = text;
            if (_popup != null)
            {
                _popup.Close();
            }
        }

        private void Popup_Closed(object sender, EventArgs e)
        {
            QuickPastePopup popup = sender as QuickPastePopup;
            if (popup != null)
            {
                popup.InsertRequested -= Popup_InsertRequested;
                popup.Closed -= Popup_Closed;
            }

            _popup = null;

            if (_engine != null && _engine.Listener != null)
            {
                _engine.Listener.IsPaused = false;
            }

            IntPtr target = _previousWindow;
            _previousWindow = IntPtr.Zero;

            string text = _pendingText;
            _pendingText = null;

            if (popup == null || popup.RestoreFocusOnClose)
            {
                if (target != IntPtr.Zero)
                {
                    NativeMethods.SetForegroundWindow(target);
                }
            }

            if (!string.IsNullOrEmpty(text))
            {
                InsertText(target, text);
            }
        }

        private static void InsertText(IntPtr target, string text)
        {
            // Вставка идёт вне UI-потока: SetForegroundWindow + SendInput не должны
            // подвешивать окно настроек и тем более поток хука.
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Thread.Sleep(60);
                    if (target != IntPtr.Zero)
                    {
                        NativeMethods.SetForegroundWindow(target);
                    }

                    Thread.Sleep(60);
                    TextReplacer.ReleaseModifierKeys();

                    // Многострочные фразы вставляем через буфер обмена: VK_RETURN в мессенджерах
                    // отправляет сообщение вместо переноса строки.
                    if (ContainsLineBreak(text))
                    {
                        PasteViaClipboard(text);
                    }
                    else
                    {
                        SendTextChunked(text);
                    }
                }
                catch
                {
                    // Вставка не должна ронять приложение
                }
            });
        }

        private static bool ContainsLineBreak(string text)
        {
            return text.IndexOf('\n') >= 0 || text.IndexOf('\r') >= 0;
        }

        private static void PasteViaClipboard(string text)
        {
            string previous;
            bool hadText = NativeMethods.TryGetClipboardText(out previous) && !string.IsNullOrEmpty(previous);

            ClipboardMonitor.SuppressCapture(1200);
            if (!NativeMethods.TrySetClipboardText(text))
                return;

            Thread.Sleep(30);
            TextReplacer.SendChord((ushort)NativeMethods.VK_CONTROL, (ushort)NativeMethods.VK_V);
            Thread.Sleep(150);

            // Возвращаем прежнее содержимое буфера обмена
            if (hadText)
            {
                NativeMethods.TrySetClipboardText(previous);
            }
            else
            {
                NativeMethods.TryClearClipboard();
            }
        }

        private static void SendTextChunked(string text)
        {
            const int chunkSize = 120;
            int index = 0;

            while (index < text.Length)
            {
                int length = Math.Min(chunkSize, text.Length - index);

                // Не разрываем суррогатную пару между двумя SendInput
                if (index + length < text.Length && char.IsHighSurrogate(text[index + length - 1]))
                {
                    length--;
                }

                if (length <= 0)
                {
                    length = Math.Min(chunkSize, text.Length - index);
                }

                TextReplacer.SendUnicodeString(text.Substring(index, length));
                index += length;

                if (index < text.Length)
                {
                    Thread.Sleep(8);
                }
            }
        }

        private void OnClipboardTextCopied(object sender, string text)
        {
            if (_disposed || _data == null)
                return;

            string processName = NativeMethods.GetForegroundProcessName();
            _data.AddClipboardText(text, processName, _settings != null ? _settings.ExcludedProcesses : null);
        }

        private void ClosePopup()
        {
            QuickPastePopup popup = _popup;
            if (popup == null)
                return;

            popup.Close();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            if (_engine != null)
            {
                _engine.QuickPasteRequested -= OnQuickPasteRequested;
            }

            if (_monitor != null)
            {
                _monitor.TextCopied -= OnClipboardTextCopied;
            }

            ClosePopup();
        }
    }
}
