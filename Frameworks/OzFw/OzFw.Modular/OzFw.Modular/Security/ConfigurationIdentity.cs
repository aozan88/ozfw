using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OzFw.Modular.Web;

namespace OzFw.Modular.Security;

/// <summary>Yapılandırmadaki bir kullanıcı (<c>Kimlik:Kullanicilar</c>).</summary>
public sealed class ConfiguredUser
{
    public string KullaniciAdi { get; set; } = "";

    /// <summary>ASP.NET Core Identity parola özeti (<c>ozfw parola-ozeti &lt;parola&gt;</c> üretir). Düz parola yazılmaz.</summary>
    public string ParolaOzeti { get; set; } = "";

    /// <summary>İzin kodları ("stok.tanim.okuma" ...); "*" hepsi.</summary>
    public List<string> Izinler { get; set; } = [];
}

public sealed class ConfigurationIdentityOptions
{
    public const string Section = "Kimlik";

    public List<ConfiguredUser> Kullanicilar { get; set; } = [];
}

public sealed record LoginRequest(string KullaniciAdi, string Parola);

public sealed record LoginResult(string AccessToken, string KullaniciAdi, IReadOnlyList<string> Izinler);

/// <summary>
/// Yapılandırmadan okunan kullanıcılarla basit kimlik: <c>POST /api/auth/giris</c> JWT üretir, izinler yapılandırmadan
/// gelir. Kimlik modülü olmayan küçük kurulumlar ve demolar için; gerçek bir kimlik modülü bağlanınca kaldırılır.
/// </summary>
public static class ConfigurationIdentityExtensions
{
    public const string LoginPath = "/api/auth/giris";

    private static readonly PasswordHasher<ConfiguredUser> Hasher = new();

    /// <summary>Parola özeti (yapılandırmaya yazılır).</summary>
    public static string HashPassword(string password) => Hasher.HashPassword(new ConfiguredUser(), password);

    /// <summary>Kullanıcı adından kararlı kimlik (denetim kolonlarında görünür).</summary>
    public static Guid UserId(string userName)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("ozfw:" + userName.Trim().ToLowerInvariant()));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);   // sürüm 5 biçimi
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }

    public static IServiceCollection AddOzFwConfigurationIdentity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ConfigurationIdentityOptions>().Bind(configuration.GetSection(ConfigurationIdentityOptions.Section));
        services.AddScoped<IUserPermissionProvider, ConfiguredPermissions>();
        return services;
    }

    public static IEndpointRouteBuilder MapOzFwLogin(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(LoginPath, (LoginRequest istek, IOptionsSnapshot<ConfigurationIdentityOptions> kimlik, IOptions<JwtOptions> jwt) =>
            {
                var kullanici = kimlik.Value.Kullanicilar.FirstOrDefault(k =>
                    string.Equals(k.KullaniciAdi, istek.KullaniciAdi?.Trim(), StringComparison.OrdinalIgnoreCase));
                if (kullanici is null || string.IsNullOrEmpty(kullanici.ParolaOzeti) || string.IsNullOrEmpty(istek.Parola)
                    || Hasher.VerifyHashedPassword(kullanici, kullanici.ParolaOzeti, istek.Parola) == PasswordVerificationResult.Failed)
                {
                    return Results.Json(ApiResponse.Fail("Kullanıcı adı ya da parola hatalı."), statusCode: StatusCodes.Status401Unauthorized);
                }

                var token = DevelopmentIdentityExtensions.CreateToken(jwt.Value, UserId(kullanici.KullaniciAdi), kullanici.KullaniciAdi,
                    TimeSpan.FromMinutes(jwt.Value.AccessTokenMinutes));
                return Results.Ok(ApiResponse.Ok(new LoginResult(token, kullanici.KullaniciAdi, kullanici.Izinler)));
            })
            .AllowAnonymous()
            .ExcludeFromDescription();
        return endpoints;
    }

    private sealed class ConfiguredPermissions(IOptionsSnapshot<ConfigurationIdentityOptions> options) : IUserPermissionProvider
    {
        public Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken)
        {
            var user = options.Value.Kullanicilar.FirstOrDefault(k => UserId(k.KullaniciAdi) == userId);
            return Task.FromResult<IReadOnlySet<string>>(user?.Izinler.ToHashSet(StringComparer.Ordinal) ?? []);
        }
    }
}
