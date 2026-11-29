using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using OzFw.Modular.Security;

namespace OzFw.Modular.Http;

/// <summary>
/// Başka bir host'ta çalışan modüle giden Contracts HTTP istemcilerinin kaydı (mikroservis topolojisi). Tek yerde:
/// adres (<c>Servisler:&lt;Modül&gt;</c>), servis token'ı (<see cref="ServiceAuthenticationHandler"/>) ve dayanıklılık
/// politikası (yeniden deneme, istek başına ve toplam zaman aşımı, devre kesici).
/// </summary>
/// <remarks>
/// Varsayılan politika <c>Microsoft.Extensions.Http.Resilience</c>'ın standart hattıdır: geçici hatalarda (5xx, 408,
/// 429, bağlantı hatası, istek zaman aşımı) üstel bekleme ve titreşimle 3 yeniden deneme, deneme başına 10 sn, toplam
/// 30 sn, hata oranı yükselince devre kesici. Yeniden deneme yalnızca güvenli yöntemlerde (GET, HEAD, OPTIONS ...)
/// yapılır; POST/PUT/DELETE tekrarlanmaz. Ayarlar <c>Servisler:Dayaniklilik</c> bölümünden ezilebilir, ör.
/// <c>"Servisler": { "Dayaniklilik": { "Retry": { "MaxRetryAttempts": 5 }, "TotalRequestTimeout": { "Timeout": "00:01:00" } } }</c>.
/// </remarks>
public static class ServiceClientExtensions
{
    public const string AddressSection = "Servisler";
    public const string ResilienceSection = "Servisler:Dayaniklilik";

    /// <summary>Tipli istemci: <typeparamref name="TClient"/> doğrudan çözülür.</summary>
    public static IHttpClientBuilder AddOzFwServiceClient<TClient>(this IServiceCollection services, IConfiguration configuration, string module)
        where TClient : class =>
        Configure(services.AddHttpClient<TClient>(), services, configuration, module);

    /// <summary>Arayüzlü tipli istemci: <typeparamref name="TClient"/> istendiğinde <typeparamref name="TImplementation"/> gelir.</summary>
    public static IHttpClientBuilder AddOzFwServiceClient<TClient, TImplementation>(this IServiceCollection services, IConfiguration configuration, string module)
        where TClient : class
        where TImplementation : class, TClient =>
        Configure(services.AddHttpClient<TClient, TImplementation>(), services, configuration, module);

    /// <summary>Modülün adresi: <c>Servisler:&lt;Modül&gt;</c>; yoksa açıklayıcı hata.</summary>
    public static Uri ServiceAddress(IConfiguration configuration, string module)
    {
        var address = configuration[$"{AddressSection}:{module}"];
        if (string.IsNullOrWhiteSpace(address))
        {
            throw new InvalidOperationException(
                $"{AddressSection}:{module} ayarı yok: {module} modülünün çalıştığı host'un adresini yazın (ör. http://localhost:5001/).");
        }

        return new Uri(address.EndsWith('/') ? address : address + "/");
    }

    private static IHttpClientBuilder Configure(IHttpClientBuilder builder, IServiceCollection services, IConfiguration configuration, string module)
    {
        var address = ServiceAddress(configuration, module);
        services.TryAddTransient<ServiceAuthenticationHandler>();

        builder.ConfigureHttpClient(client => client.BaseAddress = address);
        builder.AddHttpMessageHandler<ServiceAuthenticationHandler>();
        // Bölüm yoksa varsayılan politika (boş bölümle bağlama hata verir)
        var section = configuration.GetSection(ResilienceSection);
        var pipeline = section.Exists() ? builder.AddStandardResilienceHandler(section) : builder.AddStandardResilienceHandler();
        pipeline.Configure(options => options.Retry.DisableForUnsafeHttpMethods());
        return builder;
    }
}
