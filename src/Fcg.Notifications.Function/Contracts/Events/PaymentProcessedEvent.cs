// ATENÇÃO: contrato público. Cópia do tipo publicado pelo PaymentsAPI (ver UserCreatedEvent.cs).
namespace Fcg.Contracts.Events;

/// <summary>Resultado do pagamento. Trafega como texto ("Approved"/"Rejected").</summary>
public enum PaymentStatus
{
    Approved = 1,
    Rejected = 2
}

/// <summary>Publicado pelo PaymentsAPI no exchange fanout <c>fcg.payment-processed</c>.</summary>
public sealed record PaymentProcessedEvent(
    Guid OrderId,
    Guid UserId,
    Guid GameId,
    decimal Price,
    PaymentStatus Status,
    string? Reason,
    string UserEmail,
    string GameTitle,
    DateTime ProcessedAt);
