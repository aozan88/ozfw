using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Scalar.AspNetCore;

namespace OzFw.ApiBase
{
    /// <summary>
    /// API belgelendirmesi: ASP.NET Core'un yerleşik OpenAPI üreticisi (Microsoft.AspNetCore.OpenApi) + Scalar arayüzü.
    /// Swashbuckle'ın yerini alır. Doküman <c>/openapi/{documentName}.json</c>, arayüz <c>/scalar</c> adresindedir.
    /// </summary>
    public static class OzFwOpenApiExtensions
    {
        public const string DefaultDocumentName = "v1";

        public static IServiceCollection AddOzFwOpenApi(this IServiceCollection services, string title,
            string? description = null, string documentName = DefaultDocumentName)
        {
            services.AddOpenApi(documentName, options => options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = title;
                document.Info.Version = documentName;
                if (description != null)
                    document.Info.Description = description;
                return Task.CompletedTask;
            }));
            return services;
        }

        /// <summary>OpenAPI dokümanını ve Scalar arayüzünü eşler (genellikle yalnızca Development'ta çağrılır).</summary>
        public static IEndpointRouteBuilder MapOzFwApiReference(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapOpenApi();
            endpoints.MapScalarApiReference();
            return endpoints;
        }
    }
}
