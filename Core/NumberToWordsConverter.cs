using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Pepipunto.Core
{
    /// <summary>
    /// Преобразование чисел в прописной русский текст (аналог функции Punto Switcher).
    /// Например: 199 -> "Сто девяносто девять", 2026 -> "Две тысячи двадцать шесть".
    /// Поддерживает целые числа (включая отрицательные) до триллионов и дробную часть.
    /// </summary>
    public static class NumberToWordsConverter
    {
        private static readonly string[] UnitsMale =
        {
            "", "один", "два", "три", "четыре", "пять", "шесть", "семь", "восемь", "девять"
        };

        private static readonly string[] UnitsFemale =
        {
            "", "одна", "две", "три", "четыре", "пять", "шесть", "семь", "восемь", "девять"
        };

        private static readonly string[] Teens =
        {
            "десять", "одиннадцать", "двенадцать", "тринадцать", "четырнадцать",
            "пятнадцать", "шестнадцать", "семнадцать", "восемнадцать", "девятнадцать"
        };

        private static readonly string[] Tens =
        {
            "", "", "двадцать", "тридцать", "сорок", "пятьдесят",
            "шестьдесят", "семьдесят", "восемьдесят", "девяносто"
        };

        private static readonly string[] Hundreds =
        {
            "", "сто", "двести", "триста", "четыреста", "пятьсот",
            "шестьсот", "семьсот", "восемьсот", "девятьсот"
        };

        private sealed class ScaleInfo
        {
            public readonly string One;
            public readonly string TwoToFour;
            public readonly string FiveAndMore;
            public readonly bool IsFemale;

            public ScaleInfo(string one, string twoToFour, string fiveAndMore, bool isFemale)
            {
                One = one;
                TwoToFour = twoToFour;
                FiveAndMore = fiveAndMore;
                IsFemale = isFemale;
            }
        }

        private static readonly ScaleInfo[] Scales =
        {
            new ScaleInfo("", "", "", false),
            new ScaleInfo("тысяча", "тысячи", "тысяч", true),
            new ScaleInfo("миллион", "миллиона", "миллионов", false),
            new ScaleInfo("миллиард", "миллиарда", "миллиардов", false),
            new ScaleInfo("триллион", "триллиона", "триллионов", false)
        };

        /// <summary>
        /// Пытается распознать число из строки (поддерживаются пробелы-разделители, точка или запятая)
        /// и вернуть его прописную запись на русском языке.
        /// </summary>
        public static bool TryConvert(string input, out string words, bool capitalizeFirst = true)
        {
            words = null;
            if (string.IsNullOrWhiteSpace(input))
                return false;

            string cleaned = input.Trim().Replace(" ", "").Replace("\u00A0", "");
            if (cleaned.Length == 0)
                return false;

            bool isNegative = false;
            if (cleaned[0] == '-' || cleaned[0] == '−')
            {
                isNegative = true;
                cleaned = cleaned.Substring(1);
            }
            else if (cleaned[0] == '+')
            {
                cleaned = cleaned.Substring(1);
            }

            if (cleaned.Length == 0)
                return false;

            // Проверяем, целое это число или дробное
            int sepIndex = cleaned.IndexOfAny(new[] { ',', '.' });
            if (sepIndex < 0)
            {
                long intValue;
                if (!long.TryParse(cleaned, NumberStyles.None, CultureInfo.InvariantCulture, out intValue))
                    return false;

                if (intValue > 999999999999999L)
                    return false;

                string result = ConvertLong(intValue, false);
                if (isNegative && intValue != 0)
                    result = "минус " + result;

                words = capitalizeFirst ? Capitalize(result) : result;
                return true;
            }
            else
            {
                // Убеждаемся, что разделитель только один
                if (cleaned.IndexOfAny(new[] { ',', '.' }, sepIndex + 1) >= 0)
                    return false;

                string intPartStr = cleaned.Substring(0, sepIndex);
                string fracPartStr = cleaned.Substring(sepIndex + 1);

                if (intPartStr.Length == 0 || fracPartStr.Length == 0 || fracPartStr.Length > 4)
                    return false;

                long intPart;
                long fracPart;
                if (!long.TryParse(intPartStr, NumberStyles.None, CultureInfo.InvariantCulture, out intPart) ||
                    !long.TryParse(fracPartStr, NumberStyles.None, CultureInfo.InvariantCulture, out fracPart))
                {
                    return false;
                }

                if (intPart > 999999999999999L)
                    return false;

                string intWords = ConvertLong(intPart, true);
                string wholeLabel = ChooseForm(intPart, "целая", "целых", "целых");

                string fracWords = ConvertLong(fracPart, true);
                string fracLabel = GetFractionLabel(fracPart, fracPartStr.Length);

                StringBuilder sb = new StringBuilder();
                if (isNegative && (intPart != 0 || fracPart != 0))
                    sb.Append("минус ");

                sb.Append(intWords).Append(' ').Append(wholeLabel).Append(' ')
                  .Append(fracWords).Append(' ').Append(fracLabel);

                string result = sb.ToString();
                words = capitalizeFirst ? Capitalize(result) : result;
                return true;
            }
        }

        /// <summary>
        /// Преобразует целое число в прописной русский текст.
        /// </summary>
        public static string Convert(long number, bool capitalizeFirst = true)
        {
            bool negative = number < 0;
            long absVal = negative ? Math.Abs(number) : number;

            string text = ConvertLong(absVal, false);
            if (negative)
                text = "минус " + text;

            return capitalizeFirst ? Capitalize(text) : text;
        }

        private static string ConvertLong(long value, bool femaleUnits)
        {
            if (value == 0)
                return "ноль";

            List<string> parts = new List<string>();
            int scaleIndex = 0;

            while (value > 0 && scaleIndex < Scales.Length)
            {
                int triplet = (int)(value % 1000);
                value /= 1000;

                if (triplet > 0)
                {
                    ScaleInfo scale = Scales[scaleIndex];
                    bool useFemale = scaleIndex == 0 ? femaleUnits : scale.IsFemale;
                    string tripletWords = ConvertTriplet(triplet, useFemale);

                    if (!string.IsNullOrEmpty(scale.One))
                    {
                        string scaleWord = ChooseForm(triplet, scale.One, scale.TwoToFour, scale.FiveAndMore);
                        parts.Insert(0, tripletWords + " " + scaleWord);
                    }
                    else
                    {
                        parts.Insert(0, tripletWords);
                    }
                }

                scaleIndex++;
            }

            return string.Join(" ", parts.ToArray());
        }

        private static string ConvertTriplet(int number, bool female)
        {
            List<string> words = new List<string>(3);

            int h = number / 100;
            int rem = number % 100;
            int t = rem / 10;
            int u = rem % 10;

            if (h > 0)
                words.Add(Hundreds[h]);

            if (rem >= 10 && rem <= 19)
            {
                words.Add(Teens[rem - 10]);
            }
            else
            {
                if (t >= 2)
                    words.Add(Tens[t]);

                if (u > 0)
                    words.Add(female ? UnitsFemale[u] : UnitsMale[u]);
            }

            return string.Join(" ", words.ToArray());
        }

        private static string GetFractionLabel(long fracValue, int digits)
        {
            switch (digits)
            {
                case 1:
                    return ChooseForm(fracValue, "десятая", "десятых", "десятых");
                case 2:
                    return ChooseForm(fracValue, "сотая", "сотых", "сотых");
                case 3:
                    return ChooseForm(fracValue, "тысячная", "тысячных", "тысячных");
                case 4:
                    return ChooseForm(fracValue, "десятитысячная", "десятитысячных", "десятитысячных");
                default:
                    return "дробных";
            }
        }

        private static string ChooseForm(long number, string one, string twoToFour, string fiveAndMore)
        {
            long n100 = Math.Abs(number) % 100;
            long n10 = n100 % 10;

            if (n100 >= 11 && n100 <= 19)
                return fiveAndMore;

            if (n10 == 1)
                return one;

            if (n10 >= 2 && n10 <= 4)
                return twoToFour;

            return fiveAndMore;
        }

        private static string Capitalize(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            return char.ToUpper(text[0], new CultureInfo("ru-RU")) + text.Substring(1);
        }
    }
}
