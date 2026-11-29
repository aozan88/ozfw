// OrganizasyonApi host'u: topolojide bu host'a verilen modülleri (Organizasyon) tek süreçte çalıştırır.
// Bu dosya bir kez üretildi ve size aittir; modül listesi Modules.g.cs'te (topolojiden her üretimde yenilenir).
using OzFw.Modular.Modules;
using OzFw.Modular.Security;
using OzFw.Modular.Web;
using Scalar.AspNetCore;
using USBS.Hosts.OrganizasyonApi;

var builder = WebApplication.CreateBuilder(args);
var modules = HostModules.All;

builder.Services.AddOzFwModularWeb();
builder.Services.AddOzFwSecurity(builder.Configuration);
builder.Services.AddOzFwModuleOpenApi(modules);
// Basit kimlik: Kimlik:Kullanicilar (parola özeti: ozfw parola-ozeti) + POST /api/auth/giris. Kimlik modülü bağlanınca kaldırın.
builder.Services.AddOzFwConfigurationIdentity(builder.Configuration);
if (builder.Environment.IsDevelopment())
{
    // Kimlik modülü bağlanana kadar: herkese tüm izinler + POST /api/dev/token. Üretimde açılmaz.
    builder.Services.AddOzFwDevelopmentIdentity();
}

builder.AddOzFwModules(modules, HostModules.Remote);
HostModules.AddTopology(builder.Services, builder.Configuration);   // başka host'taki bağımlılıklar ve olay taşıma (topolojiden)

var app = builder.Build();

app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();

app.MapOzFwModules();
app.MapOpenApi();
app.MapHealthChecks("/health");
app.MapOzFwLogin();
if (app.Environment.IsDevelopment())
{
    app.MapScalarApiReference();   // /scalar: modül başına OpenAPI dokümanları
    app.MapOzFwDevelopmentToken();
}

// Migration'lar (ya da geliştirmede Database:CreateTablesWithoutMigrations) ve seed, bağımlılık sırasıyla
await app.InitializeOzFwModulesAsync();
await app.RunAsync();

/// <summary>WebApplicationFactory ile test için.</summary>
public partial class Program;
