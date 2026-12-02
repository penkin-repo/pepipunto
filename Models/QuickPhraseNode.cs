using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace Pepipunto.Models
{
    /// <summary>
    /// Узел дерева быстрых фраз: либо папка (IsFolder = true, Children), либо готовая фраза (Text).
    /// Единый класс без полиморфизма — XmlSerializer в .NET Framework не умеет сериализовать
    /// иерархию типов без XmlInclude, а плоская модель проще и надёжнее.
    /// </summary>
    [Serializable]
    public sealed class QuickPhraseNode
    {
        public string Title { get; set; }
        public string Text { get; set; }
        public bool IsFolder { get; set; }

        [XmlArray("Children")]
        [XmlArrayItem("Node")]
        public List<QuickPhraseNode> Children { get; set; }

        public QuickPhraseNode()
        {
            Title = string.Empty;
            Text = string.Empty;
            // Пустой список создаётся всегда: XmlSerializer при десериализации дописывает
            // элементы в уже существующую коллекцию, поэтому она не должна быть null.
            Children = new List<QuickPhraseNode>();
        }

        public static QuickPhraseNode CreateFolder(string title)
        {
            QuickPhraseNode node = new QuickPhraseNode();
            node.IsFolder = true;
            node.Title = title ?? string.Empty;
            return node;
        }

        public static QuickPhraseNode CreatePhrase(string title, string text)
        {
            QuickPhraseNode node = new QuickPhraseNode();
            node.IsFolder = false;
            node.Title = title ?? string.Empty;
            node.Text = text ?? string.Empty;
            return node;
        }
    }

    /// <summary>
    /// Корневой документ файла быстрых фраз (%AppData%\Pepipunto\phrases.xml).
    /// </summary>
    [Serializable]
    [XmlRoot("QuickPhrases")]
    public sealed class QuickPhraseDocument
    {
        [XmlArray("Items")]
        [XmlArrayItem("Node")]
        public List<QuickPhraseNode> Items { get; set; }

        public QuickPhraseDocument()
        {
            Items = new List<QuickPhraseNode>();
        }
    }
}
