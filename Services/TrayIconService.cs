using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Pepipunto.Services
{
    /// <summary>
    /// Иконка в системном трее (System.Windows.Forms.NotifyIcon, встроен в .NET Framework 4.8).
    /// Поддерживает переключение автопереключения, открытие окна, будущий скриншотер и выход.
    /// </summary>
    public sealed class TrayIconService : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly ToolStripMenuItem _autoSwitchItem;
        private readonly ToolStripMenuItem _screenshotItem;
        private readonly Icon _activeIcon;
        private readonly Icon _pausedIcon;
        private bool _disposed;

        public event EventHandler OpenSettingsRequested;
        public event EventHandler ToggleAutoSwitchRequested;
        public event EventHandler ScreenshotRequested;
        public event EventHandler QuickPhrasesRequested;
        public event EventHandler ExitRequested;

        public TrayIconService()
        {
            // Активную иконку берём из ресурсов приложения (та же, что у exe и окна),
            // а на случай ошибки откатываемся к программной отрисовке.
            _activeIcon = LoadAppIcon() ?? CreateBadgeIcon("P", Color.FromArgb(30, 136, 229));
            _pausedIcon = CreateBadgeIcon("P", Color.FromArgb(120, 120, 120));

            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem openItem = new ToolStripMenuItem("Открыть Pepipunto");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += (s, e) => Raise(OpenSettingsRequested);

            _autoSwitchItem = new ToolStripMenuItem("Автопереключение EN ↔ RU");
            _autoSwitchItem.CheckOnClick = false;
            _autoSwitchItem.Checked = true;
            _autoSwitchItem.Click += (s, e) => Raise(ToggleAutoSwitchRequested);

            _screenshotItem = new ToolStripMenuItem("Скриншот (скоро)");
            _screenshotItem.Enabled = false;
            _screenshotItem.Click += (s, e) => Raise(ScreenshotRequested);

            ToolStripMenuItem quickPhrasesItem = new ToolStripMenuItem("Настройка быстрых фраз");
            quickPhrasesItem.Click += (s, e) => Raise(QuickPhrasesRequested);

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Выход");
            exitItem.Click += (s, e) => Raise(ExitRequested);

            menu.Items.Add(openItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_autoSwitchItem);
            menu.Items.Add(quickPhrasesItem);
            menu.Items.Add(_screenshotItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            _notifyIcon = new NotifyIcon
            {
                Icon = _activeIcon,
                Text = "Pepipunto — Активен",
                ContextMenuStrip = menu,
                Visible = true
            };

            _notifyIcon.DoubleClick += (s, e) => Raise(OpenSettingsRequested);
        }

        public void UpdateStatus(bool autoSwitchEnabled, bool isAdmin)
        {
            _autoSwitchItem.Checked = autoSwitchEnabled;
            _notifyIcon.Icon = autoSwitchEnabled ? _activeIcon : _pausedIcon;

            string status = autoSwitchEnabled ? "Активен" : "Пауза";
            string adminSuffix = isAdmin ? " [Админ]" : "";
            _notifyIcon.Text = "Pepipunto — " + status + adminSuffix;
        }

        public void SetScreenshotModuleAvailable(bool available)
        {
            _screenshotItem.Enabled = available;
            _screenshotItem.Text = available ? "Сделать скриншот" : "Скриншот (модуль не подключён)";
        }

        public void ShowBalloon(string title, string message)
        {
            _notifyIcon.BalloonTipTitle = title;
            _notifyIcon.BalloonTipText = message;
            _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
            _notifyIcon.ShowBalloonTip(2000);
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null)
                handler(this, EventArgs.Empty);
        }

        private static Icon LoadAppIcon()
        {
            try
            {
                System.Reflection.Assembly entry = System.Reflection.Assembly.GetEntryAssembly();
                string exePath = entry != null ? entry.Location : null;
                if (!string.IsNullOrEmpty(exePath))
                {
                    Icon extracted = Icon.ExtractAssociatedIcon(exePath);
                    if (extracted != null)
                        return extracted;
                }
            }
            catch
            {
                // Если не удалось извлечь иконку из exe — откатимся к программной отрисовке
            }

            return null;
        }

        private static Icon CreateBadgeIcon(string letter, Color background)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (SolidBrush bgBrush = new SolidBrush(background))
                {
                    g.FillEllipse(bgBrush, 1, 1, 29, 29);
                }

                using (Pen borderPen = new Pen(Color.White, 1.5f))
                {
                    g.DrawEllipse(borderPen, 1.5f, 1.5f, 28, 28);
                }

                using (Font font = new Font("Segoe UI", 16f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush textBrush = new SolidBrush(Color.White))
                {
                    StringFormat sf = new StringFormat
                    {
                        Alignment = StringAlignment.Center,
                        LineAlignment = StringAlignment.Center
                    };
                    g.DrawString(letter, font, textBrush, new RectangleF(0, 1, 32, 31), sf);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public void Dispose()
        {
            if (_disposed)
                return;

            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _activeIcon.Dispose();
            _pausedIcon.Dispose();
            _disposed = true;
        }
    }
}
