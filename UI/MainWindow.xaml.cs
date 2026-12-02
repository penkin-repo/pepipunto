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

        private readonly ObservableCollection<string> _wordExceptions = new ObservableCollection<string>();
        private readonly ObservableCollection<string> _processExceptions = new ObservableCollection<string>();
        private readonly ObservableCollection<string> _history = new ObservableCollection<string>();

        private bool _isInitializing = true;

        public MainWindow(
            SwitcherEngine engine,
            AppSettings settings,
            SettingsService settingsService,
            AutoStartService autoStartService,
            TrayIconService trayService)
        {
            InitializeComponent();

            _engine = engine;
            _settings = settings;
            _settingsService = settingsService;
            _autoStartService = autoStartService;
            _trayService = trayService;

            WordExceptionsListBox.ItemsSource = _wordExceptions;
            ProcessExceptionsListBox.ItemsSource = _processExceptions;
            HistoryListBox.ItemsSource = _history;
            SettingsPathText.Text = "Настройки: " + _settingsService.SettingsFilePath;

            _engine.CurrentBufferUpdated += OnCurrentBufferUpdated;
            _engine.TextTransformed += OnTextTransformed;
            _engine.WordLearned += OnWordLearned;
            _engine.WordLearningPending += OnWordLearningPending;

            RefreshState();
            _isInitializing = false;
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
