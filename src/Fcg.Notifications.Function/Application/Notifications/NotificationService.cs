using Fcg.Contracts.Events;
using Fcg.Notifications.Function.Application.Abstractions;
using Microsoft.Extensions.Logging;

namespace Fcg.Notifications.Function.Application.Notifications;

/// <summary>
/// Caso de uso: decidir QUAL e-mail sai para cada evento. Não sabe nada de Azure Functions, RabbitMQ
/// nem MassTransit, por isso é o mesmo código da Fase 2, agora testável sem infraestrutura nenhuma.
/// As Functions (camada de apresentação) só traduzem "mensagem da fila" para chamadas a esta classe.
/// </summary>
public sealed class NotificationService(IEmailSender emailSender, ILogger<NotificationService> logger)
{
    public Task HandleAsync(UserCreatedEvent user, CancellationToken cancellationToken) =>
        emailSender.SendAsync(EmailTemplates.Welcome(user), cancellationToken);

    /// <returns><c>true</c> se um e-mail foi enviado.</returns>
    public async Task<bool> HandleAsync(PaymentProcessedEvent payment, CancellationToken cancellationToken)
    {
        if (payment.Status != PaymentStatus.Approved)
        {
            // Requisito: notificar apenas compras aprovadas.
            logger.LogInformation("Pagamento do pedido {OrderId} recusado ({Reason}); nenhum e-mail enviado.",
                payment.OrderId, payment.Reason);
            return false;
        }

        await emailSender.SendAsync(EmailTemplates.PurchaseConfirmation(payment), cancellationToken);
        return true;
    }
}
