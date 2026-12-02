using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
        private readonly ObservableCollection<ClipboardEntry> _clipboardHistory = new ObservableCollection<ClipboardEntry>();

        private QuickPhraseNode _selectedQuickNode;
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
            ClipboardHistoryListBox.ItemsSource = _clipboardHistory;
            SettingsPathText.Text = "Настройки: " + _settingsService.SettingsFilePath;

            _engine.CurrentBufferUpdated += OnCurrentBufferUpdated;
            _engine.TextTransformed += OnTextTransformed;
            _engine.WordLearned += OnWordLearned;
            _engine.WordLearningPending += OnWordLearningPending;
            _quickData.Changed += OnQuickDataChanged;
            _quickData.HistoryChanged += OnQuickDataHistoryChanged;

            RefreshState();
            _isInitializing = false;
        }

        /// <summary>
        /// Открыть вкладку «Быстрые фразы» (пункт меню трея).
        /// </summary>
        public void ShowQuickPhrasesTab()
        {
            MainTabs.SelectedIndex = 2;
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
            RefreshClipboardHistory();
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
            Dispatcher.BeginInvoke(new Action(RefreshQuickPhrases));
        }

        private void OnQuickDataHistoryChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(RefreshClipboardHistory));
        }

        private void RefreshQuickPhrases()
        {
            QuickPhraseNode keep = _selectedQuickNode;

            QuickPhrasesTree.Items.Clear();
            AddQuickTreeItems(QuickPhrasesTree.Items, _quickData.Root);

            TreeViewItem restored = keep != null ? FindTreeViewItem(QuickPhrasesTree.Items, keep) : null;
            if (restored != null)
            {
                restored.IsSelected = true;
            }
            else
            {
                _selectedQuickNode = null;
            }
        }

        private static void AddQuickTreeItems(ItemCollection items, System.Collections.Generic.List<QuickPhraseNode> nodes)
        {
            if (nodes == null)
                return;

            for (int i = 0; i < nodes.Count; i++)
            {
                QuickPhraseNode node = nodes[i];
                if (node == null)
                    continue;

                TreeViewItem item = new TreeViewItem();
                item.Header = node.IsFolder ? node.Title + "/" : node.Title;
                item.Tag = node;
                item.IsExpanded = true;
                item.FontWeight = node.IsFolder ? FontWeights.SemiBold : FontWeights.Normal;

                if (node.Children != null && node.Children.Count > 0)
                {
                    AddQuickTreeItems(item.Items, node.Children);
                }

                items.Add(item);
            }
        }

        private static TreeViewItem FindTreeViewItem(ItemCollection items, object tag)
        {
            foreach (object entry in items)
            {
                TreeViewItem item = entry as TreeViewItem;
                if (item == null)
                    continue;

                if (ReferenceEquals(item.Tag, tag))
                    return item;

                TreeViewItem nested = FindTreeViewItem(item.Items, tag);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        private void RefreshClipboardHistory()
        {
            ClipboardEntry selected = ClipboardHistoryListBox.SelectedItem as ClipboardEntry;

            _clipboardHistory.Clear();
            foreach (ClipboardEntry entry in _quickData.History)
            {
                _clipboardHistory.Add(entry);
            }

            if (selected != null)
            {
                for (int i = 0; i < _clipboardHistory.Count; i++)
                {
                    if (ReferenceEquals(_clipboardHistory[i], selected))
                    {
                        ClipboardHistoryListBox.SelectedIndex = i;
                        break;
                    }
                }
            }
        }

        private void QuickPhrasesTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            TreeViewItem item = e.NewValue as TreeViewItem;
            _selectedQuickNode = item != null ? item.Tag as QuickPhraseNode : null;
        }

        /// <summary>
        /// Папка, внутри которой нужно создать новый элемент (выбранная папка или родитель выбранной фразы).
        /// </summary>
        private QuickPhraseNode GetTargetFolder()
        {
            QuickPhraseNode selected = _selectedQuickNode;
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

            _quickData.AddNode(QuickPhraseNode.CreatePhrase(editor.ResultTitle, editor.ResultText), target);
            RefreshQuickPhrases();
        }

        private void AddQuickFolder_Click(object sender, RoutedEventArgs e)
        {
            QuickPhraseNode target = GetTargetFolder();

            QuickPhraseEditorWindow editor = new QuickPhraseEditorWindow(true, string.Empty, string.Empty);
            editor.Owner = this;
            if (editor.ShowDialog() != true)
                return;

            _quickData.AddNode(QuickPhraseNode.CreateFolder(editor.ResultTitle), target);
            RefreshQuickPhrases();
        }

        private void EditQuickNode_Click(object sender, RoutedEventArgs e)
        {
            QuickPhraseNode node = _selectedQuickNode;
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
            QuickPhraseNode node = _selectedQuickNode;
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

            _selectedQuickNode = null;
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
            QuickPhraseNode node = _selectedQuickNode;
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

        private void ClipboardHistoryListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ClipboardEntry entry = ClipboardHistoryListBox.SelectedItem as ClipboardEntry;
            if (entry == null || string.IsNullOrEmpty(entry.Text))
                return;

            ClipboardMonitor.SuppressCapture(600);
            if (NativeMethods.TrySetClipboardText(entry.Text))
            {
                StatusText.Text = "Запись истории скопирована в буфер обмена";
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
