using Fcg.Contracts;
using Fcg.Contracts.Events;

namespace Fcg.Notifications.Function.UnitTests;

/// <summary>
/// O MassTransit dos publicadores identifica a mensagem por namespace + nome. Se alguém "arrumar" o
/// namespace deste repositório, a função passa a rejeitar TODAS as mensagens. Este teste impede isso.
/// </summary>
public sealed class ContractTests
{
    [Theory]
    [InlineData(typeof(UserCreatedEvent), "urn:message:Fcg.Contracts.Events:UserCreatedEvent")]
    [InlineData(typeof(PaymentProcessedEvent), "urn:message:Fcg.Contracts.Events:PaymentProcessedEvent")]
    public void Evento_MantemAIdentidadeUsadaPeloMassTransit(Type type, string urn) =>
        Assert.Equal(urn, MessageUrn.For(type));
}
