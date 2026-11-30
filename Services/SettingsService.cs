using System;
using System.IO;
using System.Xml.Serialization;
using Pepipunto.Models;

namespace Pepipunto.Services
{
    /// <summary>
    /// Сохранение и загрузка настроек и исключений в XML без сторонних библиотек (%AppData%\Pepipunto\settings.xml).
    /// </summary>
    public sealed class SettingsService
    {
        private readonly string _settingsFilePath;

        public string SettingsFilePath
        {
            get { return _settingsFilePath; }
        }

        public SettingsService()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string folder = Path.Combine(appData, "Pepipunto");
            _settingsFilePath = Path.Combine(folder, "settings.xml");
        }

        public AppSettings Load()
        {
            try
            {
                if (!File.Exists(_settingsFilePath))
                    return new AppSettings();

                XmlSerializer serializer = new XmlSerializer(typeof(AppSettings));
                using (FileStream fs = File.OpenRead(_settingsFilePath))
                {
                    AppSettings loaded = serializer.Deserialize(fs) as AppSettings;
                    if (loaded == null)
                        return new AppSettings();

                    if (loaded.WordExceptions == null)
                        loaded.WordExceptions = new System.Collections.Generic.List<string>();
                    if (loaded.ExcludedProcesses == null)
                        loaded.ExcludedProcesses = new System.Collections.Generic.List<string>();

                    return loaded;
                }
            }
            catch
            {
                return new AppSettings();
            }
        }

        public void Save(AppSettings settings)
        {
            if (settings == null)
                return;

            string dir = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            XmlSerializer serializer = new XmlSerializer(typeof(AppSettings));
            using (FileStream fs = File.Create(_settingsFilePath))
            {
                serializer.Serialize(fs, settings);
            }
        }
    }
}
