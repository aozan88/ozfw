using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OzFw.Modular.Web;

namespace OzFw.Modular.Modules;

public static class ModuleExtensions
{
    /// <summary>
    /// Modülleri doğrular ve kaydeder: controller keşfi (internal dahil), modül route öneki, açık/kapalı filtresi,
    /// sonra her modülün <see cref="IOzFwModule.Register"/>'ı. Topoloji geçersizse <see cref="ModuleTopologyException"/>.
    /// <paramref name="remoteModules"/>: başka host'ta çalışan bağımlılıklar (mikroservis topolojisi).
    /// </summary>
    public static IHostApplicationBuilder AddOzFwModules(this IHostApplicationBuilder builder, IReadOnlyList<IOzFwModule> modules,
        IReadOnlyCollection<string>? remoteModules = null)
    {
        var registry = new ModuleRegistry(modules, remoteModules);
        builder.Services.AddSingleton(registry);
        builder.Services.TryAddSingleton<IModuleStateProvider, AllModulesEnabled>();

        builder.Services
            .AddControllers(o =>
            {
                o.Filters.Add<ModuleEnabledFilter>();
                o.Conventions.Add(new ModuleRoutePrefixConvention(modules));
            })
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .ConfigureApplicationPartManager(manager =>
            {
                foreach (var provider in manager.FeatureProviders.OfType<ControllerFeatureProvider>().ToList())
                {
                    manager.FeatureProviders.Remove(provider);
                }

                manager.FeatureProviders.Add(new InternalControllerFeatureProvider());

                // Host assembly'si aynı zamanda modül assembly'si olabilir (tek modüllü servis); iki kez eklenmez.
                foreach (var module in modules)
                {
                    if (!manager.ApplicationParts.OfType<AssemblyPart>().Any(p => p.Assembly == module.Assembly))
                    {
                        manager.ApplicationParts.Add(new AssemblyPart(module.Assembly));
                    }
                }
            });

        foreach (var module in modules)
        {
            module.Register(builder.Services, builder.Configuration);
        }

        return builder;
    }

    /// <summary>Modülün izin tanımlarını kaydeder (rol ekranı ve izin listesi bunları okur).</summary>
    public static IServiceCollection AddPermissionDefinitions(this IServiceCollection services, IEnumerable<PermissionDefinition> permissions)
    {
        foreach (var permission in permissions)
        {
            services.AddSingleton(permission);
        }

        return services;
    }

    /// <summary>Controller'ları ve her modülün minimal uçlarını (modül öneki ve açık/kapalı filtresiyle) eşler.</summary>
    public static IEndpointRouteBuilder MapOzFwModules(this IEndpointRouteBuilder endpoints)
    {
        var registry = endpoints.ServiceProvider.GetRequiredService<ModuleRegistry>();

        foreach (var module in registry.All)
        {
            var group = endpoints.MapGroup(module.RoutePrefix?.Trim('/') is { Length: > 0 } prefix ? "/" + prefix : string.Empty);
            group.WithMetadata(new ModuleEndpointMetadata(module.Name));
            if (!module.IsCore)
            {
                group.AddEndpointFilter(async (context, next) =>
                {
                    var state = context.HttpContext.RequestServices.GetRequiredService<IModuleStateProvider>();
                    return state.IsEnabled(module.Name)
                        ? await next(context)
                        : Results.Json(ApiResponse.Fail($"'{module.Name}' modülü kapalı."), statusCode: StatusCodes.Status404NotFound);
                });
            }

            module.MapEndpoints(group);
        }

        endpoints.MapControllers();
        return endpoints;
    }

    /// <summary>Modülleri bağımlılık sırasıyla başlatır (migration + seed), her biri kendi kapsamında.</summary>
    public static async Task InitializeOzFwModulesAsync(this IHost host, CancellationToken cancellationToken = default)
    {
        var registry = host.Services.GetRequiredService<ModuleRegistry>();
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("OzFw.Modules");

        foreach (var module in registry.InitializationOrder)
        {
            await using var scope = host.Services.CreateAsyncScope();
            logger.LogInformation("Modül başlatılıyor: {Module}", module.Name);
            await module.InitializeAsync(scope.ServiceProvider, cancellationToken);
        }
    }

    /// <summary>Modül başına OpenAPI dokümanı: <c>/openapi/&lt;modul&gt;.json</c> (frontend üretiminin girdisi).</summary>
    public static IServiceCollection AddOzFwModuleOpenApi(this IServiceCollection services, IReadOnlyList<IOzFwModule> modules)
    {
        foreach (var module in modules)
        {
            services.AddOpenApi(OpenApiDocumentName(module), options =>
            {
                options.ShouldInclude = description => BelongsTo(description, module);
                options.AddDocumentTransformer((document, _, _) =>
                {
                    document.Info.Title = $"{module.DisplayName} API";
                    document.Info.Version = "v1";
                    return Task.CompletedTask;
                });
            });
        }

        return services;
    }

    public static string OpenApiDocumentName(IOzFwModule module) => module.Name.ToLowerInvariant();

    private static bool BelongsTo(ApiDescription description, IOzFwModule module) =>
        description.ActionDescriptor is ControllerActionDescriptor controller
            ? controller.ControllerTypeInfo.Assembly == module.Assembly
            : description.ActionDescriptor.EndpointMetadata.OfType<ModuleEndpointMetadata>().Any(m => m.Module == module.Name);
}
