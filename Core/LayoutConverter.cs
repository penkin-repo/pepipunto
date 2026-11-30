using System;
using System.Collections.Generic;
using System.Text;

namespace Pepipunto.Core
{
    public enum TextScript
    {
        Unknown,
        Russian,
        English
    }

    /// <summary>
    /// Конвертер раскладки символов EN <-> RU (QWERTY <-> ЙЦУКЕН).
    /// Поддерживает ручное и автоматическое преобразование регистра и знаков препинания.
    /// </summary>
    public static class LayoutConverter
    {
        private static readonly Dictionary<char, char> EnToRuMap = new Dictionary<char, char>();
        private static readonly Dictionary<char, char> RuToEnMap = new Dictionary<char, char>();

        static LayoutConverter()
        {
            // Строчные и заглавные символы основной раскладки QWERTY -> ЙЦУКЕН
            const string enChars =
                "`qwertyuiop[]asdfghjkl;'zxcvbnm,./" +
                "~QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>?" +
                "@#$^&";
            const string ruChars =
                "ёйцукенгшщзхъфывапролджэячсмитьбю." +
                "ЁЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ," +
                "\"№;:?";

            for (int i = 0; i < enChars.Length; i++)
            {
                char en = enChars[i];
                char ru = ruChars[i];

                if (!EnToRuMap.ContainsKey(en))
                    EnToRuMap[en] = ru;

                if (!RuToEnMap.ContainsKey(ru))
                    RuToEnMap[ru] = en;
            }
        }

        /// <summary>
        /// Переводит строку из английской раскладки в русскую.
        /// </summary>
        public static string ConvertEnToRu(string input)
        {
            if (string.IsNullOrEmpty(input))
                return input;

            StringBuilder sb = new StringBuilder(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                char ch = input[i];
                char mapped;
                sb.Append(EnToRuMap.TryGetValue(ch, out mapped) ? mapped : ch);
            }

            return sb.ToString();
        }

        /// <summary>
        /// Переводит строку из русской раскладки в английскую.
        /// </summary>
        public static string ConvertRuToEn(string input)
        {
            if (string.IsNullOrEmpty(input))
                return input;

            StringBuilder sb = new StringBuilder(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                char ch = input[i];
                char mapped;
                sb.Append(RuToEnMap.TryGetValue(ch, out mapped) ? mapped : ch);
            }

            return sb.ToString();
        }

        /// <summary>
        /// Автоматически определяет преобладающий алфавит и конвертирует строку в противоположную раскладку.
        /// </summary>
        public static string ToggleLayout(string input, out TextScript targetScript)
        {
            if (string.IsNullOrEmpty(input))
            {
                targetScript = TextScript.Unknown;
                return input;
            }

            TextScript detected = DetectDominantScript(input);
            if (detected == TextScript.English)
            {
                targetScript = TextScript.Russian;
                return ConvertEnToRu(input);
            }
            if (detected == TextScript.Russian)
            {
                targetScript = TextScript.English;
                return ConvertRuToEn(input);
            }

            // Если букв нет (например, только символы типа ".," или "[]"), пробуем EN -> RU
            targetScript = TextScript.Russian;
            return ConvertEnToRu(input);
        }

        public static TextScript DetectDominantScript(string text)
        {
            if (string.IsNullOrEmpty(text))
                return TextScript.Unknown;

            int latin = 0;
            int cyrillic = 0;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (IsLatinLetter(ch))
                    latin++;
                else if (IsCyrillicLetter(ch))
                    cyrillic++;
            }

            if (latin == 0 && cyrillic == 0)
                return TextScript.Unknown;

            return latin >= cyrillic ? TextScript.English : TextScript.Russian;
        }

        public static bool IsLatinLetter(char ch)
        {
            return (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z');
        }

        public static bool IsCyrillicLetter(char ch)
        {
            return (ch >= 'а' && ch <= 'я') ||
                   (ch >= 'А' && ch <= 'Я') ||
                   ch == 'ё' || ch == 'Ё';
        }
    }
}
