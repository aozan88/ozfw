using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using OzFw.Modular.Modules;
using OzFw.Modular.Persistence;
using OzFw.Modular.Security;
using OzFw.Modular.Web;
using OzFwTest.Modules.Ornek;

namespace OzFw.Modular.Tests;

/// <summary>Üretilen host'ların geliştirme desteği (Aşama 5a): geliştirme kimliği ve migration'sız tablo kurulumu.</summary>
public class DevelopmentIdentityTests
{
    private const string SecretKey = "test-anahtari-en-az-otuz-iki-karakter-uzunlugunda";

    private static async Task<WebApplication> Host(string environment)
    {
        IOzFwModule[] modules = [new OrnekModule()];
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SecretKey"] = SecretKey });
        builder.Services.AddOzFwModularWeb();
        builder.Services.AddOzFwSecurity(builder.Configuration);
        builder.AddOzFwModules(modules);
        // Ornek modülü kendi izin sağlayıcısını kaydediyor; son kayıt kazanır
        builder.Services.AddOzFwDevelopmentIdentity();

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapOzFwModules();
        return app;
    }

    [Fact]
    public async Task Gelistirme_token_ucu_tum_izinleri_veren_kullanici_icin_jwt_uretir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var app = await Host("Development");
        app.MapOzFwDevelopmentToken();
        await app.StartAsync(ct);
        var client = app.GetTestClient();

        var yanit = await client.PostAsync(DevelopmentIdentityExtensions.TokenPath, null, ct);
        Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);
        var token = (await yanit.Content.ReadFromJsonAsync<ApiResponse<DevelopmentToken>>(ct))!.Data!.AccessToken;

        using var istek = new HttpRequestMessage(HttpMethod.Delete, $"/api/ornek/gizli/{Guid.NewGuid()}");
        istek.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(istek, ct)).StatusCode);   // NoPermissions'ta 403 olurdu
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync($"/api/ornek/gizli/{Guid.NewGuid()}", ct)).StatusCode);
    }

    [Fact]
    public async Task Yapilandirma_kimligi_parola_ozetiyle_giris_yapar_izinleri_yapilandirmadan_verir()
    {
        var ct = TestContext.Current.CancellationToken;
        IOzFwModule[] modules = [new OrnekModule()];
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = SecretKey,
            ["Kimlik:Kullanicilar:0:KullaniciAdi"] = "ayse",
            ["Kimlik:Kullanicilar:0:ParolaOzeti"] = ConfigurationIdentityExtensions.HashPassword("Gizli.123"),
            ["Kimlik:Kullanicilar:0:Izinler:0"] = OrnekModule.UrunOku,
        });
        builder.Services.AddOzFwModularWeb();
        builder.Services.AddOzFwSecurity(builder.Configuration);
        builder.AddOzFwModules(modules);
        builder.Services.AddOzFwConfigurationIdentity(builder.Configuration);
        await using var app = builder.Build();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapOzFwModules();
        app.MapOzFwLogin();
        await app.StartAsync(ct);
        var client = app.GetTestClient();

        var yanlis = await client.PostAsJsonAsync(ConfigurationIdentityExtensions.LoginPath, new LoginRequest("ayse", "yanlis"), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, yanlis.StatusCode);
        Assert.Contains("hatalı", (await yanlis.Content.ReadFromJsonAsync<ApiResponse<object>>(ct))!.Message);

        var dogru = await client.PostAsJsonAsync(ConfigurationIdentityExtensions.LoginPath, new LoginRequest("AYSE", "Gizli.123"), ct);
        var sonuc = (await dogru.Content.ReadFromJsonAsync<ApiResponse<LoginResult>>(ct))!.Data!;
        Assert.Equal([OrnekModule.UrunOku], sonuc.Izinler);

        HttpRequestMessage Istek(HttpMethod method, string url) =>
            new(method, url) { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", sonuc.AccessToken) } };
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Istek(HttpMethod.Get, "/api/ornek/gizli"), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Istek(HttpMethod.Delete, $"/api/ornek/gizli/{Guid.NewGuid()}"), ct)).StatusCode);
        Assert.Equal(ConfigurationIdentityExtensions.UserId("ayse"), ConfigurationIdentityExtensions.UserId(" AYSE "));
    }

    [Fact]
    public async Task Gelistirme_token_ucu_development_disinda_acilamaz()
    {
        await using var app = await Host("Production");
        var ex = Assert.Throws<InvalidOperationException>(() => app.MapOzFwDevelopmentToken());
        Assert.Contains("yalnızca Development", ex.Message);
    }

    /// <summary>OZFW_TEST_POSTGRES (veritabanı oluşturabilen bağlantı) tanımlıysa çalışır.</summary>
    [Fact]
    public async Task Migration_yoksa_ayar_acikken_bos_semanin_tablolari_modelden_olusturulur()
    {
        var server = Environment.GetEnvironmentVariable("OZFW_TEST_POSTGRES");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(server), "OZFW_TEST_POSTGRES tanımlı değil.");
        var ct = TestContext.Current.CancellationToken;
        var database = "ozfw_tablo_" + Guid.NewGuid().ToString("N")[..12];
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = database, Pooling = false }.ConnectionString;

        async Task<int> Tablolar()
        {
            await using var c = new NpgsqlConnection(connection);
            await c.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("select count(*)::int from information_schema.tables where table_schema = 'deneme'", c);
            return (int)(await cmd.ExecuteScalarAsync(ct))!;
        }

        async Task Calistir(bool olustur)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = connection,
                ["Database:CreateTablesWithoutMigrations"] = olustur.ToString(),
            }).Build());
            services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILoggerFactory), NullLoggerFactory.Instance);
            services.AddModuleDbContext<TestDbContext>("Deneme", "deneme", o => o.AddOutboxProcessor = false);
            await using var sp = services.BuildServiceProvider();
            await using var scope = sp.CreateAsyncScope();
            await scope.ServiceProvider.MigrateModuleAsync<TestDbContext>(ct);
        }

        try
        {
            await Calistir(olustur: false);   // ayar kapalı: veritabanına dokunulmaz (yalnızca uyarı)
            await Calistir(olustur: true);    // veritabanı ve şema tabloları oluşturulur
            var ilk = await Tablolar();
            Assert.True(ilk >= 2, $"deneme şemasında tablo yok ({ilk})");   // urunler, number_series, outbox ...
            await Calistir(olustur: true);    // şema dolu: tekrar oluşturmaz, hata vermez
            Assert.Equal(ilk, await Tablolar());
        }
        finally
        {
            await using var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Pooling = false }.ConnectionString);
            await c.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS {database} WITH (FORCE)", c);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }
}
