using Fcg.Contracts.Events;
using Fcg.Notifications.Function.Application.Notifications;
using Fcg.Notifications.Function.Infrastructure.Messaging;
using Fcg.Notifications.Function.Infrastructure.Observability;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Fcg.Notifications.Function.Functions;

/// <summary>
/// Fluxo de compra, passo final: PaymentProcessedEvent (Approved) → e-mail de confirmação.
/// Mesmo padrão de <see cref="UserCreatedFunction"/>: adapter fino, regra no NotificationService.
/// </summary>
public sealed class PaymentProcessedFunction(NotificationService notifications, IConfiguration configuration, ILogger<PaymentProcessedFunction> logger)
{
    [Function("PaymentProcessed")]
    public async Task Run(
        [RabbitMQTrigger("%PaymentProcessedQueueName%", ConnectionStringSetting = "RabbitMqConnection")] byte[] body,
        CancellationToken cancellationToken)
    {
        var queueName = configuration["PaymentProcessedQueueName"] ?? "PaymentProcessedQueueName";
        var received = MassTransitEnvelopeReader.Read<PaymentProcessedEvent>(body);
        using var activity = NotificationsTelemetry.StartProcess(
            queueName, nameof(PaymentProcessedEvent), received.MessageId, received.TraceParent);

        logger.LogInformation(
            "PaymentProcessedEvent recebido (MessageId {MessageId}, ConversationId {ConversationId}) do pedido {OrderId}: {Status}.",
            received.MessageId, received.ConversationId, received.Message.OrderId, received.Message.Status);

        await notifications.HandleAsync(received.Message, cancellationToken);
    }
}
