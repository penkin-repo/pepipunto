using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace Pepipunto.Models
{
    [Serializable]
    [XmlRoot("PepipuntoSettings")]
    public sealed class AppSettings
    {
        public bool AutoSwitchEnabled { get; set; }
        public bool AutoStartAdminEnabled { get; set; }
        public bool StartMinimizedToTray { get; set; }
        public bool NumberToWordsCapitalizeFirst { get; set; }

        [XmlArray("WordExceptions")]
        [XmlArrayItem("Word")]
        public List<string> WordExceptions { get; set; }

        [XmlArray("ExcludedProcesses")]
        [XmlArrayItem("Process")]
        public List<string> ExcludedProcesses { get; set; }

        public AppSettings()
        {
            AutoSwitchEnabled = true;
            AutoStartAdminEnabled = false;
            StartMinimizedToTray = true;
            NumberToWordsCapitalizeFirst = true;

            // Списки должны быть пустыми: XmlSerializer не заменяет коллекцию, а дописывает
            // элементы из файла в уже созданный список. Если заполнить списки здесь значениями
            // по умолчанию, они будут добавляться к считанным из файла при каждом запуске.
            WordExceptions = new List<string>();
            ExcludedProcesses = new List<string>();
        }

        /// <summary>
        /// Настройки для первого запуска (файла ещё нет) или при его повреждении.
        /// </summary>
        public static AppSettings CreateDefault()
        {
            AppSettings settings = new AppSettings();
            settings.WordExceptions.AddRange(DefaultWordExceptions);
            settings.ExcludedProcesses.AddRange(DefaultExcludedProcesses);
            return settings;
        }

        private static readonly string[] DefaultWordExceptions =
        {
            "git", "cmd", "powershell", "pwsh", "dotnet", "msbuild", "npm", "npx",
            "http", "https", "localhost", "json", "xml", "xaml", "wpf", "csharp",
            "TODO", "FIXME", "GUID", "UUID", "API", "SQL", "SSH", "RDP", "VPN"
        };

        private static readonly string[] DefaultExcludedProcesses =
        {
            "KeePass", "KeePassXC", "1Password", "Bitwarden"
        };
    }
}