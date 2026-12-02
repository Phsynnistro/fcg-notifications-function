using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fcg.Contracts;

namespace Fcg.Notifications.Function.Infrastructure.Messaging;

/// <summary>
/// O que o MassTransit REALMENTE coloca no corpo da mensagem (content-type application/vnd.masstransit+json).
/// O evento não vem "solto": vem dentro de <c>message</c>, com metadados ao redor. Exemplo real capturado
/// do RabbitMQ em tests/.../Fixtures. Só mapeamos os campos que usamos; o resto é ignorado.
/// </summary>
internal sealed record MassTransitEnvelope<T>(
    Guid? MessageId,
    Guid? ConversationId,
    string[]? MessageType,
    DateTime? SentTime,
    Dictionary<string, JsonElement>? Headers,
    T? Message) where T : class;

/// <summary>Evento já validado + metadados úteis para log e tracing.</summary>
/// <param name="TraceParent">Contexto W3C do publicador (header "MT-Activity-Id" do envelope), se houver.</param>
public sealed record ReceivedMessage<T>(T Message, Guid? MessageId, Guid? ConversationId, string? TraceParent);

/// <summary>Mensagem que nunca será processada com sucesso (corpo inválido ou tipo errado). Vai para a DLQ.</summary>
public sealed class InvalidMessageException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Anti-corruption layer entre o "formato MassTransit" e o nosso contrato. Publicadores (Users, Payments)
/// continuam com MassTransit; só o consumidor deixou de usá-lo. Se um dia o publicador mudar para
/// mensagens "cruas" (UseRawJsonSerializer), só esta classe muda.
/// </summary>
public static class MassTransitEnvelopeReader
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        // Pegadinha real: o MassTransit serializa decimal como STRING ("price": "1234.5").
        // Sem isto, o PaymentProcessedEvent falha na desserialização. Coberto por teste com fixture real.
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Lê o corpo como bytes UTF-8, exatamente como chega do broker (sem conversão para string).</summary>
    public static ReceivedMessage<T> Read<T>(ReadOnlySpan<byte> utf8Body) where T : class
    {
        MassTransitEnvelope<T>? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<MassTransitEnvelope<T>>(utf8Body, Options);
        }
        catch (JsonException ex)
        {
            throw new InvalidMessageException($"Corpo não é um envelope MassTransit válido de {typeof(T).Name}.", ex);
        }

        if (envelope?.Message is null)
            throw new InvalidMessageException($"Envelope sem o campo 'message' ({typeof(T).Name}).");

        var expected = MessageUrn.For<T>();
        if (envelope.MessageType is null || !envelope.MessageType.Contains(expected, StringComparer.Ordinal))
            throw new InvalidMessageException(
                $"Tipo de mensagem inesperado. Esperado {expected}; recebido [{string.Join(", ", envelope.MessageType ?? [])}].");

        return new ReceivedMessage<T>(envelope.Message, envelope.MessageId, envelope.ConversationId, TraceParentOf(envelope.Headers));
    }

    // O MassTransit grava o contexto W3C em dois lugares: no header de TRANSPORTE "traceparent" e, dentro do
    // corpo, em headers."MT-Activity-Id". A extensão RabbitMQ (1.x) não repassa headers de transporte ao
    // worker isolated, então usamos a cópia que viaja no corpo. Formato: 00-{traceId}-{spanId}-{flags}.
    private static string? TraceParentOf(Dictionary<string, JsonElement>? headers)
    {
        if (headers is null) return null;
        foreach (var key in (string[])["traceparent", "MT-Activity-Id"])
        {
            if (headers.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String)
                return value.GetString();
        }
        return null;
    }

    public static ReceivedMessage<T> Read<T>(string body) where T : class =>
        Read<T>(Encoding.UTF8.GetBytes(body));
}
