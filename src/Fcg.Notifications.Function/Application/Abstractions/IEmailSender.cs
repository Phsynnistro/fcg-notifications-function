namespace Fcg.Notifications.Function.Application.Abstractions;

public sealed record EmailMessage(string To, string Subject, string Body);

/// <summary>Porta de saída (Arquitetura Hexagonal). Adapter atual: log. Produção: SMTP, SendGrid, ACS, SES.</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
