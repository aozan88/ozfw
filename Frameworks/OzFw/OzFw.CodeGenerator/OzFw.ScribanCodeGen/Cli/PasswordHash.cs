using System.Buffers.Binary;
using System.Security.Cryptography;

namespace OzFw.ScribanCodeGen.Cli
{
    /// <summary>
    /// <c>ozfw parola-ozeti &lt;parola&gt;</c>: ASP.NET Core Identity PasswordHasher (v3) biçiminde özet; OzFw.Modular'ın
    /// yapılandırma kimliği (<c>Kimlik:Kullanicilar:ParolaOzeti</c>) doğrular. Biçim: 0x01 | PRF (HMACSHA512) |
    /// yineleme | tuz uzunluğu | tuz | 32 baytlık anahtar.
    /// </summary>
    public static class PasswordHash
    {
        private const int Iterations = 100_000;
        private const int SaltSize = 16;
        private const int KeySize = 32;
        private const uint HmacSha512 = 2;

        public static string Create(string password)
        {
            var salt = RandomNumberGenerator.GetBytes(SaltSize);
            var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA512, KeySize);
            var output = new byte[13 + SaltSize + KeySize];
            output[0] = 0x01;
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(1), HmacSha512);
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(5), Iterations);
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(9), SaltSize);
            salt.CopyTo(output, 13);
            key.CopyTo(output, 13 + SaltSize);
            return Convert.ToBase64String(output);
        }

        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            if (args.Length != 1 || string.IsNullOrEmpty(args[0]) || args[0].StartsWith("--", StringComparison.Ordinal))
            {
                error.WriteLine("Kullanım: ozfw parola-ozeti <parola>   (çıktı: Kimlik:Kullanicilar:ParolaOzeti değeri)");
                return CodeGenCli.UsageError;
            }
            output.WriteLine(Create(args[0]));
            return CodeGenCli.Ok;
        }
    }
}
