using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;
using Pepipunto.Models;
using Pepipunto.Services;

namespace Pepipunto.Core
{
    public sealed class SwitchEventArgs : EventArgs
    {
        public string Original { get; private set; }
        public string Result { get; private set; }
        public string ActionType { get; private set; }
        public DateTime Timestamp { get; private set; }

        public SwitchEventArgs(string original, string result, string actionType)
        {
            Original = original;
            Result = result;
            ActionType = actionType;
            Timestamp = DateTime.Now;
        }
    }

    /// <summary>
    /// Координатор ядра: связывает KeyboardListener, LanguageAnalyzer, LayoutConverter,
    /// NumberToWordsConverter и TextReplacer.
    /// </summary>
    public sealed class SwitcherEngine : IDisposable
    {
        private readonly KeyboardListener _listener;
        private readonly LanguageAnalyzer _analyzer;
        private readonly TextReplacer _replacer;
        private readonly SettingsService _settingsService;

        // Кандидаты на добавление в список «Свои слова» после ручной конвертации.
        // Слово попадает в словарь только со второго раза (чтобы случайная опечатка не запоминалась).
        private readonly Dictionary<string, int> _learnedCandidates = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Отдельный STA-поток для замены текста (SendInput, буфер обмена, задержки).
        // Сам низкоуровневый хук WH_KEYBOARD_LL живёт на своём собственном потоке
        // (см. KeyboardListener), поэтому замена текста никогда не блокирует клавиатуру.
        private Thread _replacementThread;
        private readonly ManualResetEventSlim _replacementReady = new ManualResetEventSlim(false);
        private Dispatcher _replacementDispatcher;

        private AppSettings _settings;
        private string _lastCompletedWord = string.Empty;
        private int _lastDelimiterVk;
        private volatile bool _isReplacing;
        private bool _disposed;

        public event EventHandler<SwitchEventArgs> TextTransformed;
        public event EventHandler<string> CurrentBufferUpdated;

        /// <summary>
        /// Срабатывает, когда слово автоматически добавлено в список «Свои слова» по двойному Shift/Pause.
        /// </summary>
        public event EventHandler<string> WordLearned;

        /// <summary>
        /// Срабатывает при первом ручном исправлении слова: оно попадёт в список «Свои слова»
        /// после повторного исправления того же слова.
        /// </summary>
        public event EventHandler<string> WordLearningPending;

        /// <summary>
        /// Срабатывает по Ctrl + U — открыть окно быстрых фраз.
        /// Вызывается в потоке хука: обработчик должен только переключиться на UI-поток.
        /// </summary>
        public event EventHandler QuickPasteRequested;

        public KeyboardListener Listener
        {
            get { return _listener; }
        }

        public AppSettings Settings
        {
            get { return _settings; }
            set { _settings = value ?? new AppSettings(); }
        }

        public SwitcherEngine(AppSettings settings, SettingsService settingsService)
        {
            _settings = settings ?? new AppSettings();
            _settingsService = settingsService;
            _listener = new KeyboardListener();
            _analyzer = new LanguageAnalyzer();
            _replacer = new TextReplacer();

            _listener.WordCompleted += OnWordCompleted;
            _listener.BufferChanged += OnBufferChanged;
            _listener.HotkeyPressed += OnHotkeyPressed;
            _listener.DoubleLeftShiftPressed += OnDoubleLeftShiftPressed;

            StartReplacementThread();
        }

        /// <summary>
        /// Запускает долгоживущий фоновый STA-поток с собственным циклом Dispatcher.
        /// STA нужен для работы c System.Windows.Clipboard, отдельный поток — чтобы не блокировать хук.
        /// </summary>
        private void StartReplacementThread()
        {
            _replacementThread = new Thread(ReplacementThreadProc)
            {
                IsBackground = true,
                Name = "Pepipunto.Replacement"
            };
            _replacementThread.SetApartmentState(ApartmentState.STA);
            _replacementThread.Start();

            // Ждём, пока фоновый поток создаст свой Dispatcher
            _replacementReady.Wait();
        }

        private void ReplacementThreadProc()
        {
            _replacementDispatcher = Dispatcher.CurrentDispatcher;
            _replacementReady.Set();
            Dispatcher.Run();
        }

        /// <summary>
        /// Планирует выполнение замены на фоновом потоке (никогда не блокирует UI-поток с хуком).
        /// </summary>
        private void RunOnReplacementThread(Action action)
        {
            if (action == null || _disposed)
                return;

            Dispatcher dispatcher = _replacementDispatcher;
            if (dispatcher == null)
                return;

            dispatcher.BeginInvoke(action);
        }

        public void Start()
        {
            _listener.Start();
        }

        public void Stop()
        {
            _listener.Stop();
        }

        private void OnBufferChanged(object sender, string currentBuffer)
        {
            var handler = CurrentBufferUpdated;
            if (handler != null)
            {
                handler(this, currentBuffer);
            }
        }

        private void OnWordCompleted(object sender, WordCompletedEventArgs e)
        {
            _lastCompletedWord = e.Word;
            _lastDelimiterVk = e.DelimiterVirtualKey;

            if (_isReplacing || !_settings.AutoSwitchEnabled)
                return;

            if (IsProcessExcluded(e.ProcessName))
                return;

            SwitchDecision decision = _analyzer.Analyze(e.Word, _settings.WordExceptions);
            if (!decision.ShouldSwitch)
                return;

            // Выполняем замену на фоновом STA-потоке, чтобы не тормозить системный хук
            string originalWord = e.Word;
            int delimiterVk = e.DelimiterVirtualKey;
            string convertedWord = decision.ConvertedWord;
            TextScript targetScript = decision.TargetScript;
            string reason = decision.Reason;

            RunOnReplacementThread(() =>
            {
                // Небольшая пауза, чтобы активное окно успело обработать сам пробел/Enter
                Thread.Sleep(25);
                ExecuteWordReplacement(originalWord, convertedWord, delimiterVk, targetScript, "Автопереключение (" + reason + ")");
            });
        }

        private void OnDoubleLeftShiftPressed(object sender, EventArgs e)
        {
            string activeBuffer = _listener.CurrentWord;
            string fallbackWord = _lastCompletedWord;
            int fallbackDelimiter = _lastDelimiterVk;

            RunOnReplacementThread(() =>
            {
                PerformManualLayoutToggle(activeBuffer, fallbackWord, fallbackDelimiter, "Двойной левый Shift");
            });
        }

        private void OnHotkeyPressed(object sender, HotkeyEventArgs e)
        {
            // Pause/Break — ручная перестановка последнего слова или выделенного текста (EN <-> RU)
            if (e.VirtualKey == NativeMethods.VK_PAUSE && !e.Control && !e.Alt)
            {
                e.Suppress = true;
                string activeBuffer = _listener.CurrentWord;
                string fallbackWord = _lastCompletedWord;
                int fallbackDelimiter = _lastDelimiterVk;

                RunOnReplacementThread(() =>
                {
                    PerformManualLayoutToggle(activeBuffer, fallbackWord, fallbackDelimiter, "Ручное переключение");
                });
                return;
            }

            // Ctrl + U — окно быстрых фраз (вставка готовых фраз и истории буфера обмена)
            if (e.VirtualKey == NativeMethods.VK_U && e.Control && !e.Shift && !e.Alt)
            {
                e.Suppress = true;
                EventHandler handler = QuickPasteRequested;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
                return;
            }

            // Ctrl + Shift + U — преобразование числа в прописной русский текст (199 -> Сто девяносто девять), как в Punto Switcher
            if (e.VirtualKey == NativeMethods.VK_U && e.Control && e.Shift && !e.Alt)
            {
                e.Suppress = true;
                string activeBuffer = _listener.CurrentWord;
                string fallbackWord = _lastCompletedWord;
                int fallbackDelimiter = _lastDelimiterVk;

                RunOnReplacementThread(() =>
                {
                    PerformNumberToWords(activeBuffer, fallbackWord, fallbackDelimiter);
                });
            }
        }

        private void PerformManualLayoutToggle(string activeBuffer, string fallbackWord, int fallbackDelimiter, string triggerLabel)
        {
            if (_isReplacing)
                return;

            _isReplacing = true;
            _listener.IsPaused = true;
            try
            {
                // 1. Сначала пробуем конвертировать выделенный пользователем текст (если что-то выделено)
                string originalSelection = null;
                string convertedSelection = null;
                TextScript detectedTarget = TextScript.Unknown;

                bool replacedSelection = _replacer.TransformSelectionInSta(selected =>
                {
                    originalSelection = selected;
                    convertedSelection = LayoutConverter.ToggleLayout(selected, out detectedTarget);
                    return convertedSelection;
                }, null);

                if (replacedSelection)
                {
                    if (detectedTarget == TextScript.Russian)
                        _replacer.SwitchActiveWindowLayout(NativeMethods.LANG_RUSSIAN);
                    else if (detectedTarget == TextScript.English)
                        _replacer.SwitchActiveWindowLayout(NativeMethods.LANG_ENGLISH);

                    _listener.ClearBuffer();
                    RaiseTransformed(originalSelection, convertedSelection, triggerLabel + " (выделение)");

                    // В некоторых редакторах Ctrl+C без выделения копирует строку, поэтому сюда
                    // попадает и обычное исправление одного слова. Обучаем и этот путь, иначе
                    // слово, исправленное через выделение, никогда не попадало в словарь.
                    string learnCandidate = (convertedSelection ?? string.Empty).Trim();
                    if (IsLearnableWord(learnCandidate))
                        TryLearnWord(learnCandidate);

                    return;
                }

                // 2. Если выделения нет — конвертируем текущее набираемое слово
                if (!string.IsNullOrEmpty(activeBuffer))
                {
                    TextScript target;
                    string converted = LayoutConverter.ToggleLayout(activeBuffer, out target);
                    _replacer.ReplaceLastWord(activeBuffer.Length, converted, 0, target);
                    _listener.ClearBuffer();
                    _lastCompletedWord = converted;
                    _lastDelimiterVk = 0;
                    RaiseTransformed(activeBuffer, converted, triggerLabel + " (слово)");
                    TryLearnWord(converted);
                    return;
                }

                // 3. Иначе конвертируем последнее завершённое слово (после пробела/Enter)
                if (!string.IsNullOrEmpty(fallbackWord))
                {
                    TextScript target;
                    string converted = LayoutConverter.ToggleLayout(fallbackWord, out target);
                    int charsToDelete = fallbackWord.Length + (fallbackDelimiter != 0 ? 1 : 0);
                    _replacer.ReplaceLastWord(charsToDelete, converted, fallbackDelimiter, target);
                    _lastCompletedWord = converted;
                    RaiseTransformed(fallbackWord, converted, triggerLabel + " (последнее слово)");
                    TryLearnWord(converted);
                }
            }
            finally
            {
                _listener.IsPaused = false;
                _isReplacing = false;
            }
        }

        private void PerformNumberToWords(string activeBuffer, string fallbackWord, int fallbackDelimiter)
        {
            if (_isReplacing)
                return;

            _isReplacing = true;
            _listener.IsPaused = true;
            try
            {
                bool capitalize = _settings.NumberToWordsCapitalizeFirst;

                // 1. Пробуем преобразовать выделенное число (например, выделили "199" и нажали Ctrl+Shift+U)
                string originalSelection = null;
                string convertedSelection = null;

                bool replacedSelection = _replacer.TransformSelectionInSta(selected =>
                {
                    // Если в буфере перенос строки (например, редактор скопировал всю строку без выделения), не подменяем её
                    if (selected.IndexOf('\n') >= 0 || selected.IndexOf('\r') >= 0)
                        return selected;

                    string words;
                    if (NumberToWordsConverter.TryConvert(selected, out words, capitalize))
                    {
                        originalSelection = selected.Trim();
                        convertedSelection = words;
                        return words;
                    }
                    return selected;
                }, TextScript.Russian);

                if (replacedSelection && convertedSelection != null)
                {
                    _listener.ClearBuffer();
                    RaiseTransformed(originalSelection, convertedSelection, "Число прописью (выделение)");
                    return;
                }

                // 2. Если выделения нет — пробуем текущее набираемое число в буфере (напечатали "199" и сразу нажали Ctrl+Shift+U)
                string wordsFromBuffer;
                if (!string.IsNullOrEmpty(activeBuffer) &&
                    NumberToWordsConverter.TryConvert(activeBuffer, out wordsFromBuffer, capitalize))
                {
                    _replacer.ReplaceLastWord(activeBuffer.Length, wordsFromBuffer, 0, TextScript.Russian);
                    _listener.ClearBuffer();
                    _lastCompletedWord = wordsFromBuffer;
                    _lastDelimiterVk = 0;
                    RaiseTransformed(activeBuffer, wordsFromBuffer, "Число прописью (буфер)");
                    return;
                }

                // 3. Пробуем последнее завершённое слово (например, ввели "199 " и нажали Ctrl+Shift+U)
                string wordsFromLast;
                if (!string.IsNullOrEmpty(fallbackWord) &&
                    NumberToWordsConverter.TryConvert(fallbackWord, out wordsFromLast, capitalize))
                {
                    int charsToDelete = fallbackWord.Length + (fallbackDelimiter != 0 ? 1 : 0);
                    _replacer.ReplaceLastWord(charsToDelete, wordsFromLast, fallbackDelimiter, TextScript.Russian);
                    _lastCompletedWord = wordsFromLast;
                    RaiseTransformed(fallbackWord, wordsFromLast, "Число прописью (последнее слово)");
                }
            }
            finally
            {
                _listener.IsPaused = false;
                _isReplacing = false;
            }
        }

        private void ExecuteWordReplacement(string originalWord, string convertedWord, int delimiterVk, TextScript targetScript, string actionType)
        {
            if (_isReplacing)
                return;

            _isReplacing = true;
            _listener.IsPaused = true;
            try
            {
                // +1 символ на пробел/Enter/Tab, который уже передан в активное окно
                int charsToDelete = originalWord.Length + 1;
                _replacer.ReplaceLastWord(charsToDelete, convertedWord, delimiterVk, targetScript);
                _lastCompletedWord = convertedWord;
                _lastDelimiterVk = delimiterVk;
                RaiseTransformed(originalWord, convertedWord, actionType);
            }
            finally
            {
                _listener.IsPaused = false;
                _isReplacing = false;
            }
        }

        /// <summary>
        /// Пытается запомнить слово, полученное после ручной конвертации (двойной Shift / Pause).
        /// Слово попадает в список «Свои слова» только со второго срабатывания.
        /// </summary>
        private void TryLearnWord(string word)
        {
            if (string.IsNullOrEmpty(word))
                return;

            string candidate = word.Trim();
            if (!IsLearnableWord(candidate))
                return;

            if (_settings.WordExceptions == null)
                _settings.WordExceptions = new List<string>();

            // Уже есть в словаре — запоминать нечего
            if (_settings.WordExceptions.Exists(w => string.Equals(w, candidate, StringComparison.OrdinalIgnoreCase)))
                return;

            int count;
            _learnedCandidates.TryGetValue(candidate, out count);
            count++;
            _learnedCandidates[candidate] = count;

            if (count < 2)
            {
                if (count == 1)
                {
                    var pendingHandler = WordLearningPending;
                    if (pendingHandler != null)
                    {
                        pendingHandler(this, candidate);
                    }
                }

                return;
            }

            _learnedCandidates.Remove(candidate);
            _settings.WordExceptions.Add(candidate);

            if (_settingsService != null)
            {
                try
                {
                    _settingsService.Save(_settings);
                }
                catch
                {
                    // Сохранение не должно ломать замену текста
                }
            }

            var handler = WordLearned;
            if (handler != null)
            {
                handler(this, candidate);
            }
        }

        /// <summary>
        /// Пригодно ли слово для автоматического запоминания: только буквы ровно одного алфавита,
        /// без цифр, пробелов и знаков препинания.
        /// </summary>
        private static bool IsLearnableWord(string word)
        {
            if (word.Length < 2 || word.Length > 32)
                return false;

            bool hasLatin = false;
            bool hasCyrillic = false;

            for (int i = 0; i < word.Length; i++)
            {
                char ch = word[i];
                if (LayoutConverter.IsLatinLetter(ch))
                    hasLatin = true;
                else if (LayoutConverter.IsCyrillicLetter(ch))
                    hasCyrillic = true;
                else
                    return false;
            }

            return hasLatin ^ hasCyrillic;
        }

        private bool IsProcessExcluded(string processName)
        {
            if (string.IsNullOrWhiteSpace(processName) || _settings.ExcludedProcesses == null)
                return false;

            List<string> list = _settings.ExcludedProcesses;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], processName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private void RaiseTransformed(string original, string result, string actionType)
        {
            var handler = TextTransformed;
            if (handler != null)
            {
                handler(this, new SwitchEventArgs(original, result, actionType));
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            _listener.WordCompleted -= OnWordCompleted;
            _listener.BufferChanged -= OnBufferChanged;
            _listener.HotkeyPressed -= OnHotkeyPressed;
            _listener.DoubleLeftShiftPressed -= OnDoubleLeftShiftPressed;
            _listener.Dispose();

            try
            {
                Dispatcher dispatcher = _replacementDispatcher;
                if (dispatcher != null)
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
                }
            }
            catch
            {
                // Игнорируем ошибку остановки фонового потока
            }
        }
    }
}
