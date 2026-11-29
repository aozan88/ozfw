using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OzFw.Modular.Web;

namespace OzFw.Modular.Security;

/// <summary>
/// Yalnızca geliştirme: kimlik modülü yokken host'u ve ön yüzü denemek için tüm izinleri veren sağlayıcı ve
/// <c>POST /api/dev/token</c> ucu. Development dışındaki ortamda <see cref="MapOzFwDevelopmentToken"/> hata verir.
/// </summary>
public static class DevelopmentIdentityExtensions
{
    public const string TokenPath = "/api/dev/token";

    /// <summary>Geliştirici kullanıcının sabit kimliği (denetim kolonlarında görünür).</summary>
    public static readonly Guid DeveloperId = Guid.Parse("00000000-0000-7000-8000-00000000de01");

    /// <summary>
    /// Her kullanıcıya tüm izinleri (<c>*</c>) verir. Son kaydedilen <see cref="IUserPermissionProvider"/> kazanır:
    /// modüllerden önce çağrılırsa izin sağlayıcısı kaydeden bir kimlik modülü bunun yerine geçer. Gerçek kimlik
    /// modülü bağlanınca kaldırın.
    /// </summary>
    public static IServiceCollection AddOzFwDevelopmentIdentity(this IServiceCollection services) =>
        services.AddScoped<IUserPermissionProvider, AllPermissionsProvider>();

    /// <summary>Geliştirici için JWT üreten anonim uç (yalnızca Development ortamında eşlenebilir).</summary>
    public static IEndpointRouteBuilder MapOzFwDevelopmentToken(this IEndpointRouteBuilder endpoints)
    {
        var environment = endpoints.ServiceProvider.GetRequiredService<IHostEnvironment>();
        if (!environment.IsDevelopment())
            throw new InvalidOperationException($"{TokenPath} yalnızca Development ortamında açılabilir (şu an: {environment.EnvironmentName}).");

        endpoints.MapPost(TokenPath, (IOptions<JwtOptions> options) =>
                Results.Ok(ApiResponse.Ok(new DevelopmentToken(CreateToken(options.Value, DeveloperId, "gelistirici", TimeSpan.FromHours(8))))))
            .AllowAnonymous()
            .ExcludeFromDescription();
        return endpoints;
    }

    /// <summary><see cref="JwtOptions"/> ile imzalı erişim belirteci (testler ve geliştirme için).</summary>
    public static string CreateToken(JwtOptions jwt, Guid userId, string userName, TimeSpan lifetime) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity([new Claim("sub", userId.ToString()), new Claim("unique_name", userName)]),
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Expires = DateTime.UtcNow.Add(lifetime),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SecretKey)), SecurityAlgorithms.HmacSha256),
        });

    private sealed class AllPermissionsProvider : IUserPermissionProvider
    {
        private static readonly IReadOnlySet<string> All = new HashSet<string> { Permissions.All };

        public Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(All);
    }
}

public sealed record DevelopmentToken(string AccessToken);
