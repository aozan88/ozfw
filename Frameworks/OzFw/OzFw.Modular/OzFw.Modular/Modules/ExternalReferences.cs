using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace OzFw.Modular.Modules;

/// <summary>
/// Başka bir modüldeki varlığın var olup olmadığını söyler. Hedef modül (ya da mikroservis topolojisinde onun
/// Contracts istemcisi) kendi varlıkları için kaydeder. Modüller arası referans FK değildir; bu kontrolle doğrulanır.
/// </summary>
public interface IExternalReferenceValidator
{
    bool CanValidate(string module, string entity);

    Task<bool> ExistsAsync(string module, string entity, Guid id, CancellationToken cancellationToken);
}

/// <summary>
/// Üretilen servislerin modüller arası <c>ref</c> doğrulama noktası. Hedef için kayıtlı doğrulayıcı yoksa referans
/// kabul edilir: hedef modül bu host'ta olmayabilir ve doğrulama yapılamaması kaydı engellememelidir.
/// </summary>
public sealed class ExternalReferences(IEnumerable<IExternalReferenceValidator> validators)
{
    public async Task<bool> ExistsAsync(string module, string entity, Guid? id, CancellationToken cancellationToken)
    {
        if (id is not { } value)
        {
            return true;
        }

        foreach (var validator in validators)
        {
            if (validator.CanValidate(module, entity))
            {
                return await validator.ExistsAsync(module, entity, value, cancellationToken);
            }
        }

        return true;
    }
}

public static class ExternalReferenceExtensions
{
    public static IServiceCollection AddOzFwExternalReferences(this IServiceCollection services)
    {
        services.TryAddScoped<ExternalReferences>();
        return services;
    }
}
