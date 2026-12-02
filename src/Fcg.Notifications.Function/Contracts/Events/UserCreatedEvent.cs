// ATENÇÃO: contrato público. Cópia do tipo publicado pelo UsersAPI.
// O namespace + nome formam a URN que o MassTransit grava em "messageType":
//   urn:message:Fcg.Contracts.Events:UserCreatedEvent
// Por isso o namespace NÃO pode mudar, mesmo que a função não use MassTransit.
// Evolua só de forma ADITIVA (novas propriedades opcionais).
namespace Fcg.Contracts.Events;

/// <summary>Publicado pelo UsersAPI no exchange fanout <c>fcg.user-created</c>.</summary>
public sealed record UserCreatedEvent(
    Guid UserId,
    string Name,
    string Email,
    DateTime CreatedAt);
