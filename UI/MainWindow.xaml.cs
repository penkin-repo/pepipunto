using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Pepipunto.Core;
using Pepipunto.Models;
using Pepipunto.Services;

namespace Pepipunto.UI
{
    public partial class MainWindow : Window
    {
        private readonly SwitcherEngine _engine;
        private readonly AppSettings _settings;
        private readonly SettingsService _settingsService;
        private readonly AutoStartService _autoStartService;
        private readonly TrayIconService _trayService;
        private readonly QuickDataService _quickData;

        private readonly ObservableCollection<string> _wordExceptions = new ObservableCollection<string>();
        private readonly ObservableCollection<string> _processExceptions = new ObservableCollection<string>();
        private readonly ObservableCollection<string> _history = new ObservableCollection<string>();

        private QuickTreeEntry _selectedQuickEntry;
        private bool _quickDirty;
        private bool _isInitializing = true;

        public MainWindow(
            SwitcherEngine engine,
            AppSettings settings,
            SettingsService settingsService,
            AutoStartService autoStartService,
            TrayIconService trayService,
            QuickDataService quickData)
        {
            InitializeComponent();

            _engine = engine;
            _settings = settings;
            _settingsService = settingsService;
            _autoStartService = autoStartService;
            _trayService = trayService;
            _quickData = quickData ?? new QuickDataService();

            WordExceptionsListBox.ItemsSource = _wordExceptions;
            ProcessExceptionsListBox.ItemsSource = _processExceptions;
            HistoryListBox.ItemsSource = _history;
            SettingsPathText.Text = "Настройки: " + _settingsService.SettingsFilePath;

            _engine.CurrentBufferUpdated += OnCurrentBufferUpdated;
            _engine.TextTransformed += OnTextTransformed;
            _engine.WordLearned += OnWordLearned;
            _engine.WordLearningPending += OnWordLearningPending;
            _quickData.Changed += OnQuickDataChanged;
            _quickData.HistoryChanged += OnQuickDataHistoryChanged;

            IsVisibleChanged += MainWindow_IsVisibleChanged;

            RefreshState();
            _isInitializing = false;
        }

        private void MainWindow_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible && _quickDirty)
            {
                RefreshQuickPhrases();
            }
        }

        /// <summary>
        /// Открыть вкладку «Быстрые фразы» (пункт меню трея).
        /// </summary>
        public void ShowQuickPhrasesTab()
        {
            MainTabs.SelectedIndex = 2;
            RefreshQuickPhrases();
        }

        public void RefreshState()
        {
            _isInitializing = true;
            try
            {
                AutoSwitchCheckBox.IsChecked = _settings.AutoSwitchEnabled;
                AutoStartAdminCheckBox.IsChecked = _autoStartService.IsEnabled();
                CapitalizeNumbersCheckBox.IsChecked = _settings.NumberToWordsCapitalizeFirst;

                bool isAdmin = AutoStartService.IsRunningAsAdministrator();
                AdminBadgeText.Text = isAdmin ? "Запущен от администратора" : "Обычные права";
                AdminBadge.Background = new SolidColorBrush(isAdmin ? Color.FromRgb(224, 242, 254) : Color.FromRgb(254, 243, 199));
                AdminBadgeText.Foreground = new SolidColorBrush(isAdmin ? Color.FromRgb(3, 105, 161) : Color.FromRgb(146, 64, 14));

                StatusText.Text = _settings.AutoSwitchEnabled
                    ? "Глобальный хук WH_KEYBOARD_LL активен — автопереключение включено"
                    : "Глобальный хук WH_KEYBOARD_LL активен — автопереключение на паузе";

                _wordExceptions.Clear();
                foreach (string word in _settings.WordExceptions.OrderBy(w => w, StringComparer.OrdinalIgnoreCase))
                {
                    _wordExceptions.Add(word);
                }

                _processExceptions.Clear();
                foreach (string proc in _settings.ExcludedProcesses.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    _processExceptions.Add(proc);
                }
            }
            finally
            {
                _isInitializing = false;
            }

            RefreshQuickPhrases();
        }

        private void OnCurrentBufferUpdated(object sender, string buffer)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                CurrentBufferText.Text = string.IsNullOrEmpty(buffer) ? "—" : buffer;
            }));
        }

        private void OnTextTransformed(object sender, SwitchEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                string line = string.Format("[{0:HH:mm:ss}] {1}: \"{2}\" → \"{3}\"",
                    e.Timestamp, e.ActionType, e.Original, e.Result);
                _history.Insert(0, line);
                while (_history.Count > 100)
                {
                    _history.RemoveAt(_history.Count - 1);
                }
            }));
        }

        private void OnWordLearned(object sender, string word)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                string line = string.Format("[{0:HH:mm:ss}] Словарь: добавлено слово \"{1}\"",
                    DateTime.Now, word);
                _history.Insert(0, line);
                while (_history.Count > 100)
                {
                    _history.RemoveAt(_history.Count - 1);
                }

                RefreshState();
            }));
        }

        private void OnWordLearningPending(object sender, string word)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                string line = string.Format("[{0:HH:mm:ss}] Словарь: \"{1}\" добавится после повторного исправления",
                    DateTime.Now, word);
                _history.Insert(0, line);
                while (_history.Count > 100)
                {
                    _history.RemoveAt(_history.Count - 1);
                }
            }));
        }

        private void SettingsCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing)
                return;

            _settings.AutoSwitchEnabled = AutoSwitchCheckBox.IsChecked == true;
            _settings.NumberToWordsCapitalizeFirst = CapitalizeNumbersCheckBox.IsChecked == true;
            _settingsService.Save(_settings);
            _trayService.UpdateStatus(_settings.AutoSwitchEnabled, AutoStartService.IsRunningAsAdministrator());
            StatusText.Text = _settings.AutoSwitchEnabled
                ? "Глобальный хук WH_KEYBOARD_LL активен — автопереключение включено"
                : "Глобальный хук WH_KEYBOARD_LL активен — автопереключение на паузе";
        }

        private void AutoStartAdminCheckBox_Click(object sender, RoutedEventArgs e)
        {
            bool wantEnabled = AutoStartAdminCheckBox.IsChecked == true;
            string error;
            bool ok = wantEnabled
                ? _autoStartService.Enable(out error)
                : _autoStartService.Disable(out error);

            if (!ok)
            {
                MessageBox.Show(
                    "Не удалось изменить настройку автозапуска:\n" + error,
                    "Pepipunto",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                AutoStartAdminCheckBox.IsChecked = _autoStartService.IsEnabled();
                return;
            }

            _settings.AutoStartAdminEnabled = wantEnabled;
            _settingsService.Save(_settings);
        }

        private void AddWordException_Click(object sender, RoutedEventArgs e)
        {
            AddWordException();
        }

        private void NewWordExceptionBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                AddWordException();
            }
        }

        private void AddWordException()
        {
            string word = (NewWordExceptionBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(word))
                return;

            bool exists = _settings.WordExceptions.Any(w => string.Equals(w, word, StringComparison.OrdinalIgnoreCase));
            if (!exists)
            {
                _settings.WordExceptions.Add(word);
                _settingsService.Save(_settings);
                RefreshState();
            }

            NewWordExceptionBox.Clear();
            NewWordExceptionBox.Focus();
        }

        private void RemoveWordException_Click(object sender, RoutedEventArgs e)
        {
            string selected = WordExceptionsListBox.SelectedItem as string;
            if (string.IsNullOrEmpty(selected))
                return;

            _settings.WordExceptions.RemoveAll(w => string.Equals(w, selected, StringComparison.OrdinalIgnoreCase));
            _settingsService.Save(_settings);
            RefreshState();
        }

        private void AddProcessException_Click(object sender, RoutedEventArgs e)
        {
            AddProcessException();
        }

        private void NewProcessExceptionBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                AddProcessException();
            }
        }

        private void AddProcessException()
        {
            string proc = (NewProcessExceptionBox.Text ?? string.Empty).Trim();
            if (proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                proc = proc.Substring(0, proc.Length - 4);
            }

            if (string.IsNullOrEmpty(proc))
                return;

            bool exists = _settings.ExcludedProcesses.Any(p => string.Equals(p, proc, StringComparison.OrdinalIgnoreCase));
            if (!exists)
            {
                _settings.ExcludedProcesses.Add(proc);
                _settingsService.Save(_settings);
                RefreshState();
            }

            NewProcessExceptionBox.Clear();
            NewProcessExceptionBox.Focus();
        }

        private void RemoveProcessException_Click(object sender, RoutedEventArgs e)
        {
            string selected = ProcessExceptionsListBox.SelectedItem as string;
            if (string.IsNullOrEmpty(selected))
                return;

            _settings.ExcludedProcesses.RemoveAll(p => string.Equals(p, selected, StringComparison.OrdinalIgnoreCase));
            _settingsService.Save(_settings);
            RefreshState();
        }

        private void ClearLog_Click(object sender, RoutedEventArgs e)
        {
            _history.Clear();
        }

        // ---------------------------------------------------------------------
        // Быстрые фразы и история буфера обмена
        // ---------------------------------------------------------------------

        private void OnQuickDataChanged(object sender, EventArgs e)
        {
            RequestQuickRefresh();
        }

        private void OnQuickDataHistoryChanged(object sender, EventArgs e)
        {
            RequestQuickRefresh();
        }

        /// <summary>
        /// Перестраивает дерево только когда окно видимо: история буфера может меняться часто,
        /// поэтому при скрытом окне достаточно запомнить флаг и обновить при показе.
        /// </summary>
        private void RequestQuickRefresh()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsVisible)
                {
                    RefreshQuickPhrases();
                }
                else
                {
                    _quickDirty = true;
                }
            }));
        }

        /// <summary>
        /// Строка дерева быстрых фраз: фраза/папка либо запись истории буфера.
        /// Tag у TreeViewItem всегда QuickTreeEntry — обработчики не путают типы.
        /// </summary>
        private sealed class QuickTreeEntry
        {
            public int Number;
            public string Title;
            public bool IsFolder;
            public bool IsHistoryFolder;
            public QuickPhraseNode Node;
            public ClipboardEntry Entry;
            public string PathText;

            public QuickTreeEntry()
            {
                Title = string.Empty;
                PathText = string.Empty;
            }
        }

        private QuickPhraseNode SelectedQuickNode
        {
            get { return _selectedQuickEntry != null ? _selectedQuickEntry.Node : null; }
        }

        private void RefreshQuickPhrases()
        {
            _quickDirty = false;
            QuickTreeEntry keep = _selectedQuickEntry;

            QuickPhrasesTree.Items.Clear();
            AddQuickTreeItems(QuickPhrasesTree.Items, _quickData.Root, string.Empty);

            if (_quickData.History.Count > 0)
            {
                AddQuickHistoryItem(QuickPhrasesTree.Items, QuickPhrasesTree.Items.Count + 1);
            }

            QuickTreeEmptyHint.Visibility = (_quickData.Root.Count == 0 && _quickData.History.Count == 0)
                ? Visibility.Visible
                : Visibility.Collapsed;

            TreeViewItem restored = keep != null ? FindTreeViewItem(QuickPhrasesTree.Items, keep) : null;
            if (restored != null)
            {
                ExpandAncestors(restored);
                restored.IsSelected = true;
                restored.BringIntoView();
            }
            else if (keep != null)
            {
                _selectedQuickEntry = null;
                UpdateQuickDetailsPane();
            }
        }

        private void AddQuickTreeItems(ItemCollection items, System.Collections.Generic.List<QuickPhraseNode> nodes, string parentPath)
        {
            if (nodes == null)
                return;

            for (int i = 0; i < nodes.Count; i++)
            {
                QuickPhraseNode node = nodes[i];
                if (node == null)
                    continue;

                QuickTreeEntry entry = new QuickTreeEntry();
                entry.Number = i + 1;
                entry.Title = node.Title;
                entry.IsFolder = node.IsFolder;
                entry.Node = node;
                entry.PathText = parentPath;

                TreeViewItem item = new TreeViewItem();
                item.Header = CreateQuickHeader(entry);
                item.Tag = entry;
                item.IsExpanded = true;

                string childPath = parentPath.Length == 0 ? node.Title : parentPath + " › " + node.Title;
                if (node.Children != null && node.Children.Count > 0)
                {
                    AddQuickTreeItems(item.Items, node.Children, childPath);
                }

                items.Add(item);
            }
        }

        /// <summary>
        /// История буфера обмена показывается в дереве как последняя папка —
        /// так её номер совпадает с номером в окне Ctrl + U.
        /// </summary>
        private void AddQuickHistoryItem(ItemCollection items, int number)
        {
            QuickTreeEntry folderEntry = new QuickTreeEntry();
            folderEntry.Number = number;
            folderEntry.Title = "История буфера обмена";
            folderEntry.IsFolder = true;
            folderEntry.IsHistoryFolder = true;

            TreeViewItem folderItem = new TreeViewItem();
            folderItem.Header = CreateQuickHeader(folderEntry);
            folderItem.Tag = folderEntry;
            folderItem.IsExpanded = false;

            for (int i = 0; i < _quickData.History.Count; i++)
            {
                ClipboardEntry entry = _quickData.History[i];
                if (entry == null)
                    continue;

                QuickTreeEntry entryInfo = new QuickTreeEntry();
                entryInfo.Number = i + 1;
                entryInfo.Title = entry.Preview;
                entryInfo.Entry = entry;
                entryInfo.PathText = "История буфера обмена";

                TreeViewItem item = new TreeViewItem();
                item.Header = CreateQuickHeader(entryInfo);
                item.Tag = entryInfo;
                folderItem.Items.Add(item);
            }

            items.Add(folderItem);
        }

        /// <summary>
        /// Заголовок строки: номер (совпадает с окном вызова), иконка папки и название.
        /// </summary>
        private object CreateQuickHeader(QuickTreeEntry entry)
        {
            StackPanel panel = new StackPanel();
            panel.Orientation = Orientation.Horizontal;

            TextBlock number = new TextBlock();
            number.Text = entry.Number.ToString();
            number.FontSize = 11;
            number.FontWeight = FontWeights.SemiBold;
            number.Foreground = new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69));
            number.HorizontalAlignment = HorizontalAlignment.Center;
            number.VerticalAlignment = VerticalAlignment.Center;

            Border badge = new Border();
            badge.Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF2, 0xF7));
            badge.CornerRadius = new CornerRadius(4);
            badge.Height = 18;
            badge.MinWidth = 20;
            badge.Padding = new Thickness(5, 0, 5, 0);
            badge.Margin = new Thickness(0, 0, 8, 0);
            badge.VerticalAlignment = VerticalAlignment.Center;
            badge.Child = number;
            panel.Children.Add(badge);

            if (entry.IsFolder)
            {
                Path icon = new Path();
                icon.Data = (Geometry)FindResource("IconFolder");
                icon.Width = 12;
                icon.Height = 12;
                icon.Stretch = Stretch.Uniform;
                icon.Stroke = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
                icon.StrokeThickness = 1.3;
                icon.Margin = new Thickness(0, 0, 6, 0);
                icon.VerticalAlignment = VerticalAlignment.Center;
                panel.Children.Add(icon);
            }

            TextBlock title = new TextBlock();
            title.Text = entry.Title;
            title.VerticalAlignment = VerticalAlignment.Center;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.FontWeight = entry.IsFolder ? FontWeights.SemiBold : FontWeights.Normal;
            title.Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B));
            panel.Children.Add(title);

            return panel;
        }

        private static bool IsSameQuickEntry(QuickTreeEntry current, QuickTreeEntry keep)
        {
            if (current == null || keep == null)
                return false;

            if (keep.Node != null)
                return ReferenceEquals(current.Node, keep.Node);

            if (keep.Entry != null)
                return ReferenceEquals(current.Entry, keep.Entry);

            return keep.IsHistoryFolder && current.IsHistoryFolder;
        }

        private static TreeViewItem FindTreeViewItem(ItemCollection items, QuickTreeEntry keep)
        {
            foreach (object entry in items)
            {
                TreeViewItem item = entry as TreeViewItem;
                if (item == null)
                    continue;

                if (IsSameQuickEntry(item.Tag as QuickTreeEntry, keep))
                    return item;

                TreeViewItem nested = FindTreeViewItem(item.Items, keep);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        /// <summary>
        /// Выделяет строку дерева, соответствующую узлу, и прокручивает к ней.
        /// </summary>
        private void SelectQuickNode(QuickPhraseNode node)
        {
            if (node == null)
                return;

            QuickTreeEntry probe = new QuickTreeEntry();
            probe.Node = node;

            TreeViewItem item = FindTreeViewItem(QuickPhrasesTree.Items, probe);
            if (item == null)
                return;

            ExpandAncestors(item);
            item.IsSelected = true;
            item.BringIntoView();
        }

        private static void ExpandAncestors(TreeViewItem item)
        {
            DependencyObject parent = ItemsControl.ItemsControlFromItemContainer(item);
            TreeViewItem parentItem = parent as TreeViewItem;
            while (parentItem != null)
            {
                parentItem.IsExpanded = true;
                parent = ItemsControl.ItemsControlFromItemContainer(parentItem);
                parentItem = parent as TreeViewItem;
            }
        }

        private void QuickPhrasesTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            TreeViewItem item = e.NewValue as TreeViewItem;
            _selectedQuickEntry = item != null ? item.Tag as QuickTreeEntry : null;
            UpdateQuickDetailsPane();
        }

        /// <summary>
        /// Правая панель: содержимое выбранной записи и доступные действия.
        /// </summary>
        private void UpdateQuickDetailsPane()
        {
            QuickTreeEntry entry = _selectedQuickEntry;
            bool hasSelection = entry != null;

            QuickEmptyHint.Visibility = hasSelection ? Visibility.Collapsed : Visibility.Visible;
            QuickDetailsPanel.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;

            bool isEditable = hasSelection && entry.Node != null;
            QuickEditButton.IsEnabled = isEditable;
            QuickDeleteButton.IsEnabled = isEditable;
            QuickUpButton.IsEnabled = isEditable;
            QuickDownButton.IsEnabled = isEditable;

            QuickPreviewEditButton.IsEnabled = isEditable;
            QuickPreviewClearButton.Visibility = hasSelection && entry.IsHistoryFolder ? Visibility.Visible : Visibility.Collapsed;

            bool canCopy = hasSelection && (entry.Entry != null || (entry.Node != null && !entry.Node.IsFolder));
            QuickPreviewCopyButton.IsEnabled = canCopy;

            if (!hasSelection)
            {
                QuickPreviewTitle.Text = string.Empty;
                QuickPreviewMeta.Text = string.Empty;
                QuickPreviewText.Text = string.Empty;
                return;
            }

            QuickPreviewTitle.Text = entry.Title;

            if (entry.IsHistoryFolder)
            {
                QuickPreviewMeta.Text = "Автоматическая папка · " + _quickData.History.Count + " записей";
                QuickPreviewText.Text =
                    "Записи собираются автоматически и доступны в окне Ctrl + U как последняя папка. "
                    + "Редактировать их нельзя, но можно скопировать обратно в буфер обмена.";
                return;
            }

            if (entry.Entry != null)
            {
                QuickPreviewMeta.Text = "История буфера · " + entry.Entry.Timestamp.ToString("dd.MM.yyyy HH:mm")
                    + " · " + entry.Entry.Text.Length + " симв.";
                QuickPreviewText.Text = entry.Entry.Text;
                return;
            }

            if (entry.Node.IsFolder)
            {
                int count = entry.Node.Children != null ? entry.Node.Children.Count : 0;
                QuickPreviewMeta.Text = "Папка · " + count + " элементов"
                    + (entry.PathText.Length > 0 ? " · " + entry.PathText : string.Empty);
                QuickPreviewText.Text = BuildFolderSummary(entry.Node);
                return;
            }

            string text = entry.Node.Text ?? string.Empty;
            QuickPreviewMeta.Text = "Фраза · " + text.Length + " симв."
                + (entry.PathText.Length > 0 ? " · " + entry.PathText : string.Empty);
            QuickPreviewText.Text = text;
        }

        private static string BuildFolderSummary(QuickPhraseNode folder)
        {
            if (folder.Children == null || folder.Children.Count == 0)
                return "Папка пуста.";

            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < folder.Children.Count; i++)
            {
                QuickPhraseNode child = folder.Children[i];
                if (child == null)
                    continue;

                builder.Append((i + 1).ToString());
                builder.Append(". ");
                builder.Append(child.Title);
                if (child.IsFolder)
                    builder.Append("/");
                builder.Append(Environment.NewLine);
            }

            return builder.ToString().TrimEnd();
        }

        private string GetSelectedQuickText()
        {
            QuickTreeEntry entry = _selectedQuickEntry;
            if (entry == null)
                return string.Empty;

            if (entry.Entry != null)
                return entry.Entry.Text ?? string.Empty;

            if (entry.Node != null && !entry.Node.IsFolder)
                return entry.Node.Text ?? string.Empty;

            return string.Empty;
        }

        /// <summary>
        /// Папка, внутри которой нужно создать новый элемент (выбранная папка или родитель выбранной фразы).
        /// </summary>
        private QuickPhraseNode GetTargetFolder()
        {
            QuickPhraseNode selected = SelectedQuickNode;
            if (selected == null)
                return null;

            return selected.IsFolder ? selected : _quickData.FindParentFolder(selected);
        }

        private void AddQuickPhrase_Click(object sender, RoutedEventArgs e)
        {
            QuickPhraseNode target = GetTargetFolder();

            QuickPhraseEditorWindow editor = new QuickPhraseEditorWindow(false, string.Empty, string.Empty);
            editor.Owner = this;
            if (editor.ShowDialog() != true)
                return;

            QuickPhraseNode created = QuickPhraseNode.CreatePhrase(editor.ResultTitle, editor.ResultText);
            _quickData.AddNode(created, target);
            RefreshQuickPhrases();
            SelectQuickNode(created);
        }

        private void AddQuickFolder_Click(object sender, RoutedEventArgs e)
        {
            QuickPhraseNode target = GetTargetFolder();

            QuickPhraseEditorWindow editor = new QuickPhraseEditorWindow(true, string.Empty, string.Empty);
            editor.Owner = this;
            if (editor.ShowDialog() != true)
                return;

            QuickPhraseNode created = QuickPhraseNode.CreateFolder(editor.ResultTitle);
            _quickData.AddNode(created, target);
            RefreshQuickPhrases();
            SelectQuickNode(created);
        }

        private void EditQuickNode_Click(object sender, RoutedEventArgs e)
        {
            QuickPhraseNode node = SelectedQuickNode;
            if (node == null)
            {
                MessageBox.Show("Выберите фразу или папку в списке.", "Pepipunto", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            QuickPhraseEditorWindow editor = new QuickPhraseEditorWindow(node.IsFolder, node.Title, node.Text);
            editor.Owner = this;
            if (editor.ShowDialog() != true)
                return;

            node.Title = editor.ResultTitle;
            if (!node.IsFolder)
            {
                node.Text = editor.ResultText;
            }

            _quickData.SavePhrases();
            RefreshQuickPhrases();
        }

        private void DeleteQuickNode_Click(object sender, RoutedEventArgs e)
        {
            QuickPhraseNode node = SelectedQuickNode;
            if (node == null)
            {
                MessageBox.Show("Выберите фразу или папку в списке.", "Pepipunto", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string message = node.IsFolder
                ? "Удалить папку \"" + node.Title + "\" со всем содержимым?"
                : "Удалить фразу \"" + node.Title + "\"?";

            MessageBoxResult answer = MessageBox.Show(
                message,
                "Pepipunto",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes)
                return;

            _selectedQuickEntry = null;
            _quickData.RemoveNode(node);
            RefreshQuickPhrases();
        }

        private void QuickNodeUp_Click(object sender, RoutedEventArgs e)
        {
            MoveSelectedQuickNode(-1);
        }

        private void QuickNodeDown_Click(object sender, RoutedEventArgs e)
        {
            MoveSelectedQuickNode(1);
        }

        private void MoveSelectedQuickNode(int delta)
        {
            QuickPhraseNode node = SelectedQuickNode;
            if (node == null)
                return;

            if (_quickData.MoveNode(node, delta))
            {
                RefreshQuickPhrases();
            }
        }

        private void ClearClipboardHistory_Click(object sender, RoutedEventArgs e)
        {
            if (_quickData.History.Count == 0)
                return;

            MessageBoxResult answer = MessageBox.Show(
                "Очистить историю буфера обмена?",
                "Pepipunto",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer == MessageBoxResult.Yes)
            {
                _quickData.ClearHistory();
            }
        }

        /// <summary>
        /// Двойной клик по фразе открывает редактор, по записи истории — копирует текст.
        /// Папки не открываем: двойной клик по ним штатно разворачивает дерево.
        /// </summary>
        private void QuickPhrasesTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            QuickTreeEntry entry = _selectedQuickEntry;
            if (entry == null)
                return;

            if (entry.Entry != null)
            {
                CopyQuickText_Click(sender, e);
            }
            else if (entry.Node != null && !entry.Node.IsFolder)
            {
                EditQuickNode_Click(sender, e);
            }
        }

        private void CopyQuickText_Click(object sender, RoutedEventArgs e)
        {
            string text = GetSelectedQuickText();
            if (string.IsNullOrEmpty(text))
                return;

            ClipboardMonitor.SuppressCapture(600);
            if (NativeMethods.TrySetClipboardText(text))
            {
                StatusText.Text = "Текст скопирован в буфер обмена";
            }
        }

        private void HideToTray_Click(object sender, RoutedEventArgs e)
        {
            Hide();
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            App app = Application.Current as App;
            if (app != null)
            {
                app.ExitApplication();
            }
            else
            {
                Application.Current.Shutdown();
            }
        }
    }
}
