using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;
using Pepipunto.Models;

namespace Pepipunto.Services
{
    /// <summary>
    /// Хранилище быстрых фраз и истории буфера обмена: два отдельных XML-файла
    /// в %AppData%\Pepipunto. Значения по умолчанию не подмешиваются никогда —
    /// пустой список фраз является допустимым состоянием.
    /// </summary>
    public sealed class QuickDataService
    {
        public const int MaxHistoryEntries = 100;
        public const int MaxClipboardTextLength = 20000;

        private readonly string _phrasesFilePath;
        private readonly string _historyFilePath;
        private readonly object _sync = new object();

        private List<QuickPhraseNode> _root = new List<QuickPhraseNode>();
        private List<ClipboardEntry> _history = new List<ClipboardEntry>();

        /// <summary>
        /// Срабатывает после изменения дерева фраз (для обновления UI).
        /// </summary>
        public event EventHandler Changed;

        /// <summary>
        /// Срабатывает после изменения истории буфера обмена.
        /// Отдельное событие, чтобы копирование текста не перестраивало дерево фраз.
        /// </summary>
        public event EventHandler HistoryChanged;

        public string PhrasesFilePath
        {
            get { return _phrasesFilePath; }
        }

        public string HistoryFilePath
        {
            get { return _historyFilePath; }
        }

        public QuickDataService()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string folder = Path.Combine(appData, "Pepipunto");
            _phrasesFilePath = Path.Combine(folder, "phrases.xml");
            _historyFilePath = Path.Combine(folder, "clipboard-history.xml");
        }

        /// <summary>
        /// Корень дерева фраз. Изменять только через методы этого класса.
        /// </summary>
        public List<QuickPhraseNode> Root
        {
            get { return _root; }
        }

        /// <summary>
        /// История буфера обмена, новые записи первыми.
        /// </summary>
        public List<ClipboardEntry> History
        {
            get { return _history; }
        }

        public void Load()
        {
            lock (_sync)
            {
                _root = LoadPhrases();
                _history = LoadHistory();
            }
        }

        public void SavePhrases()
        {
            lock (_sync)
            {
                try
                {
                    QuickPhraseDocument document = new QuickPhraseDocument();
                    document.Items.AddRange(_root);
                    WriteXml(_phrasesFilePath, document);
                }
                catch
                {
                    // Сохранение не должно ронять приложение: данные остаются в памяти
                }
            }

            RaiseChanged();
        }

        public void SaveHistory()
        {
            lock (_sync)
            {
                try
                {
                    ClipboardHistoryDocument document = new ClipboardHistoryDocument();
                    document.Entries.AddRange(_history);
                    WriteXml(_historyFilePath, document);
                }
                catch
                {
                    // См. SavePhrases
                }
            }
        }

        /// <summary>
        /// Добавляет текст из буфера обмена в историю (новые сверху, дубликаты поднимаются наверх).
        /// </summary>
        public void AddClipboardText(string text, string processName, IList<string> excludedProcesses)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            if (IsProcessExcluded(processName, excludedProcesses))
                return;

            text = NormalizeNewLines(text);

            if (text.Length > MaxClipboardTextLength)
                text = text.Substring(0, MaxClipboardTextLength);

            lock (_sync)
            {
                for (int i = _history.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(_history[i].Text, text, StringComparison.Ordinal))
                        _history.RemoveAt(i);
                }

                _history.Insert(0, new ClipboardEntry(text, DateTime.Now));
                while (_history.Count > MaxHistoryEntries)
                {
                    _history.RemoveAt(_history.Count - 1);
                }
            }

            SaveHistory();
            RaiseHistoryChanged();
        }

        public void ClearHistory()
        {
            lock (_sync)
            {
                _history.Clear();
            }

            SaveHistory();
            RaiseHistoryChanged();
        }

        /// <summary>
        /// Возвращает папку, в которой лежит узел (null — если узел в корне).
        /// </summary>
        public QuickPhraseNode FindParentFolder(QuickPhraseNode node)
        {
            if (node == null)
                return null;

            return FindParentFolder(_root, node);
        }

        private static QuickPhraseNode FindParentFolder(List<QuickPhraseNode> list, QuickPhraseNode node)
        {
            if (list == null)
                return null;

            for (int i = 0; i < list.Count; i++)
            {
                QuickPhraseNode candidate = list[i];
                if (!candidate.IsFolder)
                    continue;

                if (candidate.Children.Contains(node))
                    return candidate;

                QuickPhraseNode nested = FindParentFolder(candidate.Children, node);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        /// <summary>
        /// Возвращает список, в котором лежит узел (корень или Children папки), либо null.
        /// </summary>
        public List<QuickPhraseNode> FindParentList(QuickPhraseNode node)
        {
            if (node == null)
                return null;

            List<QuickPhraseNode> found = FindParentList(_root, node);
            return found;
        }

        private static List<QuickPhraseNode> FindParentList(List<QuickPhraseNode> list, QuickPhraseNode node)
        {
            if (list == null)
                return null;

            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], node))
                    return list;

                List<QuickPhraseNode> nested = FindParentList(list[i].Children, node);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        /// <summary>
        /// Перемещает узел вверх или вниз внутри своей папки. Возвращает true при успехе.
        /// </summary>
        public bool MoveNode(QuickPhraseNode node, int delta)
        {
            if (node == null || delta == 0)
                return false;

            List<QuickPhraseNode> siblings;
            int index;

            lock (_sync)
            {
                siblings = FindParentList(node);
                if (siblings == null)
                    return false;

                index = siblings.IndexOf(node);
                int target = index + delta;
                if (index < 0 || target < 0 || target >= siblings.Count)
                    return false;

                siblings.RemoveAt(index);
                siblings.Insert(target, node);
            }

            SavePhrases();
            return true;
        }

        /// <summary>
        /// Удаляет узел из дерева вместе со вложенными элементами.
        /// </summary>
        public bool RemoveNode(QuickPhraseNode node)
        {
            if (node == null)
                return false;

            lock (_sync)
            {
                List<QuickPhraseNode> siblings = FindParentList(node);
                if (siblings == null)
                    return false;

                if (!siblings.Remove(node))
                    return false;
            }

            SavePhrases();
            return true;
        }

        /// <summary>
        /// Добавляет узел в корень или в выбранную папку.
        /// </summary>
        public void AddNode(QuickPhraseNode node, QuickPhraseNode parentFolder)
        {
            if (node == null)
                return;

            lock (_sync)
            {
                if (parentFolder != null && parentFolder.IsFolder)
                {
                    parentFolder.Children.Add(node);
                }
                else
                {
                    _root.Add(node);
                }
            }

            SavePhrases();
        }

        private List<QuickPhraseNode> LoadPhrases()
        {
            try
            {
                if (!File.Exists(_phrasesFilePath))
                    return new List<QuickPhraseNode>();

                XmlSerializer serializer = new XmlSerializer(typeof(QuickPhraseDocument));
                using (FileStream fs = File.OpenRead(_phrasesFilePath))
                {
                    QuickPhraseDocument document = serializer.Deserialize(fs) as QuickPhraseDocument;
                    if (document == null || document.Items == null)
                        return new List<QuickPhraseNode>();

                    NormalizeNodes(document.Items);
                    return document.Items;
                }
            }
            catch
            {
                // Повреждённый файл — начинаем с пустого дерева, но файл не удаляем
                return new List<QuickPhraseNode>();
            }
        }

        private List<ClipboardEntry> LoadHistory()
        {
            try
            {
                if (!File.Exists(_historyFilePath))
                    return new List<ClipboardEntry>();

                XmlSerializer serializer = new XmlSerializer(typeof(ClipboardHistoryDocument));
                using (FileStream fs = File.OpenRead(_historyFilePath))
                {
                    ClipboardHistoryDocument document = serializer.Deserialize(fs) as ClipboardHistoryDocument;
                    if (document == null || document.Entries == null)
                        return new List<ClipboardEntry>();

                    List<ClipboardEntry> result = new List<ClipboardEntry>();
                    for (int i = 0; i < document.Entries.Count && result.Count < MaxHistoryEntries; i++)
                    {
                        ClipboardEntry entry = document.Entries[i];
                        if (entry == null || string.IsNullOrWhiteSpace(entry.Text))
                            continue;

                        entry.Text = NormalizeNewLines(entry.Text);
                        result.Add(entry);
                    }

                    return result;
                }
            }
            catch
            {
                return new List<ClipboardEntry>();
            }
        }

        private static void NormalizeNodes(List<QuickPhraseNode> nodes)
        {
            if (nodes == null)
                return;

            for (int i = nodes.Count - 1; i >= 0; i--)
            {
                QuickPhraseNode node = nodes[i];
                if (node == null)
                {
                    nodes.RemoveAt(i);
                    continue;
                }

                node.Title = (node.Title ?? string.Empty).Trim();
                node.Text = NormalizeNewLines(node.Text);
                if (node.Children == null)
                    node.Children = new List<QuickPhraseNode>();

                if (!node.IsFolder)
                {
                    node.Children.Clear();
                    if (node.Title.Length == 0)
                        node.Title = MakePreview(node.Text);
                }

                NormalizeNodes(node.Children);

                if (node.IsFolder && node.Title.Length == 0)
                    node.Title = "Папка";
            }
        }

        /// <summary>
        /// XML-парсер по стандарту нормализует CRLF в LF. Windows-приложения и буфер обмена
        /// ожидают CRLF, поэтому возвращаем переводы строк к системному виду.
        /// </summary>
        private static string NormalizeNewLines(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            return text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
        }

        /// <summary>
        /// Короткая подпись из первых слов текста (используется, если название не задано).
        /// </summary>
        public static string MakePreview(string text)
        {
            string value = (text ?? string.Empty).Trim();
            int lineEnd = value.IndexOfAny(new[] { '\r', '\n' });
            if (lineEnd >= 0)
                value = value.Substring(0, lineEnd);

            value = value.Trim();
            if (value.Length > 40)
                value = value.Substring(0, 40).TrimEnd() + "…";

            return value;
        }

        private static bool IsProcessExcluded(string processName, IList<string> excludedProcesses)
        {
            if (string.IsNullOrWhiteSpace(processName) || excludedProcesses == null)
                return false;

            for (int i = 0; i < excludedProcesses.Count; i++)
            {
                if (string.Equals(excludedProcesses[i], processName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static void WriteXml(string path, object document)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            XmlSerializer serializer = new XmlSerializer(document.GetType());
            using (FileStream fs = File.Create(path))
            {
                serializer.Serialize(fs, document);
            }
        }

        private void RaiseChanged()
        {
            EventHandler handler = Changed;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void RaiseHistoryChanged()
        {
            EventHandler handler = HistoryChanged;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }
    }
}
