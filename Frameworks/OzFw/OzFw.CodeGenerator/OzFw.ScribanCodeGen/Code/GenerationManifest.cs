using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OzFw.ScribanCodeGen.Code
{
    /// <summary>
    /// <c>&lt;root&gt;/.ozfw/manifest.json</c>: üreticinin son yazdığı her dosyanın içerik özeti (modül başına).
    /// Bir üretim dosyası son üretimden sonra elle değiştirildiyse özet tutmaz; üretici o dosyanın üzerine yazmaz ve
    /// <c>--check</c> bunu sapma olarak bildirir. Manifest'te kaydı olmayan dosyalarda auto-generated başlığına bakılır.
    /// </summary>
    public sealed class GenerationManifest
    {
        public const string RelativePath = ".ozfw/manifest.json";

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public int Version { get; set; } = 1;

        /// <summary>"USBS.Stok" → (dosya yolu → sha256).</summary>
        public SortedDictionary<string, SortedDictionary<string, string>> Modules { get; set; } = new(StringComparer.Ordinal);

        public static string Key(string namespaceRoot, string module) => $"{namespaceRoot}.{module}";

        /// <summary>Satır sonundan bağımsız özet (git autocrlf CRLF'e çevirebilir).</summary>
        public static string Hash(string content) =>
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content.Replace("\r\n", "\n"))));

        public static GenerationManifest Load(string root)
        {
            var path = Path.Combine(root, RelativePath);
            if (!File.Exists(path))
                return new GenerationManifest();
            try
            {
                return JsonSerializer.Deserialize<GenerationManifest>(File.ReadAllText(path), Options) ?? new GenerationManifest();
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"{RelativePath} okunamadı: {ex.Message}");
            }
        }

        public void Save(string root)
        {
            var path = Path.Combine(root, RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, Options).Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
        }

        public SortedDictionary<string, string> For(string key)
        {
            if (!Modules.TryGetValue(key, out var files))
                Modules[key] = files = new SortedDictionary<string, string>(StringComparer.Ordinal);
            return files;
        }
    }
}
