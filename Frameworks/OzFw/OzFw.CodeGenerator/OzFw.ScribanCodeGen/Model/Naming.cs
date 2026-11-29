using System.Text;
using System.Text.RegularExpressions;

namespace OzFw.ScribanCodeGen.Model
{
    public static class Naming
    {
        private static readonly Regex IdentifierRegex = new(@"^[\p{L}_][\p{L}\p{Nd}_]*$", RegexOptions.Compiled);

        public static bool IsIdentifier(string? value) => !string.IsNullOrEmpty(value) && IdentifierRegex.IsMatch(value);

        /// <summary>
        /// PascalCase → snake_case. Türkçe karakterler korunur (Ş → ş); I/İ her zaman 'i' olur
        /// ki "TanimTipiId" → "tanim_tipi_id" (tr-TR'deki 'ı' dönüşümü yapılmaz).
        /// Kısaltmalar tek kelime sayılır: "HTMLSayfa" → "html_sayfa".
        /// </summary>
        public static string ToSnake(string value)
        {
            var sb = new StringBuilder(value.Length + 8);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c is '-' or ' ' or '.')
                {
                    AppendUnderscore(sb);
                    continue;
                }

                if (char.IsUpper(c))
                {
                    var prev = i > 0 ? value[i - 1] : '\0';
                    var next = i + 1 < value.Length ? value[i + 1] : '\0';
                    if (i > 0 && (char.IsLower(prev) || char.IsDigit(prev) || (char.IsUpper(prev) && char.IsLower(next))))
                        AppendUnderscore(sb);
                    sb.Append(Lower(c));
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString().Trim('_');
        }

        /// <summary>
        /// snake_case / UPPER_SNAKE / kebab-case → PascalCase. Zaten PascalCase olan değer korunur.
        /// </summary>
        public static string ToPascal(string value)
        {
            var parts = value.Split(new[] { '_', '-', ' ', '.' }, StringSplitOptions.RemoveEmptyEntries);
            var sb = new StringBuilder(value.Length);
            foreach (var part in parts)
            {
                var allUpper = part.All(ch => !char.IsLetter(ch) || char.IsUpper(ch));
                var allLower = part.All(ch => !char.IsLetter(ch) || char.IsLower(ch));
                var body = allUpper || allLower ? new string(part.Skip(1).Select(Lower).ToArray()) : part[1..];
                sb.Append(char.ToUpperInvariant(part[0])).Append(body);
            }
            return sb.ToString();
        }

        /// <summary>
        /// PascalCase → okunur etiket: "KdvOrani" → "Kdv orani", "StokKartiId" → "Stok karti" (Id soneki atılır).
        /// Türkçe karakterler addan çıkarılamaz; doğru etiket için modelde ui.labels / ui.title verilir.
        /// </summary>
        public static string Humanize(string value, bool dropId = false)
        {
            if (dropId && value.Length > 2 && value.EndsWith("Id", StringComparison.Ordinal))
                value = value[..^2];
            var words = ToSnake(value).Split('_', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
                return value;
            var text = string.Join(" ", words);
            return char.ToUpperInvariant(text[0]) + text[1..];
        }

        /// <summary>PascalCase → kebab-case (route parçası): "MalzemeFisi" → "malzeme-fisi".</summary>
        public static string ToKebab(string value) => ToSnake(value).Replace('_', '-');

        /// <summary>PascalCase → camelCase; C# anahtar kelimesiyse '@' öneki alır (parametre adı olarak kullanılır).</summary>
        public static string ToCamelIdentifier(string value)
        {
            if (string.IsNullOrEmpty(value))
                return value;
            var camel = char.ToLowerInvariant(value[0]) + value[1..];
            return CSharpKeywords.Contains(camel) ? "@" + camel : camel;
        }

        /// <summary>
        /// Türkçe ünlü uyumuyla çoğul: son ünlü kalın (a, ı, o, u) → "lar", ince (e, i, ö, ü) → "ler".
        /// "Birim" → "Birimler", "Marka" → "Markalar". Bileşik isimlerde dil bilgisi tam değildir; gerekirse dbSet verilir.
        /// </summary>
        public static string TurkishPlural(string value)
        {
            for (var i = value.Length - 1; i >= 0; i--)
            {
                var c = value[i];
                if ("aıouAIOU".Contains(c)) return value + "lar";
                if ("eiöüEİÖÜ".Contains(c)) return value + "ler";
            }
            return value + "ler";
        }

        private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue",
            "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally",
            "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
            "long", "namespace", "new", "null", "object", "operator", "out", "override", "params", "private", "protected",
            "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string",
            "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort",
            "using", "virtual", "void", "volatile", "while"
        };

        private static char Lower(char c) => c == 'İ' ? 'i' : char.ToLowerInvariant(c);

        private static void AppendUnderscore(StringBuilder sb)
        {
            if (sb.Length > 0 && sb[^1] != '_')
                sb.Append('_');
        }
    }
}
