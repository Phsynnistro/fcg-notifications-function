using Fcg.Contracts.Events;
using Fcg.Notifications.Function.Application.Notifications;
using Fcg.Notifications.Function.Infrastructure.Messaging;
using Fcg.Notifications.Function.Infrastructure.Observability;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Fcg.Notifications.Function.Functions;

/// <summary>
/// Fluxo de cadastro: UserCreatedEvent → e-mail de boas-vindas.
///
/// Substitui o UserCreatedConsumer (MassTransit) da Fase 2. Muda o modelo mental: antes um container
/// ficava 24/7 conectado ao broker esperando; agora o KEDA mantém ZERO réplicas e só sobe o runtime
/// do Functions quando há mensagens na fila.
///
/// - <c>%UserCreatedQueueName%</c>: nome da fila vem das app settings (variáveis de ambiente), não do código.
/// - <c>RabbitMqConnection</c>: NOME da setting com a URI amqp:// (o segredo nunca aparece no código).
/// - <c>byte[]</c>: o corpo chega como veio do broker; quem interpreta é o MassTransitEnvelopeReader.
///
/// Ack e retry (extensão RabbitMQ 1.x): retorno normal ⇒ ack. Exceção ⇒ a extensão republica a mensagem
/// com o header <c>requeueCount</c> incrementado; ao passar do limite, faz reject sem requeue e o RabbitMQ
/// manda para a DLQ configurada na fila pelo Terraform. Por isso NÃO capturamos exceções aqui:
/// engolir a exceção seria dar ack numa mensagem que falhou (e-mail perdido em silêncio).
/// </summary>
public sealed class UserCreatedFunction(NotificationService notifications, IConfiguration configuration, ILogger<UserCreatedFunction> logger)
{
    [Function("UserCreated")]
    public async Task Run(
        [RabbitMQTrigger("%UserCreatedQueueName%", ConnectionStringSetting = "RabbitMqConnection")] byte[] body,
        CancellationToken cancellationToken)
    {
        var queueName = configuration["UserCreatedQueueName"] ?? "UserCreatedQueueName";
        var received = MassTransitEnvelopeReader.Read<UserCreatedEvent>(body);
        using var activity = NotificationsTelemetry.StartProcess(
            queueName, nameof(UserCreatedEvent), received.MessageId, received.TraceParent);

        logger.LogInformation(
            "UserCreatedEvent recebido (MessageId {MessageId}, ConversationId {ConversationId}) para o usuário {UserId}.",
            received.MessageId, received.ConversationId, received.Message.UserId);

        await notifications.HandleAsync(received.Message, cancellationToken);
    }
}
