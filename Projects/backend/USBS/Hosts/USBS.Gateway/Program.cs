// Gateway: ön yüz ve dış istemciler tek adrese (5000) gelir; /api/<modul>/... istekleri modülün çalıştığı
// host'a yönlenir (gateway.g.json, topolojiden). Kimlik doğrulama host'larda yapılır; gateway token'ı olduğu gibi aktarır.
// Bu dosya bir kez üretildi ve size aittir.
var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("gateway.g.json", optional: false, reloadOnChange: true);
// Ortam değişkenleri yönlendirme tablosunu ezebilir (ör. docker-compose: ReverseProxy__Clusters__<host>__Destinations__d1__Address)
builder.Configuration.AddEnvironmentVariables();

builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
builder.Services.AddHealthChecks();

var app = builder.Build();

// Servisler arası uçlar (/api/<modul>/_servis/...) yalnızca host'lar arasında kullanılır; dışarı açılmaz.
app.Use(async (context, next) =>
{
    if (context.Request.Path.Value?.Contains("/_servis", StringComparison.OrdinalIgnoreCase) == true)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next();
});

app.MapHealthChecks("/health");
app.MapReverseProxy();
await app.RunAsync();
