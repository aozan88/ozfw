using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Configuration;
using Serilog.Core;
using Serilog.Events;
using Elastic.Ingest.Elasticsearch;
using Elastic.Ingest.Elasticsearch.DataStreams;
using Elastic.Serilog.Sinks;
using Elastic.Transport;

namespace Common.Logging
{
    public static class SeriLogger
    {
        public static Action<HostBuilderContext, LoggerConfiguration> Configure =>
           (context, configuration) =>
           {
               var elasticUri = context.Configuration.GetValue<string>("ElasticConfiguration:Uri");
               var connectionString = context.Configuration.GetValue<string>("ConnectionStrings:OrtakConnectionString");
               //var connectionString = context.Configuration.GetConnectionString("OrtakConnectionString");

               var username = context.Configuration.GetValue<string>("ElasticConfiguration:Username");
               var password = context.Configuration.GetValue<string>("ElasticConfiguration:Password");

               configuration
                    .Enrich.FromLogContext()
                    .Enrich.WithMachineName()
                    //.WriteTo.Debug()
                    .WriteTo.Console()
                    //.WriteTo.File(@"C:\IkysFiles\logs\log-{Date}.log", rollingInterval: RollingInterval.Day)
                    //.WriteTo.MariaDB(connectionString,autoCreateTable:true)
                    //.WriteTo.File("D:\\sil\\log.txt")
                    .Enrich.WithClientIp()
                    //.Enrich.WithRequestUserId()
                    .Enrich.WithUserName()
                    .Enrich.WithProperty("Environment", context.HostingEnvironment.EnvironmentName)
                    .Enrich.WithProperty("Application", context.HostingEnvironment.ApplicationName)
                    //.Enrich.WithUTC3()
                    .ReadFrom.Configuration(context.Configuration);

               // ElasticConfiguration:Uri tanımlı değilse (ELK kullanılmıyorsa) Elasticsearch sink'i eklenmez
               if (Uri.TryCreate(elasticUri, UriKind.Absolute, out var elasticNodeUri))
               {
                   // Elastic.Serilog.Sinks (bakımı bırakılan Serilog.Sinks.Elasticsearch'in yerine) data stream'e yazar:
                   // logs-<ElasticConfiguration:Dataset>-<ElasticConfiguration:Namespace>, varsayılan logs-cyslogs-default.
                   // Eski "cyslogs" index'ine bakan Kibana görünümleri bu data stream'e yönlendirilmelidir.
                   var dataset = context.Configuration.GetValue<string>("ElasticConfiguration:Dataset") ?? "cyslogs";
                   var ns = context.Configuration.GetValue<string>("ElasticConfiguration:Namespace") ?? "default";
                   configuration.WriteTo.Elasticsearch(
                        new[] { elasticNodeUri },
                        options =>
                        {
                            options.DataStream = new DataStreamName("logs", dataset, ns);
                            options.BootstrapMethod = BootstrapMethod.Failure;
                        },
                        transport =>
                        {
                            if (!string.IsNullOrEmpty(username))
                                transport.Authentication(new BasicAuthentication(username, password ?? string.Empty));
                        });
               }
               else
               {
                   Console.WriteLine("[SeriLogger] ElasticConfiguration:Uri tanımlı değil, Elasticsearch sink'i devre dışı.");
               }
           };
    }

    public static class UserNameLoggerConfigurationExtensions
    {
        public static LoggerConfiguration WithUserName(this LoggerEnrichmentConfiguration enrichmentConfiguration)
        {
            if (enrichmentConfiguration == null) throw new ArgumentNullException(nameof(enrichmentConfiguration));
            return enrichmentConfiguration.With<UserNameEnricher>();
        }
    }

    public static class UtcPropertyLoggerConfigurationExtensions
    {
        public static LoggerConfiguration WithUTC3(this LoggerEnrichmentConfiguration enrichmentConfiguration)
        {
            if (enrichmentConfiguration == null) throw new ArgumentNullException(nameof(enrichmentConfiguration));
            return enrichmentConfiguration.With<UtcPropertyEnricher>();
        }
    }

    public class UtcPropertyEnricher : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
        {
            var utcTimestamp = logEvent.Timestamp.ToUniversalTime().AddHours(3);
            //logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("Timestamp", utcTimestamp));
        }
    }

    public class UserNameEnricher : ILogEventEnricher
    {
        private readonly IHttpContextAccessor _contextAccessor;

        public UserNameEnricher() : this(new HttpContextAccessor())
        {
        }

        public UserNameEnricher(IHttpContextAccessor contextAccessor)
        {
            _contextAccessor = contextAccessor;
        }

        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
        {
            var userName = _contextAccessor.HttpContext?.User?.Identity?.Name;
            var property = propertyFactory.CreateProperty("UserName", userName);

            logEvent.AddOrUpdateProperty(property);
        }
    }
}
