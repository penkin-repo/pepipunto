using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace Pepipunto.Models
{
    /// <summary>
    /// Одна запись истории буфера обмена.
    /// </summary>
    [Serializable]
    public sealed class ClipboardEntry
    {
        public string Text { get; set; }
        public DateTime Timestamp { get; set; }

        public ClipboardEntry()
        {
            Text = string.Empty;
            Timestamp = DateTime.Now;
        }

        public ClipboardEntry(string text, DateTime timestamp)
        {
            Text = text ?? string.Empty;
            Timestamp = timestamp;
        }

        /// <summary>
        /// Короткая подпись для списка: первая строка, обрезанная по длине.
        /// </summary>
        public string Preview
        {
            get
            {
                string text = Text ?? string.Empty;
                int lineEnd = text.IndexOfAny(new[] { '\r', '\n' });
                if (lineEnd >= 0)
                    text = text.Substring(0, lineEnd);

                text = text.Trim();
                if (text.Length > 70)
                    text = text.Substring(0, 70) + "…";

                return string.IsNullOrEmpty(text) ? "(пустая строка)" : text;
            }
        }
    }

    /// <summary>
    /// Корневой документ истории буфера обмена (%AppData%\Pepipunto\clipboard-history.xml).
    /// </summary>
    [Serializable]
    [XmlRoot("ClipboardHistory")]
    public sealed class ClipboardHistoryDocument
    {
        [XmlArray("Entries")]
        [XmlArrayItem("Entry")]
        public List<ClipboardEntry> Entries { get; set; }

        public ClipboardHistoryDocument()
        {
            Entries = new List<ClipboardEntry>();
        }
    }
}
