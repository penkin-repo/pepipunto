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
            WordExceptions = new List<string>
            {
                "git", "cmd", "powershell", "pwsh", "dotnet", "msbuild", "npm", "npx",
                "http", "https", "localhost", "json", "xml", "xaml", "wpf", "csharp",
                "TODO", "FIXME", "GUID", "UUID", "API", "SQL", "SSH", "RDP", "VPN"
            };
            ExcludedProcesses = new List<string>
            {
                "KeePass", "KeePassXC", "1Password", "Bitwarden"
            };
        }
    }
}
