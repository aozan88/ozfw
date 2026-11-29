using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OzFw.Modular.Http;
using OzFw.Modular.Security;

namespace OzFw.Modular.Tests;

/// <summary>Servisler arası Contracts HTTP istemcisi: adres, kimlik ve dayanıklılık politikası (1.0.1).</summary>
public class ServiceClientTests
{
    private sealed class Ortam : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "stok-api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    /// <summary>Sıradaki durum kodlarını döner, gelen istekleri kaydeder.</summary>
    private sealed class SahteSunucu(params HttpStatusCode[] durumlar) : HttpMessageHandler
    {
        private int _sira;
        public List<HttpRequestMessage> Istekler { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Istekler.Add(request);
            var durum = durumlar[Math.Min(_sira++, durumlar.Length - 1)];
            return Task.FromResult(new HttpResponseMessage(durum) { Content = new StringContent("{}") });
        }
    }

    private sealed class OrganizasyonIstemcisi(HttpClient http)
    {
        public HttpClient Http { get; } = http;
    }

    private static (ServiceProvider Services, SahteSunucu Sunucu) Kur(SahteSunucu sunucu, Dictionary<string, string?>? ayarlar = null,
        bool kisaBekleme = true)
    {
        var temel = new Dictionary<string, string?>
        {
            ["Servisler:Organizasyon"] = "http://organizasyon-api:8080",
            ["Jwt:SecretKey"] = "testler-icin-en-az-otuz-iki-karakterlik-anahtar",
        };
        if (kisaBekleme)
        {
            // Testlerde beklemeyi kısalt (varsayılan: 2 sn'den üstel)
            temel["Servisler:Dayaniklilik:Retry:Delay"] = "00:00:00.010";
            temel["Servisler:Dayaniklilik:Retry:BackoffType"] = "Constant";
            temel["Servisler:Dayaniklilik:Retry:UseJitter"] = "false";
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(temel.Concat(ayarlar ?? new()).ToDictionary(x => x.Key, x => x.Value)).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new Ortam());
        services.AddOptions<JwtOptions>().Bind(configuration.GetSection(JwtOptions.Section));
        services.AddOzFwServiceClient<OrganizasyonIstemcisi>(configuration, "Organizasyon")
            .ConfigurePrimaryHttpMessageHandler(() => sunucu);
        return (services.BuildServiceProvider(), sunucu);
    }

    [Fact]
    public async Task Gecici_hatada_GET_yeniden_denenir_adres_ve_servis_tokeni_eklenir()
    {
        var (sp, sunucu) = Kur(new SahteSunucu(HttpStatusCode.ServiceUnavailable, HttpStatusCode.BadGateway, HttpStatusCode.OK));
        using var _ = sp;
        var istemci = sp.GetRequiredService<OrganizasyonIstemcisi>();

        using var yanit = await istemci.Http.GetAsync("api/organizasyon/_servis/referans/Depo/1", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);
        Assert.Equal(3, sunucu.Istekler.Count);
        Assert.Equal("http://organizasyon-api:8080/api/organizasyon/_servis/referans/Depo/1", sunucu.Istekler[0].RequestUri!.ToString());
        Assert.Equal("Bearer", sunucu.Istekler[0].Headers.Authorization?.Scheme);   // kullanıcı yok: servis token'ı
    }

    [Fact]
    public async Task Dayaniklilik_ayari_yoksa_varsayilan_politika_kullanilir()
    {
        // Gerçek host'larda Servisler:Dayaniklilik genellikle tanımlı değildir (1.0.1 adayında açılışta hata veriyordu)
        var (sp, sunucu) = Kur(new SahteSunucu(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK), kisaBekleme: false);
        using var _ = sp;
        using var yanit = await sp.GetRequiredService<OrganizasyonIstemcisi>().Http.GetAsync("x", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);
        Assert.Equal(2, sunucu.Istekler.Count);   // varsayılan hat: geçici hata yeniden denendi
    }

    [Fact]
    public async Task Yeniden_deneme_sinirlidir_ve_kalici_hata_yeniden_denenmez()
    {
        var (sp, sunucu) = Kur(new SahteSunucu(HttpStatusCode.ServiceUnavailable));
        using var _ = sp;
        using var yanit = await sp.GetRequiredService<OrganizasyonIstemcisi>().Http.GetAsync("x", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, yanit.StatusCode);
        Assert.Equal(4, sunucu.Istekler.Count);   // ilk deneme + varsayılan 3 yeniden deneme

        var (sp2, sunucu2) = Kur(new SahteSunucu(HttpStatusCode.NotFound));
        using var __ = sp2;
        using var bulunamadi = await sp2.GetRequiredService<OrganizasyonIstemcisi>().Http.GetAsync("x", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, bulunamadi.StatusCode);
        Assert.Single(sunucu2.Istekler);   // 404 geçici değil
    }

    [Fact]
    public async Task Guvenli_olmayan_yontemler_yeniden_denenmez()
    {
        var (sp, sunucu) = Kur(new SahteSunucu(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK));
        using var _ = sp;
        using var yanit = await sp.GetRequiredService<OrganizasyonIstemcisi>().Http.PostAsync("x", new StringContent("{}"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, yanit.StatusCode);
        Assert.Single(sunucu.Istekler);
    }

    [Fact]
    public async Task Politika_yapilandirmadan_ezilir()
    {
        var (sp, sunucu) = Kur(new SahteSunucu(HttpStatusCode.ServiceUnavailable),
            new() { ["Servisler:Dayaniklilik:Retry:MaxRetryAttempts"] = "1" });
        using var _ = sp;
        using var yanit = await sp.GetRequiredService<OrganizasyonIstemcisi>().Http.GetAsync("x", TestContext.Current.CancellationToken);

        Assert.Equal(2, sunucu.Istekler.Count);
    }

    [Fact]
    public void Adres_yoksa_aciklayici_hata_verir()
    {
        var services = new ServiceCollection();
        var ex = Assert.Throws<InvalidOperationException>(() =>
            services.AddOzFwServiceClient<OrganizasyonIstemcisi>(new ConfigurationBuilder().Build(), "Organizasyon"));
        Assert.Contains("Servisler:Organizasyon", ex.Message);

        Assert.Equal("http://x:1/", ServiceClientExtensions.ServiceAddress(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Servisler:M"] = "http://x:1" }).Build(), "M").ToString());
    }
}
