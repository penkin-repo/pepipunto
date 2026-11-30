using System;

namespace Pepipunto.Modules
{
    /// <summary>
    /// Точка расширения для будущего модуля скриншотера.
    /// Позволяет подключить захват экрана/области, не изменяя ядро перехвата клавиатуры.
    /// </summary>
    public interface IScreenshotModule : IDisposable
    {
        string Name { get; }
        bool IsEnabled { get; set; }

        /// <summary>
        /// Запускает захват области экрана.
        /// </summary>
        void CaptureRegion();

        /// <summary>
        /// Запускает захват всего экрана.
        /// </summary>
        void CaptureFullScreen();
    }
}
