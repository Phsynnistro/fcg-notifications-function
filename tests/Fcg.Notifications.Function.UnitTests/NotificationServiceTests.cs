using Fcg.Contracts.Events;
using Fcg.Notifications.Function.Application.Abstractions;
using Fcg.Notifications.Function.Application.Notifications;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fcg.Notifications.Function.UnitTests;

public sealed class NotificationServiceTests
{
    private sealed class FakeEmailSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private readonly FakeEmailSender _email = new();
    private NotificationService Sut => new(_email, NullLogger<NotificationService>.Instance);

    private static PaymentProcessedEvent Payment(PaymentStatus status) => new(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 59.9m, status,
        status == PaymentStatus.Rejected ? "Saldo insuficiente" : null,
        "ana@exemplo.com", "Hollow Quest", DateTime.UtcNow);

    [Fact]
    public async Task UsuarioCriado_EnviaBoasVindasParaOEmailDoUsuario()
    {
        await Sut.HandleAsync(new UserCreatedEvent(Guid.NewGuid(), "Ana", "ana@exemplo.com", DateTime.UtcNow), CancellationToken.None);

        var email = Assert.Single(_email.Sent);
        Assert.Equal("ana@exemplo.com", email.To);
        Assert.Contains("Bem-vindo", email.Subject);
    }

    [Fact]
    public async Task PagamentoAprovado_EnviaConfirmacao()
    {
        var sent = await Sut.HandleAsync(Payment(PaymentStatus.Approved), CancellationToken.None);

        Assert.True(sent);
        Assert.Equal("Compra confirmada: Hollow Quest", Assert.Single(_email.Sent).Subject);
    }

    [Fact]
    public async Task PagamentoRecusado_NaoEnviaEmail()
    {
        var sent = await Sut.HandleAsync(Payment(PaymentStatus.Rejected), CancellationToken.None);

        Assert.False(sent);
        Assert.Empty(_email.Sent);
    }
}
