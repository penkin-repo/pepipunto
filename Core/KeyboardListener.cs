using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Pepipunto.Core
{
    /// <summary>
    /// Аргументы события завершения ввода слова (нажатие пробела, Enter или Tab).
    /// </summary>
    public sealed class WordCompletedEventArgs : EventArgs
    {
        public string Word { get; private set; }
        public int DelimiterVirtualKey { get; private set; }
        public ushort LayoutLangId { get; private set; }
        public string ProcessName { get; private set; }

        public WordCompletedEventArgs(string word, int delimiterVirtualKey, ushort layoutLangId, string processName)
        {
            Word = word;
            DelimiterVirtualKey = delimiterVirtualKey;
            LayoutLangId = layoutLangId;
            ProcessName = processName;
        }
    }

    /// <summary>
    /// Аргументы события нажатия горячей клавиши.
    /// </summary>
    public sealed class HotkeyEventArgs : EventArgs
    {
        public int VirtualKey { get; private set; }
        public bool Shift { get; private set; }
        public bool Control { get; private set; }
        public bool Alt { get; private set; }
        public bool Suppress { get; set; }

        public HotkeyEventArgs(int virtualKey, bool shift, bool control, bool alt)
        {
            VirtualKey = virtualKey;
            Shift = shift;
            Control = control;
            Alt = alt;
        }
    }

    /// <summary>
    /// Глобальный перехватчик клавиатуры на базе SetWindowsHookEx (WH_KEYBOARD_LL).
    /// Собирает печатаемые символы в StringBuilder, сбрасывает буфер при пробеле, Enter, стрелках
    /// и смене активного окна, а также игнорирует искусственные нажатия (LLKHF_INJECTED).
    /// </summary>
    public sealed class KeyboardListener : IDisposable
    {
        private const double DoubleShiftMaxIntervalMs = 420.0;
        private const double SingleShiftMaxHoldMs = 350.0;
        private static readonly double StopwatchTicksToMs = 1000.0 / Stopwatch.Frequency;

        private readonly StringBuilder _currentWord = new StringBuilder(64);
        private readonly object _bufferLock = new object();

        // Храним делегат в поле класса, чтобы сборщик мусора не удалил его пока хук активен
        private readonly NativeMethods.LowLevelKeyboardProc _hookProc;

        // Хук WH_KEYBOARD_LL обслуживается отдельным фоновым потоком с собственным
        // циклом сообщений. Это критично: система ждёт возврата из callback хука,
        // и если тот же поток занят UI-работой или заменой текста — вся клавиатура «виснет».
        private Thread _hookThread;
        private uint _hookThreadId;
        private IntPtr _hookHandle = IntPtr.Zero;
        private IntPtr _moduleHandle = IntPtr.Zero;
        private int _hookErrorCode;
        private volatile bool _hookRunning;
        private readonly ManualResetEventSlim _hookReady = new ManualResetEventSlim(false);

        private IntPtr _lastForegroundWindow = IntPtr.Zero;
        private bool _disposed;
        private volatile bool _isPaused;

        // Состояние для распознавания чистого двойного нажатия левого Shift
        private bool _leftShiftDown;
        private bool _leftShiftUsedWithOtherKey;
        private long _leftShiftDownTimestamp;
        private long _lastLeftShiftTapTimestamp;

        /// <summary>
        /// Срабатывает при завершении слова (пробел, Enter, Tab).
        /// </summary>
        public event EventHandler<WordCompletedEventArgs> WordCompleted;

        /// <summary>
        /// Срабатывает при изменении текущего буфера слова.
        /// </summary>
        public event EventHandler<string> BufferChanged;

        /// <summary>
        /// Срабатывает при нажатии горячих клавиш (например, Pause/Break, Ctrl+Shift+U).
        /// Если обработчик установит Suppress = true, клавиша не будет передана активному окну.
        /// </summary>
        public event EventHandler<HotkeyEventArgs> HotkeyPressed;

        /// <summary>
        /// Срабатывает при быстром двойном нажатии левого Shift без зажатия других клавиш.
        /// </summary>
        public event EventHandler DoubleLeftShiftPressed;

        /// <summary>
        /// Приостанавливает обработку нажатий (например, на время программной замены текста).
        /// volatile — чтобы фоновый поток замены сразу виделся потоком хука.
        /// </summary>
        public bool IsPaused
        {
            get { return _isPaused; }
            set { _isPaused = value; }
        }

        /// <summary>
        /// Возвращает текущее набираемое слово из буфера.
        /// </summary>
        public string CurrentWord
        {
            get
            {
                lock (_bufferLock)
                {
                    return _currentWord.ToString();
                }
            }
        }

        public bool IsRunning
        {
            get { return _hookRunning; }
        }

        public KeyboardListener()
        {
            _hookProc = HookCallback;
        }

        /// <summary>
        /// Устанавливает глобальный низкоуровневый хук клавиатуры на выделенном фоновом
        /// потоке с собственным циклом сообщений. Вызывать можно из любого потока.
        /// </summary>
        public void Start()
        {
            if (_disposed)
                throw new ObjectDisposedException("KeyboardListener");

            if (_hookRunning)
                return;

            IntPtr moduleHandle = IntPtr.Zero;
            using (Process curProcess = Process.GetCurrentProcess())
            using (ProcessModule curModule = curProcess.MainModule)
            {
                if (curModule != null)
                {
                    moduleHandle = NativeMethods.GetModuleHandle(curModule.ModuleName);
                }
            }

            _moduleHandle = moduleHandle;
            _hookErrorCode = 0;
            _hookReady.Reset();

            Thread thread = new Thread(HookThreadProc)
            {
                IsBackground = true,
                Name = "Pepipunto.KeyboardHook"
            };

            _hookThread = thread;
            thread.Start();

            if (!_hookReady.Wait(5000))
            {
                throw new Win32Exception("Не удалось запустить поток перехвата клавиатуры (тайм-аут).");
            }

            if (_hookErrorCode != 0)
            {
                throw new Win32Exception(_hookErrorCode, "Не удалось установить глобальный хук клавиатуры (WH_KEYBOARD_LL).");
            }
        }

        /// <summary>
        /// Запускается на выделенном потоке: создаёт очередь сообщений, ставит хук
        /// и прокачивает сообщения до получения WM_QUIT.
        /// </summary>
        private void HookThreadProc()
        {
            _hookThreadId = NativeMethods.GetCurrentThreadId();

            // Принудительно создаём очередь сообщений для этого потока,
            // иначе низкоуровневый хук не сможет доставлять события.
            NativeMethods.MSG msg;
            NativeMethods.PeekMessage(out msg, IntPtr.Zero, 0, 0, NativeMethods.PM_NOREMOVE);

            IntPtr hook = NativeMethods.SetWindowsHookEx(
                NativeMethods.WH_KEYBOARD_LL,
                _hookProc,
                _moduleHandle,
                0);

            if (hook == IntPtr.Zero)
            {
                _hookErrorCode = Marshal.GetLastWin32Error();
                _hookReady.Set();
                return;
            }

            _hookHandle = hook;
            _hookRunning = true;
            _hookReady.Set();

            try
            {
                while (true)
                {
                    int result = NativeMethods.GetMessage(out msg, IntPtr.Zero, 0, 0);
                    if (result == 0 || result == -1)
                        break;

                    NativeMethods.TranslateMessage(ref msg);
                    NativeMethods.DispatchMessage(ref msg);
                }
            }
            finally
            {
                if (_hookHandle != IntPtr.Zero)
                {
                    NativeMethods.UnhookWindowsHookEx(_hookHandle);
                    _hookHandle = IntPtr.Zero;
                }

                _hookRunning = false;
            }
        }

        /// <summary>
        /// Снимает глобальный хук клавиатуры (останавливает поток хука) и очищает буфер.
        /// </summary>
        public void Stop()
        {
            uint threadId = _hookThreadId;
            if (threadId != 0)
            {
                NativeMethods.PostThreadMessage(threadId, NativeMethods.WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
            }

            Thread thread = _hookThread;
            _hookThread = null;
            _hookThreadId = 0;

            if (thread != null && thread.IsAlive && thread != Thread.CurrentThread)
            {
                thread.Join(500);
            }

            ResetDoubleShiftState();
            ClearBuffer();
        }

        /// <summary>
        /// Очищает буфер текущего слова.
        /// </summary>
        public void ClearBuffer()
        {
            bool hadContent;
            lock (_bufferLock)
            {
                hadContent = _currentWord.Length > 0;
                _currentWord.Clear();
            }

            if (hadContent)
            {
                RaiseBufferChanged(string.Empty);
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && !IsPaused)
            {
                int msg = wParam.ToInt32();
                bool isKeyDown = msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN;
                bool isKeyUp = msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP;

                if (isKeyDown || isKeyUp)
                {
                    NativeMethods.KBDLLHOOKSTRUCT hookStruct =
                        (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.KBDLLHOOKSTRUCT));

                    // Игнорируем искусственно сгенерированные нажатия (SendInput / keybd_event и т.п.)
                    if ((hookStruct.flags & (NativeMethods.LLKHF_INJECTED | NativeMethods.LLKHF_LOWER_IL_INJECTED)) == 0)
                    {
                        if (isKeyDown)
                        {
                            bool suppress = ProcessKeyDown(hookStruct);
                            if (suppress)
                            {
                                return (IntPtr)1;
                            }
                        }
                        else if (isKeyUp)
                        {
                            ProcessKeyUp(hookStruct);
                        }
                    }
                }
            }

            return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        private void ResetDoubleShiftState()
        {
            _leftShiftDown = false;
            _leftShiftUsedWithOtherKey = false;
            _leftShiftDownTimestamp = 0;
            _lastLeftShiftTapTimestamp = 0;
        }

        private void ProcessKeyUp(NativeMethods.KBDLLHOOKSTRUCT hookStruct)
        {
            int vkCode = (int)hookStruct.vkCode;
            if (vkCode != NativeMethods.VK_LSHIFT)
                return;

            if (!_leftShiftDown)
                return;

            _leftShiftDown = false;
            long now = Stopwatch.GetTimestamp();
            double holdMs = (now - _leftShiftDownTimestamp) * StopwatchTicksToMs;

            bool otherModifierDown =
                NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_MENU) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_RWIN) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_RSHIFT);

            if (!_leftShiftUsedWithOtherKey && !otherModifierDown && holdMs <= SingleShiftMaxHoldMs)
            {
                if (_lastLeftShiftTapTimestamp != 0)
                {
                    double intervalMs = (now - _lastLeftShiftTapTimestamp) * StopwatchTicksToMs;
                    if (intervalMs <= DoubleShiftMaxIntervalMs)
                    {
                        _lastLeftShiftTapTimestamp = 0;
                        var handler = DoubleLeftShiftPressed;
                        if (handler != null)
                        {
                            handler(this, EventArgs.Empty);
                        }
                        return;
                    }
                }

                _lastLeftShiftTapTimestamp = now;
            }
            else
            {
                _lastLeftShiftTapTimestamp = 0;
            }
        }

        private bool ProcessKeyDown(NativeMethods.KBDLLHOOKSTRUCT hookStruct)
        {
            int vkCode = (int)hookStruct.vkCode;

            // Если пользователь переключился на другое окно — сбрасываем незавершенный буфер и счётчик двойного Shift
            IntPtr foregroundWindow = NativeMethods.GetForegroundWindow();
            if (foregroundWindow != _lastForegroundWindow)
            {
                _lastForegroundWindow = foregroundWindow;
                _lastLeftShiftTapTimestamp = 0;
                ClearBuffer();
            }

            // Отслеживаем чистые нажатия левого Shift для двойного Shift (игнорируя автоповтор при удержании)
            if (vkCode == NativeMethods.VK_LSHIFT)
            {
                if (!_leftShiftDown)
                {
                    _leftShiftDown = true;
                    _leftShiftDownTimestamp = Stopwatch.GetTimestamp();
                    bool otherModifierDown =
                        NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL) ||
                        NativeMethods.IsKeyDown(NativeMethods.VK_MENU) ||
                        NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) ||
                        NativeMethods.IsKeyDown(NativeMethods.VK_RWIN) ||
                        NativeMethods.IsKeyDown(NativeMethods.VK_RSHIFT);
                    _leftShiftUsedWithOtherKey = otherModifierDown;
                    if (otherModifierDown)
                    {
                        _lastLeftShiftTapTimestamp = 0;
                    }
                }
                return false;
            }

            // Любая другая клавиша сбрасывает серию двойного левого Shift
            if (_leftShiftDown)
            {
                _leftShiftUsedWithOtherKey = true;
            }
            _lastLeftShiftTapTimestamp = 0;

            // Игнорируем одиночные нажатия самих клавиш-модификаторов
            if (IsModifierKey(vkCode))
                return false;

            bool shiftDown = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
            bool ctrlDown = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
            bool altDown = NativeMethods.IsKeyDown(NativeMethods.VK_MENU);
            bool winDown = NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN);

            // Проверка горячих клавиш (Pause/Break, Ctrl+Shift+N и т.д.)
            if (IsPotentialHotkey(vkCode, shiftDown, ctrlDown, altDown))
            {
                var hotkeyArgs = new HotkeyEventArgs(vkCode, shiftDown, ctrlDown, altDown);
                var handler = HotkeyPressed;
                if (handler != null)
                {
                    handler(this, hotkeyArgs);
                    if (hotkeyArgs.Suppress)
                        return true;
                }
            }

            // Любые сочетания с Ctrl, Alt или Win (кроме AltGr = Ctrl+Alt) нарушают линейный ввод слова — сбрасываем буфер
            bool isAltGr = ctrlDown && altDown;
            if ((ctrlDown || altDown || winDown) && !isAltGr)
            {
                ClearBuffer();
                return false;
            }

            // Пробел, Enter, Tab — завершают слово и сбрасывают буфер
            if (vkCode == NativeMethods.VK_SPACE ||
                vkCode == NativeMethods.VK_RETURN ||
                vkCode == NativeMethods.VK_TAB)
            {
                string completedWord;
                lock (_bufferLock)
                {
                    completedWord = _currentWord.ToString();
                    _currentWord.Clear();
                }

                if (completedWord.Length > 0)
                {
                    RaiseBufferChanged(string.Empty);
                    RaiseWordCompleted(completedWord, vkCode);
                }

                return false;
            }

            // Стрелки и навигационные клавиши — сбрасываем буфер
            if (IsNavigationOrResetKey(vkCode))
            {
                ClearBuffer();
                return false;
            }

            // Backspace — удаляем последний символ из буфера
            if (vkCode == NativeMethods.VK_BACK)
            {
                string updated = null;
                lock (_bufferLock)
                {
                    if (_currentWord.Length > 0)
                    {
                        _currentWord.Length--;
                        updated = _currentWord.ToString();
                    }
                }

                if (updated != null)
                {
                    RaiseBufferChanged(updated);
                }

                return false;
            }

            // Преобразуем нажатие в символ с учетом раскладки активного окна, Shift и CapsLock
            string translated = TranslateKeyToUnicode(hookStruct.vkCode, hookStruct.scanCode, foregroundWindow);
            if (!string.IsNullOrEmpty(translated))
            {
                string updated = null;
                lock (_bufferLock)
                {
                    // Защита от переполнения буфера при аномально длинных строках без пробелов
                    if (_currentWord.Length > 128)
                    {
                        _currentWord.Clear();
                    }

                    for (int i = 0; i < translated.Length; i++)
                    {
                        char ch = translated[i];
                        if (!char.IsControl(ch) && !char.IsWhiteSpace(ch))
                        {
                            _currentWord.Append(ch);
                        }
                    }

                    updated = _currentWord.ToString();
                }

                if (updated != null)
                {
                    RaiseBufferChanged(updated);
                }
            }

            return false;
        }

        private static bool IsModifierKey(int vkCode)
        {
            return vkCode == NativeMethods.VK_SHIFT ||
                   vkCode == NativeMethods.VK_LSHIFT ||
                   vkCode == NativeMethods.VK_RSHIFT ||
                   vkCode == NativeMethods.VK_CONTROL ||
                   vkCode == NativeMethods.VK_LCONTROL ||
                   vkCode == NativeMethods.VK_RCONTROL ||
                   vkCode == NativeMethods.VK_MENU ||
                   vkCode == NativeMethods.VK_LMENU ||
                   vkCode == NativeMethods.VK_RMENU ||
                   vkCode == NativeMethods.VK_LWIN ||
                   vkCode == NativeMethods.VK_RWIN ||
                   vkCode == NativeMethods.VK_CAPITAL;
        }

        private static bool IsNavigationOrResetKey(int vkCode)
        {
            return vkCode == NativeMethods.VK_LEFT ||
                   vkCode == NativeMethods.VK_RIGHT ||
                   vkCode == NativeMethods.VK_UP ||
                   vkCode == NativeMethods.VK_DOWN ||
                   vkCode == NativeMethods.VK_HOME ||
                   vkCode == NativeMethods.VK_END ||
                   vkCode == NativeMethods.VK_PRIOR ||
                   vkCode == NativeMethods.VK_NEXT ||
                   vkCode == NativeMethods.VK_DELETE ||
                   vkCode == NativeMethods.VK_ESCAPE;
        }

        private static bool IsPotentialHotkey(int vkCode, bool shift, bool ctrl, bool alt)
        {
            // Pause/Break (ручная конвертация слова/выделения)
            if (vkCode == NativeMethods.VK_PAUSE)
                return true;

            // Ctrl + U (быстрые фразы) — отдельно от Ctrl + Shift + U (число прописью)
            if (ctrl && !shift && !alt && vkCode == NativeMethods.VK_U)
                return true;

            // Ctrl + Shift + U — число прописью, как в Punto Switcher
            if (ctrl && shift && !alt && vkCode == NativeMethods.VK_U)
                return true;

            return false;
        }

        private static string TranslateKeyToUnicode(uint vkCode, uint scanCode, IntPtr foregroundWindow)
        {
            byte[] keyState = new byte[256];

            if (NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT))
            {
                keyState[NativeMethods.VK_SHIFT] = 0x80;
            }
            if (NativeMethods.IsKeyToggled(NativeMethods.VK_CAPITAL))
            {
                keyState[NativeMethods.VK_CAPITAL] = 0x01;
            }
            if (NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL) && NativeMethods.IsKeyDown(NativeMethods.VK_MENU))
            {
                keyState[NativeMethods.VK_CONTROL] = 0x80;
                keyState[NativeMethods.VK_MENU] = 0x80;
            }

            uint processId;
            uint threadId = foregroundWindow != IntPtr.Zero
                ? NativeMethods.GetWindowThreadProcessId(foregroundWindow, out processId)
                : 0;
            IntPtr hkl = NativeMethods.GetKeyboardLayout(threadId);

            StringBuilder sb = new StringBuilder(8);
            // Флаг 0x04 (Windows 10 1607+) не изменяет состояние мертвых клавиш в системе
            int result = NativeMethods.ToUnicodeEx(vkCode, scanCode, keyState, sb, sb.Capacity, 0x04, hkl);

            if (result > 0)
            {
                return sb.ToString(0, Math.Min(result, sb.Length));
            }

            return string.Empty;
        }

        private void RaiseWordCompleted(string word, int delimiterVk)
        {
            var handler = WordCompleted;
            if (handler == null)
                return;

            ushort langId = NativeMethods.GetActiveLayoutLangId();
            string processName = NativeMethods.GetForegroundProcessName();
            handler(this, new WordCompletedEventArgs(word, delimiterVk, langId, processName));
        }

        private void RaiseBufferChanged(string current)
        {
            var handler = BufferChanged;
            if (handler != null)
            {
                handler(this, current);
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            Stop();
            _disposed = true;
            _hookReady.Dispose();
        }
    }
}
