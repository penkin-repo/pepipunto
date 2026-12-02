using System;
using System.Collections.Generic;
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
        private readonly object _sync = new object();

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
            lock (_sync)
            {
                try
                {
                    if (!File.Exists(_settingsFilePath))
                        return AppSettings.CreateDefault();

                    XmlSerializer serializer = new XmlSerializer(typeof(AppSettings));
                    using (FileStream fs = File.OpenRead(_settingsFilePath))
                    {
                        AppSettings loaded = serializer.Deserialize(fs) as AppSettings;
                        if (loaded == null)
                            return AppSettings.CreateDefault();

                        loaded.WordExceptions = NormalizeList(loaded.WordExceptions);
                        loaded.ExcludedProcesses = NormalizeList(loaded.ExcludedProcesses);

                        return loaded;
                    }
                }
                catch
                {
                    return AppSettings.CreateDefault();
                }
            }
        }

        public void Save(AppSettings settings)
        {
            if (settings == null)
                return;

            lock (_sync)
            {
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

        /// <summary>
        /// Убирает пустые и повторяющиеся элементы (без учёта регистра), сохраняя порядок.
        /// Дубликаты могли накопиться в файле из-за прежней ошибки слияния значений по умолчанию.
        /// </summary>
        private static List<string> NormalizeList(List<string> source)
        {
            if (source == null)
                return new List<string>();

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> result = new List<string>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                string item = source[i];
                if (string.IsNullOrWhiteSpace(item))
                    continue;

                item = item.Trim();
                if (seen.Add(item))
                    result.Add(item);
            }

            return result;
        }
    }
}