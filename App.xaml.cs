using System;
using System.Linq;
using System.Threading;
using System.Windows;
using Pepipunto.Core;
using Pepipunto.Models;
using Pepipunto.Modules;
using Pepipunto.Modules.QuickPaste;
using Pepipunto.Services;
using Pepipunto.UI;

namespace Pepipunto
{
    public partial class App : Application
    {
        private Mutex _singleInstanceMutex;
        private SettingsService _settingsService;
        private AutoStartService _autoStartService;
        private TrayIconService _trayService;
        private SwitcherEngine _engine;
        private IScreenshotModule _screenshotModule;
        private QuickDataService _quickData;
        private ClipboardMonitor _clipboardMonitor;
        private QuickPasteController _quickPasteController;
        private AppSettings _settings;
        private MainWindow _mainWindow;
        private bool _isExiting;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, "Local\\Pepipunto_SingleInstance_Mutex", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("Pepipunto уже запущен и работает в системном трее.", "Pepipunto", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            _settingsService = new SettingsService();
            _autoStartService = new AutoStartService();
            _settings = _settingsService.Load();
            _settings.AutoStartAdminEnabled = _autoStartService.IsEnabled();

            _engine = new SwitcherEngine(_settings, _settingsService);
            try
            {
                _engine.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Не удалось запустить перехват клавиатуры:\n" + ex.Message,
                    "Pepipunto — Ошибка",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown();
                return;
            }

            _trayService = new TrayIconService();
            _trayService.OpenSettingsRequested += (s, args) => ShowMainWindow();
            _trayService.ToggleAutoSwitchRequested += (s, args) => ToggleAutoSwitch();
            _trayService.ScreenshotRequested += (s, args) => TriggerScreenshot();
            _trayService.QuickPhrasesRequested += (s, args) => ShowQuickPhrasesTab();
            _trayService.ExitRequested += (s, args) => ExitApplication();
            _trayService.SetScreenshotModuleAvailable(_screenshotModule != null);
            _trayService.UpdateStatus(_settings.AutoSwitchEnabled, AutoStartService.IsRunningAsAdministrator());

            // Быстрые фразы: Ctrl + U, локальное хранилище и история буфера обмена
            _quickData = new QuickDataService();
            _quickData.Load();

            _clipboardMonitor = new ClipboardMonitor();
            _clipboardMonitor.Start();

            _quickPasteController = new QuickPasteController(_engine, _quickData, _settings, _clipboardMonitor);

            _mainWindow = new MainWindow(_engine, _settings, _settingsService, _autoStartService, _trayService, _quickData);
            _mainWindow.Closing += (s, args) =>
            {
                if (!_isExiting)
                {
                    args.Cancel = true;
                    _mainWindow.Hide();
                }
            };

            bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
            if (startMinimized)
            {
                _mainWindow.Hide();
            }
            else
            {
                ShowMainWindow();
            }
        }

        private void ShowMainWindow()
        {
            if (_mainWindow == null)
                return;

            _mainWindow.RefreshState();
            _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }
            _mainWindow.Activate();
        }

        private void ToggleAutoSwitch()
        {
            _settings.AutoSwitchEnabled = !_settings.AutoSwitchEnabled;
            _settingsService.Save(_settings);
            _trayService.UpdateStatus(_settings.AutoSwitchEnabled, AutoStartService.IsRunningAsAdministrator());
            if (_mainWindow != null && _mainWindow.IsVisible)
            {
                _mainWindow.RefreshState();
            }
        }

        private void TriggerScreenshot()
        {
            if (_screenshotModule != null && _screenshotModule.IsEnabled)
            {
                _screenshotModule.CaptureRegion();
            }
        }

        private void ShowQuickPhrasesTab()
        {
            ShowMainWindow();
            if (_mainWindow != null)
            {
                _mainWindow.ShowQuickPhrasesTab();
            }
        }

        public void ExitApplication()
        {
            _isExiting = true;

            if (_screenshotModule != null)
            {
                _screenshotModule.Dispose();
                _screenshotModule = null;
            }

            if (_quickPasteController != null)
            {
                _quickPasteController.Dispose();
                _quickPasteController = null;
            }

            if (_clipboardMonitor != null)
            {
                _clipboardMonitor.Dispose();
                _clipboardMonitor = null;
            }

            if (_engine != null)
            {
                _engine.Dispose();
                _engine = null;
            }

            if (_trayService != null)
            {
                _trayService.Dispose();
                _trayService = null;
            }

            if (_singleInstanceMutex != null)
            {
                try
                {
                    _singleInstanceMutex.ReleaseMutex();
                }
                catch
                {
                    // Игнорируем
                }
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
            }

            Shutdown();
        }
    }
}
