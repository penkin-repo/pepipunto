using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Pepipunto.Core
{
    internal static class NativeMethods
    {
        public const int WH_KEYBOARD_LL = 13;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_KEYUP = 0x0101;
        public const int WM_SYSKEYDOWN = 0x0104;
        public const int WM_SYSKEYUP = 0x0105;
        public const int WM_INPUTLANGCHANGEREQUEST = 0x0050;

        // Флаги KBDLLHOOKSTRUCT
        public const uint LLKHF_EXTENDED = 0x00000001;
        public const uint LLKHF_LOWER_IL_INJECTED = 0x00000002;
        public const uint LLKHF_INJECTED = 0x00000010;
        public const uint LLKHF_ALTDOWN = 0x00000020;
        public const uint LLKHF_UP = 0x00000080;

        // Виртуальные коды клавиш
        public const int VK_BACK = 0x08;
        public const int VK_TAB = 0x09;
        public const int VK_RETURN = 0x0D;
        public const int VK_SHIFT = 0x10;
        public const int VK_CONTROL = 0x11;
        public const int VK_MENU = 0x12; // Alt
        public const int VK_PAUSE = 0x13;
        public const int VK_CAPITAL = 0x14; // CapsLock
        public const int VK_ESCAPE = 0x1B;
        public const int VK_SPACE = 0x20;
        public const int VK_PRIOR = 0x21; // PageUp
        public const int VK_NEXT = 0x22;  // PageDown
        public const int VK_END = 0x23;
        public const int VK_HOME = 0x24;
        public const int VK_LEFT = 0x25;
        public const int VK_UP = 0x26;
        public const int VK_RIGHT = 0x27;
        public const int VK_DOWN = 0x28;
        public const int VK_DELETE = 0x2E;
        public const int VK_LWIN = 0x5B;
        public const int VK_RWIN = 0x5C;
        public const int VK_LSHIFT = 0xA0;
        public const int VK_RSHIFT = 0xA1;
        public const int VK_LCONTROL = 0xA2;
        public const int VK_RCONTROL = 0xA3;
        public const int VK_LMENU = 0xA4;
        public const int VK_RMENU = 0xA5;

        public const int VK_C = 0x43;
        public const int VK_U = 0x55;
        public const int VK_V = 0x56;

        // SendInput константы
        public const uint INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint KEYEVENTF_UNICODE = 0x0004;

        // Локали раскладок (LANGID)
        public const ushort LANG_ENGLISH = 0x0409;
        public const ushort LANG_RUSSIAN = 0x0419;

        public const uint KLF_ACTIVATE = 0x00000001;

        // Цикл сообщений (для выделенного потока хука)
        public const int WM_QUIT = 0x0012;
        public const uint PM_NOREMOVE = 0x0000;

        // Буфер обмена (Win32, потокобезопасно)
        public const uint CF_UNICODETEXT = 13;
        public const uint GMEM_MOVEABLE = 0x0002;

        // Уведомление об изменении буфера обмена (Message-only окно)
        public const int WM_CLIPBOARDUPDATE = 0x031D;
        public static readonly IntPtr HWND_MESSAGE = new IntPtr(-3);

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public UIntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int pt_x;
            public int pt_y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
            [FieldOffset(0)]
            public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        public static extern short GetKeyState(int nVirtKey);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        public static extern IntPtr SetFocus(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BringWindowToTop(IntPtr hWnd);

        /// <summary>
        /// Принудительно передаёт фокус окну, даже если наш процесс не активен.
        /// Windows блокирует SetForegroundWindow чужому процессу, поэтому на время
        /// вызова присоединяемся к очереди ввода текущего foreground-окна.
        /// </summary>
        public static void ForceForegroundWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                return;

            IntPtr foreground = GetForegroundWindow();
            uint processId = 0;
            uint foregroundThread = foreground != IntPtr.Zero ? GetWindowThreadProcessId(foreground, out processId) : 0;
            uint currentThread = GetCurrentThreadId();

            bool attached = false;
            if (foregroundThread != 0 && foregroundThread != currentThread)
            {
                attached = AttachThreadInput(currentThread, foregroundThread, true);
            }

            try
            {
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
                SetFocus(hwnd);
            }
            finally
            {
                if (attached)
                {
                    AttachThreadInput(currentThread, foregroundThread, false);
                }
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        public static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[] lpList);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int ToUnicodeEx(
            uint wVirtKey,
            uint wScanCode,
            byte[] lpKeyState,
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff,
            int cchBuff,
            uint wFlags,
            IntPtr dwhkl);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint Flags);

        // Цикл сообщений
        [DllImport("user32.dll", SetLastError = true)]
        public static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr DispatchMessage(ref MSG lpMsg);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostThreadMessage(uint idThread, uint Msg, UIntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        // Буфер обмена (Win32)
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr GetClipboardData(uint uFormat);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalFree(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GlobalUnlock(IntPtr hMem);

        public static bool IsKeyDown(int vk)
        {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        public static bool IsKeyToggled(int vk)
        {
            return (GetKeyState(vk) & 0x0001) != 0;
        }

        public static ushort GetActiveLayoutLangId()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
                return 0;

            uint processId;
            uint threadId = GetWindowThreadProcessId(hwnd, out processId);
            IntPtr hkl = GetKeyboardLayout(threadId);
            return (ushort)((long)hkl & 0xFFFF);
        }

        // Кэш имени процесса активного окна. GetProcessById относительно дорогой,
        // а вызывается он из потока хука, поэтому повторные обращения к тому же PID
        // (практически каждое нажатие в одном и том же окне) отдают имя мгновенно.
        private static readonly object ProcessNameCacheLock = new object();
        private static uint _cachedProcessId;
        private static string _cachedProcessName = string.Empty;

        public static string GetForegroundProcessName()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
                return string.Empty;

            uint processId;
            GetWindowThreadProcessId(hwnd, out processId);
            if (processId == 0)
                return string.Empty;

            lock (ProcessNameCacheLock)
            {
                if (processId == _cachedProcessId)
                    return _cachedProcessName;
            }

            string name = QueryProcessName(processId);

            lock (ProcessNameCacheLock)
            {
                _cachedProcessId = processId;
                _cachedProcessName = name;
            }

            return name;
        }

        private static string QueryProcessName(uint processId)
        {
            try
            {
                using (var proc = System.Diagnostics.Process.GetProcessById((int)processId))
                {
                    return proc.ProcessName ?? string.Empty;
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// Читает текстовое содержимое буфера обмена (CF_UNICODETEXT) без зависимости
        /// от WPF/WinForms. Возвращает false, если буфер обмена занят другим процессом.
        /// В этом случае text = null и трогать буфер нельзя.
        /// </summary>
        public static bool TryGetClipboardText(out string text)
        {
            text = null;

            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (!OpenClipboard(IntPtr.Zero))
                {
                    Thread.Sleep(10);
                    continue;
                }

                try
                {
                    if (!IsClipboardFormatAvailable(CF_UNICODETEXT))
                    {
                        text = string.Empty;
                        return true;
                    }

                    IntPtr handle = GetClipboardData(CF_UNICODETEXT);
                    if (handle == IntPtr.Zero)
                    {
                        text = string.Empty;
                        return true;
                    }

                    IntPtr ptr = GlobalLock(handle);
                    if (ptr == IntPtr.Zero)
                    {
                        text = string.Empty;
                        return true;
                    }

                    try
                    {
                        text = Marshal.PtrToStringUni(ptr) ?? string.Empty;
                    }
                    finally
                    {
                        GlobalUnlock(handle);
                    }

                    return true;
                }
                finally
                {
                    CloseClipboard();
                }
            }

            return false;
        }

        /// <summary>
        /// Заменяет содержимое буфера обмена текстом (CF_UNICODETEXT).
        /// </summary>
        public static bool TrySetClipboardText(string text)
        {
            if (text == null)
                text = string.Empty;

            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (!OpenClipboard(IntPtr.Zero))
                {
                    Thread.Sleep(10);
                    continue;
                }

                IntPtr hMem = IntPtr.Zero;
                try
                {
                    if (!EmptyClipboard())
                        return false;

                    int bytes = (text.Length + 1) * 2;
                    hMem = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes);
                    if (hMem == IntPtr.Zero)
                        return false;

                    IntPtr ptr = GlobalLock(hMem);
                    if (ptr == IntPtr.Zero)
                        return false;

                    try
                    {
                        Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length);
                        Marshal.WriteInt16(ptr, text.Length * 2, 0);
                    }
                    finally
                    {
                        GlobalUnlock(hMem);
                    }

                    if (SetClipboardData(CF_UNICODETEXT, hMem) == IntPtr.Zero)
                        return false;

                    // Владение памятью передано буферу обмена — освобождать нельзя
                    hMem = IntPtr.Zero;
                    return true;
                }
                finally
                {
                    if (hMem != IntPtr.Zero)
                        GlobalFree(hMem);
                    CloseClipboard();
                }
            }

            return false;
        }

        /// <summary>
        /// Очищает буфер обмена.
        /// </summary>
        public static bool TryClearClipboard()
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (!OpenClipboard(IntPtr.Zero))
                {
                    Thread.Sleep(10);
                    continue;
                }

                try
                {
                    return EmptyClipboard();
                }
                finally
                {
                    CloseClipboard();
                }
            }

            return false;
        }
    }
}
