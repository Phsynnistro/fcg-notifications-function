using System.Diagnostics;

namespace Fcg.Notifications.Function.Infrastructure.Observability;

/// <summary>
/// Spans da função. Cada mensagem processada vira um span CONSUMER filho do span de publicação
/// (contexto W3C que veio no envelope). Assim, no Jaeger, o e-mail aparece DENTRO do trace da
/// "Compra de Jogo" iniciado no CatalogAPI, mesmo com a função fora do MassTransit.
/// Atributos seguem as convenções semânticas OpenTelemetry para mensageria (messaging.*).
/// </summary>
public static class NotificationsTelemetry
{
    public const string SourceName = "Fcg.Notifications.Function";

    private static readonly ActivitySource Source = new(SourceName);

    public static Activity? StartProcess(string queueName, string messageType, Guid? messageId, string? traceParent)
    {
        ActivityContext.TryParse(traceParent, traceState: null, out var parent);

        var activity = Source.StartActivity($"{queueName} process", ActivityKind.Consumer, parent);
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.operation.type", "process");
        activity?.SetTag("messaging.destination.name", queueName);
        activity?.SetTag("messaging.message.id", messageId?.ToString());
        activity?.SetTag("fcg.message_type", messageType);
        return activity;
    }
}
