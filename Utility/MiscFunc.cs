using System.Text;
using System.Web;

namespace MetaPonder.SharpKit.Utility
{
    public static class MiscFunc
    {

        private static readonly Random _rng = new();

        // ─── String formats ───
        public static string ToYMD()
            => DateTime.Now.ToString("yyyyMMdd");

        public static string ToYMDHMS()
            => DateTime.Now.ToString("yyyyMMddHHmmss");


        /// <summary>Generate random string with chosen character sets.</summary>
        public static string Random(int length, bool digits = true, bool upper = true, bool lower = true)
        {
            var pool = new StringBuilder();
            if (digits) pool.Append("0123456789");
            if (upper) pool.Append("ABCDEFGHIJKLMNOPQRSTUVWXYZ");
            if (lower) pool.Append("abcdefghijklmnopqrstuvwxyz");

            var chars = pool.ToString();
            var sb = new StringBuilder(length);
            for (int i = 0; i < length; i++)
                sb.Append(chars[_rng.Next(chars.Length)]);
            return sb.ToString();
        }

        /// <summary>Random digits only.</summary>
        public static string RandomDigits(int length)
            => Random(length, digits: true, upper: false, lower: false);

        /// <summary>Random uppercase + digits.</summary>
        public static string RandomAlphaUpper(int length)
            => Random(length, digits: true, upper: true, lower: false);

        /// <summary>Random number in range.</summary>
        public static int RandomNumber(int min, int max)
            => _rng.Next(min, max);

        /// <summary>GUID without dashes.</summary>
        public static string Guid()
            => System.Guid.NewGuid().ToString("N");

        /// <summary>Double GUID (64 hex chars).</summary>
        public static string GuidDouble()
            => System.Guid.NewGuid().ToString("N") + System.Guid.NewGuid().ToString("N");


        // ═══════════════════════════════════════════════════════════
        //  STRING MANIPULATION
        // ═══════════════════════════════════════════════════════════

        /// <summary>Truncate with "..." suffix.</summary>
        public static string Truncate(string str, int maxLength)
            => str.Length <= maxLength ? str : str[..maxLength] + "...";

        /// <summary>Remove illegal URL/file characters.</summary>
        public static string RemoveIllegalChars(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;

            var illegal = new[] { ":", "/", "?", "#", "[", "]", "@", "*", ".", ",", "\"", "&", "'", "!", "$", "^" };
            foreach (var ch in illegal)
                text = text.Replace(ch, "");

            // Collapse multiple hyphens
            while (text.Contains("--"))
                text = text.Replace("--", "-");

            return HttpUtility.HtmlEncode(text).Replace("%", "");
        }

        /// <summary>Left substring.</summary>
        public static string Left(string value, int length)
            => value[..Math.Min(length, value.Length)];

        /// <summary>Right substring.</summary>
        public static string Right(string value, int length)
            => value[Math.Max(0, value.Length - length)..];

        /// <summary>Number digit to words: "123" → "One Two Three".</summary>
        public static string DigitsToWords(string digits)
        {
            string[] words = { "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine" };
            return string.Join(" ", digits.Select(c => char.IsDigit(c) ? words[c - '0'] : c.ToString()));
        }
    }
}
