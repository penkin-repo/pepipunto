using System;
using System.Threading;
using System.Windows.Interop;

namespace Pepipunto.Core
{
    /// <summary>
    /// Отслеживает изменения буфера обмена через AddClipboardFormatListener.
    /// Окно создаётся как message-only (HWND_MESSAGE), поэтому не появляется на экране.
    /// Чтение текста идёт напрямую через Win32 (NativeMethods), без System.Windows.Clipboard.
    /// </summary>
    public sealed class ClipboardMonitor : IDisposable
    {
        private HwndSource _source;
        private bool _disposed;

        // Подавление захвата: собственная замена текста (Ctrl+C/Ctrl+V) не должна
        // попадать в историю. Отметка времени вместо флага — потому что WM_CLIPBOARDUPDATE
        // приходит асинхронно, уже после завершения операции.
        private static long _suppressUntilTicks;

        /// <summary>
        /// Срабатывает при появлении в буфере нового текста. Вызывается в UI-потоке.
        /// </summary>
        public event EventHandler<string> TextCopied;

        public void Start()
        {
            if (_source != null || _disposed)
                return;

            HwndSourceParameters parameters = new HwndSourceParameters("Pepipunto.ClipboardMonitor");
            parameters.ParentWindow = NativeMethods.HWND_MESSAGE;
            parameters.Width = 0;
            parameters.Height = 0;
            parameters.WindowStyle = 0;

            _source = new HwndSource(parameters);
            _source.AddHook(WndProc);
            NativeMethods.AddClipboardFormatListener(_source.Handle);
        }

        /// <summary>
        /// Не записывать изменения буфера в историю указанное время (мс).
        /// </summary>
        public static void SuppressCapture(int milliseconds)
        {
            Interlocked.Exchange(ref _suppressUntilTicks, DateTime.UtcNow.AddMilliseconds(milliseconds).Ticks);
        }

        private static bool IsCaptureSuppressed()
        {
            long until = Interlocked.Read(ref _suppressUntilTicks);
            return until != 0 && DateTime.UtcNow.Ticks < until;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_CLIPBOARDUPDATE && !IsCaptureSuppressed())
            {
                string text;
                if (NativeMethods.TryGetClipboardText(out text) && !string.IsNullOrEmpty(text))
                {
                    EventHandler<string> handler = TextCopied;
                    if (handler != null)
                    {
                        handler(this, text);
                    }
                }
            }

            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            if (_source != null)
            {
                NativeMethods.RemoveClipboardFormatListener(_source.Handle);
                _source.RemoveHook(WndProc);
                _source.Dispose();
                _source = null;
            }
        }
    }
}
