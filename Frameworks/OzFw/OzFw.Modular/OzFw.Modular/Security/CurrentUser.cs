using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace OzFw.Modular.Security;

public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    string? UserName { get; }

    /// <summary>İstemcinin seçtiği aktif şube/birim (<see cref="OzFwSecurityOptions.BranchHeader"/> başlığı).</summary>
    Guid? BranchId { get; }
}

public sealed class OzFwSecurityOptions
{
    public const string Section = "Security";

    /// <summary>Aktif şube/birim kimliğini taşıyan istek başlığı.</summary>
    public string BranchHeader { get; set; } = "X-Branch-Id";
}

public sealed class JwtOptions
{
    public const string Section = "Jwt";

    [Required, MinLength(32)]
    public string SecretKey { get; set; } = string.Empty;

    public string Issuer { get; set; } = "OzFw";
    public string Audience { get; set; } = "OzFw-Client";
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;
}

internal sealed class HttpCurrentUser(IHttpContextAccessor accessor, IOptions<OzFwSecurityOptions> options) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId =>
        Guid.TryParse(Principal?.FindFirstValue(ClaimTypes.NameIdentifier) ?? Principal?.FindFirstValue("sub"), out var id) ? id : null;

    public string? UserName => Principal?.FindFirstValue(ClaimTypes.Name) ?? Principal?.FindFirstValue("unique_name");

    public Guid? BranchId =>
        accessor.HttpContext?.Request.Headers.TryGetValue(options.Value.BranchHeader, out var value) == true
        && Guid.TryParse(value.ToString(), out var branchId)
            ? branchId
            : null;
}
