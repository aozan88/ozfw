using System.Reflection;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace OzFw.Modular.Modules;

/// <summary>
/// Modülün giriş noktası. Modül bir kütüphanedir; hangi host'ta (tek süreç ya da ayrı servis) çalışacağı
/// host'un modül listesiyle belirlenir. Host modülleri açıkça listeler (yansımayla tarama yok).
/// </summary>
public interface IOzFwModule
{
    /// <summary>Modül adı, ör. "Stok". Ayar, izin, bağlantı dizesi ve OpenAPI doküman adında kullanılır.</summary>
    string Name { get; }

    string DisplayName => Name;

    /// <summary>Veritabanı şeması. Her modülün kendi şeması vardır.</summary>
    string Schema { get; }

    /// <summary>Platform modülleri (kimlik, ayarlar...) kapatılamaz.</summary>
    bool IsCore => false;

    /// <summary>Bu modülün Contracts'ını kullandığı modüller. Topoloji doğrulaması ve başlatma sırası için.</summary>
    IReadOnlyList<string> DependsOn => [];

    /// <summary>
    /// Modülün controller'larına ve minimal uçlarına eklenecek önek, ör. "api/stok". Null ise controller'ların
    /// kendi route'ları olduğu gibi kullanılır.
    /// </summary>
    string? RoutePrefix => null;

    /// <summary>Controller'ları ve iç tipleri barındıran assembly. Her modülün kendi assembly'si olmalıdır.</summary>
    Assembly Assembly => GetType().Assembly;

    void Register(IServiceCollection services, IConfiguration configuration);

    /// <summary>Minimal API uçları. <paramref name="endpoints"/> zaten modül önekine ve açık/kapalı filtresine bağlıdır.</summary>
    void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }

    /// <summary>Migration ve başlangıç verisi. Bağımlılıklar önce başlatılır.</summary>
    Task InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed record ModuleInfo(string Name, string DisplayName, string Schema, bool IsCore, IReadOnlyList<string> DependsOn);

/// <summary>Modülün açık olup olmadığını söyler. Varsayılan: hepsi açık. Ayarlar modülü kendi uygulamasını kaydeder.</summary>
public interface IModuleStateProvider
{
    bool IsEnabled(string moduleName);
}

internal sealed class AllModulesEnabled : IModuleStateProvider
{
    public bool IsEnabled(string moduleName) => true;
}

/// <summary>Minimal API uçlarının hangi modüle ait olduğunu işaretler (OpenAPI dokümanı ve modül filtresi için).</summary>
public sealed record ModuleEndpointMetadata(string Module);
