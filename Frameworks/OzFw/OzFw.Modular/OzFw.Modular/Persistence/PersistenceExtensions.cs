using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using OzFw.Modular.Modules;
using OzFw.Modular.Outbox;

namespace OzFw.Modular.Persistence;

/// <summary>Modül DbContext'inin konvansiyonları. Varsayılanlar PostgreSQL + snake_case + outbox işleyicisi.</summary>
public sealed class ModuleDbContextOptions
{
    /// <summary>Belirtilirse yalnızca bu bağlantı dizesi kullanılır; yoksa <c>ConnectionStrings:&lt;Modül&gt;</c> → <c>ConnectionStrings:Default</c>.</summary>
    public string? ConnectionStringName { get; set; }

    public bool UseSnakeCaseNaming { get; set; } = true;

    public string MigrationsHistoryTable { get; set; } = "__ef_migrations_history";

    /// <summary>Outbox'ı yoklayan arka plan işleyicisi. Olay yayınlamayan modüllerde kapatılabilir.</summary>
    public bool AddOutboxProcessor { get; set; } = true;

    public bool AddHealthCheck { get; set; } = true;

    /// <summary>
    /// Sağlayıcıyı değiştirir (test, başka veritabanı). Null ise DI'daki <see cref="IModuleDatabaseProvider"/>,
    /// o da yoksa Npgsql ve çözülen bağlantı dizesi.
    /// </summary>
    public Action<IServiceProvider, DbContextOptionsBuilder>? UseDatabase { get; set; }
}

/// <summary>
/// Host düzeyinde veritabanı sağlayıcısı seçimi: kayıtlıysa tüm modül DbContext'leri bunu kullanır (ör. testlerde
/// EF InMemory). Modül kodu (üretilmiş olanlar dahil) değişmeden sağlayıcı değiştirilebilir.
/// </summary>
public interface IModuleDatabaseProvider
{
    void Configure(string moduleName, string schema, DbContextOptionsBuilder options);
}

public static class PersistenceExtensions
{
    public const string DefaultConnectionStringName = "Default";

    /// <summary>
    /// Modül DbContext'ini kendi şeması, bağlantı dizesi, denetim interceptor'ı ve outbox işleyicisiyle kaydeder.
    /// Modül ayrı veritabanına taşınınca yalnızca <c>ConnectionStrings:&lt;Modül&gt;</c> eklenir; kod değişmez.
    /// </summary>
    public static IServiceCollection AddModuleDbContext<TContext>(
        this IServiceCollection services, IOzFwModule module, Action<ModuleDbContextOptions>? configure = null)
        where TContext : ModuleDbContext =>
        services.AddModuleDbContext<TContext>(module.Name, module.Schema, configure);

    public static IServiceCollection AddModuleDbContext<TContext>(
        this IServiceCollection services, string moduleName, string schema, Action<ModuleDbContextOptions>? configure = null)
        where TContext : ModuleDbContext
    {
        var settings = new ModuleDbContextOptions();
        configure?.Invoke(settings);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<AuditInterceptor>();
        services.AddDbContext<TContext>((sp, options) =>
        {
            if (settings.UseDatabase is not null)
            {
                settings.UseDatabase(sp, options);
            }
            else if (sp.GetService<IModuleDatabaseProvider>() is { } provider)
            {
                provider.Configure(moduleName, schema, options);
            }
            else
            {
                // Geç çözümleme: testler ve kiracı bazlı yapı yapılandırmayı sonradan değiştirebilir.
                var connectionString = ResolveConnectionString(sp.GetRequiredService<IConfiguration>(), moduleName, settings.ConnectionStringName);
                options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(settings.MigrationsHistoryTable, schema));
            }

            if (settings.UseSnakeCaseNaming)
            {
                options.UseSnakeCaseNamingConvention();
            }

            options.AddInterceptors(sp.GetRequiredService<AuditInterceptor>());
        });

        if (settings.AddHealthCheck)
        {
            services.AddHealthChecks().AddDbContextCheck<TContext>(typeof(TContext).Name, tags: ["ready"]);
        }

        if (settings.AddOutboxProcessor)
        {
            services.AddOzFwOutbox();
            services.TryAddSingleton<OutboxProcessor<TContext>>();
            services.AddHostedService(sp => sp.GetRequiredService<OutboxProcessor<TContext>>());
        }

        return services;
    }

    /// <summary>
    /// <c>dotnet ef migrations add</c> için DbContext seçenekleri (modülün IDesignTimeDbContextFactory'si kullanır):
    /// çalışma zamanıyla aynı konvansiyonlar (Npgsql, snake_case, modül şemasında migration tablosu). Bağlantı dizesi
    /// <c>OZFW_DESIGN_CONNECTION</c> ortam değişkeninden; migration almak için veritabanına bağlanmak gerekmez.
    /// </summary>
    public static DbContextOptions<TContext> DesignTimeOptions<TContext>(string schema, string? connectionString = null)
        where TContext : ModuleDbContext
    {
        var settings = new ModuleDbContextOptions();
        var builder = new DbContextOptionsBuilder<TContext>()
            .UseNpgsql(
                connectionString ?? Environment.GetEnvironmentVariable("OZFW_DESIGN_CONNECTION") ?? "Host=localhost;Database=ozfw_design",
                npgsql => npgsql.MigrationsHistoryTable(settings.MigrationsHistoryTable, schema));
        if (settings.UseSnakeCaseNaming)
        {
            builder.UseSnakeCaseNamingConvention();
        }

        return builder.Options;
    }

    /// <summary><paramref name="explicitName"/> →<c>ConnectionStrings:&lt;modül&gt;</c> → <c>ConnectionStrings:Default</c>.</summary>
    public static string ResolveConnectionString(IConfiguration configuration, string moduleName, string? explicitName = null)
    {
        if (explicitName is not null)
        {
            return configuration.GetConnectionString(explicitName)
                ?? throw new InvalidOperationException($"ConnectionStrings:{explicitName} tanımlı değil.");
        }

        return configuration.GetConnectionString(moduleName)
            ?? configuration.GetConnectionString(DefaultConnectionStringName)
            ?? throw new InvalidOperationException(
                $"'{moduleName}' modülü için bağlantı dizesi yok: ConnectionStrings:{moduleName} ya da ConnectionStrings:{DefaultConnectionStringName} tanımlayın.");
    }

    /// <summary>
    /// Bekleyen migration'ları uygular (<c>Database:MigrateOnStartup=false</c> ise atlar). Modülün hiç migration'ı yoksa
    /// ve <c>Database:CreateTablesWithoutMigrations=true</c> ise (yalnızca geliştirme/prototip) modül şeması boşken
    /// tabloları modelden oluşturur; şema doluysa dokunmaz.
    /// </summary>
    public static async Task MigrateModuleAsync<TContext>(this IServiceProvider services, CancellationToken ct)
        where TContext : ModuleDbContext
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        if (!configuration.GetValue("Database:MigrateOnStartup", true))
        {
            return;
        }

        var context = services.GetRequiredService<TContext>();
        if (!context.Database.IsRelational())
        {
            // InMemory gibi ilişkisel olmayan sağlayıcılarda migration yoktur
            return;
        }

        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(TContext).Name);
        if (!context.Database.GetMigrations().Any())
        {
            if (configuration.GetValue("Database:CreateTablesWithoutMigrations", false))
            {
                await CreateTablesIfSchemaEmptyAsync(context, logger, ct);
            }
            else
            {
                logger.LogWarning(
                    "{Context}: migration yok, tablolar oluşturulmadı. 'dotnet ef migrations add' ile migration alın ya da geliştirmede Database:CreateTablesWithoutMigrations=true verin.",
                    typeof(TContext).Name);
            }

            return;
        }

        var pending = (await context.Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count == 0)
        {
            return;
        }

        logger.LogInformation("{Context}: {Count} migration uygulanıyor: {Migrations}", typeof(TContext).Name, pending.Count, pending);
        await context.Database.MigrateAsync(ct);
    }

    private static async Task CreateTablesIfSchemaEmptyAsync(ModuleDbContext context, ILogger logger, CancellationToken ct)
    {
        var creator = context.GetService<IRelationalDatabaseCreator>();
        if (!await creator.ExistsAsync(ct))
        {
            try
            {
                await creator.CreateAsync(ct);
            }
            catch (Exception)
            {
                // Aynı veritabanını kullanan başka bir host (mikroservis topolojisi) aynı anda oluşturmuş olabilir
                if (!await creator.ExistsAsync(ct))
                {
                    throw;
                }
            }
        }

        var tables = await context.Database
            .SqlQuery<int>($"select count(*)::int as \"Value\" from information_schema.tables where table_schema = {context.Schema}")
            .SingleAsync(ct);
        if (tables > 0)
        {
            logger.LogInformation("{Context}: '{Schema}' şemasında tablolar var; migration olmadan değişiklik uygulanmaz.", context.GetType().Name, context.Schema);
            return;
        }

        logger.LogWarning("{Context}: migration yok, '{Schema}' şemasının tabloları modelden oluşturuluyor (yalnızca geliştirme).", context.GetType().Name, context.Schema);
        await creator.CreateTablesAsync(ct);
    }
}
