using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace OzFw.Modular.Security;

/// <summary>
/// Servisler arası çağrı kimliği (mikroservis topolojisi): Contracts HTTP istemcileri kullanıcının token'ını aktarır;
/// kullanıcı yoksa (olay işleyicisi, arka plan işi) ortak JWT anahtarıyla imzalı kısa ömürlü bir servis token'ı kullanır.
/// Servis token'ı <see cref="ClaimType"/> taşır ve izin denetiminden geçer (servisler birbirine güvenir).
/// </summary>
public static class ServiceIdentity
{
    public const string ClaimType = "ozfw_servis";

    public static string CreateToken(JwtOptions jwt, string serviceName, TimeSpan lifetime) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", ServiceUserId(serviceName).ToString()),
                new Claim("unique_name", "servis:" + serviceName),
                new Claim(ClaimType, serviceName),
            ]),
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Expires = DateTime.UtcNow.Add(lifetime),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SecretKey)), SecurityAlgorithms.HmacSha256),
        });

    /// <summary>Servisin kararlı kullanıcı kimliği (denetim kolonlarında görünür).</summary>
    public static Guid ServiceUserId(string serviceName) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes("ozfw-servis:" + serviceName)).AsSpan(0, 16));
}

/// <summary>
/// Contracts HTTP istemcilerinin işleyicisi: gelen isteğin Authorization başlığını aktarır, yoksa servis token'ı ekler.
/// </summary>
public sealed class ServiceAuthenticationHandler(IHttpContextAccessor accessor, IOptions<JwtOptions> jwt, IHostEnvironment environment) : DelegatingHandler
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private string? _token;
    private DateTime _expires;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization is null)
        {
            var incoming = accessor.HttpContext?.Request.Headers.Authorization.ToString();
            request.Headers.Authorization = !string.IsNullOrEmpty(incoming) && AuthenticationHeaderValue.TryParse(incoming, out var header)
                ? header
                : new AuthenticationHeaderValue("Bearer", ServiceToken());
        }
        return base.SendAsync(request, cancellationToken);
    }

    private string ServiceToken()
    {
        if (_token is null || DateTime.UtcNow > _expires)
        {
            _token = ServiceIdentity.CreateToken(jwt.Value, environment.ApplicationName, Lifetime);
            _expires = DateTime.UtcNow.Add(Lifetime - TimeSpan.FromMinutes(1));
        }
        return _token;
    }
}
