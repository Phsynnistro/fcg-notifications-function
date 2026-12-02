using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Fcg.Notifications.Function.Infrastructure.Observability;

/// <summary>
/// Tracing distribuído com OpenTelemetry (mesmo padrão e mesmo coletor OTLP dos serviços da Fase 2).
///
/// Por que NÃO usamos <c>UseFunctionsWorkerDefaults()</c> (pacote Worker.OpenTelemetry)? Testado: ele assume
/// o pipeline de LOGS do worker e, sem exportador de logs, as mensagens deixam de aparecer no console do
/// host, ou seja, os "e-mails" somem do kubectl logs. Aqui ligamos só TRACES; logs seguem o caminho padrão
/// (worker → host via gRPC → stdout), que é o que a stack de observabilidade coleta.
///
/// Exportação só liga quando OTEL_EXPORTER_OTLP_ENDPOINT existe.
/// </summary>
public static class ObservabilityExtensions
{
    public const string ServiceName = "notifications-function";

    public static IServiceCollection AddObservability(this IServiceCollection services, IConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
            return services;

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(
                serviceName: ServiceName,
                serviceVersion: typeof(ObservabilityExtensions).Assembly.GetName().Version?.ToString()))
            .WithTracing(tracing => tracing.AddSource(NotificationsTelemetry.SourceName))
            .UseOtlpExporter();

        return services;
    }
}
