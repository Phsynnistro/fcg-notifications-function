using Fcg.Contracts.Events;
using Fcg.Notifications.Function.Infrastructure.Messaging;

namespace Fcg.Notifications.Function.UnitTests;

public sealed class MassTransitEnvelopeReaderTests
{
    [Fact]
    public void UserCreated_EnvelopeReal_DesserializaOEvento()
    {
        var received = MassTransitEnvelopeReader.Read<UserCreatedEvent>(Fixture.Read("user-created.masstransit.json"));
        var user = received.Message;

        Assert.Equal(Guid.Parse("11111111-1111-1111-1111-111111111111"), user.UserId);
        Assert.Equal("Ana Souza", user.Name);
        Assert.Equal("ana@exemplo.com", user.Email);
        Assert.Equal(DateTimeKind.Utc, user.CreatedAt.Kind);
        Assert.NotNull(received.MessageId);
    }

    [Fact]
    public void PaymentProcessed_EnvelopeReal_LeDecimalSerializadoComoTextoEEnumComoTexto()
    {
        var payment = MassTransitEnvelopeReader.Read<PaymentProcessedEvent>(Fixture.Read("payment-processed.masstransit.json")).Message;

        Assert.Equal(1234.5m, payment.Price);              // no JSON: "price": "1234.5"
        Assert.Equal(PaymentStatus.Approved, payment.Status); // no JSON: "status": "Approved"
        Assert.Equal("Hollow Quest", payment.GameTitle);
    }

    [Fact]
    public void EnvelopeReal_ExpoeOContextoW3CDoPublicador()
    {
        var received = MassTransitEnvelopeReader.Read<UserCreatedEvent>(Fixture.Read("user-created.masstransit.json"));

        // Gravado pelo MassTransit em headers."MT-Activity-Id" (formato traceparent W3C).
        Assert.Matches("^00-[0-9a-f]{32}-[0-9a-f]{16}-0[01]$", received.TraceParent);
    }

    [Fact]
    public void TipoDeMensagemDiferente_LancaInvalidMessage()
    {
        // Um PaymentProcessed chegando na função de UserCreated (binding errado no broker, por exemplo).
        var ex = Assert.Throws<InvalidMessageException>(() =>
            MassTransitEnvelopeReader.Read<UserCreatedEvent>(Fixture.Read("payment-processed.masstransit.json")));

        Assert.Contains("urn:message:Fcg.Contracts.Events:UserCreatedEvent", ex.Message);
    }

    [Theory]
    [InlineData("isto não é json")]
    [InlineData("{}")]
    [InlineData("""{"messageType":["urn:message:Fcg.Contracts.Events:UserCreatedEvent"]}""")]
    public void CorpoInvalido_LancaInvalidMessage(string body) =>
        Assert.Throws<InvalidMessageException>(() => MassTransitEnvelopeReader.Read<UserCreatedEvent>(body));
}
