using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace OzFw.Modular.Security;

public static class SecurityExtensions
{
    /// <summary>
    /// JWT doğrulama, <see cref="ICurrentUser"/> ve <see cref="HasPermissionAttribute"/> politikaları.
    /// Her topolojide (tek host ya da ayrı servisler) aynı JWT ayarıyla çalışır.
    /// </summary>
    public static IServiceCollection AddOzFwSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddOptions<OzFwSecurityOptions>().Bind(configuration.GetSection(OzFwSecurityOptions.Section));
        services.TryAddScoped<ICurrentUser, HttpCurrentUser>();
        services.TryAddScoped<IUserPermissionProvider, NoPermissions>();

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.Section))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((options, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                options.MapInboundClaims = true;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SecretKey)),
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
            });

        services.AddAuthorization(options => options.AddPolicy(ServiceIdentity.PolicyName,
            policy => policy.RequireAuthenticatedUser().RequireClaim(ServiceIdentity.ClaimType)));
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddScoped<IAuthorizationHandler, PermissionHandler>();

        return services;
    }
}
