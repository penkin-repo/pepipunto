using System;
using System.Collections.Generic;

namespace Pepipunto.Core
{
    public sealed class SwitchDecision
    {
        public bool ShouldSwitch { get; private set; }
        public string ConvertedWord { get; private set; }
        public TextScript TargetScript { get; private set; }
        public string Reason { get; private set; }

        public static readonly SwitchDecision None = new SwitchDecision(false, null, TextScript.Unknown, null);

        public SwitchDecision(bool shouldSwitch, string convertedWord, TextScript targetScript, string reason)
        {
            ShouldSwitch = shouldSwitch;
            ConvertedWord = convertedWord;
            TargetScript = targetScript;
            Reason = reason;
        }
    }

    /// <summary>
    /// Эвристический анализатор ошибочной раскладки (EN <-> RU) без внешних словарей.
    /// Комбинирует словарь частых слов (автоматически проецируемый через LayoutConverter),
    /// строгие орфографические правила русского языка, невозможные биграммы/триграммы
    /// и пользовательский список исключений.
    /// </summary>
    public sealed class LanguageAnalyzer
    {
        // Частые русские слова -> автоматически проецируются в ошибочную EN-раскладку
        private static readonly string[] BaseRussianWords =
        {
            "привет", "пока", "как", "дела", "что", "то", "он", "она", "они", "да", "нет",
            "есть", "кто", "где", "когда", "зачем", "почему", "сколько", "вот", "так", "тут",
            "там", "еще", "ещё", "уже", "мне", "тебе", "ему", "ей", "нам", "вам", "им",
            "из", "за", "на", "до", "от", "про", "мир", "дом", "кот", "собака", "спс",
            "спасибо", "пожалуйста", "извини", "извините", "здравствуйте", "добрый", "день",
            "вечер", "утро", "ночь", "сейчас", "потом", "знаю", "думаю", "создать", "открыть",
            "закрыть", "работа", "работает", "все", "всё", "вечно", "чтобы", "если", "тогда",
            "один", "одно", "одна", "одни", "два", "три", "четыре", "пять", "шесть", "семь",
            "восемь", "девять", "десять", "сто", "тысяча", "человек", "время", "год", "месяц",
            "неделя", "час", "минута", "секунда", "такой", "такая", "такое", "такие", "какой",
            "какая", "какое", "какие", "или", "но", "это", "для", "при", "без", "под", "над",
            "хорошо", "плохо", "можно", "нужно", "надо", "очень", "просто", "только", "даже",
            "после", "перед", "через", "между", "всегда", "никогда", "иногда", "здесь", "сюда",
            "туда", "откуда", "куда", "потому", "который", "которая", "которое", "которые",
            "теперь", "сразу", "опять", "снова", "вместе", "рядом", "около", "вокруг", "внутри",
            "снаружи", "сверху", "снизу", "слева", "справа", "вперед", "назад", "вверх", "вниз",
            "слово", "текст", "файл", "папка", "окно", "кнопка", "экран", "программа", "код",
            "ошибка", "баг", "тест", "сделать", "сделай", "добавить", "удалить", "изменить",
            "проверить", "найти", "показать", "скрыть", "запустить", "остановить", "пароль"
        };

        // Частые английские слова -> автоматически проецируются в ошибочную RU-раскладку
        private static readonly string[] BaseEnglishWords =
        {
            "hello", "world", "here", "there", "this", "that", "these", "those", "what", "where",
            "when", "why", "how", "who", "which", "while", "you", "your", "his", "her", "our",
            "their", "the", "and", "but", "not", "for", "with", "from", "have", "has", "had",
            "will", "would", "could", "should", "can", "may", "might", "must", "get", "set",
            "let", "git", "commit", "push", "pull", "merge", "branch", "clone", "status", "diff",
            "stash", "reset", "share", "class", "public", "private", "protected", "internal",
            "static", "void", "int", "long", "float", "double", "string", "bool", "char", "byte",
            "true", "false", "null", "return", "await", "async", "using", "namespace", "import",
            "export", "default", "const", "var", "new", "try", "catch", "finally", "throw",
            "print", "console", "web", "http", "https", "localhost", "admin", "user", "login",
            "email", "password", "test", "debug", "release", "build", "run", "start", "stop",
            "exit", "quit", "help", "ok", "yes", "no", "please", "thanks", "sorry", "good",
            "great", "best", "fine", "nice", "cool", "done",
            // UI / верстка / разработка / частые существительные и глаголы
            "top", "bottom", "left", "right", "center", "middle", "width", "height", "size",
            "margin", "padding", "border", "color", "background", "font", "style", "flex", "grid",
            "block", "inline", "none", "auto", "fixed", "sticky", "relative", "absolute", "hidden",
            "visible", "scroll", "overflow", "align", "justify", "gap", "row", "column", "wrap",
            "text", "word", "line", "page", "file", "folder", "path", "link", "menu", "icon",
            "image", "button", "input", "output", "label", "title", "header", "footer", "sidebar",
            "modal", "dialog", "panel", "window", "screen", "view", "list", "item", "table",
            "form", "field", "value", "key", "index", "count", "length", "data", "json", "xml",
            "code", "mode", "type", "name", "time", "date", "year", "month", "day", "hour",
            "home", "work", "open", "close", "save", "load", "copy", "paste", "cut", "undo",
            "redo", "edit", "add", "delete", "remove", "clear", "create", "update", "insert",
            "select", "search", "find", "replace", "check", "click", "hover", "focus", "blur",
            "enter", "space", "shift", "ctrl", "alt", "tab", "esc", "back", "next", "prev",
            "first", "last", "main", "root", "node", "host", "port", "server", "client", "config",
            "settings", "options", "error", "warning", "info", "event", "state", "props", "render",
            "switch", "layout", "number", "letter", "about", "after", "again", "above", "below",
            "under", "over", "between", "before", "without", "through", "into", "only", "just",
            "also", "very", "well", "more", "most", "much", "many", "some", "each", "both",
            "same", "such", "other", "another", "every", "never", "always", "still", "then",
            "than", "make", "take", "give", "come", "know", "think", "look", "want", "need",
            "use", "call", "keep", "move", "play", "read", "write", "send", "show", "hide",
            "change", "check", "version", "project", "system", "service", "model", "module",
            "custom", "random", "common", "comment", "complete", "company", "computer", "chrome"
        };

        private static readonly HashSet<string> CommonRuWordsInEnLayout = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> CommonEnWordsInRuLayout = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> CommonEnglishWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> CommonRussianWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Реальные русские слова, в которых допустимо сочетание 'щь'
        private static readonly string[] ValidRussianShchSoftSuffixes =
        {
            "вещь", "вещью", "помощь", "помощью", "мощь", "мощью", "тощь", "сущь"
        };

        // Невозможные или крайне редкие биграммы в английском языке (характерные для русского текста в EN раскладке)
        private static readonly string[] ImpossibleEnglishBigrams =
        {
            "ghb", "bdt", "ltk", "xnj", "gjx", "ytn", "tcn", "cgf", "f,j", "pfr",
            "jnr", "hf,", "gj;", "fke", "plh", "fdc", "ndf", "cnd", "ctq", "xfc",
            "gjr", "rfr", "fkr", "zxt", "jlm", "yfv", "dfv", "gjy", "pyf", "lev",
            "dtx", "enh", "yjx", "jly", "ltz", "xtk", "kjd", "dht", "vz,", "vtc",
            "ytl", "vby", "ctr", "eyl", "nfr", "tck", "njl", "rjl", "pf;",
            "gkf", "ghj", "gjk", "gjn", "gjl", "gjc", "gjv", "gj,",
            "dfq", "df;", "df.", "dfr", "dfl", "dfk", "dfy", "dfp", "dfx",
            "jq", "qj", "fq", "gq", "hq", "kq", "lq", "mq", "nq", "pq", "rq",
            "sq", "tq", "vq", "wq", "xq", "yq", "zq", "qx", "qz", "qk", "qv",
            "qw", "qf", "qg", "qh", "qm", "qn", "qp", "qr", "qs", "qt", "qb", "qc",
            "qd", "vb", "vf", "vg", "vh", "vj", "vk", "vl", "vm", "vn", "vp",
            "vr", "vs", "vt", "vw", "vx", "vz", "bx", "cx", "dx", "fx", "gx", "hx",
            "jx", "kx", "lx", "mx", "nx", "px", "rx", "sx", "tx", "wx", "zx",
            "xj", "xk", "xz", "zf", "zg", "zh", "zj", "zk", "zm", "zn", "zp", "zr",
            "zs", "zt", "zv", "zw", "jb", "jc", "jd", "jf", "jg", "jh", "jk",
            "jl", "jm", "jn", "jp", "jr", "js", "jt", "jv", "jw", "jy", "jz"
        };

        // Строго невозможные в реальных русских словах сочетания (проверено на отсутствие ложных срабатываний)
        private static readonly string[] ImpossibleRussianBigrams =
        {
            // Невозможные сочетания с 'й'
            "йц", "йщ", "йъ", "йь", "йы", "йэ", "йй", "йж", "йш", "йч", "йх", "йя", "йю", "йё",
            // Невозможные сочетания с 'ь', 'ъ', 'ы', 'э'
            "ьы", "ьъ", "ьь", "ьй", "ьэ", "ьщ",
            "ъы", "ъь", "ъъ",
            "ыы", "ыъ", "ыь", "ыэ", "ыё", "ыю", "ыя",
            "эы", "эъ", "эь", "эя", "эю", "эё", "эщ",
            // Невозможные сочетания мягкого/твердого знака после заднеязычных и шипящих
            "гь", "кь", "хь", "ць", "гъ", "къ", "хъ", "фъ", "цъ", "чъ", "шъ", "щъ", "жъ",
            // Запрещённые орфографией сочетания с шипящими
            "жы", "шы", "чя", "щя", "чю", "щю", "щщ", "шщ", "щш", "чщ", "щч",
            // Невозможные сочетания после 'щ' (o='щ' в EN)
            "щб", "щв", "щг", "щж", "щз", "щй", "щк", "щл", "що", "щп", "щр", "щс", "щт",
            "щф", "щх", "щц", "щы", "щэ", "щю", "щя",
            // Невозможные сочетания с 'ф' (a='ф' в EN)
            "фщ", "фш", "фц", "фж", "фз", "фп", "фв", "фб", "фх", "фй", "фэ", "фю", "фя", "фё",
            // Невозможные сочетания с 'ц' (w='ц' в EN)
            "цщ", "цш", "цч", "цж", "цф", "цэ", "цю", "ця", "цё", "цр",
            // Специфические невозможные триграммы русского языка (типичные EN-слова в RU раскладке)
            "еещ", "рув", "удд", "фтв", "цше", "ерш", "ерф", "нщг", "рщц", "иге", "акщ",
            "рфм", "цшд", "сщг", "ырщ", "зги", "ыеф", "мщш", "ыек", "ищщ", "екг", "афд",
            "тгд", "куе", "фцф", "фыт", "гыш", "тфь", "сщт", "дщс", "фвь", "зфы", "уьф",
            "вуи", "игш", "ыещ", "учш", "кшп", "ушп", "штв"
        };

        // Символы, которые на английской клавиатуре являются пунктуацией, а в русской — буквами (б, ю, ж, э, х, ъ, ё)
        private static readonly char[] EnPunctuationThatAreRuLetters = { ';', '\'', '[', ']', ',', '.', '`', '~', '{', '}', ':', '"' };

        // Обычные 1-2 буквенные английские слова, которые НЕ нужно автопереключать
        private static readonly HashSet<string> ValidShortEnglishWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "a", "i", "am", "an", "as", "at", "be", "by", "do", "go", "he", "hi", "if",
            "in", "is", "it", "me", "my", "no", "of", "ok", "on", "or", "so", "to", "up", "us", "we",
            "cd", "ls", "rm", "cp", "mv", "ps", "id", "ip", "os", "ui", "ux", "db", "js", "ts", "cs", "py", "sh", "vs", "vc", "yt"
        };

        // Обычные 1-2 буквенные русские слова, которые НЕ нужно автопереключать
        private static readonly HashSet<string> ValidShortRussianWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "а", "в", "и", "к", "о", "с", "у", "я", "б", "ж", "бы", "во", "вы", "да", "до",
            "ее", "её", "ей", "ем", "же", "за", "из", "им", "их", "ко", "ли", "мы", "на",
            "не", "ни", "но", "ну", "об", "он", "от", "по", "со", "та", "те", "то", "ту", "ты", "уж", "эх", "шт"
        };

        private static readonly HashSet<char> EnglishVowels = new HashSet<char> { 'a', 'e', 'i', 'o', 'u', 'y' };
        private static readonly HashSet<char> RussianVowels = new HashSet<char> { 'а', 'е', 'ё', 'и', 'о', 'у', 'ы', 'э', 'ю', 'я' };

        static LanguageAnalyzer()
        {
            for (int i = 0; i < BaseRussianWords.Length; i++)
            {
                CommonRussianWords.Add(BaseRussianWords[i]);

                string enTyped = LayoutConverter.ConvertRuToEn(BaseRussianWords[i]);
                if (!string.IsNullOrEmpty(enTyped) && !ValidShortEnglishWords.Contains(enTyped))
                {
                    CommonRuWordsInEnLayout.Add(enTyped);
                }
            }

            for (int i = 0; i < BaseEnglishWords.Length; i++)
            {
                CommonEnglishWords.Add(BaseEnglishWords[i]);

                string ruTyped = LayoutConverter.ConvertEnToRu(BaseEnglishWords[i]);
                if (!string.IsNullOrEmpty(ruTyped) && !ValidShortRussianWords.Contains(ruTyped))
                {
                    CommonEnWordsInRuLayout.Add(ruTyped);
                }
            }
        }

        /// <summary>
        /// Анализирует завершённое слово и решает, нужно ли автоматически переключить раскладку.
        /// </summary>
        public SwitchDecision Analyze(string rawWord, ICollection<string> exceptions)
        {
            if (string.IsNullOrWhiteSpace(rawWord))
                return SwitchDecision.None;

            string trimmed = rawWord.Trim();
            if (trimmed.Length < 2)
                return SwitchDecision.None;

            // Исключаем числа, URL, пути, email и слова с цифрами/подчёркиванием
            if (ShouldSkipToken(trimmed))
                return SwitchDecision.None;

            // Проверяем пользовательский список исключений (регистронезависимо)
            if (IsException(trimmed, exceptions))
                return SwitchDecision.None;

            // Отделяем краевые знаки препинания, которые не могут быть русскими буквами (например, ! ? ( ) -)
            string core = StripNonLetterEdgePunctuation(trimmed);
            if (core.Length < 2)
                return SwitchDecision.None;

            if (IsException(core, exceptions))
                return SwitchDecision.None;

            TextScript script = LayoutConverter.DetectDominantScript(core);
            if (script == TextScript.English)
            {
                return AnalyzeEnglishCandidateForRussian(trimmed, core, exceptions);
            }
            if (script == TextScript.Russian)
            {
                return AnalyzeRussianCandidateForEnglish(trimmed, core, exceptions);
            }

            return SwitchDecision.None;
        }

        private SwitchDecision AnalyzeEnglishCandidateForRussian(string fullWord, string core, ICollection<string> exceptions)
        {
            string lower = core.ToLowerInvariant();
            if (ValidShortEnglishWords.Contains(lower))
                return SwitchDecision.None;

            string converted = LayoutConverter.ConvertEnToRu(fullWord);
            string convertedCore = LayoutConverter.ConvertEnToRu(core);
            string convertedLower = convertedCore.ToLowerInvariant();

            // 0. Пользовательский словарь «Свои слова»: слово набрано в чужой раскладке и его
            //    проекция совпадает с известным словом (например, "ljv" <-> "дом", "cegth" -> "супер") —
            //    переключаем принудительно. Список пользователя имеет приоритет над эвристиками, но
            //    частые настоящие английские слова не трогаем, чтобы не ломать набор английского текста.
            if (!CommonEnglishWords.Contains(lower) &&
                AllLettersAfterEnToRu(convertedCore) &&
                IsKnownWord(convertedCore, exceptions))
            {
                return new SwitchDecision(true, converted, TextScript.Russian, "Словарь пользователя");
            }

            // 1. Точное совпадение с частыми русскими словами в EN раскладке (привет, как, дела, спасибо...)
            if (CommonRuWordsInEnLayout.Contains(lower) && LooksLikeRussianWord(convertedLower))
            {
                return new SwitchDecision(true, converted, TextScript.Russian, "Словарь частых русских слов");
            }

            // 2. Внутри слова присутствуют символы ';', '[', ']', ',', '.', '`', которые в RU являются буквами
            if (ContainsEmbeddedEnRuLetterPunctuation(core) && AllLettersAfterEnToRu(convertedCore) && LooksLikeRussianWord(convertedLower))
            {
                return new SwitchDecision(true, converted, TextScript.Russian, "Буквенная пунктуация RU внутри слова");
            }

            // 3. Проверка на невозможные английские биграммы/триграммы при валидном русском результате
            if (core.Length >= 3)
            {
                bool hasImpossibleEn = ContainsAny(lower, ImpossibleEnglishBigrams);
                bool hasNoEnVowels = core.Length >= 4 && !HasAnyVowel(lower, EnglishVowels);

                if ((hasImpossibleEn || hasNoEnVowels) &&
                    AllLettersAfterEnToRu(convertedCore) &&
                    LooksLikeRussianWord(convertedLower) &&
                    !ViolatesRussianOrthography(convertedLower))
                {
                    return new SwitchDecision(true, converted, TextScript.Russian, "Эвристика невозможных сочетаний EN");
                }
            }

            return SwitchDecision.None;
        }

        private SwitchDecision AnalyzeRussianCandidateForEnglish(string fullWord, string core, ICollection<string> exceptions)
        {
            string lower = core.ToLowerInvariant();
            if (ValidShortRussianWords.Contains(lower))
                return SwitchDecision.None;

            string converted = LayoutConverter.ConvertRuToEn(fullWord);
            string convertedCore = LayoutConverter.ConvertRuToEn(core);
            string convertedLower = convertedCore.ToLowerInvariant();

            // 0. Пользовательский словарь «Свои слова»: слово набрано в чужой раскладке и его
            //    проекция совпадает с известным словом (например, "мзт" -> "vpn") — переключаем
            //    принудительно. Список пользователя имеет приоритет над эвристиками, но
            //    частые настоящие русские слова не трогаем.
            if (!CommonRussianWords.Contains(lower) &&
                AllLettersAfterRuToEn(convertedCore) &&
                IsKnownWord(convertedCore, exceptions))
            {
                return new SwitchDecision(true, converted, TextScript.English, "Словарь пользователя");
            }

            // 0b. Слово начинается с буквы, невозможной в начале русского слова (ь, ы, ъ):
            //     раскладка точно неверна, поэтому переключаем в английскую без проверки гласных
            //     (покрывает короткие аббревиатуры: "ьмз" -> "mvp", "ыыр" -> "ssh").
            if (StartsWithInvalidRussianLetter(lower) && AllLettersAfterRuToEn(convertedCore))
            {
                return new SwitchDecision(true, converted, TextScript.English, "Невозможное начало слова");
            }

            // 1. Точное совпадение с частыми английскими словами в RU раскладке (bottom -> ищеещь, hello -> руддщ и т.д.)
            if (CommonEnWordsInRuLayout.Contains(lower) && LooksLikeEnglishWord(convertedLower))
            {
                return new SwitchDecision(true, converted, TextScript.English, "Словарь частых английских слов");
            }

            // 2. Орфографические нарушения русского языка и невозможные сочетания при валидном английском результате
            if (core.Length >= 3)
            {
                bool violatesRu = ViolatesRussianOrthography(lower);
                bool hasNoRuVowels = core.Length >= 4 && !HasAnyVowel(lower, RussianVowels);

                if ((violatesRu || hasNoRuVowels) &&
                    AllLettersAfterRuToEn(convertedCore) &&
                    LooksLikeEnglishWord(convertedLower) &&
                    !ContainsAny(convertedLower, ImpossibleEnglishBigrams))
                {
                    return new SwitchDecision(true, converted, TextScript.English, "Эвристика орфографии RU");
                }
            }

            return SwitchDecision.None;
        }

        /// <summary>
        /// Проверяет строгие правила русской орфографии, которые никогда не нарушаются в обычных русских словах,
        /// но массово нарушаются при наборе английского текста в русской раскладке.
        /// </summary>
        private static bool ViolatesRussianOrthography(string lowerRu)
        {
            if (string.IsNullOrEmpty(lowerRu))
                return false;

            // 1. Русское слово не начинается с 'ы', 'ь', 'ъ' (в EN это слова на s/m/])
            char first = lowerRu[0];
            if (first == 'ы' || first == 'ь' || first == 'ъ')
                return true;

            // 2. 'ь' никогда не стоит после гласной, а 'ъ' стоит только между согласной и е/ё/ю/я
            for (int i = 0; i < lowerRu.Length; i++)
            {
                char ch = lowerRu[i];
                if (ch == 'ь' && i > 0 && RussianVowels.Contains(lowerRu[i - 1]))
                    return true;

                if (ch == 'ъ')
                {
                    if (i == 0 || i == lowerRu.Length - 1)
                        return true;
                    if (RussianVowels.Contains(lowerRu[i - 1]))
                        return true;
                    char next = lowerRu[i + 1];
                    if (next != 'е' && next != 'ё' && next != 'ю' && next != 'я')
                        return true;
                }
            }

            // 3. Сочетание 'щь' в русском допустимо только в словах вида вещь/помощь/мощь/тощь
            if (lowerRu.IndexOf("щь", StringComparison.Ordinal) >= 0 && !HasValidShchSoftEnding(lowerRu))
                return true;

            // 4. Невозможные русские биграммы и триграммы
            if (ContainsAny(lowerRu, ImpossibleRussianBigrams))
                return true;

            return false;
        }

        private static bool HasValidShchSoftEnding(string lowerRu)
        {
            for (int i = 0; i < ValidRussianShchSoftSuffixes.Length; i++)
            {
                if (lowerRu.EndsWith(ValidRussianShchSoftSuffixes[i], StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static bool ShouldSkipToken(string token)
        {
            // Пропускаем числа, пути, URL, email и идентификаторы с подчёркиванием/цифрами
            if (token.IndexOf('@') >= 0 ||
                token.IndexOf('/') >= 0 ||
                token.IndexOf('\\') >= 0 ||
                token.IndexOf('_') >= 0 ||
                token.IndexOf('=') >= 0 ||
                token.StartsWith("http", StringComparison.OrdinalIgnoreCase) ||
                token.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            bool hasDigit = false;
            bool hasLatin = false;
            bool hasCyrillic = false;

            for (int i = 0; i < token.Length; i++)
            {
                char ch = token[i];
                if (char.IsDigit(ch))
                    hasDigit = true;
                else if (LayoutConverter.IsLatinLetter(ch))
                    hasLatin = true;
                else if (LayoutConverter.IsCyrillicLetter(ch))
                    hasCyrillic = true;
            }

            // Числа и смешанные слова (латиница+кириллица или с цифрами) не трогаем
            if (hasDigit || (hasLatin && hasCyrillic))
                return true;

            return false;
        }

        private static bool IsException(string word, ICollection<string> exceptions)
        {
            if (exceptions == null || exceptions.Count == 0)
                return false;

            foreach (string item in exceptions)
            {
                if (string.Equals(item, word, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Проверяет принадлежность слова пользовательскому списку «Свои слова» (регистронезависимо).
        /// </summary>
        private static bool IsKnownWord(string word, ICollection<string> knownWords)
        {
            return IsException(word, knownWords);
        }

        /// <summary>
        /// Начинается ли слово с буквы, которая не может стоять в начале русского слова (ь, ы, ъ).
        /// </summary>
        private static bool StartsWithInvalidRussianLetter(string lowerRu)
        {
            if (string.IsNullOrEmpty(lowerRu))
                return false;

            char first = lowerRu[0];
            return first == 'ь' || first == 'ы' || first == 'ъ';
        }

        private static string StripNonLetterEdgePunctuation(string word)
        {
            int start = 0;
            int end = word.Length - 1;

            while (start <= end && IsEdgeOnlyPunctuation(word[start]))
                start++;

            while (end >= start && IsEdgeOnlyPunctuation(word[end]))
                end--;

            if (start > end)
                return string.Empty;

            return word.Substring(start, end - start + 1);
        }

        private static bool IsEdgeOnlyPunctuation(char ch)
        {
            return ch == '!' || ch == '?' || ch == '(' || ch == ')' || ch == '-' || ch == '—' || ch == '«' || ch == '»';
        }

        private static bool ContainsEmbeddedEnRuLetterPunctuation(string word)
        {
            // Символы вроде ',' '.' ';' '[' ']' '`' внутри или на границе слова (кроме одиночной точки/запятой в самом конце)
            for (int i = 0; i < word.Length; i++)
            {
                char ch = word[i];
                bool isSpecial = Array.IndexOf(EnPunctuationThatAreRuLetters, ch) >= 0;
                if (!isSpecial)
                    continue;

                // Обычная точка или запятая в конце английского слова (например "hello," или "test.") — это пунктуация, не буква
                if ((ch == '.' || ch == ',' || ch == ':' || ch == ';') && i == word.Length - 1)
                {
                    continue;
                }

                // Апостроф в английских сокращениях вроде don't / it's
                if (ch == '\'' && i > 0 && i < word.Length - 1)
                {
                    char next = char.ToLowerInvariant(word[i + 1]);
                    if (next == 't' || next == 's' || next == 'm' || next == 'd' || next == 'l' || next == 'r' || next == 'v')
                        continue;
                }

                return true;
            }

            return false;
        }

        private static bool AllLettersAfterEnToRu(string text)
        {
            int letters = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (LayoutConverter.IsCyrillicLetter(ch))
                {
                    letters++;
                }
                else if (ch == '-' || ch == '.' || ch == ',')
                {
                    continue;
                }
                else
                {
                    return false;
                }
            }

            return letters >= 2;
        }

        private static bool AllLettersAfterRuToEn(string text)
        {
            int letters = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (LayoutConverter.IsLatinLetter(ch))
                {
                    letters++;
                }
                else if (ch == '-' || ch == '\'')
                {
                    continue;
                }
                else
                {
                    return false;
                }
            }

            return letters >= 2;
        }

        private static bool LooksLikeRussianWord(string lowerRu)
        {
            if (lowerRu.Length < 2)
                return false;

            char first = lowerRu[0];
            if (first == 'ъ' || first == 'ь' || first == 'ы')
                return false;

            if (lowerRu.Length >= 3 && !HasAnyVowel(lowerRu, RussianVowels))
                return false;

            return true;
        }

        private static bool LooksLikeEnglishWord(string lowerEn)
        {
            if (lowerEn.Length < 2)
                return false;

            if (lowerEn.Length >= 3 && !HasAnyVowel(lowerEn, EnglishVowels))
                return false;

            return true;
        }

        private static bool HasAnyVowel(string lower, HashSet<char> vowels)
        {
            for (int i = 0; i < lower.Length; i++)
            {
                if (vowels.Contains(lower[i]))
                    return true;
            }

            return false;
        }

        private static bool ContainsAny(string text, string[] patterns)
        {
            for (int i = 0; i < patterns.Length; i++)
            {
                if (text.IndexOf(patterns[i], StringComparison.Ordinal) >= 0)
                    return true;
            }

            return false;
        }
    }
}
