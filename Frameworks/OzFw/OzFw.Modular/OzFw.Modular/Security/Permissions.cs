using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace OzFw.Modular.Security;

/// <summary>Uç için gerekli izni belirtir: <c>[HasPermission("stok.fis.onay")]</c>.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class HasPermissionAttribute(string permission) : AuthorizeAttribute(PolicyPrefix + permission)
{
    public const string PolicyPrefix = "perm:";

    public string Permission { get; } = permission;
}

/// <summary>Kullanıcının izinlerini çözer. Kimlik modülü uygular (önbellekli). Varsayılan: hiç izin yok.</summary>
public interface IUserPermissionProvider
{
    Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken);
}

internal sealed class NoPermissions : IUserPermissionProvider
{
    private static readonly IReadOnlySet<string> Empty = new HashSet<string>();

    public Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(Empty);
}

internal sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

/// <summary>"perm:&lt;kod&gt;" adlı politikaları talep üzerine üretir; diğer politikalar varsayılan sağlayıcıya gider.</summary>
internal sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(HasPermissionAttribute.PolicyPrefix, StringComparison.Ordinal))
        {
            return await base.GetPolicyAsync(policyName);
        }

        var permission = policyName[HasPermissionAttribute.PolicyPrefix.Length..];
        return new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(permission))
            .Build();
    }
}

internal sealed class PermissionHandler(IUserPermissionProvider provider, ICurrentUser currentUser)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        // Servisler arası çağrı (ortak anahtarla imzalı servis token'ı): servisler birbirine güvenir
        if (context.User.HasClaim(c => c.Type == ServiceIdentity.ClaimType))
        {
            context.Succeed(requirement);
            return;
        }

        if (currentUser.UserId is not { } userId)
        {
            return;
        }

        var permissions = await provider.GetPermissionsAsync(userId, CancellationToken.None);
        if (permissions.Contains(Modular.Permissions.All) || permissions.Contains(requirement.Permission))
        {
            context.Succeed(requirement);
        }
    }
}
